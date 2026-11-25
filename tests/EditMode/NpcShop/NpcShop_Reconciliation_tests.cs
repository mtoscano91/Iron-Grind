using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using IronGrind.CharacterPersistence;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.Networking;
using IronGrind.ServerLogic.Gateway;
using IronGrind.ServerLogic.ZoneInstancing;
using IronGrind.ServerLogic.ZoneServer;
using IronGrind.Tests.EditMode.CharacterPersistence;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace IronGrind.Tests.EditMode.NpcShop
{
    /// <summary>
    /// NPC Shop Story 008 (TR-shop-007): reconnect purchase refunds. <see cref="PendingPurchaseReconciler"/> on its own over a
    /// real <see cref="InMemoryCharacterRecordStore"/> and <see cref="TickCompletionQueue"/>, then through a real
    /// <see cref="ZoneInstancingWiring"/> (load path and token-path re-auth). Ticks are pumped by hand; nothing sleeps.
    /// </summary>
    [TestFixture]
    internal sealed class NpcShop_Reconciliation_Tests
    {
        private const uint CHARACTER = 501u;
        private const uint ACCOUNT = 1001u;
        private const uint ITEM = 77u;
        private const uint BALANCE = 100u;
        private const uint VERSION = 3u;
        private const uint ZONE_RAW = 7u;
        private const int HZ = 20;
        private const uint CLIENT = 3001u;
        private const uint NEW_CLIENT = 3002u;
        private const int GHOST_AFTER_TICKS = 260;

        private static readonly DateTime StoreNow = new DateTime(2026, 11, 25, 8, 0, 0, DateTimeKind.Utc);
        private static CharacterID Char => new CharacterID(CHARACTER);
        private static ZoneID Zone => new ZoneID(ZONE_RAW);

        // ----- fakes ----------------------------------------------------------------------------

        /// <summary>
        /// Purchase methods go to the real in-memory store (synchronous), with scripted refund results, held refunds and a
        /// load fault; <c>LoadCharacter</c> returns a source the test completes; saves succeed.
        /// </summary>
        private sealed class ReconcilePersistence : ICharacterPersistence, ICharacterSessionRelease
        {
            private readonly InMemoryCharacterRecordStore _store;

            public ReconcilePersistence(InMemoryCharacterRecordStore store)
            {
                _store = store;
            }

            public readonly List<TaskCompletionSource<CharacterLoadResult>> Loads = new List<TaskCompletionSource<CharacterLoadResult>>();
            public readonly List<(long PurchaseId, CharacterID CharId, uint Balance, uint Version)> Refunds =
                new List<(long, CharacterID, uint, uint)>();
            public readonly Queue<CharacterSaveResult> ScriptedRefunds = new Queue<CharacterSaveResult>();
            public readonly List<Action> Held = new List<Action>();
            public int HoldRefunds;
            public int FaultRefunds;
            public int ThrowRefunds;
            public Exception LoadOutstandingThrow;
            public Action OnSaveSession;
            public Exception LoadOutstandingFault;
            public int LoadOutstandingCalls;

            public Task<CharacterLoadResult> LoadCharacter(CharacterID id, AccountID ownerAccountID, CancellationToken ct)
            {
                var source = new TaskCompletionSource<CharacterLoadResult>();
                Loads.Add(source);
                return source.Task;
            }

            public Task<CharacterSaveResult> RefundPurchase(long purchaseId, CharacterID charId, uint goldBalance, uint goldVersion,
                CancellationToken ct)
            {
                Refunds.Add((purchaseId, charId, goldBalance, goldVersion));
                if (HoldRefunds > 0)
                {
                    HoldRefunds--;
                    var held = new TaskCompletionSource<CharacterSaveResult>();
                    Held.Add(() => held.SetResult(StoreRefund(purchaseId, charId, goldBalance, goldVersion)));
                    return held.Task;
                }

                if (ThrowRefunds > 0)
                {
                    ThrowRefunds--;
                    throw new InvalidOperationException("scripted sync throw");
                }

                if (FaultRefunds > 0)
                {
                    FaultRefunds--;
                    return Task.FromException<CharacterSaveResult>(new InvalidOperationException("scripted"));
                }

                if (ScriptedRefunds.Count > 0)
                {
                    return Task.FromResult(ScriptedRefunds.Dequeue()); // not applied in the store
                }

                return Task.FromResult(StoreRefund(purchaseId, charId, goldBalance, goldVersion));
            }

            public void ReleaseHeld()
            {
                List<Action> held = new List<Action>(Held);
                Held.Clear();
                foreach (Action release in held)
                {
                    release();
                }
            }

            private CharacterSaveResult StoreRefund(long purchaseId, CharacterID charId, uint goldBalance, uint goldVersion)
            {
                PendingPurchaseWriteOutcome outcome =
                    _store.RefundPurchaseAsync(purchaseId, charId, goldBalance, goldVersion, CancellationToken.None).Result;
                return outcome == PendingPurchaseWriteOutcome.OtherCharacter ? CharacterSaveResult.CharacterNotFound : CharacterSaveResult.Success;
            }

            public Task<IReadOnlyList<PendingPurchaseRecord>> LoadOutstandingPurchases(CharacterID charId, CancellationToken ct)
            {
                LoadOutstandingCalls++;
                if (LoadOutstandingThrow != null)
                {
                    throw LoadOutstandingThrow;
                }

                return LoadOutstandingFault != null
                    ? Task.FromException<IReadOnlyList<PendingPurchaseRecord>>(LoadOutstandingFault)
                    : _store.LoadOutstandingAsync(charId, ct);
            }

            public Task<CharacterSaveResult> SaveSession(CharacterID id, SessionEndReason reason, CancellationToken ct)
            {
                OnSaveSession?.Invoke();
                return Task.FromResult(CharacterSaveResult.Success);
            }

            public Task<CharacterSaveResult> SaveSession(CharacterID id, SessionEndReason reason, float hpOverride, CancellationToken ct)
            {
                OnSaveSession?.Invoke();
                return Task.FromResult(CharacterSaveResult.Success);
            }

            public bool ReleaseSession(CharacterID id, out EntityID entityId)
            {
                entityId = EntityID.Invalid;
                return false;
            }

            public Task<CharacterSaveResult> SaveIrreversibleOutcome(CharacterID id, IrreversibleOutcomeTrigger trigger, CancellationToken ct) =>
                throw new NotSupportedException();

            public Task CreateStub(AccountID accountId, CharacterID characterId, byte classType, CancellationToken ct) =>
                throw new NotSupportedException();

            public Task<PendingPurchaseBeginResult> BeginPurchase(CharacterID charId, PendingPurchaseRecord record, uint goldBalance,
                uint goldVersion, CancellationToken ct) => throw new NotSupportedException();

            public Task<CharacterSaveResult> CompletePurchase(long purchaseId, CharacterID charId, CancellationToken ct) =>
                throw new NotSupportedException();
        }

        /// <summary>Reports the listed request ids in flight (D2).</summary>
        private sealed class ListedInFlight : IPurchaseInFlightQuery
        {
            public readonly HashSet<uint> RequestIds = new HashSet<uint>();

            public bool IsInFlight(CharacterID charId, uint requestId) => RequestIds.Contains(requestId);
        }

        /// <summary>Records the gold of every applied record and restores it into the Currency System, as the real applier does.</summary>
        private sealed class RestoringApplier : ILoadedRecordApplier
        {
            private readonly CurrencySystem _currency;

            public RestoringApplier(CurrencySystem currency)
            {
                _currency = currency;
            }

            public readonly List<(uint Balance, uint Version)> Applied = new List<(uint, uint)>();

            public CharacterLoadCode ApplyLoadedRecord(EntityID entityId, CharacterRecord record)
            {
                Applied.Add((record.GoldBalance, record.GoldVersion));
                _currency.RestoreCharacter(record.CharacterID, record.GoldBalance, record.GoldVersion);
                return CharacterLoadCode.Success;
            }
        }

        private sealed class FakeTicks : IServerTickSource
        {
            public uint Now;

            public uint ServerTickNumber => Now;
        }

        private sealed class NullOutbox : IClientMessageOutbox
        {
            public void Enqueue(uint clientId, ushort messageTypeId, ReadOnlySpan<byte> body, bool isCapExempt) { }
        }

        private sealed class NullDispatcher : IInboundRequestDispatcher
        {
            public void Register(InboundRequestDescriptor descriptor, InboundRequestHandler handler) { }

            public void RegisterConnectionLevel(ConnectionMessageDescriptor descriptor, IConnectionMessageSink sink) { }

            public void Seal() { }

            public bool AddConnection(uint clientId) => true;

            public void RemoveConnection(uint clientId) { }

            public void DispatchTick(uint currentTick) { }

            public int HeldCount(CharacterID charId) => 0;
        }

        private sealed class NullDisconnector : IInboundTransportDisconnector
        {
            public void DisconnectClient(ulong transportClientId) { }
        }

        private sealed class ReconnectGatewayOutbox : IGatewayLinkOutbox
        {
            public byte[] LastReconnectToken;

            public void EnqueueAdmitResult(uint requestId, bool accepted, AdmitRejectReason reason) { }

            public void EnqueueSessionReleased(AccountID account) { }

            public int EvictResults;

            public void EnqueueEvictResult(uint requestId) => EvictResults++;

            public void EnqueueReconnectResult(uint requestId, bool accepted, byte[] newToken) => LastReconnectToken = newToken;

            public void EnqueuePlayerCount(ushort count) { }

            public void EnqueueZoneDraining() { }
        }

        // ----- fixture ----------------------------------------------------------------------------

        private InMemoryCharacterRecordStore _store;
        private ReconcilePersistence _persistence;
        private TickCompletionQueue _queue;
        private uint _tick;
        private readonly List<string> _logs = new List<string>();

        [SetUp]
        public void SetUp()
        {
            _store = new InMemoryCharacterRecordStore(() => StoreNow);
            CharacterRecord record = CharacterStubDefaults.CreateRecord(new AccountID(ACCOUNT), Char, 1);
            record.GoldBalance = BALANCE;
            record.GoldVersion = VERSION;
            Assert.IsTrue(_store.InsertAsync(record, CancellationToken.None).Result);
            _persistence = new ReconcilePersistence(_store);
            _queue = new TickCompletionQueue();
            _tick = 0u;
            _logs.Clear();
            Application.logMessageReceived += OnLog;
        }

        [TearDown]
        public void TearDown()
        {
            Application.logMessageReceived -= OnLog;
            foreach (TaskCompletionSource<CharacterLoadResult> load in _persistence.Loads)
            {
                load.TrySetCanceled();
            }

            _persistence.ReleaseHeld();
            _queue.DrainOnShutdown(TimeSpan.FromMilliseconds(200));
        }

        private void OnLog(string condition, string stackTrace, LogType type) => _logs.Add(condition);

        private int LogCount(string token)
        {
            int count = 0;
            foreach (string line in _logs)
            {
                if (line.Contains(token))
                {
                    count++;
                }
            }

            return count;
        }

        private void Pump(int ticks = 4)
        {
            for (int i = 0; i < ticks; i++)
            {
                _tick++;
                _queue.Drain(_tick);
            }
        }

        private long SeedPurchase(uint requestId, uint totalCost)
        {
            CharacterRecord stored = StoredRecord();
            var purchase = new PendingPurchaseRecord(0L, Char, requestId, ITEM, 1, totalCost, PendingPurchaseState.GoldDebited);
            long id = _store.BeginPurchaseAsync(purchase, stored.GoldBalance, stored.GoldVersion, CancellationToken.None).Result;
            Assert.Greater(id, 0L, "seeded purchase");
            return id;
        }

        private CharacterRecord StoredRecord() => _store.FetchAsync(Char, CancellationToken.None).Result;

        private int Outstanding() => _store.LoadOutstandingAsync(Char, CancellationToken.None).Result.Count;

        private CharacterRecord LoadedCopy(uint balance = BALANCE, uint version = VERSION)
        {
            CharacterRecord record = StoredRecord();
            record.GoldBalance = balance;
            record.GoldVersion = version;
            return record;
        }

        private PurchaseReconcileSummary? ReconcileLoaded(CharacterRecord record, IPurchaseInFlightQuery inFlight = null, int pump = 12)
        {
            var reconciler = new PendingPurchaseReconciler(_persistence, _queue, inFlight);
            PurchaseReconcileSummary? summary = null;
            reconciler.Reconcile(Char, new LoadedRecordRefundGold(record), s => summary = s);
            Pump(pump);
            Assert.IsFalse(reconciler.IsRunning(Char), "run finished");
            return summary;
        }

        // ----- reconciler: load path (AC-1, AC-4) -----------------------------------------------------

        [Test]
        public void test_reconciler_load_path_one_record_refunds_store_first_and_updates_the_loaded_record()
        {
            // Arrange
            long id = SeedPurchase(42u, 90u);
            CharacterRecord loaded = LoadedCopy();
            LogAssert.Expect(LogType.Log, new Regex(@"PendingPurchaseReconciled: charId=.*501.* itemId=77 quantity=1 totalCost=90 requestId=42 purchaseId=" + id));

            // Act
            PurchaseReconcileSummary? summary = ReconcileLoaded(loaded);

            // Assert
            Assert.AreEqual(1, _persistence.Refunds.Count);
            Assert.AreEqual((id, Char, 190u, 4u), _persistence.Refunds[0], "RefundPurchase(id, charId, balance + total, version + 1)");
            Assert.AreEqual(0, Outstanding(), "the record is gone");
            Assert.AreEqual(190u, StoredRecord().GoldBalance);
            Assert.AreEqual(4u, StoredRecord().GoldVersion);
            Assert.AreEqual(190u, loaded.GoldBalance, "the loaded record carries the refund (memory credit)");
            Assert.AreEqual(4u, loaded.GoldVersion);
            Assert.AreEqual(1, LogCount("PendingPurchaseReconciled"));
            Assert.IsTrue(summary.HasValue);
            Assert.AreEqual(1, summary.Value.Refunded);
            Assert.AreEqual(0, LogCount("PendingPurchaseReconcileMultiple"));
        }

        [Test]
        public void test_reconciler_load_path_two_records_refund_sequentially_from_the_updated_record_with_one_warning()
        {
            // Arrange
            long first = SeedPurchase(42u, 90u);
            long second = SeedPurchase(43u, 40u);
            CharacterRecord loaded = LoadedCopy();
            LogAssert.Expect(LogType.Warning, new Regex(@"PendingPurchaseReconcileMultiple: .*count=2"));

            // Act
            PurchaseReconcileSummary? summary = ReconcileLoaded(loaded);

            // Assert
            Assert.AreEqual(2, _persistence.Refunds.Count);
            Assert.AreEqual((first, Char, 190u, 4u), _persistence.Refunds[0]);
            Assert.AreEqual((second, Char, 230u, 5u), _persistence.Refunds[1], "the second refund starts from the first one's values");
            Assert.AreEqual(230u, loaded.GoldBalance);
            Assert.AreEqual(5u, loaded.GoldVersion);
            Assert.AreEqual(0, Outstanding());
            Assert.AreEqual(2, LogCount("PendingPurchaseReconciled"));
            Assert.AreEqual(1, LogCount("PendingPurchaseReconcileMultiple"));
            Assert.AreEqual(2, summary.Value.Refunded);
        }

        [Test]
        public void test_reconciler_three_records_all_refunded_and_one_warning_with_count_three()
        {
            // Arrange
            SeedPurchase(1u, 10u);
            SeedPurchase(2u, 20u);
            SeedPurchase(3u, 30u);
            LogAssert.Expect(LogType.Warning, new Regex(@"PendingPurchaseReconcileMultiple: .*count=3"));

            // Act
            PurchaseReconcileSummary? summary = ReconcileLoaded(LoadedCopy());

            // Assert
            Assert.AreEqual(3, _persistence.Refunds.Count);
            Assert.AreEqual(3, summary.Value.Refunded);
            Assert.AreEqual(1, LogCount("PendingPurchaseReconcileMultiple"));
            Assert.AreEqual(160u, StoredRecord().GoldBalance);
        }

        [Test]
        public void test_reconciler_refund_near_the_cap_is_clamped_to_gold_cap()
        {
            // Arrange
            long id = SeedPurchase(42u, 90u);
            CharacterRecord loaded = LoadedCopy(CurrencySystem.GOLD_CAP - 10u);

            // Act
            ReconcileLoaded(loaded);

            // Assert
            Assert.AreEqual((id, Char, CurrencySystem.GOLD_CAP, 4u), _persistence.Refunds[0]);
            Assert.AreEqual(CurrencySystem.GOLD_CAP, loaded.GoldBalance);
        }

        [Test]
        public void test_reconciler_second_run_after_a_refund_finds_nothing_and_refunds_once()
        {
            // Arrange
            SeedPurchase(42u, 90u);
            ReconcileLoaded(LoadedCopy());

            // Act
            CharacterRecord again = LoadedCopy(190u, 4u);
            PurchaseReconcileSummary? summary = ReconcileLoaded(again);

            // Assert
            Assert.AreEqual(1, _persistence.Refunds.Count, "AC-4: the second reconnect refunds nothing");
            Assert.AreEqual(0, summary.Value.Outstanding);
            Assert.AreEqual(190u, again.GoldBalance);
        }

        [Test]
        public void test_reconciler_no_outstanding_record_makes_no_store_write_and_finishes()
        {
            // Act
            PurchaseReconcileSummary? summary = ReconcileLoaded(LoadedCopy());

            // Assert
            Assert.AreEqual(1, _persistence.LoadOutstandingCalls);
            Assert.AreEqual(0, _persistence.Refunds.Count);
            Assert.IsTrue(summary.HasValue);
            Assert.AreEqual(0, summary.Value.Outstanding);
        }

        // ----- reconciler: re-auth credit (AC-2) ----------------------------------------------------

        [Test]
        public void test_reconciler_currency_path_writes_the_store_before_add_gold_and_credits_once()
        {
            // Arrange
            long id = SeedPurchase(42u, 90u);
            var currencySystem = new CurrencySystem();
            currencySystem.RestoreCharacter(Char, BALANCE, VERSION);
            var currency = new RecordingCurrency(currencySystem);
            int refundsAtAddGold = -1;
            currency.OnCall = call =>
            {
                if (call.StartsWith("AddGold"))
                {
                    refundsAtAddGold = _persistence.Refunds.Count;
                }
            };
            var reconciler = new PendingPurchaseReconciler(_persistence, _queue);

            // Act
            reconciler.Reconcile(Char, new CurrencyRefundGold(Char, currency, currencySystem), _ => { });
            Pump(8);

            // Assert
            Assert.AreEqual((id, Char, 190u, 4u), _persistence.Refunds[0]);
            Assert.AreEqual(1, refundsAtAddGold, "store first, then memory");
            Assert.AreEqual(190u, currencySystem.GetBalance(Char));
            Assert.IsTrue(currencySystem.TryGetState(Char, out _, out uint version));
            Assert.AreEqual(4u, version, "memory version matches the stored one");
        }

        [Test]
        public void test_reconciler_currency_path_state_unreadable_logs_failed_and_writes_nothing()
        {
            // Arrange
            SeedPurchase(42u, 90u);
            var reconciler = new PendingPurchaseReconciler(_persistence, _queue);
            PurchaseReconcileSummary? summary = null;
            LogAssert.Expect(LogType.Error, new Regex(@"CRITICAL PurchaseReconcileFailed: .*requestId=42 .*gold state unreadable"));

            // Act
            reconciler.Reconcile(Char, new CurrencyRefundGold(Char, new CurrencySystem(), new MissingCurrencyState()), s => summary = s);
            Pump(6);

            // Assert
            Assert.AreEqual(0, _persistence.Refunds.Count);
            Assert.AreEqual(1, Outstanding());
            Assert.AreEqual(1, summary.Value.Failed);
        }

        [Test]
        public void test_reconciler_currency_path_add_gold_failure_logs_credit_lost_and_the_store_keeps_the_refund()
        {
            // Arrange
            SeedPurchase(42u, 90u);
            var currencySystem = new CurrencySystem();
            currencySystem.RestoreCharacter(Char, BALANCE, VERSION);
            var currency = new RecordingCurrency(currencySystem) { AddGoldFailure = GoldMutationError.CharacterNotFound };
            var reconciler = new PendingPurchaseReconciler(_persistence, _queue);
            LogAssert.Expect(LogType.Error, new Regex(@"CRITICAL PurchaseReconcileCreditLost: .*requestId=42 totalCost=90 storedBalance=190 storedVersion=4"));

            // Act
            reconciler.Reconcile(Char, new CurrencyRefundGold(Char, currency, currencySystem), _ => { });
            Pump(8);

            // Assert
            Assert.AreEqual(100u, currencySystem.GetBalance(Char));
            Assert.AreEqual(190u, StoredRecord().GoldBalance);
            Assert.AreEqual(0, Outstanding());
        }

        // ----- reconciler: outcomes (AC-6, AC-7) ----------------------------------------------------

        [Test]
        public void test_reconciler_outcome_unknown_then_success_retries_with_identical_arguments_and_credits_once()
        {
            // Arrange
            long id = SeedPurchase(42u, 90u);
            _persistence.ScriptedRefunds.Enqueue(CharacterSaveResult.OutcomeUnknown);
            CharacterRecord loaded = LoadedCopy();
            LogAssert.Expect(LogType.Warning, new Regex(@"PurchaseReconcileRetry: .*attempt=1 result OutcomeUnknown"));

            // Act
            PurchaseReconcileSummary? summary = ReconcileLoaded(loaded);

            // Assert
            Assert.AreEqual(2, _persistence.Refunds.Count);
            Assert.AreEqual((id, Char, 190u, 4u), _persistence.Refunds[0]);
            Assert.AreEqual(_persistence.Refunds[0], _persistence.Refunds[1], "same arguments");
            Assert.AreEqual(190u, loaded.GoldBalance, "credited once");
            Assert.AreEqual(1, summary.Value.Refunded);
            Assert.AreEqual(1, LogCount("PendingPurchaseReconciled"));
        }

        [Test]
        public void test_reconciler_faulted_refund_task_is_an_unknown_outcome_and_retried()
        {
            // Arrange
            SeedPurchase(42u, 90u);
            _persistence.FaultRefunds = 1;
            CharacterRecord loaded = LoadedCopy();
            LogAssert.Expect(LogType.Warning, new Regex(@"PurchaseReconcileRetry: .*attempt=1 status Faulted"));

            // Act
            ReconcileLoaded(loaded);

            // Assert
            Assert.AreEqual(2, _persistence.Refunds.Count);
            Assert.AreEqual(190u, loaded.GoldBalance);
        }

        [Test]
        public void test_reconciler_five_unknown_outcomes_log_exhausted_keep_the_record_and_credit_nothing()
        {
            // Arrange
            SeedPurchase(42u, 90u);
            for (int i = 0; i < PurchaseWriteRetry.ATTEMPTS; i++)
            {
                _persistence.ScriptedRefunds.Enqueue(CharacterSaveResult.OutcomeUnknown);
            }

            CharacterRecord loaded = LoadedCopy();
            for (int attempt = 1; attempt < PurchaseWriteRetry.ATTEMPTS; attempt++)
            {
                LogAssert.Expect(LogType.Warning, new Regex(@"PurchaseReconcileRetry: .*attempt=" + attempt + " "));
            }

            LogAssert.Expect(LogType.Error, new Regex(@"CRITICAL PurchaseReconcileExhausted: .*requestId=42 .*attempts=5"));

            // Act
            PurchaseReconcileSummary? summary = ReconcileLoaded(loaded, pump: 20);

            // Assert
            Assert.AreEqual(PurchaseWriteRetry.ATTEMPTS, _persistence.Refunds.Count);
            Assert.AreEqual(1, Outstanding(), "the record stays");
            Assert.AreEqual(BALANCE, loaded.GoldBalance, "no credit");
            Assert.AreEqual(1, summary.Value.Failed);
            Assert.AreEqual(0, summary.Value.Refunded);
        }

        [Test]
        public void test_reconciler_database_error_logs_failed_keeps_the_record_and_processes_the_next_one()
        {
            // Arrange
            SeedPurchase(42u, 90u);
            long second = SeedPurchase(43u, 40u);
            _persistence.ScriptedRefunds.Enqueue(CharacterSaveResult.DatabaseError);
            CharacterRecord loaded = LoadedCopy();
            LogAssert.Expect(LogType.Warning, new Regex("PendingPurchaseReconcileMultiple"));
            LogAssert.Expect(LogType.Error, new Regex(@"CRITICAL PurchaseReconcileFailed: .*requestId=42 .*result DatabaseError"));

            // Act
            PurchaseReconcileSummary? summary = ReconcileLoaded(loaded);

            // Assert
            Assert.AreEqual(2, _persistence.Refunds.Count);
            Assert.AreEqual((second, Char, 140u, 4u), _persistence.Refunds[1], "the failed refund credited nothing");
            Assert.AreEqual(140u, loaded.GoldBalance);
            Assert.AreEqual(1, Outstanding(), "the failed record stays");
            Assert.AreEqual(1, summary.Value.Failed);
            Assert.AreEqual(1, summary.Value.Refunded);
        }

        [Test]
        public void test_reconciler_record_left_by_a_failure_is_refunded_once_by_the_next_run()
        {
            // Arrange
            long id = SeedPurchase(42u, 90u);
            _persistence.ScriptedRefunds.Enqueue(CharacterSaveResult.DatabaseError);
            LogAssert.Expect(LogType.Error, new Regex("CRITICAL PurchaseReconcileFailed"));
            ReconcileLoaded(LoadedCopy());

            // Act
            CharacterRecord next = LoadedCopy();
            ReconcileLoaded(next);
            ReconcileLoaded(LoadedCopy(190u, 4u));

            // Assert
            Assert.AreEqual(2, _persistence.Refunds.Count, "one failed call, one refund, nothing on the third run");
            Assert.AreEqual((id, Char, 190u, 4u), _persistence.Refunds[1]);
            Assert.AreEqual(190u, next.GoldBalance);
            Assert.AreEqual(0, Outstanding());
        }

        [Test]
        public void test_reconciler_load_fault_logs_load_failed_and_refunds_nothing()
        {
            // Arrange
            SeedPurchase(42u, 90u);
            _persistence.LoadOutstandingFault = new InvalidOperationException("store down");
            CharacterRecord loaded = LoadedCopy();
            LogAssert.Expect(LogType.Error, new Regex(@"CRITICAL PurchaseReconcileLoadFailed: .*status Faulted"));

            // Act
            PurchaseReconcileSummary? summary = ReconcileLoaded(loaded);

            // Assert
            Assert.AreEqual(0, _persistence.Refunds.Count);
            Assert.IsTrue(summary.Value.LoadFailed);
            Assert.AreEqual(BALANCE, loaded.GoldBalance);
        }

        // ----- reconciler: in flight (AC-8) and guards ------------------------------------------------

        [Test]
        public void test_reconciler_record_in_flight_is_skipped_and_the_others_are_refunded()
        {
            // Arrange
            SeedPurchase(42u, 90u);
            long other = SeedPurchase(43u, 40u);
            var inFlight = new ListedInFlight();
            inFlight.RequestIds.Add(42u);
            CharacterRecord loaded = LoadedCopy();
            LogAssert.Expect(LogType.Warning, new Regex("PendingPurchaseReconcileMultiple"));

            // Act
            PurchaseReconcileSummary? summary = ReconcileLoaded(loaded, inFlight);

            // Assert
            Assert.AreEqual(1, _persistence.Refunds.Count);
            Assert.AreEqual((other, Char, 140u, 4u), _persistence.Refunds[0]);
            Assert.AreEqual(140u, loaded.GoldBalance);
            Assert.AreEqual(1, Outstanding(), "the in-flight record is left to its purchase");
            Assert.AreEqual(1, summary.Value.SkippedInFlight);
            Assert.AreEqual(1, LogCount("PurchaseReconcileSkippedInFlight"));
        }

        [Test]
        public void test_reconciler_with_the_shop_in_flight_set_skips_a_buy_still_in_flight()
        {
            // Arrange: Story 009 D1, the shop's set as the query (one buy of request 42 in flight, 43 ended)
            SeedPurchase(42u, 90u);
            long other = SeedPurchase(43u, 40u);
            var inFlight = new IronGrind.ServerLogic.NpcShop.ShopPurchasesInFlight();
            inFlight.Add(Char, 42u);
            inFlight.Add(Char, 43u);
            inFlight.Remove(Char, 43u);
            CharacterRecord loaded = LoadedCopy();
            LogAssert.Expect(LogType.Warning, new Regex("PendingPurchaseReconcileMultiple"));

            // Act
            PurchaseReconcileSummary? summary = ReconcileLoaded(loaded, inFlight);

            // Assert
            Assert.AreEqual(1, _persistence.Refunds.Count);
            Assert.AreEqual(other, _persistence.Refunds[0].PurchaseId);
            Assert.AreEqual(1, Outstanding(), "the in-flight record is left to its purchase");
            Assert.AreEqual(1, summary.Value.SkippedInFlight);
        }

        [Test]
        public void test_reconciler_second_run_for_the_same_character_while_running_throws()
        {
            // Arrange
            var reconciler = new PendingPurchaseReconciler(_persistence, _queue);
            reconciler.Reconcile(Char, new LoadedRecordRefundGold(LoadedCopy()), _ => { });

            // Act / Assert
            Assert.IsTrue(reconciler.IsRunning(Char));
            Assert.Throws<InvalidOperationException>(() =>
                reconciler.Reconcile(Char, new LoadedRecordRefundGold(LoadedCopy()), _ => { }));
            Pump();
            Assert.IsFalse(reconciler.IsRunning(Char));
        }

        // ----- AC-3: the state machine no longer refunds -------------------------------------------

        [Test]
        public void test_reconciliation_complete_reauth_success_takes_no_purchase_delegates()
        {
            // Act
            MethodInfo method = typeof(ConnectionStateMachine).GetMethod(nameof(ConnectionStateMachine.CompleteReAuthSuccess));

            // Assert
            Assert.IsNotNull(method);
            foreach (ParameterInfo parameter in method.GetParameters())
            {
                StringAssert.DoesNotContain("Purchase", parameter.Name);
            }
        }

        // ----- through the zone wiring (AC-1, AC-2, AC-5, AC-9) -------------------------------------

        private FakeTicks _zoneTicks;
        private CurrencySystem _currency;
        private RestoringApplier _applier;
        private ReconnectGatewayOutbox _gatewayOutbox;
        private ZoneInstancingWiring _wiring;
        private byte[] _token0;

        private static byte[] Token(byte first)
        {
            var token = new byte[SessionHandshake.TOKEN_LENGTH];
            for (int i = 0; i < token.Length; i++)
            {
                token[i] = (byte)(first + i);
            }

            return token;
        }

        private static byte[] Body(byte[] token)
        {
            var body = new byte[SessionHandshake.BodySize];
            SessionHandshakeCodec.WriteBody(body, new SessionHandshake(Char, Zone, token));
            return body;
        }

        private void BuildWiring()
        {
            _zoneTicks = new FakeTicks();
            _currency = new CurrencySystem();
            _applier = new RestoringApplier(_currency);
            _gatewayOutbox = new ReconnectGatewayOutbox();
            _token0 = Token(0x01);
            _wiring = new ZoneInstancingWiring(Zone, _zoneTicks, _queue, new NullDispatcher(), new NullOutbox(), _persistence, _persistence,
                _applier, new CharacterMutationGate(), new RecordingInventory(), new NullDisconnector(), _ => { },
                new ZoneInstancingWiringOptions
                {
                    TickRateHz = HZ, Equipment = new FakeEquipmentService(), GatewayOutbox = _gatewayOutbox,
                    Currency = _currency, ReconcilePurchases = true
                });
            _wiring.MarkActive(Zone);
        }

        private void ZoneTick(int ticks = 1)
        {
            for (int i = 0; i < ticks; i++)
            {
                _zoneTicks.Now++;
                _queue.Drain(_zoneTicks.Now);
                _wiring.Run(_zoneTicks.Now, 0f);
            }
        }

        private SessionState StateOf()
        {
            Assert.IsTrue(_wiring.Sessions.TryGetSessionState(ACCOUNT, out SessionState state));
            return state;
        }

        // Admit + handshake on CLIENT; the load returns the stored record. Returns after the load completed.
        private void HandshakeAndLoad(uint clientId, byte[] token, uint requestId)
        {
            _wiring.GatewayAdmit.Handle(requestId, new AccountID(ACCOUNT), Char, token, _zoneTicks.Now);
            _wiring.HandshakeIntake.OnConnectionMessage(clientId, SessionHandshake.MessageTypeId, EntityID.Invalid, Body(token));
            ZoneTick();
            _persistence.Loads[_persistence.Loads.Count - 1].SetResult(
                new CharacterLoadResult(CharacterLoadCode.Success, Zone, StoredRecord()));
            ZoneTick(3);
        }

        private void Ack(uint clientId)
        {
            var buffer = new byte[ZoneEntryAck.BodySize];
            ZoneEntryAckCodec.WriteBody(buffer, new ZoneEntryAck(Zone, 1u));
            _wiring.Reclamation.OnConnectionMessage(clientId, ZoneEntryAck.MessageTypeId, EntityID.Invalid, buffer);
            ZoneTick();
        }

        // Fresh entry with no outstanding purchase, acked, then the transport drops and the session becomes a ghost.
        private void EnterAndGhost()
        {
            HandshakeAndLoad(CLIENT, _token0, 1u);
            Assert.AreEqual(SessionState.Connected, StateOf());
            Ack(CLIENT);
            _wiring.Admission.RemoveClient(CLIENT);
            _wiring.HandshakeIntake.RemoveClient(CLIENT);
            for (int i = 0; i < GHOST_AFTER_TICKS && StateOf() != SessionState.Disconnected_SessionActive; i++)
            {
                ZoneTick();
            }

            Assert.AreEqual(SessionState.Disconnected_SessionActive, StateOf());
        }

        private byte[] Rotate()
        {
            _wiring.GatewayReconnect.Handle(9u, new AccountID(ACCOUNT), _token0, _zoneTicks.Now);
            Assert.IsNotNull(_gatewayOutbox.LastReconnectToken);
            return _gatewayOutbox.LastReconnectToken;
        }

        [Test]
        public void test_zone_entry_load_path_refunds_before_the_slot_and_applies_the_refunded_record()
        {
            // Arrange
            BuildWiring();
            long id = SeedPurchase(42u, 90u);
            _persistence.HoldRefunds = 1;

            // Act: load done, refund held
            HandshakeAndLoad(CLIENT, _token0, 1u);

            // Assert (AC-5): nothing admitted while the refund runs
            Assert.AreEqual(1, _persistence.Held.Count, "the refund is in flight");
            Assert.AreEqual(0, _wiring.Pool.OccupiedPlayerCount, "no slot, no entity");
            Assert.IsFalse(_wiring.Directory.TryGetCharacterId(CLIENT, out _), "the connection plays no character yet");
            Assert.AreEqual(0, _applier.Applied.Count);
            Assert.IsTrue(_wiring.Admission.IsLoadPending(Char), "the entry stays pending");

            // Act: refund completes
            _persistence.ReleaseHeld();
            ZoneTick(3);

            // Assert (AC-1)
            Assert.AreEqual((id, Char, 190u, 4u), _persistence.Refunds[0]);
            Assert.AreEqual(1, _applier.Applied.Count);
            Assert.AreEqual((190u, 4u), _applier.Applied[0], "the applied record includes the refund");
            Assert.AreEqual(190u, _currency.GetBalance(Char));
            Assert.AreEqual(1, _wiring.Pool.OccupiedPlayerCount);
            Assert.IsTrue(_wiring.Directory.TryGetCharacterId(CLIENT, out _));
            Assert.AreEqual(SessionState.Connected, StateOf());
            Assert.AreEqual(0, Outstanding());
        }

        [Test]
        public void test_zone_entry_load_path_client_dropped_during_reconciliation_allocates_nothing_and_keeps_the_stored_refund()
        {
            // Arrange
            BuildWiring();
            SeedPurchase(42u, 90u);
            _persistence.HoldRefunds = 1;
            HandshakeAndLoad(CLIENT, _token0, 1u);

            // Act
            _wiring.Admission.RemoveClient(CLIENT);
            _persistence.ReleaseHeld();
            ZoneTick(3);

            // Assert (AC-9)
            Assert.AreEqual(0, _wiring.Pool.OccupiedPlayerCount);
            Assert.AreEqual(0, _applier.Applied.Count);
            Assert.IsFalse(_wiring.Admission.IsLoadPending(Char));
            Assert.AreEqual(190u, StoredRecord().GoldBalance, "the committed refund stays in the store");
            Assert.AreEqual(0, Outstanding());
        }

        [Test]
        public void test_zone_entry_new_handshake_during_reconciliation_loads_only_after_the_run_ended()
        {
            // Arrange: the first entry is dropped while its refund is held.
            BuildWiring();
            SeedPurchase(42u, 90u);
            _persistence.HoldRefunds = 1;
            HandshakeAndLoad(CLIENT, _token0, 1u);
            _wiring.Admission.RemoveClient(CLIENT);
            _wiring.HandshakeIntake.RemoveClient(CLIENT);
            byte[] token1 = Token(0x40);

            // Act: a new admission and handshake of the same character
            _wiring.GatewayAdmit.Handle(2u, new AccountID(ACCOUNT), Char, token1, _zoneTicks.Now);
            _wiring.HandshakeIntake.OnConnectionMessage(NEW_CLIENT, SessionHandshake.MessageTypeId, EntityID.Invalid, Body(token1));
            ZoneTick(2);

            // Assert: the second load waits for the first run
            Assert.AreEqual(1, _persistence.Loads.Count, "LoadCharacter not started while the refund may still commit");
            Assert.IsTrue(_wiring.Admission.IsLoadPending(Char));

            // Act: the held refund commits; the deferred load starts and reads the refunded gold
            _persistence.ReleaseHeld();
            ZoneTick(2);
            Assert.AreEqual(2, _persistence.Loads.Count, "the deferred load started");
            _persistence.Loads[1].SetResult(new CharacterLoadResult(CharacterLoadCode.Success, Zone, StoredRecord()));
            ZoneTick(4);

            // Assert
            Assert.AreEqual(1, _persistence.Refunds.Count, "the record was refunded once");
            Assert.AreEqual(1, _applier.Applied.Count);
            Assert.AreEqual((190u, 4u), _applier.Applied[0]);
            Assert.IsTrue(_wiring.Directory.TryGetCharacterId(NEW_CLIENT, out _));
        }

        [Test]
        public void test_zone_reauth_refunds_into_live_gold_before_the_client_is_bound()
        {
            // Arrange
            BuildWiring();
            EnterAndGhost();
            Assert.IsTrue(_wiring.Pool.TryFindPlayerByCharacter(Char, out EntityID entity));
            long id = SeedPurchase(42u, 90u); // left outstanding by a failed buy (Story 007)
            _persistence.HoldRefunds = 1;
            byte[] rotated = Rotate();

            // Act
            _wiring.HandshakeIntake.OnConnectionMessage(NEW_CLIENT, SessionHandshake.MessageTypeId, EntityID.Invalid, Body(rotated));
            ZoneTick(3);

            // Assert (AC-5): Reconnecting, the client not bound yet
            Assert.AreEqual(SessionState.Reconnecting, StateOf());
            Assert.AreEqual(1, _wiring.Admission.PendingReconnectCount);
            Assert.IsFalse(_wiring.Directory.TryGetCharacterId(NEW_CLIENT, out _), "no gameplay request reaches the character");
            Assert.AreEqual(BALANCE, _currency.GetBalance(Char), "memory not credited before the store write");

            // Act
            _persistence.ReleaseHeld();
            ZoneTick(3);

            // Assert (AC-2)
            Assert.AreEqual((id, Char, 190u, 4u), _persistence.Refunds[0], "values from the live Currency state");
            Assert.AreEqual(190u, _currency.GetBalance(Char));
            Assert.AreEqual(SessionState.Connected, StateOf());
            Assert.AreEqual(0, _wiring.Admission.PendingReconnectCount);
            Assert.IsTrue(_wiring.Pool.TryGetPlayer(entity, out ZonePlayerSlot slot));
            Assert.AreEqual(NEW_CLIENT, slot.ClientId);
            Assert.AreEqual(0, Outstanding());
        }

        [Test]
        public void test_zone_reauth_twice_refunds_the_record_once()
        {
            // Arrange
            BuildWiring();
            EnterAndGhost();
            SeedPurchase(42u, 90u);
            byte[] rotated = Rotate();
            _wiring.HandshakeIntake.OnConnectionMessage(NEW_CLIENT, SessionHandshake.MessageTypeId, EntityID.Invalid, Body(rotated));
            ZoneTick(4);
            Assert.AreEqual(SessionState.Connected, StateOf());
            Ack(NEW_CLIENT); // an entering slot would be reclaimed on drop instead of becoming a ghost

            // Act: drop again, ghost, reconnect again
            _wiring.Admission.RemoveClient(NEW_CLIENT);
            _wiring.HandshakeIntake.RemoveClient(NEW_CLIENT);
            for (int i = 0; i < GHOST_AFTER_TICKS && StateOf() != SessionState.Disconnected_SessionActive; i++)
            {
                ZoneTick();
            }

            _wiring.GatewayReconnect.Handle(10u, new AccountID(ACCOUNT), rotated, _zoneTicks.Now);
            byte[] second = _gatewayOutbox.LastReconnectToken;
            _wiring.HandshakeIntake.OnConnectionMessage(CLIENT, SessionHandshake.MessageTypeId, EntityID.Invalid, Body(second));
            ZoneTick(4);

            // Assert (AC-4)
            Assert.AreEqual(SessionState.Connected, StateOf());
            Assert.AreEqual(1, _persistence.Refunds.Count);
            Assert.AreEqual(190u, _currency.GetBalance(Char));
        }

        [Test]
        public void test_zone_reauth_client_dropped_during_reconciliation_reverts_to_ghost_and_keeps_the_credit()
        {
            // Arrange
            BuildWiring();
            EnterAndGhost();
            Assert.IsTrue(_wiring.Sessions.TryGetSessionExpiryTick(ACCOUNT, out uint expiryBefore));
            Assert.IsTrue(_wiring.Pool.TryFindPlayerByCharacter(Char, out EntityID entity));
            Assert.IsTrue(_wiring.Pool.TryGetPlayer(entity, out ZonePlayerSlot ghostSlot));
            SeedPurchase(42u, 90u);
            _persistence.HoldRefunds = 1;
            byte[] rotated = Rotate();
            _wiring.HandshakeIntake.OnConnectionMessage(NEW_CLIENT, SessionHandshake.MessageTypeId, EntityID.Invalid, Body(rotated));
            ZoneTick(3);
            LogAssert.Expect(LogType.Warning, new Regex("ReconnectDroppedDuringReconciliation"));

            // Act
            _wiring.Admission.RemoveClient(NEW_CLIENT);
            _persistence.ReleaseHeld();
            ZoneTick(3);

            // Assert (AC-9)
            Assert.AreEqual(SessionState.Disconnected_SessionActive, StateOf());
            Assert.IsTrue(_wiring.Sessions.TryGetSessionExpiryTick(ACCOUNT, out uint expiryAfter));
            Assert.AreEqual(expiryBefore, expiryAfter, "the original expiry is kept");
            Assert.IsTrue(_wiring.Pool.TryGetPlayer(entity, out ZonePlayerSlot slot));
            Assert.AreEqual(ghostSlot.ClientId, slot.ClientId, "the ghost keeps its old client id");
            Assert.AreEqual(0, _wiring.Admission.PendingReconnectCount);
            Assert.AreEqual(190u, _currency.GetBalance(Char), "a committed refund is still credited to the ghost");
            Assert.AreEqual(0, Outstanding());
        }

        // ===== code-review additions (2026-11-25) ====================================================

        /// <summary>Wraps the real queue; the Nth <c>Track</c> call throws (a wiring or thread error).</summary>
        private sealed class ThrowingQueue : ITickCompletionQueue
        {
            private readonly ITickCompletionQueue _inner;
            private int _tracks;

            public ThrowingQueue(ITickCompletionQueue inner)
            {
                _inner = inner;
            }

            public int ThrowOnTrack;

            public void Track<T>(Task<T> task, CancellationTokenSource cancellation, Action<TickTaskResult<T>> onCompletedOnTick)
            {
                _tracks++;
                if (_tracks == ThrowOnTrack)
                {
                    throw new InvalidOperationException("Track failed");
                }

                _inner.Track(task, cancellation, onCompletedOnTick);
            }

            public void Drain(uint currentTick) => _inner.Drain(currentTick);

            public int InFlightCount => _inner.InFlightCount;

            public void DrainOnShutdown(TimeSpan timeout) => _inner.DrainOnShutdown(timeout);
        }

        /// <summary>An in-flight query that throws for one request id.</summary>
        private sealed class ThrowingInFlight : IPurchaseInFlightQuery
        {
            public uint ThrowFor;

            public bool IsInFlight(CharacterID charId, uint requestId)
            {
                if (requestId == ThrowFor)
                {
                    throw new InvalidOperationException("in-flight query failed");
                }

                return false;
            }
        }

        // ----- reconciler: wiring errors and remaining outcomes -------------------------------------

        [Test]
        public void test_reconciler_track_throwing_on_the_load_finishes_synchronously_with_load_failed()
        {
            // Arrange
            SeedPurchase(42u, 90u);
            var reconciler = new PendingPurchaseReconciler(_persistence, new ThrowingQueue(_queue) { ThrowOnTrack = 1 });
            int calls = 0;
            PurchaseReconcileSummary? summary = null;
            bool runningInCallback = true;
            LogAssert.Expect(LogType.Error, new Regex(@"CRITICAL PurchaseReconcileLoadFailed: .*Track threw"));

            // Act
            reconciler.Reconcile(Char, new LoadedRecordRefundGold(LoadedCopy()), s =>
            {
                calls++;
                summary = s;
                runningInCallback = reconciler.IsRunning(Char);
            });

            // Assert
            Assert.AreEqual(1, calls, "the callback ran before Reconcile returned");
            Assert.IsFalse(runningInCallback, "the run is removed before the callback");
            Assert.IsTrue(summary.Value.LoadFailed);
            Assert.AreEqual(0, reconciler.RunningCount);
            Assert.AreEqual(0, _persistence.Refunds.Count);
        }

        [Test]
        public void test_reconciler_track_throwing_on_a_refund_logs_untracked_credits_nothing_and_continues()
        {
            // Arrange: track 1 = load, track 2 = first refund
            SeedPurchase(42u, 90u);
            long second = SeedPurchase(43u, 40u);
            _persistence.ScriptedRefunds.Enqueue(CharacterSaveResult.Success); // first call, not applied in the store
            var reconciler = new PendingPurchaseReconciler(_persistence, new ThrowingQueue(_queue) { ThrowOnTrack = 2 });
            CharacterRecord loaded = LoadedCopy();
            int calls = 0;
            PurchaseReconcileSummary? summary = null;
            LogAssert.Expect(LogType.Warning, new Regex("PendingPurchaseReconcileMultiple"));
            LogAssert.Expect(LogType.Error, new Regex(@"CRITICAL PurchaseReconcileUntracked: .*requestId=42 .*attempt=1"));

            // Act
            reconciler.Reconcile(Char, new LoadedRecordRefundGold(loaded), s =>
            {
                calls++;
                summary = s;
            });
            Pump(8);

            // Assert
            Assert.AreEqual(2, _persistence.Refunds.Count);
            Assert.AreEqual((second, Char, 140u, 4u), _persistence.Refunds[1], "the untracked refund credited nothing");
            Assert.AreEqual(140u, loaded.GoldBalance);
            Assert.AreEqual(1, calls);
            Assert.AreEqual(1, summary.Value.Failed);
            Assert.AreEqual(1, summary.Value.Refunded);
        }

        [Test]
        public void test_reconciler_synchronous_refund_throw_is_an_unknown_outcome_and_retried()
        {
            // Arrange
            long id = SeedPurchase(42u, 90u);
            _persistence.ThrowRefunds = 1;
            CharacterRecord loaded = LoadedCopy();
            LogAssert.Expect(LogType.Warning, new Regex(@"PurchaseReconcileRetry: .*attempt=1 status Faulted"));

            // Act
            ReconcileLoaded(loaded);

            // Assert
            Assert.AreEqual(2, _persistence.Refunds.Count);
            Assert.AreEqual((id, Char, 190u, 4u), _persistence.Refunds[1]);
            Assert.AreEqual(190u, loaded.GoldBalance);
        }

        [Test]
        public void test_reconciler_synchronous_load_throw_logs_load_failed_and_refunds_nothing()
        {
            // Arrange
            SeedPurchase(42u, 90u);
            _persistence.LoadOutstandingThrow = new InvalidOperationException("no purchase store");
            LogAssert.Expect(LogType.Error, new Regex(@"CRITICAL PurchaseReconcileLoadFailed: .*status Faulted"));

            // Act
            PurchaseReconcileSummary? summary = ReconcileLoaded(LoadedCopy());

            // Assert
            Assert.IsTrue(summary.Value.LoadFailed);
            Assert.AreEqual(0, _persistence.Refunds.Count);
        }

        [Test]
        public void test_reconciler_database_error_after_an_unknown_attempt_is_retried_not_failed()
        {
            // Arrange
            long id = SeedPurchase(42u, 90u);
            _persistence.ScriptedRefunds.Enqueue(CharacterSaveResult.OutcomeUnknown);
            _persistence.ScriptedRefunds.Enqueue(CharacterSaveResult.DatabaseError);
            CharacterRecord loaded = LoadedCopy();
            LogAssert.Expect(LogType.Warning, new Regex(@"PurchaseReconcileRetry: .*attempt=1 result OutcomeUnknown"));
            LogAssert.Expect(LogType.Warning, new Regex(@"PurchaseReconcileRetry: .*attempt=2 result DatabaseError"));

            // Act
            PurchaseReconcileSummary? summary = ReconcileLoaded(loaded);

            // Assert
            Assert.AreEqual(3, _persistence.Refunds.Count);
            Assert.AreEqual((id, Char, 190u, 4u), _persistence.Refunds[2]);
            Assert.AreEqual(190u, loaded.GoldBalance, "credited once");
            Assert.AreEqual(0, LogCount("PurchaseReconcileFailed"));
            Assert.AreEqual(1, summary.Value.Refunded);
        }

        [Test]
        public void test_reconciler_character_not_found_logs_failed_and_keeps_the_record()
        {
            // Arrange
            SeedPurchase(42u, 90u);
            _persistence.ScriptedRefunds.Enqueue(CharacterSaveResult.CharacterNotFound);
            CharacterRecord loaded = LoadedCopy();
            LogAssert.Expect(LogType.Error, new Regex(@"CRITICAL PurchaseReconcileFailed: .*requestId=42 .*result CharacterNotFound"));

            // Act
            PurchaseReconcileSummary? summary = ReconcileLoaded(loaded);

            // Assert
            Assert.AreEqual(1, _persistence.Refunds.Count, "a definite result is not retried");
            Assert.AreEqual(1, Outstanding());
            Assert.AreEqual(BALANCE, loaded.GoldBalance);
            Assert.AreEqual(1, summary.Value.Failed);
        }

        [Test]
        public void test_reconciler_throwing_in_flight_query_fails_only_that_record_and_the_run_ends()
        {
            // Arrange
            SeedPurchase(42u, 90u);
            long other = SeedPurchase(43u, 40u);
            CharacterRecord loaded = LoadedCopy();
            LogAssert.Expect(LogType.Warning, new Regex("PendingPurchaseReconcileMultiple"));
            LogAssert.Expect(LogType.Error, new Regex(@"CRITICAL PurchaseReconcileFailed: .*requestId=42 .*exception"));

            // Act
            PurchaseReconcileSummary? summary = ReconcileLoaded(loaded, new ThrowingInFlight { ThrowFor = 42u });

            // Assert
            Assert.AreEqual(1, _persistence.Refunds.Count);
            Assert.AreEqual((other, Char, 140u, 4u), _persistence.Refunds[0]);
            Assert.AreEqual(1, summary.Value.Failed);
            Assert.AreEqual(1, summary.Value.Refunded);
        }

        [Test]
        public void test_reconciler_throwing_callback_is_logged_and_the_character_is_not_left_running()
        {
            // Arrange
            var reconciler = new PendingPurchaseReconciler(_persistence, _queue);
            LogAssert.Expect(LogType.Error, new Regex("PurchaseReconcileCallbackThrew"));

            // Act
            reconciler.Reconcile(Char, new LoadedRecordRefundGold(LoadedCopy()), _ => throw new InvalidOperationException("caller bug"));
            Pump();

            // Assert
            Assert.IsFalse(reconciler.IsRunning(Char));
        }

        [Test]
        public void test_reconciler_currency_path_at_the_cap_stores_gold_cap_and_memory_clamps_to_it()
        {
            // Arrange
            long id = SeedPurchase(42u, 90u);
            var currencySystem = new CurrencySystem();
            currencySystem.RestoreCharacter(Char, CurrencySystem.GOLD_CAP - 10u, VERSION);
            var reconciler = new PendingPurchaseReconciler(_persistence, _queue);

            // Act
            reconciler.Reconcile(Char, new CurrencyRefundGold(Char, currencySystem, currencySystem), _ => { });
            Pump(8);

            // Assert
            Assert.AreEqual((id, Char, CurrencySystem.GOLD_CAP, 4u), _persistence.Refunds[0]);
            Assert.AreEqual(CurrencySystem.GOLD_CAP, currencySystem.GetBalance(Char));
            Assert.AreEqual(CurrencySystem.GOLD_CAP, StoredRecord().GoldBalance, "memory and store agree");
            Assert.AreEqual(0, LogCount("PurchaseReconcileCreditLost"));
        }

        // ----- wiring: failures, lifecycle and eviction ------------------------------------------------

        [Test]
        public void test_zone_entry_reconciliation_load_failure_still_admits_with_the_loaded_balance()
        {
            // Arrange
            BuildWiring();
            SeedPurchase(42u, 90u);
            _persistence.LoadOutstandingFault = new InvalidOperationException("store down");
            LogAssert.Expect(LogType.Error, new Regex("CRITICAL PurchaseReconcileLoadFailed"));

            // Act
            HandshakeAndLoad(CLIENT, _token0, 1u);
            ZoneTick(2);

            // Assert (AC-7)
            Assert.AreEqual(1, _applier.Applied.Count);
            Assert.AreEqual((BALANCE, VERSION), _applier.Applied[0]);
            Assert.AreEqual(1, _wiring.Pool.OccupiedPlayerCount);
            Assert.AreEqual(1, Outstanding(), "left for the next reconnect");
        }

        [Test]
        public void test_zone_entry_reconciliation_that_cannot_start_admits_the_unreconciled_record()
        {
            // Arrange: another run of the character starts while the load is in flight (held refund).
            BuildWiring();
            SeedPurchase(42u, 90u);
            _persistence.HoldRefunds = 1;
            _wiring.GatewayAdmit.Handle(1u, new AccountID(ACCOUNT), Char, _token0, _zoneTicks.Now);
            _wiring.HandshakeIntake.OnConnectionMessage(CLIENT, SessionHandshake.MessageTypeId, EntityID.Invalid, Body(_token0));
            ZoneTick();
            _wiring.Admission.Reconciler.Reconcile(Char, new LoadedRecordRefundGold(LoadedCopy()), _ => { });
            ZoneTick(2);
            LogAssert.Expect(LogType.Error, new Regex(@"CRITICAL PurchaseReconcileNotStarted"));

            // Act
            _persistence.Loads[0].SetResult(new CharacterLoadResult(CharacterLoadCode.Success, Zone, StoredRecord()));
            ZoneTick(2);

            // Assert
            Assert.AreEqual(1, _applier.Applied.Count, "admitted once, without reconciliation");
            Assert.AreEqual((BALANCE, VERSION), _applier.Applied[0]);
            Assert.AreEqual(1, _wiring.Pool.OccupiedPlayerCount);
        }

        [Test]
        public void test_zone_entry_supersede_during_reconciliation_drops_the_first_entry_and_defers_the_second_load()
        {
            // Arrange
            BuildWiring();
            SeedPurchase(42u, 90u);
            _persistence.HoldRefunds = 1;
            HandshakeAndLoad(CLIENT, _token0, 1u);
            byte[] token1 = Token(0x40);

            // Act: a second handshake for the same character on another connection, the first still reconciling
            _wiring.GatewayAdmit.Handle(2u, new AccountID(ACCOUNT), Char, token1, _zoneTicks.Now);
            _wiring.HandshakeIntake.OnConnectionMessage(NEW_CLIENT, SessionHandshake.MessageTypeId, EntityID.Invalid, Body(token1));
            ZoneTick(2);

            // Assert: deferred
            Assert.AreEqual(1, _wiring.Admission.DeferredLoadCount);
            Assert.AreEqual(1, _persistence.Loads.Count);

            // Act: the run ends; the second load starts and completes
            _persistence.ReleaseHeld();
            ZoneTick(2);
            Assert.AreEqual(2, _persistence.Loads.Count);
            _persistence.Loads[1].SetResult(new CharacterLoadResult(CharacterLoadCode.Success, Zone, StoredRecord()));
            ZoneTick(4);

            // Assert
            Assert.AreEqual(1, _applier.Applied.Count, "the superseded entry allocated nothing");
            Assert.AreEqual((190u, 4u), _applier.Applied[0]);
            Assert.IsFalse(_wiring.Directory.TryGetCharacterId(CLIENT, out _));
            Assert.IsTrue(_wiring.Directory.TryGetCharacterId(NEW_CLIENT, out _));
            Assert.AreEqual(0, _wiring.Admission.DeferredLoadCount);
        }

        [Test]
        public void test_zone_entry_deferred_entry_dropped_before_its_load_never_loads()
        {
            // Arrange
            BuildWiring();
            SeedPurchase(42u, 90u);
            _persistence.HoldRefunds = 1;
            HandshakeAndLoad(CLIENT, _token0, 1u);
            byte[] token1 = Token(0x40);
            _wiring.GatewayAdmit.Handle(2u, new AccountID(ACCOUNT), Char, token1, _zoneTicks.Now);
            _wiring.HandshakeIntake.OnConnectionMessage(NEW_CLIENT, SessionHandshake.MessageTypeId, EntityID.Invalid, Body(token1));
            ZoneTick(2);
            Assert.AreEqual(1, _wiring.Admission.DeferredLoadCount);

            // Act
            _wiring.Admission.RemoveClient(NEW_CLIENT);
            _persistence.ReleaseHeld();
            ZoneTick(3);

            // Assert
            Assert.AreEqual(1, _persistence.Loads.Count, "no load for a dropped deferred entry");
            Assert.AreEqual(0, _wiring.Admission.DeferredLoadCount);
            Assert.IsFalse(_wiring.Admission.IsLoadPending(Char));
            Assert.AreEqual(0, _applier.Applied.Count);
        }

        [Test]
        public void test_zone_entry_evict_during_reconciliation_allocates_nothing()
        {
            // Arrange
            BuildWiring();
            SeedPurchase(42u, 90u);
            _persistence.HoldRefunds = 1;
            HandshakeAndLoad(CLIENT, _token0, 1u);

            // Act
            _wiring.GatewayEvict.Handle(5u, new AccountID(ACCOUNT), _zoneTicks.Now);
            _persistence.ReleaseHeld();
            ZoneTick(3);

            // Assert
            Assert.AreEqual(0, _applier.Applied.Count);
            Assert.AreEqual(0, _wiring.Pool.OccupiedPlayerCount);
            Assert.IsFalse(_wiring.Admission.IsLoadPending(Char));
            Assert.AreEqual(190u, StoredRecord().GoldBalance, "the committed refund stays in the store");
        }

        [Test]
        public void test_zone_reauth_evict_during_reconciliation_is_held_until_the_refund_is_credited()
        {
            // Arrange
            BuildWiring();
            EnterAndGhost();
            SeedPurchase(42u, 90u);
            _persistence.HoldRefunds = 1;
            byte[] rotated = Rotate();
            _wiring.HandshakeIntake.OnConnectionMessage(NEW_CLIENT, SessionHandshake.MessageTypeId, EntityID.Invalid, Body(rotated));
            ZoneTick(3);
            uint? balanceAtSave = null;
            _persistence.OnSaveSession = () => balanceAtSave = balanceAtSave ?? _currency.GetBalance(Char);

            // Act: evict while the refund is held
            _wiring.GatewayEvict.Handle(5u, new AccountID(ACCOUNT), _zoneTicks.Now);

            // Assert: held
            Assert.AreEqual(0, _gatewayOutbox.EvictResults);
            Assert.IsNull(balanceAtSave, "no session-end save before the refund is credited");
            Assert.AreEqual(1, _wiring.Admission.PendingReconnectCount);

            // Act: the refund commits
            _persistence.ReleaseHeld();
            ZoneTick(6);

            // Assert
            Assert.AreEqual(0, _wiring.Admission.PendingReconnectCount);
            Assert.AreEqual(190u, balanceAtSave, "the eviction save carries the credited refund");
            Assert.AreEqual(1, _gatewayOutbox.EvictResults);
        }

        [Test]
        public void test_zone_reauth_zone_closing_during_reconciliation_reverts_to_ghost_and_keeps_the_credit()
        {
            // Arrange
            BuildWiring();
            EnterAndGhost();
            SeedPurchase(42u, 90u);
            _persistence.HoldRefunds = 1;
            byte[] rotated = Rotate();
            _wiring.HandshakeIntake.OnConnectionMessage(NEW_CLIENT, SessionHandshake.MessageTypeId, EntityID.Invalid, Body(rotated));
            ZoneTick(3);

            // Act
            _wiring.Lifecycle.RequestQuit(_zoneTicks.Now);
            _persistence.ReleaseHeld();
            _zoneTicks.Now++;
            _queue.Drain(_zoneTicks.Now);

            // Assert
            Assert.AreEqual(0, _wiring.Admission.PendingReconnectCount);
            Assert.AreEqual(SessionState.Disconnected_SessionActive, StateOf());
            Assert.AreEqual(190u, _currency.GetBalance(Char));
            Assert.IsFalse(_wiring.Directory.TryGetCharacterId(NEW_CLIENT, out _));
        }

        [Test]
        public void test_zone_reauth_reconciliation_that_cannot_start_reverts_to_ghost()
        {
            // Arrange: a run of the character is already in progress (held)
            BuildWiring();
            EnterAndGhost();
            SeedPurchase(42u, 90u);
            _persistence.HoldRefunds = 1;
            _wiring.Admission.Reconciler.Reconcile(Char, new LoadedRecordRefundGold(LoadedCopy()), _ => { });
            ZoneTick(2);
            byte[] rotated = Rotate();
            LogAssert.Expect(LogType.Error, new Regex(@"ReconnectFailed: purchase reconciliation of .* could not start"));

            // Act
            _wiring.HandshakeIntake.OnConnectionMessage(NEW_CLIENT, SessionHandshake.MessageTypeId, EntityID.Invalid, Body(rotated));
            ZoneTick(2);

            // Assert
            Assert.AreEqual(SessionState.Disconnected_SessionActive, StateOf());
            Assert.AreEqual(0, _wiring.Admission.PendingReconnectCount);
        }

        [Test]
        public void test_zone_close_with_a_reconciliation_running_logs_one_abandoned_warning()
        {
            // Arrange
            BuildWiring();
            SeedPurchase(42u, 90u);
            _persistence.HoldRefunds = 1;
            HandshakeAndLoad(CLIENT, _token0, 1u);
            LogAssert.Expect(LogType.Warning, new Regex(@"PurchaseReconcileAbandoned: 1 reconciliation"));

            // Act
            _wiring.Admission.LogAbandonedReconciliations();

            // Assert
            Assert.AreEqual(1, LogCount("PurchaseReconcileAbandoned"));
        }
    }
}
