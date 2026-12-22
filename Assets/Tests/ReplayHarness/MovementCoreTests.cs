using Fragsurf.Movement;
using NUnit.Framework;
using UnityEngine;

namespace Fragsurf.ReplayHarness {

    /// <summary>
    /// Core movement mechanics and collision motor invariants.
    /// Tests config-driven behavior rather than brittle hardcoded tuning spreadsheets.
    /// </summary>
    public class MovementCoreTests {
        private TestHarness _h;
        private TestHarness.TestMotor _motor;
        private MovementConfig _config;
        private SurfController _controller;

        private MoveData S => _motor.moveData;
        private float HorizontalSpeed => new Vector3(S.velocity.x, 0f, S.velocity.z).magnitude;

        [SetUp]
        public void SetUp() {
            _h = new TestHarness();
            _motor = _h.CreateMotor(out _config, out _controller);
        }

        [TearDown]
        public void TearDown() => _h.DisposeImmediate();

        private void Tick(float dt = TestHarness.Dt60) {
            _controller.ProcessMovement(_motor, _config, dt);
            S.wishJumpDown = S.wishDash = false;
            S.dashStartedThisFrame = S.doubleJumpedThisFrame = false;
        }

        private void SetAirborne(Vector3 velocity, float y = 60f) {
            S.origin = new Vector3(0f, y, 0f);
            S.grounded = false;
            S.velocity = velocity;
            Physics.SyncTransforms();
        }

        ///// Core movement mechanics /////

        [Test]
        public void GroundWalk_AcceleratesToWalkSpeedAndStopsOnRelease() {
            S.verticalAxis = 1f;
            for (int i = 0; i < 60; i++) Tick();
            Assert.AreEqual(_config.deadlock.walkSpeed, HorizontalSpeed, 1e-3f, "reaches configured walk speed");

            S.verticalAxis = 0f;
            for (int i = 0; i < 60; i++) Tick();
            Assert.Less(HorizontalSpeed, 0.05f, "ground friction brings player to rest");
        }

        [Test]
        public void Jumps_GroundAirAndWallJumpFollowStaminaAndDirectionRules() {
            // Ground jump leaves floor with upward velocity and keeps horizontal momentum.
            S.velocity = Vector3.forward * 6f;
            S.wishJump = S.wishJumpDown = true;
            Tick();
            S.wishJump = false;
            Assert.IsFalse(S.grounded);
            Assert.Greater(S.velocity.y, 0f);
            Assert.Greater(HorizontalSpeed, 5f);

            // Air jump spends stamina and adds velocity along input.
            SetAirborne(new Vector3(0f, -3f, 0f));
            S.jumpCount = 1;
            S.jumpTimer = 1f;
            S.stamina = 3f;
            S.horizontalAxis = 1f;
            S.wishJumpDown = true;
            Tick();
            Assert.Greater(S.velocity.y, 0f);
            Assert.Greater(S.velocity.x, 0f);
            Assert.AreEqual(2f, S.stamina, 1e-4f);

            // First wall jump is free, pushes off the wall normal, and preserves air jump count.
            SetAirborne(new Vector3(0f, -2f, 0f));
            _h.Box("Wall", new Vector3(0f, 60f, 1.05f), new Vector3(10f, 10f, 1f));
            Physics.SyncTransforms();
            S.horizontalAxis = 0f;
            S.jumpCount = 1;
            S.stamina = 3f;
            S.wishJumpDown = true;
            Tick();
            Assert.Less(S.velocity.z, -1f, "pushes away from +z wall");
            Assert.Greater(S.velocity.y, 0f);
            Assert.AreEqual(3f, S.stamina, 1e-4f, "first wall jump is free");
            Assert.AreEqual(1, S.consecutiveWallJumps);
            Assert.AreEqual(1, S.jumpCount, "air jump stays available");
        }

        [Test]
        public void Dashes_GroundDashAirDashDashJumpAndDashSlideWork() {
            // Ground dash redirects along input at dash speed.
            _config.dashCooldown = 0f;
            S.velocity = Vector3.forward * _config.deadlock.walkSpeed;
            S.horizontalAxis = 1f;
            S.wishDash = true;
            Tick();
            Assert.IsTrue(S.isDashing);
            Assert.Greater(S.velocity.x, _config.deadlock.walkSpeed);
            Assert.AreEqual(0f, S.velocity.z, 1e-3f);

            // Dash-slide enters sliding on crouch request during a ground dash.
            S.horizontalAxis = 0f;
            S.slideRequested = true;
            for (int i = 0; i < 20 && !S.sliding; i++) Tick();
            Assert.IsTrue(S.sliding);

            // Dash-jump inside window launches faster and spends an extra stamina point.
            _motor = _h.CreateMotor(out _config, out _controller, floorCenter: new Vector3(0f, -0.5f, 300f));
            S.verticalAxis = 1f;
            S.wishDash = true;
            Tick();
            for (int i = 1; i < 19; i++) Tick();
            float staminaBefore = S.stamina;
            S.wishJump = S.wishJumpDown = true;
            Tick();
            S.wishJump = false;
            Assert.IsFalse(S.grounded);
            Assert.Greater(S.velocity.y, 0f);
            Assert.AreEqual(staminaBefore - 1f, S.stamina, 0.05f);

            // Air dash suspends gravity while accelerating forward.
            SetAirborne(Vector3.forward * 5f);
            _config.dashCooldown = 0f;
            S.dashCooldownTimer = 0f;
            S.canAirDash = true;
            S.stamina = 3f;
            S.verticalAxis = 1f;
            S.wishDash = true;
            Tick();
            Assert.IsTrue(S.airDashing);
            float startY = S.origin.y;
            for (int i = 0; i < 10; i++) Tick();
            Assert.AreEqual(startY, S.origin.y, 0.05f, "gravity suspended during air dash");
            Assert.Greater(HorizontalSpeed, 8f);
        }

        [Test]
        public void Mantle_ClimbsLedgeAndRespectsJumpGate() {
            float height = 66f * DeadlockMovementConfig.Unit;
            _h.Box("Ledge", new Vector3(0f, height * 0.5f, 1.52f), new Vector3(4f, height, 2f));
            Physics.SyncTransforms();

            // With mantleRequiresJump enabled, pushing alone does not mantle until jump is held.
            _config.deadlock.mantleRequiresJump = true;
            S.verticalAxis = 1f;
            for (int i = 0; i < 20; i++) Tick();
            Assert.IsFalse(S.mantling);

            S.wishJump = S.wishJumpDown = true;
            Tick();
            S.wishJump = false;
            Assert.IsTrue(S.mantling, "holding jump starts mantle");

            int ticks = 0;
            while (S.mantling && ticks++ < 100) Tick();
            Tick(); // settle on top of the ledge
            Assert.IsFalse(S.mantling, "mantle completes");
            Assert.IsTrue(S.grounded, "lands on top of ledge");
            Assert.Greater(S.origin.y, height + 0.5f);
        }

        ///// Collision motor invariants /////

        [Test]
        public void Walls_StopFastSlideAndPreserveTangentialMotion() {
            // Thin wall stops a fast slide without letting stale speed restore on the next tick.
            GameObject thin = _h.Box("ThinWall", new Vector3(0f, 2f, 1f), new Vector3(10f, 4f, 0.02f));
            Physics.SyncTransforms();
            S.velocity = Vector3.forward * 50f;
            S.slideRequested = true;
            Tick();
            Assert.Less(S.origin.z, 0.51f);
            Assert.AreEqual(0f, S.velocity.z, 1e-3f);
            Tick();
            Assert.Less(S.origin.z, 0.51f);
            Assert.IsFalse(S.sliding);

            // Oblique wall contact preserves tangential velocity while cancelling normal velocity.
            Object.DestroyImmediate(thin);
            _h.Box("Wall", new Vector3(0f, 2f, 1f), new Vector3(10f, 4f, 0.1f));
            Physics.SyncTransforms();
            S.origin = new Vector3(0f, 1f, 0f);
            S.velocity = new Vector3(15f, 0f, 40f);
            S.slideRequested = true;
            Tick();
            Assert.Greater(S.origin.x, 0.2f);
            Assert.Less(S.origin.z, 0.46f);
            Assert.Greater(S.velocity.x, 14f);
            Assert.AreEqual(0f, S.velocity.z, 1e-3f);
        }

        [Test]
        public void Crouch_KeepsFeetFixedBlocksUnderCeilingAndRestoresOnReplay() {
            MoveData standingSnapshot = S.Clone();
            S.slideRequested = true;
            _controller.Crouch(_motor, _config, TestHarness.Dt60);
            Assert.IsTrue(S.crouching);
            Assert.AreEqual(0.5f, S.origin.y, 1e-3f);

            // Low ceiling prevents standing back up.
            GameObject ceiling = _h.Box("Ceiling", new Vector3(0f, 1.6f, 0f), new Vector3(3f, 0.2f, 3f));
            Physics.SyncTransforms();
            S.slideRequested = false;
            _controller.Crouch(_motor, _config, TestHarness.Dt60);
            Assert.IsTrue(S.crouching);
            Assert.AreEqual(1f, ((BoxCollider)_motor.collider).size.y, 1e-4f);

            // Replaying from standing snapshot restores full collider height and origin.
            Object.DestroyImmediate(ceiling);
            Physics.SyncTransforms();
            _motor.moveData = standingSnapshot;
            _controller.Crouch(_motor, _config, TestHarness.Dt60);
            Assert.AreEqual(2f, ((BoxCollider)_motor.collider).size.y, 1e-4f);
            Assert.AreEqual(1f, S.origin.y, 1e-4f);
        }

        [Test]
        public void StepsAndSlopes_TraverseSmallStepAndLandOnWalkableRamp() {
            GameObject step = _h.Box("Step", new Vector3(0f, 0.1f, 1f), new Vector3(5f, 0.2f, 1f));
            Physics.SyncTransforms();
            S.useStepOffset = true;
            S.stepOffset = 0.3f;
            S.velocity = Vector3.forward * 15f;
            S.slideRequested = true;
            Tick();
            Assert.Greater(S.origin.y, 1.15f);
            Assert.Greater(S.origin.z, 0.2f);

            Object.DestroyImmediate(step);
            _motor = _h.CreateMotor(out _config, out _controller, withFloor: false);
            GameObject ramp = _h.Box("Ramp", new Vector3(0f, 2f, 8f), new Vector3(10f, 1f, 20f));
            ramp.transform.rotation = Quaternion.Euler(-30f, 0f, 0f);
            Physics.SyncTransforms();
            S.origin = new Vector3(0f, 1f, 2f);
            S.velocity = Vector3.forward * 15f;
            S.grounded = true;
            S.jumpTimer = 1f;
            S.wishJump = S.wishJumpDown = true;
            Tick();
            S.wishJump = false;
            Assert.IsFalse(S.grounded);

            bool landed = false;
            for (int i = 0; i < 30 && !landed; i++) {
                Tick();
                landed = S.grounded;
            }
            Assert.IsTrue(landed, "must land on walkable ramp while rising");
            Assert.AreSame(ramp, _motor.groundObject);
            Assert.Greater(S.velocity.y, 0f);
        }

        [Test]
        public void BounceSurface_LaunchesOnceRefreshesAirMovesAndRespectsFaceAngle() {
            BounceSurface pad = _h.Box("Pad", new Vector3(0f, 0.05f, 0f), new Vector3(4f, 0.1f, 4f)).AddComponent<BounceSurface>();
            pad.bounciness = 0.8f;
            Physics.SyncTransforms();

            // Falling onto pad bounces once and refreshes air jump/dash.
            S.origin = new Vector3(0f, 3.1f, 0f);
            S.grounded = false;
            S.velocity = new Vector3(3f, -20f, 0f);
            S.canAirDash = false;
            S.jumpCount = 2;
            float impact = 0f;
            for (int i = 0; i < 30 && S.velocity.y <= 0f; i++) {
                impact = -S.velocity.y;
                Tick();
            }
            Assert.That(S.velocity.y, Is.InRange(impact * 0.8f - 0.5f, impact * 0.8f + 0.5f));
            Assert.IsTrue(S.canAirDash);
            Assert.AreEqual(0, S.jumpCount);
            float rising = S.velocity.y;
            Tick();
            Assert.AreEqual(rising - _config.deadlock.gravity * TestHarness.Dt60, S.velocity.y, 0.01f, "no second launch");

            // Vertical bounce surface obeys faceAngle.
            Object.DestroyImmediate(pad.gameObject);
            BounceSurface wall = _h.Box("BounceWall", new Vector3(0f, 2f, 1f), new Vector3(10f, 4f, 0.1f)).AddComponent<BounceSurface>();
            Physics.SyncTransforms();
            S.origin = new Vector3(0f, 1f, 0f);
            S.grounded = true;
            S.velocity = Vector3.forward * 40f;
            MoveData beforeWall = S.Clone();
            Tick();
            Assert.AreEqual(0f, S.velocity.z, 1e-3f, "default faceAngle rejects vertical wall");

            wall.faceAngle = 180f;
            _motor.moveData = beforeWall;
            Tick();
            Assert.Less(S.velocity.z, -10f, "faceAngle 180 bounces off vertical wall");
        }
    }
}
