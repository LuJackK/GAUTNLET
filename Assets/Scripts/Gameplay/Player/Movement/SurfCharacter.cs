using UnityEngine;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine.Rendering;
using Fragsurf.Combat;
using FishNet.Object;

namespace Fragsurf.Movement {

    /// <summary>
    /// Easily add a surfable character to the scene
    /// </summary>
    [AddComponentMenu ("Fragsurf/Surf Character")]
    public partial class SurfCharacter : MonoBehaviour, ISurfControllable {

        public enum ColliderType {
            Capsule,
            Box
        }

        ///// Fields /////

        [Header("Physics Settings")]
        public Vector3 colliderSize = new Vector3 (1f, 2f, 1f);
        [HideInInspector] public ColliderType collisionType { get { return ColliderType.Box; } } // Keep existing prefab collider choice stable.
        public float weight = 75f;
        public bool solidCollider = false;

        [Header("View Settings")]
        public Transform viewTransform;
        public Transform playerRotationTransform;

        [Header ("Crouching setup")]
        public float crouchingHeightMultiplier = 0.5f;
        public float crouchingSpeed = 10f;
        float defaultHeight;
        bool allowCrouch = true; // This is separate because you shouldn't be able to toggle crouching on and off during gameplay for various reasons

        [Header ("Features")]
        public bool crouchingEnabled = true;
        public bool slidingEnabled = false;

        [Header ("Step offset (can be buggy, enable at your own risk)")]
        public bool useStepOffset = false;
        public float stepOffset = 0.35f;


        [Header("VFX Spawn Points")]
        public Transform lowerVfxSpawnPoint;  // For feet/slide effects

        [Header("Sliding Visuals")]
        public Transform renderMesh;
        public Transform playerHitbox;

        [Header("Renderer")]
        public CharacterRenderer characterRenderer;
        [Tooltip("World-space fist prefab spawned when RocketConfig.detachFist is enabled (Assets/Art/ModularGauntlet/Fist.prefab).")]
        public GameObject rocketFistPrefab;
        
        [Header ("Movement Config")]
        [SerializeField]
        public MovementConfig movementConfig = new MovementConfig();

        [Header("Combat")]
        public Hitbox meleeHitbox;
        public Hurtbox playerHurtboxComponent;
        public LayerMask enemyLayerMask;
        [Tooltip("Layers searched for things a punch can claim or trigger (IPunchable: pickups, objectives).")]
        public LayerMask punchableLayers = ~0;
        [SerializeField] private bool _combatDebugLogging = true;
        [SerializeField] private bool _parryDebugLogging = true;
        
        private GameObject _groundObject;
        private Vector3 _baseVelocity;
        private Collider _collider;
        private Vector3 _startPosition;
        private Vector3 _initialRenderMeshLocalPos;
        private Vector3 _initialPlayerHitboxLocalPos;
        private GameObject _colliderObject;

        private MoveData _moveData = new MoveData ();
        private SurfController _controller = new SurfController ();

        private Rigidbody rb;

        private const int DIAGNOSTIC_BUFFER_SIZE = 256;
        private readonly string[] _simulationDiagnosticBuffer = new string[DIAGNOSTIC_BUFFER_SIZE];
        private readonly int[] _simulationDiagnosticFrameAtSlot = new int[DIAGNOSTIC_BUFFER_SIZE];
        private string _currentMovementQueryDiagnostics = string.Empty;
        private string _currentMeleeQueryDiagnostics = string.Empty;
        private bool _loggedMissingCharacterRenderer;
        private bool _loggedFoundCharacterRenderer;

        ///// Properties /////

        public MoveType moveType { get { return _moveData.moveType; } }
        public MovementConfig moveConfig { get { return movementConfig; } }
        public MoveData moveData { get { return _moveData; } set { _moveData = value; } }
        public float MaxStamina => movementConfig != null ? movementConfig.GetMaxStamina(_moveData) : 3f;
        public float StaminaRegenRate => movementConfig != null ? movementConfig.GetStaminaRegenRate(_moveData) : 1f;
        public new Collider collider { get { return _collider; } }

        public GameObject groundObject {

            get { return _groundObject; }
            set { _groundObject = value; }

        }

        public Vector3 baseVelocity { get { return _baseVelocity; } }

        public Vector3 forward { get { return viewTransform.forward; } }
        public Vector3 right { get { return viewTransform.right; } }
        public Vector3 up { get { return viewTransform.up; } }

        private Vector3 prevPosition;
        private MoveData _prevState = new MoveData();

        ///// Methods /////

		private void OnDrawGizmos()
		{
			Gizmos.color = Color.red;
			Gizmos.DrawWireCube( transform.position, colliderSize );
		}
		
        private void Awake () {
            EnsureRuntimeInitialized();
        }

        private PlayerAiming _playerAiming;
        private bool _runtimeInitialized;

        private void Start () {
            EnsureRuntimeInitialized();
        }

        internal void EnsureRuntimeInitialized() {
            if (_runtimeInitialized)
                return;

            if (viewTransform == null) {
                Camera localCamera = GetComponentInChildren<Camera>(true);
                if (localCamera != null) {
                    viewTransform = localCamera.transform;
                    Debug.Log($"[SurfCharacter] Auto-assigned local viewTransform from child camera '{localCamera.name}'.", this);
                } else if (Camera.main != null) {
                    // Final fallback for compatibility; this can be unsafe in multiplayer if multiple cameras are tagged MainCamera.
                    viewTransform = Camera.main.transform;
                    Debug.LogWarning("[SurfCharacter] viewTransform missing; falling back to Camera.main. Assign a per-player viewTransform to avoid multiplayer camera binding issues.", this);
                } else {
                    Debug.LogError("[SurfCharacter] viewTransform is missing and no camera was found in this player hierarchy.", this);
                }
            }

            if (playerRotationTransform == null && transform.childCount > 0)
                playerRotationTransform = transform.GetChild (0);

            _controller.playerTransform = playerRotationTransform;
            if (viewTransform != null) {
                _controller.camera = viewTransform;
                _controller.cameraYPos = viewTransform.localPosition.y;
            }

            if (_colliderObject == null) {
                _colliderObject = new GameObject ("PlayerCollider");
                _colliderObject.layer = gameObject.layer;
                _colliderObject.transform.SetParent (transform);
                _colliderObject.transform.rotation = Quaternion.identity;
                _colliderObject.transform.localPosition = Vector3.zero;
                _colliderObject.transform.SetSiblingIndex (0);
            }


            if (characterRenderer == null)
                characterRenderer = GetComponent<CharacterRenderer>();

            prevPosition = transform.position;

            // Cache PlayerAiming: first check view transform, then self, then children
            if (viewTransform) _playerAiming = viewTransform.GetComponent<PlayerAiming>();
            if (_playerAiming == null) _playerAiming = GetComponent<PlayerAiming>();
            if (_playerAiming == null) _playerAiming = GetComponentInChildren<PlayerAiming>();

            Collider rootCollider = gameObject.GetComponent<Collider> ();
            if (rootCollider != null)
                GameObject.Destroy (rootCollider);

            if (_colliderObject != null) {
                Collider runtimeCollider = _colliderObject.GetComponent<Collider>();
                if (runtimeCollider != null)
                    _collider = runtimeCollider;
            }

            // rigidbody is required to collide with triggers
            rb = gameObject.GetComponent<Rigidbody> ();
            if (rb == null)
                rb = gameObject.AddComponent<Rigidbody> ();

            allowCrouch = crouchingEnabled;

            rb.isKinematic = true;
            rb.useGravity = false;
            rb.angularDamping = 0f;
            rb.linearDamping = 0f;
            rb.mass = weight;


            if (_collider == null && _colliderObject != null) {
                switch (collisionType) {

                    // Box collider
                    case ColliderType.Box:

                    _collider = _colliderObject.AddComponent<BoxCollider> ();

                    var boxc = (BoxCollider)_collider;
                    boxc.size = colliderSize;

                    defaultHeight = boxc.size.y;

                    break;

                    // Capsule collider
                    case ColliderType.Capsule:

                    _collider = _colliderObject.AddComponent<CapsuleCollider> ();

                    var capc = (CapsuleCollider)_collider;
                    capc.height = colliderSize.y;
                    capc.radius = colliderSize.x / 2f;

                    defaultHeight = capc.height;

                    break;
                }
            }

            _moveData.slopeLimit = movementConfig.slopeLimit;

            _moveData.slidingEnabled = slidingEnabled;

            _moveData.playerTransform = transform;
            _moveData.viewTransform = viewTransform;
            _moveData.viewTransformDefaultLocalPos = viewTransform.localPosition;

            _moveData.defaultHeight = defaultHeight;
            _moveData.crouchingHeight = crouchingHeightMultiplier;
            _moveData.crouchingSpeed = crouchingSpeed;
            
            _collider.isTrigger = !solidCollider;
            _moveData.origin = transform.position;
            _startPosition = transform.position;

            // Snap to ground on spawn
            float snapDistance = 5f; // Max distance to snap down
            Vector3 rayStart = _moveData.origin;
            if (Physics.Raycast(rayStart, Vector3.down, out RaycastHit snapHit, snapDistance, SurfPhysics.groundLayerMask, QueryTriggerInteraction.Ignore)) {
                // Snap origin so feet touch ground
                float distToFeet = _collider.bounds.extents.y;
                _moveData.origin = snapHit.point + Vector3.up * distToFeet;
                _startPosition = _moveData.origin;
                Debug.Log($"[SurfCharacter] Snapped to ground. New Origin: {_moveData.origin}");
            }

            _moveData.useStepOffset = useStepOffset;
            _moveData.stepOffset = stepOffset;

            if (renderMesh != null)
                _initialRenderMeshLocalPos = renderMesh.localPosition;
            if (playerHitbox != null)
                _initialPlayerHitboxLocalPos = playerHitbox.localPosition;

            // Combat Setup
            if (meleeHitbox == null)
                meleeHitbox = GetComponentInChildren<Hitbox>(true);
            if (playerHurtboxComponent == null)
                playerHurtboxComponent = GetComponentInChildren<Hurtbox>(true);

            if (meleeHitbox != null && movementConfig != null) {
                if (IsValidHitboxDefinition(movementConfig.heavyMeleeHitbox)) {
                    meleeHitbox.ConfigureFromConfig(movementConfig.heavyMeleeHitbox, enemyLayerMask);
                    meleeHitbox.definition = movementConfig.heavyMeleeHitbox;
                } else {
                    Debug.LogWarning($"[SurfCharacter] MovementConfig heavyMeleeHitbox is invalid for shape {movementConfig.heavyMeleeHitbox.shape}. Keeping prefab Hitbox definition instead.", this);
                }

                meleeHitbox.targetLayer = enemyLayerMask;
                meleeHitbox.Deactivate();
            }

            if (playerHurtboxComponent != null && movementConfig != null) {
                playerHurtboxComponent.ConfigureFromConfig(movementConfig.playerHurtbox);
            }

            _networkedCharacter = GetComponent<NetworkedCharacter>();
            _hasNetworkedCharacter = _networkedCharacter != null;

            // Step 7: Input ownership is managed by NetworkedCharacter in multiplayer.
            // Legacy fallback: only auto-create if no NetworkedCharacter exists (singleplayer/legacy).
            _inputCollector = GetComponent<LocalInputCollector>();
            if (_inputCollector == null && !_hasNetworkedCharacter) {
                // Only add in non-networked sessions to avoid conflicts with NetworkedCharacter.
                _inputCollector = gameObject.AddComponent<LocalInputCollector>();
                Debug.Log("[SurfCharacter] Auto-created LocalInputCollector (legacy singleplayer path).", this);
            } else if (_inputCollector == null && _hasNetworkedCharacter) {
                // Multiplayer: NetworkedCharacter owns input collector setup.
                Debug.Log("[SurfCharacter] Input authority managed by NetworkedCharacter (multiplayer path).", this);
            }
            _prevState = _moveData.Clone();
            _prevState.renderCrouchLerp = _prevState.crouchLerp;
            SyncRuntimeStateFromMoveData();

            for (int i = 0; i < DIAGNOSTIC_BUFFER_SIZE; i++)
                _simulationDiagnosticFrameAtSlot[i] = -1;
            
            _runtimeInitialized = true;
        }

        private LocalInputCollector _inputCollector;
        private bool _hasNetworkedCharacter;
        private NetworkedCharacter _networkedCharacter;
        private int _frameCounter;
        private int _lastRenderedTick = -1;
        private MoveData _lastPresentedState;
        private bool _loggedSimulationNotReady;

        public bool IsSimulationReady {
            get {
                RefreshRuntimeComponentReferences();
                return _colliderObject != null &&
                       _collider != null &&
                       movementConfig != null &&
                       viewTransform != null;
            }
        }

        public MoveData SimulationTick(MoveData state, InputFrame input, float deltaTime, bool allowGameplaySideEffects = true) {
            EnsureRuntimeInitialized();

            if (state == null)
                state = _moveData != null ? _moveData : new MoveData();

            if (!IsSimulationReady) {
                state.frame = input.frame;
                if (!_loggedSimulationNotReady) {
                    _loggedSimulationNotReady = true;
                    Debug.LogWarning("[SurfCharacter] SimulationTick skipped: character runtime is not initialized yet.", this);
                }
                return state;
            }

            _loggedSimulationNotReady = false;
            
            state.frame = input.frame;
            // A rollback caller may supply a clone rather than the live state.
            _moveData = state;
            SyncColliderShapeFromMoveData();
            _prevState = state.Clone();
            _prevState.renderCrouchLerp = _prevState.crouchLerp;
            // Presentation bookkeeping on fresh ticks only; the simulation never reads it.
            if (allowGameplaySideEffects)
                NoteFreshTickStart(state.frame, state.origin);
            _currentMovementQueryDiagnostics = string.Empty;
            _currentMeleeQueryDiagnostics = string.Empty;

            // Clear pulse flags
            state.dashStartedThisFrame = false;
            state.doubleJumpedThisFrame = false;
            state.meleeHitThisFrame = false;
            state.meleeMinChargeReachedThisFrame = false;
            state.meleeCooldownReadyThisFrame = false;
            state.parryStartedThisFrame = false;
            state.parrySuccessThisFrame = false;
            state.gotParriedThisFrame = false;
            state.parryCooldownReadyThisFrame = false;

            _colliderObject.transform.rotation = Quaternion.identity;

            // Hitlag: a hit holds the player still, every timer included (SurfCharacter.Hitlag.cs).
            if (HoldForHitlag(state, input, RecoveryBufferTicks(movementConfig.combat, deltaTime))) {
                StoreSimulationDiagnostics(input.frame, state);
                if (allowGameplaySideEffects)
                    NoteFreshTickEnd(state.frame, state.origin);
                return state;
            }

            PickupBuffs.Tick(state, deltaTime);
            TickParryTimers(ref state, deltaTime);
            // Hitstun: the rules see only the look angles while it lasts (SurfCharacter.Hitstun.cs).
            int hitstunAtStart = state.hitstunTicks;
            _control = ResolveControlInput(state, input, RecoveryBufferTicks(movementConfig.combat, deltaTime));
            ApplyInputToState(ref state, input, _control);
            UpdateParryState(ref state);
            UpdateMeleeState(ref state, deltaTime);
            UpdateRocket(ref state, deltaTime, allowGameplaySideEffects);
            
            if (allowCrouch)
                _controller.Crouch (this, movementConfig, deltaTime);

            bool slamDiving = IsSlamDiving(state);
            _controller.ProcessMovement (this, movementConfig, deltaTime);
            state.renderCrouchLerp = state.crouchLerp;
            // The movement tick ends a dive only by landing it.
            if (slamDiving && !IsSlamDiving(state))
                ResolveSlamImpact(state, allowGameplaySideEffects);

            ProcessHitboxes(ref state, allowGameplaySideEffects, deltaTime);
            SyncMeleeRuntimeState(state);
            CountDownHitstun(state, hitstunAtStart);
            StoreSimulationDiagnostics(input.frame, state);
            if (allowGameplaySideEffects)
                NoteFreshTickEnd(state.frame, state.origin);

            // characterRenderer.ApplyState moved to Update() to avoid redundant calls during rollback resimulations

            return state;
        }

        public MoveData BuildRespawnState(Vector3 position, float yaw, float pitch) {
            EnsureRuntimeInitialized();

            MoveData state = new MoveData {
                moveType = MoveType.Walk,
                playerTransform = transform,
                viewTransform = viewTransform,
                viewTransformDefaultLocalPos = (_moveData != null)
                    ? _moveData.viewTransformDefaultLocalPos
                    : (viewTransform != null ? viewTransform.localPosition : Vector3.zero),
                origin = position,
                viewAngles = new Vector3(pitch, yaw, 0f),
                velocity = Vector3.zero,
                surfaceFriction = 1f,
                gravityFactor = 1f,
                walkFactor = 1f,
                stamina = MaxStamina,
                maxStaminaBonus = _moveData != null ? _moveData.maxStaminaBonus : 0f,
                staminaRegenBonus = _moveData != null ? _moveData.staminaRegenBonus : 0f,
                canAirDash = true,
                slopeLimit = (movementConfig != null) ? movementConfig.slopeLimit : 45f,
                defaultHeight = defaultHeight,
                crouchingHeight = crouchingHeightMultiplier,
                crouchingSpeed = crouchingSpeed,
                slidingEnabled = slidingEnabled,
                useStepOffset = useStepOffset,
                stepOffset = stepOffset
            };
            if (_moveData != null && movementConfig != null && movementConfig.pickupBuffs.keepOnDeath)
                PickupBuffs.Copy(_moveData, state);

            return state;
        }

        public void LoadState(MoveData savedState) {
            _moveData = savedState.Clone();
            // Object bindings belong to this instance, never the source of a snapshot.
            _moveData.playerTransform = transform;
            _moveData.viewTransform = viewTransform;
            _prevState = _moveData.Clone();
            // Snap transform immediately — renderer will interpolate next Update()
            SyncRuntimeStateFromMoveData();
            if (rb != null) {
                rb.position = _moveData.origin;
            } else {
                transform.position = _moveData.origin;
            }
        }

        public void RefreshRuntimeStateFromMoveData() {
            if (_moveData == null)
                return;

            SyncRuntimeStateFromMoveData();
        }

        private void SyncRuntimeStateFromMoveData() {
            SyncColliderShapeFromMoveData();
            SyncMeleeRuntimeStateFromMoveData();
        }

        private void RefreshRuntimeComponentReferences() {
            if (_colliderObject != null && _collider == null)
                _collider = _colliderObject.GetComponent<Collider>();

        }

        private void SyncColliderShapeFromMoveData() {
            if (_collider == null || _moveData == null)
                return;

            float targetHeight = SurfController.GetColliderHeight(_moveData, _collider, _moveData.crouching);

            if (_collider is BoxCollider boxCollider) {
                Vector3 size = boxCollider.size;
                size.y = targetHeight;
                boxCollider.size = size;
                return;
            }

            if (_collider is CapsuleCollider capsuleCollider)
                capsuleCollider.height = targetHeight;
        }

        internal void SetMovementQueryDiagnostics(string summary) {
            _currentMovementQueryDiagnostics = summary ?? string.Empty;
        }

        public bool TryGetSimulationDiagnostics(int frame, out string diagnostics) {
            int slot = PositiveMod(frame, DIAGNOSTIC_BUFFER_SIZE);
            if (_simulationDiagnosticFrameAtSlot[slot] == frame) {
                diagnostics = _simulationDiagnosticBuffer[slot];
                return true;
            }

            diagnostics = string.Empty;
            return false;
        }

        private void StoreSimulationDiagnostics(int frame, MoveData state) {
            StringBuilder sb = new StringBuilder(256);
            sb.AppendLine(!string.IsNullOrWhiteSpace(_currentMovementQueryDiagnostics)
                ? _currentMovementQueryDiagnostics
                : "movement queries: unavailable");
            sb.AppendLine(!string.IsNullOrWhiteSpace(_currentMeleeQueryDiagnostics)
                ? _currentMeleeQueryDiagnostics
                : "melee query: unavailable");

            int slot = PositiveMod(frame, DIAGNOSTIC_BUFFER_SIZE);
            _simulationDiagnosticBuffer[slot] = sb.ToString().TrimEnd();
            _simulationDiagnosticFrameAtSlot[slot] = frame;
        }

        // lastInput keeps the raw input (it seeds prediction of the next tick); every rule reads
        // control, which is the raw input except during and just after hitstun.
        private void ApplyInputToState (ref MoveData state, InputFrame rawInput, InputFrame input) {
            state.lastInput = rawInput;
            
            state.verticalAxis   = input.stickY / 127f;
            state.horizontalAxis = input.stickX / 127f;
            state.wishJump       = input.HasButton(InputFrame.BTN_JUMP);
            bool jumpPressedEdge = input.IsJustPressed(InputFrame.BTN_JUMP);
            bool dashPressedEdge = input.IsJustPressed(InputFrame.BTN_DASH);

            state.wishJumpDown   = jumpPressedEdge && state.lastConsumedJumpPressFrame != input.frame;
            if (state.wishJumpDown)
                state.lastConsumedJumpPressFrame = input.frame;

            state.wishDash       = dashPressedEdge && state.lastConsumedDashPressFrame != input.frame;
            if (state.wishDash)
                state.lastConsumedDashPressFrame = input.frame;

            state.wishMelee      = input.HasButton(InputFrame.BTN_MELEE);
            bool parryPressedEdge = input.IsJustPressed(InputFrame.BTN_BLOCK);
            state.wishParry      = parryPressedEdge &&
                                   state.lastConsumedParryPressFrame != input.frame &&
                                   state.parryCooldownTimer <= 0f;
            state.parryStartedThisFrame = state.wishParry;
            if (state.parryStartedThisFrame)
                state.lastConsumedParryPressFrame = input.frame;
            bool crouchHeld = input.HasButton(InputFrame.BTN_CROUCH);
            state.slideRequested = crouchHeld;
            // crouching is the actual collider stance; Crouch resolves the request.
            
            state.viewAngles = new Vector3(input.LookPitch, input.LookYaw, 0f);

        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="angle"></param>
        /// <param name="from"></param>
        /// <param name="to"></param>
        /// <returns></returns>
        public static float ClampAngle (float angle, float from, float to) {

            if (angle < 0f)
                angle = 360 + angle;

            if (angle > 180f)
                return Mathf.Max (angle, 360 + from);

            return Mathf.Min (angle, to);

        }

        private static float NormalizeSignedAngle(float angle) {
            angle %= 360f;
            if (angle > 180f)
                angle -= 360f;
            return angle;
        }

        private static int PositiveMod(int value, int modulus) {
            int result = value % modulus;
            return result < 0 ? result + modulus : result;
        }


    }

}
