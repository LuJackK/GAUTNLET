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
    // The lobby: who is in a session, on which slot and team, in which colour; who owns it and
    // that only they can change it; the hub, the match and the way back; and that a server can be
    // found on the local network.
    public class LobbyTests {
        private const string Map = "Map1";
        // A second map in the build's scene list, for the random pick.
        private const string OtherMap = "Map2";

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
        public void Names_LoseTagsAndControlCharacters() {
            Assert.AreEqual("size=400Huge/size", LobbyRules.CleanName("<size=400>Huge</size>", "x"), "no rich text tags in a name");
            Assert.AreEqual("AB", LobbyRules.CleanName("A\nB\t", "x"));
            Assert.AreEqual("fallback", LobbyRules.CleanName("<>\n", "fallback"), "nothing left is no name");
            Assert.AreEqual("Ana", LobbyRules.CleanName("  Ana  ", "x"));
            Assert.AreEqual(LobbyRules.MaxNameLength, LobbyRules.CleanName(new string('a', 40), "x").Length);
            Assert.AreEqual("bbold game", new LobbySettings { name = "<b>bold game" }.Sanitized().name, "the session's name too");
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
                hasPassword = true, build = "abc1234", netProtocol = NetProtocol.Version,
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
            Assert.IsTrue(found.hasPassword, "the list can mark a game that needs a password");
            Assert.AreEqual("abc1234", found.build);
            Assert.AreEqual(NetProtocol.Version, found.netProtocol);
            Assert.IsFalse(string.IsNullOrEmpty(found.address), "the browser records where the answer came from");

            // The host clears the password: the list follows.
            _advertiser.SetInfo(new LanServerInfo {
                id = "test-server", name = "Friday night", map = Map, players = 3, maxPlayers = 8,
                teamCount = 2, phase = (int)LobbyPhase.Lobby, port = 7799, protocol = LanDiscovery.Protocol,
                hasPassword = false, build = "abc1234", netProtocol = NetProtocol.Version,
            });
            bool changed = false;
            for (int frame = 0; frame < 300 && !changed; frame++) {
                if (frame % 30 == 0)
                    _browser.Query();
                yield return null;
                changed = _browser.Poll(Time.realtimeSinceStartup);
            }
            Assert.IsTrue(changed, "a changed answer counts as a change");
            Assert.IsFalse(_browser.Servers[0].hasPassword);

            _advertiser.Dispose();
            _advertiser = null;
            Assert.IsTrue(_browser.Poll(Time.realtimeSinceStartup + 60f), "a server that stopped answering drops off the list");
            Assert.AreEqual(0, _browser.Servers.Count);
        }


        [Test]
        public void Discovery_SaysWhichGamesThisBuildCanJoin() {
            var server = new LanServerInfo { build = "abc1234", netProtocol = NetProtocol.Version, players = 2, maxPlayers = 8 };
            Assert.IsNull(server.VersionProblem("abc1234", NetProtocol.Version));
            StringAssert.Contains("abc1234", server.VersionProblem("def5678", NetProtocol.Version), "another build is named");
            Assert.IsNull(server.VersionProblem("editor", NetProtocol.Version), "the editor joins any build of its protocol");
            StringAssert.Contains("protocol", server.VersionProblem("editor", NetProtocol.Version + 1));
            Assert.IsNull(new LanServerInfo().VersionProblem("def5678", NetProtocol.Version), "no build in the answer: the login check decides");

            Assert.IsFalse(server.IsFull);
            server.players = 8;
            Assert.IsTrue(server.IsFull);
            Assert.IsFalse(new LanServerInfo().IsFull, "an answer with no limit is not a full game");
        }

        ///// Joining /////

        [UnityTest]
        public IEnumerator Join_CancelStopsAnAttemptStillConnectingAndTheGamePortComesBack() {
            NetworkManager manager = GameSession.EnsureNetworkManager();
            Assert.NotNull(manager);
            FishNet.Transporting.Transport transport = manager.TransportManager.Transport;

            // Nobody listens there, so the attempt stays in Connecting until it is cancelled.
            ushort elsewhere = (ushort)FreeUdpPort();
            GameSession.Join(manager, "127.0.0.1", elsewhere);
            Assert.AreEqual(elsewhere, transport.GetPort(), "a join with a port uses it");
            Assert.IsTrue(GameSession.ClientActive(manager), "the attempt is under way");

            // The Connecting screen's Cancel.
            GameSession.Leave(manager);
            for (int frame = 0; frame < 300 && GameSession.ClientActive(manager); frame++)
                yield return null;
            Assert.IsFalse(GameSession.ClientActive(manager), "Cancel stops an attempt that has not connected yet");
            Assert.IsFalse(manager.ClientManager.Started);
            Assert.IsNull(JoinStatus.Describe(), "a cancelled join has nothing to explain");

            // The next host, or a join by address alone, is on the game's own port again.
            GameSession.UseDefaultPort(manager);
            Assert.AreEqual(GameSession.PrefabPort, transport.GetPort());
            Assert.AreNotEqual(elsewhere, transport.GetPort());
        }

        ///// Ownership /////

        [Test]
        public void Roster_OwnerIsTheFirstToJoinAndPassesOnByJoinOrder() {
            var roster = new LobbyRoster();
            Assert.IsFalse(roster.UpdateOwner(true), "an empty lobby has no owner to change");
            Assert.AreEqual(-1, roster.OwnerId);

            roster.Add(10, "A", false, 0);
            roster.Add(11, "B", false, 0);
            roster.Add(12, "C", false, 0);
            Assert.IsTrue(roster.UpdateOwner(true));
            Assert.AreEqual(10, roster.OwnerId, "on a dedicated server the first to join owns the lobby");
            Assert.IsTrue(roster.IsOwner(10));
            Assert.IsFalse(roster.IsOwner(11));
            Assert.AreEqual(1, roster.Players.Count(p => p.isOwner), "one owner");

            // B leaves and D takes B's slot; D still joined after C.
            roster.Remove(11);
            roster.Add(13, "D", false, 0);
            Assert.AreEqual(1, roster.Players.First(p => p.clientId == 13).slot, "D gets the freed slot");
            roster.UpdateOwner(true);
            Assert.AreEqual(10, roster.OwnerId, "a newcomer does not take over");

            roster.Remove(10);
            Assert.IsTrue(roster.UpdateOwner(true));
            Assert.AreEqual(12, roster.OwnerId, "the next by join order, not by slot");

            roster.Add(10, "A again", false, 0);
            roster.UpdateOwner(true);
            Assert.AreEqual(12, roster.OwnerId, "someone who comes back joins at the end of the line");

            roster.Remove(12);
            roster.UpdateOwner(true);
            Assert.AreEqual(13, roster.OwnerId);
            roster.Remove(13);
            roster.Remove(10);
            roster.UpdateOwner(true);
            Assert.AreEqual(-1, roster.OwnerId, "nobody owns an empty lobby");
        }

        [Test]
        public void Roster_APlayerHostOwnsTheirLobby() {
            var roster = new LobbyRoster();
            roster.Add(5, "Remote", false, 0);
            roster.Add(6, "Host", true, 0);
            roster.UpdateOwner(true);
            Assert.AreEqual(6, roster.OwnerId, "the host owns their lobby whoever came first");

            roster.SetHost(6, false);
            roster.UpdateOwner(true);
            Assert.AreEqual(5, roster.OwnerId);

            Assert.IsTrue(roster.UpdateOwner(false));
            Assert.AreEqual(-1, roster.OwnerId, "a dedicated server outside lobby mode has no owner");
        }

        [Test]
        public void Requests_SessionChangesAreTheOwnersAlone() {
            Assert.IsFalse(LobbyRequests.OwnerOnly(LobbyRequestKind.SetName));
            Assert.IsFalse(LobbyRequests.OwnerOnly(LobbyRequestKind.SetTeam));
            Assert.IsTrue(LobbyRequests.OwnerOnly(LobbyRequestKind.SetSettings));
            Assert.IsTrue(LobbyRequests.OwnerOnly(LobbyRequestKind.StartMatch));
            Assert.IsTrue(LobbyRequests.OwnerOnly(LobbyRequestKind.ReturnToLobby));
            Assert.IsTrue(LobbyRequests.OwnerOnly(LobbyRequestKind.Kick));

            Assert.IsTrue(LobbyRules.IsPlayableMap("Map1", null));
            Assert.IsFalse(LobbyRules.IsPlayableMap(LobbyRules.HubSceneName, null), "the hub is not a map");
            Assert.IsFalse(LobbyRules.IsPlayableMap(LobbyRules.MenuSceneName, null));
            Assert.IsFalse(LobbyRules.IsPlayableMap("", null));
            Assert.IsFalse(LobbyRules.IsPlayableMap("NotInTheBuild", Application.CanStreamedLevelBeLoaded));
            Assert.IsTrue(Application.CanStreamedLevelBeLoaded(LobbyRules.HubSceneName), "the hub is in the build's scene list");
        }

        ///// The lobby phase in the hub /////

        [UnityTest]
        public IEnumerator HostedLobby_PlaysInTheHubThenTheMatchThenTheHubAgain() {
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

            LobbySettings settings = LobbySettings.Default(Map, "Test lobby");
            settings.teamCount = 2;
            settings.palette = 1;
            GameSession.HostLobby(manager, settings, advertise: false);

            Lobby lobby = Lobby.Instance;
            LobbyPlayer host = default;
            for (int frame = 0; frame < 1200 && !(lobby.InHub && lobby.TryGetLocalPlayer(out host)); frame++)
                yield return null;
            Assert.AreEqual(LobbyPhase.Lobby, lobby.Phase);
            Assert.IsTrue(lobby.InHub, "a hosted lobby is played in the hub");
            Assert.IsTrue(lobby.HubEnabled);
            Assert.IsTrue(SceneManager.GetSceneByName(LobbyRules.HubSceneName).isLoaded);
            Assert.AreEqual(1, lobby.Players.Count, "the host is in their own lobby");
            Assert.AreEqual(8 + Lobby.SpareConnections, manager.TransportManager.Transport.GetMaximumClients(),
                "the player limit is set on the transport, with room for the login check to tell a joiner the game is full");
            Assert.IsTrue(lobby.TryGetLocalPlayer(out host),
                $"the host's client knows which roster entry is its own (local id {lobby.LocalClientId}, roster " +
                string.Join(",", lobby.Players.Select(p => p.clientId)) + ")");
            Assert.IsTrue(host.isHost);
            Assert.IsTrue(host.isOwner, "the host owns their lobby");
            Assert.IsTrue(lobby.IsLocalOwner);
            Assert.AreEqual(0, host.slot);
            Assert.AreEqual(0, host.team, "the first player of a team game is put on the first team");

            NetworkedCharacter owned = null;
            yield return WaitForOwnedCharacterIn(LobbyRules.HubSceneName, c => owned = c);
            Assert.NotNull(owned, "the host has a character in the hub");

            lobby.RequestTeam(1);
            for (int frame = 0; frame < 120 && host.team != 1; frame++) {
                yield return null;
                lobby.TryGetLocalPlayer(out host);
            }
            Assert.AreEqual(1, host.team, "a player can change team in the lobby");

            // Someone who is not the owner cannot change the session, even by sending the request.
            LobbyPlayer stranger = lobby.Roster.Add(900, "Stranger", false, lobby.Settings.teamCount);
            Assert.IsFalse(stranger.isOwner);
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex(@"Ignored StartMatch from client 900"));
            Assert.IsFalse(lobby.ServerHandleRequest(900, new LobbyRequestBroadcast { kind = LobbyRequestKind.StartMatch }));
            LobbySettings forged = lobby.Settings;
            forged.friendlyFire = true;
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex(@"Ignored SetSettings from client 900"));
            Assert.IsFalse(lobby.ServerHandleRequest(900, new LobbyRequestBroadcast { kind = LobbyRequestKind.SetSettings, settings = forged }));
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex(@"Ignored Kick from client 900"));
            Assert.IsFalse(lobby.ServerHandleRequest(900, new LobbyRequestBroadcast { kind = LobbyRequestKind.Kick, value = host.clientId }));
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex(@"Ignored ReturnToLobby from client 900"));
            Assert.IsFalse(lobby.ServerHandleRequest(900, new LobbyRequestBroadcast { kind = LobbyRequestKind.ReturnToLobby }));
            Assert.AreEqual(LobbyPhase.Lobby, lobby.Phase);
            Assert.IsFalse(lobby.Settings.friendlyFire, "the stranger's rules were not applied");
            Assert.IsTrue(lobby.Roster.Remove(900));

            // The owner changes the rules through the same request path.
            LobbySettings rules = lobby.Settings;
            rules.friendlyFire = true;
            rules.map = LobbyRules.HubSceneName;   // not a map; the server keeps the current one
            lobby.RequestSettings(rules);
            for (int frame = 0; frame < 120 && !lobby.Settings.friendlyFire; frame++)
                yield return null;
            Assert.IsTrue(lobby.Settings.friendlyFire, "the owner's rule change was applied");
            Assert.AreEqual(Map, lobby.Settings.map, "the hub cannot be chosen as the map");

            lobby.RequestStartMatch();
            owned = null;
            yield return WaitForOwnedCharacterIn(Map, c => owned = c);
            Assert.NotNull(owned, "no owned player in the map after the match started");
            Assert.AreEqual(LobbyPhase.InMatch, lobby.Phase);
            Assert.IsFalse(lobby.InHub);
            Assert.IsFalse(SceneManager.GetSceneByName(LobbyRules.HubSceneName).isLoaded, "the map replaced the hub");
            Assert.AreEqual(1, owned.Team);
            Assert.AreEqual(1, owned.PaletteIndex);
            Assert.AreEqual(1, owned.ColorIndex, "in a team game the character wears the team's colour");
            Assert.AreEqual(1, Object.FindObjectsByType<NetworkedCharacter>(FindObjectsSortMode.None).Length, "one character per player");
            Assert.AreEqual(Map, lobby.CurrentMap, "the map being played is known");
            Assert.AreEqual(Map, lobby.LastMap);

            // Teams are fixed once the match runs, even for a request the screen would not send.
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex(@"Ignored SetTeam from client"));
            Assert.IsFalse(lobby.ServerHandleRequest(host.clientId, new LobbyRequestBroadcast { kind = LobbyRequestKind.SetTeam, value = 0 }));
            lobby.TryGetLocalPlayer(out host);
            Assert.AreEqual(1, host.team, "no team switch mid-match");

            lobby.RequestReturnToLobby();
            owned = null;
            yield return WaitForOwnedCharacterIn(LobbyRules.HubSceneName, c => owned = c);
            Assert.NotNull(owned, "back in the hub with a character");
            Assert.AreEqual(LobbyPhase.Lobby, lobby.Phase);
            Assert.IsTrue(lobby.InHub);
            Assert.IsFalse(SceneManager.GetSceneByName(Map).isLoaded, "the hub replaced the map");
            Assert.AreEqual(1, Object.FindObjectsByType<NetworkedCharacter>(FindObjectsSortMode.None).Length, "still one character");
            Assert.AreEqual(string.Empty, lobby.CurrentMap, "no map is played in the hub");

            // A pool of the map just played and another: the server picks the other one. A pool
            // map the build does not have is dropped from the request.
            rules = lobby.Settings;
            rules.mapMode = MapMode.Pool;
            rules.mapPool = new[] { Map, OtherMap, "NoSuchMap" };
            lobby.RequestSettings(rules);
            for (int frame = 0; frame < 120 && lobby.Settings.mapMode != MapMode.Pool; frame++)
                yield return null;
            Assert.AreEqual(MapMode.Pool, lobby.Settings.mapMode);
            CollectionAssert.AreEqual(new[] { Map, OtherMap }, lobby.Settings.mapPool);
            Assert.AreEqual(OtherMap, lobby.ServerPickNextMap(lobby.LastMap), "not the map just played");

            lobby.RequestStartMatch();
            owned = null;
            yield return WaitForOwnedCharacterIn(OtherMap, c => owned = c);
            Assert.NotNull(owned, "the picked map is loaded and played");
            Assert.AreEqual(OtherMap, lobby.CurrentMap);
            Assert.AreEqual(Map, lobby.Settings.map, "the specific map is kept to switch back to");
        }

        private static IEnumerator WaitForOwnedCharacterIn(string scene, System.Action<NetworkedCharacter> found) {
            for (int frame = 0; frame < 3600; frame++) {
                NetworkedCharacter character = Object.FindObjectsByType<NetworkedCharacter>(FindObjectsSortMode.None)
                    .FirstOrDefault(c => c.IsOwner && c.gameObject.scene.name == scene);
                if (character != null) {
                    found(character);
                    yield break;
                }
                yield return null;
            }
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
            GameSession.ReturnToMenuWhenSessionEnds = true;

            // The hub or the map replaced every other scene; leave an empty one behind for the next test.
            Scene hub = SceneManager.GetSceneByName(LobbyRules.HubSceneName);
            Scene map = SceneManager.GetSceneByName(Map);
            Scene other = SceneManager.GetSceneByName(OtherMap);
            if (hub.isLoaded || map.isLoaded || other.isLoaded)
                SceneManager.CreateScene("AfterLobbyTest");
            if (hub.isLoaded) yield return SceneManager.UnloadSceneAsync(hub);
            if (map.isLoaded) yield return SceneManager.UnloadSceneAsync(map);
            if (other.isLoaded) yield return SceneManager.UnloadSceneAsync(other);
            yield return null;
        }
    }
}
