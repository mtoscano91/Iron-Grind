using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using IronGrind.Authentication;
using IronGrind.CharacterPersistence;
using IronGrind.CharacterStats;
using IronGrind.Client.Session;
using IronGrind.Currency;
using IronGrind.Networking;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;

namespace IronGrind.Tests.EditMode.ClientStateMirror
{
    /// <summary>
    /// EditMode tests for Client State Mirror Story 001: <see cref="ClientMessageDispatcher"/> (registration, batches,
    /// unknown sub-messages, queue and drain, zone exit, allocation) and its wiring in <see cref="ClientZoneSession"/>
    /// (routing, drop before entry, zone exit on reconnect / end).
    /// </summary>
    [TestFixture]
    internal sealed class ClientMessageDispatcher_Tests
    {
        private const ushort TYPE_A = 0xE150;
        private const ushort TYPE_B = 0xE151;
        private const ushort TYPE_C = 0x0304;
        private const ushort TYPE_UNKNOWN = 0xE9F0;
        private const uint TICK = 1000u;
        private const int ENVELOPE = ServerMessageEnvelope.WireSize;
        private const int FRAME = BatchSubMessageFraming.SubMessageHeaderSize;

        private sealed class Call
        {
            public ushort Type;
            public uint Tick;
            public byte[] Body;
        }

        private sealed class ExitCounter : IClientZoneExitListener
        {
            public int Count;
            public Action OnExit;
            public void OnZoneExit() { Count++; OnExit?.Invoke(); }
        }

        private sealed class ThrowingExit : IClientZoneExitListener
        {
            public void OnZoneExit() { throw new InvalidOperationException("exit boom"); }
        }

        private ClientMessageDispatcher _dispatcher;
        private List<Call> _calls;

        [SetUp]
        public void SetUp()
        {
            _dispatcher = new ClientMessageDispatcher();
            _calls = new List<Call>();
        }

        private void RegisterRecorder(ushort type)
        {
            _dispatcher.Register(type, (tick, body) => _calls.Add(new Call { Type = type, Tick = tick, Body = body.ToArray() }));
        }

        private static byte[] Body(params byte[] bytes) => bytes;

        private const string NO_HANDLER_E9F0 = "no handler for message type 0xE9F0";

        /// <summary>Counts log lines containing <paramref name="fragment"/> while <paramref name="act"/> runs.</summary>
        private static int CountLogs(string fragment, Action act)
        {
            int count = 0;
            Application.LogCallback callback = (message, stackTrace, type) =>
            {
                if (message.Contains(fragment))
                {
                    count++;
                }
            };

            Application.logMessageReceived += callback;
            try
            {
                act();
            }
            finally
            {
                Application.logMessageReceived -= callback;
            }

            return count;
        }

        /// <summary>Batch body (after the envelope): uint16 count, then [uint16 len][uint16 type][payload] per sub-message.</summary>
        private static byte[] BatchBody(ushort declaredCount, params (ushort type, byte[] payload)[] subs)
        {
            int size = 2;
            foreach ((ushort _, byte[] p) in subs)
            {
                size += FRAME + p.Length;
            }

            var buffer = new byte[size];
            BinaryPrimitives.WriteUInt16LittleEndian(buffer, declaredCount);
            int offset = 2;
            foreach ((ushort type, byte[] p) in subs)
            {
                offset += BatchSubMessageFraming.WriteHeader(buffer.AsSpan(offset), (ushort)p.Length, type);
                p.CopyTo(buffer, offset);
                offset += p.Length;
            }

            return buffer;
        }

        // ---------- Batch ids in Foundation ----------

        [Test]
        public void test_dispatcher_batch_ids_server_writers_use_foundation_values()
        {
            Assert.AreEqual((ushort)0x0101, BatchMessageTypeIds.TICK_BATCH_RU);
            Assert.AreEqual((ushort)0x0102, BatchMessageTypeIds.TICK_BATCH_UU);
            Assert.AreEqual((ushort)0x0103, BatchMessageTypeIds.TICK_BATCH_UU_CYCLE);
            Assert.AreEqual(BatchMessageTypeIds.TICK_BATCH_RU, RUBatchWriter.TICK_BATCH_RU);
            Assert.AreEqual(BatchMessageTypeIds.TICK_BATCH_UU, PositionPacketWriter.TICK_BATCH_UU);
            Assert.AreEqual(BatchMessageTypeIds.TICK_BATCH_UU_CYCLE, CycleBroadcastPacketWriter.TICK_BATCH_UU_CYCLE);
        }

        [Test]
        public void test_dispatcher_batch_range_bounds_inclusive()
        {
            Assert.IsFalse(BatchMessageTypeIds.IsBatch(0x00FF));
            Assert.IsTrue(BatchMessageTypeIds.IsBatch(0x0100));
            Assert.IsTrue(BatchMessageTypeIds.IsBatch(0x01FF));
            Assert.IsFalse(BatchMessageTypeIds.IsBatch(0x0200));
        }

        // ---------- Registration ----------

        [Test]
        public void test_dispatcher_register_duplicate_type_throws()
        {
            RegisterRecorder(TYPE_A);
            Assert.Throws<InvalidOperationException>(() => _dispatcher.Register(TYPE_A, (t, b) => { }));
        }

        [Test]
        public void test_dispatcher_register_null_handler_or_batch_id_throws()
        {
            Assert.Throws<ArgumentNullException>(() => _dispatcher.Register(TYPE_A, null));
            Assert.Throws<ArgumentException>(() => _dispatcher.Register(BatchMessageTypeIds.TICK_BATCH_RU, (t, b) => { }));
        }

        [Test]
        public void test_dispatcher_unhandled_single_message_dropped_counted_logged_once()
        {
            int logs = CountLogs(NO_HANDLER_E9F0, () =>
            {
                _dispatcher.Accept(TYPE_UNKNOWN, TICK, Body(1));
                _dispatcher.Accept(TYPE_UNKNOWN, TICK, Body(2));
                _dispatcher.Drain();
            });

            Assert.AreEqual(1, logs);
            Assert.AreEqual(2, _dispatcher.UnhandledCount);
            Assert.AreEqual(0, _dispatcher.QueuedCount);
        }

        [Test]
        public void test_dispatcher_unhandled_log_once_shared_between_single_and_sub_message()
        {
            byte[] batch = BatchBody(1, (TYPE_UNKNOWN, Body(1)));

            int logs = CountLogs(NO_HANDLER_E9F0, () =>
            {
                _dispatcher.Accept(TYPE_UNKNOWN, TICK, Body(1));
                _dispatcher.Accept(BatchMessageTypeIds.TICK_BATCH_RU, TICK, batch);
                _dispatcher.Accept(BatchMessageTypeIds.TICK_BATCH_RU, TICK, batch);
            });

            Assert.AreEqual(1, logs);
            Assert.AreEqual(1, _dispatcher.UnhandledCount);
            Assert.AreEqual(2, _dispatcher.SkippedSubMessageCount);
        }

        [Test]
        public void test_dispatcher_register_inside_handler_applies_to_next_accept()
        {
            _dispatcher.Register(TYPE_A, (t, b) => RegisterRecorder(TYPE_B));
            _dispatcher.Accept(TYPE_A, TICK, Body(1));

            Assert.DoesNotThrow(() => _dispatcher.Drain());
            _dispatcher.Accept(TYPE_B, TICK, Body(2));
            _dispatcher.Drain();

            Assert.AreEqual(1, _calls.Count);
            Assert.AreEqual(TYPE_B, _calls[0].Type);
        }

        [Test]
        public void test_dispatcher_queue_over_entry_cap_drops_and_counts()
        {
            RegisterRecorder(TYPE_A);
            byte[] body = Body(1);

            for (int i = 0; i < ClientMessageDispatcher.MAX_QUEUE_ENTRIES + 3; i++)
            {
                _dispatcher.Accept(TYPE_A, TICK, body);
            }

            Assert.AreEqual(ClientMessageDispatcher.MAX_QUEUE_ENTRIES, _dispatcher.QueuedCount);
            Assert.AreEqual(3, _dispatcher.QueueOverflowCount);
            _dispatcher.Drain();
            Assert.AreEqual(ClientMessageDispatcher.MAX_QUEUE_ENTRIES, _calls.Count);
        }

        [Test]
        public void test_dispatcher_queue_over_byte_cap_drops_and_counts()
        {
            RegisterRecorder(TYPE_A);
            var half = new byte[ClientMessageDispatcher.MAX_QUEUE_BYTES / 2];

            _dispatcher.Accept(TYPE_A, TICK, half);
            _dispatcher.Accept(TYPE_A, TICK, half);
            _dispatcher.Accept(TYPE_A, TICK, Body(1));

            Assert.AreEqual(2, _dispatcher.QueuedCount);
            Assert.AreEqual(1, _dispatcher.QueueOverflowCount);
            _dispatcher.Drain();
            _dispatcher.Accept(TYPE_A, TICK, Body(1));
            Assert.AreEqual(1, _dispatcher.QueuedCount, "the cap is per drain: room again after Drain");
        }

        // ---------- Queue and drain ----------

        [Test]
        public void test_dispatcher_handlers_not_called_before_drain_then_called_in_arrival_order()
        {
            RegisterRecorder(TYPE_A);
            RegisterRecorder(TYPE_B);

            _dispatcher.Accept(TYPE_B, 5u, Body(1, 2));
            _dispatcher.Accept(TYPE_A, 6u, Body(3));
            _dispatcher.Accept(TYPE_B, 7u, Body());
            Assert.AreEqual(0, _calls.Count);
            Assert.AreEqual(3, _dispatcher.QueuedCount);

            _dispatcher.Drain();

            Assert.AreEqual(3, _calls.Count);
            Assert.AreEqual(TYPE_B, _calls[0].Type);
            Assert.AreEqual(5u, _calls[0].Tick);
            CollectionAssert.AreEqual(new byte[] { 1, 2 }, _calls[0].Body);
            Assert.AreEqual(TYPE_A, _calls[1].Type);
            CollectionAssert.AreEqual(new byte[] { 3 }, _calls[1].Body);
            Assert.AreEqual(0, _calls[2].Body.Length);
            Assert.AreEqual(0, _dispatcher.QueuedCount);
        }

        [Test]
        public void test_dispatcher_drain_twice_runs_each_message_once()
        {
            RegisterRecorder(TYPE_A);
            _dispatcher.Accept(TYPE_A, TICK, Body(9));

            _dispatcher.Drain();
            _dispatcher.Drain();

            Assert.AreEqual(1, _calls.Count);
        }

        [Test]
        public void test_dispatcher_throwing_handler_logged_and_drain_continues()
        {
            RegisterRecorder(TYPE_A);
            _dispatcher.Register(TYPE_B, (t, b) => throw new InvalidOperationException("boom"));
            RegisterRecorder(TYPE_C);
            LogAssert.Expect(LogType.Error, new Regex("handler for 0xE151 threw InvalidOperationException: boom"));

            _dispatcher.Accept(TYPE_A, TICK, Body(1));
            _dispatcher.Accept(TYPE_B, TICK, Body(2));
            _dispatcher.Accept(TYPE_C, TICK, Body(3));
            _dispatcher.Drain();

            Assert.AreEqual(2, _calls.Count);
            Assert.AreEqual(TYPE_A, _calls[0].Type);
            Assert.AreEqual(TYPE_C, _calls[1].Type);
            Assert.AreEqual(1, _dispatcher.HandlerErrorCount);
        }

        [Test]
        public void test_dispatcher_message_accepted_during_drain_waits_for_next_drain()
        {
            RegisterRecorder(TYPE_B);
            _dispatcher.Register(TYPE_A, (t, b) => _dispatcher.Accept(TYPE_B, t, b));

            _dispatcher.Accept(TYPE_A, TICK, Body(4));
            _dispatcher.Drain();
            Assert.AreEqual(0, _calls.Count);
            Assert.AreEqual(1, _dispatcher.QueuedCount);

            _dispatcher.Drain();
            Assert.AreEqual(1, _calls.Count);
            CollectionAssert.AreEqual(new byte[] { 4 }, _calls[0].Body);
        }

        [Test]
        public void test_dispatcher_queue_grows_past_initial_capacity_and_keeps_bodies()
        {
            var small = new ClientMessageDispatcher(initialQueueBytes: 4, initialQueueEntries: 1);
            var bodies = new List<byte[]>();
            small.Register(TYPE_A, (t, b) => bodies.Add(b.ToArray()));

            for (byte i = 0; i < 10; i++)
            {
                small.Accept(TYPE_A, TICK, new byte[] { i, i, i });
            }

            small.Drain();

            Assert.AreEqual(10, bodies.Count);
            for (byte i = 0; i < 10; i++)
            {
                CollectionAssert.AreEqual(new byte[] { i, i, i }, bodies[i]);
            }
        }

        // ---------- Batches ----------

        [Test]
        public void test_dispatcher_ru_batch_three_sub_messages_dispatched_in_order_with_batch_tick()
        {
            RegisterRecorder(TYPE_A);
            RegisterRecorder(TYPE_C);
            byte[] batch = BatchBody(3, (TYPE_C, Body(1)), (TYPE_A, Body(2, 2)), (TYPE_C, Body(3, 3, 3)));

            _dispatcher.Accept(BatchMessageTypeIds.TICK_BATCH_RU, 77u, batch);
            _dispatcher.Drain();

            Assert.AreEqual(3, _calls.Count);
            Assert.AreEqual(TYPE_C, _calls[0].Type);
            Assert.AreEqual(TYPE_A, _calls[1].Type);
            Assert.AreEqual(TYPE_C, _calls[2].Type);
            CollectionAssert.AreEqual(new byte[] { 3, 3, 3 }, _calls[2].Body);
            foreach (Call call in _calls)
            {
                Assert.AreEqual(77u, call.Tick);
            }

            Assert.AreEqual(0, _dispatcher.MalformedBatchCount);
        }

        [Test]
        public void test_dispatcher_uu_cycle_batch_dispatches_each_cycle_entry()
        {
            var bodies = new List<CycleTimerBroadcast>();
            _dispatcher.Register(CycleTimerBroadcast.MessageTypeId, (t, b) =>
            {
                // the handler gets the body after the framing; re-frame it to use the full sub-message reader
                var framed = new byte[FRAME + b.Length];
                BatchSubMessageFraming.WriteHeader(framed, (ushort)b.Length, CycleTimerBroadcast.MessageTypeId);
                b.CopyTo(framed.AsSpan(FRAME));
                Assert.IsTrue(BatchSubMessageCodec.TryReadCycleTimerBroadcast(framed, out CycleTimerBroadcast c, out int _));
                bodies.Add(c);
            });

            var first = new CycleTimerBroadcast(new EntityID(11u), 250);
            var second = new CycleTimerBroadcast(new EntityID(12u), 500);
            var subs = new byte[64];
            int used = BatchSubMessageCodec.WriteCycleTimerBroadcast(subs, in first);
            used += BatchSubMessageCodec.WriteCycleTimerBroadcast(subs.AsSpan(used), in second);
            var batch = new byte[2 + used];
            BinaryPrimitives.WriteUInt16LittleEndian(batch, 2);
            Array.Copy(subs, 0, batch, 2, used);

            _dispatcher.Accept(BatchMessageTypeIds.TICK_BATCH_UU_CYCLE, TICK, batch);
            _dispatcher.Drain();

            Assert.AreEqual(2, bodies.Count);
            Assert.AreEqual(first, bodies[0]);
            Assert.AreEqual(second, bodies[1]);
        }

        [Test]
        public void test_dispatcher_batch_sub_message_running_past_end_keeps_earlier_and_counts_malformed()
        {
            RegisterRecorder(TYPE_A);
            byte[] good = BatchBody(2, (TYPE_A, Body(1)), (TYPE_A, Body(2, 2, 2, 2)));
            byte[] truncated = new byte[good.Length - 2];
            Array.Copy(good, truncated, truncated.Length);

            _dispatcher.Accept(BatchMessageTypeIds.TICK_BATCH_RU, TICK, truncated);
            _dispatcher.Drain();

            Assert.AreEqual(1, _calls.Count);
            CollectionAssert.AreEqual(new byte[] { 1 }, _calls[0].Body);
            Assert.AreEqual(1, _dispatcher.MalformedBatchCount);
        }

        [Test]
        public void test_dispatcher_batch_count_larger_than_present_dispatches_present_and_counts_malformed()
        {
            RegisterRecorder(TYPE_A);
            byte[] batch = BatchBody(3, (TYPE_A, Body(1)), (TYPE_A, Body(2)));

            _dispatcher.Accept(BatchMessageTypeIds.TICK_BATCH_RU, TICK, batch);
            _dispatcher.Drain();

            Assert.AreEqual(2, _calls.Count);
            Assert.AreEqual(1, _dispatcher.MalformedBatchCount);
        }

        [Test]
        public void test_dispatcher_batch_length_field_below_type_size_counts_malformed_without_throwing()
        {
            RegisterRecorder(TYPE_A);
            var batch = new byte[2 + FRAME];
            BinaryPrimitives.WriteUInt16LittleEndian(batch, 1);
            BinaryPrimitives.WriteUInt16LittleEndian(batch.AsSpan(2), 1); // length 1 < 2 (type id alone)
            BinaryPrimitives.WriteUInt16LittleEndian(batch.AsSpan(4), TYPE_A);

            Assert.DoesNotThrow(() => _dispatcher.Accept(BatchMessageTypeIds.TICK_BATCH_RU, TICK, batch));
            _dispatcher.Drain();

            Assert.AreEqual(0, _calls.Count);
            Assert.AreEqual(1, _dispatcher.MalformedBatchCount);
        }

        [Test]
        public void test_dispatcher_batch_shorter_than_count_field_counts_malformed()
        {
            _dispatcher.Accept(BatchMessageTypeIds.TICK_BATCH_RU, TICK, Body(1));

            Assert.AreEqual(1, _dispatcher.MalformedBatchCount);
        }

        [Test]
        public void test_dispatcher_batch_count_zero_dispatches_nothing_without_error()
        {
            RegisterRecorder(TYPE_A);

            _dispatcher.Accept(BatchMessageTypeIds.TICK_BATCH_RU, TICK, BatchBody(0));
            _dispatcher.Drain();

            Assert.AreEqual(0, _calls.Count);
            Assert.AreEqual(0, _dispatcher.MalformedBatchCount);
        }

        [Test]
        public void test_dispatcher_unwritten_batch_range_id_still_parsed_as_batch()
        {
            RegisterRecorder(TYPE_A);

            _dispatcher.Accept(0x01FF, TICK, BatchBody(1, (TYPE_A, Body(5))));
            _dispatcher.Drain();

            Assert.AreEqual(1, _calls.Count);
            Assert.AreEqual(0, _dispatcher.UnhandledCount);
        }

        // ---------- Unknown sub-messages ----------

        [Test]
        public void test_dispatcher_unknown_sub_message_skipped_by_length_rest_dispatched()
        {
            RegisterRecorder(TYPE_A);
            byte[] batch = BatchBody(3, (TYPE_A, Body(1)), (TYPE_UNKNOWN, Body(9, 9, 9, 9, 9)), (TYPE_A, Body(2)));

            int logs = CountLogs(NO_HANDLER_E9F0, () =>
            {
                _dispatcher.Accept(BatchMessageTypeIds.TICK_BATCH_RU, TICK, batch);
                _dispatcher.Accept(BatchMessageTypeIds.TICK_BATCH_RU, TICK, batch);
                _dispatcher.Drain();
            });

            Assert.AreEqual(1, logs);
            Assert.AreEqual(4, _calls.Count);
            CollectionAssert.AreEqual(new byte[] { 2 }, _calls[1].Body);
            Assert.AreEqual(2, _dispatcher.SkippedSubMessageCount);
            Assert.AreEqual(0, _dispatcher.MalformedBatchCount);
        }

        [Test]
        public void test_dispatcher_batch_trailing_bytes_after_declared_count_dispatch_and_count_malformed()
        {
            RegisterRecorder(TYPE_A);
            byte[] batch = BatchBody(1, (TYPE_A, Body(1)), (TYPE_A, Body(2)));

            _dispatcher.Accept(BatchMessageTypeIds.TICK_BATCH_RU, TICK, batch);
            _dispatcher.Drain();

            Assert.AreEqual(1, _calls.Count);
            CollectionAssert.AreEqual(new byte[] { 1 }, _calls[0].Body);
            Assert.AreEqual(1, _dispatcher.MalformedBatchCount);
        }

        // ---------- Zone exit ----------

        [Test]
        public void test_dispatcher_zone_exit_clears_queue_and_calls_each_listener_once()
        {
            RegisterRecorder(TYPE_A);
            var first = new ExitCounter();
            var second = new ExitCounter();
            _dispatcher.AddZoneExitListener(first);
            _dispatcher.AddZoneExitListener(second);
            _dispatcher.Accept(TYPE_A, TICK, Body(1));
            _dispatcher.Accept(TYPE_A, TICK, Body(2));
            _dispatcher.Accept(TYPE_A, TICK, Body(3));

            _dispatcher.OnZoneExit();
            _dispatcher.Drain();

            Assert.AreEqual(0, _calls.Count);
            Assert.AreEqual(0, _dispatcher.QueuedCount);
            Assert.AreEqual(1, first.Count);
            Assert.AreEqual(1, second.Count);
        }

        [Test]
        public void test_dispatcher_zone_exit_during_drain_stops_the_rest_of_the_drain()
        {
            RegisterRecorder(TYPE_A);
            _dispatcher.Register(TYPE_B, (t, b) => _dispatcher.OnZoneExit());
            _dispatcher.Accept(TYPE_A, TICK, Body(1));
            _dispatcher.Accept(TYPE_B, TICK, Body(2));
            _dispatcher.Accept(TYPE_A, TICK, Body(3));

            _dispatcher.Drain();
            _dispatcher.Drain();

            Assert.AreEqual(1, _calls.Count);
            CollectionAssert.AreEqual(new byte[] { 1 }, _calls[0].Body);
        }

        [Test]
        public void test_dispatcher_zone_exit_throwing_listener_logged_and_others_still_called()
        {
            var after = new ExitCounter();
            _dispatcher.AddZoneExitListener(new ThrowingExit());
            _dispatcher.AddZoneExitListener(after);
            LogAssert.Expect(LogType.Error, new Regex("zone exit listener threw InvalidOperationException"));

            _dispatcher.OnZoneExit();

            Assert.AreEqual(1, after.Count);
            Assert.AreEqual(1, _dispatcher.HandlerErrorCount);
        }

        [Test]
        public void test_dispatcher_add_null_exit_listener_throws()
        {
            Assert.Throws<ArgumentNullException>(() => _dispatcher.AddZoneExitListener(null));
        }

        // ---------- Allocation ----------

        [Test]
        public void test_dispatcher_dispatch_and_drain_do_not_allocate_after_warm_up()
        {
            int handled = 0;
            _dispatcher.Register(TYPE_A, (t, b) => handled += b.Length);
            _dispatcher.Register(TYPE_C, (t, b) => handled += b.Length);
            byte[] single = Body(1, 2, 3, 4);
            byte[] batch = BatchBody(2, (TYPE_C, Body(5, 6)), (TYPE_UNKNOWN, Body(7)));
            // Warm-up fills and drains BOTH queue buffers (the dispatcher double-buffers), so neither grows below.
            for (int round = 0; round < 2; round++)
            {
                for (int i = 0; i < 1000; i++)
                {
                    _dispatcher.Accept(TYPE_A, TICK, single);
                    _dispatcher.Accept(BatchMessageTypeIds.TICK_BATCH_RU, TICK, batch);
                }

                _dispatcher.Drain();
            }

            Assert.Greater(handled, 0);

            // GC.GetAllocatedBytesForCurrentThread reports nothing on Unity's Mono (PotionClientCooldown_tests, 2026-11-30);
            // the Unity Test Framework constraint uses the profiler's GC.Alloc recorder instead.
            Assert.That(() =>
            {
                for (int i = 0; i < 500; i++)
                {
                    _dispatcher.Accept(TYPE_A, TICK, single);
                    _dispatcher.Accept(BatchMessageTypeIds.TICK_BATCH_RU, TICK, batch);
                }

                _dispatcher.Drain();
            }, Is.Not.AllocatingGCMemory());
        }

        // ---------- Session wiring ----------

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
            public void Complete(LoginResponse response) { _pending.Dequeue()(response); }
            public int Pending => _pending.Count;
        }

        private sealed class FakeClock : IClientSessionClock
        {
            public double Now { get; set; }
        }

        private static readonly byte[] Token = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 };

        private FakeTransport _transport;
        private FakeLogin _login;
        private ClientZoneSession _session;
        private ExitCounter _exit;

        private void NewSession(int reconnectLoginAttempts = 5)
        {
            _transport = new FakeTransport();
            _login = new FakeLogin();
            _session = new ClientZoneSession(
                new ClientZoneSessionConfig { GatewayBaseUrl = "https://127.0.0.1:8443", ReconnectLoginAttempts = reconnectLoginAttempts },
                _login, _transport, new FakeClock(), null);
            _session.SetMessageDispatcher(_dispatcher);
            _exit = new ExitCounter();
            _dispatcher.AddZoneExitListener(_exit);
        }

        private void LoginOk()
        {
            _login.Complete(LoginResponse.ForSuccess((byte[])Token.Clone(), new CharacterID(7u), new ZoneID(3u), 7777));
        }

        private void ConnectAndEnter()
        {
            LoginOk();
            _transport.Listener.OnConnected();
            Feed(SnapshotFragment());
            Assert.AreEqual(ClientZoneSessionState.Entered, _session.State);
        }

        // Story 014: the server sends LocalPlayerIdentity before the snapshot; a fragment fed during AwaitingEntry gets it first.
        // This helper therefore never exercises a missing identity: that path (MissingLocalIdentity), the identity during
        // Connecting and the reconnect id are covered in ClientStateMirror/LocalPlayerIdentity_tests.cs, whose Feed does not inject.
        private void Feed(byte[] message)
        {
            if (message.Length >= 2 && BinaryPrimitives.ReadUInt16LittleEndian(message) == ZoneStateSnapshotFragment.MessageTypeId
                && _session.State == ClientZoneSessionState.AwaitingEntry && _session.LocalEntityId == 0u)
            {
                var identity = new byte[LocalPlayerIdentity.WireSize];
                MessageEnvelopeCodec.Write(identity, new ServerMessageEnvelope(LocalPlayerIdentity.MessageTypeId, 1u, 0u));
                LocalPlayerIdentityCodec.WriteBody(identity.AsSpan(ENVELOPE), new LocalPlayerIdentity(new EntityID(42u)));
                _transport.Listener.OnMessageReceived(identity);
            }

            _transport.Listener.OnMessageReceived(message);
        }

        private static byte[] SnapshotFragment()
        {
            var payload = new byte[8];
            var message = new byte[ENVELOPE + ZoneStateSnapshotFragment.HeaderSize + payload.Length];
            MessageEnvelopeCodec.Write(message, new ServerMessageEnvelope(ZoneStateSnapshotFragment.MessageTypeId, 1u, 0u));
            ZoneStateSnapshotFragmentCodec.WriteBody(message.AsSpan(ENVELOPE), new ZoneStateSnapshotFragment(100u, 1, 0), payload);
            return message;
        }

        private static byte[] Message(ushort type, uint tick, byte[] body)
        {
            var message = new byte[ENVELOPE + body.Length];
            MessageEnvelopeCodec.Write(message, new ServerMessageEnvelope(type, 1u, tick));
            body.CopyTo(message, ENVELOPE);
            return message;
        }

        [Test]
        public void test_dispatcher_session_entered_forwards_other_messages_with_tick_and_body()
        {
            RegisterRecorder(TYPE_A);
            NewSession();
            _session.Begin("alice", "pw");
            ConnectAndEnter();

            Feed(Message(TYPE_A, 42u, Body(8, 9)));
            Assert.AreEqual(0, _calls.Count);
            _dispatcher.Drain();

            Assert.AreEqual(1, _calls.Count);
            Assert.AreEqual(42u, _calls[0].Tick);
            CollectionAssert.AreEqual(new byte[] { 8, 9 }, _calls[0].Body);
        }

        [Test]
        public void test_dispatcher_session_messages_and_heartbeat_never_reach_dispatcher()
        {
            NewSession();
            _session.Begin("alice", "pw");
            ConnectAndEnter();

            Feed(SnapshotFragment());
            Feed(Message(HeartbeatMessage.MessageTypeId, 1u, Body()));

            Assert.AreEqual(0, _dispatcher.QueuedCount);
            Assert.AreEqual(0, _dispatcher.UnhandledCount);
            Assert.AreEqual(0, _dispatcher.DroppedBeforeEntryCount);
        }

        [Test]
        public void test_dispatcher_session_messages_before_entry_dropped_and_counted()
        {
            RegisterRecorder(TYPE_A);
            RegisterRecorder(TYPE_C);
            NewSession();
            _session.Begin("alice", "pw");
            LoginOk();
            _transport.Listener.OnConnected();
            Assert.AreEqual(ClientZoneSessionState.AwaitingEntry, _session.State);

            Feed(Message(TYPE_A, 1u, Body(1)));
            Feed(Message(BatchMessageTypeIds.TICK_BATCH_RU, 1u, BatchBody(1, (TYPE_C, Body(2)))));

            Assert.AreEqual(0, _dispatcher.QueuedCount);
            Assert.AreEqual(2, _dispatcher.DroppedBeforeEntryCount);

            Feed(SnapshotFragment());
            Feed(Message(TYPE_A, 1u, Body(1)));
            Feed(Message(BatchMessageTypeIds.TICK_BATCH_RU, 1u, BatchBody(1, (TYPE_C, Body(2)))));
            Assert.AreEqual(2, _dispatcher.QueuedCount);
        }

        [Test]
        public void test_dispatcher_session_reconnect_from_entered_clears_queue_and_calls_exit_once()
        {
            RegisterRecorder(TYPE_A);
            NewSession();
            _session.Begin("alice", "pw");
            ConnectAndEnter();
            Feed(Message(TYPE_A, 1u, Body(1)));
            Feed(Message(TYPE_A, 1u, Body(2)));
            Feed(Message(TYPE_A, 1u, Body(3)));

            _transport.Listener.OnDisconnected();

            Assert.AreEqual(ClientZoneSessionState.Reconnecting, _session.State);
            Assert.AreEqual(0, _dispatcher.QueuedCount);
            Assert.AreEqual(1, _exit.Count);
            _dispatcher.Drain();
            Assert.AreEqual(0, _calls.Count);
        }

        [Test]
        public void test_dispatcher_session_leave_from_entered_calls_exit_once()
        {
            NewSession();
            _session.Begin("alice", "pw");
            ConnectAndEnter();

            _session.Leave();
            _session.Leave();

            Assert.AreEqual(ClientZoneSessionState.Ended, _session.State);
            Assert.AreEqual(1, _exit.Count);
        }

        [Test]
        public void test_dispatcher_session_end_before_entry_does_not_call_exit()
        {
            NewSession();
            _session.Begin("alice", "pw");
            LoginOk();

            _session.Leave();

            Assert.AreEqual(0, _exit.Count);
        }

        [Test]
        public void test_dispatcher_session_without_dispatcher_ignores_other_messages()
        {
            NewSession();
            _session.SetMessageDispatcher(null);
            _session.Begin("alice", "pw");
            ConnectAndEnter();

            Assert.DoesNotThrow(() => Feed(Message(TYPE_A, 1u, Body(1))));
            Assert.AreEqual(0, _dispatcher.QueuedCount);
        }

        private static byte[] ZoneSessionEndedMessage()
        {
            var message = new byte[ENVELOPE + ZoneSessionEnded.BodySize];
            MessageEnvelopeCodec.Write(message, new ServerMessageEnvelope(ZoneSessionEnded.MessageTypeId, 1u, 0u));
            BinaryPrimitives.WriteUInt32LittleEndian(message.AsSpan(ENVELOPE), 3u);
            message[ENVELOPE + 4] = 0;
            BinaryPrimitives.WriteInt32LittleEndian(message.AsSpan(ENVELOPE + 5), 30);
            return message;
        }

        private static byte[] ZoneFullMessage()
        {
            var message = new byte[ENVELOPE + ZoneFullResponse.BodySize];
            MessageEnvelopeCodec.Write(message, new ServerMessageEnvelope(ZoneFullResponse.MessageTypeId, 1u, 0u));
            ZoneFullResponseCodec.WriteBody(message.AsSpan(ENVELOPE), new ZoneFullResponse(new ZoneID(3u), JoinRejectedReason.ZoneFull, 5));
            return message;
        }

        private void AssertDispatcherUntouched()
        {
            Assert.AreEqual(0, _dispatcher.QueuedCount);
            Assert.AreEqual(0, _dispatcher.UnhandledCount);
            Assert.AreEqual(0, _dispatcher.DroppedBeforeEntryCount);
            Assert.AreEqual(0, _dispatcher.MalformedBatchCount);
        }

        [Test]
        public void test_dispatcher_session_truncated_envelope_ignored_without_throw()
        {
            NewSession();
            _session.Begin("alice", "pw");
            ConnectAndEnter();

            Assert.DoesNotThrow(() => Feed(new byte[ENVELOPE - 5]));

            AssertDispatcherUntouched();
            Assert.AreEqual(ClientZoneSessionState.Entered, _session.State);
        }

        [Test]
        public void test_dispatcher_session_zone_full_before_entry_not_forwarded()
        {
            NewSession();
            _session.Begin("alice", "pw");
            LoginOk();
            _transport.Listener.OnConnected();

            Feed(ZoneFullMessage());

            AssertDispatcherUntouched();
            Assert.AreEqual(ClientZoneSessionState.Ended, _session.State);
            Assert.AreEqual(0, _exit.Count);
        }

        [Test]
        public void test_dispatcher_session_server_ended_from_entered_not_forwarded_and_exit_once()
        {
            RegisterRecorder(TYPE_A);
            NewSession();
            _session.Begin("alice", "pw");
            ConnectAndEnter();
            Feed(Message(TYPE_A, 1u, Body(1)));
            Feed(Message(TYPE_A, 1u, Body(2)));
            Feed(Message(TYPE_A, 1u, Body(3)));

            Feed(ZoneSessionEndedMessage());

            Assert.AreEqual(1, _exit.Count);
            Assert.AreEqual(0, _dispatcher.QueuedCount);
            Assert.AreEqual(0, _dispatcher.UnhandledCount);
            Assert.AreEqual(ClientZoneSessionState.Reconnecting, _session.State);
        }

        [Test]
        public void test_dispatcher_session_reconnect_then_failed_login_does_not_call_exit_twice()
        {
            NewSession(reconnectLoginAttempts: 1); // no retry: the single refused login ends the session
            _session.Begin("alice", "pw");
            ConnectAndEnter();
            _transport.Listener.OnDisconnected();

            _login.Complete(LoginResponse.ForFailure(AuthFailureReason.InvalidCredentials));

            Assert.AreEqual(ClientZoneSessionState.Ended, _session.State);
            Assert.AreEqual(1, _exit.Count);
        }

        [Test]
        public void test_dispatcher_session_reenter_then_second_drop_calls_exit_again()
        {
            RegisterRecorder(TYPE_A);
            NewSession();
            _session.Begin("alice", "pw");
            ConnectAndEnter();
            _transport.Listener.OnDisconnected();
            ConnectAndEnter();
            Feed(Message(TYPE_A, 1u, Body(1)));
            Assert.AreEqual(1, _dispatcher.QueuedCount, "messages flow again after re-entry");

            _transport.Listener.OnDisconnected();

            Assert.AreEqual(2, _exit.Count);
        }

        [Test]
        public void test_dispatcher_session_exit_listener_calling_leave_ends_once_without_reconnect()
        {
            NewSession();
            _session.Begin("alice", "pw");
            ConnectAndEnter();
            _exit.OnExit = () => _session.Leave();

            _transport.Listener.OnDisconnected();

            Assert.AreEqual(ClientZoneSessionState.Ended, _session.State);
            Assert.AreEqual(1, _exit.Count);
            Assert.AreEqual(0, _login.Pending, "no reconnect login after the listener ended the session");
        }

        [Test]
        public void test_dispatcher_session_message_while_connecting_dropped_and_counted()
        {
            RegisterRecorder(TYPE_A);
            NewSession();
            _session.Begin("alice", "pw");
            LoginOk();
            Assert.AreEqual(ClientZoneSessionState.Connecting, _session.State);

            Feed(Message(TYPE_A, 1u, Body(1)));

            Assert.AreEqual(0, _dispatcher.QueuedCount);
            Assert.AreEqual(1, _dispatcher.DroppedBeforeEntryCount);
        }
    }
}
