using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text.RegularExpressions;
using FishNet.Managing;
using FishNet.Managing.Object;
using FishNet.Object;
using FishNet.Serializing;
using Fragsurf.Combat;
using Fragsurf.Movement;
using GAUNTLET.Gameplay.Pickups;
using GAUNTLET.Networking;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Fragsurf.ReplayHarness {

    /// <summary>
    /// Shared lightweight fixture helpers used across all core and bridge test suites.
    /// Keeps object tracking, physics geometry, character/network creation, and teardown in one place.
    /// </summary>
    internal sealed class TestHarness {
        public const float Dt60 = 1f / 60f;
        public const float Dt64 = 1f / 64f;

        private readonly List<Object> _objects = new List<Object>();
        private int _frame;

        public sealed class TestMotor : ISurfControllable {
            public MoveData moveData { get; set; }
            public MoveType moveType => moveData.moveType;
            public Collider collider { get; set; }
            public GameObject groundObject { get; set; }
            public Vector3 forward => Vector3.forward;
            public Vector3 right => Vector3.right;
            public Vector3 up => Vector3.up;
            public Vector3 baseVelocity => Vector3.zero;
        }

        public T Track<T>(T obj) where T : Object {
            if (obj != null) _objects.Add(obj);
            return obj;
        }

        public GameObject Box(string name, Vector3 position, Vector3 size, bool trigger = false) {
            var go = Track(new GameObject(name));
            go.transform.position = position;
            BoxCollider box = go.AddComponent<BoxCollider>();
            box.size = size;
            box.isTrigger = trigger;
            return go;
        }

        public TestMotor CreateMotor(out MovementConfig config, out SurfController controller,
                                     Vector3? floorCenter = null, bool withFloor = true) {
            Vector3 floorPos = floorCenter ?? new Vector3(0f, -0.5f, 0f);
            if (withFloor)
                Box("Floor", floorPos, new Vector3(200f, 1f, 200f));
            Vector3 origin = new Vector3(floorPos.x, floorPos.y + 1.5f, floorPos.z);
            GameObject player = Box("Motor", origin, new Vector3(1f, 2f, 1f), trigger: true);
            var motor = new TestMotor {
                collider = player.GetComponent<Collider>(),
                moveData = new MoveData {
                    origin = origin,
                    grounded = withFloor,
                    slidingEnabled = true,
                    crouchingHeight = 0.5f,
                    stamina = 3f,
                    canAirDash = true,
                    jumpTimer = 1f
                }
            };
            config = new MovementConfig();
            controller = new SurfController();
            Physics.SyncTransforms();
            return motor;
        }

        public SurfCharacter CreateCharacter(Vector3? position = null, bool withFloor = false,
                                             bool withCombat = false, float floorDrop = 6f, float yaw = 0f) {
            Vector3 pos = position ?? new Vector3(0f, 200f, 0f);
            if (withFloor)
                Box("TestFloor", pos + Vector3.down * (floorDrop + 0.5f), new Vector3(100f, 1f, 100f));

            var root = Track(new GameObject("TestCharacter"));
            root.SetActive(false);
            root.transform.position = pos;

            var view = new GameObject("View");
            view.transform.SetParent(root.transform, false);
            PlayerAiming aiming = view.AddComponent<PlayerAiming>();
            aiming.bodyTransform = view.transform;
            aiming.enabled = false;

            if (withCombat) {
                var hb = new GameObject("Hitbox");
                hb.transform.SetParent(root.transform, false);
                hb.AddComponent<Hitbox>();
                var hurt = new GameObject("Hurtbox");
                hurt.transform.SetParent(root.transform, false);
                hurt.AddComponent<Hurtbox>();
            }

            SurfCharacter character = root.AddComponent<SurfCharacter>();
            character.viewTransform = view.transform;
            character.playerRotationTransform = view.transform;
            character.enemyLayerMask = 1;
            root.SetActive(true);
            character.enabled = false;
            character.moveData.viewAngles = new Vector3(0f, yaw, 0f);
            Physics.SyncTransforms();
            return character;
        }

        public NetworkManager CreateNetworkManager(string name, out GauntletAuthenticator authenticator,
                                                   bool withAuthenticator = false, int tickRate = 60) {
            var root = Track(new GameObject(name));
            root.SetActive(false);
            LogAssert.Expect(LogType.Error, new Regex($"^SpawnablePrefabs is null on {Regex.Escape(name)}\\."));
            NetworkManager manager = root.AddComponent<NetworkManager>();
            SetPrivateField(manager, "_persistence", NetworkManager.PersistenceType.AllowMultiple);
            SetPrivateField(manager, "_dontDestroyOnLoad", false);
            authenticator = withAuthenticator ? root.AddComponent<GauntletAuthenticator>() : null;
            SinglePrefabObjects prefabs = Track(ScriptableObject.CreateInstance<SinglePrefabObjects>());
            manager.SpawnablePrefabs = prefabs;
            root.SetActive(true);
            manager.TimeManager.SetTickRate((ushort)tickRate);
            return manager;
        }

        public NetworkedCharacter CreateNetworkedCharacter(out SurfCharacter character,
                                                           out RollbackManager rollback,
                                                           out NetworkedCharacterPredictionReconcileService service,
                                                           bool solidCollider = false,
                                                           Vector3? position = null) {
            var root = Track(new GameObject("TestNetworkedCharacter"));
            root.SetActive(false);
            Vector3 pos = position ?? Vector3.up * 100f;
            root.transform.position = pos;

            var body = new GameObject("Body");
            body.transform.SetParent(root.transform, false);
            var view = new GameObject("View");
            view.transform.SetParent(body.transform, false);
            view.transform.localPosition = new Vector3(0f, 0.9f, 0f);
            PlayerAiming aiming = view.AddComponent<PlayerAiming>();
            aiming.bodyTransform = body.transform;
            aiming.enabled = false;

            character = root.AddComponent<SurfCharacter>();
            character.viewTransform = view.transform;
            character.playerRotationTransform = body.transform;
            character.solidCollider = solidCollider;

            rollback = root.AddComponent<RollbackManager>();
            NetworkObject nob = root.AddComponent<NetworkObject>();
            NetworkedCharacter networked = root.AddComponent<NetworkedCharacter>();
            ManagedObjects.InitializePrefab(nob, 0);
            root.SetActive(true);
            character.enabled = false;
            rollback.Initialize(character);

            service = GetPredictionReconcileService(networked);
            return networked;
        }

        public NetworkObject CreateNetworkedCharacterPrefab(float gravity = 0f) {
            var root = Track(new GameObject("TestCharacterPrefab"));
            root.SetActive(false);
            var view = new GameObject("View");
            view.transform.SetParent(root.transform, false);
            PlayerAiming aiming = view.AddComponent<PlayerAiming>();
            aiming.bodyTransform = view.transform;
            aiming.enabled = false;

            SurfCharacter character = root.AddComponent<SurfCharacter>();
            character.viewTransform = view.transform;
            character.playerRotationTransform = view.transform;
            character.movementConfig.deadlock.gravity = gravity;

            root.AddComponent<RollbackManager>();
            NetworkObject nob = root.AddComponent<NetworkObject>();
            SetPrivateField(nob, "_enablePrediction", true);
            root.AddComponent<NetworkedCharacter>();
            return nob;
        }

        public MoveData Step(SurfCharacter character, float dt = Dt64, byte buttons = 0, byte justPressed = 0,
                             sbyte stickX = 0, sbyte stickY = 0, float yaw = 0f, float pitch = 0f,
                             bool sideEffects = true) {
            InputFrame input = InputFrame.Create(++_frame, 1, buttons, stickX, stickY, justPressed, yaw, pitch);
            return character.SimulationTick(character.moveData, input, dt, sideEffects);
        }

        public int LastFrame => _frame;

        public void DisposeImmediate() {
            for (int i = _objects.Count - 1; i >= 0; i--) {
                Object o = _objects[i];
                if (o != null) Object.DestroyImmediate(o);
            }
            _objects.Clear();
            _frame = 0;
        }

        public IEnumerator DisposeNetworkedAndScenes(params string[] sceneNamesOrPaths) {
            foreach (DedicatedServer s in Object.FindObjectsByType<DedicatedServer>(FindObjectsSortMode.None))
                if (s != null) Object.Destroy(s.gameObject);

            NetworkManager[] managers = Object.FindObjectsByType<NetworkManager>(FindObjectsSortMode.None);
            foreach (NetworkManager m in managers) {
                if (m == null) continue;
                m.ClientManager.StopConnection();
                m.ServerManager.StopConnection(true);
            }
            yield return new WaitForSecondsRealtime(0.05f);

            foreach (NetworkManager m in managers)
                if (m != null) Object.Destroy(m.gameObject);
            foreach (NetworkedCharacter c in Object.FindObjectsByType<NetworkedCharacter>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (c != null) Object.Destroy(c.gameObject);
            foreach (PickupSpawnDirector d in Object.FindObjectsByType<PickupSpawnDirector>(FindObjectsSortMode.None))
                if (d != null) Object.Destroy(d.gameObject);
            foreach (PickupWorldItem item in Object.FindObjectsByType<PickupWorldItem>(FindObjectsSortMode.None))
                if (item != null) Object.Destroy(item.gameObject);

            DisposeImmediate();

            if (RoundController.TryGetInstance(out RoundController rounds))
                rounds.PhaseTicksOverride = null;
            GameSession.ReturnToMenuWhenSessionEnds = true;
            JoinStatus.Clear();

            var toUnload = new List<Scene>();
            foreach (string id in sceneNamesOrPaths) {
                if (string.IsNullOrEmpty(id)) continue;
                Scene scene = id.EndsWith(".unity", StringComparison.OrdinalIgnoreCase)
                    ? SceneManager.GetSceneByPath(id)
                    : SceneManager.GetSceneByName(id);
                if (scene.IsValid() && scene.isLoaded)
                    toUnload.Add(scene);
            }

            if (toUnload.Count > 0 && toUnload.Count >= SceneManager.sceneCount)
                SceneManager.CreateScene("AfterTest_" + Guid.NewGuid().ToString("N").Substring(0, 6));
            foreach (Scene scene in toUnload)
                yield return SceneManager.UnloadSceneAsync(scene);
            yield return null;
        }

        public static NetworkedCharacterPredictionReconcileService GetPredictionReconcileService(NetworkedCharacter nc) {
            FieldInfo field = typeof(NetworkedCharacter).GetField("_predictionReconcileService",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(field, "NetworkedCharacter._predictionReconcileService");
            return (NetworkedCharacterPredictionReconcileService)field.GetValue(nc);
        }

        public static void SetPrivateField(object target, string name, object value) {
            Type type = target.GetType();
            FieldInfo field = null;
            while (type != null && field == null) {
                field = type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
                type = type.BaseType;
            }
            Assert.NotNull(field, $"Field '{name}' on {target.GetType().Name}");
            field.SetValue(target, value);
        }

        public static T WireRoundTrip<T>(T value, NetworkManager manager = null) {
            PooledWriter writer = manager != null ? WriterPool.Retrieve(manager) : WriterPool.Retrieve();
            try {
                writer.Write(value);
                PooledReader reader = ReaderPool.Retrieve(writer.GetArraySegment(), manager);
                try {
                    T restored = reader.Read<T>();
                    Assert.Zero(reader.Remaining, $"Wire reader/writer mismatch for {typeof(T).Name}.");
                    return restored;
                } finally { reader.Store(); }
            } finally { writer.Store(); }
        }

        public static void AssertMoveDataEqual(MoveData expected, MoveData actual, HashSet<string> excludedFields = null) {
            foreach (FieldInfo field in typeof(MoveData).GetFields(BindingFlags.Public | BindingFlags.Instance)) {
                if (typeof(Object).IsAssignableFrom(field.FieldType)) continue;
                if (excludedFields != null && excludedFields.Contains(field.Name)) continue;
                Assert.AreEqual(field.GetValue(expected), field.GetValue(actual), field.Name);
            }
        }

        public static ushort FreeUdpPort() {
            using (var socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
                return (ushort)((IPEndPoint)socket.Client.LocalEndPoint).Port;
        }

        public static IEnumerator Until(Func<bool> predicate, string stage, float timeoutSeconds = 12f) {
            float deadline = Time.realtimeSinceStartup + timeoutSeconds;
            bool met = predicate();
            while (!met && Time.realtimeSinceStartup < deadline) {
                yield return null;
                met = predicate();
            }
            Assert.IsTrue(met, $"Timed out waiting for {stage}.");
        }

        public static void PreserveTestRunnerSceneObjects() {
            foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects())
                Object.DontDestroyOnLoad(root);
        }

        public static void DevSceneExists(string path, string rebuildHint) {
#if UNITY_EDITOR
            Assert.IsNotNull(UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEditor.SceneAsset>(path),
                $"Missing scene at {path}. {rebuildHint}");
#else
            Assert.Ignore("Dev scenes are loaded from the editor asset database only.");
#endif
        }
    }
}
