using FishNet.Object.Prediction;
using UnityEngine;

namespace Fragsurf.Movement {

    internal sealed class NetworkedCharacterPredictionReconcileService {
        private const int SpectatorSnapshotBufferSize = 64;
        private const int SpectatorInterpolationDelayTicks = 2;

        private readonly NetworkedCharacter _owner;
        private readonly AuthoritativeMoveDataSnapshotBuffer _spectatorSnapshots = new AuthoritativeMoveDataSnapshotBuffer();

        private bool _suppressReplay;
        private int _traceReplayPass;

        internal int ReconcilePacketsReceived { get; private set; }

        public NetworkedCharacterPredictionReconcileService(NetworkedCharacter owner) {
            _owner = owner;
        }

        public void RunReplicate(NetworkedCharacterReplicateData replicateData,
                                 ReplicateState state,
                                 float deltaTime,
                                 ref InputFrame lastTickedInput,
                                 ref bool hasLastTickedInput) {
            if (NetcodeTraceRecorder.Recording)
                NetcodeTraceRecorder.Record(_owner, "inputAvailable", unchecked((int)replicateData.GetTick()),
                    input: replicateData.Input, hasInput: replicateData.HasInput,
                    reason: state.ToString(), pass: state.ContainsReplayed() ? _traceReplayPass : 0, payloadEpoch: replicateData.MovementEpoch);
            if (_owner.IsPureClientProxy)
                return;
            if (_suppressReplay && state.ContainsReplayed())
                return;

            RollbackManager rollback = _owner.RollbackManager;
            if (rollback == null)
                return;

            if (replicateData.HasInput && replicateData.MovementEpoch != _owner.MovementEpoch) {
                NetcodeTraceRecorder.Record(_owner, "inputRejected", unchecked((int)replicateData.GetTick()),
                    input: replicateData.Input, reason: "wrong movement epoch");
                // Old-life inputs must not move a respawned owner during replay.
                if (state.ContainsReplayed() || !_owner.IsServerInitialized)
                    return;
                replicateData.HasInput = false;
            }
            int replicateTick = unchecked((int)replicateData.GetTick());
            if (replicateTick < 0)
                return;
            InputFrame previous = _owner.CurrentMoveData != null
                ? _owner.CurrentMoveData.lastInput : InputFrame.Empty();
            if (!previous.IsValid && _owner.CurrentMoveData != null) {
                Vector3 look = _owner.CurrentMoveData.viewAngles;
                previous = InputFrame.Create(0, _owner.ObjectId, 0, 0, 0, 0, look.y, look.x);
            }
            if (!TryResolveInput(replicateData, state, previous, _owner.ObjectId, out InputFrame input)) {
                NetcodeTraceRecorder.Record(_owner, "inputRejected", replicateTick, reason: "invalid tick or entity");
                return;
            }

            if (state.ContainsTicked()) {
                lastTickedInput = input;
                hasLastTickedInput = true;
            }

            NetcodeTraceRecorder.Record(_owner, "preTick", input.frame, _owner.CurrentMoveData, input, true,
                state.ContainsCreated() && replicateData.HasInput ? "created input" : "predicted held input or empty seed",
                pass: state.ContainsReplayed() ? _traceReplayPass : 0, delta: deltaTime);
            rollback.SimulatePredictedTick(input, deltaTime, !state.ContainsReplayed());
            NetcodeTraceRecorder.Record(_owner, "postTick", input.frame, _owner.CurrentMoveData, input, true,
                pass: state.ContainsReplayed() ? _traceReplayPass : 0, delta: deltaTime);
            _owner.ApplySpectatorPresentationYawFromCurrentState();
        }

        internal static bool TryResolveInput(NetworkedCharacterReplicateData data, ReplicateState state,
                                             InputFrame previous, int objectId, out InputFrame input) {
            int tick = unchecked((int)data.GetTick());
            input = InputFrame.Empty();
            if (tick < 0)
                return false;
            // Availability precedes tick stamping: default structs are not input.
            if (state.ContainsCreated() && data.HasInput && data.Input.IsValid) {
                input = data.Input;
                if (input.characterObjectId != objectId)
                    return false;
                input.frame = tick;
                return true;
            }
            // The seed is part of the restored state, not the latest live input.
            input = previous.IsValid && previous.characterObjectId == objectId
                ? previous.PredictForTick(tick) : InputFrame.Empty(tick, objectId);
            return true;
        }

        public NetworkedCharacterReconcileData BuildReconcileData(int frame) {
            MoveData state = _owner.CurrentMoveData;
            _owner.GetAuthoritativeLookAngles(out float yaw, out float pitch);

            NetworkedCharacterReconcileData data = new NetworkedCharacterReconcileData(frame) {
                DefaultHeight = state != null ? state.defaultHeight : 2f,
                CrouchingHeight = state != null ? state.crouchingHeight : 1f,
                CrouchingSpeed = state != null ? state.crouchingSpeed : 10f,
                SlidingEnabled = state != null ? state.slidingEnabled : false,
                UseStepOffset = state != null ? state.useStepOffset : false,
                StepOffset = state != null ? state.stepOffset : 0f,
                MovementEpoch = _owner.MovementEpoch,
                LastInput = state != null ? state.lastInput : InputFrame.Empty(),
                MaxStaminaBonus = state != null ? state.maxStaminaBonus : 0f,
                StaminaRegenBonus = state != null ? state.staminaRegenBonus : 0f,
                Position = _owner.CurrentPosition,
                Velocity = _owner.CurrentVelocity,
                Yaw = yaw,
                Pitch = pitch,
                Stamina = (state != null) ? state.stamina : 0f,
                StaminaRegenTimer = (state != null) ? state.staminaRegenTimer : 0f,
                DashTimer = (state != null) ? state.dashTimer : 0f,
                CurrentDashDuration = (state != null) ? state.currentDashDuration : 0f,
                DashCooldownTimer = (state != null) ? state.dashCooldownTimer : 0f,
                IsDashing = BoolToByte(state != null && state.isDashing),
                CanAirDash = BoolToByte(state == null || state.canAirDash),
                JumpCount = (state != null) ? state.jumpCount : 0,
                JumpTimer = (state != null) ? state.jumpTimer : 0f,
                CoyoteTimer = (state != null) ? state.coyoteTimer : 0f,
                DashDirection = (state != null) ? state.dashDirection : Vector3.zero,
                AirDashing = BoolToByte(state != null && state.airDashing),
                Grounded = BoolToByte(state != null && state.grounded),
                Jumping = BoolToByte(state != null && state.jumping),
                MoveType = (byte)((state != null) ? (int)state.moveType : (int)MoveType.Walk),
                VerticalAxis = (state != null) ? state.verticalAxis : 0f,
                HorizontalAxis = (state != null) ? state.horizontalAxis : 0f,
                SurfaceFriction = (state != null) ? state.surfaceFriction : 0f,
                GravityFactor = (state != null) ? state.gravityFactor : 0f,
                WalkFactor = (state != null) ? state.walkFactor : 0f,
                Crouching = BoolToByte(state != null && state.crouching),
                CrouchLerp = (state != null) ? state.crouchLerp : 0f,
                RenderCrouchLerp = (state != null) ? state.renderCrouchLerp : 0f,
                Sliding = BoolToByte(state != null && state.sliding),
                WasSliding = BoolToByte(state != null && state.wasSliding),
                SlideSpeedCurrent = (state != null) ? state.slideSpeedCurrent : 0f,
                SlideDirection = (state != null) ? state.slideDirection : Vector3.zero,
                SlideDelay = (state != null) ? state.slideDelay : 0f,
                DashSlideTimer = (state != null) ? state.dashSlideTimer : 0f,
                SlideGraceTimer = (state != null) ? state.slideGraceTimer : 0f,
                CanDashJump = BoolToByte(state != null && state.canDashJump),
                DashJumpAirControlTimer = (state != null) ? state.dashJumpAirControlTimer : 0f,
                WallNormal = (state != null) ? state.wallNormal : Vector3.zero,
                WallSeenOrigin = (state != null) ? state.wallSeenOrigin : Vector3.zero,
                WallJumpFatigueTime = (state != null) ? state.wallJumpFatigueTime : 0f,
                ConsecutiveWallJumps = (state != null) ? state.consecutiveWallJumps : 0,
                Mantling = BoolToByte(state != null && state.mantling),
                MantleTime = (state != null) ? state.mantleTime : 0f,
                MantlePushTimer = (state != null) ? state.mantlePushTimer : 0f,
                MantleStart = (state != null) ? state.mantleStart : Vector3.zero,
                MantleDirection = (state != null) ? state.mantleDirection : Vector3.zero,
                MantleDistance = (state != null) ? state.mantleDistance : 0f,
                MantleHeight = (state != null) ? state.mantleHeight : 0f,
                MantleOffset = (state != null) ? state.mantleOffset : 0f,
                MantleVerticalTime = (state != null) ? state.mantleVerticalTime : 0f,
                MantleJumpBuffered = BoolToByte(state != null && state.mantleJumpBuffered),
                DashStartedThisFrame = BoolToByte(state != null && state.dashStartedThisFrame),
                DoubleJumpedThisFrame = BoolToByte(state != null && state.doubleJumpedThisFrame),
                MeleeHitThisFrame = BoolToByte(state != null && state.meleeHitThisFrame),
                MeleeState = (byte)((state != null) ? (int)state.meleeState : (int)MoveData.MeleeState.None),
                MeleeTimer = (state != null) ? state.meleeTimer : 0f,
                MeleeCooldownTimer = (state != null) ? state.meleeCooldownTimer : 0f,
                MeleeHoldTimer = (state != null) ? state.meleeHoldTimer : 0f,
                HasHitTarget = BoolToByte(state != null && state.hasHitTarget),
                MeleeHitResolved = BoolToByte(state != null && state.meleeHitResolved),
                MeleeHitTargetObjectId = (state != null) ? state.meleeHitTargetObjectId : 0,
                MeleeHitResolveTick = (state != null) ? state.meleeHitResolveTick : InputFrame.InvalidFrame,
                IsParrying = BoolToByte(state != null && state.isParrying),
                ParryTimer = (state != null) ? state.parryTimer : 0f,
                ParryCooldownTimer = (state != null) ? state.parryCooldownTimer : 0f,
                ParryStartedThisFrame = BoolToByte(state != null && state.parryStartedThisFrame),
                ParrySuccessThisFrame = BoolToByte(state != null && state.parrySuccessThisFrame),
                LastConsumedParryPressFrame = (state != null) ? state.lastConsumedParryPressFrame : -1,
                LastConsumedJumpPressFrame = (state != null) ? state.lastConsumedJumpPressFrame : -1,
                LastConsumedDashPressFrame = (state != null) ? state.lastConsumedDashPressFrame : -1,
                MeleeKind = (byte)((state != null) ? (int)state.meleeKind : (int)MoveData.MeleeKind.Heavy),
                MeleeLungeDuration = (state != null) ? state.meleeLungeDuration : 0f,
                SlamVelocity = (state != null) ? state.slamVelocity : Vector3.zero,
                JetpackTimer = (state != null) ? state.jetpackTimer : 0f,
                JetpackUsed = BoolToByte(state != null && state.jetpackUsed),
                RocketActive = BoolToByte(state != null && state.rocketActive),
                FistState = (byte)((state != null) ? (int)state.fistState : (int)MoveData.FistState.Attached),
                RocketPosition = (state != null) ? state.rocketPosition : Vector3.zero,
                RocketVelocity = (state != null) ? state.rocketVelocity : Vector3.zero,
                RocketTimer = (state != null) ? state.rocketTimer : 0f,
                RocketCooldownTimer = (state != null) ? state.rocketCooldownTimer : 0f,
                RocketCharge = (state != null) ? state.rocketCharge : 0f,
                MeleeCooldownBuffTimer = (state != null) ? state.meleeCooldownBuffTimer : 0f,
                ShieldPierceTimer = (state != null) ? state.shieldPierceTimer : 0f,
                ParryBuffTimer = (state != null) ? state.parryBuffTimer : 0f,
                ParryBreakCharges = (state != null) ? state.parryBreakCharges : 0,
                ParryBreakTimer = (state != null) ? state.parryBreakTimer : 0f,
                ShieldCharges = (state != null) ? state.shieldCharges : 0,
                ShieldTimer = (state != null) ? state.shieldTimer : 0f,
                JetpackFuel = (state != null) ? state.jetpackFuel : 0f,
                SlamCharges = (state != null) ? state.slamCharges : 0,
                HitstunTicks = (state != null) ? state.hitstunTicks : 0,
                HitstunBufferedPresses = (state != null) ? state.hitstunBufferedPresses : 0,
                HitstunHeldLock = (state != null) ? state.hitstunHeldLock : 0,
                HitlagTicks = (state != null) ? state.hitlagTicks : 0,
                PendingLaunch = (state != null) ? state.pendingLaunch : Vector3.zero,
                PunchStopTicks = (state != null) ? state.punchStopTicks : 0,
                PunchStopHitlag = (state != null) ? state.punchStopHitlag : 0
            };

            NetcodeTraceRecorder.Record(_owner, "snapshotBuilt", frame, state, data.LastInput, true, sourceTick: frame);
            return data;
        }

        public void ApplyReconcile(NetworkedCharacterReconcileData reconcileData, float deltaTime) {
            int traceSourceTick = reconcileData.Frame;
            _traceReplayPass++;
            NetcodeTraceRecorder.Record(_owner, "snapshotArrived", unchecked((int)reconcileData.GetTick()),
                input: reconcileData.LastInput, hasInput: true, sourceTick: traceSourceTick, pass: _traceReplayPass,
                payloadEpoch: reconcileData.MovementEpoch);
            SurfCharacter character = _owner.Character;
            if (character == null)
                return;

            bool newEpoch = reconcileData.MovementEpoch > _owner.MovementEpoch;
            _suppressReplay = !_owner.AcceptMovementEpoch(reconcileData.MovementEpoch);
            if (_suppressReplay) {
                NetcodeTraceRecorder.Record(_owner, "reconcileRejected", reconcileData.Frame, reason: "stale movement epoch", pass: _traceReplayPass);
                return;
            }
            // Frame on the wire is server time. FishNet maps GetTick() into the
            // owning client's local input timeline before invoking reconciliation.
            if (reconcileData.GetTick() != uint.MaxValue)
                reconcileData.Frame = unchecked((int)reconcileData.GetTick());
            if (reconcileData.Frame < 0)
                return;

            ReconcilePacketsReceived++;

            RollbackManager rollback = _owner.RollbackManager;
            MoveData predictedState = null;
            bool hasPredictedState = false;
            if (!_owner.IsPureClientProxy) {
                if (rollback == null)
                    return;

                hasPredictedState = rollback.TryGetPredictedState(reconcileData.Frame, out predictedState);
            }

            MoveData authoritativeState = BuildAuthoritativeMoveData(reconcileData, character, predictedState);
            NetcodeTraceRecorder.Record(_owner, "predictedHistory", reconcileData.Frame, predictedState,
                reason: hasPredictedState ? "history found" : "history unavailable", sourceTick: traceSourceTick, pass: _traceReplayPass);
            NetcodeTraceRecorder.Record(_owner, "authoritativeBaseline", reconcileData.Frame, authoritativeState,
                reconcileData.LastInput, true, sourceTick: traceSourceTick, pass: _traceReplayPass);
            if (newEpoch)
                _owner.OnReconciledSpawn(authoritativeState);

            if (_owner.IsPureClientProxy) {
                _spectatorSnapshots.Store(reconcileData.Frame, authoritativeState);
                UpdateSpectatorPresentation();
                return;
            }

            // FishNet replays after every reconcile, however small the difference,
            // so every reconcile must restore its baseline.
            rollback.RestoreAuthoritativeState(authoritativeState);
            NetcodeTraceRecorder.Record(_owner, "restored", reconcileData.Frame, _owner.CurrentMoveData,
                sourceTick: traceSourceTick, pass: _traceReplayPass);
            character.RefreshRuntimeStateFromMoveData();
            _owner.ApplySpectatorPresentationYawFromCurrentState();
        }

        public void UpdateSpectatorPresentation() {
            if (!_owner.IsPureClientProxy)
                return;

            if (!_spectatorSnapshots.TryGetInterpolatedState(GetSpectatorPresentationFrame(), out MoveData presentationState))
                return;

            _owner.ApplySpectatorPresentationState(presentationState);
            NetcodeTraceRecorder.Record(_owner, "presentation", presentationState.frame, presentationState,
                reason: "proxy authoritative interpolation; not equivalent to owner simulation");
        }

        public void ResetSpectatorPresentationBuffer() {
            _spectatorSnapshots.Clear();
        }

        public void ResetSession() {
            _suppressReplay = false;
            _spectatorSnapshots.Clear();
        }

        private MoveData BuildAuthoritativeMoveData(NetworkedCharacterReconcileData reconcileData,
                                                    SurfCharacter character,
                                                    MoveData predictedState) {
            MoveData state = predictedState != null
                ? predictedState.Clone()
                : CreateAuthoritativeMoveDataShell(character);
            state.frame = reconcileData.Frame;
            state.lastInput = reconcileData.LastInput;
            if (state.lastInput.IsValid)
                state.lastInput.frame = reconcileData.Frame;
            state.defaultHeight = reconcileData.DefaultHeight;
            state.crouchingHeight = reconcileData.CrouchingHeight;
            state.crouchingSpeed = reconcileData.CrouchingSpeed;
            state.slidingEnabled = reconcileData.SlidingEnabled;
            state.useStepOffset = reconcileData.UseStepOffset;
            state.stepOffset = reconcileData.StepOffset;
            state.maxStaminaBonus = reconcileData.MaxStaminaBonus;
            state.staminaRegenBonus = reconcileData.StaminaRegenBonus;
            state.origin = reconcileData.Position;
            state.velocity = reconcileData.Velocity;
            state.viewAngles.y = reconcileData.Yaw;
            state.viewAngles.x = reconcileData.Pitch;
            state.stamina = reconcileData.Stamina;
            state.staminaRegenTimer = reconcileData.StaminaRegenTimer;
            state.dashTimer = reconcileData.DashTimer;
            state.currentDashDuration = reconcileData.CurrentDashDuration;
            state.dashCooldownTimer = reconcileData.DashCooldownTimer;
            state.isDashing = ByteToBool(reconcileData.IsDashing);
            state.canAirDash = ByteToBool(reconcileData.CanAirDash);
            state.jumpCount = reconcileData.JumpCount;
            state.jumpTimer = reconcileData.JumpTimer;
            state.coyoteTimer = reconcileData.CoyoteTimer;
            state.dashDirection = reconcileData.DashDirection;
            state.airDashing = ByteToBool(reconcileData.AirDashing);
            state.grounded = ByteToBool(reconcileData.Grounded);
            state.jumping = ByteToBool(reconcileData.Jumping);
            state.moveType = (MoveType)Mathf.Clamp(reconcileData.MoveType, (byte)MoveType.None, (byte)MoveType.HeavyMelee);
            state.verticalAxis = reconcileData.VerticalAxis;
            state.horizontalAxis = reconcileData.HorizontalAxis;
            state.surfaceFriction = reconcileData.SurfaceFriction;
            state.gravityFactor = reconcileData.GravityFactor;
            state.walkFactor = reconcileData.WalkFactor;
            state.crouching = ByteToBool(reconcileData.Crouching);
            state.crouchLerp = reconcileData.CrouchLerp;
            state.renderCrouchLerp = reconcileData.RenderCrouchLerp;
            state.sliding = ByteToBool(reconcileData.Sliding);
            state.wasSliding = ByteToBool(reconcileData.WasSliding);
            state.slideSpeedCurrent = reconcileData.SlideSpeedCurrent;
            state.slideDirection = reconcileData.SlideDirection;
            state.slideDelay = reconcileData.SlideDelay;
            state.dashSlideTimer = reconcileData.DashSlideTimer;
            state.slideGraceTimer = reconcileData.SlideGraceTimer;
            state.canDashJump = ByteToBool(reconcileData.CanDashJump);
            state.dashJumpAirControlTimer = reconcileData.DashJumpAirControlTimer;
            state.wallNormal = reconcileData.WallNormal;
            state.wallSeenOrigin = reconcileData.WallSeenOrigin;
            state.wallJumpFatigueTime = reconcileData.WallJumpFatigueTime;
            state.consecutiveWallJumps = reconcileData.ConsecutiveWallJumps;
            state.mantling = ByteToBool(reconcileData.Mantling);
            state.mantleTime = reconcileData.MantleTime;
            state.mantlePushTimer = reconcileData.MantlePushTimer;
            state.mantleStart = reconcileData.MantleStart;
            state.mantleDirection = reconcileData.MantleDirection;
            state.mantleDistance = reconcileData.MantleDistance;
            state.mantleHeight = reconcileData.MantleHeight;
            state.mantleOffset = reconcileData.MantleOffset;
            state.mantleVerticalTime = reconcileData.MantleVerticalTime;
            state.mantleJumpBuffered = ByteToBool(reconcileData.MantleJumpBuffered);
            state.dashStartedThisFrame = ByteToBool(reconcileData.DashStartedThisFrame);
            state.doubleJumpedThisFrame = ByteToBool(reconcileData.DoubleJumpedThisFrame);
            state.meleeHitThisFrame = ByteToBool(reconcileData.MeleeHitThisFrame);
            state.meleeState = (MoveData.MeleeState)Mathf.Clamp(reconcileData.MeleeState,
                                                                (byte)MoveData.MeleeState.None,
                                                                (byte)MoveData.MeleeState.Recovery);
            state.meleeTimer = reconcileData.MeleeTimer;
            state.meleeCooldownTimer = reconcileData.MeleeCooldownTimer;
            state.meleeHoldTimer = reconcileData.MeleeHoldTimer;
            state.hasHitTarget = ByteToBool(reconcileData.HasHitTarget);
            state.meleeHitResolved = ByteToBool(reconcileData.MeleeHitResolved);
            state.meleeHitTargetObjectId = reconcileData.MeleeHitTargetObjectId;
            state.meleeHitResolveTick = reconcileData.MeleeHitResolveTick;
            state.isParrying = ByteToBool(reconcileData.IsParrying);
            state.wishParry = false;
            state.parryTimer = reconcileData.ParryTimer;
            state.parryCooldownTimer = reconcileData.ParryCooldownTimer;
            state.parryStartedThisFrame = ByteToBool(reconcileData.ParryStartedThisFrame);
            state.parrySuccessThisFrame = ByteToBool(reconcileData.ParrySuccessThisFrame);
            state.lastConsumedParryPressFrame = reconcileData.LastConsumedParryPressFrame;
            state.lastConsumedJumpPressFrame = reconcileData.LastConsumedJumpPressFrame;
            state.lastConsumedDashPressFrame = reconcileData.LastConsumedDashPressFrame;
            state.meleeKind = (MoveData.MeleeKind)Mathf.Clamp(reconcileData.MeleeKind, (byte)MoveData.MeleeKind.Heavy, (byte)MoveData.MeleeKind.Slam);
            state.meleeLungeDuration = reconcileData.MeleeLungeDuration;
            state.slamVelocity = reconcileData.SlamVelocity;
            state.jetpackTimer = reconcileData.JetpackTimer;
            state.jetpackUsed = ByteToBool(reconcileData.JetpackUsed);
            state.rocketActive = ByteToBool(reconcileData.RocketActive);
            state.fistState = (MoveData.FistState)Mathf.Clamp(reconcileData.FistState, (byte)MoveData.FistState.Attached, (byte)MoveData.FistState.Charging);
            state.rocketPosition = reconcileData.RocketPosition;
            state.rocketVelocity = reconcileData.RocketVelocity;
            state.rocketTimer = reconcileData.RocketTimer;
            state.rocketCooldownTimer = reconcileData.RocketCooldownTimer;
            state.rocketCharge = reconcileData.RocketCharge;
            state.meleeCooldownBuffTimer = reconcileData.MeleeCooldownBuffTimer;
            state.shieldPierceTimer = reconcileData.ShieldPierceTimer;
            state.parryBuffTimer = reconcileData.ParryBuffTimer;
            state.parryBreakCharges = reconcileData.ParryBreakCharges;
            state.parryBreakTimer = reconcileData.ParryBreakTimer;
            state.shieldCharges = reconcileData.ShieldCharges;
            state.shieldTimer = reconcileData.ShieldTimer;
            state.jetpackFuel = reconcileData.JetpackFuel;
            state.slamCharges = reconcileData.SlamCharges;
            state.hitstunTicks = reconcileData.HitstunTicks;
            state.hitstunBufferedPresses = reconcileData.HitstunBufferedPresses;
            state.hitstunHeldLock = reconcileData.HitstunHeldLock;
            state.hitlagTicks = reconcileData.HitlagTicks;
            state.pendingLaunch = reconcileData.PendingLaunch;
            state.punchStopTicks = reconcileData.PunchStopTicks;
            state.punchStopHitlag = reconcileData.PunchStopHitlag;

            return state;
        }

        private static MoveData CreateAuthoritativeMoveDataShell(SurfCharacter character) {
            MoveData template = character != null ? character.moveData : null;
            return new MoveData {
                playerTransform = template != null ? template.playerTransform : (character != null ? character.transform : null),
                viewTransform = template != null ? template.viewTransform : (character != null ? character.viewTransform : null),
                viewTransformDefaultLocalPos = template != null
                    ? template.viewTransformDefaultLocalPos
                    : (character != null && character.viewTransform != null ? character.viewTransform.localPosition : Vector3.zero),
                slopeLimit = template != null ? template.slopeLimit : (character != null && character.movementConfig != null ? character.movementConfig.slopeLimit : 45f),
                defaultHeight = template != null ? template.defaultHeight : 2f,
                crouchingHeight = template != null ? template.crouchingHeight : (character != null ? character.crouchingHeightMultiplier : 1f),
                crouchingSpeed = template != null ? template.crouchingSpeed : (character != null ? character.crouchingSpeed : 10f),
                slidingEnabled = template != null ? template.slidingEnabled : character != null && character.slidingEnabled,
                useStepOffset = template != null ? template.useStepOffset : character != null && character.useStepOffset,
                stepOffset = template != null ? template.stepOffset : (character != null ? character.stepOffset : 0f)
            };
        }

        private static byte BoolToByte(bool value) {
            return (byte)(value ? 1 : 0);
        }

        private static bool ByteToBool(byte value) {
            return value != 0;
        }

        private float GetSpectatorPresentationFrame() {
            if (_owner.NetworkTimeManager == null)
                return _spectatorSnapshots.LatestFrame;

            float tickPercent = Mathf.Clamp01((float)_owner.NetworkTimeManager.GetTickPercentAsDouble());
            return (float)_owner.NetworkTimeManager.Tick - SpectatorInterpolationDelayTicks + tickPercent;
        }

        private sealed class AuthoritativeMoveDataSnapshotBuffer {
            private readonly MoveData[] _states = new MoveData[SpectatorSnapshotBufferSize];
            private readonly int[] _frames = new int[SpectatorSnapshotBufferSize];

            public int LatestFrame { get; private set; } = InputFrame.InvalidFrame;

            public AuthoritativeMoveDataSnapshotBuffer() {
                Clear();
            }

            public void Clear() {
                for (int i = 0; i < SpectatorSnapshotBufferSize; i++) {
                    _states[i] = null;
                    _frames[i] = InputFrame.InvalidFrame;
                }

                LatestFrame = InputFrame.InvalidFrame;
            }

            public void Store(int frame, MoveData state) {
                if (state == null || frame == InputFrame.InvalidFrame)
                    return;

                int slot = FrameToSlot(frame);
                _states[slot] = state.Clone();
                _frames[slot] = frame;

                if (LatestFrame == InputFrame.InvalidFrame || frame > LatestFrame)
                    LatestFrame = frame;
            }

            public bool TryGetInterpolatedState(float targetFrame, out MoveData state) {
                state = null;

                int beforeFrame = InputFrame.InvalidFrame;
                int afterFrame = InputFrame.InvalidFrame;
                MoveData beforeState = null;
                MoveData afterState = null;

                for (int i = 0; i < SpectatorSnapshotBufferSize; i++) {
                    MoveData candidate = _states[i];
                    int frame = _frames[i];
                    if (candidate == null || frame == InputFrame.InvalidFrame)
                        continue;

                    if (frame <= targetFrame && (beforeFrame == InputFrame.InvalidFrame || frame > beforeFrame)) {
                        beforeFrame = frame;
                        beforeState = candidate;
                    }

                    if (frame >= targetFrame && (afterFrame == InputFrame.InvalidFrame || frame < afterFrame)) {
                        afterFrame = frame;
                        afterState = candidate;
                    }
                }

                if (beforeState != null && afterState != null) {
                    if (beforeFrame == afterFrame) {
                        state = beforeState.Clone();
                        return true;
                    }

                    float span = Mathf.Max(1f, afterFrame - beforeFrame);
                    float t = Mathf.Clamp01((targetFrame - beforeFrame) / span);
                    state = Interpolate(beforeState, afterState, t);
                    return true;
                }

                if (beforeState != null) {
                    state = beforeState.Clone();
                    return true;
                }

                if (afterState != null) {
                    state = afterState.Clone();
                    return true;
                }

                return false;
            }

            private static MoveData Interpolate(MoveData from, MoveData to, float t) {
                MoveData state = from.Clone();
                state.origin = Vector3.Lerp(from.origin, to.origin, t);
                state.velocity = Vector3.Lerp(from.velocity, to.velocity, t);
                state.viewAngles = new Vector3(Mathf.LerpAngle(from.viewAngles.x, to.viewAngles.x, t),
                                               Mathf.LerpAngle(from.viewAngles.y, to.viewAngles.y, t),
                                               Mathf.LerpAngle(from.viewAngles.z, to.viewAngles.z, t));
                state.verticalAxis = Mathf.Lerp(from.verticalAxis, to.verticalAxis, t);
                state.horizontalAxis = Mathf.Lerp(from.horizontalAxis, to.horizontalAxis, t);
                state.stamina = Mathf.Lerp(from.stamina, to.stamina, t);
                state.staminaRegenTimer = Mathf.Lerp(from.staminaRegenTimer, to.staminaRegenTimer, t);
                state.dashTimer = Mathf.Lerp(from.dashTimer, to.dashTimer, t);
                state.currentDashDuration = Mathf.Lerp(from.currentDashDuration, to.currentDashDuration, t);
                state.dashCooldownTimer = Mathf.Lerp(from.dashCooldownTimer, to.dashCooldownTimer, t);
                state.jumpTimer = Mathf.Lerp(from.jumpTimer, to.jumpTimer, t);
                state.surfaceFriction = Mathf.Lerp(from.surfaceFriction, to.surfaceFriction, t);
                state.gravityFactor = Mathf.Lerp(from.gravityFactor, to.gravityFactor, t);
                state.walkFactor = Mathf.Lerp(from.walkFactor, to.walkFactor, t);
                state.crouchLerp = Mathf.Lerp(from.crouchLerp, to.crouchLerp, t);
                state.renderCrouchLerp = Mathf.Lerp(from.renderCrouchLerp, to.renderCrouchLerp, t);
                state.slideSpeedCurrent = Mathf.Lerp(from.slideSpeedCurrent, to.slideSpeedCurrent, t);
                state.slideDirection = Vector3.Lerp(from.slideDirection, to.slideDirection, t);
                state.slideDelay = Mathf.Lerp(from.slideDelay, to.slideDelay, t);
                state.dashSlideTimer = Mathf.Lerp(from.dashSlideTimer, to.dashSlideTimer, t);
                state.slideGraceTimer = Mathf.Lerp(from.slideGraceTimer, to.slideGraceTimer, t);
                state.dashJumpAirControlTimer = Mathf.Lerp(from.dashJumpAirControlTimer, to.dashJumpAirControlTimer, t);
                state.wallJumpFatigueTime = Mathf.Lerp(from.wallJumpFatigueTime, to.wallJumpFatigueTime, t);
                state.mantleTime = Mathf.Lerp(from.mantleTime, to.mantleTime, t);
                state.mantlePushTimer = Mathf.Lerp(from.mantlePushTimer, to.mantlePushTimer, t);
                state.meleeTimer = Mathf.Lerp(from.meleeTimer, to.meleeTimer, t);
                state.meleeCooldownTimer = Mathf.Lerp(from.meleeCooldownTimer, to.meleeCooldownTimer, t);
                state.meleeHoldTimer = Mathf.Lerp(from.meleeHoldTimer, to.meleeHoldTimer, t);
                state.parryTimer = Mathf.Lerp(from.parryTimer, to.parryTimer, t);
                state.parryCooldownTimer = Mathf.Lerp(from.parryCooldownTimer, to.parryCooldownTimer, t);
                bool rocketInWorldFrom = from.rocketActive || (from.fistState != MoveData.FistState.Attached && from.fistState != MoveData.FistState.Charging);
                bool rocketInWorldTo = to.rocketActive || (to.fistState != MoveData.FistState.Attached && to.fistState != MoveData.FistState.Charging);
                if (rocketInWorldFrom && rocketInWorldTo)
                    state.rocketPosition = Vector3.Lerp(from.rocketPosition, to.rocketPosition, t);
                if (from.fistState == MoveData.FistState.Charging && to.fistState == MoveData.FistState.Charging)
                    state.rocketCharge = Mathf.Lerp(from.rocketCharge, to.rocketCharge, t);
                return state;
            }

            private static int FrameToSlot(int frame) {
                int slot = frame % SpectatorSnapshotBufferSize;
                return (slot < 0) ? slot + SpectatorSnapshotBufferSize : slot;
            }
        }
    }
}
