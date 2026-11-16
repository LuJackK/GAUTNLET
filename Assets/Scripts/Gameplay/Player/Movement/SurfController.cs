using UnityEngine;
using Fragsurf.TraceUtil;

namespace Fragsurf.Movement {
    // All persistent gameplay state belongs to MoveData. This controller may be
    // recreated between any two ticks without changing the result.
    // This file: ground detection, the swept collision motor and crouch stance. The tick itself is
    // in SurfController.Deadlock.cs, walls and mantle in SurfController.DeadlockWalls.cs, and
    // heavy-melee movement in SurfController.Melee.cs.
    public partial class SurfController {
        public Transform playerTransform;
        public Transform camera;
        public float cameraYPos;
        private ISurfControllable _surfer;
        public bool IsSliding => _surfer != null && _surfer.moveData.sliding;
        public Vector3 SlideDirection => _surfer != null ? _surfer.moveData.slideDirection : Vector3.forward;
        public bool jumping { get => _surfer != null && _surfer.moveData.jumping; set { if (_surfer != null) _surfer.moveData.jumping = value; } }
        public bool crouching { get => _surfer != null && _surfer.moveData.crouching; set { if (_surfer != null) _surfer.moveData.crouching = value; } }
        public float speed { get => _surfer != null ? _surfer.moveData.velocity.magnitude : 0f; set { } }

        private static Vector3 Planar(Vector3 v) => new Vector3(v.x, 0f, v.z);

        private static void SpendStamina(MoveData s, float cost, MovementConfig config) {
            s.stamina = Mathf.Max(0f, s.stamina - cost);
            s.staminaRegenTimer = config.staminaRegenDelay;
        }

        private static void LeaveSlide(MoveData s) {
            s.sliding = s.wasSliding = false;
            s.slideSpeedCurrent = 0f;
            s.slideDirection = Vector3.zero;
        }

        private static Vector3 FindGround(ISurfControllable surfer, MovementConfig config) {
            MoveData s = surfer.moveData;
            bool wasGrounded = s.grounded;
            surfer.groundObject = null;
            s.grounded = false;
            s.surfaceFriction = 1f;
            bool rising = s.velocity.y > 0.01f;
            if (rising && s.meleeState == MoveData.MeleeState.Lunging) return Vector3.up;
            float distance = config.useGroundSnapping && wasGrounded ? config.groundSnapDistance : 0.035f;
            Trace trace = Tracer.TraceCollider(surfer.collider, s.origin, s.origin + Vector3.down * distance, SurfPhysics.groundLayerMask);
            // A bounce surface under the feet never grounds: it launches, unless already leaving it.
            BounceSurface bounce = BounceAt(s, trace.hitCollider, trace.planeNormal);
            if (bounce != null) {
                if (Vector3.Dot(s.velocity, trace.planeNormal) <= 0.05f) Bounce(surfer, bounce, trace.planeNormal);
                return Vector3.up;
            }
            if (trace.hitCollider == null || Vector3.Angle(Vector3.up, trace.planeNormal) > config.slopeLimit)
                return Vector3.up;
            // Rising in the air stays airborne only while moving away from the surface. A jump the
            // motor has clipped onto a walkable slope moves along it, and lands.
            if (rising && (s.jumping || !wasGrounded) && Vector3.Dot(s.velocity, trace.planeNormal) > 0.05f)
                return Vector3.up;
            s.grounded = true;
            s.jumping = false;
            s.canAirDash = true;
            s.jumpCount = 0;
            s.velocity.y = 0f;
            surfer.groundObject = trace.hitCollider.gameObject;
            if (config.useGroundSnapping) s.origin.y -= Mathf.Max(0f, trace.distance - 0.002f);
            return trace.planeNormal;
        }

        private static void MoveAndSlide(ISurfControllable surfer, MovementConfig config, float dt) {
            MoveData s = surfer.moveData;
            // Replay never applies impulses to live rigidbodies.
            SurfPhysics.ResolveCollisions(surfer.collider, ref s.origin, ref s.velocity);
            float remaining = dt;
            for (int bump = 0; bump < 5 && remaining > 0.000001f; bump++) {
                Vector3 displacement = s.velocity * remaining;
                float distance = displacement.magnitude;
                if (distance < 0.000001f) break;
                Trace trace = Tracer.TraceCollider(surfer.collider, s.origin, s.origin + displacement, SurfPhysics.groundLayerMask);
                if (trace.hitCollider == null) { s.origin += displacement; break; }
                BounceSurface bounce = BounceAt(s, trace.hitCollider, trace.planeNormal);
                if (bounce == null && s.grounded && s.useStepOffset && s.stepOffset > 0f &&
                    Vector3.Angle(Vector3.up, trace.planeNormal) > config.slopeLimit &&
                    TryStep(surfer, config, displacement)) break;
                float travelled = Mathf.Clamp(trace.distance - 0.002f, 0f, distance);
                s.origin += displacement * (travelled / distance);
                remaining *= 1f - travelled / distance;
                float into = Vector3.Dot(s.velocity, trace.planeNormal);
                if (into >= -0.00001f) break;
                if (bounce != null) Bounce(surfer, bounce, trace.planeNormal);
                else s.velocity -= trace.planeNormal * into;
            }
        }

        // The bounce surface for a hit, or null: the collider's object has a BounceSurface and the
        // face that was hit is one of its bouncing faces. A mantle path is never bounced.
        private static BounceSurface BounceAt(MoveData s, Collider hit, Vector3 normal) {
            if (hit == null || s.mantling || !hit.TryGetComponent(out BounceSurface surface)) return null;
            return surface.Bounces(normal) ? surface : null;
        }

        // Replaces the speed into the surface with the launch speed away from it; motion along the
        // surface is kept. Ends a dash or slide, as the launch would otherwise be overwritten by them.
        private static void Bounce(ISurfControllable surfer, BounceSurface surface, Vector3 normal) {
            MoveData s = surfer.moveData;
            float into = Vector3.Dot(s.velocity, normal);
            s.velocity += normal * (surface.LaunchSpeed(Mathf.Max(0f, -into)) - into);
            LeaveSlide(s);
            s.isDashing = s.airDashing = false;
            s.dashTimer = 0f;
            s.coyoteTimer = 0f;
            // Restart the air-jump delay, so a jump pressed on the bounce tick does not replace the launch.
            s.jumpTimer = 0f;
            if (surface.refreshAirMoves) {
                s.canAirDash = true;
                s.jumpCount = 0;
                s.jetpackTimer = 0f;
                s.jetpackUsed = false;
            }
            if (s.velocity.y > 0.01f) {
                s.grounded = false;
                surfer.groundObject = null;
            }
        }

        private static bool TryStep(ISurfControllable surfer, MovementConfig config, Vector3 displacement) {
            MoveData s = surfer.moveData;
            Vector3 horizontal = Planar(displacement);
            if (horizontal.sqrMagnitude < 0.000001f) return false;
            Vector3 raised = s.origin + Vector3.up * s.stepOffset;
            if (Tracer.TraceCollider(surfer.collider, s.origin, raised, SurfPhysics.groundLayerMask).hitCollider != null)
                return false;
            Vector3 across = raised + horizontal;
            if (Tracer.TraceCollider(surfer.collider, raised, across, SurfPhysics.groundLayerMask).hitCollider != null)
                return false;
            Trace floor = Tracer.TraceCollider(surfer.collider, across,
                across - Vector3.up * (s.stepOffset + 0.035f), SurfPhysics.groundLayerMask);
            if (floor.hitCollider == null || Vector3.Angle(Vector3.up, floor.planeNormal) > config.slopeLimit)
                return false;
            Vector3 landing = across - Vector3.up * Mathf.Max(0f, floor.distance - 0.002f);
            if (landing.y <= s.origin.y + 0.001f || landing.y > s.origin.y + s.stepOffset + 0.003f)
                return false;
            s.origin = landing;
            s.velocity.y = 0f;
            return true;
        }

        public void Crouch(ISurfControllable surfer, MovementConfig config, float dt) {
            _surfer = surfer;
            MoveData s = surfer.moveData;
            float standing = s.defaultHeight;
            float ducked = GetColliderHeight(s, surfer.collider, true);
            float difference = standing - ducked;
            bool wants = s.slideRequested;
            SetHeight(surfer.collider, s.crouching ? ducked : standing);
            if (wants != s.crouching) {
                bool clear = true;
                if (!wants && difference > 0f) {
                    Trace trace = Tracer.TraceCollider(surfer.collider, s.origin,
                        s.origin + Vector3.up * difference, SurfPhysics.groundLayerMask);
                    clear = trace.hitCollider == null;
                }
                if (clear) {
                    // Keep feet fixed, both grounded and airborne.
                    s.origin.y += (wants ? -1f : 1f) * difference * 0.5f;
                    s.crouching = wants;
                    SetHeight(surfer.collider, wants ? ducked : standing);
                }
            }
            s.crouchLerp = Mathf.MoveTowards(s.crouchLerp, s.crouching ? 1f : 0f, s.crouchingSpeed * dt);
            s.renderCrouchLerp = s.crouchLerp;
        }

        internal static float GetColliderHeight(MoveData state, Collider collider, bool crouching) {
            float height = crouching ? state.defaultHeight * Mathf.Clamp(state.crouchingHeight, 0.01f, 1f) : state.defaultHeight;
            return collider is CapsuleCollider capsule ? Mathf.Max(height, capsule.radius * 2f) : height;
        }

        private static void SetHeight(Collider collider, float height) {
            if (collider is BoxCollider box) box.size = new Vector3(box.size.x, height, box.size.z);
            else if (collider is CapsuleCollider capsule) capsule.height = height;
        }
    }
}
