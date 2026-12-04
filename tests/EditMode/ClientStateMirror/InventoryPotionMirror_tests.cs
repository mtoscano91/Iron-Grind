using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using IronGrind.Authentication;
using IronGrind.CharacterStats;
using IronGrind.Client.Mirrors;
using IronGrind.Client.Session;
using IronGrind.CombatUI;
using IronGrind.InventorySystem;
using IronGrind.ItemDatabase;
using IronGrind.Networking;
using IronGrind.Tests.EditMode.ItemDatabase;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;

namespace IronGrind.Tests.EditMode.ClientStateMirror
{
    /// <summary>
    /// Client State Mirror Story 008: the client bag, potion stock, use results and rejections
    /// (<see cref="ClientInventoryPotionMirror"/>, <see cref="ClientResourceMirror.ApplyItemRestore"/>).
    /// </summary>
    [TestFixture]
    internal sealed class InventoryPotionMirror_Tests
    {
        private const uint HP_SMALL = 101u;
        private const uint MP_SMALL = 102u;
        private const uint NON_POTION = 103u;      // in the item database, not on the potion list
        private const uint NO_CONSUMABLE = 104u;
        private const uint OTHER_EFFECT = 105u;     // consumable whose effect is neither HP nor MP restore
        private const uint NOT_IN_DATABASE = 998u;
        private const EffectType UNSUPPORTED_EFFECT = (EffectType)200;
        private const float HP_COOLDOWN = 20f;
        private const float MP_COOLDOWN = 25f;
        private const uint FIRST_REQUEST = 1u;
        private const uint UNKNOWN_REQUEST = 99u;
        private const int SLOT_COUNT = InventoryConstants.INVENTORY_SLOT_COUNT;

        private static readonly ItemID HpSmall = new ItemID(HP_SMALL);
        private static readonly ItemID MpSmall = new ItemID(MP_SMALL);
        private static readonly ItemID NonPotion = new ItemID(NON_POTION);

        private sealed class FakeTransport : IZoneClientTransport
        {
            public void SetListener(IZoneClientTransportListener listener) { }
            public void Start(string host, ushort port) { }
            public void Stop() { }
            public void Send(ReadOnlySpan<byte> message) { }
        }

        private sealed class FakeLogin : IZoneLoginService
        {
            public void Login(string username, string password, byte[] token, Action<LoginResponse> onDone) { }
        }

        private sealed class FakeClock : IClientSessionClock
        {
            public double Now { get; set; }
        }

        private sealed class NullSender : IUseItemRequestSender
        {
            public void SendUseItemRequest(uint requestId, ItemID itemId) { }
        }

        private sealed class FakeItems : IItemDatabase, IDisposable
        {
            private readonly Dictionary<ItemID, ItemDefinition> _items = new Dictionary<ItemID, ItemDefinition>();

            public bool IsReady => true;

            public event Action OnDatabaseReady
            {
                add { }
                remove { }
            }

            public void Add(uint id, EffectType effect, float cooldownSeconds) =>
                Register(id, ConsumableData.CreateForTesting(effect, 50f, cooldownSeconds));

            public void AddWithoutConsumable(uint id) => Register(id, null);

            public ItemDefinition GetItem(ItemID id) => _items.TryGetValue(id, out ItemDefinition d) ? d : null;

            public bool TryGetItem(ItemID id, out ItemDefinition item) => _items.TryGetValue(id, out item);

            public IReadOnlyList<ItemDefinition> GetItemsByCategory(ItemCategory category) => Array.Empty<ItemDefinition>();

            public void Dispose()
            {
                foreach (ItemDefinition def in _items.Values)
                {
                    UnityEngine.Object.DestroyImmediate(def);
                }

                _items.Clear();
            }

            private void Register(uint id, ConsumableData consumable)
            {
                _items[new ItemID(id)] = ItemDefinitionBuilder.Build(id, "Item " + id, ItemCategory.Consumable,
                    stackLimit: 20, consumableData: consumable);
            }
        }

        private FakeItems _items;
        private PotionClientCooldowns _potions;
        private ClientResourceMirror _resources;
        private List<ItemID> _potionList;
        private ClientInventoryPotionMirror _mirror;
        private readonly List<(uint RequestId, UseItemRejectedReason Reason)> _rejected =
            new List<(uint, UseItemRejectedReason)>();

        [SetUp]
        public void SetUp()
        {
            _items = new FakeItems();
            _items.Add(HP_SMALL, EffectType.RestoreHP, HP_COOLDOWN);
            _items.Add(MP_SMALL, EffectType.RestoreMP, MP_COOLDOWN);
            _items.Add(NON_POTION, EffectType.RestoreHP, HP_COOLDOWN);
            _items.AddWithoutConsumable(NO_CONSUMABLE);
            _items.Add(OTHER_EFFECT, UNSUPPORTED_EFFECT, HP_COOLDOWN);
            _potions = new PotionClientCooldowns(_items, new NullSender());
            var session = new ClientZoneSession(new ClientZoneSessionConfig { GatewayBaseUrl = "https://127.0.0.1:8443" },
                new FakeLogin(), new FakeTransport(), new FakeClock(), null);
            _resources = new ClientResourceMirror(session);
            _potionList = new List<ItemID> { HpSmall, MpSmall };
            _mirror = new ClientInventoryPotionMirror(_potions, _potionList, _items, _resources);
            _rejected.Clear();
            _mirror.LocalUseItemRejected += (requestId, reason) => _rejected.Add((requestId, reason));
        }

        [TearDown]
        public void TearDown()
        {
            _items.Dispose();
        }

        // ---------- builders ----------

        private static InventorySlotEntry Slot(int index, uint itemId, int quantity)
            => new InventorySlotEntry((byte)index, new ItemID(itemId), quantity, 0);

        private static byte[] FullSync(params InventorySlotEntry[] filled)
        {
            var entries = new InventorySlotEntry[SLOT_COUNT];
            for (int i = 0; i < SLOT_COUNT; i++)
            {
                entries[i] = new InventorySlotEntry((byte)i, ItemID.None, 0, 0);
            }

            for (int i = 0; i < filled.Length; i++)
            {
                entries[filled[i].SlotIndex] = filled[i];
            }

            var body = new byte[InventoryFullSync.BodySize];
            InventoryFullSyncCodec.WriteBody(body, entries);
            return body;
        }

        private static byte[] SlotUpdate(params InventorySlotEntry[] entries)
        {
            var body = new byte[InventorySlotUpdate.GetBodySize(entries.Length)];
            InventorySlotUpdateCodec.WriteBody(body, entries);
            return body;
        }

        private static byte[] Result(uint requestId, uint itemId, int resourceValue, int quantity)
        {
            var body = new byte[UseItemResult.BodySize];
            new UseItemResult(requestId, itemId, resourceValue, quantity).Write(body);
            return body;
        }

        private static byte[] Rejected(uint requestId, UseItemRejectedReason reason)
        {
            var body = new byte[UseItemRejected.BodySize];
            new UseItemRejected(requestId, reason).Write(body);
            return body;
        }

        private void SendFullSync(params InventorySlotEntry[] filled) => _mirror.OnInventoryFullSync(0u, FullSync(filled));

        private void SendSlotUpdate(params InventorySlotEntry[] entries) => _mirror.OnInventorySlotUpdate(0u, SlotUpdate(entries));

        private void SendResult(uint requestId, uint itemId, int resourceValue, int quantity)
            => _mirror.OnUseItemResult(0u, Result(requestId, itemId, resourceValue, quantity));

        // ---------- construction ----------

        [Test]
        public void test_inventory_mirror_ctor_null_arguments_throw()
        {
            Assert.Throws<ArgumentNullException>(() => new ClientInventoryPotionMirror(null, _potionList, _items, _resources));
            Assert.Throws<ArgumentNullException>(() => new ClientInventoryPotionMirror(_potions, null, _items, _resources));
            Assert.Throws<ArgumentNullException>(() => new ClientInventoryPotionMirror(_potions, _potionList, null, _resources));
            Assert.Throws<ArgumentNullException>(() => new ClientInventoryPotionMirror(_potions, _potionList, _items, null));
        }

        [Test]
        public void test_inventory_mirror_new_instance_has_empty_bag()
        {
            Assert.That(_mirror.GetBagTotal(HpSmall), NUnit.Framework.Is.EqualTo(0));
            Assert.That(_potions.GetStock(HpSmall), NUnit.Framework.Is.EqualTo(0));
        }

        // ---------- AC Bag ----------

        [Test]
        public void test_inventory_mirror_full_sync_two_stacks_then_updates_track_total()
        {
            SendFullSync(Slot(0, HP_SMALL, 3), Slot(4, HP_SMALL, 2));
            Assert.That(_potions.GetStock(HpSmall), NUnit.Framework.Is.EqualTo(5));

            SendSlotUpdate(Slot(0, 0u, 0));
            Assert.That(_potions.GetStock(HpSmall), NUnit.Framework.Is.EqualTo(2));

            SendSlotUpdate(Slot(4, 0u, 0));
            Assert.That(_potions.GetStock(HpSmall), NUnit.Framework.Is.EqualTo(0));
            Assert.That(_mirror.GetBagTotal(HpSmall), NUnit.Framework.Is.EqualTo(0));
        }

        [Test]
        public void test_inventory_mirror_slot_update_to_zero_quantity_reduces_total()
        {
            SendFullSync(Slot(0, HP_SMALL, 3), Slot(4, HP_SMALL, 2));

            SendSlotUpdate(Slot(4, HP_SMALL, 0));

            Assert.That(_potions.GetStock(HpSmall), NUnit.Framework.Is.EqualTo(3));
        }

        [Test]
        public void test_inventory_mirror_full_sync_replaces_the_whole_bag()
        {
            SendFullSync(Slot(0, HP_SMALL, 3), Slot(1, MP_SMALL, 4));

            SendFullSync(Slot(7, MP_SMALL, 1));

            Assert.That(_potions.GetStock(HpSmall), NUnit.Framework.Is.EqualTo(0));
            Assert.That(_potions.GetStock(MpSmall), NUnit.Framework.Is.EqualTo(1));
            Assert.That(_mirror.GetBagTotal(HpSmall), NUnit.Framework.Is.EqualTo(0));
        }

        [Test]
        public void test_inventory_mirror_slot_update_moves_stack_between_slots_keeps_total()
        {
            SendFullSync(Slot(0, HP_SMALL, 3));

            SendSlotUpdate(Slot(0, 0u, 0), Slot(9, HP_SMALL, 3));

            Assert.That(_potions.GetStock(HpSmall), NUnit.Framework.Is.EqualTo(3));
            Assert.That(_mirror.GetBagTotal(HpSmall), NUnit.Framework.Is.EqualTo(3));
        }

        [Test]
        public void test_inventory_mirror_non_potion_item_never_reaches_set_stock()
        {
            SendFullSync(Slot(2, NON_POTION, 7));

            Assert.That(_mirror.GetBagTotal(NonPotion), NUnit.Framework.Is.EqualTo(7));
            Assert.That(_potions.GetStock(NonPotion), NUnit.Framework.Is.EqualTo(0));
        }

        [Test]
        public void test_inventory_mirror_negative_quantity_reads_as_empty_slot()
        {
            SendFullSync(Slot(0, HP_SMALL, 3), Slot(1, HP_SMALL, -4));

            Assert.That(_potions.GetStock(HpSmall), NUnit.Framework.Is.EqualTo(3));
        }

        [Test]
        public void test_inventory_mirror_slot_index_outside_bag_skipped_with_one_warning()
        {
            SendFullSync(Slot(0, HP_SMALL, 3));
            LogAssert.Expect(LogType.Warning, new Regex(@"\[ClientInventoryPotionMirror\] slot index 20 is outside the bag"));

            SendSlotUpdate(Slot(SLOT_COUNT, HP_SMALL, 9), Slot(1, HP_SMALL, 1));
            SendSlotUpdate(Slot(SLOT_COUNT + 5, HP_SMALL, 9));

            Assert.That(_potions.GetStock(HpSmall), NUnit.Framework.Is.EqualTo(4), "the valid entry in the same message applies");
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_inventory_mirror_potion_list_filled_after_construction_is_used()
        {
            var lateList = new List<ItemID>();
            var mirror = new ClientInventoryPotionMirror(_potions, lateList, _items, _resources);
            lateList.Add(HpSmall);

            mirror.OnInventoryFullSync(0u, FullSync(Slot(0, HP_SMALL, 6)));

            Assert.That(_potions.GetStock(HpSmall), NUnit.Framework.Is.EqualTo(6));
        }

        [Test]
        public void test_inventory_mirror_slot_update_before_any_full_sync_sets_stock()
        {
            SendSlotUpdate(Slot(0, HP_SMALL, 3));

            Assert.That(_potions.GetStock(HpSmall), NUnit.Framework.Is.EqualTo(3));
            Assert.That(_mirror.GetBagTotal(HpSmall), NUnit.Framework.Is.EqualTo(3));
        }

        [Test]
        public void test_inventory_mirror_duplicate_slot_index_in_one_message_last_entry_wins()
        {
            SendSlotUpdate(Slot(0, HP_SMALL, 5), Slot(0, HP_SMALL, 2));

            Assert.That(_potions.GetStock(HpSmall), NUnit.Framework.Is.EqualTo(2));
            Assert.That(_mirror.GetBagTotal(HpSmall), NUnit.Framework.Is.EqualTo(2));
        }

        [Test]
        public void test_inventory_mirror_potion_missing_from_item_database_full_sync_sets_stock_silently()
        {
            var missing = new ItemID(NOT_IN_DATABASE);
            _potionList.Add(missing);

            Assert.DoesNotThrow(() => SendFullSync(Slot(0, NOT_IN_DATABASE, 2)));

            Assert.That(_potions.GetStock(missing), NUnit.Framework.Is.EqualTo(2));
            LogAssert.NoUnexpectedReceived();
        }

        // ---------- AC Result ----------

        [Test]
        public void test_inventory_mirror_result_keeps_timer_sets_stock_and_hp()
        {
            SendFullSync(Slot(0, HP_SMALL, 5));
            Assert.That(_potions.TryUse(HpSmall), NUnit.Framework.Is.EqualTo(PotionUseOutcome.Sent));

            SendResult(FIRST_REQUEST, HP_SMALL, 180, 4);

            Assert.That(_potions.GetCooldownRemaining(EffectType.RestoreHP), NUnit.Framework.Is.EqualTo(HP_COOLDOWN));
            Assert.That(_potions.GetStock(HpSmall), NUnit.Framework.Is.EqualTo(4));
            Assert.That(_resources.CurrentHP, NUnit.Framework.Is.EqualTo(180));
            Assert.That(_resources.CurrentMP, NUnit.Framework.Is.EqualTo(0));
        }

        [Test]
        public void test_inventory_mirror_mp_result_sets_current_mp()
        {
            SendFullSync(Slot(0, MP_SMALL, 2));
            _potions.TryUse(MpSmall);

            SendResult(FIRST_REQUEST, MP_SMALL, 75, 1);

            Assert.That(_resources.CurrentMP, NUnit.Framework.Is.EqualTo(75));
            Assert.That(_resources.CurrentHP, NUnit.Framework.Is.EqualTo(0));
            Assert.That(_potions.GetStock(MpSmall), NUnit.Framework.Is.EqualTo(1));
        }

        [Test]
        public void test_inventory_mirror_unknown_request_keeps_stock_and_still_sets_hp()
        {
            SendFullSync(Slot(0, HP_SMALL, 5));
            LogAssert.Expect(LogType.Warning, new Regex(@"UseItemResult for unknown requestId 99"));

            SendResult(UNKNOWN_REQUEST, HP_SMALL, 140, 2);

            Assert.That(_potions.GetStock(HpSmall), NUnit.Framework.Is.EqualTo(5));
            Assert.That(_resources.CurrentHP, NUnit.Framework.Is.EqualTo(140));
        }

        [Test]
        public void test_inventory_mirror_result_item_without_restore_changes_no_resource_warns_once()
        {
            LogAssert.Expect(LogType.Warning, new Regex(@"UseItemResult for unknown requestId"));
            LogAssert.Expect(LogType.Warning, new Regex(@"\[ClientInventoryPotionMirror\] UseItemResult item 104 is unknown or has no HP / MP restore"));
            LogAssert.Expect(LogType.Warning, new Regex(@"UseItemResult for unknown requestId"));

            SendResult(UNKNOWN_REQUEST, NO_CONSUMABLE, 300, 0);
            SendResult(UNKNOWN_REQUEST, NO_CONSUMABLE, 300, 0);

            Assert.That(_resources.CurrentHP, NUnit.Framework.Is.EqualTo(0));
            Assert.That(_resources.CurrentMP, NUnit.Framework.Is.EqualTo(0));
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_resource_mirror_apply_item_restore_other_effect_returns_false()
        {
            Assert.That(_resources.ApplyItemRestore((EffectType)200, 50), NUnit.Framework.Is.False);
            Assert.That(_resources.CurrentHP, NUnit.Framework.Is.EqualTo(0));
            Assert.That(_resources.ApplyItemRestore(EffectType.RestoreHP, 50), NUnit.Framework.Is.True);
            Assert.That(_resources.CurrentHP, NUnit.Framework.Is.EqualTo(50));
        }

        [Test]
        public void test_inventory_mirror_result_item_not_in_database_changes_no_resource_warns_once()
        {
            LogAssert.Expect(LogType.Warning, new Regex(@"UseItemResult for unknown requestId 99"));
            LogAssert.Expect(LogType.Warning, new Regex(@"\[ClientInventoryPotionMirror\] UseItemResult item 998 is unknown"));

            SendResult(UNKNOWN_REQUEST, NOT_IN_DATABASE, 300, 0);

            Assert.That(_resources.CurrentHP, NUnit.Framework.Is.EqualTo(0));
            Assert.That(_resources.CurrentMP, NUnit.Framework.Is.EqualTo(0));
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_inventory_mirror_result_item_with_other_effect_changes_no_resource()
        {
            LogAssert.Expect(LogType.Warning, new Regex(@"UseItemResult for unknown requestId 99"));
            LogAssert.Expect(LogType.Warning, new Regex(@"\[ClientInventoryPotionMirror\] UseItemResult item 105 is unknown or has no HP / MP restore"));

            SendResult(UNKNOWN_REQUEST, OTHER_EFFECT, 300, 0);

            Assert.That(_resources.CurrentHP, NUnit.Framework.Is.EqualTo(0));
            Assert.That(_resources.CurrentMP, NUnit.Framework.Is.EqualTo(0));
            LogAssert.NoUnexpectedReceived();
        }

        // ---------- AC Rejected ----------

        [Test]
        public void test_inventory_mirror_rejected_raises_event_and_leaves_request_pending()
        {
            _potions.TryUse(HpSmall);

            _mirror.OnUseItemRejected(0u, Rejected(FIRST_REQUEST, UseItemRejectedReason.CharacterDead));

            Assert.That(_rejected.Count, NUnit.Framework.Is.EqualTo(1));
            Assert.That(_rejected[0].RequestId, NUnit.Framework.Is.EqualTo(FIRST_REQUEST));
            Assert.That(_rejected[0].Reason, NUnit.Framework.Is.EqualTo(UseItemRejectedReason.CharacterDead));
            Assert.That(_potions.GetCooldownRemaining(EffectType.RestoreHP), NUnit.Framework.Is.EqualTo(HP_COOLDOWN),
                "the mirror does not clear the prediction");
            Assert.That(_potions.OnRejected(FIRST_REQUEST, UseItemRejectedReason.CharacterDead, out ItemID item),
                NUnit.Framework.Is.True, "the request is still pending for the tap pipeline");
            Assert.That(item, NUnit.Framework.Is.EqualTo(HpSmall));
        }

        [Test]
        public void test_inventory_mirror_rejected_without_subscriber_does_not_throw()
        {
            var mirror = new ClientInventoryPotionMirror(_potions, _potionList, _items, _resources);

            Assert.DoesNotThrow(() => mirror.OnUseItemRejected(0u, Rejected(FIRST_REQUEST, UseItemRejectedReason.CharacterDead)));
        }

        // ---------- AC Order ----------

        [Test]
        public void test_inventory_mirror_result_then_slot_update_gives_same_stock()
        {
            SendFullSync(Slot(0, HP_SMALL, 3), Slot(4, HP_SMALL, 2));
            _potions.TryUse(HpSmall);

            SendResult(FIRST_REQUEST, HP_SMALL, 180, 4);
            SendSlotUpdate(Slot(4, HP_SMALL, 1));

            Assert.That(_potions.GetStock(HpSmall), NUnit.Framework.Is.EqualTo(4));
        }

        [Test]
        public void test_inventory_mirror_slot_update_then_result_gives_same_stock()
        {
            SendFullSync(Slot(0, HP_SMALL, 3), Slot(4, HP_SMALL, 2));
            _potions.TryUse(HpSmall);

            SendSlotUpdate(Slot(4, HP_SMALL, 1));
            SendResult(FIRST_REQUEST, HP_SMALL, 180, 4);

            Assert.That(_potions.GetStock(HpSmall), NUnit.Framework.Is.EqualTo(4));
        }

        [Test]
        public void test_inventory_mirror_result_then_unrelated_slot_update_does_not_restore_old_stock()
        {
            SendFullSync(Slot(0, HP_SMALL, 5), Slot(1, MP_SMALL, 2));
            _potions.TryUse(HpSmall);

            SendResult(FIRST_REQUEST, HP_SMALL, 180, 4);
            SendSlotUpdate(Slot(1, MP_SMALL, 3));

            Assert.That(_potions.GetStock(HpSmall), NUnit.Framework.Is.EqualTo(4));
            Assert.That(_potions.GetStock(MpSmall), NUnit.Framework.Is.EqualTo(3));
        }

        [Test]
        public void test_inventory_mirror_full_sync_after_result_sets_stock_to_bag_total()
        {
            SendFullSync(Slot(0, HP_SMALL, 5));
            _potions.TryUse(HpSmall);
            SendResult(FIRST_REQUEST, HP_SMALL, 180, 4);

            SendFullSync(Slot(0, HP_SMALL, 5));

            Assert.That(_potions.GetStock(HpSmall), NUnit.Framework.Is.EqualTo(5), "a full sync is a complete snapshot");
        }

        // ---------- AC Zone exit ----------

        [Test]
        public void test_inventory_mirror_zone_exit_resets_timers_bag_and_stock()
        {
            SendFullSync(Slot(0, HP_SMALL, 5), Slot(1, MP_SMALL, 2));
            _potions.TryUse(HpSmall);

            _mirror.OnZoneExit();

            Assert.That(_potions.GetCooldownRemaining(EffectType.RestoreHP), NUnit.Framework.Is.EqualTo(0f));
            Assert.That(_mirror.GetBagTotal(HpSmall), NUnit.Framework.Is.EqualTo(0));
            Assert.That(_potions.GetStock(HpSmall), NUnit.Framework.Is.EqualTo(0));
            Assert.That(_potions.GetStock(MpSmall), NUnit.Framework.Is.EqualTo(0));
            LogAssert.Expect(LogType.Warning, new Regex(@"UseItemResult for unknown requestId 1"));
            SendResult(FIRST_REQUEST, HP_SMALL, 180, 4);
            Assert.That(_potions.GetStock(HpSmall), NUnit.Framework.Is.EqualTo(0), "the pending request was dropped");
        }

        [Test]
        public void test_inventory_mirror_full_sync_after_zone_exit_restores_stock()
        {
            SendFullSync(Slot(0, HP_SMALL, 5));
            _mirror.OnZoneExit();

            SendFullSync(Slot(3, HP_SMALL, 5));

            Assert.That(_potions.GetStock(HpSmall), NUnit.Framework.Is.EqualTo(5));
        }

        [Test]
        public void test_inventory_mirror_zone_exit_clears_stock_set_by_a_result()
        {
            SendFullSync(Slot(0, HP_SMALL, 5));
            _potions.TryUse(HpSmall);
            SendResult(FIRST_REQUEST, HP_SMALL, 180, 4);

            _mirror.OnZoneExit();
            SendFullSync(Slot(0, HP_SMALL, 4));

            Assert.That(_potions.GetStock(HpSmall), NUnit.Framework.Is.EqualTo(4));
        }

        // ---------- AC Malformed ----------

        [Test]
        public void test_inventory_mirror_malformed_bodies_ignored_one_warning_per_type()
        {
            SendFullSync(Slot(0, HP_SMALL, 5));
            _potions.TryUse(HpSmall);
            LogAssert.Expect(LogType.Warning, new Regex(@"malformed InventoryFullSync body \(1 bytes\)"));
            LogAssert.Expect(LogType.Warning, new Regex(@"malformed InventorySlotUpdate body \(1 bytes\)"));
            LogAssert.Expect(LogType.Warning, new Regex(@"malformed UseItemResult body \(3 bytes\)"));
            LogAssert.Expect(LogType.Warning, new Regex(@"malformed UseItemRejected body \(2 bytes\)"));

            for (int i = 0; i < 2; i++)
            {
                _mirror.OnInventoryFullSync(0u, new byte[] { (byte)SLOT_COUNT });
                _mirror.OnInventorySlotUpdate(0u, new byte[] { 1 });
                _mirror.OnUseItemResult(0u, new byte[3]);
                _mirror.OnUseItemRejected(0u, new byte[2]);
            }

            Assert.That(_potions.GetStock(HpSmall), NUnit.Framework.Is.EqualTo(5));
            Assert.That(_mirror.GetBagTotal(HpSmall), NUnit.Framework.Is.EqualTo(5));
            Assert.That(_resources.CurrentHP, NUnit.Framework.Is.EqualTo(0));
            Assert.That(_rejected.Count, NUnit.Framework.Is.EqualTo(0));
            Assert.That(_potions.GetCooldownRemaining(EffectType.RestoreHP), NUnit.Framework.Is.EqualTo(HP_COOLDOWN));
            LogAssert.NoUnexpectedReceived();
        }

        // ---------- allocation ----------

        [Test]
        public void test_inventory_mirror_bag_and_rejected_handlers_allocate_nothing_after_warm_up()
        {
            byte[] full = FullSync(Slot(0, HP_SMALL, 3), Slot(1, MP_SMALL, 2));
            byte[] update = SlotUpdate(Slot(0, HP_SMALL, 2));
            byte[] restore = SlotUpdate(Slot(0, HP_SMALL, 3));
            byte[] rejected = Rejected(FIRST_REQUEST, UseItemRejectedReason.CharacterDead);
            _mirror.OnInventoryFullSync(0u, full);
            _mirror.OnInventorySlotUpdate(0u, update);
            _mirror.OnInventorySlotUpdate(0u, restore);
            _mirror.OnUseItemRejected(0u, rejected);
            _rejected.Capacity = 64;

            Assert.That(() =>
            {
                _mirror.OnInventoryFullSync(0u, full);
                _mirror.OnInventorySlotUpdate(0u, update);
                _mirror.OnInventorySlotUpdate(0u, restore);
                _mirror.OnUseItemRejected(0u, rejected);
            }, Is.Not.AllocatingGCMemory());
        }
    }
}
