using System;
using System.Collections.Generic;
using FishNet.Authenticating;
using FishNet.Connection;
using FishNet.Managing;
using FishNet.Transporting;
using UnityEngine;

namespace GAUNTLET.Networking
{
    /// <summary>
    /// The login check. FishNet's ServerManager picks it up from the NetworkManager prefab and
    /// lets no connection talk to the game until it has passed.
    ///
    /// Once connected, the client sends <see cref="JoinRequestBroadcast"/> (build id, protocol,
    /// optional password). The server decides with <see cref="JoinCheck"/>, replies with
    /// <see cref="JoinResponseBroadcast"/> and raises <see cref="OnAuthenticationResult"/>;
    /// FishNet disconnects the client on a refusal. A player host's own client carries a token
    /// only this process knows and always passes.
    ///
    /// A connection that has not passed within <see cref="HandshakeTimeoutSeconds"/> is
    /// dropped, and an address gets at most <see cref="ConnectionRateLimiter.DefaultMaxAttempts"/>
    /// attempts per <see cref="ConnectionRateLimiter.DefaultWindowSeconds"/> seconds.
    /// The rules (password, editor clients, player limit) come from the <see cref="Lobby"/> when
    /// it is bound to this manager, otherwise from <see cref="FallbackPolicy"/>.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class GauntletAuthenticator : Authenticator
    {
        public const float HandshakeTimeoutSeconds = 5f;
        // A refused client is told why before it is disconnected.
        private const float RefusalDelaySeconds = 0.3f;

        private sealed class Pending
        {
            public NetworkConnection connection;
            public string address;
            public float since;
            public bool decided;
            public float refuseAt = -1f;
        }

        public override event Action<NetworkConnection, bool> OnAuthenticationResult;

        /// <summary>Client side: sent with the next connection attempt. Empty for none.</summary>
        public string ClientPassword { get; set; } = string.Empty;
        /// <summary>For tests: pretend to be another build or protocol.</summary>
        public string BuildIdOverride { get; set; }
        public int? ProtocolOverride { get; set; }
        /// <summary>The rules when no lobby is bound to this manager (tests).</summary>
        public JoinPolicy FallbackPolicy;

        public string LocalBuildId => string.IsNullOrEmpty(BuildIdOverride) ? BuildIdentity.Id : BuildIdOverride;
        public int LocalProtocol => ProtocolOverride ?? NetProtocol.Version;

        private readonly Dictionary<int, Pending> _pending = new Dictionary<int, Pending>();
        private readonly List<int> _scratch = new List<int>();
        private ConnectionRateLimiter _rateLimiter = new ConnectionRateLimiter();
        private string _hostToken;

        public static GauntletAuthenticator Find(NetworkManager manager)
        {
            return manager != null ? manager.ServerManager.GetAuthenticator() as GauntletAuthenticator : null;
        }

        /// <summary>For tests: a different attempt budget.</summary>
        public void SetRateLimit(int maxAttempts, double windowSeconds)
        {
            _rateLimiter = new ConnectionRateLimiter(maxAttempts, windowSeconds);
        }

        public override void InitializeOnce(NetworkManager networkManager)
        {
            base.InitializeOnce(networkManager);
            networkManager.ServerManager.OnServerConnectionState += OnServerConnectionState;
            networkManager.ServerManager.OnRemoteConnectionState += OnRemoteConnectionState;
            networkManager.ServerManager.RegisterBroadcast<JoinRequestBroadcast>(OnJoinRequest, requireAuthentication: false);
            networkManager.ClientManager.OnClientConnectionState += OnClientConnectionState;
            networkManager.ClientManager.OnAuthenticated += OnClientAuthenticated;
            networkManager.ClientManager.RegisterBroadcast<JoinResponseBroadcast>(OnJoinResponse);
            networkManager.ClientManager.RegisterBroadcast<SessionNoticeBroadcast>(OnSessionNotice);
        }

        private void OnDestroy()
        {
            NetworkManager manager = NetworkManager;
            if (manager == null)
                return;
            manager.ServerManager.OnServerConnectionState -= OnServerConnectionState;
            manager.ServerManager.OnRemoteConnectionState -= OnRemoteConnectionState;
            manager.ServerManager.UnregisterBroadcast<JoinRequestBroadcast>(OnJoinRequest);
            manager.ClientManager.OnClientConnectionState -= OnClientConnectionState;
            manager.ClientManager.OnAuthenticated -= OnClientAuthenticated;
            manager.ClientManager.UnregisterBroadcast<JoinResponseBroadcast>(OnJoinResponse);
            manager.ClientManager.UnregisterBroadcast<SessionNoticeBroadcast>(OnSessionNotice);
        }

        ///// Server /////

        private void OnServerConnectionState(ServerConnectionStateArgs args)
        {
            if (args.ConnectionState == LocalConnectionState.Started)
            {
                _hostToken = Guid.NewGuid().ToString("N");
                _rateLimiter.Clear();
            }
            else if (args.ConnectionState == LocalConnectionState.Stopped)
            {
                _hostToken = null;
                _pending.Clear();
            }
        }

        private void OnRemoteConnectionState(NetworkConnection connection, RemoteConnectionStateArgs args)
        {
            if (args.ConnectionState == RemoteConnectionState.Stopped)
            {
                _pending.Remove(connection.ClientId);
                return;
            }
            if (args.ConnectionState != RemoteConnectionState.Started)
                return;

            var pending = new Pending
            {
                connection = connection,
                address = NetworkManager.TransportManager.Transport.GetConnectionAddress(connection.ClientId),
                since = Time.realtimeSinceStartup,
            };
            _pending[connection.ClientId] = pending;

            if (!_rateLimiter.TryAcquire(pending.address, Time.realtimeSinceStartupAsDouble))
            {
                Debug.LogWarning($"[Auth] Client {connection.ClientId} from {pending.address}: too many attempts from that address; refused.");
                Refuse(pending, JoinRejection.RateLimited, null, false);
            }
        }

        private void OnJoinRequest(NetworkConnection connection, JoinRequestBroadcast request, Channel channel)
        {
            if (connection == null || connection.IsAuthenticated)
                return;
            if (!_pending.TryGetValue(connection.ClientId, out Pending pending))
            {
                // The transport event is normally first; be safe if it was missed.
                pending = new Pending
                {
                    connection = connection,
                    address = NetworkManager.TransportManager.Transport.GetConnectionAddress(connection.ClientId),
                    since = Time.realtimeSinceStartup,
                };
                _pending[connection.ClientId] = pending;
            }
            if (pending.decided)
                return;

            if (!string.IsNullOrEmpty(_hostToken) && request.hostToken == _hostToken)
            {
                Accept(pending, "the host's own client");
                return;
            }

            JoinPolicy policy = CurrentPolicy();
            JoinRejection rejection = JoinCheck.Evaluate(policy, request.buildId, request.protocol, request.password, CountAuthenticated());
            if (rejection == JoinRejection.None)
            {
                Accept(pending, $"build {request.buildId}");
                return;
            }

            string message = JoinCheck.Describe(rejection, policy.serverBuild, request.buildId, policy.serverProtocol,
                                                request.protocol, !string.IsNullOrEmpty(request.password));
            Debug.LogWarning($"[Auth] Refused client {connection.ClientId} from {pending.address}: {rejection} " +
                             $"(client build {request.buildId}, protocol {request.protocol}; server build {policy.serverBuild}, protocol {policy.serverProtocol}).");
            Refuse(pending, rejection, message, true);
        }

        private void Accept(Pending pending, string why)
        {
            pending.decided = true;
            _pending.Remove(pending.connection.ClientId);
            NetworkManager.ServerManager.Broadcast(pending.connection, new JoinResponseBroadcast
            {
                accepted = true,
                serverBuild = LocalBuildId,
                serverProtocol = LocalProtocol,
            }, requireAuthenticated: false);
            Debug.Log($"[Auth] Client {pending.connection.ClientId} from {pending.address} passed the login check ({why}).");
            OnAuthenticationResult?.Invoke(pending.connection, true);
        }

        private void Refuse(Pending pending, JoinRejection rejection, string message, bool logged)
        {
            pending.decided = true;
            pending.refuseAt = Time.realtimeSinceStartup + RefusalDelaySeconds;
            if (message == null)
                message = JoinCheck.Describe(rejection, LocalBuildId, null, LocalProtocol, 0, false);
            NetworkManager.ServerManager.Broadcast(pending.connection, new JoinResponseBroadcast
            {
                accepted = false,
                rejection = rejection,
                serverBuild = LocalBuildId,
                serverProtocol = LocalProtocol,
                message = message,
            }, requireAuthenticated: false);
            if (!logged)
                Debug.LogWarning($"[Auth] Refused client {pending.connection.ClientId} from {pending.address}: {rejection}.");
        }

        private void Update()
        {
            if (_pending.Count == 0 || NetworkManager == null)
                return;

            float now = Time.realtimeSinceStartup;
            _scratch.Clear();
            foreach (KeyValuePair<int, Pending> entry in _pending)
            {
                Pending pending = entry.Value;
                if (pending.connection == null || !pending.connection.IsActive)
                {
                    _scratch.Add(entry.Key);
                }
                else if (pending.decided && pending.refuseAt >= 0f && now >= pending.refuseAt)
                {
                    _scratch.Add(entry.Key);
                    // FishNet disconnects the connection on a false result.
                    OnAuthenticationResult?.Invoke(pending.connection, false);
                }
                else if (!pending.decided && now - pending.since > HandshakeTimeoutSeconds)
                {
                    _scratch.Add(entry.Key);
                    Debug.LogWarning($"[Auth] Client {pending.connection.ClientId} from {pending.address} did not complete the login check " +
                                     $"within {HandshakeTimeoutSeconds:0} s; dropped.");
                    pending.connection.Disconnect(true);
                }
            }
            foreach (int id in _scratch)
                _pending.Remove(id);
        }

        /// <summary>The rules for the next attempt.</summary>
        public JoinPolicy CurrentPolicy()
        {
            JoinPolicy policy;
            if (Lobby.TryGetInstance(out Lobby lobby) && lobby.Manager == NetworkManager)
                policy = lobby.ServerJoinPolicy();
            else
                policy = FallbackPolicy;
            policy.serverBuild = LocalBuildId;
            policy.serverProtocol = LocalProtocol;
            return policy;
        }

        /// <summary>Connections waiting on the login check. For tests.</summary>
        public int PendingCount => _pending.Count;

        private int CountAuthenticated()
        {
            int count = 0;
            foreach (NetworkConnection connection in NetworkManager.ServerManager.Clients.Values)
                if (connection.IsAuthenticated)
                    count++;
            return count;
        }

        ///// Client /////

        private void OnClientConnectionState(ClientConnectionStateArgs args)
        {
            if (args.ConnectionState == LocalConnectionState.Started)
            {
                // Only a client in the same process as a running server knows the token.
                string token = NetworkManager.IsServerStarted ? _hostToken : null;
                NetworkManager.ClientManager.Broadcast(new JoinRequestBroadcast
                {
                    buildId = LocalBuildId,
                    protocol = LocalProtocol,
                    password = ClientPassword ?? string.Empty,
                    hostToken = token,
                });
            }
            else if (args.ConnectionState == LocalConnectionState.Stopping || args.ConnectionState == LocalConnectionState.Stopped)
            {
                JoinStatus.MarkEnded();
            }
        }

        private void OnClientAuthenticated()
        {
            JoinStatus.MarkAuthenticated();
        }

        private void OnJoinResponse(JoinResponseBroadcast response, Channel channel)
        {
            if (response.accepted)
                return;
            Debug.LogWarning($"[Auth] The server refused this client: {response.message}");
            JoinStatus.SetServerMessage(response.message);
        }

        private void OnSessionNotice(SessionNoticeBroadcast notice, Channel channel)
        {
            Debug.LogWarning($"[Session] {notice.message}");
            JoinStatus.SetServerMessage(notice.message);
        }
    }
}
