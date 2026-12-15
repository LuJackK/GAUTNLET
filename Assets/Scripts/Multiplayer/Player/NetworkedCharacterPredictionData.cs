using FishNet.Object.Prediction;

namespace Fragsurf.Movement {

    internal struct NetworkedCharacterReplicateData : IReplicateData {
        public InputFrame Input;
        public bool HasInput;
        public uint MovementEpoch;
        private uint _tick;

        public NetworkedCharacterReplicateData(InputFrame input, uint movementEpoch = 0) {
            Input = input;
            HasInput = input.IsValid;
            MovementEpoch = movementEpoch;
            _tick = 0;
        }

        public uint GetTick() => _tick;
        public void SetTick(uint value) => _tick = value;
        public void Dispose() { }
    }

    internal struct NetworkedCharacterReconcileData : IReconcileData {
        public int Frame;
        public uint MovementEpoch;
        public InputFrame LastInput;
        public float DefaultHeight;
        public float CrouchingHeight;
        public float CrouchingSpeed;
        public bool SlidingEnabled;
        public bool UseStepOffset;
        public float StepOffset;
        public float MaxStaminaBonus;
        public float StaminaRegenBonus;
        public UnityEngine.Vector3 Position;
        public UnityEngine.Vector3 Velocity;
        public float Yaw;
        public float Pitch;
        public float Stamina;
        public float StaminaRegenTimer;
        public float DashTimer;
        public float CurrentDashDuration;
        public float DashCooldownTimer;
        public byte IsDashing;
        public byte CanAirDash;
        public int JumpCount;
        public float JumpTimer;
        public float CoyoteTimer;
        public UnityEngine.Vector3 DashDirection;
        public byte AirDashing;
        public byte Grounded;
        public byte Jumping;
        public byte MoveType;
        public float VerticalAxis;
        public float HorizontalAxis;
        public float SurfaceFriction;
        public float GravityFactor;
        public float WalkFactor;
        public byte Crouching;
        public float CrouchLerp;
        public float RenderCrouchLerp;
        public byte Sliding;
        public byte WasSliding;
        public float SlideSpeedCurrent;
        public UnityEngine.Vector3 SlideDirection;
        public float SlideDelay;
        public float DashSlideTimer;
        public float SlideGraceTimer;
        public byte CanDashJump;
        public float DashJumpAirControlTimer;
        public UnityEngine.Vector3 WallNormal;
        public UnityEngine.Vector3 WallSeenOrigin;
        public float WallJumpFatigueTime;
        public int ConsecutiveWallJumps;
        public byte Mantling;
        public float MantleTime;
        public float MantlePushTimer;
        public UnityEngine.Vector3 MantleStart;
        public UnityEngine.Vector3 MantleDirection;
        public float MantleDistance;
        public float MantleHeight;
        public float MantleOffset;
        public float MantleVerticalTime;
        public byte MantleJumpBuffered;
        public byte DashStartedThisFrame;
        public byte DoubleJumpedThisFrame;
        public byte MeleeHitThisFrame;
        public byte MeleeState;
        public float MeleeTimer;
        public float MeleeCooldownTimer;
        public float MeleeHoldTimer;
        public byte HasHitTarget;
        public byte MeleeHitResolved;
        public int MeleeHitTargetObjectId;
        public int MeleeHitResolveTick;
        public byte IsParrying;
        public float ParryTimer;
        public float ParryCooldownTimer;
        public byte ParryStartedThisFrame;
        public byte ParrySuccessThisFrame;
        public int LastConsumedParryPressFrame;
        public int LastConsumedJumpPressFrame;
        public int LastConsumedDashPressFrame;
        // Experimental abilities.
        public byte MeleeKind;
        public float MeleeLungeDuration;
        public UnityEngine.Vector3 SlamVelocity;
        public float JetpackTimer;
        public byte JetpackUsed;
        public byte RocketActive;
        public byte FistState;
        public UnityEngine.Vector3 RocketPosition;
        public UnityEngine.Vector3 RocketVelocity;
        public float RocketTimer;
        public float RocketCooldownTimer;
        public float RocketCharge;
        // Pickup buffs.
        public float MeleeCooldownBuffTimer;
        public float ShieldPierceTimer;
        public float ParryBuffTimer;
        public int ParryBreakCharges;
        public float ParryBreakTimer;
        public int ShieldCharges;
        public float ShieldTimer;
        public float JetpackFuel;
        public int SlamCharges;
        // Hitstun (Knockback mode).
        public int HitstunTicks;
        public int HitstunBufferedPresses;
        public int HitstunHeldLock;
        // Hitlag (Knockback mode).
        public int HitlagTicks;
        public UnityEngine.Vector3 PendingLaunch;
        public int PunchStopTicks;
        public int PunchStopHitlag;
        private uint _tick;

        public NetworkedCharacterReconcileData(int frame) {
            this = default;
            Frame = frame;
            LastInput = InputFrame.Empty();
            DefaultHeight = 2f;
            CrouchingHeight = 1f;
            CrouchingSpeed = 10f;
            MeleeHitResolveTick = -1;
            LastConsumedParryPressFrame = -1;
            LastConsumedJumpPressFrame = -1;
            LastConsumedDashPressFrame = -1;
            // FishNet supplies the owner-local/server tick on receipt. Direct
            // offline tests can use Frame until that transport tick is supplied.
            _tick = uint.MaxValue;
        }

        public uint GetTick() => _tick;
        public void SetTick(uint value) => _tick = value;
        public void Dispose() { }
    }
}
