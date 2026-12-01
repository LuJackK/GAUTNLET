using System;
using System.Collections.Generic;
using FishNet.Connection;
using FishNet.Managing;
using FishNet.Transporting;
using Fragsurf.Movement;
using UnityEngine;

namespace GAUNTLET.Networking
{
    /// <summary>
    /// Stocks and elimination for the round being played, server-authoritative.
    ///
    /// One exists per process, created on first use (<see cref="GameSession.EnsureNetworkManager"/>
    /// creates it). The server owns a <see cref="StockLedger"/> and sends all of it to everyone
    /// whenever it changes (<see cref="MatchStateBroadcast"/>), the same way the lobby state
    /// travels: no networked object. None of it is in <c>MoveData</c>; the simulation never
    /// reads stocks.
    ///
    /// When stocks count: during a match (<see cref="LobbyPhase.InMatch"/>) only. In the hub, and
    /// while a scene loads, there are none and a ring-out just respawns. Each new play scene in a
    /// match starts a new round with everyone connected at full stocks; <see cref="ServerResetStocks"/>
    /// starts one in place (round code calls it). Ring-outs count in both combat modes; a Health
    /// mode death (zero health) does not cost a stock.
    ///
    /// The server side is driven from three places: <see cref="NetworkedCharacter"/> reports each
    /// ring-out (<see cref="ServerHandleRingOut"/>), <see cref="PlayerSpawnService"/> asks before
    /// spawning anyone (<see cref="ServerMaySpawn"/>), and the connection events here record
    /// joiners and leavers. An eliminated player's character is despawned: they have no
    /// character until the next round, and neither does a spectator (someone who joined after
    /// the first stock of the round was lost).
    /// </summary>
    public sealed class MatchState : MonoBehaviour
    {
        private static MatchState _instance;

        [Tooltip("Stocks each player starts a round with. Takes effect at the next round (reset).")]
        [SerializeField] private int startingStocks = StockLedger.DefaultStartingStocks;
        [SerializeField] private bool logChanges = true;

        private readonly StockLedger _ledger = new StockLedger();
        private Lobby _lobby;
        private NetworkManager _manager;
        // The play scene the server's round belongs to; a different one starts a new round.
        private int _roundSceneHandle;
        private bool _refreshing;

        /// <summary>The match state, created if this process does not have one yet.</summary>
        public static MatchState Instance
        {
            get
            {
                if (_instance == null)
                {
                    _instance = FindFirstObjectByType<MatchState>();
                    if (_instance == null)
                    {
                        GameObject go = new GameObject("MatchState");
                        DontDestroyOnLoad(go);
                        _instance = go.AddComponent<MatchState>();
                    }
                }
                return _instance;
            }
        }

        /// <summary>The match state if there is one. For code that runs while things are being torn down.</summary>
        public static bool TryGetInstance(out MatchState match)
        {
            match = _instance;
            return match != null;
        }

        /// <summary>A round with stocks is running. Known on every peer.</summary>
        public bool Active { get; private set; }
        /// <summary>Every player of the round, eliminated and spectating ones included. Known on every peer.</summary>
        public IReadOnlyList<MatchPlayer> Players => _ledger.Players;
        /// <summary>Nobody has lost a stock this round yet; a joiner now still plays. Known on every peer.</summary>
        public bool JoinOpen => _ledger.JoinOpen;
        /// <summary>Stocks of the round being played (every peer); <see cref="StartingStocks"/> is the next round's.</summary>
        public int RoundStartingStocks => _ledger.StartingStocks;
        /// <summary>For tests.</summary>
        internal StockLedger Ledger => _ledger;

        /// <summary>Server: stocks each player gets at the next reset (1 to 99).</summary>
        public int StartingStocks
        {
            get => StockLedger.ClampStocks(startingStocks);
            set => startingStocks = StockLedger.ClampStocks(value);
        }

        /// <summary>Anything in the state changed. Raised on every peer.</summary>
        public event Action Changed;
        /// <summary>Server: a ring-out cost a stock (the player as they are now, and whether it was the last).</summary>
        public event Action<MatchPlayer, RingOutResult> StockLostServer;
        /// <summary>
        /// Server: a player is out of the round, by losing their last stock or by leaving. Raised
        /// after the ledger is updated (so the alive queries already leave them out) and after
        /// their character is despawned.
        /// </summary>
        public event Action<MatchPlayer> PlayerEliminatedServer;
        /// <summary>Server: a new round started, everyone connected at full stocks.</summary>
        public event Action StocksResetServer;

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

            manager.ServerManager.OnServerConnectionState += OnServerConnectionState;
            manager.ServerManager.OnAuthenticationResult += OnAuthenticationResult;
            manager.ServerManager.OnRemoteConnectionState += OnRemoteConnectionState;
            manager.ClientManager.OnClientConnectionState += OnClientConnectionState;
            manager.ClientManager.RegisterBroadcast<MatchStateBroadcast>(OnState);
        }

        private void Unbind()
        {
            if (_manager != null)
            {
                _manager.ServerManager.OnServerConnectionState -= OnServerConnectionState;
                _manager.ServerManager.OnAuthenticationResult -= OnAuthenticationResult;
                _manager.ServerManager.OnRemoteConnectionState -= OnRemoteConnectionState;
                _manager.ClientManager.OnClientConnectionState -= OnClientConnectionState;
                _manager.ClientManager.UnregisterBroadcast<MatchStateBroadcast>(OnState);
            }
            _manager = null;
            Clear();
        }

        private bool IsServer => _manager != null && _manager.IsServerStarted;

        ///// Server: rounds /////

        /// <summary>
        /// Server: starts a new round in the scene being played. Everyone connected gets
        /// <see cref="StartingStocks"/>, joining opens again, and anyone without a character
        /// (eliminated, spectating) is spawned. Does nothing outside a match. Round code calls
        /// this at round start; a new map in a match does it by itself.
        /// </summary>
        public bool ServerResetStocks() => ServerResetRound(excludeClientId: -1);

        // excludeClientId: a connection that is leaving but may still be on the lobby's roster.
        private bool ServerResetRound(int excludeClientId)
        {
            if (!IsServer || !_lobby.CharactersMaySpawn || _lobby.Phase != LobbyPhase.InMatch)
                return false;

            _ledger.Reset(StartingStocks);
            Active = true;
            _roundSceneHandle = _lobby.PlayScene.handle;
            foreach (LobbyPlayer player in _lobby.Players)
                if (player.clientId != excludeClientId)
                    _ledger.Join(player.clientId, player.team);

            if (logChanges)
                Debug.Log($"[Match] New round in {_lobby.PlayScene.name}: {_ledger.Players.Count} player(s), {_ledger.StartingStocks} stock(s) each.");
            ServerBroadcastState();
            StocksResetServer?.Invoke();
            if (PlayerSpawnService.TryGetInstance(out PlayerSpawnService spawner))
                spawner.ServerSpawnMissing();
            return true;
        }

        // Brings the round in line with the lobby: none outside a match, a new one for a new
        // play scene. True when a round is running. Cheap; called before every server decision.
        private bool ServerRefresh()
        {
            if (!IsServer)
                return false;

            bool inMatch = _lobby.Phase == LobbyPhase.InMatch && _lobby.CharactersMaySpawn;
            if (!inMatch)
            {
                if (Active)
                {
                    Clear();
                    ServerBroadcastState();
                }
                return false;
            }

            if (!Active || _lobby.PlayScene.handle != _roundSceneHandle)
            {
                // ServerResetStocks spawns, and spawning asks back here.
                if (_refreshing)
                    return Active;
                _refreshing = true;
                try { ServerResetStocks(); }
                finally { _refreshing = false; }
            }
            return Active;
        }

        ///// Server: players /////

        /// <summary>
        /// Server, from <see cref="NetworkedCharacter"/>: this character has left the blast zone.
        /// True when it should respawn as usual (no round running, or a stock was left). False
        /// when the player is out: the character has been despawned here, and the caller must
        /// not touch it further.
        /// </summary>
        public bool ServerHandleRingOut(NetworkedCharacter character)
        {
            if (character == null || !ServerRefresh())
                return true;
            NetworkConnection owner = character.Owner;
            if (owner == null || !owner.IsValid)
                return true;

            int clientId = owner.ClientId;
            RingOutResult result = _ledger.RingOut(clientId, TeamOf(clientId, character.Team));
            _ledger.TryGet(clientId, out MatchPlayer player);

            if (result == RingOutResult.LostStock)
            {
                if (logChanges)
                    Debug.Log($"[Match] Client {clientId} lost a stock; {player.stocks} left.");
                ServerBroadcastState();
                StockLostServer?.Invoke(player, result);
                return true;
            }

            // Out of stocks now, or had none: no character for the rest of the round.
            if (character.IsServerInitialized && character.NetworkObject != null && character.NetworkObject.IsSpawned)
                _manager.ServerManager.Despawn(character.NetworkObject);

            if (result == RingOutResult.Eliminated)
            {
                if (logChanges)
                    Debug.Log($"[Match] Client {clientId} is eliminated (out of stocks, #{player.eliminationOrder} out). {_ledger.AliveCount} player(s) left.");
                ServerBroadcastState();
                StockLostServer?.Invoke(player, result);
                PlayerEliminatedServer?.Invoke(player);
            }
            return false;
        }

        /// <summary>
        /// Server, from <see cref="PlayerSpawnService"/>: whether this connection may have a
        /// character now. Always outside a match; in a round, only while the player is still in
        /// it. Records a player the round has not seen yet (a joiner).
        /// </summary>
        public bool ServerMaySpawn(int clientId)
        {
            if (!ServerRefresh())
                return true;
            ServerJoin(clientId);
            return _ledger.IsAlive(clientId);
        }

        /// <summary><see cref="ServerMaySpawn"/> without creating the match state when there is none.</summary>
        public static bool MaySpawn(int clientId) => !TryGetInstance(out MatchState match) || match.ServerMaySpawn(clientId);

        private void ServerJoin(int clientId)
        {
            if (_ledger.TryGet(clientId, out _))
                return;
            MatchPlayer player = _ledger.Join(clientId, TeamOf(clientId, LobbyRules.NoTeam));
            if (logChanges)
                Debug.Log(player.spectator
                    ? $"[Match] Client {clientId} joined after the round began; spectating until the next round."
                    : $"[Match] Client {clientId} joined the round with {player.stocks} stock(s).");
            ServerBroadcastState();
        }

        private int TeamOf(int clientId, int fallback)
        {
            return _lobby.TryGetPlayer(clientId, out LobbyPlayer player) ? player.team : fallback;
        }

        private void OnAuthenticationResult(NetworkConnection connection, bool authenticated)
        {
            if (!authenticated || connection == null)
                return;
            if (ServerRefresh())
                ServerJoin(connection.ClientId);
            // Whatever there is, the joiner hears it now rather than at the next change.
            if (IsServer)
                _manager.ServerManager.Broadcast(connection, BuildState());
        }

        private void OnRemoteConnectionState(NetworkConnection connection, RemoteConnectionStateArgs args)
        {
            if (args.ConnectionState != RemoteConnectionState.Stopped || connection == null || !Active || !IsServer)
                return;

            int clientId = connection.ClientId;
            bool hadEntry = _ledger.TryGet(clientId, out _);
            bool eliminated = _ledger.Disconnect(clientId);
            if (!hadEntry)
                return;
            ServerBroadcastState();
            if (eliminated && _ledger.TryGet(clientId, out MatchPlayer player))
            {
                if (logChanges)
                    Debug.Log($"[Match] Client {clientId} left the round (eliminated, #{player.eliminationOrder} out). {_ledger.AliveCount} player(s) left.");
                PlayerEliminatedServer?.Invoke(player);
            }

            // Nobody left in the round (everyone who played has gone): start a fresh one, so the
            // next people to join a server that runs one long match play instead of spectating.
            // A round with someone still in it is round code's to end.
            if (Active && _ledger.AliveCount == 0)
            {
                if (logChanges)
                    Debug.Log("[Match] Nobody is left in the round; starting a new one.");
                ServerResetRound(excludeClientId: clientId);
            }
        }

        private void OnLobbyChanged()
        {
            if (!IsServer)
                return;
            if (!ServerRefresh())
                return;

            // Team changes reach the round's records.
            bool changed = false;
            foreach (LobbyPlayer player in _lobby.Players)
                changed |= _ledger.SetTeam(player.clientId, player.team);
            if (changed)
                ServerBroadcastState();
        }

        private void OnServerConnectionState(ServerConnectionStateArgs args)
        {
            if (args.ConnectionState == LocalConnectionState.Stopped)
                Clear();
            else if (args.ConnectionState == LocalConnectionState.Started)
                ServerRefresh();
        }

        private MatchStateBroadcast BuildState()
        {
            return new MatchStateBroadcast
            {
                active = Active,
                startingStocks = _ledger.StartingStocks,
                joinOpen = _ledger.JoinOpen,
                players = _ledger.ToArray(),
            };
        }

        private void ServerBroadcastState()
        {
            if (IsServer)
                _manager.ServerManager.Broadcast(BuildState());
            Changed?.Invoke();
        }

        private void Clear()
        {
            bool had = Active || _ledger.Players.Count > 0;
            Active = false;
            _roundSceneHandle = 0;
            _ledger.Reset(StartingStocks);
            if (had)
                Changed?.Invoke();
        }

        ///// Every peer /////

        public bool TryGetPlayer(int clientId, out MatchPlayer player) => _ledger.TryGet(clientId, out player);

        /// <summary>A round is running and this player is still in it.</summary>
        public bool IsAlive(int clientId) => Active && _ledger.IsAlive(clientId);

        /// <summary>Players still in the round (0 when no round is running).</summary>
        public int AliveCount => Active ? _ledger.AliveCount : 0;

        /// <summary>Fills the list with the client ids of everyone still in the round.</summary>
        public void GetAlivePlayers(List<int> clientIds)
        {
            if (Active)
                _ledger.GetAlivePlayers(clientIds);
            else
                clientIds.Clear();
        }

        /// <summary>Fills the list with every team that has someone still in the round (team games).</summary>
        public void GetAliveTeams(List<int> teams)
        {
            if (Active)
                _ledger.GetAliveTeams(teams);
            else
                teams.Clear();
        }

        /// <summary>This peer's player is in a round but has no character: eliminated, or joined late.</summary>
        public bool IsLocalOut
        {
            get
            {
                int clientId = _lobby != null ? _lobby.LocalClientId : -1;
                return Active && clientId >= 0 && _ledger.TryGet(clientId, out MatchPlayer me) && !me.Alive;
            }
        }

        ///// Client /////

        private void OnState(MatchStateBroadcast state, Channel channel)
        {
            // A host already holds the real thing.
            if (IsServer)
                return;
            Active = state.active;
            _ledger.Replace(state.startingStocks, state.joinOpen, state.players);
            Changed?.Invoke();
        }

        private void OnClientConnectionState(ClientConnectionStateArgs args)
        {
            if (args.ConnectionState == LocalConnectionState.Stopped && !IsServer)
                Clear();
        }
    }
}
