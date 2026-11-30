using System;
using IronGrind.CharacterStats;
using IronGrind.LevelingSystem;

namespace IronGrind.ServerLogic.ActionBar
{
    /// <summary><see cref="IActionBarClassSource"/> over the zone's <see cref="LevelingService"/> class-type cache (registered at load).</summary>
    public sealed class LevelingActionBarClassSource : IActionBarClassSource
    {
        private readonly LevelingService _leveling;

        /// <summary>Creates the adapter.</summary>
        /// <param name="leveling">The zone's leveling service.</param>
        /// <exception cref="ArgumentNullException"><paramref name="leveling"/> is null.</exception>
        public LevelingActionBarClassSource(LevelingService leveling)
        {
            _leveling = leveling ?? throw new ArgumentNullException(nameof(leveling));
        }

        /// <inheritdoc/>
        public bool TryGetClassType(EntityID entityId, out byte classType) => _leveling.TryGetClassType(entityId, out classType);
    }
}
