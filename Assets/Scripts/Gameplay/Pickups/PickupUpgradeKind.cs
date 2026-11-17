namespace GAUNTLET.Gameplay.Pickups
{
    public enum PickupUpgradeKind
    {
        StaminaUpgrade,
        HealthPickup,
        Custom,
        // A timed or charged buff (BuffPickupEffectDefinition). Added last: the values are serialized.
        Buff
    }

    public enum PickupClaimMode
    {
        // Touching or punching it.
        TouchOrPunch,
        // Only walking into it.
        Touch,
        // Only punching it. Walking through does nothing.
        Punch
    }
}
