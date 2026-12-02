using System.Collections.Generic;
using FishNet;
using FishNet.Managing.Server;
using FishNet.Object;
using Fragsurf.Movement;
using GAUNTLET.Gameplay.Pickups;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace GAUNTLET.Gameplay.Objectives
{
    // PROTOTYPE. Drops crates (DropCrate) at random spots inside its area, on the host. The area is
    // a box centred on this object: a spot is a random point in its footprint, dropped onto the
    // highest world surface below the box's top, so crates land on platforms too. Put one in a map;
    // GAUNTLET > Objectives > Add Drop Crate Zone To Open Scene makes one fitted to the level.
    public class DropCrateDirector : MonoBehaviour
    {
        [SerializeField] private GameObject cratePrefab;
        [Tooltip("Box centred on this object. Rotation and scale are ignored.")]
        [SerializeField] private Vector3 areaSize = new Vector3(30f, 20f, 30f);
        [Tooltip("Seconds after the server starts (or the scene loads) before the first crate.")]
        [SerializeField] private float firstDropDelay = 5f;
        [Tooltip("Seconds between drops, picked at random in this range.")]
        [SerializeField] private Vector2 intervalRange = new Vector2(10f, 16f);
        [Tooltip("No new crate while this many are on the stage (falling or landed).")]
        [SerializeField] private int maxActive = 1;
        [Tooltip("Pickups a crate may hold. Empty: every PickupDefinition the crate prefab lists.")]
        [SerializeField] private List<PickupDefinition> rewardPool = new List<PickupDefinition>();
        [Tooltip("Metres a landing spot keeps from the area's edge and from other crates.")]
        [SerializeField] private float spacing = 3f;
        [SerializeField] private int placementAttempts = 12;

        private readonly List<DropCrate> _active = new List<DropCrate>();
        private float _nextDropAt = float.PositiveInfinity;
        private bool _serverWasStarted;

        public Vector3 AreaSize { get => areaSize; set => areaSize = value; }

        private void Update()
        {
            bool serverStarted = TryGetServer(out ServerManager server);
            if (serverStarted != _serverWasStarted)
            {
                _serverWasStarted = serverStarted;
                _nextDropAt = Time.time + Mathf.Max(0f, firstDropDelay);
            }
            if (!serverStarted || Time.time < _nextDropAt)
                return;

            _active.RemoveAll(crate => crate == null);
            if (_active.Count >= Mathf.Max(1, maxActive) || !AllClientsLoaded(server))
            {
                _nextDropAt = Time.time + 0.5f;
                return;
            }

            DropNow();
        }

        /// <summary>Drops a crate now (host only). In the inspector's context menu while playing.</summary>
        [ContextMenu("Drop Now")]
        public void DropNow()
        {
            _nextDropAt = Time.time + Random.Range(Mathf.Min(intervalRange.x, intervalRange.y), Mathf.Max(intervalRange.x, intervalRange.y));
            if (cratePrefab == null && TryGetServer(out ServerManager lookup))
                cratePrefab = FindSpawnableCratePrefab(lookup);
            if (!TryGetServer(out ServerManager server) || cratePrefab == null)
            {
                if (cratePrefab == null)
                    Debug.LogWarning("[DropCrateDirector] No crate prefab.", this);
                return;
            }

            if (!TryPickSpot(out Vector3 spot))
            {
                Debug.LogWarning("[DropCrateDirector] Found no ground to drop a crate on inside the area.", this);
                return;
            }

            Quaternion rotation = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
            NetworkObject networkObject = server.NetworkManager.GetPooledInstantiated(cratePrefab, spot, rotation, asServer: true);
            if (networkObject == null)
            {
                Debug.LogWarning($"[DropCrateDirector] '{cratePrefab.name}' could not be instantiated by FishNet. Is it in DefaultPrefabObjects?", this);
                return;
            }

            DropCrate crate = networkObject.GetComponent<DropCrate>();
            if (crate != null)
            {
                crate.ServerSetRewardPool(rewardPool);
                crate.Ended += Crate_Ended;
                _active.Add(crate);
            }

            // FishNet shows an object only to connections in its scene.
            if (networkObject.transform.parent == null && networkObject.gameObject.scene != gameObject.scene)
                SceneManager.MoveGameObjectToScene(networkObject.gameObject, gameObject.scene);

            server.Spawn(networkObject);
        }

        private void Crate_Ended(DropCrate crate)
        {
            crate.Ended -= Crate_Ended;
            _active.Remove(crate);
        }

        private bool TryPickSpot(out Vector3 spot)
        {
            Vector3 center = transform.position;
            Vector3 half = new Vector3(Mathf.Abs(areaSize.x), Mathf.Abs(areaSize.y), Mathf.Abs(areaSize.z)) * 0.5f;
            float marginX = Mathf.Min(spacing, half.x);
            float marginZ = Mathf.Min(spacing, half.z);

            for (int attempt = 0; attempt < Mathf.Max(1, placementAttempts); attempt++)
            {
                Vector3 top = new Vector3(
                    center.x + Random.Range(-half.x + marginX, half.x - marginX),
                    center.y + half.y,
                    center.z + Random.Range(-half.z + marginZ, half.z - marginZ));

                if (!Physics.Raycast(top, Vector3.down, out RaycastHit hit, half.y * 2f, SurfPhysics.groundLayerMask, QueryTriggerInteraction.Ignore))
                    continue;
                if (hit.normal.y < 0.7f) // not a slope or a wall's top edge
                    continue;
                if (TooCloseToActive(hit.point))
                    continue;

                spot = hit.point;
                return true;
            }

            spot = default;
            return false;
        }

        private bool TooCloseToActive(Vector3 point)
        {
            for (int i = 0; i < _active.Count; i++)
            {
                if (_active[i] != null && Vector3.Distance(_active[i].transform.position, point) < spacing)
                    return true;
            }
            return false;
        }

        private static bool TryGetServer(out ServerManager server)
        {
            server = InstanceFinder.ServerManager;
            return server != null && server.Started;
        }

        private static bool AllClientsLoaded(ServerManager server)
        {
            foreach (var connection in server.Clients.Values)
            {
                if (connection != null && connection.IsValid && !connection.LoadedStartScenes(true))
                    return false;
            }
            return true;
        }

        // The first spawnable prefab with a DropCrate (for zones added at runtime, which have no
        // prefab reference).
        private static GameObject FindSpawnableCratePrefab(ServerManager server)
        {
            var prefabs = server.NetworkManager.SpawnablePrefabs;
            if (prefabs == null)
                return null;
            for (int i = 0; i < prefabs.GetObjectCount(); i++)
            {
                NetworkObject prefab = prefabs.GetObject(true, i);
                if (prefab != null && prefab.GetComponent<DropCrate>() != null)
                    return prefab.gameObject;
            }
            return null;
        }

        // PROTOTYPE. Every playable map (Assets/Scenes/Maps/, except the hub and the tutorial) and
        // the blockout gym get a zone fitted to their level when they have none of their own, as
        // GAUNTLET > Objectives > Add Drop Crate Zone To Open Scene would make. A zone placed in the
        // scene replaces it. It only drops crates where the server runs.
        private static bool WantsAutoZone(Scene scene)
        {
            string path = scene.path.Replace('\\', '/');
            if (path.EndsWith("/BlockoutGym.unity", System.StringComparison.OrdinalIgnoreCase))
                return true;
            if (path.IndexOf("/Scenes/Maps/", System.StringComparison.OrdinalIgnoreCase) < 0)
                return false;
            return scene.name != "LobbyHub" && scene.name != "Tutorial";
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (!WantsAutoZone(scene))
                return;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (root.GetComponentInChildren<DropCrateDirector>(true) != null)
                    return;
            }

            var colliders = new List<Collider>();
            foreach (GameObject root in scene.GetRootGameObjects())
                colliders.AddRange(root.GetComponentsInChildren<Collider>());
            if (!BlastZone.TryGetLevelBounds(colliders, out Bounds level))
                return;

            var zone = new GameObject("DropCrateZone (auto)");
            SceneManager.MoveGameObjectToScene(zone, scene);
            zone.transform.position = new Vector3(level.center.x, level.center.y + 5f, level.center.z);
            DropCrateDirector director = zone.AddComponent<DropCrateDirector>();
            director.areaSize = new Vector3(level.size.x * 0.8f, level.size.y + 10f, level.size.z * 0.8f);
            Debug.Log($"[DropCrateDirector] No drop crate zone in '{scene.name}'; added one over the level ({director.areaSize}).");
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void RegisterAutoZone()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDrawGizmos()
        {
            Gizmos.color = new Color(1f, 0.55f, 0f, 0.35f);
            Gizmos.DrawWireCube(transform.position, areaSize);
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 0.55f, 0f, 0.08f);
            Gizmos.DrawCube(transform.position, areaSize);
        }
    }
}
