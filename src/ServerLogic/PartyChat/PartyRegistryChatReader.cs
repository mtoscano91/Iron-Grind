using System;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.LootTableSystem;
using IronGrind.PartySystem;
using IronGrind.ServerLogic.PartySystem;

namespace IronGrind.ServerLogic.PartyChat
{
    /// <summary>Adapter: <see cref="IPartyChatPartyReader"/> over the <see cref="PartyRegistry"/>.</summary>
    public sealed class PartyRegistryChatReader : IPartyChatPartyReader
    {
        private readonly PartyRegistry _registry;

        /// <summary>Creates the adapter.</summary>
        /// <param name="registry">The zone's party registry.</param>
        /// <exception cref="ArgumentNullException"><paramref name="registry"/> is null.</exception>
        public PartyRegistryChatReader(PartyRegistry registry)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        }

        /// <inheritdoc/>
        public PartyID GetPartyID(CharacterID character) => _registry.GetPartyID(character);

        /// <inheritdoc/>
        public bool IsSoloParty(PartyID partyId) =>
            _registry.TryGetParty(partyId, out PartyState party) && party.IsSoloParty;

        /// <inheritdoc/>
        public bool TryGetEntity(CharacterID character, out EntityID entity) =>
            _registry.TryGetEntity(character, out entity);

        /// <inheritdoc/>
        public PartyMemberStatus GetMemberStatus(CharacterID character) => _registry.GetMemberStatus(character);

        /// <inheritdoc/>
        public int GetPartyMembersWithStatus(PartyID partyId, Span<PartyMemberStatusEntry> buffer) =>
            _registry.GetPartyMembersWithStatus(partyId, buffer);
    }
}
