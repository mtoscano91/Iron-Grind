using IronGrind.CharacterStats;

namespace IronGrind.ServerLogic.ConsumableUse
{
    /// <summary>
    /// The narrow Character Stats seam the consumable use handler needs (consumable-use-system.md Rule 3 Step 5,
    /// F-CUS-1/2; Consumable Use Story 003): the two resource-restore writes and the two current-value reads.
    /// <c>IStatResourceSink</c> has the writes but not the reads, so this interface carries both. The production
    /// adapter over <c>CharacterStats</c> is wired in Story 006. Tick thread only.
    /// </summary>
    /// <remarks>
    /// The handler reads <see cref="GetCurrentHP"/> / <see cref="GetCurrentMP"/> right after the restore, so they
    /// must return the clamped post-restore value (AC-CUS-20b). Story 004 adds the Max HP / Max MP reads for
    /// Step 4(e) (<c>RejectedInvalidTarget</c>).
    /// </remarks>
    public interface IConsumableStats
    {
        /// <summary>Restores HP; Character Stats clamps to the effective maximum.</summary>
        /// <param name="entityId">The healed entity.</param>
        /// <param name="amount">HP to restore (the item's <c>EffectMagnitude</c>).</param>
        void ApplyRegen(EntityID entityId, float amount);

        /// <summary>Restores MP; Character Stats clamps to the effective maximum.</summary>
        /// <param name="entityId">The entity that receives the mana.</param>
        /// <param name="amount">MP to restore (the item's <c>EffectMagnitude</c>).</param>
        void ApplyManaRegen(EntityID entityId, float amount);

        /// <summary>Current HP of the entity.</summary>
        /// <param name="entityId">The entity.</param>
        /// <returns>Current HP.</returns>
        float GetCurrentHP(EntityID entityId);

        /// <summary>Current MP of the entity.</summary>
        /// <param name="entityId">The entity.</param>
        /// <returns>Current MP.</returns>
        float GetCurrentMP(EntityID entityId);
    }
}
