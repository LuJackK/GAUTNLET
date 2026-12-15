using System.Collections.Generic;
using UnityEngine;
using Fragsurf.Combat;

namespace Fragsurf.Movement {

    // The experimental abilities (MovementConfig.experimental): the slam's charge and dive, the
    // rocket, and the blasts both end in. Everything a blast does to its own player is part of the
    // simulation and is predicted. What it does to other players (damage, knockback) happens only
    // on the host, on a fresh tick, like a melee hit.
    public partial class SurfCharacter {
        private readonly List<Hurtbox> _blastVictims = new List<Hurtbox>();
        private Hitbox _abilityHitbox;
        private AbilityVisuals _abilityVisuals;
        private GauntletFistVisual _gauntletFistVisual;

        ///// Slam /////

        private void BeginSlamCharge(ref MoveData state) {
            SlamConfig slam = movementConfig.experimental.slam;
            state.moveType = MoveType.HeavyMelee;
            state.meleeKind = MoveData.MeleeKind.Slam;
            state.meleeState = MoveData.MeleeState.Charging;
            state.meleeTimer = 0f;
            state.meleeHoldTimer = 0f;
            ClearSlideStateForActiveMelee(ref state);

            // From the ground the charge hops, so there is height to dive from.
            if (state.grounded && slam.groundHopSpeed > 0f) {
                state.velocity.y = slam.groundHopSpeed;
                state.grounded = false;
                state.jumping = true;
            }
            if (slam.minCharge <= 0f)
                state.meleeMinChargeReachedThisFrame = true;
        }

        private void BeginSlamDive(ref MoveData state) {
            SlamConfig slam = movementConfig.experimental.slam;
            float charge = Mathf.InverseLerp(slam.minCharge, slam.chargeTime, state.meleeTimer);
            state.meleeState = MoveData.MeleeState.Lunging;
            state.meleeTimer = 0f;
            state.meleeLungeDuration = Mathf.Max(0.01f, slam.maxDiveDuration);
            state.hasHitTarget = false;
            state.meleeHitResolved = false;
            state.meleeHitTargetObjectId = 0;
            state.meleeHitResolveTick = InputFrame.InvalidFrame;
            state.slamVelocity = SurfController.SlamAim(state.viewAngles, slam) * Mathf.Lerp(slam.diveSpeed.x, slam.diveSpeed.y, charge);
            state.velocity = state.slamVelocity;
        }

        private static bool IsSlamDiving(MoveData state) {
            return state.moveType == MoveType.HeavyMelee &&
                   state.meleeKind == MoveData.MeleeKind.Slam &&
                   state.meleeState == MoveData.MeleeState.Lunging;
        }

        // The shockwave where the dive landed, centred on the feet.
        private void ResolveSlamImpact(MoveData state, bool allowGameplaySideEffects) {
            if (!allowGameplaySideEffects || !ShouldApplyAuthoritativeMeleeSideEffects())
                return;
            SlamConfig slam = movementConfig.experimental.slam;
            ResolveBlast(FeetPosition(state), slam.impactRadius, slam.knockback, slam.knockbackFalloff,
                         slam.knockbackLift, slam.damage, "slam", slam.percent, slam.launchBase, slam.launchScaling);
        }

        private Vector3 FeetPosition(MoveData state) {
            return state.origin + Vector3.down * (SurfController.GetColliderHeight(state, _collider, state.crouching) * 0.5f);
        }

        ///// Rocket / Detachable Fist /////

        public static bool IsFistDetached(MoveData state, MovementConfig config) {
            return state != null && config != null && config.experimental.rocket.enabled &&
                   config.experimental.rocket.detachFist &&
                   state.fistState != MoveData.FistState.Attached &&
                   state.fistState != MoveData.FistState.Charging;
        }

        internal static float CurrentFistPickupRadius(MoveData state, RocketConfig rocket) {
            if (state == null || rocket == null)
                return 0f;
            float minRadius = Mathf.Max(0f, rocket.basePickupRadius);
            float maxRadius = Mathf.Max(minRadius, rocket.maxPickupRadius);
            float t = rocket.autoReturnTime > 0f ? Mathf.Clamp01(state.rocketTimer / rocket.autoReturnTime) : 1f;
            return Mathf.Lerp(minRadius, maxRadius, t);
        }

        // One rocket (or detachable fist) per player, carried in that player's MoveData so
        // prediction and replay move it with them. World geometry collisions run on every peer;
        // players are only hit on the host.
        private void UpdateRocket(ref MoveData state, float deltaTime, bool allowGameplaySideEffects) {
            RocketConfig rocket = movementConfig.experimental.rocket;
            state.rocketCooldownTimer = Mathf.Max(0f, state.rocketCooldownTimer - deltaTime);
            if (!rocket.enabled) {
                state.rocketActive = false;
                state.fistState = MoveData.FistState.Attached;
                state.rocketCharge = 0f;
                return;
            }

            bool authoritative = allowGameplaySideEffects && ShouldApplyAuthoritativeMeleeSideEffects();
            bool pressed = _control.IsJustPressed(InputFrame.BTN_ROCKET);
            bool held = _control.HasButton(InputFrame.BTN_ROCKET);
            bool canStart = state.rocketCooldownTimer <= 0f && state.moveType == MoveType.Walk && !state.mantling;

            if (!rocket.detachFist && !rocket.chargeEnabled) {
                state.fistState = MoveData.FistState.Attached;
                state.rocketCharge = 0f;
                if (!state.rocketActive) {
                    if (pressed && canStart)
                        LaunchRocketProjectile(ref state, rocket, detach: false, charge: 0f);
                    return;
                }
                StepFlyingRocket(ref state, rocket, deltaTime, pressed, authoritative);
                return;
            }

            switch (state.fistState) {
                case MoveData.FistState.Attached:
                    state.rocketActive = false;
                    if (pressed && canStart) {
                        if (rocket.chargeEnabled) {
                            state.fistState = MoveData.FistState.Charging;
                            state.rocketTimer = 0f;
                            state.rocketCharge = 0f;
                            // A one-tick tap or buffered hitstun press fires immediately at 0% charge.
                            if (!held)
                                LaunchRocketProjectile(ref state, rocket, detach: rocket.detachFist, charge: 0f);
                        } else {
                            LaunchRocketProjectile(ref state, rocket, detach: rocket.detachFist, charge: 0f);
                        }
                    }
                    break;

                case MoveData.FistState.Charging:
                    state.rocketActive = false;
                    if (!rocket.chargeEnabled || state.moveType != MoveType.Walk || state.mantling) {
                        CancelRocketCharge(ref state);
                        break;
                    }
                    state.rocketTimer += deltaTime;
                    state.rocketCharge = rocket.ResolveChargeFraction(state.rocketTimer);
                    bool autoFire = rocket.autoFireAtMaxCharge && state.rocketTimer >= Mathf.Max(0f, rocket.maxChargeTime);
                    if (!held || autoFire)
                        LaunchRocketProjectile(ref state, rocket, detach: rocket.detachFist, charge: state.rocketCharge);
                    break;

                case MoveData.FistState.Flying:
                    state.rocketActive = true;
                    StepFlyingRocket(ref state, rocket, deltaTime, pressed, authoritative);
                    break;

                case MoveData.FistState.Landed:
                    state.rocketActive = false;
                    if (!rocket.detachFist) {
                        AttachFist(ref state);
                        break;
                    }
                    StepLandedFist(ref state, rocket, deltaTime);
                    break;

                case MoveData.FistState.Returning:
                    state.rocketActive = false;
                    if (!rocket.detachFist) {
                        AttachFist(ref state);
                        break;
                    }
                    StepReturningFist(ref state, rocket, deltaTime);
                    break;
            }
        }

        private static void CancelRocketCharge(ref MoveData state) {
            state.fistState = MoveData.FistState.Attached;
            state.rocketActive = false;
            state.rocketTimer = 0f;
            state.rocketCharge = 0f;
        }

        private static void LaunchRocketProjectile(ref MoveData state, RocketConfig rocket, bool detach, float charge) {
            Vector3 aim = Quaternion.Euler(state.viewAngles.x, state.viewAngles.y, 0f) * Vector3.forward;
            float clampedCharge = rocket.chargeEnabled ? Mathf.Clamp01(charge) : 0f;
            float speed = rocket.speed * rocket.SpeedScaleForCharge(clampedCharge);
            float lifetime = Mathf.Max(0f, rocket.lifetime * rocket.RangeScaleForCharge(clampedCharge));
            state.rocketActive = true;
            state.fistState = (detach || rocket.chargeEnabled) ? MoveData.FistState.Flying : MoveData.FistState.Attached;
            state.rocketCharge = clampedCharge;
            state.rocketPosition = state.origin + Vector3.up * rocket.muzzleHeight;
            state.rocketVelocity = aim * speed + state.velocity * Mathf.Clamp01(rocket.inheritVelocity);
            state.rocketTimer = lifetime;
            state.rocketCooldownTimer = Mathf.Max(0f, rocket.cooldown);
        }

        private void StepFlyingRocket(ref MoveData state, RocketConfig rocket, float deltaTime, bool pressed, bool authoritative) {
            if (pressed && rocket.detonateOnRepress) {
                ExplodeRocket(ref state, rocket, authoritative);
                return;
            }

            state.rocketTimer -= deltaTime;
            state.rocketVelocity.y -= rocket.gravity * deltaTime;
            Vector3 step = state.rocketVelocity * deltaTime;
            float distance = step.magnitude;
            bool hit = false;
            if (distance > 0.000001f) {
                Vector3 direction = step / distance;
                float radius = Mathf.Max(0.01f, rocket.radius);
                if (Physics.SphereCast(state.rocketPosition, radius, direction, out RaycastHit worldHit, distance,
                                       SurfPhysics.groundLayerMask, QueryTriggerInteraction.Ignore)) {
                    hit = true;
                    distance = worldHit.distance;
                }
                if (authoritative && TryRocketPlayerHit(state.rocketPosition, radius, direction, distance, out float playerDistance)) {
                    hit = true;
                    distance = playerDistance;
                }
                state.rocketPosition += direction * distance;
            }

            if (hit || state.rocketTimer <= 0f)
                ExplodeRocket(ref state, rocket, authoritative);
        }

        private static void StepLandedFist(ref MoveData state, RocketConfig rocket, float deltaTime) {
            state.rocketTimer += deltaTime;

            // Drop to the stage if the blast went off in midair.
            if (rocket.fistDropGravity > 0f) {
                float radius = Mathf.Max(0.01f, rocket.radius);
                state.rocketVelocity.y -= rocket.fistDropGravity * deltaTime;
                float drop = Mathf.Max(0f, -state.rocketVelocity.y * deltaTime);
                if (drop > 0.000001f) {
                    // Lift the cast slightly so a fist already resting on a floor still hits it cleanly.
                    float skin = Mathf.Min(0.05f, radius * 0.25f);
                    if (Physics.SphereCast(state.rocketPosition, radius, Vector3.up, out RaycastHit ceilingHit, skin,
                                           SurfPhysics.groundLayerMask, QueryTriggerInteraction.Ignore)) {
                        skin = Mathf.Max(0f, ceilingHit.distance * 0.5f);
                    }
                    Vector3 castOrigin = state.rocketPosition + Vector3.up * skin;
                    if (Physics.SphereCast(castOrigin, radius, Vector3.down, out RaycastHit floorHit, drop + skin,
                                           SurfPhysics.groundLayerMask, QueryTriggerInteraction.Ignore)) {
                        state.rocketPosition = castOrigin + Vector3.down * floorHit.distance;
                        state.rocketVelocity = Vector3.zero;
                    } else {
                        state.rocketPosition += Vector3.down * drop;
                    }
                }
            }

            float pickupRadius = CurrentFistPickupRadius(state, rocket);
            if (state.rocketTimer >= Mathf.Max(0f, rocket.pickupDelay) &&
                Vector3.Distance(state.origin, state.rocketPosition) <= pickupRadius) {
                AttachFist(ref state);
                return;
            }

            bool timedOut = rocket.autoReturnTime <= 0f || state.rocketTimer >= rocket.autoReturnTime;
            bool droppedTooFar = rocket.maxDropDistance > 0f && (state.origin.y - state.rocketPosition.y) > rocket.maxDropDistance;
            if (timedOut || droppedTooFar) {
                state.fistState = MoveData.FistState.Returning;
                state.rocketVelocity = Vector3.zero;
                state.rocketTimer = 0f;
            }
        }

        private static void StepReturningFist(ref MoveData state, RocketConfig rocket, float deltaTime) {
            Vector3 target = state.origin + Vector3.up * rocket.muzzleHeight;
            Vector3 toOwner = target - state.rocketPosition;
            float distance = toOwner.magnitude;
            float speed = Mathf.Max(0.01f, rocket.returnSpeed);
            float step = speed * deltaTime;
            float snap = Mathf.Max(step, Mathf.Max(0.01f, rocket.returnSnapDistance));
            if (distance <= snap) {
                AttachFist(ref state);
                return;
            }

            Vector3 dir = toOwner / distance;
            state.rocketVelocity = dir * speed;
            state.rocketPosition += dir * step;
        }

        // Reattaches the fist without resetting rocketCooldownTimer: quick retrieval restores
        // melee damage, not another shot.
        private static void AttachFist(ref MoveData state) {
            state.fistState = MoveData.FistState.Attached;
            state.rocketActive = false;
            state.rocketVelocity = Vector3.zero;
            state.rocketTimer = 0f;
            state.rocketCharge = 0f;
        }

        // The nearest other player's hurtbox along the rocket's step. Host only.
        private bool TryRocketPlayerHit(Vector3 from, float radius, Vector3 direction, float distance, out float hitDistance) {
            hitDistance = distance;
            bool found = false;
            RaycastHit[] hits = Physics.SphereCastAll(from, radius, direction, distance, enemyLayerMask, QueryTriggerInteraction.Collide);
            for (int i = 0; i < hits.Length; i++) {
                Collider other = hits[i].collider;
                if (other == null || other.transform.IsChildOf(transform))
                    continue;
                Hurtbox hurtbox = Hitbox.ResolveHurtbox(other);
                if (hurtbox == null || hurtbox == playerHurtboxComponent)
                    continue;
                if (!found || hits[i].distance < hitDistance) {
                    found = true;
                    hitDistance = hits[i].distance;
                }
            }
            return found;
        }

        private void ExplodeRocket(ref MoveData state, RocketConfig rocket, bool authoritative) {
            float charge = rocket.chargeEnabled ? Mathf.Clamp01(state.rocketCharge) : 0f;
            float blastRadius = rocket.blastRadius * rocket.BlastRadiusScaleForCharge(charge);
            float damageScale = rocket.DamageScaleForCharge(charge);

            state.rocketActive = false;
            state.fistState = rocket.detachFist ? MoveData.FistState.Landed : MoveData.FistState.Attached;
            state.rocketVelocity = Vector3.zero;
            state.rocketTimer = 0f;

            // The push on the firer is part of the simulation, so a rocket jump is predicted.
            if (!state.mantling) {
                SurfController.ApplyImpulse(state, SurfController.BlastPush(
                    state.rocketPosition, state.origin, blastRadius, rocket.selfKnockback * damageScale, rocket.knockbackFalloff, 0f));
            }

            if (authoritative) {
                ResolveBlast(state.rocketPosition, blastRadius, rocket.knockback * damageScale, rocket.knockbackFalloff,
                             rocket.knockbackLift * damageScale, rocket.damage * damageScale, "rocket",
                             rocket.percent * damageScale, rocket.launchBase * damageScale, rocket.launchScaling * damageScale);
            }
        }

        ///// Blasts /////

        // Pushes and damages every other hurtbox within radius. Host only. A parrying player
        // is not pushed; the parry itself is handled by whoever owns the hurtbox.
        // In Knockback mode the blast does not push here. Every hurtbox gets the hit, carrying the
        // push's direction and falloff, and the target launches itself from its percentage
        // (NetworkedCharacter), so a shield or parry can stop it.
        private void ResolveBlast(Vector3 centre, float radius, float knockback, float falloff, float lift, float damage, string id,
                                  float percent, float launchBase, float launchScaling) {
            if (radius <= 0f)
                return;

            Collider[] hits = Physics.OverlapSphere(centre, radius, enemyLayerMask, QueryTriggerInteraction.Collide);
            _blastVictims.Clear();
            for (int i = 0; i < hits.Length; i++) {
                Collider other = hits[i];
                if (other == null || other.transform.IsChildOf(transform))
                    continue;
                Hurtbox hurtbox = Hitbox.ResolveHurtbox(other);
                if (hurtbox == null || hurtbox == playerHurtboxComponent || _blastVictims.Contains(hurtbox))
                    continue;
                _blastVictims.Add(hurtbox);
            }

            bool knockbackMode = movementConfig.combat.IsKnockback;
            for (int i = 0; i < _blastVictims.Count; i++) {
                Hurtbox hurtbox = _blastVictims[i];
                if (knockbackMode) {
                    // The victim's own origin, as for the push below; a hurtbox with no character
                    // is measured from where it is.
                    SurfCharacter target = hurtbox.GetComponentInParent<SurfCharacter>();
                    Vector3 position = target != null && target.moveData != null ? target.moveData.origin : hurtbox.transform.position;
                    Vector3 point = centre + Vector3.ClampMagnitude(position - centre, radius * 0.999f);
                    Vector3 push = SurfController.BlastPush(centre, point, radius, knockback, falloff, lift);
                    Hitbox hitbox = AbilityHitbox(id, damage, percent, launchBase, launchScaling);
                    hitbox.launchDirection = push.sqrMagnitude > 1e-8f ? push.normalized : Vector3.up;
                    hitbox.launchScale = SurfController.BlastFalloff(centre, point, radius, falloff);
                    hurtbox.TakeHit(hitbox);
                    if (_combatDebugLogging)
                        Debug.Log($"[SurfCharacter] {id} blast hit '{hurtbox.name}'. centre={centre}, radius={radius}, launchScale={hitbox.launchScale:F2}", this);
                    continue;
                }

                SurfCharacter victim = hurtbox.GetComponentInParent<SurfCharacter>();
                // Push before damage: a kill respawns the victim at once, and the push must not follow them.
                if (victim != null && victim.moveData != null && !victim.IsParrying) {
                    // A hurtbox the blast only clips counts as standing on its edge.
                    Vector3 offset = victim.moveData.origin - centre;
                    Vector3 point = centre + Vector3.ClampMagnitude(offset, radius * 0.999f);
                    victim.ApplyKnockback(SurfController.BlastPush(centre, point, radius, knockback, falloff, lift));
                }
                if (damage > 0f)
                    hurtbox.TakeHit(AbilityHitbox(id, damage));
                if (_combatDebugLogging)
                    Debug.Log($"[SurfCharacter] {id} blast hit '{hurtbox.name}'. centre={centre}, radius={radius}", this);
            }
        }

        // Changes this player's velocity from outside their own simulation (another player's
        // blast, or a hit in Knockback mode). Host only: the owner learns of it from the next
        // reconcile. With replaceVelocity the result is exactly velocityChange, whatever the
        // player was doing; otherwise it adds to the current velocity.
        public void ApplyKnockback(Vector3 velocityChange, bool replaceVelocity = false) {
            if (_moveData == null)
                return;
            if (replaceVelocity && velocityChange.sqrMagnitude >= 0.000001f)
                _moveData.velocity = Vector3.zero;
            SurfController.ApplyImpulse(_moveData, velocityChange);
        }

        // Damage goes through Hurtbox.TakeHit, which reads it from a Hitbox on the attacker.
        private Hitbox AbilityHitbox(string id, float damage, float percent = 0f, float launchBase = 0f, float launchScaling = 0f) {
            if (_abilityHitbox == null) {
                GameObject hitboxObject = new GameObject("AbilityHitbox");
                hitboxObject.layer = gameObject.layer;
                hitboxObject.transform.SetParent(transform, false);
                _abilityHitbox = hitboxObject.AddComponent<Hitbox>();
            }
            _abilityHitbox.definition = new HitboxDefinition {
                id = id, shape = ShapeType.Sphere, damage = damage,
                percent = percent, launchBase = launchBase, launchScaling = launchScaling
            };
            _abilityHitbox.launchDirection = Vector3.up;
            _abilityHitbox.launchScale = 1f;
            return _abilityHitbox;
        }

        ///// Presentation /////

        private void UpdateAbilityVisuals() {
            ExperimentalAbilityConfig abilities = movementConfig != null ? movementConfig.experimental : null;
            bool detachFist = abilities != null && abilities.rocket.enabled && abilities.rocket.detachFist && !Application.isBatchMode;
            if (detachFist) {
                // TryGetComponent, not GetComponent ?? AddComponent: in the editor GetComponent
                // returns a fake-null object that ?? does not treat as null.
                if (_gauntletFistVisual == null && !TryGetComponent(out _gauntletFistVisual))
                    _gauntletFistVisual = gameObject.AddComponent<GauntletFistVisual>();
                _gauntletFistVisual.enabled = true;
                _gauntletFistVisual.Apply(_moveData, movementConfig, rocketFistPrefab);
            } else if (_gauntletFistVisual != null) {
                _gauntletFistVisual.enabled = false;
            }

            bool show = abilities != null && abilities.showDebugVisuals && !Application.isBatchMode &&
                        (abilities.rocket.enabled || abilities.slam.enabled || abilities.jetpack.enabled || abilities.chargePunch.enabled);
            if (!show) {
                if (_abilityVisuals != null)
                    _abilityVisuals.enabled = false;
                return;
            }
            if (_abilityVisuals == null)
                _abilityVisuals = gameObject.AddComponent<AbilityVisuals>();
            _abilityVisuals.enabled = true;
            bool suppressRocketSphere = _gauntletFistVisual != null && _gauntletFistVisual.IsRenderingWorldFist;
            _abilityVisuals.Apply(_moveData, movementConfig, FeetPosition(_moveData),
                                  _inputCollector != null && _inputCollector.enabled, suppressRocketSphere);
        }
    }
}
