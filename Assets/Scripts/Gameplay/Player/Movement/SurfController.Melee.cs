using UnityEngine;

namespace Fragsurf.Movement {
    // Heavy melee is GAUNTLET's own mechanic. Its state machine (charge, lunge, recovery) lives in
    // SurfCharacter; this is the movement a character gets while it is active. The tick in
    // SurfController.Deadlock.cs calls it in place of the walking rules and makes a charge hover.
    public partial class SurfController {
        // No dash or slide. A charge brakes on the ground; in the air it carries its momentum
        // (heavyMeleeChargeAirDrag, zero by default). Recovery drags on the ground only. A charge ignores movement input; in recovery input accelerates the character (see Steer). The lunge keeps its speed and turns toward the look yaw at a bounded rate; the
        // camera itself is never limited.
        private static void MoveHeavyMelee(MoveData s, MovementConfig config, Vector3 wish, float dt) {
            LeaveSlide(s);
            s.isDashing = s.airDashing = false;
            s.dashTimer = 0f;
            if (s.meleeKind == MoveData.MeleeKind.Slam && s.meleeState == MoveData.MeleeState.Lunging) {
                SteerSlamDive(s, config.experimental.slam, dt);
                return;
            }
            Vector3 planar = Planar(s.velocity);
            if (s.meleeState == MoveData.MeleeState.Lunging) {
                planar = TurnToward(planar, s.viewAngles.y, config.heavyMeleeTurnRate * dt);
                // A landed punch, once its brake is due (SurfCharacter.ProcessHitboxes): slows at
                // punchHitBrake down to punchHitEndSpeed, a ramp rather than a dead stop.
                if (s.hasHitTarget && s.punchStopTicks == 0)
                    planar = BrakeTo(planar, config.punchHitEndSpeed, config.punchHitBrake * dt);
            } else {
                bool charging = s.meleeState == MoveData.MeleeState.Charging;
                float drag = !charging ? (s.grounded ? config.heavyMeleeRecoveryDrag : 0f)
                    : s.grounded ? config.heavyMeleeChargeFriction : config.heavyMeleeChargeAirDrag;
                SurfPhysics.Friction(ref planar, 0f, drag, dt);
                // A charge carries the momentum it started with; input and camera do not change it.
                if (!charging)
                    planar = Steer(planar, wish, config.heavyMeleeSteerAcceleration * dt, config.heavyMeleeMoveSpeed);
            }
            s.velocity.x = planar.x;
            s.velocity.z = planar.z;
        }

        // Vertical speed of an airborne charge: eased toward a slow sink, so a jump or a fall is
        // caught over a few ticks. Gravity is off while charging.
        private static float ChargeHoverSpeed(float verticalSpeed, float sinkSpeed, float damping, float dt) {
            float target = -Mathf.Max(0f, sinkSpeed);
            float blend = Mathf.Clamp01(Mathf.Max(0f, damping) * dt);
            return verticalSpeed + (target - verticalSpeed) * blend;
        }

        // Pushes velocity along wish by amount (m/s). Input bends carried momentum, brakes it when
        // held against it, and moves a slow character up to moveSpeed; it never adds speed beyond
        // the larger of the carried speed and moveSpeed.
        private static Vector3 Steer(Vector3 velocity, Vector3 wish, float amount, float moveSpeed) {
            if (wish.sqrMagnitude < 0.0001f) return velocity;
            float cap = Mathf.Max(velocity.magnitude, Mathf.Max(0f, moveSpeed) * wish.magnitude);
            return Vector3.ClampMagnitude(velocity + wish * amount, cap);
        }

        // Slows a planar velocity by at most amount (m/s), never below floor. No amount: to the floor at once.
        private static Vector3 BrakeTo(Vector3 velocity, float floor, float amount) {
            float speed = velocity.magnitude;
            floor = Mathf.Max(0f, floor);
            if (speed <= floor || speed < 0.0001f) return velocity;
            float next = amount > 0f ? Mathf.Max(floor, speed - amount) : floor;
            return velocity * (next / speed);
        }

        // Rotates a planar velocity toward a heading (degrees, 0 = +Z) by at most maxDegrees.
        private static Vector3 TurnToward(Vector3 velocity, float targetHeading, float maxDegrees) {
            float speed = velocity.magnitude;
            if (speed < 0.001f || maxDegrees <= 0f) return velocity;
            float heading = Mathf.Atan2(velocity.x, velocity.z) * Mathf.Rad2Deg;
            float angle = Mathf.MoveTowardsAngle(heading, targetHeading, maxDegrees) * Mathf.Deg2Rad;
            return new Vector3(Mathf.Sin(angle) * speed, 0f, Mathf.Cos(angle) * speed);
        }
    }
}
