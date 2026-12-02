using System;
using System.Collections;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using FishNet.Managing;
using Fragsurf.Movement;
using GAUNTLET.Networking;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Fragsurf.ReplayHarness {
    // The round flow wired into a hosted lobby (RoundController driving RoundLedger from
    // MatchState and Lobby): a contested countdown holds characters back, a round won, the next
    // round on another map, the match won, and back to the hub; a leaver handing the round to the
    // last player. The second side is a roster entry with no connection ("bot"): it has stocks in
    // the round but no character, so the test takes its stocks through the stock ledger directly,
    // and a "leave" is the lobby and stock records a real disconnect would change.
    public class RoundFlowTests {
        private const string Map = "Map1-a";
        private const string OtherMap = "Map2-a";
        private const int Bot = 900;
        private const float WaitSeconds = 60f;

        private GameObject _spawnService;

        [UnityTest]
        public IEnumerator HostedMatch_PlaysRoundsOnTheNextMapThenReturnsToTheHub() {
            yield return HostLobby(rounds: 2);
            Lobby lobby = Lobby.Instance;
            RoundController rounds = RoundController.Instance;
            MatchState match = MatchState.Instance;
            Assert.IsTrue(lobby.TryGetLocalPlayer(out LobbyPlayer host));
            lobby.Roster.Add(Bot, "Bot", false, lobby.Settings.teamCount);

            lobby.RequestStartMatch();
            yield return Until(() => lobby.Phase == LobbyPhase.InMatch && rounds.State.phase == RoundPhase.Countdown, "round 1 countdown");
            Assert.AreEqual(1, rounds.State.round);
            Assert.AreEqual(2, rounds.State.settings.rounds);
            Assert.AreEqual(1, rounds.State.settings.stocks);
            Assert.IsFalse(OwnedCharacterExists(), "nobody has a character during a contested countdown");
            string firstMap = lobby.CurrentMap;

            yield return Until(() => rounds.State.phase == RoundPhase.Fighting, "round 1 fight");
            yield return Until(OwnedCharacterExists, "the host's character at the fight start");
            Assert.IsTrue(rounds.State.contested);
            Assert.AreEqual(1, match.RoundStartingStocks, "the lobby's stocks reach the round");

            Assert.AreEqual(RingOutResult.Eliminated, match.Ledger.RingOut(Bot));
            yield return Until(() => rounds.State.phase == RoundPhase.RoundOver, "round 1 result");
            Assert.AreEqual(RoundOutcome.Won, rounds.State.lastOutcome);
            Assert.AreEqual(host.clientId, rounds.State.lastWinner);
            Assert.AreEqual(1, Wins(rounds, host.clientId));
            Assert.IsTrue(OwnedCharacterExists(), "the winner keeps their character through the pause");

            yield return Until(() => rounds.State.round == 2 && rounds.State.phase == RoundPhase.Countdown && lobby.Phase == LobbyPhase.InMatch,
                "round 2 countdown on the next map");
            Assert.AreNotEqual(firstMap, lobby.CurrentMap, "a pool of two never plays the same map twice in a row");
            Assert.IsTrue(SceneManager.GetSceneByName(lobby.CurrentMap).isLoaded);
            Assert.IsFalse(OwnedCharacterExists(), "held again for round 2's countdown");
            Assert.AreEqual(1, Wins(rounds, host.clientId), "scores carry over to the next map");

            yield return Until(() => rounds.State.phase == RoundPhase.Fighting, "round 2 fight");
            yield return Until(OwnedCharacterExists, "the host's character in round 2");
            Assert.IsTrue(match.IsAlive(Bot), "everyone starts a new round with stocks");
            Assert.AreEqual(RingOutResult.Eliminated, match.Ledger.RingOut(Bot));

            yield return Until(() => rounds.State.phase == RoundPhase.MatchOver, "match result");
            Assert.AreEqual(host.clientId, rounds.State.matchWinner);
            Assert.AreEqual(2, Wins(rounds, host.clientId));

            yield return Until(() => lobby.Phase == LobbyPhase.Lobby && lobby.InHub, "back in the hub after the results");
            Assert.AreEqual(RoundPhase.None, rounds.State.phase, "no round flow in the hub");
            yield return Until(() => OwnedCharacterExistsIn(LobbyRules.HubSceneName), "a character in the hub");
        }

        [UnityTest]
        public IEnumerator HostedMatch_ALeaverHandsTheRoundToTheLastPlayerAndAFirstToOneMatchEnds() {
            yield return HostLobby(rounds: 1);
            Lobby lobby = Lobby.Instance;
            RoundController rounds = RoundController.Instance;
            MatchState match = MatchState.Instance;
            Assert.IsTrue(lobby.TryGetLocalPlayer(out LobbyPlayer host));
            lobby.Roster.Add(Bot, "Bot", false, lobby.Settings.teamCount);

            lobby.RequestStartMatch();
            yield return Until(() => rounds.State.phase == RoundPhase.Fighting && rounds.State.contested, "a contested fight");

            // What a disconnect does: the lobby drops the player and the stock ledger counts them out.
            Assert.IsTrue(lobby.Roster.Remove(Bot));
            Assert.IsTrue(match.Ledger.Disconnect(Bot));
            yield return Until(() => rounds.State.phase == RoundPhase.RoundOver, "the round ends when the opponent leaves");
            Assert.AreEqual(host.clientId, rounds.State.lastWinner);
            Assert.IsFalse(rounds.State.scores.First(s => s.side == Bot).present, "the leaver is on the board but not present");

            yield return Until(() => rounds.State.phase == RoundPhase.MatchOver, "first to 1: the match is won");
            Assert.AreEqual(host.clientId, rounds.State.matchWinner);
            yield return Until(() => lobby.Phase == LobbyPhase.Lobby && lobby.InHub, "back in the hub");
        }

        private IEnumerator HostLobby(int rounds) {
            // Each scene change replaces every loaded scene. The test runner's own objects live
            // in the scene the run started in, so move them out of its way.
            foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects())
                Object.DontDestroyOnLoad(root);
            if (Object.FindFirstObjectByType<PlayerSpawnService>() == null)
                _spawnService = new GameObject("PlayerSpawnService", typeof(PlayerSpawnService));
            GameSession.ReturnToMenuWhenSessionEnds = false;

            NetworkManager manager = GameSession.EnsureNetworkManager();
            Assert.NotNull(manager);
            manager.TransportManager.Transport.SetPort((ushort)FreeUdpPort());

            LobbySettings settings = LobbySettings.Default(Map, "Round test");
            settings.stocks = 1;
            settings.rounds = rounds;
            settings.mapMode = MapMode.Pool;
            settings.mapPool = new[] { Map, OtherMap };
            GameSession.HostLobby(manager, settings, advertise: false);

            Lobby lobby = Lobby.Instance;
            yield return Until(() => lobby.InHub && lobby.TryGetLocalPlayer(out _), "the hosted lobby's hub");
            Assert.AreEqual(1, lobby.Settings.stocks);
            Assert.AreEqual(rounds, lobby.Settings.rounds);
        }

        private static int Wins(RoundController rounds, int side) =>
            rounds.State.scores.Where(s => s.side == side).Select(s => s.wins).FirstOrDefault();

        private static bool OwnedCharacterExists() =>
            Object.FindObjectsByType<NetworkedCharacter>(FindObjectsSortMode.None).Any(c => c.IsOwner && c.IsSpawned);

        private static bool OwnedCharacterExistsIn(string scene) =>
            Object.FindObjectsByType<NetworkedCharacter>(FindObjectsSortMode.None)
                .Any(c => c.IsOwner && c.IsSpawned && c.gameObject.scene.name == scene);

        // Phases are timed in server ticks (3 s countdown, 4 s pause, 6 s results), so wait in real time.
        private static IEnumerator Until(Func<bool> condition, string what) {
            float deadline = Time.realtimeSinceStartup + WaitSeconds;
            while (!condition()) {
                if (Time.realtimeSinceStartup > deadline)
                    Assert.Fail($"timed out waiting for {what} (round phase {RoundController.Instance.State.phase}, " +
                                $"round {RoundController.Instance.State.round}, lobby {Lobby.Instance.Phase})");
                yield return null;
            }
        }

        private static int FreeUdpPort() {
            using (var socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
                return ((IPEndPoint)socket.Client.LocalEndPoint).Port;
        }

        [UnityTearDown]
        public IEnumerator TearDown() {
            if (Lobby.TryGetInstance(out Lobby lobby))
                lobby.Roster.Remove(Bot);

            NetworkManager[] managers = Object.FindObjectsByType<NetworkManager>(FindObjectsSortMode.None);
            foreach (NetworkManager manager in managers) {
                manager.ClientManager.StopConnection();
                manager.ServerManager.StopConnection(true);
            }
            yield return null;
            foreach (NetworkManager manager in managers)
                if (manager != null) Object.Destroy(manager.gameObject);
            foreach (NetworkedCharacter character in Object.FindObjectsByType<NetworkedCharacter>(FindObjectsSortMode.None))
                Object.Destroy(character.gameObject);
            if (_spawnService != null) Object.Destroy(_spawnService);
            _spawnService = null;
            GameSession.ReturnToMenuWhenSessionEnds = true;

            // The hub or a map replaced every other scene; leave an empty one behind for the next test.
            Scene hub = SceneManager.GetSceneByName(LobbyRules.HubSceneName);
            Scene map = SceneManager.GetSceneByName(Map);
            Scene other = SceneManager.GetSceneByName(OtherMap);
            if (hub.isLoaded || map.isLoaded || other.isLoaded)
                SceneManager.CreateScene("AfterRoundFlowTest");
            if (hub.isLoaded) yield return SceneManager.UnloadSceneAsync(hub);
            if (map.isLoaded) yield return SceneManager.UnloadSceneAsync(map);
            if (other.isLoaded) yield return SceneManager.UnloadSceneAsync(other);
            yield return null;
        }
    }
}
