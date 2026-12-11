using System;
using System.Collections.Generic;
using IronGrind.Authentication;
using IronGrind.CharacterPersistence;
using IronGrind.CharacterStats;
using IronGrind.Client.Session;
using IronGrind.Currency;
using IronGrind.Networking;
using IronGrind.Tests.EditMode.Networking;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace IronGrind.Tests.EditMode.ClientStateMirror
{
    /// <summary>
    /// Client State Mirror Story 014: the <see cref="LocalPlayerIdentity"/> wire type and codec, its routing entry, the
    /// outbox ordering ahead of a snapshot larger than the priority-path cap, and the client session handling. The
    /// <c>ZoneEntryCompletion</c> send order lives in <c>ZoneInstancing_EntryCompletion_tests.cs</c> (its fixture) and the
    /// composed rig in <c>LocalPlayerIdentity_Composition_tests.cs</c>.
    /// </summary>
    [TestFixture]
    internal sealed class LocalPlayerIdentity_Tests
    {
        private const uint LOCAL_ID = 42u;
        private const uint OTHER_ID = 77u;
        private const int ENVELOPE = ServerMessageEnvelope.WireSize;
        private const uint CLIENT = 5u;
        private const ushort UNHANDLED_TYPE = 0xE1F0;
        private static readonly byte[] Token = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 };

        // ---------- codec / wire ----------

        [Test]
        public void test_local_identity_codec_round_trips_entity_id_42()
        {
            var body = new byte[LocalPlayerIdentity.BodySize];

            int written = LocalPlayerIdentityCodec.WriteBody(body, new LocalPlayerIdentity(new EntityID(LOCAL_ID)));
            bool ok = LocalPlayerIdentityCodec.TryReadBody(body, out LocalPlayerIdentity read);

            Assert.That(written, Is.EqualTo(4));
            Assert.That(ok, Is.True);
            Assert.That(read.EntityId, Is.EqualTo(new EntityID(LOCAL_ID)));
            Assert.That(body[0], Is.EqualTo((byte)LOCAL_ID), "little endian");
        }

        [Test]
        public void test_local_identity_codec_refuses_body_lengths_other_than_4()
        {
            Assert.That(LocalPlayerIdentityCodec.TryReadBody(new byte[] { 42, 0, 0 }, out _), Is.False);
            Assert.That(LocalPlayerIdentityCodec.TryReadBody(new byte[] { 42, 0, 0, 0, 0 }, out _), Is.False);
            Assert.That(LocalPlayerIdentityCodec.TryReadBody(ReadOnlySpan<byte>.Empty, out _), Is.False);
        }

        [Test]
        public void test_local_identity_codec_refuses_entity_id_zero()
        {
            bool ok = LocalPlayerIdentityCodec.TryReadBody(new byte[4], out LocalPlayerIdentity read);

            Assert.That(ok, Is.False);
            Assert.That(read.EntityId, Is.EqualTo(EntityID.Invalid));
        }

        [Test]
        public void test_local_identity_wire_size_is_14_and_id_is_0xE1A2()
        {
            Assert.That(LocalPlayerIdentity.WireSize, Is.EqualTo(14));
            Assert.That(LocalPlayerIdentity.MessageTypeId, Is.EqualTo((ushort)0xE1A2));
        }

        [Test]
        public void test_local_identity_routing_entry_is_a_priority_path_reliable_ordered_server_to_owning_client_message()
        {
            bool found = MessageRoutingRegistry.TryGetEntry(LocalPlayerIdentity.MessageTypeId, out MessageRoutingEntry entry);

            Assert.That(found, Is.True);
            Assert.That(entry.Channel, Is.EqualTo(NetworkChannel.ReliableOrdered));
            Assert.That(entry.DeliveryContext, Is.EqualTo(MessageDeliveryContext.PriorityPath));
            Assert.That(entry.Direction, Is.EqualTo(MessageDirection.ServerToOwningClient));
            Assert.That(entry.Pillars, Is.EqualTo(DesignPillar.Infrastructure));
            Assert.That(entry.IsMcr3Exception, Is.False);
        }

        // ---------- real outbox ordering ----------

        [Test]
        public void test_local_identity_flushes_first_when_the_snapshot_has_more_fragments_than_the_priority_path_cap()
        {
            // Arrange: the identity then more cap-exempt snapshot-fragment-typed messages than the per-tick cap, as the entry does.
            var sink = new OutboxRecordingSendSeam();
            var outbox = new ClientMessageOutbox(sink);
            outbox.AddClient(CLIENT);
            var body = new byte[LocalPlayerIdentity.BodySize];
            LocalPlayerIdentityCodec.WriteBody(body, new LocalPlayerIdentity(new EntityID(LOCAL_ID)));
            outbox.Enqueue(CLIENT, LocalPlayerIdentity.MessageTypeId, body, true);
            int fragments = PriorityPathQueue<int>.PRIORITY_PATH_CAP + 4;
            for (int i = 0; i < fragments; i++)
            {
                outbox.Enqueue(CLIENT, ZoneStateSnapshotFragment.MessageTypeId, new byte[8], true);
            }

            // Act
            outbox.Flush(1u);

            // Assert
            Assert.That(sink.Sends.Count, Is.EqualTo(fragments + 1), "exempt messages are never deferred");
            Assert.That(MessageEnvelopeCodec.TryRead(sink.Sends[0].Bytes, out ServerMessageEnvelope first), Is.True);
            Assert.That(first.MessageTypeId, Is.EqualTo(LocalPlayerIdentity.MessageTypeId));
            Assert.That(MessageEnvelopeCodec.TryRead(sink.Sends[1].Bytes, out ServerMessageEnvelope second), Is.True);
            Assert.That(second.MessageTypeId, Is.EqualTo(ZoneStateSnapshotFragment.MessageTypeId));
            Assert.That(sink.Sends[0].Bytes.Length, Is.EqualTo(LocalPlayerIdentity.WireSize));
        }

        // ---------- client session ----------

        private sealed class FakeTransport : IZoneClientTransport
        {
            public IZoneClientTransportListener Listener;
            public void SetListener(IZoneClientTransportListener listener) { Listener = listener; }
            public void Start(string host, ushort port) { }
            public void Stop() { }
            public void Send(ReadOnlySpan<byte> message) { }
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

        private FakeTransport _transport;
        private FakeLogin _login;
        private ClientZoneSession _session;
        private ClientMessageDispatcher _dispatcher;
        private List<string> _logs;
        private List<ZoneEntryFailureReason> _failures;
        private int _handlerCalls;

        [SetUp]
        public void SetUp()
        {
            _transport = new FakeTransport();
            _login = new FakeLogin();
            _logs = new List<string>();
            _failures = new List<ZoneEntryFailureReason>();
            _handlerCalls = 0;
            _session = new ClientZoneSession(new ClientZoneSessionConfig { GatewayBaseUrl = "https://127.0.0.1:8443" },
                _login, _transport, new FakeClock(), line => _logs.Add(line));
            _session.EntryFailed += reason => _failures.Add(reason);
            _dispatcher = new ClientMessageDispatcher();
            _dispatcher.Register(LocalPlayerIdentity.MessageTypeId, (tick, body) => _handlerCalls++);
            _dispatcher.Register(UNHANDLED_TYPE, (tick, body) => { });
            _session.SetMessageDispatcher(_dispatcher);
        }

        private static byte[] Identity(uint id)
        {
            var message = new byte[LocalPlayerIdentity.WireSize];
            MessageEnvelopeCodec.Write(message, new ServerMessageEnvelope(LocalPlayerIdentity.MessageTypeId, 1u, 0u));
            LocalPlayerIdentityCodec.WriteBody(message.AsSpan(ENVELOPE), new LocalPlayerIdentity(new EntityID(id)));
            return message;
        }

        private static byte[] MalformedIdentity()
        {
            var message = new byte[ENVELOPE + 3];
            MessageEnvelopeCodec.Write(message, new ServerMessageEnvelope(LocalPlayerIdentity.MessageTypeId, 1u, 0u));
            return message;
        }

        private static byte[] SnapshotFragment()
        {
            var payload = new byte[8];
            var message = new byte[ENVELOPE + ZoneStateSnapshotFragment.HeaderSize + payload.Length];
            MessageEnvelopeCodec.Write(message, new ServerMessageEnvelope(ZoneStateSnapshotFragment.MessageTypeId, 1u, 0u));
            ZoneStateSnapshotFragmentCodec.WriteBody(message.AsSpan(ENVELOPE), new ZoneStateSnapshotFragment(100u, 1, 0), payload);
            return message;
        }

        private void Feed(byte[] message) => _transport.Listener.OnMessageReceived(message);

        private void BeginAndConnect()
        {
            _session.Begin("alice", "pw");
            _login.Complete();
            _transport.Listener.OnConnected();
        }

        [Test]
        public void test_local_identity_session_identity_then_fragments_enters_with_the_local_entity_id()
        {
            BeginAndConnect();

            Feed(Identity(LOCAL_ID));
            Feed(SnapshotFragment());

            Assert.That(_session.State, Is.EqualTo(ClientZoneSessionState.Entered));
            Assert.That(_session.LocalEntityId, Is.EqualTo(LOCAL_ID));
            Assert.That(_failures.Count, Is.EqualTo(0));
        }

        [Test]
        public void test_local_identity_session_fragments_only_fails_the_entry_with_missing_local_identity_and_logs_once()
        {
            BeginAndConnect();
            _logs.Clear();

            Feed(SnapshotFragment());

            Assert.That(_session.State, Is.Not.EqualTo(ClientZoneSessionState.Entered));
            Assert.That(_session.State, Is.EqualTo(ClientZoneSessionState.Ended));
            Assert.That(_failures, Is.EqualTo(new[] { ZoneEntryFailureReason.MissingLocalIdentity }));
            Assert.That(_logs.FindAll(l => l.Contains("without local identity")).Count, Is.EqualTo(1));
            Assert.That(_session.LocalEntityId, Is.EqualTo(0u));
        }

        [Test]
        public void test_local_identity_session_malformed_body_is_ignored_and_the_entry_then_fails_without_identity()
        {
            BeginAndConnect();
            _logs.Clear();

            Feed(MalformedIdentity());

            Assert.That(_logs.FindAll(l => l.Contains("malformed local identity")).Count, Is.EqualTo(1));
            Assert.That(_session.LocalEntityId, Is.EqualTo(0u));
            Assert.That(_session.State, Is.EqualTo(ClientZoneSessionState.AwaitingEntry));
            Feed(SnapshotFragment());
            Assert.That(_failures, Is.EqualTo(new[] { ZoneEntryFailureReason.MissingLocalIdentity }));
        }

        [Test]
        public void test_local_identity_session_second_identity_with_a_different_id_keeps_the_latest_and_logs()
        {
            BeginAndConnect();
            _logs.Clear();

            Feed(Identity(LOCAL_ID));
            Feed(Identity(OTHER_ID));
            Feed(SnapshotFragment());

            Assert.That(_session.LocalEntityId, Is.EqualTo(OTHER_ID));
            Assert.That(_session.State, Is.EqualTo(ClientZoneSessionState.Entered));
            Assert.That(_logs.FindAll(l => l.Contains("local identity changed")).Count, Is.EqualTo(1));
        }

        [Test]
        public void test_local_identity_session_identity_while_entered_is_ignored_and_not_forwarded_to_the_dispatcher()
        {
            BeginAndConnect();
            Feed(Identity(LOCAL_ID));
            Feed(SnapshotFragment());
            int droppedBefore = _dispatcher.DroppedBeforeEntryCount;

            Feed(Identity(OTHER_ID));
            _dispatcher.Drain();

            Assert.That(_session.LocalEntityId, Is.EqualTo(LOCAL_ID));
            Assert.That(_handlerCalls, Is.EqualTo(0), "never reaches the dispatcher handlers");
            Assert.That(_dispatcher.QueuedCount, Is.EqualTo(0));
            Assert.That(_dispatcher.UnhandledCount, Is.EqualTo(0));
            Assert.That(_dispatcher.DroppedBeforeEntryCount, Is.EqualTo(droppedBefore));
        }

        [Test]
        public void test_local_identity_session_disconnect_while_entered_clears_it_and_the_reconnect_entry_sets_it_again()
        {
            BeginAndConnect();
            Feed(Identity(LOCAL_ID));
            Feed(SnapshotFragment());

            _transport.Listener.OnDisconnected();

            Assert.That(_session.State, Is.EqualTo(ClientZoneSessionState.Reconnecting));
            Assert.That(_session.LocalEntityId, Is.EqualTo(0u));

            _login.Complete();
            _transport.Listener.OnConnected();
            Feed(Identity(LOCAL_ID));
            Feed(SnapshotFragment());

            Assert.That(_session.State, Is.EqualTo(ClientZoneSessionState.Entered));
            Assert.That(_session.LocalEntityId, Is.EqualTo(LOCAL_ID));
        }

        [Test]
        public void test_local_identity_session_leave_while_entered_clears_it()
        {
            BeginAndConnect();
            Feed(Identity(LOCAL_ID));
            Feed(SnapshotFragment());

            _session.Leave();

            Assert.That(_session.State, Is.EqualTo(ClientZoneSessionState.Leaving), "Leave from Entered waits for the server close (TD-103)");
            Assert.That(_session.LocalEntityId, Is.EqualTo(0u));
        }

        [Test]
        public void test_local_identity_session_identity_while_connecting_is_ignored_and_the_entry_then_fails_without_identity()
        {
            // Arrange: login done, transport not yet connected (Connecting).
            _session.Begin("alice", "pw");
            _login.Complete();
            Assert.That(_session.State, Is.EqualTo(ClientZoneSessionState.Connecting));

            // Act
            Feed(Identity(LOCAL_ID));
            _transport.Listener.OnConnected();
            Feed(SnapshotFragment());

            // Assert
            Assert.That(_session.LocalEntityId, Is.EqualTo(0u));
            Assert.That(_failures, Is.EqualTo(new[] { ZoneEntryFailureReason.MissingLocalIdentity }));
        }

        [Test]
        public void test_local_identity_session_reconnect_with_a_different_id_takes_the_new_id()
        {
            // Arrange
            BeginAndConnect();
            Feed(Identity(LOCAL_ID));
            Feed(SnapshotFragment());
            _transport.Listener.OnDisconnected();
            _login.Complete();
            _transport.Listener.OnConnected();
            _logs.Clear();

            // Act
            Feed(Identity(OTHER_ID));
            Feed(SnapshotFragment());

            // Assert: the new entry's id, and no "changed within one entry" log (the old id was cleared).
            Assert.That(_session.State, Is.EqualTo(ClientZoneSessionState.Entered));
            Assert.That(_session.LocalEntityId, Is.EqualTo(OTHER_ID));
            Assert.That(_logs.FindAll(l => l.Contains("local identity changed")).Count, Is.EqualTo(0));
        }

        [Test]
        public void test_local_identity_session_zone_exit_listener_reads_the_id_on_disconnect_and_it_is_cleared_after()
        {
            // Arrange
            var listener = new IdReadingExitListener(_session);
            _dispatcher.AddZoneExitListener(listener);
            BeginAndConnect();
            Feed(Identity(LOCAL_ID));
            Feed(SnapshotFragment());

            // Act
            _transport.Listener.OnDisconnected();

            // Assert
            Assert.That(listener.Calls, Is.EqualTo(1));
            Assert.That(listener.IdSeen, Is.EqualTo(LOCAL_ID));
            Assert.That(_session.LocalEntityId, Is.EqualTo(0u));
        }

        [Test]
        public void test_local_identity_session_zone_exit_listener_reads_the_id_on_leave_and_it_is_cleared_after()
        {
            // Arrange
            var listener = new IdReadingExitListener(_session);
            _dispatcher.AddZoneExitListener(listener);
            BeginAndConnect();
            Feed(Identity(LOCAL_ID));
            Feed(SnapshotFragment());

            // Act
            _session.Leave();

            // Assert
            Assert.That(listener.Calls, Is.EqualTo(1));
            Assert.That(listener.IdSeen, Is.EqualTo(LOCAL_ID));
            Assert.That(_session.LocalEntityId, Is.EqualTo(0u));
        }

        private sealed class IdReadingExitListener : IClientZoneExitListener
        {
            private readonly ClientZoneSession _session;

            public IdReadingExitListener(ClientZoneSession session) => _session = session;

            public int Calls { get; private set; }

            public uint IdSeen { get; private set; }

            public void OnZoneExit()
            {
                Calls++;
                IdSeen = _session.LocalEntityId;
            }
        }
    }
}
