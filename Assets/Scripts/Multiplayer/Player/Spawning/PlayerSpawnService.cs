using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using FishNet.Component.Spawning;
using FishNet.Connection;
using FishNet.Managing;
using FishNet.Object;
using FishNet.Transporting;
using Fragsurf.Movement;
using UnityEngine;

namespace GAUNTLET.Networking
{
    /// <summary>
    /// Gives each connection its character, on the server, once the match is running.
    ///
    /// A connection is spawned when all of this holds: the lobby says the match has begun, the
    /// connection has loaded its start scenes, and FishNet has put it in the match scene. That
    /// one rule covers everyone who was waiting in the lobby when the match started and everyone
    /// who joins a match in progress. Nobody has a character during the lobby phase.
    ///
    /// The player prefab is still configured on the FishNet PlayerSpawner of the NetworkManager
    /// prefab. This service reads it from there and removes that component, which would otherwise
    /// spawn a character the moment a client connects, lobby or not.
    ///
    /// It also places the character (a spawn point of the player's team when the map has any),
    /// dresses it in the player's colour, and respawns it.
    /// </summary>
    public class PlayerSpawnService : MonoBehaviour
    {
        private const float SpawnWaitSeconds = 60f;

        public static bool AutoCreateEnabled { get; set; } = true;
        public static PlayerSpawnService Instance { get; private set; }

        [SerializeField] private NetworkManager networkManager;
        [SerializeField] private Vector3 fallbackSpawnPosition = new Vector3(-9.6f, 5.84f, -14.8f);
        [SerializeField] private Vector3 fallbackSpawnEuler = Vector3.zero;
        [SerializeField] private bool randomizeSpawnSelection = true;
        [Tooltip("In a team match, spawn a player on their team's spawn points when the map has any. Off: any point.")]
        [SerializeField] private bool useTeamSpawnPoints = true;
        [SerializeField] private bool logSpawns = true;

        // Survives the service being recreated against a manager whose PlayerSpawner is already gone.
        private static NetworkObject _lastPlayerPrefab;

        private readonly List<SpawnPoint> _spawnPoints = new List<SpawnPoint>();
        private readonly List<SpawnPoint> _candidates = new List<SpawnPoint>();
        private readonly HashSet<int> _waitingToSpawn = new HashSet<int>();
        private NetworkObject _playerPrefab;
        private Lobby _lobby;
        private int _nextSpawnIndex;
        private bool _loggedMissingSpawnPoints;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoCreate()
        {
            EnsureCreated();
        }

        /// <summary>Creates the service if it should exist and does not.</summary>
        public static void EnsureCreated()
        {
            if (!AutoCreateEnabled || !Application.isPlaying)
                return;

            if (FindFirstObjectByType<PlayerSpawnService>() != null)
                return;

            GameObject go = new GameObject("PlayerSpawnService");
            DontDestroyOnLoad(go);
            go.AddComponent<PlayerSpawnService>();
        }

        private void Awake()
        {
            Instance = this;
            DontDestroyOnLoad(gameObject);

            _lobby = Lobby.Instance;
            _lobby.ManagerBound += OnManagerBound;
            _lobby.MatchStarted += OnMatchStarted;
            _lobby.Changed += OnLobbyChanged;
            if (_lobby.Manager != null)
                OnManagerBound(_lobby.Manager);
        }

        private void OnDestroy()
        {
            if (Instance == this)
                Instance = null;

            if (_lobby != null)
            {
                _lobby.ManagerBound -= OnManagerBound;
                _lobby.MatchStarted -= OnMatchStarted;
                _lobby.Changed -= OnLobbyChanged;
            }

            Unregister();
        }

        private void OnManagerBound(NetworkManager manager)
        {
            Unregister();
            networkManager = manager;
            if (manager == null)
                return;

            manager.SceneManager.OnClientLoadedStartScenes += SceneManager_OnClientLoadedStartScenes;
            manager.ServerManager.OnRemoteConnectionState += ServerManager_OnRemoteConnectionState;
            TakeOverSpawning(manager);

            // A match that was declared before this service existed.
            if (_lobby.IsServer && _lobby.Phase == LobbyPhase.InMatch)
                OnMatchStarted();
        }

        private void Unregister()
        {
            StopAllCoroutines();
            _waitingToSpawn.Clear();
            if (networkManager == null)
                return;

            networkManager.SceneManager.OnClientLoadedStartScenes -= SceneManager_OnClientLoadedStartScenes;
            networkManager.ServerManager.OnRemoteConnectionState -= ServerManager_OnRemoteConnectionState;
        }

        // FishNet's PlayerSpawner spawns on connect and cannot be told to wait. It stays on the
        // prefab as the place the player prefab is set; its one field has no getter.
        private void TakeOverSpawning(NetworkManager manager)
        {
            PlayerSpawner spawner = manager.GetComponentInChildren<PlayerSpawner>(true);
            if (spawner != null)
            {
                FieldInfo field = typeof(PlayerSpawner).GetField("_playerPrefab", BindingFlags.Instance | BindingFlags.NonPublic);
                NetworkObject prefab = field != null ? field.GetValue(spawner) as NetworkObject : null;
                if (prefab != null)
                    _lastPlayerPrefab = prefab;
                // Destroy takes effect at the end of the frame; until then it has nothing to spawn.
                spawner.SetPlayerPrefab(null);
                Destroy(spawner);
            }

            _playerPrefab = _lastPlayerPrefab;
            if (_playerPrefab == null)
                Debug.LogError("PlayerSpawnService: no player prefab. Set it on the PlayerSpawner of the NetworkManager prefab.");
        }

        ///// Spawning /////

        private void SceneManager_OnClientLoadedStartScenes(NetworkConnection conn, bool asServer)
        {
            if (asServer)
                QueueSpawn(conn);
        }

        private void OnMatchStarted()
        {
            if (networkManager == null || !networkManager.IsServerStarted)
                return;

            RefreshSpawnPoints();
            foreach (NetworkConnection conn in networkManager.ServerManager.Clients.Values)
                QueueSpawn(conn);
        }

        private void ServerManager_OnRemoteConnectionState(NetworkConnection conn, RemoteConnectionStateArgs args)
        {
            if (args.ConnectionState == RemoteConnectionState.Stopped && logSpawns)
                Debug.Log($"PlayerSpawnService: Client {conn.ClientId} disconnected.");
        }

        private void QueueSpawn(NetworkConnection conn)
        {
            // In the lobby nobody is spawned; the start of the match queues everyone.
            if (conn == null || !conn.IsActive || _lobby.Phase != LobbyPhase.InMatch)
                return;
            if (_waitingToSpawn.Add(conn.ClientId))
                StartCoroutine(SpawnWhenReady(conn));
        }

        private IEnumerator SpawnWhenReady(NetworkConnection conn)
        {
            int clientId = conn.ClientId;
            float deadline = Time.realtimeSinceStartup + SpawnWaitSeconds;
            try
            {
                while (true)
                {
                    if (!conn.IsActive || networkManager == null || !networkManager.IsServerStarted ||
                        _lobby.Phase != LobbyPhase.InMatch)
                        yield break;
                    if (ResolveConnectionPlayerObject(conn) != null)
                        yield break;

                    // Spawned any earlier, the owner is sent its character while it is still
                    // loading the map and has nowhere to put it.
                    if (conn.IsAuthenticated && conn.LoadedStartScenes(true) && _lobby.MatchScene.IsValid() &&
                        conn.Scenes.Contains(_lobby.MatchScene))
                    {
                        Spawn(conn);
                        yield break;
                    }

                    if (Time.realtimeSinceStartup > deadline)
                    {
                        Debug.LogWarning($"PlayerSpawnService: client {clientId} did not finish loading '{_lobby.MatchScene.name}' " +
                                         $"within {SpawnWaitSeconds:F0}s; no player was spawned for it.");
                        yield break;
                    }

                    yield return null;
                }
            }
            finally
            {
                _waitingToSpawn.Remove(clientId);
            }
        }

        private void Spawn(NetworkConnection conn)
        {
            if (_playerPrefab == null)
                return;

            LobbyPlayer player = _lobby.ServerEnsurePlayer(conn);
            RefreshSpawnPoints();
            GetSpawnPose(player.team, out Vector3 position, out Quaternion rotation);

            NetworkObject playerObject = networkManager.GetPooledInstantiated(_playerPrefab, position, rotation, true);
            // Into the match scene, whichever scene happens to be active: that is where the
            // other connections are, so that is where they can see it.
            networkManager.ServerManager.Spawn(playerObject, conn, _lobby.MatchScene);

            NetworkedCharacter character = playerObject.GetComponent<NetworkedCharacter>();
            if (character != null)
            {
                ApplyAppearance(character, player);
                character.ApplyAuthoritativeSpawnPoseServer(position, rotation);
            }

            if (logSpawns)
                Debug.Log($"PlayerSpawnService: Spawned client {conn.ClientId} ('{player.name}', slot {player.slot}, " +
                          $"{LobbyRules.TeamLabel(player.team)}) at {position}. objectId={playerObject.ObjectId}.");
        }

        private static NetworkObject ResolveConnectionPlayerObject(NetworkConnection conn)
        {
            if (conn == null)
                return null;

            if (conn.FirstObject != null && conn.FirstObject.GetComponent<NetworkedCharacter>() != null)
                return conn.FirstObject;

            foreach (NetworkObject obj in conn.Objects)
            {
                if (obj != null && obj.Owner == conn && obj.GetComponent<NetworkedCharacter>() != null)
                    return obj;
            }

            return null;
        }

        ///// Appearance /////

        // A team or palette change in the lobby reaches characters that already exist.
        private void OnLobbyChanged()
        {
            if (networkManager == null || !networkManager.IsServerStarted || _lobby.Phase != LobbyPhase.InMatch)
                return;

            foreach (NetworkConnection conn in networkManager.ServerManager.Clients.Values)
            {
                NetworkObject playerObject = ResolveConnectionPlayerObject(conn);
                if (playerObject == null || !_lobby.TryGetPlayer(conn.ClientId, out LobbyPlayer player))
                    continue;
                NetworkedCharacter character = playerObject.GetComponent<NetworkedCharacter>();
                if (character != null && character.IsServerInitialized)
                    ApplyAppearance(character, player);
            }
        }

        private void ApplyAppearance(NetworkedCharacter character, LobbyPlayer player)
        {
            LobbySettings settings = _lobby.Settings;
            character.SetAppearanceServer(player.team, settings.palette, LobbyRules.ColorIndex(player, settings.teamCount));
        }

        ///// Spawn points /////

        private void RefreshSpawnPoints()
        {
            _spawnPoints.Clear();

            SpawnPoint[] points = FindObjectsByType<SpawnPoint>(FindObjectsSortMode.None);
            foreach (SpawnPoint point in points)
            {
                if (point != null && point.isActiveAndEnabled)
                    _spawnPoints.Add(point);
            }

            if (_spawnPoints.Count == 0)
            {
                if (!_loggedMissingSpawnPoints)
                {
                    Debug.LogWarning($"PlayerSpawnService: Spawn points discovered: 0. Falling back to configured position {fallbackSpawnPosition} / euler {fallbackSpawnEuler}. Ensure active SpawnPoint components exist in loaded server scenes.");
                    _loggedMissingSpawnPoints = true;
                }
            }
            else
            {
                _loggedMissingSpawnPoints = false;
            }
        }

        private void GetSpawnPose(int team, out Vector3 position, out Quaternion rotation)
        {
            if (_spawnPoints.Count == 0)
            {
                position = fallbackSpawnPosition;
                rotation = Quaternion.Euler(fallbackSpawnEuler);
                return;
            }

            SelectCandidates(team);

            int index;
            if (randomizeSpawnSelection)
            {
                index = Random.Range(0, _candidates.Count);
            }
            else
            {
                index = _nextSpawnIndex % _candidates.Count;
                _nextSpawnIndex = (index + 1) % _candidates.Count;
            }

            Transform spawn = _candidates[index].transform;
            position = spawn.position;
            rotation = spawn.rotation;
        }

        // A team's own points, else the points open to anyone, else every point: a map with no
        // team points, or with none for this team, still spawns everybody.
        private void SelectCandidates(int team)
        {
            _candidates.Clear();
            bool teamMatch = useTeamSpawnPoints && team >= 0 && LobbyRules.TeamsEnabled(_lobby.Settings.teamCount);
            if (teamMatch)
            {
                for (int i = 0; i < _spawnPoints.Count; i++)
                    if (_spawnPoints[i].Team == team)
                        _candidates.Add(_spawnPoints[i]);

                if (_candidates.Count == 0)
                {
                    for (int i = 0; i < _spawnPoints.Count; i++)
                        if (_spawnPoints[i].Team == SpawnPoint.AnyTeam)
                            _candidates.Add(_spawnPoints[i]);
                }
            }

            if (_candidates.Count == 0)
                _candidates.AddRange(_spawnPoints);
        }

        public static bool TryGetInstance(out PlayerSpawnService spawnService)
        {
            spawnService = Instance;
            if (spawnService != null)
                return true;

            spawnService = FindFirstObjectByType<PlayerSpawnService>();
            if (spawnService != null)
                Instance = spawnService;

            return spawnService != null;
        }

        public bool TryRespawnPlayer(NetworkedCharacter networkedCharacter)
        {
            if (networkedCharacter == null || !networkedCharacter.IsServerInitialized)
                return false;

            RefreshSpawnPoints();
            GetSpawnPose(networkedCharacter.Team, out Vector3 position, out Quaternion rotation);
            networkedCharacter.ApplyAuthoritativeSpawnPoseServer(position, rotation);
            return true;
        }
    }
}
