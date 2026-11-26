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
    /// must return the clamped post-restore value (AC-CUS-20b). <see cref="GetMaxHP"/> / <see cref="GetMaxMP"/> are
    /// read before the consume for Step 4(e) (<c>RejectedInvalidTarget</c>; Story 004).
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

        /// <summary>Effective maximum HP of the entity (<c>GetEffectiveStat(MaxHP)</c>); read for Step 4(e).</summary>
        /// <param name="entityId">The entity.</param>
        /// <returns>Effective Max HP; a value that is not above 0 means no HP pool.</returns>
        /// <remarks>Players only. Max HP is an int-schema stat: the adapter reads <c>GetEffectiveStat</c> (not
        /// <c>GetEffectiveStatFloat</c>, which throws for int stats) and widens to float.</remarks>
        float GetMaxHP(EntityID entityId);

        /// <summary>Effective maximum MP of the entity (<c>GetEffectiveStat(MaxMP)</c>); read for Step 4(e).</summary>
        /// <param name="entityId">The entity.</param>
        /// <returns>Effective Max MP; a value that is not above 0 means no MP pool.</returns>
        /// <remarks>Players only (Max MP is never written for mobs). Max MP is an int-schema stat: the adapter reads
        /// <c>GetEffectiveStat</c> (not <c>GetEffectiveStatFloat</c>, which throws for int stats) and widens to float.</remarks>
        float GetMaxMP(EntityID entityId);
    }
}
