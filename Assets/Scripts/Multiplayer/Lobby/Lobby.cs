using System;
using System.Collections;
using System.Collections.Generic;
using FishNet.Connection;
using FishNet.Managing;
using FishNet.Managing.Scened;
using FishNet.Transporting;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnitySceneManager = UnityEngine.SceneManagement.SceneManager;

namespace GAUNTLET.Networking
{
    /// <summary>
    /// The session's lobby: its rules, who is in it, who owns it, and which scene is being played.
    ///
    /// One exists per process, created on first use, and <see cref="GameSession"/> binds it to
    /// the NetworkManager. The server owns the state and sends all of it to everyone whenever
    /// anything changes (<see cref="LobbyStateBroadcast"/>); it travels as FishNet broadcasts, so
    /// there is no networked object and it works before any scene is loaded. Clients ask for
    /// changes with <see cref="LobbyRequestBroadcast"/>: about themselves (name, team), or, from
    /// the lobby owner only, about the session (rules, start, return to lobby, kick). The host's
    /// own lobby screen sends the same requests, so every change takes the one path through
    /// <see cref="ServerHandleRequest"/>.
    ///
    /// With a hub (<see cref="ServerConfigure"/> with lobbyInHub: a player host's lobby, or a
    /// dedicated server with -lobby) the lobby phase is played in the <c>LobbyHub</c> scene,
    /// loaded as a FishNet global scene: everyone has a character there.
    /// <see cref="ServerStartMatch"/> loads the map in its place and <see cref="ServerReturnToLobby"/>
    /// loads the hub again; <see cref="PlaySceneLeaving"/> and <see cref="PlaySceneReady"/> tell
    /// PlayerSpawnService to take everyone's character away and to spawn them in the new scene.
    /// Without a hub nobody has a character until the match. A client that connects is sent
    /// whichever scene is being played and spawned once it has loaded it. A dedicated server in
    /// its default mode and direct play skip the lobby phase (<see cref="ServerBeginMatch"/>).
    /// </summary>
    public sealed class Lobby : MonoBehaviour
    {
        private const string PlayerNameKey = "gauntlet.playerName";
        private const float SceneLoadTimeoutSeconds = 60f;
        private const float KickNoticeSeconds = 0.3f;
        /// <summary>
        /// Connections the transport accepts beyond the player limit, so that someone joining a
        /// full session reaches the login check and is told it is full instead of timing out.
        /// </summary>
        public const int SpareConnections = 4;

        private static Lobby _instance;

        private readonly LobbyRoster _roster = new LobbyRoster();
        private readonly HashSet<string> _sessionScenes = new HashSet<string>();
        private LobbySettings _settings = LobbySettings.Default(null);
        private bool _advertise;
        private LanAdvertiser _advertiser;
        private string _serverId;
        private Coroutine _loadRoutine;
        // Server only, never sent to clients.
        private string _password = string.Empty;
        private bool _rejectEditorClients;
        private bool _useHub;
        private bool _ownersEnabled = true;
        private int _lastOwnerId = -1;
        private readonly MapPicker _mapPicker = new MapPicker();
        // The last map a match was played on, so a random pick does not repeat it.
        private string _lastMap;

        /// <summary>The lobby, created if this process does not have one yet.</summary>
        public static Lobby Instance
        {
            get
            {
                if (_instance == null)
                {
                    _instance = FindFirstObjectByType<Lobby>();
                    if (_instance == null)
                    {
                        GameObject go = new GameObject("Lobby");
                        DontDestroyOnLoad(go);
                        _instance = go.AddComponent<Lobby>();
                    }
                }
                return _instance;
            }
        }

        /// <summary>The lobby if there is one. For code that runs while things are being torn down.</summary>
        public static bool TryGetInstance(out Lobby lobby)
        {
            lobby = _instance;
            return lobby != null;
        }

        /// <summary>The hub scene is in this build.</summary>
        public static bool HubAvailable => Application.CanStreamedLevelBeLoaded(LobbyRules.HubSceneName);

        public NetworkManager Manager { get; private set; }
        public LobbySettings Settings => _settings;
        public LobbyPhase Phase { get; private set; }
        public IReadOnlyList<LobbyPlayer> Players => _roster.Players;
        /// <summary>For tests: the server's roster.</summary>
        internal LobbyRoster Roster => _roster;
        /// <summary>
        /// Server only: the scene characters live in. The hub during the lobby phase (when there
        /// is a hub), the map during a match, invalid while loading or without a hub.
        /// </summary>
        public Scene PlayScene { get; private set; }
        /// <summary>
        /// Server only: counts up each time a play scene is declared ready (hub or map), also when
        /// the same map is played again in place (<see cref="ServerChangeMap"/>), where the
        /// scene and its handle stay the same. Never reset, so it is never mistaken for an old one.
        /// </summary>
        public int PlaySceneVersion { get; private set; }
        /// <summary>The lobby phase is being played in the hub scene right now. Known on every peer.</summary>
        public bool InHub { get; private set; }
        /// <summary>This session plays its lobby phase in the hub, so Return to lobby exists. Known on every peer.</summary>
        public bool HubEnabled { get; private set; }
        /// <summary>
        /// The map being loaded or played, as the server resolved it: with Random or a pool, the
        /// scene that was picked. Empty in the lobby phase. Known on every peer.
        /// </summary>
        public string CurrentMap { get; private set; } = string.Empty;
        /// <summary>Server only: the map the last match was played on, empty before the first.</summary>
        public string LastMap => _lastMap ?? string.Empty;
        /// <summary>
        /// Server only: characters may exist now. In a match, and in the lobby phase while the
        /// hub is up. Not while a scene is loading.
        /// </summary>
        public bool CharactersMaySpawn =>
            PlayScene.IsValid() && PlayScene.isLoaded &&
            (Phase == LobbyPhase.InMatch || (Phase == LobbyPhase.Lobby && InHub));
        /// <summary>True in the process that runs the session, a player host's included.</summary>
        public bool IsServer => Manager != null && Manager.IsServerStarted;
        public bool IsClient => Manager != null && Manager.IsClientStarted;
        /// <summary>Server only: whether joining needs a password. The password itself stays on the server.</summary>
        public bool ServerHasPassword => !string.IsNullOrEmpty(_password);

        /// <summary>Settings, phase or roster changed. Raised on every peer.</summary>
        public event Action Changed;
        /// <summary>Server only: the hub or the map is loaded and characters may be spawned in it.</summary>
        public event Action PlaySceneReady;
        /// <summary>Server only: the scene being played is about to be replaced; characters must go.</summary>
        public event Action PlaySceneLeaving;
        public event Action<NetworkManager> ManagerBound;

        /// <summary>This machine's player name, kept between runs.</summary>
        public static string LocalPlayerName
        {
            get
            {
                string name = PlayerPrefs.GetString(PlayerNameKey, string.Empty);
                if (string.IsNullOrWhiteSpace(name))
                {
                    name = $"Player{UnityEngine.Random.Range(100, 1000)}";
                    PlayerPrefs.SetString(PlayerNameKey, name);
                }
                return name;
            }
        }

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }
            _instance = this;
        }

        private void OnDestroy()
        {
            Unbind();
            StopAdvertising();
            if (_instance == this)
                _instance = null;
        }

        ///// Binding /////

        /// <summary>Attaches the lobby to the session's NetworkManager. Safe to call again.</summary>
        public void Bind(NetworkManager manager)
        {
            if (ReferenceEquals(manager, Manager) && manager != null)
                return;

            Unbind();
            Manager = manager;
            if (manager == null)
                return;

            manager.ServerManager.OnServerConnectionState += OnServerConnectionState;
            manager.ServerManager.OnAuthenticationResult += OnAuthenticationResult;
            manager.ServerManager.OnRemoteConnectionState += OnRemoteConnectionState;
            manager.ServerManager.RegisterBroadcast<LobbyRequestBroadcast>(OnRequest);
            manager.ClientManager.OnClientConnectionState += OnClientConnectionState;
            manager.ClientManager.OnAuthenticated += OnClientAuthenticated;
            manager.ClientManager.RegisterBroadcast<LobbyStateBroadcast>(OnState);
            manager.SceneManager.OnLoadEnd += OnAnyLoadEnd;
            ManagerBound?.Invoke(manager);
        }

        private void Unbind()
        {
            // A destroyed manager took its events with it.
            if (Manager != null)
            {
                Manager.ServerManager.OnServerConnectionState -= OnServerConnectionState;
                Manager.ServerManager.OnAuthenticationResult -= OnAuthenticationResult;
                Manager.ServerManager.OnRemoteConnectionState -= OnRemoteConnectionState;
                Manager.ServerManager.UnregisterBroadcast<LobbyRequestBroadcast>(OnRequest);
                Manager.ClientManager.OnClientConnectionState -= OnClientConnectionState;
                Manager.ClientManager.OnAuthenticated -= OnClientAuthenticated;
                Manager.ClientManager.UnregisterBroadcast<LobbyStateBroadcast>(OnState);
                Manager.SceneManager.OnLoadEnd -= OnAnyLoadEnd;
            }

            bool hadSession = Phase != LobbyPhase.None || _roster.Count > 0;
            Manager = null;
            if (hadSession)
                ResetSession();
        }

        ///// Server: configuration /////

        /// <summary>
        /// Sets the session's rules, before the server starts or while it runs. With
        /// <paramref name="advertise"/> the server answers LAN searches. With
        /// <paramref name="lobbyInHub"/> the lobby phase is played in the hub scene (when the build
        /// has it). <paramref name="owners"/>: whether a player owns the lobby; off for a dedicated
        /// server outside lobby mode, whose rules come from its command line.
        /// </summary>
        public void ServerConfigure(LobbySettings settings, bool advertise, bool lobbyInHub = false, bool owners = true)
        {
            _advertise = advertise;
            _ownersEnabled = owners;
            _useHub = lobbyInHub && HubAvailable;
            if (lobbyInHub && !_useHub)
                Debug.LogWarning($"Lobby: the hub scene '{LobbyRules.HubSceneName}' is not in the build's scene list; the lobby waits in the menu instead.");
            HubEnabled = _useHub;
            ServerApplySettings(settings);
            if (IsServer)
            {
                if (advertise)
                    StartAdvertising();
                else
                    StopAdvertising();
            }
        }

        /// <summary>
        /// Who the login check (<see cref="GauntletAuthenticator"/>) lets in, beyond matching builds:
        /// the join password (empty for none) and, for a dedicated server without -allowmismatch,
        /// no editor clients. Kept until the server stops.
        /// </summary>
        public void ServerSetAccess(string password, bool rejectEditorClients)
        {
            _password = password ?? string.Empty;
            _rejectEditorClients = rejectEditorClients;
            UpdateAdvertisement();
        }

        /// <summary>Sets or clears the join password; applies to whoever joins next.</summary>
        public void ServerSetPassword(string password)
        {
            _password = password != null ? password.Trim() : string.Empty;
            // LAN searches show whether a game needs one.
            UpdateAdvertisement();
        }

        /// <summary>The login check's rules for this session (build and protocol are filled in by the check).</summary>
        public JoinPolicy ServerJoinPolicy()
        {
            return new JoinPolicy
            {
                password = _password,
                rejectEditorClients = _rejectEditorClients,
                maxPlayers = _settings.maxPlayers,
            };
        }

        /// <summary>Changes the rules of a running or about-to-run session.</summary>
        public void ServerApplySettings(LobbySettings settings)
        {
            settings = settings.Sanitized();
            // Players already in cannot be configured out.
            settings.maxPlayers = Mathf.Max(settings.maxPlayers, _roster.Count);
            bool teamsChanged = settings.teamCount != _settings.teamCount;
            _settings = settings;
            if (teamsChanged)
                _roster.ApplyTeamCount(settings.teamCount);
            ApplyMaxPlayers();

            if (IsServer)
                ServerBroadcastState();
            else
                Changed?.Invoke();
        }

        ///// Server: scenes /////

        /// <summary>
        /// Lobby to match: loads the map for everyone in place of the hub (or the menu), then lets
        /// characters spawn there. Only from the lobby phase. False when it cannot start (not the
        /// server, not in the lobby phase, unknown map).
        /// </summary>
        public bool ServerStartMatch()
        {
            if (!IsServer || Phase != LobbyPhase.Lobby)
                return false;

            string map = ServerPickNextMap(_lastMap);
            if (map == null)
            {
                Debug.LogError($"Lobby: no playable map for '{LobbyRules.MapLabel(_settings)}' in the build's scene list; the match cannot start.");
                return false;
            }
            return ServerStartMatch(map);
        }

        /// <summary>
        /// <see cref="ServerStartMatch()"/> on a map already chosen, for instance by
        /// <see cref="ServerPickNextMap"/>. False for a scene that is not a playable map in the build.
        /// </summary>
        public bool ServerStartMatch(string map)
        {
            if (!IsServer || Phase != LobbyPhase.Lobby)
                return false;
            if (!LobbyRules.IsPlayableMap(map, Application.CanStreamedLevelBeLoaded))
            {
                Debug.LogError($"Lobby: map '{map}' is not a playable scene in the build's scene list; the match cannot start.");
                return false;
            }

            string how = _settings.mapMode == MapMode.Specific ? string.Empty : $" (picked from {LobbyRules.MapLabel(_settings)})";
            Debug.Log($"[Lobby] Starting the match on {map}{how}.");
            _loadRoutine = StartCoroutine(LoadPlayScene(map, toMatch: true));
            return true;
        }

        /// <summary>
        /// Server only: the map the next match or round should be played on, under the session's
        /// map mode. Specific: always its map. Random or a pool: a random one of them, not
        /// <paramref name="previous"/> while there is another choice. Null when nothing in the
        /// build fits. Does not load anything; pass the result to whatever changes the scene.
        /// </summary>
        /// <param name="previous">The map just played; <see cref="LastMap"/> is the usual value.</param>
        public string ServerPickNextMap(string previous) => ServerPickNextMap(previous, _settings.mapMode);

        /// <summary>
        /// <see cref="ServerPickNextMap(string)"/> as if the map mode were <paramref name="mode"/>:
        /// round code picks with <see cref="MapMode.Random"/> when a Specific session re-picks every
        /// round (<see cref="RoundMapPolicy.AlwaysRepick"/>).
        /// </summary>
        public string ServerPickNextMap(string previous, MapMode mode)
        {
            LobbySettings settings = _settings;
            settings.mapMode = mode;
            // An empty pool picks as Random.
            settings = settings.Sanitized();
            List<string> candidates = MapPicker.Candidates(settings, RandomMapsInBuild(), Application.CanStreamedLevelBeLoaded);
            return _mapPicker.Pick(candidates, previous);
        }

        /// <summary>
        /// Match to match: loads another map (or the same one again, from scratch) in place of the
        /// one being played, for the next round. Characters are despawned before
        /// (<see cref="PlaySceneLeaving"/>) and spawned in the new map after (<see cref="PlaySceneReady"/>),
        /// as for <see cref="ServerStartMatch()"/>. Only during a match and while no other scene is
        /// loading. False when it cannot (not the server, not in a match, unknown map).
        /// </summary>
        public bool ServerChangeMap(string map)
        {
            if (!IsServer || Phase != LobbyPhase.InMatch || _loadRoutine != null)
                return false;
            if (!LobbyRules.IsPlayableMap(map, Application.CanStreamedLevelBeLoaded))
            {
                Debug.LogError($"Lobby: map '{map}' is not a playable scene in the build's scene list; the map cannot change.");
                return false;
            }

            // FishNet does not load a global scene that is already loaded (no stacking), so the
            // same map again is played in place: everyone's character goes and comes back, the
            // scene itself (pickups, moved objects) is not reset.
            if (PlayScene.IsValid() && PlayScene.isLoaded && PlayScene.name == map)
            {
                Debug.Log($"[Lobby] Playing {map} again (in place).");
                PlaySceneLeaving?.Invoke();
                ServerBeginMatch(PlayScene);
                return true;
            }

            Debug.Log($"[Lobby] Changing the map to {map}.");
            // If it fails to load, try the map just played rather than leaving a hub-less server with no scene.
            string fallback = !string.IsNullOrEmpty(_lastMap) && _lastMap != map ? _lastMap : null;
            _loadRoutine = StartCoroutine(LoadPlayScene(map, toMatch: true, fallbackMap: fallback));
            return true;
        }

        /// <summary>Every playable map in the build's scene list, in build order.</summary>
        public static List<string> PlayableMapsInBuild() => MapsInBuild(randomOnly: false);

        /// <summary>The maps <see cref="MapMode.Random"/> picks from: playable, not the tutorial, not a dev scene.</summary>
        public static List<string> RandomMapsInBuild() => MapsInBuild(randomOnly: true);

        private static List<string> MapsInBuild(bool randomOnly)
        {
            var maps = new List<string>();
            for (int i = 0; i < UnitySceneManager.sceneCountInBuildSettings; i++)
            {
                string path = SceneUtility.GetScenePathByBuildIndex(i);
                string scene = System.IO.Path.GetFileNameWithoutExtension(path);
                bool fits = randomOnly ? LobbyRules.IsRandomCandidate(scene, path, null) : LobbyRules.IsPlayableMap(scene, null);
                if (fits && !maps.Contains(scene))
                    maps.Add(scene);
            }
            return maps;
        }

        /// <summary>
        /// Match to lobby: loads the hub again for everyone and respawns them there. The one way
        /// back, for the owner's button now and for round-end code later. False without a hub or
        /// outside a match.
        /// </summary>
        public bool ServerReturnToLobby()
        {
            if (!IsServer || Phase != LobbyPhase.InMatch || !_useHub)
                return false;

            Debug.Log("[Lobby] Returning everyone to the lobby hub.");
            _loadRoutine = StartCoroutine(LoadPlayScene(LobbyRules.HubSceneName, toMatch: false));
            return true;
        }

        // From the lobby phase or a match (ServerChangeMap) to a map, or from a match to the hub.
        // fallbackMap: a map to load instead when sceneName fails and there is no hub to go back to.
        private IEnumerator LoadPlayScene(string sceneName, bool toMatch, string fallbackMap = null)
        {
            // Characters belong to the scene being left; take them away before it unloads.
            PlaySceneLeaving?.Invoke();
            PlayScene = default;
            InHub = false;
            // Everyone sees which map is coming while it loads.
            CurrentMap = toMatch ? sceneName : string.Empty;
            SetPhaseServer(LobbyPhase.Loading);

            NetworkManager manager = Manager;
            bool finished = false;
            Action<SceneLoadEndEventArgs> onLoadEnd = args =>
            {
                if (args.QueueData.AsServer)
                    finished = true;
            };
            manager.SceneManager.OnLoadEnd += onLoadEnd;

            // A global scene: everyone connected is told to load it, as is everyone who connects
            // later, and whatever they had loaded (the menu, the hub, the last map) is unloaded.
            SceneLookupData lookup = new SceneLookupData(sceneName);
            SceneLoadData load = new SceneLoadData(lookup);
            load.ReplaceScenes = ReplaceOption.All;
            load.PreferredActiveScene = new PreferredScene(lookup);
            manager.SceneManager.LoadGlobalScenes(load);

            float deadline = Time.realtimeSinceStartup + SceneLoadTimeoutSeconds;
            while (!finished && manager != null && manager.IsServerStarted && Time.realtimeSinceStartup <= deadline)
                yield return null;

            if (manager != null)
                manager.SceneManager.OnLoadEnd -= onLoadEnd;
            _loadRoutine = null;
            if (manager == null || manager != Manager || !manager.IsServerStarted)
                yield break;

            Scene scene = UnitySceneManager.GetSceneByName(sceneName);
            if (!scene.isLoaded)
            {
                Debug.LogError($"Lobby: '{sceneName}' did not load.");
                CurrentMap = string.Empty;
                if (toMatch && _useHub)
                    _loadRoutine = StartCoroutine(LoadPlayScene(LobbyRules.HubSceneName, toMatch: false));
                else if (toMatch && !string.IsNullOrEmpty(fallbackMap))
                    _loadRoutine = StartCoroutine(LoadPlayScene(fallbackMap, toMatch: true));
                else
                    SetPhaseServer(LobbyPhase.Lobby);
                yield break;
            }

            if (toMatch)
                ServerBeginMatch(scene);
            else
                ServerBeginHub(scene);

            // Everyone left a lobby-mode server while the map loaded: the disconnect check
            // below saw Loading, not a match, so go back to the hub now.
            if (toMatch && ServerIsEmptyLobbyServer())
                ServerReturnToLobby();
        }

        // A server with a hub and no local player (a dedicated server with -lobby) that nobody is in.
        private bool ServerIsEmptyLobbyServer() => _roster.Count == 0 && _useHub && Manager != null && !Manager.IsClientStarted;

        private void ServerBeginHub(Scene hub)
        {
            PlayScene = hub;
            PlaySceneVersion++;
            InHub = true;
            CurrentMap = string.Empty;
            Phase = LobbyPhase.Lobby;
            ServerBroadcastState();
            PlaySceneReady?.Invoke();
        }

        /// <summary>
        /// Declares the match running in a scene that is already loaded. For sessions with no
        /// lobby phase: a dedicated server after it has loaded its map, and direct play, which
        /// calls this before the server has even started.
        /// </summary>
        public void ServerBeginMatch(Scene scene)
        {
            PlayScene = scene;
            PlaySceneVersion++;
            InHub = false;
            if (string.IsNullOrEmpty(_settings.map))
                _settings.map = scene.name;
            CurrentMap = scene.name;
            _lastMap = scene.name;
            Phase = LobbyPhase.InMatch;
            if (IsServer)
            {
                ServerBroadcastState();
                PlaySceneReady?.Invoke();
            }
            else
            {
                Changed?.Invoke();
            }
        }

        ///// Server: players /////

        public bool ServerSetTeam(int clientId, int team)
        {
            if (!IsServer || !_roster.SetTeam(clientId, team, _settings.teamCount))
                return false;
            ServerBroadcastState();
            return true;
        }

        /// <summary>The roster entry for a connection, added now if the connection has none yet.</summary>
        public LobbyPlayer ServerEnsurePlayer(NetworkConnection connection)
        {
            if (_roster.TryGet(connection.ClientId, out LobbyPlayer player))
                return player;
            player = _roster.Add(connection.ClientId, null, connection.IsHost, _settings.teamCount);
            ServerBroadcastState();
            return player;
        }

        /// <summary>
        /// Removes a player from the session: they are told why, then disconnected. Nobody can
        /// kick the player host or themselves. False when there is no such player.
        /// </summary>
        public bool ServerKick(int clientId, string reason)
        {
            if (!IsServer || !_roster.TryGet(clientId, out LobbyPlayer player) || player.isHost)
                return false;
            if (!Manager.ServerManager.Clients.TryGetValue(clientId, out NetworkConnection connection) || connection == null)
                return false;

            Debug.Log($"[Lobby] Kicking client {clientId} ('{player.name}'): {reason}");
            Manager.ServerManager.Broadcast(connection, new SessionNoticeBroadcast { message = reason });
            StartCoroutine(DisconnectSoon(connection));
            return true;
        }

        private IEnumerator DisconnectSoon(NetworkConnection connection)
        {
            yield return new WaitForSecondsRealtime(KickNoticeSeconds);
            if (connection != null && connection.IsActive && !connection.Disconnecting)
                connection.Disconnect(true);
        }

        /// <summary>
        /// Applies one request from a client. Name and team are anyone's to change about
        /// themselves; everything that changes the session is the lobby owner's alone, and from
        /// anyone else it is ignored and logged. True when the request was carried out.
        /// </summary>
        public bool ServerHandleRequest(int senderClientId, LobbyRequestBroadcast request)
        {
            if (!IsServer)
                return false;

            if (LobbyRequests.OwnerOnly(request.kind) && !_roster.IsOwner(senderClientId))
            {
                string owner = _roster.TryGetOwner(out LobbyPlayer current) ? $"client {current.clientId}" : "nobody";
                Debug.LogWarning($"[Lobby] Ignored {request.kind} from client {senderClientId}: only the lobby owner ({owner}) may do that.");
                return false;
            }

            switch (request.kind)
            {
                case LobbyRequestKind.SetName:
                    if (!_roster.Rename(senderClientId, request.text))
                        return false;
                    ServerBroadcastState();
                    return true;

                case LobbyRequestKind.SetTeam:
                    // Teams are picked in the lobby. Mid-match a switch would change who can
                    // hurt whom and the colour a player wears; the screen hides it, the server
                    // has to refuse it too.
                    if (Phase != LobbyPhase.Lobby)
                    {
                        Debug.LogWarning($"[Lobby] Ignored SetTeam from client {senderClientId}: teams only change in the lobby.");
                        return false;
                    }
                    return ServerSetTeam(senderClientId, request.value);

                case LobbyRequestKind.SetSettings:
                    if (Phase != LobbyPhase.Lobby)
                    {
                        Debug.LogWarning($"[Lobby] Ignored SetSettings from client {senderClientId}: the rules only change in the lobby.");
                        return false;
                    }
                    LobbySettings requested = request.settings;
                    if (!LobbyRules.IsPlayableMap(requested.map, Application.CanStreamedLevelBeLoaded))
                        requested.map = _settings.map;
                    requested.mapPool = PlayableOnly(requested.mapPool);
                    ServerApplySettings(requested);
                    return true;

                case LobbyRequestKind.StartMatch:
                    if (ServerStartMatch())
                        return true;
                    Debug.LogWarning($"[Lobby] StartMatch from client {senderClientId} not possible now (phase {Phase}).");
                    return false;

                case LobbyRequestKind.ReturnToLobby:
                    if (ServerReturnToLobby())
                        return true;
                    Debug.LogWarning($"[Lobby] ReturnToLobby from client {senderClientId} not possible now (phase {Phase}, hub {(_useHub ? "on" : "off")}).");
                    return false;

                case LobbyRequestKind.Kick:
                    if (request.value == senderClientId)
                        return false;
                    string by = _roster.TryGet(senderClientId, out LobbyPlayer kicker) ? kicker.name : "the lobby owner";
                    return ServerKick(request.value, $"You were removed from the lobby by {by}.");
            }
            return false;
        }

        // A requested pool, without the scenes this build cannot load.
        private static string[] PlayableOnly(string[] pool)
        {
            if (pool == null)
                return null;
            var playable = new List<string>(pool.Length);
            foreach (string map in pool)
                if (LobbyRules.IsPlayableMap(map, Application.CanStreamedLevelBeLoaded))
                    playable.Add(map);
            return playable.ToArray();
        }

        private void OnServerConnectionState(ServerConnectionStateArgs args)
        {
            if (args.ConnectionState == LocalConnectionState.Started)
            {
                _serverId = Guid.NewGuid().ToString("N");
                // Direct play has already declared its match; everything else starts in the lobby.
                if (Phase == LobbyPhase.None)
                    Phase = LobbyPhase.Lobby;
                ApplyMaxPlayers();
                if (_advertise)
                    StartAdvertising();
                Changed?.Invoke();
                if (Phase == LobbyPhase.Lobby && _useHub && _loadRoutine == null)
                    _loadRoutine = StartCoroutine(LoadPlayScene(LobbyRules.HubSceneName, toMatch: false));
                else if (Phase == LobbyPhase.InMatch)
                    PlaySceneReady?.Invoke();
            }
            else if (args.ConnectionState == LocalConnectionState.Stopped)
            {
                ResetSession();
            }
        }

        private void OnAuthenticationResult(NetworkConnection connection, bool authenticated)
        {
            if (!authenticated || !IsServer)
                return;
            _roster.Add(connection.ClientId, null, connection.IsHost, _settings.teamCount);
            ServerBroadcastState();
        }

        private void OnRemoteConnectionState(NetworkConnection connection, RemoteConnectionStateArgs args)
        {
            if (args.ConnectionState != RemoteConnectionState.Stopped)
                return;
            ServerInputGuard.Forget(connection.ClientId);
            if (!_roster.Remove(connection.ClientId))
                return;
            ServerBroadcastState();

            // A lobby-mode dedicated server that everyone left mid-match goes back to the hub,
            // so the next group starts in the lobby.
            if (Phase == LobbyPhase.InMatch && ServerIsEmptyLobbyServer())
                ServerReturnToLobby();
        }

        private void OnRequest(NetworkConnection connection, LobbyRequestBroadcast request, Channel channel)
        {
            if (connection == null || !IsServer)
                return;
            if (request.kind == LobbyRequestKind.SetName)
                ServerEnsurePlayer(connection);
            ServerHandleRequest(connection.ClientId, request);
        }

        private void SetPhaseServer(LobbyPhase phase)
        {
            Phase = phase;
            ServerBroadcastState();
        }

        private void ServerBroadcastState()
        {
            if (!IsServer)
                return;

            // Which connection is the host's own is only known once that client has connected.
            foreach (NetworkConnection connection in Manager.ServerManager.Clients.Values)
                _roster.SetHost(connection.ClientId, connection.IsHost);
            _roster.UpdateOwner(_ownersEnabled);
            int ownerId = _roster.OwnerId;
            if (ownerId != _lastOwnerId)
            {
                _lastOwnerId = ownerId;
                if (_roster.TryGetOwner(out LobbyPlayer owner))
                    Debug.Log($"[Lobby] Lobby owner is now client {owner.clientId} ('{owner.name}').");
                else if (_ownersEnabled)
                    Debug.Log("[Lobby] The lobby has no owner (nobody is in it).");
            }

            Manager.ServerManager.Broadcast(new LobbyStateBroadcast
            {
                settings = _settings,
                phase = Phase,
                players = _roster.ToArray(),
                inHub = InHub,
                hubEnabled = _useHub,
                currentMap = CurrentMap,
            });
            UpdateAdvertisement();
            Changed?.Invoke();
        }

        private void ApplyMaxPlayers()
        {
            if (Manager != null && Manager.TransportManager != null && Manager.TransportManager.Transport != null)
                Manager.TransportManager.Transport.SetMaximumClients(_settings.maxPlayers + SpareConnections);
        }

        private void StartAdvertising()
        {
            if (_advertiser == null)
                _advertiser = LanAdvertiser.TryStart();
            UpdateAdvertisement();
        }

        private void StopAdvertising()
        {
            _advertiser?.Dispose();
            _advertiser = null;
        }

        private void UpdateAdvertisement()
        {
            if (_advertiser == null || Manager == null)
                return;
            _advertiser.SetInfo(new LanServerInfo
            {
                id = _serverId,
                name = _settings.name,
                // The map being played once there is one; before that the lobby's choice ("Random").
                map = string.IsNullOrEmpty(CurrentMap) ? LobbyRules.MapLabel(_settings) : CurrentMap,
                players = _roster.Count,
                maxPlayers = _settings.maxPlayers,
                teamCount = _settings.teamCount,
                phase = (int)Phase,
                port = Manager.TransportManager.Transport.GetPort(),
                protocol = LanDiscovery.Protocol,
                hasPassword = ServerHasPassword,
                build = BuildIdentity.Id,
                netProtocol = NetProtocol.Version,
                stocks = _settings.stocks,
                rounds = _settings.rounds,
                bestOf = _settings.roundWinRule == RoundWinRule.BestOf,
                round = Phase == LobbyPhase.Lobby ? 0 : RoundController.CurrentRound,
            });
        }

        /// <summary>Server: the LAN answer is rebuilt now (round code calls it when the round changes).</summary>
        public void ServerRefreshAdvertisement() => UpdateAdvertisement();

        private void ResetSession()
        {
            if (_loadRoutine != null)
            {
                StopCoroutine(_loadRoutine);
                _loadRoutine = null;
            }
            StopAdvertising();
            _advertise = false;
            _password = string.Empty;
            _rejectEditorClients = false;
            _useHub = false;
            _ownersEnabled = true;
            _lastOwnerId = -1;
            _lastMap = null;
            CurrentMap = string.Empty;
            ServerInputGuard.Clear();
            _roster.Clear();
            _settings = LobbySettings.Default(null);
            Phase = LobbyPhase.None;
            PlayScene = default;
            InHub = false;
            HubEnabled = false;
            Changed?.Invoke();
        }

        ///// Client /////

        public int LocalClientId
        {
            get
            {
                if (!IsClient || Manager.ClientManager.Connection == null)
                    return -1;
                return Manager.ClientManager.Connection.ClientId;
            }
        }

        public bool TryGetPlayer(int clientId, out LobbyPlayer player) => _roster.TryGet(clientId, out player);

        public bool TryGetLocalPlayer(out LobbyPlayer player)
        {
            int clientId = LocalClientId;
            player = default;
            return clientId >= 0 && _roster.TryGet(clientId, out player);
        }

        public bool TryGetOwner(out LobbyPlayer owner) => _roster.TryGetOwner(out owner);

        /// <summary>This peer's player owns the lobby: the rules, Start, Kick and Return to lobby are theirs.</summary>
        public bool IsLocalOwner => TryGetLocalPlayer(out LobbyPlayer me) && me.isOwner;

        /// <summary>Saves this machine's player name and, in a session, tells the server.</summary>
        public void SetLocalName(string name)
        {
            name = LobbyRules.CleanName(name, LocalPlayerName);
            PlayerPrefs.SetString(PlayerNameKey, name);
            SendRequest(new LobbyRequestBroadcast { kind = LobbyRequestKind.SetName, text = name });
        }

        public void RequestTeam(int team)
        {
            SendRequest(new LobbyRequestBroadcast { kind = LobbyRequestKind.SetTeam, value = team });
        }

        /// <summary>Owner only (the server checks): new rules for the session.</summary>
        public void RequestSettings(LobbySettings settings)
        {
            SendRequest(new LobbyRequestBroadcast { kind = LobbyRequestKind.SetSettings, settings = settings });
        }

        /// <summary>Owner only (the server checks).</summary>
        public void RequestStartMatch() => SendRequest(new LobbyRequestBroadcast { kind = LobbyRequestKind.StartMatch });

        /// <summary>Owner only (the server checks).</summary>
        public void RequestReturnToLobby() => SendRequest(new LobbyRequestBroadcast { kind = LobbyRequestKind.ReturnToLobby });

        /// <summary>Owner only (the server checks).</summary>
        public void RequestKick(int clientId) => SendRequest(new LobbyRequestBroadcast { kind = LobbyRequestKind.Kick, value = clientId });

        private void SendRequest(LobbyRequestBroadcast request)
        {
            if (IsClient && Manager.ClientManager.Connection != null && Manager.ClientManager.Connection.IsAuthenticated)
                Manager.ClientManager.Broadcast(request);
        }

        private void OnClientAuthenticated()
        {
            // On a player host the server added this connection to the roster before it knew the
            // connection was its own client; sending the state again marks it as the host.
            if (IsServer)
                ServerBroadcastState();
            Manager.ClientManager.Broadcast(new LobbyRequestBroadcast { kind = LobbyRequestKind.SetName, text = LocalPlayerName });
        }

        private void OnState(LobbyStateBroadcast state, Channel channel)
        {
            // A host already holds the real thing.
            if (IsServer)
                return;
            _settings = state.settings;
            Phase = state.phase;
            InHub = state.inHub;
            HubEnabled = state.hubEnabled;
            CurrentMap = state.currentMap ?? string.Empty;
            _roster.Replace(state.players);
            Changed?.Invoke();
        }

        // Scenes the session loaded (hub, maps): leaving the session from one of them goes back
        // to the menu, since nothing else would.
        private void OnAnyLoadEnd(SceneLoadEndEventArgs args)
        {
            if (args.LoadedScenes == null)
                return;
            foreach (Scene scene in args.LoadedScenes)
                if (scene.IsValid())
                    _sessionScenes.Add(scene.name);
        }

        private void OnClientConnectionState(ClientConnectionStateArgs args)
        {
            if (args.ConnectionState != LocalConnectionState.Stopped)
                return;

            if (!IsServer && Phase != LobbyPhase.None)
                ResetSession();

            Scene active = UnitySceneManager.GetActiveScene();
            bool inSessionScene = active.IsValid() && _sessionScenes.Contains(active.name);
            _sessionScenes.Clear();
            if (inSessionScene && GameSession.ReturnToMenuWhenSessionEnds)
                GameSession.ReturnToMenu();
        }
    }
}
