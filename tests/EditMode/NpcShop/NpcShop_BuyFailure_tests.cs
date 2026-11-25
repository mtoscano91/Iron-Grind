#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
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
    /// NPC Shop Story 007: the failure and refund paths of <see cref="NpcShopService.HandleBuy"/> (npc-shop.md CR-SHOP-5
    /// 9d–9e, Edge Cases; TR-shop-003; ADR-001 Decision 3, A2 + addendum; AC-NS-15, AC-NS-36). Real
    /// <see cref="InventoryService"/>, <see cref="CurrencySystem"/> (behind a recording decorator),
    /// <see cref="ShopRequestCache"/> and <see cref="TickCompletionQueue"/>; a scripted purchase store, or the real
    /// <see cref="InMemoryCharacterRecordStore"/> for AC-1. Covers grant failure and the store-first refund (AC-1),
    /// definite Begin failure (AC-2), unknown outcomes and the retry bound (AC-3), refund failure (AC-4), session
    /// close mid-buy (AC-5), partial fit (AC-6), debit with no record (AC-7) and a failed compensation (AC-8), plus
    /// the cache rule D4 and the refund values D5.
    /// </summary>
    [TestFixture]
    internal sealed class NpcShop_BuyFailure_Tests
    {
        private const uint CLIENT = 3u;
        private const byte MAX_ENHANCEMENT = 10;
        private const int STACK_LIMIT = 99;
        private const long FIRST_PURCHASE_ID = 500L;
        private const long PURCHASE_ID = 640L;
        private const uint NPC_ID = 9u;
        private const double SESSION_TTL_SECONDS = 300.0;

        private const uint HP_SMALL = 101u;
        private const uint BRONZE_SCROLL = 301u;
        private const uint IRON_SWORD = 201u;
        private const uint HP_SMALL_PRICE = 3u;
        private const uint BRONZE_SCROLL_PRICE = 90u;
        private const int BAG_SLOTS = InventoryConstants.INVENTORY_SLOT_COUNT;

        private const uint RICH = 10_000u;
        private const string SPEND = "TrySpendGold";
        private const string REFUND_CREDIT = "AddGold:CompensatingRefund";

        private static readonly CharacterID Player = new CharacterID(2001u);
        private static readonly AccountID Account = new AccountID(7u);
        private static readonly DateTime StoreNow = new DateTime(2026, 11, 23, 8, 0, 0, DateTimeKind.Utc);

        private static readonly Regex BeginFailedError = new Regex("BuyBeginPurchaseFailed");
        private static readonly Regex BeginRetryWarning = new Regex("BuyBeginPurchaseRetry");
        private static readonly Regex BeginExhaustedError = new Regex(
            @"CRITICAL BuyBeginPurchaseExhausted: charId=CharacterID\(2001\) requestId=\d+ itemId=101 totalCost=3 attempts=5 last=");
        private static readonly Regex BeginThrewError = new Regex("BuyBeginPurchaseThrew");
        private static readonly Regex GoldStateMissingError = new Regex("BuyGoldStateMissing");
        private static readonly Regex RefundRetryWarning = new Regex("BuyRefundRetry");
        private static readonly Regex RefundExhaustedError = new Regex(
            @"CRITICAL BuyRefundExhausted: charId=CharacterID\(2001\) requestId=\d+ purchaseId=500 totalCost=3 attempts=5 last=result OutcomeUnknown");
        private static readonly Regex RefundFailedError = new Regex(
            @"CRITICAL BuyRefundFailed: charId=CharacterID\(2001\) requestId=\d+ purchaseId=\d+ totalCost=3 (result (DatabaseError|CharacterNotFound)|gold state unreadable) ");
        private static readonly Regex CompensationFailedError = new Regex(
            @"CRITICAL BuyCompensationFailed: charId=CharacterID\(2001\) requestId=\d+ totalCost=3 error=CharacterNotFound branch=");
        private static readonly Regex GrantFailedWarning = new Regex("BuyGrantFailed");
        private static readonly Regex GrantThrewError = new Regex(
            @"CRITICAL BuyGrantThrew: charId=CharacterID\(2001\) requestId=90 purchaseId=500 itemId=101 quantity=1 totalCost=3 ");
        private static readonly Regex CompensationThrewError = new Regex(
            @"CRITICAL BuyCompensationFailed: charId=CharacterID\(2001\) requestId=83 totalCost=3 exception=System\.InvalidOperationException");
        private static readonly Regex WatchdogError = new Regex(@"\[TickCompletionQueue\] CRITICAL infrastructure alert");
        private static readonly Regex LateCompletionError = new Regex(@"\[TickCompletionQueue\] late completion of a timed-out task");
        private static readonly Regex UnknownItemPickupError = new Regex(@"\[InventoryService\] Pickup: ItemID\(999\) is not a known item");

        private readonly List<ItemDefinition> _definitions = new List<ItemDefinition>();
        private FakeItemDatabase _items;
        private InventoryService _bag;
        private RecordingInventoryDecorator _inventory;
        private CurrencySystem _gold;
        private RecordingCurrency _currency;
        private SwitchableCurrencyState _goldState;
        private StubNpcSessions _sessions;
        private ManualClock _clock;
        private ShopRequestCache _cache;
        private ShopPurchasesInFlight _inFlight;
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
            AddItem(BRONZE_SCROLL, "Bronze Enhancement Scroll", ItemCategory.Consumable);
            AddItem(IRON_SWORD, "Iron Sword", ItemCategory.Equipment, true, 1);

            _bag = new InventoryService(_items, () => 0u, MAX_ENHANCEMENT);
            _bag.RegisterCharacter(Player);
            _inventory = new RecordingInventoryDecorator(_bag);

            _gold = new CurrencySystem();
            _gold.RegisterCharacter(Player, RICH);
            _currency = new RecordingCurrency(_gold);
            _goldState = new SwitchableCurrencyState(_gold);

            _sessions = new StubNpcSessions();
            _clock = new ManualClock();
            _cache = new ShopRequestCache(() => _clock.Now);
            _inFlight = new ShopPurchasesInFlight();
            _outbox = new RecordingClientMessageOutbox();
            _persistence = new ScriptedPurchasePersistence { AutoBeginPurchaseId = FIRST_PURCHASE_ID };
            _completions = new TickCompletionQueue();
            _tick = 0u;
            _catalog = NpcShopTestCatalog.Make(NpcShopCatalog.QUANTITY_CAP_DEFAULT,
                (HP_SMALL, HP_SMALL_PRICE, GoldTransactionReason.ItemPurchase),
                (BRONZE_SCROLL, BRONZE_SCROLL_PRICE, GoldTransactionReason.ScrollPurchase));
            _service = CreateService(_sessions, _persistence);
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

        private NpcShopService CreateService(INpcInteractionSessions sessions, ICharacterPersistence persistence)
        {
            return new NpcShopService(sessions, _inventory, _items, _currency, _goldState, _catalog, persistence,
                _completions, _cache, _outbox, _inFlight);
        }

        private void Buy(uint requestId, uint itemId, int quantity)
        {
            Span<byte> body = stackalloc byte[BuyRequest.BodySize];
            new BuyRequest(requestId, itemId, (byte)quantity).Write(body);
            var context = new InboundRequestContext(CLIENT, new EntityID(77u), Player, BuyRequest.MessageTypeId, 1u, 1u, false);
            _service.HandleBuy(context, body);
        }

        private void Drain()
        {
            _completions.Drain(++_tick);
        }

        private void DrainAll()
        {
            for (int i = 0; i < 20 && _completions.InFlightCount > 0; i++)
            {
                Drain();
            }

            Assert.AreEqual(0, _completions.InFlightCount, "the queue settled");
        }

        private uint Balance => _gold.GetBalance(Player);

        private int CountOf(uint itemId)
        {
            int total = 0;
            for (int i = 0; i < BAG_SLOTS; i++)
            {
                InventorySlot slot = _bag.GetSlot(Player, i);
                if (!slot.IsEmpty && slot.ItemId == new ItemID(itemId))
                {
                    total += slot.Quantity;
                }
            }

            return total;
        }

        /// <summary>Fills every slot with a one-per-slot sword (no stack room for anything).</summary>
        private void FillBag(int slots = BAG_SLOTS)
        {
            for (int i = 0; i < slots; i++)
            {
                Assert.IsTrue(_bag.Pickup(Player, new ItemID(IRON_SWORD), 1).Success, "bag fill");
            }
        }

        private int CountCalls(string call)
        {
            int count = 0;
            foreach (string recorded in _currency.Calls)
            {
                if (recorded == call)
                {
                    count++;
                }
            }

            return count;
        }

        private void AssertOnlyInventoryFull(uint requestId)
        {
            Assert.AreEqual(1, _outbox.Messages.Count, "exactly one reply");
            RecordedClientMessage message = _outbox.Messages[0];
            Assert.AreEqual(RejectedInventoryFull.MessageTypeId, message.MessageTypeId, "RejectedInventoryFull (D1)");
            Assert.AreEqual(NpcShopService.REJECTION_BODY_BYTES, message.Body.Length);
            Assert.AreEqual(requestId, BitConverter.ToUInt32(message.Body, 0), "the rejection echoes the requestId");
            Assert.IsTrue(message.IsCapExempt);
        }

        private static void AssertSameBeginArguments(RecordedBeginPurchase first, RecordedBeginPurchase retry)
        {
            Assert.AreEqual(first.CharId, retry.CharId);
            Assert.AreEqual(first.Record.RequestId, retry.Record.RequestId, "same requestId (idempotent key)");
            Assert.AreEqual(first.Record.ItemId, retry.Record.ItemId);
            Assert.AreEqual(first.Record.Quantity, retry.Record.Quantity);
            Assert.AreEqual(first.Record.TotalCost, retry.Record.TotalCost);
            Assert.AreEqual(first.GoldBalance, retry.GoldBalance, "same gold balance");
            Assert.AreEqual(first.GoldVersion, retry.GoldVersion, "same gold version");
        }

        private void AssertSameRefundArguments()
        {
            for (int i = 1; i < _persistence.Refunds.Count; i++)
            {
                Assert.AreEqual(_persistence.Refunds[0], _persistence.Refunds[i], "refund attempt " + i + " repeats the frozen arguments");
            }
        }

        // ---- AC-1: inventory full, store-first refund ----

        [Test]
        public void test_buy_failure_inventory_full_refunds_store_first_and_rejects()
        {
            // Arrange
            FillBag();
            var order = new List<string>();
            _currency.OnCall = call => order.Add(call);
            _persistence.OnBeginPurchase = () => order.Add("BeginPurchase");
            _inventory.OnPickup = () => order.Add("Pickup");
            _persistence.OnRefundPurchase = () => order.Add("RefundPurchase");

            // Act
            Buy(10u, HP_SMALL, 2);
            DrainAll();

            // Assert
            CollectionAssert.AreEqual(new[] { SPEND, "BeginPurchase", "Pickup", "RefundPurchase", REFUND_CREDIT }, order,
                "debit, record, grant attempt, refund in the store, then credit memory");
            Assert.AreEqual(1, _persistence.Refunds.Count);
            Assert.AreEqual(FIRST_PURCHASE_ID, _persistence.Refunds[0].PurchaseId, "the begun purchase is refunded");
            Assert.AreEqual(0, _persistence.Completes.Count, "no CompletePurchase");
            AssertOnlyInventoryFull(10u);
            Assert.AreEqual(RICH, Balance, "final balance = prior (AC-NS-15)");
            Assert.AreEqual(0, CountOf(HP_SMALL), "bag unchanged");
            Assert.AreEqual(BAG_SLOTS, CountOf(IRON_SWORD), "bag unchanged");
        }

        [Test]
        public void test_buy_failure_inventory_full_refund_args_are_current_balance_plus_cost_and_version_plus_one()
        {
            // Arrange
            FillBag();
            _persistence.AutoBeginPurchaseId = null;
            Buy(11u, HP_SMALL, 2);
            _gold.AddGold(Player, 50u, GoldTransactionReason.MonsterDrop); // gold changes between ticks (D5)
            Assert.IsTrue(_gold.TryGetState(Player, out uint balance, out uint version));

            // Act
            _persistence.FinishBegin(0, PendingPurchaseResult.Success, PURCHASE_ID);
            DrainAll();

            // Assert
            Assert.AreEqual(1, _persistence.Refunds.Count);
            Assert.AreEqual(PURCHASE_ID, _persistence.Refunds[0].PurchaseId);
            Assert.AreEqual(Player, _persistence.Refunds[0].CharId);
            Assert.AreEqual(balance + 2 * HP_SMALL_PRICE, _persistence.Refunds[0].GoldBalance, "current balance + total, not the post-debit value");
            Assert.AreEqual(version + 1u, _persistence.Refunds[0].GoldVersion);
            Assert.AreEqual(RICH + 50u, Balance);
            Assert.IsTrue(_gold.TryGetState(Player, out _, out uint after));
            Assert.AreEqual(version + 1u, after, "memory version matches the stored one after AddGold");
        }

        [Test]
        public void test_buy_failure_refund_balance_clamped_to_gold_cap()
        {
            // Arrange: memory reaches the cap between the debit and the refund.
            FillBag();
            _persistence.AutoBeginPurchaseId = null;
            Buy(12u, BRONZE_SCROLL, 1);
            _gold.AddGold(Player, CurrencySystem.GOLD_CAP, GoldTransactionReason.MonsterDrop);
            Assert.AreEqual(CurrencySystem.GOLD_CAP, Balance);

            // Act
            _persistence.FinishBegin(0, PendingPurchaseResult.Success, PURCHASE_ID);
            DrainAll();

            // Assert
            Assert.AreEqual(CurrencySystem.GOLD_CAP, _persistence.Refunds[0].GoldBalance, "F-CS-1 clamp");
            Assert.AreEqual(CurrencySystem.GOLD_CAP, Balance, "AddGold clamps too");
            AssertOnlyInventoryFull(12u);
        }

        [Test]
        public void test_buy_failure_inventory_full_with_real_store_leaves_no_record_and_stored_gold_restored()
        {
            // Arrange
            var store = new InMemoryCharacterRecordStore(() => StoreNow);
            CharacterRecord record = CharacterStubDefaults.CreateRecord(Account, Player, 1);
            record.GoldBalance = RICH;
            Assert.IsTrue(store.InsertAsync(record, CancellationToken.None).Result);
            var persistence = new StoreBackedPurchasePersistence(store);
            _service = CreateService(_sessions, persistence);
            FillBag();

            // Act
            Buy(13u, HP_SMALL, 3);
            DrainAll();

            // Assert
            AssertOnlyInventoryFull(13u);
            Assert.AreEqual(0, persistence.LoadOutstandingPurchases(Player, CancellationToken.None).Result.Count, "record gone");
            Assert.AreEqual(RICH, store.FetchAsync(Player, CancellationToken.None).Result.GoldBalance, "stored gold = prior");
            Assert.AreEqual(RICH, Balance, "memory gold = prior");
            Assert.AreEqual(0, CountOf(HP_SMALL));
        }

        [Test]
        public void test_buy_failure_rejection_is_cached_and_repeat_does_not_debit_again()
        {
            // Arrange
            FillBag();
            Buy(14u, HP_SMALL, 1);
            DrainAll();

            // Act
            Buy(14u, HP_SMALL, 1);
            DrainAll();

            // Assert
            Assert.AreEqual(2, _outbox.Messages.Count);
            Assert.AreEqual(RejectedInventoryFull.MessageTypeId, _outbox.Messages[1].MessageTypeId, "cached reply (D4)");
            Assert.AreEqual(1, CountCalls(SPEND), "no second debit");
            Assert.AreEqual(1, _persistence.Begins.Count);
            Assert.AreEqual(RICH, Balance);
        }

        [Test]
        public void test_buy_failure_grant_fails_for_other_reason_warns_and_refunds()
        {
            // Arrange: a catalog item the bag does not know (Pickup → UnknownItem).
            _catalog = NpcShopTestCatalog.Make(NpcShopCatalog.QUANTITY_CAP_DEFAULT,
                (999u, HP_SMALL_PRICE, GoldTransactionReason.ItemPurchase));
            _service = CreateService(_sessions, _persistence);
            LogAssert.Expect(LogType.Error, UnknownItemPickupError);
            LogAssert.Expect(LogType.Warning, GrantFailedWarning);

            // Act
            Buy(15u, 999u, 1);
            DrainAll();

            // Assert
            AssertOnlyInventoryFull(15u);
            Assert.AreEqual(1, _persistence.Refunds.Count);
            Assert.AreEqual(RICH, Balance);
        }

        // ---- AC-2: definite BeginPurchase failure ----

        [Test]
        public void test_buy_failure_begin_database_error_refunds_in_memory_only_and_rejects()
        {
            // Arrange
            _persistence.AutoBeginPurchaseId = null;
            Buy(20u, HP_SMALL, 2);
            LogAssert.Expect(LogType.Error, BeginFailedError);

            // Act
            _persistence.FinishBegin(0, PendingPurchaseResult.DatabaseError, 0L);
            DrainAll();

            // Assert
            Assert.AreEqual(1, CountCalls(REFUND_CREDIT), "AddGold once");
            Assert.AreEqual(0, _persistence.Refunds.Count, "no RefundPurchase");
            Assert.IsFalse(_inventory.Calls.Contains("Pickup"), "no grant");
            AssertOnlyInventoryFull(20u);
            Assert.AreEqual(RICH, Balance, "balance = prior");
        }

        // ---- AC-3: unknown outcomes and the retry bound ----

        [Test]
        public void test_buy_failure_begin_unknown_twice_then_success_retries_same_args_then_grants()
        {
            // Arrange
            _persistence.AutoBeginPurchaseId = null;
            Buy(30u, HP_SMALL, 2);
            LogAssert.Expect(LogType.Warning, BeginRetryWarning);
            LogAssert.Expect(LogType.Warning, BeginRetryWarning);

            // Act
            _persistence.FinishBegin(0, PendingPurchaseResult.OutcomeUnknown, 0L);
            Drain();
            Assert.AreEqual(2, _persistence.Begins.Count, "retried on the completion tick");
            _persistence.FinishBegin(1, PendingPurchaseResult.OutcomeUnknown, 0L);
            Drain();
            Assert.AreEqual(3, _persistence.Begins.Count);
            CollectionAssert.AreEqual(new[] { SPEND }, _currency.Calls, "no currency call between the attempts");
            Assert.IsFalse(_inventory.Calls.Contains("Pickup"), "no inventory call between the attempts");
            _persistence.FinishBegin(2, PendingPurchaseResult.Success, PURCHASE_ID);
            DrainAll();

            // Assert
            AssertSameBeginArguments(_persistence.Begins[0], _persistence.Begins[1]);
            AssertSameBeginArguments(_persistence.Begins[0], _persistence.Begins[2]);
            Assert.AreEqual(1, _outbox.Messages.Count);
            Assert.AreEqual(BuyResult.MessageTypeId, _outbox.Messages[0].MessageTypeId, "then the happy path");
            Assert.AreEqual(2, CountOf(HP_SMALL));
            Assert.AreEqual(PURCHASE_ID, _persistence.Completes[0].PurchaseId);
            Assert.AreEqual(RICH - 2 * HP_SMALL_PRICE, Balance);
        }

        [Test]
        public void test_buy_failure_begin_faulted_task_is_unknown_and_retried()
        {
            // Arrange
            _persistence.AutoBeginPurchaseId = null;
            Buy(31u, HP_SMALL, 1);
            LogAssert.Expect(LogType.Warning, BeginRetryWarning);

            // Act
            _persistence.Begins[0].Source.SetException(new InvalidOperationException("connection lost"));
            Drain();
            _persistence.FinishBegin(1, PendingPurchaseResult.Success, PURCHASE_ID);
            DrainAll();

            // Assert
            Assert.AreEqual(2, _persistence.Begins.Count);
            Assert.AreEqual(0, CountCalls(REFUND_CREDIT), "no compensation on a fault");
            Assert.AreEqual(BuyResult.MessageTypeId, _outbox.Messages[0].MessageTypeId);
        }

        [Test]
        public void test_buy_failure_begin_timed_out_is_unknown_and_retried_with_same_request_id()
        {
            // Arrange: a one-tick watchdog.
            _completions = new TickCompletionQueue(1);
            _service = CreateService(_sessions, _persistence);
            _persistence.AutoBeginPurchaseId = null;
            Buy(32u, HP_SMALL, 1);
            LogAssert.Expect(LogType.Error, WatchdogError);
            LogAssert.Expect(LogType.Warning, BeginRetryWarning);

            // Act
            for (int i = 0; i < 5 && _persistence.Begins.Count < 2; i++)
            {
                Drain();
            }

            _persistence.FinishBegin(1, PendingPurchaseResult.Success, PURCHASE_ID);
            DrainAll();
            LogAssert.Expect(LogType.Error, LateCompletionError);
            _persistence.FinishBegin(0, PendingPurchaseResult.Success, PURCHASE_ID); // the late commit is ignored
            Drain();

            // Assert
            Assert.AreEqual(2, _persistence.Begins.Count);
            AssertSameBeginArguments(_persistence.Begins[0], _persistence.Begins[1]);
            Assert.AreEqual(1, _outbox.Messages.Count);
            Assert.AreEqual(BuyResult.MessageTypeId, _outbox.Messages[0].MessageTypeId);
            Assert.AreEqual(1, CountOf(HP_SMALL), "granted once");
        }

        [Test]
        public void test_buy_failure_begin_retry_throwing_synchronously_counts_as_unknown_attempt()
        {
            // Arrange
            _persistence.AutoBeginPurchaseId = null;
            Buy(33u, HP_SMALL, 1);
            _persistence.BeginException = new InvalidOperationException("queue busy");
            LogAssert.Expect(LogType.Warning, BeginRetryWarning);
            LogAssert.Expect(LogType.Warning, BeginRetryWarning);

            // Act
            _persistence.FinishBegin(0, PendingPurchaseResult.OutcomeUnknown, 0L);
            Drain();
            Assert.AreEqual(2, _persistence.Begins.Count, "attempt 2 ran and threw; attempt 3 waits for the next tick");
            Drain();
            Assert.AreEqual(3, _persistence.Begins.Count, "attempt 3 ran on the following tick");
            _persistence.FinishBegin(2, PendingPurchaseResult.Success, PURCHASE_ID);
            DrainAll();

            // Assert
            Assert.AreEqual(3, _persistence.Begins.Count, "the thrown retry counted as an attempt");
            Assert.AreEqual(0, CountCalls(REFUND_CREDIT), "no compensation once a record may exist");
            Assert.AreEqual(BuyResult.MessageTypeId, _outbox.Messages[0].MessageTypeId);
        }

        [Test]
        public void test_buy_failure_begin_unknown_exhausted_logs_critical_keeps_debit_and_rejects()
        {
            // Arrange
            _persistence.AutoBeginPurchaseId = null;
            Buy(34u, HP_SMALL, 1);
            for (int i = 1; i < NpcShopService.PURCHASE_WRITE_ATTEMPTS; i++)
            {
                LogAssert.Expect(LogType.Warning, BeginRetryWarning);
            }

            LogAssert.Expect(LogType.Error, BeginExhaustedError);

            // Act
            for (int i = 0; i < NpcShopService.PURCHASE_WRITE_ATTEMPTS; i++)
            {
                _persistence.FinishBegin(i, PendingPurchaseResult.OutcomeUnknown, 0L);
                Drain();
            }

            DrainAll();

            // Assert
            Assert.AreEqual(NpcShopService.PURCHASE_WRITE_ATTEMPTS, _persistence.Begins.Count, "no sixth attempt");
            Assert.AreEqual(0, CountCalls(REFUND_CREDIT), "memory not touched");
            Assert.AreEqual(RICH - HP_SMALL_PRICE, Balance, "the debit stands for reconnect / manual remediation");
            Assert.IsFalse(_inventory.Calls.Contains("Pickup"));
            AssertOnlyInventoryFull(34u);
        }

        [Test]
        public void test_buy_failure_refund_unknown_then_success_retries_same_args_then_credits_once()
        {
            // Arrange
            FillBag();
            _persistence.RefundResults.Enqueue(CharacterSaveResult.OutcomeUnknown);
            var callsAtRetry = new List<string>();
            _persistence.OnRefundPurchase = () =>
            {
                if (_persistence.Refunds.Count == 1)
                {
                    // Memory changes between the attempts: the retry must still repeat the frozen values (D5).
                    _gold.AddGold(Player, 50u, GoldTransactionReason.MonsterDrop);
                }
                else if (_persistence.Refunds.Count == 2)
                {
                    callsAtRetry.AddRange(_currency.Calls);
                }
            };
            LogAssert.Expect(LogType.Warning, RefundRetryWarning);

            // Act
            Buy(35u, HP_SMALL, 1);
            DrainAll();

            // Assert
            Assert.AreEqual(2, _persistence.Refunds.Count);
            AssertSameRefundArguments();
            Assert.AreEqual(RICH, _persistence.Refunds[1].GoldBalance, "the balance read when the refund started, not the later one");
            CollectionAssert.AreEqual(new[] { SPEND }, callsAtRetry, "no credit between the attempts");
            Assert.AreEqual(1, CountCalls(REFUND_CREDIT), "credited once");
            Assert.AreEqual(RICH + 50u, Balance);
            AssertOnlyInventoryFull(35u);
        }

        [Test]
        public void test_buy_failure_refund_faulted_or_thrown_is_unknown_and_retried()
        {
            // Arrange
            FillBag();
            _persistence.RefundFaults.Enqueue(new InvalidOperationException("connection lost"));
            _persistence.RefundThrows.Enqueue(new InvalidOperationException("queue busy"));
            LogAssert.Expect(LogType.Warning, RefundRetryWarning);
            LogAssert.Expect(LogType.Warning, RefundRetryWarning);

            // Act
            Buy(36u, HP_SMALL, 1);
            DrainAll();

            // Assert: throw (attempt 1), fault (attempt 2), success (attempt 3).
            Assert.AreEqual(3, _persistence.Refunds.Count);
            AssertSameRefundArguments();
            Assert.AreEqual(1, CountCalls(REFUND_CREDIT));
            Assert.AreEqual(RICH, Balance);
        }

        [Test]
        public void test_buy_failure_refund_unknown_exhausted_logs_critical_no_credit_and_rejects()
        {
            // Arrange
            FillBag();
            for (int i = 0; i < NpcShopService.PURCHASE_WRITE_ATTEMPTS; i++)
            {
                _persistence.RefundResults.Enqueue(CharacterSaveResult.OutcomeUnknown);
            }

            for (int i = 1; i < NpcShopService.PURCHASE_WRITE_ATTEMPTS; i++)
            {
                LogAssert.Expect(LogType.Warning, RefundRetryWarning);
            }

            LogAssert.Expect(LogType.Error, RefundExhaustedError);

            // Act
            Buy(37u, HP_SMALL, 1);
            DrainAll();

            // Assert
            Assert.AreEqual(NpcShopService.PURCHASE_WRITE_ATTEMPTS, _persistence.Refunds.Count, "no sixth attempt");
            Assert.AreEqual(0, CountCalls(REFUND_CREDIT), "memory not credited");
            Assert.AreEqual(RICH - HP_SMALL_PRICE, Balance);
            AssertOnlyInventoryFull(37u);
        }

        // ---- AC-4: refund failure ----

        [TestCase(CharacterSaveResult.DatabaseError)]
        [TestCase(CharacterSaveResult.CharacterNotFound)]
        public void test_buy_failure_refund_definite_failure_keeps_record_no_credit_and_rejects(CharacterSaveResult failure)
        {
            // Arrange
            FillBag();
            _persistence.RefundResults.Enqueue(failure);
            LogAssert.Expect(LogType.Error, RefundFailedError);

            // Act
            Buy(40u, HP_SMALL, 1);
            DrainAll();

            // Assert
            Assert.AreEqual(1, _persistence.Refunds.Count, "not retried");
            Assert.AreEqual(0, CountCalls(REFUND_CREDIT), "no AddGold");
            Assert.AreEqual(0, _persistence.Completes.Count, "record kept for reconnect");
            Assert.AreEqual(RICH - HP_SMALL_PRICE, Balance);
            AssertOnlyInventoryFull(40u);
        }

        [Test]
        public void test_buy_failure_gold_state_unreadable_at_refund_keeps_record_and_rejects()
        {
            // Arrange
            FillBag();
            _persistence.AutoBeginPurchaseId = null;
            Buy(41u, HP_SMALL, 1);
            _goldState.Missing = true;
            LogAssert.Expect(LogType.Error, RefundFailedError);

            // Act
            _persistence.FinishBegin(0, PendingPurchaseResult.Success, PURCHASE_ID);
            DrainAll();

            // Assert
            Assert.AreEqual(0, _persistence.Refunds.Count, "no store call without values");
            Assert.AreEqual(0, CountCalls(REFUND_CREDIT));
            AssertOnlyInventoryFull(41u);
        }

        // ---- AC-5: session closes mid-buy ----

        [Test]
        public void test_buy_failure_zone_change_after_debit_still_refunds()
        {
            // Arrange
            var tracker = new NpcInteractionSessionTracker(new StubTownHubQuery(), () => _clock.Now, SESSION_TTL_SECONDS);
            Assert.AreEqual(NpcInteractionOpenResult.NPCInteractionOpened, tracker.Open(Player, NPC_ID));
            _service = CreateService(tracker, _persistence);
            _persistence.AutoBeginPurchaseId = null;
            FillBag();
            Buy(50u, HP_SMALL, 2);

            // Act
            tracker.NotifyZoneTransition(Player);
            _persistence.FinishBegin(0, PendingPurchaseResult.Success, PURCHASE_ID);
            DrainAll();

            // Assert
            Assert.AreEqual(1, _persistence.Refunds.Count);
            Assert.AreEqual(RICH, Balance, "balance = prior (AC-NS-36)");
            AssertOnlyInventoryFull(50u);
        }

        [Test]
        public void test_buy_failure_session_ttl_expires_after_debit_still_refunds()
        {
            // Arrange
            var tracker = new NpcInteractionSessionTracker(new StubTownHubQuery(), () => _clock.Now, SESSION_TTL_SECONDS);
            Assert.AreEqual(NpcInteractionOpenResult.NPCInteractionOpened, tracker.Open(Player, NPC_ID));
            _service = CreateService(tracker, _persistence);
            _persistence.AutoBeginPurchaseId = null;
            FillBag();
            Buy(51u, HP_SMALL, 1);

            // Act
            _clock.Advance(SESSION_TTL_SECONDS + 1.0);
            _service.NotifySessionEnded(Player);
            _persistence.FinishBegin(0, PendingPurchaseResult.Success, PURCHASE_ID);
            DrainAll();

            // Assert
            Assert.AreEqual(RICH, Balance);
            AssertOnlyInventoryFull(51u);
        }

        [Test]
        public void test_buy_failure_zone_change_after_debit_still_completes_when_grant_succeeds()
        {
            // Arrange
            var tracker = new NpcInteractionSessionTracker(new StubTownHubQuery(), () => _clock.Now, SESSION_TTL_SECONDS);
            Assert.AreEqual(NpcInteractionOpenResult.NPCInteractionOpened, tracker.Open(Player, NPC_ID));
            _service = CreateService(tracker, _persistence);
            _persistence.AutoBeginPurchaseId = null;
            Buy(52u, HP_SMALL, 2);

            // Act
            tracker.NotifyZoneTransition(Player);
            _persistence.FinishBegin(0, PendingPurchaseResult.Success, PURCHASE_ID);
            DrainAll();

            // Assert
            Assert.AreEqual(BuyResult.MessageTypeId, _outbox.Messages[0].MessageTypeId);
            Assert.AreEqual(2, CountOf(HP_SMALL));
        }

        [Test]
        public void test_buy_failure_zone_change_before_request_rejected_no_session_no_debit()
        {
            // Arrange
            var tracker = new NpcInteractionSessionTracker(new StubTownHubQuery(), () => _clock.Now, SESSION_TTL_SECONDS);
            Assert.AreEqual(NpcInteractionOpenResult.NPCInteractionOpened, tracker.Open(Player, NPC_ID));
            _service = CreateService(tracker, _persistence);
            tracker.NotifyZoneTransition(Player);

            // Act
            Buy(53u, HP_SMALL, 1);

            // Assert
            Assert.AreEqual(1, _outbox.Messages.Count);
            Assert.AreEqual(RejectedNoNPCSession.MessageTypeId, _outbox.Messages[0].MessageTypeId);
            Assert.AreEqual(0, _currency.Calls.Count, "no debit");
            Assert.AreEqual(0, _persistence.StoreCalls);
            Assert.AreEqual(RICH, Balance);
        }

        // ---- AC-6: partial fit ----

        [Test]
        public void test_buy_failure_quantity_that_only_partly_fits_takes_refund_path()
        {
            // Arrange: 19 swords and one potion stack with room for 3.
            FillBag(BAG_SLOTS - 1);
            Assert.IsTrue(_bag.Pickup(Player, new ItemID(HP_SMALL), STACK_LIMIT - 3).Success);

            // Act
            Buy(60u, HP_SMALL, 5);
            DrainAll();

            // Assert
            Assert.AreEqual(STACK_LIMIT - 3, CountOf(HP_SMALL), "no partial grant, bag unchanged");
            Assert.AreEqual(1, _persistence.Refunds.Count);
            Assert.AreEqual(RICH, Balance);
            AssertOnlyInventoryFull(60u);
        }

        // ---- AC-7: debit with no record ----

        [Test]
        public void test_buy_failure_gold_state_missing_after_debit_refunds_in_memory_no_reply()
        {
            // Arrange
            _service = new NpcShopService(_sessions, _inventory, _items, _currency, new MissingCurrencyState(), _catalog,
                _persistence, _completions, _cache, _outbox, _inFlight);
            LogAssert.Expect(LogType.Error, GoldStateMissingError);

            // Act
            Buy(70u, HP_SMALL, 1);

            // Assert
            Assert.AreEqual(1, CountCalls(REFUND_CREDIT));
            Assert.AreEqual(RICH, Balance, "balance = prior");
            Assert.AreEqual(0, _persistence.StoreCalls, "no record");
            Assert.AreEqual(0, _outbox.Messages.Count, "no reply");

            // The entry was abandoned: a repeat runs again.
            _service = CreateService(_sessions, _persistence);
            Buy(70u, HP_SMALL, 1);
            DrainAll();
            Assert.AreEqual(BuyResult.MessageTypeId, _outbox.Messages[0].MessageTypeId);
        }

        [Test]
        public void test_buy_failure_begin_throws_synchronously_refunds_in_memory_and_rethrows()
        {
            // Arrange
            _persistence.BeginException = new InvalidOperationException("no write queue");
            LogAssert.Expect(LogType.Error, BeginThrewError);

            // Act
            Assert.Throws<InvalidOperationException>(() => Buy(71u, HP_SMALL, 1));

            // Assert
            Assert.AreEqual(1, CountCalls(REFUND_CREDIT));
            Assert.AreEqual(RICH, Balance, "balance = prior");
            Assert.AreEqual(0, _outbox.Messages.Count, "no reply");
            Assert.AreEqual(0, _completions.InFlightCount, "nothing tracked");
        }

        // ---- AC-8: compensating AddGold fails ----

        [Test]
        public void test_buy_failure_compensation_fails_after_refund_logs_critical_and_rejects()
        {
            // Arrange
            FillBag();
            _currency.AddGoldFailure = GoldMutationError.CharacterNotFound;
            LogAssert.Expect(LogType.Error, CompensationFailedError);

            // Act
            Buy(80u, HP_SMALL, 1);
            DrainAll();

            // Assert
            Assert.AreEqual(1, CountCalls(REFUND_CREDIT), "attempted once, not retried");
            Assert.AreEqual(1, _persistence.Refunds.Count);
            AssertOnlyInventoryFull(80u);
        }

        [Test]
        public void test_buy_failure_compensation_fails_after_begin_failure_logs_critical_and_rejects()
        {
            // Arrange
            _persistence.AutoBeginPurchaseId = null;
            Buy(81u, HP_SMALL, 1);
            _currency.AddGoldFailure = GoldMutationError.CharacterNotFound;
            LogAssert.Expect(LogType.Error, BeginFailedError);
            LogAssert.Expect(LogType.Error, CompensationFailedError);

            // Act
            _persistence.FinishBegin(0, PendingPurchaseResult.DatabaseError, 0L);
            DrainAll();

            // Assert
            Assert.AreEqual(1, CountCalls(REFUND_CREDIT));
            AssertOnlyInventoryFull(81u);
        }

        [Test]
        public void test_buy_failure_compensation_throws_after_refund_logs_critical_and_still_replies()
        {
            // Arrange
            FillBag();
            _currency.AddGoldException = new InvalidOperationException("currency down");
            LogAssert.Expect(LogType.Error, CompensationThrewError);

            // Act
            Buy(83u, HP_SMALL, 1);
            DrainAll();

            // Assert
            AssertOnlyInventoryFull(83u);
            Assert.AreEqual(1, _persistence.Refunds.Count);
        }

        [Test]
        public void test_buy_failure_begin_throws_and_compensation_fails_still_rethrows_no_reply()
        {
            // Arrange
            _persistence.BeginException = new InvalidOperationException("no write queue");
            _currency.AddGoldFailure = GoldMutationError.CharacterNotFound;
            LogAssert.Expect(LogType.Error, BeginThrewError);
            LogAssert.Expect(LogType.Error, CompensationFailedError);

            // Act
            Assert.Throws<InvalidOperationException>(() => Buy(84u, HP_SMALL, 1));

            // Assert
            Assert.AreEqual(0, _outbox.Messages.Count, "no reply");
            Assert.AreEqual(RICH - HP_SMALL_PRICE, Balance, "the failed compensation left the debit");
        }

        [Test]
        public void test_buy_failure_gold_state_missing_and_compensation_fails_entry_still_abandoned()
        {
            // Arrange
            _service = new NpcShopService(_sessions, _inventory, _items, _currency, new MissingCurrencyState(), _catalog,
                _persistence, _completions, _cache, _outbox, _inFlight);
            _currency.AddGoldFailure = GoldMutationError.CharacterNotFound;
            LogAssert.Expect(LogType.Error, GoldStateMissingError);
            LogAssert.Expect(LogType.Error, CompensationFailedError);

            // Act
            Buy(85u, HP_SMALL, 1);

            // Assert
            Assert.AreEqual(0, _outbox.Messages.Count, "no reply");
            _currency.AddGoldFailure = null;
            _service = CreateService(_sessions, _persistence);
            Buy(85u, HP_SMALL, 1);
            DrainAll();
            Assert.AreEqual(BuyResult.MessageTypeId, _outbox.Messages[0].MessageTypeId, "the entry was abandoned, the repeat ran");
        }

        // ---- review fixes: definite failure after an unknown attempt, more unknown statuses ----

        [Test]
        public void test_buy_failure_begin_database_error_after_unknown_is_retried_not_compensated()
        {
            // Arrange
            _persistence.AutoBeginPurchaseId = null;
            Buy(86u, HP_SMALL, 1);
            LogAssert.Expect(LogType.Warning, BeginRetryWarning);
            LogAssert.Expect(LogType.Warning, BeginRetryWarning);

            // Act
            _persistence.FinishBegin(0, PendingPurchaseResult.OutcomeUnknown, 0L);
            Drain();
            _persistence.FinishBegin(1, PendingPurchaseResult.DatabaseError, 0L);
            Drain();

            // Assert: attempt 1 may have committed, so the DatabaseError of attempt 2 proves nothing.
            Assert.AreEqual(3, _persistence.Begins.Count, "retried again");
            Assert.AreEqual(0, CountCalls(REFUND_CREDIT), "no in-memory refund while a record may exist");
            Assert.AreEqual(0, _outbox.Messages.Count);
            _persistence.FinishBegin(2, PendingPurchaseResult.Success, PURCHASE_ID);
            DrainAll();
            Assert.AreEqual(BuyResult.MessageTypeId, _outbox.Messages[0].MessageTypeId);
            Assert.AreEqual(RICH - HP_SMALL_PRICE, Balance);
        }

        [Test]
        public void test_buy_failure_refund_database_error_after_unknown_is_retried_then_credits_once()
        {
            // Arrange
            FillBag();
            _persistence.RefundResults.Enqueue(CharacterSaveResult.OutcomeUnknown);
            _persistence.RefundResults.Enqueue(CharacterSaveResult.DatabaseError);
            LogAssert.Expect(LogType.Warning, RefundRetryWarning);
            LogAssert.Expect(LogType.Warning, RefundRetryWarning);

            // Act
            Buy(87u, HP_SMALL, 1);
            DrainAll();

            // Assert
            Assert.AreEqual(3, _persistence.Refunds.Count);
            AssertSameRefundArguments();
            Assert.AreEqual(1, CountCalls(REFUND_CREDIT));
            Assert.AreEqual(RICH, Balance);
            AssertOnlyInventoryFull(87u);
        }

        [Test]
        public void test_buy_failure_begin_cancelled_is_unknown_and_retried()
        {
            // Arrange
            _persistence.AutoBeginPurchaseId = null;
            Buy(88u, HP_SMALL, 1);
            LogAssert.Expect(LogType.Warning, BeginRetryWarning);

            // Act
            _persistence.Begins[0].Source.SetCanceled();
            Drain();
            _persistence.FinishBegin(1, PendingPurchaseResult.Success, PURCHASE_ID);
            DrainAll();

            // Assert
            Assert.AreEqual(2, _persistence.Begins.Count);
            Assert.AreEqual(0, CountCalls(REFUND_CREDIT));
            Assert.AreEqual(BuyResult.MessageTypeId, _outbox.Messages[0].MessageTypeId);
        }

        [Test]
        public void test_buy_failure_refund_timed_out_is_unknown_and_retried()
        {
            // Arrange: a one-tick watchdog; the first refund never completes.
            _completions = new TickCompletionQueue(1);
            _service = CreateService(_sessions, _persistence);
            FillBag();
            _persistence.RefundHangs = 1;
            LogAssert.Expect(LogType.Error, WatchdogError);
            LogAssert.Expect(LogType.Warning, RefundRetryWarning);

            // Act
            Buy(89u, HP_SMALL, 1);
            DrainAll();

            // Assert
            Assert.AreEqual(2, _persistence.Refunds.Count);
            AssertSameRefundArguments();
            Assert.AreEqual(1, CountCalls(REFUND_CREDIT));
            Assert.AreEqual(RICH, Balance);
            AssertOnlyInventoryFull(89u);
        }

        [Test]
        public void test_buy_failure_refund_cancelled_is_unknown_and_retried()
        {
            // Arrange
            FillBag();
            _persistence.RefundCancels = 1;
            LogAssert.Expect(LogType.Warning, RefundRetryWarning);

            // Act
            Buy(91u, HP_SMALL, 1);
            DrainAll();

            // Assert
            Assert.AreEqual(2, _persistence.Refunds.Count);
            Assert.AreEqual(1, CountCalls(REFUND_CREDIT));
            Assert.AreEqual(RICH, Balance);
        }

        [Test]
        public void test_buy_failure_begin_mixed_unknown_outcomes_ending_in_throw_exhaust_once()
        {
            // Arrange
            _persistence.AutoBeginPurchaseId = null;
            Buy(92u, HP_SMALL, 1);
            for (int i = 1; i < NpcShopService.PURCHASE_WRITE_ATTEMPTS; i++)
            {
                LogAssert.Expect(LogType.Warning, BeginRetryWarning);
            }

            LogAssert.Expect(LogType.Error, BeginExhaustedError);

            // Act: unknown, faulted, cancelled, unknown, then the fifth attempt throws synchronously.
            _persistence.FinishBegin(0, PendingPurchaseResult.OutcomeUnknown, 0L);
            Drain();
            _persistence.Begins[1].Source.SetException(new InvalidOperationException("connection lost"));
            Drain();
            _persistence.Begins[2].Source.SetCanceled();
            Drain();
            _persistence.BeginException = new InvalidOperationException("queue busy");
            _persistence.FinishBegin(3, PendingPurchaseResult.OutcomeUnknown, 0L);
            Drain();
            Assert.AreEqual(0, _outbox.Messages.Count, "the thrown fifth attempt is handled on the next tick");
            DrainAll();

            // Assert
            Assert.AreEqual(NpcShopService.PURCHASE_WRITE_ATTEMPTS, _persistence.Begins.Count, "no sixth attempt");
            Assert.AreEqual(0, CountCalls(REFUND_CREDIT));
            Assert.IsFalse(_inventory.Calls.Contains("Pickup"));
            AssertOnlyInventoryFull(92u);
        }

        // ---- review fixes: Pickup throws, cache rule D4, idempotent refund ----

        [Test]
        public void test_buy_failure_pickup_throws_after_record_rejects_cached_no_refund()
        {
            // Arrange
            _inventory.PickupException = new InvalidOperationException("bag corrupted");
            LogAssert.Expect(LogType.Error, GrantThrewError);

            // Act
            Buy(90u, HP_SMALL, 1);
            DrainAll();

            // Assert
            AssertOnlyInventoryFull(90u);
            Assert.AreEqual(0, _persistence.Refunds.Count, "grant state unknown: no refund");
            Assert.AreEqual(0, _persistence.Completes.Count, "the record stays for reconnect");
            Assert.AreEqual(0, CountCalls(REFUND_CREDIT));
            Assert.AreEqual(RICH - HP_SMALL_PRICE, Balance);

            // A repeat gets the cached rejection and does not debit again.
            _inventory.PickupException = null;
            Buy(90u, HP_SMALL, 1);
            DrainAll();
            Assert.AreEqual(2, _outbox.Messages.Count);
            Assert.AreEqual(RejectedInventoryFull.MessageTypeId, _outbox.Messages[1].MessageTypeId);
            Assert.AreEqual(1, CountCalls(SPEND));
            Assert.AreEqual(1, _persistence.Begins.Count);
        }

        [TestCase("BeginFailed")]
        [TestCase("BeginExhausted")]
        [TestCase("RefundFailed")]
        public void test_buy_failure_repeat_after_each_rejection_gets_cached_reply_no_second_debit(string branch)
        {
            // Arrange
            switch (branch)
            {
                case "BeginFailed":
                    _persistence.AutoBeginPurchaseId = null;
                    LogAssert.Expect(LogType.Error, BeginFailedError);
                    Buy(93u, HP_SMALL, 1);
                    _persistence.FinishBegin(0, PendingPurchaseResult.DatabaseError, 0L);
                    break;
                case "BeginExhausted":
                    _persistence.AutoBeginPurchaseId = null;
                    for (int i = 1; i < NpcShopService.PURCHASE_WRITE_ATTEMPTS; i++)
                    {
                        LogAssert.Expect(LogType.Warning, BeginRetryWarning);
                    }

                    LogAssert.Expect(LogType.Error, BeginExhaustedError);
                    Buy(93u, HP_SMALL, 1);
                    for (int i = 0; i < NpcShopService.PURCHASE_WRITE_ATTEMPTS; i++)
                    {
                        _persistence.FinishBegin(i, PendingPurchaseResult.OutcomeUnknown, 0L);
                        Drain();
                    }

                    break;
                default:
                    FillBag();
                    _persistence.RefundResults.Enqueue(CharacterSaveResult.DatabaseError);
                    LogAssert.Expect(LogType.Error, RefundFailedError);
                    Buy(93u, HP_SMALL, 1);
                    break;
            }

            DrainAll();
            int begins = _persistence.Begins.Count;
            uint balance = Balance;

            // Act
            Buy(93u, HP_SMALL, 1);
            DrainAll();

            // Assert
            Assert.AreEqual(2, _outbox.Messages.Count);
            Assert.AreEqual(RejectedInventoryFull.MessageTypeId, _outbox.Messages[0].MessageTypeId);
            Assert.AreEqual(RejectedInventoryFull.MessageTypeId, _outbox.Messages[1].MessageTypeId, "cached (D4)");
            Assert.AreEqual(1, CountCalls(SPEND), "no second debit");
            Assert.AreEqual(begins, _persistence.Begins.Count, "no second record");
            Assert.AreEqual(balance, Balance);
        }

        [Test]
        public void test_buy_failure_repeat_while_in_flight_gets_no_reply_and_no_debit()
        {
            // Arrange
            _persistence.AutoBeginPurchaseId = null;
            Buy(94u, HP_SMALL, 1);

            // Act
            Buy(94u, HP_SMALL, 1);

            // Assert
            Assert.AreEqual(0, _outbox.Messages.Count, "in flight: no reply");
            Assert.AreEqual(1, CountCalls(SPEND));
            Assert.AreEqual(1, _persistence.Begins.Count);
            _persistence.FinishBegin(0, PendingPurchaseResult.Success, PURCHASE_ID);
            DrainAll();
            Assert.AreEqual(1, _outbox.Messages.Count);
            Assert.AreEqual(BuyResult.MessageTypeId, _outbox.Messages[0].MessageTypeId);
        }

        [Test]
        public void test_buy_failure_refund_committed_but_unknown_with_real_store_credits_once()
        {
            // Arrange: the first refund commits in the store and reports OutcomeUnknown; the retry finds no
            // record and returns Success (idempotent).
            var store = new InMemoryCharacterRecordStore(() => StoreNow);
            CharacterRecord record = CharacterStubDefaults.CreateRecord(Account, Player, 1);
            record.GoldBalance = RICH;
            Assert.IsTrue(store.InsertAsync(record, CancellationToken.None).Result);
            var persistence = new StoreBackedPurchasePersistence(store) { RefundUnknownAfterCommit = 1 };
            _service = CreateService(_sessions, persistence);
            FillBag();
            LogAssert.Expect(LogType.Warning, RefundRetryWarning);

            // Act
            Buy(95u, HP_SMALL, 3);
            DrainAll();

            // Assert
            AssertOnlyInventoryFull(95u);
            Assert.AreEqual(1, CountCalls(REFUND_CREDIT), "credited once");
            Assert.AreEqual(0, persistence.LoadOutstandingPurchases(Player, CancellationToken.None).Result.Count);
            Assert.AreEqual(RICH, store.FetchAsync(Player, CancellationToken.None).Result.GoldBalance);
            Assert.AreEqual(RICH, Balance);
        }

        // ---- Story 009 D1: the in-flight set follows the buy until its last store write ----

        private static readonly Regex CompleteFailedError = new Regex("BuyCompletePurchaseFailed");

        private bool InFlight(uint requestId) => _inFlight.IsInFlight(Player, requestId);

        [Test]
        public void test_buy_in_flight_set_holds_the_buy_until_complete_purchase_succeeds()
        {
            // Arrange / Act: the request tick (BeginPurchase tracked, not drained)
            Buy(200u, HP_SMALL, 1);

            // Assert
            Assert.IsTrue(InFlight(200u), "in flight from BeginPurchase on");

            // Act: grant, BuyResult and CompletePurchase started; its result not drained yet
            Drain();

            // Assert
            Assert.AreEqual(BuyResult.MessageTypeId, _outbox.Messages[0].MessageTypeId, "BuyResult sent");
            Assert.AreEqual(1, _persistence.Completes.Count);
            Assert.IsTrue(InFlight(200u), "still in flight while CompletePurchase is pending");

            // Act
            DrainAll();

            // Assert
            Assert.IsFalse(InFlight(200u), "removed after CompletePurchase Success");
            Assert.AreEqual(0, _inFlight.KeyCount);
        }

        [Test]
        public void test_buy_in_flight_set_removed_when_complete_purchase_attempts_run_out()
        {
            // Arrange
            for (int i = 0; i < NpcShopService.COMPLETE_PURCHASE_ATTEMPTS; i++)
            {
                _persistence.CompleteResults.Enqueue(CharacterSaveResult.DatabaseError);
            }

            LogAssert.Expect(LogType.Error, CompleteFailedError);

            // Act
            Buy(201u, HP_SMALL, 1);
            DrainAll();

            // Assert
            Assert.AreEqual(NpcShopService.COMPLETE_PURCHASE_ATTEMPTS, _persistence.Completes.Count);
            Assert.IsFalse(InFlight(201u), "the outstanding record is the next reconnect's (Story 006 AC-5)");
        }

        [Test]
        public void test_buy_in_flight_set_removed_after_a_successful_refund()
        {
            // Arrange
            FillBag();

            // Act
            Buy(202u, HP_SMALL, 1);
            Assert.IsTrue(InFlight(202u));
            DrainAll();

            // Assert
            AssertOnlyInventoryFull(202u);
            Assert.IsFalse(InFlight(202u));
        }

        [TestCase(CharacterSaveResult.DatabaseError)]
        [TestCase(CharacterSaveResult.CharacterNotFound)]
        public void test_buy_in_flight_set_removed_after_a_definite_refund_failure(CharacterSaveResult failure)
        {
            // Arrange
            FillBag();
            _persistence.RefundResults.Enqueue(failure);
            LogAssert.Expect(LogType.Error, RefundFailedError);

            // Act
            Buy(203u, HP_SMALL, 1);
            DrainAll();

            // Assert
            Assert.IsFalse(InFlight(203u), "the kept record is refunded at the next reconnect");
        }

        [Test]
        public void test_buy_in_flight_set_removed_when_refund_attempts_run_out()
        {
            // Arrange
            FillBag();
            for (int i = 0; i < NpcShopService.PURCHASE_WRITE_ATTEMPTS; i++)
            {
                _persistence.RefundResults.Enqueue(CharacterSaveResult.OutcomeUnknown);
            }

            for (int i = 1; i < NpcShopService.PURCHASE_WRITE_ATTEMPTS; i++)
            {
                LogAssert.Expect(LogType.Warning, RefundRetryWarning);
            }

            LogAssert.Expect(LogType.Error, RefundExhaustedError);

            // Act
            Buy(204u, HP_SMALL, 1);
            DrainAll();

            // Assert
            Assert.IsFalse(InFlight(204u));
        }

        [Test]
        public void test_buy_in_flight_set_removed_after_a_definite_begin_failure()
        {
            // Arrange
            _persistence.AutoBeginPurchaseId = null;
            Buy(205u, HP_SMALL, 1);
            LogAssert.Expect(LogType.Error, BeginFailedError);
            Assert.IsTrue(InFlight(205u));

            // Act
            _persistence.FinishBegin(0, PendingPurchaseResult.DatabaseError, 0L);
            DrainAll();

            // Assert
            Assert.IsFalse(InFlight(205u));
        }

        [Test]
        public void test_buy_in_flight_set_held_across_begin_retries_and_removed_when_they_run_out()
        {
            // Arrange
            _persistence.AutoBeginPurchaseId = null;
            Buy(206u, HP_SMALL, 1);
            for (int i = 1; i < NpcShopService.PURCHASE_WRITE_ATTEMPTS; i++)
            {
                LogAssert.Expect(LogType.Warning, BeginRetryWarning);
            }

            LogAssert.Expect(LogType.Error, BeginExhaustedError);

            // Act / Assert
            for (int i = 0; i < NpcShopService.PURCHASE_WRITE_ATTEMPTS; i++)
            {
                Assert.IsTrue(InFlight(206u), "in flight during attempt " + (i + 1));
                _persistence.FinishBegin(i, PendingPurchaseResult.OutcomeUnknown, 0L);
                Drain();
            }

            DrainAll();
            Assert.IsFalse(InFlight(206u));
        }

        [Test]
        public void test_buy_in_flight_set_removed_when_begin_throws_synchronously()
        {
            // Arrange
            _persistence.BeginException = new InvalidOperationException("no write queue");
            LogAssert.Expect(LogType.Error, BeginThrewError);

            // Act
            Assert.Throws<InvalidOperationException>(() => Buy(207u, HP_SMALL, 1));

            // Assert
            Assert.IsFalse(InFlight(207u));
            Assert.AreEqual(0, _inFlight.KeyCount);
        }

        [Test]
        public void test_buy_in_flight_set_removed_when_the_grant_throws()
        {
            // Arrange
            _inventory.PickupException = new InvalidOperationException("bag corrupted");
            LogAssert.Expect(LogType.Error, new Regex("CRITICAL BuyGrantThrew: .*requestId=208 "));

            // Act
            Buy(208u, HP_SMALL, 1);
            DrainAll();

            // Assert
            Assert.IsFalse(InFlight(208u), "the record stays for the next reconnect");
        }

        [Test]
        public void test_buy_in_flight_set_two_buys_with_one_request_id_stay_until_both_end()
        {
            // Arrange: the client's counter restarts on a new open, so a second buy can reuse request 209
            _persistence.AutoBeginPurchaseId = null;
            Buy(209u, HP_SMALL, 1);
            _cache.ClearCharacter(Player);
            Buy(209u, HP_SMALL, 1);
            Assert.AreEqual(2, _persistence.Begins.Count, "two buys started");

            // Act: the first ends
            _persistence.FinishBegin(0, PendingPurchaseResult.Success, FIRST_PURCHASE_ID);
            Drain(); // grant, BuyResult, CompletePurchase started
            Drain(); // CompletePurchase done; the second begin is still pending

            // Assert
            Assert.IsTrue(InFlight(209u), "the second buy is still in flight");

            // Act: the second ends
            _persistence.FinishBegin(1, PendingPurchaseResult.Success, FIRST_PURCHASE_ID + 1);
            DrainAll();

            // Assert
            Assert.IsFalse(InFlight(209u));
            Assert.AreEqual(0, _inFlight.KeyCount);
        }

        // ---- Story 009 review: untracked writes, the refund-time read, a buy ended twice ----

        private static readonly Regex UntrackedError = new Regex("CRITICAL BuyPurchaseWriteUntracked");

        /// <summary>
        /// The service's completion queue: forwards to the fixture's queue, except that the listed <c>Track</c> calls
        /// (1-based) throw; with <see cref="RegisterBeforeThrow"/> the call is tracked first, so its callback still runs.
        /// </summary>
        private sealed class ScriptedTrackQueue : ITickCompletionQueue
        {
            private readonly ITickCompletionQueue _inner;
            private int _calls;

            public ScriptedTrackQueue(ITickCompletionQueue inner)
            {
                _inner = inner;
            }

            public readonly HashSet<int> ThrowOnCalls = new HashSet<int>();

            public bool RegisterBeforeThrow;

            public int InFlightCount => _inner.InFlightCount;

            public void Track<T>(System.Threading.Tasks.Task<T> task, CancellationTokenSource cancellation,
                Action<TickTaskResult<T>> onCompletedOnTick)
            {
                _calls++;
                if (!ThrowOnCalls.Contains(_calls))
                {
                    _inner.Track(task, cancellation, onCompletedOnTick);
                    return;
                }

                if (RegisterBeforeThrow)
                {
                    _inner.Track(task, cancellation, onCompletedOnTick);
                }

                throw new InvalidOperationException("scripted Track failure");
            }

            public void Drain(uint currentTick) => _inner.Drain(currentTick);

            public void DrainOnShutdown(TimeSpan timeout) => _inner.DrainOnShutdown(timeout);
        }

        private ScriptedTrackQueue UseScriptedQueue()
        {
            var queue = new ScriptedTrackQueue(_completions);
            _service = new NpcShopService(_sessions, _inventory, _items, _currency, _goldState, _catalog, _persistence,
                queue, _cache, _outbox, _inFlight);
            return queue;
        }

        [Test]
        public void test_buy_in_flight_set_removed_when_begin_purchase_is_untracked()
        {
            // Arrange
            ScriptedTrackQueue queue = UseScriptedQueue();
            queue.ThrowOnCalls.Add(1);
            LogAssert.Expect(LogType.Error, UntrackedError);

            // Act
            Buy(210u, HP_SMALL, 1);

            // Assert
            Assert.IsFalse(InFlight(210u), "the write may still commit; the next reconnect owns the record");
            AssertOnlyInventoryFull(210u);
        }

        [Test]
        public void test_buy_in_flight_set_removed_when_refund_purchase_is_untracked()
        {
            // Arrange
            FillBag();
            ScriptedTrackQueue queue = UseScriptedQueue();
            queue.ThrowOnCalls.Add(2); // 1 = BeginPurchase, 2 = RefundPurchase
            LogAssert.Expect(LogType.Error, UntrackedError);

            // Act
            Buy(211u, HP_SMALL, 1);
            DrainAll();

            // Assert
            Assert.AreEqual(1, _persistence.Refunds.Count);
            Assert.IsFalse(InFlight(211u));
            AssertOnlyInventoryFull(211u);
        }

        [Test]
        public void test_buy_in_flight_set_removed_when_complete_purchase_cannot_be_tracked()
        {
            // Arrange
            ScriptedTrackQueue queue = UseScriptedQueue();
            queue.ThrowOnCalls.Add(2); // both CompletePurchase attempts
            queue.ThrowOnCalls.Add(3);
            LogAssert.Expect(LogType.Error, CompleteFailedError);

            // Act
            Buy(212u, HP_SMALL, 1);
            DrainAll();

            // Assert
            Assert.AreEqual(BuyResult.MessageTypeId, _outbox.Messages[0].MessageTypeId, "granted and answered");
            Assert.AreEqual(NpcShopService.COMPLETE_PURCHASE_ATTEMPTS, _persistence.Completes.Count);
            Assert.IsFalse(InFlight(212u));
        }

        [Test]
        public void test_buy_in_flight_set_removed_when_the_refund_time_gold_read_throws()
        {
            // Arrange
            FillBag();
            Buy(213u, HP_SMALL, 1); // the request-tick read succeeds
            _goldState.ThrowOnRead = new InvalidOperationException("currency broke");
            LogAssert.Expect(LogType.Error, new Regex(
                @"CRITICAL BuyRefundFailed: .*requestId=213 .*gold state read threw InvalidOperationException"));

            // Act
            Assert.DoesNotThrow(DrainAll);

            // Assert
            Assert.AreEqual(0, _persistence.Refunds.Count, "no refund write without the frozen values");
            Assert.IsFalse(InFlight(213u), "the key does not leak");
            AssertOnlyInventoryFull(213u);
        }

        [Test]
        public void test_buy_in_flight_set_a_buy_ended_twice_does_not_remove_another_buy_with_its_key()
        {
            // Arrange: buy 1's BeginPurchase is tracked and then Track throws (untracked: ended once), so its late
            // callback still runs and reaches CompletePurchase (a second end). Buy 2 reuses the request id.
            _persistence.AutoBeginPurchaseId = null;
            ScriptedTrackQueue queue = UseScriptedQueue();
            queue.ThrowOnCalls.Add(1);
            queue.RegisterBeforeThrow = true;
            LogAssert.Expect(LogType.Error, UntrackedError);
            Buy(214u, HP_SMALL, 1);
            Assert.IsFalse(InFlight(214u), "buy 1 ended at the untracked write");
            _cache.ClearCharacter(Player);
            Buy(214u, HP_SMALL, 1);
            Assert.IsTrue(InFlight(214u), "buy 2 in flight");

            // Act: buy 1's late BeginPurchase result, grant and CompletePurchase
            _persistence.FinishBegin(0, PendingPurchaseResult.Success, FIRST_PURCHASE_ID);
            Drain();
            Drain();

            // Assert
            Assert.AreEqual(1, _persistence.Completes.Count, "buy 1 reached CompletePurchase");
            Assert.IsTrue(InFlight(214u), "buy 1's second end must not remove buy 2");
        }
    }
}
#endif
