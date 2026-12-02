using UnityEngine;

namespace Fragsurf.Movement {
    // Abilities being tried out before any of them is committed to. Each has its own switch and is
    // off in code, so the baseline and its tests are unchanged; they are switched on and tuned on
    // the player prefab. Like the rest of MovementConfig this is fixed for a session and must match
    // on every peer. Metres and seconds.
    [System.Serializable]
    public class ExperimentalAbilityConfig {
        public RocketConfig rocket = new RocketConfig();
        public SlamConfig slam = new SlamConfig();
        public ChargePunchConfig chargePunch = new ChargePunchConfig();
        public JetpackConfig jetpack = new JetpackConfig();
        [Tooltip("Draws the rocket, blast radii and a small ability readout for the local player.")]
        public bool showDebugVisuals = true;
    }

    // A slow projectile (E or right mouse) that explodes on world geometry, on a player, or when
    // its lifetime ends. The blast pushes and damages other players and pushes whoever fired it.
    [System.Serializable]
    public class RocketConfig {
        public bool enabled = false;
        [Tooltip("Flight speed, m/s.")]
        public float speed = 14f;
        [Tooltip("Downward acceleration, m/s^2. Zero flies straight; above zero lobs it like a ball.")]
        public float gravity = 0f;
        [Tooltip("Fraction of the firer's velocity added to the rocket at launch.")]
        [Range(0f, 1f)] public float inheritVelocity = 0f;
        [Tooltip("Collision radius of the projectile.")]
        public float radius = 0.25f;
        [Tooltip("Seconds of flight before it explodes by itself.")]
        public float lifetime = 3f;
        [Tooltip("Seconds after firing before the next rocket. Only one rocket is in flight at a time.")]
        public float cooldown = 1f;
        [Tooltip("Launch height above the middle of the player.")]
        public float muzzleHeight = 0.5f;
        [Tooltip("Pressing fire again while the rocket is in flight explodes it where it is.")]
        public bool detonateOnRepress = false;

        [Header("Blast")]
        public float blastRadius = 5f;
        [Tooltip("Speed given to the firer at the centre of the blast, m/s, away from it.")]
        public float selfKnockback = 16f;
        [Tooltip("Speed given to other players at the centre of the blast, m/s.")]
        public float knockback = 16f;
        [Tooltip("Extra upward speed given to other players, m/s.")]
        public float knockbackLift = 3f;
        [Tooltip("Share of the knockback left at the edge of the blast. 1 is the same everywhere.")]
        [Range(0f, 1f)] public float knockbackFalloff = 0.3f;
        [Tooltip("Health removed from other players in the blast. Zero only pushes.")]
        public float damage = 1f;

        [Header("Knockback mode")]
        [Tooltip("Percentage the blast adds to other players. Used instead of damage.")]
        public float percent = 8f;
        [Tooltip("Launch speed at the centre at zero percent, m/s. Used instead of knockback, which with knockbackLift still sets the direction; falloff still sets the share at the edge.")]
        public float launchBase = 8f;
        [Tooltip("Launch speed at the centre added per point of the target's percentage, m/s.")]
        public float launchScaling = 0.15f;
    }

    // A second melee (R): charge with the same hover as the punch, then dive forward and down. The
    // dive follows the camera within limits, and landing sends out a shockwave.
    // With requiresCharges it is granted by a pickup: MoveData.slamCharges is the slams left.
    [System.Serializable]
    public class SlamConfig {
        public bool enabled = false;
        [Tooltip("On: a slam needs a charge from a slam pickup, and starting one uses it. Off: every player has it, on its cooldown.")]
        public bool requiresCharges = false;
        [Tooltip("Shortest wind-up. Releasing sooner still dives once this has passed.")]
        public float minCharge = 0.15f;
        [Tooltip("Charge at which the dive starts by itself.")]
        public float chargeTime = 0.8f;
        [Tooltip("Upward speed when the charge starts on the ground, m/s. Zero slams in place.")]
        public float groundHopSpeed = 9f;
        [Tooltip("How quickly the charge's vertical speed settles to the sink speed, per second. Lower lets the hop rise further.")]
        public float chargeHoverDamping = 4f;
        [Tooltip("Downward speed the charge settles to, m/s.")]
        public float chargeSinkSpeed = 0.5f;

        [Header("Dive")]
        [Tooltip("Dive speed at the shortest (x) and full (y) charge, m/s.")]
        public Vector2 diveSpeed = new Vector2(24f, 36f);
        [Tooltip("Shallowest (x) and steepest (y) dive, in degrees below level. The camera pitch picks the angle inside this range.")]
        public Vector2 diveAngle = new Vector2(20f, 75f);
        [Tooltip("How far the dive can be steered away from the direction it started in, degrees.")]
        public float redirectAngle = 25f;
        [Tooltip("How fast the dive turns toward the camera, degrees per second.")]
        public float turnRate = 120f;
        [Tooltip("The dive ends without a shockwave after this long without landing.")]
        public float maxDiveDuration = 1.5f;
        [Tooltip("Share of horizontal speed kept on landing.")]
        [Range(0f, 1f)] public float landingSpeedKeep = 0.2f;

        [Header("Shockwave")]
        public float impactRadius = 5f;
        [Tooltip("Speed given to other players at the centre, m/s, away from the landing point.")]
        public float knockback = 12f;
        [Tooltip("Extra upward speed given to other players, m/s.")]
        public float knockbackLift = 7f;
        [Tooltip("Share of the knockback left at the edge. 1 is the same everywhere.")]
        [Range(0f, 1f)] public float knockbackFalloff = 0.4f;
        [Tooltip("Health removed from other players in the shockwave. Zero only pushes.")]
        public float damage = 1f;
        [Tooltip("Knockback mode: percentage the shockwave adds to other players. Used instead of damage.")]
        public float percent = 10f;
        [Tooltip("Knockback mode: launch speed at the centre at zero percent, m/s. Used instead of knockback, which with knockbackLift still sets the direction; falloff still sets the share at the edge.")]
        public float launchBase = 9f;
        [Tooltip("Knockback mode: launch speed at the centre added per point of the target's percentage, m/s.")]
        public float launchScaling = 0.15f;

        [Header("After")]
        public float recoveryDuration = 0.3f;
        [Tooltip("Seconds after the slam before the next slam or punch.")]
        public float cooldown = 1.5f;
    }

    // Changes the existing punch (Q): the lunge travels further the longer it was charged.
    [System.Serializable]
    public class ChargePunchConfig {
        public bool enabled = false;
        [Tooltip("Lunge distance at the shortest (x) and full (y) charge, metres. The charge times are the punch's own (heavyMeleeMinCharge, heavyMeleeChargeTime).")]
        public Vector2 distance = new Vector2(5f, 18f);
        [Tooltip("Where the extra distance comes from. 0 keeps the punch's speed and changes how long it lasts; 1 keeps its duration and changes the speed.")]
        [Range(0f, 1f)] public float speedShare = 0.5f;
        [Tooltip("Knockback mode: the punch's launch is multiplied by x at the shortest charge and y at full charge.")]
        public Vector2 launchScale = new Vector2(1f, 1.4f);

        // Lunge speed and duration for a charge fraction (0 at the shortest charge, 1 at full),
        // from the punch's own speed and duration.
        public void Resolve(float charge, ref float speed, ref float duration) {
            float baseDistance = speed * duration;
            if (baseDistance <= 0.0001f) return;
            float scale = Mathf.Max(0.01f, Mathf.Lerp(distance.x, distance.y, Mathf.Clamp01(charge))) / baseDistance;
            float share = Mathf.Clamp01(speedShare);
            speed *= Mathf.Pow(scale, share);
            duration *= Mathf.Pow(scale, 1f - share);
        }

        // The charge fraction a lunge started with, read back from its duration (the inverse of
        // Resolve). MoveData keeps no charge once the lunge starts, and the host needs it at hit
        // time for the launch. With speedShare 1 the duration does not change with the charge,
        // so this returns 0.
        public float ChargeFromLungeDuration(float baseSpeed, float baseDuration, float lungeDuration) {
            float baseDistance = baseSpeed * baseDuration;
            float share = Mathf.Clamp01(speedShare);
            float span = distance.y - distance.x;
            if (baseDistance <= 0.0001f || lungeDuration <= 0f || share > 0.999f || Mathf.Abs(span) < 0.0001f)
                return 0f;
            float scale = Mathf.Pow(lungeDuration / baseDuration, 1f / (1f - share));
            return Mathf.Clamp01((scale * baseDistance - distance.x) / span);
        }

        // Knockback mode: what the punch's launch is multiplied by at a charge fraction.
        public float LaunchScale(float charge) {
            return Mathf.Lerp(launchScale.x, launchScale.y, Mathf.Clamp01(charge));
        }
    }

    // Holding jump in the air thrusts upward for a limited time, once per airtime. While it lasts a
    // new jump press thrusts again instead of air jumping; afterwards the air jump works as usual.
    // With requiresFuel it is granted by a pickup: MoveData.jetpackFuel is the thrust left in total.
    [System.Serializable]
    public class JetpackConfig {
        public bool enabled = false;
        [Tooltip("On: the jetpack only works while the player holds fuel from a jetpack pickup, and thrusting burns it. Off: every player has it.")]
        public bool requiresFuel = false;
        [Tooltip("Seconds the jetpack lasts once it has started.")]
        public float duration = 1.5f;
        [Tooltip("Seconds jump must stay held after a jump before the jetpack starts, so a tap is still an ordinary jump.")]
        public float holdDelay = 0.2f;
        [Tooltip("Upward acceleration while thrusting, m/s^2. Gravity is off while it applies.")]
        public float acceleration = 30f;
        [Tooltip("Thrust stops adding speed above this upward speed, m/s.")]
        public float maxRiseSpeed = 7f;
        [Tooltip("On: the time runs out from the moment it starts, thrusting or not. Off: it only runs out while thrusting, and an air jump stays blocked until it is used up or the player lands.")]
        public bool drainWhileReleased = true;
    }
}
