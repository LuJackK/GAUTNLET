using System.Collections.Generic;
using Fragsurf.Movement;
using NUnit.Framework;
using UnityEngine;

namespace Fragsurf.ReplayHarness {
    // Blast zones (BlastZone): when a position is out, the margins of a fitted zone, which
    // colliders count as level geometry, and authored zones winning over the fitted one. The
    // ring-out itself (NetworkedCharacter.CheckBlastZoneServer, a respawn on the host) is not
    // covered here.
    public class BlastZoneTests {
        private readonly List<GameObject> _objects = new List<GameObject>();

        [SetUp]
        public void SetUp() => BlastZone.InvalidateFittedForTests();

        [TearDown]
        public void TearDown() {
            foreach (GameObject go in _objects) Object.DestroyImmediate(go);
            _objects.Clear();
            BlastZone.InvalidateFittedForTests();
        }

        [Test]
        public void IsOut_OnlyOutsideTheBox() {
            var zone = new Bounds(Vector3.zero, new Vector3(20f, 10f, 30f));
            Assert.IsFalse(BlastZone.IsOut(zone, Vector3.zero));
            Assert.IsFalse(BlastZone.IsOut(zone, new Vector3(10f, 5f, 15f)), "a position on a face is still in");
            Assert.IsTrue(BlastZone.IsOut(zone, new Vector3(10.01f, 0f, 0f)), "past +x");
            Assert.IsTrue(BlastZone.IsOut(zone, new Vector3(-10.01f, 0f, 0f)), "past -x");
            Assert.IsTrue(BlastZone.IsOut(zone, new Vector3(0f, -5.01f, 0f)), "below");
            Assert.IsTrue(BlastZone.IsOut(zone, new Vector3(0f, 5.01f, 0f)), "above");
            Assert.IsTrue(BlastZone.IsOut(zone, new Vector3(0f, 0f, 15.01f)), "past +z");
            Assert.IsTrue(BlastZone.IsOut(zone, new Vector3(0f, 0f, -15.01f)), "past -z");
        }

        [Test]
        public void Expand_AddsEachMarginOnItsOwnSide() {
            var level = new Bounds();
            level.SetMinMax(new Vector3(-10f, -1f, 0f), new Vector3(10f, 4f, 50f));
            Bounds zone = BlastZone.Expand(level, 15f, 10f, 40f);
            Assert.Less(Vector3.Distance(new Vector3(-25f, -11f, -15f), zone.min), 1e-4f, $"min {zone.min}");
            Assert.Less(Vector3.Distance(new Vector3(25f, 44f, 65f), zone.max), 1e-4f, $"max {zone.max}");
        }

        [Test]
        public void LevelGeometry_IsSolidStaticColliders() {
            BoxCollider floor = Box("Floor", Vector3.zero, new Vector3(40f, 1f, 40f));
            Assert.IsTrue(BlastZone.IsLevelGeometry(floor));

            BoxCollider trigger = Box("Trigger", Vector3.zero, Vector3.one);
            trigger.isTrigger = true;
            Assert.IsFalse(BlastZone.IsLevelGeometry(trigger), "a trigger is not level");

            BoxCollider crate = Box("Crate", Vector3.zero, Vector3.one);
            crate.gameObject.AddComponent<Rigidbody>();
            Assert.IsFalse(BlastZone.IsLevelGeometry(crate), "a physics body is not level");

            BoxCollider off = Box("Off", Vector3.zero, Vector3.one);
            off.enabled = false;
            Assert.IsFalse(BlastZone.IsLevelGeometry(off), "a disabled collider is not level");
        }

        [Test]
        public void LevelBounds_CoverEveryPieceAndIgnoreTriggers() {
            var colliders = new List<Collider> {
                Box("Floor", new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f)),
                Box("Tower", new Vector3(15f, 10f, 15f), new Vector3(2f, 20f, 2f)),
            };
            BoxCollider farTrigger = Box("Far trigger", new Vector3(500f, 0f, 0f), Vector3.one);
            farTrigger.isTrigger = true;
            colliders.Add(farTrigger);
            Physics.SyncTransforms();

            Assert.IsTrue(BlastZone.TryGetLevelBounds(colliders, out Bounds level));
            Assert.AreEqual(-20f, level.min.x, 1e-4f);
            Assert.AreEqual(20f, level.max.x, 1e-4f, "the far trigger does not stretch the level");
            Assert.AreEqual(-1f, level.min.y, 1e-4f);
            Assert.AreEqual(20f, level.max.y, 1e-4f, "the tower's top");

            Assert.IsFalse(BlastZone.TryGetLevelBounds(new[] { (Collider)farTrigger }, out _), "no level, no zone");
        }

        [Test]
        public void FittedZone_FallingOffTheFloorIsOut() {
            Box("Floor", new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            Physics.SyncTransforms();

            Assert.IsTrue(BlastZone.TryGetActive(out Bounds zone, out bool authored));
            Assert.IsFalse(authored);
            Assert.LessOrEqual(zone.min.y, -1f - BlastZone.DefaultBelowMargin + 1e-3f);

            Assert.IsFalse(BlastZone.IsOut(new Vector3(0f, 1f, 0f)), "standing on the floor");
            Assert.IsFalse(BlastZone.IsOut(new Vector3(25f, 1f, 0f)), "just past the edge, inside the margin");
            Assert.IsTrue(BlastZone.IsOut(new Vector3(25f, -12f, 0f)), "fallen below the margin");
            Assert.IsTrue(BlastZone.IsOut(new Vector3(20f + BlastZone.DefaultSideMargin + 1f, 1f, 0f)), "launched past the side");
        }

        [Test]
        public void AuthoredZones_WinOverTheFittedOne_AndAnyOfThemKeepsYouIn() {
            Box("Floor", new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            Physics.SyncTransforms();
            Vector3 justOffTheFloor = new Vector3(25f, 1f, 0f);
            Assert.IsFalse(BlastZone.IsOut(justOffTheFloor), "inside the fitted margin");

            BlastZone small = Zone("Small zone", Vector3.zero, new Vector3(44f, 20f, 44f));
            Assert.IsTrue(BlastZone.IsOut(justOffTheFloor), "the authored zone replaces the fitted one");
            Assert.IsTrue(BlastZone.TryGetActive(out _, out bool authored));
            Assert.IsTrue(authored);

            Zone("Side zone", new Vector3(30f, 0f, 0f), new Vector3(20f, 20f, 20f));
            Assert.IsFalse(BlastZone.IsOut(justOffTheFloor), "inside the second zone");
            Assert.IsTrue(BlastZone.IsOut(new Vector3(0f, -50f, 0f)), "outside both");

            Object.DestroyImmediate(small.gameObject);
            Assert.IsTrue(BlastZone.IsOut(Vector3.zero), "the removed zone no longer counts");
        }

        [Test]
        public void NoLevelGeometry_NobodyIsOut() {
            Assert.IsFalse(BlastZone.IsOut(new Vector3(0f, -10000f, 0f)));
        }

        private BoxCollider Box(string name, Vector3 centre, Vector3 size) {
            var go = new GameObject(name);
            _objects.Add(go);
            go.transform.position = centre;
            var box = go.AddComponent<BoxCollider>();
            box.size = size;
            return box;
        }

        private BlastZone Zone(string name, Vector3 centre, Vector3 size) {
            var go = new GameObject(name);
            _objects.Add(go);
            go.transform.position = centre;
            var zone = go.AddComponent<BlastZone>();
            zone.size = size;
            return zone;
        }
    }
}
