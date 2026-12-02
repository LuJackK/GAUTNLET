using UnityEngine;

namespace Fragsurf.Movement {
    // What a pickup can grant a player. The state is in MoveData (timers, charges, fuel), so it is
    // predicted, reconciled and rolled back like everything else. How strong each buff is comes
    // from PickupBuffConfig; how long it lasts comes from the pickup that granted it.
    public enum PickupBuffKind {
        // The melee cooldown runs down faster.
        MeleeCooldown,
        // The punch damages through a target's shield without using it up.
        ShieldPierce,
        // The parry cooldown runs down faster and the parry window is longer.
        ParryBoost,
        // The next punches (one per charge) go through a parry and end it.
        ParryBreak,
        // Jetpack fuel, in seconds of thrust.
        Jetpack,
        // Absorbs hits, one per charge.
        Shield,
        // Slams (R), one per charge (SlamConfig.requiresCharges).
        Slam
    }

    public enum PickupBuffStacking {
        // Taking the pickup again tops the buff up to the pickup's amount.
        Refresh,
        // Taking the pickup again adds its amount to what is left.
        Add
    }

    // Strength of the pickup buffs. Session rules like the rest of MovementConfig: fixed for a
    // session and the same on every peer. Tuned on the player prefab.
    [System.Serializable]
    public class PickupBuffConfig {
        [Header("Melee cooldown")]
        [Tooltip("Share of the melee cooldown left while the buff is active. 0.5 halves it.")]
        [Range(0.05f, 1f)] public float meleeCooldownMultiplier = 0.5f;

        [Header("Parry boost")]
        [Tooltip("Share of the parry cooldown left while the buff is active.")]
        [Range(0.05f, 1f)] public float parryCooldownMultiplier = 0.5f;
        [Tooltip("The parry window is this many times longer while the buff is active.")]
        [Min(1f)] public float parryDurationMultiplier = 1.5f;

        [Header("Parry break")]
        [Tooltip("On: a punch uses a charge whether or not it hits. Off: only a punch that hits uses one.")]
        public bool parryBreakSpentOnMiss = true;

        [Header("Death")]
        [Tooltip("Buffs survive a respawn.")]
        public bool keepOnDeath = false;
    }

    public static class PickupBuffs {
        // A timer with no time limit. It never counts down.
        public const float Unlimited = float.PositiveInfinity;

        public static bool MeleeCooldownActive(MoveData s) => s.meleeCooldownBuffTimer > 0f;
        public static bool ShieldPierceActive(MoveData s) => s.shieldPierceTimer > 0f;
        public static bool ParryBoostActive(MoveData s) => s.parryBuffTimer > 0f;
        public static bool ParryBreakActive(MoveData s) => s.parryBreakCharges > 0 && s.parryBreakTimer > 0f;
        public static bool ShieldActive(MoveData s) => s.shieldCharges > 0 && s.shieldTimer > 0f;
        public static bool HasJetpackFuel(MoveData s) => s.jetpackFuel > 0f;
        public static bool HasSlamCharge(MoveData s) => s.slamCharges > 0;

        // How fast the melee and parry cooldowns run down, as a multiple of real time.
        public static float MeleeCooldownRate(MoveData s, PickupBuffConfig config) {
            return MeleeCooldownActive(s) ? 1f / Mathf.Clamp(config.meleeCooldownMultiplier, 0.05f, 1f) : 1f;
        }

        public static float ParryCooldownRate(MoveData s, PickupBuffConfig config) {
            return ParryBoostActive(s) ? 1f / Mathf.Clamp(config.parryCooldownMultiplier, 0.05f, 1f) : 1f;
        }

        public static float ParryDurationScale(MoveData s, PickupBuffConfig config) {
            return ParryBoostActive(s) ? Mathf.Max(1f, config.parryDurationMultiplier) : 1f;
        }

        // Runs every tick, before the buffs are read.
        public static void Tick(MoveData s, float dt) {
            s.meleeCooldownBuffTimer = Mathf.Max(0f, s.meleeCooldownBuffTimer - dt);
            s.shieldPierceTimer = Mathf.Max(0f, s.shieldPierceTimer - dt);
            s.parryBuffTimer = Mathf.Max(0f, s.parryBuffTimer - dt);
            s.parryBreakTimer = Mathf.Max(0f, s.parryBreakTimer - dt);
            s.shieldTimer = Mathf.Max(0f, s.shieldTimer - dt);
            // A charge buff ends when either its charges or its time runs out.
            if (!ParryBreakActive(s)) { s.parryBreakCharges = 0; s.parryBreakTimer = 0f; }
            if (!ShieldActive(s)) { s.shieldCharges = 0; s.shieldTimer = 0f; }
        }

        // Gives a buff. seconds is how long it lasts (zero or less: no time limit); amount is the
        // charges for ParryBreak, Shield and Slam and the seconds of fuel for Jetpack, and is ignored by
        // the rest. cap limits charges or fuel after stacking (zero or less: no cap).
        public static void Grant(MoveData s, PickupBuffKind kind, float seconds, float amount,
                                 PickupBuffStacking stacking = PickupBuffStacking.Refresh, float cap = 0f) {
            int charges = Mathf.Max(1, Mathf.RoundToInt(amount));
            switch (kind) {
                case PickupBuffKind.MeleeCooldown:
                    s.meleeCooldownBuffTimer = StackTime(s.meleeCooldownBuffTimer, seconds, stacking);
                    break;
                case PickupBuffKind.ShieldPierce:
                    s.shieldPierceTimer = StackTime(s.shieldPierceTimer, seconds, stacking);
                    break;
                case PickupBuffKind.ParryBoost:
                    s.parryBuffTimer = StackTime(s.parryBuffTimer, seconds, stacking);
                    break;
                case PickupBuffKind.ParryBreak:
                    s.parryBreakCharges = Mathf.RoundToInt(Stack(s.parryBreakCharges, charges, stacking, cap));
                    s.parryBreakTimer = StackTime(s.parryBreakTimer, seconds, PickupBuffStacking.Refresh);
                    break;
                case PickupBuffKind.Shield:
                    s.shieldCharges = Mathf.RoundToInt(Stack(s.shieldCharges, charges, stacking, cap));
                    s.shieldTimer = StackTime(s.shieldTimer, seconds, PickupBuffStacking.Refresh);
                    break;
                case PickupBuffKind.Jetpack:
                    s.jetpackFuel = Stack(s.jetpackFuel, Mathf.Max(0f, amount), stacking, cap);
                    break;
                case PickupBuffKind.Slam:
                    // Slam charges have no time limit; seconds is ignored.
                    s.slamCharges = Mathf.RoundToInt(Stack(s.slamCharges, charges, stacking, cap));
                    break;
            }
        }

        public static void Clear(MoveData s) {
            s.meleeCooldownBuffTimer = s.shieldPierceTimer = s.parryBuffTimer = 0f;
            s.parryBreakTimer = s.shieldTimer = s.jetpackFuel = 0f;
            s.parryBreakCharges = s.shieldCharges = s.slamCharges = 0;
        }

        public static void Copy(MoveData from, MoveData to) {
            to.meleeCooldownBuffTimer = from.meleeCooldownBuffTimer;
            to.shieldPierceTimer = from.shieldPierceTimer;
            to.parryBuffTimer = from.parryBuffTimer;
            to.parryBreakCharges = from.parryBreakCharges;
            to.parryBreakTimer = from.parryBreakTimer;
            to.shieldCharges = from.shieldCharges;
            to.shieldTimer = from.shieldTimer;
            to.jetpackFuel = from.jetpackFuel;
            to.slamCharges = from.slamCharges;
        }

        // Uses one parry-break charge. Called when a punch's lunge ends.
        public static void SpendParryBreak(MoveData s) {
            if (s.parryBreakCharges <= 0) return;
            s.parryBreakCharges--;
            if (s.parryBreakCharges <= 0) s.parryBreakTimer = 0f;
        }

        // Uses one slam charge. Called when a slam starts.
        public static void SpendSlam(MoveData s) {
            if (s.slamCharges > 0) s.slamCharges--;
        }

        // Uses one shield charge for a hit. False when there is no shield to take it.
        public static bool AbsorbHit(MoveData s) {
            if (!ShieldActive(s)) return false;
            s.shieldCharges--;
            if (s.shieldCharges <= 0) s.shieldTimer = 0f;
            return true;
        }

        // One line per active buff, for the placeholder readout.
        public static void AppendReadout(System.Text.StringBuilder text, MoveData s) {
            if (MeleeCooldownActive(s)) text.Append("Fast melee: ").AppendLine(Time(s.meleeCooldownBuffTimer));
            if (ShieldPierceActive(s)) text.Append("Shield pierce: ").AppendLine(Time(s.shieldPierceTimer));
            if (ParryBoostActive(s)) text.Append("Parry boost: ").AppendLine(Time(s.parryBuffTimer));
            if (ParryBreakActive(s)) text.Append("Parry break x").Append(s.parryBreakCharges).Append(": ").AppendLine(Time(s.parryBreakTimer));
            if (ShieldActive(s)) text.Append("Shield x").Append(s.shieldCharges).Append(": ").AppendLine(Time(s.shieldTimer));
            if (HasJetpackFuel(s)) text.Append("Jetpack fuel: ").AppendLine($"{s.jetpackFuel:0.0}s");
        }

        private static string Time(float seconds) => float.IsInfinity(seconds) ? "on" : $"{seconds:0.0}s";

        private static float StackTime(float current, float seconds, PickupBuffStacking stacking) {
            if (seconds <= 0f) return Unlimited;
            return Stack(current, seconds, stacking, 0f);
        }

        private static float Stack(float current, float amount, PickupBuffStacking stacking, float cap) {
            float next = stacking == PickupBuffStacking.Add ? current + amount : Mathf.Max(current, amount);
            return cap > 0f ? Mathf.Min(next, Mathf.Max(cap, current)) : next;
        }
    }
}
