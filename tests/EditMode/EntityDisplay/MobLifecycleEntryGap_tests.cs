using System;
using System.Collections.Generic;
using IronGrind.AutoAttackCombat;
using IronGrind.CharacterPersistence;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.Events;
using IronGrind.LootTableSystem;
using IronGrind.Networking;
using IronGrind.ServerLogic.EnemyAI;
using IronGrind.ServerLogic.MobSpawning;
using IronGrind.ServerLogic.Navigation;
using IronGrind.ServerLogic.ZoneInstancing;
using IronGrind.ServerLogic.ZoneServer;
using IronGrind.Tests.EditMode.EnemyAI;
using IronGrind.Tests.EditMode.Navigation;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace IronGrind.Tests.EditMode.EntityDisplay
{
    /// <summary>
    /// Entity Display Story 003: the entry gap. A real <see cref="ClientMessageOutbox"/>, <see cref="ZoneSnapshotBuilder"/>,
    /// <see cref="MobLifecycleMessageEmitter"/> and <see cref="SnapshotGatedZoneBroadcastSink"/>; the joiner's sends are
    /// read back from the send seam in wire order (AC-1 to AC-7). The sink's own branches are
    /// <see cref="MobLifecycleEntryGap_SinkTests"/>, the composition wiring <see cref="MobLifecycleEntryGap_CompositionTests"/>.
    /// </summary>
    [TestFixture]
    internal sealed class MobLifecycleEntryGap_Tests
    {
        private const uint CLIENT_A = 1u;
        private const uint CLIENT_B = 2u;
        private const uint CLIENT_B_RECONNECT = 3u;
        private const int MAX_PLAYERS = 4;
        private const int MAX_MOBS = 16;
        private const uint FIRST_ENTITY_ID = 5000u;
        private static readonly EntityID B_ENTITY = new EntityID(77u);

        private MobLifecycleTestKit.Ticks _ticks;
        private MobEventBus _bus;
        private ZoneMobRoster _mobs;
        private AnnouncingZoneMobRoster _roster;
        private MobLifecycleTestKit.StubFacing _facing;
        private MobLifecycleMessageEmitter _emitter;
        private RecordingSeam _seam;
        private ClientMessageOutbox _outbox;
        private SnapshotGatedZoneBroadcastSink _gate;
        private ClientConnectionListenerFanOut _connections;
        private ZoneSnapshotBuilder _snapshots;
        private ZoneSlotPool _pool;
        private MobStateSource _state;
        private readonly byte[] _identityBody = new byte[16];

        /// <summary>
        /// The CR-ZI-8 step 7 responder as production wires it: <c>SessionReady</c> has no wire message yet (recorded
        /// only), the skill cooldown snapshot is a non-exempt priority message like <c>SkillCooldownSnapshotResponder</c>'s.
        /// </summary>
        private sealed class OutboxResponder : IZoneEntryResponder
        {
            private readonly ClientMessageOutbox _outbox;
            public readonly List<uint> SessionReady = new List<uint>();

            public OutboxResponder(ClientMessageOutbox outbox) => _outbox = outbox;

            public void SendSessionReady(uint clientId) => SessionReady.Add(clientId);

            public void SendSkillCooldownSnapshot(uint clientId, EntityID entityId)
            {
                var body = new byte[SkillCooldownSnapshot.BodySize];
                int written = SkillCooldownSnapshotCodec.WriteBody(body, default(SkillCooldownSnapshot));
                _outbox.Enqueue(clientId, SkillCooldownSnapshot.MessageTypeId, new ReadOnlySpan<byte>(body, 0, written),
                    isCapExempt: false);
            }
        }

        /// <summary>No formal party.</summary>
        private sealed class NoParty : IPartyZonePresence
        {
            public bool TryGetFormalParty(CharacterID character, out PartyID party)
            {
                party = PartyID.Uninitialized;
                return false;
            }

            public void NotifyZoneEntry(PartyID party, EntityID entityId, ZoneID zone) { }

            public void NotifyZoneExit(PartyID party, EntityID entityId) { }
        }

        /// <summary>Every send, in wire order: client, message type, body.</summary>
        private sealed class RecordingSeam : IClientMessageSendSeam
        {
            public readonly List<(uint Client, ushort Type, byte[] Body)> Sent = new List<(uint Client, ushort Type, byte[] Body)>();

            public void Send(uint clientId, ReadOnlySpan<byte> message, NetworkChannel channel)
            {
                Assert.IsTrue(MessageEnvelopeCodec.TryRead(message, out ServerMessageEnvelope envelope));
                Sent.Add((clientId, envelope.MessageTypeId, message.Slice(ServerMessageEnvelope.WireSize).ToArray()));
            }
        }

        /// <summary>Every mob has default state; a player has state when it is in <see cref="Players"/>.</summary>
        private sealed class MobStateSource : IZoneEntityStateSource
        {
            public readonly Dictionary<EntityID, ZonePlayerStateView> Players = new Dictionary<EntityID, ZonePlayerStateView>();

            public bool TryGetPlayerState(EntityID id, out ZonePlayerStateView view) => Players.TryGetValue(id, out view);

            public bool TryGetMobState(EntityID id, out ZoneMobStateView view)
            {
                view = new ZoneMobStateView(0, 0, 0, 0, 0, 0, 1, 0, MobLifecycleTestKit.MOB_HP, MobLifecycleTestKit.MOB_HP,
                    false, 0);
                return true;
            }
        }

        [SetUp]
        public void SetUp()
        {
            _ticks = new MobLifecycleTestKit.Ticks { ServerTickNumber = 100u };
            _bus = new MobEventBus();
            _pool = new ZoneSlotPool(MobLifecycleTestKit.Zone, _ticks, new MobLifecycleTestKit.PoolListener(),
                MAX_PLAYERS, MAX_MOBS, FIRST_ENTITY_ID);
            _state = new MobStateSource();
            _mobs = new ZoneMobRoster(_pool, _ticks);
            _facing = new MobLifecycleTestKit.StubFacing();
            _seam = new RecordingSeam();
            _outbox = new ClientMessageOutbox(_seam);
            _gate = new SnapshotGatedZoneBroadcastSink(_outbox, MAX_PLAYERS);
            _connections = new ClientConnectionListenerFanOut(_outbox, _gate);
            _emitter = new MobLifecycleMessageEmitter(MobLifecycleTestKit.Zone, _bus, _facing,
                new MobLifecycleTestKit.StubStats(), _gate);
            _roster = new AnnouncingZoneMobRoster(_mobs, MobLifecycleTestKit.Zone, _emitter);
            _snapshots = new ZoneSnapshotBuilder(MobLifecycleTestKit.Zone, _pool, _mobs, _state, _ticks, _outbox);
            _snapshots.SetRecipientListener(_gate);
            _emitter.Arm();
        }

        [TearDown]
        public void TearDown()
        {
            _emitter.Dispose();
        }

        // ---- helpers ----

        private EntityID Spawn()
        {
            EntityID id = _roster.TryAddMob(MobLifecycleTestKit.Zone, new MobTypeID(MobLifecycleTestKit.MOB_TYPE_RAW),
                Vector3.zero);
            Assert.AreNotEqual(EntityID.Invalid, id, "roster full");
            _facing.Facing[id] = 0;
            _bus.RaiseMobSpawned(MobLifecycleTestKit.Spawned(id.RawValue));
            return id;
        }

        private void Kill(EntityID id) => _bus.RaiseMobDied(new MobDiedArgs(MobLifecycleTestKit.Zone, id));

        private void Despawn(EntityID id) => _roster.RemoveMob(MobLifecycleTestKit.Zone, id);

        // CR-ZI-8 steps 5-6 as ZoneEntryCompletion does them: identity (cap-exempt), then the snapshot. Returns totalFragments.
        private int Enter(uint client)
        {
            int size = LocalPlayerIdentityCodec.WriteBody(_identityBody, new LocalPlayerIdentity(B_ENTITY));
            _outbox.Enqueue(client, LocalPlayerIdentity.MessageTypeId, new ReadOnlySpan<byte>(_identityBody, 0, size),
                isCapExempt: true);
            return _snapshots.SendSnapshot(client);
        }

        // The real CR-ZI-8 entry sequence over this fixture's builder and outbox.
        private ZoneEntryCompletion NewCompletion(OutboxResponder responder) =>
            new ZoneEntryCompletion(MobLifecycleTestKit.Zone, _pool, new ZoneConnectionCharacterDirectory(), _snapshots,
                responder, new NoParty(), _state, _outbox, new ZoneTickRoster(_pool, _ticks));

        // Allocates a player slot with state data for the client; returns its entity id.
        private EntityID AllocatePlayer(uint client, out byte slot)
        {
            Assert.IsTrue(_pool.TryAllocatePlayer(MobLifecycleTestKit.Zone, new CharacterID(1000u + client),
                new AccountID(2000u + client), client, out slot, out EntityID id));
            _state.Players[id] = new ZonePlayerStateView(0, 0, 0, 0, 0, 0, 0, 0, 100, 100, 50, 50, 1, false, 0, 0,
                "Joiner", 0u);
            return id;
        }

        // Ends the tick: the Outbound step, then the next tick number.
        private void EndTick()
        {
            _outbox.Flush(_ticks.ServerTickNumber);
            _ticks.ServerTickNumber++;
        }

        private List<(ushort Type, byte[] Body)> SentTo(uint client)
        {
            var sends = new List<(ushort Type, byte[] Body)>();
            foreach ((uint to, ushort type, byte[] body) in _seam.Sent)
            {
                if (to == client)
                {
                    sends.Add((type, body));
                }
            }

            return sends;
        }

        private static bool IsLifecycle(ushort type) =>
            type == MobEnteredZone.MessageTypeId || type == MobLeftZone.MessageTypeId || type == EntityDied.MessageTypeId;

        private int CountLifecycle(uint client)
        {
            int n = 0;
            foreach ((ushort type, byte[] _) in SentTo(client))
            {
                n += IsLifecycle(type) ? 1 : 0;
            }

            return n;
        }

        // The client's lifecycle messages in wire order, as (type, mob id).
        private List<(ushort Type, uint Id)> LifecycleSends(uint client)
        {
            var sends = new List<(ushort Type, uint Id)>();
            foreach ((ushort type, byte[] body) in SentTo(client))
            {
                if (IsLifecycle(type))
                {
                    sends.Add((type, LifecycleId(type, body)));
                }
            }

            return sends;
        }

        // The id carried by a lifecycle message.
        private static uint LifecycleId(ushort type, byte[] body)
        {
            uint id;
            if (type == MobEnteredZone.MessageTypeId)
            {
                Assert.IsTrue(MobEnteredZoneCodec.TryReadBody(body, out id, out _, out _, out _, out _, out _));
            }
            else if (type == MobLeftZone.MessageTypeId)
            {
                Assert.IsTrue(MobLeftZoneCodec.TryReadBody(body, out id));
            }
            else
            {
                Assert.IsTrue(EntityDiedCodec.TryReadBody(body, out id));
            }

            return id;
        }

        // The entity ids in the client's reassembled snapshot (every fragment it was sent).
        private List<uint> SnapshotIds(uint client)
        {
            var stream = new List<byte>();
            foreach ((ushort type, byte[] body) in SentTo(client))
            {
                if (type == ZoneStateSnapshotFragment.MessageTypeId)
                {
                    Assert.IsTrue(ZoneStateSnapshotFragmentCodec.TryReadBody(body, out _, out ReadOnlySpan<byte> payload));
                    stream.AddRange(payload.ToArray());
                }
            }

            var ids = new List<uint>();
            byte[] bytes = stream.ToArray();
            int offset = 0;
            while (offset < bytes.Length)
            {
                Assert.IsTrue(EntityStateCodec.TryReadBody(bytes.AsSpan(offset), out EntityState entry, out int consumed));
                ids.Add(entry.EntityId.RawValue);
                offset += consumed;
            }

            return ids;
        }

        // ---- AC-1, AC-3, AC-4: after the build ----

        [Test]
        public void test_mobLifecycle_entryGap_spawn_and_death_after_the_build_reach_the_joiner_once_each_after_its_fragments()
        {
            // Arrange: A is in; M1, M2 alive; B connects and gets its snapshot at T
            _connections.AddClient(CLIENT_A);
            Enter(CLIENT_A);
            EntityID m1 = Spawn();
            EntityID m2 = Spawn();
            EndTick();
            _connections.AddClient(CLIENT_B);
            int fragments = Enter(CLIENT_B);
            EndTick();

            // Act: T+1 M3 spawns, T+2 M2 dies (B not Entered: nothing acks here)
            EntityID m3 = Spawn();
            EndTick();
            Kill(m2);
            EndTick();

            // Assert: B, in wire order
            var expected = new List<ushort> { LocalPlayerIdentity.MessageTypeId };
            for (int i = 0; i < fragments; i++)
            {
                expected.Add(ZoneStateSnapshotFragment.MessageTypeId);
            }

            expected.Add(MobEnteredZone.MessageTypeId);
            expected.Add(EntityDied.MessageTypeId);
            List<(ushort Type, byte[] Body)> b = SentTo(CLIENT_B);
            CollectionAssert.AreEqual(expected, b.ConvertAll(s => s.Type));
            Assert.AreEqual(m3.RawValue, LifecycleId(b[fragments + 1].Type, b[fragments + 1].Body));
            Assert.AreEqual(m2.RawValue, LifecycleId(b[fragments + 2].Type, b[fragments + 2].Body));
            CollectionAssert.AreEquivalent(new[] { m1.RawValue, m2.RawValue }, SnapshotIds(CLIENT_B));

            // A got both as well (plus the M1/M2 spawns after its own snapshot)
            List<(ushort Type, byte[] Body)> a = SentTo(CLIENT_A).FindAll(s => IsLifecycle(s.Type));
            CollectionAssert.AreEqual(
                new[] { m1.RawValue, m2.RawValue, m3.RawValue, m2.RawValue },
                a.ConvertAll(s => LifecycleId(s.Type, s.Body)));
        }

        // ---- AC-2: before the build ----

        [Test]
        public void test_mobLifecycle_entryGap_spawn_death_and_despawn_between_connect_and_the_build_send_nothing_to_the_joiner()
        {
            // Arrange
            _connections.AddClient(CLIENT_A);
            Enter(CLIENT_A);
            EntityID gone = Spawn();
            EndTick();
            _connections.AddClient(CLIENT_B);
            int aBefore = LifecycleSends(CLIENT_A).Count;

            // Act: T-3 M4 spawns, T-2 M5 spawns and dies, T-1 the earlier mob is despawned; B's snapshot at T
            EntityID m4 = Spawn();
            EndTick();
            EntityID m5 = Spawn();
            Kill(m5);
            EndTick();
            Despawn(gone);
            EndTick();
            Enter(CLIENT_B);
            EndTick();

            // Assert
            Assert.AreEqual(0, CountLifecycle(CLIENT_B), "nothing gated before B's snapshot");
            CollectionAssert.AreEqual(
                new[]
                {
                    (MobEnteredZone.MessageTypeId, m4.RawValue), (MobEnteredZone.MessageTypeId, m5.RawValue),
                    (EntityDied.MessageTypeId, m5.RawValue), (MobLeftZone.MessageTypeId, gone.RawValue),
                },
                LifecycleSends(CLIENT_A).GetRange(aBefore, LifecycleSends(CLIENT_A).Count - aBefore),
                "A got everything B did not");
            Assert.AreEqual(LocalPlayerIdentity.MessageTypeId, SentTo(CLIENT_B)[0].Type, "B's first message");
            List<uint> snapshot = SnapshotIds(CLIENT_B);
            CollectionAssert.Contains(snapshot, m4.RawValue, "the spawn is in the snapshot");
            CollectionAssert.DoesNotContain(snapshot, gone.RawValue, "the despawn is too");
        }

        // ---- AC-3, AC-5: the build tick ----

        [Test]
        public void test_mobLifecycle_entryGap_build_tick_spawn_before_the_snapshot_is_not_sent_after_it_is_sent_once_after_the_last_fragment()
        {
            // Arrange
            _connections.AddClient(CLIENT_B);

            // Act: one tick: Ma spawns, B's snapshot, Mb spawns
            EntityID before = Spawn();
            int fragments = Enter(CLIENT_B);
            EntityID after = Spawn();
            EndTick();

            // Assert
            List<(ushort Type, byte[] Body)> b = SentTo(CLIENT_B);
            Assert.AreEqual(fragments + 2, b.Count, "identity, fragments, one MobEnteredZone");
            Assert.AreEqual(MobEnteredZone.MessageTypeId, b[b.Count - 1].Type, "after the last fragment");
            Assert.AreEqual(after.RawValue, LifecycleId(b[b.Count - 1].Type, b[b.Count - 1].Body));
            CollectionAssert.AreEqual(new[] { before.RawValue }, SnapshotIds(CLIENT_B));
        }

        // ---- AC-5: no duplicate ----

        [Test]
        public void test_mobLifecycle_entryGap_mob_in_the_snapshot_is_never_announced_to_the_joiner()
        {
            // Arrange: M1 spawned before B connected, M2 between connect and the build
            EntityID m1 = Spawn();
            EndTick();
            _connections.AddClient(CLIENT_B);
            EntityID m2 = Spawn();
            EndTick();

            // Act
            Enter(CLIENT_B);
            EndTick();
            EndTick();

            // Assert
            CollectionAssert.AreEquivalent(new[] { m1.RawValue, m2.RawValue }, SnapshotIds(CLIENT_B));
            Assert.AreEqual(0, CountLifecycle(CLIENT_B), "no MobEnteredZone for a mob in the snapshot");
        }

        // ---- AC-3: no lifecycle message before the last fragment, over a longer run ----

        [Test]
        public void test_mobLifecycle_entryGap_no_lifecycle_message_to_the_joiner_precedes_its_last_fragment()
        {
            // Arrange: activity before, during and after B's entry
            _connections.AddClient(CLIENT_B);
            EntityID early = Spawn();
            EndTick();
            Kill(early);
            EntityID buildTick = Spawn();
            Enter(CLIENT_B);
            Kill(buildTick);
            EndTick();

            // Act
            Despawn(early);
            Despawn(buildTick);
            EntityID late = Spawn();
            EndTick();

            // Assert
            List<(ushort Type, byte[] Body)> b = SentTo(CLIENT_B);
            int lastFragment = b.FindLastIndex(s => s.Type == ZoneStateSnapshotFragment.MessageTypeId);
            int firstLifecycle = b.FindIndex(s => IsLifecycle(s.Type));
            Assert.GreaterOrEqual(lastFragment, 0);
            Assert.Greater(firstLifecycle, lastFragment);
            CollectionAssert.AreEqual(
                new[]
                {
                    (EntityDied.MessageTypeId, buildTick.RawValue), (MobLeftZone.MessageTypeId, early.RawValue),
                    (MobLeftZone.MessageTypeId, buildTick.RawValue), (MobEnteredZone.MessageTypeId, late.RawValue),
                },
                LifecycleSends(CLIENT_B),
                "the build-tick death after the build, two despawns, one spawn, in order; nothing from before the build");
        }

        // ---- AC-6: disconnect / reconnect ----

        [Test]
        public void test_mobLifecycle_entryGap_disconnect_drops_the_joiner_and_a_reconnect_rejoins_at_its_own_snapshot()
        {
            // Arrange: B in
            _connections.AddClient(CLIENT_B);
            Enter(CLIENT_B);
            EndTick();
            Assert.IsTrue(_gate.Contains(CLIENT_B));

            // Act 1: B disconnects, a mob spawns
            _connections.RemoveClient(CLIENT_B);
            Spawn();
            EndTick();

            // Assert 1
            Assert.IsFalse(_gate.Contains(CLIENT_B));
            Assert.AreEqual(0, _gate.Count);
            Assert.AreEqual(0, CountLifecycle(CLIENT_B));

            // Act 2: reconnect under a new id; a spawn before its snapshot, one after
            _connections.AddClient(CLIENT_B_RECONNECT);
            Spawn();
            EndTick();
            Enter(CLIENT_B_RECONNECT);
            EntityID afterSnapshot = Spawn();
            EndTick();

            // Assert 2
            List<(ushort Type, byte[] Body)> lifecycle = SentTo(CLIENT_B_RECONNECT).FindAll(s => IsLifecycle(s.Type));
            Assert.AreEqual(1, lifecycle.Count, "only the spawn after its snapshot");
            Assert.AreEqual(afterSnapshot.RawValue, LifecycleId(lifecycle[0].Type, lifecycle[0].Body));
        }

        // ---- AC-1, AC-3, AC-5 through the real ZoneEntryCompletion ----

        [Test]
        public void test_mobLifecycle_entryGap_real_entry_sends_identity_fragments_cooldown_then_only_the_later_spawn()
        {
            // Arrange
            var responder = new OutboxResponder(_outbox);
            ZoneEntryCompletion completion = NewCompletion(responder);
            EntityID joiner = AllocatePlayer(CLIENT_B, out byte slot);
            _connections.AddClient(CLIENT_B);

            // Act: one tick: a spawn, B's entry (CR-ZI-8 steps 5-10), a spawn; then the next tick
            EntityID before = Spawn();
            completion.OnPlayerAdmitted(CLIENT_B, slot, joiner);
            EntityID after = Spawn();
            EndTick();
            EndTick();

            // Assert
            List<(ushort Type, byte[] Body)> b = SentTo(CLIENT_B);
            int lastFragment = b.FindLastIndex(s => s.Type == ZoneStateSnapshotFragment.MessageTypeId);
            Assert.AreEqual(LocalPlayerIdentity.MessageTypeId, b[0].Type);
            Assert.AreEqual(ZoneStateSnapshotFragment.MessageTypeId, b[1].Type, "fragments right after the identity");
            CollectionAssert.AreEqual(
                new[] { SkillCooldownSnapshot.MessageTypeId, MobEnteredZone.MessageTypeId },
                b.GetRange(lastFragment + 1, b.Count - lastFragment - 1).ConvertAll(s => s.Type),
                "step 7's cooldown snapshot, then the spawn after the build");
            CollectionAssert.AreEqual(new[] { (MobEnteredZone.MessageTypeId, after.RawValue) }, LifecycleSends(CLIENT_B));
            CollectionAssert.AreEqual(new[] { CLIENT_B }, responder.SessionReady);
            List<uint> snapshot = SnapshotIds(CLIENT_B);
            CollectionAssert.Contains(snapshot, before.RawValue);
            CollectionAssert.Contains(snapshot, joiner.RawValue, "the joiner's own slot");
        }

        [Test]
        public void test_mobLifecycle_entryGap_real_token_reconnect_gates_the_new_connection_from_its_own_snapshot()
        {
            // Arrange: B entered, then its connection drops; the ghost reconnects on B'
            ZoneEntryCompletion completion = NewCompletion(new OutboxResponder(_outbox));
            EntityID joiner = AllocatePlayer(CLIENT_B, out byte slot);
            _connections.AddClient(CLIENT_B);
            completion.OnPlayerAdmitted(CLIENT_B, slot, joiner);
            EndTick();
            _connections.RemoveClient(CLIENT_B);
            _connections.AddClient(CLIENT_B_RECONNECT);

            // Act: a spawn before the reconnect's snapshot, the reconnect (steps 6-7), a spawn after it
            EntityID before = Spawn();
            EndTick();
            Assert.IsTrue(completion.OnPlayerReconnected(CLIENT_B_RECONNECT, slot, joiner));
            EntityID after = Spawn();
            EndTick();

            // Assert
            Assert.IsFalse(_gate.Contains(CLIENT_B));
            Assert.IsTrue(_gate.Contains(CLIENT_B_RECONNECT));
            List<(ushort Type, byte[] Body)> b2 = SentTo(CLIENT_B_RECONNECT);
            int lastFragment = b2.FindLastIndex(s => s.Type == ZoneStateSnapshotFragment.MessageTypeId);
            Assert.Greater(b2.FindIndex(s => IsLifecycle(s.Type)), lastFragment);
            CollectionAssert.AreEqual(new[] { (MobEnteredZone.MessageTypeId, after.RawValue) },
                LifecycleSends(CLIENT_B_RECONNECT));
            CollectionAssert.Contains(SnapshotIds(CLIENT_B_RECONNECT), before.RawValue);
        }

        // ---- Snapshot re-request (ZoneSnapshotRequestService): accepted repeat ----

        [Test]
        public void test_mobLifecycle_entryGap_snapshot_rerequest_keeps_one_gate_entry_and_repeats_a_live_mob_in_the_new_snapshot()
        {
            // Arrange: B in; M1 announced live after B's first snapshot
            _connections.AddClient(CLIENT_B);
            Enter(CLIENT_B);
            EndTick();
            EntityID m1 = Spawn();
            EndTick();

            // Act: the client re-requests its snapshot; then M2 spawns
            _snapshots.SendSnapshot(CLIENT_B);
            EntityID m2 = Spawn();
            EndTick();

            // Assert: one entry, one message per change; M1 is also in the second snapshot (the client replaces
            // its view from a snapshot, Story 005)
            Assert.AreEqual(1, _gate.Count);
            CollectionAssert.AreEqual(
                new[] { (MobEnteredZone.MessageTypeId, m1.RawValue), (MobEnteredZone.MessageTypeId, m2.RawValue) },
                LifecycleSends(CLIENT_B));
            List<(ushort Type, byte[] Body)> b = SentTo(CLIENT_B);
            int secondSnapshotFirst = b.FindIndex(s => IsLifecycle(s.Type)) + 1;
            List<(ushort Type, byte[] Body)> second = b.GetRange(secondSnapshotFirst, b.Count - secondSnapshotFirst);
            Assert.AreEqual(ZoneStateSnapshotFragment.MessageTypeId, second[0].Type, "the re-sent snapshot follows M1");
            Assert.IsTrue(ZoneStateSnapshotFragmentCodec.TryReadBody(second[0].Body, out _, out ReadOnlySpan<byte> payload));
            Assert.IsTrue(EntityStateCodec.TryReadBody(payload, out EntityState entry, out _));
            Assert.AreEqual(m1.RawValue, entry.EntityId.RawValue, "M1 is in the re-sent snapshot as well");
        }

        // ---- AC-3: more non-exempt messages than the per-tick cap in the build tick ----

        [Test]
        public void test_mobLifecycle_entryGap_spawns_past_the_tick_cap_in_the_build_tick_all_arrive_after_the_last_fragment()
        {
            // Arrange
            const int SPAWNS = PriorityPathQueue<int>.PRIORITY_PATH_CAP + 2;
            _connections.AddClient(CLIENT_B);
            int fragments = Enter(CLIENT_B);
            var expected = new List<(ushort Type, uint Id)>();

            // Act: SPAWNS mobs in the build tick, then enough ticks to drain the deferral
            for (int i = 0; i < SPAWNS; i++)
            {
                expected.Add((MobEnteredZone.MessageTypeId, Spawn().RawValue));
            }

            EndTick();
            int afterFirstFlush = SentTo(CLIENT_B).Count;
            EndTick();

            // Assert
            // Exempt messages go first and take cap slots (PriorityPathQueue: "within the fixed cap"); the spawns
            // that do not fit wait for the next tick. Displacement (AC-NC-35) defers the OLDEST queued non-exempt
            // messages, so spawn order is not kept across the cap; every spawn still follows the last fragment.
            Assert.AreEqual(PriorityPathQueue<int>.PRIORITY_PATH_CAP, afterFirstFlush,
                "identity and fragments fill the front of the cap; the rest of the spawns are deferred");
            Assert.Greater(SPAWNS, PriorityPathQueue<int>.PRIORITY_PATH_CAP - 1 - fragments, "the test overflows the cap");
            List<(ushort Type, byte[] Body)> b = SentTo(CLIENT_B);
            Assert.Greater(b.FindIndex(s => IsLifecycle(s.Type)),
                b.FindLastIndex(s => s.Type == ZoneStateSnapshotFragment.MessageTypeId));
            CollectionAssert.AreEquivalent(expected, LifecycleSends(CLIENT_B), "every spawn arrives once");
        }

        // ---- AC-7: one ordered pipeline ----

        [Test]
        public void test_mobLifecycle_entryGap_identity_fragments_and_lifecycle_messages_share_one_reliable_ordered_channel()
        {
            // Arrange
            ushort[] types =
            {
                LocalPlayerIdentity.MessageTypeId, ZoneStateSnapshotFragment.MessageTypeId, MobEnteredZone.MessageTypeId,
                MobLeftZone.MessageTypeId, EntityDied.MessageTypeId,
            };

            foreach (ushort type in types)
            {
                // Act
                bool found = MessageRoutingRegistry.TryGetEntry(type, out MessageRoutingEntry row);

                // Assert
                Assert.IsTrue(found, $"0x{type:X4} has a routing row");
                Assert.AreEqual(NetworkChannel.ReliableOrdered, row.Channel, $"0x{type:X4}");
                Assert.AreEqual(MessageDeliveryContext.PriorityPath, row.DeliveryContext, $"0x{type:X4}");
            }
        }
    }

    /// <summary>Entity Display Story 003: <see cref="SnapshotGatedZoneBroadcastSink"/> over a recording outbox.</summary>
    [TestFixture]
    internal sealed class MobLifecycleEntryGap_SinkTests
    {
        private const ushort TYPE = 0xE1B1;

        /// <summary>Records enqueues; optionally runs <see cref="OnFirst"/> once, inside the first one (a change mid-walk).</summary>
        private sealed class RecordingOutbox : IClientMessageOutbox
        {
            public readonly List<uint> To = new List<uint>();
            public Action OnFirst;

            public void Enqueue(uint clientId, ushort messageTypeId, ReadOnlySpan<byte> body, bool isCapExempt)
            {
                To.Add(clientId);
                Action hook = OnFirst;
                OnFirst = null;
                hook?.Invoke();
            }
        }

        private static void Send(SnapshotGatedZoneBroadcastSink sink) =>
            sink.EnqueueToAllClients(TYPE, new byte[] { 1, 0, 0, 0 }, isCapExempt: false);

        [Test]
        public void test_mobLifecycle_gatedSink_connect_alone_sends_nothing_snapshot_sends_in_add_order_once_per_client()
        {
            // Arrange
            var outbox = new RecordingOutbox();
            var sink = new SnapshotGatedZoneBroadcastSink(outbox, 4);
            sink.AddClient(1u);

            // Act 1
            Send(sink);

            // Assert 1
            CollectionAssert.IsEmpty(outbox.To, "connect is not enough");

            // Act 2: snapshots for 3 then 1, a repeated snapshot for 3
            sink.OnSnapshotSent(3u);
            sink.OnSnapshotSent(1u);
            sink.OnSnapshotSent(3u);
            Send(sink);

            // Assert 2
            CollectionAssert.AreEqual(new[] { 3u, 1u }, outbox.To);
            Assert.AreEqual(2, sink.Count);
        }

        [Test]
        public void test_mobLifecycle_gatedSink_remove_unknown_client_does_nothing_and_known_client_stops_receiving()
        {
            // Arrange
            var outbox = new RecordingOutbox();
            var sink = new SnapshotGatedZoneBroadcastSink(outbox, 4);
            sink.OnSnapshotSent(1u);
            sink.OnSnapshotSent(2u);

            // Act
            sink.RemoveClient(9u);
            sink.RemoveClient(1u);
            Send(sink);

            // Assert
            CollectionAssert.AreEqual(new[] { 2u }, outbox.To);
            Assert.IsFalse(sink.Contains(1u));
        }

        [Test]
        public void test_mobLifecycle_gatedSink_remove_during_the_walk_skips_that_client_and_takes_effect_after()
        {
            // Arrange: the first enqueue (client 1) disconnects client 3, later in the list
            var outbox = new RecordingOutbox();
            var sink = new SnapshotGatedZoneBroadcastSink(outbox, 4);
            sink.OnSnapshotSent(1u);
            sink.OnSnapshotSent(2u);
            sink.OnSnapshotSent(3u);
            outbox.OnFirst = () => sink.RemoveClient(3u);

            // Act
            Send(sink);

            // Assert
            CollectionAssert.AreEqual(new[] { 1u, 2u }, outbox.To);
            Assert.AreEqual(2, sink.Count);
            Assert.IsFalse(sink.Contains(3u));

            // Act 2
            outbox.To.Clear();
            Send(sink);

            // Assert 2
            CollectionAssert.AreEqual(new[] { 1u, 2u }, outbox.To);
        }

        [Test]
        public void test_mobLifecycle_gatedSink_snapshot_during_the_walk_is_not_sent_this_message_and_is_gated_after()
        {
            // Arrange: the first enqueue (client 1) completes client 5's snapshot
            var outbox = new RecordingOutbox();
            var sink = new SnapshotGatedZoneBroadcastSink(outbox, 4);
            sink.OnSnapshotSent(1u);
            sink.OnSnapshotSent(2u);
            outbox.OnFirst = () => sink.OnSnapshotSent(5u);

            // Act
            Send(sink);

            // Assert
            CollectionAssert.AreEqual(new[] { 1u, 2u }, outbox.To, "not sent the message in flight");
            Assert.IsTrue(sink.Contains(5u));

            // Act 2
            outbox.To.Clear();
            Send(sink);

            // Assert 2
            CollectionAssert.AreEqual(new[] { 1u, 2u, 5u }, outbox.To);
        }

        [Test]
        public void test_mobLifecycle_gatedSink_remove_then_snapshot_during_the_walk_keeps_the_client()
        {
            // Arrange: inside the first enqueue, client 2 disconnects and its id gets a new snapshot
            var outbox = new RecordingOutbox();
            var sink = new SnapshotGatedZoneBroadcastSink(outbox, 4);
            sink.OnSnapshotSent(1u);
            sink.OnSnapshotSent(2u);
            outbox.OnFirst = () =>
            {
                sink.RemoveClient(2u);
                sink.OnSnapshotSent(2u);
            };

            // Act
            Send(sink);

            // Assert: the removal was cancelled, so 2 is still sent to and stays gated, once
            CollectionAssert.AreEqual(new[] { 1u, 2u }, outbox.To);
            Assert.IsTrue(sink.Contains(2u));
            Assert.AreEqual(2, sink.Count);
        }

        [Test]
        public void test_mobLifecycle_gatedSink_constructor_rejects_null_outbox_and_negative_capacity()
        {
            // Arrange / Act / Assert
            Assert.Throws<ArgumentNullException>(() => new SnapshotGatedZoneBroadcastSink(null, 4));
            Assert.Throws<ArgumentOutOfRangeException>(() => new SnapshotGatedZoneBroadcastSink(new RecordingOutbox(), -1));
        }
    }

    /// <summary>Entity Display Story 003: the gate in the zone server composition.</summary>
    [TestFixture]
    internal sealed class MobLifecycleEntryGap_CompositionTests
    {
        private const uint CLIENT = 1u;
        private const int TICK_GUARD_MARGIN = 5;
        private static readonly Vector3 BOUNDS_MIN = new Vector3(-1000f, -100f, -1000f);
        private static readonly Vector3 BOUNDS_MAX = new Vector3(1000f, 100f, 1000f);
        private static readonly EntityID KILLER = new EntityID(999_999u);

        private readonly List<NavCompositionRig> _rigs = new List<NavCompositionRig>();
        private readonly List<Object> _assets = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (NavCompositionRig rig in _rigs)
            {
                rig.Destroy();
            }

            _rigs.Clear();
            foreach (Object asset in _assets)
            {
                Object.DestroyImmediate(asset);
            }

            _assets.Clear();
        }

        private NavCompositionRig NewRig()
        {
            var definition = ScriptableObject.CreateInstance<ZoneDefinition>();
            _assets.Add(definition);
            definition.Initialize(ZoneTemplateID.StartingZone, BOUNDS_MIN, BOUNDS_MAX, Vector3.zero, false, null);
            var table = ScriptableObject.CreateInstance<ZoneSpawnTable>();
            _assets.Add(table);
            table.SetForTests(ZoneTemplateID.StartingZone, new[]
            {
                new SpawnPointEntry(1u, EnemyAICompositionFixtures.MobType, Vector3.zero, 0),
            });
            definition.SetSpawnTableForTests(table);
            var slot = new ZoneDefinitionSlot();
            slot.Set(definition);

            var rig = new NavCompositionRig(definitionSlot: slot);
            _rigs.Add(rig);
            rig.Comp.SpawnPointValidatorOverride = new SpawnPointValidator(new FakeMeshQuery(), rig.Config);
            return rig;
        }

        private static int CountSentTo(NavCompositionRig rig, uint client, ushort type)
        {
            int n = 0;
            foreach ((uint to, byte[] data, NetworkChannel _) in rig.Net.Seam.Sent)
            {
                if (to == client && MessageEnvelopeCodec.TryRead(data, out ServerMessageEnvelope envelope)
                    && envelope.MessageTypeId == type)
                {
                    n++;
                }
            }

            return n;
        }

        [Test]
        public void test_mobLifecycle_entryGap_composition_connected_client_without_snapshot_gets_no_mob_death_and_the_gate_follows_snapshot_and_disconnect()
        {
            // Arrange
            NavCompositionRig rig = NewRig();
            rig.Start();
            Assert.IsTrue(rig.Comp.IsTickRunning, "startup must reach the tick");
            rig.Net.ClientListener.AddClient(CLIENT);

            // Act 1: the mob dies while the client has no snapshot
            EntityID mob = rig.Comp.MobSpawner.GetPoint(0).CurrentEntityID;
            rig.Net.FireTick();
            rig.Comp.AutoAttackCombat.ReportKill(KILLER, mob, Vector3.zero);
            rig.Net.FireTick();

            // Assert 1
            Assert.AreEqual(0, CountSentTo(rig, CLIENT, EntityDied.MessageTypeId), "gated: no snapshot yet");
            Assert.IsFalse(rig.Comp.MobLifecycleRecipients.Contains(CLIENT));

            // Act 2: the snapshot builder opens the gate; tick until the corpse is removed
            rig.Comp.ZoneInstancing.SnapshotBuilder.SendSnapshot(CLIENT);
            bool afterSnapshot = rig.Comp.MobLifecycleRecipients.Contains(CLIENT);
            int limit = rig.Comp.EnemyAIConfigInUse.DeathLingerTicks + TICK_GUARD_MARGIN;
            int ticks = 0;
            while (rig.Comp.MobSpawner.GetPoint(0).State == SpawnPointState.Dying)
            {
                Assert.Less(ticks, limit, $"corpse still lingering after {limit} ticks");
                rig.Net.FireTick();
                ticks++;
            }

            // Assert 2
            Assert.IsTrue(afterSnapshot, "the composition wired the builder to the gate");
            Assert.AreEqual(1, CountSentTo(rig, CLIENT, MobLeftZone.MessageTypeId), "the corpse removal reaches the gated client");
            Assert.AreEqual(0, CountSentTo(rig, CLIENT, EntityDied.MessageTypeId), "the death stayed before its snapshot");

            // Act 3: the transport fan-out closes the gate
            rig.Net.ClientListener.RemoveClient(CLIENT);

            // Assert 3
            Assert.IsFalse(rig.Comp.MobLifecycleRecipients.Contains(CLIENT), "the composition wired the fan-out to the gate");
        }
    }
}
