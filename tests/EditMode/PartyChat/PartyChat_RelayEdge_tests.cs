using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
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
    /// Party Chat Story 005: relay edge cases (CR-PC-1 steps 1, 3, 7; CR-PC-4; CR-PC-5; EC-PC-1, 2, 3, 7, 8, 10).
    /// </summary>
    [TestFixture]
    internal sealed class PartyChat_RelayEdge_Tests
    {
        private static readonly CharacterID CharA = new CharacterID(1u);
        private static readonly CharacterID CharB = new CharacterID(2u);
        private static readonly CharacterID CharC = new CharacterID(3u);
        private static readonly CharacterID CharE = new CharacterID(5u);

        internal enum NameMode { Missing, Empty, OverCap }

        internal enum NonRelayOutcome { Solo, TooLong, Spoof, Malformed, OutOfZoneSender }

        private sealed class FakeParty : IPartyChatPartyReader
        {
            public readonly Dictionary<CharacterID, PartyID> PartyOf = new Dictionary<CharacterID, PartyID>();
            public readonly Dictionary<PartyID, List<CharacterID>> Members = new Dictionary<PartyID, List<CharacterID>>();
            public readonly HashSet<PartyID> Solo = new HashSet<PartyID>();
            public readonly Dictionary<CharacterID, PartyMemberStatus> Status = new Dictionary<CharacterID, PartyMemberStatus>();
            public readonly Dictionary<CharacterID, EntityID> EntityMap = new Dictionary<CharacterID, EntityID>();

            public readonly Dictionary<CharacterID, EntityID> SnapshotEntityOverride = new Dictionary<CharacterID, EntityID>();
            public int GetPartyIdCalls;
            public int IsSoloCalls;
            public int GetMemberStatusCalls;
            public int GetMembersCalls;

            public int TotalReads => GetPartyIdCalls + IsSoloCalls + GetMemberStatusCalls + GetMembersCalls;

            public static EntityID EntityOf(CharacterID c) => new EntityID(c.RawValue + 1000u);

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

            public PartyID GetPartyID(CharacterID character)
            {
                GetPartyIdCalls++;
                return PartyOf.TryGetValue(character, out PartyID p) ? p : PartyID.Uninitialized;
            }

            public bool IsSoloParty(PartyID partyId)
            {
                IsSoloCalls++;
                return Solo.Contains(partyId);
            }

            public bool TryGetEntity(CharacterID character, out EntityID entity)
            {
                if (EntityMap.TryGetValue(character, out entity))
                {
                    return true;
                }

                entity = EntityID.Invalid;
                return false;
            }

            public PartyMemberStatus GetMemberStatus(CharacterID character)
            {
                GetMemberStatusCalls++;
                return Status.TryGetValue(character, out PartyMemberStatus s) ? s : PartyMemberStatus.OutOfZone;
            }

            public int GetPartyMembersWithStatus(PartyID partyId, Span<PartyMemberStatusEntry> buffer)
            {
                GetMembersCalls++;
                if (!Members.TryGetValue(partyId, out List<CharacterID> list))
                {
                    return 0;
                }

                for (int i = 0; i < buffer.Length; i++)
                {
                    buffer[i] = i < list.Count
                        ? new PartyMemberStatusEntry(list[i],
                            SnapshotEntityOverride.TryGetValue(list[i], out EntityID e) ? e : EntityOf(list[i]),
                            Status[list[i]])
                        : new PartyMemberStatusEntry(CharacterID.Invalid, EntityID.Invalid, PartyMemberStatus.Online);
                }

                return list.Count;
            }
        }

        private sealed class FakeNames : ICharacterNameLookup
        {
            public bool Found = true;
            public string Name;

            public bool TryGetCharacterName(CharacterID id, out string name)
            {
                name = Found ? (Name ?? "Name" + id.RawValue) : null;
                return Found;
            }
        }

        private sealed class FakeClients : IPartyClientResolver
        {
            public readonly HashSet<CharacterID> ReturnFalse = new HashSet<CharacterID>();
            public readonly HashSet<CharacterID> Throw = new HashSet<CharacterID>();
            public readonly List<CharacterID> Calls = new List<CharacterID>();

            public bool TryGetClient(CharacterID character, out uint clientId)
            {
                Calls.Add(character);
                clientId = ClientOf(character);
                if (Throw.Contains(character))
                {
                    throw new InvalidOperationException("resolver failure");
                }

                return !ReturnFalse.Contains(character);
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
        private PartyChatService _service;
        private double _now;

        [SetUp]
        public void SetUp()
        {
            _now = 0.0;
            _party = new FakeParty();
            _party.AddParty(10u, false, CharA, CharB);
            _party.AddParty(12u, true, CharE);
            _names = new FakeNames();
            _clients = new FakeClients();
            _outbox = new RecordingOutbox();
            var throttle = new PartyChatThrottle(() => _now, PartyChatThrottle.PARTY_CHAT_RATE_MAX_DEFAULT,
                PartyChatThrottle.PARTY_CHAT_RATE_WINDOW_SECONDS_DEFAULT);
            _service = new PartyChatService(_party, _names, _clients, throttle, _outbox);
        }

        private void SendRaw(CharacterID sender, EntityID envelopeEntity, ReadOnlySpan<byte> body)
        {
            var context = new InboundRequestContext(ClientOf(sender), envelopeEntity, sender,
                PartyChatRequest.MessageTypeId, 0u, 0u, false);
            _service.HandleRequest(in context, body);
        }

        private void SendAs(CharacterID sender, EntityID envelopeEntity, string text)
        {
            var buffer = new byte[PartyChatRequest.MaxBodySize];
            Assert.IsTrue(PartyChatRequest.TryWrite(Encoding.UTF8.GetBytes(text), buffer, out int n));
            SendRaw(sender, envelopeEntity, new ReadOnlySpan<byte>(buffer, 0, n));
        }

        private void Send(CharacterID sender, string text) => SendAs(sender, FakeParty.EntityOf(sender), text);

        private List<(uint ClientId, ushort Type, byte[] Body, bool CapExempt)> OfType(ushort type) =>
            _outbox.Sent.Where(s => s.Type == type).ToList();

        private List<(uint ClientId, ushort Type, byte[] Body, bool CapExempt)> MessagesTo(CharacterID c) =>
            _outbox.Sent.Where(s => s.Type == PartyChatMessage.MessageTypeId && s.ClientId == ClientOf(c)).ToList();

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

        private static string NameOf((uint ClientId, ushort Type, byte[] Body, bool CapExempt) message)
        {
            Assert.IsTrue(PartyChatMessage.TryRead(message.Body, out _, out string name, out _));
            return name;
        }

        // AC-1 ---------------------------------------------------------------------------------------------

        [Test]
        public void test_party_chat_relay_edge_spoofed_envelope_entity_logs_and_relays_nothing_and_uses_no_slot()
        {
            // Arrange
            _party.EntityMap[CharA] = new EntityID(7u);
            LogAssert.Expect(LogType.Warning, new Regex("ChatSpoofAttempt"));

            // Act
            SendAs(CharA, new EntityID(99u), "hi");

            // Assert: no reply, and the pipeline stopped before any further party read.
            Assert.AreEqual(0, _outbox.Sent.Count);
            Assert.AreEqual(0, _party.GetPartyIdCalls);
            Assert.AreEqual(0, _party.IsSoloCalls);
            Assert.AreEqual(0, _party.GetMemberStatusCalls);
            Assert.AreEqual(0, _party.GetMembersCalls);

            // Act: five valid sends (matching entity) relay, the sixth is throttled.
            _party.EntityMap[CharA] = FakeParty.EntityOf(CharA);
            int relayed = CountRelaysBeforeThrottle(CharA);

            // Assert
            Assert.AreEqual(PartyChatThrottle.PARTY_CHAT_RATE_MAX_DEFAULT, relayed);
            Assert.AreEqual(1, OfType(PartyChatThrottled.MessageTypeId).Count);
        }

        [Test]
        public void test_party_chat_relay_edge_matching_registry_entity_is_not_a_spoof()
        {
            // Arrange
            _party.EntityMap[CharA] = FakeParty.EntityOf(CharA);

            // Act
            Send(CharA, "hi");

            // Assert
            LogAssert.NoUnexpectedReceived();
            Assert.AreEqual(2, OfType(PartyChatMessage.MessageTypeId).Count);
        }

        [Test]
        public void test_party_chat_relay_edge_entity_not_in_registry_is_not_a_spoof_and_drops_silently()
        {
            // Arrange
            var stranger = new CharacterID(42u);

            // Act
            SendAs(stranger, new EntityID(99u), "hi");

            // Assert
            LogAssert.NoUnexpectedReceived();
            Assert.AreEqual(0, _outbox.Sent.Count);
        }

        // AC-2 ---------------------------------------------------------------------------------------------

        [Test]
        public void test_party_chat_relay_edge_solo_sender_gets_no_message_no_rejection_and_no_slot()
        {
            // Act
            Send(CharE, "hi");

            // Assert
            LogAssert.NoUnexpectedReceived();
            Assert.AreEqual(0, _outbox.Sent.Count);

            // Act: the party stops being solo; a full window is still free.
            _party.Solo.Clear();
            int relayed = CountRelaysBeforeThrottle(CharE);

            // Assert
            Assert.AreEqual(PartyChatThrottle.PARTY_CHAT_RATE_MAX_DEFAULT, relayed);
        }

        // AC-3 ---------------------------------------------------------------------------------------------

        [TestCase(NonRelayOutcome.Solo)]
        [TestCase(NonRelayOutcome.TooLong)]
        [TestCase(NonRelayOutcome.Spoof)]
        [TestCase(NonRelayOutcome.Malformed)]
        [TestCase(NonRelayOutcome.OutOfZoneSender)]
        public void test_party_chat_relay_edge_non_relay_outcome_replies_as_specified_and_uses_no_slot(
            NonRelayOutcome outcome)
        {
            // Arrange
            CharacterID sender = outcome == NonRelayOutcome.Solo ? CharE : CharA;
            if (outcome == NonRelayOutcome.Spoof)
            {
                _party.EntityMap[CharA] = new EntityID(7u);
                LogAssert.Expect(LogType.Warning, new Regex("ChatSpoofAttempt"));
            }
            else if (outcome == NonRelayOutcome.Malformed)
            {
                LogAssert.Expect(LogType.Warning, new Regex("ChatMalformedPayload"));
            }
            else if (outcome == NonRelayOutcome.OutOfZoneSender)
            {
                _party.Status[CharA] = PartyMemberStatus.OutOfZone;
            }

            // Act: exactly one request of the outcome under test.
            switch (outcome)
            {
                case NonRelayOutcome.TooLong:
                    // One code point above the cap; ASCII, so well under the byte cap.
                    Send(CharA, new string('a', PartyChatWireConstants.PARTY_CHAT_MAX_CODEPOINTS + 1));
                    break;
                case NonRelayOutcome.Spoof:
                    SendAs(CharA, new EntityID(99u), "hi");
                    break;
                case NonRelayOutcome.Malformed:
                    SendRaw(CharA, FakeParty.EntityOf(CharA), new byte[] { 0x05 });
                    break;
                default:
                    Send(sender, "hi");
                    break;
            }

            // Assert: reply
            bool expectsRejection = outcome == NonRelayOutcome.TooLong || outcome == NonRelayOutcome.OutOfZoneSender;
            Assert.AreEqual(expectsRejection ? 1 : 0, _outbox.Sent.Count);
            Assert.AreEqual(expectsRejection ? 1 : 0, OfType(PartyChatRejected.MessageTypeId).Count);
            Assert.AreEqual(0, OfType(PartyChatMessage.MessageTypeId).Count);
            if (expectsRejection)
            {
                Assert.AreEqual(ClientOf(sender), _outbox.Sent[0].ClientId);
            }

            if (outcome == NonRelayOutcome.OutOfZoneSender)
            {
                Assert.AreEqual((byte)PartyChatRejectedReason.SenderNotEligible, _outbox.Sent[0].Body[0]);
            }

            // Act: restore the world; a full window must still be free.
            _party.Solo.Clear();
            _party.EntityMap[CharA] = FakeParty.EntityOf(CharA);
            _party.Status[CharA] = PartyMemberStatus.Online;
            int relayed = CountRelaysBeforeThrottle(sender);

            // Assert: no slot was used.
            Assert.AreEqual(PartyChatThrottle.PARTY_CHAT_RATE_MAX_DEFAULT, relayed);
        }

        [Test]
        public void test_party_chat_relay_edge_spoof_with_malformed_body_logs_only_the_spoof()
        {
            // Arrange
            _party.EntityMap[CharA] = new EntityID(7u);
            LogAssert.Expect(LogType.Warning, new Regex("ChatSpoofAttempt"));

            // Act
            SendRaw(CharA, new EntityID(99u), new byte[] { 0x05 });

            // Assert: no ChatMalformedPayload (the spoof check runs before decode).
            LogAssert.NoUnexpectedReceived();
            Assert.AreEqual(0, _outbox.Sent.Count);
        }

        [Test]
        public void test_party_chat_relay_edge_sender_with_invalid_snapshot_entity_counts_as_absent_and_uses_no_slot()
        {
            // Arrange
            _party.SnapshotEntityOverride[CharA] = EntityID.Invalid;

            // Act
            Send(CharA, "hi");

            // Assert
            LogAssert.NoUnexpectedReceived();
            Assert.AreEqual(0, _outbox.Sent.Count);

            // Act
            _party.SnapshotEntityOverride.Clear();
            int relayed = CountRelaysBeforeThrottle(CharA);

            // Assert
            Assert.AreEqual(PartyChatThrottle.PARTY_CHAT_RATE_MAX_DEFAULT, relayed);
        }

        // AC-4 ---------------------------------------------------------------------------------------------

        [TestCase(NameMode.Missing)]
        [TestCase(NameMode.Empty)]
        [TestCase(NameMode.OverCap)]
        public void test_party_chat_relay_edge_missing_name_uses_unknown_placeholder_with_one_log(NameMode mode)
        {
            // Arrange
            _names.Found = mode != NameMode.Missing;
            _names.Name = mode == NameMode.Empty ? string.Empty : new string('x', EntityState.MaxNameBytes + 1);
            LogAssert.Expect(LogType.Warning, new Regex("ChatSenderNameMissing"));

            // Act
            Send(CharA, "hi");

            // Assert: the one expected log is the only one.
            LogAssert.NoUnexpectedReceived();
            var messages = OfType(PartyChatMessage.MessageTypeId);
            Assert.AreEqual(2, messages.Count);
            CollectionAssert.AreEquivalent(new[] { ClientOf(CharA), ClientOf(CharB) },
                messages.Select(m => m.ClientId).ToArray());
            foreach (var m in messages)
            {
                Assert.AreEqual("[Unknown]", NameOf(m));
            }
        }

        [Test]
        public void test_party_chat_relay_edge_present_name_logs_nothing()
        {
            // Act
            Send(CharA, "hi");

            // Assert
            LogAssert.NoUnexpectedReceived();
            Assert.AreEqual("Name1", NameOf(OfType(PartyChatMessage.MessageTypeId)[0]));
        }

        // AC-5 ---------------------------------------------------------------------------------------------

        [Test]
        public void test_party_chat_relay_edge_throwing_resolver_for_one_recipient_is_isolated_and_logged()
        {
            // Arrange
            _party.AddParty(20u, false, CharA, CharB, CharC);
            _clients.Throw.Add(CharB);
            LogAssert.Expect(LogType.Warning, new Regex("ChatRecipientSendFailed"));

            // Act
            Send(CharA, "hi");

            // Assert
            Assert.AreEqual(1, MessagesTo(CharA).Count);
            Assert.AreEqual(0, MessagesTo(CharB).Count);
            Assert.AreEqual(1, MessagesTo(CharC).Count);
            Assert.AreEqual(0, OfType(PartyChatRejected.MessageTypeId).Count);

            // Assert: the slot was used (four more relay, the sixth overall is throttled).
            _clients.Throw.Clear();
            Assert.AreEqual(PartyChatThrottle.PARTY_CHAT_RATE_MAX_DEFAULT - 1, CountRelaysBeforeThrottle(CharA));
        }

        [Test]
        public void test_party_chat_relay_edge_dead_sender_with_throwing_recipient_still_echoes_and_uses_slot()
        {
            // Arrange
            _party.AddParty(20u, false, CharA, CharB, CharC);
            _party.Status[CharA] = PartyMemberStatus.Dead;
            _clients.Throw.Add(CharB);
            LogAssert.Expect(LogType.Warning, new Regex("ChatRecipientSendFailed"));

            // Act
            Send(CharA, "hi");

            // Assert
            LogAssert.NoUnexpectedReceived();
            Assert.AreEqual(1, MessagesTo(CharA).Count);
            Assert.AreEqual(0, MessagesTo(CharB).Count);
            Assert.AreEqual(1, MessagesTo(CharC).Count);
            Assert.AreEqual(0, OfType(PartyChatRejected.MessageTypeId).Count);

            // Assert: the slot was used.
            _clients.Throw.Clear();
            Assert.AreEqual(PartyChatThrottle.PARTY_CHAT_RATE_MAX_DEFAULT - 1, CountRelaysBeforeThrottle(CharA));
        }

        [Test]
        public void test_party_chat_relay_edge_dead_recipient_with_throwing_resolver_is_attempted_and_isolated()
        {
            // Arrange
            _party.AddParty(20u, false, CharA, CharB, CharC);
            _party.Status[CharB] = PartyMemberStatus.Dead;
            _clients.Throw.Add(CharB);
            LogAssert.Expect(LogType.Warning, new Regex("ChatRecipientSendFailed"));

            // Act
            Send(CharA, "hi");

            // Assert
            LogAssert.NoUnexpectedReceived();
            CollectionAssert.Contains(_clients.Calls, CharB);
            Assert.AreEqual(1, MessagesTo(CharA).Count);
            Assert.AreEqual(0, MessagesTo(CharB).Count);
            Assert.AreEqual(1, MessagesTo(CharC).Count);
        }

        [Test]
        public void test_party_chat_relay_edge_throwing_resolver_for_the_sender_skips_only_the_echo()
        {
            // Arrange
            _party.AddParty(20u, false, CharA, CharB, CharC);
            _clients.Throw.Add(CharA);
            LogAssert.Expect(LogType.Warning, new Regex("ChatRecipientSendFailed"));

            // Act
            Send(CharA, "hi");

            // Assert
            LogAssert.NoUnexpectedReceived();
            Assert.AreEqual(0, MessagesTo(CharA).Count);
            Assert.AreEqual(1, MessagesTo(CharB).Count);
            Assert.AreEqual(1, MessagesTo(CharC).Count);

            // Assert: the slot was used.
            _clients.Throw.Clear();
            Assert.AreEqual(PartyChatThrottle.PARTY_CHAT_RATE_MAX_DEFAULT - 1, CountRelaysBeforeThrottle(CharA));
        }

        [Test]
        public void test_party_chat_relay_edge_throwing_resolver_for_every_recipient_logs_each_and_uses_the_slot()
        {
            // Arrange
            _party.AddParty(20u, false, CharA, CharB, CharC);
            _clients.Throw.Add(CharA);
            _clients.Throw.Add(CharB);
            _clients.Throw.Add(CharC);
            LogAssert.Expect(LogType.Warning, new Regex("ChatRecipientSendFailed"));
            LogAssert.Expect(LogType.Warning, new Regex("ChatRecipientSendFailed"));
            LogAssert.Expect(LogType.Warning, new Regex("ChatRecipientSendFailed"));

            // Act
            Send(CharA, "hi");

            // Assert
            LogAssert.NoUnexpectedReceived();
            Assert.AreEqual(0, _outbox.Sent.Count);

            // Assert: exactly one slot was used (four more relays fit, the fifth further send is throttled).
            _clients.Throw.Clear();
            Assert.AreEqual(PartyChatThrottle.PARTY_CHAT_RATE_MAX_DEFAULT - 1, CountRelaysBeforeThrottle(CharA));
        }

        [TestCase(PartyMemberStatus.OutOfZone)]
        [TestCase(PartyMemberStatus.Ghost)]
        public void test_party_chat_relay_edge_ineligible_recipient_gets_nothing_and_is_never_resolved(
            PartyMemberStatus status)
        {
            // Arrange
            _party.AddParty(20u, false, CharA, CharB, CharC);
            _party.Status[CharB] = status;

            // Act
            Send(CharA, "hi");

            // Assert
            LogAssert.NoUnexpectedReceived();
            Assert.AreEqual(0, MessagesTo(CharB).Count);
            CollectionAssert.DoesNotContain(_clients.Calls, CharB);
            Assert.AreEqual(1, MessagesTo(CharA).Count);
            Assert.AreEqual(1, MessagesTo(CharC).Count);
        }

        [Test]
        public void test_party_chat_relay_edge_false_resolver_for_one_recipient_is_skipped_silently()
        {
            // Arrange
            _party.AddParty(20u, false, CharA, CharB, CharC);
            _clients.ReturnFalse.Add(CharB);

            // Act
            Send(CharA, "hi");

            // Assert
            LogAssert.NoUnexpectedReceived();
            Assert.AreEqual(1, MessagesTo(CharA).Count);
            Assert.AreEqual(0, MessagesTo(CharB).Count);
            Assert.AreEqual(1, MessagesTo(CharC).Count);
            Assert.AreEqual(0, OfType(PartyChatRejected.MessageTypeId).Count);
            Assert.AreEqual(PartyChatThrottle.PARTY_CHAT_RATE_MAX_DEFAULT - 1, CountRelaysBeforeThrottle(CharA));
        }

        [Test]
        public void test_party_chat_relay_edge_all_resolves_failing_relays_nothing_but_uses_the_slot()
        {
            // Arrange
            _party.AddParty(20u, false, CharA, CharB, CharC);
            _clients.ReturnFalse.Add(CharA);
            _clients.ReturnFalse.Add(CharB);
            _clients.ReturnFalse.Add(CharC);

            // Act: five sends all fail to deliver, the sixth is throttled.
            int relayed = CountRelaysBeforeThrottle(CharA);

            // Assert
            Assert.AreEqual(PartyChatThrottle.PARTY_CHAT_RATE_MAX_DEFAULT, relayed);
            Assert.AreEqual(0, OfType(PartyChatMessage.MessageTypeId).Count);
            Assert.AreEqual(0, OfType(PartyChatRejected.MessageTypeId).Count);
            Assert.AreEqual(1, OfType(PartyChatThrottled.MessageTypeId).Count);
        }

        // AC-6 ---------------------------------------------------------------------------------------------

        [Test]
        public void test_party_chat_relay_edge_empty_snapshot_drops_silently_and_uses_no_slot()
        {
            // Arrange
            var pid = new PartyID(10u);
            List<CharacterID> original = _party.Members[pid];
            _party.Members.Remove(pid);

            // Act
            Send(CharA, "hi");

            // Assert
            LogAssert.NoUnexpectedReceived();
            Assert.AreEqual(0, _outbox.Sent.Count);

            // Act
            _party.Members[pid] = original;
            int relayed = CountRelaysBeforeThrottle(CharA);

            // Assert
            Assert.AreEqual(PartyChatThrottle.PARTY_CHAT_RATE_MAX_DEFAULT, relayed);
        }

        [Test]
        public void test_party_chat_relay_edge_sender_missing_from_snapshot_drops_silently_and_uses_no_slot()
        {
            // Arrange
            var pid = new PartyID(10u);
            List<CharacterID> original = _party.Members[pid];
            _party.Status[CharC] = PartyMemberStatus.Online;
            _party.Members[pid] = new List<CharacterID> { CharB, CharC };

            // Act
            Send(CharA, "hi");

            // Assert
            LogAssert.NoUnexpectedReceived();
            Assert.AreEqual(0, _outbox.Sent.Count);

            // Act
            _party.Members[pid] = original;
            int relayed = CountRelaysBeforeThrottle(CharA);

            // Assert
            Assert.AreEqual(PartyChatThrottle.PARTY_CHAT_RATE_MAX_DEFAULT, relayed);
        }

        // AC-7 ---------------------------------------------------------------------------------------------

        [Test]
        public void test_party_chat_relay_edge_no_history_newly_resolved_recipient_gets_nothing_until_next_message()
        {
            // Arrange: C is in the party but has no connection yet (reconnecting).
            _party.AddParty(20u, false, CharA, CharB, CharC);
            _clients.ReturnFalse.Add(CharC);
            Send(CharA, "first");

            // Act: C reconnects.
            _clients.ReturnFalse.Remove(CharC);

            // Assert: nothing replayed.
            Assert.AreEqual(0, MessagesTo(CharC).Count);

            // Act
            Send(CharA, "second");

            // Assert
            var received = MessagesTo(CharC);
            Assert.AreEqual(1, received.Count);
            Assert.IsTrue(PartyChatMessage.TryRead(received[0].Body, out _, out _, out ReadOnlySpan<byte> text));
            Assert.AreEqual("second", Encoding.UTF8.GetString(text));
        }

        // AC-8 ---------------------------------------------------------------------------------------------

        [Test]
        public void test_party_chat_relay_edge_message_and_throttled_to_same_client_in_one_tick_are_both_sent_in_order()
        {
            // Arrange: A has four of five slots used.
            for (int i = 0; i < PartyChatThrottle.PARTY_CHAT_RATE_MAX_DEFAULT - 1; i++)
            {
                Send(CharA, "hi");
            }

            _outbox.Sent.Clear();

            // Act: two requests at the same fake clock time.
            Send(CharA, "fifth");
            Send(CharA, "sixth");

            // Assert
            var toA = _outbox.Sent.Where(s => s.ClientId == ClientOf(CharA)).ToList();
            Assert.AreEqual(2, toA.Count);
            Assert.AreEqual(PartyChatMessage.MessageTypeId, toA[0].Type);
            Assert.AreEqual(PartyChatThrottled.MessageTypeId, toA[1].Type);
            Assert.AreEqual(1, MessagesTo(CharB).Count);
        }
    }
}
