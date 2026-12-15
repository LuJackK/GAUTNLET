using UnityEngine;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine.Rendering;
using Fragsurf.Combat;
using FishNet.Object;

namespace Fragsurf.Movement {

    // Heavy melee and parry: the state machine that runs inside SimulationTick, the hit queries
    // the host resolves, and the hitbox state that follows MoveData.
    public partial class SurfCharacter {

        private void ProcessHitboxes(ref MoveData state, bool allowGameplaySideEffects, float deltaTime) {
            // Remote targets have no historical collider state in this replay path.
            // Only a fresh authoritative tick may resolve a hit; clients receive its
            // movement outcome through the existing reconciled hit fields.
            if (!allowGameplaySideEffects || !ShouldApplyAuthoritativeMeleeSideEffects()) {
                _currentMeleeQueryDiagnostics = "melee query: awaiting authoritative hit state";
                return;
            }
            if (meleeHitbox == null) {
                _currentMeleeQueryDiagnostics = "melee query: unavailable (no hitbox)";
                return;
            }

            if (!IsMeleeHitQueryActive(state)) {
                _currentMeleeQueryDiagnostics = $"melee query: inactive, moveType={state.moveType}, meleeState={state.meleeState}, hasHitTarget={state.hasHitTarget}";
                return;
            }

            PunchPunchables(state);

            Hurtbox hit = meleeHitbox.CheckHit(state.origin, state, playerHurtboxComponent);
            if (hit == null) {
                _currentMeleeQueryDiagnostics = "melee query: active, result=no-hit";
                if (_combatDebugLogging) {
                    Debug.Log($"[SurfCharacter] Melee query active but found no target. frame={state.frame}, origin={state.origin}, velocity={state.velocity}, meleeTimer={state.meleeTimer:F3}, hitbox='{meleeHitbox.name}', targetMask={enemyLayerMask.value}", this);
                }
                return;
            }

            state.hasHitTarget = true;
            state.meleeHitResolved = true;
            state.meleeHitResolveTick = state.frame;
            state.meleeHitTargetObjectId = ResolveHitTargetObjectId(hit);
            state.meleeHitThisFrame = true;
            // The hit brake starts later, so a joiner's prediction and the host agree until they hear
            // of the hit, and then ramps down rather than stopping dead (SurfController.MoveHeavyMelee).
            state.punchStopTicks = KnockbackMath.SecondsToTicks(movementConfig.punchHitStopDelaySeconds, deltaTime);
            bool applyGameplaySideEffects = allowGameplaySideEffects && ShouldApplyAuthoritativeMeleeSideEffects();
            _currentMeleeQueryDiagnostics = $"melee query: active, result=hit, target={hit.name}, sideEffects={(applyGameplaySideEffects ? "applied" : "deferred")}";
            if (_combatDebugLogging) {
                Debug.Log($"[SurfCharacter] Melee hit resolved. frame={state.frame}, target='{hit.name}', targetObjectId={state.meleeHitTargetObjectId}, applyGameplaySideEffects={applyGameplaySideEffects}, isServerPath={ShouldApplyAuthoritativeMeleeSideEffects()}", this);
            }

            // Keep rollback simulation self-contained: the attacker records the hit and
            // optional presentation hooks fire outside replay-only passes.
            if (applyGameplaySideEffects) {
                meleeHitbox.launchDirection = KnockbackMath.FromYaw(state.viewAngles.y, meleeHitbox.definition.launchAngle);
                float disarmedScale = IsFistDetached(state, movementConfig)
                    ? Mathf.Clamp01(movementConfig.experimental.rocket.disarmedMeleeDamageScale)
                    : 1f;
                meleeHitbox.launchScale = MeleeLaunchScale(state) * disarmedScale;
                HitboxDefinition originalDefinition = meleeHitbox.definition;
                if (disarmedScale < 1f) {
                    HitboxDefinition scaled = originalDefinition;
                    scaled.damage *= disarmedScale;
                    scaled.percent *= disarmedScale;
                    meleeHitbox.definition = scaled;
                }
                try {
                    hit.TakeHit(meleeHitbox);
                } finally {
                    meleeHitbox.definition = originalDefinition;
                }
            }
        }

        // Knockback mode: the charge punch launches harder the longer it was charged. The charge
        // is read back from the lunge's duration, since MoveData does not keep it.
        private float MeleeLaunchScale(MoveData state) {
            ChargePunchConfig chargePunch = movementConfig.experimental.chargePunch;
            if (!chargePunch.enabled)
                return 1f;
            float charge = chargePunch.ChargeFromLungeDuration(
                movementConfig.heavyMeleeBaseSpeed * movementConfig.heavyMeleeSpeedMultiplier,
                movementConfig.heavyMeleeLungeDuration, state.meleeLungeDuration);
            return chargePunch.LaunchScale(charge);
        }

        // Things that are not players but react to a punch (pickups, objectives). Host only, on a
        // fresh tick. A punch does not stop on them; they do what they do and the lunge goes on.
        private void PunchPunchables(MoveData state) {
            if (punchableLayers.value == 0)
                return;

            Collider[] overlaps = meleeHitbox.Overlaps(state.origin, state, punchableLayers);
            for (int i = 0; i < overlaps.Length; i++) {
                Collider other = overlaps[i];
                if (other == null || other.transform.IsChildOf(transform))
                    continue;
                IPunchable punchable = other.GetComponentInParent<IPunchable>();
                if (punchable != null && punchable.TryPunch(this) && _combatDebugLogging)
                    Debug.Log($"[SurfCharacter] Punched '{other.name}'. frame={state.frame}", this);
            }
        }

        private bool IsMeleeHitQueryActive(MoveData state) {
            return ShouldEnableMeleeHitbox(state);
        }

        private bool ShouldApplyAuthoritativeMeleeSideEffects() {
            if (!_hasNetworkedCharacter || _networkedCharacter == null)
                return true;

            return _networkedCharacter.IsServerInitialized;
        }

        private static int ResolveHitTargetObjectId(Hurtbox hit) {
            if (hit == null)
                return 0;

            NetworkObject networkObject = hit.GetComponentInParent<NetworkObject>();
            return networkObject != null ? networkObject.ObjectId : 0;
        }

        private static bool IsValidHitboxDefinition(HitboxDefinition definition) {
            if (definition.shape == ShapeType.Box)
                return definition.size.sqrMagnitude > 0f;

            if (definition.shape == ShapeType.Sphere || definition.shape == ShapeType.Cone)
                return definition.radius > 0f;

            return false;
        }

        private void SyncMeleeRuntimeStateFromMoveData() {
            SyncMeleeRuntimeState(_moveData);
        }

        private void SyncMeleeRuntimeState(MoveData state) {
            if (meleeHitbox == null) {
                return;
            }

            if (ShouldEnableMeleeHitbox(state)) {
                meleeHitbox.Activate();
            } else {
                meleeHitbox.Deactivate();
            }
        }

        private bool ShouldEnableMeleeHitbox(MoveData state) {
            // A slam hits with its shockwave on landing, not with the punch's hitbox.
            // A disarmed punch with zero damage scale is a pure mobility lunge.
            if (IsFistDetached(state, movementConfig) && movementConfig.experimental.rocket.disarmedMeleeDamageScale <= 0f)
                return false;
            return state != null &&
                   state.moveType == MoveType.HeavyMelee &&
                   state.meleeKind == MoveData.MeleeKind.Heavy &&
                   state.meleeState == MoveData.MeleeState.Lunging &&
                   !state.hasHitTarget;
        }

        private void TickParryTimers(ref MoveData state, float deltaTime) {
            if (state.parryTimer > 0f)
                state.parryTimer = Mathf.Max(0f, state.parryTimer - deltaTime);

            float previousParryCooldownTimer = state.parryCooldownTimer;
            if (state.parryCooldownTimer > 0f) {
                float rate = movementConfig != null ? PickupBuffs.ParryCooldownRate(state, movementConfig.pickupBuffs) : 1f;
                state.parryCooldownTimer = Mathf.Max(0f, state.parryCooldownTimer - deltaTime * rate);
            }

            if (previousParryCooldownTimer > 0f && state.parryCooldownTimer <= 0f)
                state.parryCooldownReadyThisFrame = true;
        }

        private void UpdateParryState(ref MoveData state) {
            if (state.parryStartedThisFrame) {
                float duration = movementConfig != null ? movementConfig.parryDuration : 0.35f;
                float cooldown = movementConfig != null ? movementConfig.parryCooldown : 0.35f;
                if (movementConfig != null)
                    duration *= PickupBuffs.ParryDurationScale(state, movementConfig.pickupBuffs);
                state.parryTimer = Mathf.Max(0f, duration);
                state.parryCooldownTimer = Mathf.Max(0f, cooldown);
            }

            state.isParrying = state.parryTimer > 0f;
        }

        private void UpdateMeleeState(ref MoveData state, float deltaTime) {
            float previousMeleeCooldownTimer = state.meleeCooldownTimer;
            if (state.meleeCooldownTimer > 0f) {
                float rate = PickupBuffs.MeleeCooldownRate(state, movementConfig.pickupBuffs);
                state.meleeCooldownTimer = Mathf.Max(0f, state.meleeCooldownTimer - deltaTime * rate);
            }

            if (previousMeleeCooldownTimer > 0f && state.meleeCooldownTimer <= 0f)
                state.meleeCooldownReadyThisFrame = true;

            if (state.moveType == MoveType.HeavyMelee)
                ClearSlideStateForActiveMelee(ref state);

            SlamConfig slam = movementConfig.experimental.slam;
            bool isSlam = state.meleeKind == MoveData.MeleeKind.Slam;
            if (state.moveType == MoveType.Walk) {
                if (slam.enabled && _control.HasButton(InputFrame.BTN_SLAM) && state.meleeCooldownTimer <= 0f &&
                    (!slam.requiresCharges || PickupBuffs.HasSlamCharge(state))) {
                    if (slam.requiresCharges) PickupBuffs.SpendSlam(state);
                    BeginSlamCharge(ref state);
                } else if (state.wishMelee && state.meleeCooldownTimer <= 0f) {
                    // Track how long the melee button has been held
                    state.meleeHoldTimer += deltaTime;
                    
                    // Only enter charging state after minimum duration is held
                    if (state.meleeHoldTimer >= movementConfig.heavyMeleeMinCharge) {
                        BeginMeleeCharge(ref state);
                    }
                } else {
                    // Reset hold timer when button is not pressed or cooldown is active
                    state.meleeHoldTimer = 0f;
                }
            } else if (state.moveType == MoveType.HeavyMelee) {
                float previousMeleeTimer = state.meleeTimer;
                state.meleeTimer += deltaTime;
                
                if (state.meleeState == MoveData.MeleeState.Charging) {
                    float minCharge = isSlam ? slam.minCharge : movementConfig.heavyMeleeMinCharge;
                    float chargeTime = isSlam ? slam.chargeTime : movementConfig.heavyMeleeChargeTime;
                    if (previousMeleeTimer < minCharge && state.meleeTimer >= minCharge) {
                        state.meleeMinChargeReachedThisFrame = true;
                    }

                    bool releasedEarly = isSlam ? !_control.HasButton(InputFrame.BTN_SLAM) : !state.wishMelee;
                    bool reachedFullCharge = state.meleeTimer >= chargeTime;
                    bool reachedMinCharge = state.meleeTimer >= minCharge;

                    if (reachedFullCharge || (releasedEarly && reachedMinCharge)) {
                        if (isSlam) BeginSlamDive(ref state);
                        else BeginMeleeLunge(ref state);
                    } else if (releasedEarly && !isSlam) {
                        // A slam released early still dives once its shortest wind-up has passed.
                        CancelMelee(ref state, false);
                    }
                }
                else if (state.meleeState == MoveData.MeleeState.Lunging) {
                    float lungeDuration = state.meleeLungeDuration > 0f
                        ? state.meleeLungeDuration : movementConfig.heavyMeleeLungeDuration;
                    // A landed punch counts down to its brake, brakes (SurfController.MoveHeavyMelee),
                    // and ends the lunge once braked down to punchHitEndSpeed.
                    if (state.hasHitTarget && state.punchStopTicks > 0)
                        state.punchStopTicks--;
                    bool braked = state.hasHitTarget && state.punchStopTicks == 0 &&
                                  new Vector2(state.velocity.x, state.velocity.z).magnitude <= Mathf.Max(0f, movementConfig.punchHitEndSpeed) + 0.01f;
                    if (state.meleeTimer >= lungeDuration || braked) {
                        Debug.Log($"[SurfCharacter] Lunge Ending. Timer: {state.meleeTimer}, Hit: {state.hasHitTarget}");
                        if (state.hasHitTarget)
                            StartPunchHitlag(state);
                        if (!isSlam) SpendParryBreakForPunch(ref state);
                        EnterMeleeRecovery(ref state);
                    }
                    else if (state.slideRequested && !isSlam) {
                        SpendParryBreakForPunch(ref state);
                        CancelMelee(ref state, true);
                    }
                }
                else if (state.meleeState == MoveData.MeleeState.Recovery) {
                    float recoveryDuration = isSlam ? slam.recoveryDuration : movementConfig.heavyMeleeRecoveryDuration;
                    if (state.meleeTimer >= recoveryDuration) {
                        FinishMeleeRecovery(ref state);
                    }
                }
            }
        }

        private void BeginMeleeCharge(ref MoveData state) {
            state.moveType = MoveType.HeavyMelee;
            state.meleeKind = MoveData.MeleeKind.Heavy;
            state.meleeState = MoveData.MeleeState.Charging;
            // The initial hold already counts toward charge; do not charge twice.
            state.meleeTimer = state.meleeHoldTimer;
            state.meleeHoldTimer = 0f;
            ClearSlideStateForActiveMelee(ref state);

            if (state.meleeTimer >= movementConfig.heavyMeleeMinCharge)
                state.meleeMinChargeReachedThisFrame = true;
        }

        private void BeginMeleeLunge(ref MoveData state) {
            // With the charge punch on, the lunge travels further the longer it was charged.
            float lungeSpeed = movementConfig.heavyMeleeBaseSpeed * movementConfig.heavyMeleeSpeedMultiplier;
            float lungeDuration = movementConfig.heavyMeleeLungeDuration;
            ChargePunchConfig chargePunch = movementConfig.experimental.chargePunch;
            if (chargePunch.enabled) {
                float charge = Mathf.InverseLerp(movementConfig.heavyMeleeMinCharge, movementConfig.heavyMeleeChargeTime, state.meleeTimer);
                chargePunch.Resolve(charge, ref lungeSpeed, ref lungeDuration);
            }

            state.moveType = MoveType.HeavyMelee;
            state.meleeKind = MoveData.MeleeKind.Heavy;
            state.meleeState = MoveData.MeleeState.Lunging;
            state.meleeLungeDuration = lungeDuration;
            state.meleeTimer = 0f;
            state.hasHitTarget = false;
            state.meleeHitResolved = false;
            state.meleeHitTargetObjectId = 0;
            state.meleeHitResolveTick = InputFrame.InvalidFrame;
            ClearSlideStateForActiveMelee(ref state);

            Vector3 lungeDir = Quaternion.Euler(state.viewAngles.x, state.viewAngles.y, 0f) * Vector3.forward;
            if (state.grounded && lungeDir.y < 0f) {
                lungeDir.y = 0f;
                lungeDir.Normalize();
            }

            state.velocity = lungeDir * lungeSpeed;

            if (_combatDebugLogging) {
                Debug.Log($"[SurfCharacter] Melee lunge started. frame={state.frame}, origin={state.origin}, lungeDir={lungeDir}, velocity={state.velocity}, hitboxRadius={movementConfig.heavyMeleeHitbox.radius}, hitboxOffset={movementConfig.heavyMeleeHitbox.offset}, targetMask={enemyLayerMask.value}", this);
            }
        }

        private static void EnterMeleeRecovery(ref MoveData state) {
            state.moveType = MoveType.HeavyMelee;
            state.meleeState = MoveData.MeleeState.Recovery;
            state.meleeTimer = 0f;
            state.punchStopTicks = 0;
            state.punchStopHitlag = 0;
        }

        // A landed punch's lunge has ended: the hitlag it earned (ApplyAttackerHitlag) starts now,
        // when the puncher has already braked, so the hold barely changes how they move.
        private static void StartPunchHitlag(MoveData state) {
            if (state.punchStopHitlag > state.hitlagTicks)
                state.hitlagTicks = state.punchStopHitlag;
            state.punchStopHitlag = 0;
        }

        private void CancelMelee(ref MoveData state, bool applyCooldown) {
            state.moveType = MoveType.Walk;
            state.meleeState = MoveData.MeleeState.None;
            state.meleeKind = MoveData.MeleeKind.Heavy;
            state.meleeTimer = 0f;
            state.meleeHoldTimer = 0f;
            state.punchStopTicks = 0;
            state.punchStopHitlag = 0;

            if (applyCooldown) {
                state.meleeCooldownTimer = movementConfig.heavyMeleeCooldown;
            }
        }

        private void FinishMeleeRecovery(ref MoveData state) {
            state.moveType = MoveType.Walk;
            state.meleeState = MoveData.MeleeState.None;
            state.meleeCooldownTimer = state.meleeKind == MoveData.MeleeKind.Slam
                ? movementConfig.experimental.slam.cooldown : movementConfig.heavyMeleeCooldown;
            state.meleeKind = MoveData.MeleeKind.Heavy;
            state.meleeTimer = 0f;
            state.meleeHoldTimer = 0f;
        }

        private void ClearSlideStateForActiveMelee(ref MoveData state) {
            if (state == null)
                return;

            bool hadSlideState = state.sliding ||
                                 state.wasSliding ||
                                 state.slideSpeedCurrent > 0.0001f ||
                                 state.slideDirection.sqrMagnitude > 0.0001f;
            if (!hadSlideState)
                return;

            if (movementConfig != null)
                state.slideDelay = Mathf.Max(state.slideDelay, movementConfig.slideDelay);

            state.sliding = false;
            state.wasSliding = false;
            state.slideSpeedCurrent = 0f;
            state.slideDirection = Vector3.zero;
            state.dashSlideTimer = 0f;
            state.slideGraceTimer = 0f;
        }

        // A punch that had a parry-break charge uses it when its lunge ends, so the charge is
        // there for the host's hit query for the whole lunge.
        private void SpendParryBreakForPunch(ref MoveData state) {
            if (state.hasHitTarget || movementConfig.pickupBuffs.parryBreakSpentOnMiss)
                PickupBuffs.SpendParryBreak(state);
        }

        // The punch in progress goes through a parry (host, when resolving its hit).
        public bool PunchBreaksParry => _moveData != null && PickupBuffs.ParryBreakActive(_moveData);

        // The punch in progress damages through a shield.
        public bool PunchPiercesShield => _moveData != null && PickupBuffs.ShieldPierceActive(_moveData);

        // Ends this player's parry because a parry-breaking punch landed. Host only; the owner
        // learns of it from the next reconcile.
        public void BreakParry() {
            if (_moveData == null)
                return;

            _moveData.parryTimer = 0f;
            _moveData.isParrying = false;
        }

        // Lets this player's shield take a hit. False when there is no shield. Host only.
        public bool TryAbsorbHitWithShield() {
            return _moveData != null && PickupBuffs.AbsorbHit(_moveData);
        }

        public bool IsParrying {
            get {
                return _moveData != null && _moveData.isParrying;
            }
        }

        public void MarkParrySuccess() {
            if (_moveData == null)
                return;

            _moveData.parrySuccessThisFrame = true;
        }

        public void MarkGotParried() {
            if (_moveData == null)
                return;

            _moveData.gotParriedThisFrame = true;
        }

    }

}
