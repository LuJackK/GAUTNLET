using System.Collections;
using System.Net;
using System.Net.Sockets;
using FishNet.Managing;
using Fragsurf.Movement;
using GAUNTLET.Networking;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Fragsurf.ReplayHarness {
    // The server-only process: no local player, the map loaded as a global scene, listening on
    // the port it was told to. How a remote owner is simulated against a server with no client
    // of its own is covered by ConnectedCharacterRollbackTests.
    public class DedicatedServerTests {
        private const string Map = "Map1-a";

        [Test]
        public void Options_ReadTheCommandLine() {
            DedicatedServerOptions client = DedicatedServerOptions.Parse(new[] { "GAUTNLET.exe", "-port", "9000" }, serverBuild: false);
            Assert.IsFalse(client.Enabled, "an ordinary player must not become a server without -server");

            DedicatedServerOptions flagged = DedicatedServerOptions.Parse(
                new[] { "GAUTNLET.exe", "-batchmode", "-SERVER", "-port", "9000", "-map", "Map2", "-maxplayers", "8" }, serverBuild: false);
            Assert.IsTrue(flagged.Enabled);
            Assert.AreEqual((ushort)9000, flagged.Port);
            Assert.AreEqual("Map2", flagged.Map);
            Assert.AreEqual(8, flagged.MaxPlayers);
            Assert.IsNull(flagged.Error);

            DedicatedServerOptions serverBuild = DedicatedServerOptions.Parse(new[] { "server.x86_64" }, serverBuild: true);
            Assert.IsTrue(serverBuild.Enabled);
            Assert.IsNull(serverBuild.Port, "no -port keeps the transport's port");
            Assert.IsNull(serverBuild.MaxPlayers);
            Assert.AreEqual(DedicatedServerOptions.DefaultMap, serverBuild.Map);
        }

        [Test]
        public void Options_RejectUnreadableValues() {
            Assert.IsNotNull(DedicatedServerOptions.Parse(new[] { "-server", "-port", "70000" }, false).Error);
            Assert.IsNotNull(DedicatedServerOptions.Parse(new[] { "-server", "-port" }, false).Error);
            Assert.IsNotNull(DedicatedServerOptions.Parse(new[] { "-server", "-map", "-port", "9000" }, false).Error);
            Assert.IsNotNull(DedicatedServerOptions.Parse(new[] { "-server", "-maxplayers", "0" }, false).Error);
            Assert.IsNotNull(DedicatedServerOptions.Parse(new[] { "-server", "-stocks", "0" }, false).Error);
            Assert.IsNotNull(DedicatedServerOptions.Parse(new[] { "-server", "-stocks", "100" }, false).Error);
            Assert.IsNotNull(DedicatedServerOptions.Parse(new[] { "-server", "-rounds", "0" }, false).Error);
            Assert.IsNotNull(DedicatedServerOptions.Parse(new[] { "-server", "-bestof", "x" }, false).Error);
            Assert.IsNotNull(DedicatedServerOptions.Parse(new[] { "-server", "-rounds", "3", "-bestof", "5" }, false).Error,
                "first-to and best-of together");
        }

        [Test]
        public void Options_ReadTheRoundRules() {
            LobbySettings defaults = DedicatedServerOptions.Parse(new[] { "-server" }, false).ToLobbySettings();
            Assert.AreEqual(StockLedger.DefaultStartingStocks, defaults.stocks);
            Assert.AreEqual(RoundSettings.DefaultRounds, defaults.rounds);
            Assert.AreEqual(RoundWinRule.FirstTo, defaults.roundWinRule);

            DedicatedServerOptions firstTo = DedicatedServerOptions.Parse(new[] { "-server", "-stocks", "5", "-rounds", "3" }, false);
            Assert.IsNull(firstTo.Error);
            LobbySettings firstToRules = firstTo.ToLobbySettings();
            Assert.AreEqual(5, firstToRules.stocks);
            Assert.AreEqual(3, firstToRules.rounds);
            Assert.AreEqual(RoundWinRule.FirstTo, firstToRules.roundWinRule);

            DedicatedServerOptions bestOf = DedicatedServerOptions.Parse(new[] { "-server", "-bestof", "5" }, false);
            Assert.IsNull(bestOf.Error);
            Assert.AreEqual(5, bestOf.ToLobbySettings().rounds);
            Assert.AreEqual(RoundWinRule.BestOf, bestOf.ToLobbySettings().roundWinRule);
        }

        [UnityTest]
        public IEnumerator Launch_ListensWithoutALocalPlayerAndLoadsTheMap() {
            // The server replaces every loaded scene with the map. The test runner's own
            // objects live in the scene the run started in, so move them out of its way.
            foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects())
                Object.DontDestroyOnLoad(root);
            ushort port;
            using (var socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
                port = (ushort)((IPEndPoint)socket.Client.LocalEndPoint).Port;

            DedicatedServer server = DedicatedServer.Launch(
                new DedicatedServerOptions { Enabled = true, Port = port, Map = Map }, ownsProcess: false);
            for (int frame = 0; frame < 3600 && !server.Ready && server.Failure == null; frame++)
                yield return null;
            Assert.IsNull(server.Failure);
            Assert.IsTrue(server.Ready, "server was not ready after 3600 frames");

            NetworkManager manager = Object.FindFirstObjectByType<NetworkManager>();
            Assert.IsTrue(manager.ServerManager.Started);
            Assert.IsFalse(manager.ClientManager.Started, "a dedicated server has no local client");
            Assert.AreEqual(port, manager.TransportManager.Transport.GetPort());
            Assert.IsTrue(SceneManager.GetSceneByName(Map).isLoaded);
            Assert.IsEmpty(Object.FindObjectsByType<NetworkedCharacter>(FindObjectsSortMode.None), "no player exists until a client joins");
        }

        [UnityTest]
        public IEnumerator Launch_LobbyModeWaitsInTheHub() {
            foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects())
                Object.DontDestroyOnLoad(root);
            ushort port;
            using (var socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
                port = (ushort)((IPEndPoint)socket.Client.LocalEndPoint).Port;

            DedicatedServer server = DedicatedServer.Launch(
                new DedicatedServerOptions { Enabled = true, Port = port, Map = Map, LobbyMode = true }, ownsProcess: false);
            for (int frame = 0; frame < 3600 && !server.Ready && server.Failure == null; frame++)
                yield return null;
            Assert.IsNull(server.Failure);
            Assert.IsTrue(server.Ready, "server was not ready after 3600 frames");

            Lobby lobby = Lobby.Instance;
            Assert.AreEqual(LobbyPhase.Lobby, lobby.Phase, "-lobby waits for an owner to start");
            Assert.IsTrue(lobby.InHub);
            Assert.IsTrue(SceneManager.GetSceneByName(GAUNTLET.Networking.LobbyRules.HubSceneName).isLoaded);
            Assert.IsFalse(SceneManager.GetSceneByName(Map).isLoaded, "the map loads only when the owner starts");
            Assert.AreEqual(Map, lobby.Settings.map, "-map is the map the lobby starts with");

            // The owner started the match and then everyone left while the map loaded: the
            // server must not sit in an empty match, the next group starts in the lobby.
            Assert.IsTrue(lobby.ServerStartMatch());
            Assert.AreEqual(LobbyPhase.Loading, lobby.Phase);
            bool sawMatch = false;
            for (int frame = 0; frame < 3600 && !(sawMatch && lobby.Phase == LobbyPhase.Lobby && lobby.InHub); frame++) {
                sawMatch |= lobby.Phase != LobbyPhase.Loading || SceneManager.GetSceneByName(Map).isLoaded;
                yield return null;
            }
            Assert.AreEqual(LobbyPhase.Lobby, lobby.Phase, "an empty lobby-mode server goes back to the hub after the map loads");
            Assert.IsTrue(lobby.InHub);
            Assert.IsFalse(SceneManager.GetSceneByName(Map).isLoaded);
        }

        [Test]
        public void Launch_RefusesAnUnreadableCommandLine() {
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("Not started"));
            DedicatedServer server = DedicatedServer.Launch(
                DedicatedServerOptions.Parse(new[] { "-server", "-port", "abc" }, false), ownsProcess: false);
            Assert.IsNotNull(server.Failure);
            Object.DestroyImmediate(server.gameObject);
        }

        [UnityTearDown]
        public IEnumerator TearDown() {
            foreach (DedicatedServer server in Object.FindObjectsByType<DedicatedServer>(FindObjectsSortMode.None))
                Object.Destroy(server.gameObject);
            NetworkManager[] managers = Object.FindObjectsByType<NetworkManager>(FindObjectsSortMode.None);
            foreach (NetworkManager manager in managers)
                manager.ServerManager.StopConnection(true);
            yield return null;
            foreach (NetworkManager manager in managers)
                if (manager != null) Object.Destroy(manager.gameObject);
            // The map or the hub replaced every other scene; leave an empty one behind for the next test.
            Scene map = SceneManager.GetSceneByName(Map);
            Scene hub = SceneManager.GetSceneByName(GAUNTLET.Networking.LobbyRules.HubSceneName);
            if (map.isLoaded || hub.isLoaded)
                SceneManager.CreateScene("AfterDedicatedServerTest");
            if (map.isLoaded) yield return SceneManager.UnloadSceneAsync(map);
            if (hub.isLoaded) yield return SceneManager.UnloadSceneAsync(hub);
            Scene menu = SceneManager.GetSceneByName("MenuScreen");
            if (menu.isLoaded) yield return SceneManager.UnloadSceneAsync(menu);
            yield return null;
        }
    }
}
