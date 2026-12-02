using UnityEngine;

namespace Fragsurf.Combat {

    // How a hit becomes a launch in Knockback mode (CombatConfig.mode). Plain functions of their
    // arguments, so they can be tested without a scene. Only the host calls them, at hit time.
    public static class KnockbackMath {
        // Percentage never goes above this. It only keeps the number readable.
        public const float MaxPercent = 999f;

        // Launch speed for a hit: (base + percent x scaling) / weight, in m/s. Never negative.
        public static float Strength(float percent, float basePush, float scaling, float weight) {
            float strength = basePush + Mathf.Max(0f, percent) * scaling;
            return Mathf.Max(0f, strength) / Mathf.Max(0.01f, weight);
        }

        // The velocity a hit gives: Strength along the direction. The direction is normalized
        // here; a zero direction launches straight up.
        public static Vector3 Launch(float percent, float basePush, float scaling, Vector3 direction, float weight) {
            Vector3 unit = direction.sqrMagnitude > 1e-8f ? direction.normalized : Vector3.up;
            return unit * Strength(percent, basePush, scaling, weight);
        }

        // A level direction tilted upward by upAngle degrees. A direction with no level part
        // (straight up or down, or zero) gives straight up.
        public static Vector3 Lifted(Vector3 direction, float upAngle) {
            Vector3 level = new Vector3(direction.x, 0f, direction.z);
            if (level.sqrMagnitude < 1e-8f)
                return Vector3.up;
            float radians = Mathf.Clamp(upAngle, -90f, 90f) * Mathf.Deg2Rad;
            return level.normalized * Mathf.Cos(radians) + Vector3.up * Mathf.Sin(radians);
        }

        // The look yaw's forward direction, tilted upward by upAngle degrees. Melee launches this way.
        public static Vector3 FromYaw(float yaw, float upAngle) {
            return Lifted(Quaternion.Euler(0f, yaw, 0f) * Vector3.forward, upAngle);
        }

        // Hitstun for a launch of this speed (m/s): nothing up to startSpeed, then secondsPerSpeed
        // for every m/s above it, never more than maxSeconds.
        public static float HitstunSeconds(float launchSpeed, float startSpeed, float secondsPerSpeed, float maxSeconds) {
            float seconds = (Mathf.Max(0f, launchSpeed) - startSpeed) * Mathf.Max(0f, secondsPerSpeed);
            return Mathf.Clamp(seconds, 0f, Mathf.Max(0f, maxSeconds));
        }

        // Hitlag for a launch of this speed (m/s): baseSeconds plus secondsPerSpeed for every m/s,
        // never more than maxSeconds.
        public static float HitlagSeconds(float launchSpeed, float baseSeconds, float secondsPerSpeed, float maxSeconds) {
            float seconds = Mathf.Max(0f, baseSeconds) + Mathf.Max(0f, launchSpeed) * Mathf.Max(0f, secondsPerSpeed);
            return Mathf.Clamp(seconds, 0f, Mathf.Max(0f, maxSeconds));
        }

        // Seconds as whole ticks of tickDelta, rounded to the nearest. The simulation counts
        // hitstun in ticks, so every peer ends it on the same tick.
        public static int SecondsToTicks(float seconds, float tickDelta) {
            if (seconds <= 0f || tickDelta <= 0f)
                return 0;
            return Mathf.Max(0, Mathf.RoundToInt(seconds / tickDelta));
        }

        // The percentage after a hit that adds `add`. Clamped to 0..MaxPercent.
        public static float AddPercent(float current, float add) {
            return Mathf.Clamp(current + Mathf.Max(0f, add), 0f, MaxPercent);
        }
    }
}
