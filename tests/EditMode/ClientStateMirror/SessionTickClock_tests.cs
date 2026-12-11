using System;
using System.Collections.Generic;
using IronGrind.Authentication;
using IronGrind.CharacterPersistence;
using IronGrind.CharacterStats;
using IronGrind.Client.Composition;
using IronGrind.Client.Session;
using IronGrind.Currency;
using IronGrind.Networking;
using NUnit.Framework;

namespace IronGrind.Tests.EditMode.ClientStateMirror
{
    /// <summary>
    /// Client State Mirror Story 013: <see cref="SessionTickClock"/> advances at the tick rate between server envelopes,
    /// capped, never backwards while connected, 0 outside an entry, reset on a new server timeline.
    /// </summary>
    [TestFixture]
    public sealed class SessionTickClock_tests
    {
        private const uint LOCAL_ID = 7u;
        private const uint ENTRY_TICK = 500u;
        private const uint LATER_TICK = 520u;
        private const uint REENTRY_TICK = 100u;
        private const uint HIGH_TICK = 5000u;
        private const uint CAP = SessionTickClock.MAX_EXTRAPOLATION_TICKS;
        private const double START_TIME = 10.0;
        private const double SECONDS_PER_TICK = 1.0 / NgoSharedSettings.TICK_RATE;
        private const int ENVELOPE = ServerMessageEnvelope.WireSize;
        private static readonly byte[] Token = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 };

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
        private FakeClock _clock;
        private ClientZoneSession _session;
        private SessionTickClock _tickClock;

        [SetUp]
        public void SetUp()
        {
            _transport = new FakeTransport();
            _login = new FakeLogin();
            _clock = new FakeClock { Now = START_TIME };
            _session = new ClientZoneSession(new ClientZoneSessionConfig { GatewayBaseUrl = "https://127.0.0.1:8443" },
                _login, _transport, _clock, null);
            _tickClock = new SessionTickClock(_session, _clock);
        }

        // ---------- helpers ----------

        private static EntityState Player(uint id)
            => EntityState.CreatePlayer(new EntityID(id), 0, 0, 0, 0, 0, 0, 32767, 50, 100, false, false, 0, 0,
                "P" + id, 1, 10, 20, 0, false, 0u);

        private static byte[] Identity(uint tick)
        {
            var message = new byte[LocalPlayerIdentity.WireSize];
            MessageEnvelopeCodec.Write(message, new ServerMessageEnvelope(LocalPlayerIdentity.MessageTypeId, 1u, tick));
            LocalPlayerIdentityCodec.WriteBody(message.AsSpan(ENVELOPE), new LocalPlayerIdentity(new EntityID(LOCAL_ID)));
            return message;
        }

        private static byte[] Fragment(uint tick)
        {
            var payload = new byte[256];
            int length = EntityStateCodec.WriteBody(payload, Player(LOCAL_ID));
            var message = new byte[ENVELOPE + ZoneStateSnapshotFragment.HeaderSize + length];
            MessageEnvelopeCodec.Write(message, new ServerMessageEnvelope(ZoneStateSnapshotFragment.MessageTypeId, 2u, tick));
            ZoneStateSnapshotFragmentCodec.WriteBody(message.AsSpan(ENVELOPE), new ZoneStateSnapshotFragment(100u, 1, 0),
                payload.AsSpan(0, length));
            return message;
        }

        private static byte[] Heartbeat(uint tick)
        {
            // Every server envelope sets LastServerTick; the session consumes heartbeats itself (no dispatcher needed).
            var message = new byte[ENVELOPE];
            MessageEnvelopeCodec.Write(message, new ServerMessageEnvelope(HeartbeatMessage.MessageTypeId, 3u, tick));
            return message;
        }

        private void Enter(uint tick)
        {
            _transport.Listener.OnConnected();
            _transport.Listener.OnMessageReceived(Identity(tick));
            _transport.Listener.OnMessageReceived(Fragment(tick));
            Assert.That(_session.State, Is.EqualTo(ClientZoneSessionState.Entered));
        }

        /// <summary>Enters at <paramref name="tick"/> and reads once (the presenter reads every frame; the first read anchors).</summary>
        private void BeginAndEnter(uint tick)
        {
            _session.Begin("alice", "pw");
            _login.Complete();
            Enter(tick);
            Assert.That(_tickClock.CurrentTick, Is.EqualTo(tick), "anchoring read");
        }

        /// <summary>Drops the connection after the ack: the session goes to Reconnecting with the token login pending.</summary>
        private void Drop()
        {
            _transport.Listener.OnDisconnected();
            Assert.That(_session.State, Is.EqualTo(ClientZoneSessionState.Reconnecting));
        }

        // The epsilon keeps floor(elapsed × rate) off a rounding edge (e.g. 10.9999… for 11 ticks); summed over a test it
        // stays far below one tick.
        private const double TIME_EPSILON = 1e-9;

        private void AdvanceTicks(double ticks) => _clock.Now += ticks * SECONDS_PER_TICK + TIME_EPSILON;

        // ---------- before entry ----------

        [Test]
        public void test_session_tick_clock_before_entry_returns_zero()
        {
            // Arrange: no session started. Act + Assert.
            Assert.That(_tickClock.CurrentTick, Is.EqualTo(0u));
            _clock.Now += 5.0;
            Assert.That(_tickClock.CurrentTick, Is.EqualTo(0u));
        }

        [Test]
        public void test_session_tick_clock_on_entry_returns_the_server_tick()
        {
            // Arrange + Act
            BeginAndEnter(ENTRY_TICK);

            // Assert
            Assert.That(_tickClock.CurrentTick, Is.EqualTo(ENTRY_TICK));
        }

        // ---------- extrapolation ----------

        [Test]
        public void test_session_tick_clock_advances_twenty_ticks_per_second_without_envelopes()
        {
            // Arrange
            BeginAndEnter(ENTRY_TICK);

            // Act + Assert: whole ticks only, then one second.
            AdvanceTicks(1.5);
            Assert.That(_tickClock.CurrentTick, Is.EqualTo(ENTRY_TICK + 1u));
            _clock.Now = START_TIME + 1.0 + TIME_EPSILON;
            Assert.That(_tickClock.CurrentTick, Is.EqualTo(ENTRY_TICK + NgoSharedSettings.TICK_RATE));
        }

        [Test]
        public void test_session_tick_clock_reanchors_on_a_new_server_tick()
        {
            // Arrange
            BeginAndEnter(ENTRY_TICK);
            AdvanceTicks(10);
            Assert.That(_tickClock.CurrentTick, Is.EqualTo(ENTRY_TICK + 10u));

            // Act
            _transport.Listener.OnMessageReceived(Heartbeat(LATER_TICK));

            // Assert
            Assert.That(_tickClock.CurrentTick, Is.EqualTo(LATER_TICK), "anchored at the new tick");
            AdvanceTicks(3);
            Assert.That(_tickClock.CurrentTick, Is.EqualTo(LATER_TICK + 3u));
        }

        [Test]
        public void test_session_tick_clock_repeated_server_tick_does_not_reanchor()
        {
            // Arrange
            BeginAndEnter(ENTRY_TICK);
            AdvanceTicks(3);

            // Act: an envelope with the same tick arrives later.
            _transport.Listener.OnMessageReceived(Heartbeat(ENTRY_TICK));

            // Assert: still counting from the first sighting.
            Assert.That(_tickClock.CurrentTick, Is.EqualTo(ENTRY_TICK + 3u));
        }

        [Test]
        public void test_session_tick_clock_anchors_at_first_read_not_at_arrival()
        {
            // Arrange
            BeginAndEnter(ENTRY_TICK);
            _transport.Listener.OnMessageReceived(Heartbeat(LATER_TICK));

            // Act: time passes before the first read that sees the new tick.
            AdvanceTicks(5);

            // Assert: documented behaviour — the anchor is the read, so the 5 ticks are not counted.
            Assert.That(_tickClock.CurrentTick, Is.EqualTo(LATER_TICK));
        }

        [Test]
        public void test_session_tick_clock_cap_boundary_is_inclusive()
        {
            // Arrange
            BeginAndEnter(ENTRY_TICK);

            // Act + Assert
            AdvanceTicks(CAP - 1u);
            Assert.That(_tickClock.CurrentTick, Is.EqualTo(ENTRY_TICK + CAP - 1u));
            AdvanceTicks(1);
            Assert.That(_tickClock.CurrentTick, Is.EqualTo(ENTRY_TICK + CAP));
            AdvanceTicks(1);
            Assert.That(_tickClock.CurrentTick, Is.EqualTo(ENTRY_TICK + CAP), "capped");
            AdvanceTicks(10000);
            Assert.That(_tickClock.CurrentTick, Is.EqualTo(ENTRY_TICK + CAP), "still capped");
        }

        [Test]
        public void test_session_tick_clock_extrapolation_resumes_after_cap_when_a_tick_arrives()
        {
            // Arrange: capped.
            BeginAndEnter(ENTRY_TICK);
            AdvanceTicks(CAP + 100u);
            Assert.That(_tickClock.CurrentTick, Is.EqualTo(ENTRY_TICK + CAP));

            // Act: the server's next envelope is ahead of the capped value.
            uint serverNow = ENTRY_TICK + CAP + 100u;
            _transport.Listener.OnMessageReceived(Heartbeat(serverNow));

            // Assert
            Assert.That(_tickClock.CurrentTick, Is.EqualTo(serverNow));
            AdvanceTicks(2);
            Assert.That(_tickClock.CurrentTick, Is.EqualTo(serverNow + 2u));
        }

        [Test]
        public void test_session_tick_clock_does_not_advance_when_local_time_goes_backwards()
        {
            // Arrange
            BeginAndEnter(ENTRY_TICK);

            // Act
            _clock.Now -= 1.0;

            // Assert
            Assert.That(_tickClock.CurrentTick, Is.EqualTo(ENTRY_TICK));
        }

        // ---------- hold (never backwards) ----------

        [Test]
        public void test_session_tick_clock_never_decreases_when_server_tick_lands_below_extrapolation()
        {
            // Arrange
            BeginAndEnter(ENTRY_TICK);
            AdvanceTicks(30);
            uint returned = _tickClock.CurrentTick;
            Assert.That(returned, Is.EqualTo(ENTRY_TICK + 30u));

            // Act: the server's next envelope is behind the extrapolated value.
            _transport.Listener.OnMessageReceived(Heartbeat(LATER_TICK));

            // Assert
            Assert.That(_tickClock.CurrentTick, Is.EqualTo(returned), "held, not rewound");
        }

        [Test]
        public void test_session_tick_clock_hold_releases_exactly_when_server_catches_up()
        {
            // Arrange: held at ENTRY_TICK + 30 after a server tick of LATER_TICK (= ENTRY_TICK + 20).
            BeginAndEnter(ENTRY_TICK);
            AdvanceTicks(30);
            uint held = _tickClock.CurrentTick;
            _transport.Listener.OnMessageReceived(Heartbeat(LATER_TICK));
            Assert.That(_tickClock.CurrentTick, Is.EqualTo(held));

            // Act + Assert: equal at the catch-up point, then one past it.
            AdvanceTicks(held - LATER_TICK);
            Assert.That(_tickClock.CurrentTick, Is.EqualTo(held));
            AdvanceTicks(1);
            Assert.That(_tickClock.CurrentTick, Is.EqualTo(held + 1u));
        }

        // ---------- outside an entry ----------

        [Test]
        public void test_session_tick_clock_returns_zero_while_reconnecting()
        {
            // Arrange
            BeginAndEnter(ENTRY_TICK);
            AdvanceTicks(10);

            // Act
            Drop();

            // Assert: LastServerTick still holds the old entry's tick, but the clock shows nothing.
            Assert.That(_session.LastServerTick, Is.Not.EqualTo(0u));
            Assert.That(_tickClock.CurrentTick, Is.EqualTo(0u));
        }

        [Test]
        public void test_session_tick_clock_returns_zero_after_session_ended()
        {
            // Arrange
            BeginAndEnter(ENTRY_TICK);
            AdvanceTicks(10);

            // Act
            _session.LeaveImmediately();

            // Assert
            Assert.That(_session.State, Is.EqualTo(ClientZoneSessionState.Ended));
            Assert.That(_tickClock.CurrentTick, Is.EqualTo(0u));
        }

        [Test]
        public void test_session_tick_clock_new_entry_after_reconnect_starts_from_the_new_tick()
        {
            // Arrange: enter, advance, drop; the reconnecting state is read (as the presenter does every frame).
            BeginAndEnter(ENTRY_TICK);
            AdvanceTicks(40);
            Assert.That(_tickClock.CurrentTick, Is.EqualTo(ENTRY_TICK + 40u));
            Drop();
            Assert.That(_tickClock.CurrentTick, Is.EqualTo(0u));

            // Act: a new entry whose server tick is lower.
            _login.Complete();
            Enter(REENTRY_TICK);

            // Assert
            Assert.That(_session.EntryCount, Is.EqualTo(2u));
            Assert.That(_tickClock.CurrentTick, Is.EqualTo(REENTRY_TICK), "not held from the previous entry");
            AdvanceTicks(2);
            Assert.That(_tickClock.CurrentTick, Is.EqualTo(REENTRY_TICK + 2u));
        }

        [Test]
        public void test_session_tick_clock_new_timeline_far_below_the_anchor_resets_without_a_read_in_between()
        {
            // Arrange: no read lands while reconnecting.
            BeginAndEnter(HIGH_TICK);
            AdvanceTicks(10);
            Assert.That(_tickClock.CurrentTick, Is.EqualTo(HIGH_TICK + 10u));
            Drop();
            _login.Complete();

            // Act: a restarted zone, more than the cap below the old anchor.
            Enter(REENTRY_TICK);

            // Assert
            Assert.That(HIGH_TICK - REENTRY_TICK, Is.GreaterThan(CAP), "fixture precondition");
            Assert.That(_tickClock.CurrentTick, Is.EqualTo(REENTRY_TICK));
        }

        [Test]
        public void test_session_tick_clock_returns_zero_while_awaiting_entry_before_any_envelope()
        {
            // Arrange
            BeginAndEnter(ENTRY_TICK);
            Drop();
            _login.Complete();

            // Act: connected again, no envelope yet (StartConnection zeroed the tick).
            _transport.Listener.OnConnected();

            // Assert
            Assert.That(_session.State, Is.EqualTo(ClientZoneSessionState.AwaitingEntry));
            Assert.That(_tickClock.CurrentTick, Is.EqualTo(0u));
        }

        // ---------- wraparound ----------

        [Test]
        public void test_session_tick_clock_wraps_past_uint_max_without_holding()
        {
            // Arrange
            uint nearMax = uint.MaxValue - 5u;
            BeginAndEnter(nearMax);

            // Act
            AdvanceTicks(10);

            // Assert
            Assert.That(_tickClock.CurrentTick, Is.EqualTo(unchecked(nearMax + 10u)));
        }

        [Test]
        public void test_session_tick_clock_holds_across_wrap_when_server_tick_lands_behind()
        {
            // Arrange: the returned value has wrapped past 0.
            uint nearMax = uint.MaxValue - 2u;
            BeginAndEnter(nearMax);
            AdvanceTicks(5);
            uint wrapped = _tickClock.CurrentTick;
            Assert.That(wrapped, Is.EqualTo(unchecked(nearMax + 5u)));

            // Act: a server tick before the wrap arrives.
            _transport.Listener.OnMessageReceived(Heartbeat(uint.MaxValue - 1u));

            // Assert
            Assert.That(_tickClock.CurrentTick, Is.EqualTo(wrapped), "held across the wrap");
        }

        // ---------- construction ----------

        [Test]
        public void test_session_tick_clock_constructor_rejects_null_arguments()
        {
            Assert.That(() => new SessionTickClock(null, _clock), Throws.TypeOf<ArgumentNullException>());
            Assert.That(() => new SessionTickClock(_session, null), Throws.TypeOf<ArgumentNullException>());
        }
    }
}
