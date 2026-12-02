using System;
using System.Collections.Generic;
using FishNet.Broadcast;
using FishNet.Connection;
using FishNet.Managing;
using FishNet.Transporting;
using UnityEngine;

namespace GAUNTLET.Networking
{
    /// <summary>Client to server: this client's round trip time to the server, in milliseconds.</summary>
    public struct PingReportBroadcast : IBroadcast
    {
        public ushort ms;
    }

    /// <summary>Server to everyone: every player's last reported round trip time.</summary>
    public struct PingTableBroadcast : IBroadcast
    {
        public int[] clientIds;
        public ushort[] pings;
    }

    /// <summary>
    /// Everyone's ping, for the scoreboard. Each client reports its own round trip time
    /// (FishNet's <c>TimeManager.RoundTripTime</c>) every <see cref="Interval"/> seconds; the server
    /// keeps the last report per connection and sends the whole table to everyone at the same
    /// rate. Display only: nothing in the simulation reads it. One per process, created by
    /// <c>GameSession.EnsureNetworkManager</c>.
    /// </summary>
    public sealed class PlayerPings : MonoBehaviour
    {
        public const float Interval = 2f;
        public const int MaxPing = 9999;

        private static PlayerPings _instance;

        private readonly Dictionary<int, int> _pings = new Dictionary<int, int>();
        private Lobby _lobby;
        private NetworkManager _manager;
        private float _nextReport;
        private float _nextBroadcast;
        private bool _serverDirty;

        public static PlayerPings Instance
        {
            get
            {
                if (_instance == null)
                {
                    _instance = FindFirstObjectByType<PlayerPings>();
                    if (_instance == null)
                    {
                        GameObject go = new GameObject("PlayerPings");
                        DontDestroyOnLoad(go);
                        _instance = go.AddComponent<PlayerPings>();
                    }
                }
                return _instance;
            }
        }

        public static bool TryGetInstance(out PlayerPings pings)
        {
            pings = _instance;
            return pings != null;
        }

        /// <summary>The table changed. Raised on every peer.</summary>
        public event Action Changed;

        /// <summary>The player's last reported ping in milliseconds; false when none has arrived yet.</summary>
        public bool TryGetPing(int clientId, out int ms) => _pings.TryGetValue(clientId, out ms);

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
            if (_lobby.Manager != null)
                Bind(_lobby.Manager);
        }

        private void OnDestroy()
        {
            if (_instance != this)
                return;
            _instance = null;
            if (_lobby != null)
                _lobby.ManagerBound -= Bind;
            Unbind();
        }

        private void Bind(NetworkManager manager)
        {
            if (ReferenceEquals(manager, _manager) && manager != null)
                return;
            Unbind();
            _manager = manager;
            if (manager == null)
                return;
            manager.ServerManager.OnServerConnectionState += OnServerConnectionState;
            manager.ServerManager.OnRemoteConnectionState += OnRemoteConnectionState;
            manager.ServerManager.RegisterBroadcast<PingReportBroadcast>(OnReport);
            manager.ClientManager.OnClientConnectionState += OnClientConnectionState;
            manager.ClientManager.RegisterBroadcast<PingTableBroadcast>(OnTable);
        }

        private void Unbind()
        {
            if (_manager != null)
            {
                _manager.ServerManager.OnServerConnectionState -= OnServerConnectionState;
                _manager.ServerManager.OnRemoteConnectionState -= OnRemoteConnectionState;
                _manager.ServerManager.UnregisterBroadcast<PingReportBroadcast>(OnReport);
                _manager.ClientManager.OnClientConnectionState -= OnClientConnectionState;
                _manager.ClientManager.UnregisterBroadcast<PingTableBroadcast>(OnTable);
            }
            _manager = null;
            Clear();
        }

        private bool IsServer => _manager != null && _manager.IsServerStarted;

        private void Update()
        {
            if (_manager == null)
                return;
            float now = Time.unscaledTime;

            if (_manager.IsClientStarted && now >= _nextReport)
            {
                _nextReport = now + Interval;
                NetworkConnection connection = _manager.ClientManager.Connection;
                if (connection != null && connection.IsAuthenticated)
                {
                    long rtt = _manager.TimeManager.RoundTripTime;
                    _manager.ClientManager.Broadcast(new PingReportBroadcast { ms = (ushort)Mathf.Clamp((int)rtt, 0, MaxPing) });
                }
            }

            if (IsServer && _serverDirty && now >= _nextBroadcast)
            {
                _nextBroadcast = now + Interval;
                _serverDirty = false;
                var ids = new int[_pings.Count];
                var values = new ushort[_pings.Count];
                int i = 0;
                foreach (KeyValuePair<int, int> pair in _pings)
                {
                    ids[i] = pair.Key;
                    values[i] = (ushort)pair.Value;
                    i++;
                }
                _manager.ServerManager.Broadcast(new PingTableBroadcast { clientIds = ids, pings = values });
                Changed?.Invoke();
            }
        }

        ///// Server /////

        private void OnReport(NetworkConnection connection, PingReportBroadcast report, Channel channel)
        {
            _pings[connection.ClientId] = Mathf.Clamp(report.ms, 0, MaxPing);
            _serverDirty = true;
        }

        private void OnRemoteConnectionState(NetworkConnection connection, RemoteConnectionStateArgs args)
        {
            if (args.ConnectionState == RemoteConnectionState.Stopped && _pings.Remove(connection.ClientId))
                _serverDirty = true;
        }

        private void OnServerConnectionState(ServerConnectionStateArgs args)
        {
            if (args.ConnectionState == LocalConnectionState.Stopped)
                Clear();
        }

        ///// Client /////

        private void OnTable(PingTableBroadcast table, Channel channel)
        {
            // A host already holds the real thing.
            if (IsServer)
                return;
            _pings.Clear();
            if (table.clientIds != null && table.pings != null)
                for (int i = 0; i < table.clientIds.Length && i < table.pings.Length; i++)
                    _pings[table.clientIds[i]] = table.pings[i];
            Changed?.Invoke();
        }

        private void OnClientConnectionState(ClientConnectionStateArgs args)
        {
            if (args.ConnectionState == LocalConnectionState.Stopped && !IsServer)
                Clear();
        }

        private void Clear()
        {
            bool had = _pings.Count > 0;
            _pings.Clear();
            _serverDirty = false;
            if (had)
                Changed?.Invoke();
        }
    }
}
