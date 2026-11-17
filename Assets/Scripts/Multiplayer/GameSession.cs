using System.Collections;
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
    /// started in. That call also binds the <see cref="Lobby"/> to it.
    ///
    /// The ways in:
    /// <list type="bullet">
    /// <item><see cref="HostLobby"/>: server plus local client, waiting in the lobby. The host
    /// starts the match from the lobby screen (<see cref="Lobby.ServerStartMatch"/>).</item>
    /// <item><see cref="HostMatch"/>: server, map, then the local client, with no lobby phase
    /// (the tutorial).</item>
    /// <item><see cref="Join"/>: a client of someone else's session, lobby or match.</item>
    /// <item>The dedicated server (<c>Server/DedicatedServer.cs</c>).</item>
    /// <item>Direct play: a map is a scene with <see cref="SpawnPoint"/>s in it. When one is
    /// loaded and no NetworkManager exists (Play pressed in the editor with the map open), a
    /// local host is started on it with the match already running. The scene needs nothing for
    /// this beyond its spawn points. Each connection is put in the map scene, so networked
    /// objects in it are shown to them. A map loaded by a running session is left alone.</item>
    /// </list>
    /// </summary>
    public static class GameSession
    {
        public const string MenuSceneName = "MenuScreen";
        private const string NetworkManagerResource = "NetworkManager";

        /// <summary>The session's NetworkManager, instantiated from the prefab if there is none yet.</summary>
        public static NetworkManager EnsureNetworkManager()
        {
            NetworkManager manager = Object.FindFirstObjectByType<NetworkManager>();
            if (manager == null)
            {
                NetworkManager prefab = Resources.Load<NetworkManager>(NetworkManagerResource);
                if (prefab == null)
                {
                    Debug.LogError($"GameSession: no NetworkManager prefab at Resources/{NetworkManagerResource}; nothing can be hosted or joined.");
                    return null;
                }

                // It moves itself to DontDestroyOnLoad in Awake.
                manager = Object.Instantiate(prefab);
                manager.name = prefab.name;
            }

            Lobby.Instance.Bind(manager);
            // Before anyone can connect: it takes spawning over from the manager's PlayerSpawner.
            PlayerSpawnService.EnsureCreated();
            return manager;
        }

        /// <summary>
        /// Hosts a lobby: the server starts, then the local client joins it. Nobody has a
        /// character until the host starts the match.
        /// </summary>
        public static void HostLobby(NetworkManager manager, LobbySettings settings, bool advertise = true)
        {
            if (manager == null || manager.ServerManager.Started)
                return;

            Lobby.Instance.ServerConfigure(settings, advertise);
            StartHost(manager);
        }

        /// <summary>
        /// Hosts with no lobby phase: the server starts, loads the map, and only then does the
        /// local client join, straight into the match.
        /// </summary>
        public static void HostMatch(NetworkManager manager, LobbySettings settings, bool advertise)
        {
            if (manager == null || manager.ServerManager.Started)
                return;

            Lobby lobby = Lobby.Instance;
            lobby.ServerConfigure(settings, advertise);
            lobby.StartCoroutine(HostMatchRoutine(manager, lobby));
        }

        private static IEnumerator HostMatchRoutine(NetworkManager manager, Lobby lobby)
        {
            if (!manager.ServerManager.StartConnection())
            {
                Debug.LogError("GameSession: the local server did not start (is the port already in use by another instance?).");
                yield break;
            }

            yield return null;
            while (manager != null && !manager.ServerManager.Started)
            {
                if (manager.TransportManager.Transport.GetConnectionState(true) == LocalConnectionState.Stopped)
                {
                    Debug.LogError("GameSession: the local server did not start (is the port already in use by another instance?).");
                    yield break;
                }
                yield return null;
            }

            if (manager == null || !lobby.ServerStartMatch())
            {
                if (manager != null)
                    manager.ServerManager.StopConnection(true);
                yield break;
            }

            while (manager != null && manager.ServerManager.Started && lobby.Phase == LobbyPhase.Loading)
                yield return null;

            if (manager == null || lobby.Phase != LobbyPhase.InMatch)
            {
                if (manager != null)
                    manager.ServerManager.StopConnection(true);
                yield break;
            }

            manager.ClientManager.StartConnection();
        }

        /// <summary>Connects to a session as a client.</summary>
        public static void Join(NetworkManager manager, string address, ushort? port = null)
        {
            if (manager == null || manager.ClientManager.Started)
                return;

            Transport transport = manager.TransportManager.Transport;
            if (port.HasValue)
                transport.SetPort(port.Value);
            transport.SetClientAddress(string.IsNullOrWhiteSpace(address) ? "localhost" : address.Trim());
            Debug.Log($"GameSession: joining {transport.GetClientAddress()}:{transport.GetPort()}.");
            manager.ClientManager.StartConnection();
        }

        /// <summary>Leaves the session; a host takes it down with them.</summary>
        public static void Leave(NetworkManager manager)
        {
            if (manager == null)
                return;

            if (manager.ClientManager.Started)
                manager.ClientManager.StopConnection();
            if (manager.ServerManager.Started)
                manager.ServerManager.StopConnection(true);
        }

        /// <summary>
        /// Splits "address:port". An address with more than one colon is IPv6 and is left whole.
        /// </summary>
        public static void ParseAddress(string text, out string address, out ushort? port)
        {
            address = text != null ? text.Trim() : string.Empty;
            port = null;
            int colon = address.IndexOf(':');
            if (colon > 0 && colon == address.LastIndexOf(':') &&
                ushort.TryParse(address.Substring(colon + 1), out ushort parsed) && parsed > 0)
            {
                port = parsed;
                address = address.Substring(0, colon);
            }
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
            SpawnPoint spawnPoint = Object.FindFirstObjectByType<SpawnPoint>();
            if (spawnPoint == null)
                return;

            Debug.Log("GameSession: map opened with no session running; starting a local host.");
            NetworkManager manager = EnsureNetworkManager();
            if (manager == null)
                return;

            Scene map = spawnPoint.gameObject.scene;
            // No lobby: the match is on from the first tick. Not advertised: a remote client
            // would not be sent this map, which was not loaded through FishNet.
            Lobby lobby = Lobby.Instance;
            lobby.ServerConfigure(LobbySettings.Default(map.name, "Direct play"), advertise: false);
            lobby.ServerBeginMatch(map);
            ObserveMap(manager, map);
            StartHost(manager);
        }

        // A map opened directly was not loaded through FishNet, so FishNet does not know any
        // connection is in it, and its scene condition then hides every networked object in the
        // map that the connection does not own (pickups, other players). Putting each connection
        // in the map scene once it has loaded is what a FishNet scene load would have done, and
        // it is what PlayerSpawnService waits for before it spawns the connection's character.
        private static void ObserveMap(NetworkManager manager, Scene map)
        {
            if (manager == null)
                return;

            manager.SceneManager.OnClientLoadedStartScenes += (connection, asServer) =>
            {
                if (asServer && map.IsValid() && map.isLoaded)
                    manager.SceneManager.AddConnectionToScene(connection, map);
            };
        }
    }
}
