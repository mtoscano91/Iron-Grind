using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using IronGrind.Authentication;
using IronGrind.CharacterPersistence;
using IronGrind.CharacterStats;
using IronGrind.Client.Entities;
using IronGrind.Client.Session;
using IronGrind.Currency;
using IronGrind.Networking;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;

namespace IronGrind.Tests.EditMode.EntityDisplay
{
    /// <summary>Session plumbing shared by the registry fixtures: a real <see cref="ClientZoneSession"/> on a fake transport.</summary>
    internal sealed class RegistrySessionKit
    {
        public const uint LOCAL = 42u;
        public const int ENVELOPE = ServerMessageEnvelope.WireSize;
        private static readonly byte[] Token = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 };

        private sealed class FakeTransport : IZoneClientTransport
        {
            public IZoneClientTransportListener Listener;
            public void SetListener(IZoneClientTransportListener listener) { Listener = listener; }
            public void Start(string host, ushort port) { }
            public void Stop() { }
            public readonly byte[] Last = new byte[256];
            public int LastLength;
            public int SendCount;

            public void Send(ReadOnlySpan<byte> message)
            {
                message.CopyTo(Last);
                LastLength = message.Length;
                SendCount++;
            }
        }

        private sealed class FakeLogin : IZoneLoginService
        {
            private readonly Queue<Action<LoginResponse>> _pending = new Queue<Action<LoginResponse>>();
            public void Login(string username, string password, byte[] token, Action<LoginResponse> onDone) { _pending.Enqueue(onDone); }
            public void Complete(LoginResponse response) { _pending.Dequeue()(response); }
        }

        private sealed class FakeClock : IClientSessionClock
        {
            public double Now { get; set; }
        }

        private readonly FakeTransport _transport = new FakeTransport();
        private readonly FakeLogin _login = new FakeLogin();

        public RegistrySessionKit(ClientMessageDispatcher dispatcher = null)
        {
            Session = new ClientZoneSession(
                new ClientZoneSessionConfig { GatewayBaseUrl = "https://127.0.0.1:8443", ReconnectLoginAttempts = 5 },
                _login, _transport, new FakeClock(), null);
            if (dispatcher != null)
            {
                Session.SetMessageDispatcher(dispatcher);
            }
        }

        public ClientZoneSession Session { get; }

        /// <summary>Logs in, connects and receives the local identity (AwaitingEntry, <c>LocalEntityId</c> = <see cref="LOCAL"/>).</summary>
        public void ConnectWithIdentity()
        {
            Session.Begin("alice", "pw");
            _login.Complete(LoginResponse.ForSuccess((byte[])Token.Clone(), new CharacterID(7u), new ZoneID(3u), 7777));
            _transport.Listener.OnConnected();
            var identity = new byte[LocalPlayerIdentity.WireSize];
            MessageEnvelopeCodec.Write(identity, new ServerMessageEnvelope(LocalPlayerIdentity.MessageTypeId, 1u, 0u));
            LocalPlayerIdentityCodec.WriteBody(identity.AsSpan(ENVELOPE), new LocalPlayerIdentity(new EntityID(LOCAL)));
            Feed(identity);
            Assert.AreEqual(LOCAL, Session.LocalEntityId);
        }

        public void Feed(byte[] message) => _transport.Listener.OnMessageReceived(message);

        /// <summary>Messages the session sent so far (story 009 sender checks).</summary>
        public int SendCount => _transport.SendCount;

        /// <summary>The last message the session sent.</summary>
        public ReadOnlySpan<byte> LastSent => new ReadOnlySpan<byte>(_transport.Last, 0, _transport.LastLength);

        /// <summary>Drops the connection, completes the token login, reconnects and receives the identity again (AwaitingEntry).</summary>
        public void ReconnectWithIdentity()
        {
            _transport.Listener.OnDisconnected();
            Assert.AreEqual(ClientZoneSessionState.Reconnecting, Session.State);
            _login.Complete(LoginResponse.ForSuccess((byte[])Token.Clone(), new CharacterID(7u), new ZoneID(3u), 7777));
            _transport.Listener.OnConnected();
            var identity = new byte[LocalPlayerIdentity.WireSize];
            MessageEnvelopeCodec.Write(identity, new ServerMessageEnvelope(LocalPlayerIdentity.MessageTypeId, 1u, 0u));
            LocalPlayerIdentityCodec.WriteBody(identity.AsSpan(ENVELOPE), new LocalPlayerIdentity(new EntityID(LOCAL)));
            Feed(identity);
            Assert.AreEqual(LOCAL, Session.LocalEntityId);
        }

        /// <summary>One-fragment snapshot message carrying <paramref name="payload"/> (server tick <paramref name="tick"/>).</summary>
        public static byte[] SnapshotFragment(byte[] payload, uint tick)
        {
            var message = new byte[ENVELOPE + ZoneStateSnapshotFragment.HeaderSize + payload.Length];
            MessageEnvelopeCodec.Write(message, new ServerMessageEnvelope(ZoneStateSnapshotFragment.MessageTypeId, 1u, tick));
            ZoneStateSnapshotFragmentCodec.WriteBody(message.AsSpan(ENVELOPE), new ZoneStateSnapshotFragment(100u, 1, 0), payload);
            return message;
        }

        public static byte[] Message(ushort type, uint tick, byte[] body)
        {
            var message = new byte[ENVELOPE + body.Length];
            MessageEnvelopeCodec.Write(message, new ServerMessageEnvelope(type, 1u, tick));
            body.CopyTo(message, ENVELOPE);
            return message;
        }

        // ---- bodies ----

        public static EntityState Player(uint id, short x, short z, int hp, int maxHp, bool dead, string name, int level, short facing = 0)
            => EntityState.CreatePlayer(new EntityID(id), x, 0, z, 0, 0, 0, 32767, hp, maxHp, false, false, 0, facing, name, level,
                10, 20, 0, dead, 0u);

        public static EntityState Mob(uint id, ushort type, short x, short z, int hp, int maxHp, short facing = 0)
            => EntityState.CreateMob(new EntityID(id), x, 0, z, 0, 0, 0, 32767, hp, maxHp, false, 0, facing, type);

        public static byte[] Snapshot(params EntityState[] states)
        {
            int size = 0;
            foreach (EntityState state in states)
            {
                size += EntityStateCodec.GetBodySize(in state);
            }

            var buffer = new byte[size];
            int offset = 0;
            foreach (EntityState state in states)
            {
                offset += EntityStateCodec.WriteBody(buffer.AsSpan(offset), in state);
            }

            return buffer;
        }

        public static byte[] Joined(uint id, string name, int level, short x, short z)
        {
            var message = new PlayerJoinedZone(new EntityID(id), name, level, x, 0, z);
            var body = new byte[PlayerJoinedZoneCodec.GetBodySize(in message)];
            PlayerJoinedZoneCodec.WriteBody(body, in message);
            return body;
        }

        public static byte[] Left(uint id)
        {
            var body = new byte[PlayerLeftZone.BodySize];
            PlayerLeftZoneCodec.WriteBody(body, new PlayerLeftZone(new EntityID(id), DisconnectType.Graceful));
            return body;
        }

        public static byte[] MobEntered(uint id, ushort type, Vector3 position, short facing, int hp, int maxHp)
        {
            var body = new byte[MobEnteredZone.BodySize];
            MobEnteredZoneCodec.WriteBody(body, id, type, position, facing, hp, maxHp);
            return body;
        }

        public static byte[] MobLeft(uint id)
        {
            var body = new byte[MobLeftZone.BodySize];
            MobLeftZoneCodec.WriteBody(body, id);
            return body;
        }

        public static byte[] Died(uint id)
        {
            var body = new byte[EntityDied.BodySize];
            EntityDiedCodec.WriteBody(body, id);
            return body;
        }

        public static byte[] Respawned(uint id, Vector3 position)
        {
            var body = new byte[EntityRespawned.BodySize];
            EntityRespawnedCodec.WriteBody(body, id, position);
            return body;
        }

        public static byte[] Health(uint id, int hp, int maxHp)
        {
            var body = new byte[EntityHealthUpdate.BodySize];
            BatchSubMessageCodec.WriteEntityHealthUpdateBody(body, new EntityHealthUpdate(new EntityID(id), hp, maxHp));
            return body;
        }
    }

    /// <summary>
    /// Entity Display Story 005: <see cref="ClientEntityRegistry"/> handlers called directly — snapshot, joins / leaves, mob
    /// enter / left, death / respawn, HP, unknown ids (R4), malformed bodies, event order, zone exit, allocation.
    /// </summary>
    [TestFixture]
    internal sealed class ClientEntityRegistry_Tests
    {
        private const uint L = RegistrySessionKit.LOCAL;
        private const uint P = 50u;
        private const uint D = 51u;
        private const uint M = 100u;
        private const uint M2 = 101u;
        private const uint UNKNOWN = 999u;
        private const ushort MOB_TYPE = 7;
        private const uint TICK = 300u;
        private const int ALLOCATION_ROUNDS = 1000;

        private RegistrySessionKit _kit;
        private ClientEntityRegistry _registry;
        private List<string> _events;

        [SetUp]
        public void SetUp()
        {
            _kit = new RegistrySessionKit();
            _kit.ConnectWithIdentity();
            _registry = new ClientEntityRegistry(_kit.Session);
            _events = new List<string>();
            _registry.Added += id => _events.Add("Added(" + id + ")");
            _registry.Removed += id => _events.Add("Removed(" + id + ")");
            _registry.StateChanged += id => _events.Add("StateChanged(" + id + ")");
        }

        private void ApplySnapshot(params EntityState[] states)
        {
            byte[] snapshot = RegistrySessionKit.Snapshot(states);
            _registry.OnSnapshotAssembled(snapshot, snapshot.Length);
        }

        private void FourEntitySnapshot()
        {
            ApplySnapshot(
                RegistrySessionKit.Player(L, 125, -350, 90, 100, false, "Local", 3, facing: 900),
                RegistrySessionKit.Player(P, 200, 300, 70, 120, false, "Remote", 5),
                RegistrySessionKit.Mob(M, MOB_TYPE, -100, 50, 30, 60, facing: 1800),
                RegistrySessionKit.Player(D, 0, 0, 0, 80, true, "Dead", 2));
        }

        private ClientEntity Get(uint id)
        {
            Assert.IsTrue(_registry.TryGet(id, out ClientEntity entity), "entity " + id + " present");
            return entity;
        }

        // ------------------------------------------------------------------ AC-1 / AC-2: snapshot

        [Test]
        public void test_clientEntityRegistry_snapshot_adds_every_entry_with_kind_position_hp_and_dead_flag()
        {
            // Act
            FourEntitySnapshot();

            // Assert
            Assert.That(_registry.Count, Is.EqualTo(4));
            CollectionAssert.AreEquivalent(new[] { "Added(42)", "Added(50)", "Added(100)", "Added(51)" }, _events);
            ClientEntity local = Get(L);
            Assert.That(local.Kind, Is.EqualTo(ClientEntityKind.LocalPlayer));
            Assert.That(local.Position, Is.EqualTo(new Vector3(1.25f, 0f, -3.5f)), "metres");
            Assert.That(local.FacingDegrees, Is.EqualTo(90f));
            Assert.That(local.CurrentHP, Is.EqualTo(90));
            Assert.That(local.MaxHP, Is.EqualTo(100));
            Assert.That(local.Level, Is.EqualTo(3));
            Assert.That(Get(P).Kind, Is.EqualTo(ClientEntityKind.RemotePlayer));
            ClientEntity mob = Get(M);
            Assert.That(mob.Kind, Is.EqualTo(ClientEntityKind.Mob));
            Assert.That(mob.MobTypeId, Is.EqualTo(MOB_TYPE));
            Assert.That(mob.FacingDegrees, Is.EqualTo(180f));
            Assert.That(mob.IsDead, Is.False);
            Assert.That(Get(D).IsDead, Is.True, "isInDeadState");
            Assert.That(Get(P).IsDead, Is.False);
            Assert.That(_registry.GetName(P), Is.EqualTo("Remote"));
            Assert.That(_registry.GetName(M), Is.Null, "mobs have no name");
            Assert.That(_registry.GetName(UNKNOWN), Is.Null);
        }

        [Test]
        public void test_clientEntityRegistry_snapshot_position_tick_is_the_sessions_last_server_tick()
        {
            FourEntitySnapshot();

            Assert.That(Get(M).PositionTick, Is.EqualTo(_kit.Session.LastServerTick));
        }

        [Test]
        public void test_clientEntityRegistry_snapshot_mob_with_zero_hp_is_dead_but_an_unseeded_one_is_not()
        {
            ApplySnapshot(RegistrySessionKit.Mob(M, MOB_TYPE, 0, 0, 0, 60), RegistrySessionKit.Mob(M2, MOB_TYPE, 0, 0, 0, 0));

            Assert.That(Get(M).IsDead, Is.True);
            Assert.That(Get(M2).IsDead, Is.False);
        }

        [Test]
        public void test_clientEntityRegistry_second_snapshot_without_an_entity_removes_it_and_raises_nothing_else()
        {
            // Arrange
            FourEntitySnapshot();
            _events.Clear();

            // Act: same entries without P
            ApplySnapshot(
                RegistrySessionKit.Player(L, 125, -350, 90, 100, false, "Local", 3, facing: 900),
                RegistrySessionKit.Mob(M, MOB_TYPE, -100, 50, 30, 60, facing: 1800),
                RegistrySessionKit.Player(D, 0, 0, 0, 80, true, "Dead", 2));

            // Assert
            CollectionAssert.AreEqual(new[] { "Removed(50)" }, _events);
            Assert.IsFalse(_registry.TryGet(P, out _));
            Assert.That(_registry.GetName(P), Is.Null);
            Assert.That(_registry.Count, Is.EqualTo(3));
        }

        [Test]
        public void test_clientEntityRegistry_snapshot_replaces_a_live_announced_mob_and_removes_the_missing_player()
        {
            // Arrange: snapshot, then M2 announced live
            FourEntitySnapshot();
            _registry.OnMobEnteredZone(TICK, RegistrySessionKit.MobEntered(M2, MOB_TYPE, new Vector3(1f, 0f, 1f), 0, 60, 60));
            _events.Clear();

            // Act: re-request snapshot that contains M2 (now hurt) and no longer P
            ApplySnapshot(
                RegistrySessionKit.Player(L, 125, -350, 90, 100, false, "Local", 3, facing: 900),
                RegistrySessionKit.Mob(M, MOB_TYPE, -100, 50, 30, 60, facing: 1800),
                RegistrySessionKit.Player(D, 0, 0, 0, 80, true, "Dead", 2),
                RegistrySessionKit.Mob(M2, MOB_TYPE, 100, 100, 25, 60));

            // Assert
            CollectionAssert.AreEqual(new[] { "Removed(50)", "StateChanged(101)" }, _events, "M2 changed, not added again");
            Assert.That(Get(M2).CurrentHP, Is.EqualTo(25));
            Assert.That(Get(M2).Position, Is.EqualTo(new Vector3(1f, 0f, 1f)));
            Assert.That(_registry.Count, Is.EqualTo(4));
        }

        [Test]
        public void test_clientEntityRegistry_corrupt_snapshot_applies_the_entries_before_the_bad_one_and_removes_nothing()
        {
            // Arrange
            FourEntitySnapshot();
            _events.Clear();
            byte[] good = RegistrySessionKit.Snapshot(RegistrySessionKit.Mob(M2, MOB_TYPE, 0, 0, 10, 60));
            var corrupt = new byte[good.Length + 3];
            good.CopyTo(corrupt, 0);
            corrupt[good.Length] = 0xFF; // an invalid entity type byte
            LogAssert.Expect(LogType.Warning, new Regex(@"\[ClientEntityRegistry\] dropping a malformed Snapshot"));

            // Act
            _registry.OnSnapshotAssembled(corrupt, corrupt.Length);

            // Assert
            CollectionAssert.AreEqual(new[] { "Added(101)" }, _events);
            Assert.That(_registry.Count, Is.EqualTo(5), "nothing removed from a partial snapshot");
        }

        // ------------------------------------------------------------------ AC-3 / AC-4: players and mobs

        [Test]
        public void test_clientEntityRegistry_player_join_adds_with_name_level_position_and_leave_removes()
        {
            // Act 1
            _registry.OnPlayerJoinedZone(TICK, RegistrySessionKit.Joined(P, "Remote", 9, 150, -250));

            // Assert 1
            CollectionAssert.AreEqual(new[] { "Added(50)" }, _events);
            ClientEntity remote = Get(P);
            Assert.That(remote.Kind, Is.EqualTo(ClientEntityKind.RemotePlayer));
            Assert.That(remote.Level, Is.EqualTo(9));
            Assert.That(remote.Position, Is.EqualTo(new Vector3(1.5f, 0f, -2.5f)));
            Assert.That(remote.PositionTick, Is.EqualTo(TICK));
            Assert.That(_registry.GetName(P), Is.EqualTo("Remote"));

            // Act 2
            _events.Clear();
            _registry.OnPlayerLeftZone(TICK, RegistrySessionKit.Left(P));

            // Assert 2
            CollectionAssert.AreEqual(new[] { "Removed(50)" }, _events);
            Assert.That(_registry.Count, Is.EqualTo(0));
            Assert.That(_registry.GetName(P), Is.Null);
        }

        [Test]
        public void test_clientEntityRegistry_join_for_a_known_player_updates_and_raises_state_changed()
        {
            _registry.OnPlayerJoinedZone(TICK, RegistrySessionKit.Joined(P, "Remote", 9, 0, 0));
            _events.Clear();

            _registry.OnPlayerJoinedZone(TICK + 1u, RegistrySessionKit.Joined(P, "Renamed", 10, 0, 0));

            CollectionAssert.AreEqual(new[] { "StateChanged(50)" }, _events);
            Assert.That(_registry.GetName(P), Is.EqualTo("Renamed"));
            Assert.That(Get(P).Level, Is.EqualTo(10));
        }

        [Test]
        public void test_clientEntityRegistry_mob_enter_adds_alive_and_left_removes()
        {
            _registry.OnMobEnteredZone(TICK, RegistrySessionKit.MobEntered(M, MOB_TYPE, new Vector3(2f, 0f, -3f), 450, 40, 60));
            ClientEntity mob = Get(M);
            _registry.OnMobLeftZone(TICK, RegistrySessionKit.MobLeft(M));

            CollectionAssert.AreEqual(new[] { "Added(100)", "Removed(100)" }, _events);
            Assert.That(mob, Is.EqualTo(new ClientEntity(M, ClientEntityKind.Mob, MOB_TYPE, new Vector3(2f, 0f, -3f), 45f, TICK, 40, 60, false, 0)));
            Assert.That(_registry.Count, Is.EqualTo(0));
        }

        [Test]
        public void test_clientEntityRegistry_mob_enter_for_a_known_id_is_idempotent()
        {
            byte[] body = RegistrySessionKit.MobEntered(M, MOB_TYPE, Vector3.zero, 0, 60, 60);
            _registry.OnMobEnteredZone(TICK, body);
            _registry.OnMobEnteredZone(TICK, body);
            _registry.OnMobEnteredZone(TICK, RegistrySessionKit.MobEntered(M, MOB_TYPE, Vector3.zero, 0, 50, 60));

            CollectionAssert.AreEqual(new[] { "Added(100)", "StateChanged(100)" }, _events, "identical repeat raises nothing");
            Assert.That(_registry.Count, Is.EqualTo(1));
            Assert.That(Get(M).CurrentHP, Is.EqualTo(50));
        }

        // ------------------------------------------------------------------ AC-5: death / respawn

        [Test]
        public void test_clientEntityRegistry_died_sets_dead_once_and_respawned_clears_it_at_the_position()
        {
            // Arrange
            FourEntitySnapshot();
            _events.Clear();

            // Act
            _registry.OnEntityDied(TICK, RegistrySessionKit.Died(M));
            _registry.OnEntityDied(TICK, RegistrySessionKit.Died(M));
            _registry.OnEntityDied(TICK, RegistrySessionKit.Died(P));
            bool mobDead = Get(M).IsDead;
            _registry.OnEntityRespawned(TICK + 5u, RegistrySessionKit.Respawned(P, new Vector3(3f, 0f, 4f)));

            // Assert
            CollectionAssert.AreEqual(new[] { "StateChanged(100)", "StateChanged(50)", "StateChanged(50)" }, _events);
            Assert.That(mobDead, Is.True);
            ClientEntity remote = Get(P);
            Assert.That(remote.IsDead, Is.False);
            Assert.That(remote.Position, Is.EqualTo(new Vector3(3f, 0f, 4f)));
            Assert.That(remote.PositionTick, Is.EqualTo(TICK + 5u));
            Assert.That(remote.CurrentHP, Is.EqualTo(70), "HP waits for the next HP message");
        }

        // ------------------------------------------------------------------ AC-6: HP

        [Test]
        public void test_clientEntityRegistry_health_update_is_stored_and_the_local_self_slot_is_ignored()
        {
            // Arrange
            FourEntitySnapshot();
            _events.Clear();

            // Act
            _registry.OnEntityHealthUpdate(TICK, RegistrySessionKit.Health(M, 30, 100));
            _registry.OnEntityHealthUpdate(TICK, RegistrySessionKit.Health(M, 30, 100));
            _registry.OnEntityHealthUpdate(TICK, RegistrySessionKit.Health(L, 1, 100));

            // Assert
            CollectionAssert.AreEqual(new[] { "StateChanged(100)" }, _events, "unchanged repeat and the self slot raise nothing");
            Assert.That(Get(M).CurrentHP, Is.EqualTo(30));
            Assert.That(Get(M).MaxHP, Is.EqualTo(100));
            Assert.That(Get(L).CurrentHP, Is.EqualTo(90), "own HP comes from SelfResourceUpdate");
        }

        // ------------------------------------------------------------------ AC-7: unknown ids

        [Test]
        public void test_clientEntityRegistry_unknown_ids_change_nothing_raise_nothing_and_log_nothing()
        {
            // Arrange
            FourEntitySnapshot();
            _events.Clear();

            // Act
            _registry.OnPlayerLeftZone(TICK, RegistrySessionKit.Left(UNKNOWN));
            _registry.OnMobLeftZone(TICK, RegistrySessionKit.MobLeft(UNKNOWN));
            _registry.OnEntityDied(TICK, RegistrySessionKit.Died(UNKNOWN));
            _registry.OnEntityRespawned(TICK, RegistrySessionKit.Respawned(UNKNOWN, Vector3.one));
            _registry.OnEntityHealthUpdate(TICK, RegistrySessionKit.Health(UNKNOWN, 1, 2));

            // Assert
            Assert.That(_events, Is.Empty);
            Assert.That(_registry.Count, Is.EqualTo(4));
            Assert.IsFalse(_registry.TryGet(UNKNOWN, out _));
            LogAssert.NoUnexpectedReceived();
        }

        // ------------------------------------------------------------------ AC-8: malformed

        [Test]
        public void test_clientEntityRegistry_malformed_bodies_are_dropped_with_one_warning_per_message_type()
        {
            // Arrange
            FourEntitySnapshot();
            _events.Clear();
            var bad = new byte[1];
            foreach (string type in new[] { "PlayerJoinedZone", "PlayerLeftZone", "MobEnteredZone", "MobLeftZone", "EntityDied", "EntityRespawned", "EntityHealthUpdate" })
            {
                LogAssert.Expect(LogType.Warning, new Regex(@"\[ClientEntityRegistry\] dropping a malformed " + type + @" \(1 bytes\)"));
            }

            // Act: every type twice
            for (int i = 0; i < 2; i++)
            {
                _registry.OnPlayerJoinedZone(TICK, bad);
                _registry.OnPlayerLeftZone(TICK, bad);
                _registry.OnMobEnteredZone(TICK, bad);
                _registry.OnMobLeftZone(TICK, bad);
                _registry.OnEntityDied(TICK, bad);
                _registry.OnEntityRespawned(TICK, bad);
                _registry.OnEntityHealthUpdate(TICK, bad);
            }

            // Assert
            LogAssert.NoUnexpectedReceived();
            Assert.That(_events, Is.Empty);
            Assert.That(_registry.Count, Is.EqualTo(4));
        }

        // ------------------------------------------------------------------ AC-9: events after commit

        [Test]
        public void test_clientEntityRegistry_handlers_see_the_committed_state()
        {
            // Arrange
            var seen = new List<string>();
            _registry.Added += id => seen.Add("added present=" + _registry.TryGet(id, out _));
            _registry.StateChanged += id => seen.Add("changed hp=" + (_registry.TryGet(id, out ClientEntity e) ? e.CurrentHP : -1));
            _registry.Removed += id => seen.Add("removed present=" + _registry.TryGet(id, out _) + " count=" + _registry.Count);

            // Act
            _registry.OnMobEnteredZone(TICK, RegistrySessionKit.MobEntered(M, MOB_TYPE, Vector3.zero, 0, 60, 60));
            _registry.OnEntityHealthUpdate(TICK, RegistrySessionKit.Health(M, 12, 60));
            _registry.OnMobLeftZone(TICK, RegistrySessionKit.MobLeft(M));

            // Assert
            CollectionAssert.AreEqual(new[] { "added present=True", "changed hp=12", "removed present=False count=0" }, seen);
        }

        [Test]
        public void test_clientEntityRegistry_throwing_subscriber_is_logged_and_later_events_still_raise()
        {
            // Arrange
            FourEntitySnapshot();
            _events.Clear();
            _registry.Removed += id => throw new InvalidOperationException("view broke");
            LogAssert.Expect(LogType.Error, new Regex(@"\[ClientEntityRegistry\] a subscriber threw for entity \d+: InvalidOperationException"));
            LogAssert.Expect(LogType.Error, new Regex(@"\[ClientEntityRegistry\] a subscriber threw for entity \d+: InvalidOperationException"));

            // Act: snapshot removes P and D, then adds M2
            ApplySnapshot(
                RegistrySessionKit.Player(L, 125, -350, 90, 100, false, "Local", 3, facing: 900),
                RegistrySessionKit.Mob(M, MOB_TYPE, -100, 50, 30, 60, facing: 1800),
                RegistrySessionKit.Mob(M2, MOB_TYPE, 0, 0, 10, 60));

            // Assert
            CollectionAssert.AreEquivalent(new[] { "Removed(50)", "Removed(51)", "Added(101)" }, _events);
            Assert.That(_registry.Count, Is.EqualTo(3));
        }

        // ------------------------------------------------------------------ AC-10: zone exit

        [Test]
        public void test_clientEntityRegistry_zone_exit_removes_everything_with_one_event_each()
        {
            // Arrange
            _registry.OnMobEnteredZone(TICK, RegistrySessionKit.MobEntered(M, MOB_TYPE, Vector3.zero, 0, 60, 60));
            _registry.OnMobEnteredZone(TICK, RegistrySessionKit.MobEntered(M2, MOB_TYPE, Vector3.zero, 0, 60, 60));
            _registry.OnPlayerJoinedZone(TICK, RegistrySessionKit.Joined(P, "Remote", 1, 0, 0));
            _events.Clear();
            int countSeenByHandler = -1;
            _registry.Removed += id => countSeenByHandler = _registry.Count;

            // Act
            _registry.OnZoneExit();

            // Assert
            CollectionAssert.AreEquivalent(new[] { "Removed(100)", "Removed(101)", "Removed(50)" }, _events);
            Assert.That(_registry.Count, Is.EqualTo(0));
            Assert.That(countSeenByHandler, Is.EqualTo(0), "events after the clear");
            Assert.That(_registry.GetName(P), Is.Null);
        }

        // ------------------------------------------------------------------ CopyIds / constructor

        [Test]
        public void test_clientEntityRegistry_copy_ids_clears_and_fills_the_callers_list()
        {
            FourEntitySnapshot();
            var ids = new List<uint> { 7u };

            _registry.CopyIds(ids);

            CollectionAssert.AreEquivalent(new[] { L, P, M, D }, ids);
            Assert.Throws<ArgumentNullException>(() => _registry.CopyIds(null));
            Assert.Throws<ArgumentNullException>(() => new ClientEntityRegistry(null));
        }

        // ------------------------------------------------------------------ AC-12: allocation

        [Test]
        public void test_clientEntityRegistry_hp_death_respawn_and_mob_churn_allocate_nothing()
        {
            // Arrange: bodies prebuilt; one warm-up round grows the storage
            FourEntitySnapshot();
            byte[] hpA = RegistrySessionKit.Health(M, 10, 60);
            byte[] hpB = RegistrySessionKit.Health(M, 20, 60);
            byte[] died = RegistrySessionKit.Died(M);
            byte[] respawned = RegistrySessionKit.Respawned(M, Vector3.one);
            byte[] left = RegistrySessionKit.MobLeft(M);
            byte[] entered = RegistrySessionKit.MobEntered(M, MOB_TYPE, Vector3.zero, 0, 60, 60);
            _events = null;
            var registry = new ClientEntityRegistry(_kit.Session);
            int raised = 0;
            Action<uint> count = id => raised++;
            registry.Added += count;
            registry.Removed += count;
            registry.StateChanged += count;
            registry.OnMobEnteredZone(TICK, entered);
            void Round()
            {
                registry.OnEntityHealthUpdate(TICK, hpA);
                registry.OnEntityHealthUpdate(TICK, hpB);
                registry.OnEntityDied(TICK, died);
                registry.OnEntityRespawned(TICK, respawned);
                registry.OnMobLeftZone(TICK, left);
                registry.OnMobEnteredZone(TICK, entered);
            }

            Round();
            raised = 0;

            // Act / Assert
            Assert.That(() =>
            {
                for (int i = 0; i < ALLOCATION_ROUNDS; i++)
                {
                    Round();
                }
            }, Is.Not.AllocatingGCMemory());
            Assert.That(raised, Is.EqualTo(ALLOCATION_ROUNDS * 6));
        }

        [Test]
        public void test_clientEntityRegistry_health_body_codec_round_trips_and_rejects_a_short_body()
        {
            Assert.IsTrue(BatchSubMessageCodec.TryReadEntityHealthUpdateBody(RegistrySessionKit.Health(M, 30, 100), out EntityHealthUpdate decoded));
            Assert.That(decoded, Is.EqualTo(new EntityHealthUpdate(new EntityID(M), 30, 100)));
            Assert.IsFalse(BatchSubMessageCodec.TryReadEntityHealthUpdateBody(new byte[EntityHealthUpdate.BodySize - 1], out _));
        }
    }

    /// <summary>
    /// Entity Display Story 005 AC-11 (entry gap, client half): through a real <see cref="ClientZoneSession"/> and
    /// <see cref="ClientMessageDispatcher"/>, a lifecycle message right after the last snapshot fragment is applied; one before
    /// it is dropped by the session (why the server gate of story 003 matters).
    /// </summary>
    [TestFixture]
    internal sealed class ClientEntityRegistry_SessionTests
    {
        private const uint M = 100u;
        private const uint EARLY = 102u;
        private const ushort MOB_TYPE = 7;
        private const uint TICK = 500u;

        [Test]
        public void test_clientEntityRegistry_entry_gap_message_after_the_last_fragment_is_applied_and_one_before_is_dropped()
        {
            // Arrange
            var dispatcher = new ClientMessageDispatcher();
            var kit = new RegistrySessionKit(dispatcher);
            var registry = new ClientEntityRegistry(kit.Session);
            kit.Session.SnapshotAssembled += registry.OnSnapshotAssembled;
            dispatcher.Register(MobEnteredZone.MessageTypeId, registry.OnMobEnteredZone);
            dispatcher.AddZoneExitListener(registry);
            kit.ConnectWithIdentity();

            // Act 1: a mob announced before the snapshot ends (never sent by the gated server)
            kit.Feed(RegistrySessionKit.Message(MobEnteredZone.MessageTypeId, TICK,
                RegistrySessionKit.MobEntered(EARLY, MOB_TYPE, Vector3.zero, 0, 60, 60)));
            // Act 2: the last (only) fragment carries the local player, then a mob is announced as the very next message
            byte[] snapshot = RegistrySessionKit.Snapshot(
                RegistrySessionKit.Player(RegistrySessionKit.LOCAL, 0, 0, 100, 100, false, "Local", 1));
            kit.Feed(RegistrySessionKit.SnapshotFragment(snapshot, TICK));
            Assert.AreEqual(ClientZoneSessionState.Entered, kit.Session.State, "Entered in the same call as the last fragment");
            kit.Feed(RegistrySessionKit.Message(MobEnteredZone.MessageTypeId, TICK + 1u,
                RegistrySessionKit.MobEntered(M, MOB_TYPE, new Vector3(1f, 0f, 2f), 0, 60, 60)));
            dispatcher.Drain();

            // Assert
            Assert.IsTrue(registry.TryGet(RegistrySessionKit.LOCAL, out ClientEntity local));
            Assert.That(local.Kind, Is.EqualTo(ClientEntityKind.LocalPlayer));
            Assert.IsTrue(registry.TryGet(M, out ClientEntity mob), "applied after Entered");
            Assert.That(mob.Position, Is.EqualTo(new Vector3(1f, 0f, 2f)));
            Assert.That(mob.PositionTick, Is.EqualTo(TICK + 1u));
            Assert.IsFalse(registry.TryGet(EARLY, out _), "dropped before Entered");
            Assert.That(dispatcher.DroppedBeforeEntryCount, Is.EqualTo(1));
        }
    }
}
