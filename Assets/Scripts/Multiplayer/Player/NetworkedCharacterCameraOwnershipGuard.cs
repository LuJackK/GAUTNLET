using UnityEngine;

namespace Fragsurf.Movement {

    internal sealed class NetworkedCharacterCameraOwnershipGuard {
        private const string MainCameraTag = "MainCamera";
        private const string UntaggedTag = "Untagged";

        private readonly NetworkedCharacter _owner;

        public NetworkedCharacterCameraOwnershipGuard(NetworkedCharacter owner) {
            _owner = owner;
        }

        public void ApplyOwnershipState() {
            bool shouldEnable = _owner.DebugHasLocalAuthority;

            SurfCharacter character = _owner.Character;
            if (character == null || character.viewTransform == null)
                return;

            Camera cam = character.viewTransform.GetComponentInChildren<Camera>(true);
            if (cam != null) {
                cam.enabled = shouldEnable;
                cam.tag = shouldEnable ? MainCameraTag : UntaggedTag;
            }

            AudioListener listener = character.viewTransform.GetComponentInChildren<AudioListener>(true);
            if (listener != null)
                listener.enabled = shouldEnable;
        }

        public void LateUpdate() {
            if (_owner.EnforceCameraOwnershipInvariant)
                EnsureCameraOwnershipInvariant();
        }

        private void EnsureCameraOwnershipInvariant() {
            SurfCharacter character = _owner.Character;
            if (character == null || character.viewTransform == null)
                return;

            if (!_owner.HasResolvedLocalConnection)
                return;

            bool shouldEnable = _owner.DebugHasLocalAuthority;
            Camera cam = character.viewTransform.GetComponentInChildren<Camera>(true);
            AudioListener listener = character.viewTransform.GetComponentInChildren<AudioListener>(true);

            if (cam != null) {
                cam.enabled = shouldEnable;
                cam.tag = shouldEnable ? MainCameraTag : UntaggedTag;
            }

            if (listener != null)
                listener.enabled = shouldEnable;
        }
    }
}
