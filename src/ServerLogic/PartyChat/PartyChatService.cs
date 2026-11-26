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
    /// Server-side <c>PartyChatRequest</c> handler (design/gdd/party-chat.md CR-PC-1 steps 1-7, CR-PC-2, CR-PC-4,
    /// CR-PC-5, EC-PC-1 to 4, 7, 8, 10; TR-pc-004, TR-pc-005; Party Chat Stories 004 and 005). Pipeline: spoof check,
    /// decode, validate, solo check, throttle, sender status, delivery, <see cref="PartyChatThrottle.RecordRelay"/>.
    /// Every send is not cap-exempt. The service keeps no message history.
    /// </summary>
    /// <remarks>
    /// No per-request heap allocation on the relay path: the message body and the one-byte rejection body are
    /// built into reused buffers (anomaly logs allocate, they are the exception path). Story 006 registers the
    /// handler and wires the zone.
    /// </remarks>
    public sealed class PartyChatService
    {
        private const string LOG_PREFIX = "[PartyChatService]";

        /// <summary>Sender name used when the server-side lookup yields nothing usable (EC-PC-7).</summary>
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
        /// Handles <see cref="PartyChatRequest"/>. A spoofed envelope entity logs <c>ChatSpoofAttempt</c> and a
        /// malformed body logs <c>ChatMalformedPayload</c>, both with no reply; a content failure gets
        /// <see cref="PartyChatRejected"/>; over the rate limit gets <see cref="PartyChatThrottled"/>; an ineligible
        /// sender gets <c>SenderNotEligible</c>; a solo, unknown or vanished party is dropped silently; otherwise one
        /// <see cref="PartyChatMessage"/> goes to every Online or Dead party member (the sender included).
        /// </summary>
        /// <remarks>
        /// No exception escapes delivery: the outbox does not throw (Networking Core Story 039) and a failing client
        /// resolution is caught per recipient (<c>ChatRecipientSendFailed</c>), so the other recipients still receive.
        /// <see cref="PartyChatThrottle.RecordRelay"/> runs after the delivery loop whatever the per-recipient outcomes.
        /// </remarks>
        /// <param name="context">The request context; <c>CharacterId</c> is the sender.</param>
        /// <param name="body">The request body.</param>
        public void HandleRequest(in InboundRequestContext context, ReadOnlySpan<byte> body)
        {
            CharacterID sender = context.CharacterId;
            if (IsSpoof(in context)
                || !TryPrepare(in context, body, out ReadOnlySpan<byte> text, out PartyID partyId)
                || !PassesThrottleAndStatus(context.ClientId, sender))
            {
                return;
            }

            Span<PartyMemberStatusEntry> members =
                stackalloc PartyMemberStatusEntry[PartySystemConfigValues.MAX_PARTY_SIZE_MAX];
            int count = _party.GetPartyMembersWithStatus(partyId, members);
            ReadOnlySpan<PartyMemberStatusEntry> snapshot = members.Slice(0, count < 0 ? 0 : count);

            // Disband race (EC-PC-3): an empty snapshot, or a sender missing from it, is dropped silently (no slot).
            // The snapshot entity feeds senderEntityId (equal to context.SenderEntityId once IsSpoof passed, both from
            // the registry); a sender whose snapshot entity is EntityID.Invalid counts as "sender absent".
            if (!TryFindEntity(snapshot, sender, out EntityID senderEntity)
                || !TryBuildMessage(sender, senderEntity, text, out int written))
            {
                return;
            }

            Deliver(new ReadOnlySpan<byte>(_messageBuffer, 0, written), snapshot);
            _throttle.RecordRelay(sender);
        }

        /// <summary>Step 1: the envelope entity must match the registry's entity for the sender. Logs when it does not.</summary>
        private bool IsSpoof(in InboundRequestContext context)
        {
            if (!_party.TryGetEntity(context.CharacterId, out EntityID registered)
                || registered == context.SenderEntityId)
            {
                return false; // Unregistered is not a spoof; it falls through to the unknown-party silent return.
            }

            Debug.LogWarning($"{LOG_PREFIX} ChatSpoofAttempt: clientId={context.ClientId} " +
                $"charId={context.CharacterId} envelopeEntity={context.SenderEntityId} registryEntity={registered}.");
            return true;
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

            // Unknown party and solo party: silent discard, no reply, no slot (AC-PC-10 server side).
            partyId = _party.GetPartyID(context.CharacterId);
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

        /// <summary>
        /// The sender's entity in the snapshot; false when the sender is absent from it. The snapshot entity is the one
        /// used for <c>senderEntityId</c>: once <see cref="IsSpoof"/> passed it equals <c>context.SenderEntityId</c>
        /// (both come from the registry). A sender whose snapshot entity is <see cref="EntityID.Invalid"/> counts as
        /// absent: silent drop, no slot used.
        /// </summary>
        private static bool TryFindEntity(ReadOnlySpan<PartyMemberStatusEntry> snapshot, CharacterID sender,
            out EntityID entity)
        {
            for (int i = 0; i < snapshot.Length; i++)
            {
                if (snapshot[i].CharacterID == sender)
                {
                    entity = snapshot[i].EntityID;
                    return entity != EntityID.Invalid;
                }
            }

            entity = EntityID.Invalid;
            return false;
        }

        /// <summary>
        /// Builds the relayed message into the reused buffer. A missing, empty or unwritable server-side name logs
        /// <c>ChatSenderNameMissing</c> once and is replaced by the placeholder (EC-PC-7).
        /// </summary>
        private bool TryBuildMessage(CharacterID sender, EntityID senderEntity, ReadOnlySpan<byte> text,
            out int written)
        {
            if (_names.TryGetCharacterName(sender, out string name) && !string.IsNullOrEmpty(name)
                && PartyChatMessage.TryWrite(senderEntity.RawValue, name, text, _messageBuffer, out written))
            {
                return true;
            }

            Debug.LogWarning($"{LOG_PREFIX} ChatSenderNameMissing: charId={sender} - using {UNKNOWN_NAME}.");
            return PartyChatMessage.TryWrite(senderEntity.RawValue, UNKNOWN_NAME, text, _messageBuffer, out written);
        }

        /// <summary>Sends the built message to every Online or Dead member, resolving each client now.</summary>
        private void Deliver(ReadOnlySpan<byte> message, ReadOnlySpan<PartyMemberStatusEntry> snapshot)
        {
            for (int i = 0; i < snapshot.Length; i++)
            {
                PartyMemberStatusEntry entry = snapshot[i];
                if (entry.CharacterID == CharacterID.Invalid || !IsEligible(entry.Status))
                {
                    continue;
                }

                try
                {
                    if (_clients.TryGetClient(entry.CharacterID, out uint clientId))
                    {
                        _outbox.Enqueue(clientId, PartyChatMessage.MessageTypeId, message, false);
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"{LOG_PREFIX} ChatRecipientSendFailed: charId={entry.CharacterID} " +
                        $"exception={ex.GetType().Name}.");
                }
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
