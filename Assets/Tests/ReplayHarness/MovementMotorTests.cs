using System.Collections.Generic;
using Fragsurf.Movement;
using Fragsurf.TraceUtil;
using NUnit.Framework;
using UnityEngine;

namespace Fragsurf.ReplayHarness {
    // The collision motor and stance: cases where a regression would let players through
    // geometry or desynchronise the collider. Movement rules are in DeadlockMovementTests.
    public class MovementMotorTests {
        private readonly List<GameObject> _objects = new List<GameObject>();
        private Motor _motor;
        private MovementConfig _config;
        private SurfController _controller;
        private const float Dt = 1f / 60f;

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

        [SetUp]
        public void SetUp() {
            Box("Floor", new Vector3(0f, -0.5f, 0f), new Vector3(200f, 1f, 200f));
            GameObject player = Box("Motor", new Vector3(0f, 1f, 0f), new Vector3(1f, 2f, 1f), true);
            _motor = new Motor {
                collider = player.GetComponent<Collider>(),
                moveData = new MoveData {
                    origin = new Vector3(0f, 1f, 0f), grounded = true,
                    slidingEnabled = true, crouchingHeight = 0.5f
                }
            };
            _config = new MovementConfig();
            _controller = new SurfController();
            Physics.SyncTransforms();
        }

        [TearDown]
        public void TearDown() {
            foreach (GameObject go in _objects) Object.DestroyImmediate(go);
            _objects.Clear();
        }

        private void Tick() => _controller.ProcessMovement(_motor, _config, Dt);

        [Test]
        public void ThinWall_StopsFastSlideAndDoesNotRestoreStaleSpeed() {
            Box("ThinWall", new Vector3(0f, 2f, 1f), new Vector3(10f, 4f, 0.02f));
            Physics.SyncTransforms();
            MoveData s = _motor.moveData;
            s.velocity = Vector3.forward * 50f;
            s.slideRequested = true;
            Tick();
            Assert.Less(s.origin.z, 0.51f);
            Assert.AreEqual(0f, s.velocity.z, 0.001f);
            Tick();
            Assert.Less(s.origin.z, 0.51f);
            Assert.IsFalse(s.sliding);
        }

        [Test]
        public void CrouchReplay_RestoresShapeAndKeepsFeetFixed() {
            MoveData snapshot = _motor.moveData.Clone();
            _motor.moveData.slideRequested = true;
            _controller.Crouch(_motor, _config, Dt);
            Assert.IsTrue(_motor.moveData.crouching);
            Assert.AreEqual(0.5f, _motor.moveData.origin.y, 0.001f);
            _motor.moveData = snapshot;
            _controller.Crouch(_motor, _config, Dt);
            Assert.AreEqual(2f, ((BoxCollider)_motor.collider).size.y);
            Assert.AreEqual(1f, _motor.moveData.origin.y);
        }

        [Test]
        public void LowCeiling_PreventsUncrouch() {
            _motor.moveData.slideRequested = true;
            _controller.Crouch(_motor, _config, Dt);
            Box("Ceiling", new Vector3(0f, 1.6f, 0f), new Vector3(3f, 0.2f, 3f));
            Physics.SyncTransforms();
            _motor.moveData.slideRequested = false;
            _controller.Crouch(_motor, _config, Dt);
            Assert.IsTrue(_motor.moveData.crouching);
            Assert.AreEqual(1f, ((BoxCollider)_motor.collider).size.y);
        }

        [Test]
        public void ChargeHover_ReplaysFromSnapshotWithoutControllerHistory() {
            MoveData s = _motor.moveData;
            s.origin.y = 10f;
            s.grounded = false;
            s.moveType = MoveType.HeavyMelee;
            s.meleeState = MoveData.MeleeState.Charging;
            s.velocity = new Vector3(0f, -8f, 15f);
            MoveData snapshot = s.Clone();
            for (int i = 0; i < 20; i++) Tick();
            MoveData expected = s.Clone();
            _motor.moveData = snapshot.Clone();
            _controller = new SurfController();
            for (int i = 0; i < 20; i++) Tick();
            Assert.AreEqual(expected.origin, _motor.moveData.origin);
            Assert.AreEqual(expected.velocity, _motor.moveData.velocity);
            // The fall is caught over a few ticks and settles to the sink speed.
            Assert.AreEqual(-_config.heavyMeleeChargeSinkSpeed, _motor.moveData.velocity.y, 0.3f);
            Assert.That(_motor.moveData.origin.y, Is.InRange(8.5f, 9.9f));
            // Horizontal momentum carries through an airborne charge.
            Assert.AreEqual(15f, _motor.moveData.velocity.z, 0.001f);
        }

        [Test]
        public void AirCharge_KeepsMomentumRegardlessOfInputAndCamera() {
            MoveData s = _motor.moveData;
            s.origin.y = 10f;
            s.grounded = false;
            s.moveType = MoveType.HeavyMelee;
            s.meleeState = MoveData.MeleeState.Charging;
            s.velocity = new Vector3(15f, 0f, 0f);
            s.verticalAxis = 1f;
            for (int i = 0; i < 30; i++) {
                _motor.moveData.viewAngles = new Vector3(0f, i * 6f, 0f);
                Tick();
            }
            Vector3 v = _motor.moveData.velocity;
            Assert.AreEqual(15f, v.x, 0.001f);
            Assert.AreEqual(0f, v.z, 0.001f);
        }

        [Test]
        public void Lunge_TurnsTowardLookYawAtTurnRateAndKeepsSpeed() {
            MoveData s = _motor.moveData;
            s.moveType = MoveType.HeavyMelee;
            s.meleeState = MoveData.MeleeState.Lunging;
            s.velocity = new Vector3(0f, 0f, 20f);
            s.viewAngles = new Vector3(0f, 90f, 0f);
            for (int i = 0; i < 30; i++) Tick();
            Vector3 v = _motor.moveData.velocity;
            float heading = Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg;
            Assert.AreEqual(_config.heavyMeleeTurnRate * 30 * Dt, heading, 0.5f);
            Assert.AreEqual(20f, new Vector2(v.x, v.z).magnitude, 0.01f);
            for (int i = 0; i < 60; i++) Tick();
            v = _motor.moveData.velocity;
            Assert.AreEqual(90f, Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg, 0.01f);
        }

        [Test]
        public void WallContact_PreservesTangentialMotion() {
            Box("Wall", new Vector3(0f, 2f, 1f), new Vector3(10f, 4f, 0.1f));
            Physics.SyncTransforms();
            _motor.moveData.velocity = new Vector3(15f, 0f, 40f);
            _motor.moveData.slideRequested = true;
            Tick();
            Assert.Greater(_motor.moveData.origin.x, 0.2f);
            Assert.Less(_motor.moveData.origin.z, 0.46f);
            Assert.Greater(_motor.moveData.velocity.x, 14f);
            Assert.AreEqual(0f, _motor.moveData.velocity.z, 0.001f);
        }

        [Test]
        public void SmallStep_IsTraversedWhenEnabled() {
            Box("Step", new Vector3(0f, 0.1f, 1f), new Vector3(5f, 0.2f, 1f));
            Physics.SyncTransforms();
            _motor.moveData.useStepOffset = true;
            _motor.moveData.stepOffset = 0.3f;
            _motor.moveData.velocity = Vector3.forward * 15f;
            _motor.moveData.slideRequested = true;
            Tick();
            Assert.Greater(_motor.moveData.origin.y, 1.15f);
            Assert.Greater(_motor.moveData.origin.z, 0.2f);
        }

        // A 30 degree ramp rising toward +z; its surface meets the floor near z = 3.5.
        private GameObject JumpFastIntoRamp() {
            GameObject ramp = Box("Ramp", new Vector3(0f, 2f, 8f), new Vector3(10f, 1f, 20f));
            ramp.transform.rotation = Quaternion.Euler(-30f, 0f, 0f);
            Physics.SyncTransforms();
            MoveData s = _motor.moveData;
            s.origin = new Vector3(0f, 1f, 2f);
            s.velocity = Vector3.forward * 15f;
            s.jumpTimer = 1f;
            s.wishJump = s.wishJumpDown = true;
            Tick();
            s.wishJump = s.wishJumpDown = false;
            Assert.IsFalse(s.grounded);
            return ramp;
        }

        [Test]
        public void JumpIntoWalkableSlope_LandsOnItWhileStillRising() {
            GameObject ramp = JumpFastIntoRamp();
            MoveData s = _motor.moveData;
            int landed = -1;
            for (int i = 0; i < 30 && landed < 0; i++) {
                Tick();
                if (s.grounded) landed = i;
            }
            Assert.GreaterOrEqual(landed, 0, "still airborne half a second after meeting the ramp");
            Assert.AreSame(ramp, _motor.groundObject);
            Assert.Greater(s.velocity.y, 0f);
        }

        [Test]
        public void UphillSlideHeldForward_EndsWhenUphillInputIsOff() {
            _config.deadlock.slideUphillInputScale = 0f;
            MoveData s = _motor.moveData;
            s.slideRequested = true;
            s.verticalAxis = 1f;
            JumpFastIntoRamp();
            bool slid = false;
            // One second: long enough for uphill friction to end the slide, short of the ramp's top.
            for (int i = 0; i < 60; i++) {
                Tick();
                slid |= s.sliding;
            }
            Assert.IsTrue(slid);
            Assert.IsFalse(s.sliding);
            Assert.IsTrue(s.grounded);
        }

        // A pad lying on the floor: its top is at y = 0.1.
        private BounceSurface Pad() {
            BounceSurface pad = Box("Pad", new Vector3(0f, 0.05f, 0f), new Vector3(4f, 0.1f, 4f)).AddComponent<BounceSurface>();
            Physics.SyncTransforms();
            return pad;
        }

        [Test]
        public void BouncePad_LaunchesAStandingPlayerAtMinSpeed() {
            BounceSurface pad = Pad();
            MoveData s = _motor.moveData;
            s.origin.y = 1.1f;
            Tick();
            Assert.IsFalse(s.grounded);
            Assert.AreEqual(pad.minSpeed - _config.deadlock.gravity * Dt, s.velocity.y, 0.01f);
        }

        [Test]
        public void BouncePad_ReturnsAFallOnceAndRefreshesAirMoves() {
            BounceSurface pad = Pad();
            pad.bounciness = 0.8f;
            MoveData s = _motor.moveData;
            s.origin.y = 3.1f;
            s.grounded = false;
            s.velocity = new Vector3(3f, -20f, 0f);
            s.canAirDash = false;
            s.jumpCount = 2;
            float impact = 0f;
            for (int i = 0; i < 30 && s.velocity.y <= 0f; i++) {
                impact = -s.velocity.y;
                Tick();
            }
            // The impact speed is the last falling speed plus up to one tick of gravity.
            Assert.That(s.velocity.y, Is.InRange(impact * 0.8f - 0.5f, impact * 0.8f + 0.5f));
            Assert.AreEqual(3f, s.velocity.x, 0.1f);
            Assert.GreaterOrEqual(s.origin.y, 1.1f);
            Assert.IsTrue(s.canAirDash);
            Assert.AreEqual(0, s.jumpCount);
            // Still within reach of the pad on the next tick, but leaving it: no second launch.
            float rising = s.velocity.y;
            Tick();
            Assert.AreEqual(rising - _config.deadlock.gravity * Dt, s.velocity.y, 0.001f);
        }

        [Test]
        public void BounceSurface_OnlyBouncesFacesWithinFaceAngle() {
            BounceSurface wall = Box("Wall", new Vector3(0f, 2f, 1f), new Vector3(10f, 4f, 0.1f)).AddComponent<BounceSurface>();
            Physics.SyncTransforms();
            MoveData snapshot = _motor.moveData.Clone();
            _motor.moveData.velocity = Vector3.forward * 40f;
            Tick();
            Assert.AreEqual(0f, _motor.moveData.velocity.z, 0.001f);

            wall.faceAngle = 180f;
            _motor.moveData = snapshot;
            _motor.moveData.velocity = Vector3.forward * 40f;
            Tick();
            // Ground friction acts before the sweep, so the wall is hit a little slower than 40 m/s.
            float impact = 40f * (1f - _config.deadlock.friction * Dt);
            Assert.AreEqual(-wall.LaunchSpeed(impact), _motor.moveData.velocity.z, 0.01f);
        }

    }
}
