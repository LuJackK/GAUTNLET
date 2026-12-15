using System;
using FishNet.Serializing;
using Fragsurf.Movement;
using UnityEngine;

namespace GAUNTLET.Rollback {
    // Explicit wire contract. The manifest test rejects newly added MoveData
    // fields until they are included here or deliberately classified as bindings.
    public static class WorldMovementSerializer {
        public const ushort Version = 11;
        public static readonly string[] Fields = {
            "frame",
            "lastInput",
            "moveType",
            "viewTransformDefaultLocalPos",
            "origin",
            "viewAngles",
            "velocity",
            "surfaceFriction",
            "gravityFactor",
            "walkFactor",
            "verticalAxis",
            "horizontalAxis",
            "wishJump",
            "wishJumpDown",
            "lastConsumedJumpPressFrame",
            "crouching",
            "jumping",
            "crouchLerp",
            "renderCrouchLerp",
            "maxStaminaBonus",
            "staminaRegenBonus",
            "stamina",
            "staminaRegenTimer",
            "dashTimer",
            "currentDashDuration",
            "dashCooldownTimer",
            "isDashing",
            "canAirDash",
            "wishDash",
            "lastConsumedDashPressFrame",
            "jumpCount",
            "jumpTimer",
            "coyoteTimer",
            "dashDirection",
            "airDashing",
            "slideRequested",
            "sliding",
            "wasSliding",
            "slideSpeedCurrent",
            "slideDirection",
            "slideDelay",
            "dashSlideTimer",
            "slideGraceTimer",
            "canDashJump",
            "dashJumpAirControlTimer",
            "wallNormal",
            "wallSeenOrigin",
            "wallJumpFatigueTime",
            "consecutiveWallJumps",
            "mantling",
            "mantleTime",
            "mantlePushTimer",
            "mantleStart",
            "mantleDirection",
            "mantleDistance",
            "mantleHeight",
            "mantleOffset",
            "mantleVerticalTime",
            "mantleJumpBuffered",
            "slopeLimit",
            "defaultHeight",
            "crouchingHeight",
            "crouchingSpeed",
            "slidingEnabled",
            "grounded",
            "useStepOffset",
            "stepOffset",
            "meleeState",
            "meleeTimer",
            "meleeCooldownTimer",
            "wishMelee",
            "meleeHoldTimer",
            "hasHitTarget",
            "meleeHitResolved",
            "meleeHitTargetObjectId",
            "meleeHitResolveTick",
            "wishParry",
            "isParrying",
            "parryTimer",
            "parryCooldownTimer",
            "lastConsumedParryPressFrame",
            "meleeKind",
            "meleeLungeDuration",
            "slamVelocity",
            "jetpackTimer",
            "jetpackUsed",
            "rocketActive",
            "fistState",
            "rocketPosition",
            "rocketVelocity",
            "rocketTimer",
            "rocketCooldownTimer",
            "rocketCharge",
            "meleeCooldownBuffTimer",
            "shieldPierceTimer",
            "parryBuffTimer",
            "parryBreakCharges",
            "parryBreakTimer",
            "shieldCharges",
            "shieldTimer",
            "jetpackFuel",
            "slamCharges",
            "hitstunTicks",
            "hitstunBufferedPresses",
            "hitstunHeldLock",
            "hitlagTicks",
            "pendingLaunch",
            "punchStopTicks",
            "punchStopHitlag",
            "dashStartedThisFrame",
            "doubleJumpedThisFrame",
            "meleeHitThisFrame",
            "meleeMinChargeReachedThisFrame",
            "meleeCooldownReadyThisFrame",
            "parryStartedThisFrame",
            "parrySuccessThisFrame",
            "gotParriedThisFrame",
            "parryCooldownReadyThisFrame",
        };

        public static void WriteWorldMovement(this Writer writer, MoveData value) {
            writer.WriteBoolean(value != null);
            if (value == null) return;
            writer.WriteUInt16(Version);
            writer.Write(value.frame);
            writer.Write(value.lastInput);
            writer.Write(value.moveType);
            writer.Write(value.viewTransformDefaultLocalPos);
            writer.Write(value.origin);
            writer.Write(value.viewAngles);
            writer.Write(value.velocity);
            writer.Write(value.surfaceFriction);
            writer.Write(value.gravityFactor);
            writer.Write(value.walkFactor);
            writer.Write(value.verticalAxis);
            writer.Write(value.horizontalAxis);
            writer.Write(value.wishJump);
            writer.Write(value.wishJumpDown);
            writer.Write(value.lastConsumedJumpPressFrame);
            writer.Write(value.crouching);
            writer.Write(value.jumping);
            writer.Write(value.crouchLerp);
            writer.Write(value.renderCrouchLerp);
            writer.Write(value.maxStaminaBonus);
            writer.Write(value.staminaRegenBonus);
            writer.Write(value.stamina);
            writer.Write(value.staminaRegenTimer);
            writer.Write(value.dashTimer);
            writer.Write(value.currentDashDuration);
            writer.Write(value.dashCooldownTimer);
            writer.Write(value.isDashing);
            writer.Write(value.canAirDash);
            writer.Write(value.wishDash);
            writer.Write(value.lastConsumedDashPressFrame);
            writer.Write(value.jumpCount);
            writer.Write(value.jumpTimer);
            writer.Write(value.coyoteTimer);
            writer.Write(value.dashDirection);
            writer.Write(value.airDashing);
            writer.Write(value.slideRequested);
            writer.Write(value.sliding);
            writer.Write(value.wasSliding);
            writer.Write(value.slideSpeedCurrent);
            writer.Write(value.slideDirection);
            writer.Write(value.slideDelay);
            writer.Write(value.dashSlideTimer);
            writer.Write(value.slideGraceTimer);
            writer.Write(value.canDashJump);
            writer.Write(value.dashJumpAirControlTimer);
            writer.Write(value.wallNormal);
            writer.Write(value.wallSeenOrigin);
            writer.Write(value.wallJumpFatigueTime);
            writer.Write(value.consecutiveWallJumps);
            writer.Write(value.mantling);
            writer.Write(value.mantleTime);
            writer.Write(value.mantlePushTimer);
            writer.Write(value.mantleStart);
            writer.Write(value.mantleDirection);
            writer.Write(value.mantleDistance);
            writer.Write(value.mantleHeight);
            writer.Write(value.mantleOffset);
            writer.Write(value.mantleVerticalTime);
            writer.Write(value.mantleJumpBuffered);
            writer.Write(value.slopeLimit);
            writer.Write(value.defaultHeight);
            writer.Write(value.crouchingHeight);
            writer.Write(value.crouchingSpeed);
            writer.Write(value.slidingEnabled);
            writer.Write(value.grounded);
            writer.Write(value.useStepOffset);
            writer.Write(value.stepOffset);
            writer.Write(value.meleeState);
            writer.Write(value.meleeTimer);
            writer.Write(value.meleeCooldownTimer);
            writer.Write(value.wishMelee);
            writer.Write(value.meleeHoldTimer);
            writer.Write(value.hasHitTarget);
            writer.Write(value.meleeHitResolved);
            writer.Write(value.meleeHitTargetObjectId);
            writer.Write(value.meleeHitResolveTick);
            writer.Write(value.wishParry);
            writer.Write(value.isParrying);
            writer.Write(value.parryTimer);
            writer.Write(value.parryCooldownTimer);
            writer.Write(value.lastConsumedParryPressFrame);
            writer.Write((int)value.meleeKind);
            writer.Write(value.meleeLungeDuration);
            writer.Write(value.slamVelocity);
            writer.Write(value.jetpackTimer);
            writer.Write(value.jetpackUsed);
            writer.Write(value.rocketActive);
            writer.Write((int)value.fistState);
            writer.Write(value.rocketPosition);
            writer.Write(value.rocketVelocity);
            writer.Write(value.rocketTimer);
            writer.Write(value.rocketCooldownTimer);
            writer.Write(value.rocketCharge);
            writer.Write(value.meleeCooldownBuffTimer);
            writer.Write(value.shieldPierceTimer);
            writer.Write(value.parryBuffTimer);
            writer.Write(value.parryBreakCharges);
            writer.Write(value.parryBreakTimer);
            writer.Write(value.shieldCharges);
            writer.Write(value.shieldTimer);
            writer.Write(value.jetpackFuel);
            writer.Write(value.slamCharges);
            writer.Write(value.hitstunTicks);
            writer.Write(value.hitstunBufferedPresses);
            writer.Write(value.hitstunHeldLock);
            writer.Write(value.hitlagTicks);
            writer.Write(value.pendingLaunch);
            writer.Write(value.punchStopTicks);
            writer.Write(value.punchStopHitlag);
            writer.Write(value.dashStartedThisFrame);
            writer.Write(value.doubleJumpedThisFrame);
            writer.Write(value.meleeHitThisFrame);
            writer.Write(value.meleeMinChargeReachedThisFrame);
            writer.Write(value.meleeCooldownReadyThisFrame);
            writer.Write(value.parryStartedThisFrame);
            writer.Write(value.parrySuccessThisFrame);
            writer.Write(value.gotParriedThisFrame);
            writer.Write(value.parryCooldownReadyThisFrame);
        }

        public static MoveData ReadWorldMovement(this Reader reader) {
            if (!reader.ReadBoolean()) return null;
            ushort version = reader.ReadUInt16();
            if (version != Version) throw new InvalidOperationException($"Unsupported movement snapshot version {version}.");
            return new MoveData {
                frame = reader.Read<int>(),
                lastInput = reader.Read<InputFrame>(),
                moveType = reader.Read<MoveType>(),
                viewTransformDefaultLocalPos = reader.Read<Vector3>(),
                origin = reader.Read<Vector3>(),
                viewAngles = reader.Read<Vector3>(),
                velocity = reader.Read<Vector3>(),
                surfaceFriction = reader.Read<float>(),
                gravityFactor = reader.Read<float>(),
                walkFactor = reader.Read<float>(),
                verticalAxis = reader.Read<float>(),
                horizontalAxis = reader.Read<float>(),
                wishJump = reader.Read<bool>(),
                wishJumpDown = reader.Read<bool>(),
                lastConsumedJumpPressFrame = reader.Read<int>(),
                crouching = reader.Read<bool>(),
                jumping = reader.Read<bool>(),
                crouchLerp = reader.Read<float>(),
                renderCrouchLerp = reader.Read<float>(),
                maxStaminaBonus = reader.Read<float>(),
                staminaRegenBonus = reader.Read<float>(),
                stamina = reader.Read<float>(),
                staminaRegenTimer = reader.Read<float>(),
                dashTimer = reader.Read<float>(),
                currentDashDuration = reader.Read<float>(),
                dashCooldownTimer = reader.Read<float>(),
                isDashing = reader.Read<bool>(),
                canAirDash = reader.Read<bool>(),
                wishDash = reader.Read<bool>(),
                lastConsumedDashPressFrame = reader.Read<int>(),
                jumpCount = reader.Read<int>(),
                jumpTimer = reader.Read<float>(),
                coyoteTimer = reader.Read<float>(),
                dashDirection = reader.Read<Vector3>(),
                airDashing = reader.Read<bool>(),
                slideRequested = reader.Read<bool>(),
                sliding = reader.Read<bool>(),
                wasSliding = reader.Read<bool>(),
                slideSpeedCurrent = reader.Read<float>(),
                slideDirection = reader.Read<Vector3>(),
                slideDelay = reader.Read<float>(),
                dashSlideTimer = reader.Read<float>(),
                slideGraceTimer = reader.Read<float>(),
                canDashJump = reader.Read<bool>(),
                dashJumpAirControlTimer = reader.Read<float>(),
                wallNormal = reader.Read<Vector3>(),
                wallSeenOrigin = reader.Read<Vector3>(),
                wallJumpFatigueTime = reader.Read<float>(),
                consecutiveWallJumps = reader.Read<int>(),
                mantling = reader.Read<bool>(),
                mantleTime = reader.Read<float>(),
                mantlePushTimer = reader.Read<float>(),
                mantleStart = reader.Read<Vector3>(),
                mantleDirection = reader.Read<Vector3>(),
                mantleDistance = reader.Read<float>(),
                mantleHeight = reader.Read<float>(),
                mantleOffset = reader.Read<float>(),
                mantleVerticalTime = reader.Read<float>(),
                mantleJumpBuffered = reader.Read<bool>(),
                slopeLimit = reader.Read<float>(),
                defaultHeight = reader.Read<float>(),
                crouchingHeight = reader.Read<float>(),
                crouchingSpeed = reader.Read<float>(),
                slidingEnabled = reader.Read<bool>(),
                grounded = reader.Read<bool>(),
                useStepOffset = reader.Read<bool>(),
                stepOffset = reader.Read<float>(),
                meleeState = reader.Read<MoveData.MeleeState>(),
                meleeTimer = reader.Read<float>(),
                meleeCooldownTimer = reader.Read<float>(),
                wishMelee = reader.Read<bool>(),
                meleeHoldTimer = reader.Read<float>(),
                hasHitTarget = reader.Read<bool>(),
                meleeHitResolved = reader.Read<bool>(),
                meleeHitTargetObjectId = reader.Read<int>(),
                meleeHitResolveTick = reader.Read<int>(),
                wishParry = reader.Read<bool>(),
                isParrying = reader.Read<bool>(),
                parryTimer = reader.Read<float>(),
                parryCooldownTimer = reader.Read<float>(),
                lastConsumedParryPressFrame = reader.Read<int>(),
                meleeKind = (MoveData.MeleeKind)reader.Read<int>(),
                meleeLungeDuration = reader.Read<float>(),
                slamVelocity = reader.Read<Vector3>(),
                jetpackTimer = reader.Read<float>(),
                jetpackUsed = reader.Read<bool>(),
                rocketActive = reader.Read<bool>(),
                fistState = (MoveData.FistState)reader.Read<int>(),
                rocketPosition = reader.Read<Vector3>(),
                rocketVelocity = reader.Read<Vector3>(),
                rocketTimer = reader.Read<float>(),
                rocketCooldownTimer = reader.Read<float>(),
                rocketCharge = reader.Read<float>(),
                meleeCooldownBuffTimer = reader.Read<float>(),
                shieldPierceTimer = reader.Read<float>(),
                parryBuffTimer = reader.Read<float>(),
                parryBreakCharges = reader.Read<int>(),
                parryBreakTimer = reader.Read<float>(),
                shieldCharges = reader.Read<int>(),
                shieldTimer = reader.Read<float>(),
                jetpackFuel = reader.Read<float>(),
                slamCharges = reader.Read<int>(),
                hitstunTicks = reader.Read<int>(),
                hitstunBufferedPresses = reader.Read<int>(),
                hitstunHeldLock = reader.Read<int>(),
                hitlagTicks = reader.Read<int>(),
                pendingLaunch = reader.Read<Vector3>(),
                punchStopTicks = reader.Read<int>(),
                punchStopHitlag = reader.Read<int>(),
                dashStartedThisFrame = reader.Read<bool>(),
                doubleJumpedThisFrame = reader.Read<bool>(),
                meleeHitThisFrame = reader.Read<bool>(),
                meleeMinChargeReachedThisFrame = reader.Read<bool>(),
                meleeCooldownReadyThisFrame = reader.Read<bool>(),
                parryStartedThisFrame = reader.Read<bool>(),
                parrySuccessThisFrame = reader.Read<bool>(),
                gotParriedThisFrame = reader.Read<bool>(),
                parryCooldownReadyThisFrame = reader.Read<bool>(),
            };
        }
    }
}

