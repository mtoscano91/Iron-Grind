using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using IronGrind.CharacterPersistence;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.InventorySystem;
using IronGrind.ItemDatabase;
using IronGrind.Networking;
using IronGrind.ServerLogic.ConsumableUse;
using IronGrind.ServerLogic.NpcShop;
using IronGrind.ServerLogic.ZoneInstancing;
using IronGrind.Tests.EditMode.DeathAndRespawn;
using IronGrind.Tests.EditMode.EquipmentSystem;
using IronGrind.Tests.EditMode.Integration.EnhancementSystem;
using IronGrind.Tests.EditMode.ItemDatabase;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace IronGrind.Tests.EditMode.ConsumableUse
{
    /// <summary>
    /// Consumable Use Story 005: <see cref="ConsumableSessionListener"/> resets cooldowns and dedup entries on
    /// <c>GrantSession</c> and drops them on <c>BeforeRelease</c> (consumable-use-system.md Rule 5.13, EC-9;
    /// TR-cus-003, TR-cus-004). A real <see cref="ZoneSlotPool"/> with two players maps entity to character.
    /// </summary>
    [TestFixture]
    internal sealed class ConsumableUse_ZoneEntry_Tests
    {
        private const byte MAX_ENHANCEMENT = 10;
        private const int SMALL = 0;
        private const int START_QUANTITY = 3;
        private const int FIRST_SLOT = 0;
        private const double START_TIME = 1000.0;
        private const uint ZONE_RAW = 7u;
        private const int MAX_PLAYERS = 4;
        private const int MAX_MOBS = 4;
        private const uint ACCOUNT_A_RAW = 1u;
        private const uint ACCOUNT_B_RAW = 2u;
        private const uint CLIENT_A = 3u;
        private const uint CLIENT_A_RECONNECT = 4u;
        private const uint CLIENT_B = 5u;
        private const uint UNKNOWN_ENTITY_RAW = 999999u;
        private const uint REQUEST_FIRST = 1u;
        private const uint REQUEST_SECOND = 2u;
        private const float STARTING_RESOURCE = 100f;
        private const float NORMAL_MAX = 500f;
        private const uint SEQUENCE = 1u;
        private const uint SERVER_TICK = 1u;
        private const double REMAINING_TOLERANCE = 1e-9;
        private const uint CHAR_A_RAW = 2001u;
        private const uint CHAR_B_RAW = 2002u;

        private static readonly CharacterID CharA = new CharacterID(CHAR_A_RAW);
        private static readonly CharacterID CharB = new CharacterID(CHAR_B_RAW);

        private readonly List<ItemDefinition> _definitions = new List<ItemDefinition>();
        private readonly List<ItemDefinition> _hpPotions = new List<ItemDefinition>();

        private FakeItemDatabase _items;
        private InventoryService _inventory;
        private FakeStats _stats;
        private ManualClock _clock;
        private ConsumableCooldowns _cooldowns;
        private ShopRequestCache _cache;
        private RecordingClientMessageOutbox _outbox;
        private ConsumableUseService _service;
        private ZoneSlotPool _pool;
        private ConsumableSessionListener _listener;
        private EntityID _entityA;
        private EntityID _entityB;
        private ItemDefinition _potion;

        private sealed class FakeStats : IConsumableStats
        {
            public readonly Dictionary<EntityID, float> Hp = new Dictionary<EntityID, float>();
            public readonly Dictionary<EntityID, float> Mp = new Dictionary<EntityID, float>();

            public void ApplyRegen(EntityID entityId, float amount) => Hp[entityId] = Math.Min(NORMAL_MAX, Hp[entityId] + amount);

            public void ApplyManaRegen(EntityID entityId, float amount) => Mp[entityId] = Math.Min(NORMAL_MAX, Mp[entityId] + amount);

            public float GetCurrentHP(EntityID entityId) => Hp[entityId];

            public float GetCurrentMP(EntityID entityId) => Mp[entityId];

            public float GetMaxHP(EntityID entityId) => NORMAL_MAX;

            public float GetMaxMP(EntityID entityId) => NORMAL_MAX;
        }

        private sealed class FakeTicks : IServerTickSource
        {
            public uint ServerTickNumber => SERVER_TICK;
        }

        private sealed class FakePoolListener : IZoneSlotPoolListener
        {
            public void OnOccupiedPlayerSlotsChanged(int occupied, uint serverTick) { }

            public void OnEntityIDCounterExhausted(uint serverTick) { }
        }

        /// <summary>Records which session call reached the state, and for which character.</summary>
        private sealed class RecordingSessionState : IConsumableSessionState
        {
            public readonly List<CharacterID> Started = new List<CharacterID>();
            public readonly List<CharacterID> Ended = new List<CharacterID>();

            public void NotifySessionStarted(CharacterID charId) => Started.Add(charId);

            public void NotifySessionEnded(CharacterID charId) => Ended.Add(charId);
        }

        /// <summary>Throws from both calls (AC-6 fault sub-case).</summary>
        private sealed class ThrowingSessionState : IConsumableSessionState
        {
            public void NotifySessionStarted(CharacterID charId) => throw new InvalidOperationException("start fault");

            public void NotifySessionEnded(CharacterID charId) => throw new InvalidOperationException("end fault");
        }

        [SetUp]
        public void SetUp()
        {
            _items = new FakeItemDatabase();
            foreach (ItemDefinition definition in MvpItemRecordData.BuildAll())
            {
                _definitions.Add(definition);
                _items.Add(definition);
                ConsumableData data = definition.ConsumableData;
                if (data != null && data.EffectType == EffectType.RestoreHP) _hpPotions.Add(definition);
            }

            _potion = _hpPotions[SMALL];
            _inventory = new InventoryService(_items, () => 0u, MAX_ENHANCEMENT);
            _inventory.RegisterCharacter(CharA);
            _inventory.RegisterCharacter(CharB);

            _pool = new ZoneSlotPool(new ZoneID(ZONE_RAW), new FakeTicks(), new FakePoolListener(), MAX_PLAYERS, MAX_MOBS);
            Assert.IsTrue(_pool.TryAllocatePlayer(new ZoneID(ZONE_RAW), CharA, new AccountID(ACCOUNT_A_RAW), CLIENT_A,
                out _, out _entityA));
            Assert.IsTrue(_pool.TryAllocatePlayer(new ZoneID(ZONE_RAW), CharB, new AccountID(ACCOUNT_B_RAW), CLIENT_B,
                out _, out _entityB));

            _clock = new ManualClock { Now = START_TIME };
            _cooldowns = new ConsumableCooldowns(() => _clock.Now);
            _stats = new FakeStats();
            _stats.Hp[_entityA] = STARTING_RESOURCE;
            _stats.Mp[_entityA] = STARTING_RESOURCE;
            _stats.Hp[_entityB] = STARTING_RESOURCE;
            _stats.Mp[_entityB] = STARTING_RESOURCE;
            _cache = new ShopRequestCache(() => _clock.Now);
            _outbox = new RecordingClientMessageOutbox();
            _service = new ConsumableUseService(_inventory, _stats, _items, new FakePlayerDeathStateReader(), _cooldowns,
                _cache, _outbox);
            _listener = new ConsumableSessionListener(_service, _pool);

            LoadBag(CharA);
            LoadBag(CharB);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (ItemDefinition definition in _definitions)
            {
                UnityEngine.Object.DestroyImmediate(definition);
            }

            _definitions.Clear();
            _hpPotions.Clear();
            LogAssert.NoUnexpectedReceived();
        }

        // ---- helpers ----

        private void LoadBag(CharacterID character)
        {
            var entries = new[] { new InventorySnapshotEntry((byte)FIRST_SLOT, _potion.ItemId.RawValue, START_QUANTITY) };
            Assert.IsTrue(_inventory.ImportSnapshot(character, new InventorySnapshot(entries)));
        }

        private int Total(CharacterID character)
        {
            int total = 0;
            for (int i = 0; i < InventoryConstants.INVENTORY_SLOT_COUNT; i++)
            {
                InventorySlot slot = _inventory.GetSlot(character, i);
                if (slot.ItemId == _potion.ItemId) total += slot.Quantity;
            }

            return total;
        }

        private void Use(uint requestId, uint clientId, EntityID entity, CharacterID character)
        {
            Span<byte> body = stackalloc byte[UseItemRequest.BodySize];
            new UseItemRequest(requestId, _potion.ItemId.RawValue, 1).Write(body);
            var context = new InboundRequestContext(clientId, entity, character, UseItemRequest.MessageTypeId, SEQUENCE,
                SERVER_TICK, false);
            _service.HandleUseItem(context, body);
        }

        private RecordedClientMessage Last() => _outbox.Messages[_outbox.Messages.Count - 1];

        /// <summary>Starts the HP cooldown through an accepted use (caches its result) and the MP cooldown directly.</summary>
        private void Prime(uint requestId, uint clientId, EntityID entity, CharacterID character)
        {
            int before = Total(character);
            Use(requestId, clientId, entity, character);
            Assert.AreEqual(UseItemResult.MessageTypeId, Last().MessageTypeId, "the priming use is accepted");
            Assert.AreEqual(before - 1, Total(character), "the priming use consumed one unit");
            _cooldowns.Start(character, EffectType.RestoreMP, _potion.ConsumableData.CooldownSeconds);
            Assert.IsTrue(_cooldowns.IsActive(character, EffectType.RestoreHP), "HP cooldown active after priming");
            Assert.IsTrue(_cooldowns.IsActive(character, EffectType.RestoreMP), "MP cooldown active after priming");
        }

        private void AssertCooldownsReset(CharacterID character)
        {
            Assert.IsFalse(_cooldowns.IsActive(character, EffectType.RestoreHP), "HP cooldown reset");
            Assert.IsFalse(_cooldowns.IsActive(character, EffectType.RestoreMP), "MP cooldown reset");
            Assert.AreEqual(0.0, _cooldowns.Remaining(character, EffectType.RestoreHP), REMAINING_TOLERANCE);
            Assert.AreEqual(0.0, _cooldowns.Remaining(character, EffectType.RestoreMP), REMAINING_TOLERANCE);
        }

        /// <summary>The same requestId is handled as a new request: not a replay (a unit is consumed again, a result is sent).</summary>
        private void AssertHandledAsNew(uint requestId, uint clientId, EntityID entity, CharacterID character)
        {
            int before = Total(character);
            Use(requestId, clientId, entity, character);
            Assert.AreEqual(before - 1, Total(character), "handled as a new request, not replayed from the cache");
            Assert.AreEqual(UseItemResult.MessageTypeId, Last().MessageTypeId);
        }

        /// <summary>The other character's cooldowns still run and its cached result is still replayed (no new consume).</summary>
        private void AssertBUntouched(double remainingHp, double remainingMp, byte[] cachedBody)
        {
            Assert.IsTrue(_cooldowns.IsActive(CharB, EffectType.RestoreHP), "B HP cooldown still active");
            Assert.IsTrue(_cooldowns.IsActive(CharB, EffectType.RestoreMP), "B MP cooldown still active");
            Assert.AreEqual(remainingHp, _cooldowns.Remaining(CharB, EffectType.RestoreHP), REMAINING_TOLERANCE);
            Assert.AreEqual(remainingMp, _cooldowns.Remaining(CharB, EffectType.RestoreMP), REMAINING_TOLERANCE);
            int before = Total(CharB);
            Use(REQUEST_FIRST, CLIENT_B, _entityB, CharB);
            Assert.AreEqual(before, Total(CharB), "the other character's request is still a cache replay");
            CollectionAssert.AreEqual(cachedBody, Last().Body, "the other character's cached reply is replayed");
        }

        // ---- AC-1 zone entry ----

        [Test]
        public void test_grant_session_resets_both_cooldowns_and_clears_the_cache()
        {
            Prime(REQUEST_FIRST, CLIENT_A, _entityA, CharA);

            _listener.GrantSession(CLIENT_A, _entityA);

            AssertCooldownsReset(CharA);
            AssertHandledAsNew(REQUEST_FIRST, CLIENT_A, _entityA, CharA);
        }

        // ---- AC-2 same-zone reconnect ----

        [Test]
        public void test_second_grant_from_another_client_resets_again()
        {
            Prime(REQUEST_FIRST, CLIENT_A, _entityA, CharA);
            _listener.GrantSession(CLIENT_A, _entityA);
            Use(REQUEST_FIRST, CLIENT_A, _entityA, CharA); // new HP cooldown and a new cached result
            _cooldowns.Start(CharA, EffectType.RestoreMP, _potion.ConsumableData.CooldownSeconds);
            Assert.AreEqual(UseItemResult.MessageTypeId, Last().MessageTypeId);
            Assert.IsTrue(_cooldowns.IsActive(CharA, EffectType.RestoreHP));
            Assert.IsTrue(_cooldowns.IsActive(CharA, EffectType.RestoreMP));

            _listener.GrantSession(CLIENT_A_RECONNECT, _entityA);

            AssertCooldownsReset(CharA);
            AssertHandledAsNew(REQUEST_FIRST, CLIENT_A_RECONNECT, _entityA, CharA);
        }

        // ---- AC-3 reverted reconnect ----

        [Test]
        public void test_grant_for_the_original_client_after_a_reconnect_resets_without_exception_and_the_next_grant_too()
        {
            Prime(REQUEST_FIRST, CLIENT_A, _entityA, CharA);
            _listener.GrantSession(CLIENT_A_RECONNECT, _entityA);
            Prime(REQUEST_SECOND, CLIENT_A_RECONNECT, _entityA, CharA);

            Assert.DoesNotThrow(() => _listener.GrantSession(CLIENT_A, _entityA)); // revert to the ghost

            AssertCooldownsReset(CharA);
            AssertHandledAsNew(REQUEST_SECOND, CLIENT_A, _entityA, CharA);
        }

        [Test]
        public void test_grant_after_a_revert_resets_again_for_the_next_admission()
        {
            _listener.GrantSession(CLIENT_A_RECONNECT, _entityA);
            _listener.GrantSession(CLIENT_A, _entityA); // revert to the ghost
            Prime(REQUEST_FIRST, CLIENT_A, _entityA, CharA);

            _listener.GrantSession(CLIENT_A_RECONNECT, _entityA); // next admission

            AssertCooldownsReset(CharA);
            AssertHandledAsNew(REQUEST_FIRST, CLIENT_A_RECONNECT, _entityA, CharA);
        }

        [Test]
        public void test_grant_session_routes_to_session_started_only()
        {
            var state = new RecordingSessionState();
            var listener = new ConsumableSessionListener(state, _pool);

            listener.GrantSession(CLIENT_A, _entityA);

            CollectionAssert.AreEqual(new[] { CharA }, state.Started);
            Assert.IsEmpty(state.Ended);
        }

        // ---- AC-4 session end ----

        [Test]
        public void test_before_release_drops_the_cooldown_state_and_the_cache()
        {
            Prime(REQUEST_FIRST, CLIENT_A, _entityA, CharA);

            _listener.BeforeRelease(_entityA);

            AssertCooldownsReset(CharA);
            AssertHandledAsNew(REQUEST_FIRST, CLIENT_A, _entityA, CharA);
        }

        [Test]
        public void test_before_release_routes_to_session_ended_only()
        {
            var state = new RecordingSessionState();
            var listener = new ConsumableSessionListener(state, _pool);

            listener.BeforeRelease(_entityA);

            CollectionAssert.AreEqual(new[] { CharA }, state.Ended);
            Assert.IsEmpty(state.Started);
        }

        [Test]
        public void test_before_release_after_the_slot_is_gone_is_a_no_op()
        {
            var state = new RecordingSessionState();
            var listener = new ConsumableSessionListener(state, _pool);
            listener.BeforeRelease(_entityA);
            Assert.IsTrue(_pool.ReleasePlayer(_entityA));

            listener.BeforeRelease(_entityA);
            listener.GrantSession(CLIENT_A, _entityA);

            CollectionAssert.AreEqual(new[] { CharA }, state.Ended, "only the first release reached the state");
            Assert.IsEmpty(state.Started);
        }

        [Test]
        public void test_repeated_before_release_is_harmless()
        {
            Prime(REQUEST_FIRST, CLIENT_A, _entityA, CharA);

            _listener.BeforeRelease(_entityA);
            Assert.DoesNotThrow(() => _listener.BeforeRelease(_entityA));

            AssertCooldownsReset(CharA);
            AssertHandledAsNew(REQUEST_FIRST, CLIENT_A, _entityA, CharA);
        }

        [Test]
        public void test_grant_after_release_starts_clean_for_a_readmission()
        {
            Prime(REQUEST_FIRST, CLIENT_A, _entityA, CharA);
            _listener.BeforeRelease(_entityA);

            _listener.GrantSession(CLIENT_A_RECONNECT, _entityA);

            AssertCooldownsReset(CharA);
            AssertHandledAsNew(REQUEST_FIRST, CLIENT_A_RECONNECT, _entityA, CharA);
        }

        [Test]
        public void test_grant_for_a_character_with_no_prior_state_is_harmless()
        {
            Assert.DoesNotThrow(() => _listener.GrantSession(CLIENT_A, _entityA));

            AssertCooldownsReset(CharA);
            AssertHandledAsNew(REQUEST_FIRST, CLIENT_A, _entityA, CharA);
        }

        // ---- AC-5 others untouched ----

        [Test]
        public void test_other_character_state_is_unchanged_by_grant_reconnect_revert_and_release()
        {
            Prime(REQUEST_FIRST, CLIENT_B, _entityB, CharB);
            double remainingHp = _cooldowns.Remaining(CharB, EffectType.RestoreHP);
            double remainingMp = _cooldowns.Remaining(CharB, EffectType.RestoreMP);
            byte[] cachedBody = Last().Body;
            Prime(REQUEST_FIRST, CLIENT_A, _entityA, CharA);

            _listener.GrantSession(CLIENT_A, _entityA);
            _listener.GrantSession(CLIENT_A_RECONNECT, _entityA);
            _listener.GrantSession(CLIENT_A, _entityA);
            _listener.BeforeRelease(_entityA);

            AssertBUntouched(remainingHp, remainingMp, cachedBody);
        }

        // ---- AC-6 unknown entity, mob, fault ----

        [Test]
        public void test_mob_entity_is_a_no_op_for_grant_and_release()
        {
            var state = new RecordingSessionState();
            var listener = new ConsumableSessionListener(state, _pool);
            Assert.IsTrue(_pool.TryAllocateMob(new ZoneID(ZONE_RAW), out _, out EntityID mob));

            listener.GrantSession(CLIENT_A, mob);
            listener.BeforeRelease(mob);

            Assert.IsEmpty(state.Started);
            Assert.IsEmpty(state.Ended);
        }

        [Test]
        public void test_fault_in_grant_session_is_caught_and_logged()
        {
            var listener = new ConsumableSessionListener(new ThrowingSessionState(), _pool);
            LogAssert.Expect(UnityEngine.LogType.Error, new Regex(@"\[ConsumableSessionListener\] GrantFailed: .*InvalidOperationException"));

            Assert.DoesNotThrow(() => listener.GrantSession(CLIENT_A, _entityA));
        }

        [Test]
        public void test_fault_in_before_release_is_caught_and_logged()
        {
            var listener = new ConsumableSessionListener(new ThrowingSessionState(), _pool);
            LogAssert.Expect(UnityEngine.LogType.Error, new Regex(@"\[ConsumableSessionListener\] ReleaseFailed: .*InvalidOperationException"));

            Assert.DoesNotThrow(() => listener.BeforeRelease(_entityA));
        }

        [Test]
        public void test_unknown_entity_is_a_no_op_for_grant_and_release()
        {
            Prime(REQUEST_FIRST, CLIENT_A, _entityA, CharA);
            Prime(REQUEST_FIRST, CLIENT_B, _entityB, CharB);
            double remainingA = _cooldowns.Remaining(CharA, EffectType.RestoreHP);
            double remainingB = _cooldowns.Remaining(CharB, EffectType.RestoreHP);
            byte[] cachedBody = Last().Body;
            var unknown = new EntityID(UNKNOWN_ENTITY_RAW);

            Assert.DoesNotThrow(() => _listener.GrantSession(CLIENT_A, unknown));
            Assert.DoesNotThrow(() => _listener.BeforeRelease(unknown));

            Assert.AreEqual(remainingA, _cooldowns.Remaining(CharA, EffectType.RestoreHP), REMAINING_TOLERANCE);
            Assert.IsTrue(_cooldowns.IsActive(CharA, EffectType.RestoreMP));
            AssertBUntouched(remainingB, _cooldowns.Remaining(CharB, EffectType.RestoreMP), cachedBody);
        }

        [Test]
        public void test_constructor_rejects_null_arguments()
        {
            Assert.Throws<ArgumentNullException>(() => new ConsumableSessionListener(null, _pool));
            Assert.Throws<ArgumentNullException>(() => new ConsumableSessionListener(_service, null));
        }
    }
}
