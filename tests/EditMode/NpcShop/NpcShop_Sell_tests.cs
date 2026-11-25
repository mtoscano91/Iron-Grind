#if UNITY_EDITOR
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.InventorySystem;
using IronGrind.ItemDatabase;
using IronGrind.Networking;
using IronGrind.ServerLogic.NpcShop;
using IronGrind.Tests.EditMode.EquipmentSystem;
using IronGrind.Tests.EditMode.Integration.EnhancementSystem;
using IronGrind.Tests.EditMode.ItemDatabase;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace IronGrind.Tests.EditMode.NpcShop
{
    /// <summary>
    /// NPC Shop Story 005: <see cref="NpcShopService.HandleSell"/> over the real <see cref="InventoryService"/>,
    /// <see cref="CurrencySystem"/> and <see cref="ShopRequestCache"/> (npc-shop.md CR-SHOP-7 to 9; TR-shop-004;
    /// AC-NS-17 to 25, 33). Covers the cache flow (AC-0), the GDD check order (AC-1), the price vectors, stack,
    /// enhanced gear and GOLD_CAP results (AC-2 to 5), the two server-fault paths (AC-6, AC-6b), the gold sync
    /// event (AC-7) and dedup / rate limit (AC-8).
    /// </summary>
    [TestFixture]
    internal sealed class NpcShop_Sell_Tests
    {
        private const uint CLIENT = 3u;
        private const uint STARTING_GOLD = 100u;
        private const byte MAX_ENHANCEMENT = 10;
        private const int STACK_LIMIT = 20;

        private const uint HP_SMALL = 101u;
        private const uint HP_LARGE = 102u;
        private const uint MP_MEDIUM = 103u;
        private const uint SCROLL = 104u;
        private const uint IRON_SWORD = 201u;

        // Prices from the GDD vectors (AC-NS-18, AC-NS-25); the scroll is unsellable (SellPriceGold 0).
        private const int HP_SMALL_PRICE = 2;
        private const int HP_LARGE_PRICE = 18;
        private const int MP_MEDIUM_PRICE = 6;
        private const int IRON_SWORD_PRICE = 30;

        private static readonly CharacterID Player = new CharacterID(2001u);
        private static readonly Regex NotInDatabaseError = new Regex("SellItemNotInDatabase");
        private static readonly Regex FailedAfterChecksError = new Regex("SellItemFailedAfterChecks");
        private static readonly Regex GoldCreditFailedError = new Regex("SellGoldCreditFailed");
        private static readonly Regex CurrencyNotRegisteredError = new Regex(@"\[CurrencySystem\] AddGold: .* is not a registered character");
        private static readonly Regex MalformedWarning = new Regex("InboundMessageMalformed");

        private readonly List<ItemDefinition> _definitions = new List<ItemDefinition>();
        private FakeItemDatabase _items;
        private RecordingInventoryDecorator _inventory;
        private CurrencySystem _currency;
        private StubNpcSessions _sessions;
        private ManualClock _clock;
        private ShopRequestCache _cache;
        private ShopPurchasesInFlight _inFlight;
        private RecordingClientMessageOutbox _outbox;
        private NpcShopService _service;
        private readonly List<GoldSyncEventArgs> _goldEvents = new List<GoldSyncEventArgs>();

        [SetUp]
        public void SetUp()
        {
            _items = new FakeItemDatabase();
            AddItem(HP_SMALL, "HP Potion (Small)", ItemCategory.Consumable, HP_SMALL_PRICE, false, STACK_LIMIT);
            AddItem(HP_LARGE, "HP Potion (Large)", ItemCategory.Consumable, HP_LARGE_PRICE, false, STACK_LIMIT);
            AddItem(MP_MEDIUM, "MP Potion (Medium)", ItemCategory.Consumable, MP_MEDIUM_PRICE, false, STACK_LIMIT);
            AddItem(SCROLL, "Enhancement Scroll", ItemCategory.Consumable, 0, false, STACK_LIMIT);
            AddItem(IRON_SWORD, "Iron Sword", ItemCategory.Equipment, IRON_SWORD_PRICE, true, 1);

            var realInventory = new InventoryService(_items, () => 0u, MAX_ENHANCEMENT);
            realInventory.RegisterCharacter(Player);
            _inventory = new RecordingInventoryDecorator(realInventory);

            _currency = new CurrencySystem();
            _currency.RegisterCharacter(Player, STARTING_GOLD);
            _goldEvents.Clear();
            _currency.OnGoldSync += args => _goldEvents.Add(args);

            _sessions = new StubNpcSessions();
            _clock = new ManualClock();
            _cache = new ShopRequestCache(() => _clock.Now);
            _inFlight = new ShopPurchasesInFlight();
            _outbox = new RecordingClientMessageOutbox();
            _service = CreateService(_currency);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (ItemDefinition definition in _definitions)
            {
                UnityEngine.Object.DestroyImmediate(definition);
            }

            _definitions.Clear();
            LogAssert.NoUnexpectedReceived();
        }

        // ---- helpers ----

        /// <summary>The service over <paramref name="currency"/>; the buy seams are inert stand-ins (Story 006).</summary>
        private NpcShopService CreateService(CurrencySystem currency)
        {
            return new NpcShopService(_sessions, _inventory, _items, currency, currency, NpcShopTestCatalog.Empty(),
                new ScriptedPurchasePersistence(), new TickCompletionQueue(), _cache, _outbox, _inFlight);
        }

        private void AddItem(uint id, string name, ItemCategory category, int price, bool upgradeable, int stackLimit)
        {
            ItemDefinition definition = ItemDefinitionBuilder.Build(id, name, category, price, upgradeable, stackLimit);
            _definitions.Add(definition);
            _items.Add(definition);
        }

        /// <summary>Puts <paramref name="quantity"/> of a stackable item in the lowest empty slot (slot 0 in a fresh bag).</summary>
        private void Give(uint itemId, int quantity)
        {
            _inventory.Pickup(Player, new ItemID(itemId), quantity);
        }

        private void Sell(uint requestId, int slot, uint itemId, int quantity)
        {
            Span<byte> body = stackalloc byte[SellRequest.BodySize];
            new SellRequest(requestId, (byte)slot, itemId, (byte)quantity).Write(body);
            SendBody(body);
        }

        private void SendBody(ReadOnlySpan<byte> body)
        {
            var context = new InboundRequestContext(CLIENT, new EntityID(77u), Player, SellRequest.MessageTypeId, 1u, 1u, false);
            _service.HandleSell(context, body);
        }

        private InventorySlot Slot(int index) => _inventory.GetSlot(Player, index);

        private uint Balance => _currency.GetBalance(Player);

        private bool SellItemCalled => _inventory.Calls.Contains("SellItem");

        private RecordedClientMessage OnlyMessage()
        {
            Assert.AreEqual(1, _outbox.Messages.Count, "exactly one reply");
            RecordedClientMessage message = _outbox.Messages[0];
            Assert.AreEqual(CLIENT, message.ClientId);
            Assert.IsTrue(message.IsCapExempt, "shop replies release the pending transaction (cap-exempt)");
            return message;
        }

        private static SellResult ReadResult(RecordedClientMessage message)
        {
            Assert.AreEqual(SellResult.MessageTypeId, message.MessageTypeId, "a SellResult");
            Assert.IsTrue(SellResult.TryRead(message.Body, out SellResult result));
            return result;
        }

        private void AssertOnlyRejection(ushort expectedType, uint requestId)
        {
            RecordedClientMessage message = OnlyMessage();
            Assert.AreEqual(expectedType, message.MessageTypeId, $"rejection 0x{expectedType:X4}");
            Assert.AreEqual(4, message.Body.Length);
            Assert.AreEqual(requestId, BinaryPrimitives.ReadUInt32LittleEndian(message.Body), "echoed requestId");
            Assert.IsFalse(SellItemCalled, "nothing sold");
            Assert.AreEqual(STARTING_GOLD, Balance, "gold unchanged");
            Assert.AreEqual(0, _goldEvents.Count, "no gold sync");
        }

        // ---- AC-1: check order ----

        [Test]
        public void test_sell_no_session_rejected_no_npc_session()
        {
            // Arrange
            Give(HP_SMALL, 5);
            _sessions.Active = false;

            // Act
            Sell(11u, 0, HP_SMALL, 1);

            // Assert
            AssertOnlyRejection(RejectedNoNPCSession.MessageTypeId, 11u);
            Assert.AreEqual(5, Slot(0).Quantity);
        }

        [Test]
        public void test_sell_no_session_wins_over_invalid_slot()
        {
            _sessions.Active = false;

            Sell(12u, InventoryConstants.INVENTORY_SLOT_COUNT, HP_SMALL, 1);

            AssertOnlyRejection(RejectedNoNPCSession.MessageTypeId, 12u);
        }

        [TestCase(20)]
        [TestCase(255)]
        public void test_sell_slot_outside_bag_rejected_invalid_slot(int slot)
        {
            Give(HP_SMALL, 5);

            Sell(13u, slot, HP_SMALL, 1);

            AssertOnlyRejection(RejectedInvalidSlot.MessageTypeId, 13u);
            Assert.AreEqual(5, Slot(0).Quantity);
        }

        [Test]
        public void test_sell_slot_holds_other_item_rejected_item_mismatch()
        {
            Give(HP_SMALL, 5);

            Sell(14u, 0, HP_LARGE, 1);

            AssertOnlyRejection(RejectedItemMismatch.MessageTypeId, 14u);
            Assert.AreEqual(5, Slot(0).Quantity);
        }

        [Test]
        public void test_sell_empty_slot_rejected_item_mismatch()
        {
            Sell(15u, 3, HP_SMALL, 1);

            AssertOnlyRejection(RejectedItemMismatch.MessageTypeId, 15u);
        }

        [Test]
        public void test_sell_item_id_zero_rejected_item_mismatch()
        {
            Sell(16u, 0, 0u, 1);

            AssertOnlyRejection(RejectedItemMismatch.MessageTypeId, 16u);
        }

        [Test]
        public void test_sell_locked_slot_rejected_slot_locked()
        {
            Give(HP_SMALL, 5);
            _inventory.LockSlot(Player, 0);

            Sell(17u, 0, HP_SMALL, 99); // quantity also invalid: the lock check comes first

            AssertOnlyRejection(RejectedSlotLocked.MessageTypeId, 17u);
            Assert.AreEqual(5, Slot(0).Quantity);
        }

        [Test]
        public void test_sell_zero_price_item_rejected_unsellable_without_log()
        {
            Give(SCROLL, 3);

            Sell(18u, 0, SCROLL, 0); // quantity also invalid: the price check comes first

            AssertOnlyRejection(RejectedUnsellable.MessageTypeId, 18u);
            Assert.AreEqual(3, Slot(0).Quantity);
        }

        [Test]
        public void test_sell_item_missing_from_database_rejected_unsellable_and_logs_error()
        {
            Give(HP_SMALL, 5);
            _items.Remove(new ItemID(HP_SMALL));
            LogAssert.Expect(LogType.Error, NotInDatabaseError);

            Sell(19u, 0, HP_SMALL, 1);

            AssertOnlyRejection(RejectedUnsellable.MessageTypeId, 19u);
            Assert.AreEqual(5, Slot(0).Quantity);
        }

        [TestCase(0)]
        [TestCase(6)]
        [TestCase(255)]
        public void test_sell_quantity_outside_stack_rejected_invalid_quantity(int quantity)
        {
            Give(HP_SMALL, 5);

            Sell(20u, 0, HP_SMALL, quantity);

            AssertOnlyRejection(RejectedInvalidQuantity.MessageTypeId, 20u);
            Assert.AreEqual(5, Slot(0).Quantity);
        }

        // ---- AC-2 to AC-4: success ----

        [TestCase(HP_SMALL, 1, 1, 2u)]
        [TestCase(HP_LARGE, 10, 10, 180u)]
        [TestCase(MP_MEDIUM, 1, 1, 6u)]
        public void test_sell_price_vectors_credit_price_times_quantity(uint itemId, int stack, int quantity, uint expectedGold)
        {
            // Arrange
            Give(itemId, stack);

            // Act
            Sell(30u, 0, itemId, quantity);

            // Assert
            SellResult result = ReadResult(OnlyMessage());
            Assert.AreEqual(30u, result.RequestId);
            Assert.AreEqual(itemId, result.ItemId);
            Assert.AreEqual(quantity, result.QuantitySold);
            Assert.AreEqual(expectedGold, result.GoldEarned);
            Assert.AreEqual(STARTING_GOLD + expectedGold, result.NewGoldBalance);
            Assert.AreEqual(STARTING_GOLD + expectedGold, Balance);
            Assert.AreEqual(stack - quantity, Slot(0).Quantity);
        }

        [Test]
        public void test_sell_full_stack_empties_slot()
        {
            Give(HP_LARGE, 10);

            Sell(31u, 0, HP_LARGE, 10);

            SellResult result = ReadResult(OnlyMessage());
            Assert.AreEqual(10, result.QuantitySold);
            Assert.AreEqual(180u, result.GoldEarned);
            Assert.IsTrue(Slot(0).IsEmpty, "slot empty after selling the whole stack");
        }

        [Test]
        public void test_sell_partial_stack_leaves_remainder()
        {
            Give(HP_LARGE, 10);

            Sell(32u, 0, HP_LARGE, 3);

            SellResult result = ReadResult(OnlyMessage());
            Assert.AreEqual(3, result.QuantitySold);
            Assert.AreEqual(54u, result.GoldEarned);
            Assert.AreEqual(new ItemID(HP_LARGE), Slot(0).ItemId);
            Assert.AreEqual(7, Slot(0).Quantity);
        }

        [Test]
        public void test_sell_enhanced_gear_sells_at_base_price()
        {
            Assert.IsTrue(_inventory.ForceInsert(Player, new ItemID(IRON_SWORD), 7));
            Assert.AreEqual(7, Slot(0).EnhancementLevel);

            Sell(33u, 0, IRON_SWORD, 1);

            SellResult result = ReadResult(OnlyMessage());
            Assert.AreEqual(30u, result.GoldEarned, "+7 sells for the base SellPriceGold");
            Assert.AreEqual(STARTING_GOLD + 30u, result.NewGoldBalance);
            Assert.IsTrue(Slot(0).IsEmpty);
        }

        // ---- AC-5: GOLD_CAP ----

        [Test]
        public void test_sell_at_gold_cap_sends_result_with_zero_earned()
        {
            // Arrange: the character is already at the cap.
            var currency = new CurrencySystem();
            currency.RegisterCharacter(Player, CurrencySystem.GOLD_CAP);
            var service = CreateService(currency);
            Give(HP_LARGE, 2);
            var context = new InboundRequestContext(CLIENT, new EntityID(77u), Player, SellRequest.MessageTypeId, 1u, 1u, false);
            Span<byte> body = stackalloc byte[SellRequest.BodySize];
            new SellRequest(40u, 0, HP_LARGE, 1).Write(body);

            // Act
            service.HandleSell(context, body);

            // Assert
            SellResult result = ReadResult(OnlyMessage());
            Assert.AreEqual(0u, result.GoldEarned, "nothing credited at the cap");
            Assert.AreEqual(CurrencySystem.GOLD_CAP, result.NewGoldBalance);
            Assert.AreEqual(1, Slot(0).Quantity, "the item is still sold");
        }

        [Test]
        public void test_sell_near_gold_cap_reports_amount_actually_credited()
        {
            var currency = new CurrencySystem();
            currency.RegisterCharacter(Player, CurrencySystem.GOLD_CAP - 5u);
            var service = CreateService(currency);
            Give(HP_LARGE, 1);
            var context = new InboundRequestContext(CLIENT, new EntityID(77u), Player, SellRequest.MessageTypeId, 1u, 1u, false);
            Span<byte> body = stackalloc byte[SellRequest.BodySize];
            new SellRequest(41u, 0, HP_LARGE, 1).Write(body);

            service.HandleSell(context, body);

            SellResult result = ReadResult(OnlyMessage());
            Assert.AreEqual(5u, result.GoldEarned, "the credited amount, not the 18 g product");
            Assert.AreEqual(CurrencySystem.GOLD_CAP, result.NewGoldBalance);
        }

        // ---- AC-6 / AC-6b: server faults ----

        [TestCase(true)]
        [TestCase(false)]
        public void test_sell_inventory_refuses_after_checks_logs_error_no_gold_no_reply_and_retry_runs(bool zeroSold)
        {
            // Arrange
            Give(HP_SMALL, 5);
            _inventory.SellItemOverride = zeroSold
                ? SellItemResult.Succeeded(0)
                : SellItemResult.Fail(SellItemFailReason.InvalidQuantity);
            LogAssert.Expect(LogType.Error, FailedAfterChecksError);

            // Act
            Sell(50u, 0, HP_SMALL, 1);

            // Assert
            Assert.AreEqual(0, _outbox.Messages.Count, "no reply");
            Assert.AreEqual(STARTING_GOLD, Balance, "no AddGold");
            Assert.AreEqual(0, _goldEvents.Count);

            // The entry was abandoned: a retry of the same request id runs again.
            _inventory.SellItemOverride = null;
            Sell(50u, 0, HP_SMALL, 1);
            Assert.AreEqual(2u, ReadResult(OnlyMessage()).GoldEarned);
        }

        [Test]
        public void test_sell_exception_abandons_entry_rethrows_and_retry_runs()
        {
            // Arrange
            Give(HP_SMALL, 5);
            _inventory.SellItemException = new InvalidOperationException("boom");

            // Act / Assert: the exception reaches the dispatcher, no reply is sent.
            Assert.Throws<InvalidOperationException>(() => Sell(51u, 0, HP_SMALL, 1));
            Assert.AreEqual(0, _outbox.Messages.Count);

            // The entry was abandoned, not left in flight: the retry runs.
            _inventory.SellItemException = null;
            Sell(51u, 0, HP_SMALL, 1);
            Assert.AreEqual(2u, ReadResult(OnlyMessage()).GoldEarned);
        }

        [Test]
        public void test_sell_inventory_sells_fewer_than_requested_credits_and_reports_units_sold()
        {
            Give(HP_LARGE, 10);
            _inventory.SellItemOverride = SellItemResult.Succeeded(2);

            Sell(53u, 0, HP_LARGE, 3);

            SellResult result = ReadResult(OnlyMessage());
            Assert.AreEqual(2, result.QuantitySold);
            Assert.AreEqual(36u, result.GoldEarned, "18 g × 2 units actually sold");
            Assert.AreEqual(STARTING_GOLD + 36u, Balance);
        }

        [Test]
        public void test_sell_gold_credit_fails_logs_error_no_reply_no_rollback_and_retry_runs()
        {
            // Arrange: the bag knows the character, the currency does not.
            var currency = new CurrencySystem();
            var service = CreateService(currency);
            Give(HP_SMALL, 5);
            var context = new InboundRequestContext(CLIENT, new EntityID(77u), Player, SellRequest.MessageTypeId, 1u, 1u, false);
            Span<byte> body = stackalloc byte[SellRequest.BodySize];
            new SellRequest(52u, 0, HP_SMALL, 1).Write(body);
            LogAssert.Expect(LogType.Error, CurrencyNotRegisteredError);
            LogAssert.Expect(LogType.Error, GoldCreditFailedError);

            // Act
            service.HandleSell(context, body);

            // Assert
            Assert.AreEqual(0, _outbox.Messages.Count, "no reply");
            Assert.AreEqual(4, Slot(0).Quantity, "the sold unit is not put back");

            // Abandoned: the retry runs again (and fails the same way).
            LogAssert.Expect(LogType.Error, CurrencyNotRegisteredError);
            LogAssert.Expect(LogType.Error, GoldCreditFailedError);
            service.HandleSell(context, body);
            Assert.AreEqual(0, _outbox.Messages.Count);
            Assert.AreEqual(3, Slot(0).Quantity);
        }

        // ---- AC-7: gold sync ----

        [Test]
        public void test_sell_raises_one_gold_sync_with_new_balance_and_item_sell()
        {
            Give(HP_LARGE, 3);

            Sell(60u, 0, HP_LARGE, 3);

            Assert.AreEqual(1, _goldEvents.Count);
            Assert.AreEqual(Player, _goldEvents[0].CharacterID);
            Assert.AreEqual(STARTING_GOLD + 54u, _goldEvents[0].NewBalance);
            Assert.AreEqual(GoldTransactionReason.ItemSell, _goldEvents[0].Reason);
        }

        [Test]
        public void test_sell_at_gold_cap_still_raises_gold_sync()
        {
            var currency = new CurrencySystem();
            currency.RegisterCharacter(Player, CurrencySystem.GOLD_CAP);
            var events = new List<GoldSyncEventArgs>();
            currency.OnGoldSync += args => events.Add(args);
            var service = CreateService(currency);
            Give(HP_SMALL, 1);
            var context = new InboundRequestContext(CLIENT, new EntityID(77u), Player, SellRequest.MessageTypeId, 1u, 1u, false);
            Span<byte> body = stackalloc byte[SellRequest.BodySize];
            new SellRequest(61u, 0, HP_SMALL, 1).Write(body);

            service.HandleSell(context, body);

            Assert.AreEqual(1, events.Count);
            Assert.AreEqual(CurrencySystem.GOLD_CAP, events[0].NewBalance);
            Assert.AreEqual(GoldTransactionReason.ItemSell, events[0].Reason);
        }

        // ---- AC-0 / AC-8: cache, dedup, rate limit, malformed ----

        [Test]
        public void test_sell_repeat_of_success_returns_same_bytes_and_sells_once()
        {
            Give(HP_LARGE, 10);

            Sell(70u, 0, HP_LARGE, 3);
            Sell(70u, 0, HP_LARGE, 3);

            Assert.AreEqual(2, _outbox.Messages.Count);
            CollectionAssert.AreEqual(_outbox.Messages[0].Body, _outbox.Messages[1].Body, "identical results");
            Assert.AreEqual(SellResult.MessageTypeId, _outbox.Messages[1].MessageTypeId);
            Assert.IsTrue(_outbox.Messages[1].IsCapExempt);
            Assert.AreEqual(7, Slot(0).Quantity, "sold once");
            Assert.AreEqual(STARTING_GOLD + 54u, Balance, "credited once");
            Assert.AreEqual(1, _goldEvents.Count);
            Assert.AreEqual(1, _inventory.Calls.FindAll(call => call == "SellItem").Count, "SellItem called once");
        }

        [TestCase("NoSession")]
        [TestCase("InvalidSlot")]
        [TestCase("ItemMismatch")]
        [TestCase("SlotLocked")]
        [TestCase("Unsellable")]
        [TestCase("InvalidQuantity")]
        public void test_sell_repeat_of_each_rejection_returns_cached_rejection_after_state_fixed(string kind)
        {
            // Arrange: a state that rejects the request, and a fix applied before the repeat.
            int slot = 0;
            uint itemId = HP_SMALL;
            int quantity = 1;
            Action fix;
            switch (kind)
            {
                case "NoSession":
                    Give(HP_SMALL, 5);
                    _sessions.Active = false;
                    fix = () => _sessions.Active = true;
                    break;
                case "InvalidSlot":
                    Give(HP_SMALL, 5);
                    slot = InventoryConstants.INVENTORY_SLOT_COUNT;
                    fix = () => { };
                    break;
                case "ItemMismatch":
                    fix = () => Give(HP_SMALL, 5);
                    break;
                case "SlotLocked":
                    Give(HP_SMALL, 5);
                    _inventory.LockSlot(Player, 0);
                    fix = () => _inventory.UnlockSlot(Player, 0);
                    break;
                case "Unsellable":
                    Give(HP_SMALL, 5);
                    ItemDefinition definition = _items.GetItem(new ItemID(HP_SMALL));
                    _items.Remove(new ItemID(HP_SMALL));
                    LogAssert.Expect(LogType.Error, NotInDatabaseError);
                    fix = () => _items.Add(definition);
                    break;
                default: // InvalidQuantity
                    Give(HP_SMALL, 5);
                    quantity = 6;
                    fix = () => Give(HP_SMALL, 1);
                    break;
            }

            // Act
            Sell(90u, slot, itemId, quantity);
            fix();
            Sell(90u, slot, itemId, quantity);

            // Assert
            Assert.AreEqual(2, _outbox.Messages.Count);
            Assert.AreNotEqual(SellResult.MessageTypeId, _outbox.Messages[0].MessageTypeId, "first reply is a rejection");
            Assert.AreEqual(_outbox.Messages[0].MessageTypeId, _outbox.Messages[1].MessageTypeId, "same rejection type");
            CollectionAssert.AreEqual(_outbox.Messages[0].Body, _outbox.Messages[1].Body);
            Assert.IsTrue(_outbox.Messages[1].IsCapExempt);
            Assert.IsFalse(SellItemCalled, "nothing sold");
            Assert.AreEqual(STARTING_GOLD, Balance);
        }

        [Test]
        public void test_sell_unknown_item_logs_once_per_character_until_session_ended()
        {
            // Arrange
            Give(HP_SMALL, 5);
            _items.Remove(new ItemID(HP_SMALL));
            LogAssert.Expect(LogType.Error, NotInDatabaseError);

            // Act: three different requests log one error.
            Sell(95u, 0, HP_SMALL, 1);
            Sell(96u, 0, HP_SMALL, 1);
            Sell(97u, 0, HP_SMALL, 1);
            LogAssert.NoUnexpectedReceived();

            // After the session ends the next one logs again.
            _service.NotifySessionEnded(Player);
            LogAssert.Expect(LogType.Error, NotInDatabaseError);
            Sell(98u, 0, HP_SMALL, 1);

            // Assert
            Assert.AreEqual(4, _outbox.ForClient(CLIENT, RejectedUnsellable.MessageTypeId).Count);
        }

        [Test]
        public void test_sell_rejection_body_size_matches_every_shop_rejection()
        {
            int[] sizes =
            {
                RejectedNoNPCSession.BodySize, RejectedInvalidSlot.BodySize, RejectedItemMismatch.BodySize,
                RejectedSlotLocked.BodySize, RejectedUnsellable.BodySize, RejectedInvalidQuantity.BodySize,
                RejectedRateLimited.BodySize,
            };

            foreach (int size in sizes)
            {
                Assert.AreEqual(NpcShopService.REJECTION_BODY_BYTES, size);
            }

            // The handler's bytes decode as the wire type's requestId.
            Sell(99u, 0, HP_SMALL, 1); // empty bag → ItemMismatch
            Assert.IsTrue(RejectedItemMismatch.TryRead(OnlyMessage().Body, out RejectedItemMismatch decoded));
            Assert.AreEqual(99u, decoded.RequestId);
        }

        // ---- boundaries and adjacent check order ----

        [Test]
        public void test_sell_last_slot_succeeds()
        {
            for (int i = 0; i < InventoryConstants.INVENTORY_SLOT_COUNT; i++)
            {
                Assert.IsTrue(_inventory.ForceInsert(Player, new ItemID(IRON_SWORD), 0));
            }

            Sell(110u, InventoryConstants.INVENTORY_SLOT_COUNT - 1, IRON_SWORD, 1);

            Assert.AreEqual(30u, ReadResult(OnlyMessage()).GoldEarned);
            Assert.IsTrue(Slot(InventoryConstants.INVENTORY_SLOT_COUNT - 1).IsEmpty);
        }

        [Test]
        public void test_sell_invalid_slot_wins_over_item_mismatch()
        {
            Sell(111u, InventoryConstants.INVENTORY_SLOT_COUNT, 0u, 1);

            AssertOnlyRejection(RejectedInvalidSlot.MessageTypeId, 111u);
        }

        [Test]
        public void test_sell_item_mismatch_wins_over_slot_locked()
        {
            Give(HP_SMALL, 5);
            _inventory.LockSlot(Player, 0);

            Sell(112u, 0, HP_LARGE, 1);

            AssertOnlyRejection(RejectedItemMismatch.MessageTypeId, 112u);
        }

        [Test]
        public void test_sell_slot_locked_wins_over_unsellable()
        {
            Give(SCROLL, 3);
            _inventory.LockSlot(Player, 0);

            Sell(113u, 0, SCROLL, 1);

            AssertOnlyRejection(RejectedSlotLocked.MessageTypeId, 113u);
        }

        [Test]
        public void test_sell_repeat_of_rejection_returns_same_rejection_even_after_state_changes()
        {
            Give(HP_SMALL, 5);
            _inventory.LockSlot(Player, 0);

            Sell(71u, 0, HP_SMALL, 1);
            _inventory.UnlockSlot(Player, 0);
            Sell(71u, 0, HP_SMALL, 1);

            Assert.AreEqual(2, _outbox.Messages.Count);
            Assert.AreEqual(RejectedSlotLocked.MessageTypeId, _outbox.Messages[1].MessageTypeId, "cached rejection");
            CollectionAssert.AreEqual(_outbox.Messages[0].Body, _outbox.Messages[1].Body);
            Assert.AreEqual(5, Slot(0).Quantity, "nothing sold");
        }

        [Test]
        public void test_sell_in_flight_key_sends_nothing_and_sells_nothing()
        {
            Give(HP_SMALL, 5);
            Assert.AreEqual(ShopRequestBeginResult.New,
                _cache.TryBegin(Player, SellRequest.MessageTypeId, 72u, out _, out _), "test holds the entry open");

            Sell(72u, 0, HP_SMALL, 1);

            Assert.AreEqual(0, _outbox.Messages.Count);
            Assert.IsFalse(SellItemCalled);
            Assert.AreEqual(5, Slot(0).Quantity);
        }

        [Test]
        public void test_sell_over_rate_limit_rejected_rate_limited_not_cached()
        {
            // Arrange: fill the window with rejected requests (no session).
            Give(HP_SMALL, 5);
            _sessions.Active = false;
            for (uint i = 0; i < ShopRequestCache.RATE_LIMIT_MAX_REQUESTS; i++)
            {
                Sell(100u + i, 0, HP_SMALL, 1);
            }

            _sessions.Active = true;
            _outbox.Messages.Clear();

            // Act
            Sell(200u, 0, HP_SMALL, 1);

            // Assert
            RecordedClientMessage message = OnlyMessage();
            Assert.AreEqual(RejectedRateLimited.MessageTypeId, message.MessageTypeId);
            Assert.AreEqual(200u, BinaryPrimitives.ReadUInt32LittleEndian(message.Body));
            Assert.IsFalse(SellItemCalled);
            Assert.AreEqual(5, Slot(0).Quantity);

            // Not cached: once the window has passed the same request id runs.
            _outbox.Messages.Clear();
            _clock.Advance(ShopRequestCache.RATE_LIMIT_WINDOW_SECONDS);
            Sell(200u, 0, HP_SMALL, 1);
            Assert.AreEqual(2u, ReadResult(OnlyMessage()).GoldEarned);
        }

        [TestCase(0)]
        [TestCase(9)]
        [TestCase(11)]
        public void test_sell_malformed_body_warns_no_reply_and_does_not_touch_cache(int length)
        {
            Give(HP_SMALL, 5);

            for (int i = 0; i <= ShopRequestCache.RATE_LIMIT_MAX_REQUESTS; i++)
            {
                LogAssert.Expect(LogType.Warning, MalformedWarning);
                SendBody(new byte[length]);
            }

            Assert.AreEqual(0, _outbox.Messages.Count, "no reply");

            // Eleven malformed bodies did not count toward the rate limit.
            Sell(80u, 0, HP_SMALL, 1);
            Assert.AreEqual(2u, ReadResult(OnlyMessage()).GoldEarned);
        }

        [Test]
        public void test_sell_null_argument_throws()
        {
            ValidatedNpcShopCatalog catalog = NpcShopTestCatalog.Empty();
            var persistence = new ScriptedPurchasePersistence();
            var completions = new TickCompletionQueue();
            Assert.Throws<ArgumentNullException>(() => new NpcShopService(null, _inventory, _items, _currency, _currency, catalog, persistence, completions, _cache, _outbox, _inFlight));
            Assert.Throws<ArgumentNullException>(() => new NpcShopService(_sessions, null, _items, _currency, _currency, catalog, persistence, completions, _cache, _outbox, _inFlight));
            Assert.Throws<ArgumentNullException>(() => new NpcShopService(_sessions, _inventory, null, _currency, _currency, catalog, persistence, completions, _cache, _outbox, _inFlight));
            Assert.Throws<ArgumentNullException>(() => new NpcShopService(_sessions, _inventory, _items, null, _currency, catalog, persistence, completions, _cache, _outbox, _inFlight));
            Assert.Throws<ArgumentNullException>(() => new NpcShopService(_sessions, _inventory, _items, _currency, null, catalog, persistence, completions, _cache, _outbox, _inFlight));
            Assert.Throws<ArgumentNullException>(() => new NpcShopService(_sessions, _inventory, _items, _currency, _currency, null, persistence, completions, _cache, _outbox, _inFlight));
            Assert.Throws<ArgumentNullException>(() => new NpcShopService(_sessions, _inventory, _items, _currency, _currency, catalog, null, completions, _cache, _outbox, _inFlight));
            Assert.Throws<ArgumentNullException>(() => new NpcShopService(_sessions, _inventory, _items, _currency, _currency, catalog, persistence, null, _cache, _outbox, _inFlight));
            Assert.Throws<ArgumentNullException>(() => new NpcShopService(_sessions, _inventory, _items, _currency, _currency, catalog, persistence, completions, null, _outbox, _inFlight));
            Assert.Throws<ArgumentNullException>(() => new NpcShopService(_sessions, _inventory, _items, _currency, _currency, catalog, persistence, completions, _cache, null, _inFlight));
            Assert.Throws<ArgumentNullException>(() => new NpcShopService(_sessions, _inventory, _items, _currency, _currency, catalog, persistence, completions, _cache, _outbox, null));
        }
    }
}
#endif
