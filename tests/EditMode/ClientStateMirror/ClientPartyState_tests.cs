using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using IronGrind.CharacterStats;
using IronGrind.Client.Mirrors;
using IronGrind.Client.Session;
using IronGrind.Networking;
using IronGrind.PartySystem;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;

namespace IronGrind.Tests.EditMode.ClientStateMirror
{
    /// <summary>Client State Mirror Story 010: the client party state (party-panel.md Gap D / OQ-PP-4).</summary>
    [TestFixture]
    internal sealed class ClientPartyState_Tests
    {
        private const uint SERVER_TICK = 500u;
        private const uint PARTY = 40u;
        private const uint OTHER_PARTY = 41u;
        private const uint ALICE = 1u; // character ids; entity ids are 100 + character id
        private const uint BOB = 2u;
        private const uint CARA = 3u;
        private const uint STRANGER_ENTITY = 999u;

        private sealed class FakeClock : IClientSessionClock
        {
            public double Now { get; set; }
        }

        private FakeClock _clock;
        private ClientPartyStateMirror _party;
        private int _changed;
        private readonly List<uint> _disbanded = new List<uint>();
        private readonly List<uint> _health = new List<uint>();
        private int _invites;

        [SetUp]
        public void SetUp()
        {
            _clock = new FakeClock { Now = 0.0 };
            _party = new ClientPartyStateMirror(_clock);
            ResetCounts();
            _party.PartyChanged += () => _changed++;
            _party.Disbanded += id => _disbanded.Add(id);
            _party.MemberHealthChanged += id => _health.Add(id);
            _party.InviteReceived += () => _invites++;
        }

        // ---------- builders ----------

        private static uint Entity(uint character) => 100u + character;

        private static PartyMemberSlot Member(uint character, PartyMemberStatus status = PartyMemberStatus.Online)
            => new PartyMemberSlot(character, Entity(character), 10, status, true);

        private static byte[] State(uint partyId, uint sequence, bool solo, params PartyMemberSlot[] members)
        {
            var slots = new PartyMemberSlot[PartyStateUpdate.SlotCount];
            Array.Copy(members, slots, members.Length);
            var update = new PartyStateUpdate(partyId, sequence, solo, (byte)members.Length, 0, 0,
                slots[0], slots[1], slots[2], slots[3]);
            var body = new byte[PartyStateUpdate.BodySize];
            Assert.That(update.Write(body), Is.True);
            return body;
        }

        private static byte[] Disband(uint partyId)
        {
            var body = new byte[PartyDisbanded.BodySize];
            new PartyDisbanded(partyId).Write(body);
            return body;
        }

        private static byte[] Health(uint entityId, int hp)
        {
            var body = new byte[PartyMemberHealthUpdate.BodySize];
            BatchSubMessageCodec.WritePartyMemberHealthUpdateBody(body, new PartyMemberHealthUpdate(new EntityID(entityId), hp, 100, 20, 50));
            return body;
        }

        private static byte[] Invite(uint inviter, uint expiry)
        {
            var message = new PartyInviteReceived(inviter, Entity(inviter), "Dara", 12, expiry);
            var body = new byte[message.GetBodySize()];
            Assert.That(message.Write(body, out _), Is.True);
            return body;
        }

        private void Apply(byte[] state) => _party.OnPartyStateUpdate(SERVER_TICK, state);

        private void ResetCounts()
        {
            _changed = 0;
            _disbanded.Clear();
            _health.Clear();
            _invites = 0;
        }

        // ---------- construction ----------

        [Test]
        public void test_party_mirror_ctor_null_clock_throws()
        {
            Assert.Throws<ArgumentNullException>(() => new ClientPartyStateMirror(null));
        }

        [Test]
        public void test_party_mirror_new_instance_has_no_party()
        {
            Assert.That(_party.IsInParty, Is.False);
            Assert.That(_party.HasParty, Is.False);
            Assert.That(_party.HasReceivedInvite, Is.False);
            Assert.That(_party.TryGetMemberHealth(Entity(ALICE), out _), Is.False);
            Assert.That(_party.TryGetMemberHealth(0u, out _), Is.False);
            Assert.That(_party.TryGetGhostStamp(0u, out _), Is.False);
            Assert.Throws<ArgumentOutOfRangeException>(() => _party.GetMember(0));
        }

        // ---------- AC State + stale check ----------

        [Test]
        public void test_party_mirror_first_update_applied_and_raises_once()
        {
            Apply(State(PARTY, 5u, false, Member(ALICE), Member(BOB)));

            Assert.That(_party.HasParty, Is.True);
            Assert.That(_party.Party.PartyId, Is.EqualTo(PARTY));
            Assert.That(_party.Party.SequenceId, Is.EqualTo(5u));
            Assert.That(_party.GetMember(1).CharacterId, Is.EqualTo(BOB));
            Assert.Throws<ArgumentOutOfRangeException>(() => _party.GetMember(2));
            Assert.That(_changed, Is.EqualTo(1));
        }

        [Test]
        public void test_party_mirror_older_sequence_same_party_dropped()
        {
            Apply(State(PARTY, 5u, false, Member(ALICE), Member(BOB), Member(CARA)));
            ResetCounts();

            Apply(State(PARTY, 4u, false, Member(ALICE), Member(BOB)));

            Assert.That(_party.Party.SequenceId, Is.EqualTo(5u));
            Assert.That(_party.Party.MemberCount, Is.EqualTo(3));
            Assert.That(_changed, Is.Zero);
        }

        [Test]
        public void test_party_mirror_same_sequence_dropped()
        {
            Apply(State(PARTY, 5u, false, Member(ALICE), Member(BOB)));
            ResetCounts();

            Apply(State(PARTY, 5u, false, Member(ALICE), Member(BOB), Member(CARA)));

            Assert.That(_party.Party.MemberCount, Is.EqualTo(2));
            Assert.That(_changed, Is.Zero);
        }

        [Test]
        public void test_party_mirror_newer_sequence_applied_across_wraparound()
        {
            Apply(State(PARTY, uint.MaxValue, false, Member(ALICE), Member(BOB)));
            ResetCounts();

            Apply(State(PARTY, 1u, false, Member(ALICE), Member(BOB), Member(CARA)));

            Assert.That(_party.Party.SequenceId, Is.EqualTo(1u));
            Assert.That(_changed, Is.EqualTo(1));
        }

        [Test]
        public void test_party_mirror_new_party_id_applied_even_with_lower_sequence()
        {
            Apply(State(PARTY, 9u, false, Member(ALICE), Member(BOB)));
            ResetCounts();

            Apply(State(OTHER_PARTY, 1u, true, Member(ALICE)));

            Assert.That(_party.Party.PartyId, Is.EqualTo(OTHER_PARTY));
            Assert.That(_party.IsInParty, Is.False);
            Assert.That(_changed, Is.EqualTo(1));
        }

        // ---------- AC IsInParty ----------

        [Test]
        public void test_party_mirror_solo_party_is_not_in_party()
        {
            Apply(State(PARTY, 1u, true, Member(ALICE)));
            Assert.That(_party.IsInParty, Is.False);
        }

        [Test]
        public void test_party_mirror_three_members_is_in_party()
        {
            Apply(State(PARTY, 1u, false, Member(ALICE), Member(BOB), Member(CARA)));
            Assert.That(_party.IsInParty, Is.True);
        }

        [Test]
        public void test_party_mirror_non_solo_with_one_member_is_not_in_party()
        {
            Apply(State(PARTY, 1u, false, Member(ALICE)));
            Assert.That(_party.IsInParty, Is.False);
        }

        // ---------- AC Disband ----------

        [Test]
        public void test_party_mirror_disband_raises_before_clearing_then_clears()
        {
            Apply(State(PARTY, 3u, false, Member(ALICE), Member(BOB, PartyMemberStatus.Online)));
            _clock.Now = 4.0;
            Apply(State(PARTY, 4u, false, Member(ALICE), Member(BOB, PartyMemberStatus.Ghost)));
            _party.OnPartyMemberHealthUpdate(SERVER_TICK, Health(Entity(ALICE), 80));
            ResetCounts();
            uint seenOther = 0u;
            bool inPartyDuringEvent = false;
            bool hasPartyDuringEvent = false;
            int changedDuringEvent = -1;
            _party.Disbanded += _ =>
            {
                seenOther = _party.GetMember(1).CharacterId;
                inPartyDuringEvent = _party.IsInParty;
                hasPartyDuringEvent = _party.HasParty;
                changedDuringEvent = _changed;
            };

            _party.OnPartyDisbanded(SERVER_TICK, Disband(PARTY));

            Assert.That(_disbanded, Is.EqualTo(new[] { PARTY }));
            Assert.That(seenOther, Is.EqualTo(BOB));
            Assert.That(inPartyDuringEvent, Is.True);
            Assert.That(hasPartyDuringEvent, Is.True);
            Assert.That(changedDuringEvent, Is.Zero, "Disbanded fires before PartyChanged");
            Assert.That(_party.IsInParty, Is.False);
            Assert.That(_party.HasParty, Is.False);
            Assert.That(_party.TryGetMemberHealth(Entity(ALICE), out _), Is.False);
            Assert.That(_party.TryGetGhostStamp(BOB, out _), Is.False);
            Assert.That(_changed, Is.EqualTo(1));
        }

        [Test]
        public void test_party_mirror_disband_for_other_party_ignored_and_warns_once()
        {
            Apply(State(PARTY, 3u, false, Member(ALICE), Member(BOB)));
            ResetCounts();
            LogAssert.Expect(LogType.Warning, new Regex(@"\[ClientPartyStateMirror\] ignoring PartyDisbanded for party 41 \(cached 40\); logged once"));

            _party.OnPartyDisbanded(SERVER_TICK, Disband(OTHER_PARTY));
            _party.OnPartyDisbanded(SERVER_TICK, Disband(OTHER_PARTY));

            Assert.That(_party.IsInParty, Is.True);
            Assert.That(_changed, Is.Zero);
            Assert.That(_disbanded, Is.Empty);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_party_mirror_disband_with_no_party_ignored_and_warns()
        {
            LogAssert.Expect(LogType.Warning, new Regex(@"ignoring PartyDisbanded for party 40 \(no party cached\)"));

            _party.OnPartyDisbanded(SERVER_TICK, Disband(PARTY));

            Assert.That(_party.HasParty, Is.False);
            Assert.That(_changed, Is.Zero);
            Assert.That(_disbanded, Is.Empty);
            LogAssert.NoUnexpectedReceived();
        }

        // ---------- AC HP ----------

        [Test]
        public void test_party_mirror_member_health_stored_and_raises()
        {
            Apply(State(PARTY, 1u, false, Member(ALICE), Member(BOB)));

            _party.OnPartyMemberHealthUpdate(SERVER_TICK, Health(Entity(BOB), 42));
            _party.OnPartyMemberHealthUpdate(SERVER_TICK, Health(Entity(BOB), 41));

            Assert.That(_party.TryGetMemberHealth(Entity(BOB), out PartyMemberHealthUpdate hp), Is.True);
            Assert.That(hp.CurrentHP, Is.EqualTo(41));
            Assert.That(hp.MaxHP, Is.EqualTo(100));
            Assert.That(hp.CurrentMP, Is.EqualTo(20));
            Assert.That(hp.MaxMP, Is.EqualTo(50));
            Assert.That(_health, Is.EqualTo(new[] { Entity(BOB), Entity(BOB) }));
        }

        [Test]
        public void test_party_mirror_non_member_health_ignored_silently()
        {
            Apply(State(PARTY, 1u, false, Member(ALICE), Member(BOB)));

            _party.OnPartyMemberHealthUpdate(SERVER_TICK, Health(STRANGER_ENTITY, 42));

            Assert.That(_party.TryGetMemberHealth(STRANGER_ENTITY, out _), Is.False);
            Assert.That(_health, Is.Empty);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_party_mirror_health_with_no_party_ignored()
        {
            _party.OnPartyMemberHealthUpdate(SERVER_TICK, Health(Entity(ALICE), 42));

            Assert.That(_party.TryGetMemberHealth(Entity(ALICE), out _), Is.False);
            Assert.That(_health, Is.Empty);
        }

        [Test]
        public void test_party_mirror_member_leaving_drops_health_entry()
        {
            Apply(State(PARTY, 1u, false, Member(ALICE), Member(BOB), Member(CARA)));
            _party.OnPartyMemberHealthUpdate(SERVER_TICK, Health(Entity(BOB), 42));
            _party.OnPartyMemberHealthUpdate(SERVER_TICK, Health(Entity(CARA), 43));

            Apply(State(PARTY, 2u, false, Member(ALICE), Member(CARA)));

            Assert.That(_party.TryGetMemberHealth(Entity(BOB), out _), Is.False);
            Assert.That(_party.TryGetMemberHealth(Entity(CARA), out PartyMemberHealthUpdate hp), Is.True);
            Assert.That(hp.CurrentHP, Is.EqualTo(43));
        }

        [Test]
        public void test_party_mirror_slot_with_entity_zero_gets_no_health()
        {
            var outOfZone = new PartyMemberSlot(BOB, 0u, 10, PartyMemberStatus.OutOfZone, true);
            Apply(State(PARTY, 1u, false, Member(ALICE), outOfZone));

            _party.OnPartyMemberHealthUpdate(SERVER_TICK, Health(Entity(BOB), 42));

            Assert.That(_party.TryGetMemberHealth(Entity(BOB), out _), Is.False);
            Assert.That(_party.TryGetMemberHealth(0u, out _), Is.False);
            Assert.That(_health, Is.Empty);
        }

        [Test]
        public void test_party_mirror_four_members_all_get_health()
        {
            const uint DAN = 4u;
            Apply(State(PARTY, 1u, false, Member(ALICE), Member(BOB), Member(CARA), Member(DAN)));

            foreach (uint c in new[] { ALICE, BOB, CARA, DAN })
            {
                _party.OnPartyMemberHealthUpdate(SERVER_TICK, Health(Entity(c), (int)c));
            }

            foreach (uint c in new[] { ALICE, BOB, CARA, DAN })
            {
                Assert.That(_party.TryGetMemberHealth(Entity(c), out PartyMemberHealthUpdate hp), Is.True, "member " + c);
                Assert.That(hp.CurrentHP, Is.EqualTo((int)c));
            }
        }

        // ---------- AC Ghost stamps ----------

        [Test]
        public void test_party_mirror_member_turning_ghost_is_stamped_once()
        {
            Apply(State(PARTY, 1u, false, Member(ALICE), Member(BOB)));
            _clock.Now = 10.0;
            Apply(State(PARTY, 2u, false, Member(ALICE), Member(BOB, PartyMemberStatus.Ghost)));
            _clock.Now = 20.0;
            Apply(State(PARTY, 3u, false, Member(ALICE), Member(BOB, PartyMemberStatus.Ghost), Member(CARA)));

            Assert.That(_party.TryGetGhostStamp(BOB, out double at), Is.True);
            Assert.That(at, Is.EqualTo(10.0));
            Assert.That(_party.TryGetGhostStamp(ALICE, out _), Is.False);
        }

        [Test]
        public void test_party_mirror_ghost_returning_online_removes_stamp()
        {
            Apply(State(PARTY, 1u, false, Member(ALICE), Member(BOB)));
            Apply(State(PARTY, 2u, false, Member(ALICE), Member(BOB, PartyMemberStatus.Ghost)));

            Apply(State(PARTY, 3u, false, Member(ALICE), Member(BOB)));

            Assert.That(_party.TryGetGhostStamp(BOB, out _), Is.False);
        }

        [Test]
        public void test_party_mirror_first_snapshot_with_ghost_member_has_no_stamp()
        {
            _clock.Now = 5.0;
            Apply(State(PARTY, 7u, false, Member(ALICE), Member(BOB, PartyMemberStatus.Ghost)));
            _clock.Now = 6.0;
            Apply(State(PARTY, 8u, false, Member(ALICE), Member(BOB, PartyMemberStatus.Ghost), Member(CARA)));

            Assert.That(_party.TryGetGhostStamp(BOB, out _), Is.False);
        }

        [Test]
        public void test_party_mirror_ghost_member_leaving_removes_stamp()
        {
            Apply(State(PARTY, 1u, false, Member(ALICE), Member(BOB), Member(CARA)));
            Apply(State(PARTY, 2u, false, Member(ALICE), Member(BOB, PartyMemberStatus.Ghost), Member(CARA)));

            Apply(State(PARTY, 3u, false, Member(ALICE), Member(CARA)));

            Assert.That(_party.TryGetGhostStamp(BOB, out _), Is.False);
        }

        [Test]
        public void test_party_mirror_new_member_arriving_as_ghost_has_no_stamp()
        {
            Apply(State(PARTY, 1u, false, Member(ALICE), Member(BOB)));

            Apply(State(PARTY, 2u, false, Member(ALICE), Member(BOB), Member(CARA, PartyMemberStatus.Ghost)));

            Assert.That(_party.TryGetGhostStamp(CARA, out _), Is.False);
        }

        [Test]
        public void test_party_mirror_stale_update_does_not_stamp()
        {
            Apply(State(PARTY, 5u, false, Member(ALICE), Member(BOB)));

            Apply(State(PARTY, 4u, false, Member(ALICE), Member(BOB, PartyMemberStatus.Ghost)));

            Assert.That(_party.TryGetGhostStamp(BOB, out _), Is.False);
        }

        // ---------- AC Received invite ----------

        [Test]
        public void test_party_mirror_invite_stored_and_raised_on_every_arrival()
        {
            _party.OnPartyInviteReceived(SERVER_TICK, Invite(BOB, 900u));
            _party.OnPartyInviteReceived(SERVER_TICK, Invite(BOB, 900u));

            Assert.That(_party.HasReceivedInvite, Is.True);
            Assert.That(_party.ReceivedInvite.InviterCharacterId, Is.EqualTo(BOB));
            Assert.That(_party.ReceivedInvite.InviterName, Is.EqualTo("Dara"));
            Assert.That(_party.ReceivedInvite.InviteExpiryTick, Is.EqualTo(900u));
            Assert.That(_invites, Is.EqualTo(2));
        }

        [Test]
        public void test_party_mirror_newer_invite_replaces_stored_one()
        {
            _party.OnPartyInviteReceived(SERVER_TICK, Invite(BOB, 900u));
            _party.OnPartyInviteReceived(SERVER_TICK, Invite(CARA, 950u));

            Assert.That(_party.ReceivedInvite.InviterCharacterId, Is.EqualTo(CARA));
            Assert.That(_party.ReceivedInvite.InviteExpiryTick, Is.EqualTo(950u));
        }

        [Test]
        public void test_party_mirror_clear_received_invite()
        {
            _party.OnPartyInviteReceived(SERVER_TICK, Invite(BOB, 900u));
            ResetCounts();

            _party.ClearReceivedInvite();

            Assert.That(_party.HasReceivedInvite, Is.False);
            Assert.That(_party.ReceivedInvite.InviterCharacterId, Is.Zero);
            Assert.That(_party.ReceivedInvite.InviterName, Is.Null);
            Assert.That(_changed + _invites, Is.Zero);
        }

        // ---------- AC Zone exit ----------

        [Test]
        public void test_party_mirror_zone_exit_clears_everything_and_raises()
        {
            Apply(State(PARTY, 1u, false, Member(ALICE), Member(BOB)));
            Apply(State(PARTY, 2u, false, Member(ALICE), Member(BOB, PartyMemberStatus.Ghost)));
            _party.OnPartyMemberHealthUpdate(SERVER_TICK, Health(Entity(ALICE), 42));
            _party.OnPartyInviteReceived(SERVER_TICK, Invite(CARA, 900u));
            ResetCounts();

            _party.OnZoneExit();

            Assert.That(_party.IsInParty, Is.False);
            Assert.That(_party.HasParty, Is.False);
            Assert.That(_party.HasReceivedInvite, Is.False);
            Assert.That(_party.TryGetMemberHealth(Entity(ALICE), out _), Is.False);
            Assert.That(_party.TryGetGhostStamp(BOB, out _), Is.False);
            Assert.That(_changed, Is.EqualTo(1));
        }

        [Test]
        public void test_party_mirror_zone_exit_with_nothing_cached_raises_nothing()
        {
            _party.OnPartyInviteReceived(SERVER_TICK, Invite(CARA, 900u));
            ResetCounts();

            _party.OnZoneExit();

            Assert.That(_party.HasReceivedInvite, Is.False);
            Assert.That(_changed, Is.Zero);
        }

        [Test]
        public void test_party_mirror_after_exit_first_snapshot_applies_with_no_stamp()
        {
            Apply(State(PARTY, 9u, false, Member(ALICE), Member(BOB)));
            _party.OnZoneExit();

            Apply(State(PARTY, 3u, false, Member(ALICE), Member(BOB, PartyMemberStatus.Ghost)));

            Assert.That(_party.Party.SequenceId, Is.EqualTo(3u));
            Assert.That(_party.TryGetGhostStamp(BOB, out _), Is.False);
        }

        // ---------- AC Malformed ----------

        [Test]
        public void test_party_mirror_malformed_bodies_ignored_and_warn_once_per_type()
        {
            Apply(State(PARTY, 1u, false, Member(ALICE), Member(BOB)));
            ResetCounts();
            LogAssert.Expect(LogType.Warning, new Regex(@"\[ClientPartyStateMirror\] ignoring a malformed PartyStateUpdate body \(3 bytes\)"));
            LogAssert.Expect(LogType.Warning, new Regex(@"ignoring a malformed PartyDisbanded body \(2 bytes\)"));
            LogAssert.Expect(LogType.Warning, new Regex(@"ignoring a malformed PartyMemberHealthUpdate body \(5 bytes\)"));
            LogAssert.Expect(LogType.Warning, new Regex(@"ignoring a malformed PartyInviteReceived body \(4 bytes\)"));

            for (int i = 0; i < 2; i++)
            {
                _party.OnPartyStateUpdate(SERVER_TICK, new byte[3]);
                _party.OnPartyDisbanded(SERVER_TICK, new byte[2]);
                _party.OnPartyMemberHealthUpdate(SERVER_TICK, new byte[5]);
                _party.OnPartyInviteReceived(SERVER_TICK, new byte[4]);
            }

            Assert.That(_party.Party.SequenceId, Is.EqualTo(1u));
            Assert.That(_party.IsInParty, Is.True);
            Assert.That(_party.HasReceivedInvite, Is.False);
            Assert.That(_changed + _disbanded.Count + _health.Count + _invites, Is.Zero);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_party_mirror_member_count_over_slots_is_malformed()
        {
            byte[] body = State(PARTY, 1u, false, Member(ALICE), Member(BOB));
            body[9] = 5;
            LogAssert.Expect(LogType.Warning, new Regex(@"ignoring a malformed PartyStateUpdate body"));

            _party.OnPartyStateUpdate(SERVER_TICK, body);

            Assert.That(_party.HasParty, Is.False);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_party_mirror_unknown_status_applied_and_warns_once()
        {
            byte[] first = State(PARTY, 1u, false, Member(ALICE), Member(BOB));
            first[PartyStateUpdate.HeaderSize + PartyMemberSlot.WireSize + 9] = 200;
            byte[] second = State(PARTY, 2u, false, Member(ALICE), Member(BOB));
            second[PartyStateUpdate.HeaderSize + 9] = 201;
            LogAssert.Expect(LogType.Warning, new Regex(@"\[ClientPartyStateMirror\] PartyStateUpdate 40 had an unknown member status \(read as Online\); logged once"));

            Apply(first);
            Apply(second);

            Assert.That(_party.Party.SequenceId, Is.EqualTo(2u));
            Assert.That(_party.GetMember(0).Status, Is.EqualTo(PartyMemberStatus.Online));
            Assert.That(_changed, Is.EqualTo(2));
            LogAssert.NoUnexpectedReceived();
        }

        // ---------- code review additions ----------

        [Test]
        public void test_party_mirror_disband_warning_shared_between_other_party_and_no_party()
        {
            // Arrange
            Apply(State(PARTY, 3u, false, Member(ALICE), Member(BOB)));
            LogAssert.Expect(LogType.Warning, new Regex(@"ignoring PartyDisbanded for party 41 \(cached 40\)"));

            // Act
            _party.OnPartyDisbanded(SERVER_TICK, Disband(OTHER_PARTY));
            _party.OnZoneExit();
            _party.OnPartyDisbanded(SERVER_TICK, Disband(PARTY));

            // Assert: one warning for the message type, whichever way it mismatched
            Assert.That(_disbanded, Is.Empty);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_party_mirror_stale_update_with_unknown_status_does_not_warn()
        {
            // Arrange
            Apply(State(PARTY, 5u, false, Member(ALICE), Member(BOB)));
            byte[] stale = State(PARTY, 4u, false, Member(ALICE), Member(BOB));
            stale[PartyStateUpdate.HeaderSize + 9] = 200;
            ResetCounts();

            // Act
            Apply(stale);

            // Assert
            Assert.That(_party.Party.SequenceId, Is.EqualTo(5u));
            Assert.That(_changed, Is.Zero);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_party_mirror_party_id_change_stamps_member_seen_turning_ghost()
        {
            // Arrange: the previous snapshot (another party id) showed Bob Online
            Apply(State(PARTY, 5u, false, Member(ALICE), Member(BOB)));
            _clock.Now = 12.0;

            // Act
            Apply(State(OTHER_PARTY, 1u, false, Member(ALICE), Member(BOB, PartyMemberStatus.Ghost)));

            // Assert
            Assert.That(_party.TryGetGhostStamp(BOB, out double at), Is.True);
            Assert.That(at, Is.EqualTo(12.0));
        }

        [Test]
        public void test_party_mirror_disband_then_snapshot_with_ghost_has_no_stamp()
        {
            // Arrange
            Apply(State(PARTY, 5u, false, Member(ALICE), Member(BOB)));
            _party.OnPartyDisbanded(SERVER_TICK, Disband(PARTY));
            _clock.Now = 12.0;

            // Act: the cache was cleared, so there is no previous status to compare with
            Apply(State(OTHER_PARTY, 1u, false, Member(ALICE), Member(BOB, PartyMemberStatus.Ghost)));

            // Assert
            Assert.That(_party.TryGetGhostStamp(BOB, out _), Is.False);
        }

        [Test]
        public void test_party_mirror_stale_update_keeps_health_entries()
        {
            // Arrange
            Apply(State(PARTY, 5u, false, Member(ALICE), Member(BOB)));
            _party.OnPartyMemberHealthUpdate(SERVER_TICK, Health(Entity(BOB), 42));
            ResetCounts();

            // Act
            Apply(State(PARTY, 4u, false, Member(ALICE), Member(CARA)));

            // Assert
            Assert.That(_party.TryGetMemberHealth(Entity(BOB), out PartyMemberHealthUpdate hp), Is.True);
            Assert.That(hp.CurrentHP, Is.EqualTo(42));
            Assert.That(_changed, Is.Zero);
        }

        [Test]
        public void test_party_mirror_party_id_change_keeps_health_of_staying_members_only()
        {
            // Arrange
            Apply(State(PARTY, 5u, false, Member(ALICE), Member(BOB), Member(CARA)));
            _party.OnPartyMemberHealthUpdate(SERVER_TICK, Health(Entity(BOB), 42));
            _party.OnPartyMemberHealthUpdate(SERVER_TICK, Health(Entity(CARA), 43));

            // Act
            Apply(State(OTHER_PARTY, 1u, false, Member(ALICE), Member(CARA)));

            // Assert
            Assert.That(_party.TryGetMemberHealth(Entity(BOB), out _), Is.False);
            Assert.That(_party.TryGetMemberHealth(Entity(CARA), out PartyMemberHealthUpdate hp), Is.True);
            Assert.That(hp.CurrentHP, Is.EqualTo(43));
        }

        [Test]
        public void test_party_mirror_warnings_remain_once_after_zone_exit()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex(@"ignoring a malformed PartyStateUpdate body"));

            // Act
            _party.OnPartyStateUpdate(SERVER_TICK, new byte[3]);
            _party.OnZoneExit();
            _party.OnPartyStateUpdate(SERVER_TICK, new byte[3]);

            // Assert
            Assert.That(_party.HasParty, Is.False);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_party_mirror_get_member_out_of_range_throws()
        {
            // Arrange
            Apply(State(PARTY, 1u, false, Member(ALICE), Member(BOB)));

            // Act / Assert
            Assert.Throws<ArgumentOutOfRangeException>(() => _party.GetMember(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => _party.GetMember(2));
            Assert.That(_party.GetMember(0).CharacterId, Is.EqualTo(ALICE));
        }

        // ---------- codec ----------

        [Test]
        public void test_party_health_body_reader_round_trips()
        {
            var original = new PartyMemberHealthUpdate(new EntityID(123u), 7, 80, -1, 30);
            var body = new byte[PartyMemberHealthUpdate.BodySize + 2];
            BatchSubMessageCodec.WritePartyMemberHealthUpdateBody(body, original);

            Assert.That(BatchSubMessageCodec.TryReadPartyMemberHealthUpdateBody(body, out PartyMemberHealthUpdate decoded), Is.True);
            Assert.That(decoded, Is.EqualTo(original));
        }

        [Test]
        public void test_party_health_body_reader_short_body_returns_false()
        {
            Assert.That(BatchSubMessageCodec.TryReadPartyMemberHealthUpdateBody(new byte[PartyMemberHealthUpdate.BodySize - 1], out _), Is.False);
        }

        // ---------- AC No allocation ----------

        [Test]
        public void test_party_mirror_handlers_do_not_allocate()
        {
            byte[] a = State(PARTY, 1u, false, Member(ALICE), Member(BOB));
            byte[] b = State(PARTY, 2u, false, Member(ALICE), Member(BOB, PartyMemberStatus.Ghost));
            byte[] c = State(PARTY, 3u, false, Member(ALICE), Member(BOB));
            byte[] disband = Disband(PARTY);
            byte[] health = Health(Entity(BOB), 42);
            Apply(a);
            Apply(b);
            Apply(c);
            _party.OnPartyMemberHealthUpdate(SERVER_TICK, health);
            _party.OnPartyDisbanded(SERVER_TICK, disband);
            _party.OnZoneExit();
            Apply(a);
            ResetCounts();
            _health.Capacity = 2048; // the test listener must not allocate inside the measured loop

            // b records a Ghost stamp, c removes it, the second c is stale
            Assert.That(() => _party.OnPartyStateUpdate(SERVER_TICK, b), Is.Not.AllocatingGCMemory());
            Assert.That(_party.TryGetGhostStamp(BOB, out _), Is.True);
            Assert.That(() => _party.OnPartyStateUpdate(SERVER_TICK, c), Is.Not.AllocatingGCMemory());
            Assert.That(_party.TryGetGhostStamp(BOB, out _), Is.False);
            Assert.That(() => _party.OnPartyStateUpdate(SERVER_TICK, c), Is.Not.AllocatingGCMemory());
            Assert.That(() =>
            {
                for (int i = 0; i < 1000; i++)
                {
                    _party.OnPartyMemberHealthUpdate(SERVER_TICK, health);
                }
            }, Is.Not.AllocatingGCMemory());
            Assert.That(() => _party.OnPartyDisbanded(SERVER_TICK, disband), Is.Not.AllocatingGCMemory());
            Assert.That(_party.HasParty, Is.False);
            Assert.That(() => _party.OnZoneExit(), Is.Not.AllocatingGCMemory());
            Assert.That(() => { _ = _party.IsInParty; }, Is.Not.AllocatingGCMemory());
            // OnPartyInviteReceived is not checked: the codec decodes the inviter name into a string, once per invite.
        }
    }
}
