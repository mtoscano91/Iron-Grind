using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using IronGrind.AutoAttackCombat;
using IronGrind.CharacterPersistence;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.Events;
using IronGrind.LootTableSystem;
using IronGrind.Networking;
using IronGrind.Randomness;
using IronGrind.ServerLogic.EnemyAI;
using IronGrind.ServerLogic.MobSpawning;
using IronGrind.ServerLogic.Navigation;
using IronGrind.ServerLogic.ZoneInstancing;
using IronGrind.ServerLogic.ZoneServer;
using IronGrind.Tests.EditMode.CharacterStats;
using IronGrind.Tests.EditMode.EnemyAI;
using IronGrind.Tests.EditMode.Navigation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;
using ZoneStats = IronGrind.CharacterStats.CharacterStats;

namespace IronGrind.Tests.EditMode.EntityDisplay
{
    /// <summary>Shared fakes for the Entity Display Story 002 fixtures.</summary>
    internal static class MobLifecycleTestKit
    {
        public const uint MOB_TYPE_RAW = 1u;
        public const int MOB_HP = 100;

        public static readonly ZoneID Zone = new ZoneID(7u);
        public static readonly ZoneID OtherZone = new ZoneID(8u);

        public static MobDefinition Def(uint type = MOB_TYPE_RAW)
        {
            return new MobDefinition(
                mobTypeID: new MobTypeID(type), displayName: "Test Mob", baseMaxHP: MOB_HP, baseAttackPower: 10,
                baseDefense: 5, attackRange: 2f, moveSpeed: 3.5f, aggroRange: 8f, leashRange: 20f,
                attackWindUpTicks: 12, attackRecoveryTicks: 6, attackCooldownTicks: 10, killXP: 10,
                mobTier: MobTier.Common, enragedChance: 0f, enragedMaxHPMultiplier: 1.5f,
                enragedAttackPowerMultiplier: 1.3f, enragedXPMultiplier: 1.5f, enragedLootQualityBonusTier: 1);
        }

        public static MobSpawnedArgs Spawned(uint rawId, uint type = MOB_TYPE_RAW, ZoneID? zone = null) =>
            new MobSpawnedArgs(zone ?? Zone, new EntityID(rawId), new MobTypeID(type), Vector3.zero);

        /// <summary>Records zone-wide sends; optionally logs each EntityDied into a shared call-order log, or throws.</summary>
        public sealed class RecordingSink : IZoneClientBroadcastSink
        {
            public readonly List<(ushort Type, byte[] Body, bool CapExempt)> Sent =
                new List<(ushort Type, byte[] Body, bool CapExempt)>();

            public List<string> Log;
            public bool Throw;

            public void EnqueueToAllClients(ushort messageTypeId, ReadOnlySpan<byte> body, bool isCapExempt)
            {
                if (Throw)
                {
                    throw new InvalidOperationException("sink failure");
                }

                Sent.Add((messageTypeId, body.ToArray(), isCapExempt));
                if (Log != null && messageTypeId == EntityDied.MessageTypeId)
                {
                    EntityDiedCodec.TryReadBody(body, out uint id);
                    Log.Add($"send EntityDied {id}");
                }
            }

            public int Count(ushort type)
            {
                int n = 0;
                foreach ((ushort t, byte[] _, bool _) in Sent)
                {
                    n += t == type ? 1 : 0;
                }

                return n;
            }

            public byte[] Single(ushort type)
            {
                Assert.AreEqual(1, Count(type), $"exactly one 0x{type:X4}");
                foreach ((ushort t, byte[] body, bool _) in Sent)
                {
                    if (t == type)
                    {
                        return body;
                    }
                }

                return null;
            }
        }

        public sealed class FixedRandom : IRandomProvider
        {
            public float NextFloat() => 0.5f;

            public double NextDouble() => 0.5;

            public int NextInt(int minInclusive, int maxExclusive) => minInclusive;
        }

        public sealed class Registry : IMobDefinitionRegistry
        {
            public readonly Dictionary<MobTypeID, MobDefinition> Defs = new Dictionary<MobTypeID, MobDefinition>();

            public MobDefinition GetDefinition(MobTypeID id) => Defs.TryGetValue(id, out MobDefinition d) ? d : null;
        }

        public sealed class Ticks : IServerTickSource
        {
            public uint ServerTickNumber { get; set; }
        }

        public sealed class PoolListener : IZoneSlotPoolListener
        {
            public void OnOccupiedPlayerSlotsChanged(int occupied, uint serverTick) { }

            public void OnEntityIDCounterExhausted(uint serverTick) { }
        }

        /// <summary>Facing per mob; a mob not in the map is "not seeded".</summary>
        public sealed class StubFacing : IMobFacingSource
        {
            public readonly Dictionary<EntityID, short> Facing = new Dictionary<EntityID, short>();

            public bool TryGetFacing(EntityID id, out short facingAngle) => Facing.TryGetValue(id, out facingAngle);
        }

        /// <summary>Fixed current and max HP for every entity.</summary>
        public sealed class StubStats : IZoneEntityStatReader
        {
            public float CurrentHp = MOB_HP;
            public int MaxHp = MOB_HP;

            public float GetCurrentHP(EntityID entityId) => CurrentHp;

            public float GetCurrentMP(EntityID entityId) => 0f;

            public int GetEffectiveStat(EntityID entityId, StatID statId) => statId == StatID.MaxHP ? MaxHp : 0;
        }
    }

    /// <summary>
    /// Entity Display Story 002: <see cref="MobLifecycleMessageEmitter"/> and <see cref="AnnouncingZoneMobRoster"/> over a
    /// real <see cref="ZoneMobRoster"/>, <see cref="MobRuntimeStore"/>, Character Stats and <see cref="MobSpawningService"/>
    /// (AC-1, AC-2, AC-4 to AC-6; QA AC-1, AC-2, AC-4 to AC-6). The emitter's own branches over stubs are
    /// <see cref="MobLifecycleBroadcast_EmitterBranch_Tests"/>, AC-3's loot order
    /// <see cref="MobLifecycleBroadcast_DeathOrder_Tests"/>, the composition wiring
    /// <see cref="MobLifecycleBroadcast_Composition_Tests"/>.
    /// </summary>
    [TestFixture]
    internal sealed class MobLifecycleBroadcast_Tests
    {
        private const int LINGER = 3;
        private const int MAX_MOBS = 8;
        private const uint FIRST_ENTITY_ID = 5000u;

        private ZoneStats _stats;
        private MobLifecycleTestKit.Registry _registry;
        private MobLifecycleTestKit.Ticks _ticks;
        private MobEventBus _bus;
        private MobRuntimeStore _store;
        private MobLifecycleTestKit.RecordingSink _sink;
        private MobLifecycleMessageEmitter _emitter;
        private ZoneSlotPool _lastPool;
        private readonly List<MobSpawningService> _spawners = new List<MobSpawningService>();
        private readonly List<IDisposable> _disposables = new List<IDisposable>();

        [SetUp]
        public void SetUp()
        {
            _stats = CharacterStatsFixture.Create();
            _registry = new MobLifecycleTestKit.Registry();
            _registry.Defs[new MobTypeID(MobLifecycleTestKit.MOB_TYPE_RAW)] = MobLifecycleTestKit.Def();
            _ticks = new MobLifecycleTestKit.Ticks();
            _bus = new MobEventBus();
            _store = NewStore(_bus);
            _sink = new MobLifecycleTestKit.RecordingSink();
            _emitter = new MobLifecycleMessageEmitter(MobLifecycleTestKit.Zone, _bus, _store,
                new CharacterStatsZoneEntityStatReader(_stats), _sink);
            _disposables.Add(_emitter);
            _disposables.Add(_store);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (MobSpawningService spawner in _spawners)
            {
                spawner.CancelAllSpawnTimers(MobLifecycleTestKit.Zone);
            }

            _spawners.Clear();
            foreach (IDisposable disposable in _disposables)
            {
                disposable.Dispose();
            }

            _disposables.Clear();
        }

        private MobRuntimeStore NewStore(MobEventBus bus) =>
            new MobRuntimeStore(MobLifecycleTestKit.Zone, bus, _registry, new MobLifecycleTestKit.FixedRandom(),
                new CharacterStatsMobStatWriter(_stats), MAX_MOBS);

        private AnnouncingZoneMobRoster NewRoster(int maxMobs = MAX_MOBS, uint firstEntityId = FIRST_ENTITY_ID)
        {
            _lastPool = new ZoneSlotPool(MobLifecycleTestKit.Zone, _ticks, new MobLifecycleTestKit.PoolListener(), 1,
                maxMobs, firstEntityId);
            return new AnnouncingZoneMobRoster(new ZoneMobRoster(_lastPool, _ticks), MobLifecycleTestKit.Zone, _emitter);
        }

        private MobSpawningService NewSpawner(IZoneMobRoster roster, params Vector3[] positions)
        {
            var entries = new List<SpawnPointEntry>(positions.Length);
            for (int i = 0; i < positions.Length; i++)
            {
                entries.Add(new SpawnPointEntry((uint)(i + 1), new MobTypeID(MobLifecycleTestKit.MOB_TYPE_RAW),
                    positions[i], 0));
            }

            var spawner = new MobSpawningService(MobLifecycleTestKit.Zone, entries, roster, _bus, _registry,
                MobSpawningConfigValues.Defaults, LINGER);
            _spawners.Add(spawner);
            return spawner;
        }

        private static void TickN(MobSpawningService spawner, int n)
        {
            for (int i = 0; i < n; i++)
            {
                spawner.Tick();
            }
        }

        private void Kill(EntityID id) => _bus.RaiseMobDied(new MobDiedArgs(MobLifecycleTestKit.Zone, id));

        private static int CommonDelay() => MobSpawningConfigValues.Defaults.RespawnDelayCommonTicks;

        private EntityID AddMob(AnnouncingZoneMobRoster roster) =>
            roster.TryAddMob(MobLifecycleTestKit.Zone, new MobTypeID(MobLifecycleTestKit.MOB_TYPE_RAW), Vector3.zero);

        // Populated, armed, the mob of point 0 killed and its corpse removed: the point is Respawning.
        private MobSpawningService RespawningSpawner(Vector3 position)
        {
            MobSpawningService spawner = NewSpawner(NewRoster(), position);
            spawner.PopulateOnActive();
            _emitter.Arm();
            Kill(spawner.GetPoint(0).CurrentEntityID);
            TickN(spawner, LINGER);
            Assert.AreEqual(SpawnPointState.Respawning, spawner.GetPoint(0).State);
            return spawner;
        }

        // ---- AC-1 / QA AC-1: spawn broadcast ----

        [Test]
        public void test_mobLifecycle_respawn_armed_sends_one_mobEnteredZone_with_id_type_position_facing_and_hp()
        {
            // Arrange
            var position = new Vector3(12.75f, 0f, -85.23f);
            MobSpawningService spawner = RespawningSpawner(position);
            _sink.Sent.Clear();

            // Act
            TickN(spawner, CommonDelay());

            // Assert
            EntityID mob = spawner.GetPoint(0).CurrentEntityID;
            Assert.AreEqual(SpawnPointState.Live, spawner.GetPoint(0).State);
            Assert.AreEqual(1, _sink.Sent.Count, "nothing else new for the mob");
            Assert.IsFalse(_sink.Sent[0].CapExempt, "not cap-exempt");
            Assert.IsTrue(MobEnteredZoneCodec.TryReadBody(_sink.Single(MobEnteredZone.MessageTypeId), out uint id,
                out ushort type, out Vector3 decoded, out short facing, out int currentHp, out int maxHp));
            Assert.AreEqual(mob.RawValue, id);
            Assert.AreEqual(MobLifecycleTestKit.MOB_TYPE_RAW, type);
            Assert.AreEqual(position.x, decoded.x, 0.005f);
            Assert.AreEqual(position.y, decoded.y, 0.005f);
            Assert.AreEqual(position.z, decoded.z, 0.005f);
            Assert.AreEqual(0, facing, "facing 0 at spawn");
            Assert.AreEqual(Mathf.FloorToInt(_stats.GetCurrentHP(mob)), currentHp);
            Assert.AreEqual(_stats.GetEffectiveStat(mob, StatID.MaxHP), maxHp);
            Assert.AreEqual(MobLifecycleTestKit.MOB_HP, maxHp, "seeded from the definition");
            Assert.AreEqual(MobLifecycleTestKit.MOB_HP, currentHp, "spawned at full HP");
        }

        [Test]
        public void test_mobLifecycle_spawnEvent_outside_the_spawn_table_armed_is_announced()
        {
            // Arrange
            _emitter.Arm();
            var mob = new EntityID(9001u);

            // Act
            _bus.RaiseMobSpawned(new MobSpawnedArgs(MobLifecycleTestKit.Zone, mob,
                new MobTypeID(MobLifecycleTestKit.MOB_TYPE_RAW), new Vector3(1f, 2f, 3f)));

            // Assert
            Assert.IsTrue(MobEnteredZoneCodec.TryReadBody(_sink.Single(MobEnteredZone.MessageTypeId), out uint id,
                out _, out Vector3 decoded, out _, out int currentHp, out int maxHp));
            Assert.AreEqual(mob.RawValue, id);
            Assert.AreEqual(2f, decoded.y, 0.005f);
            Assert.AreEqual(MobLifecycleTestKit.MOB_HP, currentHp);
            Assert.AreEqual(MobLifecycleTestKit.MOB_HP, maxHp);
        }

        [Test]
        public void test_mobLifecycle_spawn_position_beyond_the_wire_range_is_clamped_with_the_guard_warning()
        {
            // Arrange
            MobSpawningService spawner = RespawningSpawner(new Vector3(400f, 0f, -400f));
            _sink.Sent.Clear();
            LogAssert.Expect(LogType.Warning, new Regex(@"\[WireFixedPointCodec\] EncodePosition"));

            // Act
            TickN(spawner, CommonDelay());

            // Assert
            Assert.IsTrue(MobEnteredZoneCodec.TryReadBody(_sink.Single(MobEnteredZone.MessageTypeId), out _, out _,
                out Vector3 decoded, out _, out _, out _));
            Assert.AreEqual(WireFixedPointCodec.MaxPositionMeters, decoded.x, 0.005f);
            Assert.AreEqual(-WireFixedPointCodec.MaxPositionMeters, decoded.z, 0.005f);
        }

        [Test]
        public void test_mobLifecycle_emitter_subscribed_before_the_store_finds_no_entry_and_sends_nothing()
        {
            // Documents the required order: the store seeds HP and the runtime entry in its own spawn handler.
            // Arrange: the store listens on its own bus, fed by the shared bus only after the emitter subscribed.
            var bus = new MobEventBus();
            var storeBus = new MobEventBus();
            MobRuntimeStore store = NewStore(storeBus);
            _disposables.Add(store);
            var sink = new MobLifecycleTestKit.RecordingSink();
            var early = new MobLifecycleMessageEmitter(MobLifecycleTestKit.Zone, bus, store,
                new CharacterStatsZoneEntityStatReader(_stats), sink);
            _disposables.Add(early);
            bus.OnMobSpawned += args => storeBus.RaiseMobSpawned(args);
            early.Arm();
            LogAssert.Expect(LogType.Warning, new Regex(@"\[MobLifecycleMessageEmitter\] mob .* has no runtime entry"));

            // Act
            bus.RaiseMobSpawned(MobLifecycleTestKit.Spawned(9002u));

            // Assert
            Assert.AreEqual(0, sink.Sent.Count);
            Assert.IsTrue(store.TryGet(new EntityID(9002u), out _), "the store did seed it, after the emitter ran");
        }

        [Test]
        public void test_mobLifecycle_spawn_of_an_unknown_mob_type_warns_and_sends_nothing()
        {
            // Arrange
            _emitter.Arm();
            LogAssert.Expect(LogType.Error, new Regex("unknown mob type"));
            LogAssert.Expect(LogType.Warning, new Regex(@"\[MobLifecycleMessageEmitter\] mob .* has no runtime entry"));

            // Act
            _bus.RaiseMobSpawned(MobLifecycleTestKit.Spawned(9003u, type: 99u));

            // Assert
            Assert.AreEqual(0, _sink.Sent.Count);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_mobLifecycle_spawn_for_another_zone_is_ignored()
        {
            // Arrange
            _emitter.Arm();
            LogAssert.Expect(LogType.Warning, new Regex("spawn for another zone ignored"));

            // Act
            _bus.RaiseMobSpawned(MobLifecycleTestKit.Spawned(9004u, zone: MobLifecycleTestKit.OtherZone));

            // Assert
            Assert.AreEqual(0, _sink.Sent.Count);
        }

        // ---- AC-2 / QA AC-2: no traffic at the fill ----

        [Test]
        public void test_mobLifecycle_fill_before_arm_sends_nothing_and_the_first_spawn_after_arm_does()
        {
            // Arrange
            MobSpawningService spawner = NewSpawner(NewRoster(), Vector3.zero, Vector3.one);

            // Act
            spawner.PopulateOnActive();

            // Assert
            Assert.AreEqual(2, spawner.LiveCount);
            Assert.IsFalse(_emitter.IsArmed);
            Assert.AreEqual(0, _sink.Sent.Count, "T-2 fill not announced");

            _emitter.Arm();
            Kill(spawner.GetPoint(0).CurrentEntityID);
            TickN(spawner, LINGER + CommonDelay());

            Assert.AreEqual(1, _sink.Count(MobEnteredZone.MessageTypeId), "the respawn after arming is announced");
        }

        [Test]
        public void test_mobLifecycle_disarmed_emitter_sends_no_death_and_no_removal()
        {
            // Arrange
            MobSpawningService spawner = NewSpawner(NewRoster(), Vector3.zero);
            spawner.PopulateOnActive();

            // Act
            Kill(spawner.GetPoint(0).CurrentEntityID);
            TickN(spawner, LINGER);

            // Assert
            Assert.AreEqual(SpawnPointState.Respawning, spawner.GetPoint(0).State, "the corpse was removed");
            Assert.AreEqual(0, _sink.Sent.Count);
        }

        // ---- AC-3 (bus half): EntityDied on MobDied ----

        [Test]
        public void test_mobLifecycle_mobDied_armed_sends_one_entityDied_zone_wide_not_cap_exempt()
        {
            // Arrange
            _emitter.Arm();
            var mob = new EntityID(9005u);

            // Act
            Kill(mob);

            // Assert
            Assert.AreEqual(1, _sink.Sent.Count);
            Assert.IsFalse(_sink.Sent[0].CapExempt);
            Assert.IsTrue(EntityDiedCodec.TryReadBody(_sink.Single(EntityDied.MessageTypeId), out uint id));
            Assert.AreEqual(mob.RawValue, id);
        }

        [Test]
        public void test_mobLifecycle_mobDied_for_another_zone_is_ignored()
        {
            // Arrange
            _emitter.Arm();

            // Act
            _bus.RaiseMobDied(new MobDiedArgs(MobLifecycleTestKit.OtherZone, new EntityID(9006u)));

            // Assert
            Assert.AreEqual(0, _sink.Sent.Count);
        }

        // ---- AC-4 / QA AC-4: corpse removal ----

        [Test]
        public void test_mobLifecycle_corpse_linger_expiry_sends_one_mobLeftZone_in_the_removal_tick()
        {
            // Arrange
            MobSpawningService spawner = NewSpawner(NewRoster(), Vector3.zero);
            spawner.PopulateOnActive();
            _emitter.Arm();
            EntityID mob = spawner.GetPoint(0).CurrentEntityID;
            Kill(mob);
            TickN(spawner, LINGER - 1);
            Assert.AreEqual(0, _sink.Count(MobLeftZone.MessageTypeId), "not before the linger expires");

            // Act
            spawner.Tick();

            // Assert
            Assert.IsTrue(MobLeftZoneCodec.TryReadBody(_sink.Single(MobLeftZone.MessageTypeId), out uint id));
            Assert.AreEqual(mob.RawValue, id);
            Assert.IsFalse(_sink.Sent[_sink.Sent.Count - 1].CapExempt);
        }

        [Test]
        public void test_mobLifecycle_removal_for_a_foreign_zone_sends_nothing()
        {
            // Arrange
            AnnouncingZoneMobRoster roster = NewRoster();
            EntityID mob = AddMob(roster);
            _emitter.Arm();
            LogAssert.Expect(LogType.Warning, new Regex(@"RemoveMob rejected: foreign zone"));

            // Act
            roster.RemoveMob(MobLifecycleTestKit.OtherZone, mob);

            // Assert
            Assert.AreEqual(0, _sink.Sent.Count);
            Assert.IsTrue(roster.TryGetMob(mob, out _, out _), "still held");
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_mobLifecycle_second_removal_of_the_same_mob_sends_nothing_more()
        {
            // Arrange
            AnnouncingZoneMobRoster roster = NewRoster();
            EntityID mob = AddMob(roster);
            _emitter.Arm();
            roster.RemoveMob(MobLifecycleTestKit.Zone, mob);
            Assert.AreEqual(1, _sink.Count(MobLeftZone.MessageTypeId), "the first removal is announced");
            LogAssert.Expect(LogType.Warning, new Regex(@"RemoveMob ignored: unknown or already removed"));

            // Act
            roster.RemoveMob(MobLifecycleTestKit.Zone, mob);

            // Assert
            Assert.AreEqual(1, _sink.Count(MobLeftZone.MessageTypeId));
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_mobLifecycle_removal_of_a_never_added_mob_sends_nothing()
        {
            // Arrange
            AnnouncingZoneMobRoster roster = NewRoster();
            _emitter.Arm();
            LogAssert.Expect(LogType.Warning, new Regex(@"RemoveMob ignored: unknown or already removed"));

            // Act
            roster.RemoveMob(MobLifecycleTestKit.Zone, new EntityID(9010u));

            // Assert
            Assert.AreEqual(0, _sink.Sent.Count);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_mobLifecycle_announcing_roster_forwards_add_count_and_lookup_to_the_inner_roster()
        {
            // Arrange
            AnnouncingZoneMobRoster roster = NewRoster();
            var position = new Vector3(4f, 0f, 5f);

            // Act
            EntityID mob = roster.TryAddMob(MobLifecycleTestKit.Zone, new MobTypeID(MobLifecycleTestKit.MOB_TYPE_RAW),
                position);

            // Assert
            Assert.AreEqual(new EntityID(FIRST_ENTITY_ID), mob);
            Assert.AreEqual(1, roster.GetMobCount(MobLifecycleTestKit.Zone));
            Assert.IsTrue(roster.TryGetMob(mob, out MobTypeID type, out Vector3 stored));
            Assert.AreEqual(MobLifecycleTestKit.MOB_TYPE_RAW, type.RawValue);
            Assert.AreEqual(position, stored);
            Assert.AreEqual(0, _sink.Sent.Count, "an add is announced by the spawn event, not the roster");
        }

        // ---- AC-5 / QA AC-5: teardown silence ----

        [Test]
        public void test_mobLifecycle_cancelAllSpawnTimers_with_live_and_dying_mobs_sends_no_mobLeftZone()
        {
            // Arrange
            MobSpawningService spawner = NewSpawner(NewRoster(), Vector3.zero, Vector3.one);
            spawner.PopulateOnActive();
            _emitter.Arm();
            Kill(spawner.GetPoint(0).CurrentEntityID);   // point 0 Dying, point 1 Live
            TickN(spawner, LINGER - 1);
            _sink.Sent.Clear();

            // Act
            spawner.CancelAllSpawnTimers(MobLifecycleTestKit.Zone);
            TickN(spawner, LINGER + CommonDelay());

            // Assert
            Assert.AreEqual(0, _sink.Sent.Count);
        }

        [Test]
        public void test_mobLifecycle_teardown_step7_slot_release_on_the_pool_sends_no_mobLeftZone()
        {
            // Arrange: ZoneCloseSteps step 7 frees mob slots with ZoneSlotPool.ReleaseMob, not through the roster.
            MobSpawningService spawner = NewSpawner(NewRoster(), Vector3.zero, Vector3.one);
            spawner.PopulateOnActive();
            _emitter.Arm();
            spawner.CancelAllSpawnTimers(MobLifecycleTestKit.Zone);   // step 1
            var mobs = new List<EntityID>(_lastPool.GetMobEntityIDsInZone(MobLifecycleTestKit.Zone));
            Assert.AreEqual(2, mobs.Count);

            // Act
            foreach (EntityID mob in mobs)
            {
                Assert.IsTrue(_lastPool.ReleaseMob(mob));
            }

            // Assert
            Assert.AreEqual(0, _lastPool.OccupiedMobCount);
            Assert.AreEqual(0, _sink.Sent.Count);
        }

        // ---- AC-6 / QA AC-6: failed spawn silence ----

        [Test]
        public void test_mobLifecycle_spawn_refused_by_a_full_pool_sends_nothing_for_that_point()
        {
            // Arrange
            MobSpawningService spawner = NewSpawner(NewRoster(maxMobs: 1), Vector3.zero, Vector3.one);
            _emitter.Arm();
            LogAssert.Expect(LogType.Warning, new Regex("MobSlotExhausted"));
            LogAssert.Expect(LogType.Error, new Regex("UnexpectedTryAddMobFailure"));

            // Act
            spawner.PopulateOnActive();

            // Assert
            Assert.AreEqual(1, spawner.LiveCount);
            Assert.AreEqual(1, _sink.Sent.Count, "only the spawn that succeeded");
            Assert.IsTrue(MobEnteredZoneCodec.TryReadBody(_sink.Single(MobEnteredZone.MessageTypeId), out uint id,
                out _, out _, out _, out _, out _));
            Assert.AreEqual(spawner.GetPoint(0).CurrentEntityID.RawValue, id);
        }

        [Test]
        public void test_mobLifecycle_spawn_refused_by_a_spent_entityId_counter_sends_nothing_for_that_point()
        {
            // Arrange: the counter starts at its last value, so the second mint fails.
            MobSpawningService spawner = NewSpawner(NewRoster(firstEntityId: uint.MaxValue), Vector3.zero, Vector3.one);
            _emitter.Arm();
            LogAssert.Expect(LogType.Error, new Regex("EntityIDCounterExhausted"));
            LogAssert.Expect(LogType.Error, new Regex("UnexpectedTryAddMobFailure"));

            // Act
            spawner.PopulateOnActive();

            // Assert
            Assert.AreEqual(1, spawner.LiveCount);
            Assert.AreEqual(1, _sink.Count(MobEnteredZone.MessageTypeId), "only the spawn that minted an id");
            Assert.AreEqual(1, _sink.Sent.Count);
        }

        [Test]
        public void test_mobLifecycle_add_for_a_foreign_zone_is_refused_and_sends_nothing()
        {
            // Arrange
            AnnouncingZoneMobRoster roster = NewRoster();
            _emitter.Arm();
            LogAssert.Expect(LogType.Warning, new Regex("TryAllocateMob rejected: foreign zone"));

            // Act
            EntityID id = roster.TryAddMob(MobLifecycleTestKit.OtherZone,
                new MobTypeID(MobLifecycleTestKit.MOB_TYPE_RAW), Vector3.zero);

            // Assert
            Assert.AreEqual(EntityID.Invalid, id);
            Assert.AreEqual(0, _sink.Sent.Count);
        }

        // ---- Robustness ----

        [Test]
        public void test_mobLifecycle_throwing_sink_on_entityDied_is_logged_once_and_never_thrown()
        {
            // Arrange
            _emitter.Arm();
            _sink.Throw = true;
            LogAssert.Expect(LogType.Error,
                new Regex(@"\[MobLifecycleMessageEmitter\] EntityDied send for mob .*9007.* threw.*logged once"));

            // Act + Assert
            Assert.DoesNotThrow(() => Kill(new EntityID(9007u)));
            Assert.DoesNotThrow(() => _emitter.OnMobRemoved(MobLifecycleTestKit.Zone, new EntityID(9007u)));
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_mobLifecycle_after_dispose_bus_events_send_nothing()
        {
            // Arrange
            _emitter.Arm();
            _emitter.Dispose();
            _emitter.Dispose();

            // Act
            Kill(new EntityID(9008u));
            _bus.RaiseMobSpawned(MobLifecycleTestKit.Spawned(9009u));

            // Assert
            Assert.AreEqual(0, _sink.Sent.Count);
        }

        [Test]
        public void test_mobLifecycle_constructors_reject_null_arguments()
        {
            var reader = new CharacterStatsZoneEntityStatReader(_stats);
            Assert.Throws<ArgumentNullException>(() =>
                new MobLifecycleMessageEmitter(MobLifecycleTestKit.Zone, null, _store, reader, _sink));
            Assert.Throws<ArgumentNullException>(() =>
                new MobLifecycleMessageEmitter(MobLifecycleTestKit.Zone, _bus, null, reader, _sink));
            Assert.Throws<ArgumentNullException>(() =>
                new MobLifecycleMessageEmitter(MobLifecycleTestKit.Zone, _bus, _store, null, _sink));
            Assert.Throws<ArgumentNullException>(() =>
                new MobLifecycleMessageEmitter(MobLifecycleTestKit.Zone, _bus, _store, reader, null));
            Assert.Throws<ArgumentNullException>(() =>
                new AnnouncingZoneMobRoster(null, MobLifecycleTestKit.Zone, _emitter));
            Assert.Throws<ArgumentNullException>(() =>
                new AnnouncingZoneMobRoster(NewRoster(), MobLifecycleTestKit.Zone, null));
        }
    }

    /// <summary>
    /// Entity Display Story 002: the emitter's own branches over stub facing and stats (code review 2026-12-10):
    /// facing wrap, HP floor, the 16-bit type guard and the not-seeded warning (each logged once), the MobEnteredZone
    /// fault path, the emitter's own foreign-zone check on removals, and a repeated <c>Arm</c>.
    /// </summary>
    [TestFixture]
    internal sealed class MobLifecycleBroadcast_EmitterBranch_Tests
    {
        private MobEventBus _bus;
        private MobLifecycleTestKit.StubFacing _facing;
        private MobLifecycleTestKit.StubStats _stats;
        private MobLifecycleTestKit.RecordingSink _sink;
        private MobLifecycleMessageEmitter _emitter;

        [SetUp]
        public void SetUp()
        {
            _bus = new MobEventBus();
            _facing = new MobLifecycleTestKit.StubFacing();
            _stats = new MobLifecycleTestKit.StubStats();
            _sink = new MobLifecycleTestKit.RecordingSink();
            _emitter = new MobLifecycleMessageEmitter(MobLifecycleTestKit.Zone, _bus, _facing, _stats, _sink);
            _emitter.Arm();
        }

        [TearDown]
        public void TearDown()
        {
            _emitter.Dispose();
        }

        private MobSpawnedArgs Seeded(uint rawId, short facing, uint type = MobLifecycleTestKit.MOB_TYPE_RAW)
        {
            _facing.Facing[new EntityID(rawId)] = facing;
            return MobLifecycleTestKit.Spawned(rawId, type);
        }

        [TestCase((short)0, (short)0)]
        [TestCase((short)1234, (short)1234)]
        [TestCase((short)3599, (short)3599)]
        [TestCase((short)3600, (short)0)]
        [TestCase((short)3700, (short)100)]
        [TestCase((short)-100, (short)3500)]
        [TestCase(short.MinValue, (short)3232)]
        public void test_mobLifecycle_facing_is_sent_wrapped_into_0_to_3599(short stored, short expected)
        {
            // Act
            _bus.RaiseMobSpawned(Seeded(9100u, stored));

            // Assert
            Assert.IsTrue(MobEnteredZoneCodec.TryReadBody(_sink.Single(MobEnteredZone.MessageTypeId), out _, out _,
                out _, out short facing, out _, out _), "the client accepts it (facing in range)");
            Assert.AreEqual(expected, facing);
        }

        [Test]
        public void test_mobLifecycle_fractional_current_hp_is_floored_and_max_hp_is_the_effective_stat()
        {
            // Arrange
            _stats.CurrentHp = 42.7f;
            _stats.MaxHp = 57;

            // Act
            _bus.RaiseMobSpawned(Seeded(9101u, 0));

            // Assert
            Assert.IsTrue(MobEnteredZoneCodec.TryReadBody(_sink.Single(MobEnteredZone.MessageTypeId), out _, out _,
                out _, out _, out int currentHp, out int maxHp));
            Assert.AreEqual(42, currentHp);
            Assert.AreEqual(57, maxHp);
        }

        [Test]
        public void test_mobLifecycle_type_id_above_16_bits_warns_once_and_sends_nothing()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning,
                new Regex(@"\[MobLifecycleMessageEmitter\] mob .* has type id 70000, above the 16-bit wire field"));

            // Act
            _bus.RaiseMobSpawned(Seeded(9102u, 0, type: 70000u));
            _bus.RaiseMobSpawned(Seeded(9103u, 0, type: 70001u));

            // Assert
            Assert.AreEqual(0, _sink.Sent.Count);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_mobLifecycle_type_id_at_the_16_bit_limit_is_sent()
        {
            // Act
            _bus.RaiseMobSpawned(Seeded(9104u, 0, type: ushort.MaxValue));

            // Assert
            Assert.IsTrue(MobEnteredZoneCodec.TryReadBody(_sink.Single(MobEnteredZone.MessageTypeId), out _,
                out ushort type, out _, out _, out _, out _));
            Assert.AreEqual(ushort.MaxValue, type);
        }

        [Test]
        public void test_mobLifecycle_not_seeded_spawns_warn_once_and_send_nothing()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex(@"\[MobLifecycleMessageEmitter\] mob .* has no runtime entry"));

            // Act
            _bus.RaiseMobSpawned(MobLifecycleTestKit.Spawned(9105u));
            _bus.RaiseMobSpawned(MobLifecycleTestKit.Spawned(9106u));

            // Assert
            Assert.AreEqual(0, _sink.Sent.Count);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_mobLifecycle_throwing_sink_on_mobEnteredZone_is_logged_once_and_never_thrown()
        {
            // Arrange
            _sink.Throw = true;
            LogAssert.Expect(LogType.Error,
                new Regex(@"\[MobLifecycleMessageEmitter\] MobEnteredZone send for mob .*9107.* threw.*logged once"));

            // Act + Assert
            Assert.DoesNotThrow(() => _bus.RaiseMobSpawned(Seeded(9107u, 0)));
            Assert.DoesNotThrow(() => _bus.RaiseMobSpawned(Seeded(9108u, 0)));
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_mobLifecycle_removal_notice_for_a_foreign_zone_sends_nothing()
        {
            // Act
            _emitter.OnMobRemoved(MobLifecycleTestKit.OtherZone, new EntityID(9109u));

            // Assert
            Assert.AreEqual(0, _sink.Sent.Count);
        }

        [Test]
        public void test_mobLifecycle_arm_twice_keeps_sending_once_per_event()
        {
            // Arrange
            _emitter.Arm();

            // Act
            _bus.RaiseMobDied(new MobDiedArgs(MobLifecycleTestKit.Zone, new EntityID(9110u)));

            // Assert
            Assert.IsTrue(_emitter.IsArmed);
            Assert.AreEqual(1, _sink.Sent.Count);
            Assert.AreEqual(1, _sink.Count(EntityDied.MessageTypeId));
        }
    }

    /// <summary>
    /// Entity Display Story 002 AC-3: with the real <see cref="EnemyAISystem"/> death routine, the zone-wide
    /// <c>EntityDied</c> for a mob is enqueued after <c>ResolveMobDrop</c> (call-order recorder over loot and sink).
    /// </summary>
    [TestFixture]
    internal sealed class MobLifecycleBroadcast_DeathOrder_Tests
    {
        private const int CAPACITY = 16;
        private const int LINGER = 10;
        private const float RETURN_SPEED_CAP = 5f;
        private static readonly EntityID KILLER = new EntityID(101u);

        private sealed class QuietNav : INavigationProvider
        {
            public void SetDestination(EntityID agent, Vector3 target) { }

            public void SetSpeed(EntityID agent, float speed) { }

            public void Stop(EntityID agent) { }

            public void Resume(EntityID agent) { }

            public bool IsPathStale(EntityID agent) => false;

            public Vector3 GetCurrentVelocity(EntityID agent) => Vector3.zero;
        }

        private sealed class NoResolver : IMobAttackResolver
        {
            public void ResolveAttack(EntityID mob, EntityID target, Vector3 mobPos, Vector3 targetPos,
                float attackRange, Vector3 capturedForward) { }
        }

        private sealed class NoCandidates : IAggroCandidateSource
        {
            public void CopyPlayers(List<(EntityID Id, Vector3 Position)> into) { }

            public bool TryGetPlayerPosition(EntityID id, out Vector3 position)
            {
                position = Vector3.zero;
                return false;
            }
        }

        private sealed class FakeCombat : ICombatService
        {
            public event Action<MobDeathContext> OnMobDied;

            public void Raise(MobDeathContext context) => OnMobDied?.Invoke(context);
        }

        private sealed class OrderLoot : ILootTableService
        {
            public List<string> Log;

            public void RecordDamage(EntityID mobEntityId, CharacterID attacker, uint finalDamage) { }

            public void ClearMob(EntityID mobEntityId) { }

            public void ResolveMobDrop(EntityID mobEntityID, int tierShift) => Log.Add($"loot {mobEntityID.RawValue}");

            public void Clear() { }
        }

        private MobRuntimeStore _store;
        private MobLifecycleMessageEmitter _emitter;
        private EnemyAISystem _enemyAI;

        [TearDown]
        public void TearDown()
        {
            _enemyAI?.Dispose();
            _emitter?.Dispose();
            _store?.Dispose();
        }

        [Test]
        public void test_mobLifecycle_enemyAI_kill_resolves_loot_before_the_zone_wide_entityDied()
        {
            // Arrange
            ZoneStats stats = CharacterStatsFixture.Create();
            var registry = new MobLifecycleTestKit.Registry();
            registry.Defs[new MobTypeID(MobLifecycleTestKit.MOB_TYPE_RAW)] = MobLifecycleTestKit.Def();
            var bus = new MobEventBus();
            _store = new MobRuntimeStore(MobLifecycleTestKit.Zone, bus, registry, new MobLifecycleTestKit.FixedRandom(),
                new CharacterStatsMobStatWriter(stats), CAPACITY);
            var log = new List<string>();
            var sink = new MobLifecycleTestKit.RecordingSink { Log = log };
            _emitter = new MobLifecycleMessageEmitter(MobLifecycleTestKit.Zone, bus, _store,
                new CharacterStatsZoneEntityStatReader(stats), sink);
            var combat = new FakeCombat();
            EnemyAIConfigValues config = EnemyAIConfigValues.Create(
                EnemyAIConfigValues.AGGRO_SCAN_INTERVAL_TICKS_DEFAULT,
                EnemyAIConfigValues.PURSUIT_REPOSITION_THRESHOLD_DEFAULT,
                EnemyAIConfigValues.RETURN_ARRIVAL_THRESHOLD_DEFAULT, LINGER);
            _enemyAI = new EnemyAISystem(MobLifecycleTestKit.Zone, bus, _store, registry, new QuietNav(),
                new MobLifecycleTestKit.StubStats(), new NoResolver(), config, RETURN_SPEED_CAP, new NoCandidates(),
                combat, new OrderLoot { Log = log }, CAPACITY);
            _emitter.Arm();
            var mob = new EntityID(3001u);
            bus.RaiseMobSpawned(MobLifecycleTestKit.Spawned(mob.RawValue));
            Assert.IsTrue(_enemyAI.TryGetController(mob, out _));

            // Act
            combat.Raise(new MobDeathContext(MobLifecycleTestKit.Zone, mob,
                new MobTypeID(MobLifecycleTestKit.MOB_TYPE_RAW), Vector3.zero, KILLER));

            // Assert
            CollectionAssert.AreEqual(new[] { $"loot {mob.RawValue}", $"send EntityDied {mob.RawValue}" }, log);
            Assert.AreEqual(1, sink.Count(EntityDied.MessageTypeId), "one EntityDied, not one per death source");
        }
    }

    /// <summary>
    /// Entity Display Story 002 composition: <see cref="ZoneServerComposition"/> builds the emitter after the mob store,
    /// hands the spawner the announcing roster and arms the emitter right after the T-2 fill (AC-2); a connected client
    /// then receives EntityDied, MobLeftZone and MobEnteredZone for a kill, its corpse removal and the respawn, each in
    /// the tick it happens (AC-1, AC-3, AC-4). Rig: <see cref="NavCompositionRig"/> with a one-point definition slot.
    /// </summary>
    [TestFixture]
    internal sealed class MobLifecycleBroadcast_Composition_Tests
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

        private static List<byte[]> SentTo(NavCompositionRig rig, uint client, ushort type)
        {
            var bodies = new List<byte[]>();
            foreach ((uint to, byte[] data, NetworkChannel _) in rig.Net.Seam.Sent)
            {
                if (to == client && MessageEnvelopeCodec.TryRead(data, out ServerMessageEnvelope envelope)
                    && envelope.MessageTypeId == type)
                {
                    bodies.Add(data.AsSpan(ServerMessageEnvelope.WireSize).ToArray());
                }
            }

            return bodies;
        }

        // Fires ticks until the point leaves `state`; fails past `limit` ticks. Returns the ticks fired.
        private static int TickWhile(NavCompositionRig rig, SpawnPointState state, int limit)
        {
            int ticks = 0;
            while (rig.Comp.MobSpawner.GetPoint(0).State == state)
            {
                Assert.Less(ticks, limit, $"point still {state} after {limit} ticks");
                rig.Net.FireTick();
                ticks++;
            }

            return ticks;
        }

        [Test]
        public void test_mobLifecycle_composition_fill_is_not_announced_then_kill_despawn_and_respawn_reach_a_client()
        {
            // Arrange: record, at each fill spawn, whether the emitter existed and was armed.
            NavCompositionRig rig = NewRig();
            var armedAtFillSpawn = new List<bool>();
            bool builtBeforeS6 = false;
            bool hooked = false;
            rig.Scene.OnPoll = () =>
            {
                if (hooked)
                {
                    return;
                }

                hooked = true;
                builtBeforeS6 = rig.Comp.MobLifecycleMessages != null;
                rig.Comp.MobEvents.OnMobSpawned += _ =>
                    armedAtFillSpawn.Add(rig.Comp.MobLifecycleMessages != null && rig.Comp.MobLifecycleMessages.IsArmed);
            };

            // Act 1: startup through T-2
            rig.Start();

            // Assert 1
            Assert.IsTrue(rig.Comp.IsTickRunning, "startup must reach the tick");
            Assert.IsTrue(builtBeforeS6, "built at S5, before the S6 scene wait");
            CollectionAssert.AreEqual(new[] { false }, armedAtFillSpawn, "the T-2 fill ran disarmed");
            Assert.IsTrue(rig.Comp.MobLifecycleMessages.IsArmed, "armed after the fill");

            // Act 2: a client connects and gets its snapshot (Story 003's gate), the mob is killed
            rig.Net.ClientListener.AddClient(CLIENT);
            rig.Comp.ZoneInstancing.SnapshotBuilder.SendSnapshot(CLIENT);
            EntityID first = rig.Comp.MobSpawner.GetPoint(0).CurrentEntityID;
            rig.Net.FireTick();
            rig.Comp.AutoAttackCombat.ReportKill(KILLER, first, Vector3.zero);
            rig.Net.FireTick();

            // Assert 2
            List<byte[]> died = SentTo(rig, CLIENT, EntityDied.MessageTypeId);
            Assert.AreEqual(1, died.Count, "one EntityDied for the kill");
            Assert.IsTrue(EntityDiedCodec.TryReadBody(died[0], out uint diedId));
            Assert.AreEqual(first.RawValue, diedId);
            Assert.AreEqual(0, SentTo(rig, CLIENT, MobLeftZone.MessageTypeId).Count, "corpse still lingering");

            // Act 3: tick until the corpse is removed; the MobLeftZone goes out in that tick
            TickWhile(rig, SpawnPointState.Dying, rig.Comp.EnemyAIConfigInUse.DeathLingerTicks + TICK_GUARD_MARGIN);

            // Assert 3
            List<byte[]> left = SentTo(rig, CLIENT, MobLeftZone.MessageTypeId);
            Assert.AreEqual(1, left.Count, "one MobLeftZone for the corpse removal");
            Assert.IsTrue(MobLeftZoneCodec.TryReadBody(left[0], out uint leftId));
            Assert.AreEqual(first.RawValue, leftId);
            Assert.AreEqual(0, SentTo(rig, CLIENT, MobEnteredZone.MessageTypeId).Count, "not respawned yet");

            // Act 4: tick until the point is Live again; the MobEnteredZone goes out in that tick
            TickWhile(rig, SpawnPointState.Respawning,
                MobSpawningConfigValues.Defaults.RespawnDelayCommonTicks + TICK_GUARD_MARGIN);

            // Assert 4
            EntityID second = rig.Comp.MobSpawner.GetPoint(0).CurrentEntityID;
            Assert.AreEqual(SpawnPointState.Live, rig.Comp.MobSpawner.GetPoint(0).State);
            Assert.AreNotEqual(first, second);
            List<byte[]> entered = SentTo(rig, CLIENT, MobEnteredZone.MessageTypeId);
            Assert.AreEqual(1, entered.Count, "one MobEnteredZone for the respawn, none for the fill");
            Assert.IsTrue(MobEnteredZoneCodec.TryReadBody(entered[0], out uint id, out ushort type, out _, out _,
                out int currentHp, out int maxHp));
            Assert.AreEqual(second.RawValue, id);
            Assert.AreEqual(EnemyAICompositionFixtures.MOB_TYPE_RAW, type);
            Assert.AreEqual(EnemyAICompositionFixtures.MOB_HP, currentHp);
            Assert.AreEqual(EnemyAICompositionFixtures.MOB_HP, maxHp);
        }
    }
}
