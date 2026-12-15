using UnityEngine;
using Fragsurf.Combat;

namespace Fragsurf.Movement {

    // Hitstun (Knockback mode; MOVEMENT.md, "Hitstun"). A launch sets MoveData.hitstunTicks on the
    // host (ReceiveLaunch), in the same state change as the launch, so the owner gets both from one
    // reconcile; it is never predicted. While it lasts the player has no control: of the input only
    // the look angles reach the rules. Gravity, drag, friction and collision carry them, and wall
    // detection, wall jump and mantle are off. Every tick with no hitstun, no buffered press and no
    // locked button runs exactly as it did before hitstun existed.
    public partial class SurfCharacter {
        // This tick's input as the rules see it (ResolveControlInput). Recomputed at the start of
        // every tick from MoveData and the input, so no later tick reads it.
        private InputFrame _control;

        /// <summary>True while this player has no control after a launch.</summary>
        public bool InHitstun => _moveData != null && _moveData.hitstunTicks > 0;

        /// <summary>Hitstun left, in seconds at this tick length. Display only.</summary>
        public float HitstunSecondsLeft(float tickDelta) => _moveData != null ? _moveData.hitstunTicks * tickDelta : 0f;

        // The input the rules act on this tick, and the recovery buffer and held-button lock that
        // go with it. During hitstun: nothing but the look angles; held jump, melee and slam are
        // locked; presses of jump, dash, rocket and melee in the last bufferTicks are kept. On the
        // first tick after: the kept presses arrive as fresh presses, once. After that, a locked
        // button counts as released until it is released or pressed again, so holding a button
        // through hitstun starts nothing.
        internal static InputFrame ResolveControlInput(MoveData state, InputFrame input, int bufferTicks) {
            if (state.hitstunTicks > 0) {
                state.hitstunHeldLock |= input.buttons & InputFrame.HitstunHeldButtons;
                if (state.hitstunTicks <= bufferTicks)
                    state.hitstunBufferedPresses |= input.justPressed & InputFrame.HitstunBufferButtons;
                InputFrame look = input;
                look.buttons = 0;
                look.justPressed = 0;
                look.stickX = 0;
                look.stickY = 0;
                return look;
            }

            if (state.hitstunHeldLock == 0 && state.hitstunBufferedPresses == 0)
                return input;

            int buffered = state.hitstunBufferedPresses;
            state.hitstunBufferedPresses = 0;
            // A release, a fresh press or a kept press frees a locked button.
            state.hitstunHeldLock &= input.buttons & ~input.justPressed & ~buffered;

            InputFrame control = input;
            control.buttons = (byte)(input.buttons & ~state.hitstunHeldLock);
            control.justPressed = (byte)(input.justPressed | buffered);
            return control;
        }

        internal static int RecoveryBufferTicks(CombatConfig combat, float tickDelta) {
            return combat != null ? KnockbackMath.SecondsToTicks(combat.recoveryBufferSeconds, tickDelta) : 0;
        }

        // One tick of hitstun used, unless a launch during this very tick (a parry reflect or a
        // trade, resolved inside this player's own tick on the host) just set it.
        private static void CountDownHitstun(MoveData state, int ticksAtStart) {
            if (ticksAtStart > 0 && state.hitstunTicks == ticksAtStart)
                state.hitstunTicks--;
        }

        /// <summary>
        /// Host only: applies a Knockback-mode launch to this player. NetworkedCharacter.LaunchServer
        /// is the only caller in play. Ends what the player was doing (CancelForHitstun), replaces
        /// their velocity with <paramref name="launch"/> (after a hitlag hold, SurfCharacter.Hitlag.cs),
        /// and starts hitstun from the launch's speed. Returns the hitstun given, in ticks of
        /// <paramref name="tickDelta"/>; <paramref name="hitlagTicks"/> is the hold given.
        /// </summary>
        public int ReceiveLaunch(Vector3 launch, float tickDelta) => ReceiveLaunch(launch, tickDelta, out _);

        public int ReceiveLaunch(Vector3 launch, float tickDelta, out int hitlagTicks) {
            hitlagTicks = 0;
            EnsureRuntimeInitialized();
            if (_moveData == null || movementConfig == null)
                return 0;

            CombatConfig combat = movementConfig.combat;
            hitlagTicks = HitlagTicksFor(launch.magnitude, combat, tickDelta);
            if (!combat.HitstunActive) {
                LandLaunch(launch, hitlagTicks);
                return 0;
            }

            ResolveTradeHit(tickDelta);
            CancelForHitstun(_moveData);
            LandLaunch(launch, hitlagTicks);

            float seconds = KnockbackMath.HitstunSeconds(launch.magnitude, combat.hitstunStartSpeed,
                                                         combat.hitstunSecondsPerSpeed, combat.hitstunMaxSeconds);
            int ticks = KnockbackMath.SecondsToTicks(seconds, tickDelta);
            // A hit during hitstun keeps whichever lasts longer. When it extends it, presses kept
            // for the old end are no longer near the end, so they are dropped.
            if (ticks > _moveData.hitstunTicks) {
                _moveData.hitstunTicks = ticks;
                _moveData.hitstunBufferedPresses = 0;
            }
            SyncMeleeRuntimeState(_moveData);
            return ticks;
        }

        // The one rule for what a launch ends, whatever the player was doing:
        // - a punch or slam still charging, or the hold before a punch charges: cancelled, and its
        //   cooldown is refunded (as if never used);
        // - a punch lunging, a slam diving, or either in recovery: cancelled, hitbox off, and the
        //   cooldown runs as if it had finished;
        // - dash, slide, mantle: end, their cooldowns keep running; the jetpack stops;
        // - an open parry window closes (a hit into one is parried and never gets here);
        // - the last wall is forgotten.
        // - a rocket fist still charging: cancelled with its cooldown unspent; a rocket/fist already
        //   in flight, landed or returning is not the player's any more and keeps going.
        internal void CancelForHitstun(MoveData state) {
            if (state.moveType == MoveType.HeavyMelee) {
                bool slam = state.meleeKind == MoveData.MeleeKind.Slam;
                bool charging = state.meleeState == MoveData.MeleeState.Charging;
                if (!charging && !slam && state.meleeState == MoveData.MeleeState.Lunging)
                    SpendParryBreakForPunch(ref state);
                float cooldown = slam ? movementConfig.experimental.slam.cooldown : movementConfig.heavyMeleeCooldown;
                CancelMelee(ref state, applyCooldown: false);
                if (!charging)
                    state.meleeCooldownTimer = Mathf.Max(state.meleeCooldownTimer, cooldown);
                // A slam cancelled before its dive gives back the charge it used.
                else if (slam && movementConfig.experimental.slam.requiresCharges)
                    state.slamCharges++;
            }
            if (state.fistState == MoveData.FistState.Charging) {
                state.fistState = MoveData.FistState.Attached;
                state.rocketTimer = 0f;
                state.rocketCharge = 0f;
            }
            state.meleeHoldTimer = 0f;
            state.parryTimer = 0f;
            state.isParrying = false;
            SurfController.EndMovementForHitstun(state);
        }

        // Host: a launch is landing on this player while their own punch is lunging and has not hit
        // yet. That punch gets its hit query now, before the launch cancels it, so two players who
        // punch each other on the same host tick both land, whichever the host simulates first.
        private void ResolveTradeHit(float tickDelta) {
            if (!IsMeleeHitQueryActive(_moveData))
                return;
            MoveData state = _moveData;
            ProcessHitboxes(ref state, allowGameplaySideEffects: true, tickDelta);
        }
    }
}
