using FishNet.Broadcast;

namespace GAUNTLET.Networking
{
    /// <summary>Client to server, before authentication: who this client is.</summary>
    public struct JoinRequestBroadcast : IBroadcast
    {
        public string buildId;
        public int protocol;
        public string password;
        /// <summary>Only a player host's own client knows it; that client always passes.</summary>
        public string hostToken;
    }

    /// <summary>Server to client, before authentication: the result of the login check.</summary>
    public struct JoinResponseBroadcast : IBroadcast
    {
        public bool accepted;
        public JoinRejection rejection;
        public string serverBuild;
        public int serverProtocol;
        /// <summary>For a refusal, what the player is told.</summary>
        public string message;
    }

    /// <summary>Server to one client, just before it is disconnected on purpose (a kick).</summary>
    public struct SessionNoticeBroadcast : IBroadcast
    {
        public string message;
    }

    /// <summary>
    /// What this client last tried to join and how it ended, for the menu to show. A refusal
    /// from the login check, a kick, an address that could not be found or a server that never
    /// answered all end up here, so a failed join is never silent.
    /// </summary>
    public static class JoinStatus
    {
        /// <summary>"address:port" of the current or last attempt.</summary>
        public static string Target { get; private set; }
        /// <summary>The login check passed for the current attempt.</summary>
        public static bool Authenticated { get; private set; }
        /// <summary>Set by the server: a refusal or a kick.</summary>
        public static string ServerMessage { get; private set; }
        /// <summary>Set on this side: the address could not be resolved, and similar.</summary>
        public static string LocalFailure { get; private set; }
        /// <summary>Shown while a join is under way and has not reached the transport yet.</summary>
        public static string Progress { get; private set; }
        private static bool _leftOnPurpose;
        private static bool _ended;

        public static void BeginAttempt(string target)
        {
            Target = target;
            Authenticated = false;
            ServerMessage = null;
            LocalFailure = null;
            Progress = null;
            _leftOnPurpose = false;
            _ended = false;
        }

        public static void SetProgress(string text) => Progress = text;
        public static void MarkAuthenticated() => Authenticated = true;
        public static void SetServerMessage(string message) => ServerMessage = message;

        public static void Fail(string message)
        {
            LocalFailure = message;
            Progress = null;
            _ended = true;
        }

        /// <summary>The player chose to leave; nothing needs explaining.</summary>
        public static void MarkLeaving() => _leftOnPurpose = true;

        public static void MarkEnded()
        {
            Progress = null;
            _ended = true;
        }

        public static void Clear()
        {
            BeginAttempt(null);
        }

        /// <summary>What to tell the player about how the last session or attempt ended. Null for nothing.</summary>
        public static string Describe()
        {
            if (!string.IsNullOrEmpty(ServerMessage))
                return ServerMessage;
            if (!string.IsNullOrEmpty(LocalFailure))
                return LocalFailure;
            if (!_ended)
                return Progress;
            if (_leftOnPurpose || string.IsNullOrEmpty(Target))
                return null;
            return Authenticated
                ? $"Lost the connection to {Target}."
                : $"Could not connect to {Target}: no answer. Check the address and port, and that the server is running.";
        }
    }
}
