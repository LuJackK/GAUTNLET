using FishNet.Connection;
using FishNet.Managing.Timing;
using FishNet.Object;
using FishNet.Object.Prediction;
using FishNet.Object.Synchronizing;
using FishNet.Transporting;
using Fragsurf.Combat;
using GAUNTLET.Networking;
using GAUNTLET.UI;
using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Fragsurf.Movement {

    public class NetworkedCharacter : NetworkBehaviour {
        [SerializeField] private SurfCharacter _character;
        [SerializeField] private RollbackManager _rollback;
        [SerializeField] private LocalInputCollector _inputCollector;
        [SerializeField] private PlayerAiming _playerAiming;
        [SerializeField] private PlayerMaterialApplicator _materialApplicator;

        [Header("UI/Input Ownership Guard")]
        [SerializeField] private bool _removeEventSystemsFromPlayerHierarchy = true;

        [Header("Camera Ownership")]
        [SerializeField] private bool _enforceCameraOwnershipInvariant = true;

        [Header("Combat/Health")]
        [SerializeField] private int _maxHealth = 3;
        [SerializeField] private float _respawnDelaySeconds = 0f;
        [SerializeField] private bool _combatDebugLogging = true;

        private NetworkedCharacterOwnershipGateController _ownershipGate;
        private NetworkedCharacterCameraOwnershipGuard _cameraOwnershipGuard;
        private NetworkedCharacterPredictionReconcileService _predictionReconcileService;
        private readonly SyncVar<int> _currentHealth = new();
        // Knockback mode: the damage percentage. Server owned and read only by the host at hit
        // time, so it is not part of MoveData. Reset on every spawn.
        private readonly SyncVar<float> _damagePercent = new();
        // Who this player is in the lobby's terms. Set by the server (PlayerSpawnService) at spawn
        // and whenever the lobby changes.
        private readonly SyncVar<int> _team = new(LobbyRules.NoTeam);
        private readonly SyncVar<int> _paletteIndex = new(0);
        private readonly SyncVar<int> _colorIndex = new(-1);
        private InputFrame _lastReplicatedInput;
        private bool _hasLastReplicatedInput;
        private uint _movementEpoch;
        internal uint MovementEpoch => _movementEpoch;
        private bool _hurtboxSubscribed;
        private bool _respawnRoutineRunning;
        private PlayerHealthBillboard _healthBillboard;

        public bool UseFishNetPredictionPipeline => NetworkObject != null && NetworkObject.EnablePrediction;
        public bool IsPureClientProxy => IsClientInitialized && !IsServerInitialized && !DebugHasLocalAuthority;
        public bool DebugHasLocalAuthority => HasLocalAuthority();
        public int RollbackTick => (_rollback != null) ? _rollback.CurrentTick : InputFrame.InvalidFrame;
        public int RollbackCount => (_rollback != null) ? _rollback.RollbackCount : 0;
        public int LastCorrectedTick => (_rollback != null) ? _rollback.LastCorrectedTick : InputFrame.InvalidFrame;
        public int ReconcilePacketsReceived => (_predictionReconcileService != null)
            ? _predictionReconcileService.ReconcilePacketsReceived
            : 0;

        internal SurfCharacter Character => _character;
        internal RollbackManager RollbackManager => _rollback;
        internal PlayerAiming PlayerAiming => _playerAiming;
        internal bool EnforceCameraOwnershipInvariant => _enforceCameraOwnershipInvariant;
        internal bool HasEnabledInputCollector => _inputCollector != null && _inputCollector.enabled;
        internal bool HasResolvedLocalConnection => Owner != null && Owner.IsValid && LocalConnection != null && LocalConnection.IsValid;
        internal TimeManager NetworkTimeManager => TimeManager;
        internal MoveData CurrentMoveData => (_character != null) ? _character.moveData : null;
        internal int CurrentMoveFrame => (_character != null && _character.moveData != null) ? _character.moveData.frame : 0;
        internal Vector3 CurrentPosition => (_character != null && _character.moveData != null) ? _character.moveData.origin : transform.position;
        internal Vector3 CurrentVelocity => (_character != null && _character.moveData != null) ? _character.moveData.velocity : Vector3.zero;
        public int CurrentHealth => _currentHealth.Value;
        public int MaxHealth => Mathf.Max(1, _maxHealth);
        /// <summary>Knockback mode: how far this player's hits launch them. Zero in Health mode.</summary>
        public float DamagePercent => _damagePercent.Value;
        /// <summary>True when hits score percentage and launch (MovementConfig.combat.mode).</summary>
        public bool IsKnockbackMode => _character != null && _character.movementConfig != null &&
                                       _character.movementConfig.combat != null && _character.movementConfig.combat.IsKnockback;
        /// <summary>The player's team, or LobbyRules.NoTeam in a free-for-all.</summary>
        public int Team => _team.Value;
        public int PaletteIndex => _paletteIndex.Value;
        /// <summary>Which colour of the palette this player wears. Negative until the server has said.</summary>
        public int ColorIndex => _colorIndex.Value;

        public event System.Action<int, int, bool> HealthChanged;
        /// <summary>Previous percentage, new percentage, as server.</summary>
        public event System.Action<float, float, bool> DamagePercentChanged;
        /// <summary>Team, palette or colour changed.</summary>
        public event System.Action AppearanceChanged;

        public bool TryRestoreHealth(int amount, string reason = "pickup") {
            if (amount <= 0 || _respawnRoutineRunning)
                return false;

            if (IsClientInitialized && !IsServerInitialized)
                return false;

            int previousHealth = _currentHealth.Value;
            int nextHealth = Mathf.Clamp(previousHealth + amount, 0, MaxHealth);
            if (nextHealth == previousHealth)
                return false;

            if (_combatDebugLogging) {
                int objectId = NetworkObject != null ? ObjectId : 0;
                Debug.Log($"[NetworkedCharacter] Health restored. objectId={objectId}, reason={reason}, amount={amount}, prevHealth={previousHealth}, nextHealth={nextHealth}", this);
            }

            _currentHealth.Value = nextHealth;
            return true;
        }

        private void Awake() {
            if (_character == null)
                _character = GetComponent<SurfCharacter>();
            if (_rollback == null)
                _rollback = GetComponent<RollbackManager>();
            if (_inputCollector == null)
                _inputCollector = GetComponent<LocalInputCollector>();
            if (_playerAiming == null)
                _playerAiming = GetComponentInChildren<PlayerAiming>(true);

            _character?.EnsureRuntimeInitialized();
            if (_inputCollector == null)
                _inputCollector = GetComponent<LocalInputCollector>();
            if (_playerAiming == null)
                _playerAiming = GetComponentInChildren<PlayerAiming>(true);
            EnsurePlayerMaterialApplicator();
            ValidateAuthorityContract();

            _ownershipGate = new NetworkedCharacterOwnershipGateController(this);
            _cameraOwnershipGuard = new NetworkedCharacterCameraOwnershipGuard(this);
            _predictionReconcileService = new NetworkedCharacterPredictionReconcileService(this);
            _currentHealth.OnChange += CurrentHealth_OnChange;
            _damagePercent.OnChange += DamagePercent_OnChange;
            _team.OnChange += Appearance_OnChange;
            _paletteIndex.OnChange += Appearance_OnChange;
            _colorIndex.OnChange += Appearance_OnChange;
            _currentHealth.Value = MaxHealth;

            SetLocalControlEnabledInternal(false, preserveHeldButtons: false);
            SetAimingEnabledInternal(false);
            _hasLastReplicatedInput = false;
            _lastReplicatedInput = default;

            if (_rollback != null && _character != null)
                _rollback.Initialize(_character);

            TrySubscribeToHurtbox();
            EnsureHealthBillboard();
        }

        public override void OnStartNetwork() {
            base.OnStartNetwork();
            _movementEpoch = 0;
            _predictionReconcileService?.ResetSession();

            if (NetworkObject != null && !NetworkObject.EnablePrediction) {
                Debug.LogError("[NetworkedCharacter] FishNet prediction is disabled on this NetworkObject. This controller depends on Replicate/Reconcile for visible multiplayer movement, so remote players will remain frozen unless prediction is enabled or another sync path is added.", this);
            }

            _hasLastReplicatedInput = false;
            _lastReplicatedInput = default;
            _ownershipGate.OnNetworkStart();
            ApplyAppearance();

            if (TimeManager != null) {
                TimeManager.OnTick += TimeManager_OnTick;
                TimeManager.OnPostTick += TimeManager_OnPostTick;
            }

            EnsureHealthBillboard();
        }

        public override void OnStartClient() {
            base.OnStartClient();
            _ownershipGate.OnClientStart();
            ApplyAppearance();
            EnsureHealthBillboard();
        }

        public override void OnStartServer() {
            base.OnStartServer();
            _currentHealth.Value = MaxHealth;
            _damagePercent.Value = 0f;
        }

        public override void OnOwnershipClient(NetworkConnection prevOwner) {
            base.OnOwnershipClient(prevOwner);
            _ownershipGate.OnOwnershipClient();
        }

        public override void OnStopNetwork() {
            base.OnStopNetwork();

            if (TimeManager != null) {
                TimeManager.OnTick -= TimeManager_OnTick;
                TimeManager.OnPostTick -= TimeManager_OnPostTick;
            }

            _hasLastReplicatedInput = false;
            _lastReplicatedInput = default;
            _predictionReconcileService?.ResetSpectatorPresentationBuffer();
            _ownershipGate.OnNetworkStop();
            SetLocalControlEnabledInternal(false, preserveHeldButtons: false);
            SetAimingEnabledInternal(false);
        }

        private void OnDestroy() {
            UnsubscribeFromHurtbox();
            _currentHealth.OnChange -= CurrentHealth_OnChange;
            _damagePercent.OnChange -= DamagePercent_OnChange;
            _team.OnChange -= Appearance_OnChange;
            _paletteIndex.OnChange -= Appearance_OnChange;
            _colorIndex.OnChange -= Appearance_OnChange;
        }

        private void LateUpdate() {
            _predictionReconcileService?.UpdateSpectatorPresentation();
            _cameraOwnershipGuard.LateUpdate();
        }

        private void TimeManager_OnTick() {
            if (!IsClientInitialized && !IsServerInitialized)
                return;

            if (!CanRunPredictionTick()) {
                return;
            }

            RunInputs(CreateReplicateData());
        }

        private void TimeManager_OnPostTick() {
            // Before the reconcile, so a ring-out's respawn goes out in this tick's state. A player
            // out of stocks has just been despawned and has no state to send.
            if (CheckBlastZoneServer())
                return;
            CreateReconcile();
        }

        /// <summary>
        /// Server: a player left the blast zone (both combat modes). Raised before the stock is
        /// taken (<see cref="MatchState"/>) and before the respawn or, on the last stock, the despawn.
        /// </summary>
        public static event System.Action<NetworkedCharacter> RingedOutServer;

        // A player whose position has left the blast zone is out. During a match it costs a stock
        // (MatchState); with stocks left, or outside a match, they respawn like a player at zero
        // health (which in Knockback mode also resets the percentage), and on the last stock the
        // character is despawned. Host only, after the tick: the simulation never reads the zone,
        // and the owner learns of the respawn the usual way (new movement epoch and spawn pose).
        // Runs on every peer's post-tick; returns at once off the server. True when the character
        // was despawned.
        private bool CheckBlastZoneServer() {
            if (!IsServerInitialized || _respawnRoutineRunning || _character == null || !_character.IsSimulationReady)
                return false;
            // Not placed yet: the prefab's own position says nothing about where the player is.
            if (_ownershipGate == null || !_ownershipGate.HasAuthoritativeSpawnPose)
                return false;

            Vector3 position = CurrentPosition;
            if (!BlastZone.IsOut(position))
                return false;

            if (_combatDebugLogging)
                Debug.Log($"[NetworkedCharacter] Server ring-out. objectId={ObjectId}, position={position}, percent={_damagePercent.Value:F1}", this);

            RingedOutServer?.Invoke(this);
            if (!MatchState.Instance.ServerHandleRingOut(this))
                return true;
            StartRespawnRoutineServer();
            return false;
        }

        private NetworkedCharacterReplicateData CreateReplicateData() {
            int tick = (TimeManager != null) ? (int)TimeManager.LocalTick : Mathf.Max(0, CurrentMoveFrame + 1);
            InputFrame input;
            if (DebugHasLocalAuthority && _inputCollector != null) {
                input = _inputCollector.GatherInput(tick);
            } else if (_hasLastReplicatedInput) {
                input = _lastReplicatedInput;
            } else {
                input = InputFrame.Empty(InputFrame.InvalidFrame, ObjectId);
            }

            if (input.characterObjectId <= 0)
                input.characterObjectId = ObjectId;

            if (input.frame < 0 && DebugHasLocalAuthority)
                input.frame = tick;

            // The same bounds the server applies to a remote owner's input (RunInputs), so both
            // sides simulate the same frame. Valid input comes out unchanged.
            if (DebugHasLocalAuthority)
                InputSanitizer.Sanitize(ref input, ObjectId);

            if (!DebugHasLocalAuthority && TryGetLookAngles(out float yaw, out float pitch)) {
                input.lookYaw100 = (short)Mathf.RoundToInt(NormalizeSignedAngle(yaw) * 100f);
                input.lookPitch100 = (short)Mathf.RoundToInt(NormalizeSignedAngle(pitch) * 100f);
            }

            NetcodeTraceRecorder.Record(this, "inputPrepared", tick, input: input,
                hasInput: input.IsValid, reason: DebugHasLocalAuthority ? "sampled" : "cached or absent");
            return new NetworkedCharacterReplicateData(input, _movementEpoch);
        }

        [Replicate]
        private void RunInputs(NetworkedCharacterReplicateData data,
                               ReplicateState state = ReplicateState.Invalid,
                               Channel channel = Channel.Unreliable) {
            if (_predictionReconcileService == null)
                return;

            // A remote client's input, arriving at the server: bring it into range before it is
            // simulated, and count what had to be corrected against the sender. The owner ran the
            // same check before predicting, so valid input is untouched on both sides.
            if (IsServerInitialized && !IsOwner && data.HasInput && state.ContainsCreated()) {
                InputCorrection corrections = InputSanitizer.Sanitize(ref data.Input, ObjectId);
                if (corrections != InputCorrection.None)
                    ServerInputGuard.Report(Owner, corrections, ObjectId);
            }

            float deltaTime = (TimeManager != null) ? (float)TimeManager.TickDelta : Time.fixedDeltaTime;
            _predictionReconcileService.RunReplicate(data,
                                                     state,
                                                     deltaTime,
                                                     ref _lastReplicatedInput,
                                                     ref _hasLastReplicatedInput);
        }

        public override void CreateReconcile() {
            if (!IsServerInitialized || _predictionReconcileService == null)
                return;

            int frame = (TimeManager != null) ? (int)TimeManager.Tick : CurrentMoveFrame;
            NetworkedCharacterReconcileData data = _predictionReconcileService.BuildReconcileData(frame);
            ReconcileState(data);
        }

        [Reconcile]
        private void ReconcileState(NetworkedCharacterReconcileData data, Channel channel = Channel.Unreliable) {
            if (_predictionReconcileService == null)
                return;

            float deltaTime = (TimeManager != null) ? (float)TimeManager.TickDelta : Time.fixedDeltaTime;
            _predictionReconcileService.ApplyReconcile(data, deltaTime);
        }

        public void ApplyAuthoritativeSpawnPoseServer(Vector3 position, Quaternion rotation) {
            if (!IsServerInitialized)
                return;

            // Every spawn and respawn starts a new stock at zero percent.
            _damagePercent.Value = 0f;
            uint epoch = _movementEpoch + 1;
            ApplyAuthoritativeSpawnPoseLocal(position, rotation, epoch);
            ApplyAuthoritativeSpawnPoseObserversRpc(position, rotation, epoch);
        }

        [Server]
        public void SetAppearanceServer(int team, int palette, int colorIndex) {
            if (!IsServerInitialized)
                return;

            _team.Value = team;
            _paletteIndex.Value = palette;
            _colorIndex.Value = colorIndex;
            ApplyAppearance();
        }

        [ObserversRpc]
        private void ApplyAuthoritativeSpawnPoseObserversRpc(Vector3 position, Quaternion rotation, uint epoch) {
            ApplyAuthoritativeSpawnPoseLocal(position, rotation, epoch);
        }

        internal void RefreshOwnershipState() {
            bool enableLocalControl = _ownershipGate != null && _ownershipGate.IsLocalControlReady;
            SetLocalControlEnabledInternal(enableLocalControl, preserveHeldButtons: enableLocalControl);
            SetAimingEnabledInternal(enableLocalControl);
            _cameraOwnershipGuard?.ApplyOwnershipState();
        }

        internal void RemoveEventSystemsFromPlayerHierarchy(string phase) {
            if (!_removeEventSystemsFromPlayerHierarchy)
                return;

            EventSystem[] eventSystems = GetComponentsInChildren<EventSystem>(true);
            for (int i = 0; i < eventSystems.Length; i++) {
                EventSystem eventSystem = eventSystems[i];
                if (eventSystem != null)
                    Destroy(eventSystem);
            }
        }

        internal bool TryGetLookAngles(out float yaw, out float pitch) {
            yaw = transform.eulerAngles.y;
            pitch = 0f;

            // PlayerAiming owns the look angles; the camera transform is presentation only.
            if (_playerAiming != null) {
                yaw = _playerAiming.bodyTransform != null ? _playerAiming.bodyTransform.eulerAngles.y : _playerAiming.Yaw;
                pitch = _playerAiming.Pitch;
            }

            return true;
        }

        internal void GetAuthoritativeLookAngles(out float yaw, out float pitch) {
            yaw = transform.eulerAngles.y;
            pitch = 0f;

            if (_character != null && _character.moveData != null) {
                yaw = _character.moveData.viewAngles.y;
                pitch = _character.moveData.viewAngles.x;
                return;
            }

            TryGetLookAngles(out yaw, out pitch);
        }

        internal void SyncCurrentMoveLook(float yaw, float pitch) {
            if (_character == null || _character.moveData == null)
                return;

            MoveData state = _character.moveData;
            state.viewAngles.y = yaw;
            state.viewAngles.x = pitch;
            _character.moveData = state;
        }

        internal void ApplySpectatorPresentationYawFromCurrentState() {
            if (DebugHasLocalAuthority || _character == null || _character.moveData == null)
                return;

            ApplyBodyYaw(_character.moveData.viewAngles.y);
        }

        internal void ApplySpectatorPresentationState(MoveData state) {
            if (DebugHasLocalAuthority || _character == null || state == null)
                return;

            _character.LoadState(state);
            ApplyLookRotation(state.viewAngles.y, state.viewAngles.x);
        }

        internal void SetLocalControlEnabledInternal(bool shouldEnable, bool preserveHeldButtons) {
            if (_inputCollector == null)
                return;

            if (!shouldEnable || _inputCollector.enabled != shouldEnable)
                _inputCollector.ResetState(preserveHeldButtons);

            _inputCollector.enabled = shouldEnable;
        }

        internal void SetAimingEnabledInternal(bool shouldEnable) {
            if (_playerAiming != null)
                _playerAiming.enabled = shouldEnable;
        }

        private void ValidateAuthorityContract() {
            if (_character == null)
                Debug.LogWarning("[NetworkedCharacter] Missing SurfCharacter.", this);

            if (_rollback == null)
                Debug.LogWarning("[NetworkedCharacter] Missing RollbackManager.", this);

            if (_inputCollector == null)
                Debug.LogWarning("[NetworkedCharacter] Missing LocalInputCollector.", this);

            if (_playerAiming == null)
                return;

            MonoBehaviour[] behaviours = GetComponentsInChildren<MonoBehaviour>(true);
            for (int i = 0; i < behaviours.Length; i++) {
                MonoBehaviour behaviour = behaviours[i];
                if (behaviour != null && behaviour.GetType().Name == "RotateWithCamera") {
                    behaviour.enabled = false;
                    break;
                }
            }
        }

        private void TrySubscribeToHurtbox() {
            if (_hurtboxSubscribed || _character == null || _character.playerHurtboxComponent == null)
                return;

            _character.playerHurtboxComponent.OnTakeHit += PlayerHurtboxComponent_OnTakeHit;
            _hurtboxSubscribed = true;
        }

        private void UnsubscribeFromHurtbox() {
            if (!_hurtboxSubscribed || _character == null || _character.playerHurtboxComponent == null)
                return;

            _character.playerHurtboxComponent.OnTakeHit -= PlayerHurtboxComponent_OnTakeHit;
            _hurtboxSubscribed = false;
        }

        private void EnsureHealthBillboard() {
            if (_healthBillboard == null)
                _healthBillboard = GetComponent<PlayerHealthBillboard>();

            if (_healthBillboard == null)
                _healthBillboard = gameObject.AddComponent<PlayerHealthBillboard>();

            _healthBillboard.Initialize(this, _character);
        }

        private void CurrentHealth_OnChange(int prev, int next, bool asServer) {
            HealthChanged?.Invoke(prev, next, asServer);
        }

        private void DamagePercent_OnChange(float prev, float next, bool asServer) {
            DamagePercentChanged?.Invoke(prev, next, asServer);
        }

        private void Appearance_OnChange(int prev, int next, bool asServer) {
            ApplyAppearance();
        }

        private void ApplyAppearance() {
            if (_colorIndex.Value >= 0) {
                EnsurePlayerMaterialApplicator();
                if (_materialApplicator != null)
                    _materialApplicator.SetAppearance(_paletteIndex.Value, _colorIndex.Value);
            }

            AppearanceChanged?.Invoke();
        }

        private void EnsurePlayerMaterialApplicator() {
            if (_materialApplicator == null)
                _materialApplicator = GetComponent<PlayerMaterialApplicator>();

            if (_materialApplicator == null)
                _materialApplicator = GetComponentInChildren<PlayerMaterialApplicator>(true);

            if (_materialApplicator == null)
                _materialApplicator = gameObject.AddComponent<PlayerMaterialApplicator>();
        }

        private void PlayerHurtboxComponent_OnTakeHit(Hitbox hitbox) {
            if (!IsServerInitialized || _respawnRoutineRunning)
                return;

            NetworkedCharacter attacker = ResolveHitboxOwner(hitbox);
            if (IsTeamMate(attacker)) {
                if (_combatDebugLogging)
                    Debug.Log($"[NetworkedCharacter] Server ignored a hit from a team-mate. defenderObjectId={ObjectId}, attackerObjectId={attacker.ObjectId}, team={_team.Value}", this);
                return;
            }

            // Only the punch carries the pickup buffs; blasts (rocket, slam) never do.
            SurfCharacter puncher = attacker != null && attacker != this && attacker._character != null &&
                                    hitbox == attacker._character.meleeHitbox ? attacker._character : null;

            if (_character != null && _character.IsParrying && puncher != null && puncher.PunchBreaksParry) {
                _character.BreakParry();
                if (_combatDebugLogging)
                    Debug.Log($"[NetworkedCharacter] Server parry broken. defenderObjectId={ObjectId}, attackerObjectId={attacker.ObjectId}", this);
            }

            if (_character != null && _character.IsParrying) {
                _character.MarkParrySuccess();

                if (attacker != null && attacker != this) {
                    if (attacker._character != null)
                        attacker._character.MarkGotParried();

                    if (_combatDebugLogging) {
                        string attackerId = hitbox != null ? hitbox.definition.id : "<null>";
                        Debug.Log($"[NetworkedCharacter] Server parry reflected damage. defenderObjectId={ObjectId}, attackerObjectId={attacker.ObjectId}, attackerHitboxId={attackerId}", this);
                    }

                    attacker.ApplyDamageFromHitboxServer(hitbox, "parry-reflect", reflectedBy: this);
                    return;
                }

                if (_combatDebugLogging)
                    Debug.LogWarning($"[NetworkedCharacter] Parry blocked damage but no valid attacker was resolved. defenderObjectId={ObjectId}", this);
                return;
            }

            ApplyDamageFromHitboxServer(hitbox, "direct-hit", puncher != null && puncher.PunchPiercesShield);
        }

        [Server]
        private void ApplyDamageFromHitboxServer(Hitbox hitbox, string reason, bool ignoreShield = false,
                                                 NetworkedCharacter reflectedBy = null) {
            if (!IsServerInitialized || _respawnRoutineRunning)
                return;

            // A shield takes the hit instead, reflected parry damage included.
            if (!ignoreShield && _character != null && _character.TryAbsorbHitWithShield()) {
                if (_combatDebugLogging)
                    Debug.Log($"[NetworkedCharacter] Server shield absorbed a hit. objectId={ObjectId}, reason={reason}", this);
                return;
            }

            if (IsKnockbackMode) {
                ApplyKnockbackHitServer(hitbox, reason, reflectedBy);
                return;
            }

            int damage = ResolveDamage(hitbox);
            int nextHealth = Mathf.Max(0, _currentHealth.Value - damage);
            if (_combatDebugLogging) {
                string attackerId = hitbox != null ? hitbox.definition.id : "<null>";
                Debug.Log($"[NetworkedCharacter] Server damage received. objectId={ObjectId}, attackerHitboxId={attackerId}, reason={reason}, damage={damage}, prevHealth={_currentHealth.Value}, nextHealth={nextHealth}", this);
            }
            _currentHealth.Value = nextHealth;

            if (nextHealth <= 0)
                StartRespawnRoutineServer();
        }

        // Knockback mode: the hit adds its percentage, then launches this player with the new
        // percentage (KnockbackMath). The launch replaces the player's velocity, so a hit sends
        // them the same way whatever they were doing. Health is not touched and nothing respawns.
        // Host only; the owner learns of the launch from the next reconcile.
        [Server]
        private void ApplyKnockbackHitServer(Hitbox hitbox, string reason, NetworkedCharacter reflectedBy) {
            if (hitbox == null || _character == null)
                return;

            HitboxDefinition definition = hitbox.definition;
            CombatConfig combat = _character.movementConfig.combat;
            float previous = _damagePercent.Value;
            float percent = KnockbackMath.AddPercent(previous, definition.percent);
            _damagePercent.Value = percent;

            // The hit's own direction, except for a parried hit, which throws the attacker away
            // from the player who parried it.
            Vector3 direction = hitbox.launchDirection;
            float scale = Mathf.Max(0f, hitbox.launchScale);
            if (reflectedBy != null && reflectedBy._character != null && reflectedBy._character.moveData != null) {
                direction = KnockbackMath.Lifted(CurrentPosition - reflectedBy.CurrentPosition, combat.parryReflectAngle);
                scale *= Mathf.Max(0f, combat.parryReflectMultiplier);
            }

            Vector3 launch = LaunchServer(percent, definition.launchBase, definition.launchScaling, direction, scale,
                                          definition.id ?? reason, out int hitlagTicks);

            // Hitlag: a punch holds the puncher too; a parried punch holds the player who parried.
            // Rockets and slams do not hold whoever fired them.
            NetworkedCharacter holder = reflectedBy;
            if (holder == null) {
                NetworkedCharacter attacker = ResolveHitboxOwner(hitbox);
                if (attacker != null && attacker != this && attacker._character != null &&
                    hitbox == attacker._character.meleeHitbox)
                    holder = attacker;
            }
            if (hitlagTicks > 0 && holder != null && holder != this && holder._character != null)
                holder._character.ApplyAttackerHitlag(hitlagTicks);

            if (_combatDebugLogging) {
                string attackerId = definition.id ?? "<null>";
                Debug.Log($"[NetworkedCharacter] Server knockback hit. objectId={ObjectId}, attackerHitboxId={attackerId}, reason={reason}, percent={previous:F1}->{percent:F1}, launch={launch} ({launch.magnitude:F1} m/s)", this);
            }
        }

        // The one place a Knockback-mode launch is applied: a hit, or a gym test pad. The launch
        // and its hitstun (SurfCharacter.ReceiveLaunch) change MoveData together, so the owner
        // gets both from the next reconcile. Tells the owner what it was (LaunchedLocally), for
        // the gym's launch readout.
        [Server]
        private Vector3 LaunchServer(float percent, float launchBase, float launchScaling, Vector3 direction, float scale, string source) {
            return LaunchServer(percent, launchBase, launchScaling, direction, scale, source, out _);
        }

        [Server]
        private Vector3 LaunchServer(float percent, float launchBase, float launchScaling, Vector3 direction, float scale, string source, out int hitlagTicks) {
            CombatConfig combat = _character.movementConfig.combat;
            Vector3 launch = KnockbackMath.Launch(percent, launchBase, launchScaling, direction, combat.weight) * scale;
            float tickDelta = TimeManager != null ? (float)TimeManager.TickDelta : Time.fixedDeltaTime;
            int hitstunTicks = _character.ReceiveLaunch(launch, tickDelta, out hitlagTicks);
            if (Owner != null && Owner.IsValid)
                LaunchedTargetRpc(Owner, launch, percent, hitstunTicks * tickDelta, source ?? string.Empty);
            if (_combatDebugLogging)
                Debug.Log($"[NetworkedCharacter] Server launch. objectId={ObjectId}, source={source}, speed={launch.magnitude:F1} m/s, hitlag={hitlagTicks} ticks, hitstun={hitstunTicks} ticks ({hitstunTicks * tickDelta:F2} s)", this);
            return launch;
        }

        /// <summary>Owner side: this player was just launched (velocity change, percentage it was computed with, hitstun seconds, source).</summary>
        public event System.Action<Vector3, float, float, string> LaunchedLocally;

        [TargetRpc]
        private void LaunchedTargetRpc(NetworkConnection connection, Vector3 launch, float percent, float hitstunSeconds, string source) {
            LaunchedLocally?.Invoke(launch, percent, hitstunSeconds, source);
        }

        /// <summary>Gym and test tools: sets this player's percentage. Server only, Knockback mode only.</summary>
        [Server]
        public void SetDamagePercentServer(float percent) {
            if (IsServerInitialized && IsKnockbackMode)
                _damagePercent.Value = KnockbackMath.AddPercent(0f, percent);
        }

        /// <summary>
        /// Gym test pads: launches this player as if hit by <paramref name="launchBase"/> and
        /// <paramref name="launchScaling"/> at <paramref name="percent"/>, through the same path as
        /// a real hit, and leaves the percentage at that value. Server only, Knockback mode only.
        /// </summary>
        [Server]
        public bool TestLaunchServer(float percent, float launchBase, float launchScaling, Vector3 direction, float scale, string source) {
            if (!IsServerInitialized || !IsKnockbackMode || _respawnRoutineRunning || _character == null)
                return false;
            SetDamagePercentServer(percent);
            LaunchServer(_damagePercent.Value, launchBase, launchScaling, direction, scale, source);
            return true;
        }

        /// <summary>
        /// A hit from the world, not a player (a drop crate landing on someone). A shield takes it;
        /// a parry does not. Knockback mode: adds <paramref name="percent"/> and launches through
        /// the same path as a real hit. Health mode: takes <paramref name="damage"/> and launches as at 0%. Server only.
        /// </summary>
        [Server]
        public bool WorldHitServer(float percent, int damage, float launchBase, float launchScaling, Vector3 direction, string source) {
            if (!IsServerInitialized || _respawnRoutineRunning || _character == null)
                return false;

            if (_character.TryAbsorbHitWithShield())
                return true;

            if (IsKnockbackMode) {
                _damagePercent.Value = KnockbackMath.AddPercent(_damagePercent.Value, percent);
                LaunchServer(_damagePercent.Value, launchBase, launchScaling, direction, 1f, source);
                return true;
            }

            int nextHealth = Mathf.Max(0, _currentHealth.Value - Mathf.Max(0, damage));
            _currentHealth.Value = nextHealth;
            if (nextHealth <= 0) {
                StartRespawnRoutineServer();
                return true;
            }

            // Health mode has no percentage, so the throw is the launch at 0%.
            LaunchServer(0f, launchBase, launchScaling, direction, 1f, source);
            return true;
        }

        /// <summary>
        /// Objectives: this player is guarding something <paramref name="attacker"/> just punched.
        /// If this player is parrying, the punch is parried as if it had hit them: the attacker
        /// takes the reflect (launched away from this player in Knockback mode). A parry-breaking
        /// punch ends the parry instead and goes through. Team-mates do not block each other.
        /// True when the punch was parried. Server only.
        /// </summary>
        [Server]
        public bool TryParryPunchForObjectiveServer(NetworkedCharacter attacker) {
            if (!IsServerInitialized || _respawnRoutineRunning || _character == null || !_character.IsParrying)
                return false;
            if (attacker == null || attacker == this || attacker._character == null || IsTeamMate(attacker))
                return false;

            if (attacker._character.PunchBreaksParry) {
                _character.BreakParry();
                return false;
            }

            _character.MarkParrySuccess();
            attacker._character.MarkGotParried();
            attacker.ApplyDamageFromHitboxServer(attacker._character.meleeHitbox, "objective-parry-reflect", reflectedBy: this);
            return true;
        }

        // Same team in a team game. A team-mate's hit does nothing.
        private bool IsTeamMate(NetworkedCharacter other) {
            if (other == null || other == this || _team.Value < 0 || other._team.Value != _team.Value)
                return false;
            return Lobby.TryGetInstance(out Lobby lobby) && LobbyRules.TeamsEnabled(lobby.Settings.teamCount);
        }

        private static NetworkedCharacter ResolveHitboxOwner(Hitbox hitbox) {
            return hitbox != null ? hitbox.GetComponentInParent<NetworkedCharacter>() : null;
        }

        private int ResolveDamage(Hitbox hitbox) {
            if (hitbox == null)
                return 1;

            return Mathf.Max(1, Mathf.RoundToInt(hitbox.definition.damage));
        }

        [Server]
        private void StartRespawnRoutineServer() {
            if (_respawnRoutineRunning)
                return;

            _respawnRoutineRunning = true;
            if (_respawnDelaySeconds <= 0f) {
                RespawnNowServer();
                return;
            }

            StartCoroutine(RespawnRoutineServer());
        }

        [Server]
        private IEnumerator RespawnRoutineServer() {
            if (_respawnDelaySeconds > 0f)
                yield return new WaitForSeconds(_respawnDelaySeconds);

            RespawnNowServer();
        }

        [Server]
        private void RespawnNowServer() {
            if (_combatDebugLogging)
                Debug.Log($"[NetworkedCharacter] Respawn triggered. objectId={ObjectId}, resetting health to {MaxHealth}.", this);

            _currentHealth.Value = MaxHealth;

            if (!PlayerSpawnService.TryGetInstance(out PlayerSpawnService spawnService) ||
                !spawnService.TryRespawnPlayer(this)) {
                Debug.LogWarning("[NetworkedCharacter] Respawn requested but PlayerSpawnService was unavailable. Falling back to current position reset.", this);
                ApplyAuthoritativeSpawnPoseServer(transform.position, transform.rotation);
            }

            _respawnRoutineRunning = false;
        }

        internal bool AcceptMovementEpoch(uint epoch) {
            if (epoch < _movementEpoch)
                return false;
            if (epoch > _movementEpoch) {
                _movementEpoch = epoch;
                _hasLastReplicatedInput = false;
                _lastReplicatedInput = InputFrame.Empty();
                _predictionReconcileService?.ResetSpectatorPresentationBuffer();
                if (_rollback != null && _character != null)
                    _rollback.Initialize(_character, recordInitialState: false);
                _inputCollector?.ResetState(preserveHeldButtons: true);
            }
            return true;
        }

        internal void OnReconciledSpawn(MoveData state) {
            ApplyLookRotation(state.viewAngles.y, state.viewAngles.x);
            _ownershipGate.OnAuthoritativeSpawnPoseApplied();
        }

        private void ApplyAuthoritativeSpawnPoseLocal(Vector3 position, Quaternion rotation, uint epoch) {
            // A newer reconcile may arrive before this RPC. Never teleport back
            // over that snapshot or accept a previous life's spawn message.
            if (epoch <= _movementEpoch)
                return;
            AcceptMovementEpoch(epoch);
            ClearReplicateCache();
            transform.SetPositionAndRotation(position, rotation);

            float yaw = rotation.eulerAngles.y;
            // A respawn turns the player to the spawn yaw but keeps where they were looking vertically.
            float pitch = _playerAiming != null ? _playerAiming.Pitch : 0f;

            if (_character != null) {
                MoveData state = _character.BuildRespawnState(position, yaw, 0f);
                _character.LoadState(state);
                _rollback?.Initialize(_character);
            }

            ApplyLookRotation(yaw, pitch);
            _predictionReconcileService?.ResetSpectatorPresentationBuffer();
            _ownershipGate.OnAuthoritativeSpawnPoseApplied();
        }

        private void ApplyLookRotation(float yaw, float pitch) {
            // Goes through PlayerAiming so its angles, the body yaw and the camera all agree.
            if (_playerAiming != null && _playerAiming.bodyTransform != null) {
                _playerAiming.SetLook(yaw, pitch);
                return;
            }

            ApplyBodyYaw(yaw);
        }

        private void ApplyBodyYaw(float yaw) {
            if (_playerAiming != null && _playerAiming.bodyTransform != null) {
                _playerAiming.SetLook(yaw, _playerAiming.Pitch);
                return;
            }

            Vector3 bodyEuler = transform.eulerAngles;
            bodyEuler.y = yaw;
            transform.eulerAngles = bodyEuler;
        }

        private bool HasLocalAuthority() {
            if (!IsOwner)
                return false;

            bool ownerValid = Owner != null && Owner.IsValid;
            bool localConnectionValid = LocalConnection != null && LocalConnection.IsValid;
            if (!ownerValid || !localConnectionValid)
                return true;

            return Owner.ClientId == LocalConnection.ClientId;
        }

        private bool CanRunPredictionTick() {
            if (_character == null) {
                return false;
            }

            _character.EnsureRuntimeInitialized();
            if (!_character.IsSimulationReady) {
                return false;
            }

            bool isAuthoritativeServerProxy = IsServerInitialized && !DebugHasLocalAuthority;
            if (_ownershipGate != null && !_ownershipGate.HasAuthoritativeSpawnPose && !isAuthoritativeServerProxy) {
                return false;
            }

            if (DebugHasLocalAuthority && _ownershipGate != null && !_ownershipGate.IsLocalControlReady) {
                return false;
            }

            if (IsPureClientProxy)
                return false;

            return true;
        }

        private static float NormalizeSignedAngle(float angle) {
            angle %= 360f;
            if (angle > 180f)
                angle -= 360f;
            if (angle < -180f)
                angle += 360f;
            return angle;
        }
    }
}
