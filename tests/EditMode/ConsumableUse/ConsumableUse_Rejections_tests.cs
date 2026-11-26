using System;
using System.Collections.Generic;
using IronGrind.AutoAttackCombat;
using IronGrind.CharacterPersistence;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.HitDetection;
using IronGrind.InventorySystem;
using IronGrind.ItemDatabase;
using IronGrind.Networking;
using IronGrind.ServerLogic.ConsumableUse;
using IronGrind.ServerLogic.NpcShop;
using IronGrind.ServerLogic.ZoneInstancing;
using IronGrind.Tests.EditMode.AutoAttackCombat;
using IronGrind.Tests.EditMode.DeathAndRespawn;
using IronGrind.Tests.EditMode.EquipmentSystem;
using IronGrind.Tests.EditMode.Integration.EnhancementSystem;
using IronGrind.Tests.EditMode.ItemDatabase;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace IronGrind.Tests.EditMode.ConsumableUse
{
    /// <summary>
    /// Consumable Use Story 004: <see cref="ConsumableUseService.HandleUseItem"/> rejection paths and auto-attack
    /// independence (consumable-use-system.md Rule 3 Step 4 and 6b, Rule 4 note, Rule 7, EC-8, EC-14, F-CUS-2;
    /// TR-cus-001, TR-cus-006). Every rejection must consume nothing, call no regen and start no cooldown.
    /// </summary>
    [TestFixture]
    internal sealed class ConsumableUse_Rejections_Tests
    {
        private const uint CLIENT = 3u;
        private const byte MAX_ENHANCEMENT = 10;
        private const int SMALL = 0;
        private const int START_QUANTITY = 3;
        private const uint SCROLL_ID = 60010u;
        private const uint WEAPON_ID = 60011u;
        private const uint ZERO_MAGNITUDE_ID = 60012u;
        private const float ZERO_MAGNITUDE_COOLDOWN = 5f;
        private const float STARTING_RESOURCE = 100f;
        private const double START_TIME = 1000.0;
        private const long RESPAWN_TICK = 500L;
        private const uint ZONE_RAW = 7u;
        private const int MAX_PLAYERS = 4;
        private const int MAX_MOBS = 4;
        private const int MID_CYCLE_TICKS = 3;
        private const float TICK_SECONDS = 0.05f;
        private const uint REQUEST_FIRST = 1u;
        private const uint REQUEST_SECOND = 2u;
        private const uint REQUEST_THIRD = 3u;
        private const byte QUANTITY_ZERO = 0;
        private const byte QUANTITY_TWO = 2;
        private const float NORMAL_MAX = 500f;
        private const float NEGATIVE_MAX = -1f;
        private const int FIRST_SLOT = 0;
        private const int SINGLE = 1;
        private const int STACK_LIMIT = 20;
        private const uint SEQUENCE = 1u;
        private const uint SERVER_TICK = 1u;
        private const uint ACCOUNT_RAW = 1u;
        private const double REMAINING_TOLERANCE = 1e-9;

        private static readonly CharacterID Player = new CharacterID(2001u);
        private static readonly EntityID PlayerEntity = new EntityID(77u);

        private readonly List<ItemDefinition> _definitions = new List<ItemDefinition>();
        private readonly List<ItemDefinition> _hpPotions = new List<ItemDefinition>();
        private readonly List<ItemDefinition> _mpPotions = new List<ItemDefinition>();
        private readonly List<string> _log = new List<string>();

        private FakeItemDatabase _items;
        private InventoryService _inventory;
        private FakeStats _stats;
        private FakePlayerDeathStateReader _death;
        private ManualClock _clock;
        private ConsumableCooldowns _cooldowns;
        private ShopRequestCache _cache;
        private RecordingClientMessageOutbox _outbox;
        private ConsumableUseService _service;

        private sealed class FakeStats : IConsumableStats
        {
            public readonly Dictionary<EntityID, float> Hp = new Dictionary<EntityID, float>();
            public readonly Dictionary<EntityID, float> Mp = new Dictionary<EntityID, float>();
            public float MaxHp = NORMAL_MAX;
            public float MaxMp = NORMAL_MAX;
            public List<string> Log;
            public bool ThrowOnGetMaxMp;
            public bool ThrowOnGetMaxHp;

            public void ApplyRegen(EntityID entityId, float amount)
            {
                Log?.Add("ApplyRegen");
                Hp[entityId] = Math.Min(MaxHp, Hp[entityId] + amount);
            }

            public void ApplyManaRegen(EntityID entityId, float amount)
            {
                Log?.Add("ApplyManaRegen");
                Mp[entityId] = Math.Min(MaxMp, Mp[entityId] + amount);
            }

            public float GetCurrentHP(EntityID entityId) => Hp[entityId];

            public float GetCurrentMP(EntityID entityId) => Mp[entityId];

            public float GetMaxHP(EntityID entityId)
            {
                if (ThrowOnGetMaxHp) throw new InvalidOperationException("max HP read failed (test)");
                return MaxHp;
            }

            public float GetMaxMP(EntityID entityId)
            {
                if (ThrowOnGetMaxMp) throw new InvalidOperationException("max MP read failed (test)");
                return MaxMp;
            }
        }

        private sealed class FakeTicks : IServerTickSource
        {
            public uint ServerTickNumber => 1u;
        }

        private sealed class FakePoolListener : IZoneSlotPoolListener
        {
            public void OnOccupiedPlayerSlotsChanged(int occupied, uint serverTick) { }

            public void OnEntityIDCounterExhausted(uint serverTick) { }
        }

        private sealed class AlwaysValid : IAutoAttackTargetValidity
        {
            public bool IsValidTarget(EntityID target) => true;
        }

        private sealed class FixedAttackSpeed : IAttackSpeedSource
        {
            public float GetAttackSpeedMultiplier(EntityID entity) => 1.0f;
        }

        [SetUp]
        public void SetUp()
        {
            _log.Clear();
            _items = new FakeItemDatabase();
            foreach (ItemDefinition definition in MvpItemRecordData.BuildAll())
            {
                _definitions.Add(definition);
                _items.Add(definition);
                ConsumableData data = definition.ConsumableData;
                if (data == null) continue;
                if (data.EffectType == EffectType.RestoreHP) _hpPotions.Add(definition);
                else if (data.EffectType == EffectType.RestoreMP) _mpPotions.Add(definition);
            }

            Assert.AreEqual(3, _hpPotions.Count);
            Assert.AreEqual(3, _mpPotions.Count);

            _inventory = new InventoryService(_items, () => 0u, MAX_ENHANCEMENT);
            _inventory.RegisterCharacter(Player);
            _inventory.OnInventoryChanged += args => _log.Add("ConsumeItem");

            _clock = new ManualClock { Now = START_TIME };
            _cooldowns = new ConsumableCooldowns(() => _clock.Now);
            _stats = new FakeStats { Log = _log };
            _stats.Hp[PlayerEntity] = STARTING_RESOURCE;
            _stats.Mp[PlayerEntity] = STARTING_RESOURCE;
            _death = new FakePlayerDeathStateReader();
            _cache = new ShopRequestCache(() => _clock.Now);
            _outbox = new RecordingClientMessageOutbox();
            _service = new ConsumableUseService(_inventory, _stats, _items, _death, _cooldowns, _cache, _outbox);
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
            _mpPotions.Clear();
            LogAssert.NoUnexpectedReceived();
        }

        // ---- helpers ----

        private static InventorySnapshotEntry Entry(int slot, ItemDefinition item, int quantity) =>
            new InventorySnapshotEntry((byte)slot, item.ItemId.RawValue, quantity);

        private void Load(params InventorySnapshotEntry[] entries)
        {
            Assert.IsTrue(_inventory.ImportSnapshot(Player, new InventorySnapshot(entries)));
            _log.Clear();
        }

        private ItemDefinition AddRecord(ItemDefinition record)
        {
            _definitions.Add(record);
            _items.Add(record);
            return record;
        }

        private void Use(uint requestId, ItemDefinition item, byte quantity = 1, EntityID? sender = null)
        {
            Span<byte> body = stackalloc byte[UseItemRequest.BodySize];
            new UseItemRequest(requestId, item.ItemId.RawValue, quantity).Write(body);
            var context = new InboundRequestContext(CLIENT, sender ?? PlayerEntity, Player,
                UseItemRequest.MessageTypeId, SEQUENCE, SERVER_TICK, false);
            _service.HandleUseItem(context, body);
        }

        private int Total(ItemDefinition item)
        {
            int total = 0;
            for (int i = 0; i < InventoryConstants.INVENTORY_SLOT_COUNT; i++)
            {
                InventorySlot slot = _inventory.GetSlot(Player, i);
                if (slot.ItemId == item.ItemId) total += slot.Quantity;
            }

            return total;
        }

        private RecordedClientMessage Last() => _outbox.Messages[_outbox.Messages.Count - 1];

        private static UseItemRejected ReadRejected(RecordedClientMessage message)
        {
            Assert.AreEqual(UseItemRejected.MessageTypeId, message.MessageTypeId, "a UseItemRejected");
            Assert.IsTrue(UseItemRejected.TryRead(message.Body, out UseItemRejected rejected));
            return rejected;
        }

        /// <summary>The shared rejection contract: reason sent, nothing consumed or restored, no cooldown started.</summary>
        private void AssertRejected(UseItemRejectedReason reason, uint requestId, ItemDefinition item, int expectedTotal)
        {
            UseItemRejected rejected = ReadRejected(Last());
            Assert.AreEqual(reason, rejected.Reason);
            Assert.AreEqual(requestId, rejected.RequestId);
            Assert.AreEqual(expectedTotal, Total(item), "inventory count unchanged");
            Assert.IsEmpty(_log, "no ConsumeItem, no regen call");
            Assert.AreEqual(STARTING_RESOURCE, _stats.Hp[PlayerEntity], "HP unchanged");
            Assert.AreEqual(STARTING_RESOURCE, _stats.Mp[PlayerEntity], "MP unchanged");
        }

        private void AssertNoCooldowns()
        {
            Assert.IsFalse(_cooldowns.IsActive(Player, EffectType.RestoreHP), "HP cooldown not started");
            Assert.IsFalse(_cooldowns.IsActive(Player, EffectType.RestoreMP), "MP cooldown not started");
        }

        // ---- AC-1 dead / respawning ----

        [Test]
        public void test_dead_character_with_item_and_no_cooldown_is_rejected_character_dead()
        {
            ItemDefinition potion = _hpPotions[SMALL];
            Load(Entry(FIRST_SLOT, potion, START_QUANTITY));
            _death.SetDead(PlayerEntity);

            Use(REQUEST_FIRST, potion);

            AssertRejected(UseItemRejectedReason.CharacterDead, REQUEST_FIRST, potion, START_QUANTITY);
            AssertNoCooldowns();
        }

        [Test]
        public void test_respawning_character_is_rejected_character_dead()
        {
            ItemDefinition potion = _hpPotions[SMALL];
            Load(Entry(FIRST_SLOT, potion, START_QUANTITY));
            _death.SetDead(PlayerEntity, RESPAWN_TICK);

            Use(REQUEST_FIRST, potion);

            AssertRejected(UseItemRejectedReason.CharacterDead, REQUEST_FIRST, potion, START_QUANTITY);
            AssertNoCooldowns();
        }

        [Test]
        public void test_dead_character_without_item_and_with_cooldown_active_is_still_character_dead()
        {
            ItemDefinition potion = _hpPotions[SMALL];
            Load();
            _cooldowns.Start(Player, EffectType.RestoreHP, potion.ConsumableData.CooldownSeconds);
            _death.SetDead(PlayerEntity);

            Use(REQUEST_FIRST, potion);

            AssertRejected(UseItemRejectedReason.CharacterDead, REQUEST_FIRST, potion, 0);
            Assert.IsTrue(_cooldowns.IsActive(Player, EffectType.RestoreHP), "the pre-existing cooldown is untouched");
        }

        // ---- AC-2 no item ----

        [Test]
        public void test_empty_bag_is_rejected_no_item()
        {
            ItemDefinition potion = _hpPotions[SMALL];
            Load();

            Use(REQUEST_FIRST, potion);

            AssertRejected(UseItemRejectedReason.RejectedNoItem, REQUEST_FIRST, potion, 0);
            AssertNoCooldowns();
        }

        // ---- AC-3 cooldown ----

        [Test]
        public void test_active_hp_cooldown_is_rejected_on_cooldown_and_inventory_is_unchanged()
        {
            ItemDefinition potion = _hpPotions[SMALL];
            Load(Entry(FIRST_SLOT, potion, START_QUANTITY));
            _cooldowns.Start(Player, EffectType.RestoreHP, potion.ConsumableData.CooldownSeconds);
            double remaining = _cooldowns.Remaining(Player, EffectType.RestoreHP);

            Use(REQUEST_FIRST, potion);

            AssertRejected(UseItemRejectedReason.RejectedOnCooldown, REQUEST_FIRST, potion, START_QUANTITY);
            Assert.AreEqual(remaining, _cooldowns.Remaining(Player, EffectType.RestoreHP), REMAINING_TOLERANCE, "not restarted");
            Assert.IsFalse(_cooldowns.IsActive(Player, EffectType.RestoreMP));
        }

        // ---- AC-4 invalid item ----

        [Test]
        public void test_scroll_without_consumable_data_is_rejected_invalid_item_and_stays_in_the_bag()
        {
            ItemDefinition scroll = AddRecord(ItemDefinitionBuilder.Build(SCROLL_ID, "Enhancement Scroll",
                ItemCategory.Consumable, stackLimit: STACK_LIMIT, consumableData: null));
            Load(Entry(FIRST_SLOT, scroll, START_QUANTITY));

            Use(REQUEST_FIRST, scroll);

            AssertRejected(UseItemRejectedReason.RejectedInvalidItem, REQUEST_FIRST, scroll, START_QUANTITY);
            AssertNoCooldowns();
        }

        [Test]
        public void test_weapon_record_is_rejected_invalid_item_and_stays_in_the_bag()
        {
            ItemDefinition weapon = AddRecord(ItemDefinitionBuilder.Build(WEAPON_ID, "Test Sword",
                ItemCategory.Equipment, stackLimit: SINGLE, consumableData: null));
            Load(Entry(FIRST_SLOT, weapon, SINGLE));

            Use(REQUEST_FIRST, weapon);

            AssertRejected(UseItemRejectedReason.RejectedInvalidItem, REQUEST_FIRST, weapon, SINGLE);
            AssertNoCooldowns();
        }

        [Test]
        public void test_zero_magnitude_record_is_rejected_invalid_item_and_stays_in_the_bag()
        {
            ItemDefinition bad = AddRecord(ItemDefinitionBuilder.Build(ZERO_MAGNITUDE_ID, "Empty Potion",
                ItemCategory.Consumable, stackLimit: STACK_LIMIT,
                consumableData: ConsumableData.CreateForTesting(EffectType.RestoreHP, 0f, ZERO_MAGNITUDE_COOLDOWN)));
            Load(Entry(FIRST_SLOT, bad, START_QUANTITY));

            Use(REQUEST_FIRST, bad);

            AssertRejected(UseItemRejectedReason.RejectedInvalidItem, REQUEST_FIRST, bad, START_QUANTITY);
            AssertNoCooldowns();
        }

        // ---- AC-5 no pool ----

        [Test]
        public void test_max_mp_zero_with_mp_potion_is_rejected_invalid_target()
        {
            ItemDefinition potion = _mpPotions[SMALL];
            Load(Entry(FIRST_SLOT, potion, START_QUANTITY));
            _stats.MaxMp = 0f;

            Use(REQUEST_FIRST, potion);

            AssertRejected(UseItemRejectedReason.RejectedInvalidTarget, REQUEST_FIRST, potion, START_QUANTITY);
            AssertNoCooldowns();
        }

        [Test]
        public void test_max_hp_zero_with_hp_potion_is_rejected_invalid_target()
        {
            ItemDefinition potion = _hpPotions[SMALL];
            Load(Entry(FIRST_SLOT, potion, START_QUANTITY));
            _stats.MaxHp = 0f;

            Use(REQUEST_FIRST, potion);

            AssertRejected(UseItemRejectedReason.RejectedInvalidTarget, REQUEST_FIRST, potion, START_QUANTITY);
            AssertNoCooldowns();
        }

        [Test]
        public void test_max_mp_zero_does_not_block_an_hp_potion()
        {
            ItemDefinition potion = _hpPotions[SMALL];
            Load(Entry(FIRST_SLOT, potion, START_QUANTITY));
            _stats.MaxMp = 0f;

            Use(REQUEST_FIRST, potion);

            Assert.AreEqual(UseItemResult.MessageTypeId, Last().MessageTypeId, "accepted");
            Assert.AreEqual(START_QUANTITY - 1, Total(potion));
        }

        // ---- AC-6 quantity ----

        [TestCase(QUANTITY_ZERO)]
        [TestCase(QUANTITY_TWO)]
        public void test_quantity_other_than_one_is_rejected_server_error_and_nothing_is_consumed(byte quantity)
        {
            ItemDefinition potion = _hpPotions[SMALL];
            Load(Entry(FIRST_SLOT, potion, START_QUANTITY));

            Use(REQUEST_FIRST, potion, quantity);

            AssertRejected(UseItemRejectedReason.ServerError, REQUEST_FIRST, potion, START_QUANTITY);
            AssertNoCooldowns();
        }

        // ---- AC-7 auto-attack independence ----

        [Test]
        public void test_accepted_and_rejected_use_leave_the_auto_attack_state_untouched()
        {
            var pool = new ZoneSlotPool(new ZoneID(ZONE_RAW), new FakeTicks(), new FakePoolListener(), MAX_PLAYERS,
                MAX_MOBS);
            Assert.IsTrue(pool.TryAllocatePlayer(new ZoneID(ZONE_RAW), Player, new AccountID(ACCOUNT_RAW), CLIENT, out _,
                out EntityID attacker));
            var combat = new AutoAttackCombatSystem(
                pool, new AlwaysValid(), new FixedAttackSpeed(), new FakeZoneState(),
                new HitDetector(HitDetectionConfig.Default), new FakeHitEmitter(), new FakeStatSource(),
                new FakeDamageCalc(), new FakeDamageApplier(), new FakeXpAward(), new FakeExperienceSink(),
                new FakeMobTypeSource(), default(ZoneID), new FakeFaceOutput());
            var mob = new EntityID(AutoAttackTestFakes.MOB_A_RAW);
            combat.SetAutoAttack(attacker, true);
            combat.SetTarget(attacker, mob);
            uint tick = 0u;
            for (int i = 0; i < MID_CYCLE_TICKS; i++) combat.Run(tick++, TICK_SECONDS);

            AutoAttackState stateBefore = combat.GetState(attacker);
            EntityID targetBefore = combat.GetTarget(attacker);
            int timerBefore = combat.GetActionTimer(attacker);
            int cycleBefore = combat.GetCycleTicks(attacker);
            Assert.AreEqual(AutoAttackState.CombatActive, stateBefore, "auto-attack is on");
            Assert.AreEqual(MID_CYCLE_TICKS, timerBefore, "mid-cycle");

            _stats.Hp[attacker] = STARTING_RESOURCE;
            _stats.Mp[attacker] = STARTING_RESOURCE;
            ItemDefinition potion = _hpPotions[SMALL];
            Load(Entry(FIRST_SLOT, potion, START_QUANTITY));
            Use(REQUEST_FIRST, potion, sender: attacker); // accepted
            Assert.AreEqual(UseItemResult.MessageTypeId, Last().MessageTypeId, "the first use is accepted");
            Assert.AreEqual(START_QUANTITY - 1, Total(potion), "the accepted use consumed one unit for this player");
            Use(REQUEST_SECOND, potion, sender: attacker); // rejected: cooldown
            Assert.AreEqual(UseItemRejectedReason.RejectedOnCooldown, ReadRejected(Last()).Reason);

            Assert.AreEqual(stateBefore, combat.GetState(attacker));
            Assert.AreEqual(targetBefore, combat.GetTarget(attacker));
            Assert.AreEqual(timerBefore, combat.GetActionTimer(attacker));
            Assert.AreEqual(cycleBefore, combat.GetCycleTicks(attacker));

            combat.Run(tick, TICK_SECONDS);

            Assert.AreEqual(timerBefore + 1, combat.GetActionTimer(attacker), "the schedule advances by one tick");
        }

        // ---- AC-8a fault during the checks ----

        [Test]
        public void test_exception_during_the_max_mp_read_abandons_the_request_and_a_retry_runs_again()
        {
            ItemDefinition potion = _mpPotions[SMALL];
            Load(Entry(FIRST_SLOT, potion, START_QUANTITY));
            _stats.ThrowOnGetMaxMp = true;

            Assert.Throws<InvalidOperationException>(() => Use(REQUEST_THIRD, potion));

            Assert.AreEqual(0, _outbox.Messages.Count, "no reply is sent");
            Assert.AreEqual(START_QUANTITY, Total(potion), "nothing consumed");
            Assert.IsEmpty(_log, "no ConsumeItem, no regen call");
            Assert.IsFalse(_cooldowns.IsActive(Player, EffectType.RestoreMP), "no cooldown started");

            _stats.ThrowOnGetMaxMp = false;
            _stats.MaxMp = 0f;
            Use(REQUEST_THIRD, potion);

            Assert.AreEqual(1, _outbox.Messages.Count);
            AssertRejected(UseItemRejectedReason.RejectedInvalidTarget, REQUEST_THIRD, potion, START_QUANTITY);
            AssertNoCooldowns();
        }

        // ---- Step 4(e) boundaries, order and replay (code review 2026-11-26) ----

        [TestCase(true, float.NaN)]
        [TestCase(true, NEGATIVE_MAX)]
        [TestCase(false, float.NaN)]
        [TestCase(false, NEGATIVE_MAX)]
        public void test_max_not_above_zero_is_rejected_invalid_target(bool restoresHp, float max)
        {
            ItemDefinition potion = restoresHp ? _hpPotions[SMALL] : _mpPotions[SMALL];
            Load(Entry(FIRST_SLOT, potion, START_QUANTITY));
            if (restoresHp) _stats.MaxHp = max;
            else _stats.MaxMp = max;

            Use(REQUEST_FIRST, potion);

            AssertRejected(UseItemRejectedReason.RejectedInvalidTarget, REQUEST_FIRST, potion, START_QUANTITY);
            AssertNoCooldowns();
        }

        [Test]
        public void test_active_cooldown_wins_over_max_zero_rejected_on_cooldown()
        {
            ItemDefinition potion = _mpPotions[SMALL];
            Load(Entry(FIRST_SLOT, potion, START_QUANTITY));
            _cooldowns.Start(Player, EffectType.RestoreMP, potion.ConsumableData.CooldownSeconds);
            double remaining = _cooldowns.Remaining(Player, EffectType.RestoreMP);
            _stats.MaxMp = 0f;

            Use(REQUEST_FIRST, potion);

            AssertRejected(UseItemRejectedReason.RejectedOnCooldown, REQUEST_FIRST, potion, START_QUANTITY);
            Assert.AreEqual(remaining, _cooldowns.Remaining(Player, EffectType.RestoreMP), REMAINING_TOLERANCE,
                "not restarted");
        }

        [Test]
        public void test_invalid_record_wins_over_max_zero_rejected_invalid_item()
        {
            ItemDefinition bad = AddRecord(ItemDefinitionBuilder.Build(ZERO_MAGNITUDE_ID, "Empty Potion",
                ItemCategory.Consumable, stackLimit: STACK_LIMIT,
                consumableData: ConsumableData.CreateForTesting(EffectType.RestoreHP, 0f, ZERO_MAGNITUDE_COOLDOWN)));
            Load(Entry(FIRST_SLOT, bad, START_QUANTITY));
            _stats.MaxHp = 0f;

            Use(REQUEST_FIRST, bad);

            AssertRejected(UseItemRejectedReason.RejectedInvalidItem, REQUEST_FIRST, bad, START_QUANTITY);
            AssertNoCooldowns();
        }

        [Test]
        public void test_invalid_target_rejection_is_cached_and_a_repeat_replays_it()
        {
            ItemDefinition potion = _mpPotions[SMALL];
            Load(Entry(FIRST_SLOT, potion, START_QUANTITY));
            _stats.MaxMp = 0f;
            Use(REQUEST_FIRST, potion);
            byte[] original = Last().Body;

            _stats.MaxMp = NORMAL_MAX; // the repeat would now pass every check if it ran again
            Use(REQUEST_FIRST, potion);

            Assert.AreEqual(2, _outbox.Messages.Count);
            CollectionAssert.AreEqual(original, Last().Body, "the cached rejection is replayed");
            AssertRejected(UseItemRejectedReason.RejectedInvalidTarget, REQUEST_FIRST, potion, START_QUANTITY);
            AssertNoCooldowns();
        }

        [Test]
        public void test_exception_during_the_max_hp_read_abandons_the_request_and_a_retry_runs_again()
        {
            ItemDefinition potion = _hpPotions[SMALL];
            Load(Entry(FIRST_SLOT, potion, START_QUANTITY));
            _stats.ThrowOnGetMaxHp = true;

            Assert.Throws<InvalidOperationException>(() => Use(REQUEST_THIRD, potion));

            Assert.AreEqual(0, _outbox.Messages.Count, "no reply is sent");
            Assert.AreEqual(START_QUANTITY, Total(potion), "nothing consumed");
            Assert.IsEmpty(_log, "no ConsumeItem, no regen call");
            Assert.IsFalse(_cooldowns.IsActive(Player, EffectType.RestoreHP), "no cooldown started");

            _stats.ThrowOnGetMaxHp = false;
            _stats.MaxHp = 0f;
            Use(REQUEST_THIRD, potion);

            Assert.AreEqual(1, _outbox.Messages.Count);
            AssertRejected(UseItemRejectedReason.RejectedInvalidTarget, REQUEST_THIRD, potion, START_QUANTITY);
            AssertNoCooldowns();
        }
    }
}
