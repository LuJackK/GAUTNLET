using UnityEngine;

namespace Fragsurf.Movement {
    // Movement for the experimental abilities (ExperimentalAbilityConfig): jetpack, slam dive,
    // and the pushes from blasts. Their state machines are in SurfCharacter.Abilities.cs.
    public partial class SurfController {
        // Advances the jetpack and returns whether it is thrusting this tick. It starts when jump
        // has stayed held for holdDelay after the last jump, once per airtime, and then lasts for
        // its duration. The air jump is blocked while jetpackTimer is above zero (DeadlockJumps).
        // With requiresFuel it does nothing without fuel from a pickup, and thrust burns that fuel.
        private static bool UpdateJetpack(MoveData s, JetpackConfig jetpack, float dt) {
            bool fuelled = !jetpack.requiresFuel || PickupBuffs.HasJetpackFuel(s);
            if (!jetpack.enabled || s.grounded || !fuelled) {
                s.jetpackTimer = 0f;
                s.jetpackUsed = false;
                return false;
            }
            bool canThrust = s.moveType == MoveType.Walk && !s.mantling && !(s.isDashing && s.airDashing);
            if (!s.jetpackUsed && canThrust && s.wishJump && s.jumpTimer >= jetpack.holdDelay) {
                s.jetpackUsed = true;
                s.jetpackTimer = Mathf.Max(0f, jetpack.duration);
            }
            if (s.jetpackTimer <= 0f) return false;
            bool thrusting = canThrust && s.wishJump;
            if (thrusting || jetpack.drainWhileReleased) s.jetpackTimer = Mathf.Max(0f, s.jetpackTimer - dt);
            if (thrusting && jetpack.requiresFuel) s.jetpackFuel = Mathf.Max(0f, s.jetpackFuel - dt);
            return thrusting;
        }

        // The direction a slam dive aims for: the look yaw, with the look pitch held inside the
        // dive angle range (degrees below level).
        internal static Vector3 SlamAim(Vector3 viewAngles, SlamConfig slam) {
            float low = Mathf.Clamp(Mathf.Min(slam.diveAngle.x, slam.diveAngle.y), 0f, 90f);
            float high = Mathf.Clamp(Mathf.Max(slam.diveAngle.x, slam.diveAngle.y), 0f, 90f);
            return Quaternion.Euler(Mathf.Clamp(viewAngles.x, low, high), viewAngles.y, 0f) * Vector3.forward;
        }

        // The dive keeps the speed it started with. Its direction turns toward the aim at turnRate
        // and never leaves the cone of redirectAngle around the direction it started in.
        private static void SteerSlamDive(MoveData s, SlamConfig slam, float dt) {
            float speed = s.slamVelocity.magnitude;
            if (speed < 0.001f) return;
            Vector3 start = s.slamVelocity / speed;
            float cone = Mathf.Max(0f, slam.redirectAngle) * Mathf.Deg2Rad;
            Vector3 aim = Vector3.RotateTowards(start, SlamAim(s.viewAngles, slam), cone, 0f);
            // Collisions bend the velocity; steer from where it points now, back inside the cone.
            Vector3 current = s.velocity.sqrMagnitude > 0.0001f ? s.velocity.normalized : start;
            current = Vector3.RotateTowards(start, current, cone, 0f);
            Vector3 direction = Vector3.RotateTowards(current, aim, Mathf.Max(0f, slam.turnRate) * Mathf.Deg2Rad * dt, 0f);
            s.velocity = direction * speed;
        }

        // Ends the dive on the ground. SurfCharacter sees the change of state and resolves the
        // shockwave.
        private static void LandSlam(MoveData s, SlamConfig slam) {
            s.meleeState = MoveData.MeleeState.Recovery;
            s.meleeTimer = 0f;
            Vector3 planar = Planar(s.velocity) * Mathf.Clamp01(slam.landingSpeedKeep);
            s.velocity = planar;
        }

        // Speed a blast gives a point: full at the centre, falloff share at the edge, none
        // outside. Directed away from the centre (straight up when on top of it), plus lift.
        internal static Vector3 BlastPush(Vector3 centre, Vector3 point, float radius, float speed, float falloff, float lift) {
            Vector3 offset = point - centre;
            float distance = offset.magnitude;
            if (radius <= 0f || distance >= radius) return Vector3.zero;
            Vector3 direction = distance > 0.01f ? offset / distance : Vector3.up;
            float scale = Mathf.Lerp(1f, Mathf.Clamp01(falloff), distance / radius);
            return (direction * speed + Vector3.up * lift) * scale;
        }

        // The share of a blast a point gets: 1 at the centre, falloff at the edge, 0 outside.
        // The same scale BlastPush applies.
        internal static float BlastFalloff(Vector3 centre, Vector3 point, float radius, float falloff) {
            float distance = (point - centre).magnitude;
            if (radius <= 0f || distance >= radius) return 0f;
            return Mathf.Lerp(1f, Mathf.Clamp01(falloff), distance / radius);
        }

        // The movement half of the hitstun cancel rule (SurfCharacter.CancelForHitstun): a dash,
        // slide or mantle ends, the jetpack stops (fuel already burned stays burned) and the
        // last wall is forgotten. Cooldowns are not touched; they keep running.
        internal static void EndMovementForHitstun(MoveData s) {
            LeaveSlide(s);
            s.dashSlideTimer = s.slideGraceTimer = 0f;
            s.isDashing = s.airDashing = false;
            s.dashTimer = 0f;
            s.canDashJump = false;
            s.mantling = s.mantleJumpBuffered = false;
            s.mantlePushTimer = 0f;
            s.wallNormal = Vector3.zero;
            s.jetpackTimer = 0f;
        }

        // Adds a push from outside the movement rules. A dash or slide would overwrite it, so both
        // end, and an upward push leaves the ground.
        internal static void ApplyImpulse(MoveData s, Vector3 impulse) {
            if (impulse.sqrMagnitude < 0.000001f) return;
            s.velocity += impulse;
            LeaveSlide(s);
            s.isDashing = s.airDashing = false;
            s.dashTimer = 0f;
            if (s.velocity.y > 0.01f) {
                s.grounded = false;
                s.jumping = true;
                s.coyoteTimer = 0f;
            }
        }
    }
}
