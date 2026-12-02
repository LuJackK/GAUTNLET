using UnityEngine;
using Fragsurf.Combat;

namespace Fragsurf.Movement {

    // Hitlag (Knockback mode; MOVEMENT.md, "Hitlag"). A hit holds the player hit still for a few
    // ticks before its launch flies, and holds the puncher too. Only the host sets it (ReceiveLaunch,
    // ApplyAttackerHitlag), in the same state change as the hit, so the owner gets it from one
    // reconcile. Because the launch is released by the simulation from MoveData, a joiner whose
    // reconcile arrives during the hold replays into the start of the flight instead of skipping it.
    public partial class SurfCharacter {

        /// <summary>True while this player is held still by a hit.</summary>
        public bool InHitlag => _moveData != null && _moveData.hitlagTicks > 0;

        internal static int HitlagTicksFor(float launchSpeed, CombatConfig combat, float tickDelta) {
            if (combat == null || !combat.HitlagActive)
                return 0;
            float seconds = KnockbackMath.HitlagSeconds(launchSpeed, combat.hitlagBaseSeconds,
                                                        combat.hitlagSecondsPerSpeed, combat.hitlagMaxSeconds);
            return KnockbackMath.SecondsToTicks(seconds, tickDelta);
        }

        // Host: the launch waits in pendingLaunch while the player is held. A second hit during the
        // hold replaces the launch and keeps the longer hold.
        private void LandLaunch(Vector3 launch, int hitlagTicks) {
            if (hitlagTicks <= 0 || launch.sqrMagnitude < 0.000001f) {
                ApplyKnockback(launch, replaceVelocity: true);
                return;
            }
            _moveData.velocity = Vector3.zero;
            _moveData.pendingLaunch = launch;
            _moveData.hitlagTicks = Mathf.Max(_moveData.hitlagTicks, hitlagTicks);
        }

        /// <summary>
        /// Host only: this player's punch just launched someone, who got <paramref name="victimHitlagTicks"/>
        /// of hitlag. Holds this player for its share of it (CombatConfig.attackerHitlagShare).
        /// Their velocity is kept and resumes when the hold ends.
        /// </summary>
        public void ApplyAttackerHitlag(int victimHitlagTicks) {
            EnsureRuntimeInitialized();
            if (_moveData == null || movementConfig == null || !movementConfig.combat.HitlagActive)
                return;
            int ticks = Mathf.RoundToInt(victimHitlagTicks * Mathf.Max(0f, movementConfig.combat.attackerHitlagShare));
            // A punch still lunging holds its puncher once its lunge ends (StartPunchHitlag), not now.
            if (_moveData.meleeState == MoveData.MeleeState.Lunging && _moveData.hasHitTarget) {
                if (ticks > _moveData.punchStopHitlag)
                    _moveData.punchStopHitlag = ticks;
            } else if (ticks > _moveData.hitlagTicks) {
                _moveData.hitlagTicks = ticks;
            }
        }

        // One held tick: the look angles and the input record follow the input, nothing else moves
        // and no timer runs (hitstun included). Presses near the end of a hold with no hitstun after
        // it (the puncher) are kept for the first tick after it, like hitstun's recovery buffer. On
        // the last held tick the pending launch goes into the velocity, so the next tick flies.
        // Returns true when the rest of the tick is skipped.
        private bool HoldForHitlag(MoveData state, InputFrame input, int bufferTicks) {
            if (state.hitlagTicks <= 0)
                return false;

            state.hitlagTicks--;
            state.lastInput = input;
            state.viewAngles = new Vector3(input.LookPitch, input.LookYaw, 0f);
            if (state.hitstunTicks > 0)
                state.hitstunHeldLock |= input.buttons & InputFrame.HitstunHeldButtons;
            else if (state.hitlagTicks < bufferTicks)
                state.hitstunBufferedPresses |= input.justPressed & InputFrame.HitstunBufferButtons;

            if (state.hitlagTicks == 0) {
                SurfController.ApplyImpulse(state, state.pendingLaunch);
                state.pendingLaunch = Vector3.zero;
            }
            return true;
        }
    }
}
