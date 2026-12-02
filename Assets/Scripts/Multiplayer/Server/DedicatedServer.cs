using System;
using System.Collections;
using FishNet.Connection;
using FishNet.Managing;
using FishNet.Managing.Scened;
using FishNet.Transporting;
using Fragsurf.Movement;
using UnityEngine;
using UnitySceneManager = UnityEngine.SceneManagement.SceneManager;

namespace GAUNTLET.Networking
{
    /// <summary>
    /// The server-only process. It has no local player: it starts the FishNet server on the
    /// session's NetworkManager (GameSession), loads the map as a global scene and then simulates whoever
    /// connects. Clients join it the same way they join a player host.
    ///
    /// It runs when the player is started with -server (any build, normally together with
    /// -batchmode -nographics) or in a Unity Dedicated Server build, where no flag is needed.
    /// Arguments: -port &lt;n&gt;, -map &lt;scene name or random&gt;, -mappool &lt;A,B,...&gt;, -maxplayers &lt;n&gt;, -name &lt;text&gt;,
    /// -teams &lt;n&gt;, -friendlyfire, -palette &lt;n&gt;, -nodiscovery (DedicatedServerOptions).
    /// By default there is no lobby phase: the match runs from the start and clients drop in.
    /// With -lobby the server starts in the lobby hub instead, and the first player to join owns
    /// the lobby and starts the match (<see cref="Lobby"/>).
    /// </summary>
    public sealed class DedicatedServer : MonoBehaviour
    {
        private const float StartTimeoutSeconds = 10f;
        private const float MapLoadTimeoutSeconds = 60f;

        private DedicatedServerOptions _options;
        private NetworkManager _manager;
        // True when this component is the reason the process exists: it caps the frame rate,
        // mutes audio and exits the process on a failed start. False when a test launched it.
        private bool _ownsProcess;
        // The map the match starts on: -map's, or the pick for -map random and -mappool.
        private string _map;

        /// <summary>The server is listening and the map is loaded.</summary>
        public bool Ready { get; private set; }
        public string Failure { get; private set; }

        public static bool IsServerBuild
        {
            get
            {
#if UNITY_SERVER && !UNITY_EDITOR
                return true;
#else
                return false;
#endif
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoStart()
        {
            if (Application.isEditor)
                return;

            DedicatedServerOptions options = DedicatedServerOptions.Parse(Environment.GetCommandLineArgs(), IsServerBuild,
                Environment.GetEnvironmentVariable(DedicatedServerOptions.PasswordEnvironmentVariable));
            if (options.Enabled)
                Launch(options, ownsProcess: true);
        }

        public static DedicatedServer Launch(DedicatedServerOptions options, bool ownsProcess)
        {
            GameObject go = new GameObject("DedicatedServer");
            DontDestroyOnLoad(go);
            DedicatedServer server = go.AddComponent<DedicatedServer>();
            server._options = options;
            server._ownsProcess = ownsProcess;
            server.StartCoroutine(server.Run());
            return server;
        }

        private IEnumerator Run()
        {
            if (_options.Error != null)
            {
                Fail(_options.Error);
                yield break;
            }

            _manager = GameSession.EnsureNetworkManager();
            if (_manager == null)
            {
                Fail("no NetworkManager prefab.");
                yield break;
            }

            // In a Dedicated Server build FishNet would start the server by itself from
            // NetworkManager.Start, before the port is set. This runs before that Start.
            _manager.ServerManager.SetStartOnHeadless(false);

            Transport transport = _manager.TransportManager.Transport;
            if (_manager.ServerManager.Started && _options.Port.HasValue && transport.GetPort() != _options.Port.Value)
            {
                _manager.ServerManager.StopConnection(false);
                while (transport.GetConnectionState(true) != LocalConnectionState.Stopped)
                    yield return null;
            }

            if (_options.Port.HasValue)
                transport.SetPort(_options.Port.Value);

            // The session's rules, the player limit among them, and whether it answers LAN
            // searches. After the stop above, which clears them.
            Lobby lobby = Lobby.Instance;
            // Lobby mode: the hub, with an owner among the players. Otherwise nobody owns the
            // session; its rules are the command line's.
            lobby.ServerConfigure(_options.ToLobbySettings(), _options.Advertise,
                                  lobbyInHub: _options.LobbyMode, owners: _options.LobbyMode);
            // The login check: the join password, and editor clients only with -allowmismatch.
            lobby.ServerSetAccess(_options.Password, rejectEditorClients: !_options.AllowMismatch);

            if (!Application.CanStreamedLevelBeLoaded(_options.Map))
            {
                Fail($"map '{_options.Map}' is not in this build.");
                yield break;
            }
            foreach (string poolMap in _options.MapPool)
            {
                if (!LobbyRules.IsPlayableMap(poolMap, Application.CanStreamedLevelBeLoaded))
                {
                    Fail($"-mappool map '{poolMap}' is not a playable map in this build.");
                    yield break;
                }
            }
            _map = lobby.ServerPickNextMap(null);
            if (_map == null)
            {
                Fail($"no map in this build fits -map {LobbyRules.MapLabel(lobby.Settings)}.");
                yield break;
            }
            if (_options.LobbyMode && !Lobby.HubAvailable)
            {
                Fail($"-lobby needs the hub scene '{LobbyRules.HubSceneName}', which is not in this build.");
                yield break;
            }

            if (!_manager.ServerManager.Started && !_manager.ServerManager.StartConnection())
            {
                Fail($"could not start listening on port {transport.GetPort()}.");
                yield break;
            }

            float deadline = Time.realtimeSinceStartup + StartTimeoutSeconds;
            yield return null;
            while (!_manager.ServerManager.Started)
            {
                // A port that is already taken shows up as the socket going back to Stopped.
                if (transport.GetConnectionState(true) == LocalConnectionState.Stopped ||
                    Time.realtimeSinceStartup > deadline)
                {
                    Fail($"could not start listening on port {transport.GetPort()} (is it already in use?).");
                    yield break;
                }

                yield return null;
            }

            _manager.ServerManager.OnRemoteConnectionState += OnRemoteConnectionState;

            if (_options.LobbyMode)
            {
                // The lobby loads the hub itself when the server starts; wait for it.
                deadline = Time.realtimeSinceStartup + MapLoadTimeoutSeconds;
                while (!(lobby.Phase == LobbyPhase.Lobby && lobby.InHub) && Time.realtimeSinceStartup <= deadline)
                    yield return null;
                if (!lobby.InHub)
                {
                    Fail($"the lobby hub '{LobbyRules.HubSceneName}' did not load.");
                    yield break;
                }
                FinishStart(lobby, transport);
                yield break;
            }

            bool loadFinished = false;
            Action<SceneLoadEndEventArgs> onLoadEnd = args =>
            {
                if (args.QueueData.AsServer)
                    loadFinished = true;
            };
            _manager.SceneManager.OnLoadEnd += onLoadEnd;

            // A global scene: every client that connects is told to load it, and the menu
            // scene this process started in is unloaded.
            SceneLookupData lookup = new SceneLookupData(_map);
            SceneLoadData load = new SceneLoadData(lookup);
            load.ReplaceScenes = ReplaceOption.All;
            load.PreferredActiveScene = new PreferredScene(lookup);
            _manager.SceneManager.LoadGlobalScenes(load);

            deadline = Time.realtimeSinceStartup + MapLoadTimeoutSeconds;
            while (!loadFinished && Time.realtimeSinceStartup <= deadline)
                yield return null;
            _manager.SceneManager.OnLoadEnd -= onLoadEnd;

            if (!UnitySceneManager.GetSceneByName(_map).isLoaded)
            {
                Fail($"map '{_map}' did not load.");
                yield break;
            }

            // No lobby phase: whoever connects is spawned into the match.
            lobby.ServerBeginMatch(UnitySceneManager.GetSceneByName(_map));
            FinishStart(lobby, transport);
        }

        private void FinishStart(Lobby lobby, Transport transport)
        {
            if (_ownsProcess)
            {
                // Nothing is rendered, so nothing else paces the loop. Without a cap the
                // process spins a whole core. FishNet needs at least one frame per tick.
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = _manager.TimeManager.TickRate + 15;
                AudioListener.volume = 0f;
            }

            Ready = true;
            LogReady(lobby, transport);
        }

        private void LogReady(Lobby lobby, Transport transport)
        {
            LobbySettings rules = lobby.Settings;
            bool diagnostics = DiagnosticsPolicy.CompiledIn && DiagnosticsPolicy.Allowed;
            // Build, port, password and diagnostics first: what the deploy check and a bug report
            // need. Never the password itself.
            Debug.Log($"[DedicatedServer] Starting: build={BuildIdentity.Id}, protocol={NetProtocol.Version}, port={transport.GetPort()} (UDP), " +
                      $"password={(lobby.ServerHasPassword ? "set" : "none")}, diagnostics={(diagnostics ? "on" : "off")}, " +
                      $"editorClients={(_options.AllowMismatch ? "allowed" : "refused")}.");
            string mode = _options.LobbyMode ? $"lobby (hub {LobbyRules.HubSceneName}, owner starts the match)" : "match";
            Debug.Log($"[DedicatedServer] Ready. name='{rules.name}', build={BuildIdentity.Id}, port={transport.GetPort()} (UDP), mode={mode}, map={(_options.LobbyMode ? LobbyRules.MapLabel(rules) : _map)}, " +
                      $"tickRate={_manager.TimeManager.TickRate}, maxPlayers={rules.maxPlayers}, " +
                      $"teams={(LobbyRules.TeamsEnabled(rules.teamCount) ? rules.teamCount.ToString() : "free-for-all")}, " +
                      $"friendlyFire={rules.friendlyFire}, palette={rules.palette}, " +
                      $"rounds={(rules.roundWinRule == RoundWinRule.BestOf ? "best of" : "first to")} {rules.rounds}, stocks={rules.stocks}, " +
                      $"password={(lobby.ServerHasPassword ? "set" : "none")}, diagnostics={(diagnostics ? "on" : "off")}, " +
                      $"lanDiscovery={(_options.Advertise ? $"UDP {LanDiscovery.Port}" : "off")}.");
        }

        private void OnRemoteConnectionState(NetworkConnection connection, RemoteConnectionStateArgs args)
        {
            if (args.ConnectionState == RemoteConnectionState.Started)
            {
                string address = _manager.TransportManager.Transport.GetConnectionAddress(connection.ClientId);
                Debug.Log($"[DedicatedServer] Client {connection.ClientId} connected from {address}. players={_manager.ServerManager.Clients.Count}.");
            }
            else if (args.ConnectionState == RemoteConnectionState.Stopped)
            {
                // The leaving client is still in the list while this runs.
                int remaining = Mathf.Max(0, _manager.ServerManager.Clients.Count - 1);
                Debug.Log($"[DedicatedServer] Client {connection.ClientId} disconnected. players={remaining}.");
            }
        }

        private void Fail(string reason)
        {
            Failure = reason;
            Debug.LogError($"[DedicatedServer] Not started: {reason}");
            if (_ownsProcess)
                Application.Quit(1);
        }

        private void OnDestroy()
        {
            if (_manager != null)
                _manager.ServerManager.OnRemoteConnectionState -= OnRemoteConnectionState;
        }
    }
}
