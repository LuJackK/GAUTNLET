using System.Collections.Generic;
using System.Linq;
using System.Net;
using Fragsurf.Movement;
using GAUNTLET.Networking;
using NUnit.Framework;
using UnityEngine;

namespace Fragsurf.ReplayHarness {

    /// <summary>
    /// Pure session, auth, lobby, map-picker, blast-zone, stock, and round rule tests.
    /// </summary>
    public class SessionRulesTests {
        private TestHarness _h;

        [SetUp]
        public void SetUp() {
            _h = new TestHarness();
            BlastZone.InvalidateFittedForTests();
        }

        [TearDown]
        public void TearDown() {
            _h.DisposeImmediate();
            BlastZone.InvalidateFittedForTests();
        }

        ///// Auth & Dedicated Server CLI /////

        [Test]
        public void JoinCheckAndRateLimiter_EnforceProtocolBuildPasswordLimitAndBudget() {
            JoinPolicy policy = new JoinPolicy {
                serverBuild = "abc1234",
                serverProtocol = NetProtocol.Version,
                password = "secret",
                rejectEditorClients = true,
                maxPlayers = 2
            };

            Assert.AreEqual(JoinRejection.None, JoinCheck.Evaluate(policy, "abc1234", NetProtocol.Version, "secret", 1));
            Assert.AreEqual(JoinRejection.Protocol, JoinCheck.Evaluate(policy, "abc1234", NetProtocol.Version + 1, "secret", 0));
            Assert.AreEqual(JoinRejection.Build, JoinCheck.Evaluate(policy, "def5678", NetProtocol.Version, "secret", 0));
            Assert.AreEqual(JoinRejection.EditorClient, JoinCheck.Evaluate(policy, "editor", NetProtocol.Version, "secret", 0));
            Assert.AreEqual(JoinRejection.Password, JoinCheck.Evaluate(policy, "abc1234", NetProtocol.Version, "wrong", 0));
            Assert.AreEqual(JoinRejection.Full, JoinCheck.Evaluate(policy, "abc1234", NetProtocol.Version, "secret", 2));

            policy.rejectEditorClients = false;
            Assert.AreEqual(JoinRejection.None, JoinCheck.Evaluate(policy, "editor", NetProtocol.Version, "secret", 0));
            policy.serverBuild = "editor";
            Assert.AreEqual(JoinRejection.None, JoinCheck.Evaluate(policy, "def5678", NetProtocol.Version, "secret", 0));
            StringAssert.Contains("abc1234", JoinCheck.Describe(JoinRejection.Build, "abc1234", "def5678", 1, 1, false));

            var limiter = new ConnectionRateLimiter();
            for (int i = 0; i < 5; i++) Assert.IsTrue(limiter.TryAcquire("203.0.113.5", i * 0.5));
            Assert.IsFalse(limiter.TryAcquire("203.0.113.5", 3.0));
            Assert.IsTrue(limiter.TryAcquire("198.51.100.7", 3.0), "separate per-address budget");
            Assert.IsTrue(limiter.TryAcquire("203.0.113.5", 10.0), "window expires");
        }

        [Test]
        public void DedicatedServerOptionsAndPolicies_ParseFlagsAndRejectInvalidCombos() {
            Assert.IsFalse(DedicatedServerOptions.Parse(new[] { "game.exe", "-port", "9000" }, serverBuild: false).Enabled);
            Assert.IsTrue(DedicatedServerOptions.Parse(new[] { "server.x86_64" }, serverBuild: true).Enabled);

            DedicatedServerOptions full = DedicatedServerOptions.Parse(new[] {
                "-server", "-port", "9000", "-name", "Friday", "-maxplayers", "16", "-teams", "2",
                "-stocks", "5", "-bestof", "5", "-mappool", "Map1,Map2", "-lan", "-password", "arg",
                "-allowmismatch", "-diagnostics", "-lobby"
            }, false, "env");
            Assert.IsNull(full.Error);
            Assert.AreEqual((ushort)9000, full.Port);
            Assert.AreEqual("arg", full.Password, "CLI password wins over env");
            Assert.IsTrue(full.Advertise && full.AllowMismatch && full.Diagnostics && full.LobbyMode);
            LobbySettings rules = full.ToLobbySettings();
            Assert.AreEqual(16, rules.maxPlayers);
            Assert.AreEqual(2, rules.teamCount);
            Assert.AreEqual(5, rules.stocks);
            Assert.AreEqual(5, rules.rounds);
            Assert.AreEqual(RoundWinRule.BestOf, rules.roundWinRule);
            Assert.AreEqual(MapMode.Pool, rules.mapMode);
            CollectionAssert.AreEqual(new[] { "Map1", "Map2" }, rules.mapPool);

            // Internet defaults & env password.
            DedicatedServerOptions plain = DedicatedServerOptions.Parse(new[] { "-server" }, false, "fromenv");
            Assert.IsFalse(plain.Advertise || plain.LobbyMode || plain.Diagnostics);
            Assert.AreEqual("fromenv", plain.Password);
            Assert.IsFalse(DedicatedServerOptions.Parse(new[] { "-server", "-lan", "-nodiscovery" }, false).Advertise);

            // Invalid combinations & out-of-range values fail.
            Assert.IsNotNull(DedicatedServerOptions.Parse(new[] { "-server", "-port", "70000" }, false).Error);
            Assert.IsNotNull(DedicatedServerOptions.Parse(new[] { "-server", "-maxplayers", "33" }, false).Error);
            Assert.IsNotNull(DedicatedServerOptions.Parse(new[] { "-server", "-teams", "1" }, false).Error);
            Assert.IsNotNull(DedicatedServerOptions.Parse(new[] { "-server", "-rounds", "3", "-bestof", "5" }, false).Error);
            Assert.IsNotNull(DedicatedServerOptions.Parse(new[] { "-server", "-map", "random", "-mappool", "Map1,Map2" }, false).Error);

            // Diagnostics policy & address parsing.
            Assert.IsTrue(DiagnosticsPolicy.IsAllowed(new[] { "game.exe" }, false));
            Assert.IsFalse(DiagnosticsPolicy.IsAllowed(new[] { "game.exe", "-server" }, false));
            Assert.IsTrue(DiagnosticsPolicy.IsAllowed(new[] { "game.exe", "-server", "-diagnostics" }, false));
            GameSession.ParseAddress("play.example.test:7771", out string host, out ushort? port);
            Assert.AreEqual("play.example.test", host);
            Assert.AreEqual((ushort)7771, port);
            Assert.AreEqual(IPAddress.Parse("192.0.2.4"), GameSession.PickAddress(new[] { IPAddress.IPv6Loopback, IPAddress.Parse("192.0.2.4") }));
        }

        ///// Lobby, Colours & Map Picker /////

        [Test]
        public void LobbyRosterAndRules_ManageSlotsTeamsOwnershipAndSanitization() {
            var roster = new LobbyRoster();
            Assert.AreEqual(0, roster.Add(10, "A", false, 0).slot);
            Assert.AreEqual(1, roster.Add(11, "B", false, 0).slot);
            Assert.AreEqual(2, roster.Add(12, "C", false, 0).slot);
            roster.Remove(11);
            Assert.AreEqual(1, roster.Add(13, "D", false, 0).slot, "reuses lowest free slot");

            // Ownership follows join order on dedicated server, or player host when present.
            Assert.IsTrue(roster.UpdateOwner(true));
            Assert.AreEqual(10, roster.OwnerId);
            roster.Remove(10);
            roster.UpdateOwner(true);
            Assert.AreEqual(12, roster.OwnerId, "next by join order, not slot");
            roster.SetHost(13, true);
            roster.UpdateOwner(true);
            Assert.AreEqual(13, roster.OwnerId, "player host takes ownership");
            roster.UpdateOwner(false);
            Assert.AreEqual(-1, roster.OwnerId, "no owner outside lobby mode");

            // Team balancing and team-count switches (clients 12 and 13 remain).
            roster.ApplyTeamCount(2);
            Assert.AreEqual(2, roster.CountOnTeam(0) + roster.CountOnTeam(1));
            Assert.IsTrue(roster.TryGet(12, out LobbyPlayer p12));
            Assert.IsTrue(roster.SetTeam(12, 1 - p12.team, 2));
            Assert.IsFalse(roster.SetTeam(12, 2, 2));
            roster.ApplyTeamCount(0);
            Assert.IsTrue(roster.Players.All(p => p.team == LobbyRules.NoTeam));

            // Owner-only requests, name sanitization, and settings clamping.
            Assert.IsFalse(LobbyRequests.OwnerOnly(LobbyRequestKind.SetTeam));
            Assert.IsTrue(LobbyRequests.OwnerOnly(LobbyRequestKind.SetSettings) && LobbyRequests.OwnerOnly(LobbyRequestKind.StartMatch));
            Assert.AreEqual("fallback", LobbyRules.CleanName("<>\n", "fallback"));
            Assert.AreEqual(LobbyRules.MaxPlayersLimit, new LobbySettings { maxPlayers = 500 }.Sanitized().maxPlayers);
            Assert.IsFalse(LobbyRules.IsPlayableMap(LobbyRules.HubSceneName, null));
        }

        [Test]
        public void MapPickerAndRoundRules_ExcludeNonMapsAvoidRepeatsAndRespectMode() {
            string[] buildMaps = { "Map1", "Map2", "Map3" };
            bool InBuild(string s) => buildMaps.Contains(s) || s == LobbyRules.HubSceneName || s == LobbyRules.TutorialSceneName;

            Assert.IsTrue(LobbyRules.IsRandomCandidate("Map1", "Assets/Scenes/Maps/Map1.unity", InBuild));
            Assert.IsFalse(LobbyRules.IsRandomCandidate("Tutorial", "Assets/Scenes/Maps/Tutorial.unity", InBuild));
            Assert.IsFalse(LobbyRules.IsRandomCandidate("LobbyHub", "Assets/Scenes/Maps/LobbyHub.unity", InBuild));
            Assert.IsFalse(LobbyRules.IsRandomCandidate("TestLevel1", "Assets/Scenes/Dev/TestLevel1.unity", null));

            CollectionAssert.AreEqual(new[] { "Map3", "Map1" },
                MapPicker.Candidates(new LobbySettings { mapMode = MapMode.Pool, mapPool = new[] { "Map3", "Map1", "Missing" } }, buildMaps, InBuild));

            var picker = new MapPicker(seed: 42);
            string prev = "Map1";
            for (int i = 0; i < 60; i++) {
                string next = picker.Pick(buildMaps, prev);
                Assert.AreNotEqual(prev, next);
                prev = next;
            }
            Assert.AreEqual("Map1", picker.Pick(new[] { "Map1" }, "Map1"), "single map falls back to itself");

            var repeat = new RoundSettings { mapPolicy = RoundMapPolicy.RepeatSpecific };
            var repick = new RoundSettings { mapPolicy = RoundMapPolicy.AlwaysRepick };
            Assert.AreEqual("Map1", RoundRules.NextMap(repeat, MapMode.Specific, "Map1", "Map1", (m, p) => "Other"));
            Assert.AreEqual("Other", RoundRules.NextMap(repick, MapMode.Specific, "Map1", "Map1", (m, p) => "Other"));
            Assert.AreEqual("PoolPick", RoundRules.NextMap(repeat, MapMode.Pool, "Map1", "Map2", (m, p) => m == MapMode.Pool ? "PoolPick" : "Other"));
        }

        ///// Blast Zone, Stocks & Rounds /////

        [Test]
        public void BlastZone_FitsStaticSolidGeometryAndAllowsAuthoredOverride() {
            Assert.IsFalse(BlastZone.IsOut(new Vector3(0f, -10000f, 0f)), "empty scene rings nobody out");
            BlastZone.InvalidateFittedForTests();

            _h.Box("Floor", new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            _h.Box("FarTrigger", new Vector3(500f, 0f, 0f), Vector3.one, trigger: true);
            GameObject crate = _h.Box("Crate", new Vector3(500f, 0f, 0f), Vector3.one);
            crate.AddComponent<Rigidbody>();
            Physics.SyncTransforms();

            Assert.IsTrue(BlastZone.TryGetActive(out _, out bool authored));
            Assert.IsFalse(authored);
            Assert.IsFalse(BlastZone.IsOut(new Vector3(0f, 1f, 0f)));
            Assert.IsTrue(BlastZone.IsOut(new Vector3(25f, -12f, 0f)), "below fitted margin");
            Assert.IsTrue(BlastZone.IsOut(new Vector3(20f + BlastZone.DefaultSideMargin + 1f, 1f, 0f)), "far trigger ignored");

            // Authored zone overrides fitted zone; multiple authored zones union their safe area.
            var z1 = _h.Track(new GameObject("Zone1")).AddComponent<BlastZone>();
            z1.size = new Vector3(44f, 20f, 44f);
            Assert.IsTrue(BlastZone.IsOut(new Vector3(25f, 1f, 0f)));
            var z2 = _h.Track(new GameObject("Zone2")).AddComponent<BlastZone>();
            z2.transform.position = new Vector3(30f, 0f, 0f);
            z2.size = new Vector3(20f, 20f, 20f);
            Assert.IsFalse(BlastZone.IsOut(new Vector3(25f, 1f, 0f)));
        }

        [Test]
        public void StockLedger_TracksRingOutsEliminationsDisconnectsSpectatorsAndTeams() {
            var ledger = new StockLedger();
            ledger.Reset(2);
            ledger.Join(1, 0);
            ledger.Join(2, 1);
            ledger.Join(3, 1);
            Assert.IsTrue(ledger.JoinOpen);

            Assert.AreEqual(RingOutResult.LostStock, ledger.RingOut(1));
            Assert.IsFalse(ledger.JoinOpen, "first stock lost closes late join");
            MatchPlayer late = ledger.Join(4, 0);
            Assert.IsTrue(late.spectator && !late.Alive);

            Assert.AreEqual(RingOutResult.Eliminated, ledger.RingOut(1));
            Assert.AreEqual(RingOutResult.NotCounted, ledger.RingOut(1));
            Assert.IsTrue(ledger.Disconnect(2));
            Assert.IsTrue(ledger.TryGet(2, out MatchPlayer p2) && p2.reason == EliminationReason.Disconnected);

            var aliveTeams = new List<int>();
            ledger.GetAliveTeams(aliveTeams);
            CollectionAssert.AreEqual(new[] { 1 }, aliveTeams);

            // Reset brings everyone back cleanly.
            ledger.Reset(3);
            ledger.Join(1, 0);
            ledger.Join(4, 1);
            Assert.AreEqual(2, ledger.AliveCount);
            Assert.IsTrue(ledger.Players.All(p => p.stocks == 3 && !p.spectator && !p.eliminated));
        }

        [Test]
        public void RoundLedger_DrivesPhasesScoringDrawsBestOfUncontestedAndStockBridge() {
            RoundSettings MakeSettings(RoundWinRule rule, int rounds, RoundTieRule tie = RoundTieRule.Draw) => new RoundSettings {
                winRule = rule, rounds = rounds, stocks = 1, tieRule = tie,
                countdownTicks = 2, roundOverTicks = 2, resultsTicks = 2
            };

            // 1) StockLedger -> RoundLedger team bridge + same-tick draw + FirstTo match win.
            var stocks = new StockLedger();
            stocks.Reset(1);
            stocks.Join(1, 0); stocks.Join(2, 1);
            var rounds = new RoundLedger();
            rounds.StartMatch(MakeSettings(RoundWinRule.FirstTo, 2), teamCount: 2, tick: 1);
            rounds.AddPlayer(1, 0); rounds.AddPlayer(2, 1);

            var alive = new List<int>();
            uint tick = 1;
            RoundEvent Step() { stocks.GetAliveTeams(alive); return rounds.Update(tick++, alive); }
            RoundEvent Next() { RoundEvent e = RoundEvent.None; for (int i = 0; i < 20 && e == RoundEvent.None; i++) e = Step(); return e; }

            Assert.AreEqual(RoundEvent.FightStarted, Next());
            stocks.RingOut(2);
            Assert.AreEqual(RoundEvent.RoundWon, Step());
            Assert.AreEqual(0, rounds.LastWinner);
            Assert.AreEqual(RoundEvent.NextRound, Next());
            Assert.IsTrue(rounds.BeginCountdown(tick));

            // Same-tick mutual ring-out draws without awarding a win.
            stocks.Reset(1); stocks.Join(1, 0); stocks.Join(2, 1);
            Assert.AreEqual(RoundEvent.FightStarted, Next());
            stocks.RingOut(1); stocks.RingOut(2);
            Assert.AreEqual(RoundEvent.RoundDrawn, Step());
            Assert.AreEqual(1, rounds.WinsOf(0));
            Assert.AreEqual(RoundEvent.NextRound, Next());
            Assert.IsTrue(rounds.BeginCountdown(tick));

            // Second win for team 0 ends the match.
            stocks.Reset(1); stocks.Join(1, 0); stocks.Join(2, 1);
            Assert.AreEqual(RoundEvent.FightStarted, Next());
            stocks.RingOut(2);
            Assert.AreEqual(RoundEvent.RoundWon, Step());
            Assert.AreEqual(0, rounds.MatchWinner);
            Assert.AreEqual(RoundEvent.MatchWon, Next());
            Assert.AreEqual(RoundEvent.ResultsOver, Next());

            // 2) BestOf 3 sudden death on tied score + everyone leaving abandons.
            var bo3 = new RoundLedger();
            bo3.StartMatch(MakeSettings(RoundWinRule.BestOf, 3), teamCount: 0, tick: 1);
            bo3.AddPlayer(1, LobbyRules.NoTeam); bo3.AddPlayer(2, LobbyRules.NoTeam);
            uint t = 1;
            RoundEvent StepBo3(params int[] sides) => bo3.Update(t++, sides);
            RoundEvent NextBo3(params int[] sides) { RoundEvent e = RoundEvent.None; for (int i = 0; i < 20 && e == RoundEvent.None; i++) e = StepBo3(sides); return e; }

            Assert.AreEqual(RoundEvent.FightStarted, NextBo3(1, 2));
            StepBo3(1); NextBo3(1); bo3.BeginCountdown(t); // 1-0
            Assert.AreEqual(RoundEvent.FightStarted, NextBo3(1, 2));
            StepBo3(2); NextBo3(2); bo3.BeginCountdown(t); // 1-1
            Assert.AreEqual(RoundEvent.FightStarted, NextBo3(1, 2));
            Assert.AreEqual(RoundEvent.RoundDrawn, StepBo3()); // 1-1 after 3 -> sudden death
            Assert.AreEqual(RoundLedger.NoSide, bo3.MatchWinner);
            Assert.AreEqual(RoundEvent.NextRound, NextBo3());
            bo3.BeginCountdown(t);
            Assert.AreEqual(RoundEvent.FightStarted, NextBo3(1, 2));
            StepBo3(2);
            Assert.AreEqual(2, bo3.MatchWinner, "sudden death winner");

            // 3) Lone player is uncontested until a second side arrives; everyone leaving abandons.
            var solo = new RoundLedger();
            solo.StartMatch(MakeSettings(RoundWinRule.FirstTo, 2), teamCount: 0, tick: 1);
            solo.AddPlayer(1, LobbyRules.NoTeam);
            t = 1;
            while (solo.Phase == RoundPhase.Countdown) solo.Update(t++, new[] { 1 });
            Assert.IsFalse(solo.Contested);
            Assert.AreEqual(RoundEvent.None, solo.Update(t++, new[] { 1 }));
            solo.AddPlayer(2, LobbyRules.NoTeam);
            Assert.AreEqual(RoundEvent.RoundRestarted, solo.Update(t++, new[] { 1 }), "second player triggers fresh countdown");
            solo.RemovePlayer(1);
            solo.RemovePlayer(2);
            Assert.AreEqual(RoundEvent.MatchAbandoned, solo.Update(t++, new int[0]));
        }
    }
}
