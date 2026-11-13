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
            Assert.AreEqual(10f, _motor.moveData.origin.y, 0.0001f);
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

    }
}
