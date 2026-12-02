using System.Collections.Generic;
using Fragsurf.Combat;
using Fragsurf.Movement;
using NUnit.Framework;
using UnityEngine;

namespace Fragsurf.ReplayHarness {
    // The experimental abilities (MovementConfig.experimental). They are off by default, so each
    // test switches on the one it covers. Values are the code defaults; tuning is on the prefab.
    public class ExperimentalAbilityTests {
        private const float Dt = 1f / 64f;
        private readonly List<GameObject> _objects = new List<GameObject>();

        private sealed class Motor : ISurfControllable {
            public MoveData moveData { get; set; }
            public MoveType moveType => moveData.moveType;
            public Collider collider { get; set; }
            public GameObject groundObject { get; set; }
            public Vector3 forward => Vector3.forward;
            public Vector3 right => Vector3.right;
            public Vector3 up => Vector3.up;
            public Vector3 baseVelocity => Vector3.zero;
        }

        private GameObject Box(string name, Vector3 position, Vector3 size, bool trigger = false) {
            GameObject go = new GameObject(name);
            go.transform.position = position;
            BoxCollider box = go.AddComponent<BoxCollider>();
            box.size = size;
            box.isTrigger = trigger;
            _objects.Add(go);
            return go;
        }

        [TearDown]
        public void TearDown() {
            foreach (GameObject go in _objects) Object.DestroyImmediate(go);
            _objects.Clear();
        }

        ///// Movement-only abilities, on the bare motor /////

        private Motor _motor;
        private MovementConfig _config;
        private SurfController _controller;
        private MoveData S => _motor.moveData;

        private void SetUpMotor() {
            Box("Floor", new Vector3(0f, -0.5f, 0f), new Vector3(200f, 1f, 200f));
            GameObject player = Box("Motor", new Vector3(0f, 1f, 0f), new Vector3(1f, 2f, 1f), true);
            _motor = new Motor {
                collider = player.GetComponent<Collider>(),
                moveData = new MoveData { origin = new Vector3(0f, 1f, 0f), grounded = true, stamina = 3f, canAirDash = true, jumpTimer = 1f }
            };
            _config = new MovementConfig();
            _controller = new SurfController();
            Physics.SyncTransforms();
        }

        private void Tick() {
            _controller.ProcessMovement(_motor, _config, Dt);
            S.wishJumpDown = false;
        }

        private void GroundJump(bool keepHeld) {
            S.wishJump = S.wishJumpDown = true;
            Tick();
            Assert.IsFalse(S.grounded);
            Assert.AreEqual(1, S.jumpCount);
            S.wishJump = keepHeld;
        }

        [Test]
        public void Jetpack_HeldJumpThrustsAndBlocksTheAirJumpUntilItRunsOut() {
            SetUpMotor();
            JetpackConfig jetpack = _config.experimental.jetpack;
            jetpack.enabled = true;
            GroundJump(keepHeld: true);
            int ticks = 0;
            while (S.jetpackTimer <= 0f && ticks++ < 40) Tick();
            Assert.AreEqual(Mathf.CeilToInt(jetpack.holdDelay / Dt), ticks, "starts once jump has been held for the delay");

            for (int i = 0; i < 30; i++) Tick();
            Assert.AreEqual(jetpack.maxRiseSpeed, S.velocity.y, 0.001f, "thrust holds the rise speed against gravity");

            // Let go and press again while it lasts: no air jump, the press thrusts.
            S.wishJump = false;
            for (int i = 0; i < 5; i++) Tick();
            Assert.Less(S.velocity.y, jetpack.maxRiseSpeed, "gravity is back while jump is released");
            S.wishJump = S.wishJumpDown = true;
            Tick();
            Assert.AreEqual(1, S.jumpCount);
            Assert.AreEqual(3f, S.stamina, 1e-5f);

            int guard = 0;
            while (S.jetpackTimer > 0f && guard++ < 400) Tick();
            Assert.AreEqual(0f, S.jetpackTimer);
            Assert.AreEqual(Mathf.RoundToInt(jetpack.duration / Dt), 30 + 5 + 1 + guard, 2, "lasts for its duration");

            // After it has run out, a press is an air jump again; holding does not restart it.
            S.wishJump = false;
            Tick();
            S.wishJump = S.wishJumpDown = true;
            Tick();
            Assert.AreEqual(2, S.jumpCount);
            Assert.AreEqual(2f, S.stamina, 1e-5f);
            for (int i = 0; i < 30; i++) Tick();
            Assert.AreEqual(0f, S.jetpackTimer, "once per airtime");
        }

        [Test]
        public void Jetpack_TappedJumpLeavesTheAirJumpAlone() {
            SetUpMotor();
            _config.experimental.jetpack.enabled = true;
            GroundJump(keepHeld: false);
            for (int i = 0; i < 20; i++) Tick();
            Assert.IsFalse(S.jetpackUsed);
            S.wishJump = S.wishJumpDown = true;
            Tick();
            Assert.AreEqual(2, S.jumpCount, "the jetpack never started, so the press air jumps");
            // Holding on after the air jump starts the jetpack.
            for (int i = 0; i < 20; i++) Tick();
            Assert.Greater(S.jetpackTimer, 0f);
        }

        [Test]
        public void Jetpack_OffByDefault() {
            SetUpMotor();
            GroundJump(keepHeld: true);
            for (int i = 0; i < 40; i++) Tick();
            Assert.AreEqual(0f, S.jetpackTimer);
            Assert.IsFalse(S.jetpackUsed);
        }

        [Test]
        public void SlamDive_TurnsTowardTheCameraInsideItsConeAndKeepsSpeed() {
            SetUpMotor();
            SlamConfig slam = _config.experimental.slam;
            S.origin = new Vector3(0f, 60f, 0f);
            S.grounded = false;
            S.moveType = MoveType.HeavyMelee;
            S.meleeKind = MoveData.MeleeKind.Slam;
            S.meleeState = MoveData.MeleeState.Lunging;
            Vector3 start = Quaternion.Euler(45f, 0f, 0f) * Vector3.forward * 30f;
            S.slamVelocity = S.velocity = start;
            // The camera swings 90 degrees to the side: further than the dive may turn.
            S.viewAngles = new Vector3(45f, 90f, 0f);
            Physics.SyncTransforms();
            Tick();
            Assert.AreEqual(slam.turnRate * Dt, Vector3.Angle(start, S.velocity), 0.01f, "turns at the turn rate");
            for (int i = 0; i < 25; i++) Tick();
            Assert.AreEqual(slam.redirectAngle, Vector3.Angle(start, S.velocity), 0.01f, "stops at the edge of the cone");
            Assert.AreEqual(30f, S.velocity.magnitude, 0.001f, "no gravity or drag during the dive");
            Assert.Greater(S.velocity.x, 0f, "toward the camera");
        }

        ///// Abilities with a state machine, on a full character /////

        // A character with no network components, 6 m above a floor of its own. Without a
        // NetworkedCharacter it resolves hits itself, like the host does.
        private SurfCharacter CreateCharacter(out Vector3 floorTop) {
            Vector3 position = new Vector3(0f, 200f, 0f);
            floorTop = new Vector3(0f, 194f, 0f);
            Box("AbilityFloor", floorTop + Vector3.down * 0.5f, new Vector3(100f, 1f, 100f));
            GameObject root = new GameObject("AbilityCharacter");
            _objects.Add(root);
            root.SetActive(false);
            root.transform.position = position;
            GameObject view = new GameObject("View");
            view.transform.SetParent(root.transform, false);
            PlayerAiming aiming = view.AddComponent<PlayerAiming>();
            aiming.bodyTransform = view.transform;
            aiming.enabled = false;
            SurfCharacter character = root.AddComponent<SurfCharacter>();
            character.viewTransform = view.transform;
            character.playerRotationTransform = view.transform;
            character.enemyLayerMask = 1;
            root.SetActive(true);
            character.enabled = false;
            Physics.SyncTransforms();
            return character;
        }

        // A hurtbox on a trigger, so it never blocks movement. Returns a counter of hits taken.
        private int[] Target(Vector3 position) {
            GameObject target = Box("Target", position, Vector3.one, trigger: true);
            int[] hits = new int[1];
            target.AddComponent<Hurtbox>().OnTakeHit += _ => hits[0]++;
            Physics.SyncTransforms();
            return hits;
        }

        private int _frame;

        private MoveData Step(SurfCharacter character, byte buttons, byte justPressed = 0, float yaw = 0f, float pitch = 0f, bool sideEffects = true) {
            InputFrame input = InputFrame.Create(++_frame, 1, buttons, 0, 0, justPressed, yaw, pitch);
            return character.SimulationTick(character.moveData, input, Dt, sideEffects);
        }

        // Charges the punch for about chargeSeconds and releases it (a full charge releases itself).
        // Returns the charge fraction the lunge started with.
        private float ReleasePunch(SurfCharacter character, float chargeSeconds) {
            MovementConfig config = character.movementConfig;
            int guard = 0;
            while (character.moveData.meleeState != MoveData.MeleeState.Charging && guard++ < 400)
                Step(character, InputFrame.BTN_MELEE);
            while (character.moveData.meleeTimer < chargeSeconds &&
                   character.moveData.meleeState == MoveData.MeleeState.Charging && guard++ < 800)
                Step(character, InputFrame.BTN_MELEE);
            float charge = 1f;
            if (character.moveData.meleeState == MoveData.MeleeState.Charging) {
                charge = Mathf.InverseLerp(config.heavyMeleeMinCharge, config.heavyMeleeChargeTime, character.moveData.meleeTimer + Dt);
                Step(character, 0);
            }
            Assert.AreEqual(MoveData.MeleeState.Lunging, character.moveData.meleeState);
            return charge;
        }

        // Speed times duration of the lunge that just started; then runs it to its end and checks
        // it lasted that long.
        private float PlannedLungeDistance(SurfCharacter character) {
            MoveData s = character.moveData;
            float duration = s.meleeLungeDuration;
            float planned = new Vector2(s.velocity.x, s.velocity.z).magnitude * duration;
            int ticks = 0;
            while (character.moveData.meleeState == MoveData.MeleeState.Lunging && ticks++ < 400)
                Step(character, 0);
            Assert.AreEqual(MoveData.MeleeState.Recovery, character.moveData.meleeState);
            Assert.AreEqual(duration / Dt, ticks, 1.001f, "the lunge lasts its planned duration");
            return planned;
        }

        [Test]
        public void ChargePunch_DistanceFollowsTheCharge() {
            SurfCharacter character = CreateCharacter(out _);
            MovementConfig config = character.movementConfig;
            ChargePunchConfig punch = config.experimental.chargePunch;
            punch.enabled = true;
            config.heavyMeleeCooldown = 0f;

            float charge = ReleasePunch(character, config.heavyMeleeMinCharge);
            Assert.Less(charge, 0.1f);
            Assert.AreEqual(Mathf.Lerp(punch.distance.x, punch.distance.y, charge), PlannedLungeDistance(character), 0.01f);

            charge = ReleasePunch(character, (config.heavyMeleeMinCharge + config.heavyMeleeChargeTime) * 0.5f);
            Assert.AreEqual(0.5f, charge, 0.05f);
            Assert.AreEqual(Mathf.Lerp(punch.distance.x, punch.distance.y, charge), PlannedLungeDistance(character), 0.01f);

            charge = ReleasePunch(character, config.heavyMeleeChargeTime + 1f);
            Assert.AreEqual(1f, charge);
            Assert.AreEqual(punch.distance.y, PlannedLungeDistance(character), 0.01f);
        }

        [Test]
        public void ChargePunch_SpeedShareSplitsTheDistanceBetweenSpeedAndDuration() {
            MovementConfig config = new MovementConfig();
            ChargePunchConfig punch = config.experimental.chargePunch;
            float baseSpeed = 30f, baseDuration = 0.4f;
            punch.distance = new Vector2(6f, 24f);

            punch.speedShare = 0f;
            float speed = baseSpeed, duration = baseDuration;
            punch.Resolve(1f, ref speed, ref duration);
            Assert.AreEqual(baseSpeed, speed, 1e-4f);
            Assert.AreEqual(0.8f, duration, 1e-4f);

            punch.speedShare = 1f;
            speed = baseSpeed; duration = baseDuration;
            punch.Resolve(0f, ref speed, ref duration);
            Assert.AreEqual(15f, speed, 1e-4f);
            Assert.AreEqual(baseDuration, duration, 1e-4f);
        }

        [Test]
        public void ChargePunch_OffKeepsTheFixedLunge() {
            SurfCharacter character = CreateCharacter(out _);
            MovementConfig config = character.movementConfig;
            config.heavyMeleeCooldown = 0f;
            float fixedDistance = config.heavyMeleeBaseSpeed * config.heavyMeleeSpeedMultiplier * config.heavyMeleeLungeDuration;
            ReleasePunch(character, config.heavyMeleeMinCharge);
            Assert.AreEqual(fixedDistance, PlannedLungeDistance(character), 0.01f);
            ReleasePunch(character, config.heavyMeleeChargeTime + 1f);
            Assert.AreEqual(fixedDistance, PlannedLungeDistance(character), 0.01f);
        }

        [Test]
        public void Slam_DivesAtTheCameraPitchAndItsLandingHitsNearbyTargetsOnce() {
            SurfCharacter character = CreateCharacter(out Vector3 floorTop);
            SlamConfig slam = character.movementConfig.experimental.slam;
            slam.enabled = true;
            // Lands about 2.9 m ahead from 5 m up at 60 degrees; one target inside the shockwave, one outside.
            int[] near = Target(floorTop + new Vector3(0f, 0.5f, 5f));
            int[] far = Target(floorTop + new Vector3(0f, 0.5f, 20f));

            // A tap: the wind-up still runs its shortest time before the dive.
            Step(character, InputFrame.BTN_SLAM, InputFrame.BTN_SLAM, pitch: 60f);
            MoveData s = character.moveData;
            Assert.AreEqual(MoveType.HeavyMelee, s.moveType);
            Assert.AreEqual(MoveData.MeleeKind.Slam, s.meleeKind);
            Assert.AreEqual(MoveData.MeleeState.Charging, s.meleeState);
            int ticks = 0;
            while (character.moveData.meleeState == MoveData.MeleeState.Charging && ticks++ < 60)
                Step(character, 0, pitch: 60f);
            s = character.moveData;
            Assert.AreEqual(MoveData.MeleeState.Lunging, s.meleeState);
            Assert.AreEqual(Mathf.CeilToInt(slam.minCharge / Dt), ticks);
            Assert.AreEqual(60f, Vector3.Angle(Vector3.forward, s.slamVelocity), 0.01f);
            Assert.AreEqual(slam.diveSpeed.x, s.slamVelocity.magnitude, 0.5f, "a tap dives at the low end of the speed range");

            MoveData beforeLanding = null;
            int guard = 0;
            while (character.moveData.meleeState == MoveData.MeleeState.Lunging && guard++ < 200) {
                beforeLanding = character.moveData.Clone();
                Step(character, 0, pitch: 60f);
            }
            s = character.moveData;
            Assert.AreEqual(MoveData.MeleeState.Recovery, s.meleeState);
            Assert.IsTrue(s.grounded, "the dive ended by landing");
            Assert.AreEqual(1, near[0]);
            Assert.AreEqual(0, far[0]);

            // Replaying the landing tick does not hit again.
            MoveData replayed = character.SimulationTick(beforeLanding.Clone(),
                InputFrame.Create(_frame, 1, 0, 0, 0, 0, 0f, 60f), Dt, false);
            Assert.AreEqual(s.origin, replayed.origin);
            Assert.AreEqual(s.velocity, replayed.velocity);
            Assert.AreEqual(1, near[0]);
        }

        [Test]
        public void Slam_WithRequiresChargesNeedsAPickupChargeAndUsesOne() {
            SurfCharacter character = CreateCharacter(out _);
            SlamConfig slam = character.movementConfig.experimental.slam;
            slam.enabled = true;
            slam.requiresCharges = true;
            slam.cooldown = 0f;

            Step(character, InputFrame.BTN_SLAM, InputFrame.BTN_SLAM);
            Assert.AreEqual(MoveType.Walk, character.moveData.moveType, "no charge, no slam");
            Step(character, 0);

            PickupBuffs.Grant(character.moveData, PickupBuffKind.Slam, 0f, 1f, PickupBuffStacking.Add, 3f);
            PickupBuffs.Grant(character.moveData, PickupBuffKind.Slam, 0f, 1f, PickupBuffStacking.Add, 3f);
            Assert.AreEqual(2, character.moveData.slamCharges, "charges stack");

            Step(character, InputFrame.BTN_SLAM, InputFrame.BTN_SLAM);
            Assert.AreEqual(MoveData.MeleeKind.Slam, character.moveData.meleeKind);
            Assert.AreEqual(MoveType.HeavyMelee, character.moveData.moveType);
            Assert.AreEqual(1, character.moveData.slamCharges, "starting a slam uses one charge");

            // Cancelled by a launch while still charging: the charge comes back.
            character.movementConfig.combat.mode = CombatMode.Knockback;
            character.ReceiveLaunch(Vector3.up * 20f, Dt);
            Assert.AreEqual(MoveType.Walk, character.moveData.moveType);
            Assert.AreEqual(2, character.moveData.slamCharges);
        }

        [Test]
        public void Slam_ChargesAreCappedByThePickup() {
            MoveData s = new MoveData();
            for (int i = 0; i < 5; i++)
                PickupBuffs.Grant(s, PickupBuffKind.Slam, 0f, 1f, PickupBuffStacking.Add, 3f);
            Assert.AreEqual(3, s.slamCharges);
            PickupBuffs.Clear(s);
            Assert.AreEqual(0, s.slamCharges);
        }

        [Test]
        public void Slam_OffByDefault() {
            SurfCharacter character = CreateCharacter(out _);
            Step(character, InputFrame.BTN_SLAM, InputFrame.BTN_SLAM);
            Assert.AreEqual(MoveType.Walk, character.moveData.moveType);
        }

        [Test]
        public void Rocket_ExplodesOnTheFloorPushesItsFirerAndReplaysIdentically() {
            SurfCharacter character = CreateCharacter(out Vector3 floorTop);
            RocketConfig rocket = character.movementConfig.experimental.rocket;
            rocket.enabled = true;
            int[] near = Target(floorTop + new Vector3(2f, 0.5f, 0f));
            int[] far = Target(floorTop + new Vector3(20f, 0.5f, 0f));

            // Fired straight down from 6 m up.
            Step(character, InputFrame.BTN_ROCKET, InputFrame.BTN_ROCKET, pitch: 90f);
            Assert.IsTrue(character.moveData.rocketActive);
            Assert.AreEqual(rocket.speed, -character.moveData.rocketVelocity.y, 0.001f);
            MoveData fired = character.moveData.Clone();
            int firedFrame = _frame;

            float fallSpeed = 0f;
            int ticks = 0;
            while (character.moveData.rocketActive && ticks++ < 300) {
                fallSpeed = character.moveData.velocity.y;
                Step(character, 0, pitch: 90f);
            }
            MoveData s = character.moveData;
            Assert.IsFalse(s.rocketActive);
            Assert.AreEqual(floorTop.y + rocket.radius, s.rocketPosition.y, 0.02f, "stops touching the floor");
            Assert.AreEqual(Mathf.RoundToInt((6.5f - rocket.radius) / rocket.speed / Dt), ticks, 1);
            Assert.Greater(s.velocity.y, fallSpeed + 4f, "the blast pushes the firer up");
            Assert.AreEqual(0f, s.velocity.x, 0.001f);
            Assert.AreEqual(1, near[0]);
            Assert.AreEqual(0, far[0]);

            // Prediction: the same inputs from the firing tick, with side effects off, give the same state.
            character.moveData = fired.Clone();
            for (int i = 1; i <= ticks; i++)
                character.SimulationTick(character.moveData, InputFrame.Create(firedFrame + i, 1, 0, 0, 0, 0, 0f, 90f), Dt, false);
            Assert.AreEqual(s.origin, character.moveData.origin);
            Assert.AreEqual(s.velocity, character.moveData.velocity);
            Assert.AreEqual(s.rocketPosition, character.moveData.rocketPosition);
            Assert.AreEqual(1, near[0], "a replay never hits other players");
        }

        [Test]
        public void Rocket_ExplodesWhenItsLifetimeEndsAndWaitsForTheCooldown() {
            SurfCharacter character = CreateCharacter(out _);
            RocketConfig rocket = character.movementConfig.experimental.rocket;
            rocket.enabled = true;
            rocket.lifetime = 0.25f;
            rocket.cooldown = 0.5f;
            // Level, with nothing in the way.
            Step(character, InputFrame.BTN_ROCKET, InputFrame.BTN_ROCKET);
            int ticks = 0;
            while (character.moveData.rocketActive && ticks++ < 100) {
                // Pressing again in flight does nothing unless detonateOnRepress is on.
                Step(character, InputFrame.BTN_ROCKET, ticks == 3 ? InputFrame.BTN_ROCKET : (byte)0);
            }
            Assert.AreEqual(Mathf.CeilToInt(rocket.lifetime / Dt), ticks);
            Assert.AreEqual(rocket.speed * ticks * Dt, character.moveData.rocketPosition.z, 0.01f);

            Step(character, InputFrame.BTN_ROCKET, InputFrame.BTN_ROCKET);
            Assert.IsFalse(character.moveData.rocketActive, "still cooling down");
            for (int i = 0; i < 20; i++) Step(character, 0);
            Step(character, InputFrame.BTN_ROCKET, InputFrame.BTN_ROCKET);
            Assert.IsTrue(character.moveData.rocketActive);
        }

        [Test]
        public void BlastPush_FallsOffToTheEdgeAndPointsAway() {
            Vector3 centre = new Vector3(1f, 2f, 3f);
            Vector3 close = SurfController.BlastPush(centre, centre + Vector3.forward * 0.04f, 4f, 10f, 0.5f, 0f);
            Assert.AreEqual(10f * (1f - 0.5f * 0.01f), close.z, 1e-4f);
            Assert.AreEqual(0f, close.x, 1e-5f);
            Vector3 half = SurfController.BlastPush(centre, centre + Vector3.right * 2f, 4f, 10f, 0.5f, 2f);
            Assert.AreEqual(7.5f, half.x, 1e-4f);
            Assert.AreEqual(1.5f, half.y, 1e-4f);
            Assert.AreEqual(Vector3.zero, SurfController.BlastPush(centre, centre + Vector3.right * 4f, 4f, 10f, 0.5f, 2f));
            Assert.AreEqual(10f, SurfController.BlastPush(centre, centre, 4f, 10f, 0.5f, 0f).y, 1e-4f, "on top of the centre pushes up");
        }
    }
}
