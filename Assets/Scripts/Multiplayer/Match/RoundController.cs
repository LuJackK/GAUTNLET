using System;
using System.Collections.Generic;
using FishNet.Connection;
using FishNet.Managing;
using FishNet.Transporting;
using UnityEngine;

namespace GAUNTLET.Networking
{
    /// <summary>
    /// Runs a match's rounds on the server: countdown, fight, round result, next map, match
    /// result, then back to the lobby (or a new match where there is no lobby hub).
    ///
    /// One exists per process, created by <see cref="GameSession.EnsureNetworkManager"/> next to
    /// <see cref="MatchState"/>. The server owns a <see cref="RoundLedger"/> (the rules, pure and
    /// tested) and is the only thing that calls it; everyone gets the result as a
    /// <see cref="RoundStateBroadcast"/> (<see cref="State"/>), like the stock state. Nothing here is
    /// in <c>MoveData</c>.
    ///
    /// Inputs: a new play scene in a match starts the match (the first map) or the next round's
    /// countdown (after <see cref="RoundEvent.NextRound"/>); the lobby roster is mirrored into the
    /// ledger (joins and leaves); and once per server tick, before that tick simulates, the ledger
    /// is updated with who is still alive (<see cref="MatchState"/>). Updating on the next pre-tick
    /// means every ring-out of the previous tick has been counted, so the last two players rung
    /// out on the same tick are a tie, not a win for whichever was checked second.
    ///
    /// Countdown freeze: during a contested countdown (two or more sides present) nobody has a
    /// character. Characters are despawned when such a countdown starts and spawned when the
    /// fight starts (<see cref="HoldsSpawns"/>, asked by <see cref="PlayerSpawnService"/>). The
    /// spawn is server-authoritative, so host and clients agree without any input gate or
    /// <c>MoveData</c> field. A lone player (direct play, the tutorial, an empty server's first
    /// joiner) is never held: their round is uncontested and has nothing to wait for.
    /// </summary>
    public sealed class RoundController : MonoBehaviour
    {
        private static RoundController _instance;

        [SerializeField] private bool logChanges = true;
        [Tooltip("A one-line text readout of the round at the top of the screen. A stand-in until the match HUD exists.")]
        [SerializeField] private bool showReadout = true;

        private readonly RoundLedger _ledger = new RoundLedger();
        // Client ids added to the ledger this match, mirrored from the lobby roster.
        private readonly HashSet<int> _members = new HashSet<int>();
        private readonly List<int> _scratch = new List<int>();
        private readonly List<int> _alive = new List<int>();
        private Lobby _lobby;
        private NetworkManager _manager;
        // The play scene (Lobby.PlaySceneVersion, and its handle) the ledger's round belongs to; a new one is the next round or a new match.
        private int _sceneVersion;
        private int _sceneHandle;
        // Characters are being held back for a countdown.
        private bool _holding;
        private RoundStateBroadcast _state = EmptyState();
        private GUIStyle _readoutStyle;

        /// <summary>The UI's MatchHud draws <see cref="Describe"/> itself; the OnGUI line stands down.</summary>
        public static bool ReadoutDrawnByHud { get; set; }

        /// <summary>The round controller, created if this process does not have one yet.</summary>
        public static RoundController Instance
        {
            get
            {
                if (_instance == null)
                {
                    _instance = FindFirstObjectByType<RoundController>();
                    if (_instance == null)
                    {
                        GameObject go = new GameObject("RoundController");
                        DontDestroyOnLoad(go);
                        _instance = go.AddComponent<RoundController>();
                    }
                }
                return _instance;
            }
        }

        /// <summary>The round controller if there is one. For code that runs while things are being torn down.</summary>
        public static bool TryGetInstance(out RoundController controller)
        {
            controller = _instance;
            return controller != null;
        }

        /// <summary>The round flow as the server last sent it (the server's own on a host). Known on every peer.</summary>
        public RoundStateBroadcast State => _state;
        /// <summary>The state changed. Raised on every peer.</summary>
        public event Action Changed;
        /// <summary>Server: a round event happened (after the server acted on it and broadcast the state).</summary>
        public event Action<RoundEvent> RoundEventServer;
        /// <summary>For tests: the server's ledger.</summary>
        internal RoundLedger Ledger => _ledger;

        /// <summary>The round being played, from 1; 0 outside a match or when there is no controller.</summary>
        public static int CurrentRound =>
            TryGetInstance(out RoundController controller) && controller._state.phase != RoundPhase.None ? controller._state.round : 0;

        /// <summary>
        /// Server, from <see cref="PlayerSpawnService"/>: nobody may be given a character now,
        /// because a contested round is counting down. Everyone is spawned when the fight starts.
        /// </summary>
        public static bool HoldsSpawns() => TryGetInstance(out RoundController controller) && controller.ServerHoldsSpawns();

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }
            _instance = this;
            DontDestroyOnLoad(gameObject);

            _lobby = Lobby.Instance;
            _lobby.ManagerBound += Bind;
            _lobby.Changed += OnLobbyChanged;
            _lobby.PlaySceneReady += OnPlaySceneReady;
            if (_lobby.Manager != null)
                Bind(_lobby.Manager);
        }

        private void OnDestroy()
        {
            if (_instance != this)
                return;
            _instance = null;
            if (_lobby != null)
            {
                _lobby.ManagerBound -= Bind;
                _lobby.Changed -= OnLobbyChanged;
                _lobby.PlaySceneReady -= OnPlaySceneReady;
            }
            Unbind();
        }

        ///// Binding /////

        private void Bind(NetworkManager manager)
        {
            if (ReferenceEquals(manager, _manager) && manager != null)
                return;
            Unbind();
            _manager = manager;
            if (manager == null)
                return;

            manager.TimeManager.OnPreTick += OnPreTick;
            manager.ServerManager.OnServerConnectionState += OnServerConnectionState;
            manager.ServerManager.OnAuthenticationResult += OnAuthenticationResult;
            manager.ClientManager.OnClientConnectionState += OnClientConnectionState;
            manager.ClientManager.RegisterBroadcast<RoundStateBroadcast>(OnState);
        }

        private void Unbind()
        {
            if (_manager != null)
            {
                _manager.TimeManager.OnPreTick -= OnPreTick;
                _manager.ServerManager.OnServerConnectionState -= OnServerConnectionState;
                _manager.ServerManager.OnAuthenticationResult -= OnAuthenticationResult;
                _manager.ClientManager.OnClientConnectionState -= OnClientConnectionState;
                _manager.ClientManager.UnregisterBroadcast<RoundStateBroadcast>(OnState);
            }
            _manager = null;
            Clear();
        }

        private bool IsServer => _manager != null && _manager.IsServerStarted;
        private uint Tick => _manager != null ? _manager.TimeManager.Tick : 0;
        private int TickRate => _manager != null ? _manager.TimeManager.TickRate : 0;
        // Stocks are counted and characters exist: the map is up during a match.
        private bool MatchSceneUp => _lobby.Phase == LobbyPhase.InMatch && _lobby.CharactersMaySpawn;

        ///// Server: following the lobby /////

        // Brings the ledger in line with the lobby: no match outside one, a new match or the next
        // round's countdown for a new play scene. Cheap; called before every decision.
        private void ServerSync()
        {
            if (!IsServer)
                return;

            if (_lobby.Phase == LobbyPhase.Lobby || _lobby.Phase == LobbyPhase.None)
            {
                if (_ledger.Phase != RoundPhase.None)
                    ServerStop();
                return;
            }
            // Loading: the ledger waits (Intermission, or a match about to start).
            if (!MatchSceneUp)
                return;

            // A new play scene, or the same map played again in place (same scene and handle).
            int version = _lobby.PlaySceneVersion;
            if (version == _sceneVersion)
                return;
            int handle = _lobby.PlayScene.handle;
            bool sameScene = handle == _sceneHandle;
            _sceneVersion = version;
            _sceneHandle = handle;

            uint tick = Tick;
            if (_ledger.Phase == RoundPhase.Intermission)
            {
                _ledger.BeginCountdown(tick);
                if (logChanges)
                    Debug.Log($"[Round] Round {_ledger.Round} on {_lobby.PlayScene.name}: countdown.");
            }
            else
            {
                if (_ledger.Phase != RoundPhase.None && _ledger.Phase != RoundPhase.MatchOver)
                    Debug.LogWarning($"[Round] The map changed during {_ledger.Phase} without the round flow asking; starting a new match.");
                _members.Clear();
                RoundSettings settings = RoundSettings.FromLobby(_lobby.Settings, TickRate);
                _ledger.StartMatch(settings, _lobby.Settings.teamCount, tick);
                if (logChanges)
                    Debug.Log($"[Round] Match starts on {_lobby.PlayScene.name}: {(settings.winRule == RoundWinRule.BestOf ? "best of" : "first to")} {settings.rounds}, " +
                              $"{settings.stocks} stock(s), ties {settings.tieRule}, maps {settings.mapPolicy}, " +
                              $"{(LobbyRules.TeamsEnabled(_lobby.Settings.teamCount) ? $"{_lobby.Settings.teamCount} teams" : "free-for-all")}.");
            }
            SyncMembers();
            // MatchState starts a stock round by itself for a new scene, not for the same one again.
            // After the countdown has begun, so the spawns this asks for are held back by it.
            if (sameScene && MatchState.TryGetInstance(out MatchState match))
                match.ServerResetStocks();
            ServerBroadcastState();
        }

        // The ledger's players follow the lobby roster. True when anything changed.
        private bool SyncMembers()
        {
            if (_ledger.Phase == RoundPhase.None)
                return false;

            bool changed = false;
            IReadOnlyList<LobbyPlayer> players = _lobby.Players;
            for (int i = 0; i < players.Count; i++)
            {
                LobbyPlayer player = players[i];
                if (_members.Add(player.clientId))
                {
                    _ledger.AddPlayer(player.clientId, player.team);
                    changed = true;
                }
            }

            _scratch.Clear();
            foreach (int clientId in _members)
                if (!_lobby.TryGetPlayer(clientId, out _))
                    _scratch.Add(clientId);
            foreach (int clientId in _scratch)
            {
                _members.Remove(clientId);
                _ledger.RemovePlayer(clientId);
                changed = true;
            }
            return changed;
        }

        private void OnLobbyChanged()
        {
            if (!IsServer)
                return;
            ServerSync();
            if (SyncMembers())
                ServerBroadcastState();
        }

        private void OnPlaySceneReady() => ServerSync();

        ///// Server: every tick /////

        private void OnPreTick()
        {
            if (!IsServer)
                return;
            ServerSync();
            // Also on lobby changes; every tick as well, so a join or leave is never missed.
            if (SyncMembers())
                ServerBroadcastState();

            // Only with the map up: during a load stocks are not counted and nobody is alive.
            // ServerEnsureRound: the stock round must belong to this scene before anyone is counted alive.
            if (_ledger.Phase != RoundPhase.None && MatchSceneUp && MatchState.TryGetInstance(out MatchState match) &&
                match.ServerEnsureRound())
            {
                if (_ledger.Teams)
                    match.GetAliveTeams(_alive);
                else
                    match.GetAlivePlayers(_alive);

                uint tick = Tick;
                RoundEvent roundEvent = _ledger.Update(tick, _alive);
                if (roundEvent != RoundEvent.None)
                    ServerHandle(roundEvent, tick, match);
            }
            ServerUpdateHold();
        }

        private void ServerHandle(RoundEvent roundEvent, uint tick, MatchState match)
        {
            switch (roundEvent)
            {
                case RoundEvent.FightStarted:
                    // Everyone held back by the countdown is spawned by ServerUpdateHold, right after this.
                    // Nobody could lose a stock in a held countdown. A lone player could (they are not
                    // held); one who used them all up starts the fight with a fresh set.
                    Log($"Round {_ledger.Round}: fight ({(_ledger.Contested ? $"{_ledger.PresentSideCount} sides" : "uncontested, plays on")}).");
                    if (!_ledger.Contested && _alive.Count == 0 && _ledger.PresentSideCount > 0)
                        match.ServerResetStocks();
                    break;

                case RoundEvent.RoundRestarted:
                    Log($"Round {_ledger.Round} restarts: {(_ledger.PresentSideCount >= 2 ? "a second side is here" : "the lone side is out")}.");
                    match.ServerResetStocks();
                    break;

                case RoundEvent.RoundWon:
                    Log($"Round {_ledger.Round} won by {SideName(_ledger.LastWinner)}.");
                    break;

                case RoundEvent.RoundDrawn:
                    Log($"Round {_ledger.Round} drawn ({_ledger.LastTied.Count} out on the same tick).");
                    break;

                case RoundEvent.NextRound:
                    ServerGoToNextRound(tick, match);
                    break;

                case RoundEvent.ReplayRound:
                    Log($"Round {_ledger.Round} is played again (tie).");
                    // Countdown first, so the reset's spawns are held back by it.
                    _ledger.BeginCountdown(tick);
                    match.ServerResetStocks();
                    break;

                case RoundEvent.MatchWon:
                    Log($"Match won by {SideName(_ledger.MatchWinner)} after {_ledger.RoundsPlayed} round(s).");
                    break;

                case RoundEvent.MatchAbandoned:
                    Log("Everyone left the match; it ends with no winner.");
                    break;

                case RoundEvent.ResultsOver:
                    ServerEndMatch(tick, match);
                    break;
            }

            ServerBroadcastState();
            RoundEventServer?.Invoke(roundEvent);
        }

        private void ServerGoToNextRound(uint tick, MatchState match)
        {
            string map = ServerNextMap();
            Log($"Round {_ledger.Round} next, on {map}.");
            // The same map again is played in place (Lobby.ServerChangeMap): FishNet cannot reload a loaded scene.
            if (_lobby.ServerChangeMap(map))
                return;
            // Could not load it: play the round where we are.
            Debug.LogWarning($"[Round] Could not change the map to '{map}'; round {_ledger.Round} is played on this map.");
            _ledger.BeginCountdown(tick);
            match.ServerResetStocks();
        }

        private void ServerEndMatch(uint tick, MatchState match)
        {
            if (_lobby.HubEnabled && _lobby.ServerReturnToLobby())
            {
                Log("Results over; back to the lobby.");
                return;
            }

            // No hub (a dedicated server without -lobby, direct play): a new match. The new
            // scene starts it (ServerSync, from MatchOver).
            string map = ServerNextMap();
            Log($"Results over; a new match on {map}.");
            if (_lobby.ServerChangeMap(map))
                return;
            Debug.LogWarning($"[Round] Could not change the map to '{map}'; the new match is played on this map.");
            _members.Clear();
            _ledger.StartMatch(RoundSettings.FromLobby(_lobby.Settings, TickRate), _lobby.Settings.teamCount, tick);
            SyncMembers();
            match.ServerResetStocks();
        }

        private string ServerNextMap()
        {
            LobbySettings settings = _lobby.Settings;
            return RoundRules.NextMap(_ledger.Settings, settings.mapMode, settings.map, _lobby.LastMap,
                (mode, previous) => _lobby.ServerPickNextMap(previous, mode));
        }

        ///// Server: countdown freeze /////

        private bool ServerHoldsSpawns()
        {
            if (!IsServer)
                return false;
            // A spawn can be asked for before this hears of a new scene.
            ServerSync();
            return ShouldHold();
        }

        private bool ShouldHold() =>
            MatchSceneUp && _ledger.Phase == RoundPhase.Countdown && _ledger.PresentSideCount >= 2;

        // Characters go when a contested countdown starts and come back when it no longer holds.
        private void ServerUpdateHold()
        {
            bool hold = ShouldHold();
            if (hold == _holding)
                return;
            _holding = hold;
            if (!PlayerSpawnService.TryGetInstance(out PlayerSpawnService spawner))
                return;
            if (hold)
                spawner.ServerDespawnAll();
            else
                spawner.ServerSpawnMissing();
        }

        ///// Server: state /////

        private void ServerStop()
        {
            Log("The match is over (back in the lobby).");
            _ledger.Stop();
            _members.Clear();
            _sceneVersion = 0;
            _sceneHandle = 0;
            _holding = false;
            ServerBroadcastState();
        }

        private RoundStateBroadcast BuildState()
        {
            if (_ledger.Phase == RoundPhase.None)
                return EmptyState();

            var scores = new RoundScore[_ledger.Scores.Count];
            for (int i = 0; i < scores.Length; i++)
                scores[i] = _ledger.Scores[i];
            var tied = new int[_ledger.LastTied.Count];
            for (int i = 0; i < tied.Length; i++)
                tied[i] = _ledger.LastTied[i];

            return new RoundStateBroadcast
            {
                phase = _ledger.Phase,
                round = _ledger.Round,
                roundsPlayed = _ledger.RoundsPlayed,
                phaseStartTick = _ledger.PhaseStartTick,
                phaseEndTick = _ledger.PhaseEndTick,
                contested = _ledger.Contested,
                lastOutcome = _ledger.LastOutcome,
                lastWinner = _ledger.LastWinner,
                lastTied = tied,
                matchWinner = _ledger.MatchWinner,
                teams = _ledger.Teams,
                scores = scores,
                settings = _ledger.Settings,
            };
        }

        private static RoundStateBroadcast EmptyState()
        {
            return new RoundStateBroadcast
            {
                phase = RoundPhase.None,
                lastWinner = RoundLedger.NoSide,
                matchWinner = RoundLedger.NoSide,
                lastTied = Array.Empty<int>(),
                scores = Array.Empty<RoundScore>(),
            };
        }

        private void ServerBroadcastState()
        {
            _state = BuildState();
            if (IsServer)
            {
                _manager.ServerManager.Broadcast(_state);
                _lobby.ServerRefreshAdvertisement();
            }
            Changed?.Invoke();
        }

        private void OnAuthenticationResult(NetworkConnection connection, bool authenticated)
        {
            // The joiner hears the round now rather than at the next change.
            if (authenticated && connection != null && IsServer)
                _manager.ServerManager.Broadcast(connection, _state);
        }

        private void OnServerConnectionState(ServerConnectionStateArgs args)
        {
            if (args.ConnectionState == LocalConnectionState.Stopped)
                Clear();
        }

        private void Clear()
        {
            bool had = _state.phase != RoundPhase.None || _ledger.Phase != RoundPhase.None;
            _ledger.Stop();
            _members.Clear();
            _sceneVersion = 0;
            _sceneHandle = 0;
            _holding = false;
            _state = EmptyState();
            if (had)
                Changed?.Invoke();
        }

        private void Log(string message)
        {
            if (logChanges)
                Debug.Log($"[Round] {message}");
        }

        ///// Client /////

        private void OnState(RoundStateBroadcast state, Channel channel)
        {
            // A host already holds the real thing.
            if (IsServer)
                return;
            _state = state;
            if (_state.scores == null)
                _state.scores = Array.Empty<RoundScore>();
            if (_state.lastTied == null)
                _state.lastTied = Array.Empty<int>();
            Changed?.Invoke();
        }

        private void OnClientConnectionState(ClientConnectionStateArgs args)
        {
            if (args.ConnectionState == LocalConnectionState.Stopped && !IsServer)
                Clear();
        }

        ///// Every peer: names and the stand-in readout /////

        /// <summary>A side as players read it: a team's name, or a player's lobby name.</summary>
        public string SideName(int side)
        {
            if (side == RoundLedger.NoSide)
                return "nobody";
            if (_state.teams)
                return LobbyRules.TeamLabel(side);
            return _lobby != null && _lobby.TryGetPlayer(side, out LobbyPlayer player) ? player.name : $"Player {side}";
        }

        /// <summary>
        /// One line describing the round, for the stand-in readout and logs: "Round 2 · first to 2 ·
        /// fight in 3 · Ana 1, Ben 0". Empty outside a match.
        /// </summary>
        public string Describe(uint clientTick, int tickRate)
        {
            RoundStateBroadcast s = _state;
            if (s.phase == RoundPhase.None)
                return string.Empty;

            string rule = s.settings.winRule == RoundWinRule.BestOf ? $"best of {s.settings.rounds}" : $"first to {s.settings.rounds}";
            string phase;
            switch (s.phase)
            {
                case RoundPhase.Countdown:
                    phase = $"fight in {SecondsLeft(s.phaseEndTick, clientTick, tickRate)}";
                    break;
                case RoundPhase.Fighting:
                    phase = s.contested ? "fight!" : "waiting for an opponent";
                    break;
                case RoundPhase.RoundOver:
                    phase = s.lastOutcome == RoundOutcome.Won ? $"{SideName(s.lastWinner)} wins the round" : "draw";
                    break;
                case RoundPhase.Intermission:
                    phase = "next map…";
                    break;
                case RoundPhase.MatchOver:
                    phase = s.matchWinner != RoundLedger.NoSide ? $"{SideName(s.matchWinner)} wins the match!" : "match over";
                    break;
                default:
                    phase = string.Empty;
                    break;
            }

            var scores = new System.Text.StringBuilder();
            foreach (RoundScore score in s.scores)
            {
                if (!score.present && score.wins == 0)
                    continue;
                if (scores.Length > 0)
                    scores.Append(", ");
                scores.Append(SideName(score.side)).Append(' ').Append(score.wins);
            }
            return $"Round {s.round} · {rule} · {phase}" + (scores.Length > 0 ? $" · {scores}" : string.Empty);
        }

        private static int SecondsLeft(uint endTick, uint now, int tickRate)
        {
            if (endTick <= now || tickRate <= 0)
                return 0;
            return (int)Math.Ceiling((endTick - now) / (double)tickRate);
        }

        private void OnGUI()
        {
            if (!showReadout || ReadoutDrawnByHud || _manager == null || _state.phase == RoundPhase.None)
                return;
            string text = Describe(_manager.TimeManager.Tick, _manager.TimeManager.TickRate);
            if (text.Length == 0)
                return;
            if (_readoutStyle == null)
            {
                _readoutStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.UpperCenter,
                    fontSize = 20,
                    richText = false,
                };
                _readoutStyle.normal.textColor = Color.white;
            }
            GUI.Label(new Rect(0f, 8f, Screen.width, 32f), text, _readoutStyle);
        }
    }
}
