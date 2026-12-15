using UnityEngine;

namespace Fragsurf.Movement {

    public enum MoveType {
        None,
        Walk,
        HeavyMelee
    }

    // Everything the next simulation tick reads. Every value field here is cloned for rollback,
    // sent in the reconcile payload, serialized (WorldMovementSerializer) and traced
    // (TraceMovementState); tests fail when a new field is missing from those.
    public class MoveData {

        public int frame = -1;
        public InputFrame lastInput = InputFrame.Empty();

        ///// Types /////

        public enum MeleeState { None, Charging, Lunging, Recovery }
        // Which attack the melee state machine is running. Slam is experimental.
        public enum MeleeKind { Heavy, Slam }
        // Where the detachable rocket fist is (RocketConfig.detachFist). When detachFist is off
        // this stays Attached and rocketActive alone tracks the shot.
        public enum FistState { Attached, Flying, Landed, Returning, Charging }

        ///// Fields /////

        public MoveType moveType = MoveType.Walk;

        public Transform playerTransform;
        public Transform viewTransform;
        public Vector3 viewTransformDefaultLocalPos;

        public Vector3 origin;
        public Vector3 viewAngles;
        public Vector3 velocity;
        public float surfaceFriction = 1f;
        public float gravityFactor = 1f;
        public float walkFactor = 1f;
        public float verticalAxis = 0f;
        public float horizontalAxis = 0f;
        public bool wishJump = false;
        public bool wishJumpDown = false;
        public int lastConsumedJumpPressFrame = -1;
        public bool crouching = false;
        public bool jumping = false;
        public float crouchLerp = 0f;
        public float renderCrouchLerp = 0f;

        // Stamina & Dash
        // Session configuration remains the base; runtime upgrades are rollback state.
        public float maxStaminaBonus = 0f;
        public float staminaRegenBonus = 0f;
        public float stamina = 3f;
        public float staminaRegenTimer = 0f;
        public float dashTimer = 0f;
        public float currentDashDuration = 0f;
        public float dashCooldownTimer = 0f;
        public bool isDashing = false;
        public bool canAirDash = true;
        public bool wishDash = false;
        public int lastConsumedDashPressFrame = -1;
        public int jumpCount = 0;
        public float jumpTimer = 0f;
        // Remaining late-jump window after walking off ground.
        public float coyoteTimer = 0f;
        // Fixed world direction of the active dash, and whether that dash started airborne
        // (air dashes accelerate; ground dashes hold speed).
        public Vector3 dashDirection = Vector3.zero;
        public bool airDashing = false;
        // Dash-jump: still available in the current ground dash, and remaining extra air control.
        public bool canDashJump = false;
        public float dashJumpAirControlTimer = 0f;

        // Wall jump: last detected wall normal (zero when none) and where it was seen,
        // time since the fatigue clock restarted, and wall jumps since landing.
        public Vector3 wallNormal = Vector3.zero;
        public Vector3 wallSeenOrigin = Vector3.zero;
        public float wallJumpFatigueTime = 10f;
        public int consecutiveWallJumps = 0;

        // Mantle: the active path (start, horizontal direction and distance, the mantle
        // type's height and vertical time, ledge height minus type height), elapsed time, time spent
        // pushing into a ledge, and a jump pressed near the end of the mantle.
        public bool mantling = false;
        public float mantleTime = 0f;
        public float mantlePushTimer = 0f;
        public Vector3 mantleStart = Vector3.zero;
        public Vector3 mantleDirection = Vector3.zero;
        public float mantleDistance = 0f;
        public float mantleHeight = 0f;
        public float mantleOffset = 0f;
        public float mantleVerticalTime = 0f;
        public bool mantleJumpBuffered = false;

        // Sliding
        public bool slideRequested = false;
        public bool sliding = false;
        public bool wasSliding = false;
        public float slideSpeedCurrent = 0f;
        public Vector3 slideDirection = Vector3.forward;
        public float slideDelay = 0f;
        // Remaining dash-slide and start-of-slide friction windows.
        public float dashSlideTimer = 0f;
        public float slideGraceTimer = 0f;

        public float slopeLimit = 45f;

        public float defaultHeight = 2f;
        public float crouchingHeight = 1f;
        public float crouchingSpeed = 10f;

        public bool slidingEnabled = false;

        public bool grounded = false;

        public bool useStepOffset = false;
        public float stepOffset = 0f;

        // Heavy Melee
        public MeleeState meleeState = MeleeState.None;
        public float meleeTimer = 0f;
        public float meleeCooldownTimer = 0f;
        public bool wishMelee = false;
        public float meleeHoldTimer = 0f;
        public bool hasHitTarget = false;
        public bool meleeHitResolved = false;
        public int meleeHitTargetObjectId = 0;
        public int meleeHitResolveTick = -1;
        public bool wishParry = false;
        public bool isParrying = false;
        public float parryTimer = 0f;
        public float parryCooldownTimer = 0f;
        public int lastConsumedParryPressFrame = -1;

        // Experimental abilities (ExperimentalAbilityConfig).
        // The attack in progress, how long its lunge lasts, and the velocity a slam dive started with.
        public MeleeKind meleeKind = MeleeKind.Heavy;
        public float meleeLungeDuration = 0f;
        public Vector3 slamVelocity = Vector3.zero;
        // Jetpack: time left once started, and whether this airtime has used it.
        public float jetpackTimer = 0f;
        public bool jetpackUsed = false;
        // The rocket / detachable fist. It is part of its firer's state, so it is predicted and
        // replayed with them. After the explosion rocketPosition stays where it went off (or where
        // the landed fist rests / returns from when detachFist is on).
        public bool rocketActive = false;
        public FistState fistState = FistState.Attached;
        public Vector3 rocketPosition = Vector3.zero;
        public Vector3 rocketVelocity = Vector3.zero;
        public float rocketTimer = 0f;
        public float rocketCooldownTimer = 0f;
        // 0..1 charge fraction built while holding BTN_ROCKET and carried across flight to the blast.
        public float rocketCharge = 0f;

        // Pickup buffs (PickupBuffs, PickupBuffConfig). Timers are the seconds left and are
        // PickupBuffs.Unlimited when the buff has no time limit. A buff is active above zero.
        public float meleeCooldownBuffTimer = 0f;
        public float shieldPierceTimer = 0f;
        public float parryBuffTimer = 0f;
        // Punches left that go through a parry, and how long they are kept.
        public int parryBreakCharges = 0;
        public float parryBreakTimer = 0f;
        // Hits the shield still absorbs, and how long it is kept.
        public int shieldCharges = 0;
        public float shieldTimer = 0f;
        // Seconds of jetpack thrust left from pickups (JetpackConfig.requiresFuel).
        public float jetpackFuel = 0f;
        // Slams left from pickups (SlamConfig.requiresCharges). One is used when a slam starts.
        public int slamCharges = 0;

        // Hitstun (Knockback mode; SurfCharacter.Hitstun.cs). Ticks of no control left, set only by
        // the host when a launch lands. Presses of InputFrame.HitstunBufferButtons in the last
        // recoveryBufferSeconds of it, acted on the first tick after it ends. Buttons held when
        // hitstun took control (jump, melee, slam), which count as released until they really are.
        public int hitstunTicks = 0;
        public int hitstunBufferedPresses = 0;
        public int hitstunHeldLock = 0;

        // Hitlag (Knockback mode; SurfCharacter.Hitlag.cs). Ticks this player is held still after a
        // hit, set only by the host. pendingLaunch is the launch velocity a victim gets when its
        // hitlag ends (zero for an attacker, who just resumes).
        public int hitlagTicks = 0;
        public Vector3 pendingLaunch = Vector3.zero;

        // Hit brake (SurfCharacter.Melee.cs). A landed punch starts braking its puncher this many
        // ticks after the hit, not at once, so a joiner hears of the hit before their predicted lunge
        // and the host's part ways. When the braked lunge ends, holds them for punchStopHitlag
        // ticks. Set only by the host.
        public int punchStopTicks = 0;
        public int punchStopHitlag = 0;

        // One-frame events for animation/VFX
        public bool dashStartedThisFrame = false;
        public bool doubleJumpedThisFrame = false;
        public bool meleeHitThisFrame = false;
        public bool meleeMinChargeReachedThisFrame = false;
        public bool meleeCooldownReadyThisFrame = false;
        public bool parryStartedThisFrame = false;
        public bool parrySuccessThisFrame = false;
        public bool gotParriedThisFrame = false;
        public bool parryCooldownReadyThisFrame = false;

        ///// Methods /////

        public MoveData Clone() {
            return (MoveData)this.MemberwiseClone();
        }

    }
}
