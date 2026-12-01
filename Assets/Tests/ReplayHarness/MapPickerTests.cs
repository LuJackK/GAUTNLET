using System.Collections.Generic;
using System.Linq;
using GAUNTLET.Networking;
using NUnit.Framework;

namespace Fragsurf.ReplayHarness {
    // Random maps: which maps the settings allow, that the pick is fair and never repeats the
    // last map while there is another, that the settings and the server's arguments for it are
    // kept in range.
    public class MapPickerTests {
        private static readonly string[] BuildMaps = { "Map1", "Map2", "Map3" };

        private static bool InBuild(string scene) => BuildMaps.Contains(scene) || scene == LobbyRules.HubSceneName ||
                                                     scene == LobbyRules.TutorialSceneName;

        ///// Candidates /////

        [Test]
        public void Candidates_FollowTheMapMode() {
            var specific = new LobbySettings { map = "Map2" };
            CollectionAssert.AreEqual(new[] { "Map2" }, MapPicker.Candidates(specific, BuildMaps, InBuild));

            var random = new LobbySettings { map = "Map2", mapMode = MapMode.Random };
            CollectionAssert.AreEqual(BuildMaps, MapPicker.Candidates(random, BuildMaps, InBuild));

            var pool = new LobbySettings { mapMode = MapMode.Pool, mapPool = new[] { "Map3", "Map1", "Gone" } };
            CollectionAssert.AreEqual(new[] { "Map3", "Map1" }, MapPicker.Candidates(pool, BuildMaps, InBuild),
                                      "a pool map not in the build is left out; the pool's order is kept");

            var missing = new LobbySettings { map = "Gone" };
            Assert.IsEmpty(MapPicker.Candidates(missing, BuildMaps, InBuild), "a specific map not in the build is nothing to play");
            Assert.IsEmpty(MapPicker.Candidates(random, null, InBuild), "Random with no maps in the build is nothing to play");
        }

        [Test]
        public void RandomCandidates_LeaveOutTheTutorialTheHubAndDevScenes() {
            Assert.IsTrue(LobbyRules.IsRandomCandidate("Map1", "Assets/Scenes/Maps/Map1.unity", InBuild));
            Assert.IsFalse(LobbyRules.IsRandomCandidate("Tutorial", "Assets/Scenes/Maps/Tutorial.unity", InBuild));
            Assert.IsFalse(LobbyRules.IsRandomCandidate("LobbyHub", "Assets/Scenes/Maps/LobbyHub.unity", InBuild));
            Assert.IsFalse(LobbyRules.IsRandomCandidate("MenuScreen", "Assets/Scenes/MenuScreen.unity", null));
            Assert.IsFalse(LobbyRules.IsRandomCandidate("TestLevel1", "Assets/Scenes/Dev/TestLevel1.unity", null));
            Assert.IsFalse(LobbyRules.IsRandomCandidate("Map9", "Assets/Scenes/Maps/Map9.unity", InBuild), "not in the build");
            Assert.IsTrue(LobbyRules.IsRandomCandidate("Map2", null, InBuild), "no path known: the name decides");
        }

        ///// Pick /////

        [Test]
        public void Pick_NeverRepeatsThePreviousMapWhileThereIsAnother() {
            var picker = new MapPicker(seed: 1);
            string previous = "Map1";
            for (int i = 0; i < 200; i++) {
                string next = picker.Pick(BuildMaps, previous);
                Assert.AreNotEqual(previous, next, $"pick {i}");
                CollectionAssert.Contains(BuildMaps, next);
                previous = next;
            }

            Assert.AreEqual("Map1", new MapPicker(seed: 1).Pick(new[] { "Map1" }, "Map1"),
                            "the only map is played again rather than nothing");
        }

        [Test]
        public void Pick_ReachesEveryCandidate() {
            var picker = new MapPicker(seed: 7);
            var counts = new Dictionary<string, int>();
            for (int i = 0; i < 3000; i++) {
                string map = picker.Pick(BuildMaps);
                counts[map] = counts.TryGetValue(map, out int n) ? n + 1 : 1;
            }
            Assert.AreEqual(3, counts.Count, "every map comes up");
            foreach (KeyValuePair<string, int> count in counts)
                Assert.That(count.Value, Is.InRange(850, 1150), $"{count.Key} is picked about a third of the time");
        }

        [Test]
        public void Pick_IsRepeatableWithASeed() {
            var a = new MapPicker(seed: 42);
            var b = new MapPicker(seed: 42);
            for (int i = 0; i < 20; i++)
                Assert.AreEqual(a.Pick(BuildMaps, "Map2"), b.Pick(BuildMaps, "Map2"));
        }

        [Test]
        public void Pick_SkipsMapsThatCannotHostUnlessNoneCan() {
            var picker = new MapPicker(seed: 3);
            for (int i = 0; i < 50; i++)
                Assert.AreEqual("Map3", picker.Pick(BuildMaps, null, map => map == "Map3"));

            Assert.AreEqual("Map2", picker.Pick(BuildMaps, "Map3", map => map != "Map1"),
                            "the previous map is still avoided among those that can host");
            CollectionAssert.Contains(BuildMaps, picker.Pick(BuildMaps, null, map => false),
                                      "when no map can host, any map is better than no match");
            Assert.IsNull(picker.Pick(new string[0]), "nothing to pick from");
            Assert.IsNull(picker.Pick(null));
        }

        ///// Settings /////

        [Test]
        public void Settings_KeepTheMapModeInRange() {
            LobbySettings pool = new LobbySettings {
                mapMode = MapMode.Pool,
                mapPool = new[] { " Map1 ", "Map1", "", null, LobbyRules.HubSceneName, LobbyRules.MenuSceneName, "Map2" },
            }.Sanitized();
            Assert.AreEqual(MapMode.Pool, pool.mapMode);
            CollectionAssert.AreEqual(new[] { "Map1", "Map2" }, pool.mapPool, "trimmed, no blanks, repeats, menu or hub");

            LobbySettings empty = new LobbySettings { mapMode = MapMode.Pool, mapPool = new[] { "", LobbyRules.HubSceneName } }.Sanitized();
            Assert.AreEqual(MapMode.Random, empty.mapMode, "an empty pool becomes Random");
            Assert.IsNotNull(empty.mapPool);

            Assert.AreEqual(MapMode.Specific, new LobbySettings { mapMode = (MapMode)9 }.Sanitized().mapMode, "an unknown mode is Specific");
            Assert.IsNotNull(new LobbySettings().Sanitized().mapPool, "never null once sanitized");

            string[] big = Enumerable.Range(0, 100).Select(i => $"Map{i}").ToArray();
            Assert.AreEqual(LobbyRules.MaxMapPoolSize, new LobbySettings { mapMode = MapMode.Pool, mapPool = big }.Sanitized().mapPool.Length);

            LobbySettings random = new LobbySettings { map = "Map2", mapMode = MapMode.Random, mapPool = new[] { "Map1" } }.Sanitized();
            Assert.AreEqual("Map2", random.map, "Random keeps the specific map to go back to");
            CollectionAssert.AreEqual(new[] { "Map1" }, random.mapPool, "and the pool");
        }

        [Test]
        public void MapLabel_SaysRandomUntilAMapIsPicked() {
            Assert.AreEqual("Map1", LobbyRules.MapLabel(new LobbySettings { map = "Map1" }));
            Assert.AreEqual(LobbyRules.RandomMapName, LobbyRules.MapLabel(new LobbySettings { map = "Map1", mapMode = MapMode.Random }));
            Assert.AreEqual("Random: Map1, Map3",
                            LobbyRules.MapLabel(new LobbySettings { mapMode = MapMode.Pool, mapPool = new[] { "Map1", "Map3" } }));
        }

        ///// Dedicated server arguments /////

        [Test]
        public void ServerOptions_ReadRandomAndPool() {
            DedicatedServerOptions random = DedicatedServerOptions.Parse(new[] { "-server", "-map", "RANDOM" }, false);
            Assert.IsNull(random.Error);
            Assert.AreEqual(MapMode.Random, random.MapMode);
            Assert.AreEqual(DedicatedServerOptions.DefaultMap, random.Map, "the lobby's fallback map stays the default");
            Assert.AreEqual(MapMode.Random, random.ToLobbySettings().mapMode);

            DedicatedServerOptions pool = DedicatedServerOptions.Parse(new[] { "-server", "-mappool", "Map1, Map3,,Map2" }, false);
            Assert.IsNull(pool.Error);
            Assert.AreEqual(MapMode.Pool, pool.MapMode);
            CollectionAssert.AreEqual(new[] { "Map1", "Map3", "Map2" }, pool.MapPool);
            LobbySettings rules = pool.ToLobbySettings();
            Assert.AreEqual(MapMode.Pool, rules.mapMode);
            CollectionAssert.AreEqual(new[] { "Map1", "Map3", "Map2" }, rules.mapPool);

            DedicatedServerOptions specific = DedicatedServerOptions.Parse(new[] { "-server", "-map", "Map2" }, false);
            Assert.AreEqual(MapMode.Specific, specific.MapMode);
            Assert.AreEqual("Map2", specific.Map);
            Assert.IsEmpty(specific.MapPool);

            Assert.IsNotNull(DedicatedServerOptions.Parse(new[] { "-server", "-map", "random", "-mappool", "Map1,Map2" }, false).Error);
            Assert.IsNotNull(DedicatedServerOptions.Parse(new[] { "-server", "-mappool", ",," }, false).Error);
            Assert.IsNotNull(DedicatedServerOptions.Parse(new[] { "-server", "-mappool" }, false).Error);
        }
    }
}
