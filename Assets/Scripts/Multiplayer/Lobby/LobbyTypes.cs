using System;
using FishNet.Broadcast;

namespace GAUNTLET.Networking
{
    /// <summary>Where a session is. Clients only ever see what the server last sent.</summary>
    public enum LobbyPhase : byte
    {
        /// <summary>No session.</summary>
        None = 0,
        /// <summary>Players are gathered in the menu; nobody has a character yet.</summary>
        Lobby = 1,
        /// <summary>The map is loading on the server.</summary>
        Loading = 2,
        /// <summary>The map is up. Whoever is connected, or connects later, gets a character.</summary>
        InMatch = 3,
    }

    public static class LobbyRules
    {
        public const int DefaultMaxPlayers = 8;
        /// <summary>
        /// The most players a session accepts. Nothing in the code is sized to it; it is the
        /// largest count we are willing to claim. Each player's state goes to every other player
        /// every tick, so traffic grows with the square of the count.
        /// </summary>
        public const int MaxPlayersLimit = 32;
        public const int MaxTeams = 4;
        public const int NoTeam = -1;
        public const int MaxNameLength = 24;

        /// <summary>The player counts the host's lobby screen steps through.</summary>
        public static readonly int[] MaxPlayerChoices = { 2, 4, 6, 8, 12, 16, 24, 32 };

        public static readonly string[] TeamNames = { "Team 1", "Team 2", "Team 3", "Team 4" };

        public static bool TeamsEnabled(int teamCount) => teamCount >= 2;

        /// <summary>
        /// Which colour of the palette a player wears: their team's when teams are on, otherwise
        /// their own slot's, so players in a free-for-all all look different.
        /// </summary>
        public static int ColorIndex(LobbyPlayer player, int teamCount)
        {
            return TeamsEnabled(teamCount) && player.team >= 0 ? player.team : player.slot;
        }

        public static string TeamLabel(int team)
        {
            return team >= 0 && team < TeamNames.Length ? TeamNames[team] : "No team";
        }

        public static string CleanName(string name, string fallback)
        {
            name = name != null ? name.Trim() : string.Empty;
            if (name.Length == 0)
                return fallback;
            return name.Length > MaxNameLength ? name.Substring(0, MaxNameLength) : name;
        }
    }

    /// <summary>The rules of a session. Set by whoever hosts it, sent to everyone in it.</summary>
    [Serializable]
    public struct LobbySettings
    {
        public string name;
        /// <summary>Scene name of the map the match is played on.</summary>
        public string map;
        /// <summary>Connections accepted, a player host's own included.</summary>
        public int maxPlayers;
        /// <summary>0 or 1 is a free-for-all; 2 to <see cref="LobbyRules.MaxTeams"/> is teams.</summary>
        public int teamCount;
        /// <summary>Whether a hit on a team-mate does anything. Has no meaning without teams.</summary>
        public bool friendlyFire;
        /// <summary>Index into the palettes on PlayerMaterialManager.</summary>
        public int palette;

        public static LobbySettings Default(string map, string name = null)
        {
            return new LobbySettings
            {
                name = name,
                map = map,
                maxPlayers = LobbyRules.DefaultMaxPlayers,
            }.Sanitized();
        }

        /// <summary>The same settings with every value brought into range.</summary>
        public LobbySettings Sanitized()
        {
            LobbySettings s = this;
            s.name = LobbyRules.CleanName(s.name, "GAUNTLET game");
            s.map = s.map ?? string.Empty;
            if (s.maxPlayers <= 0)
                s.maxPlayers = LobbyRules.DefaultMaxPlayers;
            s.maxPlayers = Math.Min(s.maxPlayers, LobbyRules.MaxPlayersLimit);
            s.teamCount = s.teamCount < 2 ? 0 : Math.Min(s.teamCount, LobbyRules.MaxTeams);
            s.palette = Math.Max(0, s.palette);
            return s;
        }
    }

    [Serializable]
    public struct LobbyPlayer
    {
        public int clientId;
        public string name;
        /// <summary><see cref="LobbyRules.NoTeam"/> in a free-for-all.</summary>
        public int team;
        /// <summary>The lowest number no other player holds. Freed when the player leaves.</summary>
        public int slot;
        /// <summary>The player whose process is also the server.</summary>
        public bool isHost;
    }

    /// <summary>Server to everyone: the whole lobby, sent whenever any of it changes.</summary>
    public struct LobbyStateBroadcast : IBroadcast
    {
        public LobbySettings settings;
        public LobbyPhase phase;
        public LobbyPlayer[] players;
    }

    public enum LobbyRequestKind : byte
    {
        /// <summary>text is the player's name.</summary>
        SetName = 0,
        /// <summary>value is the team asked for.</summary>
        SetTeam = 1,
    }

    /// <summary>A client asking the server to change something about itself.</summary>
    public struct LobbyRequestBroadcast : IBroadcast
    {
        public LobbyRequestKind kind;
        public int value;
        public string text;
    }
}
