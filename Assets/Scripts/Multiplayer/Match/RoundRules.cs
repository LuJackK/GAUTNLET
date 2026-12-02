using System;

namespace GAUNTLET.Networking
{
    /// <summary>How a match is won from round wins (<see cref="RoundSettings.rounds"/> is the N).</summary>
    public enum RoundWinRule : byte
    {
        /// <summary>The first player or team to win N rounds wins the match.</summary>
        FirstTo = 0,
        /// <summary>
        /// At most N rounds are played (draws count as played). The match ends as soon as nobody
        /// can catch the leader; if the top is still shared after N rounds, rounds go on one at a
        /// time until somebody leads alone.
        /// </summary>
        BestOf = 1,
    }

    /// <summary>What a round where the last players or teams go out on the same tick does.</summary>
    public enum RoundTieRule : byte
    {
        /// <summary>Nobody scores; the round counts as played (it uses up one of a best-of's rounds).</summary>
        Draw = 0,
        /// <summary>Nobody scores and the round is played again: same round number, same map.</summary>
        Replay = 1,
    }

    /// <summary>What the next round is played on, when the map mode is <see cref="MapMode.Specific"/>.</summary>
    public enum RoundMapPolicy : byte
    {
        /// <summary>Specific repeats its map every round; Random and Pool pick again every round.</summary>
        RepeatSpecific = 0,
        /// <summary>Every round picks a new map: Specific picks as Random does after the first round.</summary>
        AlwaysRepick = 1,
    }

    /// <summary>What a round ended with (<see cref="RoundLedger.LastOutcome"/>).</summary>
    public enum RoundOutcome : byte
    {
        /// <summary>No round has ended yet in this match.</summary>
        None = 0,
        /// <summary>One player or team was left: it scores.</summary>
        Won = 1,
        /// <summary>The last ones went out on the same tick (<see cref="RoundTieRule"/>).</summary>
        Drawn = 2,
        /// <summary>Everyone left the match.</summary>
        Abandoned = 3,
    }

    /// <summary>Where a match is. Sent to clients so the HUD can draw it.</summary>
    public enum RoundPhase : byte
    {
        /// <summary>No match.</summary>
        None = 0,
        /// <summary>The round is about to start. Nobody may move (how: see <c>docs/ROUNDS_PLAN.md</c>, C).</summary>
        Countdown = 1,
        /// <summary>The round is on. Ends when one player or team is left.</summary>
        Fighting = 2,
        /// <summary>The round has a result; a pause before the next round or the match result.</summary>
        RoundOver = 3,
        /// <summary>Between rounds: the server loads the next map (or resets stocks) and then calls <see cref="RoundLedger.BeginCountdown"/>.</summary>
        Intermission = 4,
        /// <summary>The match has a winner, or everyone left. Results are shown until <see cref="RoundEvent.ResultsOver"/>.</summary>
        MatchOver = 5,
    }

    /// <summary>What a call to <see cref="RoundLedger"/> changed. The server acts on each one (see <c>docs/ROUNDS_PLAN.md</c>, C).</summary>
    public enum RoundEvent : byte
    {
        None = 0,
        /// <summary>Countdown over: everyone may move.</summary>
        FightStarted = 1,
        /// <summary>
        /// The round had a single side in it and something changed (a second side arrived, or the
        /// lone player is out): back to the countdown of the same round, no score. Reset stocks.
        /// </summary>
        RoundRestarted = 2,
        /// <summary>One side left: it scored (<see cref="RoundLedger.LastWinner"/>).</summary>
        RoundWon = 3,
        /// <summary>The last sides went out on the same tick (<see cref="RoundLedger.LastTied"/>).</summary>
        RoundDrawn = 4,
        /// <summary>Round-over pause done, the match goes on with the next round: load the next map (<see cref="RoundRules.NextMap"/>).</summary>
        NextRound = 5,
        /// <summary>Round-over pause done after a drawn round with <see cref="RoundTieRule.Replay"/>: same round again, same map. Reset stocks.</summary>
        ReplayRound = 6,
        /// <summary>Round-over pause done and the match is decided (<see cref="RoundLedger.MatchWinner"/>).</summary>
        MatchWon = 7,
        /// <summary>Everyone who was in the match has left. No winner.</summary>
        MatchAbandoned = 8,
        /// <summary>Results shown long enough: return to the lobby, or restart the match where there is none.</summary>
        ResultsOver = 9,
    }

    /// <summary>
    /// The rules of a round-based match. Plain data. The owner edits the rules part through
    /// <see cref="LobbySettings"/> (<c>stocks</c>, <c>rounds</c>, <c>roundWinRule</c>,
    /// <c>roundTieRule</c>, <c>roundMapPolicy</c>; see <see cref="FromLobby"/>). The phase lengths
    /// are in server ticks and are worked out from seconds with <see cref="Default"/>/<see cref="SecondsToTicks"/>
    /// on the server, which knows its tick rate; they are not editable yet.
    /// </summary>
    [Serializable]
    public struct RoundSettings
    {
        public const int DefaultRounds = 2;
        public const int MaxRounds = 99;
        public const float DefaultCountdownSeconds = 3f;
        public const float DefaultRoundOverSeconds = 4f;
        public const float DefaultResultsSeconds = 6f;
        /// <summary>Longest a timed phase may be: a minute at 128 Hz.</summary>
        public const uint MaxPhaseTicks = 128 * 60;

        public RoundWinRule winRule;
        /// <summary>N in "first to N" or "best of N". 1 to <see cref="MaxRounds"/>.</summary>
        public int rounds;
        /// <summary>Stocks each player starts a round with (<see cref="StockLedger.ClampStocks"/>).</summary>
        public int stocks;
        public RoundTieRule tieRule;
        public RoundMapPolicy mapPolicy;
        /// <summary>Ticks from the countdown starting to the fight starting. 0: no countdown.</summary>
        public uint countdownTicks;
        /// <summary>Ticks between a round's result and the next round (or the match result).</summary>
        public uint roundOverTicks;
        /// <summary>Ticks the match result is shown before <see cref="RoundEvent.ResultsOver"/>.</summary>
        public uint resultsTicks;

        /// <summary>First to 2, 3 stocks, draws score nothing, Specific repeats; 3 s countdown, 4 s round-over pause, 6 s results.</summary>
        public static RoundSettings Default(int tickRate)
        {
            return new RoundSettings
            {
                winRule = RoundWinRule.FirstTo,
                rounds = DefaultRounds,
                stocks = StockLedger.DefaultStartingStocks,
                tieRule = RoundTieRule.Draw,
                mapPolicy = RoundMapPolicy.RepeatSpecific,
                countdownTicks = SecondsToTicks(DefaultCountdownSeconds, tickRate),
                roundOverTicks = SecondsToTicks(DefaultRoundOverSeconds, tickRate),
                resultsTicks = SecondsToTicks(DefaultResultsSeconds, tickRate),
            }.Sanitized();
        }

        /// <summary>
        /// The session's round rules: the <see cref="Default"/> phase lengths at <paramref name="tickRate"/>,
        /// with stocks, rounds, win rule, tie rule and map policy from the lobby's settings.
        /// </summary>
        public static RoundSettings FromLobby(LobbySettings lobby, int tickRate)
        {
            lobby = lobby.Sanitized();
            RoundSettings s = Default(tickRate);
            s.stocks = lobby.stocks;
            s.rounds = lobby.rounds;
            s.winRule = lobby.roundWinRule;
            s.tieRule = lobby.roundTieRule;
            s.mapPolicy = lobby.roundMapPolicy;
            return s.Sanitized();
        }

        /// <summary>Whole ticks for <paramref name="seconds"/> at <paramref name="tickRate"/>, rounded up, within <see cref="MaxPhaseTicks"/>.</summary>
        public static uint SecondsToTicks(float seconds, int tickRate)
        {
            if (!(seconds > 0f) || tickRate <= 0)
                return 0;
            double ticks = Math.Ceiling(seconds * (double)tickRate - 1e-6);
            return ticks >= MaxPhaseTicks ? MaxPhaseTicks : (uint)ticks;
        }

        /// <summary>The same settings with every value brought into range.</summary>
        public RoundSettings Sanitized()
        {
            RoundSettings s = this;
            if (s.winRule != RoundWinRule.FirstTo && s.winRule != RoundWinRule.BestOf)
                s.winRule = RoundWinRule.FirstTo;
            s.rounds = s.rounds < 1 ? 1 : s.rounds > MaxRounds ? MaxRounds : s.rounds;
            s.stocks = StockLedger.ClampStocks(s.stocks);
            if (s.tieRule != RoundTieRule.Draw && s.tieRule != RoundTieRule.Replay)
                s.tieRule = RoundTieRule.Draw;
            if (s.mapPolicy != RoundMapPolicy.RepeatSpecific && s.mapPolicy != RoundMapPolicy.AlwaysRepick)
                s.mapPolicy = RoundMapPolicy.RepeatSpecific;
            s.countdownTicks = Math.Min(s.countdownTicks, MaxPhaseTicks);
            s.roundOverTicks = Math.Min(s.roundOverTicks, MaxPhaseTicks);
            s.resultsTicks = Math.Min(s.resultsTicks, MaxPhaseTicks);
            return s;
        }
    }

    /// <summary>Round decisions that need no state.</summary>
    public static class RoundRules
    {
        /// <summary>
        /// The map the next round is played on. <paramref name="pick"/> picks one for a mode, never
        /// the previous map while there is another (on the server: <c>MapPicker</c> through
        /// <c>Lobby.ServerPickNextMap</c>, given the mode to pick with); it may return null when
        /// nothing fits, and then the round stays on <paramref name="lastMap"/>.
        /// </summary>
        /// <param name="mode">The session's <see cref="LobbySettings.mapMode"/>.</param>
        /// <param name="specificMap">The session's <see cref="LobbySettings.map"/>.</param>
        /// <param name="lastMap">The map the round that just ended was played on.</param>
        public static string NextMap(RoundSettings settings, MapMode mode, string specificMap, string lastMap,
            Func<MapMode, string, string> pick)
        {
            string fallback = !string.IsNullOrEmpty(lastMap) ? lastMap : specificMap;
            if (mode == MapMode.Specific && settings.mapPolicy == RoundMapPolicy.RepeatSpecific)
                return !string.IsNullOrEmpty(specificMap) ? specificMap : fallback;

            MapMode pickMode = mode == MapMode.Specific ? MapMode.Random : mode;
            string picked = pick != null ? pick(pickMode, lastMap) : null;
            return !string.IsNullOrEmpty(picked) ? picked : fallback;
        }
    }
}
