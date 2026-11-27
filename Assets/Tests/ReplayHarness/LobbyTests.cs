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

namespace Fragsurf.ReplayHarness {
    // The lobby: who is in a session, on which slot and team, in which colour; that nobody has a
    // character until the match starts; and that a server can be found on the local network.
    public class LobbyTests {
        private const string Map = "Map1";

        private GameObject _spawnService;
        private LanAdvertiser _advertiser;
        private LanBrowser _browser;

        ///// Roster /////

        [Test]
        public void Roster_GivesEachPlayerTheLowestFreeSlot() {
            var roster = new LobbyRoster();
            Assert.AreEqual(0, roster.Add(10, "A", true, 0).slot);
            Assert.AreEqual(1, roster.Add(11, "B", false, 0).slot);
            Assert.AreEqual(2, roster.Add(12, "C", false, 0).slot);

            roster.Remove(11);
            Assert.AreEqual(1, roster.Add(13, "D", false, 0).slot, "a slot freed by a leaver is the next one given out");
            Assert.AreEqual(3, roster.Add(14, "E", false, 0).slot);
            CollectionAssert.AreEqual(new[] { 0, 1, 2, 3 }, roster.Players.Select(p => p.slot).ToArray(), "listed in slot order");
            Assert.AreEqual(1, roster.Add(13, "again", false, 0).slot, "adding a player twice changes nothing");
            Assert.AreEqual(4, roster.Count);
        }

        [Test]
        public void Roster_EightPlayersInAFreeForAllAllLookDifferent() {
            var roster = new LobbyRoster();
            for (int i = 0; i < 8; i++)
                roster.Add(100 + i, null, i == 0, 0);

            Assert.IsTrue(roster.Players.All(p => p.team == LobbyRules.NoTeam));
            int[] colours = roster.Players.Select(p => LobbyRules.ColorIndex(p, 0)).ToArray();
            Assert.AreEqual(8, colours.Distinct().Count());
            Assert.AreEqual("Player 3", roster.Players[2].name, "a player with no name is named after their slot");
        }

        [Test]
        public void Roster_BalancesTeamsAndFollowsTheTeamCount() {
            var roster = new LobbyRoster();
            for (int i = 0; i < 8; i++)
                roster.Add(i, null, false, 2);
            Assert.AreEqual(4, roster.CountOnTeam(0));
            Assert.AreEqual(4, roster.CountOnTeam(1));

            Assert.IsTrue(roster.SetTeam(0, 1, 2));
            Assert.IsFalse(roster.SetTeam(0, 2, 2), "there is no third team in a two-team game");
            Assert.AreEqual(5, roster.CountOnTeam(1));
            roster.TryGet(0, out LobbyPlayer moved);
            Assert.AreEqual(1, LobbyRules.ColorIndex(moved, 2), "in a team game a player wears the team's colour");

            roster.ApplyTeamCount(4);
            Assert.AreEqual(8, Enumerable.Range(0, 4).Sum(roster.CountOnTeam), "everyone is still on a team");
            Assert.AreEqual(5, roster.CountOnTeam(1), "players whose team still exists stay on it");

            roster.ApplyTeamCount(2);
            Assert.AreEqual(8, roster.CountOnTeam(0) + roster.CountOnTeam(1), "players of a removed team are moved to one that exists");

            roster.ApplyTeamCount(0);
            Assert.IsTrue(roster.Players.All(p => p.team == LobbyRules.NoTeam));
            Assert.IsFalse(roster.SetTeam(0, 0, 0), "no teams in a free-for-all");
        }

        [Test]
        public void Settings_AreBroughtIntoRange() {
            LobbySettings settings = new LobbySettings { maxPlayers = 500, teamCount = 9, palette = -3 }.Sanitized();
            Assert.AreEqual(LobbyRules.MaxPlayersLimit, settings.maxPlayers);
            Assert.AreEqual(LobbyRules.MaxTeams, settings.teamCount);
            Assert.AreEqual(0, settings.palette);
            Assert.IsFalse(string.IsNullOrEmpty(settings.name));

            Assert.AreEqual(8, LobbySettings.Default(Map).maxPlayers, "eight players unless told otherwise");
            Assert.AreEqual(0, new LobbySettings { teamCount = 1 }.Sanitized().teamCount, "one team is a free-for-all");
        }

        [Test]
        public void ServerOptions_ReadTheSessionRules() {
            DedicatedServerOptions options = DedicatedServerOptions.Parse(new[] {
                "-server", "-name", "Friday", "-maxplayers", "16", "-teams", "2", "-friendlyfire", "-palette", "1", "-nodiscovery",
            }, false);
            Assert.IsNull(options.Error);
            Assert.IsFalse(options.Advertise);

            LobbySettings rules = options.ToLobbySettings();
            Assert.AreEqual("Friday", rules.name);
            Assert.AreEqual(16, rules.maxPlayers);
            Assert.AreEqual(2, rules.teamCount);
            Assert.IsTrue(rules.friendlyFire);
            Assert.AreEqual(1, rules.palette);

            LobbySettings defaults = DedicatedServerOptions.Parse(new[] { "-server" }, false).ToLobbySettings();
            Assert.AreEqual(LobbyRules.DefaultMaxPlayers, defaults.maxPlayers);
            Assert.AreEqual(0, defaults.teamCount);

            Assert.IsNotNull(DedicatedServerOptions.Parse(new[] { "-server", "-teams", "1" }, false).Error);
            Assert.IsNotNull(DedicatedServerOptions.Parse(new[] { "-server", "-teams", "5" }, false).Error);
            Assert.IsNotNull(DedicatedServerOptions.Parse(new[] { "-server", "-maxplayers", "33" }, false).Error);
        }

        ///// Colours /////

        [Test]
        public void Palettes_HaveEnoughColoursForEightPlayers() {
            Assert.GreaterOrEqual(PlayerMaterialManager.PaletteCount, 2, "more than one palette to choose from");
            for (int palette = 0; palette < PlayerMaterialManager.PaletteCount; palette++) {
                var colours = new System.Collections.Generic.HashSet<Color>();
                for (int i = 0; i < 8; i++) {
                    Assert.IsTrue(PlayerMaterialManager.TryGetColor(palette, i, out Color colour));
                    colours.Add(colour);
                }
                Assert.AreEqual(8, colours.Count, $"palette '{PlayerMaterialManager.PaletteName(palette)}' repeats a colour within eight players");
            }

            PlayerMaterialManager.TryGetColor(0, 0, out Color first);
            PlayerMaterialManager.TryGetColor(0, 8, out Color ninth);
            Assert.AreEqual(first, ninth, "past the end of a palette the colours come round again");
        }

        [Test]
        public void Colorizer_MovesThePaintedHueAndLeavesTheDetail() {
            Color32 red = new Color32(230, 30, 40, 255);
            Color32 darkRed = new Color32(115, 15, 20, 255);
            Color32 grey = new Color32(120, 120, 120, 255);
            Color32 visor = new Color32(120, 150, 110, 255);
            var pixels = new Color32[64];
            for (int i = 0; i < pixels.Length; i++)
                pixels[i] = i < 40 ? red : i < 52 ? darkRed : i < 58 ? grey : visor;

            Assert.IsTrue(PlayerColorizer.RecolorPixels(pixels, Color.green));

            Color.RGBToHSV(pixels[0], out float hue, out float saturation, out float value);
            Assert.AreEqual(1f / 3f, hue, 0.03f, "the painted red is now green");
            Assert.Greater(saturation, 0.7f);
            Color.RGBToHSV(pixels[45], out float shadedHue, out _, out float shadedValue);
            Assert.AreEqual(1f / 3f, shadedHue, 0.03f);
            Assert.Less(shadedValue, value * 0.7f, "shading is kept: the dark red is a dark green");
            Assert.AreEqual(grey, pixels[55], "grey has no hue to move");
            Assert.AreEqual(visor, pixels[60], "a colour away from the painted hue is left alone");

            var greys = Enumerable.Repeat(grey, 16).ToArray();
            Assert.IsFalse(PlayerColorizer.RecolorPixels(greys, Color.green), "nothing to recolour in an image with no colour");
        }

        ///// LAN discovery /////

        [UnityTest]
        public IEnumerator Discovery_FindsAServerOnThisMachine() {
            int discoveryPort = FreeUdpPort();
            _advertiser = LanAdvertiser.TryStart(discoveryPort);
            Assert.NotNull(_advertiser, "could not listen for discovery questions");
            _advertiser.SetInfo(new LanServerInfo {
                id = "test-server", name = "Friday night", map = Map, players = 3, maxPlayers = 8,
                teamCount = 2, phase = (int)LobbyPhase.Lobby, port = 7799, protocol = LanDiscovery.Protocol,
            });

            _browser = new LanBrowser(discoveryPort);
            for (int frame = 0; frame < 300 && _browser.Servers.Count == 0; frame++) {
                if (frame % 30 == 0)
                    _browser.Query();
                yield return null;
                _browser.Poll(Time.realtimeSinceStartup);
            }

            Assert.AreEqual(1, _browser.Servers.Count, "the server answered on more than one address but must be listed once");
            LanServerInfo found = _browser.Servers[0];
            Assert.AreEqual("Friday night", found.name);
            Assert.AreEqual(Map, found.map);
            Assert.AreEqual(3, found.players);
            Assert.AreEqual(8, found.maxPlayers);
            Assert.AreEqual(7799, found.port);
            Assert.AreEqual(LobbyPhase.Lobby, found.Phase);
            Assert.IsFalse(string.IsNullOrEmpty(found.address), "the browser records where the answer came from");

            _advertiser.Dispose();
            _advertiser = null;
            Assert.IsTrue(_browser.Poll(Time.realtimeSinceStartup + 60f), "a server that stopped answering drops off the list");
            Assert.AreEqual(0, _browser.Servers.Count);
        }

        ///// The lobby phase /////

        [UnityTest]
        public IEnumerator HostedLobby_SpawnsNobodyUntilTheMatchStarts() {
            // Starting the match replaces every loaded scene with the map. The test runner's own
            // objects live in the scene the run started in, so move them out of its way.
            foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects())
                Object.DontDestroyOnLoad(root);
            if (Object.FindFirstObjectByType<PlayerSpawnService>() == null)
                _spawnService = new GameObject("PlayerSpawnService", typeof(PlayerSpawnService));

            NetworkManager manager = GameSession.EnsureNetworkManager();
            Assert.NotNull(manager);
            manager.TransportManager.Transport.SetPort((ushort)FreeUdpPort());

            LobbySettings settings = LobbySettings.Default(Map, "Test lobby");
            settings.teamCount = 2;
            settings.palette = 1;
            GameSession.HostLobby(manager, settings, advertise: false);

            Lobby lobby = Lobby.Instance;
            for (int frame = 0; frame < 600 && lobby.Players.Count == 0; frame++)
                yield return null;
            Assert.AreEqual(LobbyPhase.Lobby, lobby.Phase);
            Assert.AreEqual(1, lobby.Players.Count, "the host is in their own lobby");
            Assert.AreEqual(8 + Lobby.SpareConnections, manager.TransportManager.Transport.GetMaximumClients(),
                "the player limit is set on the transport, with room for the login check to tell a joiner the game is full");

            // The host's client learns its connection id once it is authenticated, after the
            // server has already added it to the roster.
            LobbyPlayer host = default;
            for (int frame = 0; frame < 600 && !lobby.TryGetLocalPlayer(out host); frame++)
                yield return null;
            Assert.IsTrue(lobby.TryGetLocalPlayer(out host),
                $"the host's client knows which roster entry is its own (local id {lobby.LocalClientId}, roster " +
                string.Join(",", lobby.Players.Select(p => p.clientId)) + ")");
            Assert.IsTrue(host.isHost);
            Assert.AreEqual(0, host.slot);
            Assert.AreEqual(0, host.team, "the first player of a team game is put on the first team");
            Assert.IsEmpty(Object.FindObjectsByType<NetworkedCharacter>(FindObjectsSortMode.None), "nobody has a character in the lobby");

            lobby.RequestTeam(1);
            for (int frame = 0; frame < 120 && host.team != 1; frame++) {
                yield return null;
                lobby.TryGetLocalPlayer(out host);
            }
            Assert.AreEqual(1, host.team, "a player can change team in the lobby");

            Assert.IsTrue(lobby.ServerStartMatch());
            NetworkedCharacter owned = null;
            for (int frame = 0; frame < 3600 && owned == null; frame++) {
                yield return null;
                owned = Object.FindObjectsByType<NetworkedCharacter>(FindObjectsSortMode.None).FirstOrDefault(c => c.IsOwner);
            }
            Assert.NotNull(owned, "no owned player after the match started");
            Assert.AreEqual(LobbyPhase.InMatch, lobby.Phase);
            Assert.IsTrue(SceneManager.GetSceneByName(Map).isLoaded);
            Assert.AreEqual(Map, owned.gameObject.scene.name, "the character lives in the match scene");
            Assert.AreEqual(1, owned.Team);
            Assert.AreEqual(1, owned.PaletteIndex);
            Assert.AreEqual(1, owned.ColorIndex, "in a team game the character wears the team's colour");
            Assert.AreEqual(1, Object.FindObjectsByType<NetworkedCharacter>(FindObjectsSortMode.None).Length, "one character per player");
        }

        private static int FreeUdpPort() {
            using (var socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
                return ((IPEndPoint)socket.Client.LocalEndPoint).Port;
        }

        [UnityTearDown]
        public IEnumerator TearDown() {
            _advertiser?.Dispose();
            _advertiser = null;
            _browser?.Dispose();
            _browser = null;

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

            // The map replaced every other scene; leave an empty one behind for the next test.
            Scene map = SceneManager.GetSceneByName(Map);
            if (map.isLoaded) {
                SceneManager.CreateScene("AfterLobbyTest");
                yield return SceneManager.UnloadSceneAsync(map);
            }
            yield return null;
        }
    }
}
