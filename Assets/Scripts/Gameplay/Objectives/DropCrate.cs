using System;
using System.Collections;
using System.Collections.Generic;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using Fragsurf.Combat;
using Fragsurf.Movement;
using GAUNTLET.Gameplay.Pickups;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace GAUNTLET.Gameplay.Objectives
{
    public enum DropCratePhase { Telegraph = 0, Falling = 1, Landed = 2, Broken = 3 }

    // PROTOTYPE. A crate that falls from the sky onto a marked spot, launches whoever is under it
    // when it lands, then sits there as a punchable objective: break it with punches and it drops
    // a pickup from its reward pool. A player who is parrying next to it guards it: an enemy's punch
    // on the crate is parried as if it had hit the guard (docs/GAME_DIRECTION.md, "On-stage
    // objectives and power-ups").
    //
    // Everything is decided on the host (landing hit, punches, guard, reward), like melee hits and
    // pickups; nothing here is simulation state. The root sits on the landing spot for the whole
    // life of the crate; the model (visual) is a child that hangs at dropHeight during the
    // telegraph and falls to the root. Clients animate the fall from the phase change, so on a slow
    // connection they see it land slightly after the host decided the hit.
    //
    // The crate is not solid by default (solidWhenLanded): replay assumes static world geometry,
    // and a collider that appears mid-match costs corrections for anyone touching it.
    [RequireComponent(typeof(BoxCollider))]
    public class DropCrate : NetworkBehaviour, IPunchable
    {
        [Header("Shape")]
        [Tooltip("Size of the crate in metres. The trigger, the landing hit and the solid collider follow it.")]
        [SerializeField] private Vector3 size = new Vector3(1.4f, 1.4f, 1.4f);

        [Header("Drop")]
        [Tooltip("Seconds the landing spot is marked before the crate falls.")]
        [SerializeField] private float telegraphSeconds = 2f;
        [Tooltip("Seconds the fall takes.")]
        [SerializeField] private float fallSeconds = 0.45f;
        [Tooltip("Metres above the landing spot the crate hangs during the telegraph.")]
        [SerializeField] private float dropHeight = 18f;

        [Header("Landing hit")]
        [Tooltip("Metres beyond the crate's footprint that still count as under it.")]
        [SerializeField] private float impactPadding = 0.6f;
        [Tooltip("Knockback mode: percentage added to everyone it lands on.")]
        [SerializeField] private float impactPercent = 18f;
        [Tooltip("Health mode: damage to everyone it lands on.")]
        [SerializeField] private int impactDamage = 2;
        [SerializeField] private float impactLaunchBase = 14f;
        [SerializeField] private float impactLaunchScaling = 0.22f;
        [Tooltip("Degrees above level the landing throws players, outward from the crate's centre.")]
        [SerializeField] private float impactUpAngle = 55f;

        [Header("Punchable")]
        [Tooltip("Punches it takes to break the crate.")]
        [SerializeField] private int punchesToBreak = 4;
        [Tooltip("Metres from the crate's surface within which a parrying player guards it.")]
        [SerializeField] private float guardRadius = 2.5f;
        [Tooltip("Seconds a landed crate stays before it vanishes unbroken. Zero: forever.")]
        [SerializeField] private float landedLifetimeSeconds = 45f;
        [Tooltip("Players collide with the landed crate. Off by default: see the class comment.")]
        [SerializeField] private bool solidWhenLanded;

        [Header("Reward")]
        [Tooltip("Pickups the crate may hold. The director's pool replaces this when it spawns the crate.")]
        [SerializeField] private List<PickupDefinition> rewardPool = new List<PickupDefinition>();
        [Tooltip("Metres above the ground the pickup appears.")]
        [SerializeField] private float rewardHeight = 0.9f;

        [Header("Presentation")]
        [SerializeField] private Transform visual;
        [Tooltip("The ground marker shown during the telegraph and the fall.")]
        [SerializeField] private Transform indicator;
        [Tooltip("Inner disc of the marker; grows from nothing to full size as the telegraph runs out.")]
        [SerializeField] private Transform indicatorFill;
        [Tooltip("Optional solid collider (a child on a world layer), enabled while landed when solidWhenLanded is on.")]
        [SerializeField] private Collider solidCollider;
        [SerializeField] private Color hitFlashColor = Color.white;
        [SerializeField] private Color guardFlashColor = new Color(0.2f, 0.9f, 1f);
        [SerializeField] private bool debugLogging = true;

        private readonly SyncVar<int> _phase = new SyncVar<int>((int)DropCratePhase.Telegraph);
        private readonly SyncVar<int> _hits = new SyncVar<int>(0);

        // Server
        private float _phaseEndsAt;
        private readonly Dictionary<SurfCharacter, int> _lastPunchFrame = new Dictionary<SurfCharacter, int>();
        private bool _ended;

        // Presentation
        private float _phaseStartedLocal;
        private float _feedbackStartedLocal = -10f;
        private Color _feedbackColor;
        private float _feedbackStrength;
        private Renderer[] _visualRenderers;
        private Color[] _baseColors;
        private MaterialPropertyBlock _block;

        /// <summary>Server: the crate broke or expired and is about to despawn.</summary>
        public event Action<DropCrate> Ended;

        public DropCratePhase Phase => (DropCratePhase)_phase.Value;
        public Vector3 Size => size;
        public float GuardRadius => guardRadius;

        private BoxCollider Trigger => GetComponent<BoxCollider>();

        private void Awake()
        {
            BoxCollider trigger = Trigger;
            trigger.isTrigger = true;
            trigger.size = size;
            trigger.center = new Vector3(0f, size.y * 0.5f, 0f);
            CacheRenderers();
            _phase.OnChange += Phase_OnChange;
            _hits.OnChange += Hits_OnChange;
        }

        private void OnDestroy()
        {
            _phase.OnChange -= Phase_OnChange;
            _hits.OnChange -= Hits_OnChange;
        }

        /// <summary>Server, before Spawn: the pickups this crate may hold.</summary>
        public void ServerSetRewardPool(IList<PickupDefinition> pool)
        {
            if (pool == null || pool.Count == 0)
                return;
            rewardPool.Clear();
            rewardPool.AddRange(pool);
        }

        public override void OnStartServer()
        {
            base.OnStartServer();
            _ended = false;
            _lastPunchFrame.Clear();
            _phase.Value = (int)DropCratePhase.Telegraph;
            _hits.Value = 0;
            _phaseEndsAt = Time.time + Mathf.Max(0f, telegraphSeconds);
        }

        public override void OnStartClient()
        {
            base.OnStartClient();
            _phaseStartedLocal = Time.time;
            ApplyPhasePresentation(Phase);
        }

        ///// Server flow /////

        private void Update()
        {
            if (IsServerInitialized)
                ServerTick();
            UpdatePresentation();
        }

        private void ServerTick()
        {
            if (_ended)
                return;

            switch (Phase)
            {
                case DropCratePhase.Telegraph:
                    if (Time.time >= _phaseEndsAt)
                    {
                        _phase.Value = (int)DropCratePhase.Falling;
                        _phaseEndsAt = Time.time + Mathf.Max(0.01f, fallSeconds);
                    }
                    break;
                case DropCratePhase.Falling:
                    if (Time.time >= _phaseEndsAt)
                    {
                        _phase.Value = (int)DropCratePhase.Landed;
                        _phaseEndsAt = landedLifetimeSeconds > 0f ? Time.time + landedLifetimeSeconds : float.PositiveInfinity;
                        ServerLandingHit();
                    }
                    break;
                case DropCratePhase.Landed:
                    if (Time.time >= _phaseEndsAt)
                    {
                        Log("expired unbroken");
                        ServerEnd(0f);
                    }
                    break;
            }
        }

        // Everyone whose feet are inside the crate's footprint (plus padding), from just below the
        // ground to a player's height above the crate, is thrown outward from its centre.
        private void ServerLandingHit()
        {
            Vector3 center = transform.position;
            float halfX = size.x * 0.5f + impactPadding;
            float halfZ = size.z * 0.5f + impactPadding;
            float bottom = center.y - 0.5f;
            float top = center.y + size.y + 1.8f;

            NetworkedCharacter[] characters = FindObjectsByType<NetworkedCharacter>(FindObjectsSortMode.None);
            for (int i = 0; i < characters.Length; i++)
            {
                NetworkedCharacter character = characters[i];
                if (character == null || !character.IsServerInitialized)
                    continue;

                Vector3 local = Quaternion.Inverse(transform.rotation) * (character.CurrentPosition - center);
                Vector3 feet = character.CurrentPosition;
                if (Mathf.Abs(local.x) > halfX || Mathf.Abs(local.z) > halfZ || feet.y < bottom || feet.y > top)
                    continue;

                Vector3 outward = feet - center;
                outward.y = 0f;
                if (outward.sqrMagnitude < 0.01f)
                {
                    Vector2 random = UnityEngine.Random.insideUnitCircle.normalized;
                    outward = new Vector3(random.x, 0f, random.y);
                }

                Vector3 direction = KnockbackMath.Lifted(outward.normalized, impactUpAngle);
                if (character.WorldHitServer(impactPercent, impactDamage, impactLaunchBase, impactLaunchScaling, direction, "drop crate"))
                    Log($"landed on objectId={character.ObjectId}");
            }

            LandedRpc();
        }

        // IPunchable. Called on the host every tick a punch's hitbox overlaps the crate, so one
        // lunge counts once: a punch from the same attacker on consecutive frames is the same punch.
        public bool TryPunch(SurfCharacter attacker)
        {
            if (!IsServerInitialized || _ended || Phase != DropCratePhase.Landed || attacker == null || attacker.moveData == null)
                return false;

            int frame = attacker.moveData.frame;
            bool samePunch = _lastPunchFrame.TryGetValue(attacker, out int last) && frame - last >= 0 && frame - last <= 3;
            _lastPunchFrame[attacker] = frame;
            if (samePunch)
                return false;

            NetworkedCharacter attackerNet = attacker.GetComponent<NetworkedCharacter>();
            NetworkedCharacter guard = ServerFindGuard(attackerNet);
            if (guard != null)
            {
                Log($"punch by objectId={attackerNet.ObjectId} parried by guard objectId={guard.ObjectId}");
                GuardedRpc();
                return true;
            }

            _hits.Value = _hits.Value + 1;
            Log($"punched by objectId={(attackerNet != null ? attackerNet.ObjectId : -1)} ({_hits.Value}/{Mathf.Max(1, punchesToBreak)})");
            if (_hits.Value >= Mathf.Max(1, punchesToBreak))
                ServerBreak();
            return true;
        }

        // A parrying player (not the attacker, not on the attacker's team) close enough to the crate.
        // The first one found takes the parry.
        private NetworkedCharacter ServerFindGuard(NetworkedCharacter attacker)
        {
            if (attacker == null)
                return null;

            Bounds box = Trigger.bounds;
            NetworkedCharacter[] characters = FindObjectsByType<NetworkedCharacter>(FindObjectsSortMode.None);
            for (int i = 0; i < characters.Length; i++)
            {
                NetworkedCharacter candidate = characters[i];
                if (candidate == null || candidate == attacker)
                    continue;

                // Measured from the player's middle, so standing on top of the crate counts.
                Vector3 body = candidate.CurrentPosition + Vector3.up * 0.9f;
                if (Vector3.Distance(box.ClosestPoint(body), body) > guardRadius)
                    continue;

                if (candidate.TryParryPunchForObjectiveServer(attacker))
                    return candidate;
            }
            return null;
        }

        private void ServerBreak()
        {
            _phase.Value = (int)DropCratePhase.Broken;
            ServerSpawnReward();
            BrokenRpc();
            ServerEnd(0.3f);
        }

        private void ServerSpawnReward()
        {
            if (rewardPool.Count == 0)
            {
                Log("broke with an empty reward pool");
                return;
            }

            PickupDefinition definition = rewardPool[UnityEngine.Random.Range(0, rewardPool.Count)];
            if (definition == null || definition.PickupPrefab == null)
                return;

            Vector3 position = transform.position + Vector3.up * rewardHeight;
            GameObject prefab = definition.PickupPrefab;
            GameObject instance;
            NetworkObject networkObject = null;
            if (prefab.TryGetComponent(out NetworkObject _))
            {
                networkObject = NetworkManager.GetPooledInstantiated(prefab, position, Quaternion.identity, asServer: true);
                if (networkObject == null)
                {
                    Debug.LogWarning($"[DropCrate] Pickup prefab '{prefab.name}' could not be instantiated by FishNet. Is it in DefaultPrefabObjects?", this);
                    return;
                }
                instance = networkObject.gameObject;
            }
            else
            {
                instance = Instantiate(prefab, position, Quaternion.identity);
            }

            PickupWorldItem pickup = instance.GetComponent<PickupWorldItem>();
            if (pickup == null)
                pickup = instance.AddComponent<PickupWorldItem>();
            pickup.Initialize(definition, null);

            // Same scene as the crate, so the connections that see the crate see the pickup.
            if (instance.transform.parent == null && instance.scene != gameObject.scene)
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(instance, gameObject.scene);

            if (networkObject != null)
                ServerManager.Spawn(networkObject);

            Log($"dropped '{definition.DisplayName}'");
        }

        private void ServerEnd(float delay)
        {
            if (_ended)
                return;
            _ended = true;
            Ended?.Invoke(this);
            StartCoroutine(DespawnAfter(delay));
        }

        private IEnumerator DespawnAfter(float delay)
        {
            if (delay > 0f)
                yield return new WaitForSeconds(delay);
            if (IsServerInitialized)
                ServerManager.Despawn(NetworkObject, DespawnType.Destroy);
        }

        private void Log(string message)
        {
            if (debugLogging)
                Debug.Log($"[DropCrate] {name}: {message}", this);
        }

        ///// Presentation /////

        [ObserversRpc]
        private void LandedRpc() => StartFeedback(Color.white, 0f, 1f);

        [ObserversRpc]
        private void GuardedRpc() => StartFeedback(guardFlashColor, 1f, 0.8f);

        [ObserversRpc]
        private void BrokenRpc() => StartFeedback(hitFlashColor, 1f, 1.5f);

        private void Phase_OnChange(int previous, int next, bool asServer)
        {
            // A host may hear this twice (as server and as client); both apply the same change.
            _phaseStartedLocal = Time.time;
            ApplyPhasePresentation((DropCratePhase)next);
        }

        private void Hits_OnChange(int previous, int next, bool asServer)
        {
            if (next > previous)
                StartFeedback(hitFlashColor, 1f, 0.6f);
        }

        private void StartFeedback(Color color, float flash, float strength)
        {
            _feedbackStartedLocal = Time.time;
            _feedbackColor = color;
            _feedbackStrength = strength;
            if (flash <= 0f)
                _feedbackColor.a = 0f;
        }

        private void ApplyPhasePresentation(DropCratePhase phase)
        {
            bool landed = phase == DropCratePhase.Landed;
            Trigger.enabled = landed;
            if (solidCollider != null)
                solidCollider.enabled = landed && solidWhenLanded;
            if (indicator != null)
                indicator.gameObject.SetActive(phase == DropCratePhase.Telegraph || phase == DropCratePhase.Falling);
            if (visual != null)
                visual.gameObject.SetActive(phase != DropCratePhase.Broken);
        }

        private void UpdatePresentation()
        {
            DropCratePhase phase = Phase;
            float sinceStart = Time.time - _phaseStartedLocal;

            if (visual != null)
            {
                float height = 0f;
                if (phase == DropCratePhase.Telegraph)
                    height = dropHeight;
                else if (phase == DropCratePhase.Falling)
                {
                    float t = Mathf.Clamp01(sinceStart / Mathf.Max(0.01f, fallSeconds));
                    height = dropHeight * (1f - t * t); // accelerating, like a real fall
                }

                // Squash on landing and on hits; a little shake on hits.
                float sinceFeedback = Time.time - _feedbackStartedLocal;
                float pulse = Mathf.Exp(-sinceFeedback * 12f) * _feedbackStrength;
                Vector3 shake = Vector3.zero;
                if (pulse > 0.01f && phase == DropCratePhase.Landed)
                    shake = new Vector3(Mathf.Sin(Time.time * 90f), 0f, Mathf.Cos(Time.time * 77f)) * 0.06f * pulse;

                float damage = Mathf.Clamp01(_hits.Value / (float)Mathf.Max(1, punchesToBreak));
                Vector3 scale = new Vector3(
                    size.x * (1f + 0.15f * pulse),
                    size.y * (1f - 0.2f * pulse),
                    size.z * (1f + 0.15f * pulse)) * (1f - 0.12f * damage);
                visual.localScale = scale;
                visual.localPosition = new Vector3(0f, height + scale.y * 0.5f, 0f) + shake;

                ApplyTint(damage, sinceFeedback);
            }

            if (indicator != null && indicator.gameObject.activeSelf)
            {
                float countdown = phase == DropCratePhase.Telegraph
                    ? Mathf.Clamp01(sinceStart / Mathf.Max(0.01f, telegraphSeconds))
                    : 1f;
                float beat = 1f + 0.06f * Mathf.Sin(Time.time * Mathf.Lerp(6f, 22f, countdown));
                indicator.localScale = new Vector3(size.x + impactPadding * 2f, 1f, size.z + impactPadding * 2f) * beat;
                if (indicatorFill != null)
                    indicatorFill.localScale = new Vector3(countdown, 1f, countdown);
            }
        }

        private void CacheRenderers()
        {
            if (visual == null)
                return;
            _visualRenderers = visual.GetComponentsInChildren<Renderer>(true);
            _baseColors = new Color[_visualRenderers.Length];
            for (int i = 0; i < _visualRenderers.Length; i++)
            {
                Material material = _visualRenderers[i].sharedMaterial;
                _baseColors[i] = material == null ? Color.white
                    : material.HasProperty("_BaseColor") ? material.GetColor("_BaseColor") : material.color;
            }
            _block = new MaterialPropertyBlock();
        }

        // Darker as it takes damage; flashes on a hit (white) or a guarded punch (cyan).
        private void ApplyTint(float damage, float sinceFeedback)
        {
            if (_visualRenderers == null)
                return;
            float flash = _feedbackColor.a > 0f ? Mathf.Clamp01(1f - sinceFeedback / 0.15f) : 0f;
            for (int i = 0; i < _visualRenderers.Length; i++)
            {
                Color color = Color.Lerp(_baseColors[i], _baseColors[i] * 0.35f, damage);
                color = Color.Lerp(color, _feedbackColor, flash);
                color.a = 1f;
                _visualRenderers[i].GetPropertyBlock(_block);
                _block.SetColor("_BaseColor", color);
                _block.SetColor("_Color", color);
                _block.SetColor("_EmissionColor", _feedbackColor * flash * 2f);
                _visualRenderers[i].SetPropertyBlock(_block);
            }
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 0.5f, 0f, 0.8f);
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.DrawWireCube(new Vector3(0f, size.y * 0.5f, 0f), size);
            Gizmos.color = new Color(0.2f, 0.9f, 1f, 0.5f);
            Gizmos.DrawWireCube(new Vector3(0f, size.y * 0.5f, 0f), size + Vector3.one * guardRadius * 2f);
            Gizmos.matrix = Matrix4x4.identity;
            Gizmos.color = new Color(1f, 0.2f, 0.2f, 0.6f);
            Gizmos.DrawLine(transform.position, transform.position + Vector3.up * dropHeight);
        }
    }
}
