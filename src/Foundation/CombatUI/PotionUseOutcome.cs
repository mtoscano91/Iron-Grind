namespace IronGrind.CombatUI
{
    /// <summary>Result of <see cref="PotionClientCooldowns.TryUse"/> (Combat UI Story 005).</summary>
    public enum PotionUseOutcome : byte
    {
        /// <summary>The cooldown was predicted and a <c>UseItemRequest</c> was sent.</summary>
        Sent = 0,

        /// <summary>The effect type's timer is running; nothing was sent (consumable-use-system.md EC-1).</summary>
        OnCooldown = 1,

        /// <summary>Unknown item, no <c>ConsumableData</c>, or an invalid <c>CooldownSeconds</c>; nothing was sent.</summary>
        InvalidItem = 2,
    }
}
