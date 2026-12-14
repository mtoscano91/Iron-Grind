using System.Collections.Generic;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.InventorySystem;
using IronGrind.ItemDatabase;
using IronGrind.LootTableSystem;
using NUnit.Framework;
using UnityEngine;

namespace IronGrind.Tests.EditMode.LootTableSystem
{
    /// <summary>An <see cref="ILootDeliveryGate"/> that blocks the characters the test lists.</summary>
    internal sealed class SettableDeliveryGate : ILootDeliveryGate
    {
        /// <summary>The characters currently blocked.</summary>
        public readonly HashSet<CharacterID> Blocked = new HashSet<CharacterID>();

        public bool IsBlocked(CharacterID characterId) => Blocked.Contains(characterId);
    }

    /// <summary>
    /// AC-LT-27, pickup half (loot-table-system.md CR-LT-7 save gate, TD-059): no pickup while the assignee is blocked, and
    /// delivery on the first tick after it. The auction half is in the auction winner grace tests.
    /// </summary>
    [TestFixture]
    internal sealed class LootTable_SaveGate_Tests
    {
        private const uint SPAWN_TICK = 100u;
        private static readonly CharacterID Owner = new CharacterID(42u);
        private static readonly ItemID Potion = new ItemID(29u);
        private static readonly Vector3 ItemPosition = new Vector3(1f, 0f, 1f);
        private static readonly Vector3 FarAway = new Vector3(50f, 0f, 50f);

        private RecordingInventoryService _inventory;
        private SettablePositionProvider _positions;
        private SettableDeliveryGate _gate;
        private GroundItemService _ground;
        private int _blockedNotices;

        [SetUp]
        public void SetUp()
        {
            _inventory = new RecordingInventoryService { FreeSlot = true };
            _positions = new SettablePositionProvider();
            _positions.Set(Owner, ItemPosition);
            _gate = new SettableDeliveryGate();
            _ground = new GroundItemService(new LootEquipmentCache(new FakeEquipmentItemDatabase(new List<ItemDefinition>())),
                _inventory, _positions, new EmptyItemDatabase(), _gate);
            _blockedNotices = 0;
            _ground.OnBagFullPickupBlocked += _ => _blockedNotices++;
        }

        [TearDown]
        public void TearDown()
        {
            _ground.Dispose();
        }

        [Test]
        public void test_save_gate_blocked_owner_in_radius_gets_no_pickup_and_no_notice_then_one_delivery()
        {
            GroundItemID id = _ground.Spawn(Potion, ItemPosition, Owner, SPAWN_TICK);
            _gate.Blocked.Add(Owner);

            _ground.Tick(SPAWN_TICK + 1u);
            _ground.Tick(SPAWN_TICK + 2u);
            Assert.AreEqual(0, _inventory.Calls.Count);
            Assert.AreEqual(0, _blockedNotices);
            Assert.IsTrue(_ground.TryGetGroundItem(id, out _));

            _gate.Blocked.Clear();
            _ground.Tick(SPAWN_TICK + 3u);
            _ground.Tick(SPAWN_TICK + 4u);

            Assert.AreEqual(1, _inventory.Calls.Count);
            Assert.IsFalse(_ground.TryGetGroundItem(id, out _));
        }

        [Test]
        public void test_save_gate_owner_who_leaves_while_blocked_gets_the_item_only_on_re_entry()
        {
            _ground.Spawn(Potion, ItemPosition, Owner, SPAWN_TICK);
            _gate.Blocked.Add(Owner);
            _ground.Tick(SPAWN_TICK + 1u);

            _positions.Set(Owner, FarAway);
            _gate.Blocked.Clear();
            _ground.Tick(SPAWN_TICK + 2u);
            Assert.AreEqual(0, _inventory.Calls.Count);

            _positions.Set(Owner, ItemPosition);
            _ground.Tick(SPAWN_TICK + 3u);
            Assert.AreEqual(1, _inventory.Calls.Count);
        }

        [Test]
        public void test_save_gate_slot_freed_while_blocked_is_retried_after_the_block()
        {
            _inventory.DefaultResult = PickupResult.Fail(PickupFailReason.InventoryFull);
            _inventory.FreeSlot = false;
            _ground.Spawn(Potion, ItemPosition, Owner, SPAWN_TICK);
            _ground.Tick(SPAWN_TICK + 1u);
            Assert.AreEqual(1, _inventory.Calls.Count);

            _gate.Blocked.Add(Owner);
            _inventory.DefaultResult = PickupResult.Succeeded;
            _inventory.FreeSlot = true;
            _inventory.RaiseInventoryChanged(Owner);
            _ground.Tick(SPAWN_TICK + 2u);
            Assert.AreEqual(1, _inventory.Calls.Count);

            _gate.Blocked.Clear();
            _ground.Tick(SPAWN_TICK + 3u);
            Assert.AreEqual(2, _inventory.Calls.Count);
            Assert.AreEqual(1, _blockedNotices);
        }

        [Test]
        public void test_save_gate_does_not_extend_the_expiry_tick()
        {
            GroundItemID id = _ground.Spawn(Potion, ItemPosition, Owner, SPAWN_TICK);
            _gate.Blocked.Add(Owner);
            _ground.Tick(SPAWN_TICK + 1u);

            _ground.Tick(SPAWN_TICK + (uint)LootTableConstants.GROUND_ITEM_TTL_TICKS);

            Assert.IsFalse(_ground.TryGetGroundItem(id, out _));
            Assert.AreEqual(0, _inventory.Calls.Count);
        }
    }
}
