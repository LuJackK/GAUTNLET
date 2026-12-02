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
        /// <summary>
        /// The map with <see cref="MapMode.Specific"/>. With <c>-map random</c> or <c>-mappool</c> it
        /// stays <see cref="DefaultMap"/>, the lobby's fallback choice, and the map is picked at start.
        /// </summary>
        public string Map = DefaultMap;
        /// <summary>Specific (<c>-map name</c>), Random (<c>-map random</c>) or Pool (<c>-mappool A,B</c>).</summary>
        public MapMode MapMode = MapMode.Specific;
        /// <summary>The maps of <c>-mappool</c>; empty without it.</summary>
        public string[] MapPool = Array.Empty<string>();
        /// <summary>What the server is called in LAN searches.</summary>
        public string Name = DefaultName;
        /// <summary>0 is a free-for-all; 2 to <see cref="LobbyRules.MaxTeams"/> is teams.</summary>
        public int Teams;
        public bool FriendlyFire;
        public int Palette;
        /// <summary>
        /// Answer LAN searches. Off by default, so a rented server does not answer broadcasts on
        /// its network; on with -lan. -nodiscovery is still accepted and wins over -lan.
        /// </summary>
        public bool Advertise;
        /// <summary>Join password (-password, or the GAUNTLET_PASSWORD environment variable). Empty: none.</summary>
        public string Password = string.Empty;
        /// <summary>Let editor clients past the login check (-allowmismatch).</summary>
        public bool AllowMismatch;
        /// <summary>Allow the capture tool's sockets and threads (-diagnostics). Development builds only.</summary>
        public bool Diagnostics;
        /// <summary>Stocks per player per round (-stocks); 0 is the default (3).</summary>
        public int Stocks;
        /// <summary>The N of the win rule (-rounds N: first to N; -bestof N: best of N); 0 is the default (first to 2).</summary>
        public int Rounds;
        public RoundWinRule WinRule = RoundWinRule.FirstTo;
        /// <summary>Start in the lobby hub and wait for the lobby owner to start (-lobby).</summary>
        public bool LobbyMode;
        /// <summary>Set when an argument could not be read; the server refuses to start.</summary>
        public string Error;

        /// <summary>The session rules these options describe.</summary>
        public LobbySettings ToLobbySettings()
        {
            return new LobbySettings
            {
                name = Name,
                map = Map,
                mapMode = MapMode,
                mapPool = MapPool,
                maxPlayers = MaxPlayers ?? LobbyRules.DefaultMaxPlayers,
                teamCount = Teams,
                friendlyFire = FriendlyFire,
                palette = Palette,
                stocks = Stocks,
                rounds = Rounds,
                roundWinRule = WinRule,
            }.Sanitized();
        }

        public const string PasswordEnvironmentVariable = "GAUNTLET_PASSWORD";

        /// <param name="serverBuild">True in a Unity Dedicated Server build, which is a server with no flag.</param>
        /// <param name="environmentPassword">
        /// The GAUNTLET_PASSWORD environment variable, used when there is no -password. It keeps the
        /// password off the command line, where other users of the machine could read it.
        /// </param>
        public static DedicatedServerOptions Parse(string[] args, bool serverBuild, string environmentPassword = null)
        {
            var options = new DedicatedServerOptions { Enabled = serverBuild };
            if (!string.IsNullOrEmpty(environmentPassword))
                options.Password = environmentPassword;
            if (args == null)
                return options;

            bool lan = false, noDiscovery = false, randomMap = false;
            string roundsFlag = null;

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
                        noDiscovery = true;
                        continue;
                    case "-lan":
                        lan = true;
                        continue;
                    case "-allowmismatch":
                        options.AllowMismatch = true;
                        continue;
                    case "-diagnostics":
                        options.Diagnostics = true;
                        continue;
                    case "-lobby":
                        options.LobbyMode = true;
                        continue;
                    case "-port":
                    case "-map":
                    case "-mappool":
                    case "-maxplayers":
                    case "-name":
                    case "-teams":
                    case "-palette":
                    case "-password":
                    case "-stocks":
                    case "-rounds":
                    case "-bestof":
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
                        if (LobbyRules.IsRandomMapName(value))
                            randomMap = true;
                        else
                            options.Map = value;
                        break;
                    case "-mappool":
                        string[] pool = value.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
                        for (int p = 0; p < pool.Length; p++)
                            pool[p] = pool[p].Trim();
                        pool = Array.FindAll(pool, entry => entry.Length > 0);
                        if (pool.Length == 0)
                            options.Error = $"-mappool '{value}' names no maps (comma-separated scene names).";
                        else
                            options.MapPool = pool;
                        break;
                    case "-name":
                        options.Name = value;
                        break;
                    case "-password":
                        options.Password = value;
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
                    case "-stocks":
                        if (int.TryParse(value, out int stocks) && stocks >= 1 && stocks <= StockLedger.MaxStartingStocks)
                            options.Stocks = stocks;
                        else
                            options.Error = $"-stocks '{value}' is not a number from 1 to {StockLedger.MaxStartingStocks}.";
                        break;
                    case "-rounds":
                    case "-bestof":
                        if (roundsFlag != null && roundsFlag != flag)
                            options.Error = "-rounds and -bestof cannot be used together.";
                        else if (int.TryParse(value, out int rounds) && rounds >= 1 && rounds <= RoundSettings.MaxRounds)
                        {
                            options.Rounds = rounds;
                            options.WinRule = flag == "-bestof" ? RoundWinRule.BestOf : RoundWinRule.FirstTo;
                        }
                        else
                            options.Error = $"{args[i - 1]} '{value}' is not a number from 1 to {RoundSettings.MaxRounds}.";
                        roundsFlag = flag;
                        break;
                    case "-palette":
                        if (int.TryParse(value, out int palette) && palette >= 0)
                            options.Palette = palette;
                        else
                            options.Error = $"-palette '{value}' is not a palette index (0 or more).";
                        break;
                }
            }

            options.Advertise = lan && !noDiscovery;
            if (randomMap && options.MapPool.Length > 0)
                options.Error = "-map random and -mappool cannot be used together; -mappool is already random.";
            else if (options.MapPool.Length > 0)
                options.MapMode = MapMode.Pool;
            else if (randomMap)
                options.MapMode = MapMode.Random;
            return options;
        }
    }
}
