using System;
using System.Collections.Generic;
using FishNet.Broadcast;

namespace GAUNTLET.Networking
{
    /// <summary>Where a session is. Clients only ever see what the server last sent.</summary>
    public enum LobbyPhase : byte
    {
        /// <summary>No session.</summary>
        None = 0,
        /// <summary>
        /// Players are gathering. With a lobby hub (a player host, or a dedicated server with
        /// -lobby) they are in the hub scene and have characters there; without one they wait in
        /// the menu and have none. <see cref="Lobby.CharactersMaySpawn"/> says which.
        /// </summary>
        Lobby = 1,
        /// <summary>A scene (the map, or the hub) is loading on the server.</summary>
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

        /// <summary>
        /// The lobby hub: the scene players wait and play in before a match. In the build's
        /// scene list, but not a map anyone can pick. Built by GAUNTLET &gt; Blockout &gt; Rebuild
        /// Lobby Hub (BlockoutKit.BuildLobbyHub).
        /// </summary>
        public const string HubSceneName = "LobbyHub";
        public const string MenuSceneName = "MenuScreen";
        /// <summary>Playable, but never picked at random.</summary>
        public const string TutorialSceneName = "Tutorial";
        /// <summary>
        /// What the menu's map select and the dedicated server's <c>-map</c> say for
        /// <see cref="MapMode.Random"/>, and what a random lobby shows as its map. Not a scene.
        /// </summary>
        public const string RandomMapName = "Random";
        /// <summary>The most maps a pool holds; more are dropped.</summary>
        public const int MaxMapPoolSize = 32;

        public static bool IsRandomMapName(string text)
        {
            return text != null && string.Equals(text.Trim(), RandomMapName, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>A scene a match can be played on: in the build, and neither the menu nor the hub.</summary>
        public static bool IsPlayableMap(string scene, Func<string, bool> inBuild)
        {
            return !string.IsNullOrEmpty(scene) && scene != HubSceneName && scene != MenuSceneName &&
                   (inBuild == null || inBuild(scene));
        }

        /// <summary>
        /// A map <see cref="MapMode.Random"/> may pick: playable, not the tutorial, and not a dev
        /// scene (anything under <c>Assets/Scenes/Dev/</c>). <paramref name="scenePath"/> is the
        /// build list's path; null when unknown.
        /// </summary>
        public static bool IsRandomCandidate(string scene, string scenePath, Func<string, bool> inBuild)
        {
            if (!IsPlayableMap(scene, inBuild) || scene == TutorialSceneName)
                return false;
            return scenePath == null ||
                   scenePath.Replace('\\', '/').IndexOf("/Scenes/Dev/", StringComparison.OrdinalIgnoreCase) < 0;
        }

        /// <summary>
        /// The map as players should read it: the scene for <see cref="MapMode.Specific"/>,
        /// "Random" for <see cref="MapMode.Random"/>, "Random: A, B" for a pool.
        /// </summary>
        public static string MapLabel(LobbySettings settings)
        {
            switch (settings.mapMode)
            {
                case MapMode.Random:
                    return RandomMapName;
                case MapMode.Pool:
                    return settings.mapPool != null && settings.mapPool.Length > 0
                        ? $"{RandomMapName}: {string.Join(", ", settings.mapPool)}"
                        : RandomMapName;
                default:
                    return settings.map;
            }
        }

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

        /// <summary>
        /// A name as everyone is shown it: trimmed, at most <see cref="MaxNameLength"/> long, with
        /// no control characters and no angle brackets. Names come from other players' machines
        /// and are drawn as rich text, so a tag in one could resize or hide everyone's roster.
        /// </summary>
        public static string CleanName(string name, string fallback)
        {
            if (name != null && name.Length > 0)
            {
                var kept = new System.Text.StringBuilder(name.Length);
                foreach (char c in name)
                    if (!char.IsControl(c) && c != '<' && c != '>')
                        kept.Append(c);
                name = kept.ToString();
            }
            name = name != null ? name.Trim() : string.Empty;
            if (name.Length == 0)
                return fallback;
            return name.Length > MaxNameLength ? name.Substring(0, MaxNameLength) : name;
        }
    }

    /// <summary>How a match's map is chosen (by <see cref="MapPicker"/>, on the server).</summary>
    public enum MapMode : byte
    {
        /// <summary><see cref="LobbySettings.map"/>, every time.</summary>
        Specific = 0,
        /// <summary>Any map in the build that <see cref="LobbyRules.IsRandomCandidate"/> allows.</summary>
        Random = 1,
        /// <summary>One of <see cref="LobbySettings.mapPool"/>.</summary>
        Pool = 2,
    }

    /// <summary>The rules of a session. Set by whoever hosts it, sent to everyone in it.</summary>
    [Serializable]
    public struct LobbySettings
    {
        public string name;
        /// <summary>
        /// Scene name of the map the match is played on with <see cref="MapMode.Specific"/>. Kept
        /// in the other modes as the choice to go back to; the map actually played is
        /// <see cref="Lobby.CurrentMap"/>.
        /// </summary>
        public string map;
        public MapMode mapMode;
        /// <summary>
        /// Scene names <see cref="MapMode.Pool"/> picks from. Never null once sanitized. Kept when
        /// the mode is something else, so switching back to the pool finds it again.
        /// </summary>
        public string[] mapPool;
        /// <summary>Connections accepted, a player host's own included.</summary>
        public int maxPlayers;
        /// <summary>0 or 1 is a free-for-all; 2 to <see cref="LobbyRules.MaxTeams"/> is teams.</summary>
        public int teamCount;
        /// <summary>Whether a hit on a team-mate does anything. Has no meaning without teams.</summary>
        public bool friendlyFire;
        /// <summary>Index into the palettes on PlayerMaterialManager.</summary>
        public int palette;
        /// <summary>
        /// Stocks each player starts a round with, 1 to <see cref="StockLedger.MaxStartingStocks"/>.
        /// 0 (an unset field) becomes <see cref="StockLedger.DefaultStartingStocks"/>.
        /// </summary>
        public int stocks;
        /// <summary>
        /// The N of <see cref="roundWinRule"/> (first to N, best of N), 1 to <see cref="RoundSettings.MaxRounds"/>.
        /// 0 (an unset field) becomes <see cref="RoundSettings.DefaultRounds"/>.
        /// </summary>
        public int rounds;
        public RoundWinRule roundWinRule;
        public RoundTieRule roundTieRule;
        public RoundMapPolicy roundMapPolicy;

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
            s.map = s.map != null ? s.map.Trim() : string.Empty;
            if (s.mapMode != MapMode.Specific && s.mapMode != MapMode.Random && s.mapMode != MapMode.Pool)
                s.mapMode = MapMode.Specific;
            s.mapPool = CleanPool(s.mapPool);
            // A pool with nothing in it would have nothing to pick from; any map will do.
            if (s.mapMode == MapMode.Pool && s.mapPool.Length == 0)
                s.mapMode = MapMode.Random;
            if (s.maxPlayers <= 0)
                s.maxPlayers = LobbyRules.DefaultMaxPlayers;
            s.maxPlayers = Math.Min(s.maxPlayers, LobbyRules.MaxPlayersLimit);
            s.teamCount = s.teamCount < 2 ? 0 : Math.Min(s.teamCount, LobbyRules.MaxTeams);
            s.palette = Math.Max(0, s.palette);
            // Settings built field by field elsewhere leave the round fields at 0: that means the default.
            s.stocks = s.stocks <= 0 ? StockLedger.DefaultStartingStocks : StockLedger.ClampStocks(s.stocks);
            s.rounds = s.rounds <= 0 ? RoundSettings.DefaultRounds : Math.Min(s.rounds, RoundSettings.MaxRounds);
            if (s.roundWinRule != RoundWinRule.FirstTo && s.roundWinRule != RoundWinRule.BestOf)
                s.roundWinRule = RoundWinRule.FirstTo;
            if (s.roundTieRule != RoundTieRule.Draw && s.roundTieRule != RoundTieRule.Replay)
                s.roundTieRule = RoundTieRule.Draw;
            if (s.roundMapPolicy != RoundMapPolicy.RepeatSpecific && s.roundMapPolicy != RoundMapPolicy.AlwaysRepick)
                s.roundMapPolicy = RoundMapPolicy.RepeatSpecific;
            return s;
        }

        // Trimmed, without blanks, the menu, the hub or repeats, at most MaxMapPoolSize. Whether
        // each one is in the build is the server's check (Lobby), which knows the build.
        private static string[] CleanPool(string[] pool)
        {
            if (pool == null || pool.Length == 0)
                return Array.Empty<string>();
            var clean = new List<string>(Math.Min(pool.Length, LobbyRules.MaxMapPoolSize));
            foreach (string entry in pool)
            {
                string scene = entry != null ? entry.Trim() : null;
                if (!LobbyRules.IsPlayableMap(scene, null) || clean.Contains(scene))
                    continue;
                clean.Add(scene);
                if (clean.Count == LobbyRules.MaxMapPoolSize)
                    break;
            }
            return clean.ToArray();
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
        /// <summary>
        /// The one player who may change the rules, start the match, return to the lobby and
        /// kick (<see cref="LobbyRoster.UpdateOwner"/>).
        /// </summary>
        public bool isOwner;
        /// <summary>Order of arrival, counting up from 0 for the session. Ownership passes along it.</summary>
        public int joinOrder;
    }

    /// <summary>Server to everyone: the whole lobby, sent whenever any of it changes.</summary>
    public struct LobbyStateBroadcast : IBroadcast
    {
        public LobbySettings settings;
        public LobbyPhase phase;
        public LobbyPlayer[] players;
        /// <summary>The lobby phase is being played in the hub scene right now.</summary>
        public bool inHub;
        /// <summary>This session has a hub: Return to lobby is possible.</summary>
        public bool hubEnabled;
        /// <summary>
        /// The map being loaded or played, as the server resolved it (a random pick shows the
        /// scene here). Empty in the lobby phase.
        /// </summary>
        public string currentMap;
    }

    public enum LobbyRequestKind : byte
    {
        /// <summary>text is the player's name.</summary>
        SetName = 0,
        /// <summary>value is the team asked for.</summary>
        SetTeam = 1,
        /// <summary>Owner only, lobby phase only: settings are the new rules.</summary>
        SetSettings = 2,
        /// <summary>Owner only: load the map and start the match.</summary>
        StartMatch = 3,
        /// <summary>Owner only, during a match: everyone back to the hub.</summary>
        ReturnToLobby = 4,
        /// <summary>Owner only: value is the client id to remove.</summary>
        Kick = 5,
    }

    public static class LobbyRequests
    {
        /// <summary>Requests only the lobby owner may make. The server checks the sender.</summary>
        public static bool OwnerOnly(LobbyRequestKind kind)
        {
            return kind == LobbyRequestKind.SetSettings || kind == LobbyRequestKind.StartMatch ||
                   kind == LobbyRequestKind.ReturnToLobby || kind == LobbyRequestKind.Kick;
        }
    }

    /// <summary>
    /// A client asking the server to change something: about itself (name, team), or, from the
    /// lobby owner, about the session. The host's own lobby screen sends these too, so there is
    /// one path for every change.
    /// </summary>
    public struct LobbyRequestBroadcast : IBroadcast
    {
        public LobbyRequestKind kind;
        public int value;
        public string text;
        /// <summary>For <see cref="LobbyRequestKind.SetSettings"/>.</summary>
        public LobbySettings settings;
    }
}
