using System.Collections.Generic;
using System.Reflection;
using FishNet.Serializing;
using Fragsurf.Combat;
using Fragsurf.Movement;
using GAUNTLET.Rollback;
using NUnit.Framework;
using UnityEngine;

namespace Fragsurf.ReplayHarness {
    // Hitstun in Knockback mode (MOVEMENT.md, "Hitstun"): its length, the cancel rule, no control
    // while it lasts, the recovery buffer, trades, and replay. ReceiveLaunch is what
    // NetworkedCharacter.LaunchServer calls on the host; here the tests call it directly.
    public class HitstunTests {
        private const float Dt = 1f / 64f;
        private const byte None = 0;
        private readonly List<GameObject> _objects = new List<GameObject>();
        private int _frame;

        [TearDown]
        public void TearDown() {
            foreach (GameObject go in _objects) Object.DestroyImmediate(go);
            _objects.Clear();
        }

        ///// Length /////

        [Test]
        public void HitstunSeconds_GrowsWithLaunchSpeedUpToTheCap() {
            CombatConfig combat = new CombatConfig();
            float Seconds(float speed) => KnockbackMath.HitstunSeconds(speed, combat.hitstunStartSpeed, combat.hitstunSecondsPerSpeed, combat.hitstunMaxSeconds);

            HitboxDefinition punch = new MovementConfig().heavyMeleeHitbox;
            float atZero = Seconds(KnockbackMath.Strength(0f, punch.launchBase, punch.launchScaling, 1f));
            float atHundred = Seconds(KnockbackMath.Strength(100f, punch.launchBase, punch.launchScaling, 1f));
            Assert.That(atZero, Is.InRange(0f, 0.1f), "a punch at 0% barely stuns");
            Assert.AreEqual(0.5f, atHundred, 0.02f, "a punch at 100% stuns for about half a second");
            Assert.AreEqual(combat.hitstunMaxSeconds, Seconds(500f), "capped");
            Assert.AreEqual(1.2f, combat.hitstunMaxSeconds, 1e-5f);
            Assert.AreEqual(0f, Seconds(0f));
            Assert.AreEqual(0f, Seconds(-10f));
            Assert.AreEqual(0f, Seconds(combat.hitstunStartSpeed), "nothing up to the start speed");

            float previous = -1f;
            for (float speed = 0f; speed <= 80f; speed += 2f) {
                float seconds = Seconds(speed);
                Assert.GreaterOrEqual(seconds, previous, $"speed {speed}");
                previous = seconds;
            }
        }

        [Test]
        public void SecondsToTicks_RoundsToWholeTicks() {
            Assert.AreEqual(32, KnockbackMath.SecondsToTicks(0.5f, 1f / 64f));
            Assert.AreEqual(3, KnockbackMath.SecondsToTicks(0.05f, 1f / 60f));
            Assert.AreEqual(6, KnockbackMath.SecondsToTicks(0.1f, 1f / 64f));
            Assert.AreEqual(0, KnockbackMath.SecondsToTicks(0f, 1f / 64f));
            Assert.AreEqual(0, KnockbackMath.SecondsToTicks(0.5f, 0f));
            Assert.AreEqual(0, KnockbackMath.SecondsToTicks(0.004f, 1f / 64f), "less than half a tick is none");
        }

        [Test]
        public void ReceiveLaunch_SetsTicksFromTheLaunchSpeedAndKeepsTheLongerOfTwo() {
            SurfCharacter c = CreateCharacter(new Vector3(0f, 0f, 0f), 0f);
            CombatConfig combat = c.movementConfig.combat;
            int ticks = c.ReceiveLaunch(Vector3.up * 25f, Dt);
            int expected = KnockbackMath.SecondsToTicks(KnockbackMath.HitstunSeconds(25f, combat.hitstunStartSpeed,
                combat.hitstunSecondsPerSpeed, combat.hitstunMaxSeconds), Dt);
            Assert.AreEqual(expected, ticks);
            Assert.AreEqual(ticks, c.moveData.hitstunTicks);
            Assert.AreEqual(Vector3.up * 25f, c.moveData.velocity, "the launch replaces velocity");

            Tick(c);
            Assert.AreEqual(ticks - 1, c.moveData.hitstunTicks, "one tick used");
            c.ReceiveLaunch(Vector3.up * 6f, Dt);
            Assert.AreEqual(ticks - 1, c.moveData.hitstunTicks, "a weaker hit does not shorten it");
            int longer = c.ReceiveLaunch(Vector3.up * 40f, Dt);
            Assert.Greater(longer, ticks);
            Assert.AreEqual(longer, c.moveData.hitstunTicks, "a stronger hit replaces it");

            for (int i = 0; i < longer; i++) Tick(c);
            Assert.AreEqual(0, c.moveData.hitstunTicks, "ends on a fixed tick, whatever the speed");
        }

        [Test]
        public void HealthMode_HasNoHitstunAndNoCancel() {
            SurfCharacter c = CreateCharacter(new Vector3(0f, 0f, 0f), 0f);
            c.movementConfig.combat.mode = CombatMode.Health;
            MoveData s = c.moveData;
            s.moveType = MoveType.HeavyMelee;
            s.meleeState = MoveData.MeleeState.Lunging;
            Assert.AreEqual(0, c.ReceiveLaunch(Vector3.up * 30f, Dt));
            Assert.AreEqual(0, c.moveData.hitstunTicks);
            Assert.AreEqual(MoveData.MeleeState.Lunging, c.moveData.meleeState);
        }

        [Test]
        public void ControlInput_IsTheRawInputWithNoHitstunState() {
            MoveData s = new MoveData();
            for (int i = 0; i < 256; i++) {
                InputFrame input = InputFrame.Create(i, 3, (byte)i, (sbyte)(i - 128), (sbyte)(127 - i), (byte)(255 - i), i * 0.5f, -i * 0.25f);
                InputFrame control = SurfCharacter.ResolveControlInput(s, input, 6);
                Assert.IsTrue(control.HasSameControls(input) && control.frame == input.frame, $"input {i}");
                Assert.AreEqual(0, s.hitstunHeldLock);
                Assert.AreEqual(0, s.hitstunBufferedPresses);
            }
        }

        ///// Cancel rule /////

        [Test]
        public void Cancel_ChargingIsRefundedAndLungingRunsTheCooldown() {
            SurfCharacter c = CreateCharacter(new Vector3(0f, 0f, 0f), 0f);
            MovementConfig config = c.movementConfig;

            // Punch still charging: refunded.
            HoldMeleeUntilCharging(c);
            Assert.AreEqual(MoveData.MeleeState.Charging, c.moveData.meleeState);
            c.ReceiveLaunch(Vector3.up * 20f, Dt);
            Assert.AreEqual(MoveType.Walk, c.moveData.moveType);
            Assert.AreEqual(MoveData.MeleeState.None, c.moveData.meleeState);
            Assert.AreEqual(0f, c.moveData.meleeCooldownTimer, "a charge cut short is refunded");
            Assert.AreEqual(0f, c.moveData.meleeHoldTimer);

            // Punch lunging: cancelled, cooldown runs.
            MoveData s = c.moveData;
            s.hitstunTicks = 0;
            s.moveType = MoveType.HeavyMelee;
            s.meleeKind = MoveData.MeleeKind.Heavy;
            s.meleeState = MoveData.MeleeState.Lunging;
            s.meleeLungeDuration = config.heavyMeleeLungeDuration;
            c.ReceiveLaunch(Vector3.up * 20f, Dt);
            Assert.AreEqual(MoveType.Walk, c.moveData.moveType);
            Assert.AreEqual(config.heavyMeleeCooldown, c.moveData.meleeCooldownTimer, "a lunge cut short still costs its cooldown");

            // Slam charging: refunded. Slam diving: its own cooldown runs.
            s.meleeCooldownTimer = 0f;
            s.moveType = MoveType.HeavyMelee;
            s.meleeKind = MoveData.MeleeKind.Slam;
            s.meleeState = MoveData.MeleeState.Charging;
            c.ReceiveLaunch(Vector3.up * 20f, Dt);
            Assert.AreEqual(MoveType.Walk, c.moveData.moveType);
            Assert.AreEqual(MoveData.MeleeKind.Heavy, c.moveData.meleeKind);
            Assert.AreEqual(0f, c.moveData.meleeCooldownTimer);

            s.moveType = MoveType.HeavyMelee;
            s.meleeKind = MoveData.MeleeKind.Slam;
            s.meleeState = MoveData.MeleeState.Lunging;
            c.ReceiveLaunch(Vector3.up * 20f, Dt);
            Assert.AreEqual(MoveType.Walk, c.moveData.moveType);
            Assert.AreEqual(config.experimental.slam.cooldown, c.moveData.meleeCooldownTimer);
        }

        [Test]
        public void Cancel_EndsDashSlideMantleAndJetpackButKeepsCooldownsFuelAndTheRocket() {
            SurfCharacter c = CreateCharacter(new Vector3(0f, 0f, 0f), 0f);
            MoveData s = c.moveData;
            s.isDashing = s.airDashing = true;
            s.dashTimer = 0.1f;
            s.dashCooldownTimer = 0.4f;
            s.sliding = s.wasSliding = true;
            s.slideSpeedCurrent = 12f;
            s.mantling = s.mantleJumpBuffered = true;
            s.wallNormal = Vector3.right;
            s.jetpackTimer = 0.5f;
            s.jetpackUsed = true;
            s.jetpackFuel = 2f;
            s.rocketActive = true;
            s.rocketVelocity = Vector3.forward * 20f;
            s.rocketCooldownTimer = 0.7f;
            s.parryTimer = 0.2f;
            s.isParrying = true;
            s.parryCooldownTimer = 0.3f;
            s.staminaRegenTimer = 0.5f;

            c.ReceiveLaunch(new Vector3(0f, 15f, 15f), Dt);
            s = c.moveData;
            Assert.IsFalse(s.isDashing);
            Assert.IsFalse(s.airDashing);
            Assert.AreEqual(0.4f, s.dashCooldownTimer, "the dash cooldown keeps running");
            Assert.IsFalse(s.sliding);
            Assert.IsFalse(s.mantling);
            Assert.IsFalse(s.mantleJumpBuffered);
            Assert.AreEqual(Vector3.zero, s.wallNormal);
            Assert.AreEqual(0f, s.jetpackTimer, "the jetpack stops");
            Assert.AreEqual(2f, s.jetpackFuel, "fuel burned stays burned, fuel left stays left");
            Assert.IsTrue(s.rocketActive, "a rocket in flight keeps flying");
            Assert.AreEqual(Vector3.forward * 20f, s.rocketVelocity);
            Assert.AreEqual(0.7f, s.rocketCooldownTimer);
            Assert.IsFalse(s.isParrying);
            Assert.AreEqual(0.3f, s.parryCooldownTimer);
            Assert.AreEqual(0.5f, s.staminaRegenTimer);
        }

        ///// No control /////

        [Test]
        public void DuringHitstun_InputIsIgnoredButTheLookAndCooldownsKeepGoing() {
            SurfCharacter c = CreateCharacter(new Vector3(0f, 0f, 0f), 0f);
            c.movementConfig.experimental.rocket.enabled = true;
            for (int i = 0; i < 20; i++) Tick(c);
            c.moveData.meleeCooldownTimer = 1f;
            c.moveData.dashCooldownTimer = 0.3f;
            int ticks = c.ReceiveLaunch(Vector3.up * 30f, Dt);
            Assert.Greater(ticks, 20);

            byte all = InputFrame.BTN_JUMP | InputFrame.BTN_DASH | InputFrame.BTN_MELEE | InputFrame.BTN_BLOCK |
                       InputFrame.BTN_ROCKET | InputFrame.BTN_CROUCH;
            for (int i = 0; i < ticks; i++) {
                float yaw = i * 3f;
                // Everything pressed on alternate ticks, held on the others, stick forward.
                Tick(c, all, (i % 2 == 0) ? all : None, 127, yaw);
                MoveData s = c.moveData;
                Assert.AreEqual(0, s.jumpCount, $"tick {i}: no jump");
                Assert.IsFalse(s.isDashing, $"tick {i}: no dash");
                Assert.IsFalse(s.isParrying, $"tick {i}: no parry");
                Assert.IsFalse(s.rocketActive, $"tick {i}: no rocket");
                Assert.AreEqual(MoveType.Walk, s.moveType, $"tick {i}: no melee");
                Assert.AreEqual(0f, s.meleeHoldTimer, $"tick {i}");
                Assert.IsFalse(s.sliding, $"tick {i}: no slide");
                Assert.AreEqual(0f, new Vector2(s.velocity.x, s.velocity.z).magnitude, 1e-5f, $"tick {i}: no steering");
                Assert.AreEqual(yaw, s.viewAngles.y, 0.01f, $"tick {i}: the look still turns");
            }
            Assert.AreEqual(0, c.moveData.hitstunTicks);
            Assert.AreEqual(Mathf.Max(0f, 1f - ticks * Dt), c.moveData.meleeCooldownTimer, 1e-3f, "the melee cooldown ticked");
            Assert.AreEqual(0f, c.moveData.dashCooldownTimer, "the dash cooldown ticked");
        }

        [Test]
        public void DuringHitstun_WallsAreNotDetected() {
            SurfCharacter c = CreateCharacter(new Vector3(0f, 0f, 0f), 0f);
            // A tall wall just beside the player.
            Box("Wall", c.moveData.origin + new Vector3(0.6f + 0.5f, 20f, 0f), new Vector3(1f, 60f, 6f));
            Physics.SyncTransforms();
            int ticks = c.ReceiveLaunch(Vector3.up * 30f, Dt);
            for (int i = 0; i < ticks; i++) {
                Tick(c);
                Assert.IsFalse(c.moveData.grounded);
                Assert.AreEqual(Vector3.zero, c.moveData.wallNormal, $"tick {i}: no wall probes in hitstun");
            }
            Tick(c);
            Assert.AreNotEqual(Vector3.zero, c.moveData.wallNormal, "the wall is found on the first free tick");
        }

        ///// Recovery buffer /////

        [Test]
        public void Buffer_ALatePressIsActedOnTheFirstFreeTick() {
            SurfCharacter c = CreateCharacter(new Vector3(0f, 0f, 0f), 0f);
            for (int i = 0; i < 20; i++) Tick(c);
            int ticks = c.ReceiveLaunch(Vector3.up * 15f, Dt);
            int window = KnockbackMath.SecondsToTicks(c.movementConfig.combat.recoveryBufferSeconds, Dt);
            Assert.Greater(ticks, window + 2);

            while (c.moveData.hitstunTicks > 3) Tick(c);
            Tick(c, InputFrame.BTN_JUMP, InputFrame.BTN_JUMP);
            Assert.AreEqual(InputFrame.BTN_JUMP, c.moveData.hitstunBufferedPresses);
            Assert.AreEqual(0, c.moveData.jumpCount, "not during hitstun");
            while (c.moveData.hitstunTicks > 0) Tick(c);
            Assert.AreEqual(0, c.moveData.jumpCount);

            Tick(c);
            Assert.IsTrue(c.moveData.doubleJumpedThisFrame, "the kept press air jumps on the first free tick");
            Assert.AreEqual(0, c.moveData.hitstunBufferedPresses, "used once");
            int jumps = c.moveData.jumpCount;
            Tick(c);
            Assert.AreEqual(jumps, c.moveData.jumpCount, "and only once");
        }

        [Test]
        public void Buffer_ALateRocketPressFiresOnTheFirstFreeTick() {
            SurfCharacter c = CreateCharacter(new Vector3(0f, 0f, 0f), 0f);
            c.movementConfig.experimental.rocket.enabled = true;
            c.ReceiveLaunch(Vector3.up * 15f, Dt);
            while (c.moveData.hitstunTicks > 1) Tick(c);
            Tick(c, InputFrame.BTN_ROCKET, InputFrame.BTN_ROCKET);
            Assert.IsFalse(c.moveData.rocketActive);
            Tick(c);
            Assert.IsTrue(c.moveData.rocketActive);
        }

        [Test]
        public void Buffer_AnEarlyPressIsDropped() {
            SurfCharacter c = CreateCharacter(new Vector3(0f, 0f, 0f), 0f);
            for (int i = 0; i < 20; i++) Tick(c);
            int ticks = c.ReceiveLaunch(Vector3.up * 15f, Dt);
            int window = KnockbackMath.SecondsToTicks(c.movementConfig.combat.recoveryBufferSeconds, Dt);
            Assert.Greater(ticks, window + 2);

            Tick(c, InputFrame.BTN_JUMP | InputFrame.BTN_DASH, InputFrame.BTN_JUMP | InputFrame.BTN_DASH);
            Assert.AreEqual(0, c.moveData.hitstunBufferedPresses, "too early to keep");
            while (c.moveData.hitstunTicks > 0) Tick(c);
            Tick(c);
            Assert.IsFalse(c.moveData.doubleJumpedThisFrame);
            Assert.IsFalse(c.moveData.dashStartedThisFrame);
            Assert.AreEqual(0, c.moveData.jumpCount);
        }

        [Test]
        public void Buffer_AHeldJumpDoesNotJumpAfterHitstun() {
            SurfCharacter c = CreateCharacter(new Vector3(0f, 0f, 0f), 0f);
            Assert.IsTrue(c.movementConfig.autoBhop, "the code default; held jump would jump on the ground");
            for (int i = 0; i < 20; i++) Tick(c);
            Assert.IsTrue(c.moveData.grounded);

            // A level launch keeps the player on the ground. Jump is held from the first stunned tick on.
            int ticks = c.ReceiveLaunch(Vector3.right * 12f, Dt);
            Assert.Greater(ticks, 0);
            Assert.IsTrue(c.moveData.grounded);
            for (int i = 0; i < ticks + 10; i++) {
                Tick(c, InputFrame.BTN_JUMP, None);
                Assert.IsTrue(c.moveData.grounded, $"tick {i}: holding jump through hitstun starts nothing");
            }
            Assert.AreNotEqual(0, c.moveData.hitstunHeldLock);

            Tick(c);
            Tick(c, InputFrame.BTN_JUMP, InputFrame.BTN_JUMP);
            Assert.IsFalse(c.moveData.grounded, "a fresh press jumps");
            Assert.AreEqual(0, c.moveData.hitstunHeldLock);
        }

        [Test]
        public void Buffer_AHeldMeleeNeedsAFreshPress() {
            SurfCharacter c = CreateCharacter(new Vector3(0f, 0f, 0f), 0f);
            for (int i = 0; i < 20; i++) Tick(c);
            int ticks = c.ReceiveLaunch(Vector3.right * 12f, Dt);
            int charge = Mathf.CeilToInt(c.movementConfig.heavyMeleeMinCharge / Dt) + 5;
            for (int i = 0; i < ticks + charge; i++) {
                Tick(c, InputFrame.BTN_MELEE, i == 0 ? InputFrame.BTN_MELEE : None);
                Assert.AreEqual(MoveType.Walk, c.moveData.moveType, $"tick {i}: no charge from a held button");
                Assert.AreEqual(0f, c.moveData.meleeHoldTimer, $"tick {i}");
            }

            Tick(c);
            Tick(c, InputFrame.BTN_MELEE, InputFrame.BTN_MELEE);
            for (int i = 0; i < charge && c.moveData.moveType == MoveType.Walk; i++)
                Tick(c, InputFrame.BTN_MELEE, None);
            Assert.AreEqual(MoveType.HeavyMelee, c.moveData.moveType, "a fresh press charges");
            Assert.AreEqual(MoveData.MeleeState.Charging, c.moveData.meleeState);
        }

        [Test]
        public void Buffer_ALateMeleePressCountsAsFresh() {
            SurfCharacter c = CreateCharacter(new Vector3(0f, 0f, 0f), 0f);
            for (int i = 0; i < 20; i++) Tick(c);
            c.ReceiveLaunch(Vector3.right * 12f, Dt);
            while (c.moveData.hitstunTicks > 2) Tick(c);
            Tick(c, InputFrame.BTN_MELEE, InputFrame.BTN_MELEE);
            int charge = Mathf.CeilToInt(c.movementConfig.heavyMeleeMinCharge / Dt) + 5;
            for (int i = 0; i < charge + 2 && c.moveData.moveType == MoveType.Walk; i++)
                Tick(c, InputFrame.BTN_MELEE, None);
            Assert.AreEqual(MoveType.HeavyMelee, c.moveData.moveType, "kept through the end of hitstun, then held");
        }

        ///// Trades /////

        [Test]
        public void Trade_TwoPunchesOnTheSameTickBothLandWhicheverRunsFirst([Values(false, true)] bool attackerFirst) {
            SurfCharacter a = CreateCharacter(new Vector3(0f, 0f, 0f), 0f, withCombat: true);
            SurfCharacter b = CreateCharacter(new Vector3(0f, 0f, 2f), 180f, withCombat: true);
            int hitsOnA = 0, hitsOnB = 0;
            Hook(a, () => hitsOnA++);
            Hook(b, () => hitsOnB++);
            Lunge(a, 0f);
            Lunge(b, 180f);

            SurfCharacter first = attackerFirst ? a : b;
            SurfCharacter second = attackerFirst ? b : a;
            Tick(first, None, None, 0, first == a ? 0f : 180f);
            Tick(second, None, None, 0, second == a ? 0f : 180f);

            Assert.AreEqual(1, hitsOnA, "A was hit once");
            Assert.AreEqual(1, hitsOnB, "B was hit once");
            foreach (SurfCharacter c in new[] { a, b }) {
                Assert.Greater(c.moveData.hitstunTicks, 0);
                Assert.AreEqual(MoveType.Walk, c.moveData.moveType);
                Assert.IsTrue(c.moveData.meleeHitResolved, "both punches resolved a hit");
                // Full cooldown from the cancel, less at most the one tick the second player ran since.
                Assert.AreEqual(c.movementConfig.heavyMeleeCooldown, c.moveData.meleeCooldownTimer, Dt * 1.01f);
            }
        }

        ///// Wire and replay /////

        [Test]
        public void HitstunFields_RoundTripThroughTheWireFormat() {
            MoveData source = new MoveData { hitstunTicks = 37, hitstunBufferedPresses = InputFrame.BTN_JUMP | InputFrame.BTN_ROCKET, hitstunHeldLock = InputFrame.BTN_MELEE };
            MoveData restored = RoundTrip(source);
            Assert.AreEqual(37, restored.hitstunTicks);
            Assert.AreEqual(InputFrame.BTN_JUMP | InputFrame.BTN_ROCKET, restored.hitstunBufferedPresses);
            Assert.AreEqual(InputFrame.BTN_MELEE, restored.hitstunHeldLock);
            CollectionAssert.IsSubsetOf(new[] { "hitstunTicks", "hitstunBufferedPresses", "hitstunHeldLock" }, WorldMovementSerializer.Fields);
        }

        [Test]
        public void Replay_ALaunchedAndStunnedCharacterReplaysIdentically() {
            SurfCharacter c = CreateCharacter(new Vector3(0f, 0f, 0f), 0f);
            c.movementConfig.experimental.rocket.enabled = true;
            Box("Wall", c.moveData.origin + new Vector3(3f, 20f, 0f), new Vector3(1f, 60f, 20f));
            Physics.SyncTransforms();
            for (int i = 0; i < 20; i++) Tick(c);
            c.ReceiveLaunch(new Vector3(8f, 14f, 3f), Dt);
            MoveData launched = c.moveData.Clone();
            int start = _frame;

            InputFrame InputAt(int i) {
                byte[] buttons = { InputFrame.BTN_JUMP, InputFrame.BTN_DASH, InputFrame.BTN_MELEE, InputFrame.BTN_ROCKET, InputFrame.BTN_BLOCK };
                byte held = (byte)((i / 3) % 4 == 0 ? InputFrame.BTN_JUMP : 0);
                byte pressed = (i % 7 == 0) ? buttons[(i / 7) % buttons.Length] : (byte)0;
                return InputFrame.Create(start + 1 + i, 1, (byte)(held | pressed), (sbyte)((i * 37) % 255 - 127), 100, pressed, 90f + i, 5f);
            }

            const int total = 90, split = 9;
            c.LoadState(launched);
            for (int i = 0; i < split; i++) c.SimulationTick(c.moveData, InputAt(i), Dt, false);
            c.LoadState(c.moveData);
            for (int i = split; i < total; i++) c.SimulationTick(c.moveData, InputAt(i), Dt, false);
            MoveData straight = c.moveData.Clone();

            c.LoadState(launched);
            for (int i = 0; i < split; i++) c.SimulationTick(c.moveData, InputAt(i), Dt, false);
            Assert.Greater(c.moveData.hitstunTicks, 0, "the split falls inside hitstun");
            c.LoadState(RoundTrip(c.moveData));
            for (int i = split; i < total; i++) c.SimulationTick(c.moveData, InputAt(i), Dt, false);
            MoveData replayed = c.moveData;

            Assert.AreEqual(0, straight.hitstunTicks, "the run goes past the end of hitstun");
            foreach (FieldInfo field in typeof(MoveData).GetFields(BindingFlags.Public | BindingFlags.Instance)) {
                if (typeof(Object).IsAssignableFrom(field.FieldType)) continue;
                Assert.AreEqual(field.GetValue(straight), field.GetValue(replayed), field.Name);
            }
        }

        ///// Helpers /////

        private GameObject Box(string name, Vector3 position, Vector3 size) {
            GameObject go = new GameObject(name);
            go.transform.position = position;
            go.AddComponent<BoxCollider>().size = size;
            _objects.Add(go);
            return go;
        }

        // A character standing on its own floor, far from other tests' geometry. withCombat adds a
        // punch hitbox and a hurtbox; without a NetworkedCharacter it resolves hits itself, as the
        // host does.
        private SurfCharacter CreateCharacter(Vector3 offset, float yaw, bool withCombat = false) {
            Vector3 floorTop = new Vector3(600f, 50f, 0f) + offset;
            if (_objects.Find(o => o.name == "HitstunFloor") == null)
                Box("HitstunFloor", new Vector3(600f, 49.5f, 0f), new Vector3(100f, 1f, 100f));
            GameObject root = new GameObject("HitstunCharacter");
            _objects.Add(root);
            root.SetActive(false);
            root.transform.position = floorTop + Vector3.up;
            GameObject view = new GameObject("View");
            view.transform.SetParent(root.transform, false);
            PlayerAiming aiming = view.AddComponent<PlayerAiming>();
            aiming.bodyTransform = view.transform;
            aiming.enabled = false;
            if (withCombat) {
                new GameObject("Hitbox").transform.SetParent(root.transform, false);
                root.transform.Find("Hitbox").gameObject.AddComponent<Hitbox>();
                new GameObject("Hurtbox").transform.SetParent(root.transform, false);
                root.transform.Find("Hurtbox").gameObject.AddComponent<Hurtbox>();
            }
            SurfCharacter character = root.AddComponent<SurfCharacter>();
            character.viewTransform = view.transform;
            character.playerRotationTransform = view.transform;
            character.enemyLayerMask = 1;
            character.punchableLayers = 0;
            character.movementConfig.combat.mode = CombatMode.Knockback;
            // Hitstun on its own: launches fly at once (hitlag has its own tests, HitlagTests).
            character.movementConfig.combat.hitlagEnabled = false;
            root.SetActive(true);
            character.enabled = false;
            character.moveData.viewAngles = new Vector3(0f, yaw, 0f);
            Physics.SyncTransforms();
            return character;
        }

        // What NetworkedCharacter does with a hit in Knockback mode, at 0%.
        private static void Hook(SurfCharacter victim, System.Action counted) {
            victim.playerHurtboxComponent.OnTakeHit += hitbox => {
                counted();
                Vector3 launch = KnockbackMath.Launch(0f, hitbox.definition.launchBase, hitbox.definition.launchScaling,
                                                      hitbox.launchDirection, 1f) * hitbox.launchScale;
                victim.ReceiveLaunch(launch, Dt);
            };
        }

        private static void Lunge(SurfCharacter c, float yaw) {
            MoveData s = c.moveData;
            s.moveType = MoveType.HeavyMelee;
            s.meleeKind = MoveData.MeleeKind.Heavy;
            s.meleeState = MoveData.MeleeState.Lunging;
            s.meleeTimer = 0f;
            s.meleeLungeDuration = c.movementConfig.heavyMeleeLungeDuration;
            s.viewAngles = new Vector3(0f, yaw, 0f);
            s.velocity = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward * 30f;
        }

        private void HoldMeleeUntilCharging(SurfCharacter c) {
            Tick(c, InputFrame.BTN_MELEE, InputFrame.BTN_MELEE);
            for (int i = 0; i < 60 && c.moveData.meleeState != MoveData.MeleeState.Charging; i++)
                Tick(c, InputFrame.BTN_MELEE, None);
        }

        private void Tick(SurfCharacter c, byte buttons = 0, byte pressed = 0, sbyte stickY = 0, float yaw = 0f) {
            c.SimulationTick(c.moveData, InputFrame.Create(++_frame, 1, buttons, 0, stickY, pressed, yaw, 0f), Dt, true);
        }

        private static MoveData RoundTrip(MoveData source) {
            PooledWriter writer = WriterPool.Retrieve();
            try {
                writer.Write(source);
                PooledReader reader = ReaderPool.Retrieve(writer.GetArraySegment(), null);
                try {
                    return reader.Read<MoveData>();
                } finally { reader.Store(); }
            } finally { writer.Store(); }
        }
    }
}
