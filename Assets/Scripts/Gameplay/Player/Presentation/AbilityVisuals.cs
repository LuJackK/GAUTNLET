using UnityEngine;

namespace Fragsurf.Movement {

    // Placeholder visuals for the experimental abilities, so they can be seen and tuned before any
    // real effects exist: the rocket, a sphere the size of each blast, and a text readout for the
    // local player. Added by SurfCharacter when MovementConfig.experimental.showDebugVisuals is on.
    // Reads MoveData and never writes it.
    //
    public class AbilityVisuals : MonoBehaviour {
        private const float BlastSeconds = 0.35f;



        private Transform _rocket;
        private Renderer _rocketRenderer;
        private Transform _pickupRing;
        private Renderer _pickupRingRenderer;
        private Transform _blast;
        private Renderer _blastRenderer;
        private MaterialPropertyBlock _block;
        private float _blastAge = BlastSeconds;
        private float _blastRadius;
        private Color _blastColor;

        private bool _wasRocketActive;
        private bool _wasSlamDiving;
        private int _lastFrame = -1;
        private float _sinceTick;
        private string _readout = string.Empty;
        private GUIStyle _style;

        public void Apply(MoveData state, MovementConfig config, Vector3 feet, bool isLocalPlayer, bool suppressRocketSphere = false) {
            ExperimentalAbilityConfig abilities = config.experimental;
            if (state.frame != _lastFrame) {
                _lastFrame = state.frame;
                _sinceTick = 0f;
            } else {
                _sinceTick += Time.deltaTime;
            }

            // Rocket / fist: carried forward from the last simulated position, for at most one tick.
            bool inWorld = state.rocketActive || (abilities.rocket.detachFist &&
                (state.fistState == MoveData.FistState.Flying || state.fistState == MoveData.FistState.Landed ||
                 state.fistState == MoveData.FistState.Returning));
            if (inWorld && !suppressRocketSphere) {
                EnsureObjects();
                _rocket.gameObject.SetActive(true);
                _rocket.position = state.rocketPosition + state.rocketVelocity * Mathf.Min(_sinceTick, Time.fixedDeltaTime);
                _rocket.localScale = Vector3.one * Mathf.Max(0.02f, abilities.rocket.radius * 2f);
                Color color = state.fistState == MoveData.FistState.Landed
                    ? new Color(0.25f, 0.9f, 1f, 1f)
                    : state.fistState == MoveData.FistState.Returning
                        ? new Color(0.5f, 1f, 0.55f, 1f)
                        : new Color(1f, 0.55f, 0.1f, 1f);
                SetColor(_rocketRenderer, color);
            } else if (_rocket != null) {
                _rocket.gameObject.SetActive(false);
            }
            if (_wasRocketActive && !state.rocketActive && abilities.rocket.enabled) {
                float blastRadius = abilities.rocket.blastRadius * abilities.rocket.BlastRadiusScaleForCharge(state.rocketCharge);
                ShowBlast(state.rocketPosition, blastRadius, new Color(1f, 0.45f, 0.1f, 0.35f));
            }
            _wasRocketActive = state.rocketActive;

            // Landed fist pickup zone: translucent disc that grows as the pickup radius expands.
            bool showPickupRing = !suppressRocketSphere && abilities.rocket.enabled && abilities.rocket.detachFist &&
                                  state.fistState == MoveData.FistState.Landed;
            if (showPickupRing) {
                EnsureObjects();
                float radius = SurfCharacter.CurrentFistPickupRadius(state, abilities.rocket);
                _pickupRing.gameObject.SetActive(true);
                _pickupRing.position = state.rocketPosition;
                _pickupRing.localScale = new Vector3(radius * 2f, 0.04f, radius * 2f);
                SetColor(_pickupRingRenderer, new Color(0.25f, 0.85f, 1f, 0.18f));
            } else if (_pickupRing != null) {
                _pickupRing.gameObject.SetActive(false);
            }

            // Slam: a dive that ended on the ground landed.
            bool slam = state.moveType == MoveType.HeavyMelee && state.meleeKind == MoveData.MeleeKind.Slam;
            bool slamDiving = slam && state.meleeState == MoveData.MeleeState.Lunging;
            if (_wasSlamDiving && slam && state.meleeState == MoveData.MeleeState.Recovery && state.grounded)
                ShowBlast(feet, abilities.slam.impactRadius, new Color(0.3f, 0.7f, 1f, 0.35f));
            _wasSlamDiving = slamDiving;

            _readout = isLocalPlayer ? BuildReadout(state, config) : string.Empty;
        }

        private void Update() {
            if (_blast == null || _blastAge >= BlastSeconds)
                return;
            _blastAge += Time.deltaTime;
            float t = Mathf.Clamp01(_blastAge / BlastSeconds);
            if (t >= 1f) {
                _blast.gameObject.SetActive(false);
                return;
            }
            // Reaches full size early, then fades, so the radius can be read.
            _blast.localScale = Vector3.one * (_blastRadius * 2f * Mathf.Clamp01(0.2f + t * 4f));
            Color color = _blastColor;
            color.a *= 1f - t;
            SetColor(_blastRenderer, color);
        }

        private void OnDisable() {
            _blastAge = BlastSeconds;
            _wasRocketActive = _wasSlamDiving = false;
            _readout = string.Empty;
            if (_rocket != null) Destroy(_rocket.gameObject);
            if (_pickupRing != null) Destroy(_pickupRing.gameObject);
            if (_blast != null) Destroy(_blast.gameObject);
            _rocket = _pickupRing = _blast = null;
        }

        private void OnGUI() {
            if (string.IsNullOrEmpty(_readout))
                return;
            if (_style == null)
                _style = new GUIStyle(GUI.skin.label) { fontSize = 14, richText = false, alignment = TextAnchor.LowerLeft };
            GUI.Label(new Rect(12f, Screen.height - 250f, 520f, 240f), _readout, _style);
        }

        private void ShowBlast(Vector3 centre, float radius, Color color) {
            if (radius <= 0f)
                return;
            EnsureObjects();
            _blast.position = centre;
            _blastRadius = radius;
            _blastColor = color;
            _blastAge = 0f;
            _blast.localScale = Vector3.one * (radius * 0.4f);
            SetColor(_blastRenderer, color);
            _blast.gameObject.SetActive(true);
        }

        private static string BuildReadout(MoveData state, MovementConfig config) {
            ExperimentalAbilityConfig abilities = config.experimental;
            System.Text.StringBuilder text = new System.Text.StringBuilder(160);
            if (abilities.rocket.enabled) {
                if (abilities.rocket.detachFist) {
                    text.Append("Rocket Fist [E / RMB]: ");
                    switch (state.fistState) {
                        case MoveData.FistState.Charging:
                            text.AppendLine($"charging {Mathf.RoundToInt(Mathf.Clamp01(state.rocketCharge) * 100f)}%");
                            break;
                        case MoveData.FistState.Flying:
                            text.AppendLine("in flight [disarmed]");
                            break;
                        case MoveData.FistState.Landed: {
                            float pickupRadius = SurfCharacter.CurrentFistPickupRadius(state, abilities.rocket);
                            float returnIn = Mathf.Max(0f, abilities.rocket.autoReturnTime - state.rocketTimer);
                            text.AppendLine($"landed ({pickupRadius:0.0}m / {returnIn:0.0}s) [disarmed]");
                            break;
                        }
                        case MoveData.FistState.Returning:
                            text.AppendLine("returning [disarmed]");
                            break;
                        default:
                            text.AppendLine(state.rocketCooldownTimer > 0f ? $"{state.rocketCooldownTimer:0.0}s" : "ready");
                            break;
                    }
                } else {
                    text.Append("Rocket [E / RMB]: ");
                    text.AppendLine(state.rocketActive ? "in flight" :
                        state.rocketCooldownTimer > 0f ? $"{state.rocketCooldownTimer:0.0}s" : "ready");
                }
            }
            if (abilities.slam.enabled) {
                bool slam = state.moveType == MoveType.HeavyMelee && state.meleeKind == MoveData.MeleeKind.Slam;
                text.Append("Slam [R]: ");
                if (abilities.slam.requiresCharges) text.Append('x').Append(state.slamCharges).Append(' ');
                text.AppendLine(slam ? state.meleeState.ToString() :
                    abilities.slam.requiresCharges && !PickupBuffs.HasSlamCharge(state) ? "no charges" :
                    state.meleeCooldownTimer > 0f ? $"{state.meleeCooldownTimer:0.0}s" : "ready");
            }
            if (abilities.chargePunch.enabled) {
                bool charging = state.moveType == MoveType.HeavyMelee && state.meleeKind == MoveData.MeleeKind.Heavy &&
                                state.meleeState == MoveData.MeleeState.Charging;
                float charge = Mathf.InverseLerp(config.heavyMeleeMinCharge, config.heavyMeleeChargeTime, state.meleeTimer);
                text.Append("Charge punch [Q]: ");
                text.AppendLine(charging
                    ? $"{Mathf.Lerp(abilities.chargePunch.distance.x, abilities.chargePunch.distance.y, charge):0.0} m"
                    : "-");
            }
            if (abilities.jetpack.enabled) {
                text.Append("Jetpack [hold Space]: ");
                text.AppendLine(state.jetpackTimer > 0f ? $"{state.jetpackTimer:0.0}s" :
                    abilities.jetpack.requiresFuel && !PickupBuffs.HasJetpackFuel(state) ? "no fuel" :
                    state.jetpackUsed ? "used" : "ready");
            }
            PickupBuffs.AppendReadout(text, state);
            return text.ToString();
        }

        private void EnsureObjects() {
            if (_rocket != null)
                return;
            _block = new MaterialPropertyBlock();
            _rocket = CreateSphere("RocketVisual", out _rocketRenderer);
            _pickupRing = CreateSphere("FistPickupRingVisual", out _pickupRingRenderer);
            _blast = CreateSphere("BlastVisual", out _blastRenderer);
        }

        // World-space spheres, not children: they stay where the simulation put them.
        private static Transform CreateSphere(string name, out Renderer renderer) {
            var sphere = new GameObject(name);
            sphere.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("New-Sphere.fbx");
            renderer = sphere.AddComponent<MeshRenderer>();
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.sharedMaterial = Resources.Load<Material>("FistLines");
            sphere.SetActive(false);
            return sphere.transform;
        }

        private void SetColor(Renderer target, Color color) {
            target.GetPropertyBlock(_block);
            _block.SetColor("_Color", color);
            _block.SetColor("_BaseColor", color);
            target.SetPropertyBlock(_block);
        }
    }
}
