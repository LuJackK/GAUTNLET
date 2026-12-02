using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;

namespace GAUNTLET.Networking
{
    /// <summary>What a server says about itself when asked over the local network.</summary>
    [Serializable]
    public sealed class LanServerInfo
    {
        /// <summary>Unique per server start, so one server seen on two addresses is listed once.</summary>
        public string id;
        public string name;
        public string map;
        public int players;
        public int maxPlayers;
        public int teamCount;
        public int phase;
        /// <summary>The game port to connect to, not the discovery port.</summary>
        public int port;
        /// <summary>The discovery protocol (<see cref="LanDiscovery.Protocol"/>), not the game's.</summary>
        public int protocol;
        /// <summary>Joining needs a password. The password itself is never sent.</summary>
        public bool hasPassword;
        /// <summary>The server's build id and network protocol, so the list can say who can join.</summary>
        public string build;
        public int netProtocol;
        /// <summary>Stocks per player per round.</summary>
        public int stocks;
        /// <summary>The N of the win rule: first to N rounds, or best of N when <see cref="bestOf"/>.</summary>
        public int rounds;
        public bool bestOf;
        /// <summary>The round being played, from 1; 0 outside a match.</summary>
        public int round;

        /// <summary>Where the answer came from. Filled in by the browser, never sent.</summary>
        [NonSerialized] public string address;
        [NonSerialized] public float lastSeen;

        public LobbyPhase Phase => (LobbyPhase)phase;
        public bool IsFull => maxPlayers > 0 && players >= maxPlayers;

        /// <summary>
        /// Why a client of this build and protocol would be refused for its version, or null when
        /// the version is fine (password and player limit are not judged here). The login check's
        /// own rule, so an editor client may join any build of its protocol.
        /// </summary>
        public string VersionProblem(string clientBuild, int clientProtocol)
        {
            if (string.IsNullOrEmpty(build))
                return null;
            var policy = new JoinPolicy { serverBuild = build, serverProtocol = netProtocol };
            switch (JoinCheck.Evaluate(policy, clientBuild, clientProtocol, null, 0))
            {
                case JoinRejection.None:
                    return null;
                case JoinRejection.Protocol:
                    return $"other version (protocol {netProtocol})";
                default:
                    return $"other build ({build})";
            }
        }
    }

    /// <summary>
    /// Finding games on the local network. A browser broadcasts a short question on a fixed UDP
    /// port; every server that hears it answers the sender directly with a line of JSON. Nothing
    /// is sent unless someone is looking, and nothing leaves the local network: broadcasts are
    /// not routed.
    ///
    /// Servers share the discovery port (address reuse), so a host and a dedicated server on one
    /// machine are both found. The game itself is unaffected if discovery cannot start; joining by
    /// address still works.
    /// </summary>
    public static class LanDiscovery
    {
        public const int Port = 47777;
        /// <summary>Raised when the question or the answer changes shape; other versions are ignored.</summary>
        public const int Protocol = 3;

        private static readonly byte[] RequestMagic = Encoding.ASCII.GetBytes("GNTL?");
        private static readonly byte[] ReplyMagic = Encoding.ASCII.GetBytes("GNTL!");

        internal static byte[] BuildRequest()
        {
            byte[] request = new byte[RequestMagic.Length + 1];
            Buffer.BlockCopy(RequestMagic, 0, request, 0, RequestMagic.Length);
            request[RequestMagic.Length] = Protocol;
            return request;
        }

        internal static bool IsRequest(byte[] data)
        {
            return data != null && data.Length == RequestMagic.Length + 1 && StartsWith(data, RequestMagic) &&
                   data[RequestMagic.Length] == Protocol;
        }

        internal static byte[] BuildReply(LanServerInfo info)
        {
            byte[] json = Encoding.UTF8.GetBytes(JsonUtility.ToJson(info));
            byte[] reply = new byte[ReplyMagic.Length + json.Length];
            Buffer.BlockCopy(ReplyMagic, 0, reply, 0, ReplyMagic.Length);
            Buffer.BlockCopy(json, 0, reply, ReplyMagic.Length, json.Length);
            return reply;
        }

        /// <summary>The JSON of a reply, or null when the datagram is something else.</summary>
        internal static string ReadReply(byte[] data)
        {
            if (data == null || data.Length <= ReplyMagic.Length || !StartsWith(data, ReplyMagic))
                return null;
            return Encoding.UTF8.GetString(data, ReplyMagic.Length, data.Length - ReplyMagic.Length);
        }

        private static bool StartsWith(byte[] data, byte[] prefix)
        {
            if (data.Length < prefix.Length)
                return false;
            for (int i = 0; i < prefix.Length; i++)
                if (data[i] != prefix[i])
                    return false;
            return true;
        }
    }

    /// <summary>The server's side: answers discovery questions with the latest info it was given.</summary>
    public sealed class LanAdvertiser : IDisposable
    {
        private readonly UdpClient _socket;
        private readonly Thread _thread;
        private volatile byte[] _reply;
        private volatile bool _disposed;

        private LanAdvertiser(UdpClient socket)
        {
            _socket = socket;
            _thread = new Thread(Listen) { IsBackground = true, Name = "LanAdvertiser" };
            _thread.Start();
        }

        /// <summary>Null, with a warning, when the discovery port cannot be opened.</summary>
        public static LanAdvertiser TryStart(int discoveryPort = LanDiscovery.Port)
        {
            UdpClient socket = null;
            try
            {
                socket = new UdpClient(AddressFamily.InterNetwork);
                socket.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                socket.Client.Bind(new IPEndPoint(IPAddress.Any, discoveryPort));
                return new LanAdvertiser(socket);
            }
            catch (Exception e)
            {
                socket?.Close();
                Debug.LogWarning($"LanAdvertiser: could not listen on UDP {discoveryPort} ({e.Message}). " +
                                 "This game will not show up in LAN searches; joining by address still works.");
                return null;
            }
        }

        public void SetInfo(LanServerInfo info)
        {
            _reply = info != null ? LanDiscovery.BuildReply(info) : null;
        }

        private void Listen()
        {
            while (!_disposed)
            {
                try
                {
                    IPEndPoint from = new IPEndPoint(IPAddress.Any, 0);
                    byte[] data = _socket.Receive(ref from);
                    byte[] reply = _reply;
                    if (reply != null && LanDiscovery.IsRequest(data))
                        _socket.Send(reply, reply.Length, from);
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
                catch (SocketException)
                {
                    // Closing the socket ends the blocking receive this way. Anything else (Windows
                    // reports an unreachable earlier asker here) is not about this question.
                    if (_disposed)
                        return;
                }
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            _socket.Close();
        }
    }

    /// <summary>
    /// The searching side. Call <see cref="Query"/> every second or so while a list is on screen
    /// and <see cref="Poll"/> each frame; servers that stop answering drop off the list.
    /// </summary>
    public sealed class LanBrowser : IDisposable
    {
        private readonly UdpClient _socket;
        private readonly Thread _thread;
        private readonly int _discoveryPort;
        private readonly List<IPEndPoint> _targets = new List<IPEndPoint>();
        private readonly ConcurrentQueue<KeyValuePair<string, string>> _answers = new ConcurrentQueue<KeyValuePair<string, string>>();
        private readonly List<LanServerInfo> _servers = new List<LanServerInfo>();
        private readonly byte[] _request = LanDiscovery.BuildRequest();
        private volatile bool _disposed;

        public IReadOnlyList<LanServerInfo> Servers => _servers;

        public LanBrowser(int discoveryPort = LanDiscovery.Port)
        {
            _discoveryPort = discoveryPort;
            _socket = new UdpClient(new IPEndPoint(IPAddress.Any, 0)) { EnableBroadcast = true };
            CollectTargets();
            _thread = new Thread(Listen) { IsBackground = true, Name = "LanBrowser" };
            _thread.Start();
        }

        /// <summary>Asks every server on the local network (and on this machine) to answer.</summary>
        public void Query()
        {
            if (_disposed)
                return;
            for (int i = 0; i < _targets.Count; i++)
            {
                try
                {
                    _socket.Send(_request, _request.Length, _targets[i]);
                }
                catch (SocketException)
                {
                    // An adapter that is down or has no route; the others still get asked.
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
            }
        }

        /// <summary>
        /// Takes in the answers received since the last call and forgets servers not heard from
        /// for <paramref name="expireAfter"/> seconds. True when the list changed.
        /// </summary>
        public bool Poll(float now, float expireAfter = 4f)
        {
            bool changed = false;
            while (_answers.TryDequeue(out KeyValuePair<string, string> answer))
            {
                LanServerInfo info;
                try
                {
                    info = JsonUtility.FromJson<LanServerInfo>(answer.Value);
                }
                catch (ArgumentException)
                {
                    continue;
                }
                if (info == null || info.protocol != LanDiscovery.Protocol || string.IsNullOrEmpty(info.id))
                    continue;

                int index = _servers.FindIndex(s => s.id == info.id);
                // One server can answer on several addresses; the first one heard stays.
                info.address = index >= 0 ? _servers[index].address : answer.Key;
                info.lastSeen = now;
                if (index < 0)
                {
                    _servers.Add(info);
                    changed = true;
                }
                else
                {
                    changed |= Differs(_servers[index], info);
                    _servers[index] = info;
                }
            }

            changed |= _servers.RemoveAll(s => now - s.lastSeen > expireAfter) > 0;
            return changed;
        }

        private static bool Differs(LanServerInfo a, LanServerInfo b)
        {
            return a.name != b.name || a.map != b.map || a.players != b.players || a.maxPlayers != b.maxPlayers ||
                   a.teamCount != b.teamCount || a.phase != b.phase || a.port != b.port ||
                   a.hasPassword != b.hasPassword || a.build != b.build || a.netProtocol != b.netProtocol ||
                   a.stocks != b.stocks || a.rounds != b.rounds || a.bestOf != b.bestOf || a.round != b.round;
        }

        private void CollectTargets()
        {
            // Loopback first: a server on this machine is found even with no network at all.
            _targets.Add(new IPEndPoint(IPAddress.Loopback, _discoveryPort));
            _targets.Add(new IPEndPoint(IPAddress.Broadcast, _discoveryPort));

            // The limited broadcast only leaves by the default adapter. Each adapter's own
            // broadcast address reaches the networks behind the others (a second NIC, a VPN).
            try
            {
                foreach (NetworkInterface adapter in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (adapter.OperationalStatus != OperationalStatus.Up ||
                        adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                        continue;

                    foreach (UnicastIPAddressInformation unicast in adapter.GetIPProperties().UnicastAddresses)
                    {
                        if (unicast.Address.AddressFamily != AddressFamily.InterNetwork || unicast.IPv4Mask == null)
                            continue;
                        byte[] address = unicast.Address.GetAddressBytes();
                        byte[] mask = unicast.IPv4Mask.GetAddressBytes();
                        if (address.Length != 4 || mask.Length != 4)
                            continue;
                        for (int i = 0; i < 4; i++)
                            address[i] |= (byte)~mask[i];
                        var target = new IPEndPoint(new IPAddress(address), _discoveryPort);
                        if (!_targets.Contains(target))
                            _targets.Add(target);
                    }
                }
            }
            catch (Exception e)
            {
                // Not every platform can list adapters or masks; the two targets above remain.
                Debug.Log($"LanBrowser: adapter list unavailable ({e.Message}); using the default broadcast only.");
            }
        }

        private void Listen()
        {
            while (!_disposed)
            {
                try
                {
                    IPEndPoint from = new IPEndPoint(IPAddress.Any, 0);
                    byte[] data = _socket.Receive(ref from);
                    string json = LanDiscovery.ReadReply(data);
                    if (json != null)
                        _answers.Enqueue(new KeyValuePair<string, string>(from.Address.ToString(), json));
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
                catch (SocketException)
                {
                    if (_disposed)
                        return;
                }
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            _socket.Close();
        }
    }
}
