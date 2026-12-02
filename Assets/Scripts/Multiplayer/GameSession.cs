using System;
using System.Collections;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using FishNet.Managing;
using FishNet.Transporting;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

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
    /// <item><see cref="HostLobby"/>: server plus local client, in the lobby hub (LobbyHub, a
    /// global scene) where everyone can move and fight. The host owns the lobby and starts the
    /// match from the lobby overlay (Tab); Return to lobby brings everyone back.</item>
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
        public const string MenuSceneName = LobbyRules.MenuSceneName;
        private const string NetworkManagerResource = "NetworkManager";

        /// <summary>
        /// When a session this client was in ends while it is in a scene the session loaded (the
        /// hub, a map), go back to the menu. Tests that run sessions in their own scenes turn it off.
        /// </summary>
        public static bool ReturnToMenuWhenSessionEnds { get; set; } = true;
        private static bool _returningToMenu;
        // The manager made from the prefab, and the game port its transport came with. A join
        // with an explicit port changes the transport's port, and the manager outlives sessions.
        private static NetworkManager _prefabInstance;
        private static ushort _prefabPort;
        /// <summary>For tests: the game port of the prefab's transport.</summary>
        internal static ushort PrefabPort => _prefabPort;

        /// <summary>Loads the main menu, once, if it is not already up.</summary>
        public static void ReturnToMenu()
        {
            if (_returningToMenu)
                return;
            Scene active = SceneManager.GetActiveScene();
            if (active.IsValid() && active.name == MenuSceneName)
                return;
            if (!Application.CanStreamedLevelBeLoaded(MenuSceneName))
                return;
            _returningToMenu = true;
            SceneManager.LoadScene(MenuSceneName);
        }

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
                _prefabInstance = manager;
                _prefabPort = manager.TransportManager.Transport.GetPort();
            }

            Lobby.Instance.Bind(manager);
            // Stocks follow the lobby's phase; created with it so it hears every connection.
            _ = MatchState.Instance;
            // Runs the match's rounds from the stock state; it must hear the same events.
            _ = RoundController.Instance;
            // Everyone's ping, for the scoreboard.
            _ = PlayerPings.Instance;
            // Before anyone can connect: it takes spawning over from the manager's PlayerSpawner.
            PlayerSpawnService.EnsureCreated();
            return manager;
        }

        /// <summary>
        /// Hosts a lobby: the server starts, loads the lobby hub, and the local client joins it.
        /// Everyone who joins plays in the hub until the host starts the match. Without the hub
        /// in the build, the lobby waits in the menu and nobody has a character until the match.
        /// </summary>
        public static void HostLobby(NetworkManager manager, LobbySettings settings, bool advertise = true)
        {
            if (manager == null || manager.ServerManager.Started)
                return;

            JoinStatus.Clear();
            Lobby.Instance.ServerConfigure(settings, advertise, lobbyInHub: true);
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

            JoinStatus.Clear();
            Lobby lobby = Lobby.Instance;
            lobby.ServerConfigure(settings, advertise);
            lobby.StartCoroutine(HostMatchRoutine(manager, lobby));
        }

        private static IEnumerator HostMatchRoutine(NetworkManager manager, Lobby lobby)
        {
            if (!manager.ServerManager.StartConnection())
            {
                FailHost(manager);
                yield break;
            }

            yield return null;
            while (manager != null && !manager.ServerManager.Started)
            {
                if (manager.TransportManager.Transport.GetConnectionState(true) == LocalConnectionState.Stopped)
                {
                    FailHost(manager);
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

        /// <summary>
        /// A join ended before reaching the server: the address could not be resolved or the
        /// client could not start. The text is for the player. A refusal by the server arrives
        /// later, as the client stopping; <see cref="JoinStatus"/> holds the reason either way.
        /// </summary>
        public static event Action<string> JoinFailed;

        /// <summary>True while a host name is being looked up for <see cref="Join"/>.</summary>
        public static bool Resolving { get; private set; }

        /// <summary>
        /// Connects to a session as a client. <paramref name="address"/> is an IP address or a
        /// host name; a name is looked up first (IPv4 preferred), so the transport is always
        /// given an address. <paramref name="password"/> goes to the login check.
        /// </summary>
        public static void Join(NetworkManager manager, string address, ushort? port = null, string password = null)
        {
            if (manager == null || ClientActive(manager) || Resolving)
                return;

            Transport transport = manager.TransportManager.Transport;
            if (port.HasValue)
                transport.SetPort(port.Value);
            else
                UseDefaultPort(manager);
            string host = string.IsNullOrWhiteSpace(address) ? "localhost" : address.Trim();
            string target = $"{host}:{transport.GetPort()}";
            JoinStatus.BeginAttempt(target);

            GauntletAuthenticator authenticator = GauntletAuthenticator.Find(manager);
            if (authenticator != null)
                authenticator.ClientPassword = password ?? string.Empty;

            if (IPAddress.TryParse(host, out _))
            {
                Connect(manager, host, target);
                return;
            }
            Lobby.Instance.StartCoroutine(ResolveAndConnect(manager, host, target));
        }

        private static IEnumerator ResolveAndConnect(NetworkManager manager, string host, string target)
        {
            Resolving = true;
            JoinStatus.SetProgress($"Looking up {host}…");
            Task<IPAddress[]> lookup;
            try
            {
                lookup = Dns.GetHostAddressesAsync(host);
            }
            catch (Exception e)
            {
                lookup = Task.FromException<IPAddress[]>(e);
            }
            while (!lookup.IsCompleted)
                yield return null;
            Resolving = false;

            IPAddress chosen = lookup.Status == TaskStatus.RanToCompletion ? PickAddress(lookup.Result) : null;
            if (chosen == null)
            {
                string reason = lookup.Exception != null ? lookup.Exception.GetBaseException().Message : "no address";
                FailJoin($"Could not find the server '{host}' ({reason}). Check the address.");
                yield break;
            }
            if (manager == null || ClientActive(manager))
                yield break;
            Connect(manager, chosen.ToString(), target);
        }

        /// <summary>An IPv4 address if there is one (the server listens on IPv4), else the first.</summary>
        public static IPAddress PickAddress(IPAddress[] addresses)
        {
            if (addresses == null || addresses.Length == 0)
                return null;
            foreach (IPAddress candidate in addresses)
                if (candidate.AddressFamily == AddressFamily.InterNetwork)
                    return candidate;
            return addresses[0];
        }

        private static void Connect(NetworkManager manager, string ip, string target)
        {
            Transport transport = manager.TransportManager.Transport;
            transport.SetClientAddress(ip);
            Debug.Log($"GameSession: joining {target}{(ip == target.Substring(0, target.LastIndexOf(':')) ? string.Empty : $" ({ip})")}.");
            if (!manager.ClientManager.StartConnection())
                FailJoin($"Could not start connecting to {target}.");
        }

        private static void FailJoin(string message)
        {
            Debug.LogWarning($"GameSession: {message}");
            JoinStatus.Fail(message);
            JoinFailed?.Invoke(message);
        }

        /// <summary>Leaves the session; a host takes it down with them.</summary>
        public static void Leave(NetworkManager manager)
        {
            if (manager == null)
                return;

            JoinStatus.MarkLeaving();
            // Not ClientManager.Started, which is false while still connecting: Cancel on the
            // Connecting screen has to stop an attempt that has not reached the server yet.
            if (ClientActive(manager))
                manager.ClientManager.StopConnection();
            if (manager.ServerManager.Started)
                manager.ServerManager.StopConnection(true);
        }

        /// <summary>The local client is connecting, connected or stopping: anything but stopped.</summary>
        public static bool ClientActive(NetworkManager manager)
        {
            return manager != null && manager.TransportManager != null && manager.TransportManager.Transport != null &&
                   manager.TransportManager.Transport.GetConnectionState(false) != LocalConnectionState.Stopped;
        }

        /// <summary>
        /// Puts the transport back on the game port the NetworkManager prefab came with. A join
        /// with an explicit port (a LAN game on another port, the test server) changes the port,
        /// and the manager outlives the session: without this the next host, or the next join by
        /// address alone, used the last joined port. Leaves a manager not made from the prefab alone.
        /// </summary>
        public static void UseDefaultPort(NetworkManager manager)
        {
            if (manager != null && manager == _prefabInstance && _prefabPort != 0)
                manager.TransportManager.Transport.SetPort(_prefabPort);
        }

        // Without a reason the menu just came back with nothing said.
        private static void FailHost(NetworkManager manager)
        {
            ushort port = manager != null ? manager.TransportManager.Transport.GetPort() : (ushort)0;
            string message = $"Could not host: UDP port {port} is already in use, probably by another game or server on this machine.";
            Debug.LogError($"GameSession: {message}");
            JoinStatus.Fail(message);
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
                    FailHost(manager);
                }
            }

            manager.ServerManager.OnServerConnectionState += OnServerState;
            manager.ServerManager.StartConnection();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Initialize()
        {
            _returningToMenu = false;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            TryStartDirectPlay();
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name == MenuSceneName)
                _returningToMenu = false;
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
