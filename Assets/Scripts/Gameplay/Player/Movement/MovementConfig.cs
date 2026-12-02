using UnityEngine;
using UnityEngine.Serialization;
namespace Fragsurf.Movement {

    // Session rules for one character. Identical on every peer and fixed for the session; runtime
    // changes (pickups) live in MoveData. Movement values are in `deadlock`; the fields here are the
    // rules around it plus GAUNTLET's own melee, parry and presentation settings.
    [System.Serializable]
    public class MovementConfig {
        public float GetMaxStamina(MoveData state) => Mathf.Max(0f, maxStamina + (state?.maxStaminaBonus ?? 0f));
        public float GetStaminaRegenRate(MoveData state) => Mathf.Max(0f, deadlock.staminaRegenRate + (state?.staminaRegenBonus ?? 0f));

        [Header ("Movement")]
        [Tooltip("Movement rules and values recovered from Deadlock (Research/DeadlockMovement/BEHAVIOURS.md). Code defaults are the Deadlock baseline; tune on the prefab.")]
        public DeadlockMovementConfig deadlock = new DeadlockMovementConfig();

        [Header ("Jumping")]
        [Tooltip("Holding jump takes off again on landing.")]
        public bool autoBhop = true;
        [Tooltip("Ground jump plus air jumps available per airtime.")]
        public int maxJumps = 2;
        [Tooltip("Seconds after any jump before an air jump is allowed.")]
        public float doubleJumpDelay = 0.2f;

        [Header ("Stamina")]
        public float maxStamina = 3f;
        [Tooltip("Seconds after spending stamina before it regenerates.")]
        public float staminaRegenDelay = 1.0f;

        [Header ("Dash")]
        public float dashCooldown = 0.5f;
        [Tooltip ("Offset from the player's origin (feet) for the roll animation pivot center.")]
        public float dashRollPivotOffset = 1f;
        [Tooltip ("Multiplier for the visual 360 rotation speed during a ground dash.")]
        public float dashAnimationSpeedMultiplier = 1f;
        [Tooltip ("Multiplier for the visual 360 rotation speed during an air dash.")]
        public float airDashAnimationSpeedMultiplier = 1f;

        [Header ("General physics")]
        [Tooltip("Cap on horizontal speed, m/s.")]
        public float maxVelocity = 50f;
        [Range (30f, 75f)] public float slopeLimit = 45f;

        [Header("Ground Detection")]
        public bool useGroundSnapping = true;
        public float groundSnapDistance = 0.3f;

        [Header ("Sliding")]
        [Tooltip("Seconds before a slide can start again after heavy melee interrupts one.")]
        public float slideDelay = 0.5f;
        public float slideTiltAngle = 15f;
        public float slideTiltSpeed = 10f;

        [Header("Heavy Melee")]
        public float heavyMeleeChargeTime = 1.0f; // Max charge duration
        public float heavyMeleeMinCharge = 0.2f; // Min charge to activate
        public float heavyMeleeBaseSpeed = 20f;
        public float heavyMeleeSpeedMultiplier = 1.5f; // With "Item" equivalent
        public float heavyMeleeLungeDuration = 0.4f;
        [Tooltip("A punch that lands keeps lunging at full speed this long (seconds) before it starts to brake. A joiner who hears of the hit within it is not pulled back. 0: brakes from the tick after the hit.")]
        public float punchHitStopDelaySeconds = 0.1f;
        [Tooltip("How hard a landed punch brakes its puncher, m/s per second. Lower ramps down more gently, so a joiner's late correction is smaller, but carries further past the target. 0: a dead stop.")]
        public float punchHitBrake = 80f;
        [Tooltip("Horizontal speed (m/s) a landed punch brakes down to; the lunge then ends.")]
        public float punchHitEndSpeed = 0f;
        public float heavyMeleeRecoveryDuration = 0.5f;
        [Tooltip("Ground drag during melee recovery.")]
        public float heavyMeleeRecoveryDrag = 3f;
        [Tooltip("How fast the lunge turns toward the look yaw, in degrees per second. Speed is kept; the camera is not limited.")]
        [FormerlySerializedAs("heavyMeleeTurnClamp")]
        public float heavyMeleeTurnRate = 90f;
        public float heavyMeleeCooldown = 2.0f; // Time between end of recovery and next charge

        [Header("Heavy Melee Physics")]
        [Tooltip("Drag on horizontal speed while charging on the ground.")]
        public float heavyMeleeChargeFriction = 6.0f;
        [Tooltip("Drag on horizontal speed while charging in the air. Zero carries all momentum through the hover.")]
        public float heavyMeleeChargeAirDrag = 0f;
        [Tooltip("How quickly an airborne charge's vertical speed settles to the sink speed, per second. Higher catches a jump or fall sooner.")]
        public float heavyMeleeChargeHoverDamping = 10f;
        [Tooltip("Downward speed an airborne charge settles to, m/s. Zero is a level hover.")]
        public float heavyMeleeChargeSinkSpeed = 0.5f;
        [Tooltip("Speed that movement input alone can reach during melee recovery, m/s. Carried momentum above this is kept but not added to.")]
        public float heavyMeleeMoveSpeed = 7f;
        [Tooltip("Acceleration from movement input during melee recovery, m/s^2. A charge ignores movement input.")]
        [FormerlySerializedAs("airControlAcceleration")]
        public float heavyMeleeSteerAcceleration = 18f;

        [Header("Combat")]
        [Tooltip("How hits are scored: Health (whole points, respawn at zero) or Knockback (percentage and launches).")]
        public CombatConfig combat = new CombatConfig();

        [Header("Experimental abilities")]
        [Tooltip("Abilities being tried out. Each is off unless switched on here.")]
        public ExperimentalAbilityConfig experimental = new ExperimentalAbilityConfig();
        [Tooltip("How strong the buffs from pickups are. How long they last is set on each pickup.")]
        public PickupBuffConfig pickupBuffs = new PickupBuffConfig();

        [Header("Parry")]
        [Tooltip("How long the parry window stays active after pressing parry.")]
        public float parryDuration = 0.35f;
        [Tooltip("Minimum seconds after a parry starts before another parry can start.")]
        public float parryCooldown = 0.35f;

        [Header("Hitboxes & Hurtboxes")]
        public HitboxDefinition heavyMeleeHitbox = new HitboxDefinition {
            id = "gauntlet_heavy",
            shape = ShapeType.Cone,
            radius = 3.0f,
            coneAngle = 0.7f, // ~45 degrees
            offset = new Vector3(0f, 0f, 0.5f),
            damage = 50f,
            hitForce = 15f,
            percent = 12f,
            launchBase = 7f,
            launchScaling = 0.18f,
            launchAngle = 30f
        };

        public HurtboxDefinition playerHurtbox = new HurtboxDefinition {
            id = "player",
            shape = ShapeType.Box,
            size = new Vector3(1.0f, 2.0f, 1.0f),
            offset = new Vector3(0f, 1.0f, 0f)
        };
    }

    public enum ShapeType {
        Box,
        Sphere,
        Cone
    }

    [System.Serializable]
    public struct HitboxDefinition {
        public string id;
        public ShapeType shape;
        public Vector3 size;
        public float radius;
        public Vector3 offset;
        public Vector3 rotationOffset;
        public float damage;
        public float hitForce;
        [Tooltip("Used for Cone shape. 1 = narrow, 0 = 90 deg, -1 = 180 deg")]
        public float coneAngle;
        [Tooltip("Used for Cone shape. Width in metres of the line the cone starts from, across the attacker's facing. 0 = a point.")]
        public float originWidth;

        [Header("Knockback mode")]
        [Tooltip("Percentage this hit adds to the target.")]
        public float percent;
        [Tooltip("Launch speed at zero percent, m/s.")]
        public float launchBase;
        [Tooltip("Launch speed added per point of the target's percentage, m/s.")]
        public float launchScaling;
        [Tooltip("Degrees above level the hit launches at. Melee launches along the attacker's look yaw.")]
        public float launchAngle;
    }

    public enum CombatMode {
        // Hits remove whole health points; at zero the player respawns.
        Health,
        // Hits add a damage percentage and launch the target further the higher it is. Health is
        // not used and never respawns anyone.
        Knockback
    }

    // How hits are scored, and the launch rules that belong to no single hit source. Each hit
    // source's own values are on its HitboxDefinition (melee) or ability config (rocket, slam).
    // Fixed for a session and identical on every peer, like the rest of MovementConfig.
    [System.Serializable]
    public class CombatConfig {
        [Tooltip("Health keeps the original rules. Knockback scores percentage and launches.")]
        public CombatMode mode = CombatMode.Health;
        [Tooltip("Knockback mode: launch speed is divided by this. 1 is the standard weight.")]
        public float weight = 1f;
        [Tooltip("Knockback mode: a parried hit launches its attacker with this share of the launch it would have given.")]
        public float parryReflectMultiplier = 1f;
        [Tooltip("Knockback mode: degrees above level a parried attacker is launched at, away from the parrying player.")]
        public float parryReflectAngle = 30f;
        [Tooltip("Knockback mode: percentage at which the name above a player is fully dark red. Display only.")]
        public float fullHeatPercent = 150f;

        [Header("Hitstun (Knockback mode)")]
        [Tooltip("A launch takes control away for a time that grows with its speed. Off: launches never stun, as before hitstun existed.")]
        public bool hitstunEnabled = true;
        [Tooltip("Launch speed (m/s) below which a launch gives no hitstun.")]
        public float hitstunStartSpeed = 5f;
        [Tooltip("Seconds of hitstun per m/s of launch speed above the start speed.")]
        public float hitstunSecondsPerSpeed = 0.025f;
        [Tooltip("Longest hitstun, seconds.")]
        public float hitstunMaxSeconds = 1.2f;
        [Tooltip("A jump, dash, rocket or melee press this close to the end of hitstun (seconds) is acted on the first tick after it.")]
        public float recoveryBufferSeconds = 0.1f;

        [Header("Hitlag (Knockback mode)")]
        [Tooltip("A hit freezes the player hit (and the puncher) for a moment before the launch flies. Also hides the time the hit takes to reach a joiner. Off: launches fly at once.")]
        public bool hitlagEnabled = true;
        [Tooltip("Hitlag every hit has, seconds.")]
        public float hitlagBaseSeconds = 0.1f;
        [Tooltip("Seconds of hitlag added per m/s of launch speed.")]
        public float hitlagSecondsPerSpeed = 0.003f;
        [Tooltip("Longest hitlag, seconds.")]
        public float hitlagMaxSeconds = 0.25f;
        [Tooltip("The puncher is frozen for this share of the hitlag the player they hit gets. 0: the puncher never freezes. Punches only, not rockets or slams.")]
        public float attackerHitlagShare = 1f;

        public bool IsKnockback => mode == CombatMode.Knockback;
        // Hitstun applies only to Knockback-mode launches. Health mode never has any.
        public bool HitstunActive => IsKnockback && hitstunEnabled;

        public bool HitlagActive => IsKnockback && hitlagEnabled;
    }

    [System.Serializable]
    public struct HurtboxDefinition {
        public string id;
        public ShapeType shape;
        public Vector3 size;
        public float radius;
        public Vector3 offset;
    }
}
