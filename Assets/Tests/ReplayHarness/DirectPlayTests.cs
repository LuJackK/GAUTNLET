using System.Collections;
using System.Linq;
using FishNet.Managing;
using Fragsurf.Movement;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Fragsurf.ReplayHarness {
    // Pressing Play with a map scene open must end with a player this peer owns, standing on a
    // spawn point, with its camera on. The scene has nothing but spawn points for this:
    // GameSession sees a map with no session running and starts a local host on it.
    public class DirectPlayTests {
        // The blockout gym, found by its asset GUID so renaming or moving the scene does not break
        // the test. Any map works here as long as it has SpawnPoints and no NetworkManager.
        private const string GymGuid = "3c776f15af259ec4c8182c5597e6cddb";
        private static string Gym {
            get {
#if UNITY_EDITOR
                return UnityEditor.AssetDatabase.GUIDToAssetPath(GymGuid);
#else
                return null;
#endif
            }
        }

        private GameObject _spawnService;

        [UnityTest]
        public IEnumerator MapPlayedOnItsOwn_HostsItselfAndSpawnsAnOwnedPlayerWithItsCamera() {
            // The game creates this service once at startup; other tests in the run remove it.
            Assert.IsFalse(string.IsNullOrEmpty(Gym), "the gym scene (GUID " + GymGuid + ") is missing");
            if (Object.FindFirstObjectByType<GAUNTLET.Networking.PlayerSpawnService>() == null)
                _spawnService = new GameObject("PlayerSpawnService", typeof(GAUNTLET.Networking.PlayerSpawnService));
#if UNITY_EDITOR
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(
                Gym, new LoadSceneParameters(LoadSceneMode.Additive));
#endif
            Assert.IsTrue(SceneManager.GetSceneByPath(Gym).isLoaded);

            NetworkedCharacter owned = null;
            for (int frame = 0; frame < 1800 && owned == null; frame++) {
                yield return null;
                owned = Object.FindObjectsByType<NetworkedCharacter>(FindObjectsSortMode.None).FirstOrDefault(c => c.IsOwner);
            }
            Assert.NotNull(owned, "no owned player after 1800 frames");
            Assert.IsFalse(SceneManager.GetSceneByName("MenuScreen").isLoaded, "direct play must not need the menu scene");

            // The Escape menu's buttons are clicked through this; the gym has no EventSystem of its own.
            var eventSystems = Object.FindObjectsByType<UnityEngine.EventSystems.EventSystem>(FindObjectsSortMode.None)
                .Where(e => e.isActiveAndEnabled).ToArray();
            Assert.AreEqual(1, eventSystems.Length, "exactly one live EventSystem");
            Assert.AreEqual("DontDestroyOnLoad", eventSystems[0].gameObject.scene.name);

            Camera camera = null;
            Vector3 at = default;
            var spawns = Object.FindObjectsByType<GAUNTLET.Networking.SpawnPoint>(FindObjectsSortMode.None);
            Assert.IsNotEmpty(spawns);
            bool onSpawn = false;
            for (int frame = 0; frame < 600 && (camera == null || !onSpawn); frame++) {
                yield return null;
                camera = owned.GetComponentsInChildren<Camera>(true).FirstOrDefault(c => c.isActiveAndEnabled);
                at = owned.transform.position;
                onSpawn = spawns.Any(s => Mathf.Abs(s.transform.position.x - at.x) < 1f && Mathf.Abs(s.transform.position.z - at.z) < 1f);
            }
            Assert.NotNull(camera, "the owned player's camera never turned on");
            Assert.IsTrue(onSpawn, $"player at {at} is not on a spawn point");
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
            if (_spawnService != null) Object.Destroy(_spawnService);
            Scene gym = SceneManager.GetSceneByPath(Gym);
            if (gym.isLoaded) yield return SceneManager.UnloadSceneAsync(gym);
            yield return null;
        }
    }
}
