using System.Collections.Generic;
using Fragsurf.Combat;
using Fragsurf.Movement;
using GAUNTLET.Gameplay.Pickups;
using NUnit.Framework;
using UnityEngine;

namespace Fragsurf.ReplayHarness {

    /// <summary>
    /// Core combat rules and bridges: KnockbackMath, hitstun/cancel/buffer, melee trades,
    /// experimental abilities (charge punch, slam, jetpack, rocket & detachable fist), and pickup buffs.
    /// </summary>
    public class CombatCoreTests {
        private const float Dt = TestHarness.Dt64;
        private TestHarness _h;

        [SetUp]
        public void SetUp() => _h = new TestHarness();

        [TearDown]
        public void TearDown() => _h.DisposeImmediate();

        ///// Knockback & Hitstun /////

        [Test]
        public void KnockbackMath_ScalesWithPercentAndWeightAndCapsHitstun() {
            float at0 = KnockbackMath.Launch(0f, 7f, 0.18f, Vector3.forward, 1f).magnitude;
            float at100 = KnockbackMath.Launch(100f, 7f, 0.18f, Vector3.forward, 1f).magnitude;
            Assert.AreEqual(7f, at0, 1e-4f);
            Assert.AreEqual(25f, at100, 1e-4f);
            Assert.AreEqual(at100 * 0.5f, KnockbackMath.Launch(100f, 7f, 0.18f, Vector3.forward, 2f).magnitude, 1e-4f);
            Assert.AreEqual(0f, KnockbackMath.Strength(-50f, -3f, 0f, 1f));
            Assert.AreEqual(Vector3.up * 5f, KnockbackMath.Launch(0f, 5f, 0.1f, Vector3.zero, 1f));

            Vector3 lifted = KnockbackMath.Lifted(new Vector3(0f, -2f, 5f), 30f);
            Assert.AreEqual(1f, lifted.magnitude, 1e-4f);
            Assert.AreEqual(30f, Vector3.Angle(Vector3.forward, lifted), 0.01f);
            Assert.AreEqual(1f, KnockbackMath.FromYaw(90f, 0f).x, 1e-4f);
            Assert.AreEqual(KnockbackMath.MaxPercent, KnockbackMath.AddPercent(990f, 50f));

            CombatConfig combat = new CombatConfig();
            float s0 = KnockbackMath.HitstunSeconds(at0, combat.hitstunStartSpeed, combat.hitstunSecondsPerSpeed, combat.hitstunMaxSeconds);
            float s100 = KnockbackMath.HitstunSeconds(at100, combat.hitstunStartSpeed, combat.hitstunSecondsPerSpeed, combat.hitstunMaxSeconds);
            Assert.Less(s0, s100);
            Assert.AreEqual(combat.hitstunMaxSeconds, KnockbackMath.HitstunSeconds(500f, combat.hitstunStartSpeed, combat.hitstunSecondsPerSpeed, combat.hitstunMaxSeconds));
            Assert.AreEqual(32, KnockbackMath.SecondsToTicks(0.5f, Dt));
        }

        [Test]
        public void Hitstun_CancelsActiveMovesPreservesCooldownsAndKeepsLongerHitstun() {
            SurfCharacter c = CreateKnockbackCharacter();
            MoveData s = c.moveData;

            // Health mode has no hitstun or cancel.
            c.movementConfig.combat.mode = CombatMode.Health;
            s.moveType = MoveType.HeavyMelee;
            s.meleeState = MoveData.MeleeState.Lunging;
            Assert.AreEqual(0, c.ReceiveLaunch(Vector3.up * 30f, Dt));
            Assert.AreEqual(MoveData.MeleeState.Lunging, s.meleeState);

            // Knockback mode: charging is refunded; lunging runs cooldown; movement states end while cooldowns/rocket stay.
            c.movementConfig.combat.mode = CombatMode.Knockback;
            s.meleeState = MoveData.MeleeState.Charging;
            s.meleeCooldownTimer = 0f;
            int first = c.ReceiveLaunch(Vector3.up * 25f, Dt);
            Assert.Greater(first, 0);
            Assert.AreEqual(MoveType.Walk, s.moveType);
            Assert.AreEqual(0f, s.meleeCooldownTimer, "charging cut short is refunded");

            // Weaker hit does not shorten hitstun; stronger hit replaces it.
            _h.Step(c, Dt);
            c.ReceiveLaunch(Vector3.up * 6f, Dt);
            Assert.AreEqual(first - 1, s.hitstunTicks);
            int longer = c.ReceiveLaunch(Vector3.up * 40f, Dt);
            Assert.Greater(longer, first);
            Assert.AreEqual(longer, s.hitstunTicks);

            // Lunge + movement abilities cancel cleanly while keeping cooldowns, fuel, and in-flight rocket.
            s.moveType = MoveType.HeavyMelee;
            s.meleeState = MoveData.MeleeState.Lunging;
            s.isDashing = s.airDashing = s.sliding = s.mantling = s.isParrying = true;
            s.dashCooldownTimer = 0.4f;
            s.jetpackTimer = 0.5f;
            s.jetpackFuel = 2f;
            s.rocketActive = true;
            s.rocketVelocity = Vector3.forward * 20f;
            c.ReceiveLaunch(Vector3.up * 20f, Dt);

            Assert.AreEqual(MoveType.Walk, s.moveType);
            Assert.AreEqual(c.movementConfig.heavyMeleeCooldown, s.meleeCooldownTimer, 1e-4f);
            Assert.IsFalse(s.isDashing || s.sliding || s.mantling || s.isParrying);
            Assert.AreEqual(0.4f, s.dashCooldownTimer);
            Assert.AreEqual(0f, s.jetpackTimer);
            Assert.AreEqual(2f, s.jetpackFuel);
            Assert.IsTrue(s.rocketActive);
        }

        [Test]
        public void Hitstun_BlocksControlTicksCooldownsBuffersLatePressesAndLocksHeldButtons() {
            SurfCharacter c = CreateKnockbackCharacter();
            for (int i = 0; i < 20; i++) _h.Step(c, Dt); // settle on floor

            c.moveData.meleeCooldownTimer = 1f;
            int ticks = c.ReceiveLaunch(Vector3.up * 25f, Dt);
            Assert.Greater(ticks, 10);

            // Early press is dropped; during hitstun actions/steering are ignored while look and cooldowns keep running.
            byte all = InputFrame.BTN_JUMP | InputFrame.BTN_DASH | InputFrame.BTN_MELEE | InputFrame.BTN_BLOCK | InputFrame.BTN_CROUCH;
            _h.Step(c, Dt, all, all, stickY: 127, yaw: 30f);
            Assert.AreEqual(0, c.moveData.hitstunBufferedPresses, "early press dropped");
            Assert.AreEqual(0, c.moveData.jumpCount);
            Assert.IsFalse(c.moveData.isDashing || c.moveData.isParrying);
            Assert.AreEqual(0f, new Vector2(c.moveData.velocity.x, c.moveData.velocity.z).magnitude, 1e-4f);
            Assert.AreEqual(30f, c.moveData.viewAngles.y, 0.05f);

            // Late press inside recovery buffer fires on the first free tick (and only once).
            while (c.moveData.hitstunTicks > 2) _h.Step(c, Dt);
            _h.Step(c, Dt, InputFrame.BTN_JUMP, InputFrame.BTN_JUMP);
            Assert.AreEqual(InputFrame.BTN_JUMP, c.moveData.hitstunBufferedPresses);
            while (c.moveData.hitstunTicks > 0) _h.Step(c, Dt);
            Assert.AreEqual(0, c.moveData.jumpCount);
            _h.Step(c, Dt);
            Assert.IsTrue(c.moveData.doubleJumpedThisFrame, "buffered jump executes on first free tick");
            Assert.Less(c.moveData.meleeCooldownTimer, 1f, "cooldowns ticked during hitstun");

            // Held button through hitstun stays locked until released and pressed fresh.
            SurfCharacter g = CreateKnockbackCharacter(offset: new Vector3(20f, 0f, 0f));
            for (int i = 0; i < 20; i++) _h.Step(g, Dt);
            Assert.IsTrue(g.moveData.grounded);
            int levelTicks = g.ReceiveLaunch(Vector3.right * 12f, Dt);
            for (int i = 0; i < levelTicks + 5; i++) {
                _h.Step(g, Dt, InputFrame.BTN_JUMP, 0);
                Assert.IsTrue(g.moveData.grounded, "held jump through hitstun must not auto-bhop");
            }
            _h.Step(g, Dt);
            _h.Step(g, Dt, InputFrame.BTN_JUMP, InputFrame.BTN_JUMP);
            Assert.IsFalse(g.moveData.grounded, "fresh press after release jumps");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void MeleeTrade_SameTickPunchesBothLandRegardlessOfOrder(bool reverseOrder) {
            SurfCharacter a = CreateKnockbackCharacter(offset: Vector3.zero, yaw: 0f, withCombat: true);
            SurfCharacter b = CreateKnockbackCharacter(offset: new Vector3(0f, 0f, 2f), yaw: 180f, withCombat: true);
            int hitsA = 0, hitsB = 0;
            HookKnockback(a, () => hitsA++);
            HookKnockback(b, () => hitsB++);
            StartLungeState(a, 0f);
            StartLungeState(b, 180f);

            SurfCharacter first = reverseOrder ? b : a;
            SurfCharacter second = reverseOrder ? a : b;
            _h.Step(first, Dt, yaw: first == a ? 0f : 180f);
            _h.Step(second, Dt, yaw: second == a ? 0f : 180f);

            Assert.AreEqual(1, hitsA);
            Assert.AreEqual(1, hitsB);
            Assert.Greater(a.moveData.hitstunTicks, 0);
            Assert.Greater(b.moveData.hitstunTicks, 0);
            Assert.IsTrue(a.moveData.meleeHitResolved && b.moveData.meleeHitResolved);
        }

        ///// Experimental Abilities /////

        [Test]
        public void ChargePunch_ScalesLungeDistanceAndLaunchWithCharge() {
            SurfCharacter c = _h.CreateCharacter(withFloor: true);
            MovementConfig cfg = c.movementConfig;
            cfg.heavyMeleeCooldown = 0f;
            cfg.experimental.chargePunch.enabled = true;

            float minDist = ReleaseAndMeasureLunge(c, cfg.heavyMeleeMinCharge);
            float fullDist = ReleaseAndMeasureLunge(c, cfg.heavyMeleeChargeTime + 1f);
            Assert.AreEqual(cfg.experimental.chargePunch.distance.x, minDist, 0.5f);
            Assert.Less(minDist, fullDist);
            Assert.AreEqual(cfg.experimental.chargePunch.distance.y, fullDist, 0.2f);

            // Charge punch launch scale and round-trip readback from lunge duration.
            ChargePunchConfig punch = new ChargePunchConfig { speedShare = 0.5f, launchScale = new Vector2(1f, 1.4f) };
            float speed = 30f, dur = 0.4f;
            punch.Resolve(0.5f, ref speed, ref dur);
            Assert.AreEqual(0.5f, punch.ChargeFromLungeDuration(30f, 0.4f, dur), 1e-2f);
            Assert.AreEqual(1.2f, punch.LaunchScale(0.5f), 1e-4f);
        }

        [Test]
        public void Slam_DivesHitsNearbyOnceAndRespectsChargeRequirement() {
            SurfCharacter c = _h.CreateCharacter(position: new Vector3(0f, 200f, 0f), withFloor: true, floorDrop: 6f);
            SlamConfig slam = c.movementConfig.experimental.slam;
            slam.enabled = true;
            Vector3 floorTop = new Vector3(0f, 194f, 0f);
            int nearHits = 0, farHits = 0;
            _h.Box("Near", floorTop + new Vector3(0f, 0.5f, 5f), Vector3.one, trigger: true).AddComponent<Hurtbox>().OnTakeHit += _ => nearHits++;
            _h.Box("Far", floorTop + new Vector3(0f, 0.5f, 20f), Vector3.one, trigger: true).AddComponent<Hurtbox>().OnTakeHit += _ => farHits++;
            Physics.SyncTransforms();

            _h.Step(c, Dt, InputFrame.BTN_SLAM, InputFrame.BTN_SLAM, pitch: 60f);
            Assert.AreEqual(MoveData.MeleeKind.Slam, c.moveData.meleeKind);
            int guard = 0;
            while (c.moveData.meleeState != MoveData.MeleeState.Recovery && guard++ < 250)
                _h.Step(c, Dt, pitch: 60f);
            Assert.IsTrue(c.moveData.grounded);
            Assert.AreEqual(1, nearHits);
            Assert.AreEqual(0, farHits);

            // With requiresCharges, slam needs a charge and refunds it if cancelled while charging.
            SurfCharacter c2 = CreateKnockbackCharacter(offset: new Vector3(40f, 0f, 0f));
            c2.movementConfig.experimental.slam.enabled = true;
            c2.movementConfig.experimental.slam.requiresCharges = true;
            _h.Step(c2, Dt, InputFrame.BTN_SLAM, InputFrame.BTN_SLAM);
            Assert.AreEqual(MoveType.Walk, c2.moveData.moveType, "no charge, no slam");

            PickupBuffs.Grant(c2.moveData, PickupBuffKind.Slam, 0f, 2f, PickupBuffStacking.Add, 3f);
            _h.Step(c2, Dt, InputFrame.BTN_SLAM, InputFrame.BTN_SLAM);
            Assert.AreEqual(1, c2.moveData.slamCharges);
            c2.ReceiveLaunch(Vector3.up * 20f, Dt);
            Assert.AreEqual(2, c2.moveData.slamCharges, "cancelled slam charge is refunded");
        }

        [Test]
        public void Jetpack_HeldJumpThrustsAndRespectsFuelWhileTappedJumpAirJumps() {
            TestHarness.TestMotor motor = _h.CreateMotor(out MovementConfig cfg, out SurfController controller);
            MoveData s = motor.moveData;
            cfg.experimental.jetpack.enabled = true;
            cfg.experimental.jetpack.requiresFuel = true;
            void MotorTick() { controller.ProcessMovement(motor, cfg, Dt); s.wishJumpDown = false; }

            // Without fuel: holding jump does not activate jetpack; tapping air-jumps.
            s.wishJump = s.wishJumpDown = true;
            for (int i = 0; i < 20; i++) MotorTick();
            Assert.AreEqual(0f, s.jetpackTimer);

            // Grant fuel: holding jump activates thrust and burns fuel down to zero.
            PickupBuffs.Grant(s, PickupBuffKind.Jetpack, 0f, 0.3f);
            MotorTick();
            Assert.Greater(s.jetpackTimer, 0f);
            int guard = 0;
            while (s.jetpackFuel > 0f && guard++ < 100) MotorTick();
            MotorTick();
            Assert.AreEqual(0f, s.jetpackTimer, "stops when fuel runs out");

            // After jetpack ends, a fresh press air-jumps.
            s.wishJump = false;
            MotorTick();
            s.wishJump = s.wishJumpDown = true;
            MotorTick();
            Assert.AreEqual(2, s.jumpCount);
        }

        [Test]
        public void RocketAndDetachableFist_BlastLaunchPickupAutoReturnAndDisarmedMeleeWork() {
            SurfCharacter c = _h.CreateCharacter(position: new Vector3(0f, 200f, 0f), withFloor: true, floorDrop: 6f);
            Vector3 floorTop = new Vector3(0f, 194f, 0f);
            c.movementConfig.combat.mode = CombatMode.Knockback;
            RocketConfig rocket = c.movementConfig.experimental.rocket;
            rocket.enabled = true;
            rocket.detachFist = true;
            rocket.cooldown = 3f;
            rocket.pickupDelay = 0.2f;
            rocket.basePickupRadius = 1.5f;
            rocket.maxPickupRadius = 6f;
            rocket.autoReturnTime = 2f;
            rocket.returnSpeed = 30f;

            // Target near floor to verify Knockback blast delivery (percent, direction, falloff).
            Hitbox hitReceived = null;
            float hitScale = 0f;
            Vector3 hitDir = Vector3.zero;
            GameObject blastTarget = _h.Box("BlastTarget", floorTop + new Vector3(2f, 0.5f, 0f), Vector3.one, trigger: true);
            blastTarget.AddComponent<Hurtbox>().OnTakeHit += hb => { hitReceived = hb; hitScale = hb.launchScale; hitDir = hb.launchDirection; };
            Physics.SyncTransforms();

            // 1) Fire straight down: detaches, detonates on floor, pushes firer up, lands fist.
            _h.Step(c, Dt, InputFrame.BTN_ROCKET, InputFrame.BTN_ROCKET, pitch: 90f);
            Assert.AreEqual(MoveData.FistState.Flying, c.moveData.fistState);
            float fallSpeed = 0f;
            int guard = 0;
            while (c.moveData.fistState == MoveData.FistState.Flying && guard++ < 300) {
                fallSpeed = c.moveData.velocity.y;
                _h.Step(c, Dt, pitch: 90f);
            }
            Assert.AreEqual(MoveData.FistState.Landed, c.moveData.fistState);
            Assert.Greater(c.moveData.velocity.y, fallSpeed + 4f, "blast pushes firer");
            Assert.NotNull(hitReceived);
            Assert.AreEqual(rocket.percent, hitReceived.definition.percent);
            Assert.Greater(hitDir.x, 0f);
            Assert.Less(hitScale, 1f);

            // 2) pickupDelay blocks instant re-pickup; standing nearby past delay reattaches without resetting cooldown.
            c.moveData.origin = c.moveData.rocketPosition + Vector3.up * 0.5f;
            c.moveData.velocity = Vector3.zero;
            _h.Step(c, Dt, pitch: 90f);
            Assert.AreEqual(MoveData.FistState.Landed, c.moveData.fistState, "pickupDelay respected");
            guard = 0;
            while (c.moveData.fistState == MoveData.FistState.Landed && guard++ < 64) {
                c.moveData.origin = c.moveData.rocketPosition + Vector3.up * 0.5f;
                c.moveData.velocity = Vector3.zero;
                _h.Step(c, Dt, pitch: 90f);
            }
            Assert.AreEqual(MoveData.FistState.Attached, c.moveData.fistState);
            Assert.Greater(c.moveData.rocketCooldownTimer, 1.5f, "pickup does not reset cooldown");

            // 3) Midair / void drop triggers Returning -> Attached.
            c.moveData.fistState = MoveData.FistState.Landed;
            c.moveData.rocketPosition = c.moveData.origin + new Vector3(200f, 0f, 0f);
            c.moveData.rocketTimer = 0f;
            rocket.maxDropDistance = 8f;
            rocket.fistDropGravity = 40f;
            guard = 0;
            while (c.moveData.fistState == MoveData.FistState.Landed && guard++ < 200) _h.Step(c, Dt);
            Assert.AreEqual(MoveData.FistState.Returning, c.moveData.fistState, "void drop triggers early return");

            // 4) Disarmed melee still lunges and scales/suppresses damage without corrupting hitbox definition.
            Object.DestroyImmediate(blastTarget);
            var hbGo = new GameObject("MeleeHitbox");
            hbGo.transform.SetParent(c.transform, false);
            Hitbox meleeHb = hbGo.AddComponent<Hitbox>();
            meleeHb.definition = new HitboxDefinition { shape = ShapeType.Sphere, radius = 2.5f, offset = new Vector3(0f, 0f, 1.5f), damage = 50f };
            meleeHb.targetLayer = 1;
            c.meleeHitbox = meleeHb;
            c.movementConfig.heavyMeleeCooldown = 0f;

            int meleeHits = 0;
            float lastDamage = 0f;
            _h.Box("MeleeTarget", floorTop + new Vector3(0f, 1f, 2f), Vector3.one * 2f, trigger: true)
                .AddComponent<Hurtbox>().OnTakeHit += hb => { meleeHits++; lastDamage = hb.definition.damage; };
            Physics.SyncTransforms();

            rocket.disarmedMeleeDamageScale = 0f;
            c.moveData.origin = floorTop + Vector3.up;
            c.moveData.velocity = Vector3.zero;
            c.moveData.grounded = true;
            c.moveData.fistState = MoveData.FistState.Landed;
            c.moveData.rocketPosition = c.moveData.origin + Vector3.right * 20f;
            ReleaseAndMeasureLunge(c, c.movementConfig.heavyMeleeMinCharge);
            Assert.AreEqual(0, meleeHits, "zero disarmed scale deals no hit");

            rocket.disarmedMeleeDamageScale = 0.25f;
            c.moveData.origin = floorTop + Vector3.up;
            c.moveData.velocity = Vector3.zero;
            c.moveData.grounded = true;
            c.moveData.fistState = MoveData.FistState.Landed;
            c.moveData.rocketTimer = 0f;
            ReleaseAndMeasureLunge(c, c.movementConfig.heavyMeleeMinCharge);
            Assert.AreEqual(1, meleeHits);
            Assert.AreEqual(12.5f, lastDamage, 0.01f);
            Assert.AreEqual(50f, meleeHb.definition.damage, 0.01f, "definition restored after disarmed hit");
        }

        [Test]
        public void RocketFistCharge_ScalesConfiguredStatCancelsOnHitstunAndReplaysIdentically() {
            SurfCharacter c = CreateKnockbackCharacter();
            Vector3 floorTop = new Vector3(600f, 50f, 0f);
            RocketConfig rocket = c.movementConfig.experimental.rocket;
            rocket.enabled = true;
            rocket.detachFist = true;
            rocket.chargeEnabled = true;
            rocket.chargeStat = RocketChargeStat.All;
            rocket.minChargeTime = 0.1f;
            rocket.maxChargeTime = 0.6f;
            rocket.autoFireAtMaxCharge = false;
            rocket.chargeSpeedMultiplier = 2f;
            rocket.chargeBlastRadiusMultiplier = 1.5f;
            rocket.chargeDamageMultiplier = 1.5f;
            rocket.chargeRangeMultiplier = 1.5f;
            rocket.cooldown = 2f;

            // 1) Press & hold enters Charging (still armed); hitstun cancels it with no cooldown spent.
            _h.Step(c, Dt, InputFrame.BTN_ROCKET, InputFrame.BTN_ROCKET);
            Assert.AreEqual(MoveData.FistState.Charging, c.moveData.fistState);
            Assert.IsFalse(SurfCharacter.IsFistDetached(c.moveData, c.movementConfig), "charging fist is still attached");
            for (int i = 0; i < 16; i++) _h.Step(c, Dt, InputFrame.BTN_ROCKET);
            Assert.Greater(c.moveData.rocketCharge, 0.1f);
            c.ReceiveLaunch(Vector3.up * 20f, Dt);
            Assert.AreEqual(MoveData.FistState.Attached, c.moveData.fistState, "hitstun cancels charge");
            Assert.AreEqual(0f, c.moveData.rocketCharge);
            Assert.AreEqual(0f, c.moveData.rocketCooldownTimer, "cancelled charge does not spend cooldown");

            // 2) Full charge hold + release launches with scaled speed, lifetime, blast radius and damage.
            c.moveData.hitstunTicks = 0;
            c.moveData.hitlagTicks = 0;
            c.moveData.origin = floorTop + Vector3.up * 6f;
            c.moveData.velocity = Vector3.zero;
            Hitbox blastHit = null;
            // Placed beyond base blastRadius (5 m) but inside charged blastRadius (7.5 m).
            GameObject outerTarget = _h.Box("ChargedBlastTarget", floorTop + new Vector3(6.2f, 0.5f, 0f), Vector3.one, trigger: true);
            outerTarget.AddComponent<Hurtbox>().OnTakeHit += hb => blastHit = hb;
            Physics.SyncTransforms();

            _h.Step(c, Dt, InputFrame.BTN_ROCKET, InputFrame.BTN_ROCKET, pitch: 90f);
            int chargeTicks = Mathf.CeilToInt(rocket.maxChargeTime / Dt) + 2;
            for (int i = 0; i < chargeTicks; i++)
                _h.Step(c, Dt, InputFrame.BTN_ROCKET, pitch: 90f);
            Assert.AreEqual(1f, c.moveData.rocketCharge, 0.001f);

            // Release fires with 2x speed and 1.5x lifetime.
            _h.Step(c, Dt, 0, pitch: 90f);
            Assert.AreEqual(MoveData.FistState.Flying, c.moveData.fistState);
            Assert.AreEqual(rocket.speed * 2f, -c.moveData.rocketVelocity.y, 0.05f, "charged speed scales");
            Assert.AreEqual(rocket.lifetime * 1.5f, c.moveData.rocketTimer, 0.05f, "charged range scales");

            MoveData fired = c.moveData.Clone();
            int firedFrame = c.moveData.frame;
            int flightTicks = 0;
            while (c.moveData.fistState == MoveData.FistState.Flying && flightTicks++ < 200)
                _h.Step(c, Dt, 0, pitch: 90f);
            Assert.AreEqual(MoveData.FistState.Landed, c.moveData.fistState);
            Assert.NotNull(blastHit, "charged blast reaches wider radius");
            Assert.AreEqual(rocket.percent * 1.5f, blastHit.definition.percent, 0.01f, "charged percent scales");

            // Replay from firing tick matches bit-for-bit without side effects.
            MoveData expected = c.moveData.Clone();
            c.moveData = fired.Clone();
            for (int i = 1; i <= flightTicks; i++)
                c.SimulationTick(c.moveData, InputFrame.Create(firedFrame + i, 1, 0, 0, 0, 0, 0f, 90f), Dt, false);
            Assert.AreEqual(expected.origin, c.moveData.origin);
            Assert.AreEqual(expected.velocity, c.moveData.velocity);
            Assert.AreEqual(expected.rocketPosition, c.moveData.rocketPosition);
            Assert.AreEqual(expected.rocketCharge, c.moveData.rocketCharge);

            // 3) Single-stat loadout mode only scales its chosen stat.
            rocket.chargeStat = RocketChargeStat.Velocity;
            Assert.AreEqual(2f, rocket.SpeedScaleForCharge(1f), 0.001f);
            Assert.AreEqual(1f, rocket.BlastRadiusScaleForCharge(1f), 0.001f);
            Assert.AreEqual(1f, rocket.DamageScaleForCharge(1f), 0.001f);
            Assert.AreEqual(1f, rocket.RangeScaleForCharge(1f), 0.001f);
        }

        ///// Pickups & Buffs /////

        [Test]
        public void PickupBuffsAndUpgrades_ModifySimulationWithoutMutatingConfig() {
            SurfCharacter c = _h.CreateCharacter(withFloor: true, withCombat: true);
            MovementConfig cfg = c.movementConfig;

            // Timed refresh/add, charge consumption, stacking cap.
            MoveData s = c.moveData;
            PickupBuffs.Grant(s, PickupBuffKind.MeleeCooldown, 1f, 0f);
            for (int i = 0; i < 32; i++) PickupBuffs.Tick(s, Dt);
            PickupBuffs.Grant(s, PickupBuffKind.MeleeCooldown, 1f, 0f, PickupBuffStacking.Refresh);
            Assert.AreEqual(1f, s.meleeCooldownBuffTimer, 1e-4f);
            PickupBuffs.Grant(s, PickupBuffKind.MeleeCooldown, 1f, 0f, PickupBuffStacking.Add);
            Assert.AreEqual(2f, s.meleeCooldownBuffTimer, 1e-4f);
            for (int i = 0; i < 5; i++) PickupBuffs.Grant(s, PickupBuffKind.Shield, 0f, 1f, PickupBuffStacking.Add, 2f);
            Assert.AreEqual(2, s.shieldCharges);
            Assert.IsTrue(c.TryAbsorbHitWithShield());
            Assert.IsTrue(c.TryAbsorbHitWithShield());
            Assert.IsFalse(c.TryAbsorbHitWithShield());

            // Buffs affect parry duration/cooldown and respawn clears unless keepOnDeath is set.
            cfg.parryDuration = 0.5f;
            cfg.pickupBuffs.parryDurationMultiplier = 2f;
            PickupBuffs.Grant(s, PickupBuffKind.ParryBoost, 0f, 0f);
            _h.Step(c, Dt, InputFrame.BTN_BLOCK, InputFrame.BTN_BLOCK);
            Assert.AreEqual(1f, s.parryTimer, 1e-4f);
            c.BreakParry();
            Assert.IsFalse(c.IsParrying);

            PickupBuffs.Grant(s, PickupBuffKind.Jetpack, 0f, 4f);
            Assert.AreEqual(0f, c.BuildRespawnState(Vector3.zero, 0f, 0f).jetpackFuel);
            cfg.pickupBuffs.keepOnDeath = true;
            Assert.AreEqual(4f, c.BuildRespawnState(Vector3.zero, 0f, 0f).jetpackFuel);

            // Stamina upgrades live in MoveData and leave MovementConfig untouched.
            var cap = _h.Track(ScriptableObject.CreateInstance<MaxStaminaUpgradeEffectDefinition>());
            var reg = _h.Track(ScriptableObject.CreateInstance<StaminaRegenUpgradeEffectDefinition>());
            float baseMax = cfg.maxStamina;
            float baseRegen = cfg.deadlock.staminaRegenRate;
            var ctx = new PickupEffectContext(null, null, null, new PickupEffectTarget(c.gameObject, c, null), true);
            Assert.IsTrue(cap.TryApply(ctx) && reg.TryApply(ctx));
            Assert.AreEqual(baseMax + 2f, c.MaxStamina);
            Assert.AreEqual(baseRegen + 1f, c.StaminaRegenRate, 1e-5f);
            Assert.AreEqual(baseMax, cfg.maxStamina);
            Assert.AreEqual(baseRegen, cfg.deadlock.staminaRegenRate);
        }

        [Test]
        public void WorldPickup_RespectsPunchOnlyAndTouchOnlyClaimModes() {
            SurfCharacter c = _h.CreateCharacter(withFloor: true, withCombat: true);
            c.movementConfig.heavyMeleeCooldown = 0f;
            c.enemyLayerMask = 1 << 30;

            PickupWorldItem punchItem = CreateWorldPickup(c.moveData.origin + Vector3.forward * 6f, PickupBuffKind.Shield, PickupClaimMode.Punch);
            int punchClaimed = 0;
            punchItem.Consumed += _ => punchClaimed++;
            punchItem.SendMessage("OnTriggerEnter", c.collider);
            Assert.AreEqual(0, punchClaimed, "touch does not claim punch-only pickup");
            ReleaseAndMeasureLunge(c, c.movementConfig.heavyMeleeMinCharge);
            Assert.AreEqual(1, punchClaimed, "punch claims punch-only pickup");
            Assert.IsTrue(PickupBuffs.ShieldActive(c.moveData));

            PickupWorldItem touchItem = CreateWorldPickup(c.moveData.origin + Vector3.forward * 12f, PickupBuffKind.Jetpack, PickupClaimMode.Touch);
            int touchClaimed = 0;
            touchItem.Consumed += _ => touchClaimed++;
            Assert.IsFalse(touchItem.TryPunch(c), "punch does not claim touch-only pickup");
            touchItem.SendMessage("OnTriggerEnter", c.collider);
            Assert.AreEqual(1, touchClaimed);
            Assert.IsTrue(PickupBuffs.HasJetpackFuel(c.moveData));
        }

        ///// Helpers /////

        private SurfCharacter CreateKnockbackCharacter(Vector3? offset = null, float yaw = 0f, bool withCombat = false) {
            Vector3 pos = new Vector3(600f, 51f, 0f) + (offset ?? Vector3.zero);
            if (GameObject.Find("KbFloor") == null)
                _h.Box("KbFloor", new Vector3(600f, 49.5f, 0f), new Vector3(120f, 1f, 120f));
            SurfCharacter c = _h.CreateCharacter(position: pos, withFloor: false, withCombat: withCombat, yaw: yaw);
            c.punchableLayers = 0;
            c.movementConfig.combat.mode = CombatMode.Knockback;
            c.movementConfig.combat.hitlagEnabled = false;
            return c;
        }

        private static void HookKnockback(SurfCharacter victim, System.Action onHit) {
            victim.playerHurtboxComponent.OnTakeHit += hb => {
                onHit();
                Vector3 launch = KnockbackMath.Launch(0f, hb.definition.launchBase, hb.definition.launchScaling, hb.launchDirection, 1f) * hb.launchScale;
                victim.ReceiveLaunch(launch, Dt);
            };
        }

        private static void StartLungeState(SurfCharacter c, float yaw) {
            MoveData s = c.moveData;
            s.moveType = MoveType.HeavyMelee;
            s.meleeKind = MoveData.MeleeKind.Heavy;
            s.meleeState = MoveData.MeleeState.Lunging;
            s.meleeTimer = 0f;
            s.meleeLungeDuration = c.movementConfig.heavyMeleeLungeDuration;
            s.viewAngles = new Vector3(0f, yaw, 0f);
            s.velocity = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward * 30f;
        }

        private float ReleaseAndMeasureLunge(SurfCharacter c, float chargeSeconds) {
            int guard = 0;
            while (c.moveData.meleeState != MoveData.MeleeState.Charging && guard++ < 400)
                _h.Step(c, Dt, InputFrame.BTN_MELEE);
            while (c.moveData.meleeTimer < chargeSeconds && c.moveData.meleeState == MoveData.MeleeState.Charging && guard++ < 800)
                _h.Step(c, Dt, InputFrame.BTN_MELEE);
            if (c.moveData.meleeState == MoveData.MeleeState.Charging)
                _h.Step(c, Dt, 0);
            Assert.AreEqual(MoveData.MeleeState.Lunging, c.moveData.meleeState);
            float planned = new Vector2(c.moveData.velocity.x, c.moveData.velocity.z).magnitude * c.moveData.meleeLungeDuration;
            guard = 0;
            while (c.moveData.moveType == MoveType.HeavyMelee && guard++ < 400)
                _h.Step(c, Dt, 0);
            return planned;
        }

        private PickupWorldItem CreateWorldPickup(Vector3 position, PickupBuffKind buff, PickupClaimMode mode) {
            var effect = _h.Track(ScriptableObject.CreateInstance<BuffPickupEffectDefinition>());
            TestHarness.SetPrivateField(effect, "buff", buff);
            var def = _h.Track(ScriptableObject.CreateInstance<PickupDefinition>());
            TestHarness.SetPrivateField(def, "effect", effect);
            TestHarness.SetPrivateField(def, "claimMode", mode);

            var root = _h.Track(new GameObject("TestPickup"));
            root.SetActive(false);
            root.transform.position = position;
            GameObject visual = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            Object.DestroyImmediate(visual.GetComponent<Collider>());
            visual.transform.SetParent(root.transform, false);
            visual.transform.localScale = Vector3.one * 0.5f;
            PickupWorldItem item = root.AddComponent<PickupWorldItem>();
            root.SetActive(true);
            item.Initialize(def, null);
            Physics.SyncTransforms();
            return item;
        }
    }
}
