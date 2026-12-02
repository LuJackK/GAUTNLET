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
    /// Gives each connection its character, on the server, in the scene being played.
    ///
    /// A connection is spawned when all of this holds: the lobby says characters may exist
    /// (<see cref="Lobby.CharactersMaySpawn"/>: a match, or the lobby phase in the hub), the
    /// connection has loaded its start scenes, and FishNet has put it in the play scene. That one
    /// rule covers everyone present when the hub or the map comes up and everyone who joins later.
    /// When the lobby replaces the play scene (start match, return to lobby) every character is
    /// despawned first, and everyone is spawned again once the new scene is up. Without a hub,
    /// nobody has a character during the lobby phase.
    ///
    /// The player prefab is still configured on the FishNet PlayerSpawner of the NetworkManager
    /// prefab. This service reads it from there and removes that component, which would otherwise
    /// spawn a character the moment a client connects, lobby or not.
    ///
    /// It also places the character (a spawn point of the player's team when the map has any),
    /// dresses it in the player's colour, and respawns it. During a match nobody out of the round
    /// (<see cref="MatchState"/>: out of stocks, or joined after the round began) is spawned.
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
            _lobby.PlaySceneReady += OnPlaySceneReady;
            _lobby.PlaySceneLeaving += ServerDespawnAll;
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
                _lobby.PlaySceneReady -= OnPlaySceneReady;
                _lobby.PlaySceneLeaving -= ServerDespawnAll;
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

            // A match or hub that was declared before this service existed.
            if (_lobby.IsServer && _lobby.CharactersMaySpawn)
                OnPlaySceneReady();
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

        private void OnPlaySceneReady() => ServerSpawnMissing();

        /// <summary>
        /// Server: queues a character for every connection that may have one and does not
        /// (<see cref="MatchState.ServerMaySpawn"/>: not eliminated or spectating). Called when a
        /// play scene comes up and when a round starts again in the same scene.
        /// </summary>
        public void ServerSpawnMissing()
        {
            if (networkManager == null || !networkManager.IsServerStarted)
                return;

            RefreshSpawnPoints();
            foreach (NetworkConnection conn in networkManager.ServerManager.Clients.Values)
                QueueSpawn(conn);
        }

        /// <summary>
        /// Server: takes every character away. Before the play scene is replaced, and when a
        /// round's countdown starts (<see cref="RoundController"/>: nobody moves until the fight).
        /// </summary>
        public void ServerDespawnAll()
        {
            if (networkManager == null || !networkManager.IsServerStarted)
                return;

            int count = 0;
            foreach (NetworkConnection conn in networkManager.ServerManager.Clients.Values)
            {
                NetworkObject playerObject;
                while ((playerObject = ResolveConnectionPlayerObject(conn)) != null && playerObject.IsSpawned)
                {
                    networkManager.ServerManager.Despawn(playerObject);
                    count++;
                }
            }
            if (logSpawns && count > 0)
                Debug.Log($"PlayerSpawnService: Despawned {count} character(s) for the scene change.");
        }

        private void ServerManager_OnRemoteConnectionState(NetworkConnection conn, RemoteConnectionStateArgs args)
        {
            if (args.ConnectionState == RemoteConnectionState.Stopped && logSpawns)
                Debug.Log($"PlayerSpawnService: Client {conn.ClientId} disconnected.");
        }

        private void QueueSpawn(NetworkConnection conn)
        {
            // Not while a scene loads, nor in a lobby without a hub; the next play scene queues everyone.
            if (conn == null || !conn.IsActive || !_lobby.CharactersMaySpawn)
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
                        !_lobby.CharactersMaySpawn)
                        yield break;
                    if (ResolveConnectionPlayerObject(conn) != null)
                        yield break;

                    // Spawned any earlier, the owner is sent its character while it is still
                    // loading the map and has nowhere to put it.
                    if (conn.IsAuthenticated && conn.LoadedStartScenes(true) && _lobby.PlayScene.IsValid() &&
                        conn.Scenes.Contains(_lobby.PlayScene))
                    {
                        // Out of the round (eliminated, or joined after it began): no character
                        // until the next one. MatchState logs why.
                        if (!MatchState.MaySpawn(clientId))
                            yield break;
                        // A round's countdown: everyone is spawned when the fight starts.
                        if (RoundController.HoldsSpawns())
                            yield break;
                        Spawn(conn);
                        yield break;
                    }

                    if (Time.realtimeSinceStartup > deadline)
                    {
                        Debug.LogWarning($"PlayerSpawnService: client {clientId} did not finish loading '{_lobby.PlayScene.name}' " +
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
            // Into the play scene (hub or map), whichever scene happens to be active: that is
            // where the other connections are, so that is where they can see it.
            networkManager.ServerManager.Spawn(playerObject, conn, _lobby.PlayScene);

            NetworkedCharacter character = playerObject.GetComponent<NetworkedCharacter>();
            if (character != null)
            {
                ApplyAppearance(character, player);
                character.ApplyAuthoritativeSpawnPoseServer(position, rotation);
            }

            if (logSpawns)
                Debug.Log($"PlayerSpawnService: Spawned client {conn.ClientId} ('{player.name}', slot {player.slot}, " +
                          $"{LobbyRules.TeamLabel(player.team)}) in {_lobby.PlayScene.name} at {position}. objectId={playerObject.ObjectId}.");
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

        // A team change in the lobby reaches characters that already exist.
        private void OnLobbyChanged()
        {
            if (networkManager == null || !networkManager.IsServerStarted || !_lobby.CharactersMaySpawn)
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
            character.SetAppearanceServer(player.team, PlayerMaterialManager.DefaultPalette, LobbyRules.ColorIndex(player, settings.teamCount));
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
