using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using IronGrind.Authentication;
using IronGrind.CharacterPersistence;
using IronGrind.CharacterStats;
using IronGrind.Client.Movement;
using IronGrind.Client.Requests;
using IronGrind.Client.Session;
using IronGrind.CombatUI;
using IronGrind.Currency;
using IronGrind.Networking;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;

namespace IronGrind.Tests.EditMode.EntityDisplay
{
    /// <summary>
    /// Entity Display Story 009 AC-1: <see cref="ClientMovementIntentSender"/> — U-U send with the session envelope, tick
    /// restamped from the tick clock, nothing sent while not Entered, Unreliable delivery, no allocation.
    /// </summary>
    [TestFixture]
    internal sealed class MovementIntentSender_Tests
    {
        private const uint LOCAL_ID = 42u;
        private const uint SERVER_TICK = 4990u;
        private const uint CLOCK_TICK = 5000u;
        private const uint PRODUCER_TICK = 77u;
        private const int ENVELOPE = ServerMessageEnvelope.WireSize;
        private const int CLIENT_ENVELOPE = ClientEntityMessageEnvelope.WireSize;
        private const int ALLOCATION_ROUNDS = 100;
        private static readonly byte[] Token = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 };
        private static readonly Regex NotEnteredWarning = new Regex("not sent by ClientMovementIntentSender: the zone session is not Entered");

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

        private sealed class FakeTickClock : IClientTickClock
        {
            public uint CurrentTick { get; set; }
        }

        private CapturingTransport _transport;
        private FakeLogin _login;
        private ClientZoneSession _session;
        private FakeTickClock _tickClock;
        private ClientMovementIntentSender _sender;

        [SetUp]
        public void SetUp()
        {
            _transport = new CapturingTransport();
            _login = new FakeLogin();
            _session = new ClientZoneSession(new ClientZoneSessionConfig { GatewayBaseUrl = "https://127.0.0.1:8443" },
                _login, _transport, new FakeClock(), null);
            _tickClock = new FakeTickClock { CurrentTick = CLOCK_TICK };
            _sender = new ClientMovementIntentSender(_session, _tickClock);
        }

        private void Feed(byte[] message) => _transport.Listener.OnMessageReceived(message);

        private void ConnectWithIdentity()
        {
            _session.Begin("alice", "pw");
            _login.Complete();
            _transport.Listener.OnConnected();
            var identity = new byte[LocalPlayerIdentity.WireSize];
            MessageEnvelopeCodec.Write(identity, new ServerMessageEnvelope(LocalPlayerIdentity.MessageTypeId, 1u, SERVER_TICK));
            LocalPlayerIdentityCodec.WriteBody(identity.AsSpan(ENVELOPE), new LocalPlayerIdentity(new EntityID(LOCAL_ID)));
            Feed(identity);
        }

        private void Enter()
        {
            ConnectWithIdentity();
            var payload = new byte[8];
            var message = new byte[ENVELOPE + ZoneStateSnapshotFragment.HeaderSize + payload.Length];
            MessageEnvelopeCodec.Write(message, new ServerMessageEnvelope(ZoneStateSnapshotFragment.MessageTypeId, 2u, SERVER_TICK));
            ZoneStateSnapshotFragmentCodec.WriteBody(message.AsSpan(ENVELOPE), new ZoneStateSnapshotFragment(100u, 1, 0), payload);
            Feed(message);
            Assert.AreEqual(ClientZoneSessionState.Entered, _session.State);
            _transport.SendCount = 0;
        }

        private static MovementIntentMessage Intent()
            => MovementIntentProducer.BuildMessage(new Vector3(0.6f, 0f, -0.8f), 123.4f, PRODUCER_TICK);

        [Test]
        public void test_movementIntentSender_entered_sends_one_uu_message_with_envelope_sender_and_clock_tick()
        {
            Enter();
            MovementIntentMessage intent = Intent();

            _sender.Send(in intent);

            Assert.AreEqual(1, _transport.SendCount);
            Assert.AreEqual(MovementIntentMessage.WireSize, _transport.LastLength);
            Assert.IsTrue(MovementIntentMessageCodec.TryRead(_transport.LastMessage, out ClientEntityMessageEnvelope envelope,
                out MovementIntentMessage sent));
            Assert.AreEqual(MovementIntentMessage.MessageTypeId, envelope.MessageTypeId);
            Assert.AreEqual(LOCAL_ID, envelope.SenderEntityId);
            Assert.AreEqual(intent.DirX, sent.DirX);
            Assert.AreEqual(intent.DirZ, sent.DirZ);
            Assert.AreEqual((short)1234, sent.FacingAngle);
            Assert.AreEqual(CLOCK_TICK, sent.TickNumber, "the producer's tick 77 is replaced by the session tick clock");
        }

        [Test]
        public void test_movementIntentSender_direction_round_trips_to_the_unit_vector()
        {
            Enter();
            MovementIntentMessage intent = Intent();

            _sender.Send(in intent);

            Assert.IsTrue(MovementIntentMessageCodec.TryReadBody(_transport.LastMessage.Slice(CLIENT_ENVELOPE),
                out MovementIntentMessage sent));
            Vector2 direction = MovementIntentMessageCodec.DecodeDirection(sent.DirX, sent.DirZ);
            Assert.AreEqual(0.6f, direction.x, 0.001f);
            Assert.AreEqual(-0.8f, direction.y, 0.001f);
            Assert.AreEqual(123.4f, MovementIntentMessageCodec.DecodeFacing(sent.FacingAngle), 0.01f);
        }

        [Test]
        public void test_movementIntentSender_tick_follows_the_clock_on_each_send()
        {
            Enter();
            MovementIntentMessage intent = Intent();

            _sender.Send(in intent);
            _tickClock.CurrentTick = CLOCK_TICK + 1u;
            _sender.Send(in intent);

            Assert.IsTrue(MovementIntentMessageCodec.TryReadBody(_transport.LastMessage.Slice(CLIENT_ENVELOPE),
                out MovementIntentMessage sent));
            Assert.AreEqual(CLOCK_TICK + 1u, sent.TickNumber);
            Assert.AreEqual(2, _transport.SendCount);
        }

        [Test]
        public void test_movementIntentSender_before_login_sends_nothing_and_warns_once()
        {
            MovementIntentMessage intent = Intent();
            LogAssert.Expect(LogType.Warning, NotEnteredWarning);

            _sender.Send(in intent);
            _sender.Send(in intent);

            Assert.AreEqual(0, _transport.SendCount);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_movementIntentSender_awaiting_entry_with_identity_sends_nothing()
        {
            ConnectWithIdentity();
            Assert.AreEqual(LOCAL_ID, _session.LocalEntityId);
            Assert.AreNotEqual(ClientZoneSessionState.Entered, _session.State);
            int before = _transport.SendCount;
            MovementIntentMessage intent = Intent();
            LogAssert.Expect(LogType.Warning, NotEnteredWarning);

            _sender.Send(in intent);

            Assert.AreEqual(before, _transport.SendCount);
        }

        [Test]
        public void test_movementIntentSender_after_disconnect_sends_nothing_warns_once_then_sends_after_reentry()
        {
            // Arrange: entered, then the connection drops (zone exit, Reconnecting)
            Enter();
            _transport.Listener.OnDisconnected();
            Assert.AreEqual(ClientZoneSessionState.Reconnecting, _session.State);
            int afterDrop = _transport.SendCount;
            MovementIntentMessage intent = Intent();
            LogAssert.Expect(LogType.Warning, NotEnteredWarning);

            // Act: two sends while not Entered
            _sender.Send(in intent);
            _sender.Send(in intent);

            // Assert: nothing sent, one warning
            Assert.AreEqual(afterDrop, _transport.SendCount);
            LogAssert.NoUnexpectedReceived();

            // Act: the reconnect entry completes, then one send
            _login.Complete();
            _transport.Listener.OnConnected();
            Enter2();
            int beforeSend = _transport.SendCount;
            _sender.Send(in intent);

            // Assert
            Assert.AreEqual(beforeSend + 1, _transport.SendCount);
            Assert.IsTrue(MovementIntentMessageCodec.TryRead(_transport.LastMessage, out ClientEntityMessageEnvelope envelope, out _));
            Assert.AreEqual(LOCAL_ID, envelope.SenderEntityId);
        }

        [Test]
        public void test_movementIntentSender_after_leave_sends_nothing()
        {
            Enter();
            _session.Leave();
            Assert.AreEqual(ClientZoneSessionState.Leaving, _session.State);
            int afterLeave = _transport.SendCount;
            MovementIntentMessage intent = Intent();
            LogAssert.Expect(LogType.Warning, NotEnteredWarning);

            _sender.Send(in intent);

            Assert.AreEqual(afterLeave, _transport.SendCount);
        }

        // Identity + snapshot on an already connected transport (reconnect entry).
        private void Enter2()
        {
            var identity = new byte[LocalPlayerIdentity.WireSize];
            MessageEnvelopeCodec.Write(identity, new ServerMessageEnvelope(LocalPlayerIdentity.MessageTypeId, 3u, SERVER_TICK));
            LocalPlayerIdentityCodec.WriteBody(identity.AsSpan(ENVELOPE), new LocalPlayerIdentity(new EntityID(LOCAL_ID)));
            Feed(identity);
            var payload = new byte[8];
            var message = new byte[ENVELOPE + ZoneStateSnapshotFragment.HeaderSize + payload.Length];
            MessageEnvelopeCodec.Write(message, new ServerMessageEnvelope(ZoneStateSnapshotFragment.MessageTypeId, 4u, SERVER_TICK));
            ZoneStateSnapshotFragmentCodec.WriteBody(message.AsSpan(ENVELOPE), new ZoneStateSnapshotFragment(101u, 1, 0), payload);
            Feed(message);
            Assert.AreEqual(ClientZoneSessionState.Entered, _session.State);
        }

        [Test]
        public void test_movementIntentSender_delivery_class_is_unreliable()
        {
            Assert.AreEqual(ZoneClientDeliveryClass.Unreliable, ZoneClientDelivery.ForMessageType(MovementIntentMessage.MessageTypeId));
        }

        [Test]
        public void test_movementIntentSender_null_arguments_throw()
        {
            Assert.Throws<ArgumentNullException>(() => new ClientMovementIntentSender(null, _tickClock));
            Assert.Throws<ArgumentNullException>(() => new ClientMovementIntentSender(_session, null));
        }

        [Test]
        public void test_movementIntentSender_send_allocates_nothing()
        {
            Enter();
            MovementIntentMessage intent = Intent();
            _sender.Send(in intent);

            Assert.That(() =>
            {
                for (int i = 0; i < ALLOCATION_ROUNDS; i++)
                {
                    _sender.Send(in intent);
                }
            }, Is.Not.AllocatingGCMemory());
        }
    }
}
