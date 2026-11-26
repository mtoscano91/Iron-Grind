using System;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.LootTableSystem;
using IronGrind.PartySystem;
using IronGrind.ServerLogic.PartySystem;

namespace IronGrind.ServerLogic.PartyChat
{
    /// <summary>
    /// The narrow party read seam of <see cref="PartyChatService"/> (Party Chat Story 004): party id, solo test,
    /// member status and the member snapshot. Production: <see cref="PartyRegistryChatReader"/>. Tick thread only.
    /// </summary>
    public interface IPartyChatPartyReader
    {
        /// <summary>The party a character belongs to; <c>PartyID.Uninitialized</c> when not registered.</summary>
        /// <param name="character">The character.</param>
        /// <returns>The party id.</returns>
        PartyID GetPartyID(CharacterID character);

        /// <summary>Whether the party exists and is a solo party (false for an unknown party).</summary>
        /// <param name="partyId">The party.</param>
        /// <returns>True for a known solo party.</returns>
        bool IsSoloParty(PartyID partyId);

        /// <summary>The entity the registry holds for a character (spoof cross-check, Party Chat Story 005).</summary>
        /// <param name="character">The character.</param>
        /// <param name="entity">The registered entity, or <c>EntityID.Invalid</c> when the character is not registered.</param>
        /// <returns>True when the character is registered.</returns>
        bool TryGetEntity(CharacterID character, out EntityID entity);

        /// <summary>The status of a character.</summary>
        /// <param name="character">The character.</param>
        /// <returns>The member status.</returns>
        PartyMemberStatus GetMemberStatus(CharacterID character);

        /// <summary>Writes a party's members in join order with statuses into a caller buffer (no allocation).</summary>
        /// <param name="partyId">The party.</param>
        /// <param name="buffer">
        /// The buffer; must hold at least <c>PartySystemConfigValues.MAX_PARTY_SIZE_MAX</c> entries, otherwise
        /// nothing is written and 0 is returned.
        /// </param>
        /// <returns>The member count (the first entries of the buffer); 0 for an unknown party or a short buffer.</returns>
        int GetPartyMembersWithStatus(PartyID partyId, Span<PartyMemberStatusEntry> buffer);
    }
}
