using System;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.LootTableSystem;
using IronGrind.Networking;
using IronGrind.ServerLogic.PartySystem;
using IronGrind.ServerLogic.ZoneInstancing;

namespace IronGrind.ServerLogic.ZoneServer
{
    /// <summary>
    /// The zone's <see cref="ILootDeliveryGate"/> (TD-107, TD-059): blocked while the character's mutation gate is held
    /// (ADR-011) or while their session end is being saved. Loot delivered after that save took its copy would be lost.
    /// </summary>
    public sealed class ZoneLootDeliveryGate : ILootDeliveryGate
    {
        private readonly ICharacterMutationGate _gate;
        private readonly Func<uint, bool> _isEndInFlight;
        private readonly PartyRegistry _parties;
        private readonly ZoneSlotPool _pool;

        /// <summary>Creates the gate.</summary>
        /// <param name="gate">The zone's mutation gate.</param>
        /// <param name="isEndInFlight">True while a session end of the account is in flight.</param>
        /// <param name="parties">Maps the character to its entity.</param>
        /// <param name="pool">Maps the entity to its account.</param>
        /// <exception cref="ArgumentNullException">Any argument is null.</exception>
        public ZoneLootDeliveryGate(ICharacterMutationGate gate, Func<uint, bool> isEndInFlight, PartyRegistry parties,
            ZoneSlotPool pool)
        {
            _gate = gate ?? throw new ArgumentNullException(nameof(gate));
            _isEndInFlight = isEndInFlight ?? throw new ArgumentNullException(nameof(isEndInFlight));
            _parties = parties ?? throw new ArgumentNullException(nameof(parties));
            _pool = pool ?? throw new ArgumentNullException(nameof(pool));
        }

        /// <inheritdoc/>
        public bool IsBlocked(CharacterID characterId)
        {
            if (_gate.IsHeld(characterId))
            {
                return true;
            }

            return _parties.TryGetEntity(characterId, out EntityID entity)
                && _pool.TryGetPlayer(entity, out ZonePlayerSlot slot)
                && _isEndInFlight(slot.Account.RawValue);
        }
    }
}
