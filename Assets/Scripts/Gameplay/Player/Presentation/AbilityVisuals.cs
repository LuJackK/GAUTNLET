using UnityEngine;

namespace Fragsurf.Movement {

    // Placeholder visuals for the experimental abilities, so they can be seen and tuned before any
    // real effects exist: the rocket, a sphere the size of each blast, and a text readout for the
    // local player. Added by SurfCharacter when MovementConfig.experimental.showDebugVisuals is on.
    // Reads MoveData and never writes it.
    //
    // TODO(vfx): replace with authored effect prefabs played through PlayerVFXController when the
    // abilities get real effects. The Shader.Find material in SharedMaterial() can be stripped from
    // a build, so this must not ship as the final presentation.
    public class AbilityVisuals : MonoBehaviour {
        private const float BlastSeconds = 0.35f;

        private static Material _material;

        private Transform _rocket;
        private Renderer _rocketRenderer;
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

        public void Apply(MoveData state, MovementConfig config, Vector3 feet, bool isLocalPlayer) {
            ExperimentalAbilityConfig abilities = config.experimental;
            if (state.frame != _lastFrame) {
                _lastFrame = state.frame;
                _sinceTick = 0f;
            } else {
                _sinceTick += Time.deltaTime;
            }

            // Rocket: carried forward from the last simulated position, for at most one tick.
            if (state.rocketActive) {
                EnsureObjects();
                _rocket.gameObject.SetActive(true);
                _rocket.position = state.rocketPosition + state.rocketVelocity * Mathf.Min(_sinceTick, Time.fixedDeltaTime);
                _rocket.localScale = Vector3.one * Mathf.Max(0.02f, abilities.rocket.radius * 2f);
                SetColor(_rocketRenderer, new Color(1f, 0.55f, 0.1f, 1f));
            } else if (_rocket != null) {
                _rocket.gameObject.SetActive(false);
            }
            if (_wasRocketActive && !state.rocketActive && abilities.rocket.enabled)
                ShowBlast(state.rocketPosition, abilities.rocket.blastRadius, new Color(1f, 0.45f, 0.1f, 0.35f));
            _wasRocketActive = state.rocketActive;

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
            if (_rocket != null) _rocket.gameObject.SetActive(false);
            if (_blast != null) _blast.gameObject.SetActive(false);
            _wasRocketActive = _wasSlamDiving = false;
            _readout = string.Empty;
        }

        private void OnDestroy() {
            if (_rocket != null) Destroy(_rocket.gameObject);
            if (_blast != null) Destroy(_blast.gameObject);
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
                text.Append("Rocket [E / RMB]: ");
                text.AppendLine(state.rocketActive ? "in flight" :
                    state.rocketCooldownTimer > 0f ? $"{state.rocketCooldownTimer:0.0}s" : "ready");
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
            _blast = CreateSphere("BlastVisual", out _blastRenderer);
        }

        // World-space spheres, not children: they stay where the simulation put them.
        private static Transform CreateSphere(string name, out Renderer renderer) {
            GameObject sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sphere.name = name;
            Destroy(sphere.GetComponent<Collider>());
            renderer = sphere.GetComponent<Renderer>();
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            Material material = SharedMaterial();
            if (material != null)
                renderer.sharedMaterial = material;
            sphere.SetActive(false);
            return sphere.transform;
        }

        private void SetColor(Renderer target, Color color) {
            target.GetPropertyBlock(_block);
            _block.SetColor("_Color", color);
            _block.SetColor("_BaseColor", color);
            target.SetPropertyBlock(_block);
        }

        // An unlit alpha-blended material from whichever shader the project has.
        private static Material SharedMaterial() {
            if (_material != null)
                return _material;
            Shader shader = Shader.Find("Sprites/Default")
                ?? Shader.Find("Universal Render Pipeline/Particles/Unlit")
                ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null)
                return null;
            _material = new Material(shader);
            if (_material.HasProperty("_Surface")) _material.SetFloat("_Surface", 1f);
            if (_material.HasProperty("_SrcBlend")) _material.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (_material.HasProperty("_DstBlend")) _material.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            if (_material.HasProperty("_ZWrite")) _material.SetFloat("_ZWrite", 0f);
            _material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            return _material;
        }
    }
}
