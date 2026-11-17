using System;
using System.Collections.Generic;
using FishNet;
using FishNet.Managing.Client;
using FishNet.Managing.Server;
using FishNet.Object;
using Fragsurf.Combat;
using Fragsurf.Movement;
using UnityEngine;

namespace GAUNTLET.Gameplay.Pickups
{
    // The pickup in the world. The root holds the trigger and never moves; the visual is a child
    // that bobs and spins. The trigger is a capsule measured from the visual's meshes, tall enough
    // to cover the bob, so what a player touches or punches is where the model is on every peer
    // (each peer bobs on its own clock). It is claimed by touching it, punching it, or either,
    // as its definition says.
    public class PickupWorldItem : MonoBehaviour, IPunchable
    {
        [SerializeField] private PickupDefinition definition;
        [SerializeField] private PickupSpawnLocation spawnLocation;
        [SerializeField] private bool requireServerAuthority = true;
        [SerializeField] private LayerMask targetLayers = ~0;

        [Header("Hitbox")]
        [Tooltip("The model. It bobs and spins; the root stays put. Empty: the first child with a renderer, or the root itself when the mesh is on the root.")]
        [SerializeField] private Transform visual;
        [Tooltip("On: the trigger is a capsule measured from the visual's meshes. Off: the collider on the prefab is used as it is.")]
        [SerializeField] private bool fitTriggerToVisual = true;
        [Tooltip("Metres added around the model. Zero is the model's own size.")]
        [SerializeField] private float triggerPadding = 0f;

        [Header("Floating")]
        [SerializeField] private float floatAmplitude = 0.12f;
        [SerializeField] private float floatFrequency = 1f;
        [SerializeField] private float spinDegreesPerSecond = 90f;

        private static readonly Dictionary<Mesh, Vector3[]> MeshVertices = new Dictionary<Mesh, Vector3[]>();
        private static readonly List<Vector3> MeasuredPoints = new List<Vector3>();

        private Vector3 _restPosition;
        private bool _hasRestPosition;
        private bool _visualIsRoot;
        private bool _consumed;
        private NetworkObject _networkObject;
        private readonly List<RendererState> _rendererStates = new List<RendererState>();
        private bool _cachedRendererStates;

        public event Action<PickupWorldItem> Consumed;

        public PickupDefinition Definition => definition;
        public PickupSpawnLocation SpawnLocation => spawnLocation;
        public PickupClaimMode ClaimMode => definition != null ? definition.ClaimMode : PickupClaimMode.TouchOrPunch;

        private void Awake()
        {
            _networkObject = GetComponent<NetworkObject>();
            ResolveVisual();
            CacheRendererStates();
            CacheRestPosition();
            FitTrigger();
        }

        private void OnEnable()
        {
            _consumed = false;
            RestoreRendererStates();
            RestoreRestPose();
            FitTrigger();
        }

        private void OnValidate()
        {
            triggerPadding = Mathf.Max(0f, triggerPadding);
            floatAmplitude = Mathf.Max(0f, floatAmplitude);
        }

        private void Update()
        {
            ApplyFloatingMotion();
        }

        public void Initialize(PickupDefinition pickupDefinition, PickupSpawnLocation sourceLocation)
        {
            Consumed = null;
            definition = pickupDefinition;
            spawnLocation = sourceLocation;
            _consumed = false;
            _networkObject = GetComponent<NetworkObject>();
            RestoreRendererStates();
            // The director has placed the root since Awake.
            if (_visualIsRoot)
            {
                _hasRestPosition = false;
                CacheRestPosition();
            }
        }

        ///// Claiming /////

        private void OnTriggerEnter(Collider other)
        {
            TryTouch(other);
        }

        // A player who could not use the pickup on entering (full health) takes it once they can.
        private void OnTriggerStay(Collider other)
        {
            TryTouch(other);
        }

        private void TryTouch(Collider other)
        {
            if (ClaimMode == PickupClaimMode.Punch)
                return;

            if (((1 << other.gameObject.layer) & targetLayers.value) == 0)
                return;

            if (PickupEffectTarget.TryResolve(other, out PickupEffectTarget target))
                TryClaim(target);
        }

        public bool TryPunch(SurfCharacter attacker)
        {
            if (ClaimMode == PickupClaimMode.Touch || attacker == null)
                return false;

            return TryClaim(new PickupEffectTarget(attacker.gameObject, attacker, attacker.GetComponent<NetworkedCharacter>()));
        }

        private bool TryClaim(PickupEffectTarget target)
        {
            if (_consumed || definition == null || !target.IsValid || !CanApplyGameplaySideEffects())
                return false;

            PickupEffectContext context = new PickupEffectContext(
                definition,
                this,
                spawnLocation,
                target,
                TryGetStartedServerManager(out _));

            if (!definition.TryApply(context))
                return false;

            Consume();
            return true;
        }

        private bool CanApplyGameplaySideEffects()
        {
            if (!requireServerAuthority)
                return true;

            if (TryGetStartedServerManager(out _))
                return true;

            return !TryGetStartedClientManager(out _);
        }

        private void Consume()
        {
            if (_consumed)
                return;

            _consumed = true;
            Consumed?.Invoke(this);

            if (_networkObject != null && TryGetStartedServerManager(out ServerManager serverManager))
                serverManager.Despawn(_networkObject, DespawnType.Destroy);
            else
                Destroy(gameObject);
        }

        private static bool TryGetStartedServerManager(out ServerManager serverManager)
        {
            serverManager = InstanceFinder.ServerManager;
            return serverManager != null && serverManager.Started;
        }

        private static bool TryGetStartedClientManager(out ClientManager clientManager)
        {
            clientManager = InstanceFinder.ClientManager;
            return clientManager != null && clientManager.Started;
        }

        ///// Visual /////

        private void ResolveVisual()
        {
            if (visual == null)
            {
                Renderer[] renderers = GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < renderers.Length && visual == null; i++)
                {
                    if (renderers[i].transform != transform)
                        visual = renderers[i].transform;
                }

                // A model nested deeper moves as a whole, from the child of the root.
                while (visual != null && visual.parent != transform)
                    visual = visual.parent;
            }

            if (visual == null)
                visual = transform;

            _visualIsRoot = visual == transform;
        }

        private void ApplyFloatingMotion()
        {
            if (!_hasRestPosition)
                CacheRestPosition();

            float bob = Mathf.Sin(Time.time * Mathf.PI * 2f * Mathf.Max(0f, floatFrequency)) * floatAmplitude;
            if (_visualIsRoot)
                transform.position = _restPosition + Vector3.up * bob;
            else
                visual.localPosition = _restPosition + Vector3.up * bob;

            if (!Mathf.Approximately(spinDegreesPerSecond, 0f))
                visual.Rotate(Vector3.up, spinDegreesPerSecond * Time.deltaTime, Space.World);
        }

        private void CacheRestPosition()
        {
            if (visual == null)
                ResolveVisual();

            _restPosition = _visualIsRoot ? transform.position : visual.localPosition;
            _hasRestPosition = true;
        }

        private void RestoreRestPose()
        {
            if (!_hasRestPosition)
            {
                CacheRestPosition();
                return;
            }

            if (_visualIsRoot)
                _restPosition = transform.position;
            else
                visual.localPosition = _restPosition;
        }

        ///// Trigger /////

        // The trigger is a vertical capsule around the root's Y axis: as wide as the model's
        // widest point from that axis, so the spin never changes it, and as tall as the model
        // plus its bob. Measured with the visual at rest.
        [ContextMenu("Fit Trigger To Visual")]
        public void FitTrigger()
        {
            ResolveVisual();
            Collider[] colliders = GetComponents<Collider>();
            if (!fitTriggerToVisual || !TryMeasureVisual(out float bottom, out float top, out float radius))
            {
                if (colliders.Length == 0)
                    colliders = new Collider[] { gameObject.AddComponent<SphereCollider>() };
                for (int i = 0; i < colliders.Length; i++)
                    colliders[i].isTrigger = true;
                return;
            }

            CapsuleCollider capsule = null;
            for (int i = 0; i < colliders.Length; i++)
            {
                if (capsule == null && colliders[i] is CapsuleCollider found)
                    capsule = found;
                else
                    colliders[i].enabled = false;
            }

            if (capsule == null)
                capsule = gameObject.AddComponent<CapsuleCollider>();

            // A model on the root bobs with its trigger; a child model bobs inside it.
            float travel = _visualIsRoot ? 0f : floatAmplitude;
            bottom -= travel + triggerPadding;
            top += travel + triggerPadding;
            radius += triggerPadding;

            capsule.enabled = true;
            capsule.isTrigger = true;
            capsule.direction = 1;
            capsule.radius = radius;
            capsule.height = Mathf.Max(top - bottom, radius * 2f);
            capsule.center = new Vector3(0f, (top + bottom) * 0.5f, 0f);
        }

        // The model's extent in the root's local space: lowest and highest point, and the
        // furthest point from the Y axis.
        private bool TryMeasureVisual(out float bottom, out float top, out float radius)
        {
            bottom = float.PositiveInfinity;
            top = float.NegativeInfinity;
            radius = 0f;

            MeshFilter[] filters = visual.GetComponentsInChildren<MeshFilter>(true);
            for (int i = 0; i < filters.Length; i++)
            {
                Mesh mesh = filters[i].sharedMesh;
                if (mesh == null)
                    continue;

                Matrix4x4 toRoot = transform.worldToLocalMatrix * filters[i].transform.localToWorldMatrix;
                Vector3[] points = MeshPoints(mesh);
                for (int p = 0; p < points.Length; p++)
                {
                    Vector3 point = toRoot.MultiplyPoint3x4(points[p]);
                    bottom = Mathf.Min(bottom, point.y);
                    top = Mathf.Max(top, point.y);
                    radius = Mathf.Max(radius, new Vector2(point.x, point.z).magnitude);
                }
            }

            return top >= bottom && radius > 0f;
        }

        // A mesh's vertices, or the corners of its bounds when its vertices cannot be read
        // (an imported model without Read/Write). Corners overestimate a round model.
        private static Vector3[] MeshPoints(Mesh mesh)
        {
            if (MeshVertices.TryGetValue(mesh, out Vector3[] points))
                return points;

            if (mesh.isReadable)
            {
                points = mesh.vertices;
            }
            else
            {
                Bounds bounds = mesh.bounds;
                MeasuredPoints.Clear();
                for (int x = -1; x <= 1; x += 2)
                    for (int y = -1; y <= 1; y += 2)
                        for (int z = -1; z <= 1; z += 2)
                            MeasuredPoints.Add(bounds.center + Vector3.Scale(bounds.extents, new Vector3(x, y, z)));
                points = MeasuredPoints.ToArray();
            }

            MeshVertices[mesh] = points;
            return points;
        }

        ///// Pooled reuse /////

        private void CacheRendererStates()
        {
            if (_cachedRendererStates)
                return;

            _rendererStates.Clear();
            Renderer[] renderers = GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer itemRenderer = renderers[i];
                if (itemRenderer == null)
                    continue;

                _rendererStates.Add(new RendererState(
                    itemRenderer,
                    itemRenderer.gameObject.activeSelf,
                    itemRenderer.enabled));
            }

            _cachedRendererStates = true;
        }

        private void RestoreRendererStates()
        {
            CacheRendererStates();

            for (int i = 0; i < _rendererStates.Count; i++)
            {
                RendererState state = _rendererStates[i];
                if (state.Renderer == null)
                    continue;

                if (state.Renderer.gameObject.activeSelf != state.GameObjectActiveSelf)
                    state.Renderer.gameObject.SetActive(state.GameObjectActiveSelf);

                state.Renderer.enabled = state.RendererEnabled;
            }
        }

        private readonly struct RendererState
        {
            public RendererState(Renderer renderer, bool gameObjectActiveSelf, bool rendererEnabled)
            {
                Renderer = renderer;
                GameObjectActiveSelf = gameObjectActiveSelf;
                RendererEnabled = rendererEnabled;
            }

            public Renderer Renderer { get; }
            public bool GameObjectActiveSelf { get; }
            public bool RendererEnabled { get; }
        }
    }
}
