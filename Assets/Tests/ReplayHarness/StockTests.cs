using System.Collections;
using System.Collections.Generic;
using System.Linq;
using FishNet.Managing;
using Fragsurf.Movement;
using GAUNTLET.Networking;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Fragsurf.ReplayHarness {
    // Stocks and elimination (StockLedger, MatchState): a ring-out costs a stock, the last one
    // eliminates, leaving eliminates, a late joiner watches, a reset brings everyone back. The
    // play-mode test rings a hosted player out of the gym until they are out of the round.
    public class StockTests {
        private const int TeamA = 0;
        private const int TeamB = 1;

        ///// The ledger /////

        [Test]
        public void RingOut_CostsAStockAndTheLastOneEliminates() {
            var ledger = new StockLedger();
            ledger.Reset(3);
            ledger.Join(1, LobbyRules.NoTeam);
            ledger.Join(2, LobbyRules.NoTeam);
            Assert.AreEqual(2, ledger.AliveCount);

            Assert.AreEqual(RingOutResult.LostStock, ledger.RingOut(1));
            Assert.IsTrue(ledger.TryGet(1, out MatchPlayer p));
            Assert.AreEqual(2, p.stocks);
            Assert.IsTrue(p.Alive);
            Assert.AreEqual(RingOutResult.LostStock, ledger.RingOut(1));
            Assert.AreEqual(RingOutResult.Eliminated, ledger.RingOut(1));

            ledger.TryGet(1, out p);
            Assert.AreEqual(0, p.stocks);
            Assert.IsTrue(p.eliminated);
            Assert.IsFalse(p.Alive);
            Assert.AreEqual(EliminationReason.OutOfStocks, p.reason);
            Assert.AreEqual(1, p.eliminationOrder, "first player out");
            Assert.AreEqual(1, ledger.AliveCount);
            Assert.AreEqual(RingOutResult.NotCounted, ledger.RingOut(1), "an eliminated player has nothing left to lose");
            ledger.TryGet(2, out p);
            Assert.AreEqual(3, p.stocks, "the other player is untouched");
        }

        [Test]
        public void Stocks_AreConfigurableAndKeptInRange() {
            var ledger = new StockLedger();
            ledger.Reset(1);
            ledger.Join(7, LobbyRules.NoTeam);
            Assert.AreEqual(RingOutResult.Eliminated, ledger.RingOut(7), "one stock: the first ring-out is the last");

            ledger.Reset(0);
            Assert.AreEqual(1, ledger.StartingStocks, "a round has at least one stock");
            ledger.Reset(1000);
            Assert.AreEqual(StockLedger.MaxStartingStocks, ledger.StartingStocks);
        }

        [Test]
        public void Disconnect_EliminatesAPlayerStillInTheRound() {
            var ledger = new StockLedger();
            ledger.Reset(3);
            ledger.Join(1, TeamA);
            ledger.Join(2, TeamB);
            ledger.Join(3, TeamB);

            Assert.IsTrue(ledger.Disconnect(2));
            Assert.IsTrue(ledger.TryGet(2, out MatchPlayer p), "the leaver's record stays for the round");
            Assert.IsTrue(p.eliminated);
            Assert.AreEqual(EliminationReason.Disconnected, p.reason);
            Assert.AreEqual(1, p.eliminationOrder);
            Assert.AreEqual(2, ledger.AliveCount);
            Assert.IsFalse(ledger.Disconnect(2), "already out");

            ledger.RingOut(3); ledger.RingOut(3); ledger.RingOut(3);
            Assert.IsFalse(ledger.Disconnect(3), "leaving after elimination changes nothing");
            ledger.TryGet(3, out p);
            Assert.AreEqual(EliminationReason.OutOfStocks, p.reason);
            Assert.AreEqual(2, p.eliminationOrder);
            Assert.IsFalse(ledger.Disconnect(99), "not in the round");
        }

        [Test]
        public void LateJoiner_PlaysWhileNobodyHasLostAStockThenSpectates() {
            var ledger = new StockLedger();
            ledger.Reset(3);
            ledger.Join(1, LobbyRules.NoTeam);
            Assert.IsTrue(ledger.JoinOpen);

            MatchPlayer early = ledger.Join(2, LobbyRules.NoTeam);
            Assert.IsTrue(early.Alive, "joining before the first stock is lost still plays");
            Assert.AreEqual(3, early.stocks);

            ledger.RingOut(1);
            Assert.IsFalse(ledger.JoinOpen, "the first stock lost closes the round");

            MatchPlayer late = ledger.Join(3, LobbyRules.NoTeam);
            Assert.IsTrue(late.spectator);
            Assert.IsFalse(late.Alive);
            Assert.IsFalse(late.eliminated, "a spectator was never in the round, so is not eliminated either");
            Assert.AreEqual(2, ledger.AliveCount);
            Assert.AreEqual(RingOutResult.NotCounted, ledger.RingOut(3));

            Assert.IsFalse(ledger.Disconnect(3), "a spectator leaving eliminates nobody");
            Assert.IsFalse(ledger.TryGet(3, out _), "and leaves no record");

            Assert.AreEqual(RingOutResult.NotCounted, ledger.RingOut(4),
                "a player the round has not seen joins first, and after the round closed that makes them a spectator");
            ledger.TryGet(4, out MatchPlayer unknown);
            Assert.IsTrue(unknown.spectator);
        }

        [Test]
        public void Reset_BringsEveryoneBackWithFullStocks() {
            var ledger = new StockLedger();
            ledger.Reset(2);
            ledger.Join(1, TeamA);
            ledger.Join(2, TeamB);
            ledger.RingOut(1); ledger.RingOut(1);
            ledger.Join(3, TeamA);
            Assert.AreEqual(1, ledger.AliveCount);

            ledger.Reset(3);
            Assert.AreEqual(0, ledger.Players.Count, "a reset starts an empty round; the server joins whoever is connected");
            Assert.IsTrue(ledger.JoinOpen);
            foreach (int id in new[] { 1, 2, 3 })
                ledger.Join(id, id == 2 ? TeamB : TeamA);
            Assert.AreEqual(3, ledger.AliveCount);
            Assert.IsTrue(ledger.Players.All(p => p.stocks == 3 && !p.eliminated && !p.spectator && p.eliminationOrder == 0));
            ledger.RingOut(2); ledger.RingOut(2); ledger.RingOut(2);
            ledger.TryGet(2, out MatchPlayer p2);
            Assert.AreEqual(1, p2.eliminationOrder, "the elimination count starts again too");
        }

        [Test]
        public void AliveTeams_ListsTeamsWithSomeoneLeft() {
            var ledger = new StockLedger();
            ledger.Reset(1);
            ledger.Join(1, TeamA);
            ledger.Join(2, TeamB);
            ledger.Join(3, TeamB);
            var teams = new List<int>();
            var players = new List<int>();

            ledger.GetAliveTeams(teams);
            CollectionAssert.AreEqual(new[] { TeamA, TeamB }, teams);

            ledger.RingOut(2);
            ledger.GetAliveTeams(teams);
            CollectionAssert.AreEqual(new[] { TeamA, TeamB }, teams, "team B still has player 3");

            ledger.Disconnect(3);
            ledger.GetAliveTeams(teams);
            CollectionAssert.AreEqual(new[] { TeamA }, teams);
            ledger.GetAlivePlayers(players);
            CollectionAssert.AreEqual(new[] { 1 }, players);

            Assert.IsTrue(ledger.SetTeam(1, TeamB));
            Assert.IsFalse(ledger.SetTeam(1, TeamB));
            ledger.GetAliveTeams(teams);
            CollectionAssert.AreEqual(new[] { TeamB }, teams);

            var ffa = new StockLedger();
            ffa.Reset(3);
            ffa.Join(1, LobbyRules.NoTeam);
            ffa.GetAliveTeams(teams);
            Assert.IsEmpty(teams, "a free-for-all has no teams to count");
        }

        [Test]
        public void Replace_TakesTheServersStateAsItIs() {
            var server = new StockLedger();
            server.Reset(3);
            server.Join(1, TeamA);
            server.Join(2, TeamB);
            server.RingOut(1); server.RingOut(1); server.RingOut(1);

            var client = new StockLedger();
            client.Replace(server.StartingStocks, server.JoinOpen, server.ToArray());
            Assert.AreEqual(1, client.AliveCount);
            Assert.IsFalse(client.JoinOpen);
            Assert.IsTrue(client.TryGet(1, out MatchPlayer p) && p.eliminated);
            client.Replace(3, true, null);
            Assert.AreEqual(0, client.Players.Count);
        }

        [Test]
        public void OutsideAMatch_EveryoneMaySpawn() {
            bool existed = MatchState.TryGetInstance(out _);
            MatchState match = MatchState.Instance;
            try {
                Assert.IsFalse(match.Active);
                Assert.IsTrue(match.ServerMaySpawn(42), "no session, no stocks: nothing stops a spawn");
                Assert.AreEqual(0, match.AliveCount);
            } finally {
                if (!existed) Object.DestroyImmediate(match.gameObject);
            }
        }

        ///// In play /////

        private GameObject _spawnService;
        private MatchState _match;
        private System.Action<MatchPlayer> _onEliminated;

        private static string Gym => GAUNTLET.DevScenes.BlockoutGym;

        [UnityTest]
        public IEnumerator RingOuts_CostStocksUntilThePlayerIsOutThenAResetBringsThemBack() {
            DevSceneAssert.Exists(Gym, GAUNTLET.DevScenes.BlockoutGymRebuildHint);
            if (Object.FindFirstObjectByType<PlayerSpawnService>() == null)
                _spawnService = new GameObject("PlayerSpawnService", typeof(PlayerSpawnService));
#if UNITY_EDITOR
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(
                Gym, new LoadSceneParameters(LoadSceneMode.Additive));
#endif
            NetworkedCharacter owned = null;
            yield return WaitForOwned(c => owned = c);
            Assert.NotNull(owned, "direct play spawned no owned player");

            _match = MatchState.Instance;
            int clientId = owned.Owner.ClientId;
            for (int frame = 0; frame < 300 && !_match.IsAlive(clientId); frame++)
                yield return null;
            Assert.IsTrue(_match.Active, "direct play is a match, so stocks count");
            Assert.IsTrue(_match.TryGetPlayer(clientId, out MatchPlayer me));
            int stocks = _match.RoundStartingStocks;
            Assert.AreEqual(stocks, me.stocks);

            MatchPlayer eliminated = default;
            bool wasEliminated = false;
            _onEliminated = p => { eliminated = p; wasEliminated = true; };
            _match.PlayerEliminatedServer += _onEliminated;

            for (int lost = 1; lost <= stocks; lost++) {
                // Far below any blast zone: the next host tick is a ring-out.
                owned.ApplyAuthoritativeSpawnPoseServer(new Vector3(0f, -100000f, 0f), Quaternion.identity);
                for (int frame = 0; frame < 600; frame++) {
                    _match.TryGetPlayer(clientId, out me);
                    if (me.stocks == stocks - lost)
                        break;
                    yield return null;
                }
                Assert.AreEqual(stocks - lost, me.stocks, $"ring-out {lost} did not cost a stock");

                if (lost < stocks) {
                    for (int frame = 0; frame < 600 && BlastZone.IsOut(owned.CurrentPosition); frame++)
                        yield return null;
                    Assert.IsFalse(BlastZone.IsOut(owned.CurrentPosition), "with stocks left the player respawns on the stage");
                    Assert.IsTrue(owned.IsSpawned);
                }
            }

            for (int frame = 0; frame < 120 && owned != null && owned.IsSpawned; frame++)
                yield return null;
            Assert.IsTrue(owned == null || !owned.IsSpawned, "out of stocks: the character is despawned");
            Assert.IsTrue(wasEliminated, "PlayerEliminatedServer was raised");
            Assert.AreEqual(clientId, eliminated.clientId);
            Assert.AreEqual(EliminationReason.OutOfStocks, eliminated.reason);
            Assert.IsFalse(_match.IsAlive(clientId));
            Assert.AreEqual(0, _match.AliveCount);

            // Nothing brings an eliminated player back during the round.
            for (int frame = 0; frame < 120; frame++)
                yield return null;
            Assert.IsFalse(Object.FindObjectsByType<NetworkedCharacter>(FindObjectsSortMode.None).Any(c => c.IsOwner && c.IsSpawned),
                "an eliminated player is not respawned");

            Assert.IsTrue(_match.ServerResetStocks());
            Assert.IsTrue(_match.IsAlive(clientId));
            owned = null;
            yield return WaitForOwned(c => owned = c);
            Assert.NotNull(owned, "a reset spawns everyone again");
            _match.TryGetPlayer(clientId, out me);
            Assert.AreEqual(stocks, me.stocks);
        }

        private static IEnumerator WaitForOwned(System.Action<NetworkedCharacter> found) {
            for (int frame = 0; frame < 1800; frame++) {
                NetworkedCharacter character = Object.FindObjectsByType<NetworkedCharacter>(FindObjectsSortMode.None)
                    .FirstOrDefault(c => c.IsOwner && c.IsSpawned);
                if (character != null) {
                    found(character);
                    yield break;
                }
                yield return null;
            }
        }

        [UnityTearDown]
        public IEnumerator TearDown() {
            if (_match != null && _onEliminated != null)
                _match.PlayerEliminatedServer -= _onEliminated;
            _onEliminated = null;
            _match = null;

            NetworkManager[] managers = Object.FindObjectsByType<NetworkManager>(FindObjectsSortMode.None);
            foreach (NetworkManager manager in managers) {
                manager.ClientManager.StopConnection();
                manager.ServerManager.StopConnection(true);
            }
            yield return null;
            foreach (NetworkManager manager in managers)
                if (manager != null) Object.Destroy(manager.gameObject);
            foreach (NetworkedCharacter character in Object.FindObjectsByType<NetworkedCharacter>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                Object.Destroy(character.gameObject);
            if (_spawnService != null) Object.Destroy(_spawnService);
            _spawnService = null;
            Scene gym = SceneManager.GetSceneByPath(Gym);
            if (gym.isLoaded) yield return SceneManager.UnloadSceneAsync(gym);
            yield return null;
        }
    }
}
