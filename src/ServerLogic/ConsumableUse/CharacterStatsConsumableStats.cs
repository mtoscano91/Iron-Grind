using System;
using IronGrind.CharacterStats;
using ZoneStats = IronGrind.CharacterStats.CharacterStats;

namespace IronGrind.ServerLogic.ConsumableUse
{
    /// <summary>
    /// Adapter: <see cref="IConsumableStats"/> over Character Stats (Consumable Use Story 006, AC-6). Restores forward
    /// to <c>ApplyRegen</c> / <c>ApplyManaRegen</c> (which clamp to the effective maximum); Max HP / Max MP are
    /// int-schema stats, so they are read with <c>GetEffectiveStat</c> (not <c>GetEffectiveStatFloat</c>, which throws
    /// for int stats) and widened to float.
    /// </summary>
    public sealed class CharacterStatsConsumableStats : IConsumableStats
    {
        private readonly ZoneStats _stats;

        /// <summary>Creates the adapter.</summary>
        /// <param name="stats">Character Stats.</param>
        /// <exception cref="ArgumentNullException"><paramref name="stats"/> is null.</exception>
        public CharacterStatsConsumableStats(ZoneStats stats)
        {
            _stats = stats ?? throw new ArgumentNullException(nameof(stats));
        }

        /// <inheritdoc/>
        public void ApplyRegen(EntityID entityId, float amount) => _stats.ApplyRegen(entityId, amount);

        /// <inheritdoc/>
        public void ApplyManaRegen(EntityID entityId, float amount) => _stats.ApplyManaRegen(entityId, amount);

        /// <inheritdoc/>
        public float GetCurrentHP(EntityID entityId) => _stats.GetCurrentHP(entityId);

        /// <inheritdoc/>
        public float GetCurrentMP(EntityID entityId) => _stats.GetCurrentMP(entityId);

        /// <inheritdoc/>
        public float GetMaxHP(EntityID entityId) => _stats.GetEffectiveStat(entityId, StatID.MaxHP);

        /// <inheritdoc/>
        public float GetMaxMP(EntityID entityId) => _stats.GetEffectiveStat(entityId, StatID.MaxMP);
    }
}
