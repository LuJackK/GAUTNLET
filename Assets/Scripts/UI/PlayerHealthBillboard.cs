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

            _label.text = string.IsNullOrEmpty(playerName) ? health.ToString() : playerName + "\n" + health;
            _label.color = color;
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
