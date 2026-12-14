using System;
using IronGrind.AutoAttackCombat;
using IronGrind.CharacterStats;
using IronGrind.DamageCalculation;
using IronGrind.ServerLogic.EnemyAI;

namespace IronGrind.ServerLogic.ZoneServer
{
    /// <summary>
    /// Applies player damage, then reports the hit to Enemy AI so an idle mob fights back (quick spec
    /// <c>mob-healing-and-retaliation-2026-12-14</c> rule 5). Auto-attacks and skills share it; mob attacks do not use it.
    /// </summary>
    /// <example>
    /// <code>
    /// var applier = new MobRetaliationApplier(inner); // before Combat
    /// applier.EnemyAI = enemyAI;                      // once Enemy AI is built
    /// </code>
    /// </example>
    public sealed class MobRetaliationApplier : IAutoAttackDamageApplier
    {
        private readonly IAutoAttackDamageApplier _inner;

        /// <summary>Creates the decorator.</summary>
        /// <param name="inner">Applies the damage.</param>
        /// <exception cref="ArgumentNullException"><paramref name="inner"/> is null.</exception>
        public MobRetaliationApplier(IAutoAttackDamageApplier inner)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        }

        /// <summary>The system that receives the hits; null until it is built (hits are then only applied).</summary>
        public EnemyAISystem EnemyAI { get; set; }

        /// <inheritdoc/>
        public void Apply(EntityID attacker, EntityID target, in DamageResult result)
        {
            _inner.Apply(attacker, target, in result);
            if (result.FinalDamage > 0)
            {
                EnemyAI?.NotifyMobHit(target, attacker);
            }
        }
    }
}
