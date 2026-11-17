using System;

namespace GAUNTLET.Networking
{
    /// <summary>
    /// What the command line asked the dedicated server to do.
    /// A null Port keeps the port configured on the transport. A null MaxPlayers is
    /// <see cref="LobbyRules.DefaultMaxPlayers"/>.
    /// </summary>
    public sealed class DedicatedServerOptions
    {
        public const string DefaultMap = "Map1";
        public const string DefaultName = "GAUNTLET server";

        public bool Enabled;
        public ushort? Port;
        public int? MaxPlayers;
        public string Map = DefaultMap;
        /// <summary>What the server is called in LAN searches.</summary>
        public string Name = DefaultName;
        /// <summary>0 is a free-for-all; 2 to <see cref="LobbyRules.MaxTeams"/> is teams.</summary>
        public int Teams;
        public bool FriendlyFire;
        public int Palette;
        /// <summary>Answer LAN searches. Off with -nodiscovery.</summary>
        public bool Advertise = true;
        /// <summary>Set when an argument could not be read; the server refuses to start.</summary>
        public string Error;

        /// <summary>The session rules these options describe.</summary>
        public LobbySettings ToLobbySettings()
        {
            return new LobbySettings
            {
                name = Name,
                map = Map,
                maxPlayers = MaxPlayers ?? LobbyRules.DefaultMaxPlayers,
                teamCount = Teams,
                friendlyFire = FriendlyFire,
                palette = Palette,
            }.Sanitized();
        }

        /// <param name="serverBuild">True in a Unity Dedicated Server build, which is a server with no flag.</param>
        public static DedicatedServerOptions Parse(string[] args, bool serverBuild)
        {
            var options = new DedicatedServerOptions { Enabled = serverBuild };
            if (args == null)
                return options;

            for (int i = 0; i < args.Length; i++)
            {
                string flag = args[i] != null ? args[i].ToLowerInvariant() : string.Empty;
                switch (flag)
                {
                    case "-server":
                        options.Enabled = true;
                        continue;
                    case "-friendlyfire":
                        options.FriendlyFire = true;
                        continue;
                    case "-nodiscovery":
                        options.Advertise = false;
                        continue;
                    case "-port":
                    case "-map":
                    case "-maxplayers":
                    case "-name":
                    case "-teams":
                    case "-palette":
                        break;
                    default:
                        continue;
                }

                string value = i + 1 < args.Length ? args[i + 1] : null;
                if (string.IsNullOrEmpty(value) || value.StartsWith("-"))
                {
                    options.Error = $"{args[i]} needs a value.";
                    continue;
                }

                i++;
                switch (flag)
                {
                    case "-map":
                        options.Map = value;
                        break;
                    case "-name":
                        options.Name = value;
                        break;
                    case "-port":
                        if (ushort.TryParse(value, out ushort port) && port > 0)
                            options.Port = port;
                        else
                            options.Error = $"-port '{value}' is not a port number (1-65535).";
                        break;
                    case "-maxplayers":
                        if (int.TryParse(value, out int maxPlayers) && maxPlayers > 0 && maxPlayers <= LobbyRules.MaxPlayersLimit)
                            options.MaxPlayers = maxPlayers;
                        else
                            options.Error = $"-maxplayers '{value}' is not a number from 1 to {LobbyRules.MaxPlayersLimit}.";
                        break;
                    case "-teams":
                        if (int.TryParse(value, out int teams) && (teams == 0 || (teams >= 2 && teams <= LobbyRules.MaxTeams)))
                            options.Teams = teams;
                        else
                            options.Error = $"-teams '{value}' is not 0 (free-for-all) or 2 to {LobbyRules.MaxTeams}.";
                        break;
                    case "-palette":
                        if (int.TryParse(value, out int palette) && palette >= 0)
                            options.Palette = palette;
                        else
                            options.Error = $"-palette '{value}' is not a palette index (0 or more).";
                        break;
                }
            }

            return options;
        }
    }
}
