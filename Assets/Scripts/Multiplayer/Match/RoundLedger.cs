using System;
using System.Collections.Generic;

namespace GAUNTLET.Networking
{
    /// <summary>One side's standing in the match: a player in a free-for-all, a team in a team game.</summary>
    [Serializable]
    public struct RoundScore
    {
        /// <summary>The client id in a free-for-all, the team index in a team game.</summary>
        public int side;
        public int wins;
        /// <summary>
        /// Someone is playing for this side: the player is connected (free-for-all), or the team
        /// has a member. A side that is not present keeps its wins but cannot win the match.
        /// </summary>
        public bool present;
    }

    /// <summary>
    /// The round flow of one match: phases, round results, scores and the match winner. Pure
    /// logic with no Unity or FishNet in it, so it is tested on its own (<c>RoundRulesTests</c>).
    /// Time is server ticks, never seconds, so a result depends only on the calls made.
    /// <see cref="StockLedger"/> decides who is alive in a round; this decides what that means.
    ///
    /// The server drives it:
    /// <list type="bullet">
    /// <item><see cref="StartMatch"/> once the first map is up, then <see cref="AddPlayer"/> for everyone connected.</item>
    /// <item><see cref="AddPlayer"/> / <see cref="RemovePlayer"/> as players join and leave.</item>
    /// <item><see cref="Update"/> every server tick, with the sides still alive in the round.</item>
    /// <item><see cref="BeginCountdown"/> once the next round's map is up (after <see cref="RoundEvent.NextRound"/> or <see cref="RoundEvent.ReplayRound"/>).</item>
    /// </list>
    ///
    /// The rules:
    /// <list type="bullet">
    /// <item>A side is a player (free-for-all) or a team. A round is contested when two or more
    /// sides are present as the fight starts. A contested round ends when one side or none is
    /// alive: one left wins it; none left (the last ones out on the same tick) is a tie,
    /// <see cref="RoundTieRule"/> says what that does.</item>
    /// <item>An uncontested round (one player, or one team, or nobody) never ends by itself: the
    /// lone side plays on. As soon as a second side is present, or the lone side is out, the
    /// round restarts from its countdown with no score.</item>
    /// <item>Free-for-all: a leaver keeps their wins on the scoreboard but cannot win the match; a
    /// new connection with the same client id (ids are reused) starts from zero. Teams: the
    /// team's wins stay whoever leaves or joins it.</item>
    /// <item>A late joiner gets a score entry at once; whether they play the current round is the
    /// stock ledger's call (<see cref="StockLedger.JoinOpen"/>).</item>
    /// <item>When everyone who was in the match has left, it is over with no winner. A match no
    /// one has joined yet just waits.</item>
    /// </list>
    /// </summary>
    public sealed class RoundLedger
    {
        public const int NoSide = -1;

        private struct Member
        {
            public int clientId;
            public int team;
            public bool present;
        }

        private readonly List<RoundScore> _scores = new List<RoundScore>();
        private readonly List<Member> _members = new List<Member>();
        private readonly List<int> _lastAlive = new List<int>();
        private readonly List<int> _tied = new List<int>();
        private bool _contested;
        private bool _everHadPlayers;

        public RoundSettings Settings { get; private set; }
        public RoundPhase Phase { get; private set; }
        /// <summary>True when sides are teams (team count 2 or more), false in a free-for-all.</summary>
        public bool Teams { get; private set; }
        /// <summary>The round being played or last played, from 1. A replayed round keeps its number.</summary>
        public int Round { get; private set; }
        /// <summary>Rounds with a result that counts: wins and drawn rounds under <see cref="RoundTieRule.Draw"/>.</summary>
        public int RoundsPlayed { get; private set; }
        /// <summary>Tick the current phase started on.</summary>
        public uint PhaseStartTick { get; private set; }
        /// <summary>Tick the current timed phase ends on (countdown, round over, results); 0 for an untimed one.</summary>
        public uint PhaseEndTick { get; private set; }
        /// <summary>The current round is contested (see the class summary). Meaningful while fighting.</summary>
        public bool Contested => _contested;
        public RoundOutcome LastOutcome { get; private set; }
        /// <summary>The side that won the last round, or <see cref="NoSide"/>.</summary>
        public int LastWinner { get; private set; } = NoSide;
        /// <summary>The sides that went out together in the last drawn round.</summary>
        public IReadOnlyList<int> LastTied => _tied;
        /// <summary>The match winner, or <see cref="NoSide"/> while undecided or abandoned.</summary>
        public int MatchWinner { get; private set; } = NoSide;
        public IReadOnlyList<RoundScore> Scores => _scores;

        /// <summary>
        /// Starts a match: scores cleared, round 1's countdown from <paramref name="tick"/>. In a
        /// team game (<paramref name="teamCount"/> 2 or more) every team gets a score entry at once.
        /// </summary>
        public void StartMatch(RoundSettings settings, int teamCount, uint tick)
        {
            Settings = settings.Sanitized();
            Teams = teamCount >= 2;
            _scores.Clear();
            _members.Clear();
            _lastAlive.Clear();
            _tied.Clear();
            _everHadPlayers = false;
            RoundsPlayed = 0;
            LastOutcome = RoundOutcome.None;
            LastWinner = NoSide;
            MatchWinner = NoSide;
            if (Teams)
                for (int team = 0; team < teamCount; team++)
                    _scores.Add(new RoundScore { side = team });
            Round = 1;
            EnterCountdown(tick);
        }

        /// <summary>Ends the match without a result (the session left the match some other way).</summary>
        public void Stop()
        {
            Phase = RoundPhase.None;
            PhaseEndTick = 0;
        }

        /// <summary>The side a player plays for: their client id, or their team in a team game (<see cref="NoSide"/> without one).</summary>
        public int SideOf(int clientId, int team) => Teams ? (team >= 0 ? team : NoSide) : clientId;

        /// <summary>
        /// A player is in the match (at its start, or joining later). A free-for-all player
        /// gets a score entry from zero, also when a leaver had the same client id.
        /// </summary>
        public void AddPlayer(int clientId, int team)
        {
            if (Phase == RoundPhase.None)
                return;
            int index = MemberIndex(clientId);
            var member = new Member { clientId = clientId, team = team, present = true };
            if (index >= 0)
            {
                if (_members[index].present)
                    return;
                _members[index] = member;
            }
            else
            {
                _members.Add(member);
            }
            _everHadPlayers = true;

            int side = SideOf(clientId, team);
            if (side == NoSide)
                return;
            int scoreIndex = ScoreIndex(side);
            if (scoreIndex < 0)
                _scores.Add(new RoundScore { side = side });
            else if (!Teams)
                _scores[scoreIndex] = new RoundScore { side = side };
            RefreshPresence();
        }

        /// <summary>A player's connection ended. Their (free-for-all) or their team's wins stay.</summary>
        public void RemovePlayer(int clientId)
        {
            int index = MemberIndex(clientId);
            if (index < 0 || !_members[index].present)
                return;
            Member member = _members[index];
            member.present = false;
            _members[index] = member;
            RefreshPresence();
        }

        /// <summary>Sides with someone present (connected, or a team with a member).</summary>
        public int PresentSideCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _scores.Count; i++)
                    if (_scores[i].present)
                        count++;
                return count;
            }
        }

        public bool TryGetScore(int side, out RoundScore score)
        {
            int index = ScoreIndex(side);
            score = index >= 0 ? _scores[index] : default;
            return index >= 0;
        }

        public int WinsOf(int side) => TryGetScore(side, out RoundScore score) ? score.wins : 0;

        /// <summary>
        /// Advances the match to <paramref name="tick"/>. Call once per server tick, after the
        /// simulation, with the sides still alive in the round: alive players' client ids in a
        /// free-for-all (<see cref="StockLedger.GetAlivePlayers"/>), alive teams in a team game
        /// (<see cref="StockLedger.GetAliveTeams"/>). Returns what changed, at most one thing.
        /// </summary>
        public RoundEvent Update(uint tick, IReadOnlyList<int> aliveSides)
        {
            if (Phase == RoundPhase.None)
                return RoundEvent.None;

            if (Phase != RoundPhase.MatchOver && _everHadPlayers && !AnyMemberPresent())
            {
                LastOutcome = RoundOutcome.Abandoned;
                LastWinner = NoSide;
                MatchWinner = NoSide;
                EnterTimed(RoundPhase.MatchOver, tick, Settings.resultsTicks);
                return RoundEvent.MatchAbandoned;
            }

            switch (Phase)
            {
                case RoundPhase.Countdown:
                    if (!Reached(tick))
                        return RoundEvent.None;
                    Phase = RoundPhase.Fighting;
                    PhaseStartTick = tick;
                    PhaseEndTick = 0;
                    _contested = PresentSideCount >= 2;
                    CopyAlive(aliveSides);
                    return RoundEvent.FightStarted;

                case RoundPhase.Fighting:
                    return UpdateFight(tick, aliveSides);

                case RoundPhase.RoundOver:
                    if (!Reached(tick))
                        return RoundEvent.None;
                    if (MatchWinner != NoSide)
                    {
                        EnterTimed(RoundPhase.MatchOver, tick, Settings.resultsTicks);
                        return RoundEvent.MatchWon;
                    }
                    bool replay = LastOutcome == RoundOutcome.Drawn && Settings.tieRule == RoundTieRule.Replay;
                    if (!replay)
                        Round++;
                    Phase = RoundPhase.Intermission;
                    PhaseStartTick = tick;
                    PhaseEndTick = 0;
                    return replay ? RoundEvent.ReplayRound : RoundEvent.NextRound;

                case RoundPhase.MatchOver:
                    if (PhaseEndTick == 0 || !Reached(tick))
                        return RoundEvent.None;
                    PhaseEndTick = 0;
                    return RoundEvent.ResultsOver;

                default:
                    return RoundEvent.None;
            }
        }

        /// <summary>The next round's map is up (stocks reset): its countdown starts at <paramref name="tick"/>.</summary>
        public bool BeginCountdown(uint tick)
        {
            if (Phase != RoundPhase.Intermission)
                return false;
            EnterCountdown(tick);
            return true;
        }

        private RoundEvent UpdateFight(uint tick, IReadOnlyList<int> aliveSides)
        {
            int alive = aliveSides != null ? aliveSides.Count : 0;
            if (!_contested)
            {
                // A lone side plays on until a second one arrives or it is out.
                if (PresentSideCount >= 2 || alive == 0 && _lastAlive.Count > 0)
                {
                    EnterCountdown(tick);
                    return RoundEvent.RoundRestarted;
                }
                CopyAlive(aliveSides);
                return RoundEvent.None;
            }

            if (alive >= 2)
            {
                CopyAlive(aliveSides);
                return RoundEvent.None;
            }

            if (alive == 1)
            {
                int winner = aliveSides[0];
                LastOutcome = RoundOutcome.Won;
                LastWinner = winner;
                _tied.Clear();
                int index = ScoreIndex(winner);
                if (index < 0)
                {
                    _scores.Add(new RoundScore { side = winner, present = true });
                    index = _scores.Count - 1;
                }
                RoundScore score = _scores[index];
                score.wins++;
                _scores[index] = score;
                RoundsPlayed++;
                MatchWinner = DecideMatch();
                CopyAlive(aliveSides);
                EnterTimed(RoundPhase.RoundOver, tick, Settings.roundOverTicks);
                return RoundEvent.RoundWon;
            }

            // Nobody left: the ones alive on the previous tick went out together.
            LastOutcome = RoundOutcome.Drawn;
            LastWinner = NoSide;
            _tied.Clear();
            _tied.AddRange(_lastAlive);
            _tied.Sort();
            if (Settings.tieRule == RoundTieRule.Draw)
            {
                RoundsPlayed++;
                MatchWinner = DecideMatch();
            }
            _lastAlive.Clear();
            EnterTimed(RoundPhase.RoundOver, tick, Settings.roundOverTicks);
            return RoundEvent.RoundDrawn;
        }

        /// <summary>The side that has won the match on the current scores, or <see cref="NoSide"/>.</summary>
        private int DecideMatch()
        {
            int leader = NoSide, leaderWins = -1, second = 0;
            bool shared = false;
            for (int i = 0; i < _scores.Count; i++)
            {
                RoundScore score = _scores[i];
                if (!score.present)
                    continue;
                if (score.wins > leaderWins)
                {
                    if (leader != NoSide)
                        second = leaderWins;
                    leader = score.side;
                    leaderWins = score.wins;
                    shared = false;
                }
                else
                {
                    if (score.wins == leaderWins)
                        shared = true;
                    second = Math.Max(second, score.wins);
                }
            }
            if (leader == NoSide || shared)
                return NoSide;

            if (Settings.winRule == RoundWinRule.FirstTo)
                return leaderWins >= Settings.rounds ? leader : NoSide;

            // Best of N: nobody can catch the leader in the rounds left (none left: sudden death).
            int remaining = Math.Max(0, Settings.rounds - RoundsPlayed);
            return leaderWins > second + remaining ? leader : NoSide;
        }

        private void EnterCountdown(uint tick)
        {
            _contested = false;
            _lastAlive.Clear();
            EnterTimed(RoundPhase.Countdown, tick, Settings.countdownTicks);
        }

        private void EnterTimed(RoundPhase phase, uint tick, uint length)
        {
            Phase = phase;
            PhaseStartTick = tick;
            // Ticks are server ticks from 1 up, so 0 is free to mean "untimed"; a zero length ends on this tick.
            PhaseEndTick = tick + length == 0 ? 1 : tick + length;
        }

        private bool Reached(uint tick) => tick >= PhaseEndTick;

        private void CopyAlive(IReadOnlyList<int> aliveSides)
        {
            _lastAlive.Clear();
            if (aliveSides == null)
                return;
            for (int i = 0; i < aliveSides.Count; i++)
                _lastAlive.Add(aliveSides[i]);
        }

        private void RefreshPresence()
        {
            for (int i = 0; i < _scores.Count; i++)
            {
                RoundScore score = _scores[i];
                score.present = false;
                for (int m = 0; m < _members.Count; m++)
                    if (_members[m].present && SideOf(_members[m].clientId, _members[m].team) == score.side)
                    {
                        score.present = true;
                        break;
                    }
                _scores[i] = score;
            }
        }

        private bool AnyMemberPresent()
        {
            for (int i = 0; i < _members.Count; i++)
                if (_members[i].present)
                    return true;
            return false;
        }

        private int MemberIndex(int clientId)
        {
            for (int i = 0; i < _members.Count; i++)
                if (_members[i].clientId == clientId)
                    return i;
            return -1;
        }

        private int ScoreIndex(int side)
        {
            for (int i = 0; i < _scores.Count; i++)
                if (_scores[i].side == side)
                    return i;
            return -1;
        }
    }
}
