using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using FishNet.Managing;
using Fragsurf.Movement;
using GAUNTLET.Rollback;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.Animations;
#endif

namespace Fragsurf.ReplayHarness {

    /// <summary>
    /// Contract bridges for MoveData: wire serialization, reconcile completeness, trace bit-preservation,
    /// snapshot restore determinism, and Player.prefab bindings.
    /// </summary>
    public class StateBridgeTests {
        private TestHarness _h;

        // Value fields of MoveData that are intentionally NOT carried in NetworkedCharacterReconcileData:
        // per-tick inputs rebuilt from InputFrame, startup-immutable shell fields, and presentation-only flags.
        private static readonly HashSet<string> NonReconciledMoveDataFields = new HashSet<string> {
            nameof(MoveData.viewTransformDefaultLocalPos),
            nameof(MoveData.slopeLimit),
            nameof(MoveData.wishJump),
            nameof(MoveData.wishJumpDown),
            nameof(MoveData.wishDash),
            nameof(MoveData.slideRequested),
            nameof(MoveData.wishMelee),
            nameof(MoveData.wishParry),
            nameof(MoveData.meleeMinChargeReachedThisFrame),
            nameof(MoveData.meleeCooldownReadyThisFrame),
            nameof(MoveData.gotParriedThisFrame),
            nameof(MoveData.parryCooldownReadyThisFrame),
        };

        [SetUp]
        public void SetUp() => _h = new TestHarness();

        [TearDown]
        public void TearDown() => _h.DisposeImmediate();

        [Test]
        public void MoveData_WireSerializerAndTraceState_CoverEveryValueFieldAndPreserveBits() {
            string[] moveFields = typeof(MoveData).GetFields(BindingFlags.Public | BindingFlags.Instance)
                .Where(f => !typeof(UnityEngine.Object).IsAssignableFrom(f.FieldType))
                .Select(f => f.Name)
                .ToArray();

            CollectionAssert.AreEquivalent(moveFields, WorldMovementSerializer.Fields,
                "Update WorldMovementSerializer when adding or removing MoveData fields.");
            CollectionAssert.AreEquivalent(WorldMovementSerializer.Fields,
                typeof(TraceMovementState).GetFields(BindingFlags.Public | BindingFlags.Instance).Select(f => f.Name),
                "Update TraceMovementState when adding or removing MoveData fields.");

            MoveData source = PopulateAllFields(frame: 41);
            MoveData restored = TestHarness.WireRoundTrip(source);
            TestHarness.AssertMoveDataEqual(source, restored);

            // TraceMovementState preserves raw IEEE-754 float bits across JSON.
            var edge = new MoveData {
                origin = new Vector3(-0f, float.PositiveInfinity, 1.2345678f),
                coyoteTimer = 0.072f
            };
            TraceMovementState traced = TraceMovementState.Copy(edge);
            edge.coyoteTimer = 3f;
            Assert.AreEqual(TraceMovementState.Bits(0.072f), traced.coyoteTimer);
            Assert.AreEqual(TraceMovementState.Bits(-0f), traced.origin.x);
            Assert.AreEqual(TraceMovementState.Bits(float.PositiveInfinity), traced.origin.y);
            Assert.AreEqual(TraceMovementState.Bits(1.2345678f), traced.origin.z);
            string json = JsonUtility.ToJson(traced);
            Assert.AreEqual(traced.origin.z, JsonUtility.FromJson<TraceMovementState>(json).origin.z);
        }

        [Test]
        public void ReconcilePayload_RoundTripsEverySimulatedMoveDataField() {
            NetworkManager manager = _h.CreateNetworkManager("StateBridgeManager", out _);
            _h.CreateNetworkedCharacter(out SurfCharacter character, out _, out var service);

            MoveData source = PopulateAllFields(frame: 41);
            // Reconcile transmits Yaw and Pitch (roll is unused) and stamps lastInput.frame to the reconcile frame.
            source.viewAngles = new Vector3(-12.5f, 123.25f, 0f);
            source.lastInput = InputFrame.Create(41, 3, InputFrame.BTN_MELEE, -12, 34, InputFrame.BTN_MELEE, 123.25f, -12.5f);

            character.moveData = source.Clone();
            NetworkedCharacterReconcileData packet = TestHarness.WireRoundTrip(service.BuildReconcileData(source.frame), manager);
            packet.SetTick((uint)source.frame);

            character.moveData = new MoveData { frame = 5 };
            service.ApplyReconcile(packet, TestHarness.Dt60);

            TestHarness.AssertMoveDataEqual(source, character.moveData, NonReconciledMoveDataFields);
            Assert.That(Mathf.Abs(Mathf.DeltaAngle(source.viewAngles.y, character.playerRotationTransform.eulerAngles.y)),
                Is.LessThan(0.001f), "Authoritative yaw must apply to the body transform.");
        }

        [Test]
        public void LoadState_RestoresCrouchColliderAndFreshCharacterReplaysDeterministically() {
            SurfCharacter a = _h.CreateCharacter(position: Vector3.up * 100f);
            BoxCollider box = a.collider as BoxCollider;
            Assert.NotNull(box);

            float defaultHeight = a.moveData.defaultHeight;
            float crouchedHeight = defaultHeight * a.moveData.crouchingHeight;

            MoveData crouched = a.moveData.Clone();
            crouched.crouching = true;
            crouched.crouchLerp = 1f;
            crouched.renderCrouchLerp = 1f;
            a.LoadState(crouched);
            Assert.AreEqual(crouchedHeight, box.size.y, 1e-4f, "LoadState must apply crouched collider height.");

            MoveData standing = crouched.Clone();
            standing.crouching = false;
            standing.crouchLerp = 0f;
            standing.renderCrouchLerp = 0f;
            a.LoadState(standing);
            Assert.AreEqual(defaultHeight, box.size.y, 1e-4f, "LoadState must restore standing collider height.");

            // Snapshot determinism: run a with upgrades, crouch, dash, and hitstun; load mid-run into a brand-new character.
            a.movementConfig.combat.mode = CombatMode.Knockback;
            a.movementConfig.combat.hitlagEnabled = false;
            a.moveData.maxStaminaBonus = 2f;
            a.moveData.staminaRegenBonus = 1.5f;
            a.moveData.slidingEnabled = true;
            a.ReceiveLaunch(new Vector3(6f, 10f, 3f), TestHarness.Dt60);

            var inputs = new InputFrame[40];
            MoveData midSnapshot = null;
            for (int tick = 1; tick <= 40; tick++) {
                byte buttons = tick >= 20 && tick <= 32 ? InputFrame.BTN_CROUCH : (byte)0;
                byte pressed = tick == 28 ? InputFrame.BTN_DASH : (byte)0;
                buttons |= pressed;
                inputs[tick - 1] = InputFrame.Create(tick, 1, buttons, 40, 100, pressed, 20f + tick, 0f);
                a.SimulationTick(a.moveData, inputs[tick - 1], TestHarness.Dt60, allowGameplaySideEffects: false);
                if (tick == 12) midSnapshot = a.moveData.Clone();
            }
            MoveData expectedEnd = a.moveData.Clone();

            SurfCharacter fresh = _h.CreateCharacter(position: Vector3.up * 100f);
            fresh.movementConfig = a.movementConfig;
            fresh.LoadState(TestHarness.WireRoundTrip(midSnapshot));
            Assert.AreSame(fresh.transform, fresh.moveData.playerTransform);
            Assert.AreSame(fresh.viewTransform, fresh.moveData.viewTransform);

            for (int tick = 13; tick <= 40; tick++)
                fresh.SimulationTick(fresh.moveData, inputs[tick - 1], TestHarness.Dt60, allowGameplaySideEffects: false);

            TestHarness.AssertMoveDataEqual(expectedEnd, fresh.moveData);
        }

        [UnityTest]
        public IEnumerator TraceBundleWriter_ExportsDetachedEventsAndFooter() {
            string dir = Path.Combine(Application.temporaryCachePath, "TraceTest-" + Guid.NewGuid().ToString("N"));
            var writer = new TraceBundleWriter(dir, new TraceManifest { session = "test", process = "A" });
            try {
                yield return TestHarness.Until(() => writer.Ready || writer.Error != null, "trace writer ready", 5f);
                Assert.IsTrue(writer.Ready, writer.Error);
                writer.Enqueue(new TraceEvent { type = "postTick", sequence = 1, state = TraceMovementState.Copy(new MoveData()) });
                writer.Stop();
                yield return TestHarness.Until(() => writer.Finished, "trace writer finish", 5f);

                string[] lines = File.ReadAllLines(Path.Combine(dir, "events.jsonl"));
                Assert.AreEqual(2, lines.Length);
                Assert.AreEqual("postTick", JsonUtility.FromJson<TraceEvent>(lines[0]).type);
                TraceFooter footer = JsonUtility.FromJson<TraceFooter>(lines[1]);
                Assert.IsTrue(footer.complete);
                Assert.AreEqual(1, footer.written);
            } finally {
                writer.Stop();
                writer.Wait(2000);
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

#if UNITY_EDITOR
        [Test]
        public void PlayerPrefab_AnimationBindingsAndPitchBoundsMatchRuntimeContracts() {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player/Player.prefab");
            Assert.NotNull(prefab);

            // Pitch limit on prefab must fit inside InputSanitizer so valid input is never corrected.
            PlayerAiming aiming = prefab.GetComponentInChildren<PlayerAiming>(true);
            Assert.NotNull(aiming);
            Assert.LessOrEqual(Mathf.RoundToInt(aiming.maxYRotation * 100f), InputSanitizer.MaxPitch100,
                "Raise InputSanitizer.MaxPitch100 with Player.prefab's pitch limit.");
            Assert.GreaterOrEqual(Mathf.RoundToInt(aiming.minYRotation * 100f), -InputSanitizer.MaxPitch100);

            // Animator parameter bindings on CharacterRenderer must exist with matching types.
            CharacterRenderer renderer = prefab.GetComponentInChildren<CharacterRenderer>(true);
            Assert.NotNull(renderer);
            var so = new SerializedObject(renderer);
            Animator animator = (Animator)so.FindProperty("animator").objectReferenceValue;
            Assert.NotNull(animator);
            AnimatorController controller = animator.runtimeAnimatorController as AnimatorController;
            Assert.NotNull(controller);

            void CheckParam(string field, AnimatorControllerParameterType type) {
                string param = so.FindProperty(field + "ParameterName").stringValue;
                Assert.IsTrue(Array.Exists(controller.parameters, p => p.name == param && p.type == type),
                    $"Missing or mistyped Animator parameter: {field} -> {param} ({type})");
            }

            CheckParam("speed", AnimatorControllerParameterType.Float);
            foreach (string f in new[] { "grounded", "jumping", "crouching", "sliding", "punching", "meleeCharging", "meleeLunging", "parrying", "dashing" })
                CheckParam(f, AnimatorControllerParameterType.Bool);
            foreach (string f in new[] { "meleeCharge", "meleeLunge", "parry", "parrySuccess", "dash", "dashDone", "doubleJump" })
                CheckParam(f, AnimatorControllerParameterType.Trigger);

            Assert.NotNull(so.FindProperty("vfxController").objectReferenceValue);
            Assert.NotNull(so.FindProperty("soundController").objectReferenceValue as PlayerSoundController
                ?? renderer.GetComponent<PlayerSoundController>());
        }
#endif

        private static MoveData PopulateAllFields(int frame) {
            var source = new MoveData();
            int index = 0;
            foreach (FieldInfo field in typeof(MoveData).GetFields(BindingFlags.Public | BindingFlags.Instance)) {
                index++;
                if (field.FieldType == typeof(float)) field.SetValue(source, index * 0.03125f);
                else if (field.FieldType == typeof(int)) field.SetValue(source, index * 7);
                else if (field.FieldType == typeof(bool)) field.SetValue(source, true);
                else if (field.FieldType == typeof(Vector3)) field.SetValue(source, new Vector3(index, -index, 0.0625f));
                else if (field.FieldType.IsEnum) field.SetValue(source, Enum.ToObject(field.FieldType, 1));
                else if (field.FieldType == typeof(InputFrame)) field.SetValue(source,
                    InputFrame.Create(frame, 3, InputFrame.BTN_MELEE, -12, 34, InputFrame.BTN_BLOCK, 123f, -15f));
            }
            source.frame = frame;
            return source;
        }
    }
}
