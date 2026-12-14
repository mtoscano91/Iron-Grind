using System;
using IronGrind.CharacterStats;

namespace IronGrind.ServerLogic.EnemyAI
{
    /// <summary>Writes mob healing (quick spec <c>mob-healing-and-retaliation-2026-12-14</c>).</summary>
    public interface IMobHealer
    {
        /// <summary>Adds HP to a mob, never above its effective MaxHP.</summary>
        /// <param name="mob">The mob to heal.</param>
        /// <param name="amount">HP to add; greater than 0.</param>
        void Heal(EntityID mob, float amount);
    }

    /// <summary>The production <see cref="IMobHealer"/> over Character Stats.</summary>
    public sealed class CharacterStatsMobHealer : IMobHealer
    {
        private readonly IronGrind.CharacterStats.CharacterStats _stats;

        /// <summary>Creates the adapter.</summary>
        /// <param name="stats">The Character Stats container to write.</param>
        /// <exception cref="ArgumentNullException"><paramref name="stats"/> is null.</exception>
        public CharacterStatsMobHealer(IronGrind.CharacterStats.CharacterStats stats)
        {
            _stats = stats ?? throw new ArgumentNullException(nameof(stats));
        }

        /// <inheritdoc/>
        public void Heal(EntityID mob, float amount) => _stats.ApplyRegen(mob, amount);
    }
}
