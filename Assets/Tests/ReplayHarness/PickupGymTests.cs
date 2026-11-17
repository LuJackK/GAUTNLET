using System.Collections;
using System.Linq;
using FishNet.Managing;
using Fragsurf.Movement;
using GAUNTLET.Gameplay.Pickups;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Fragsurf.ReplayHarness {
    // The gym's pickup station, played the way pressing Play on the scene plays it: every spawn
    // point has to put a pickup in the world that the host's own client is shown. Played directly,
    // the map was not loaded through FishNet, so this also covers GameSession putting the
    // connection in the map scene.
    public class PickupGymTests {
        private GameObject _spawnService;
        private string _gym;

        [UnityTest]
        public IEnumerator GymStation_SpawnsEveryPickupWithAVisibleModel() {
#if UNITY_EDITOR
            _gym = GAUNTLET.DevScenes.BlockoutGym;
            DevSceneAssert.Exists(_gym, GAUNTLET.DevScenes.BlockoutGymRebuildHint);
            if (Object.FindFirstObjectByType<GAUNTLET.Networking.PlayerSpawnService>() == null)
                _spawnService = new GameObject("PlayerSpawnService", typeof(GAUNTLET.Networking.PlayerSpawnService));
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(
                _gym, new LoadSceneParameters(LoadSceneMode.Additive));
#endif
            PickupSpawnLocation[] locations = Object.FindObjectsByType<PickupSpawnLocation>(FindObjectsSortMode.None);
            Assert.GreaterOrEqual(locations.Length, 9, "the gym has a spawn point per pickup");

            PickupWorldItem[] items = new PickupWorldItem[0];
            for (int frame = 0; frame < 1800 && items.Length < locations.Length; frame++) {
                yield return null;
                items = Object.FindObjectsByType<PickupWorldItem>(FindObjectsSortMode.None);
            }
            Assert.AreEqual(locations.Length, items.Length, "pickups in the world");

            // Let the host's own client take the spawns before judging what it shows.
            for (int frame = 0; frame < 120; frame++) yield return null;
            items = Object.FindObjectsByType<PickupWorldItem>(FindObjectsSortMode.None);
            Assert.AreEqual(locations.Length, items.Length, "pickups still in the world a moment later");

            foreach (PickupWorldItem item in items) {
                MeshRenderer renderer = item.GetComponentInChildren<MeshRenderer>();
                string name = item.name;
                Assert.NotNull(renderer, name + " has no renderer");
                Assert.IsTrue(renderer.enabled && renderer.gameObject.activeInHierarchy, name + " renderer is off");
                Assert.NotNull(renderer.GetComponent<MeshFilter>().sharedMesh, name + " has no mesh");
                Assert.NotNull(renderer.sharedMaterial, name + " has no material");
                Assert.NotNull(renderer.sharedMaterial.shader, name + " has no shader");
                Assert.IsTrue(renderer.sharedMaterial.shader.isSupported, name + " shader " + renderer.sharedMaterial.shader.name);
                Assert.Greater(renderer.bounds.size.y, 0.9f, name + " is too small to see");
                Assert.IsTrue(locations.Any(l => (l.SpawnPosition - item.transform.position).sqrMagnitude < 0.01f), name + " is not on a spawn point");
                TestContext.WriteLine($"{name}: at {item.transform.position}, shader {renderer.sharedMaterial.shader.name}, layer {renderer.gameObject.layer}");
            }
        }

        [UnityTearDown]
        public IEnumerator TearDown() {
            NetworkManager[] managers = Object.FindObjectsByType<NetworkManager>(FindObjectsSortMode.None);
            foreach (NetworkManager manager in managers) {
                manager.ClientManager.StopConnection();
                manager.ServerManager.StopConnection(true);
            }
            yield return null;
            foreach (NetworkManager manager in managers)
                if (manager != null) Object.Destroy(manager.gameObject);
            foreach (NetworkedCharacter character in Object.FindObjectsByType<NetworkedCharacter>(FindObjectsSortMode.None))
                Object.Destroy(character.gameObject);
            foreach (PickupSpawnDirector director in Object.FindObjectsByType<PickupSpawnDirector>(FindObjectsSortMode.None))
                Object.Destroy(director.gameObject);
            foreach (PickupWorldItem item in Object.FindObjectsByType<PickupWorldItem>(FindObjectsSortMode.None))
                Object.Destroy(item.gameObject);
            if (_spawnService != null) Object.Destroy(_spawnService);
            Scene gym = SceneManager.GetSceneByPath(_gym);
            if (gym.isLoaded) yield return SceneManager.UnloadSceneAsync(gym);
            yield return null;
        }
    }
}
