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

        [Header("Presentation: corrections and hitlag")]
        [Tooltip("Owner on a client: a correction from the host moves the model and camera there over about this many seconds instead of at once. 0: at once.")]
        public float correctionSmoothingTime = 0.1f;
        [Tooltip("A correction larger than this (metres) is a teleport (respawn) and is shown at once.")]
        public float correctionSnapDistance = 6f;
        [Tooltip("How far (metres) the model shakes while held by hitlag.")]
        public float hitlagShakeAmplitude = 0.08f;
        [Tooltip("Shakes per second while held by hitlag.")]
        public float hitlagShakeFrequency = 30f;
        [Tooltip("A joiner's punch that visibly lands holds the player it touched where they are drawn for up to this long (seconds), until the host's hitlag for them arrives. 0: off.")]
        public float hitConfirmHoldSeconds = 0.3f;

        // Presentation only: where the model and camera are drawn relative to the simulated root.
        // The end-of-tick origin of each fresh (not replayed) tick, by frame, to see how far a
        // reconcile and its replay moved the player. Never read by the simulation.
        private const int PresentedOriginSlots = 16;
        private readonly int[] _presentedFrames = new int[PresentedOriginSlots];
        private readonly Vector3[] _presentedOrigins = new Vector3[PresentedOriginSlots];
        private Vector3 _correctionOffset;
        private Vector3 _pendingCorrection;
        // Hit confirm: this player is drawn held at _hitConfirmPoint while _hitConfirmHoldLeft runs.
        private Vector3 _hitConfirmPoint;
        private float _hitConfirmHoldLeft;
        private float _hitConfirmReadyTime;
        // The lunge drawn now already confirmed a hit, so it confirms once.
        private bool _hitConfirmedThisLunge;

        /// <summary>Presentation: how far the drawn player is from the simulated one while a correction is smoothed out. The camera adds it.</summary>
        public Vector3 CorrectionOffset => _correctionOffset;
        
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


            ApplyPresentationOffsets();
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

        // Presentation only, on a joiner: the host decides every punch, so a joiner sees the player
        // they punched keep moving until the host's states for them catch up. When this player's
        // lunge visibly touches another player as drawn here, that player is held where they are
        // drawn (BeginHitConfirmHold) and the hit sound plays. Queries the drawn hurtboxes; never
        // touches MoveData.
        private void ConfirmLocalPunchHit() {
            if (!SmoothsCorrections() || meleeHitbox == null || hitConfirmHoldSeconds <= 0f)
                return;
            MoveData s = _moveData;
            if (!ShouldEnableMeleeHitbox(s)) {
                if (s.moveType != MoveType.HeavyMelee || s.meleeKind != MoveData.MeleeKind.Heavy ||
                    s.meleeState != MoveData.MeleeState.Lunging) {
                    _hitConfirmedThisLunge = false;
                }
                return;
            }
            if (_hitConfirmedThisLunge)
                return;

            Collider[] overlaps = meleeHitbox.Overlaps(s.origin, s, enemyLayerMask);
            for (int i = 0; i < overlaps.Length; i++) {
                Hurtbox hurtbox = Hitbox.ResolveHurtbox(overlaps[i]);
                if (hurtbox == null || hurtbox == playerHurtboxComponent)
                    continue;
                SurfCharacter other = hurtbox.GetComponentInParent<SurfCharacter>();
                if (other == null || other == this || !other.BeginHitConfirmHold())
                    continue;
                _hitConfirmedThisLunge = true;
                if (characterRenderer != null)
                    characterRenderer.OnLocalHitConfirmed();
                return;
            }
        }

        // Another player on this client: hold where drawn until the host's hitlag arrives. Only
        // for players drawn from host states (proxies), which is where the wait shows.
        internal bool BeginHitConfirmHold() {
            if (_networkedCharacter == null || !_networkedCharacter.IsPureClientProxy)
                return false;
            if (_hitConfirmHoldLeft > 0f || Time.time < _hitConfirmReadyTime)
                return false;
            _hitConfirmPoint = transform.position + _correctionOffset;
            _hitConfirmHoldLeft = hitConfirmHoldSeconds;
            _hitConfirmReadyTime = Time.time + hitConfirmHoldSeconds + 0.2f;
            return true;
        }

        // Only the owner on a client is corrected by reconciles; the host is never corrected, and
        // other players are drawn from interpolated host states.
        private bool SmoothsCorrections() {
            return _networkedCharacter != null && _networkedCharacter.IsOwner && !_networkedCharacter.IsServerInitialized;
        }

        // Called by SimulationTick on fresh ticks only (never in replay), at the start of the tick:
        // the tick starts where the previous tick ended. If that is not where the previous fresh tick
        // ended, a reconcile and its replay moved the player in between, by the difference.
        private void NoteFreshTickStart(int frame, Vector3 startOrigin) {
            int slot = PresentedSlot(frame - 1);
            if (_presentedFrames[slot] != frame) // stored as frame + 1; 0 is empty
                return;
            Vector3 moved = startOrigin - _presentedOrigins[slot];
            if (moved.sqrMagnitude > 0.000001f)
                _pendingCorrection += moved;
        }

        // Called by SimulationTick on fresh ticks only, at the end of the tick.
        private void NoteFreshTickEnd(int frame, Vector3 endOrigin) {
            int slot = PresentedSlot(frame);
            _presentedFrames[slot] = frame + 1;
            _presentedOrigins[slot] = endOrigin;
        }

        private static int PresentedSlot(int frame) {
            int slot = frame % PresentedOriginSlots;
            return slot < 0 ? slot + PresentedOriginSlots : slot;
        }

        // The root stays exactly where the simulation puts it (hurtboxes and sweeps follow it); only
        // the model (renderMesh) and the camera (CorrectionOffset) are drawn offset. A correction is
        // taken up by the offset, which then fades out. A hit-confirm hold pins the model at the
        // contact point and then fades out the same way. Hitlag adds a shake to the model.
        private void ApplyPresentationOffsets() {
            float dt = Time.deltaTime;
            Vector3 correction = _pendingCorrection;
            _pendingCorrection = Vector3.zero;
            if (SmoothsCorrections() && correctionSmoothingTime > 0f) {
                _correctionOffset -= correction;
                if (correction.magnitude > correctionSnapDistance)
                    _correctionOffset = Vector3.zero;
            }

            ConfirmLocalPunchHit();

            bool holding = false;
            if (_hitConfirmHoldLeft > 0f) {
                _hitConfirmHoldLeft -= dt;
                _correctionOffset = _hitConfirmPoint - transform.position;
                // The host's own hitlag (or launch) for this player has arrived: let go from here.
                bool confirmed = _moveData.hitlagTicks > 0 || _moveData.hitstunTicks > 0;
                if (confirmed || _hitConfirmHoldLeft <= 0f || _correctionOffset.magnitude > correctionSnapDistance)
                    _hitConfirmHoldLeft = 0f;
                else
                    holding = true;
            }

            if (!holding) {
                if (correctionSmoothingTime <= 0f || _correctionOffset.magnitude > correctionSnapDistance)
                    _correctionOffset = Vector3.zero;
                else
                    _correctionOffset *= Mathf.Exp(-dt / correctionSmoothingTime);
                if (_correctionOffset.sqrMagnitude < 0.000001f)
                    _correctionOffset = Vector3.zero;
            }

            if (renderMesh == null || renderMesh.parent == null)
                return;
            Vector3 offset = _correctionOffset;
            if (_moveData.hitlagTicks > 0 && hitlagShakeAmplitude > 0f) {
                float phase = Time.time * hitlagShakeFrequency * Mathf.PI * 2f;
                offset += new Vector3(Mathf.Sin(phase), 0f, Mathf.Cos(phase * 1.3f)) * hitlagShakeAmplitude;
            }
            if (offset != Vector3.zero)
                renderMesh.localPosition += renderMesh.parent.InverseTransformVector(offset);
        }

    }

}
