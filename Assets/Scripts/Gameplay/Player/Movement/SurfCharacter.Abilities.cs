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
                         slam.knockbackLift, slam.damage, "slam");
        }

        private Vector3 FeetPosition(MoveData state) {
            return state.origin + Vector3.down * (SurfController.GetColliderHeight(state, _collider, state.crouching) * 0.5f);
        }

        ///// Rocket /////

        // One rocket per player, carried in that player's MoveData so prediction and replay move it
        // with them. It collides with world geometry on every peer; players are only hit on the host.
        private void UpdateRocket(ref MoveData state, float deltaTime, bool allowGameplaySideEffects) {
            RocketConfig rocket = movementConfig.experimental.rocket;
            state.rocketCooldownTimer = Mathf.Max(0f, state.rocketCooldownTimer - deltaTime);
            if (!rocket.enabled) {
                state.rocketActive = false;
                return;
            }

            bool authoritative = allowGameplaySideEffects && ShouldApplyAuthoritativeMeleeSideEffects();
            bool pressed = state.lastInput.IsJustPressed(InputFrame.BTN_ROCKET);

            if (!state.rocketActive) {
                if (pressed && state.rocketCooldownTimer <= 0f && state.moveType == MoveType.Walk && !state.mantling) {
                    Vector3 aim = Quaternion.Euler(state.viewAngles.x, state.viewAngles.y, 0f) * Vector3.forward;
                    state.rocketActive = true;
                    state.rocketPosition = state.origin + Vector3.up * rocket.muzzleHeight;
                    state.rocketVelocity = aim * rocket.speed + state.velocity * Mathf.Clamp01(rocket.inheritVelocity);
                    state.rocketTimer = Mathf.Max(0f, rocket.lifetime);
                    state.rocketCooldownTimer = Mathf.Max(0f, rocket.cooldown);
                }
                return;
            }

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
            state.rocketActive = false;
            state.rocketVelocity = Vector3.zero;
            state.rocketTimer = 0f;

            // The push on the firer is part of the simulation, so a rocket jump is predicted.
            if (!state.mantling) {
                SurfController.ApplyImpulse(state, SurfController.BlastPush(
                    state.rocketPosition, state.origin, rocket.blastRadius, rocket.selfKnockback, rocket.knockbackFalloff, 0f));
            }

            if (authoritative) {
                ResolveBlast(state.rocketPosition, rocket.blastRadius, rocket.knockback, rocket.knockbackFalloff,
                             rocket.knockbackLift, rocket.damage, "rocket");
            }
        }

        ///// Blasts /////

        // Pushes and damages every other hurtbox within radius. Host only. A parrying player
        // is not pushed; the parry itself is handled by whoever owns the hurtbox.
        private void ResolveBlast(Vector3 centre, float radius, float knockback, float falloff, float lift, float damage, string id) {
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

            for (int i = 0; i < _blastVictims.Count; i++) {
                Hurtbox hurtbox = _blastVictims[i];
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
        // blast). Host only: the owner learns of it from the next reconcile.
        public void ApplyKnockback(Vector3 velocityChange) {
            if (_moveData == null)
                return;
            SurfController.ApplyImpulse(_moveData, velocityChange);
        }

        // Damage goes through Hurtbox.TakeHit, which reads it from a Hitbox on the attacker.
        private Hitbox AbilityHitbox(string id, float damage) {
            if (_abilityHitbox == null) {
                GameObject hitboxObject = new GameObject("AbilityHitbox");
                hitboxObject.layer = gameObject.layer;
                hitboxObject.transform.SetParent(transform, false);
                _abilityHitbox = hitboxObject.AddComponent<Hitbox>();
            }
            _abilityHitbox.definition = new HitboxDefinition { id = id, shape = ShapeType.Sphere, damage = damage };
            return _abilityHitbox;
        }

        ///// Presentation /////

        private void UpdateAbilityVisuals() {
            ExperimentalAbilityConfig abilities = movementConfig != null ? movementConfig.experimental : null;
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
            _abilityVisuals.Apply(_moveData, movementConfig, FeetPosition(_moveData),
                                  _inputCollector != null && _inputCollector.enabled);
        }
    }
}
