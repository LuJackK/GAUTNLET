using Fragsurf.Movement;
using UnityEngine;

namespace GAUNTLET.Gameplay.Pickups
{
    // Grants one of the pickup buffs (PickupBuffKind). This asset says how much and for how long;
    // how strong the buff is comes from the player's MovementConfig.pickupBuffs.
    [CreateAssetMenu(menuName = "GAUNTLET/Pickups/Effects/Buff", fileName = "BuffPickupEffect")]
    public class BuffPickupEffectDefinition : PickupEffectDefinition
    {
        [SerializeField] private PickupBuffKind buff = PickupBuffKind.MeleeCooldown;
        [Tooltip("Seconds the buff lasts. Zero: no time limit (until death, or until its charges are used). Not used by Jetpack or Slam.")]
        [SerializeField] private float durationSeconds = 20f;
        [Tooltip("Parry Break: punches. Shield: hits absorbed. Slam: slams. Jetpack: seconds of thrust. Not used by the others.")]
        [SerializeField] private float amount = 1f;
        [Tooltip("Refresh: taking it again tops the buff up to this pickup's values. Add: it adds to what is left.")]
        [SerializeField] private PickupBuffStacking stacking = PickupBuffStacking.Refresh;
        [Tooltip("Most charges or fuel a player can hold after stacking. Zero: no limit.")]
        [SerializeField] private float cap = 0f;

        public PickupBuffKind Buff => buff;

        public override bool CanApply(PickupEffectContext context)
        {
            return base.CanApply(context) &&
                   context.Target.SurfCharacter != null &&
                   context.Target.SurfCharacter.moveData != null;
        }

        protected override void Apply(PickupEffectContext context)
        {
            PickupBuffs.Grant(context.Target.SurfCharacter.moveData, buff, durationSeconds, amount, stacking, cap);
        }
    }
}
