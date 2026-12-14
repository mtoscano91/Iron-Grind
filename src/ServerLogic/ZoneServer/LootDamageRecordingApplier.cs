using System;
using IronGrind.AutoAttackCombat;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.DamageCalculation;
using IronGrind.LootTableSystem;
using IronGrind.ServerLogic.EnemyAI;
using IronGrind.ServerLogic.PartySystem;

namespace IronGrind.ServerLogic.ZoneServer
{
    /// <summary>
    /// Records player damage on mobs for the party tag (loot-table-system.md CR-LT-3; TD-107), then applies it. It wraps the
    /// inner applier that auto-attacks and skills share, so each hit is recorded exactly once on either path.
    /// </summary>
    /// <remarks>
    /// Not recorded: zero damage, a target that is not a live mob of the zone, and an attacker that is not a player. Mob
    /// attacks do not use this applier. A failure while recording is logged and never stops the damage.
    /// </remarks>
    public sealed class LootDamageRecordingApplier : IAutoAttackDamageApplier
    {
        private readonly IAutoAttackDamageApplier _inner;
        private readonly ILootTableService _loot;
        private readonly PartyRegistry _parties;
        private readonly MobRuntimeStore _mobs;

        /// <summary>Creates the decorator.</summary>
        /// <param name="inner">Applies the damage.</param>
        /// <param name="loot">Receives the damage record.</param>
        /// <param name="parties">Maps the attacker to its character.</param>
        /// <param name="mobs">Answers whether the target is a mob.</param>
        /// <exception cref="ArgumentNullException">Any argument is null.</exception>
        public LootDamageRecordingApplier(IAutoAttackDamageApplier inner, ILootTableService loot, PartyRegistry parties,
            MobRuntimeStore mobs)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
            _loot = loot ?? throw new ArgumentNullException(nameof(loot));
            _parties = parties ?? throw new ArgumentNullException(nameof(parties));
            _mobs = mobs ?? throw new ArgumentNullException(nameof(mobs));
        }

        /// <inheritdoc/>
        public void Apply(EntityID attacker, EntityID target, in DamageResult result)
        {
            if (result.FinalDamage > 0
                && _mobs.TryGet(target, out _)
                && _parties.TryGetCharacter(attacker, out CharacterID character))
            {
                try
                {
                    _loot.RecordDamage(target, character, (uint)result.FinalDamage);
                }
                catch (Exception exception)
                {
                    UnityEngine.Debug.LogException(exception);
                }
            }

            _inner.Apply(attacker, target, in result);
        }
    }
}
