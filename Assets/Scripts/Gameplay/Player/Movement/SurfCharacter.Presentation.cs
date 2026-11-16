using UnityEngine;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine.Rendering;
using Fragsurf.Combat;
using FishNet.Object;

namespace Fragsurf.Movement {

    // What the player sees: Update applies the simulated state to the transforms, the view height
    // and the renderer. Nothing here feeds back into the simulation.
    public partial class SurfCharacter {

        private Quaternion _smoothedSlideRotation = Quaternion.identity;
        
        // Decoupled Visual Dash state
        private bool _wasVisualDashing = false;
        private bool _isVisualDashing = false;
        private float _visualDashProgress = 0f;
        private float _visualDashDuration = 0f;
        private bool _visualDashAir = false;
        private Vector3 _visualDashDir = Vector3.forward;

        private void Update () {
            RunStandaloneSimulationIfNeeded();

            // Simulation is normally driven by FishNet TimeManager.OnTick via
            // NetworkedCharacter/RollbackManager. When no network session is active,
            // keep the legacy local character path alive here.
            ApplyPresentationCrouchState();

            // Visual Rotations (Sliding Tilt & Dash Roll)
            Quaternion targetSlideRotation = Quaternion.identity;
            if (slidingEnabled && movementConfig != null) {
                if (_moveData.sliding) {
                    Vector3 slideDir = _moveData.slideDirection;
                    if (slideDir.sqrMagnitude > 0.001f && renderMesh != null) {
                        // Calculate tilt relative to the mesh's parent orientation
                        Vector3 localSlideDir = renderMesh.parent.InverseTransformDirection(slideDir);
                        Vector3 localRightDir = Vector3.Cross(Vector3.up, localSlideDir).normalized;
                        
                        // Use negative angle to tilt back (pitch up)
                        targetSlideRotation = Quaternion.AngleAxis(-movementConfig.slideTiltAngle, localRightDir);
                    }
                }
                
                _smoothedSlideRotation = Quaternion.Slerp(_smoothedSlideRotation, targetSlideRotation, Time.deltaTime * movementConfig.slideTiltSpeed);
            }
            
            Quaternion dashRotation = Quaternion.identity;
            Vector3 dashPivotOffset = Vector3.zero;
            
            // Detect dash start to initialize visual parameters
            if (_moveData.isDashing && !_wasVisualDashing) {
                _isVisualDashing = true;
                _visualDashProgress = 0f;
                _visualDashDuration = _moveData.currentDashDuration;
                _visualDashAir = _moveData.airDashing;
                
                Vector3 dashDir = new Vector3(_moveData.velocity.x, 0, _moveData.velocity.z).normalized;
                if (dashDir.sqrMagnitude == 0 && renderMesh != null) dashDir = renderMesh.parent.forward;
                _visualDashDir = dashDir;
            }
            _wasVisualDashing = _moveData.isDashing;
            
            if (_isVisualDashing && _visualDashDuration > 0f && renderMesh != null) {
                // Increment our own independent timer
                _visualDashProgress += Time.deltaTime;
                
                // Determine speed multiplier based on dash type
                float speedMultiplier = _visualDashAir ? movementConfig.airDashAnimationSpeedMultiplier : movementConfig.dashAnimationSpeedMultiplier;
                if (speedMultiplier <= 0f) speedMultiplier = 1f; // Prevent div by zero
                
                float totalVisualDuration = _visualDashDuration / speedMultiplier;
                float dashProgress = Mathf.Clamp01(_visualDashProgress / totalVisualDuration);
                
                float dashRollAngle = Mathf.Lerp(0f, 360f, dashProgress);
                
                Vector3 localDashDir = renderMesh.parent.InverseTransformDirection(_visualDashDir);
                Vector3 localRightDir = Vector3.Cross(Vector3.up, localDashDir).normalized;
                
                dashRotation = Quaternion.AngleAxis(dashRollAngle, localRightDir);
                
                // Calculate position offset for pivot
                dashPivotOffset = Vector3.up * movementConfig.dashRollPivotOffset;
                
                // End visual dash when progress completes
                if (_visualDashProgress >= totalVisualDuration) {
                     _isVisualDashing = false;
                }
            }
            
            if (renderMesh != null) {
                renderMesh.localRotation = dashRotation * _smoothedSlideRotation;
                // Move position around the pivot relative to its original position
                float crouchLerp = Mathf.Clamp01(Mathf.Max(_moveData.renderCrouchLerp, _moveData.crouchLerp));
                Vector3 crouchedRenderPosition = _initialRenderMeshLocalPos;
                crouchedRenderPosition.y = Mathf.Lerp(
                    _initialRenderMeshLocalPos.y,
                    _initialRenderMeshLocalPos.y * Mathf.Clamp(_moveData.crouchingHeight, 0.01f, 1f),
                    crouchLerp);
                renderMesh.localPosition = crouchedRenderPosition + dashPivotOffset - dashRotation * dashPivotOffset;
            }
                
            if (playerHitbox != null) {
                playerHitbox.localRotation = Quaternion.identity;
                float crouchLerp = Mathf.Clamp01(Mathf.Max(_moveData.renderCrouchLerp, _moveData.crouchLerp));
                Vector3 crouchedHitboxPosition = _initialPlayerHitboxLocalPos;
                crouchedHitboxPosition.y = Mathf.Lerp(
                    _initialPlayerHitboxLocalPos.y,
                    _initialPlayerHitboxLocalPos.y * Mathf.Clamp(_moveData.crouchingHeight, 0.01f, 1f),
                    crouchLerp);
                playerHitbox.localPosition = crouchedHitboxPosition;
            }
            
            // transform.position = moveData.origin;
            // prevPosition = transform.position;

            // Apply interpolation
            if (FishNet.InstanceFinder.TimeManager != null) {
                float interpolationFrac = (float)FishNet.InstanceFinder.TimeManager.GetTickPercentAsDouble();
                if (ShouldApplyCharacterTransformInterpolation()) {
                    transform.position = Vector3.Lerp(_prevState.origin, _moveData.origin, interpolationFrac);
                }
                
                bool isNewTick = _moveData.frame > _lastRenderedTick;
                MoveData presentationPrevState = _lastPresentedState ?? _prevState;
                if (characterRenderer != null) {
                    characterRenderer.ApplyState(_moveData, presentationPrevState, isNewTick);
                }
                UpdateAbilityVisuals();
                if (isNewTick) {
                    _lastRenderedTick = _moveData.frame;
                    _lastPresentedState = _moveData.Clone();
                }
            } else {
                if (ShouldApplyCharacterTransformInterpolation()) {
                    transform.position = _moveData.origin;
                }
                bool isNewTick = _moveData.frame > _lastRenderedTick;
                MoveData presentationPrevState = _lastPresentedState ?? _prevState;
                if (characterRenderer != null) {
                    characterRenderer.ApplyState(_moveData, presentationPrevState, isNewTick);
                }
                UpdateAbilityVisuals();
                if (isNewTick) {
                    _lastRenderedTick = _moveData.frame;
                    _lastPresentedState = _moveData.Clone();
                }
            }

            
            _colliderObject.transform.rotation = Quaternion.identity;
        }

        private bool ShouldApplyCharacterTransformInterpolation() {
            if (_networkedCharacter == null)
                return true;

            // Only suppress transform writes for pure client-side proxies when
            // state forwarding is disabled and another sync path is expected to
            // drive visuals (eg. NetworkTransform).
            if (_networkedCharacter.IsClientInitialized &&
                !_networkedCharacter.IsOwner &&
                !_networkedCharacter.IsServerInitialized) {
                FishNet.Object.NetworkObject networkObject = _networkedCharacter.NetworkObject;
                if (networkObject != null && !networkObject.EnableStateForwarding)
                    return false;
            }

            return true;
        }

        private void ApplyPresentationCrouchState() {
            if (viewTransform == null)
                return;

            float crouchLerp = Mathf.Clamp01(Mathf.Max(_moveData.renderCrouchLerp, _moveData.crouchLerp));
            float crouchingHeight = Mathf.Clamp(_moveData.crouchingHeight, 0.01f, 1f);
            float heightDifference = _moveData.defaultHeight - _moveData.defaultHeight * crouchingHeight;

            if (!_moveData.crouching) {
                viewTransform.localPosition = Vector3.Lerp(
                    _moveData.viewTransformDefaultLocalPos,
                    _moveData.viewTransformDefaultLocalPos * crouchingHeight + Vector3.down * heightDifference * 0.5f,
                    crouchLerp);
            } else {
                viewTransform.localPosition = Vector3.Lerp(
                    _moveData.viewTransformDefaultLocalPos - Vector3.down * heightDifference * 0.5f,
                    _moveData.viewTransformDefaultLocalPos * crouchingHeight,
                    crouchLerp);
            }
        }

    }

}
