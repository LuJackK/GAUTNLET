using UnityEngine;

namespace Fragsurf.Movement {
    // Heavy melee is GAUNTLET's own mechanic. Its state machine (charge, lunge, recovery) lives in
    // SurfCharacter; this is the movement a character gets while it is active. The tick in
    // SurfController.Deadlock.cs calls it in place of the walking rules and makes a charge hover.
    public partial class SurfController {
        // No dash or slide. Outside the lunge: drag on the ground, and carried momentum turns
        // toward input at a bounded rate. The lunge keeps the velocity it was given.
        private static void MoveHeavyMelee(MoveData s, MovementConfig config, Vector3 wish, float dt) {
            LeaveSlide(s);
            s.isDashing = s.airDashing = false;
            s.dashTimer = 0f;
            if (s.meleeState == MoveData.MeleeState.Lunging) return;
            Vector3 planar = Planar(s.velocity);
            if (s.grounded) {
                float drag = s.meleeState == MoveData.MeleeState.Charging
                    ? config.heavyMeleeChargeFriction : config.heavyMeleeRecoveryDrag;
                SurfPhysics.Friction(ref planar, 0f, drag, dt);
            }
            planar = Steer(planar, wish, config.heavyMeleeSteerAcceleration * dt);
            s.velocity.x = planar.x;
            s.velocity.z = planar.z;
        }

        // Turns velocity toward wish by up to amount (less at speed), keeping its magnitude.
        private static Vector3 Steer(Vector3 velocity, Vector3 wish, float amount) {
            float speed = velocity.magnitude;
            if (speed < 0.001f || wish.sqrMagnitude < 0.0001f) return velocity;
            float heading = Mathf.Atan2(velocity.x, velocity.z) * Mathf.Rad2Deg;
            float target = Mathf.Atan2(wish.x, wish.z) * Mathf.Rad2Deg;
            float angle = Mathf.MoveTowardsAngle(heading, target,
                amount * wish.magnitude / Mathf.Max(speed, 1f) * Mathf.Rad2Deg) * Mathf.Deg2Rad;
            return new Vector3(Mathf.Sin(angle) * speed, 0f, Mathf.Cos(angle) * speed);
        }
    }
}
