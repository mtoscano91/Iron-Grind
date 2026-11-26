using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using IronGrind.CharacterPersistence;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.LootTableSystem;
using IronGrind.Networking;
using IronGrind.PartySystem;
using IronGrind.ServerLogic.PartyChat;
using IronGrind.ServerLogic.PartySystem;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace IronGrind.Tests.EditMode.PartyChat
{
    /// <summary>
    /// Party Chat Story 004: relay normal path and delivery set (TR-pc-004; CR-PC-1 steps 1-7, CR-PC-2, EC-PC-4;
    /// AC-PC-1, 3a, 3c, 4, 13).
    /// </summary>
    [TestFixture]
    internal sealed class PartyChat_Relay_Tests
    {
        private static readonly CharacterID CharA = new CharacterID(1u);
        private static readonly CharacterID CharB = new CharacterID(2u);
        private static readonly CharacterID CharC = new CharacterID(3u);
        private static readonly CharacterID CharD = new CharacterID(4u);
        private static readonly CharacterID CharE = new CharacterID(5u);
        private static readonly CharacterID CharF = new CharacterID(6u);
        private static readonly CharacterID CharG = new CharacterID(7u);
        private static readonly CharacterID CharH = new CharacterID(8u);

        private sealed class FakeParty : IPartyChatPartyReader
        {
            public readonly Dictionary<CharacterID, PartyID> PartyOf = new Dictionary<CharacterID, PartyID>();
            public readonly Dictionary<PartyID, List<CharacterID>> Members = new Dictionary<PartyID, List<CharacterID>>();
            public readonly HashSet<PartyID> Solo = new HashSet<PartyID>();
            public readonly Dictionary<CharacterID, PartyMemberStatus> Status = new Dictionary<CharacterID, PartyMemberStatus>();
            public int PartyIdReads;
            public int SoloReads;
            public int StatusReads;
            public int SnapshotReads;

            public int TotalReads => PartyIdReads + SoloReads + StatusReads + SnapshotReads;

            public void AddParty(uint id, bool solo, params CharacterID[] members)
            {
                var pid = new PartyID(id);
                Members[pid] = members.ToList();
                if (solo)
                {
                    Solo.Add(pid);
                }

                foreach (CharacterID m in members)
                {
                    PartyOf[m] = pid;
                    Status[m] = PartyMemberStatus.Online;
                }
            }

            public static EntityID EntityOf(CharacterID c) => new EntityID(c.RawValue + 1000u);

            public PartyID GetPartyID(CharacterID character)
            {
                PartyIdReads++;
                return PartyOf.TryGetValue(character, out PartyID p) ? p : PartyID.Uninitialized;
            }

            public bool IsSoloParty(PartyID partyId)
            {
                SoloReads++;
                return Solo.Contains(partyId);
            }

            public bool TryGetEntity(CharacterID character, out EntityID entity)
            {
                entity = EntityID.Invalid;
                return false;
            }

            public PartyMemberStatus GetMemberStatus(CharacterID character)
            {
                StatusReads++;

                // Unknown characters read as ineligible so a wrong lookup key cannot pass by default.
                return Status.TryGetValue(character, out PartyMemberStatus s) ? s : PartyMemberStatus.OutOfZone;
            }

            public int GetPartyMembersWithStatus(PartyID partyId, Span<PartyMemberStatusEntry> buffer)
            {
                SnapshotReads++;
                if (!Members.TryGetValue(partyId, out List<CharacterID> list))
                {
                    return 0;
                }

                for (int i = 0; i < buffer.Length; i++)
                {
                    buffer[i] = i < list.Count
                        ? new PartyMemberStatusEntry(list[i], EntityOf(list[i]), Status[list[i]])
                        : new PartyMemberStatusEntry(CharacterID.Invalid, EntityID.Invalid, PartyMemberStatus.Online);
                }

                return list.Count;
            }
        }

        private sealed class FakeNames : ICharacterNameLookup
        {
            public int Lookups;

            public bool TryGetCharacterName(CharacterID id, out string name)
            {
                Lookups++;
                name = "Name" + id.RawValue;
                return true;
            }
        }

        private sealed class FakeClients : IPartyClientResolver
        {
            public readonly List<CharacterID> Requested = new List<CharacterID>();

            public bool TryGetClient(CharacterID character, out uint clientId)
            {
                Requested.Add(character);
                clientId = ClientOf(character);
                return true;
            }
        }

        private sealed class RecordingOutbox : IClientMessageOutbox
        {
            public readonly List<(uint ClientId, ushort Type, byte[] Body, bool CapExempt)> Sent =
                new List<(uint, ushort, byte[], bool)>();

            public void Enqueue(uint clientId, ushort messageTypeId, ReadOnlySpan<byte> body, bool isCapExempt)
            {
                Sent.Add((clientId, messageTypeId, body.ToArray(), isCapExempt));
            }
        }

        private static uint ClientOf(CharacterID c) => 100u + c.RawValue;

        private FakeParty _party;
        private FakeNames _names;
        private FakeClients _clients;
        private RecordingOutbox _outbox;
        private PartyChatThrottle _throttle;
        private PartyChatService _service;
        private double _now;

        [SetUp]
        public void SetUp()
        {
            _now = 0.0;
            _party = new FakeParty();
            _party.AddParty(10u, false, CharA, CharB);
            _party.AddParty(11u, false, CharC, CharD);
            _party.AddParty(12u, true, CharE);
            _names = new FakeNames();
            _clients = new FakeClients();
            _outbox = new RecordingOutbox();
            _throttle = new PartyChatThrottle(() => _now, PartyChatThrottle.PARTY_CHAT_RATE_MAX_DEFAULT,
                PartyChatThrottle.PARTY_CHAT_RATE_WINDOW_SECONDS_DEFAULT);
            _service = new PartyChatService(_party, _names, _clients, _throttle, _outbox);
        }

        private void SendBytes(CharacterID sender, byte[] textBytes)
        {
            var buffer = new byte[PartyChatRequest.MaxBodySize];
            Assert.IsTrue(PartyChatRequest.TryWrite(textBytes, buffer, out int n));
            SendRaw(sender, new ReadOnlySpan<byte>(buffer, 0, n));
        }

        private void SendRaw(CharacterID sender, ReadOnlySpan<byte> body)
        {
            var context = new InboundRequestContext(ClientOf(sender), FakeParty.EntityOf(sender), sender,
                PartyChatRequest.MessageTypeId, 0u, 0u, false);
            _service.HandleRequest(in context, body);
        }

        private void Send(CharacterID sender, string text) => SendBytes(sender, Encoding.UTF8.GetBytes(text));

        private List<(uint ClientId, ushort Type, byte[] Body, bool CapExempt)> OfType(ushort type) =>
            _outbox.Sent.Where(s => s.Type == type).ToList();

        /// <summary>Sends valid messages from <paramref name="sender"/> and returns how many were relayed before throttling.</summary>
        private int CountRelaysBeforeThrottle(CharacterID sender)
        {
            int relayed = 0;
            for (int i = 0; i < PartyChatThrottle.PARTY_CHAT_RATE_MAX_DEFAULT + 1; i++)
            {
                int throttledBefore = OfType(PartyChatThrottled.MessageTypeId).Count;
                Send(sender, "hi");
                if (OfType(PartyChatThrottled.MessageTypeId).Count > throttledBefore)
                {
                    break;
                }

                relayed++;
            }

            return relayed;
        }

        // AC-1 ---------------------------------------------------------------------------------------------

        [Test]
        public void test_party_chat_relay_malformed_body_logs_and_touches_nothing()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("ChatMalformedPayload"));

            // Act
            SendRaw(CharA, new byte[] { 0x05 });

            // Assert
            Assert.AreEqual(0, _outbox.Sent.Count);
            Assert.AreEqual(0, _party.TotalReads);
            Assert.AreEqual(0, _names.Lookups);
            Assert.AreEqual(0, _clients.Requested.Count);
        }

        [Test]
        public void test_party_chat_relay_validation_failure_short_circuits_before_party_read()
        {
            // Act
            Send(CharA, string.Empty);

            // Assert
            Assert.AreEqual(0, _party.TotalReads);
            Assert.AreEqual(0, _names.Lookups);
            Assert.AreEqual(0, _clients.Requested.Count);
            Assert.AreEqual(1, _outbox.Sent.Count);
            Assert.AreEqual(PartyChatRejected.MessageTypeId, _outbox.Sent[0].Type);
        }

        [Test]
        public void test_party_chat_relay_throttled_request_reads_no_status_snapshot_name_or_client()
        {
            // Arrange
            for (int i = 0; i < PartyChatThrottle.PARTY_CHAT_RATE_MAX_DEFAULT; i++)
            {
                Send(CharA, "hi");
            }

            int statusReads = _party.StatusReads;
            int snapshotReads = _party.SnapshotReads;
            int lookups = _names.Lookups;
            int resolves = _clients.Requested.Count;

            // Act
            Send(CharA, "hi");

            // Assert
            Assert.AreEqual(1, OfType(PartyChatThrottled.MessageTypeId).Count);
            Assert.AreEqual(statusReads, _party.StatusReads);
            Assert.AreEqual(snapshotReads, _party.SnapshotReads);
            Assert.AreEqual(lookups, _names.Lookups);
            Assert.AreEqual(resolves, _clients.Requested.Count);
        }

        [Test]
        public void test_party_chat_relay_every_rejection_path_leaves_all_slots_free()
        {
            // Arrange: malformed, invalid content, ineligible sender (none may record a slot).
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("ChatMalformedPayload"));
            SendRaw(CharA, new byte[] { 0x05 });
            Send(CharA, string.Empty);
            _party.Status[CharA] = PartyMemberStatus.OutOfZone;
            Send(CharA, "hi");
            _party.Status[CharA] = PartyMemberStatus.Online;

            // Act
            int relayed = CountRelaysBeforeThrottle(CharA);

            // Assert
            Assert.AreEqual(PartyChatThrottle.PARTY_CHAT_RATE_MAX_DEFAULT, relayed);
        }

        [Test]
        public void test_party_chat_relay_throttled_request_does_not_consume_a_slot()
        {
            // Arrange: fill the window at t = 0, then throttle twice more at t = 0.
            for (int i = 0; i < PartyChatThrottle.PARTY_CHAT_RATE_MAX_DEFAULT + 2; i++)
            {
                Send(CharA, "hi");
            }

            Assert.AreEqual(2, OfType(PartyChatThrottled.MessageTypeId).Count);

            // Act: once the window has passed, a full window is free again.
            _now = PartyChatThrottle.PARTY_CHAT_RATE_WINDOW_SECONDS_DEFAULT;
            int relayed = CountRelaysBeforeThrottle(CharA);

            // Assert
            Assert.AreEqual(PartyChatThrottle.PARTY_CHAT_RATE_MAX_DEFAULT, relayed);
        }

        // AC-2 ---------------------------------------------------------------------------------------------

        [Test]
        public void test_party_chat_relay_reaches_both_party_members_with_sender_fields()
        {
            // Act
            Send(CharA, "hi");

            // Assert
            var messages = OfType(PartyChatMessage.MessageTypeId);
            Assert.AreEqual(2, messages.Count);
            Assert.AreEqual(2, _outbox.Sent.Count);
            CollectionAssert.AreEquivalent(new[] { ClientOf(CharA), ClientOf(CharB) },
                messages.Select(m => m.ClientId).ToArray());
            foreach (var m in messages)
            {
                Assert.IsTrue(PartyChatMessage.TryRead(m.Body, out uint entity, out string name,
                    out ReadOnlySpan<byte> text));
                Assert.AreEqual(FakeParty.EntityOf(CharA).RawValue, entity);
                Assert.AreEqual("Name1", name);
                Assert.AreEqual("hi", Encoding.UTF8.GetString(text));
                Assert.IsFalse(m.CapExempt);
            }
        }

        [Test]
        public void test_party_chat_relay_multibyte_text_is_relayed_byte_for_byte()
        {
            // Arrange: 2-, 3- and 4-byte UTF-8 sequences, 128 code points (the maximum).
            string text = string.Concat(Enumerable.Repeat("é✓\U0001F600a", 32));
            byte[] expected = Encoding.UTF8.GetBytes(text);

            // Act
            SendBytes(CharA, expected);

            // Assert
            var messages = OfType(PartyChatMessage.MessageTypeId);
            Assert.AreEqual(2, messages.Count);
            foreach (var m in messages)
            {
                Assert.IsTrue(PartyChatMessage.TryRead(m.Body, out _, out _, out ReadOnlySpan<byte> received));
                CollectionAssert.AreEqual(expected, received.ToArray());
            }

            CollectionAssert.AreEqual(messages[0].Body, messages[1].Body);
        }

        // AC-3 ---------------------------------------------------------------------------------------------

        [TestCase(true)]
        [TestCase(false)]
        public void test_party_chat_relay_dead_member_receives_and_dead_sender_may_send(bool deadIsSender)
        {
            // Arrange
            _party.Status[deadIsSender ? CharA : CharB] = PartyMemberStatus.Dead;

            // Act
            Send(CharA, "hi");

            // Assert
            CollectionAssert.AreEquivalent(new[] { ClientOf(CharA), ClientOf(CharB) },
                OfType(PartyChatMessage.MessageTypeId).Select(m => m.ClientId).ToArray());
        }

        // AC-4 / AC-5 ----------------------------------------------------------------------------------------

        [Test]
        public void test_party_chat_relay_ghost_and_out_of_zone_members_are_excluded_and_never_resolved()
        {
            // Arrange
            _party.AddParty(13u, false, CharF, CharG, CharH);
            _party.Status[CharG] = PartyMemberStatus.Ghost;
            _party.Status[CharH] = PartyMemberStatus.OutOfZone;

            // Act
            Send(CharF, "hi");

            // Assert
            Assert.AreEqual(1, _outbox.Sent.Count);
            Assert.AreEqual(ClientOf(CharF), _outbox.Sent[0].ClientId);
            Assert.AreEqual(PartyChatMessage.MessageTypeId, _outbox.Sent[0].Type);
            CollectionAssert.AreEqual(new[] { CharF }, _clients.Requested);
        }

        [Test]
        public void test_party_chat_relay_echo_only_relay_uses_a_throttle_slot()
        {
            // Arrange
            _party.Status[CharB] = PartyMemberStatus.Ghost;

            // Act
            int relayed = CountRelaysBeforeThrottle(CharA);

            // Assert
            Assert.AreEqual(PartyChatThrottle.PARTY_CHAT_RATE_MAX_DEFAULT, relayed);
            Assert.AreEqual(PartyChatThrottle.PARTY_CHAT_RATE_MAX_DEFAULT, OfType(PartyChatMessage.MessageTypeId).Count);
            Assert.IsTrue(OfType(PartyChatMessage.MessageTypeId).All(m => m.ClientId == ClientOf(CharA)));
            Assert.AreEqual(1, OfType(PartyChatThrottled.MessageTypeId).Count);
        }

        // AC-6 ---------------------------------------------------------------------------------------------

        [TestCase(PartyMemberStatus.OutOfZone)]
        [TestCase(PartyMemberStatus.Ghost)]
        public void test_party_chat_relay_ineligible_sender_is_rejected(PartyMemberStatus status)
        {
            // Arrange
            _party.Status[CharA] = status;

            // Act
            Send(CharA, "hi");

            // Assert
            Assert.AreEqual(1, _outbox.Sent.Count);
            Assert.AreEqual(PartyChatRejected.MessageTypeId, _outbox.Sent[0].Type);
            Assert.AreEqual(ClientOf(CharA), _outbox.Sent[0].ClientId);
            CollectionAssert.AreEqual(new[] { (byte)PartyChatRejectedReason.SenderNotEligible }, _outbox.Sent[0].Body);
            Assert.IsFalse(_outbox.Sent[0].CapExempt);
            Assert.AreEqual(0, _clients.Requested.Count);
        }

        [TestCase(PartyMemberStatus.OutOfZone)]
        [TestCase(PartyMemberStatus.Ghost)]
        public void test_party_chat_relay_ineligible_sender_uses_no_slot(PartyMemberStatus status)
        {
            // Arrange
            _party.Status[CharA] = status;
            Send(CharA, "hi");
            _party.Status[CharA] = PartyMemberStatus.Online;

            // Act
            int relayed = CountRelaysBeforeThrottle(CharA);

            // Assert
            Assert.AreEqual(PartyChatThrottle.PARTY_CHAT_RATE_MAX_DEFAULT, relayed);
        }

        // AC-7 ---------------------------------------------------------------------------------------------

        [Test]
        public void test_party_chat_relay_too_long_text_is_rejected_with_story_002_reason()
        {
            // Act
            Send(CharA, new string('a', 129));

            // Assert
            Assert.AreEqual(1, _outbox.Sent.Count);
            Assert.AreEqual(PartyChatRejected.MessageTypeId, _outbox.Sent[0].Type);
            CollectionAssert.AreEqual(new[] { (byte)PartyChatRejectedReason.MessageTooLong }, _outbox.Sent[0].Body);
            Assert.IsFalse(_outbox.Sent[0].CapExempt);
        }

        [Test]
        public void test_party_chat_relay_sixth_valid_send_is_throttled_and_relays_nothing()
        {
            // Arrange
            Send(CharA, new string('a', 129));
            for (int i = 0; i < PartyChatThrottle.PARTY_CHAT_RATE_MAX_DEFAULT; i++)
            {
                Send(CharA, "hi");
            }

            int messagesBefore = OfType(PartyChatMessage.MessageTypeId).Count;

            // Act
            Send(CharA, "hi");

            // Assert
            var throttled = OfType(PartyChatThrottled.MessageTypeId);
            Assert.AreEqual(1, throttled.Count);
            Assert.AreEqual(0, throttled[0].Body.Length);
            Assert.AreEqual(ClientOf(CharA), throttled[0].ClientId);
            Assert.IsFalse(throttled[0].CapExempt);
            Assert.AreEqual(messagesBefore, OfType(PartyChatMessage.MessageTypeId).Count);
        }

        [Test]
        public void test_party_chat_relay_other_party_and_solo_player_get_nothing()
        {
            // Act
            Send(CharA, "hi");
            Send(CharE, "hi"); // solo: silently discarded in Story 004

            // Assert
            Assert.IsFalse(_outbox.Sent.Any(s => s.ClientId == ClientOf(CharC) || s.ClientId == ClientOf(CharD)
                || s.ClientId == ClientOf(CharE)));
        }
    }

    /// <summary>Party Chat Story 004: <see cref="PartyRegistryChatReader"/> over a real <see cref="PartyRegistry"/>.</summary>
    [TestFixture]
    internal sealed class PartyChat_RegistryReader_Tests
    {
        private static readonly CharacterID CharA = new CharacterID(1u);
        private static readonly CharacterID CharB = new CharacterID(2u);
        private static readonly CharacterID CharC = new CharacterID(3u);

        private PartyRegistry _registry;
        private PartyRegistryChatReader _reader;

        private static PartySystemConfigValues Config()
        {
            return new PartySystemConfigValues(
                PartySystemConfigValues.MAX_PARTY_SIZE_DEFAULT,
                PartySystemConfigValues.XP_PARTY_DEDUCTION_RATE_DEFAULT,
                PartySystemConfigValues.LEVEL_RANGE_GATE_DEFAULT,
                PartySystemConfigValues.INVITE_TIMEOUT_SECONDS_DEFAULT,
                PartySystemConfigValues.INVITE_RETRY_SECONDS_DEFAULT,
                PartySystemConfigValues.RECONNECT_GRACE_SECONDS_DEFAULT,
                PartySystemConfigValues.HP_DELTA_THRESHOLD_FRACTION_DEFAULT,
                PartySystemConfigValues.DISBAND_TIMEOUT_SECONDS_DEFAULT);
        }

        private static EntityID EntityOf(CharacterID c) => new EntityID(c.RawValue + 1000u);

        [SetUp]
        public void SetUp()
        {
            _registry = new PartyRegistry(Config());
            _reader = new PartyRegistryChatReader(_registry);
            foreach (CharacterID c in new[] { CharA, CharB, CharC })
            {
                Assert.AreEqual(PartyRegistryResult.Ok, _registry.RegisterPlayer(c, EntityOf(c), out _));
            }
        }

        [Test]
        public void test_party_chat_registry_reader_null_registry_throws()
        {
            Assert.Throws<ArgumentNullException>(() => new PartyRegistryChatReader(null));
        }

        [Test]
        public void test_party_chat_registry_reader_unknown_party_is_not_solo()
        {
            Assert.IsFalse(_reader.IsSoloParty(PartyID.Uninitialized));
            Assert.AreEqual(PartyID.Uninitialized, _reader.GetPartyID(new CharacterID(99u)));
        }

        [Test]
        public void test_party_chat_registry_reader_try_get_entity_forwards_registry_binding()
        {
            // Act
            bool known = _reader.TryGetEntity(CharB, out EntityID entity);
            bool unknown = _reader.TryGetEntity(new CharacterID(99u), out EntityID none);

            // Assert
            Assert.IsTrue(known);
            Assert.AreEqual(EntityOf(CharB), entity);
            Assert.IsFalse(unknown);
            Assert.AreEqual(EntityID.Invalid, none);
        }

        [Test]
        public void test_party_chat_registry_reader_registered_player_is_in_a_solo_party()
        {
            // Act
            PartyID party = _reader.GetPartyID(CharC);

            // Assert
            Assert.AreNotEqual(PartyID.Uninitialized, party);
            Assert.IsTrue(_reader.IsSoloParty(party));
        }

        [Test]
        public void test_party_chat_registry_reader_two_member_party_snapshot_and_status()
        {
            // Arrange
            Assert.AreEqual(PartyRegistryResult.Ok, _registry.TryCreateParty(CharA, out PartyID party));
            Assert.AreEqual(PartyRegistryResult.Ok, _registry.TryAddMember(party, CharB));
            Span<PartyMemberStatusEntry> buffer = stackalloc PartyMemberStatusEntry[PartySystemConfigValues.MAX_PARTY_SIZE_MAX];

            // Act
            int count = _reader.GetPartyMembersWithStatus(_reader.GetPartyID(CharA), buffer);

            // Assert
            Assert.AreEqual(party, _reader.GetPartyID(CharB));
            Assert.IsFalse(_reader.IsSoloParty(party));
            Assert.AreEqual(2, count);
            Assert.AreEqual(CharA, buffer[0].CharacterID);
            Assert.AreEqual(EntityOf(CharA), buffer[0].EntityID);
            Assert.AreEqual(CharB, buffer[1].CharacterID);
            Assert.AreEqual(PartyMemberStatus.Online, _reader.GetMemberStatus(CharB));
        }
    }
}
