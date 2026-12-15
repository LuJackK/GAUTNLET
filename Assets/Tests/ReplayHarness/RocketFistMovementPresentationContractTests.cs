using System.Collections;
using Fragsurf.Movement;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Fragsurf.ReplayHarness {
    public class RocketFistMovementPresentationContractTests {
        [UnityTest]
        public IEnumerator DetachDropRecallAndRewindRestoreRig() {
            var rig = new GameObject("ModularGauntlet");
            var holder = new GameObject("Holder").transform;
            holder.SetParent(rig.transform);
            var pod = new GameObject("RocketPod").transform;
            pod.SetParent(holder);
            var socket = new GameObject("FistSocket").transform;
            socket.SetParent(holder);
            var fist = new GameObject("Fist");
            fist.transform.SetParent(socket);
            var visual = rig.AddComponent<GauntletFistVisual>();
            var config = new MovementConfig();
            var rocket = config.experimental.rocket;
            rocket.enabled = rocket.detachFist = true;
            var state = new MoveData { frame = 10, rocketPosition = Vector3.up * 5f };
            void Show(MoveData.FistState phase, Vector3 velocity) {
                state.fistState = phase;
                state.rocketVelocity = velocity;
                visual.Apply(state, config, fist);
                Assert.AreEqual(phase == MoveData.FistState.Attached, fist.activeSelf);
                Assert.AreEqual(!fist.activeSelf, visual.IsRenderingWorldFist);
            }

            try {
                Show(MoveData.FistState.Attached, Vector3.zero);
                state.fistState = MoveData.FistState.Charging;
                visual.Apply(state, config, fist);
                Assert.IsTrue(fist.activeSelf && !visual.IsRenderingWorldFist);
                Show(MoveData.FistState.Flying, Vector3.up);
                var debug = rig.AddComponent<AbilityVisuals>();
                state.rocketActive = true;
                debug.Apply(state, config, Vector3.zero, false, true);
                var world = GameObject.Find("ModularGauntlet_DetachedFist");
                Assert.AreEqual(socket.position, world.transform.position);
                Assert.IsEmpty(world.GetComponentsInChildren<Collider>(true));
                var jet = world.transform.Find("Exhaust").GetComponent<LineRenderer>();
                var ring = world.transform.Find("Pickup perimeter").GetComponent<LineRenderer>();
                Assert.IsTrue(jet.enabled && !ring.enabled);
                Assert.IsNotNull(ring.sharedMaterial);
                yield return null;
                Show(MoveData.FistState.Flying, Vector3.up);
                Show(MoveData.FistState.Landed, Vector3.down);
                state.rocketActive = false;
                debug.Apply(state, config, Vector3.zero, false, true);
                var blast = GameObject.Find("BlastVisual");
                Assert.IsNotNull(blast.GetComponent<MeshFilter>().sharedMesh);
                Assert.IsNull(blast.GetComponent<Collider>());
                Assert.IsNull(GameObject.Find("FistPickupRingVisual"));
                Assert.AreEqual(Vector3.zero, pod.localPosition);
                Assert.AreEqual(Vector3.zero, holder.localPosition);
                Assert.IsTrue(!jet.enabled && ring.enabled);
                state.rocketTimer = 1f;
                Show(MoveData.FistState.Landed, Vector3.zero);
                Assert.IsTrue(float.IsFinite(world.transform.rotation.w));
                Show(MoveData.FistState.Returning, Vector3.zero);
                Assert.IsTrue(jet.enabled && !ring.enabled);
                Show(MoveData.FistState.Attached, Vector3.zero);
                Assert.Less(fist.transform.localScale.y, 1f);
                state.frame = 2;
                state.rocketPosition = Vector3.left * 30f;
                Show(MoveData.FistState.Flying, Vector3.zero);
                Assert.AreEqual(state.rocketPosition, world.transform.position);
                Assert.AreEqual(Vector3.one, fist.transform.localScale);
                Show(MoveData.FistState.Landed, Vector3.zero);
                Show(MoveData.FistState.Attached, Vector3.zero);
                visual.enabled = false;
                Assert.AreEqual(Vector3.one, fist.transform.localScale);
                yield return null;
                Assert.IsTrue(world == null);
            } finally {
                Object.Destroy(rig);
            }
        }
    }
}
