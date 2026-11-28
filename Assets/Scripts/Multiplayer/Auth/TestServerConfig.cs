using System;
using FishNet.Managing;
using UnityEngine;

namespace GAUNTLET.Networking
{
    /// <summary>
    /// Where the main menu's "Join test server" button connects. Set once, on the NetworkManager
    /// prefab (<c>Assets/Resources/NetworkManager.prefab</c>), as "host:port" or "host" (the
    /// transport's port, 7770). A host name works as well as an IP address. The launch option
    /// <c>-testserver &lt;host:port&gt;</c> overrides it for one run.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class TestServerConfig : MonoBehaviour
    {
        public const string LaunchOption = "-testserver";

        [Tooltip("host:port of the rented test server, for example play.example.com:7770. Empty: the button says no test server is set.")]
        [SerializeField] private string address = string.Empty;

        public string Address => address;

        /// <summary>The address the button uses: the launch option, else the prefab's field. Empty for none.</summary>
        public static string Resolve(NetworkManager manager)
        {
            string fromCommandLine = FromArguments(Environment.GetCommandLineArgs());
            if (!string.IsNullOrWhiteSpace(fromCommandLine))
                return fromCommandLine.Trim();

            TestServerConfig config = manager != null ? manager.GetComponent<TestServerConfig>() : null;
            return config != null && !string.IsNullOrWhiteSpace(config.address) ? config.address.Trim() : string.Empty;
        }

        /// <summary>The value after -testserver, or null.</summary>
        public static string FromArguments(string[] args)
        {
            if (args == null)
                return null;
            for (int i = 0; i + 1 < args.Length; i++)
            {
                if (string.Equals(args[i], LaunchOption, StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrEmpty(args[i + 1]) && !args[i + 1].StartsWith("-"))
                    return args[i + 1];
            }
            return null;
        }
    }
}
