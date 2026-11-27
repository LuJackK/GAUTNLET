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
    /// The session's lobby: its rules, who is in it, and whether the match has begun.
    ///
    /// One exists per process, created on first use, and <see cref="GameSession"/> binds it to
    /// the NetworkManager. The server owns the state and sends all of it to everyone whenever
    /// anything changes (<see cref="LobbyStateBroadcast"/>); it travels as FishNet broadcasts, so
    /// there is no networked object and it works before any scene is loaded. Clients ask for
    /// changes about themselves with <see cref="LobbyRequestBroadcast"/>. Rules and the start of
    /// the match are changed only by code running in the server's process: the host's lobby
    /// screen, or the dedicated server's command line.
    ///
    /// Nobody has a character while <see cref="Phase"/> is Lobby. <see cref="ServerStartMatch"/>
    /// loads the map for everyone and <see cref="MatchStarted"/> tells PlayerSpawnService to
    /// spawn them. A client that connects during a match is sent the map and spawned once it has
    /// loaded it. A dedicated server and direct play skip the lobby phase
    /// (<see cref="ServerBeginMatch"/>).
    /// </summary>
    public sealed class Lobby : MonoBehaviour
    {
        private const string PlayerNameKey = "gauntlet.playerName";
        private const float MapLoadTimeoutSeconds = 60f;
        /// <summary>
        /// Connections the transport accepts beyond the player limit, so that someone joining a
        /// full session reaches the login check and is told it is full instead of timing out.
        /// </summary>
        public const int SpareConnections = 4;

        private static Lobby _instance;

        private readonly LobbyRoster _roster = new LobbyRoster();
        private LobbySettings _settings = LobbySettings.Default(null);
        private bool _advertise;
        private LanAdvertiser _advertiser;
        private string _serverId;
        private Coroutine _loadRoutine;
        // Server only, never sent to clients.
        private string _password = string.Empty;
        private bool _rejectEditorClients;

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

        public NetworkManager Manager { get; private set; }
        public LobbySettings Settings => _settings;
        public LobbyPhase Phase { get; private set; }
        public IReadOnlyList<LobbyPlayer> Players => _roster.Players;
        /// <summary>Server only: the scene the match is played in. Invalid outside a match.</summary>
        public Scene MatchScene { get; private set; }
        /// <summary>True in the process that runs the session, a player host's included.</summary>
        public bool IsServer => Manager != null && Manager.IsServerStarted;
        public bool IsClient => Manager != null && Manager.IsClientStarted;
        /// <summary>Server only: whether joining needs a password. The password itself stays on the server.</summary>
        public bool ServerHasPassword => !string.IsNullOrEmpty(_password);

        /// <summary>Settings, phase or roster changed. Raised on every peer.</summary>
        public event Action Changed;
        /// <summary>Server only: the map is loaded and characters may be spawned.</summary>
        public event Action MatchStarted;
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
            }

            bool hadSession = Phase != LobbyPhase.None || _roster.Count > 0;
            Manager = null;
            if (hadSession)
                ResetSession();
        }

        ///// Server /////

        /// <summary>
        /// Sets the session's rules, before the server starts or while it runs. With
        /// <paramref name="advertise"/> the server answers LAN searches.
        /// </summary>
        public void ServerConfigure(LobbySettings settings, bool advertise)
        {
            _advertise = advertise;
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
        }

        /// <summary>Sets or clears the join password; applies to whoever joins next.</summary>
        public void ServerSetPassword(string password)
        {
            _password = password != null ? password.Trim() : string.Empty;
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

        /// <summary>
        /// Lobby to match: loads the map for everyone, then lets characters spawn. Only from the
        /// lobby phase. False when it cannot start (not the server, unknown map).
        /// </summary>
        public bool ServerStartMatch()
        {
            if (!IsServer || Phase != LobbyPhase.Lobby)
                return false;

            string map = _settings.map;
            if (string.IsNullOrEmpty(map) || !Application.CanStreamedLevelBeLoaded(map))
            {
                Debug.LogError($"Lobby: map '{map}' is not in the build's scene list; the match cannot start.");
                return false;
            }

            _loadRoutine = StartCoroutine(LoadMatch(map));
            return true;
        }

        private IEnumerator LoadMatch(string map)
        {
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
            // later, and whatever they had loaded (the menu) is unloaded.
            SceneLookupData lookup = new SceneLookupData(map);
            SceneLoadData load = new SceneLoadData(lookup);
            load.ReplaceScenes = ReplaceOption.All;
            load.PreferredActiveScene = new PreferredScene(lookup);
            manager.SceneManager.LoadGlobalScenes(load);

            float deadline = Time.realtimeSinceStartup + MapLoadTimeoutSeconds;
            while (!finished && manager != null && manager.IsServerStarted && Time.realtimeSinceStartup <= deadline)
                yield return null;

            if (manager != null)
                manager.SceneManager.OnLoadEnd -= onLoadEnd;
            _loadRoutine = null;
            if (manager == null || manager != Manager || !manager.IsServerStarted)
                yield break;

            Scene scene = UnitySceneManager.GetSceneByName(map);
            if (!scene.isLoaded)
            {
                Debug.LogError($"Lobby: map '{map}' did not load; back to the lobby.");
                SetPhaseServer(LobbyPhase.Lobby);
                yield break;
            }

            ServerBeginMatch(scene);
        }

        /// <summary>
        /// Declares the match running in a scene that is already loaded. For sessions with no
        /// lobby phase: a dedicated server after it has loaded its map, and direct play, which
        /// calls this before the server has even started.
        /// </summary>
        public void ServerBeginMatch(Scene scene)
        {
            MatchScene = scene;
            if (string.IsNullOrEmpty(_settings.map))
                _settings.map = scene.name;
            Phase = LobbyPhase.InMatch;
            if (IsServer)
            {
                ServerBroadcastState();
                MatchStarted?.Invoke();
            }
            else
            {
                Changed?.Invoke();
            }
        }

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
                if (Phase == LobbyPhase.InMatch)
                    MatchStarted?.Invoke();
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
            if (_roster.Remove(connection.ClientId))
                ServerBroadcastState();
        }

        private void OnRequest(NetworkConnection connection, LobbyRequestBroadcast request, Channel channel)
        {
            if (connection == null || !IsServer)
                return;

            bool changed = false;
            switch (request.kind)
            {
                case LobbyRequestKind.SetName:
                    ServerEnsurePlayer(connection);
                    changed = _roster.Rename(connection.ClientId, request.text);
                    break;
                case LobbyRequestKind.SetTeam:
                    changed = _roster.SetTeam(connection.ClientId, request.value, _settings.teamCount);
                    break;
            }

            if (changed)
                ServerBroadcastState();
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

            Manager.ServerManager.Broadcast(new LobbyStateBroadcast
            {
                settings = _settings,
                phase = Phase,
                players = _roster.ToArray(),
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
                map = _settings.map,
                players = _roster.Count,
                maxPlayers = _settings.maxPlayers,
                teamCount = _settings.teamCount,
                phase = (int)Phase,
                port = Manager.TransportManager.Transport.GetPort(),
                protocol = LanDiscovery.Protocol,
            });
        }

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
            ServerInputGuard.Clear();
            _roster.Clear();
            _settings = LobbySettings.Default(null);
            Phase = LobbyPhase.None;
            MatchScene = default;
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
            _roster.Replace(state.players);
            Changed?.Invoke();
        }

        private void OnClientConnectionState(ClientConnectionStateArgs args)
        {
            if (args.ConnectionState == LocalConnectionState.Stopped && !IsServer && Phase != LobbyPhase.None)
                ResetSession();
        }
    }
}
