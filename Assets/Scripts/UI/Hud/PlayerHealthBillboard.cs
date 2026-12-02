using Fragsurf.Movement;
using GAUNTLET.Networking;
using UnityEngine;

namespace GAUNTLET.UI
{
    public class PlayerHealthBillboard : MonoBehaviour
    {
        [SerializeField] private Vector3 localOffset = new Vector3(0f, 2.25f, 0f);
        [SerializeField] private float fontSize = 10f;
        [SerializeField] private Color textColor = Color.white;

        private NetworkedCharacter _networkedCharacter;
        private SurfCharacter _surfCharacter;
        private Transform _labelRoot;
        private TextMesh _label;
        private Camera _cachedCamera;
        private Lobby _lobby;
        // -1 when not stunned, otherwise which half of the flash is showing.
        private int _shownStunPhase = -1;
        private const float StunFlashRate = 6f;
        private static readonly string StunColorA = "#ffd040";
        private static readonly string StunColorB = "#ffffff";

        public void Initialize(NetworkedCharacter networkedCharacter, SurfCharacter surfCharacter)
        {
            if (_networkedCharacter == networkedCharacter && _label != null)
            {
                UpdateLabel(networkedCharacter.CurrentHealth);
                return;
            }

            Unsubscribe();

            _networkedCharacter = networkedCharacter;
            _surfCharacter = surfCharacter;

            EnsureLabelObjects();

            if (_networkedCharacter != null)
            {
                _networkedCharacter.HealthChanged += NetworkedCharacter_HealthChanged;
                _networkedCharacter.DamagePercentChanged += NetworkedCharacter_DamagePercentChanged;
                _networkedCharacter.AppearanceChanged += RefreshLabel;
                // The name comes from the lobby roster, which can arrive after the character does.
                if (Lobby.TryGetInstance(out _lobby))
                    _lobby.Changed += RefreshLabel;
                UpdateLabel(_networkedCharacter.CurrentHealth);
            }
        }

        private void OnDestroy()
        {
            Unsubscribe();
        }

        private void Unsubscribe()
        {
            if (_networkedCharacter != null)
            {
                _networkedCharacter.HealthChanged -= NetworkedCharacter_HealthChanged;
                _networkedCharacter.DamagePercentChanged -= NetworkedCharacter_DamagePercentChanged;
                _networkedCharacter.AppearanceChanged -= RefreshLabel;
            }

            if (_lobby != null)
                _lobby.Changed -= RefreshLabel;
            _lobby = null;
        }

        private void RefreshLabel()
        {
            if (_networkedCharacter != null)
                UpdateLabel(_networkedCharacter.CurrentHealth);
        }

        private void LateUpdate()
        {
            if (_labelRoot == null || _networkedCharacter == null)
                return;

            bool shouldShow = !_networkedCharacter.IsOwner;
            if (_labelRoot != null && _labelRoot.gameObject.activeSelf != shouldShow)
                _labelRoot.gameObject.SetActive(shouldShow);

            if (!shouldShow)
                return;

            // Knockback mode: STUNNED flashes over the name while the player is in hitstun, read from
            // the state this peer shows for them (interpolated host state on a client).
            int stunPhase = StunPhase();
            if (stunPhase != _shownStunPhase)
            {
                _shownStunPhase = stunPhase;
                RefreshLabel();
            }

            Transform anchor = ResolveAnchor();
            _labelRoot.position = anchor.position + localOffset;

            Camera cameraToFace = ResolveCamera();
            if (cameraToFace == null)
                return;

            Vector3 forward = _labelRoot.position - cameraToFace.transform.position;
            if (forward.sqrMagnitude > 0.0001f)
                _labelRoot.rotation = Quaternion.LookRotation(forward.normalized, Vector3.up);
        }

        private void NetworkedCharacter_HealthChanged(int prev, int next, bool asServer)
        {
            UpdateLabel(next);
        }

        private void NetworkedCharacter_DamagePercentChanged(float prev, float next, bool asServer)
        {
            RefreshLabel();
        }

        private void EnsureLabelObjects()
        {
            if (_labelRoot == null)
            {
                Transform existing = transform.Find("HealthBillboard");
                _labelRoot = existing;

                if (_labelRoot == null)
                {
                    GameObject root = new GameObject("HealthBillboard");
                    root.transform.SetParent(transform, false);
                    _labelRoot = root.transform;
                }
            }

            if (_label == null)
            {
                _label = _labelRoot.GetComponent<TextMesh>();
                if (_label == null)
                    _label = _labelRoot.gameObject.AddComponent<TextMesh>();

                _label.alignment = TextAlignment.Center;
                _label.anchor = TextAnchor.MiddleCenter;
                _label.fontSize = Mathf.RoundToInt(fontSize * 10f);
                _label.characterSize = 0.18f;
                _label.color = textColor;
                _label.text = string.Empty;

                MeshRenderer renderer = _label.GetComponent<MeshRenderer>();
                if (renderer != null)
                    renderer.sortingOrder = 100;

                _label.transform.localScale = Vector3.one * 0.45f;
            }
        }

        private void UpdateLabel(int health)
        {
            if (_label == null)
                EnsureLabelObjects();

            if (_label == null)
                return;

            // The player's name over their health, in the colour they wear: in a team match
            // that is the team's colour, which is how a team-mate is told from an enemy.
            string playerName = null;
            Color color = textColor;
            if (_networkedCharacter != null)
            {
                FishNet.Object.NetworkObject networkObject = _networkedCharacter.NetworkObject;
                if (_lobby != null && networkObject != null && networkObject.IsSpawned &&
                    _lobby.TryGetPlayer(networkObject.OwnerId, out LobbyPlayer player))
                    playerName = player.name;
                if (_networkedCharacter.ColorIndex >= 0 &&
                    PlayerMaterialManager.TryGetColor(_networkedCharacter.PaletteIndex, _networkedCharacter.ColorIndex, out Color worn))
                    color = worn;
            }

            if (_networkedCharacter != null && _networkedCharacter.IsKnockbackMode)
            {
                UpdateKnockbackLabel(playerName, color);
                return;
            }

            _label.text = string.IsNullOrEmpty(playerName) ? health.ToString() : playerName + "\n" + health;
            _label.color = color;
        }

        // Knockback mode: the name heats up from white to dark red as the percentage rises, with
        // the exact number after it, so it reads with any palette and without colour vision. The
        // colour the player wears (their team's, in a team game) moves to a marker in front.
        private void UpdateKnockbackLabel(string playerName, Color worn)
        {
            float percent = _networkedCharacter.DamagePercent;
            float fullAt = _surfCharacter != null && _surfCharacter.movementConfig != null
                ? _surfCharacter.movementConfig.combat.fullHeatPercent
                : 150f;
            Color heat = DamageHeat.Evaluate(percent, fullAt);

            string marker = "<color=#" + ColorUtility.ToHtmlStringRGB(worn) + ">■</color> ";
            string number = "<size=" + Mathf.RoundToInt(_label.fontSize * 0.75f) + ">" + DamageHeat.Format(percent) + "</size>";
            _label.richText = true;
            _label.text = string.IsNullOrEmpty(playerName) ? marker + number : marker + playerName + "  " + number;
            int stunPhase = StunPhase();
            if (stunPhase >= 0)
                _label.text = "<color=" + (stunPhase == 0 ? StunColorA : StunColorB) + ">STUNNED</color>\n" + _label.text;
            _label.color = heat;
        }

        private int StunPhase()
        {
            if (_networkedCharacter == null || !_networkedCharacter.IsKnockbackMode || _surfCharacter == null || !_surfCharacter.InHitstun)
                return -1;
            return Mathf.FloorToInt(Time.time * StunFlashRate) % 2;
        }

        private Transform ResolveAnchor()
        {
            return transform;
        }

        private Camera ResolveCamera()
        {
            if (_cachedCamera != null && _cachedCamera.isActiveAndEnabled)
                return _cachedCamera;

            _cachedCamera = Camera.main;
            if (_cachedCamera != null && _cachedCamera.isActiveAndEnabled)
                return _cachedCamera;

            _cachedCamera = FindFirstObjectByType<Camera>();
            return _cachedCamera != null && _cachedCamera.isActiveAndEnabled ? _cachedCamera : null;
        }
    }
}
