using FishNet.Managing;
using FishNet.Transporting;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace GAUNTLET.Networking
{
    /// <summary>
    /// The one way a network session comes into being.
    ///
    /// The NetworkManager is a prefab (<c>Assets/Resources/NetworkManager.prefab</c>), not an
    /// object in a scene. It holds everything a session is configured with: the transport, the
    /// player prefab (on its PlayerSpawner), the spawnable prefabs, the player materials and the
    /// music. The menu, the dedicated server and direct play all get it from
    /// <see cref="EnsureNetworkManager"/>, so there is only ever one, whichever scene the game
    /// started in.
    ///
    /// Direct play: a map is a scene with <see cref="SpawnPoint"/>s in it. When one is loaded and
    /// no NetworkManager exists (Play pressed in the editor with the map open), a local host is
    /// started on it and PlayerSpawnService places the player as usual. The scene needs nothing
    /// for this beyond its spawn points. A map loaded by a running session is left alone.
    /// </summary>
    public static class GameSession
    {
        public const string MenuSceneName = "MenuScreen";
        private const string NetworkManagerResource = "NetworkManager";

        /// <summary>The session's NetworkManager, instantiated from the prefab if there is none yet.</summary>
        public static NetworkManager EnsureNetworkManager()
        {
            NetworkManager manager = Object.FindFirstObjectByType<NetworkManager>();
            if (manager != null)
                return manager;

            NetworkManager prefab = Resources.Load<NetworkManager>(NetworkManagerResource);
            if (prefab == null)
            {
                Debug.LogError($"GameSession: no NetworkManager prefab at Resources/{NetworkManagerResource}; nothing can be hosted or joined.");
                return null;
            }

            // It moves itself to DontDestroyOnLoad in Awake.
            manager = Object.Instantiate(prefab);
            manager.name = prefab.name;
            return manager;
        }

        /// <summary>Starts the server, then the local client once the server is listening.</summary>
        public static void StartHost(NetworkManager manager)
        {
            if (manager == null)
                return;

            if (manager.ServerManager.Started)
            {
                if (!manager.ClientManager.Started)
                    manager.ClientManager.StartConnection();
                return;
            }

            void OnServerState(ServerConnectionStateArgs args)
            {
                if (args.ConnectionState == LocalConnectionState.Started)
                {
                    manager.ServerManager.OnServerConnectionState -= OnServerState;
                    manager.ClientManager.StartConnection();
                }
                else if (args.ConnectionState == LocalConnectionState.Stopped)
                {
                    manager.ServerManager.OnServerConnectionState -= OnServerState;
                    Debug.LogError("GameSession: the local server did not start (is the port already in use by another instance?). No player will spawn.");
                }
            }

            manager.ServerManager.OnServerConnectionState += OnServerState;
            manager.ServerManager.StartConnection();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Initialize()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            TryStartDirectPlay();
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            TryStartDirectPlay();
        }

        private static void TryStartDirectPlay()
        {
            if (Object.FindFirstObjectByType<NetworkManager>() != null)
                return;
            if (Object.FindFirstObjectByType<SpawnPoint>() == null)
                return;

            Debug.Log("GameSession: map opened with no session running; starting a local host.");
            StartHost(EnsureNetworkManager());
        }
    }
}
