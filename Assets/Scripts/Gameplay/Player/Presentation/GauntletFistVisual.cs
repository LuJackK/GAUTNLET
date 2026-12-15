using UnityEngine;

namespace Fragsurf.Movement {

    // Presentation for the detachable ModularGauntlet fist. Reads MoveData and never writes it.
    // While the fist is detached, hides the rigged Fist inside FistSocket on the arm and drives a
    // world-space copy of Fist.prefab across Flying, Landed and Returning states.
    public class GauntletFistVisual : MonoBehaviour {

        private const float DefaultWorldScale = 2.5f;
        private static readonly Quaternion FlightMeshRotation = Quaternion.Euler(90f, 0f, 0f);
        private const float LandedBobHeight = 0.08f;
        private const float LandedBobSpeed = 4.5f;
        private const float LandedSpinSpeed = 90f;

        private Transform _fistSocket;
        private GameObject _attachedFist;
        private bool _searchedRig;

        private GameObject _worldFist;
        private Renderer[] _worldFistRenderers;
        private PlayerMaterialApplicator _materialApplicator;
        private Material _appliedMaterial;

        private int _lastFrame = -1;
        private float _sinceTick;

        /// <summary>True while this component is actively drawing the world-space fist mesh.</summary>
        public bool IsRenderingWorldFist => _worldFist != null && _worldFist.activeSelf;

        [SerializeField, Range(0.05f, 0.2f)] private float launchDuration = 0.1f;
        [SerializeField, Min(0f)] private float drillDegreesPerSecond = 1440f;
        [SerializeField, Min(0.01f)] private float perimeterWidth = 0.065f;

        private MoveData.FistState _phase;
        private float _age, _settleAge, _scale;
        private bool _resting, _launch, _snap;
        private Vector3 _launchPoint, _attachedHome, _attachedScale, _holderHome, _podHome;
        private Quaternion _startRotation, _contactRotation;
        private Transform _holder, _pod;
        private LineRenderer _outer, _pulse, _shock, _jet;
        private Color _accent;
        private static readonly Color Cyan = new Color(0.15f, 0.9f, 1f);

        public void Apply(MoveData state, MovementConfig config, GameObject fistPrefab) {
            if (!isActiveAndEnabled)
                return;
            EnsureRigReferences();
            RocketConfig rocket = config?.experimental?.rocket;
            bool active = state != null && rocket != null && rocket.enabled && rocket.detachFist;
            var next = active && state.fistState != MoveData.FistState.Charging
                ? state.fistState : MoveData.FistState.Attached;
            bool rewind = active && state.frame < _lastFrame;
            if (rewind || next != _phase || !active) {
                RestoreRig();
                _launch = !rewind && _phase == MoveData.FistState.Attached &&
                          next == MoveData.FistState.Flying && _fistSocket != null;
                _snap = active && !rewind && next == MoveData.FistState.Attached &&
                        (_phase == MoveData.FistState.Landed || _phase == MoveData.FistState.Returning);
                _startRotation = IsRenderingWorldFist && !rewind ? _worldFist.transform.rotation : Quaternion.identity;
                if (_launch) {
                    Transform wrist = _attachedFist != null ? _attachedFist.transform : _fistSocket;
                    _launchPoint = wrist.position;
                    _startRotation = wrist.rotation;
                }
                _phase = next;
                _resting = false;
                _age = _sinceTick = 0f;
            } else {
                _age += Time.deltaTime;
                _sinceTick = state.frame == _lastFrame ? _sinceTick + Time.deltaTime : 0f;
            }
            _lastFrame = active ? state.frame : -1;
            if (_phase == MoveData.FistState.Attached || !EnsureWorldFist(fistPrefab)) {
                SetAttachedFistVisible(true);
                SetWorldFistVisible(false);
                if (active && state.fistState == MoveData.FistState.Charging && _attachedFist != null) {
                    float charge = Mathf.Clamp01(state.rocketCharge);
                    float shake = (0.004f + 0.012f * charge) * Mathf.Sin(Time.time * (48f + 32f * charge));
                    _attachedFist.transform.localPosition = _attachedHome + new Vector3(shake, -0.045f * charge, -shake * 0.6f);
                    _attachedFist.transform.localScale = _attachedScale * (1f + 0.14f * charge);
                } else if (_snap && _attachedFist != null) {
                    float t = Mathf.Clamp01(_age / 0.16f);
                    _attachedFist.transform.localPosition = _attachedHome;
                    _attachedFist.transform.localScale = _attachedScale *
                        (1f - 0.32f * Mathf.Cos(t * 2f * Mathf.PI) * (1f - t));
                    _snap = t < 1f;
                } else if (_attachedFist != null) {
                    _attachedFist.transform.localPosition = _attachedHome;
                    _attachedFist.transform.localScale = _attachedScale;
                }
                return;
            }

            SetAttachedFistVisible(false);
            SetWorldFistVisible(true);
            SyncMaterial();
            Vector3 position = state.rocketPosition + state.rocketVelocity * Mathf.Min(_sinceTick, Time.fixedDeltaTime);
            bool landed = _phase == MoveData.FistState.Landed;
            _jet.enabled = !landed;
            _outer.enabled = _pulse.enabled = landed;
            _shock.enabled = false;
            if (landed)
                DrawDrop(state, rocket, position);
            else
                DrawFlight(state, rocket, position);
        }

        private void DrawFlight(MoveData state, RocketConfig rocket, Vector3 position) {
            bool returning = _phase == MoveData.FistState.Returning;
            Vector3 target = _fistSocket != null ? _fistSocket.position : state.origin + Vector3.up * rocket.muzzleHeight;
            Vector3 axis = returning ? target - position : state.rocketVelocity;
            axis = axis.sqrMagnitude > 0.0001f ? axis.normalized : _startRotation * Vector3.up;
            Vector3 up = Mathf.Abs(axis.y) > 0.999f ? Vector3.forward : Vector3.up;
            Quaternion aim = Quaternion.LookRotation(axis, up) * FlightMeshRotation;
            float t = _launch ? Mathf.Clamp01(_age / Mathf.Max(0.01f, launchDuration)) : 1f;
            float kick = 4f * t * (1f - t);
            if (_launch) {
                position = Vector3.Lerp(_launchPoint, position, t * (2f - t));
                Recoil(_holder, _holderHome, kick * 0.055f);
                Recoil(_pod, _podHome, kick * 0.09f);
                _launch = t < 1f;
            }
            Quaternion rotation = Quaternion.Slerp(_startRotation, aim, t) *
                                  Quaternion.AngleAxis(_age * drillDegreesPerSecond, Vector3.up);
            _worldFist.transform.SetPositionAndRotation(position, rotation);
            Stretch(0.32f * kick);
            _jet.SetPosition(0, position);
            _jet.SetPosition(1, position - axis * ((returning ? 1.1f : 1.65f) + 0.12f * Mathf.Sin(_age * 52f)) * t);
            _jet.startColor = Color.white;
            Color tail = returning ? _accent : new Color(1f, 0.32f, 0.04f);
            _jet.endColor = new Color(tail.r, tail.g, tail.b, 0f);
        }

        private void Recoil(Transform part, Vector3 home, float distance) {
            if (part != null)
                part.localPosition = home - part.parent.InverseTransformVector(_fistSocket.up * distance);
        }

        private void Stretch(float amount) {
            float side = 1f / Mathf.Sqrt(1f + amount);
            _worldFist.transform.localScale = _scale * new Vector3(side, 1f + amount, side);
        }

        private void DrawDrop(MoveData state, RocketConfig rocket, Vector3 position) {
            float radius = SurfCharacter.CurrentFistPickupRadius(state, rocket);
            bool floor = Physics.Raycast(state.rocketPosition + Vector3.up * 0.1f, Vector3.down,
                out RaycastHit hit, 50f, SurfPhysics.groundLayerMask, QueryTriggerInteraction.Ignore);
            Vector3 normal = floor ? hit.normal : Vector3.up;
            Vector3 centre = floor ? hit.point + normal * 0.035f : state.rocketPosition;
            Quaternion plane = Quaternion.FromToRotation(Vector3.up, normal);
            // Detonation clears velocity for one tick, even above a void.
            bool stopped = state.rocketVelocity.sqrMagnitude < 0.01f &&
                (state.rocketTimer > 0f || rocket.fistDropGravity <= 0f ||
                 (floor && hit.distance <= rocket.radius + 0.16f));
            Quaternion tumble = _startRotation * Quaternion.AngleAxis(
                540f * (1f - Mathf.Exp(-3.5f * _age)) + 135f * _age, new Vector3(1f, 0.35f, 0.6f));
            if (stopped && !_resting) {
                _contactRotation = tumble;
                _settleAge = 0f;
            } else if (stopped) {
                _settleAge += Time.deltaTime;
            }
            _resting = stopped;
            float impact = stopped ? Mathf.Clamp01(_settleAge / 0.38f) : 0f;
            float ease = Mathf.SmoothStep(0f, 1f, impact);
            if (stopped) {
                position.y += 0.27f * Mathf.Abs(Mathf.Sin(impact * 2f * Mathf.PI)) * (1f - impact)
                    + ease * (0.09f + LandedBobHeight * Mathf.Sin(_settleAge * LandedBobSpeed));
                tumble = Quaternion.Slerp(_contactRotation,
                    Quaternion.Euler(0f, _settleAge * LandedSpinSpeed, 0f), ease);
            }
            Stretch(stopped ? -0.32f * Mathf.Cos(impact * 4f * Mathf.PI) * (1f - impact) : 0f);
            _worldFist.transform.SetPositionAndRotation(position, tumble);

            bool ready = state.rocketTimer >= rocket.pickupDelay;
            bool close = Vector3.Distance(state.origin, state.rocketPosition) < radius + 1.5f;
            float urgency = rocket.autoReturnTime > 0f
                ? Mathf.Clamp01(1f - (rocket.autoReturnTime - state.rocketTimer) / 1.5f) : 0f;
            float cycle = Mathf.Repeat(_age * 0.85f + urgency * urgency * 2f, 1f);
            Color tint = Color.Lerp(_accent, Color.white, (close ? 0.28f : 0f) + urgency * (1f - cycle) * 0.5f);
            tint.a = ready ? 1f : 0.28f;
            Ring(_outer, centre, plane, radius, perimeterWidth * (ready ? (close ? 1.5f : 1f) : 0.65f), tint);
            tint.a *= (1f - cycle) * 0.8f;
            Ring(_pulse, centre, plane, radius * cycle, perimeterWidth * 0.75f, tint);
            if (stopped && impact < 1f)
                Ring(_shock, centre, plane, 0.2f + 1.3f * ease, 0.13f * (1f - impact), Color.white);
            else if (!stopped && _age < 0.18f)
                Ring(_shock, position, Quaternion.identity, 0.2f + _age * 8f,
                    0.15f * (1f - _age / 0.18f), new Color(1f, 0.52f, 0.12f));
        }

        private readonly Vector3[] _ringPoints = new Vector3[Circle.Length];

        private void Ring(LineRenderer line, Vector3 centre, Quaternion plane, float radius, float width, Color color) {
            line.enabled = radius > 0.01f;
            for (int i = 0; i < line.positionCount; i++)
                _ringPoints[i] = centre + plane * (Circle[i] * radius);
            line.SetPositions(_ringPoints);
            line.startWidth = line.endWidth = width;
            line.startColor = line.endColor = color;
        }

        private static readonly Vector3[] Circle = MakeCircle();

        private static Vector3[] MakeCircle() {
            var points = new Vector3[80];
            for (int i = 0; i < points.Length; i++) {
                float angle = i * 2f * Mathf.PI / points.Length;
                points[i] = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            }
            return points;
        }

        private LineRenderer CreateLine(string label, Material material, bool ring = true) {
            var line = new GameObject(label).AddComponent<LineRenderer>();
            line.transform.SetParent(_worldFist.transform, false);
            line.sharedMaterial = material;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.useWorldSpace = true;
            line.loop = ring;
            line.positionCount = ring ? Circle.Length : 2;
            if (!ring) {
                line.startWidth = 0.26f;
                line.endWidth = 0.015f;
            }
            return line;
        }

        private void RestoreRig() {
            if (_holder != null) _holder.localPosition = _holderHome;
            if (_pod != null) _pod.localPosition = _podHome;
            if (_attachedFist != null) {
                _attachedFist.transform.localPosition = _attachedHome;
                _attachedFist.transform.localScale = _attachedScale;
            }
        }

        private void OnDisable() {
            RestoreRig();
            SetAttachedFistVisible(true);
            SetWorldFistVisible(false);
            if (_materialApplicator != null)
                _materialApplicator.GauntletMaterialChanged -= OnGauntletMaterialChanged;
            if (_worldFist != null)
                Destroy(_worldFist);
            _worldFist = null;
            _worldFistRenderers = null;
            _searchedRig = _launch = _snap = false;
            _holder = _pod = _fistSocket = null;
            _attachedFist = null;
            _phase = MoveData.FistState.Attached;
            _lastFrame = -1;
        }

        private void EnsureRigReferences() {
            if (_searchedRig)
                return;
            _searchedRig = true;

            _materialApplicator = GetComponentInChildren<PlayerMaterialApplicator>(true);
            if (_materialApplicator != null)
                _materialApplicator.GauntletMaterialChanged += OnGauntletMaterialChanged;

            Transform[] children = GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < children.Length; i++) {
                if (children[i].name == "FistSocket") {
                    _fistSocket = children[i];
                    break;
                }
            }

            if (_fistSocket != null) {
                Transform rig = _fistSocket.parent;
                while (rig != null && rig.name != "ModularGauntlet")
                    rig = rig.parent;
                if (rig != null) {
                    _holder = rig.Find("Holder");
                    _pod = rig.Find("Holder/RocketPod") ?? rig.Find("RocketPod");
                    if (_holder != null) _holderHome = _holder.localPosition;
                    if (_pod != null) _podHome = _pod.localPosition;
                }
                for (int i = 0; i < _fistSocket.childCount; i++) {
                    Transform child = _fistSocket.GetChild(i);
                    if (child.name == "Fist") {
                        _attachedFist = child.gameObject;
                        break;
                    }
                }
                if (_attachedFist == null && _fistSocket.childCount > 0)
                    _attachedFist = _fistSocket.GetChild(0).gameObject;
                if (_attachedFist != null) {
                    _attachedHome = _attachedFist.transform.localPosition;
                    _attachedScale = _attachedFist.transform.localScale;
                }
            }
        }

        private bool EnsureWorldFist(GameObject fistPrefab) {
            if (_worldFist != null)
                return true;

            GameObject source = fistPrefab != null ? fistPrefab : _attachedFist;
            if (source == null || source.GetComponentInChildren<Collider>(true) != null)
                return false;

            _worldFist = Instantiate(source);
            _worldFist.name = $"{gameObject.name}_DetachedFist";
            _scale = ResolveWorldScale();
            _accent = Cyan;
            _worldFistRenderers = _worldFist.GetComponentsInChildren<Renderer>(true);
            _worldFist.SetActive(false);
            Material lines = Resources.Load<Material>("FistLines");
            _outer = CreateLine("Pickup perimeter", lines);
            _pulse = CreateLine("Pickup pulse", lines);
            _shock = CreateLine("Impact", lines);
            _jet = CreateLine("Exhaust", lines, false);
            _appliedMaterial = null;
            SyncMaterial();
            return true;
        }

        private float ResolveWorldScale() {
            if (_fistSocket != null) {
                Vector3 lossy = _fistSocket.lossyScale;
                float avg = (Mathf.Abs(lossy.x) + Mathf.Abs(lossy.y) + Mathf.Abs(lossy.z)) / 3f;
                if (avg > 0.25f)
                    return avg;
            }
            return DefaultWorldScale;
        }

        private void OnGauntletMaterialChanged(Material material) {
            ApplyMaterial(material);
        }

        private void SyncMaterial() {
            if (_materialApplicator == null)
                return;
            Material current = _materialApplicator.CurrentGauntletMaterial;
            if (current != null && current != _appliedMaterial)
                ApplyMaterial(current);
        }

        private void ApplyMaterial(Material material) {
            if (material == null || _worldFistRenderers == null)
                return;
            _appliedMaterial = material;
            Color tint = material.HasProperty("_BaseColor") ? material.GetColor("_BaseColor") : Color.white;
            Color.RGBToHSV(tint, out float hue, out float saturation, out float value);
            _accent = saturation > 0.2f && value > 0.1f ? Color.HSVToRGB(hue, saturation, 1f) : Cyan;
            // The team skins bake colour into the albedo and leave the material tint white.
            if (material.HasProperty("_BaseMap") && material.GetTexture("_BaseMap") is Texture skin &&
                skin.name == "GauntletRed64")
                _accent = new Color(1f, 0.18f, 0.08f);
            for (int i = 0; i < _worldFistRenderers.Length; i++) {
                Renderer r = _worldFistRenderers[i];
                if (r == null)
                    continue;
                Material[] mats = r.sharedMaterials;
                if (mats == null || mats.Length == 0)
                    continue;
                mats[0] = material;
                r.sharedMaterials = mats;
            }
        }

        private void SetAttachedFistVisible(bool visible) {
            if (_attachedFist != null && _attachedFist.activeSelf != visible)
                _attachedFist.SetActive(visible);
        }

        private void SetWorldFistVisible(bool visible) {
            if (_worldFist != null && _worldFist.activeSelf != visible)
                _worldFist.SetActive(visible);
        }
    }
}
