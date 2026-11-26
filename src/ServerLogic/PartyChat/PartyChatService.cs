using System;
using IronGrind.CharacterPersistence;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.LootTableSystem;
using IronGrind.Networking;
using IronGrind.PartySystem;
using IronGrind.ServerLogic.PartySystem;
using UnityEngine;

namespace IronGrind.ServerLogic.PartyChat
{
    /// <summary>
    /// Server-side <c>PartyChatRequest</c> handler, normal path and delivery set (design/gdd/party-chat.md CR-PC-1
    /// steps 1-7, CR-PC-2, EC-PC-4; TR-pc-004; Party Chat Story 004). Pipeline: decode, validate, solo check,
    /// throttle, sender status, delivery, <see cref="PartyChatThrottle.RecordRelay"/>. Every send is not cap-exempt.
    /// </summary>
    /// <remarks>
    /// No per-request heap allocation on the relay path: the message body and the one-byte rejection body are
    /// built into reused buffers. Story 005 adds the spoof check, solo-discard logging, missing-name and
    /// send-failure handling and the disband race; Story 006 registers the handler and wires the zone.
    /// </remarks>
    public sealed class PartyChatService
    {
        private const string LOG_PREFIX = "[PartyChatService]";

        /// <summary>Placeholder used only when the name lookup fails (Story 005 owns that path).</summary>
        private const string UNKNOWN_NAME = "[Unknown]";

        private readonly IPartyChatPartyReader _party;
        private readonly ICharacterNameLookup _names;
        private readonly IPartyClientResolver _clients;
        private readonly PartyChatThrottle _throttle;
        private readonly IClientMessageOutbox _outbox;
        private readonly byte[] _messageBuffer = new byte[PartyChatMessage.MaxBodySize];
        private readonly byte[] _rejectBuffer = new byte[PartyChatRejected.BodySize];

        /// <summary>Creates the handler over its seams.</summary>
        /// <param name="party">Party reads.</param>
        /// <param name="names">Server-side character names.</param>
        /// <param name="clients">CharacterID to clientId, resolved per recipient at dispatch.</param>
        /// <param name="throttle">The sliding-window throttle.</param>
        /// <param name="outbox">Outbound client messages.</param>
        /// <exception cref="ArgumentNullException">Any argument is null.</exception>
        public PartyChatService(IPartyChatPartyReader party, ICharacterNameLookup names,
            IPartyClientResolver clients, PartyChatThrottle throttle, IClientMessageOutbox outbox)
        {
            _party = party ?? throw new ArgumentNullException(nameof(party));
            _names = names ?? throw new ArgumentNullException(nameof(names));
            _clients = clients ?? throw new ArgumentNullException(nameof(clients));
            _throttle = throttle ?? throw new ArgumentNullException(nameof(throttle));
            _outbox = outbox ?? throw new ArgumentNullException(nameof(outbox));
        }

        /// <summary>
        /// Handles <see cref="PartyChatRequest"/>. A malformed body logs one warning and gets no reply; a content
        /// failure gets <see cref="PartyChatRejected"/>; over the rate limit gets <see cref="PartyChatThrottled"/>;
        /// an ineligible sender gets <c>SenderNotEligible</c>; otherwise one <see cref="PartyChatMessage"/> goes to
        /// every Online or Dead party member (the sender included).
        /// </summary>
        /// <remarks>
        /// An exception from the outbox during delivery propagates to the caller: recipients already enqueued keep
        /// the message, and <see cref="PartyChatThrottle.RecordRelay"/> is not called (no slot is used).
        /// </remarks>
        /// <param name="context">The request context; <c>CharacterId</c> is the sender.</param>
        /// <param name="body">The request body.</param>
        public void HandleRequest(in InboundRequestContext context, ReadOnlySpan<byte> body)
        {
            CharacterID sender = context.CharacterId;
            if (!TryPrepare(in context, body, out ReadOnlySpan<byte> text, out PartyID partyId)
                || !PassesThrottleAndStatus(context.ClientId, sender))
            {
                return;
            }

            Span<PartyMemberStatusEntry> members =
                stackalloc PartyMemberStatusEntry[PartySystemConfigValues.MAX_PARTY_SIZE_MAX];
            int count = _party.GetPartyMembersWithStatus(partyId, members);
            if (count <= 0)
            {
                return; // Disband race: Story 005.
            }

            ReadOnlySpan<PartyMemberStatusEntry> snapshot = members.Slice(0, count);

            // The envelope id is context.SenderEntityId; the registry's entry is used here (Story 005 cross-checks).
            EntityID senderEntity = FindEntity(snapshot, sender);
            if (!PartyChatMessage.TryWrite(senderEntity.RawValue, ResolveName(sender), text, _messageBuffer,
                    out int written))
            {
                return; // Story 005 (an over-long stored name).
            }

            Deliver(new ReadOnlySpan<byte>(_messageBuffer, 0, written), snapshot);
            _throttle.RecordRelay(sender);
        }

        /// <summary>Decode, content validation, party lookup and solo check. False means stop (already answered).</summary>
        private bool TryPrepare(in InboundRequestContext context, ReadOnlySpan<byte> body,
            out ReadOnlySpan<byte> text, out PartyID partyId)
        {
            partyId = PartyID.Uninitialized;
            if (!PartyChatRequest.TryRead(body, out text))
            {
                Debug.LogWarning($"{LOG_PREFIX} ChatMalformedPayload: clientId={context.ClientId} " +
                    $"charId={context.CharacterId} messageType=0x{PartyChatRequest.MessageTypeId:X4} - body length " +
                    $"{body.Length}.");
                return false;
            }

            if (!PartyChatContentValidator.TryValidate(text, out PartyChatRejectedReason reason))
            {
                Reject(context.ClientId, reason);
                return false;
            }

            // Unknown party (not registered, or freed by a disband race): nothing to deliver. Story 005 covers it.
            partyId = _party.GetPartyID(context.CharacterId);

            // Solo party: silent discard. Story 005 adds the logging and details.
            return partyId != PartyID.Uninitialized && !_party.IsSoloParty(partyId);
        }

        /// <summary>Throttle, then sender status. False means stop (already answered).</summary>
        private bool PassesThrottleAndStatus(uint clientId, CharacterID sender)
        {
            if (_throttle.IsThrottled(sender))
            {
                _outbox.Enqueue(clientId, PartyChatThrottled.MessageTypeId, ReadOnlySpan<byte>.Empty, false);
                return false;
            }

            if (!IsEligible(_party.GetMemberStatus(sender)))
            {
                Reject(clientId, PartyChatRejectedReason.SenderNotEligible);
                return false;
            }

            return true;
        }

        /// <summary>The sender's entity in the snapshot, or <c>EntityID.Invalid</c> when absent (Story 005).</summary>
        private static EntityID FindEntity(ReadOnlySpan<PartyMemberStatusEntry> snapshot, CharacterID sender)
        {
            for (int i = 0; i < snapshot.Length; i++)
            {
                if (snapshot[i].CharacterID == sender)
                {
                    return snapshot[i].EntityID;
                }
            }

            return EntityID.Invalid;
        }

        /// <summary>The server-side name, or the placeholder (Story 005 owns the missing-name path and its log).</summary>
        private string ResolveName(CharacterID sender)
        {
            return _names.TryGetCharacterName(sender, out string name) && name != null ? name : UNKNOWN_NAME;
        }

        /// <summary>Sends the built message to every Online or Dead member, resolving each client now.</summary>
        private void Deliver(ReadOnlySpan<byte> message, ReadOnlySpan<PartyMemberStatusEntry> snapshot)
        {
            for (int i = 0; i < snapshot.Length; i++)
            {
                PartyMemberStatusEntry entry = snapshot[i];
                if (entry.CharacterID == CharacterID.Invalid || !IsEligible(entry.Status)
                    || !_clients.TryGetClient(entry.CharacterID, out uint clientId))
                {
                    continue; // Send-failure logging: Story 005.
                }

                _outbox.Enqueue(clientId, PartyChatMessage.MessageTypeId, message, false);
            }
        }

        private static bool IsEligible(PartyMemberStatus status)
        {
            return status == PartyMemberStatus.Online || status == PartyMemberStatus.Dead;
        }

        private void Reject(uint clientId, PartyChatRejectedReason reason)
        {
            new PartyChatRejected(reason).Write(_rejectBuffer);
            _outbox.Enqueue(clientId, PartyChatRejected.MessageTypeId,
                new ReadOnlySpan<byte>(_rejectBuffer, 0, PartyChatRejected.BodySize), false);
        }
    }
}
