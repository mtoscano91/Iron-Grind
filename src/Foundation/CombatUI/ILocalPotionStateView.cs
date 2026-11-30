using IronGrind.CharacterStats;
using IronGrind.ItemDatabase;

namespace IronGrind.CombatUI
{
    /// <summary>
    /// Read-only view of the local player's potion state for the action bar (Combat UI Story 004). Cooldown timers are
    /// per effect type and shared by every slot of that type (consumable-use-system.md Rule 5).
    /// </summary>
    public interface ILocalPotionStateView
    {
        /// <summary>Total of <paramref name="itemId"/> across the whole bag.</summary>
        int GetStock(ItemID itemId);

        /// <summary>Seconds left on the cooldown timer of <paramref name="effectType"/>; 0 when idle.</summary>
        float GetCooldownRemaining(EffectType effectType);

        /// <summary>The cooldown length in seconds the timer of <paramref name="effectType"/> started with.</summary>
        float GetCooldownDurationAtUse(EffectType effectType);
    }
}
