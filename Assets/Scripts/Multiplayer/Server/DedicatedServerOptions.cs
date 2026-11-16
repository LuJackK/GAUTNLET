using System;

namespace GAUNTLET.Networking
{
    /// <summary>
    /// What the command line asked the dedicated server to do.
    /// A null Port or MaxPlayers keeps the value configured on the transport.
    /// </summary>
    public sealed class DedicatedServerOptions
    {
        public const string DefaultMap = "Map1";

        public bool Enabled;
        public ushort? Port;
        public int? MaxPlayers;
        public string Map = DefaultMap;
        /// <summary>Set when an argument could not be read; the server refuses to start.</summary>
        public string Error;

        /// <param name="serverBuild">True in a Unity Dedicated Server build, which is a server with no flag.</param>
        public static DedicatedServerOptions Parse(string[] args, bool serverBuild)
        {
            var options = new DedicatedServerOptions { Enabled = serverBuild };
            if (args == null)
                return options;

            for (int i = 0; i < args.Length; i++)
            {
                string flag = args[i] != null ? args[i].ToLowerInvariant() : string.Empty;
                if (flag == "-server")
                {
                    options.Enabled = true;
                    continue;
                }

                if (flag != "-port" && flag != "-map" && flag != "-maxplayers")
                    continue;

                string value = i + 1 < args.Length ? args[i + 1] : null;
                if (string.IsNullOrEmpty(value) || value.StartsWith("-"))
                {
                    options.Error = $"{args[i]} needs a value.";
                    continue;
                }

                i++;
                if (flag == "-map")
                {
                    options.Map = value;
                }
                else if (flag == "-port")
                {
                    if (ushort.TryParse(value, out ushort port) && port > 0)
                        options.Port = port;
                    else
                        options.Error = $"-port '{value}' is not a port number (1-65535).";
                }
                else
                {
                    if (int.TryParse(value, out int maxPlayers) && maxPlayers > 0)
                        options.MaxPlayers = maxPlayers;
                    else
                        options.Error = $"-maxplayers '{value}' is not a positive number.";
                }
            }

            return options;
        }
    }
}
