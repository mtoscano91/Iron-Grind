#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using IronGrind.CharacterPersistence;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.InventorySystem;
using IronGrind.ItemDatabase;
using IronGrind.Networking;
using IronGrind.NpcInteraction;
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
    /// NPC Shop Story 006: <see cref="NpcShopService.HandleBuy"/> over the real <see cref="InventoryService"/>,
    /// <see cref="CurrencySystem"/>, <see cref="ShopRequestCache"/> and <see cref="TickCompletionQueue"/>, with a
    /// scripted purchase store (npc-shop.md CR-SHOP-2, CR-SHOP-5, F-NS-1; TR-shop-003; ADR-001 A2; AC-NS-03, 07 to 14,
    /// 31, 32, 34, 37). Covers the cache flow (AC-0), the pre-gold rejections (AC-1, AC-2), the happy path and its
    /// write order (AC-3), the F-NS-1 vectors (AC-4), async completion and the <c>CompletePurchase</c> retry (AC-5),
    /// the interim failure branches (AC-5b), infinite stock and session replace (AC-6) and the gold sync event (AC-7).
    /// </summary>
    [TestFixture]
    internal sealed class NpcShop_Buy_Tests
    {
        private const uint CLIENT = 3u;
        private const byte MAX_ENHANCEMENT = 10;
        private const int STACK_LIMIT = 99;
        private const long FIRST_PURCHASE_ID = 500L;

        private const uint HP_SMALL = 101u;
        private const uint HP_LARGE = 102u;
        private const uint BRONZE_SCROLL = 301u;
        private const uint DARK_STEEL_SCROLL = 303u;
        private const uint IRON_SWORD = 201u;

        // Shop prices from the GDD vectors (AC-NS-08).
        private const uint HP_SMALL_PRICE = 3u;
        private const uint HP_LARGE_PRICE = 30u;
        private const uint BRONZE_SCROLL_PRICE = 90u;
        private const uint DARK_STEEL_SCROLL_PRICE = 350u;

        private const uint RICH = 10_000u;

        private static readonly CharacterID Player = new CharacterID(2001u);
        private static readonly Regex MalformedWarning = new Regex("InboundMessageMalformed");
        private static readonly Regex BeginFailedError = new Regex("BuyBeginPurchaseFailed");
        private static readonly Regex GrantFailedError = new Regex("BuyGrantFailed");
        private static readonly Regex CompleteFailedError = new Regex("BuyCompletePurchaseFailed");
        private static readonly Regex BeginThrewError = new Regex("BuyBeginPurchaseThrew");
        private static readonly Regex SpendFailedError = new Regex("BuySpendFailed");
        private static readonly Regex GoldStateMissingError = new Regex("BuyGoldStateMissing");
        private static readonly Regex CurrencyNotRegisteredError = new Regex(@"\[CurrencySystem\] TrySpendGold: .* is not a registered character");
        private static readonly Regex CallbackThrewError = new Regex(@"\[TickCompletionQueue\] Completion callback threw");

        private readonly List<ItemDefinition> _definitions = new List<ItemDefinition>();
        private readonly List<GoldSyncEventArgs> _goldEvents = new List<GoldSyncEventArgs>();
        private FakeItemDatabase _items;
        private RecordingInventoryDecorator _inventory;
        private CurrencySystem _currency;
        private StubNpcSessions _sessions;
        private ManualClock _clock;
        private ShopRequestCache _cache;
        private RecordingClientMessageOutbox _outbox;
        private ScriptedPurchasePersistence _persistence;
        private TickCompletionQueue _completions;
        private ValidatedNpcShopCatalog _catalog;
        private NpcShopService _service;
        private uint _tick;

        [SetUp]
        public void SetUp()
        {
            _items = new FakeItemDatabase();
            AddItem(HP_SMALL, "HP Potion (Small)", ItemCategory.Consumable);
            AddItem(HP_LARGE, "HP Potion (Large)", ItemCategory.Consumable);
            AddItem(BRONZE_SCROLL, "Bronze Enhancement Scroll", ItemCategory.Consumable);
            AddItem(DARK_STEEL_SCROLL, "Dark Steel Enhancement Scroll", ItemCategory.Consumable);
            AddItem(IRON_SWORD, "Iron Sword", ItemCategory.Equipment, true, 1);

            var realInventory = new InventoryService(_items, () => 0u, MAX_ENHANCEMENT);
            realInventory.RegisterCharacter(Player);
            _inventory = new RecordingInventoryDecorator(realInventory);

            _currency = new CurrencySystem();
            _currency.RegisterCharacter(Player, RICH);
            _goldEvents.Clear();
            _currency.OnGoldSync += args => _goldEvents.Add(args);

            _sessions = new StubNpcSessions();
            _clock = new ManualClock();
            _cache = new ShopRequestCache(() => _clock.Now);
            _outbox = new RecordingClientMessageOutbox();
            _persistence = new ScriptedPurchasePersistence { AutoBeginPurchaseId = FIRST_PURCHASE_ID };
            _completions = new TickCompletionQueue();
            _tick = 0u;
            _catalog = MakeCatalog(NpcShopCatalog.QUANTITY_CAP_DEFAULT);
            _service = CreateService(_sessions, _catalog);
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

        private void AddItem(uint id, string name, ItemCategory category, bool upgradeable = false, int stackLimit = STACK_LIMIT)
        {
            ItemDefinition definition = ItemDefinitionBuilder.Build(id, name, category, 1, upgradeable, stackLimit);
            _definitions.Add(definition);
            _items.Add(definition);
        }

        private static ValidatedNpcShopCatalog MakeCatalog(int quantityCap)
        {
            return NpcShopTestCatalog.Make(quantityCap,
                (HP_SMALL, HP_SMALL_PRICE, GoldTransactionReason.ItemPurchase),
                (HP_LARGE, HP_LARGE_PRICE, GoldTransactionReason.ItemPurchase),
                (BRONZE_SCROLL, BRONZE_SCROLL_PRICE, GoldTransactionReason.ScrollPurchase),
                (DARK_STEEL_SCROLL, DARK_STEEL_SCROLL_PRICE, GoldTransactionReason.ScrollPurchase));
        }

        private NpcShopService CreateService(INpcInteractionSessions sessions, ValidatedNpcShopCatalog catalog)
        {
            return new NpcShopService(sessions, _inventory, _items, _currency, _currency, catalog, _persistence,
                _completions, _cache, _outbox);
        }

        private void SetBalance(uint balance)
        {
            _currency = new CurrencySystem();
            _currency.RegisterCharacter(Player, balance);
            _goldEvents.Clear();
            _currency.OnGoldSync += args => _goldEvents.Add(args);
            _service = CreateService(_sessions, _catalog);
        }

        private void Buy(uint requestId, uint itemId, int quantity)
        {
            Span<byte> body = stackalloc byte[BuyRequest.BodySize];
            new BuyRequest(requestId, itemId, (byte)quantity).Write(body);
            SendBody(body);
        }

        private void SendBody(ReadOnlySpan<byte> body)
        {
            var context = new InboundRequestContext(CLIENT, new EntityID(77u), Player, BuyRequest.MessageTypeId, 1u, 1u, false);
            _service.HandleBuy(context, body);
        }

        /// <summary>Drains the completion queue once (one tick).</summary>
        private void Drain()
        {
            _completions.Drain(++_tick);
        }

        /// <summary>Drains until nothing is tracked (bounded).</summary>
        private void DrainAll()
        {
            for (int i = 0; i < 10 && _completions.InFlightCount > 0; i++)
            {
                Drain();
            }

            Assert.AreEqual(0, _completions.InFlightCount, "the queue settled");
        }

        private uint Balance => _currency.GetBalance(Player);

        private int CountOf(uint itemId)
        {
            int total = 0;
            for (int i = 0; i < InventoryConstants.INVENTORY_SLOT_COUNT; i++)
            {
                InventorySlot slot = _inventory.GetSlot(Player, i);
                if (!slot.IsEmpty && slot.ItemId == new ItemID(itemId))
                {
                    total += slot.Quantity;
                }
            }

            return total;
        }

        private bool PickupCalled => _inventory.Calls.Contains("Pickup");

        private RecordedClientMessage OnlyMessage()
        {
            Assert.AreEqual(1, _outbox.Messages.Count, "exactly one reply");
            return _outbox.Messages[0];
        }

        private static BuyResult ReadResult(RecordedClientMessage message)
        {
            Assert.AreEqual(BuyResult.MessageTypeId, message.MessageTypeId, "a BuyResult");
            Assert.IsTrue(BuyResult.TryRead(message.Body, out BuyResult result));
            return result;
        }

        private void AssertOnlyRejection(ushort expectedType, uint requestId)
        {
            RecordedClientMessage message = OnlyMessage();
            Assert.AreEqual(expectedType, message.MessageTypeId);
            Assert.AreEqual(NpcShopService.REJECTION_BODY_BYTES, message.Body.Length);
            Assert.AreEqual(requestId, BitConverter.ToUInt32(message.Body, 0), "the rejection echoes the requestId");
            Assert.IsTrue(message.IsCapExempt, "every shop reply is cap-exempt");
        }

        private void AssertNothingChanged(uint balanceBefore)
        {
            Assert.AreEqual(balanceBefore, Balance, "gold unchanged");
            Assert.AreEqual(0, _goldEvents.Count, "no gold call succeeded");
            Assert.AreEqual(0, _persistence.StoreCalls, "the store was not called");
            Assert.IsFalse(PickupCalled, "the bag was not touched");
        }

        // ---- AC-0: cache flow ----

        [Test]
        public void test_buy_malformed_body_logs_warning_and_sends_nothing()
        {
            // Arrange
            var body = new byte[BuyRequest.BodySize - 1];
            LogAssert.Expect(LogType.Warning, MalformedWarning);

            // Act
            SendBody(body);

            // Assert
            Assert.AreEqual(0, _outbox.Messages.Count);
            AssertNothingChanged(RICH);
        }

        [Test]
        public void test_buy_malformed_body_does_not_reach_the_cache()
        {
            // Arrange: eleven malformed bodies would trip the rate limit if they were counted.
            for (int i = 0; i <= ShopRequestCache.RATE_LIMIT_MAX_REQUESTS; i++)
            {
                LogAssert.Expect(LogType.Warning, MalformedWarning);
                SendBody(new byte[BuyRequest.BodySize + 1]);
            }

            // Act
            Buy(1u, HP_SMALL, 1);
            DrainAll();

            // Assert
            Assert.AreEqual(HP_SMALL, ReadResult(OnlyMessage()).ItemId);
        }

        [Test]
        public void test_buy_repeat_of_rejection_returns_cached_bytes_without_rerunning()
        {
            // Arrange
            _sessions.Active = false;
            Buy(10u, HP_SMALL, 1);
            _sessions.Active = true; // a rerun would now succeed

            // Act
            Buy(10u, HP_SMALL, 1);

            // Assert
            Assert.AreEqual(2, _outbox.Messages.Count);
            Assert.AreEqual(RejectedNoNPCSession.MessageTypeId, _outbox.Messages[1].MessageTypeId);
            CollectionAssert.AreEqual(_outbox.Messages[0].Body, _outbox.Messages[1].Body);
            AssertNothingChanged(RICH);
        }

        [Test]
        public void test_buy_repeat_of_success_returns_cached_result_and_debits_once()
        {
            // Arrange
            Buy(11u, HP_LARGE, 2);
            DrainAll();

            // Act
            Buy(11u, HP_LARGE, 2);
            DrainAll();

            // Assert
            Assert.AreEqual(2, _outbox.Messages.Count);
            Assert.AreEqual(BuyResult.MessageTypeId, _outbox.Messages[1].MessageTypeId);
            CollectionAssert.AreEqual(_outbox.Messages[0].Body, _outbox.Messages[1].Body);
            Assert.AreEqual(RICH - 2 * HP_LARGE_PRICE, Balance, "debited once");
            Assert.AreEqual(1, _persistence.Begins.Count);
            Assert.AreEqual(1, _persistence.Completes.Count);
            Assert.AreEqual(2, CountOf(HP_LARGE));
        }

        [Test]
        public void test_buy_duplicate_while_begin_in_flight_gets_nothing()
        {
            // Arrange: BeginPurchase stays pending.
            _persistence.AutoBeginPurchaseId = null;
            Buy(12u, HP_SMALL, 1);

            // Act
            Buy(12u, HP_SMALL, 1);
            Drain();

            // Assert
            Assert.AreEqual(0, _outbox.Messages.Count, "no reply to either while in flight");
            Assert.AreEqual(1, _persistence.Begins.Count);
            Assert.AreEqual(RICH - HP_SMALL_PRICE, Balance, "debited once");
        }

        [Test]
        public void test_buy_over_rate_limit_rejected_not_cached()
        {
            // Arrange
            _sessions.Active = false; // cheap rejections fill the window
            for (uint i = 0; i < ShopRequestCache.RATE_LIMIT_MAX_REQUESTS; i++)
            {
                Buy(100u + i, HP_SMALL, 1);
            }

            _outbox.Messages.Clear();
            _sessions.Active = true;

            // Act
            Buy(200u, HP_SMALL, 1);
            _clock.Advance(ShopRequestCache.RATE_LIMIT_WINDOW_SECONDS);
            Buy(200u, HP_SMALL, 1);
            DrainAll();

            // Assert
            Assert.AreEqual(2, _outbox.Messages.Count);
            Assert.AreEqual(RejectedRateLimited.MessageTypeId, _outbox.Messages[0].MessageTypeId);
            Assert.AreEqual(BuyResult.MessageTypeId, _outbox.Messages[1].MessageTypeId, "the limited request was not cached");
        }

        [Test]
        public void test_buy_exception_before_track_abandons_entry_and_retry_runs()
        {
            // Arrange
            _persistence.BeginException = new InvalidOperationException("no write queue");
            LogAssert.Expect(LogType.Error, BeginThrewError);

            // Act
            Assert.Throws<InvalidOperationException>(() => Buy(13u, HP_SMALL, 1));
            Buy(13u, HP_SMALL, 1);
            DrainAll();

            // Assert
            Assert.AreEqual(2, _persistence.Begins.Count, "the retry ran");
            Assert.AreEqual(HP_SMALL, ReadResult(OnlyMessage()).ItemId);
        }

        // ---- AC-1: rejections before gold ----

        [Test]
        public void test_buy_no_session_rejected_no_npc_session()
        {
            _sessions.Active = false;

            Buy(20u, HP_SMALL, 1);

            AssertOnlyRejection(RejectedNoNPCSession.MessageTypeId, 20u);
            AssertNothingChanged(RICH);
        }

        [TestCase(0)]
        [TestCase(100)]
        [TestCase(255)]
        public void test_buy_quantity_outside_default_cap_rejected_invalid_quantity(int quantity)
        {
            Buy(21u, HP_SMALL, quantity);

            AssertOnlyRejection(RejectedInvalidQuantity.MessageTypeId, 21u);
            AssertNothingChanged(RICH);
        }

        [Test]
        public void test_buy_quantity_at_default_cap_accepted()
        {
            Buy(22u, HP_SMALL, NpcShopCatalog.QUANTITY_CAP_DEFAULT);
            DrainAll();

            Assert.AreEqual((byte)NpcShopCatalog.QUANTITY_CAP_DEFAULT, ReadResult(OnlyMessage()).Quantity);
        }

        [Test]
        public void test_buy_lowered_quantity_cap_rejects_cap_plus_one_accepts_cap()
        {
            // Arrange
            const int cap = 5;
            _service = CreateService(_sessions, MakeCatalog(cap));

            // Act
            Buy(23u, HP_SMALL, cap + 1);
            Buy(24u, HP_SMALL, cap);
            DrainAll();

            // Assert
            Assert.AreEqual(2, _outbox.Messages.Count);
            Assert.AreEqual(RejectedInvalidQuantity.MessageTypeId, _outbox.Messages[0].MessageTypeId);
            Assert.AreEqual((byte)cap, ReadResult(_outbox.Messages[1]).Quantity);
        }

        [Test]
        public void test_buy_equipment_item_rejected_not_in_catalog()
        {
            Buy(25u, IRON_SWORD, 1);

            AssertOnlyRejection(RejectedItemNotInCatalog.MessageTypeId, 25u);
            AssertNothingChanged(RICH);
        }

        [Test]
        public void test_buy_unknown_item_id_rejected_not_in_catalog()
        {
            Buy(26u, 9999u, 1);

            AssertOnlyRejection(RejectedItemNotInCatalog.MessageTypeId, 26u);
            AssertNothingChanged(RICH);
        }

        [Test]
        public void test_buy_check_order_session_before_quantity()
        {
            _sessions.Active = false;

            Buy(27u, IRON_SWORD, 0);

            AssertOnlyRejection(RejectedNoNPCSession.MessageTypeId, 27u);
        }

        [Test]
        public void test_buy_check_order_quantity_before_catalog()
        {
            Buy(28u, IRON_SWORD, 0);

            AssertOnlyRejection(RejectedInvalidQuantity.MessageTypeId, 28u);
        }

        // ---- AC-2: funds ----

        [Test]
        public void test_buy_zero_balance_rejected_insufficient_funds()
        {
            SetBalance(0u);

            Buy(30u, HP_SMALL, 1);

            AssertOnlyRejection(RejectedInsufficientFunds.MessageTypeId, 30u);
            Assert.AreEqual(0u, Balance);
            Assert.AreEqual(0, _persistence.StoreCalls);
        }

        [Test]
        public void test_buy_one_gold_short_rejected_insufficient_funds_balance_unchanged()
        {
            // Arrange: price × qty − 1 (AC-NS-14, the stale-selector race).
            uint balance = HP_LARGE_PRICE * 3u - 1u;
            SetBalance(balance);

            // Act
            Buy(31u, HP_LARGE, 3);

            // Assert
            AssertOnlyRejection(RejectedInsufficientFunds.MessageTypeId, 31u);
            Assert.AreEqual(balance, Balance);
            Assert.AreEqual(0, _persistence.StoreCalls);
            Assert.IsFalse(PickupCalled);
        }

        [Test]
        public void test_buy_total_over_uint_max_rejected_insufficient_funds_without_gold_call()
        {
            // Arrange: price × 2 overflows a uint.
            _service = CreateService(_sessions, NpcShopTestCatalog.Make(NpcShopCatalog.QUANTITY_CAP_DEFAULT,
                (HP_SMALL, uint.MaxValue / 2u + 1u, GoldTransactionReason.ItemPurchase)));

            // Act
            Buy(33u, HP_SMALL, 2);

            // Assert
            AssertOnlyRejection(RejectedInsufficientFunds.MessageTypeId, 33u);
            AssertNothingChanged(RICH);
        }

        [Test]
        public void test_buy_exact_balance_succeeds_to_zero()
        {
            SetBalance(HP_LARGE_PRICE * 3u);

            Buy(32u, HP_LARGE, 3);
            DrainAll();

            Assert.AreEqual(0u, ReadResult(OnlyMessage()).NewGoldBalance);
            Assert.AreEqual(0u, Balance);
        }

        // ---- AC-3: happy path ----

        [Test]
        public void test_buy_happy_path_begin_purchase_gets_record_and_post_debit_state()
        {
            // Arrange
            _persistence.AutoBeginPurchaseId = null;

            // Act
            Buy(40u, BRONZE_SCROLL, 2);

            // Assert: the write was issued on the request tick, after the in-memory debit.
            Assert.AreEqual(1, _persistence.Begins.Count);
            RecordedBeginPurchase begin = _persistence.Begins[0];
            Assert.IsTrue(_currency.TryGetState(Player, out uint balance, out uint version));
            Assert.AreEqual(RICH - 2 * BRONZE_SCROLL_PRICE, balance);
            Assert.AreEqual(Player, begin.CharId);
            Assert.AreEqual(balance, begin.GoldBalance, "the in-memory balance after the debit");
            Assert.AreEqual(version, begin.GoldVersion, "the in-memory version after the debit");
            Assert.AreEqual(0L, begin.Record.Id, "a new record");
            Assert.AreEqual(Player, begin.Record.CharId);
            Assert.AreEqual(40u, begin.Record.RequestId);
            Assert.AreEqual(BRONZE_SCROLL, begin.Record.ItemId);
            Assert.AreEqual(2, begin.Record.Quantity);
            Assert.AreEqual(2 * BRONZE_SCROLL_PRICE, begin.Record.TotalCost);
            Assert.AreEqual(PendingPurchaseState.GoldDebited, begin.Record.State);
            Assert.IsFalse(PickupCalled, "no grant before the record is durable");
            Assert.AreEqual(0, _outbox.Messages.Count);
        }

        [Test]
        public void test_buy_happy_path_grants_replies_and_completes_purchase()
        {
            // Act
            Buy(41u, HP_SMALL, 7);
            DrainAll();

            // Assert
            BuyResult result = ReadResult(OnlyMessage());
            Assert.AreEqual(41u, result.RequestId);
            Assert.AreEqual(HP_SMALL, result.ItemId);
            Assert.AreEqual((byte)7, result.Quantity);
            Assert.AreEqual(RICH - 7 * HP_SMALL_PRICE, result.NewGoldBalance);
            Assert.IsTrue(_outbox.Messages[0].IsCapExempt);
            Assert.AreEqual(RICH - 7 * HP_SMALL_PRICE, Balance);
            Assert.AreEqual(7, CountOf(HP_SMALL), "the bag holds the quantity bought");
            Assert.AreEqual(1, _persistence.Completes.Count);
            Assert.AreEqual(FIRST_PURCHASE_ID, _persistence.Completes[0].PurchaseId, "the record from BeginPurchase is deleted");
            Assert.AreEqual(Player, _persistence.Completes[0].CharId);
        }

        [Test]
        public void test_buy_adds_to_existing_stack()
        {
            _inventory.Pickup(Player, new ItemID(HP_SMALL), 5);
            _inventory.Calls.Clear();

            Buy(42u, HP_SMALL, 4);
            DrainAll();

            Assert.AreEqual(9, CountOf(HP_SMALL));
        }

        // ---- AC-4: F-NS-1 vectors ----

        [TestCase(BRONZE_SCROLL, 1, 90u)]
        [TestCase(HP_SMALL, 99, 297u)]
        [TestCase(DARK_STEEL_SCROLL, 3, 1050u)]
        [TestCase(HP_LARGE, 1, 30u)]
        public void test_buy_f_ns_1_vectors_debit_price_times_quantity(uint itemId, int quantity, uint expectedDebit)
        {
            Buy(50u, itemId, quantity);
            DrainAll();

            BuyResult result = ReadResult(OnlyMessage());
            Assert.AreEqual(expectedDebit, RICH - result.NewGoldBalance);
            Assert.AreEqual(expectedDebit, RICH - Balance);
            Assert.AreEqual(expectedDebit, _persistence.Begins[0].Record.TotalCost);
        }

        // ---- AC-5: async and CompletePurchase ----

        [Test]
        public void test_buy_result_waits_for_begin_purchase_completion()
        {
            // Arrange
            _persistence.AutoBeginPurchaseId = null;
            Buy(60u, HP_SMALL, 1);
            Drain();
            Assert.AreEqual(0, _outbox.Messages.Count, "no result before BeginPurchase completes");
            Assert.IsFalse(PickupCalled);

            // Act
            _persistence.FinishBegin(0, PendingPurchaseResult.Success, 77L);
            DrainAll();

            // Assert
            Assert.AreEqual(60u, ReadResult(OnlyMessage()).RequestId);
            Assert.AreEqual(77L, _persistence.Completes[0].PurchaseId);
        }

        [Test]
        public void test_buy_result_sent_before_complete_purchase_resolves()
        {
            // Act: the tick that delivers BeginPurchase.
            Buy(61u, HP_SMALL, 1);
            Drain();

            // Assert: the reply is out and CompletePurchase was only issued, not yet handled.
            Assert.AreEqual(61u, ReadResult(OnlyMessage()).RequestId);
            Assert.AreEqual(1, _persistence.Completes.Count);
            Assert.AreEqual(1, _completions.InFlightCount, "CompletePurchase is still tracked");
            DrainAll();
        }

        [TestCase(CharacterSaveResult.DatabaseError)]
        [TestCase(CharacterSaveResult.OutcomeUnknown)]
        public void test_buy_complete_purchase_failure_retried_once_then_succeeds_without_error(CharacterSaveResult firstResult)
        {
            _persistence.CompleteResults.Enqueue(firstResult);

            Buy(62u, HP_SMALL, 1);
            DrainAll();

            Assert.AreEqual(2, _persistence.Completes.Count, "one retry");
            Assert.AreEqual(_persistence.Completes[0], _persistence.Completes[1], "same arguments");
            Assert.AreEqual(62u, ReadResult(OnlyMessage()).RequestId);
        }

        [Test]
        public void test_buy_complete_purchase_fails_twice_keeps_result_and_logs_one_error()
        {
            // Arrange
            _persistence.CompleteResults.Enqueue(CharacterSaveResult.DatabaseError);
            _persistence.CompleteResults.Enqueue(CharacterSaveResult.DatabaseError);
            LogAssert.Expect(LogType.Error, CompleteFailedError);

            // Act
            Buy(63u, HP_SMALL, 2);
            DrainAll();

            // Assert
            Assert.AreEqual(NpcShopService.COMPLETE_PURCHASE_ATTEMPTS, _persistence.Completes.Count, "exactly two calls");
            Assert.AreEqual(63u, ReadResult(OnlyMessage()).RequestId, "the result stands");
            Assert.AreEqual(2, CountOf(HP_SMALL), "the item stays granted");
        }

        [Test]
        public void test_buy_result_enqueued_before_complete_purchase_called()
        {
            // Arrange: record the outbox size at the moment CompletePurchase is called.
            int messagesAtComplete = -1;
            _persistence.OnCompletePurchase = () => messagesAtComplete = _outbox.Messages.Count;

            // Act
            Buy(64u, HP_SMALL, 1);
            DrainAll();

            // Assert
            Assert.AreEqual(1, messagesAtComplete, "BuyResult was already enqueued when CompletePurchase was called");
        }

        [Test]
        public void test_buy_complete_purchase_throws_twice_retried_then_one_error_result_stands()
        {
            // Arrange
            _persistence.CompleteThrows.Enqueue(new InvalidOperationException("no write queue"));
            _persistence.CompleteThrows.Enqueue(new InvalidOperationException("no write queue"));
            LogAssert.Expect(LogType.Error, CompleteFailedError);

            // Act
            Buy(65u, HP_SMALL, 1);
            DrainAll();

            // Assert
            Assert.AreEqual(NpcShopService.COMPLETE_PURCHASE_ATTEMPTS, _persistence.Completes.Count);
            Assert.AreEqual(65u, ReadResult(OnlyMessage()).RequestId);
        }

        [Test]
        public void test_buy_complete_purchase_faulted_task_retried_once_then_succeeds()
        {
            // Arrange
            _persistence.CompleteFaults.Enqueue(new TimeoutException("store timeout"));

            // Act
            Buy(66u, HP_SMALL, 1);
            DrainAll();

            // Assert
            Assert.AreEqual(2, _persistence.Completes.Count, "one retry after the faulted task");
            Assert.AreEqual(66u, ReadResult(OnlyMessage()).RequestId);
        }

        [Test]
        public void test_buy_result_reports_balance_at_debit_time()
        {
            // Arrange: gold changes between the debit and the BeginPurchase completion.
            _persistence.AutoBeginPurchaseId = null;
            Buy(67u, HP_LARGE, 1);
            _currency.AddGold(Player, 5u, GoldTransactionReason.AdminAdjust);

            // Act
            _persistence.FinishBegin(0, PendingPurchaseResult.Success, 90L);
            DrainAll();

            // Assert
            Assert.AreEqual(RICH - HP_LARGE_PRICE, ReadResult(OnlyMessage()).NewGoldBalance, "AC-NS-07: prior − cost");
            Assert.AreEqual(RICH - HP_LARGE_PRICE + 5u, Balance, "the later change is reported by its own gold sync");
        }

        [Test]
        public void test_buy_second_purchase_passes_newer_gold_version_and_balance()
        {
            // Act
            Buy(68u, HP_SMALL, 1);
            DrainAll();
            Buy(69u, HP_SMALL, 2);
            DrainAll();

            // Assert
            Assert.AreEqual(2, _persistence.Begins.Count);
            Assert.Greater(_persistence.Begins[1].GoldVersion, _persistence.Begins[0].GoldVersion);
            Assert.AreEqual(RICH - 3 * HP_SMALL_PRICE, _persistence.Begins[1].GoldBalance);
        }

        // ---- AC-5b: interim failure branches (Story 007 replaces) ----

        [TestCase(PendingPurchaseResult.DatabaseError)]
        [TestCase(PendingPurchaseResult.OutcomeUnknown)]
        public void test_buy_begin_purchase_failure_logs_error_no_reply_and_entry_abandoned(PendingPurchaseResult failure)
        {
            // Arrange
            _persistence.AutoBeginPurchaseId = null;
            Buy(70u, HP_SMALL, 1);
            LogAssert.Expect(LogType.Error, BeginFailedError);

            // Act
            _persistence.FinishBegin(0, failure, 0L);
            DrainAll();

            // Assert
            Assert.AreEqual(0, _outbox.Messages.Count, "no reply");
            Assert.IsFalse(PickupCalled, "no grant");
            Assert.AreEqual(0, _persistence.Completes.Count);

            // A repeat runs again (abandoned, not in flight).
            _persistence.AutoBeginPurchaseId = FIRST_PURCHASE_ID;
            Buy(70u, HP_SMALL, 1);
            Assert.AreEqual(2, _persistence.Begins.Count);
            DrainAll();
            Assert.AreEqual(70u, ReadResult(OnlyMessage()).RequestId, "the retry ran to a result");
        }

        [Test]
        public void test_buy_begin_purchase_faulted_task_logs_error_no_reply_and_entry_abandoned()
        {
            // Arrange
            _persistence.AutoBeginPurchaseId = null;
            Buy(72u, HP_SMALL, 1);
            LogAssert.Expect(LogType.Error, BeginFailedError);

            // Act
            _persistence.Begins[0].Source.SetException(new InvalidOperationException("connection lost"));
            DrainAll();

            // Assert
            Assert.AreEqual(0, _outbox.Messages.Count);
            Assert.IsFalse(PickupCalled);
            _persistence.AutoBeginPurchaseId = FIRST_PURCHASE_ID;
            Buy(72u, HP_SMALL, 1);
            DrainAll();
            Assert.AreEqual(72u, ReadResult(OnlyMessage()).RequestId, "the retry ran");
        }

        [Test]
        public void test_buy_pickup_throws_in_completion_abandons_entry()
        {
            // Arrange
            _inventory.PickupException = new InvalidOperationException("bag corrupted");
            LogAssert.Expect(LogType.Error, CallbackThrewError);

            // Act
            Buy(73u, HP_SMALL, 1);
            DrainAll();

            // Assert
            Assert.AreEqual(0, _outbox.Messages.Count, "no reply");
            Assert.AreEqual(0, _persistence.Completes.Count, "not granted, the record stays");
            _inventory.PickupException = null;
            Buy(73u, HP_SMALL, 1);
            DrainAll();
            Assert.AreEqual(73u, ReadResult(OnlyMessage()).RequestId, "the entry was abandoned, the retry ran");
        }

        [Test]
        public void test_buy_spend_failure_other_than_funds_logs_error_no_reply_and_entry_abandoned()
        {
            // Arrange: the currency does not know the character (CharacterNotFound).
            _currency = new CurrencySystem();
            _service = CreateService(_sessions, _catalog);
            LogAssert.Expect(LogType.Error, CurrencyNotRegisteredError);
            LogAssert.Expect(LogType.Error, SpendFailedError);

            // Act
            Buy(74u, HP_SMALL, 1);

            // Assert
            Assert.AreEqual(0, _outbox.Messages.Count, "no reply");
            Assert.AreEqual(0, _persistence.StoreCalls);
            _currency.RegisterCharacter(Player, RICH);
            Buy(74u, HP_SMALL, 1);
            DrainAll();
            Assert.AreEqual(74u, ReadResult(OnlyMessage()).RequestId, "the retry ran");
        }

        [Test]
        public void test_buy_gold_state_missing_logs_error_no_record_no_reply()
        {
            // Arrange
            _service = new NpcShopService(_sessions, _inventory, _items, _currency, new MissingCurrencyState(), _catalog,
                _persistence, _completions, _cache, _outbox);
            LogAssert.Expect(LogType.Error, GoldStateMissingError);

            // Act
            Buy(75u, HP_SMALL, 1);

            // Assert
            Assert.AreEqual(0, _outbox.Messages.Count, "no reply");
            Assert.AreEqual(0, _persistence.Begins.Count, "no record written");
            Assert.AreEqual(RICH - HP_SMALL_PRICE, Balance, "the debit stands (Story 007 territory)");
        }

        [Test]
        public void test_buy_session_ends_before_begin_completes_still_grants_and_replies()
        {
            // Arrange
            _persistence.AutoBeginPurchaseId = null;
            Buy(76u, HP_SMALL, 2);
            _sessions.Active = false;
            _service.NotifySessionEnded(Player);

            // Act
            _persistence.FinishBegin(0, PendingPurchaseResult.Success, 88L);
            DrainAll();

            // Assert
            Assert.AreEqual(76u, ReadResult(OnlyMessage()).RequestId);
            Assert.AreEqual(2, CountOf(HP_SMALL));
            Assert.AreEqual(88L, _persistence.Completes[0].PurchaseId);
        }

        [Test]
        public void test_buy_grant_failure_logs_error_no_reply_and_entry_abandoned()
        {
            // Arrange
            _inventory.FailPickup = true;
            LogAssert.Expect(LogType.Error, GrantFailedError);

            // Act
            Buy(71u, HP_SMALL, 1);
            DrainAll();

            // Assert
            Assert.AreEqual(0, _outbox.Messages.Count, "no reply");
            Assert.AreEqual(0, _persistence.Completes.Count, "the record stays for Story 007 / 008");

            _inventory.FailPickup = false;
            Buy(71u, HP_SMALL, 1);
            DrainAll();
            Assert.AreEqual(71u, ReadResult(OnlyMessage()).RequestId, "the retry ran");
        }

        // ---- AC-6: infinite stock and session replace ----

        [Test]
        public void test_buy_sixth_bronze_scroll_after_five_succeeds()
        {
            for (uint i = 0; i < 6; i++)
            {
                Buy(80u + i, BRONZE_SCROLL, 1);
                DrainAll();
            }

            Assert.AreEqual(6, _outbox.Messages.Count);
            foreach (RecordedClientMessage message in _outbox.Messages)
            {
                Assert.AreEqual(BuyResult.MessageTypeId, message.MessageTypeId);
            }

            Assert.AreEqual(6, CountOf(BRONZE_SCROLL));
            Assert.AreEqual(RICH - 6 * BRONZE_SCROLL_PRICE, Balance);
        }

        [Test]
        public void test_buy_after_enhancement_session_replaced_by_shop_session_succeeds()
        {
            // Arrange: the Story 002 replace (Enhancement NPC, then shop NPC) on the real tracker.
            var tracker = new NpcInteractionSessionTracker(new StubTownHubQuery(), () => _clock.Now, 300.0);
            Assert.AreEqual(NpcInteractionOpenResult.NPCInteractionOpened, tracker.Open(Player, 7u));
            Assert.AreEqual(NpcInteractionOpenResult.NPCInteractionOpened, tracker.Open(Player, 9u));
            _service = CreateService(tracker, _catalog);

            // Act
            Buy(90u, HP_SMALL, 1);
            DrainAll();

            // Assert
            Assert.AreEqual(90u, ReadResult(OnlyMessage()).RequestId);
        }

        // ---- AC-7: gold sync ----

        [TestCase(HP_LARGE, GoldTransactionReason.ItemPurchase)]
        [TestCase(BRONZE_SCROLL, GoldTransactionReason.ScrollPurchase)]
        public void test_buy_raises_one_gold_sync_with_new_balance_and_catalog_reason(uint itemId, GoldTransactionReason reason)
        {
            Buy(95u, itemId, 2);
            DrainAll();

            Assert.AreEqual(1, _goldEvents.Count);
            Assert.AreEqual(ReadResult(OnlyMessage()).NewGoldBalance, _goldEvents[0].NewBalance);
            Assert.AreEqual(Balance, _goldEvents[0].NewBalance);
            Assert.AreEqual(reason, _goldEvents[0].Reason);
        }
    }
}
#endif
