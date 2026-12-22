using System.Collections;
using System.Linq;
using System.Text.RegularExpressions;
using FishNet.Managing;
using Fragsurf.Movement;
using GAUNTLET.Gameplay.Pickups;
using GAUNTLET.Networking;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Fragsurf.ReplayHarness {

    /// <summary>
    /// End-to-end PlayMode integration bridges across real scenes, FishNet sockets,
    /// spawning, auth, lobby/round flow, dedicated server startup, and LAN discovery.
    /// </summary>
    public class LiveSessionBridgeTests {
        private const string Map = "Map1-a";
        private const string OtherMap = "Map2-a";
        private const int BotId = 900;

        private TestHarness _h;
        private LanAdvertiser _advertiser;
        private LanBrowser _browser;

        [SetUp]
        public void SetUp() => _h = new TestHarness();

        [UnityTearDown]
        public IEnumerator TearDown() {
            _advertiser?.Dispose();
            _advertiser = null;
            _browser?.Dispose();
            _browser = null;

            if (Lobby.TryGetInstance(out Lobby lobby))
                lobby.Roster.Remove(BotId);

            yield return _h.DisposeNetworkedAndScenes(
                GAUNTLET.DevScenes.BlockoutGym,
                LobbyRules.HubSceneName,
                Map,
                OtherMap,
                "MenuScreen");
        }

        [UnityTest]
        public IEnumerator DirectPlay_GymSpawnsOwnedPlayerPickupsAndHandlesRingOutStocks() {
            string gym = GAUNTLET.DevScenes.BlockoutGym;
            TestHarness.DevSceneExists(gym, GAUNTLET.DevScenes.BlockoutGymRebuildHint);
            EnsureSpawnService();

#if UNITY_EDITOR
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(
                gym, new LoadSceneParameters(LoadSceneMode.Additive));
#endif
            Assert.IsTrue(SceneManager.GetSceneByPath(gym).isLoaded);

            // 1) Direct play hosts itself, spawns owned player on a spawn point with active camera & single EventSystem.
            NetworkedCharacter owned = null;
            yield return TestHarness.Until(() => {
                owned = Object.FindObjectsByType<NetworkedCharacter>(FindObjectsSortMode.None).FirstOrDefault(c => c.IsOwner && c.IsSpawned);
                return owned != null;
            }, "direct play owned player");
            Assert.IsFalse(SceneManager.GetSceneByName("MenuScreen").isLoaded);

            EventSystem[] eventSystems = Object.FindObjectsByType<EventSystem>(FindObjectsSortMode.None).Where(e => e.isActiveAndEnabled).ToArray();
            Assert.AreEqual(1, eventSystems.Length, "exactly one live EventSystem");

            SpawnPoint[] spawns = Object.FindObjectsByType<SpawnPoint>(FindObjectsSortMode.None);
            Assert.IsNotEmpty(spawns);
            Camera cam = null;
            bool onSpawn = false;
            yield return TestHarness.Until(() => {
                cam = owned.GetComponentsInChildren<Camera>(true).FirstOrDefault(c => c.isActiveAndEnabled);
                Vector3 at = owned.transform.position;
                onSpawn = spawns.Any(s => Mathf.Abs(s.transform.position.x - at.x) < 1f && Mathf.Abs(s.transform.position.z - at.z) < 1f);
                return cam != null && onSpawn;
            }, "owned camera and spawn placement");

            // 2) Gym pickup station spawns every pickup with a valid visible renderer.
            PickupSpawnLocation[] locations = Object.FindObjectsByType<PickupSpawnLocation>(FindObjectsSortMode.None);
            Assert.GreaterOrEqual(locations.Length, 9);
            PickupWorldItem[] items = null;
            yield return TestHarness.Until(() => {
                items = Object.FindObjectsByType<PickupWorldItem>(FindObjectsSortMode.None);
                return items.Length == locations.Length;
            }, "gym pickups spawned");

            foreach (PickupWorldItem item in items) {
                MeshRenderer mr = item.GetComponentInChildren<MeshRenderer>();
                Assert.NotNull(mr, item.name + " missing MeshRenderer");
                Assert.IsTrue(mr.enabled && mr.gameObject.activeInHierarchy, item.name + " renderer inactive");
                Assert.NotNull(mr.GetComponent<MeshFilter>()?.sharedMesh, item.name + " missing mesh");
                Assert.NotNull(mr.sharedMaterial?.shader, item.name + " missing material/shader");
                Assert.IsTrue(mr.sharedMaterial.shader.isSupported, item.name + " unsupported shader");
            }

            // 3) BlastZone -> MatchState -> RoundController bridge: ring-outs cost stocks, eliminate, and restart lone round.
            MatchState match = MatchState.Instance;
            int clientId = owned.Owner.ClientId;
            yield return TestHarness.Until(() => match.Active && match.IsAlive(clientId), "match stock active");
            int startingStocks = match.RoundStartingStocks;
            bool eliminated = false;
            match.PlayerEliminatedServer += OnEliminated;
            void OnEliminated(MatchPlayer p) { if (p.clientId == clientId && p.reason == EliminationReason.OutOfStocks) eliminated = true; }
            try {
                for (int lost = 1; lost <= startingStocks; lost++) {
                    owned.ApplyAuthoritativeSpawnPoseServer(new Vector3(0f, -100000f, 0f), Quaternion.identity);
                    int expected = startingStocks - lost;
                    yield return TestHarness.Until(() => match.TryGetPlayer(clientId, out MatchPlayer p) && p.stocks == expected, $"ring-out {lost}");
                    if (lost < startingStocks)
                        yield return TestHarness.Until(() => !BlastZone.IsOut(owned.CurrentPosition), "respawn on stage");
                }
                yield return TestHarness.Until(() => eliminated, "PlayerEliminatedServer");
                yield return TestHarness.Until(() => {
                    NetworkedCharacter respawned = Object.FindObjectsByType<NetworkedCharacter>(FindObjectsSortMode.None).FirstOrDefault(c => c.IsOwner && c.IsSpawned);
                    return respawned != null && match.IsAlive(clientId);
                }, "lone-player round restart");
            } finally {
                match.PlayerEliminatedServer -= OnEliminated;
            }
        }

        [UnityTest]
        public IEnumerator AuthSocket_EnforcesBuildPasswordCapacityAndRateLimit() {
            ushort port = TestHarness.FreeUdpPort();
            NetworkManager server = _h.CreateNetworkManager("AuthServer", out GauntletAuthenticator serverAuth, withAuthenticator: true);
            serverAuth.BuildIdOverride = "abc1234";
            serverAuth.FallbackPolicy = new JoinPolicy { password = "letmein", rejectEditorClients = true, maxPlayers = 1 };
            serverAuth.SetRateLimit(4, 30.0);
            Assert.IsTrue(server.ServerManager.StartConnection(port));

            // 1) Mismatched build refused with both builds named.
            NetworkManager badBuild = _h.CreateNetworkManager("BadBuild", out GauntletAuthenticator badBuildAuth, withAuthenticator: true);
            badBuildAuth.BuildIdOverride = "def5678";
            badBuildAuth.ClientPassword = "letmein";
            JoinStatus.BeginAttempt("bad-build");
            Assert.IsTrue(badBuild.ClientManager.StartConnection("127.0.0.1", port));
            yield return TestHarness.Until(() => !badBuild.ClientManager.Started && JoinStatus.ServerMessage != null, "build refusal", 8f);
            StringAssert.Contains("abc1234", JoinStatus.Describe());
            StringAssert.Contains("def5678", JoinStatus.Describe());

            // 2) Wrong password refused.
            NetworkManager wrongPw = _h.CreateNetworkManager("WrongPw", out GauntletAuthenticator wrongPwAuth, withAuthenticator: true);
            wrongPwAuth.BuildIdOverride = "abc1234";
            wrongPwAuth.ClientPassword = "guess";
            JoinStatus.BeginAttempt("wrong-pw");
            Assert.IsTrue(wrongPw.ClientManager.StartConnection("127.0.0.1", port));
            yield return TestHarness.Until(() => !wrongPw.ClientManager.Started && JoinStatus.ServerMessage != null, "password refusal", 8f);
            Assert.AreEqual("Wrong password.", JoinStatus.Describe());

            // 3) Matching build & password authenticates.
            NetworkManager ok = _h.CreateNetworkManager("GoodClient", out GauntletAuthenticator okAuth, withAuthenticator: true);
            okAuth.BuildIdOverride = "abc1234";
            okAuth.ClientPassword = "letmein";
            JoinStatus.BeginAttempt("good");
            Assert.IsTrue(ok.ClientManager.StartConnection("127.0.0.1", port));
            yield return TestHarness.Until(() => ok.ClientManager.Connection != null && ok.ClientManager.Connection.IsAuthenticated, "valid auth", 8f);
            Assert.IsTrue(JoinStatus.Authenticated);

            // 4) Full server refuses second player.
            NetworkManager full = _h.CreateNetworkManager("FullClient", out GauntletAuthenticator fullAuth, withAuthenticator: true);
            fullAuth.BuildIdOverride = "abc1234";
            fullAuth.ClientPassword = "letmein";
            JoinStatus.BeginAttempt("full");
            Assert.IsTrue(full.ClientManager.StartConnection("127.0.0.1", port));
            yield return TestHarness.Until(() => !full.ClientManager.Started && JoinStatus.ServerMessage != null, "full refusal", 8f);
            Assert.AreEqual("The server is full.", JoinStatus.Describe());

            // 5) Exceeding per-address rate budget refuses with rate-limit notice.
            NetworkManager limited = _h.CreateNetworkManager("RateLimited", out GauntletAuthenticator limitedAuth, withAuthenticator: true);
            limitedAuth.BuildIdOverride = "abc1234";
            limitedAuth.ClientPassword = "letmein";
            JoinStatus.BeginAttempt("limited");
            Assert.IsTrue(limited.ClientManager.StartConnection("127.0.0.1", port));
            yield return TestHarness.Until(() => !limited.ClientManager.Started && JoinStatus.ServerMessage != null, "rate limit refusal", 8f);
            StringAssert.Contains("Too many connection attempts", JoinStatus.Describe());
        }

        [UnityTest]
        public IEnumerator HostedLobby_PlaysHubMatchPoolRoundsAndReturnsToHub() {
            TestHarness.PreserveTestRunnerSceneObjects();
            EnsureSpawnService();
            GameSession.ReturnToMenuWhenSessionEnds = false;

            NetworkManager manager = GameSession.EnsureNetworkManager();
            manager.TransportManager.Transport.SetPort(TestHarness.FreeUdpPort());
            RoundController.Instance.PhaseTicksOverride = 6; // ~0.1s per phase instead of 3-6s wall time

            LobbySettings initial = LobbySettings.Default(Map, "Bridge Lobby");
            initial.teamCount = 2;
            GameSession.HostLobby(manager, initial, advertise: false);

            Lobby lobby = Lobby.Instance;
            RoundController rounds = RoundController.Instance;
            MatchState match = MatchState.Instance;

            LobbyPlayer host = default;
            yield return TestHarness.Until(() => lobby.InHub && lobby.TryGetLocalPlayer(out host), "hub ready");
            Assert.IsTrue(host.isHost && host.isOwner && lobby.IsLocalOwner);
            yield return TestHarness.Until(() => HasOwnedCharacterIn(LobbyRules.HubSceneName), "hub character");

            // Non-owner requests are rejected; owner rules and team switches apply.
            lobby.Roster.Add(BotId, "Bot", false, lobby.Settings.teamCount);
            LogAssert.Expect(LogType.Warning, new Regex(@"Ignored StartMatch from client 900"));
            Assert.IsFalse(lobby.ServerHandleRequest(BotId, new LobbyRequestBroadcast { kind = LobbyRequestKind.StartMatch }));

            lobby.RequestTeam(1);
            yield return TestHarness.Until(() => lobby.TryGetLocalPlayer(out host) && host.team == 1, "team switch");

            LobbySettings updated = lobby.Settings;
            updated.teamCount = 0; // FFA against Bot
            updated.stocks = 1;
            updated.rounds = 2;
            updated.mapMode = MapMode.Pool;
            updated.mapPool = new[] { Map, OtherMap, "NoSuchMap" };
            lobby.RequestSettings(updated);
            yield return TestHarness.Until(() => lobby.Settings.mapMode == MapMode.Pool && lobby.Settings.stocks == 1, "owner rules applied");
            CollectionAssert.AreEqual(new[] { Map, OtherMap }, lobby.Settings.mapPool);

            // Start match -> contested countdown holds spawns -> fight spawns host -> win round 1 -> next map -> win round 2 -> hub.
            lobby.RequestStartMatch();
            yield return TestHarness.Until(() => lobby.Phase == LobbyPhase.InMatch && rounds.State.phase == RoundPhase.Countdown, "round 1 countdown");
            Assert.IsFalse(HasOwnedCharacter(), "contested countdown holds spawns");
            string firstMap = lobby.CurrentMap;

            yield return TestHarness.Until(() => rounds.State.phase == RoundPhase.Fighting && HasOwnedCharacter(), "round 1 fight");
            Assert.AreEqual(RingOutResult.Eliminated, match.Ledger.RingOut(BotId));

            yield return TestHarness.Until(() => rounds.State.round == 2 && rounds.State.phase == RoundPhase.Fighting && HasOwnedCharacter(), "round 2 fight");
            Assert.AreNotEqual(firstMap, lobby.CurrentMap, "pool alternates maps");
            Assert.AreEqual(RingOutResult.Eliminated, match.Ledger.RingOut(BotId));

            yield return TestHarness.Until(() => lobby.Phase == LobbyPhase.Lobby && lobby.InHub && HasOwnedCharacterIn(LobbyRules.HubSceneName),
                "returned to hub after match");
            Assert.AreEqual(RoundPhase.None, rounds.State.phase);
        }

        [UnityTest]
        public IEnumerator DedicatedServer_LaunchesMapAndLobbyHubAndRejectsBadCli() {
            // Bad CLI fails synchronously without starting a server.
            LogAssert.Expect(LogType.Error, new Regex("Not started"));
            DedicatedServer invalid = DedicatedServer.Launch(DedicatedServerOptions.Parse(new[] { "-server", "-port", "abc" }, false), ownsProcess: false);
            Assert.IsNotNull(invalid.Failure);
            Object.DestroyImmediate(invalid.gameObject);

            // Lobby-mode server waits in hub, and returns to hub if match starts empty.
            TestHarness.PreserveTestRunnerSceneObjects();
            ushort port = TestHarness.FreeUdpPort();
            DedicatedServer server = DedicatedServer.Launch(
                new DedicatedServerOptions { Enabled = true, Port = port, Map = Map, LobbyMode = true }, ownsProcess: false);
            yield return TestHarness.Until(() => server.Ready || server.Failure != null, "dedicated server ready", 20f);
            Assert.IsNull(server.Failure);

            NetworkManager manager = Object.FindFirstObjectByType<NetworkManager>();
            Assert.IsTrue(manager.ServerManager.Started && !manager.ClientManager.Started);
            Assert.AreEqual(port, manager.TransportManager.Transport.GetPort());
            Assert.AreEqual(LobbyPhase.Lobby, Lobby.Instance.Phase);
            Assert.IsTrue(SceneManager.GetSceneByName(LobbyRules.HubSceneName).isLoaded);
            Assert.IsEmpty(Object.FindObjectsByType<NetworkedCharacter>(FindObjectsSortMode.None));

            Assert.IsTrue(Lobby.Instance.ServerStartMatch());
            bool leftLoading = false;
            yield return TestHarness.Until(() => {
                leftLoading |= Lobby.Instance.Phase != LobbyPhase.Loading;
                return leftLoading && Lobby.Instance.Phase == LobbyPhase.Lobby && Lobby.Instance.InHub;
            }, "empty lobby server returns to hub", 20f);
        }

        [UnityTest]
        public IEnumerator LanDiscovery_FindsUpdatesAndExpiresServerOnLoopback() {
            int port = TestHarness.FreeUdpPort();
            _advertiser = LanAdvertiser.TryStart(port);
            Assert.NotNull(_advertiser);
            _advertiser.SetInfo(new LanServerInfo {
                id = "test-server", name = "Friday night", map = Map, players = 2, maxPlayers = 8,
                phase = (int)LobbyPhase.Lobby, port = 7799, protocol = LanDiscovery.Protocol,
                hasPassword = true, build = "abc1234", netProtocol = NetProtocol.Version
            });

            _browser = new LanBrowser(port);
            int frame = 0;
            yield return TestHarness.Until(() => {
                if (frame++ % 20 == 0) _browser.Query();
                _browser.Poll(Time.realtimeSinceStartup);
                return _browser.Servers.Count > 0;
            }, "LAN discovery answer", 8f);

            Assert.AreEqual(1, _browser.Servers.Count, "deduplicated per server id");
            Assert.AreEqual("Friday night", _browser.Servers[0].name);
            Assert.IsTrue(_browser.Servers[0].hasPassword);
            Assert.IsNull(_browser.Servers[0].VersionProblem("abc1234", NetProtocol.Version));
            StringAssert.Contains("abc1234", _browser.Servers[0].VersionProblem("def5678", NetProtocol.Version));

            _advertiser.SetInfo(new LanServerInfo {
                id = "test-server", name = "Friday night", map = Map, players = 2, maxPlayers = 8,
                phase = (int)LobbyPhase.Lobby, port = 7799, protocol = LanDiscovery.Protocol,
                hasPassword = false, build = "abc1234", netProtocol = NetProtocol.Version
            });
            frame = 0;
            yield return TestHarness.Until(() => {
                if (frame++ % 20 == 0) _browser.Query();
                return _browser.Poll(Time.realtimeSinceStartup) && !_browser.Servers[0].hasPassword;
            }, "LAN discovery update", 8f);

            _advertiser.Dispose();
            _advertiser = null;
            Assert.IsTrue(_browser.Poll(Time.realtimeSinceStartup + 60f));
            Assert.IsEmpty(_browser.Servers);
        }

        private void EnsureSpawnService() {
            if (Object.FindFirstObjectByType<PlayerSpawnService>() == null)
                _h.Track(new GameObject("PlayerSpawnService", typeof(PlayerSpawnService)));
        }

        private static bool HasOwnedCharacter() =>
            Object.FindObjectsByType<NetworkedCharacter>(FindObjectsSortMode.None).Any(c => c.IsOwner && c.IsSpawned);

        private static bool HasOwnedCharacterIn(string scene) =>
            Object.FindObjectsByType<NetworkedCharacter>(FindObjectsSortMode.None)
                .Any(c => c.IsOwner && c.IsSpawned && c.gameObject.scene.name == scene);
    }
}
