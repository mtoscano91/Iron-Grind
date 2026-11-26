using System;
using System.Collections.Generic;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.InventorySystem;
using IronGrind.ItemDatabase;
using IronGrind.Networking;
using IronGrind.ServerLogic.ConsumableUse;
using IronGrind.ServerLogic.NpcShop;
using IronGrind.Tests.EditMode.DeathAndRespawn;
using IronGrind.Tests.EditMode.EquipmentSystem;
using IronGrind.Tests.EditMode.Integration.EnhancementSystem;
using IronGrind.Tests.EditMode.ItemDatabase;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace IronGrind.Tests.EditMode.ConsumableUse
{
    /// <summary>
    /// Consumable Use Story 003: <see cref="ConsumableUseService.HandleUseItem"/> happy path, shared cooldown, dedup
    /// and rate limit (consumable-use-system.md Rule 3 Steps 3-6, Rule 6, F-CUS-1/2, EC-6/7/11; TR-cus-002,
    /// TR-cus-004). Runs over the real <see cref="InventoryService"/>, <see cref="ConsumableCooldowns"/> and
    /// <see cref="ShopRequestCache"/> with the real potion records.
    /// </summary>
    [TestFixture]
    internal sealed class ConsumableUse_Use_Tests
    {
        private const uint CLIENT = 3u;
        private const byte MAX_ENHANCEMENT = 10;
        private const int SMALL = 0;
        private const int MEDIUM = 1;
        private const int LARGE = 2;
        private const uint BAD_POTION_ID = 60001u;

        private static readonly CharacterID Player = new CharacterID(2001u);
        private static readonly EntityID PlayerEntity = new EntityID(77u);

        private readonly List<ItemDefinition> _definitions = new List<ItemDefinition>();
        private readonly List<ItemDefinition> _hpPotions = new List<ItemDefinition>();
        private readonly List<ItemDefinition> _mpPotions = new List<ItemDefinition>();
        private readonly List<string> _log = new List<string>();
        private readonly List<SlotChange> _changes = new List<SlotChange>();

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
            public float MaxHp = 500f;
            public float MaxMp = 500f;
            public List<string> Log;
            public Func<bool> CooldownProbe;
            public readonly List<bool> CooldownActiveAtRegen = new List<bool>();
            public bool ThrowOnRegen;

            public void ApplyRegen(EntityID entityId, float amount)
            {
                Log?.Add("ApplyRegen");
                if (ThrowOnRegen) throw new InvalidOperationException("regen failed (test)");
                CooldownActiveAtRegen.Add(CooldownProbe != null && CooldownProbe());
                Hp[entityId] = Mathf.Min(MaxHp, Hp[entityId] + amount);
            }

            public void ApplyManaRegen(EntityID entityId, float amount)
            {
                Log?.Add("ApplyManaRegen");
                CooldownActiveAtRegen.Add(CooldownProbe != null && CooldownProbe());
                Mp[entityId] = Mathf.Min(MaxMp, Mp[entityId] + amount);
            }

            public float GetCurrentHP(EntityID entityId) => Hp[entityId];

            public float GetCurrentMP(EntityID entityId) => Mp[entityId];

            public float GetMaxHP(EntityID entityId) => MaxHp;

            public float GetMaxMP(EntityID entityId) => MaxMp;
        }

        private sealed class NullOutbox : IClientMessageOutbox
        {
            public void Enqueue(uint clientId, ushort messageTypeId, ReadOnlySpan<byte> body, bool isCapExempt)
            {
            }
        }

        [SetUp]
        public void SetUp()
        {
            _log.Clear();
            _changes.Clear();
            // Pre-sized so the handlers' Adds never grow the lists inside the zero-allocation window.
            if (_log.Capacity < 32) _log.Capacity = 32;
            if (_changes.Capacity < 32) _changes.Capacity = 32;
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
            _inventory.OnInventoryChanged += args =>
            {
                _log.Add("ConsumeItem");
                foreach (SlotChange change in args) _changes.Add(change);
            };

            _clock = new ManualClock { Now = 1000.0 };
            _cooldowns = new ConsumableCooldowns(() => _clock.Now);
            _stats = new FakeStats { Log = _log };
            _stats.CooldownProbe = () => _cooldowns.IsActive(Player, EffectType.RestoreHP)
                || _cooldowns.IsActive(Player, EffectType.RestoreMP);
            _stats.Hp[PlayerEntity] = 100f;
            _stats.Mp[PlayerEntity] = 100f;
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
        }

        private void Use(uint requestId, ItemDefinition item, byte quantity = 1)
        {
            Span<byte> body = stackalloc byte[UseItemRequest.BodySize];
            new UseItemRequest(requestId, item.ItemId.RawValue, quantity).Write(body);
            var context = new InboundRequestContext(CLIENT, PlayerEntity, Player, UseItemRequest.MessageTypeId, 1u, 1u, false);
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

        private static UseItemResult ReadResult(RecordedClientMessage message)
        {
            Assert.AreEqual(UseItemResult.MessageTypeId, message.MessageTypeId, "a UseItemResult");
            Assert.IsTrue(UseItemResult.TryRead(message.Body, out UseItemResult result));
            return result;
        }

        private static UseItemRejected ReadRejected(RecordedClientMessage message)
        {
            Assert.AreEqual(UseItemRejected.MessageTypeId, message.MessageTypeId, "a UseItemRejected");
            Assert.IsTrue(UseItemRejected.TryRead(message.Body, out UseItemRejected rejected));
            return rejected;
        }

        // ---- AC-1 execution ----

        [Test]
        public void test_use_item_hp_potion_consumes_then_regens_then_starts_cooldown_and_replies()
        {
            ItemDefinition potion = _hpPotions[SMALL];
            ConsumableData data = potion.ConsumableData;
            Load(Entry(0, potion, 5));

            Use(1u, potion);

            CollectionAssert.AreEqual(new[] { "ConsumeItem", "ApplyRegen" }, _log);
            Assert.AreEqual(new List<bool> { false }, _stats.CooldownActiveAtRegen, "cooldown starts after the regen");
            Assert.IsTrue(_cooldowns.IsActive(Player, EffectType.RestoreHP));
            Assert.AreEqual((double)data.CooldownSeconds, _cooldowns.Remaining(Player, EffectType.RestoreHP), 1e-9);
            Assert.IsFalse(_cooldowns.IsActive(Player, EffectType.RestoreMP));
            Assert.AreEqual(1, _outbox.Messages.Count);
            Assert.AreEqual(CLIENT, Last().ClientId);
            Assert.IsTrue(Last().IsCapExempt);
            UseItemResult result = ReadResult(Last());
            Assert.AreEqual(1u, result.RequestId);
            Assert.AreEqual(potion.ItemId.RawValue, result.ItemId);
            Assert.AreEqual(Mathf.FloorToInt(100f + data.EffectMagnitude), result.NewResourceValue);
            Assert.AreEqual(4, result.NewInventoryQuantity);
            Assert.AreEqual(100f, _stats.Mp[PlayerEntity], "MP unchanged");
        }

        [Test]
        public void test_use_item_mp_potion_uses_mana_regen_and_starts_only_the_mp_cooldown()
        {
            ItemDefinition potion = _mpPotions[SMALL];
            ConsumableData data = potion.ConsumableData;
            Load(Entry(0, potion, 5));

            Use(1u, potion);

            CollectionAssert.AreEqual(new[] { "ConsumeItem", "ApplyManaRegen" }, _log);
            Assert.AreEqual(new List<bool> { false }, _stats.CooldownActiveAtRegen);
            Assert.AreEqual((double)data.CooldownSeconds, _cooldowns.Remaining(Player, EffectType.RestoreMP), 1e-9);
            Assert.IsFalse(_cooldowns.IsActive(Player, EffectType.RestoreHP));
            UseItemResult result = ReadResult(Last());
            Assert.AreEqual(Mathf.FloorToInt(100f + data.EffectMagnitude), result.NewResourceValue);
            Assert.AreEqual(4, result.NewInventoryQuantity);
            Assert.AreEqual(100f, _stats.Hp[PlayerEntity], "HP unchanged");
        }

        // ---- AC-2 clamp ----

        [TestCase(true, 450f, 500f, SMALL, 500)]
        [TestCase(true, 310f, 770f, MEDIUM, 530)]
        [TestCase(false, 200f, 1430f, LARGE, 700)]
        public void test_use_item_worked_examples_clamp_to_max_and_decrement_by_one(
            bool hp, float current, float max, int size, int expected)
        {
            ItemDefinition potion = hp ? _hpPotions[size] : _mpPotions[size];
            Load(Entry(0, potion, 3));
            if (hp)
            {
                _stats.Hp[PlayerEntity] = current;
                _stats.MaxHp = max;
            }
            else
            {
                _stats.Mp[PlayerEntity] = current;
                _stats.MaxMp = max;
            }

            Use(1u, potion);

            UseItemResult result = ReadResult(Last());
            Assert.AreEqual(expected, result.NewResourceValue);
            Assert.AreEqual(2, result.NewInventoryQuantity);
        }

        // ---- AC-3 FIFO ----

        [Test]
        public void test_use_item_two_stacks_decrement_lowest_slot_and_report_total()
        {
            ItemDefinition potion = _hpPotions[SMALL];
            Load(Entry(3, potion, 2), Entry(7, potion, 5));

            Use(1u, potion);

            Assert.AreEqual(1, _inventory.GetSlot(Player, 3).Quantity);
            Assert.AreEqual(5, _inventory.GetSlot(Player, 7).Quantity);
            Assert.AreEqual(6, ReadResult(Last()).NewInventoryQuantity);
        }

        // ---- AC-4 shared cooldown ----

        [Test]
        public void test_use_item_second_hp_request_during_cooldown_is_rejected_and_mp_is_accepted()
        {
            ItemDefinition medium = _hpPotions[MEDIUM];
            ItemDefinition small = _hpPotions[SMALL];
            ItemDefinition mp = _mpPotions[SMALL];
            Load(Entry(0, medium, 2), Entry(1, small, 4), Entry(2, mp, 4));

            Use(1u, medium);
            double mediumCooldown = medium.ConsumableData.CooldownSeconds;
            Assert.AreEqual(mediumCooldown, _cooldowns.Remaining(Player, EffectType.RestoreHP), 1e-9);
            float hpAfterMedium = _stats.Hp[PlayerEntity];
            _log.Clear();

            Use(2u, small);

            Assert.AreEqual(UseItemRejectedReason.RejectedOnCooldown, ReadRejected(Last()).Reason);
            Assert.AreEqual(2u, ReadRejected(Last()).RequestId);
            Assert.AreEqual(4, Total(small), "nothing consumed");
            Assert.IsEmpty(_log, "no consume, no regen");
            Assert.AreEqual(hpAfterMedium, _stats.Hp[PlayerEntity], "HP unchanged");
            Assert.AreEqual(mediumCooldown, _cooldowns.Remaining(Player, EffectType.RestoreHP), 1e-9,
                "the rejection did not restart the cooldown");
            Assert.AreEqual(2, _outbox.Messages.Count);

            Use(3u, mp);

            UseItemResult mpResult = ReadResult(Last());
            Assert.AreEqual(3, mpResult.NewInventoryQuantity);
            Assert.AreEqual(Mathf.FloorToInt(100f + mp.ConsumableData.EffectMagnitude), mpResult.NewResourceValue);
            Assert.AreEqual((double)mp.ConsumableData.CooldownSeconds,
                _cooldowns.Remaining(Player, EffectType.RestoreMP), 1e-9);
        }

        // ---- AC-5 dedup ----

        [Test]
        public void test_use_item_duplicate_request_replays_identical_bytes_and_changes_nothing()
        {
            ItemDefinition potion = _hpPotions[SMALL];
            Load(Entry(0, potion, 5));

            double cooldown = potion.ConsumableData.CooldownSeconds;

            Use(9u, potion);
            float hpAfterFirst = _stats.Hp[PlayerEntity];
            _clock.Advance(1.0); // a duplicate that restarted the cooldown would show the full duration again
            Use(9u, potion);

            Assert.AreEqual(2, _outbox.Messages.Count);
            CollectionAssert.AreEqual(_outbox.Messages[0].Body, _outbox.Messages[1].Body);
            Assert.AreEqual(_outbox.Messages[0].MessageTypeId, _outbox.Messages[1].MessageTypeId);
            Assert.AreEqual(4, Total(potion), "consumed once");
            CollectionAssert.AreEqual(new[] { "ConsumeItem", "ApplyRegen" }, _log);
            Assert.AreEqual(hpAfterFirst, _stats.Hp[PlayerEntity], "regen applied once");
            Assert.AreEqual(cooldown - 1.0, _cooldowns.Remaining(Player, EffectType.RestoreHP), 1e-9,
                "cooldown not restarted");
        }

        [Test]
        public void test_use_item_rejection_is_cached_and_replayed_after_the_cooldown_ends()
        {
            ItemDefinition potion = _hpPotions[SMALL];
            Load(Entry(0, potion, 5));
            Use(1u, potion);
            Use(2u, potion);
            Assert.AreEqual(UseItemRejectedReason.RejectedOnCooldown, ReadRejected(Last()).Reason);
            byte[] original = Last().Body;

            _clock.Advance(potion.ConsumableData.CooldownSeconds + 1.0);
            Use(2u, potion);

            Assert.AreEqual(UseItemRejectedReason.RejectedOnCooldown, ReadRejected(Last()).Reason, "cached rejection");
            CollectionAssert.AreEqual(original, Last().Body, "replayed byte for byte");
            Assert.AreEqual(4, Total(potion));
        }

        [Test]
        public void test_use_item_buy_request_key_with_the_same_request_id_is_not_a_hit()
        {
            ItemDefinition potion = _hpPotions[SMALL];
            Load(Entry(0, potion, 5));
            Use(5u, potion);

            ShopRequestBeginResult begin = _cache.TryBegin(Player, BuyRequest.MessageTypeId, 5u,
                out ShopRequestTicket ticket, out ShopCachedReply _);

            Assert.AreEqual(ShopRequestBeginResult.New, begin);
            _cache.Abandon(in ticket);

            // The service keyed the entry on (Player, UseItemRequest type, 5): that key is a hit ...
            Assert.AreEqual(ShopRequestBeginResult.Hit, _cache.TryBegin(Player, UseItemRequest.MessageTypeId, 5u,
                out ShopRequestTicket _, out ShopCachedReply _));

            // ... and another character's same type and id is not (charId is part of the key).
            ShopRequestBeginResult other = _cache.TryBegin(new CharacterID(2002u), UseItemRequest.MessageTypeId, 5u,
                out ShopRequestTicket otherTicket, out ShopCachedReply _);
            Assert.AreEqual(ShopRequestBeginResult.New, other);
            _cache.Abandon(in otherTicket);
        }

        // ---- AC-6 rate limit ----

        [Test]
        public void test_use_item_eleventh_new_request_in_one_second_is_rate_limited_and_not_cached()
        {
            ItemDefinition potion = _hpPotions[SMALL];
            Load(Entry(0, potion, 5));

            for (uint id = 1u; id <= 10u; id++) Use(id, potion);
            Assert.AreEqual(10, _outbox.Messages.Count);
            Assert.AreEqual(4, Total(potion));
            // Requests 1..10 all pass the limit: 1 executes, 2..10 reach the cooldown check.
            Assert.AreEqual(1u, ReadResult(_outbox.Messages[0]).RequestId);
            for (int i = 1; i < 10; i++)
            {
                Assert.AreEqual(UseItemRejectedReason.RejectedOnCooldown, ReadRejected(_outbox.Messages[i]).Reason,
                    $"request {i + 1} is not rate limited");
            }

            float hpBefore = _stats.Hp[PlayerEntity];
            double remainingBefore = _cooldowns.Remaining(Player, EffectType.RestoreHP);
            _log.Clear();

            Use(11u, potion);

            Assert.AreEqual(11, _outbox.Messages.Count);
            UseItemRejected rejected = ReadRejected(Last());
            Assert.AreEqual(UseItemRejectedReason.RejectedRateLimited, rejected.Reason);
            Assert.AreEqual(11u, rejected.RequestId);
            Assert.IsEmpty(_log, "nothing executed");
            Assert.AreEqual(4, Total(potion));
            Assert.AreEqual(hpBefore, _stats.Hp[PlayerEntity]);
            Assert.AreEqual(remainingBefore, _cooldowns.Remaining(Player, EffectType.RestoreHP), 1e-9);

            // Not cached: after the window the same id runs as a new request (here: the cooldown rejects it).
            _clock.Advance(1.5);
            Use(11u, potion);
            Assert.AreEqual(UseItemRejectedReason.RejectedOnCooldown, ReadRejected(Last()).Reason);
        }

        // ---- AC-7 last unit ----

        [Test]
        public void test_use_item_last_unit_reports_zero_and_the_inventory_emits_the_slot_change()
        {
            ItemDefinition potion = _hpPotions[SMALL];
            Load(Entry(4, potion, 1));

            Use(1u, potion);

            Assert.AreEqual(0, ReadResult(Last()).NewInventoryQuantity);
            Assert.IsTrue(_inventory.GetSlot(Player, 4).IsEmpty);
            Assert.AreEqual(1, _changes.Count);
            Assert.AreEqual(4, _changes[0].SlotIndex);
            Assert.AreEqual(0, _changes[0].Quantity);
            Assert.AreEqual(1, _outbox.Messages.Count, "the service sends no slot update of its own");
        }

        // ---- other rejections the order depends on ----

        [Test]
        public void test_use_item_dead_character_is_rejected_and_nothing_is_consumed()
        {
            ItemDefinition potion = _hpPotions[SMALL];
            Load(Entry(0, potion, 2));
            _death.SetDead(PlayerEntity);

            Use(1u, potion);

            Assert.AreEqual(UseItemRejectedReason.CharacterDead, ReadRejected(Last()).Reason);
            Assert.AreEqual(2, Total(potion));
            Assert.IsFalse(_cooldowns.IsActive(Player, EffectType.RestoreHP));
        }

        [Test]
        public void test_use_item_dead_check_runs_before_the_quantity_check()
        {
            ItemDefinition potion = _hpPotions[SMALL];
            Load(Entry(0, potion, 2));
            _death.SetDead(PlayerEntity);

            Use(1u, potion, quantity: 2);

            Assert.AreEqual(UseItemRejectedReason.CharacterDead, ReadRejected(Last()).Reason);
            Assert.AreEqual(2, Total(potion));
        }

        [Test]
        public void test_use_item_held_but_unconsumable_stack_is_rejected_no_item_and_changes_nothing()
        {
            ItemDefinition potion = _hpPotions[SMALL];
            Load(Entry(0, potion, 2));
            _inventory.LockSlot(Player, 0);
            _log.Clear();
            _changes.Clear();

            Use(1u, potion);

            Assert.AreEqual(UseItemRejectedReason.RejectedNoItem, ReadRejected(Last()).Reason);
            Assert.AreEqual(2, Total(potion));
            Assert.IsEmpty(_log, "no consume, no regen");
            Assert.AreEqual(100f, _stats.Hp[PlayerEntity]);
            Assert.IsFalse(_cooldowns.IsActive(Player, EffectType.RestoreHP));
        }

        [Test]
        public void test_use_item_exception_after_the_consume_caches_server_error_and_a_retry_consumes_nothing()
        {
            ItemDefinition potion = _hpPotions[SMALL];
            Load(Entry(0, potion, 5));
            _stats.ThrowOnRegen = true;
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("UseItemFailedDuringExecution"));

            Assert.Throws<InvalidOperationException>(() => Use(1u, potion));

            Assert.AreEqual(UseItemRejectedReason.ServerError, ReadRejected(Last()).Reason);
            Assert.AreEqual(4, Total(potion), "the unit was consumed before the failure");
            Assert.IsFalse(_cooldowns.IsActive(Player, EffectType.RestoreHP));

            _stats.ThrowOnRegen = false;
            Use(1u, potion);

            Assert.AreEqual(2, _outbox.Messages.Count);
            CollectionAssert.AreEqual(_outbox.Messages[0].Body, _outbox.Messages[1].Body, "the ServerError replays");
            Assert.AreEqual(4, Total(potion), "no second unit consumed");
        }

        [TestCase(float.NaN, 10f)]
        [TestCase(50f, float.NaN)]
        [TestCase(50f, -1f)]
        [TestCase(float.PositiveInfinity, 10f)]
        public void test_use_item_invalid_magnitude_or_cooldown_data_is_rejected_before_the_consume(
            float magnitude, float cooldownSeconds)
        {
            ItemDefinition bad = ItemDefinitionBuilder.Build(BAD_POTION_ID, "Bad Potion", ItemCategory.Consumable,
                stackLimit: 20, consumableData: ConsumableData.CreateForTesting(EffectType.RestoreHP, magnitude,
                    cooldownSeconds));
            _definitions.Add(bad);
            _items.Add(bad);
            Load(Entry(0, bad, 2));
            _log.Clear();

            Use(1u, bad);

            Assert.AreEqual(UseItemRejectedReason.RejectedInvalidItem, ReadRejected(Last()).Reason);
            Assert.AreEqual(2, Total(bad));
            Assert.IsEmpty(_log, "nothing consumed or restored");
            Assert.IsFalse(_cooldowns.IsActive(Player, EffectType.RestoreHP));
        }

        [Test]
        public void test_use_item_session_end_clears_cache_and_cooldowns()
        {
            ItemDefinition potion = _hpPotions[SMALL];
            Load(Entry(0, potion, 5));
            Use(1u, potion);

            _service.NotifySessionEnded(Player);

            Assert.IsFalse(_cooldowns.IsActive(Player, EffectType.RestoreHP));
            Use(1u, potion);
            Assert.AreEqual(3, Total(potion), "the repeat ran again: the cache entry was dropped");
        }

        // ---- allocation ----

        [Test]
        public void test_use_item_success_dedup_hit_and_cooldown_reject_allocate_zero_bytes_after_warm_up()
        {
            ItemDefinition potion = _hpPotions[SMALL];
            Load(Entry(0, potion, 20));
            var stats = new FakeStats();
            stats.Hp[PlayerEntity] = 1f;
            var service = new ConsumableUseService(_inventory, stats, _items, _death, _cooldowns, _cache, new NullOutbox());
            var context = new InboundRequestContext(CLIENT, PlayerEntity, Player, UseItemRequest.MessageTypeId, 1u, 1u, false);
            var bodies = new byte[5][];
            for (int i = 0; i < bodies.Length; i++)
            {
                bodies[i] = new byte[UseItemRequest.BodySize];
                new UseItemRequest((uint)(i + 1), potion.ItemId.RawValue, 1).Write(bodies[i]);
            }

            // Warm up: per-character cache and cooldown state, then a success after the cooldown ended.
            service.HandleUseItem(context, bodies[0]);
            _clock.Advance(100.0);
            service.HandleUseItem(context, bodies[1]);
            _clock.Advance(100.0);

            long before = GC.GetAllocatedBytesForCurrentThread();
            service.HandleUseItem(context, bodies[2]); // success
            service.HandleUseItem(context, bodies[2]); // dedup hit
            service.HandleUseItem(context, bodies[3]); // cooldown reject
            long after = GC.GetAllocatedBytesForCurrentThread();

            Assert.AreEqual(0L, after - before);
            Assert.AreEqual(17, Total(potion));
        }
    }
}
