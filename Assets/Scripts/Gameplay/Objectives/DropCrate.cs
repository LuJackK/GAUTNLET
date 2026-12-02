using System;
using System.Collections;
using System.Collections.Generic;
using FishNet.Managing.Timing;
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
    // telegraph and falls to the root.
    //
    // Timing is in server ticks. The host advances the phases on TimeManager.OnTick, and every
    // phase's start tick is synced (_phaseStartTick); the durations come from the prefab, which
    // every peer has. Each peer draws the marker and the fall from its own estimate of the
    // server's tick (TimeManager.Tick), not from when the phase change reached it, so every
    // player sees the crate land at the same moment as the host, whatever their ping.
    //
    // The landing hit has a short grace (landingGraceSeconds): a player is thrown only if they
    // are under the crate on the landing tick and still under it after the grace. The host sees a
    // remote player's movement a little late; the grace lets a last-moment dodge that player saw
    // on their own screen reach the host before the hit is decided. Nobody who walks under the
    // crate after it landed is thrown.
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
        [Tooltip("Seconds after landing a player must still be under the crate to be thrown. Gives a remote player's last-moment dodge time to reach the host. Zero: decided on the landing tick.")]
        [SerializeField] private float landingGraceSeconds = 0.1f;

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
        // Server tick the current phase started on. Set before _phase, so a peer that hears of a
        // phase change already has its start.
        private readonly SyncVar<uint> _phaseStartTick = new SyncVar<uint>(0);

        // Server
        private readonly Dictionary<SurfCharacter, int> _lastPunchFrame = new Dictionary<SurfCharacter, int>();
        private readonly List<NetworkedCharacter> _impactCandidates = new List<NetworkedCharacter>();
        private bool _impactPending;
        private uint _impactCheckTick;
        private bool _subscribedToTick;
        private bool _ended;

        // Presentation
        private bool _landFeedbackShown;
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
            UnsubscribeFromTick();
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
            _impactCandidates.Clear();
            _impactPending = false;
            _hits.Value = 0;
            ServerSetPhase(DropCratePhase.Telegraph, TimeManager.Tick);
            if (!_subscribedToTick)
            {
                TimeManager.OnTick += TimeManager_OnTick;
                _subscribedToTick = true;
            }
        }

        public override void OnStopServer()
        {
            base.OnStopServer();
            UnsubscribeFromTick();
        }

        public override void OnStartClient()
        {
            base.OnStartClient();
            // Someone who arrives after the landing does not see it land again.
            _landFeedbackShown = Phase == DropCratePhase.Landed || Phase == DropCratePhase.Broken;
            ApplyPhasePresentation(Phase);
        }

        private void UnsubscribeFromTick()
        {
            if (!_subscribedToTick)
                return;
            if (TimeManager != null)
                TimeManager.OnTick -= TimeManager_OnTick;
            _subscribedToTick = false;
        }

        ///// Ticks /////

        private uint SecondsToTicks(float seconds)
        {
            return TimeManager.TimeToTicks(Mathf.Max(0f, seconds), TickRounding.RoundUp);
        }

        private uint TelegraphTicks => SecondsToTicks(telegraphSeconds);
        private uint FallTicks => Math.Max(1u, SecondsToTicks(fallSeconds));
        private uint LandedLifetimeTicks => SecondsToTicks(landedLifetimeSeconds);
        private uint LandingGraceTicks => SecondsToTicks(landingGraceSeconds);

        private float TicksToSeconds(uint ticks) => (float)(ticks * TimeManager.TickDelta);

        ///// Server flow /////

        private void Update()
        {
            UpdatePresentation();
        }

        private void ServerSetPhase(DropCratePhase phase, uint startTick)
        {
            _phaseStartTick.Value = startTick;
            _phase.Value = (int)phase;
        }

        private void TimeManager_OnTick()
        {
            if (!IsServerInitialized || _ended)
                return;

            uint tick = TimeManager.Tick;
            uint start = _phaseStartTick.Value;
            switch (Phase)
            {
                case DropCratePhase.Telegraph:
                    if (tick >= start + TelegraphTicks)
                        ServerSetPhase(DropCratePhase.Falling, tick);
                    break;
                case DropCratePhase.Falling:
                    if (tick >= start + FallTicks)
                    {
                        ServerSetPhase(DropCratePhase.Landed, tick);
                        ServerBeginImpact(tick);
                    }
                    break;
                case DropCratePhase.Landed:
                    if (_impactPending && tick >= _impactCheckTick)
                        ServerResolveImpact();
                    if (landedLifetimeSeconds > 0f && tick >= start + LandedLifetimeTicks)
                    {
                        Log("expired unbroken");
                        ServerEnd(0f);
                    }
                    break;
            }
        }

        // Landing tick: everyone under the crate now is a candidate. They are thrown after the
        // grace if they are still under it (ServerResolveImpact).
        private void ServerBeginImpact(uint landingTick)
        {
            _impactCandidates.Clear();
            NetworkedCharacter[] characters = FindObjectsByType<NetworkedCharacter>(FindObjectsSortMode.None);
            for (int i = 0; i < characters.Length; i++)
            {
                if (IsUnderCrate(characters[i]))
                    _impactCandidates.Add(characters[i]);
            }

            _impactCheckTick = landingTick + LandingGraceTicks;
            _impactPending = true;
            if (_impactCheckTick <= landingTick)
                ServerResolveImpact();
        }

        // Everyone whose feet are inside the crate's footprint (plus padding), from just below the
        // ground to a player's height above the crate.
        private bool IsUnderCrate(NetworkedCharacter character)
        {
            if (character == null || !character.IsServerInitialized)
                return false;

            Vector3 center = transform.position;
            float halfX = size.x * 0.5f + impactPadding;
            float halfZ = size.z * 0.5f + impactPadding;
            float bottom = center.y - 0.5f;
            float top = center.y + size.y + 1.8f;

            Vector3 feet = character.CurrentPosition;
            Vector3 local = Quaternion.Inverse(transform.rotation) * (feet - center);
            return Mathf.Abs(local.x) <= halfX && Mathf.Abs(local.z) <= halfZ && feet.y >= bottom && feet.y <= top;
        }

        // After the grace: the candidates still under the crate are thrown outward from its centre.
        private void ServerResolveImpact()
        {
            _impactPending = false;
            Vector3 center = transform.position;
            for (int i = 0; i < _impactCandidates.Count; i++)
            {
                NetworkedCharacter character = _impactCandidates[i];
                if (!IsUnderCrate(character))
                {
                    if (character != null)
                        Log($"objectId={character.ObjectId} got out from under it in the grace");
                    continue;
                }

                Vector3 feet = character.CurrentPosition;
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
            _impactCandidates.Clear();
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
        private void GuardedRpc() => StartFeedback(guardFlashColor, 1f, 0.8f);

        [ObserversRpc]
        private void BrokenRpc() => StartFeedback(hitFlashColor, 1f, 1.5f);

        private void Phase_OnChange(int previous, int next, bool asServer)
        {
            // A host may hear this twice (as server and as client); both apply the same change.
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
            if (visual != null)
                visual.gameObject.SetActive(phase != DropCratePhase.Broken);
        }

        // Seconds since the current phase started, on this peer's estimate of the server's tick
        // (the host's own tick on the host). Not when the phase change arrived, so a slow
        // connection does not see the marker fill or the crate fall late.
        private float PhaseElapsedSeconds()
        {
            var timeManager = TimeManager;
            if (timeManager == null)
                return 0f;
            double now = timeManager.Tick + timeManager.GetTickPercentAsDouble();
            double elapsed = (now - _phaseStartTick.Value) * timeManager.TickDelta;
            return (float)Math.Max(0d, elapsed);
        }

        private void UpdatePresentation()
        {
            if (!IsSpawned || TimeManager == null)
                return;

            DropCratePhase phase = Phase;
            float sinceStart = PhaseElapsedSeconds();
            float telegraph = TicksToSeconds(TelegraphTicks);
            float fall = TicksToSeconds(FallTicks);

            // Where the drop is on the server's clock. The fall starts when the telegraph's ticks
            // run out, even if the phase change has not arrived yet.
            float fallT = -1f;
            if (phase == DropCratePhase.Telegraph && sinceStart >= telegraph)
                fallT = (sinceStart - telegraph) / Mathf.Max(0.001f, fall);
            else if (phase == DropCratePhase.Falling)
                fallT = sinceStart / Mathf.Max(0.001f, fall);
            fallT = fallT < 0f ? -1f : Mathf.Clamp01(fallT);

            bool landedVisual = phase == DropCratePhase.Landed || fallT >= 1f;
            if (landedVisual && !_landFeedbackShown && phase != DropCratePhase.Broken)
            {
                _landFeedbackShown = true;
                StartFeedback(Color.white, 0f, 1f);
            }

            if (indicator != null)
            {
                bool showIndicator = (phase == DropCratePhase.Telegraph || phase == DropCratePhase.Falling) && !landedVisual;
                if (indicator.gameObject.activeSelf != showIndicator)
                    indicator.gameObject.SetActive(showIndicator);
            }

            if (visual != null)
            {
                float height = 0f;
                if (landedVisual)
                    height = 0f;
                else if (fallT >= 0f)
                    height = dropHeight * (1f - fallT * fallT); // accelerating, like a real fall
                else if (phase == DropCratePhase.Telegraph)
                    height = dropHeight;

                // Squash on landing and on hits; a little shake on hits.
                float sinceFeedback = Time.time - _feedbackStartedLocal;
                float pulse = Mathf.Exp(-sinceFeedback * 12f) * _feedbackStrength;
                Vector3 shake = Vector3.zero;
                if (pulse > 0.01f && landedVisual)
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
                    ? Mathf.Clamp01(sinceStart / Mathf.Max(0.01f, telegraph))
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
