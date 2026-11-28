using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using FishNet.Managing;
using FishNet.Managing.Object;
using FishNet.Transporting;
using Fragsurf.Movement;
using GAUNTLET.Networking;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Fragsurf.ReplayHarness {
    // The login check (build, protocol, password, player limit, stalled and repeated
    // connections), the server-side input bounds, and the dedicated server's internet defaults.
    public class LoginCheckTests {
        private readonly List<GameObject> _objects = new List<GameObject>();
        private readonly List<ScriptableObject> _collections = new List<ScriptableObject>();

        ///// The decision /////

        private static JoinPolicy Policy(string build = "abc1234", string password = null, bool rejectEditor = true, int maxPlayers = 8) {
            return new JoinPolicy { serverBuild = build, serverProtocol = NetProtocol.Version, password = password,
                                    rejectEditorClients = rejectEditor, maxPlayers = maxPlayers };
        }

        [Test]
        public void JoinCheck_SameBuildPasses() {
            Assert.AreEqual(JoinRejection.None, JoinCheck.Evaluate(Policy(), "abc1234", NetProtocol.Version, null, 0));
            Assert.AreEqual(JoinRejection.None, JoinCheck.Evaluate(Policy(build: "editor"), "editor", NetProtocol.Version, "", 3));
        }

        [Test]
        public void JoinCheck_RefusesAnotherBuildUnlessOneSideIsTheEditor() {
            Assert.AreEqual(JoinRejection.Build, JoinCheck.Evaluate(Policy(), "def5678", NetProtocol.Version, null, 0));
            Assert.AreEqual(JoinRejection.Build, JoinCheck.Evaluate(Policy(), "abc1234-dirty", NetProtocol.Version, null, 0),
                "a dirty build is a different build");
            Assert.AreEqual(JoinRejection.None, JoinCheck.Evaluate(Policy(build: "editor"), "def5678", NetProtocol.Version, null, 0),
                "an editor host lets any build of the same protocol in");
            Assert.AreEqual(JoinRejection.None, JoinCheck.Evaluate(Policy(rejectEditor: false), "editor", NetProtocol.Version, null, 0),
                "a player host lets editor clients in");
            Assert.AreEqual(JoinRejection.EditorClient, JoinCheck.Evaluate(Policy(rejectEditor: true), "editor", NetProtocol.Version, null, 0),
                "a dedicated server without -allowmismatch does not");
        }

        [Test]
        public void JoinCheck_RefusesAnotherProtocolEvenFromTheEditor() {
            Assert.AreEqual(JoinRejection.Protocol, JoinCheck.Evaluate(Policy(build: "editor"), "editor", NetProtocol.Version + 1, null, 0));
            Assert.AreEqual(JoinRejection.Protocol, JoinCheck.Evaluate(Policy(), "abc1234", NetProtocol.Version - 1, null, 0));
        }

        [Test]
        public void JoinCheck_PasswordAndPlayerLimit() {
            Assert.AreEqual(JoinRejection.Password, JoinCheck.Evaluate(Policy(password: "hunter2"), "abc1234", NetProtocol.Version, null, 0));
            Assert.AreEqual(JoinRejection.Password, JoinCheck.Evaluate(Policy(password: "hunter2"), "abc1234", NetProtocol.Version, "Hunter2", 0),
                "passwords are case sensitive");
            Assert.AreEqual(JoinRejection.None, JoinCheck.Evaluate(Policy(password: "hunter2"), "abc1234", NetProtocol.Version, "hunter2", 0));
            Assert.AreEqual(JoinRejection.None, JoinCheck.Evaluate(Policy(), "abc1234", NetProtocol.Version, "anything", 0),
                "a password sent to a server without one is ignored");
            Assert.AreEqual(JoinRejection.Full, JoinCheck.Evaluate(Policy(maxPlayers: 2), "abc1234", NetProtocol.Version, null, 2));
            Assert.AreEqual(JoinRejection.None, JoinCheck.Evaluate(Policy(maxPlayers: 2), "abc1234", NetProtocol.Version, null, 1));
        }

        [Test]
        public void JoinCheck_TellsThePlayerWhy() {
            string build = JoinCheck.Describe(JoinRejection.Build, "abc1234", "def5678", 1, 1, false);
            StringAssert.Contains("abc1234", build);
            StringAssert.Contains("def5678", build);
            Assert.AreEqual("Wrong password.", JoinCheck.Describe(JoinRejection.Password, "a", "a", 1, 1, true));
            Assert.AreEqual("This server needs a password.", JoinCheck.Describe(JoinRejection.Password, "a", "a", 1, 1, false));
            StringAssert.Contains("full", JoinCheck.Describe(JoinRejection.Full, "a", "a", 1, 1, false));
            Assert.IsNull(JoinCheck.Describe(JoinRejection.None, "a", "a", 1, 1, false));
        }

        [Test]
        public void RateLimiter_FiveAttemptsPerTenSecondsPerAddress() {
            var limiter = new ConnectionRateLimiter();
            for (int i = 0; i < 5; i++)
                Assert.IsTrue(limiter.TryAcquire("203.0.113.5", i * 0.5), $"attempt {i + 1}");
            Assert.IsFalse(limiter.TryAcquire("203.0.113.5", 3.0), "the sixth attempt within ten seconds");
            Assert.IsTrue(limiter.TryAcquire("198.51.100.7", 3.0), "another address has its own budget");
            Assert.IsFalse(limiter.TryAcquire("203.0.113.5", 9.9));
            Assert.IsTrue(limiter.TryAcquire("203.0.113.5", 10.0), "the first attempt has left the window");
            Assert.IsFalse(limiter.TryAcquire("203.0.113.5", 10.1));

            for (int i = 0; i < 100; i++)
                limiter.TryAcquire($"10.0.0.{i}", 20.0);
            limiter.TryAcquire("10.1.0.1", 100.0);
            Assert.LessOrEqual(limiter.TrackedAddresses, 1, "quiet addresses are forgotten");
        }

        ///// Input bounds /////

        [Test]
        public void InputSanitizer_LeavesEveryValidFrameUnchanged() {
            var random = new System.Random(1234);
            for (int i = 0; i < 20000; i++) {
                byte buttons = (byte)(random.Next(0, 256) & InputSanitizer.KnownButtons);
                byte justPressed = (byte)(random.Next(0, 256) & buttons);
                InputFrame frame = InputFrame.Create(random.Next(0, 100000), 42, buttons,
                    (sbyte)random.Next(-127, 128), (sbyte)random.Next(-127, 128), justPressed,
                    (float)(random.NextDouble() * 1440.0 - 720.0),
                    Mathf.Clamp((float)(random.NextDouble() * 180.0 - 90.0), -89f, 89f));
                InputFrame copy = frame;
                Assert.AreEqual(InputCorrection.None, InputSanitizer.Sanitize(ref copy, 42), frame.ToString());
                Assert.AreEqual(frame.ToString(), copy.ToString());
            }

            // The extremes a real client can produce.
            InputFrame edge = InputFrame.Create(1, 7, InputSanitizer.KnownButtons, -127, 127, InputSanitizer.KnownButtons, 180f, -89f);
            InputFrame edgeCopy = edge;
            Assert.AreEqual(InputCorrection.None, InputSanitizer.Sanitize(ref edgeCopy, 7));
            edge = InputFrame.Create(1, 7, 0, 127, -127, 0, -180f, 89f);
            edgeCopy = edge;
            Assert.AreEqual(InputCorrection.None, InputSanitizer.Sanitize(ref edgeCopy, 7));
            InputFrame empty = InputFrame.Empty(5, 7);
            Assert.AreEqual(InputCorrection.None, InputSanitizer.Sanitize(ref empty, 7));
        }

        [Test]
        public void InputSanitizer_BringsForgedValuesIntoRange() {
            var frame = new InputFrame {
                frame = 10, characterObjectId = 7, stickX = sbyte.MinValue, stickY = sbyte.MinValue,
                lookPitch100 = 12000, lookYaw100 = 27000, buttons = 0x80 | InputFrame.BTN_JUMP,
                justPressed = InputFrame.BTN_JUMP | InputFrame.BTN_DASH,
            };
            InputCorrection corrections = InputSanitizer.Sanitize(ref frame, 7);
            Assert.AreEqual(InputCorrection.Stick | InputCorrection.Pitch | InputCorrection.Yaw |
                            InputCorrection.UnknownButtons | InputCorrection.JustPressed, corrections);
            Assert.AreEqual(-127, frame.stickX);
            Assert.AreEqual(-127, frame.stickY);
            Assert.AreEqual(InputSanitizer.MaxPitch100, frame.lookPitch100);
            Assert.AreEqual(-9000, frame.lookYaw100, "270 degrees is -90");
            Assert.AreEqual(InputFrame.BTN_JUMP, frame.buttons);
            Assert.AreEqual(InputFrame.BTN_JUMP, frame.justPressed, "a press of a button that is not held is dropped");

            var low = new InputFrame { characterObjectId = 7, lookPitch100 = -32000, lookYaw100 = -32000 };
            InputSanitizer.Sanitize(ref low, 7);
            Assert.AreEqual(-InputSanitizer.MaxPitch100, low.lookPitch100);
            Assert.AreEqual(4000, low.lookYaw100, "-320 degrees is 40");

            var other = InputFrame.Create(1, 99, 0, 0, 0, 0, 0f, 0f);
            Assert.AreEqual(InputCorrection.WrongCharacter, InputSanitizer.Sanitize(ref other, 7), "someone else's character");
        }

        [Test]
        public void InputViolationCounter_KicksOnceAtTheThreshold() {
            var counter = new InputViolationCounter(3);
            Assert.IsFalse(counter.Add(InputCorrection.None), "a clean frame does not count");
            Assert.IsFalse(counter.Add(InputCorrection.Pitch));
            Assert.IsFalse(counter.Add(InputCorrection.Stick));
            Assert.IsTrue(counter.Add(InputCorrection.Yaw));
            Assert.IsFalse(counter.Add(InputCorrection.Yaw), "the kick is asked for once");
            Assert.AreEqual(InputCorrection.Pitch | InputCorrection.Stick | InputCorrection.Yaw, counter.Seen);
        }

#if UNITY_EDITOR
        [Test]
        public void PlayerPrefab_PitchLimitIsInsideTheServerBound() {
            GameObject prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player/Player.prefab");
            Assert.NotNull(prefab);
            PlayerAiming aiming = prefab.GetComponentInChildren<PlayerAiming>(true);
            Assert.NotNull(aiming);
            Assert.LessOrEqual(Mathf.RoundToInt(aiming.maxYRotation * 100f), InputSanitizer.MaxPitch100,
                "raise InputSanitizer.MaxPitch100 with the camera's pitch limit, or the server corrects valid input");
            Assert.GreaterOrEqual(Mathf.RoundToInt(aiming.minYRotation * 100f), -InputSanitizer.MaxPitch100);
        }
#endif

        ///// Server options /////

        [Test]
        public void ServerOptions_InternetDefaults() {
            DedicatedServerOptions plain = DedicatedServerOptions.Parse(new[] { "-server" }, false);
            Assert.IsFalse(plain.Advertise, "a dedicated server does not answer LAN searches unless told to");
            Assert.AreEqual(string.Empty, plain.Password);
            Assert.IsFalse(plain.AllowMismatch);
            Assert.IsFalse(plain.Diagnostics);
            Assert.IsFalse(plain.LobbyMode, "a match from the start is the default");

            Assert.IsTrue(DedicatedServerOptions.Parse(new[] { "-server", "-lan" }, false).Advertise);
            Assert.IsFalse(DedicatedServerOptions.Parse(new[] { "-server", "-lan", "-nodiscovery" }, false).Advertise, "-nodiscovery wins");

            DedicatedServerOptions all = DedicatedServerOptions.Parse(
                new[] { "-server", "-password", "s3cret", "-allowmismatch", "-diagnostics", "-lobby" }, false);
            Assert.IsNull(all.Error);
            Assert.AreEqual("s3cret", all.Password);
            Assert.IsTrue(all.AllowMismatch);
            Assert.IsTrue(all.Diagnostics);
            Assert.IsTrue(all.LobbyMode);

            Assert.AreEqual("fromenv", DedicatedServerOptions.Parse(new[] { "-server" }, false, "fromenv").Password);
            Assert.AreEqual("arg", DedicatedServerOptions.Parse(new[] { "-server", "-password", "arg" }, false, "fromenv").Password,
                "-password wins over the environment");
            Assert.IsNotNull(DedicatedServerOptions.Parse(new[] { "-server", "-password" }, false).Error);
        }

        [Test]
        public void Diagnostics_NeedTheFlagOnAServer() {
            Assert.IsTrue(DiagnosticsPolicy.IsAllowed(new[] { "GAUTNLET.exe" }, false), "a player or LAN host");
            Assert.IsFalse(DiagnosticsPolicy.IsAllowed(new[] { "GAUTNLET.exe", "-server" }, false));
            Assert.IsFalse(DiagnosticsPolicy.IsAllowed(new[] { "server.x86_64" }, true), "a Dedicated Server build");
            Assert.IsTrue(DiagnosticsPolicy.IsAllowed(new[] { "GAUTNLET.exe", "-server", "-diagnostics" }, false));
            Assert.IsTrue(DiagnosticsPolicy.IsAllowed(new[] { "server.x86_64", "-DIAGNOSTICS" }, true));
        }

        [Test]
        public void TestServer_LaunchOptionAndAddresses() {
            Assert.AreEqual("play.example.test:7771", TestServerConfig.FromArguments(new[] { "x.exe", "-testserver", "play.example.test:7771" }));
            Assert.IsNull(TestServerConfig.FromArguments(new[] { "x.exe", "-testserver" }));
            Assert.IsNull(TestServerConfig.FromArguments(new[] { "x.exe", "-testserver", "-server" }));

            GameSession.ParseAddress("play.example.test:7771", out string host, out ushort? port);
            Assert.AreEqual("play.example.test", host);
            Assert.AreEqual((ushort)7771, port);

            IPAddress picked = GameSession.PickAddress(new[] { IPAddress.IPv6Loopback, IPAddress.Parse("192.0.2.4") });
            Assert.AreEqual(IPAddress.Parse("192.0.2.4"), picked, "IPv4 first: the server listens on IPv4");
            Assert.AreEqual(IPAddress.IPv6Loopback, GameSession.PickAddress(new[] { IPAddress.IPv6Loopback }));
            Assert.IsNull(GameSession.PickAddress(new IPAddress[0]));
        }

        ///// Over a real socket /////

        [UnityTest]
        public IEnumerator Socket_MismatchedBuildIsRefusedWithBothBuildsNamed() {
            ushort port = FreePort();
            GauntletAuthenticator serverAuth;
            NetworkManager server = MakeServer(port, out serverAuth, Policy(build: null, rejectEditor: true));
            serverAuth.BuildIdOverride = "abc1234";
            NetworkManager client = MakeClient("MismatchClient", out GauntletAuthenticator clientAuth);
            clientAuth.BuildIdOverride = "def5678";

            JoinStatus.BeginAttempt($"127.0.0.1:{port}");
            Assert.IsTrue(client.ClientManager.StartConnection("127.0.0.1", port));
            yield return Until(() => !client.ClientManager.Started && JoinStatus.ServerMessage != null, "the refusal", 8f);

            StringAssert.Contains("abc1234", JoinStatus.Describe());
            StringAssert.Contains("def5678", JoinStatus.Describe());
            Assert.IsFalse(server.ServerManager.Clients.Values.Any(c => c.IsAuthenticated), "nobody got in");
        }

        [UnityTest]
        public IEnumerator Socket_WrongPasswordIsRefusedAndTheRightOneGetsIn() {
            ushort port = FreePort();
            NetworkManager server = MakeServer(port, out _, Policy(build: null, password: "letmein", rejectEditor: false));

            NetworkManager wrong = MakeClient("WrongPassword", out GauntletAuthenticator wrongAuth);
            wrongAuth.ClientPassword = "guess";
            JoinStatus.BeginAttempt("wrong");
            Assert.IsTrue(wrong.ClientManager.StartConnection("127.0.0.1", port));
            yield return Until(() => !wrong.ClientManager.Started && JoinStatus.ServerMessage != null, "the refusal", 8f);
            Assert.AreEqual("Wrong password.", JoinStatus.Describe());

            NetworkManager right = MakeClient("RightPassword", out GauntletAuthenticator rightAuth);
            rightAuth.ClientPassword = "letmein";
            JoinStatus.BeginAttempt("right");
            Assert.IsTrue(right.ClientManager.StartConnection("127.0.0.1", port));
            yield return Until(() => right.ClientManager.Connection != null && right.ClientManager.Connection.IsAuthenticated, "authentication", 8f);
            Assert.IsTrue(JoinStatus.Authenticated);
            Assert.AreEqual(1, server.ServerManager.Clients.Values.Count(c => c.IsAuthenticated));
        }

        [UnityTest]
        public IEnumerator Socket_FullServerSaysSo() {
            ushort port = FreePort();
            NetworkManager server = MakeServer(port, out _, Policy(build: null, rejectEditor: false, maxPlayers: 1));
            NetworkManager first = MakeClient("First", out _);
            Assert.IsTrue(first.ClientManager.StartConnection("127.0.0.1", port));
            yield return Until(() => first.ClientManager.Connection != null && first.ClientManager.Connection.IsAuthenticated, "the first player", 8f);

            NetworkManager second = MakeClient("Second", out _);
            JoinStatus.BeginAttempt("second");
            Assert.IsTrue(second.ClientManager.StartConnection("127.0.0.1", port));
            yield return Until(() => !second.ClientManager.Started && JoinStatus.ServerMessage != null, "the refusal", 8f);
            Assert.AreEqual("The server is full.", JoinStatus.Describe());
            Assert.AreEqual(1, server.ServerManager.Clients.Values.Count(c => c.IsAuthenticated));
        }

        [UnityTest]
        public IEnumerator Socket_StalledConnectionIsDroppedAfterFiveSeconds() {
            ushort port = FreePort();
            NetworkManager server = MakeServer(port, out GauntletAuthenticator serverAuth, Policy(build: null, rejectEditor: false));
            // A client with no login check of its own connects but never sends the request.
            NetworkManager stalled = MakeClient("Stalled", out _, withAuthenticator: false);
            Assert.IsTrue(stalled.ClientManager.StartConnection("127.0.0.1", port));
            yield return Until(() => server.ServerManager.Clients.Count == 1, "the connection", 8f);
            float connectedAt = Time.realtimeSinceStartup;
            Assert.AreEqual(1, serverAuth.PendingCount);

            yield return Until(() => server.ServerManager.Clients.Count == 0, "the drop", GauntletAuthenticator.HandshakeTimeoutSeconds + 4f);
            float waited = Time.realtimeSinceStartup - connectedAt;
            Assert.GreaterOrEqual(waited, GauntletAuthenticator.HandshakeTimeoutSeconds - 0.5f, "not before the timeout");
            Assert.AreEqual(0, serverAuth.PendingCount);
        }

        [UnityTest]
        public IEnumerator Socket_RepeatedAttemptsFromOneAddressAreLimited() {
            ushort port = FreePort();
            NetworkManager server = MakeServer(port, out GauntletAuthenticator serverAuth, Policy(build: null, rejectEditor: false));
            serverAuth.SetRateLimit(2, 30.0);
            for (int i = 0; i < 2; i++) {
                NetworkManager ok = MakeClient($"Attempt{i}", out _);
                Assert.IsTrue(ok.ClientManager.StartConnection("127.0.0.1", port));
                yield return Until(() => ok.ClientManager.Connection != null && ok.ClientManager.Connection.IsAuthenticated, $"attempt {i + 1}", 8f);
            }
            NetworkManager third = MakeClient("Attempt2", out _);
            JoinStatus.BeginAttempt("third");
            Assert.IsTrue(third.ClientManager.StartConnection("127.0.0.1", port));
            yield return Until(() => !third.ClientManager.Started && JoinStatus.ServerMessage != null, "the refusal", 8f);
            StringAssert.Contains("Too many connection attempts", JoinStatus.Describe());
        }

        [UnityTest]
        public IEnumerator Socket_JoinByHostName() {
            ushort port = FreePort();
            NetworkManager server = MakeServer(port, out _, Policy(build: null, rejectEditor: false));
            NetworkManager client = MakeClient("ByName", out _);
            // GameSession looks the name up itself and gives the transport the address.
            GameSession.Join(client, "localhost", port);
            yield return Until(() => client.ClientManager.Connection != null && client.ClientManager.Connection.IsAuthenticated, "authentication", 10f);
            Assert.AreEqual($"localhost:{port}", JoinStatus.Target);
            Assert.IsTrue(IPAddress.TryParse(client.TransportManager.Transport.GetClientAddress(), out _), "the transport was given an address, not the name");

            NetworkManager unknown = MakeClient("UnknownName", out _);
            GameSession.Join(unknown, "no-such-host.invalid", port);
            yield return Until(() => !GameSession.Resolving, "the lookup", 15f);
            StringAssert.Contains("no-such-host.invalid", JoinStatus.Describe());
            Assert.IsFalse(unknown.ClientManager.Started);
        }

        ///// Helpers /////

        private NetworkManager MakeServer(ushort port, out GauntletAuthenticator authenticator, JoinPolicy policy) {
            NetworkManager manager = MakeManager("LoginServer", out authenticator, true);
            authenticator.FallbackPolicy = policy;
            Assert.IsTrue(manager.ServerManager.StartConnection(port));
            return manager;
        }

        private NetworkManager MakeClient(string name, out GauntletAuthenticator authenticator, bool withAuthenticator = true) {
            return MakeManager(name, out authenticator, withAuthenticator);
        }

        private NetworkManager MakeManager(string name, out GauntletAuthenticator authenticator, bool withAuthenticator) {
            GameObject root = new GameObject(name);
            _objects.Add(root);
            root.SetActive(false);
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex($"^SpawnablePrefabs is null on {name}\\."));
            NetworkManager manager = root.AddComponent<NetworkManager>();
            SetField(manager, "_persistence", NetworkManager.PersistenceType.AllowMultiple);
            SetField(manager, "_dontDestroyOnLoad", false);
            authenticator = withAuthenticator ? root.AddComponent<GauntletAuthenticator>() : null;
            var collection = ScriptableObject.CreateInstance<SinglePrefabObjects>();
            _collections.Add(collection);
            manager.SpawnablePrefabs = collection;
            root.SetActive(true);
            return manager;
        }

        private static void SetField(object target, string name, object value) {
            FieldInfo field = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(field, name);
            field.SetValue(target, value);
        }

        private static ushort FreePort() {
            using (var socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
                return (ushort)((IPEndPoint)socket.Client.LocalEndPoint).Port;
        }

        private static IEnumerator Until(Func<bool> predicate, string stage, float seconds) {
            float deadline = Time.realtimeSinceStartup + seconds;
            while (!predicate() && Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.IsTrue(predicate(), $"Timed out waiting for {stage}.");
        }

        [UnityTearDown]
        public IEnumerator TearDown() {
            foreach (GameObject go in _objects) {
                if (go == null) continue;
                NetworkManager manager = go.GetComponent<NetworkManager>();
                if (manager == null) continue;
                manager.ClientManager.StopConnection();
                manager.ServerManager.StopConnection(true);
            }
            yield return new WaitForSecondsRealtime(0.1f);
            foreach (GameObject go in _objects)
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
            foreach (ScriptableObject collection in _collections)
                UnityEngine.Object.DestroyImmediate(collection);
            _objects.Clear();
            _collections.Clear();
            JoinStatus.Clear();
        }
    }
}
