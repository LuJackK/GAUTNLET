using System.Collections.Generic;
using GAUNTLET.Networking;
using NUnit.Framework;

namespace Fragsurf.ReplayHarness {
    // Round flow (RoundLedger, RoundSettings, RoundRules): phases in ticks, round winners in a
    // free-for-all and in teams, ties, first-to-N and best-of-N, leavers, late joiners, a lone
    // player, an empty team, everyone leaving, and the next-map decision. Pure logic only: the
    // wiring into MatchState and Lobby is a later step.
    public class RoundRulesTests {
        private const int TeamA = 0;
        private const int TeamB = 1;
        private const uint Countdown = 3;
        private const uint Pause = 4;
        private const uint Results = 5;

        private static RoundSettings Settings(RoundWinRule rule = RoundWinRule.FirstTo, int rounds = 2,
            RoundTieRule tie = RoundTieRule.Draw) {
            return new RoundSettings {
                winRule = rule,
                rounds = rounds,
                stocks = 3,
                tieRule = tie,
                countdownTicks = Countdown,
                roundOverTicks = Pause,
                resultsTicks = Results,
            };
        }

        private static readonly int[] Nobody = new int[0];

        // A small driver: a ledger, the tick and the alive sides it is updated with.
        private sealed class Match {
            public readonly RoundLedger Ledger = new RoundLedger();
            public uint Tick = 1;
            public readonly List<int> Alive = new List<int>();

            public Match(RoundSettings settings, int teamCount, params (int id, int team)[] players) {
                Ledger.StartMatch(settings, teamCount, Tick);
                foreach ((int id, int team) in players)
                    Ledger.AddPlayer(id, team);
            }

            public RoundEvent Step() => Ledger.Update(Tick++, Alive);

            /// <summary>Steps until something happens (at most 100 ticks) and returns it.</summary>
            public RoundEvent Next() {
                for (int i = 0; i < 100; i++) {
                    RoundEvent e = Step();
                    if (e != RoundEvent.None)
                        return e;
                }
                return RoundEvent.None;
            }

            public void Fight(params int[] aliveSides) {
                Alive.Clear();
                Alive.AddRange(aliveSides);
                Assert.AreEqual(RoundEvent.FightStarted, Next());
                Assert.AreEqual(RoundPhase.Fighting, Ledger.Phase);
            }

            /// <summary>The alive sides become <paramref name="aliveSides"/> and the next tick is taken.</summary>
            public RoundEvent Out(params int[] aliveSides) {
                Alive.Clear();
                Alive.AddRange(aliveSides);
                return Step();
            }

            /// <summary>Round over → next round's countdown, the map loaded at once.</summary>
            public void ToNextRound(RoundEvent expected = RoundEvent.NextRound) {
                Assert.AreEqual(expected, Next());
                Assert.AreEqual(RoundPhase.Intermission, Ledger.Phase);
                Assert.IsTrue(Ledger.BeginCountdown(Tick));
                Assert.AreEqual(RoundPhase.Countdown, Ledger.Phase);
            }
        }

        ///// Settings /////

        [Test]
        public void Settings_DefaultsAndSanitizing() {
            RoundSettings d = RoundSettings.Default(60);
            Assert.AreEqual(RoundWinRule.FirstTo, d.winRule);
            Assert.AreEqual(2, d.rounds);
            Assert.AreEqual(3, d.stocks);
            Assert.AreEqual(RoundTieRule.Draw, d.tieRule);
            Assert.AreEqual(RoundMapPolicy.RepeatSpecific, d.mapPolicy);
            Assert.AreEqual(180u, d.countdownTicks, "3 s at 60 Hz");
            Assert.AreEqual(240u, d.roundOverTicks, "4 s at 60 Hz");
            Assert.AreEqual(360u, d.resultsTicks);
            Assert.AreEqual(128u, RoundSettings.Default(32).roundOverTicks, "the tick rate passed in decides");

            Assert.AreEqual(3u, RoundSettings.SecondsToTicks(0.1f, 30), "rounded to whole ticks");
            Assert.AreEqual(4u, RoundSettings.SecondsToTicks(0.1f, 32), "rounded up, never shorter");
            Assert.AreEqual(0u, RoundSettings.SecondsToTicks(-1f, 60));
            Assert.AreEqual(0u, RoundSettings.SecondsToTicks(3f, 0));
            Assert.AreEqual(RoundSettings.MaxPhaseTicks, RoundSettings.SecondsToTicks(100000f, 60));

            RoundSettings bad = new RoundSettings {
                winRule = (RoundWinRule)9, rounds = 0, stocks = 500, tieRule = (RoundTieRule)7,
                mapPolicy = (RoundMapPolicy)5, countdownTicks = uint.MaxValue,
            }.Sanitized();
            Assert.AreEqual(RoundWinRule.FirstTo, bad.winRule);
            Assert.AreEqual(1, bad.rounds);
            Assert.AreEqual(StockLedger.MaxStartingStocks, bad.stocks);
            Assert.AreEqual(RoundTieRule.Draw, bad.tieRule);
            Assert.AreEqual(RoundMapPolicy.RepeatSpecific, bad.mapPolicy);
            Assert.AreEqual(RoundSettings.MaxPhaseTicks, bad.countdownTicks);
            Assert.AreEqual(RoundSettings.MaxRounds, new RoundSettings { rounds = 1000 }.Sanitized().rounds);
            Assert.AreEqual(1, new RoundSettings().Sanitized().stocks, "zero stocks becomes one");
        }

        ///// Phases /////

        [Test]
        public void Phases_FollowTheTicks() {
            var m = new Match(Settings(), 0, (1, LobbyRules.NoTeam), (2, LobbyRules.NoTeam));
            RoundLedger l = m.Ledger;
            Assert.AreEqual(RoundPhase.Countdown, l.Phase);
            Assert.AreEqual(1, l.Round);
            Assert.AreEqual(1u, l.PhaseStartTick);
            Assert.AreEqual(1u + Countdown, l.PhaseEndTick);

            m.Alive.AddRange(new[] { 1, 2 });
            for (int i = 0; i < Countdown; i++)
                Assert.AreEqual(RoundEvent.None, m.Step(), "still counting down");
            Assert.AreEqual(RoundEvent.FightStarted, m.Step(), "the fight starts on the countdown's last tick");
            Assert.AreEqual(4u, l.PhaseStartTick);
            Assert.AreEqual(0u, l.PhaseEndTick, "fighting has no time limit");
            Assert.IsTrue(l.Contested);

            Assert.AreEqual(RoundEvent.None, m.Out(1, 2));
            Assert.AreEqual(RoundEvent.RoundWon, m.Out(2));
            Assert.AreEqual(RoundPhase.RoundOver, l.Phase);
            uint over = l.PhaseStartTick;
            Assert.AreEqual(over + Pause, l.PhaseEndTick);
            Assert.AreEqual(RoundEvent.NextRound, m.Next());
            Assert.AreEqual(over + Pause, m.Tick - 1, "the pause lasts exactly its ticks");
            Assert.AreEqual(2, l.Round);
            Assert.AreEqual(RoundPhase.Intermission, l.Phase);
            Assert.AreEqual(RoundEvent.None, m.Step(), "waits for the next map however long it takes");
            Assert.IsFalse(new RoundLedger().BeginCountdown(5), "no match, no countdown");
            Assert.IsTrue(l.BeginCountdown(100));
            Assert.AreEqual(100u + Countdown, l.PhaseEndTick, "the countdown starts when the map is up");
            Assert.IsFalse(l.BeginCountdown(101), "only from the intermission");
        }

        [Test]
        public void ZeroLengthPhases_PassOnTheNextUpdate() {
            RoundSettings s = Settings();
            s.countdownTicks = 0; s.roundOverTicks = 0; s.resultsTicks = 0;
            var m = new Match(s, 0, (1, LobbyRules.NoTeam), (2, LobbyRules.NoTeam));
            m.Alive.AddRange(new[] { 1, 2 });
            Assert.AreEqual(RoundEvent.FightStarted, m.Step());
            Assert.AreEqual(RoundEvent.RoundWon, m.Out(1));
            Assert.AreEqual(RoundEvent.NextRound, m.Step());
        }

        ///// Free-for-all /////

        [Test]
        public void FreeForAll_LastPlayerStandingWinsTheRoundAndFirstToTwoTheMatch() {
            var m = new Match(Settings(RoundWinRule.FirstTo, 2), 0,
                (1, LobbyRules.NoTeam), (2, LobbyRules.NoTeam), (3, LobbyRules.NoTeam));
            RoundLedger l = m.Ledger;
            Assert.AreEqual(3, l.Scores.Count);
            Assert.IsFalse(l.Teams);

            m.Fight(1, 2, 3);
            Assert.AreEqual(RoundEvent.None, m.Out(1, 3), "two still in: the round goes on");
            Assert.AreEqual(RoundEvent.RoundWon, m.Out(3));
            Assert.AreEqual(RoundOutcome.Won, l.LastOutcome);
            Assert.AreEqual(3, l.LastWinner);
            Assert.AreEqual(1, l.WinsOf(3));
            Assert.AreEqual(0, l.WinsOf(1));
            Assert.AreEqual(RoundLedger.NoSide, l.MatchWinner);
            Assert.AreEqual(RoundEvent.None, m.Out(3), "a round over is over: no more scoring");
            m.ToNextRound();

            m.Fight(1, 2, 3);
            Assert.AreEqual(RoundEvent.RoundWon, m.Out(1));
            m.ToNextRound();
            Assert.AreEqual(3, l.Round);

            m.Fight(1, 2, 3);
            Assert.AreEqual(RoundEvent.RoundWon, m.Out(3));
            Assert.AreEqual(3, l.MatchWinner, "decided as the round ends, so the HUD can say so");
            Assert.AreEqual(RoundPhase.RoundOver, l.Phase);
            Assert.AreEqual(RoundEvent.MatchWon, m.Next(), "after the pause");
            Assert.AreEqual(RoundPhase.MatchOver, l.Phase);
            Assert.AreEqual(RoundEvent.ResultsOver, m.Next());
            Assert.AreEqual(RoundEvent.None, m.Next(), "results end once");
            Assert.AreEqual(RoundPhase.MatchOver, l.Phase);
            Assert.AreEqual(3, l.RoundsPlayed);
        }

        [Test]
        public void Tie_LastTwoOutOnTheSameTickIsADrawThatScoresNothing() {
            var m = new Match(Settings(RoundWinRule.FirstTo, 1), 0,
                (1, LobbyRules.NoTeam), (2, LobbyRules.NoTeam), (3, LobbyRules.NoTeam));
            RoundLedger l = m.Ledger;
            m.Fight(1, 2, 3);
            m.Out(2, 3);
            Assert.AreEqual(RoundEvent.RoundDrawn, m.Out());
            Assert.AreEqual(RoundOutcome.Drawn, l.LastOutcome);
            Assert.AreEqual(RoundLedger.NoSide, l.LastWinner);
            CollectionAssert.AreEqual(new[] { 2, 3 }, l.LastTied, "the two that went out together");
            Assert.AreEqual(0, l.WinsOf(2));
            Assert.AreEqual(0, l.WinsOf(3));
            Assert.AreEqual(1, l.RoundsPlayed, "a draw is a played round");
            Assert.AreEqual(RoundLedger.NoSide, l.MatchWinner, "first to 1 and nobody has 1");
            m.ToNextRound();
            Assert.AreEqual(2, l.Round, "a draw moves on to the next round");
        }

        [Test]
        public void Tie_ThreeOutTogetherWithReplayPlaysTheSameRoundAgain() {
            var m = new Match(Settings(RoundWinRule.FirstTo, 1, RoundTieRule.Replay), 0,
                (1, LobbyRules.NoTeam), (2, LobbyRules.NoTeam), (3, LobbyRules.NoTeam));
            RoundLedger l = m.Ledger;
            m.Fight(1, 2, 3);
            Assert.AreEqual(RoundEvent.RoundDrawn, m.Out());
            CollectionAssert.AreEqual(new[] { 1, 2, 3 }, l.LastTied);
            Assert.AreEqual(0, l.RoundsPlayed, "a replayed round does not count");
            m.ToNextRound(RoundEvent.ReplayRound);
            Assert.AreEqual(1, l.Round, "the same round again");

            m.Fight(1, 2, 3);
            Assert.AreEqual(RoundEvent.RoundWon, m.Out(2));
            Assert.AreEqual(2, l.MatchWinner);
            Assert.AreEqual(0, l.LastTied.Count, "a won round has no tie");
        }

        ///// Best of N /////

        [Test]
        public void BestOfThree_EndsWhenTheLeaderCannotBeCaught() {
            var m = new Match(Settings(RoundWinRule.BestOf, 3), 0, (1, LobbyRules.NoTeam), (2, LobbyRules.NoTeam));
            RoundLedger l = m.Ledger;
            m.Fight(1, 2);
            m.Out(1);
            Assert.AreEqual(RoundLedger.NoSide, l.MatchWinner, "1-0 with two to play");
            m.ToNextRound();
            m.Fight(1, 2);
            m.Out(1);
            Assert.AreEqual(1, l.MatchWinner, "2-0 with one to play: decided");
            Assert.AreEqual(RoundEvent.MatchWon, m.Next());
        }

        [Test]
        public void BestOfThree_DrawsUseUpRoundsAndATieAtTheTopGoesToSuddenDeath() {
            var m = new Match(Settings(RoundWinRule.BestOf, 3), 0, (1, LobbyRules.NoTeam), (2, LobbyRules.NoTeam));
            RoundLedger l = m.Ledger;
            m.Fight(1, 2); m.Out(1);           // 1-0
            m.ToNextRound();
            m.Fight(1, 2); m.Out(2);           // 1-1
            m.ToNextRound();
            m.Fight(1, 2);
            Assert.AreEqual(RoundEvent.RoundDrawn, m.Out()); // 1-1, three played
            Assert.AreEqual(3, l.RoundsPlayed);
            Assert.AreEqual(RoundLedger.NoSide, l.MatchWinner, "level after three: no winner yet");
            m.ToNextRound();
            Assert.AreEqual(4, l.Round, "sudden death");
            m.Fight(1, 2); m.Out(2);
            Assert.AreEqual(2, l.MatchWinner, "the first to lead alone wins");
        }

        [Test]
        public void BestOfFive_InAFreeForAllChecksEveryChaser() {
            var m = new Match(Settings(RoundWinRule.BestOf, 5), 0,
                (1, LobbyRules.NoTeam), (2, LobbyRules.NoTeam), (3, LobbyRules.NoTeam));
            RoundLedger l = m.Ledger;
            int[] winners = { 1, 1, 2 };
            foreach (int w in winners) {
                m.Fight(1, 2, 3); m.Out(w);
                Assert.AreEqual(RoundLedger.NoSide, l.MatchWinner);
                m.ToNextRound();
            }
            m.Fight(1, 2, 3); m.Out(1);
            Assert.AreEqual(1, l.MatchWinner, "3-1-0 with one to play: player 2 can reach 2 at most");
        }

        [Test]
        public void FirstTo_IsNotEndedByRoundCount() {
            var m = new Match(Settings(RoundWinRule.FirstTo, 3), 0, (1, LobbyRules.NoTeam), (2, LobbyRules.NoTeam));
            RoundLedger l = m.Ledger;
            int[] winners = { 1, 2, 1, 2, 2 };
            for (int i = 0; i < winners.Length; i++) {
                m.Fight(1, 2); m.Out(winners[i]);
                if (i < winners.Length - 1) {
                    Assert.AreEqual(RoundLedger.NoSide, l.MatchWinner);
                    m.ToNextRound();
                }
            }
            Assert.AreEqual(2, l.MatchWinner, "first to three, after five rounds");
        }

        ///// Teams /////

        [Test]
        public void Teams_TheLastTeamStandingScoresForTheTeam() {
            var m = new Match(Settings(RoundWinRule.FirstTo, 2), 2, (1, TeamA), (2, TeamA), (3, TeamB), (4, TeamB));
            RoundLedger l = m.Ledger;
            Assert.IsTrue(l.Teams);
            Assert.AreEqual(2, l.Scores.Count, "one entry per team");
            Assert.AreEqual(TeamA, l.SideOf(2, TeamA));

            m.Fight(TeamA, TeamB);
            Assert.AreEqual(RoundEvent.RoundWon, m.Out(TeamB));
            Assert.AreEqual(TeamB, l.LastWinner);
            Assert.AreEqual(1, l.WinsOf(TeamB));
            m.ToNextRound();

            m.Fight(TeamA, TeamB);
            Assert.AreEqual(RoundEvent.RoundDrawn, m.Out(), "both teams' last players out on one tick");
            CollectionAssert.AreEqual(new[] { TeamA, TeamB }, l.LastTied);
            m.ToNextRound();

            m.Fight(TeamA, TeamB);
            m.Out(TeamB);
            Assert.AreEqual(TeamB, l.MatchWinner);
        }

        [Test]
        public void Teams_ScoreSurvivesMembersLeavingAndJoining() {
            var m = new Match(Settings(RoundWinRule.FirstTo, 2), 2, (1, TeamA), (2, TeamA), (3, TeamB));
            RoundLedger l = m.Ledger;
            m.Fight(TeamA, TeamB);
            m.Out(TeamA);
            Assert.AreEqual(1, l.WinsOf(TeamA));

            l.RemovePlayer(1);
            l.RemovePlayer(2);
            Assert.IsTrue(l.TryGetScore(TeamA, out RoundScore a));
            Assert.AreEqual(1, a.wins, "the team keeps its win with nobody on it");
            Assert.IsFalse(a.present);

            l.AddPlayer(1, TeamA); // a new connection reusing id 1
            l.TryGetScore(TeamA, out a);
            Assert.AreEqual(1, a.wins, "a team's score is the team's, whoever plays for it");
            Assert.IsTrue(a.present);
        }

        [Test]
        public void Teams_OneTeamEmptyIsUncontestedUntilSomeoneJoinsIt() {
            var m = new Match(Settings(), 2, (1, TeamA), (2, TeamA));
            RoundLedger l = m.Ledger;
            Assert.AreEqual(1, l.PresentSideCount, "team B has nobody");
            m.Fight(TeamA);
            Assert.IsFalse(l.Contested);
            for (int i = 0; i < 20; i++)
                Assert.AreEqual(RoundEvent.None, m.Out(TeamA), "one team alone never wins a round");
            Assert.AreEqual(0, l.WinsOf(TeamA));

            l.AddPlayer(3, TeamB);
            Assert.AreEqual(RoundEvent.RoundRestarted, m.Out(TeamA));
            Assert.AreEqual(RoundPhase.Countdown, l.Phase);
            Assert.AreEqual(1, l.Round, "the same round, now with a countdown");
            m.Fight(TeamA, TeamB);
            Assert.IsTrue(l.Contested);
        }

        [Test]
        public void Teams_APlayerWithoutATeamIsNoSide() {
            var m = new Match(Settings(), 3, (1, TeamA), (2, LobbyRules.NoTeam));
            Assert.AreEqual(3, m.Ledger.Scores.Count, "three teams, three entries, even empty ones");
            Assert.AreEqual(1, m.Ledger.PresentSideCount);
            Assert.AreEqual(RoundLedger.NoSide, m.Ledger.SideOf(2, LobbyRules.NoTeam));
        }

        ///// Lone players, leavers, late joiners /////

        [Test]
        public void SinglePlayerAtRoundStart_PlaysOnUntilSomeoneElseArrives() {
            var m = new Match(Settings(), 0, (1, LobbyRules.NoTeam));
            RoundLedger l = m.Ledger;
            m.Fight(1);
            Assert.IsFalse(l.Contested);
            for (int i = 0; i < 20; i++)
                Assert.AreEqual(RoundEvent.None, m.Out(1), "alone: no winner, no end");

            Assert.AreEqual(RoundEvent.RoundRestarted, m.Out(), "the lone player is out of stocks: back to the countdown");
            Assert.AreEqual(0, l.WinsOf(1));
            m.Fight(1);

            l.AddPlayer(2, LobbyRules.NoTeam); // joined, but a spectator in the stock ledger
            Assert.AreEqual(RoundEvent.RoundRestarted, m.Out(1), "a second player: a proper round, with a countdown");
            m.Fight(1, 2);
            Assert.IsTrue(l.Contested);
            Assert.AreEqual(RoundEvent.RoundWon, m.Out(2));
        }

        [Test]
        public void EmptyMatch_WaitsForPlayers() {
            var m = new Match(Settings(), 0);
            RoundLedger l = m.Ledger;
            m.Fight();
            for (int i = 0; i < 20; i++)
                Assert.AreEqual(RoundEvent.None, m.Out(), "nobody has joined yet: not abandoned, just waiting");
            l.AddPlayer(1, LobbyRules.NoTeam);
            Assert.AreEqual(RoundEvent.None, m.Out(1));
            l.AddPlayer(2, LobbyRules.NoTeam);
            Assert.AreEqual(RoundEvent.RoundRestarted, m.Out(1));
        }

        [Test]
        public void Leaver_LosesTheRoundKeepsTheirWinsAndCannotWinTheMatch() {
            var m = new Match(Settings(RoundWinRule.FirstTo, 2), 0,
                (1, LobbyRules.NoTeam), (2, LobbyRules.NoTeam), (3, LobbyRules.NoTeam));
            RoundLedger l = m.Ledger;
            m.Fight(1, 2, 3); m.Out(1);
            m.ToNextRound();
            m.Fight(1, 2, 3);

            // Player 1 leaves mid-round: the stock ledger eliminates them.
            l.RemovePlayer(1);
            Assert.AreEqual(RoundEvent.None, m.Out(2, 3));
            Assert.IsTrue(l.TryGetScore(1, out RoundScore s1));
            Assert.AreEqual(1, s1.wins, "the leaver's wins stay on the board");
            Assert.IsFalse(s1.present);
            Assert.AreEqual(RoundEvent.RoundWon, m.Out(2));
            m.ToNextRound();

            m.Fight(2, 3); m.Out(2);
            Assert.AreEqual(2, l.MatchWinner);

            // A new connection reusing id 1 is someone else.
            l.AddPlayer(1, LobbyRules.NoTeam);
            Assert.AreEqual(0, l.WinsOf(1), "a reused id starts from zero");
        }

        [Test]
        public void Leaver_InAOneOnOneHandsTheRoundToTheOther() {
            var m = new Match(Settings(), 0, (1, LobbyRules.NoTeam), (2, LobbyRules.NoTeam));
            RoundLedger l = m.Ledger;
            m.Fight(1, 2);
            l.RemovePlayer(2);
            Assert.AreEqual(RoundEvent.RoundWon, m.Out(1));
            Assert.AreEqual(1, l.LastWinner);
            m.ToNextRound();
            m.Fight(1);
            Assert.IsFalse(l.Contested, "alone in the next round: it waits for an opponent");
            Assert.AreEqual(RoundEvent.None, m.Out(1));
        }

        [Test]
        public void LateJoiner_GetsAScoreAndCanWin() {
            var m = new Match(Settings(RoundWinRule.FirstTo, 1), 0, (1, LobbyRules.NoTeam), (2, LobbyRules.NoTeam));
            RoundLedger l = m.Ledger;
            m.Fight(1, 2);
            l.AddPlayer(3, LobbyRules.NoTeam);
            Assert.IsTrue(l.TryGetScore(3, out RoundScore s3));
            Assert.AreEqual(0, s3.wins);
            Assert.IsTrue(s3.present);
            Assert.AreEqual(RoundEvent.None, m.Out(1, 2, 3), "a joiner while the round is still open plays it");
            Assert.AreEqual(RoundEvent.RoundWon, m.Out(3));
            Assert.AreEqual(3, l.MatchWinner);
        }

        [Test]
        public void EveryoneLeaving_AbandonsTheMatchInAnyPhase() {
            foreach (RoundPhase leaveIn in new[] { RoundPhase.Countdown, RoundPhase.Fighting, RoundPhase.RoundOver, RoundPhase.Intermission }) {
                var m = new Match(Settings(), 2, (1, TeamA), (2, TeamB));
                RoundLedger l = m.Ledger;
                if (leaveIn != RoundPhase.Countdown) m.Fight(TeamA, TeamB);
                if (leaveIn == RoundPhase.RoundOver || leaveIn == RoundPhase.Intermission) m.Out(TeamB);
                if (leaveIn == RoundPhase.Intermission) Assert.AreEqual(RoundEvent.NextRound, m.Next());
                Assert.AreEqual(leaveIn, l.Phase);

                l.RemovePlayer(1);
                l.RemovePlayer(2);
                Assert.AreEqual(RoundEvent.MatchAbandoned, m.Out(), $"everyone left during {leaveIn}");
                Assert.AreEqual(RoundPhase.MatchOver, l.Phase);
                Assert.AreEqual(RoundOutcome.Abandoned, l.LastOutcome);
                Assert.AreEqual(RoundLedger.NoSide, l.MatchWinner);
                Assert.AreEqual(RoundEvent.ResultsOver, m.Next(), "then back to the lobby (or a restart) as usual");
            }
        }

        [Test]
        public void StartMatch_ClearsTheLastMatchAndStopEndsIt() {
            var m = new Match(Settings(RoundWinRule.FirstTo, 1), 0, (1, LobbyRules.NoTeam), (2, LobbyRules.NoTeam));
            RoundLedger l = m.Ledger;
            m.Fight(1, 2); m.Out(1);
            Assert.AreEqual(1, l.MatchWinner);

            l.StartMatch(Settings(), 0, m.Tick);
            Assert.AreEqual(RoundPhase.Countdown, l.Phase);
            Assert.AreEqual(1, l.Round);
            Assert.AreEqual(0, l.Scores.Count, "the server adds whoever is connected");
            Assert.AreEqual(RoundLedger.NoSide, l.MatchWinner);
            Assert.AreEqual(RoundOutcome.None, l.LastOutcome);

            l.Stop();
            Assert.AreEqual(RoundPhase.None, l.Phase);
            Assert.AreEqual(RoundEvent.None, m.Step());
            l.AddPlayer(5, LobbyRules.NoTeam);
            Assert.AreEqual(0, l.Scores.Count, "no match, nothing recorded");
        }

        [Test]
        public void StockLedger_FeedsTheAliveSides() {
            // The way the server will wire it: the stock ledger says who is alive, the round
            // ledger what that means.
            var stocks = new StockLedger();
            stocks.Reset(1);
            stocks.Join(1, TeamA); stocks.Join(2, TeamA); stocks.Join(3, TeamB);
            var rounds = new RoundLedger();
            RoundSettings s = Settings(); s.countdownTicks = 0;
            rounds.StartMatch(s, 2, 1);
            foreach (MatchPlayer p in stocks.Players) rounds.AddPlayer(p.clientId, p.team);

            var alive = new List<int>();
            stocks.GetAliveTeams(alive);
            Assert.AreEqual(RoundEvent.FightStarted, rounds.Update(1, alive));
            stocks.RingOut(3);
            stocks.GetAliveTeams(alive);
            Assert.AreEqual(RoundEvent.RoundWon, rounds.Update(2, alive));
            Assert.AreEqual(TeamA, rounds.LastWinner);
        }

        ///// Next map /////

        [Test]
        public void NextMap_SpecificRepeatsOrRepicksAndRandomAndPoolUseThePicker() {
            var asked = new List<(MapMode mode, string previous)>();
            string Pick(MapMode mode, string previous) {
                asked.Add((mode, previous));
                return mode == MapMode.Pool ? "PoolMap" : "RandomMap";
            }
            RoundSettings repeat = Settings();
            RoundSettings repick = Settings(); repick.mapPolicy = RoundMapPolicy.AlwaysRepick;

            Assert.AreEqual("Map1", RoundRules.NextMap(repeat, MapMode.Specific, "Map1", "Map1", Pick));
            Assert.IsEmpty(asked, "a repeated specific map asks no picker");
            Assert.AreEqual("RandomMap", RoundRules.NextMap(repick, MapMode.Specific, "Map1", "Map1", Pick));
            Assert.AreEqual((MapMode.Random, "Map1"), asked[0], "re-picking a specific map picks as Random, never the map just played");
            Assert.AreEqual("RandomMap", RoundRules.NextMap(repeat, MapMode.Random, "Map1", "Map2", Pick));
            Assert.AreEqual((MapMode.Random, "Map2"), asked[1]);
            Assert.AreEqual("PoolMap", RoundRules.NextMap(repeat, MapMode.Pool, "Map1", "Map2", Pick));
            Assert.AreEqual((MapMode.Pool, "Map2"), asked[2]);

            Assert.AreEqual("Map2", RoundRules.NextMap(repeat, MapMode.Random, "Map1", "Map2", (m, p) => null),
                "nothing to pick: stay on the map just played");
            Assert.AreEqual("Map1", RoundRules.NextMap(repeat, MapMode.Random, "Map1", null, null),
                "no picker and no last map: the specific map");
            Assert.AreEqual("Map2", RoundRules.NextMap(repeat, MapMode.Specific, "", "Map2", Pick),
                "no specific map set: the last one");
        }

        ///// Lobby settings /////

        [Test]
        public void LobbySettings_RoundFieldsDefaultWhenUnsetAndClampWhenOutOfRange() {
            LobbySettings unset = new LobbySettings { map = "Map1" }.Sanitized();
            Assert.AreEqual(StockLedger.DefaultStartingStocks, unset.stocks, "settings built field by field get the default stocks");
            Assert.AreEqual(RoundSettings.DefaultRounds, unset.rounds);
            Assert.AreEqual(RoundWinRule.FirstTo, unset.roundWinRule);
            Assert.AreEqual(RoundTieRule.Draw, unset.roundTieRule);
            Assert.AreEqual(RoundMapPolicy.RepeatSpecific, unset.roundMapPolicy);

            LobbySettings wild = new LobbySettings {
                stocks = 500, rounds = 1000,
                roundWinRule = (RoundWinRule)9, roundTieRule = (RoundTieRule)9, roundMapPolicy = (RoundMapPolicy)9,
            }.Sanitized();
            Assert.AreEqual(StockLedger.MaxStartingStocks, wild.stocks);
            Assert.AreEqual(RoundSettings.MaxRounds, wild.rounds);
            Assert.AreEqual(RoundWinRule.FirstTo, wild.roundWinRule);
            Assert.AreEqual(RoundTieRule.Draw, wild.roundTieRule);
            Assert.AreEqual(RoundMapPolicy.RepeatSpecific, wild.roundMapPolicy);

            Assert.AreEqual(StockLedger.DefaultStartingStocks, LobbySettings.Default("Map1").stocks);
            Assert.AreEqual(RoundSettings.DefaultRounds, LobbySettings.Default("Map1").rounds);
        }

        [Test]
        public void FromLobby_TakesTheRulesFromTheLobbyAndThePhaseLengthsFromTheTickRate() {
            LobbySettings lobby = new LobbySettings {
                stocks = 5, rounds = 3,
                roundWinRule = RoundWinRule.BestOf, roundTieRule = RoundTieRule.Replay, roundMapPolicy = RoundMapPolicy.AlwaysRepick,
            };
            RoundSettings s = RoundSettings.FromLobby(lobby, 60);
            Assert.AreEqual(5, s.stocks);
            Assert.AreEqual(3, s.rounds);
            Assert.AreEqual(RoundWinRule.BestOf, s.winRule);
            Assert.AreEqual(RoundTieRule.Replay, s.tieRule);
            Assert.AreEqual(RoundMapPolicy.AlwaysRepick, s.mapPolicy);
            Assert.AreEqual(RoundSettings.Default(60).countdownTicks, s.countdownTicks);
            Assert.AreEqual(180u, s.countdownTicks, "3 s at 60 Hz");
            Assert.AreEqual(240u, s.roundOverTicks, "4 s at 60 Hz");

            RoundSettings defaults = RoundSettings.FromLobby(default, 60);
            Assert.AreEqual(StockLedger.DefaultStartingStocks, defaults.stocks);
            Assert.AreEqual(RoundSettings.DefaultRounds, defaults.rounds);
            Assert.AreEqual(RoundWinRule.FirstTo, defaults.winRule);
        }
    }
}
