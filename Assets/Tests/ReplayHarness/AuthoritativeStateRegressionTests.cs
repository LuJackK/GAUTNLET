using System.Reflection;
using Fragsurf.Movement;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Fragsurf.ReplayHarness {

    public class AuthoritativeStateRegressionTests {
        private GameObject _networkManager;

        [SetUp]
        public void SetUpNetworkRuntime() {
            _networkManager = new GameObject("RegressionNetworkManager");
            _networkManager.SetActive(false);
            // FishNet's editor OnValidate runs during AddComponent, before a runtime
            // fixture can assign its prefab collection. Awake runs after assignment.
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("^SpawnablePrefabs is null on RegressionNetworkManager\\."));
            var manager = _networkManager.AddComponent<FishNet.Managing.NetworkManager>();
            manager.SpawnablePrefabs = ScriptableObject.CreateInstance<FishNet.Managing.Object.SinglePrefabObjects>();
            _networkManager.SetActive(true);
        }

        [TearDown]
        public void TearDownNetworkRuntime() {
            if (_networkManager != null) {
                var prefabs = _networkManager.GetComponent<FishNet.Managing.NetworkManager>().SpawnablePrefabs;
                Object.DestroyImmediate(_networkManager);
                Object.DestroyImmediate(prefabs);
            }
        }
        private const BindingFlags NonPublicInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        private const BindingFlags PublicInstance = BindingFlags.Instance | BindingFlags.Public;

        [Test]
        public void BuildAndApplyReconcile_PreservesReplayCriticalMoveState() {
            GameObject root = new GameObject("AuthoritativeStateRoundTrip");
            root.SetActive(false);
            try {
                GameObject body = new GameObject("Body");
                body.transform.SetParent(root.transform, worldPositionStays: false);
                body.transform.localPosition = Vector3.zero;

                GameObject view = new GameObject("View");
                view.transform.SetParent(body.transform, worldPositionStays: false);
                view.transform.localPosition = new Vector3(0f, 0.9f, 0f);

                PlayerAiming aiming = view.AddComponent<PlayerAiming>();
                aiming.bodyTransform = body.transform;
                aiming.enabled = false;

                SurfCharacter character = root.AddComponent<SurfCharacter>();
                character.viewTransform = view.transform;
                character.playerRotationTransform = body.transform;
                RollbackManager rollback = root.AddComponent<RollbackManager>();
                root.AddComponent<FishNet.Object.NetworkObject>();
                NetworkedCharacter networkedCharacter = root.AddComponent<NetworkedCharacter>();

                FishNet.Managing.Object.ManagedObjects.InitializePrefab(root.GetComponent<FishNet.Object.NetworkObject>(), 0);
                root.SetActive(true);

                rollback.Initialize(character);

                MoveData source = new MoveData {
                    frame = 41,
                    origin = new Vector3(3.25f, 1.5f, -2.75f),
                    velocity = new Vector3(6.5f, -1.25f, 9.75f),
                    viewAngles = new Vector3(-12.5f, 123.25f, 0f),
                    stamina = 1.75f,
                    staminaRegenTimer = 0.3f,
                    dashTimer = 0.2f,
                    currentDashDuration = 0.25f,
                    dashCooldownTimer = 0.9f,
                    isDashing = true,
                    canAirDash = false,
                    jumpCount = 2,
                    jumpTimer = 0.4f,
                    grounded = true,
                    jumping = true,
                    moveType = MoveType.HeavyMelee,
                    verticalAxis = 0.8f,
                    horizontalAxis = -0.35f,
                    surfaceFriction = 0.65f,
                    gravityFactor = 1.1f,
                    walkFactor = 0.9f,
                    crouching = true,
                    crouchLerp = 0.85f,
                    renderCrouchLerp = 0.8f,
                    sliding = true,
                    wasSliding = true,
                    slideSpeedCurrent = 11.5f,
                    slideDirection = new Vector3(0.6f, 0f, 0.8f),
                    slideDelay = 0.45f,
                    meleeState = MoveData.MeleeState.Lunging,
                    meleeTimer = 0.15f,
                    meleeCooldownTimer = 0.8f,
                    meleeHoldTimer = 0.55f,
                    hasHitTarget = true,
                    meleeHitResolved = true,
                    meleeHitTargetObjectId = 1337,
                    meleeHitResolveTick = 40,
                    isParrying = true,
                    parryTimer = 0.25f,
                    parryCooldownTimer = 1.1f,
                    parryStartedThisFrame = true,
                    parrySuccessThisFrame = true,
                    lastConsumedJumpPressFrame = 37,
                    lastConsumedDashPressFrame = 39,
                    lastConsumedParryPressFrame = 41,
                    hitstunTicks = 23,
                    hitstunBufferedPresses = InputFrame.BTN_JUMP | InputFrame.BTN_DASH,
                    hitstunHeldLock = InputFrame.BTN_MELEE
                };

                character.moveData = source.Clone();

                object reconcileService = GetPredictionReconcileService(networkedCharacter);
                Assert.NotNull(reconcileService, "Expected prediction reconcile service to be created by NetworkedCharacter.");

                object reconcileData = InvokeInstanceMethod(reconcileService, "BuildReconcileData", source.frame);
                Assert.NotNull(reconcileData, "Expected BuildReconcileData to return data.");

                character.moveData = new MoveData {
                    frame = 5,
                    origin = Vector3.zero,
                    velocity = Vector3.zero
                };

                InvokeInstanceMethod(reconcileService, "ApplyReconcile", reconcileData, 1f / 60f);

                MoveData restored = character.moveData;
                Assert.NotNull(restored);
                AssertReplayCriticalStateEqual(source, restored);
                Assert.That(Mathf.Abs(Mathf.DeltaAngle(source.viewAngles.y, body.transform.eulerAngles.y)), Is.LessThan(0.0001f));
            } finally {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void LoadState_ReappliesCrouchColliderShape() {
            SurfCharacter character = CreatePlainCharacter(out GameObject root);
            try {
                BoxCollider boxCollider = character.collider as BoxCollider;
                Assert.NotNull(boxCollider, "The character should use a box collider.");

                float defaultHeight = character.moveData.defaultHeight;
                float crouchedHeight = defaultHeight * character.moveData.crouchingHeight;
                Assert.Less(crouchedHeight, defaultHeight);

                MoveData crouched = character.moveData.Clone();
                crouched.crouching = true;
                crouched.crouchLerp = 1f;
                crouched.renderCrouchLerp = 1f;
                character.LoadState(crouched);
                Assert.That(boxCollider.size.y, Is.EqualTo(crouchedHeight).Within(0.0001f));

                MoveData standing = crouched.Clone();
                standing.crouching = false;
                standing.crouchLerp = 0f;
                standing.renderCrouchLerp = 0f;
                character.LoadState(standing);
                Assert.That(boxCollider.size.y, Is.EqualTo(defaultHeight).Within(0.0001f));
            } finally {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void MeleeReplay_DoesNotResolveAgainstLiveTargetsOrRepeatDamage() {
            SurfCharacter character = CreatePlainCharacter(out GameObject root);
            GameObject target = new GameObject("LiveTarget");
            try {
                GameObject hitboxObject = new GameObject("ReplayMeleeHitbox");
                hitboxObject.transform.SetParent(character.transform, false);
                var hitbox = hitboxObject.AddComponent<Fragsurf.Combat.Hitbox>();
                hitbox.definition = new HitboxDefinition { shape = ShapeType.Sphere, radius = 3f };
                hitbox.targetLayer = 1;
                character.meleeHitbox = hitbox;

                target.transform.position = character.moveData.origin + Vector3.forward;
                target.AddComponent<BoxCollider>().isTrigger = true;
                var hurtbox = target.AddComponent<Fragsurf.Combat.Hurtbox>();
                int damageEvents = 0;
                hurtbox.OnTakeHit += _ => damageEvents++;
                Physics.SyncTransforms();

                MoveData initial = character.moveData.Clone();
                initial.moveType = MoveType.HeavyMelee;
                initial.meleeState = MoveData.MeleeState.Lunging;
                initial.velocity = Vector3.forward * 15f;
                Assert.AreSame(hurtbox, hitbox.CheckHit(initial.origin, initial));
                InputFrame input = InputFrame.Create(10, 1, 0, 0, 0, 0, 0f, 0f);
                MoveData replayed = character.SimulationTick(initial.Clone(), input, 1f / 60f, false);
                Assert.AreSame(replayed, character.moveData, "Simulation must mutate the supplied snapshot.");
                Assert.IsFalse(replayed.hasHitTarget);
                Assert.Greater(replayed.velocity.z, 0f);
                Assert.Zero(damageEvents);

                MoveData authoritative = character.SimulationTick(initial.Clone(), input, 1f / 60f, true);
                Assert.IsTrue(authoritative.meleeHitResolved);
                Assert.AreEqual(1, damageEvents);
                character.SimulationTick(authoritative.Clone(), InputFrame.Create(11, 1, 0, 0, 0, 0, 0f, 0f), 1f / 60f, false);
                Assert.AreEqual(1, damageEvents);
            } finally {
                Object.DestroyImmediate(target);
                Object.DestroyImmediate(root);
            }
        }

        // A character with no network components, in the air away from other test geometry.
        // Without a NetworkedCharacter it resolves melee hits itself, like the server does.
        private static SurfCharacter CreatePlainCharacter(out GameObject root) {
            root = new GameObject("PlainCharacter");
            root.SetActive(false);
            root.transform.position = new Vector3(0f, 200f, 0f);
            GameObject view = new GameObject("View");
            view.transform.SetParent(root.transform, false);
            PlayerAiming aiming = view.AddComponent<PlayerAiming>();
            aiming.bodyTransform = view.transform;
            aiming.enabled = false;
            SurfCharacter character = root.AddComponent<SurfCharacter>();
            character.viewTransform = view.transform;
            character.playerRotationTransform = view.transform;
            root.SetActive(true);
            // No Update loop: the test drives ticks itself.
            character.enabled = false;
            return character;
        }

        private static object GetPredictionReconcileService(NetworkedCharacter networkedCharacter) {
            FieldInfo field = typeof(NetworkedCharacter).GetField("_predictionReconcileService", NonPublicInstance);
            Assert.NotNull(field, "Expected NetworkedCharacter to keep a private prediction reconcile service field.");
            return field.GetValue(networkedCharacter);
        }

        private static object InvokeInstanceMethod(object target, string methodName, params object[] args) {
            Assert.NotNull(target);
            MethodInfo method = target.GetType().GetMethod(methodName, PublicInstance | NonPublicInstance);
            Assert.NotNull(method, $"Expected method '{methodName}' on {target.GetType().Name}.");
            return method.Invoke(target, args);
        }

        private static void AssertReplayCriticalStateEqual(MoveData expected, MoveData actual) {
            Assert.AreEqual(expected.frame, actual.frame);
            AssertVector3Equal(expected.origin, actual.origin);
            AssertVector3Equal(expected.velocity, actual.velocity);
            AssertVector3Equal(expected.viewAngles, actual.viewAngles);
            Assert.AreEqual(expected.stamina, actual.stamina);
            Assert.AreEqual(expected.staminaRegenTimer, actual.staminaRegenTimer);
            Assert.AreEqual(expected.dashTimer, actual.dashTimer);
            Assert.AreEqual(expected.currentDashDuration, actual.currentDashDuration);
            Assert.AreEqual(expected.dashCooldownTimer, actual.dashCooldownTimer);
            Assert.AreEqual(expected.isDashing, actual.isDashing);
            Assert.AreEqual(expected.canAirDash, actual.canAirDash);
            Assert.AreEqual(expected.jumpCount, actual.jumpCount);
            Assert.AreEqual(expected.jumpTimer, actual.jumpTimer);
            Assert.AreEqual(expected.grounded, actual.grounded);
            Assert.AreEqual(expected.jumping, actual.jumping);
            Assert.AreEqual(expected.moveType, actual.moveType);
            Assert.AreEqual(expected.verticalAxis, actual.verticalAxis);
            Assert.AreEqual(expected.horizontalAxis, actual.horizontalAxis);
            Assert.AreEqual(expected.surfaceFriction, actual.surfaceFriction);
            Assert.AreEqual(expected.gravityFactor, actual.gravityFactor);
            Assert.AreEqual(expected.walkFactor, actual.walkFactor);
            Assert.AreEqual(expected.crouching, actual.crouching);
            Assert.AreEqual(expected.crouchLerp, actual.crouchLerp);
            Assert.AreEqual(expected.renderCrouchLerp, actual.renderCrouchLerp);
            Assert.AreEqual(expected.sliding, actual.sliding);
            Assert.AreEqual(expected.wasSliding, actual.wasSliding);
            Assert.AreEqual(expected.slideSpeedCurrent, actual.slideSpeedCurrent);
            AssertVector3Equal(expected.slideDirection, actual.slideDirection);
            Assert.AreEqual(expected.slideDelay, actual.slideDelay);
            Assert.AreEqual(expected.meleeState, actual.meleeState);
            Assert.AreEqual(expected.meleeTimer, actual.meleeTimer);
            Assert.AreEqual(expected.meleeCooldownTimer, actual.meleeCooldownTimer);
            Assert.AreEqual(expected.meleeHoldTimer, actual.meleeHoldTimer);
            Assert.AreEqual(expected.hasHitTarget, actual.hasHitTarget);
            Assert.AreEqual(expected.meleeHitResolved, actual.meleeHitResolved);
            Assert.AreEqual(expected.meleeHitTargetObjectId, actual.meleeHitTargetObjectId);
            Assert.AreEqual(expected.meleeHitResolveTick, actual.meleeHitResolveTick);
            Assert.AreEqual(expected.isParrying, actual.isParrying);
            Assert.AreEqual(expected.parryTimer, actual.parryTimer);
            Assert.AreEqual(expected.parryCooldownTimer, actual.parryCooldownTimer);
            Assert.AreEqual(expected.parryStartedThisFrame, actual.parryStartedThisFrame);
            Assert.AreEqual(expected.parrySuccessThisFrame, actual.parrySuccessThisFrame);
            Assert.AreEqual(expected.lastConsumedJumpPressFrame, actual.lastConsumedJumpPressFrame);
            Assert.AreEqual(expected.lastConsumedDashPressFrame, actual.lastConsumedDashPressFrame);
            Assert.AreEqual(expected.lastConsumedParryPressFrame, actual.lastConsumedParryPressFrame);
            Assert.AreEqual(expected.hitstunTicks, actual.hitstunTicks, "hitstun must be in the reconcile payload");
            Assert.AreEqual(expected.hitstunBufferedPresses, actual.hitstunBufferedPresses);
            Assert.AreEqual(expected.hitstunHeldLock, actual.hitstunHeldLock);
        }

        private static void AssertVector3Equal(Vector3 expected, Vector3 actual) {
            Assert.That(actual.x, Is.EqualTo(expected.x).Within(0.0001f));
            Assert.That(actual.y, Is.EqualTo(expected.y).Within(0.0001f));
            Assert.That(actual.z, Is.EqualTo(expected.z).Within(0.0001f));
        }
    }
}
