using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using IronGrind.Authentication;
using IronGrind.CharacterPersistence;
using IronGrind.CharacterStats;
using IronGrind.Client.Requests;
using IronGrind.Client.Session;
using IronGrind.Currency;
using IronGrind.Networking;
using IronGrind.SkillSystem;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Constraints;
using Is =UnityEngine.TestTools.Constraints.Is;

namespace IronGrind.Tests.EditMode.ClientStateMirror
{
    /// <summary>
    /// Client State Mirror Story 004: the session send API, the delivery class function, the five client request senders,
    /// the not-entered warning and the no-allocation rule.
    /// </summary>
    [TestFixture]
    internal sealed class ClientRequestSenders_Tests
    {
        private const uint LOCAL_ID = 7u;
        private const uint SERVER_TICK = 500u;
        private const int ENVELOPE = ServerMessageEnvelope.WireSize;
        private const int CLIENT_ENVELOPE = ClientEntityMessageEnvelope.WireSize;
        private const ushort UNKNOWN_TYPE = 0xEEEE;
        private static readonly byte[] Token = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 };
        private static readonly Regex NotEnteredWarning = new Regex("not sent by .*: the zone session is not Entered");

        private sealed class CapturingTransport : IZoneClientTransport
        {
            public IZoneClientTransportListener Listener;
            public readonly byte[] Last = new byte[256];
            public int LastLength;
            public int SendCount;

            public void SetListener(IZoneClientTransportListener listener) { Listener = listener; }
            public void Start(string host, ushort port) { }
            public void Stop() { }

            public void Send(ReadOnlySpan<byte> message)
            {
                message.CopyTo(Last);
                LastLength = message.Length;
                SendCount++;
            }

            public ReadOnlySpan<byte> LastMessage => new ReadOnlySpan<byte>(Last, 0, LastLength);

            public void Reset()
            {
                SendCount = 0;
                LastLength = 0;
            }
        }

        private sealed class FakeLogin : IZoneLoginService
        {
            private readonly Queue<Action<LoginResponse>> _pending = new Queue<Action<LoginResponse>>();
            public void Login(string username, string password, byte[] token, Action<LoginResponse> onDone) { _pending.Enqueue(onDone); }
            public void Complete() { _pending.Dequeue()(LoginResponse.ForSuccess((byte[])Token.Clone(), new CharacterID(7u), new ZoneID(3u), 7777)); }
        }

        private sealed class FakeClock : IClientSessionClock
        {
            public double Now { get; set; }
        }

        private CapturingTransport _transport;
        private FakeLogin _login;
        private FakeClock _clock;
        private ClientZoneSession _session;

        [SetUp]
        public void SetUp()
        {
            _transport = new CapturingTransport();
            _login = new FakeLogin();
            _clock = new FakeClock();
            _session = new ClientZoneSession(new ClientZoneSessionConfig { GatewayBaseUrl = "https://127.0.0.1:8443" },
                _login, _transport, _clock, null);
        }

        private static byte[] Identity(uint id, uint tick)
        {
            var message = new byte[LocalPlayerIdentity.WireSize];
            MessageEnvelopeCodec.Write(message, new ServerMessageEnvelope(LocalPlayerIdentity.MessageTypeId, 1u, tick));
            LocalPlayerIdentityCodec.WriteBody(message.AsSpan(ENVELOPE), new LocalPlayerIdentity(new EntityID(id)));
            return message;
        }

        private static byte[] SnapshotFragment(uint tick)
        {
            var payload = new byte[8];
            var message = new byte[ENVELOPE + ZoneStateSnapshotFragment.HeaderSize + payload.Length];
            MessageEnvelopeCodec.Write(message, new ServerMessageEnvelope(ZoneStateSnapshotFragment.MessageTypeId, 2u, tick));
            ZoneStateSnapshotFragmentCodec.WriteBody(message.AsSpan(ENVELOPE), new ZoneStateSnapshotFragment(100u, 1, 0), payload);
            return message;
        }

        private void Feed(byte[] message) => _transport.Listener.OnMessageReceived(message);

        private void Connect()
        {
            _session.Begin("alice", "pw");
            _login.Complete();
            _transport.Listener.OnConnected();
        }

        private void Enter()
        {
            Connect();
            Feed(Identity(LOCAL_ID, SERVER_TICK));
            Feed(SnapshotFragment(SERVER_TICK));
            Assert.That(_session.State, Is.EqualTo(ClientZoneSessionState.Entered));
            _transport.Reset();
        }

        private ClientEntityMessageEnvelope ReadEnvelope()
        {
            Assert.That(MessageEnvelopeCodec.TryRead(_transport.LastMessage, out ClientEntityMessageEnvelope envelope), Is.True);
            return envelope;
        }

        // ---------- session send API ----------

        [Test]
        public void test_request_senders_session_entered_sends_client_envelope_then_body()
        {
            Enter();
            byte[] body = { 9, 8, 7 };

            bool sent = _session.TrySendRequest(0xE050, body);

            Assert.That(sent, Is.True);
            Assert.That(_transport.SendCount, Is.EqualTo(1));
            Assert.That(_transport.LastLength, Is.EqualTo(CLIENT_ENVELOPE + 3));
            ClientEntityMessageEnvelope envelope = ReadEnvelope();
            Assert.That(envelope.MessageTypeId, Is.EqualTo((ushort)0xE050));
            Assert.That(envelope.ServerTickNumber, Is.EqualTo(SERVER_TICK));
            Assert.That(envelope.SenderEntityId, Is.EqualTo(LOCAL_ID));
            Assert.That(envelope.SequenceNumber, Is.GreaterThan(0u));
            Assert.That(_transport.Last[CLIENT_ENVELOPE], Is.EqualTo((byte)9));
            Assert.That(_transport.Last[CLIENT_ENVELOPE + 2], Is.EqualTo((byte)7));
        }

        [Test]
        public void test_request_senders_session_sequence_increases_with_each_send()
        {
            Enter();

            _session.TrySendRequest(0xE050, new byte[1]);
            uint first = ReadEnvelope().SequenceNumber;
            _session.TrySendRequest(0xE050, new byte[1]);
            uint second = ReadEnvelope().SequenceNumber;

            Assert.That(second, Is.EqualTo(first + 1u));
        }

        [Test]
        public void test_request_senders_session_connecting_sends_nothing_and_returns_false()
        {
            _session.Begin("alice", "pw");
            _login.Complete();
            Assert.That(_session.State, Is.EqualTo(ClientZoneSessionState.Connecting));

            bool sent = _session.TrySendRequest(0xE050, new byte[1]);

            Assert.That(sent, Is.False);
            Assert.That(_transport.SendCount, Is.EqualTo(0));
        }

        [Test]
        public void test_request_senders_session_awaiting_entry_sends_nothing_and_returns_false()
        {
            Connect();
            Feed(Identity(LOCAL_ID, SERVER_TICK));
            Assert.That(_session.State, Is.EqualTo(ClientZoneSessionState.AwaitingEntry));
            _transport.Reset();

            bool sent = _session.TrySendRequest(0xE050, new byte[1]);

            Assert.That(sent, Is.False);
            Assert.That(_transport.SendCount, Is.EqualTo(0));
        }

        [Test]
        public void test_request_senders_session_body_over_64_bytes_returns_false_and_keeps_the_sequence()
        {
            // Arrange
            Enter();
            _session.TrySendRequest(0xE050, new byte[1]);
            uint before = ReadEnvelope().SequenceNumber;
            _transport.Reset();

            // Act
            bool oversized = _session.TrySendRequest(0xE050, new byte[65]);
            int countAfterOversized = _transport.SendCount;
            bool atLimit = _session.TrySendRequest(0xE050, new byte[64]);

            // Assert
            Assert.That(oversized, Is.False);
            Assert.That(countAfterOversized, Is.EqualTo(0));
            Assert.That(atLimit, Is.True);
            Assert.That(_transport.LastLength, Is.EqualTo(CLIENT_ENVELOPE + 64));
            Assert.That(ReadEnvelope().SequenceNumber, Is.EqualTo(before + 1u), "the rejected send consumed no sequence number");
        }

        [Test]
        public void test_request_senders_session_reconnecting_and_ended_send_nothing()
        {
            // Arrange: entered, then the connection drops (the reconnect login stays pending)
            Enter();
            _transport.Listener.OnDisconnected();
            Assert.That(_session.State, Is.EqualTo(ClientZoneSessionState.Reconnecting));

            // Act / Assert: reconnecting
            Assert.That(_session.TrySendRequest(0xE050, new byte[1]), Is.False);
            Assert.That(_transport.SendCount, Is.EqualTo(0));

            // Act / Assert: ended
            _session.Leave();
            Assert.That(_session.State, Is.EqualTo(ClientZoneSessionState.Ended));
            Assert.That(_session.TrySendRequest(0xE050, new byte[1]), Is.False);
            Assert.That(_transport.SendCount, Is.EqualTo(0));
        }

        [Test]
        public void test_request_senders_session_sequence_shared_with_heartbeat_keeps_increasing()
        {
            // Arrange
            Enter();
            _session.TrySendRequest(0xE050, new byte[1]);
            uint first = ReadEnvelope().SequenceNumber;

            // Act: idle long enough for one heartbeat, then another request
            _clock.Now = HeartbeatActivityTracker.HEARTBEAT_INTERVAL_SECONDS;
            _session.Update();
            Assert.That(MessageEnvelopeCodec.TryRead(_transport.LastMessage, out ServerMessageEnvelope heartbeat), Is.True);
            Assert.That(heartbeat.MessageTypeId, Is.EqualTo(HeartbeatMessage.MessageTypeId));
            _session.TrySendRequest(0xE050, new byte[1]);
            uint second = ReadEnvelope().SequenceNumber;

            // Assert
            Assert.That(heartbeat.SequenceNumber, Is.EqualTo(first + 1u));
            Assert.That(second, Is.EqualTo(first + 2u));
        }

        // ---------- delivery class ----------

        [Test]
        public void test_request_senders_delivery_skill_cast_request_is_unreliable()
        {
            Assert.That(ZoneClientDelivery.ForMessageType(SkillCastRequest.MessageTypeId), Is.EqualTo(ZoneClientDeliveryClass.Unreliable));
        }

        [Test]
        public void test_request_senders_delivery_r_od_requests_and_entry_messages_are_reliable()
        {
            Assert.That(ZoneClientDelivery.ForMessageType(SetTarget.MessageTypeId), Is.EqualTo(ZoneClientDeliveryClass.Reliable));
            Assert.That(ZoneClientDelivery.ForMessageType(SetAutoAttack.MessageTypeId), Is.EqualTo(ZoneClientDeliveryClass.Reliable));
            Assert.That(ZoneClientDelivery.ForMessageType(UseItemRequest.MessageTypeId), Is.EqualTo(ZoneClientDeliveryClass.Reliable));
            Assert.That(ZoneClientDelivery.ForMessageType(SetActionBarLayout.MessageTypeId), Is.EqualTo(ZoneClientDeliveryClass.Reliable));
            Assert.That(ZoneClientDelivery.ForMessageType(ZoneEntryAck.MessageTypeId), Is.EqualTo(ZoneClientDeliveryClass.Reliable));
            Assert.That(ZoneClientDelivery.ForMessageType(SessionHandshake.MessageTypeId), Is.EqualTo(ZoneClientDeliveryClass.Reliable));
        }

        [Test]
        public void test_request_senders_delivery_heartbeat_is_unreliable()
        {
            Assert.That(ZoneClientDelivery.ForMessageType(HeartbeatMessage.MessageTypeId), Is.EqualTo(ZoneClientDeliveryClass.Unreliable));
        }

        [Test]
        public void test_request_senders_delivery_unknown_id_is_reliable()
        {
            Assert.That(MessageRoutingRegistry.TryGetEntry(UNKNOWN_TYPE, out _), Is.False);
            Assert.That(ZoneClientDelivery.ForMessageType(UNKNOWN_TYPE), Is.EqualTo(ZoneClientDeliveryClass.Reliable));
        }

        // ---------- senders ----------

        [Test]
        public void test_request_senders_skill_cast_encodes_caster_skill_target_and_server_tick()
        {
            Enter();
            var sender = new ClientSkillCastRequestSender(_session);

            sender.SendSkillCastRequest(new SkillID(12u), 99u);

            Assert.That(_transport.SendCount, Is.EqualTo(1));
            ClientEntityMessageEnvelope envelope = ReadEnvelope();
            Assert.That(envelope.MessageTypeId, Is.EqualTo(SkillCastRequest.MessageTypeId));
            Assert.That(envelope.SenderEntityId, Is.EqualTo(LOCAL_ID));
            Assert.That(SkillCastRequestCodec.TryReadBody(_transport.LastMessage.Slice(CLIENT_ENVELOPE), out SkillCastRequest request), Is.True);
            Assert.That(request.CasterEntityId, Is.EqualTo(LOCAL_ID));
            Assert.That(request.SkillId, Is.EqualTo(12u));
            Assert.That(request.TargetEntityId, Is.EqualTo(99u));
            Assert.That(request.ClientTickNumber, Is.EqualTo(SERVER_TICK));
            Assert.That(request.ClientTickNumber, Is.EqualTo(envelope.ServerTickNumber));
        }

        [Test]
        public void test_request_senders_use_item_encodes_request_id_item_and_quantity_one()
        {
            Enter();
            var sender = new ClientUseItemRequestSender(_session);

            sender.SendUseItemRequest(31u, new ItemID(4001u));

            Assert.That(_transport.SendCount, Is.EqualTo(1));
            ClientEntityMessageEnvelope envelope = ReadEnvelope();
            Assert.That(envelope.MessageTypeId, Is.EqualTo(UseItemRequest.MessageTypeId));
            Assert.That(envelope.SenderEntityId, Is.EqualTo(LOCAL_ID));
            Assert.That(UseItemRequest.TryRead(_transport.LastMessage.Slice(CLIENT_ENVELOPE), out UseItemRequest request), Is.True);
            Assert.That(request.RequestId, Is.EqualTo(31u));
            Assert.That(request.ItemId, Is.EqualTo(4001u));
            Assert.That(request.Quantity, Is.EqualTo((byte)1));
        }

        [Test]
        public void test_request_senders_auto_attack_encodes_the_enabled_flag()
        {
            Enter();
            var sender = new ClientAutoAttackRequestSender(_session);

            sender.SendSetAutoAttack(true);

            Assert.That(_transport.SendCount, Is.EqualTo(1));
            Assert.That(SetAutoAttackCodec.TryRead(_transport.LastMessage, out ClientEntityMessageEnvelope envelope, out bool enabled), Is.True);
            Assert.That(envelope.MessageTypeId, Is.EqualTo(SetAutoAttack.MessageTypeId));
            Assert.That(envelope.SenderEntityId, Is.EqualTo(LOCAL_ID));
            Assert.That(enabled, Is.True);

            sender.SendSetAutoAttack(false);

            Assert.That(SetAutoAttackCodec.TryRead(_transport.LastMessage, out _, out bool disabled), Is.True);
            Assert.That(disabled, Is.False);
        }

        [Test]
        public void test_request_senders_action_bar_layout_encodes_the_full_layout()
        {
            Enter();
            var sender = new ClientActionBarLayoutSender(_session);
            var slots = new ActionSlot[ActionBarLayout.SLOT_COUNT];
            slots[0] = new ActionSlot(ActionSlotKind.Skill, 12u);
            slots[5] = new ActionSlot(ActionSlotKind.Potion, 4001u);
            ActionBarLayout layout = new ActionBarLayout(slots, true);

            sender.SendLayout(in layout);

            Assert.That(_transport.SendCount, Is.EqualTo(1));
            Assert.That(_transport.LastLength, Is.EqualTo(SetActionBarLayout.WireSize));
            Assert.That(SetActionBarLayoutCodec.TryRead(_transport.LastMessage, out ClientEntityMessageEnvelope envelope,
                out ActionBarLayout read, out _), Is.True);
            Assert.That(envelope.MessageTypeId, Is.EqualTo(SetActionBarLayout.MessageTypeId));
            Assert.That(envelope.SenderEntityId, Is.EqualTo(LOCAL_ID));
            Assert.That(read, Is.EqualTo(layout));
            Assert.That(read.BarIsExpanded, Is.True);
            Assert.That(read[0], Is.EqualTo(new ActionSlot(ActionSlotKind.Skill, 12u)));
            Assert.That(read[5], Is.EqualTo(new ActionSlot(ActionSlotKind.Potion, 4001u)));
            Assert.That(read[1], Is.EqualTo(ActionSlot.Empty));
        }

        [Test]
        public void test_request_senders_target_sends_set_target_and_records_the_id()
        {
            Enter();
            var selection = new ClientTargetSelection();
            var sender = new ClientTargetRequestSender(_session, selection);

            sender.SendSetTarget(42u);

            Assert.That(_transport.SendCount, Is.EqualTo(1));
            Assert.That(SetTargetCodec.TryRead(_transport.LastMessage, out ClientEntityMessageEnvelope envelope, out uint target), Is.True);
            Assert.That(envelope.MessageTypeId, Is.EqualTo(SetTarget.MessageTypeId));
            Assert.That(envelope.SenderEntityId, Is.EqualTo(LOCAL_ID));
            Assert.That(target, Is.EqualTo(42u));
            Assert.That(selection.LastSentTargetId, Is.EqualTo(42u));
        }

        [Test]
        public void test_request_senders_target_not_entered_sends_nothing_and_keeps_the_last_id()
        {
            // Arrange: a target was sent while entered, then the session left
            Enter();
            var selection = new ClientTargetSelection();
            var sender = new ClientTargetRequestSender(_session, selection);
            sender.SendSetTarget(42u);
            _session.Leave();
            _transport.Reset();
            LogAssert.Expect(LogType.Warning, new Regex("not sent by ClientTargetRequestSender: the zone session is not Entered"));

            // Act
            sender.SendSetTarget(77u);

            // Assert
            Assert.That(_transport.SendCount, Is.EqualTo(0));
            Assert.That(selection.LastSentTargetId, Is.EqualTo(42u));
        }

        [Test]
        public void test_request_senders_target_zero_clears_and_records_zero()
        {
            // Arrange
            Enter();
            var selection = new ClientTargetSelection();
            var sender = new ClientTargetRequestSender(_session, selection);
            sender.SendSetTarget(42u);

            // Act
            sender.SendSetTarget(0u);

            // Assert
            Assert.That(_transport.SendCount, Is.EqualTo(2));
            Assert.That(SetTargetCodec.TryRead(_transport.LastMessage, out _, out uint target), Is.True);
            Assert.That(target, Is.EqualTo(0u));
            Assert.That(selection.LastSentTargetId, Is.EqualTo(0u));
        }

        [Test]
        public void test_request_senders_target_selection_serial_counts_successful_sends_only()
        {
            // Arrange
            var selection = new ClientTargetSelection();
            var sender = new ClientTargetRequestSender(_session, selection);
            LogAssert.Expect(LogType.Warning, new Regex("not sent by ClientTargetRequestSender: the zone session is not Entered"));
            sender.SendSetTarget(5u);
            Assert.That(selection.SelectionSerial, Is.EqualTo(0), "refused send while not entered");
            Enter();

            // Act
            sender.SendSetTarget(42u);
            sender.SendSetTarget(42u);

            // Assert
            Assert.That(selection.SelectionSerial, Is.EqualTo(2));
        }

        // ---------- not entered warning ----------

        [Test]
        public void test_request_senders_not_entered_two_calls_send_nothing_and_warn_once()
        {
            var sender = new ClientAutoAttackRequestSender(_session);
            LogAssert.Expect(LogType.Warning, NotEnteredWarning);

            sender.SendSetAutoAttack(true);
            sender.SendSetAutoAttack(false);

            Assert.That(_transport.SendCount, Is.EqualTo(0));
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_request_senders_not_entered_each_sender_warns_once_on_its_own()
        {
            // Arrange
            var auto = new ClientAutoAttackRequestSender(_session);
            var skill = new ClientSkillCastRequestSender(_session);
            LogAssert.Expect(LogType.Warning, new Regex("not sent by ClientAutoAttackRequestSender: the zone session is not Entered"));
            LogAssert.Expect(LogType.Warning, new Regex("not sent by ClientSkillCastRequestSender: the zone session is not Entered"));

            // Act
            auto.SendSetAutoAttack(true);
            skill.SendSkillCastRequest(new SkillID(12u), 99u);
            auto.SendSetAutoAttack(false);
            skill.SendSkillCastRequest(new SkillID(12u), 99u);

            // Assert
            Assert.That(_transport.SendCount, Is.EqualTo(0));
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_request_senders_not_entered_next_entry_re_arms_the_warning()
        {
            var sender = new ClientAutoAttackRequestSender(_session);
            LogAssert.Expect(LogType.Warning, NotEnteredWarning);
            sender.SendSetAutoAttack(true);
            Enter();
            sender.SendSetAutoAttack(true);
            Assert.That(_transport.SendCount, Is.EqualTo(1), "sends while entered, no warning");

            _session.Leave();
            LogAssert.Expect(LogType.Warning, NotEnteredWarning);
            sender.SendSetAutoAttack(true);
            sender.SendSetAutoAttack(true);

            Assert.That(_transport.SendCount, Is.EqualTo(2), "only the LogoutRequest of Leave (TD-103) was added");
            LogAssert.NoUnexpectedReceived();
        }

        // ---------- no allocation ----------

        [Test]
        public void test_request_senders_steady_state_sends_do_not_allocate()
        {
            Enter();
            var skill = new ClientSkillCastRequestSender(_session);
            var item = new ClientUseItemRequestSender(_session);
            var auto = new ClientAutoAttackRequestSender(_session);
            var bar = new ClientActionBarLayoutSender(_session);
            var target = new ClientTargetRequestSender(_session, new ClientTargetSelection());
            ActionBarLayout layout = new ActionBarLayout(new ActionSlot[ActionBarLayout.SLOT_COUNT], false);
            var skillId = new SkillID(3u);
            var itemId = new ItemID(4001u);
            skill.SendSkillCastRequest(skillId, 1u);
            item.SendUseItemRequest(1u, itemId);
            auto.SendSetAutoAttack(true);
            bar.SendLayout(in layout);
            target.SendSetTarget(1u);

            Assert.That(() => skill.SendSkillCastRequest(skillId, 2u), Is.Not.AllocatingGCMemory());
            Assert.That(() => item.SendUseItemRequest(2u, itemId), Is.Not.AllocatingGCMemory());
            Assert.That(() => auto.SendSetAutoAttack(false), Is.Not.AllocatingGCMemory());
            Assert.That(() => bar.SendLayout(in layout), Is.Not.AllocatingGCMemory());
            Assert.That(() => target.SendSetTarget(2u), Is.Not.AllocatingGCMemory());
        }
    }
}
