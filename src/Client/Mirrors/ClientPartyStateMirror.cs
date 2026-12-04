using System;
using IronGrind.Client.Session;
using IronGrind.CombatUI;
using IronGrind.Networking;
using IronGrind.PartySystem;
using UnityEngine;

namespace IronGrind.Client.Mirrors
{
    /// <summary>
    /// The one client party state (Client State Mirror Story 010, TR-cui-010; party-panel.md Gap D / OQ-PP-4,
    /// invite-banner.md OQ-IB-9). The action bar reads <see cref="ILocalPartyView"/>; the HUD party frames, party panel,
    /// invite banner and player card read the rest from this one instance.
    /// </summary>
    /// <remarks>
    /// <para>Holds the latest <c>PartyStateUpdate</c> (stale updates dropped: an update applies when no party is cached,
    /// when its <c>PartyId</c> is new, or when <see cref="StaleDiscardComparer.IsNewerVersion"/> says its
    /// <c>SequenceId</c> is newer for the same id, CR-NET-7.5 / AC-PP-17), member HP / MP by entity id, the time each
    /// member was seen turning Ghost (party-panel.md Away row), and the latest received invite.</para>
    /// <para>The Ghost stamp is recorded only when an update shows a member as Ghost whom the previously cached snapshot
    /// showed with another status. The first snapshot of a zone session records none ("you reconnected yourself → plain
    /// Away"). The invite banner owns the invite's repeat, replace, expiry and Joining rules; this class only keeps the
    /// last <c>PartyInviteReceived</c>. Answers to the player's own invites (<c>PartyInviteResult</c>) are not handled
    /// here (party panel epic).</para>
    /// <para>The mirror does not register itself: composition (story 012) wires the four handlers and the exit listener.
    /// Fixed storage for at most <see cref="PartyStateUpdate.SlotCount"/> members; single-threaded; the state, disband
    /// and HP handlers allocate nothing after the first warnings. <see cref="PartyChanged"/>, <see cref="MemberHealthChanged"/>
    /// and <see cref="InviteReceived"/> fire after the state is committed, so their handlers may call back into the mirror.</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// var party = new ClientPartyStateMirror(clock);
    /// dispatcher.Register(PartyStateUpdate.MessageTypeId, party.OnPartyStateUpdate);
    /// dispatcher.Register(PartyDisbanded.MessageTypeId, party.OnPartyDisbanded);
    /// dispatcher.Register(PartyMemberHealthUpdate.MessageTypeId, party.OnPartyMemberHealthUpdate);
    /// dispatcher.Register(PartyInviteReceived.MessageTypeId, party.OnPartyInviteReceived);
    /// dispatcher.AddZoneExitListener(party);
    /// </code>
    /// </example>
    public sealed class ClientPartyStateMirror : ILocalPartyView, IClientZoneExitListener
    {
        private const int SLOTS = PartyStateUpdate.SlotCount;

        private readonly IClientSessionClock _clock;
        private PartyStateUpdate _party;
        private bool _hasParty;

        private readonly uint[] _hpEntity = new uint[SLOTS];
        private readonly PartyMemberHealthUpdate[] _hp = new PartyMemberHealthUpdate[SLOTS];
        private readonly uint[] _ghostCharacter = new uint[SLOTS];
        private readonly double[] _ghostAt = new double[SLOTS];

        private PartyInviteReceived _invite;
        private bool _hasInvite;

        private bool _warnedStateMalformed;
        private bool _warnedUnknownStatus;
        private bool _warnedDisbandMalformed;
        private bool _warnedDisbandOtherParty;
        private bool _warnedHealthMalformed;
        private bool _warnedInviteMalformed;

        /// <summary>Creates the mirror with no party cached.</summary>
        /// <param name="clock">Monotonic clock for the Ghost receipt stamps.</param>
        /// <exception cref="ArgumentNullException"><paramref name="clock"/> is null.</exception>
        public ClientPartyStateMirror(IClientSessionClock clock)
        {
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        }

        /// <inheritdoc/>
        /// <remarks>A party is cached, it is not solo and it has at least 2 members (party-system.md: solo parties have
        /// exactly 1 member; a real party ends below 2).</remarks>
        public bool IsInParty => _hasParty && !_party.IsSoloParty && _party.MemberCount >= 2;

        /// <summary>True once a <c>PartyStateUpdate</c> was applied in this zone session (cleared by disband and exit).</summary>
        public bool HasParty => _hasParty;

        /// <summary>The cached party snapshot; <c>default</c> while <see cref="HasParty"/> is false.</summary>
        public PartyStateUpdate Party => _party;

        /// <summary>True while a received invite is stored (see <see cref="ReceivedInvite"/>).</summary>
        public bool HasReceivedInvite => _hasInvite;

        /// <summary>The latest <c>PartyInviteReceived</c>; meaningful only while <see cref="HasReceivedInvite"/> is true.</summary>
        public PartyInviteReceived ReceivedInvite => _invite;

        /// <summary>Raised once for each applied <c>PartyStateUpdate</c>, after a disband, and on exit when a party was cached.</summary>
        public event Action PartyChanged;

        /// <summary>
        /// Raised for a <c>PartyDisbanded</c> of the cached party, with its id, <b>before</b> the roster is cleared, so a
        /// handler can still read the members (party-panel.md "Party ended by the other member"). Handlers must only read:
        /// the roster is cleared right after they return, so anything they change on the mirror is lost.
        /// </summary>
        public event Action<uint> Disbanded;

        /// <summary>Raised with the member's entity id after their HP / MP was stored.</summary>
        public event Action<uint> MemberHealthChanged;

        /// <summary>Raised on every <c>PartyInviteReceived</c>, re-sends included (the banner dedupes).</summary>
        public event Action InviteReceived;

        /// <summary>A member slot of the cached party.</summary>
        /// <param name="index">0 to <c>Party.MemberCount</c> − 1.</param>
        /// <returns>The slot.</returns>
        /// <exception cref="ArgumentOutOfRangeException">No party is cached or <paramref name="index"/> is out of range.</exception>
        public PartyMemberSlot GetMember(int index)
        {
            if (!_hasParty || index < 0 || index >= MemberLimit())
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }

            return _party.GetMember(index);
        }

        /// <summary>The latest HP / MP of a current member.</summary>
        /// <param name="entityId">The member's entity id.</param>
        /// <param name="health">The stored update, or <c>default</c>.</param>
        /// <returns>True if one is stored.</returns>
        public bool TryGetMemberHealth(uint entityId, out PartyMemberHealthUpdate health)
        {
            int i = entityId == 0u ? -1 : IndexOf(_hpEntity, entityId);
            health = i >= 0 ? _hp[i] : default;
            return i >= 0;
        }

        /// <summary>The clock time at which a member was seen turning Ghost (party-panel.md Away row).</summary>
        /// <param name="characterId">The member's character id.</param>
        /// <param name="receivedAt">The <see cref="IClientSessionClock.Now"/> value, or 0.</param>
        /// <returns>True if a stamp exists; false means "plain Away" for a Ghost member.</returns>
        public bool TryGetGhostStamp(uint characterId, out double receivedAt)
        {
            int i = characterId == 0u ? -1 : IndexOf(_ghostCharacter, characterId);
            receivedAt = i >= 0 ? _ghostAt[i] : 0.0;
            return i >= 0;
        }

        /// <summary>Forgets the received invite (the banner calls it when it closes).</summary>
        public void ClearReceivedInvite()
        {
            _hasInvite = false;
            _invite = default;
        }

        /// <summary>Handler for <see cref="PartyStateUpdate.MessageTypeId"/>: replaces the cached party unless stale.</summary>
        /// <param name="serverTick">The server tick (unused).</param>
        /// <param name="body">The message body.</param>
        public void OnPartyStateUpdate(uint serverTick, ReadOnlySpan<byte> body)
        {
            if (!PartyStateUpdate.TryRead(body, out PartyStateUpdate update, out bool hadUnknownStatus))
            {
                if (!_warnedStateMalformed)
                {
                    _warnedStateMalformed = true;
                    Warn("ignoring a malformed PartyStateUpdate body (" + body.Length + " bytes)");
                }

                return;
            }

            if (_hasParty && update.PartyId == _party.PartyId
                && !StaleDiscardComparer.IsNewerVersion(_party.SequenceId, update.SequenceId))
            {
                return;
            }

            if (hadUnknownStatus && !_warnedUnknownStatus)
            {
                _warnedUnknownStatus = true;
                Warn("PartyStateUpdate " + update.PartyId + " had an unknown member status (read as Online)");
            }

            bool hadParty = _hasParty;
            PartyStateUpdate previous = _party;
            _party = update;
            _hasParty = true;
            UpdateGhostStamps(hadParty, in previous);
            DropHealthOfNonMembers();
            PartyChanged?.Invoke();
        }

        /// <summary>
        /// Handler for <see cref="PartyDisbanded.MessageTypeId"/>: for the cached party, raises <see cref="Disbanded"/>,
        /// then clears the party and raises <see cref="PartyChanged"/>. Any other id is ignored with one warning.
        /// </summary>
        /// <param name="serverTick">The server tick (unused).</param>
        /// <param name="body">The message body.</param>
        public void OnPartyDisbanded(uint serverTick, ReadOnlySpan<byte> body)
        {
            if (!PartyDisbanded.TryRead(body, out PartyDisbanded message))
            {
                if (!_warnedDisbandMalformed)
                {
                    _warnedDisbandMalformed = true;
                    Warn("ignoring a malformed PartyDisbanded body (" + body.Length + " bytes)");
                }

                return;
            }

            if (!_hasParty || message.PartyId != _party.PartyId)
            {
                if (!_warnedDisbandOtherParty)
                {
                    _warnedDisbandOtherParty = true;
                    Warn("ignoring PartyDisbanded for party " + message.PartyId
                        + (_hasParty ? " (cached " + _party.PartyId + ")" : " (no party cached)"));
                }

                return;
            }

            Disbanded?.Invoke(message.PartyId);
            ClearParty();
            PartyChanged?.Invoke();
        }

        /// <summary>
        /// Handler for <see cref="PartyMemberHealthUpdate.MessageTypeId"/> (an R-U batch sub-message): stores HP / MP for a
        /// current member; any other entity is ignored silently (the batch may race a roster change).
        /// </summary>
        /// <param name="serverTick">The server tick (unused).</param>
        /// <param name="body">The sub-message body.</param>
        public void OnPartyMemberHealthUpdate(uint serverTick, ReadOnlySpan<byte> body)
        {
            if (!BatchSubMessageCodec.TryReadPartyMemberHealthUpdateBody(body, out PartyMemberHealthUpdate update))
            {
                if (!_warnedHealthMalformed)
                {
                    _warnedHealthMalformed = true;
                    Warn("ignoring a malformed PartyMemberHealthUpdate body (" + body.Length + " bytes)");
                }

                return;
            }

            uint entityId = update.EntityId.RawValue;
            if (entityId == 0u || !IsMemberEntity(entityId))
            {
                return;
            }

            int i = IndexOf(_hpEntity, entityId);
            if (i < 0)
            {
                i = IndexOf(_hpEntity, 0u);
                if (i < 0)
                {
                    return; // unreachable: entries are only kept for current members, at most SLOTS
                }

                _hpEntity[i] = entityId;
            }

            _hp[i] = update;
            MemberHealthChanged?.Invoke(entityId);
        }

        /// <summary>Handler for <see cref="PartyInviteReceived.MessageTypeId"/>: stores the invite and raises <see cref="InviteReceived"/>.</summary>
        /// <param name="serverTick">The server tick (unused).</param>
        /// <param name="body">The message body.</param>
        public void OnPartyInviteReceived(uint serverTick, ReadOnlySpan<byte> body)
        {
            if (!PartyInviteReceived.TryRead(body, out PartyInviteReceived invite))
            {
                if (!_warnedInviteMalformed)
                {
                    _warnedInviteMalformed = true;
                    Warn("ignoring a malformed PartyInviteReceived body (" + body.Length + " bytes)");
                }

                return;
            }

            _invite = invite;
            _hasInvite = true;
            InviteReceived?.Invoke();
        }

        /// <inheritdoc/>
        public void OnZoneExit()
        {
            bool had = _hasParty;
            ClearParty();
            ClearReceivedInvite();
            if (had)
            {
                PartyChanged?.Invoke();
            }
        }

        private int MemberLimit() => Math.Min((int)_party.MemberCount, SLOTS);

        private bool IsMemberEntity(uint entityId)
        {
            if (!_hasParty)
            {
                return false;
            }

            int count = MemberLimit();
            for (int i = 0; i < count; i++)
            {
                PartyMemberSlot slot = _party.GetMember(i);
                if (slot.CharacterId != 0u && slot.EntityId == entityId)
                {
                    return true;
                }
            }

            return false;
        }

        // Status of a character in a snapshot; false if it is not a member there.
        private static bool TryGetStatus(in PartyStateUpdate party, uint characterId, out PartyMemberStatus status)
        {
            int count = Math.Min((int)party.MemberCount, SLOTS);
            for (int i = 0; i < count; i++)
            {
                PartyMemberSlot slot = party.GetMember(i);
                if (slot.CharacterId != 0u && slot.CharacterId == characterId)
                {
                    status = slot.Status;
                    return true;
                }
            }

            status = PartyMemberStatus.Online;
            return false;
        }

        private void UpdateGhostStamps(bool hadParty, in PartyStateUpdate previous)
        {
            // Drop stamps of characters that are no longer Ghost members.
            for (int i = 0; i < SLOTS; i++)
            {
                uint character = _ghostCharacter[i];
                if (character != 0u
                    && (!TryGetStatus(in _party, character, out PartyMemberStatus now) || now != PartyMemberStatus.Ghost))
                {
                    _ghostCharacter[i] = 0u;
                    _ghostAt[i] = 0.0;
                }
            }

            if (!hadParty)
            {
                return;
            }

            // Stamp members seen turning Ghost; a member who stays Ghost keeps the first stamp.
            int count = MemberLimit();
            for (int m = 0; m < count; m++)
            {
                PartyMemberSlot slot = _party.GetMember(m);
                if (slot.CharacterId == 0u || slot.Status != PartyMemberStatus.Ghost
                    || IndexOf(_ghostCharacter, slot.CharacterId) >= 0
                    || !TryGetStatus(in previous, slot.CharacterId, out PartyMemberStatus before)
                    || before == PartyMemberStatus.Ghost)
                {
                    continue;
                }

                int free = IndexOf(_ghostCharacter, 0u);
                if (free >= 0)
                {
                    _ghostCharacter[free] = slot.CharacterId;
                    _ghostAt[free] = _clock.Now;
                }
            }
        }

        private void DropHealthOfNonMembers()
        {
            for (int i = 0; i < SLOTS; i++)
            {
                if (_hpEntity[i] != 0u && !IsMemberEntity(_hpEntity[i]))
                {
                    _hpEntity[i] = 0u;
                    _hp[i] = default;
                }
            }
        }

        private void ClearParty()
        {
            _hasParty = false;
            _party = default;
            for (int i = 0; i < SLOTS; i++)
            {
                _hpEntity[i] = 0u;
                _hp[i] = default;
                _ghostCharacter[i] = 0u;
                _ghostAt[i] = 0.0;
            }
        }

        private static int IndexOf(uint[] keys, uint key)
        {
            for (int i = 0; i < keys.Length; i++)
            {
                if (keys[i] == key)
                {
                    return i;
                }
            }

            return -1;
        }

        // Callers check and set their once-flag first, so the message string is only built the first time.
        private static void Warn(string what)
        {
            Debug.LogWarning("[ClientPartyStateMirror] " + what + "; logged once");
        }
    }
}
