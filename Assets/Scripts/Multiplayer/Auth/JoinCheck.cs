using System;
using System.Collections.Generic;

namespace GAUNTLET.Networking
{
    /// <summary>Why a connection was turned away at the login check. None is a pass.</summary>
    public enum JoinRejection : byte
    {
        None = 0,
        /// <summary>The network format differs (<see cref="NetProtocol"/>).</summary>
        Protocol = 1,
        /// <summary>Different builds, neither of them the editor.</summary>
        Build = 2,
        /// <summary>An editor client on a dedicated server started without -allowmismatch.</summary>
        EditorClient = 3,
        /// <summary>The server has a password and the client did not send it.</summary>
        Password = 4,
        /// <summary>As many players as the session allows are already in.</summary>
        Full = 5,
        /// <summary>Too many connection attempts from one address in a short time.</summary>
        RateLimited = 6,
    }

    /// <summary>What the server accepts. Built by <see cref="GauntletAuthenticator"/> for each attempt.</summary>
    public struct JoinPolicy
    {
        public string serverBuild;
        public int serverProtocol;
        /// <summary>A dedicated server without -allowmismatch: editor clients are refused.</summary>
        public bool rejectEditorClients;
        /// <summary>Empty or null: no password.</summary>
        public string password;
        /// <summary>Players allowed in; 0 or less is no limit.</summary>
        public int maxPlayers;
    }

    /// <summary>
    /// The decision of the login check, with no networking in it, so it can be tested on its own.
    /// </summary>
    public static class JoinCheck
    {
        public static JoinRejection Evaluate(in JoinPolicy policy, string clientBuild, int clientProtocol,
                                             string clientPassword, int playersIn)
        {
            if (clientProtocol != policy.serverProtocol)
                return JoinRejection.Protocol;

            if (!string.Equals(clientBuild, policy.serverBuild, StringComparison.Ordinal))
            {
                bool serverIsEditor = BuildIdentity.IsEditorBuild(policy.serverBuild);
                bool clientIsEditor = BuildIdentity.IsEditorBuild(clientBuild);
                if (!serverIsEditor && !clientIsEditor)
                    return JoinRejection.Build;
                if (clientIsEditor && !serverIsEditor && policy.rejectEditorClients)
                    return JoinRejection.EditorClient;
            }

            if (!string.IsNullOrEmpty(policy.password) &&
                !string.Equals(policy.password, clientPassword ?? string.Empty, StringComparison.Ordinal))
                return JoinRejection.Password;

            if (policy.maxPlayers > 0 && playersIn >= policy.maxPlayers)
                return JoinRejection.Full;

            return JoinRejection.None;
        }

        /// <summary>What the player whose join was refused is told.</summary>
        public static string Describe(JoinRejection rejection, string serverBuild, string clientBuild,
                                      int serverProtocol, int clientProtocol, bool sentPassword)
        {
            switch (rejection)
            {
                case JoinRejection.None:
                    return null;
                case JoinRejection.Protocol:
                    return $"The server uses network protocol {serverProtocol} (build {serverBuild}); you have protocol {clientProtocol} " +
                           $"(build {clientBuild}). Update the game and try again.";
                case JoinRejection.Build:
                    return $"The server runs build {serverBuild}, you have {clientBuild}. Update the game and try again.";
                case JoinRejection.EditorClient:
                    return $"The server runs build {serverBuild} and does not let editor clients in (it needs -allowmismatch).";
                case JoinRejection.Password:
                    return sentPassword ? "Wrong password." : "This server needs a password.";
                case JoinRejection.Full:
                    return "The server is full.";
                case JoinRejection.RateLimited:
                    return "Too many connection attempts from your address. Wait a few seconds and try again.";
                default:
                    return $"The server refused the connection ({rejection}).";
            }
        }
    }

    /// <summary>
    /// Allows at most <see cref="MaxAttempts"/> connection attempts per address within
    /// <see cref="WindowSeconds"/>. Time is passed in, so it can be tested without waiting.
    /// </summary>
    public sealed class ConnectionRateLimiter
    {
        public const int DefaultMaxAttempts = 5;
        public const double DefaultWindowSeconds = 10.0;

        private readonly Dictionary<string, Queue<double>> _attempts = new Dictionary<string, Queue<double>>();
        private double _lastSweep;

        public int MaxAttempts { get; }
        public double WindowSeconds { get; }

        public ConnectionRateLimiter(int maxAttempts = DefaultMaxAttempts, double windowSeconds = DefaultWindowSeconds)
        {
            MaxAttempts = Math.Max(1, maxAttempts);
            WindowSeconds = Math.Max(0.001, windowSeconds);
        }

        /// <summary>Records an attempt. False when the address has used up its attempts for now.</summary>
        public bool TryAcquire(string address, double now)
        {
            address = address ?? string.Empty;
            Sweep(now);

            if (!_attempts.TryGetValue(address, out Queue<double> times))
            {
                times = new Queue<double>();
                _attempts.Add(address, times);
            }

            Expire(times, now);
            if (times.Count >= MaxAttempts)
                return false;
            times.Enqueue(now);
            return true;
        }

        /// <summary>Addresses being tracked. For tests: it must not grow without bound.</summary>
        public int TrackedAddresses => _attempts.Count;

        public void Clear() => _attempts.Clear();

        private void Expire(Queue<double> times, double now)
        {
            while (times.Count > 0 && now - times.Peek() >= WindowSeconds)
                times.Dequeue();
        }

        // Forgets addresses that have been quiet for a whole window, at most once per window.
        private void Sweep(double now)
        {
            if (now - _lastSweep < WindowSeconds)
                return;
            _lastSweep = now;

            List<string> quiet = null;
            foreach (KeyValuePair<string, Queue<double>> entry in _attempts)
            {
                Expire(entry.Value, now);
                if (entry.Value.Count == 0)
                    (quiet ??= new List<string>()).Add(entry.Key);
            }
            if (quiet != null)
                foreach (string address in quiet)
                    _attempts.Remove(address);
        }
    }
}
