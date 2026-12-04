using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using IronGrind.Authentication;
using IronGrind.CharacterPersistence;
using IronGrind.CharacterStats;
using IronGrind.Client.Mirrors;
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
    /// <summary>Client State Mirror Story 009: the local dead state (death-overlay.md Gap B / OQ-DO-3).</summary>
    [TestFixture]
    internal sealed class LocalDeathState_Tests
    {
        private const uint LOCAL_ID = 7u;
        private const uint OTHER_ID = 9u;
        private const uint SERVER_TICK = 500u;
        private const double T = 0.0; // so (T + 0.7) - T is exactly 0.7 and the boundary test does not depend on rounding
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
        private ClientZoneSession _session;
        private FakeClock _clock;
        private ClientDeathStateMirror _death;
        private int _deadEvents;
        private int _inputEvents;

        [SetUp]
        public void SetUp()
        {
            _transport = new FakeTransport();
            _login = new FakeLogin();
            _session = new ClientZoneSession(new ClientZoneSessionConfig { GatewayBaseUrl = "https://127.0.0.1:8443" },
                _login, _transport, new FakeClock(), null);
            _clock = new FakeClock { Now = T };
            ResetCounts();
            _death = new ClientDeathStateMirror(_session, _clock);
            _session.SnapshotAssembled += _death.OnSnapshotAssembled;
            _death.DeadChanged += () => _deadEvents++;
            _death.DeathStateChanged += () => _inputEvents++;
        }

        // ---------- builders ----------

        private static EntityState Player(uint id, bool dead)
            => EntityState.CreatePlayer(new EntityID(id), 0, 0, 0, 0, 0, 0, 32767, dead ? 0 : 50, 100, false, false, 0, 0,
                "P" + id, 1, 10, 20, 0, dead, dead ? 60u : 0u);

        private static byte[] Snapshot(params EntityState[] entries)
        {
            var buffer = new byte[1024];
            int offset = 0;
            for (int i = 0; i < entries.Length; i++)
            {
                offset += EntityStateCodec.WriteBody(buffer.AsSpan(offset), entries[i]);
            }

            return buffer.AsSpan(0, offset).ToArray();
        }

        private static byte[] Identity(uint id)
        {
            var message = new byte[LocalPlayerIdentity.WireSize];
            MessageEnvelopeCodec.Write(message, new ServerMessageEnvelope(LocalPlayerIdentity.MessageTypeId, 1u, SERVER_TICK));
            LocalPlayerIdentityCodec.WriteBody(message.AsSpan(ENVELOPE), new LocalPlayerIdentity(new EntityID(id)));
            return message;
        }

        private static byte[] Fragment(byte[] payload)
        {
            var message = new byte[ENVELOPE + ZoneStateSnapshotFragment.HeaderSize + payload.Length];
            MessageEnvelopeCodec.Write(message, new ServerMessageEnvelope(ZoneStateSnapshotFragment.MessageTypeId, 2u, SERVER_TICK));
            ZoneStateSnapshotFragmentCodec.WriteBody(message.AsSpan(ENVELOPE), new ZoneStateSnapshotFragment(100u, 1, 0), payload);
            return message;
        }

        private void EnterWith(bool localDead)
        {
            _session.Begin("alice", "pw");
            _login.Complete();
            _transport.Listener.OnConnected();
            _transport.Listener.OnMessageReceived(Identity(LOCAL_ID));
            _transport.Listener.OnMessageReceived(Fragment(Snapshot(Player(LOCAL_ID, localDead), Player(OTHER_ID, false))));
            Assert.That(_session.State, Is.EqualTo(ClientZoneSessionState.Entered));
        }

        private static byte[] Entered(uint id)
        {
            var body = new byte[DeathStateEntered.BodySize];
            DeathStateEnteredCodec.WriteBody(body, id, 7);
            return body;
        }

        private static byte[] Confirmed(uint id)
        {
            var body = new byte[RespawnConfirmed.BodySize];
            RespawnConfirmedCodec.WriteBody(body, id);
            return body;
        }

        private void Die()
        {
            _death.OnDeathStateEntered(SERVER_TICK, Entered(LOCAL_ID));
        }

        private void ResetCounts()
        {
            _deadEvents = 0;
            _inputEvents = 0;
        }

        private void AssertState(bool dead, bool deadOrRespawning)
        {
            Assert.That(_death.IsDead, Is.EqualTo(dead), "IsDead");
            Assert.That(_death.IsDeadOrRespawning, Is.EqualTo(deadOrRespawning), "IsDeadOrRespawning");
        }

        // ---------- construction ----------

        [Test]
        public void test_death_mirror_ctor_null_arguments_throw()
        {
            Assert.Throws<ArgumentNullException>(() => new ClientDeathStateMirror(null, _clock));
            Assert.Throws<ArgumentNullException>(() => new ClientDeathStateMirror(_session, null));
        }

        [Test]
        public void test_death_mirror_new_instance_is_alive()
        {
            AssertState(false, false);
            Assert.That(ClientDeathStateMirror.RESPAWN_INPUT_BLOCK_SECONDS, Is.EqualTo(0.7));
        }

        // ---------- AC Enter ----------

        [Test]
        public void test_death_mirror_local_death_state_entered_sets_both_and_raises_once_each()
        {
            // Arrange
            EnterWith(false);
            ResetCounts();

            // Act
            Die();

            // Assert
            AssertState(true, true);
            Assert.That(_deadEvents, Is.EqualTo(1));
            Assert.That(_inputEvents, Is.EqualTo(1));
        }

        // ---------- AC Snapshot ----------

        [Test]
        public void test_death_mirror_entry_snapshot_marking_local_dead_sets_both()
        {
            // Act
            EnterWith(true);

            // Assert
            AssertState(true, true);
            Assert.That(_deadEvents, Is.EqualTo(1));
            Assert.That(_inputEvents, Is.EqualTo(1));
        }

        [Test]
        public void test_death_mirror_entry_snapshot_alive_raises_nothing()
        {
            // Act
            EnterWith(false);

            // Assert
            AssertState(false, false);
            Assert.That(_deadEvents, Is.Zero);
            Assert.That(_inputEvents, Is.Zero);
        }

        [Test]
        public void test_death_mirror_alive_snapshot_after_dead_clears_both()
        {
            // Arrange
            EnterWith(true);
            ResetCounts();
            byte[] alive = Snapshot(Player(LOCAL_ID, false));

            // Act
            _death.OnSnapshotAssembled(alive, alive.Length);

            // Assert
            AssertState(false, false);
            Assert.That(_deadEvents, Is.EqualTo(1));
            Assert.That(_inputEvents, Is.EqualTo(1));
        }

        [Test]
        public void test_death_mirror_snapshot_without_local_entry_changes_nothing()
        {
            // Arrange
            EnterWith(false);
            Die();
            ResetCounts();
            byte[] othersOnly = Snapshot(Player(OTHER_ID, false));

            // Act
            _death.OnSnapshotAssembled(othersOnly, othersOnly.Length);
            _death.OnSnapshotAssembled(null, 0);

            // Assert
            AssertState(true, true);
            Assert.That(_deadEvents + _inputEvents, Is.Zero);
        }

        [Test]
        public void test_death_mirror_dead_snapshot_inside_window_cancels_it()
        {
            // Arrange
            EnterWith(false);
            Die();
            _death.OnRespawnConfirmed(SERVER_TICK, Confirmed(LOCAL_ID));
            ResetCounts();
            byte[] dead = Snapshot(Player(LOCAL_ID, true));

            // Act
            _death.OnSnapshotAssembled(dead, dead.Length);
            _clock.Now = T + 5.0;
            _death.Tick();

            // Assert
            AssertState(true, true);
            Assert.That(_deadEvents, Is.EqualTo(1));
            Assert.That(_inputEvents, Is.Zero);
        }

        [Test]
        public void test_death_mirror_alive_snapshot_inside_window_clears_input_at_once()
        {
            // Arrange
            EnterWith(false);
            Die();
            _death.OnRespawnConfirmed(SERVER_TICK, Confirmed(LOCAL_ID));
            ResetCounts();
            byte[] alive = Snapshot(Player(LOCAL_ID, false));

            // Act
            _clock.Now = T + 0.3;
            _death.OnSnapshotAssembled(alive, alive.Length);
            _clock.Now = T + 5.0;
            _death.Tick();

            // Assert
            AssertState(false, false);
            Assert.That(_deadEvents, Is.Zero);
            Assert.That(_inputEvents, Is.EqualTo(1));
        }

        [Test]
        public void test_death_mirror_dead_snapshot_while_dead_raises_nothing()
        {
            // Arrange
            EnterWith(true);
            ResetCounts();
            byte[] dead = Snapshot(Player(LOCAL_ID, true));

            // Act
            _death.OnSnapshotAssembled(dead, dead.Length);

            // Assert
            AssertState(true, true);
            Assert.That(_deadEvents + _inputEvents, Is.Zero);
        }

        [Test]
        public void test_death_mirror_messages_before_identity_ignored_with_warning()
        {
            // Arrange: no entry, so LocalEntityId is 0
            Assert.That(_session.LocalEntityId, Is.EqualTo(0u));
            byte[] dead = Snapshot(Player(LOCAL_ID, true)); // no local id yet, so even the right entry must not match
            LogAssert.Expect(LogType.Warning, new Regex(@"\[ClientDeathStateMirror\] ignoring DeathStateEntered for entity 0 \(local 0\)"));
            LogAssert.Expect(LogType.Warning, new Regex(@"\[ClientDeathStateMirror\] ignoring RespawnConfirmed for entity 0 \(local 0\)"));

            // Act
            _death.OnDeathStateEntered(SERVER_TICK, Entered(0u));
            _death.OnRespawnConfirmed(SERVER_TICK, Confirmed(0u));
            _death.OnSnapshotAssembled(dead, dead.Length);

            // Assert
            AssertState(false, false);
            Assert.That(_deadEvents + _inputEvents, Is.Zero);
            LogAssert.NoUnexpectedReceived();
        }

        // ---------- AC Respawn ----------

        [Test]
        public void test_death_mirror_respawn_clears_panel_at_t_and_input_at_t_plus_0_7()
        {
            // Arrange
            EnterWith(false);
            Die();
            ResetCounts();

            // Act / Assert: at T
            _death.OnRespawnConfirmed(SERVER_TICK, Confirmed(LOCAL_ID));
            AssertState(false, true);
            Assert.That(_deadEvents, Is.EqualTo(1));
            Assert.That(_inputEvents, Is.Zero);

            // Act / Assert: just before the end
            _clock.Now = T + 0.69;
            _death.Tick();
            AssertState(false, true);
            Assert.That(_inputEvents, Is.Zero);

            // Act / Assert: at T + 0.7 s
            _clock.Now = T + ClientDeathStateMirror.RESPAWN_INPUT_BLOCK_SECONDS;
            _death.Tick();
            AssertState(false, false);
            Assert.That(_inputEvents, Is.EqualTo(1));

            // Act / Assert: later ticks raise nothing more
            _clock.Now = T + 2.0;
            _death.Tick();
            Assert.That(_inputEvents, Is.EqualTo(1));
            Assert.That(_deadEvents, Is.EqualTo(1));
        }

        [Test]
        public void test_death_mirror_tick_without_window_does_nothing()
        {
            // Arrange
            EnterWith(false);
            Die();
            ResetCounts();

            // Act
            _clock.Now = T + 10.0;
            _death.Tick();

            // Assert
            AssertState(true, true);
            Assert.That(_deadEvents + _inputEvents, Is.Zero);
        }

        [Test]
        public void test_death_mirror_tick_while_alive_raises_nothing()
        {
            // Arrange
            EnterWith(false);
            ResetCounts();

            // Act
            _clock.Now = T + 10.0;
            _death.Tick();

            // Assert
            AssertState(false, false);
            Assert.That(_deadEvents + _inputEvents, Is.Zero);
        }

        // ---------- AC Only death messages ----------

        [Test]
        public void test_death_mirror_death_state_entered_for_other_id_ignored_and_warns_once()
        {
            // Arrange
            EnterWith(false);
            ResetCounts();
            LogAssert.Expect(LogType.Warning, new Regex(@"\[ClientDeathStateMirror\] ignoring DeathStateEntered for entity 9 \(local 7\)"));

            // Act
            _death.OnDeathStateEntered(SERVER_TICK, Entered(OTHER_ID));
            _death.OnDeathStateEntered(SERVER_TICK, Entered(OTHER_ID));

            // Assert
            AssertState(false, false);
            Assert.That(_deadEvents + _inputEvents, Is.Zero);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_death_mirror_respawn_confirmed_for_other_id_ignored_and_warns_once()
        {
            // Arrange
            EnterWith(false);
            Die();
            ResetCounts();
            LogAssert.Expect(LogType.Warning, new Regex(@"\[ClientDeathStateMirror\] ignoring RespawnConfirmed for entity 9 \(local 7\)"));

            // Act
            _death.OnRespawnConfirmed(SERVER_TICK, Confirmed(OTHER_ID));
            _death.OnRespawnConfirmed(SERVER_TICK, Confirmed(OTHER_ID));
            _clock.Now = T + 5.0;
            _death.Tick();

            // Assert
            AssertState(true, true);
            Assert.That(_deadEvents + _inputEvents, Is.Zero);
            LogAssert.NoUnexpectedReceived();
        }

        // ---------- AC Repeat / order ----------

        [Test]
        public void test_death_mirror_second_death_state_entered_raises_nothing()
        {
            // Arrange
            EnterWith(false);
            Die();
            ResetCounts();

            // Act
            Die();

            // Assert
            AssertState(true, true);
            Assert.That(_deadEvents + _inputEvents, Is.Zero);
        }

        [Test]
        public void test_death_mirror_respawn_confirmed_while_alive_ignored()
        {
            // Arrange
            EnterWith(false);
            ResetCounts();

            // Act
            _death.OnRespawnConfirmed(SERVER_TICK, Confirmed(LOCAL_ID));
            _clock.Now = T + 5.0;
            _death.Tick();

            // Assert
            AssertState(false, false);
            Assert.That(_deadEvents + _inputEvents, Is.Zero);
        }

        [Test]
        public void test_death_mirror_second_respawn_confirmed_in_window_does_not_restart_it()
        {
            // Arrange
            EnterWith(false);
            Die();
            _death.OnRespawnConfirmed(SERVER_TICK, Confirmed(LOCAL_ID));
            ResetCounts();

            // Act
            _clock.Now = T + 0.5;
            _death.OnRespawnConfirmed(SERVER_TICK, Confirmed(LOCAL_ID));
            _clock.Now = T + ClientDeathStateMirror.RESPAWN_INPUT_BLOCK_SECONDS;
            _death.Tick();

            // Assert
            AssertState(false, false);
            Assert.That(_deadEvents, Is.Zero);
            Assert.That(_inputEvents, Is.EqualTo(1));
        }

        // ---------- AC Death inside the window ----------

        [Test]
        public void test_death_mirror_death_inside_window_cancels_it()
        {
            // Arrange
            EnterWith(false);
            Die();
            _death.OnRespawnConfirmed(SERVER_TICK, Confirmed(LOCAL_ID));
            ResetCounts();

            // Act
            _clock.Now = T + 0.3;
            Die();
            _clock.Now = T + 1.0;
            _death.Tick();

            // Assert
            AssertState(true, true);
            Assert.That(_deadEvents, Is.EqualTo(1));
            Assert.That(_inputEvents, Is.Zero);
        }

        // ---------- AC Zone exit ----------

        [Test]
        public void test_death_mirror_zone_exit_while_dead_resets_both()
        {
            // Arrange
            EnterWith(false);
            Die();
            ResetCounts();

            // Act
            _death.OnZoneExit();

            // Assert
            AssertState(false, false);
            Assert.That(_deadEvents, Is.EqualTo(1));
            Assert.That(_inputEvents, Is.EqualTo(1));
        }

        [Test]
        public void test_death_mirror_zone_exit_inside_window_clears_input_at_once()
        {
            // Arrange
            EnterWith(false);
            Die();
            _death.OnRespawnConfirmed(SERVER_TICK, Confirmed(LOCAL_ID));
            ResetCounts();

            // Act
            _death.OnZoneExit();
            _clock.Now = T + 1.0;
            _death.Tick();

            // Assert
            AssertState(false, false);
            Assert.That(_deadEvents, Is.Zero);
            Assert.That(_inputEvents, Is.EqualTo(1));
        }

        [Test]
        public void test_death_mirror_zone_exit_while_alive_raises_nothing()
        {
            // Arrange
            EnterWith(false);

            // Act
            _death.OnZoneExit();

            // Assert
            AssertState(false, false);
            Assert.That(_deadEvents + _inputEvents, Is.Zero);
        }

        [Test]
        public void test_death_mirror_exit_then_dead_snapshot_on_next_entry_is_dead()
        {
            // Arrange
            EnterWith(false);
            Die();
            _death.OnZoneExit();
            Assert.That(_death.IsDeadOrRespawning, Is.False);
            byte[] dead = Snapshot(Player(LOCAL_ID, true));

            // Act
            _death.OnSnapshotAssembled(dead, dead.Length);

            // Assert
            AssertState(true, true);
        }

        // ---------- AC Malformed ----------

        [Test]
        public void test_death_mirror_malformed_bodies_ignored_and_warn_once_per_type()
        {
            // Arrange
            EnterWith(false);
            Die();
            ResetCounts();
            LogAssert.Expect(LogType.Warning, new Regex(@"\[ClientDeathStateMirror\] ignoring a malformed DeathStateEntered body \(3 bytes\)"));
            LogAssert.Expect(LogType.Warning, new Regex(@"\[ClientDeathStateMirror\] ignoring a malformed RespawnConfirmed body \(2 bytes\)"));

            // Act
            _death.OnDeathStateEntered(SERVER_TICK, new byte[3]);
            _death.OnDeathStateEntered(SERVER_TICK, new byte[3]);
            _death.OnRespawnConfirmed(SERVER_TICK, new byte[2]);
            _death.OnRespawnConfirmed(SERVER_TICK, new byte[2]);

            // Assert
            AssertState(true, true);
            Assert.That(_deadEvents + _inputEvents, Is.Zero);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_death_mirror_malformed_and_other_id_warnings_are_independent()
        {
            // Arrange
            EnterWith(false);
            Die();
            ResetCounts();
            LogAssert.Expect(LogType.Warning, new Regex(@"ignoring a malformed DeathStateEntered body"));
            LogAssert.Expect(LogType.Warning, new Regex(@"ignoring DeathStateEntered for entity 9"));
            LogAssert.Expect(LogType.Warning, new Regex(@"ignoring a malformed RespawnConfirmed body"));
            LogAssert.Expect(LogType.Warning, new Regex(@"ignoring RespawnConfirmed for entity 9"));

            // Act
            _death.OnDeathStateEntered(SERVER_TICK, new byte[3]);
            _death.OnDeathStateEntered(SERVER_TICK, Entered(OTHER_ID));
            _death.OnRespawnConfirmed(SERVER_TICK, new byte[2]);
            _death.OnRespawnConfirmed(SERVER_TICK, Confirmed(OTHER_ID));

            // Assert
            AssertState(true, true);
            Assert.That(_deadEvents + _inputEvents, Is.Zero);
            LogAssert.NoUnexpectedReceived();
        }

        // ---------- AC No allocation ----------

        [Test]
        public void test_death_mirror_handlers_and_tick_do_not_allocate()
        {
            // Arrange
            EnterWith(false);
            byte[] entered = Entered(LOCAL_ID);
            byte[] confirmed = Confirmed(LOCAL_ID);
            byte[] dead = Snapshot(Player(LOCAL_ID, true));
            Die();
            _death.OnRespawnConfirmed(SERVER_TICK, confirmed);
            _clock.Now = T + ClientDeathStateMirror.RESPAWN_INPUT_BLOCK_SECONDS;
            _death.Tick();
            _clock.Now = T;
            _death.OnSnapshotAssembled(dead, dead.Length);
            _death.OnZoneExit();

            // Act / Assert: the measured Tick is the one that clears the block
            Assert.That(() => _death.OnDeathStateEntered(SERVER_TICK, entered), Is.Not.AllocatingGCMemory());
            Assert.That(() => _death.OnRespawnConfirmed(SERVER_TICK, confirmed), Is.Not.AllocatingGCMemory());
            _clock.Now = T + ClientDeathStateMirror.RESPAWN_INPUT_BLOCK_SECONDS;
            Assert.That(() => _death.Tick(), Is.Not.AllocatingGCMemory());
            Assert.That(_death.IsDeadOrRespawning, Is.False);
            // OnSnapshotAssembled is not checked: it runs once per entry and the shared reader (EntityStateCodec via
            // SnapshotLocalState) decodes player names into strings, as for the story 006 / 007 mirrors.
            Assert.That(() => _death.OnZoneExit(), Is.Not.AllocatingGCMemory());
            Assert.That(() => { _ = _death.IsDeadOrRespawning; }, Is.Not.AllocatingGCMemory());
        }
    }
}
