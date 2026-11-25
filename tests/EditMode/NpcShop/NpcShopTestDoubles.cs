#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using IronGrind.CharacterPersistence;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.ItemDatabase;
using IronGrind.ServerLogic.NpcShop;
using PurchaseRecord = IronGrind.CharacterPersistence.PendingPurchaseRecord;

namespace IronGrind.Tests.EditMode.NpcShop
{
    /// <summary>One <see cref="ICharacterPersistence.BeginPurchase"/> call recorded by <see cref="ScriptedPurchasePersistence"/>.</summary>
    internal sealed class RecordedBeginPurchase
    {
        /// <summary>The queue key passed.</summary>
        public CharacterID CharId { get; }

        /// <summary>The record passed.</summary>
        public PurchaseRecord Record { get; }

        /// <summary>The in-memory balance passed.</summary>
        public uint GoldBalance { get; }

        /// <summary>The in-memory gold version passed.</summary>
        public uint GoldVersion { get; }

        /// <summary>The task handed back; complete it with <see cref="ScriptedPurchasePersistence.FinishBegin"/>.</summary>
        public TaskCompletionSource<PendingPurchaseBeginResult> Source { get; }

        /// <summary>Creates a record.</summary>
        public RecordedBeginPurchase(CharacterID charId, PurchaseRecord record, uint goldBalance, uint goldVersion,
            TaskCompletionSource<PendingPurchaseBeginResult> source)
        {
            CharId = charId;
            Record = record;
            GoldBalance = goldBalance;
            GoldVersion = goldVersion;
            Source = source;
        }
    }

    /// <summary>
    /// <see cref="ICharacterPersistence"/> whose purchase writes return tasks the test controls (NPC Shop Stories 006–007).
    /// <c>BeginPurchase</c> stays pending until <see cref="FinishBegin"/>, unless <see cref="AutoBeginPurchaseId"/>
    /// is set; <c>CompletePurchase</c> returns the next value of <see cref="CompleteResults"/> and <c>RefundPurchase</c>
    /// the next value of <see cref="RefundResults"/> (Success when empty). Every other member throws
    /// <see cref="NotSupportedException"/>.
    /// </summary>
    internal sealed class ScriptedPurchasePersistence : ICharacterPersistence
    {
        /// <summary>Every <c>BeginPurchase</c> call, in order.</summary>
        public List<RecordedBeginPurchase> Begins { get; } = new List<RecordedBeginPurchase>();

        /// <summary>Every <c>CompletePurchase</c> call (purchase id, character), in order.</summary>
        public List<(long PurchaseId, CharacterID CharId)> Completes { get; } = new List<(long, CharacterID)>();

        /// <summary>Results handed out by <c>CompletePurchase</c>, one per call; Success when empty.</summary>
        public Queue<CharacterSaveResult> CompleteResults { get; } = new Queue<CharacterSaveResult>();

        /// <summary>When set, <c>BeginPurchase</c> returns an already-completed Success with this id plus the call index.</summary>
        public long? AutoBeginPurchaseId { get; set; }

        /// <summary>When set, the next <c>BeginPurchase</c> records the call and throws this synchronously (one shot).</summary>
        public Exception BeginException { get; set; }

        /// <summary>Runs inside each <c>BeginPurchase</c> call, after it is recorded (call-order assertions).</summary>
        public Action OnBeginPurchase { get; set; }

        /// <summary>Number of store calls of any purchase method.</summary>
        public int StoreCalls => Begins.Count + Completes.Count + Refunds.Count;

        /// <summary>Completes the <paramref name="index"/>th <c>BeginPurchase</c> task.</summary>
        public void FinishBegin(int index, PendingPurchaseResult result, long purchaseId)
        {
            Begins[index].Source.SetResult(new PendingPurchaseBeginResult(result, purchaseId));
        }

        /// <inheritdoc />
        public Task<PendingPurchaseBeginResult> BeginPurchase(CharacterID charId, PurchaseRecord record, uint goldBalance,
            uint goldVersion, CancellationToken ct)
        {
            var source = new TaskCompletionSource<PendingPurchaseBeginResult>();
            Begins.Add(new RecordedBeginPurchase(charId, record, goldBalance, goldVersion, source));
            OnBeginPurchase?.Invoke();
            if (BeginException != null)
            {
                Exception exception = BeginException;
                BeginException = null; // one-shot: the retry goes through
                throw exception;
            }

            if (AutoBeginPurchaseId.HasValue)
            {
                source.SetResult(new PendingPurchaseBeginResult(PendingPurchaseResult.Success,
                    AutoBeginPurchaseId.Value + Begins.Count - 1));
            }

            return source.Task;
        }

        /// <inheritdoc />
        public Task<CharacterSaveResult> CompletePurchase(long purchaseId, CharacterID charId, CancellationToken ct)
        {
            Completes.Add((purchaseId, charId));
            OnCompletePurchase?.Invoke();
            if (CompleteThrows.Count > 0)
            {
                throw CompleteThrows.Dequeue();
            }

            if (CompleteFaults.Count > 0)
            {
                return Task.FromException<CharacterSaveResult>(CompleteFaults.Dequeue());
            }

            CharacterSaveResult result = CompleteResults.Count > 0 ? CompleteResults.Dequeue() : CharacterSaveResult.Success;
            return Task.FromResult(result);
        }

        /// <summary>Runs inside each <c>CompletePurchase</c> call, after it is recorded (call-order assertions).</summary>
        public Action OnCompletePurchase { get; set; }

        /// <summary>Exceptions thrown synchronously by <c>CompletePurchase</c>, one per call, before <see cref="CompleteFaults"/>.</summary>
        public Queue<Exception> CompleteThrows { get; } = new Queue<Exception>();

        /// <summary>Exceptions returned as faulted <c>CompletePurchase</c> tasks, one per call, before <see cref="CompleteResults"/>.</summary>
        public Queue<Exception> CompleteFaults { get; } = new Queue<Exception>();

        /// <summary>Every <c>RefundPurchase</c> call (purchase id, character, stored balance, stored version), in order.</summary>
        public List<(long PurchaseId, CharacterID CharId, uint GoldBalance, uint GoldVersion)> Refunds { get; } =
            new List<(long, CharacterID, uint, uint)>();

        /// <summary>Results handed out by <c>RefundPurchase</c>, one per call; Success when empty.</summary>
        public Queue<CharacterSaveResult> RefundResults { get; } = new Queue<CharacterSaveResult>();

        /// <summary>Exceptions thrown synchronously by <c>RefundPurchase</c>, one per call, before <see cref="RefundFaults"/>.</summary>
        public Queue<Exception> RefundThrows { get; } = new Queue<Exception>();

        /// <summary>Exceptions returned as faulted <c>RefundPurchase</c> tasks, one per call, before <see cref="RefundResults"/>.</summary>
        public Queue<Exception> RefundFaults { get; } = new Queue<Exception>();

        /// <summary>Number of next <c>RefundPurchase</c> calls that return a task that never completes (watchdog tests).</summary>
        public int RefundHangs { get; set; }

        /// <summary>Number of next <c>RefundPurchase</c> calls, after <see cref="RefundHangs"/>, that return a cancelled task.</summary>
        public int RefundCancels { get; set; }

        /// <summary>Runs inside each <c>RefundPurchase</c> call, after it is recorded (call-order assertions).</summary>
        public Action OnRefundPurchase { get; set; }

        /// <inheritdoc />
        public Task<CharacterSaveResult> RefundPurchase(long purchaseId, CharacterID charId, uint goldBalance, uint goldVersion,
            CancellationToken ct)
        {
            Refunds.Add((purchaseId, charId, goldBalance, goldVersion));
            OnRefundPurchase?.Invoke();
            if (RefundThrows.Count > 0)
            {
                throw RefundThrows.Dequeue();
            }

            if (RefundFaults.Count > 0)
            {
                return Task.FromException<CharacterSaveResult>(RefundFaults.Dequeue());
            }

            if (RefundHangs > 0)
            {
                RefundHangs--;
                return new TaskCompletionSource<CharacterSaveResult>().Task;
            }

            if (RefundCancels > 0)
            {
                RefundCancels--;
                var cancelled = new TaskCompletionSource<CharacterSaveResult>();
                cancelled.SetCanceled();
                return cancelled.Task;
            }

            CharacterSaveResult result = RefundResults.Count > 0 ? RefundResults.Dequeue() : CharacterSaveResult.Success;
            return Task.FromResult(result);
        }

        /// <inheritdoc />
        public Task<IReadOnlyList<PurchaseRecord>> LoadOutstandingPurchases(CharacterID charId, CancellationToken ct) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public Task<CharacterLoadResult> LoadCharacter(CharacterID id, AccountID ownerAccountID, CancellationToken ct) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public Task<CharacterSaveResult> SaveIrreversibleOutcome(CharacterID id, IrreversibleOutcomeTrigger trigger,
            CancellationToken ct) => throw new NotSupportedException();

        /// <inheritdoc />
        public Task<CharacterSaveResult> SaveSession(CharacterID id, SessionEndReason reason, CancellationToken ct) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public Task<CharacterSaveResult> SaveSession(CharacterID id, SessionEndReason reason, float hpOverride,
            CancellationToken ct) => throw new NotSupportedException();

        /// <inheritdoc />
        public Task CreateStub(AccountID accountId, CharacterID characterId, byte classType, CancellationToken ct) =>
            throw new NotSupportedException();
    }

    /// <summary>Gold state reader that never finds the character (the unreachable <c>BuyGoldStateMissing</c> branch).</summary>
    internal sealed class MissingCurrencyState : ICurrencyStateRestore
    {
        /// <inheritdoc />
        public void RestoreCharacter(CharacterID charId, uint balance, uint version) => throw new NotSupportedException();

        /// <inheritdoc />
        public bool TryGetState(CharacterID charId, out uint balance, out uint version)
        {
            balance = 0u;
            version = 0u;
            return false;
        }
    }

    /// <summary>Gold state reader over a real one that can be switched to "not found" mid-test (story 007 AC-4).</summary>
    internal sealed class SwitchableCurrencyState : ICurrencyStateRestore
    {
        private readonly ICurrencyStateRestore _inner;

        /// <summary>Wraps <paramref name="inner"/>.</summary>
        public SwitchableCurrencyState(ICurrencyStateRestore inner)
        {
            _inner = inner;
        }

        /// <summary>When set, <c>TryGetState</c> throws it (Story 009 review: the refund-time read).</summary>
        public Exception ThrowOnRead { get; set; }

        /// <summary>When true, <c>TryGetState</c> reports the character missing.</summary>
        public bool Missing { get; set; }

        /// <inheritdoc />
        public void RestoreCharacter(CharacterID charId, uint balance, uint version) => throw new NotSupportedException();

        /// <inheritdoc />
        public bool TryGetState(CharacterID charId, out uint balance, out uint version)
        {
            if (ThrowOnRead != null)
            {
                throw ThrowOnRead;
            }

            if (Missing)
            {
                balance = 0u;
                version = 0u;
                return false;
            }

            return _inner.TryGetState(charId, out balance, out version);
        }
    }

    /// <summary>
    /// <see cref="ICharacterPersistence"/> whose purchase methods call the real <see cref="InMemoryCharacterRecordStore"/>
    /// directly (no write queue; the store completes synchronously), mapping outcomes as
    /// <see cref="CharacterPersistenceService"/> does (story 007 AC-1: the record really is gone). Other members throw.
    /// </summary>
    internal sealed class StoreBackedPurchasePersistence : ICharacterPersistence
    {
        private readonly InMemoryCharacterRecordStore _store;

        /// <summary>Wraps <paramref name="store"/>.</summary>
        public StoreBackedPurchasePersistence(InMemoryCharacterRecordStore store)
        {
            _store = store;
        }

        /// <inheritdoc />
        public async Task<PendingPurchaseBeginResult> BeginPurchase(CharacterID charId, PurchaseRecord record, uint goldBalance,
            uint goldVersion, CancellationToken ct)
        {
            long id = await _store.BeginPurchaseAsync(record, goldBalance, goldVersion, ct);
            return id == 0L
                ? new PendingPurchaseBeginResult(PendingPurchaseResult.DatabaseError, 0L)
                : new PendingPurchaseBeginResult(PendingPurchaseResult.Success, id);
        }

        /// <inheritdoc />
        public async Task<CharacterSaveResult> CompletePurchase(long purchaseId, CharacterID charId, CancellationToken ct) =>
            Map(await _store.CompletePurchaseAsync(purchaseId, charId, ct));

        /// <summary>Number of next <c>RefundPurchase</c> calls that commit in the store but report <c>OutcomeUnknown</c>.</summary>
        public int RefundUnknownAfterCommit { get; set; }

        /// <inheritdoc />
        public async Task<CharacterSaveResult> RefundPurchase(long purchaseId, CharacterID charId, uint goldBalance,
            uint goldVersion, CancellationToken ct)
        {
            CharacterSaveResult result = Map(await _store.RefundPurchaseAsync(purchaseId, charId, goldBalance, goldVersion, ct));
            if (RefundUnknownAfterCommit > 0)
            {
                RefundUnknownAfterCommit--;
                return CharacterSaveResult.OutcomeUnknown;
            }

            return result;
        }

        /// <inheritdoc />
        public Task<IReadOnlyList<PurchaseRecord>> LoadOutstandingPurchases(CharacterID charId, CancellationToken ct) =>
            _store.LoadOutstandingAsync(charId, ct);

        /// <inheritdoc />
        public Task<CharacterLoadResult> LoadCharacter(CharacterID id, AccountID ownerAccountID, CancellationToken ct) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public Task<CharacterSaveResult> SaveIrreversibleOutcome(CharacterID id, IrreversibleOutcomeTrigger trigger,
            CancellationToken ct) => throw new NotSupportedException();

        /// <inheritdoc />
        public Task<CharacterSaveResult> SaveSession(CharacterID id, SessionEndReason reason, CancellationToken ct) =>
            throw new NotSupportedException();

        /// <inheritdoc />
        public Task<CharacterSaveResult> SaveSession(CharacterID id, SessionEndReason reason, float hpOverride,
            CancellationToken ct) => throw new NotSupportedException();

        /// <inheritdoc />
        public Task CreateStub(AccountID accountId, CharacterID characterId, byte classType, CancellationToken ct) =>
            throw new NotSupportedException();

        private static CharacterSaveResult Map(PendingPurchaseWriteOutcome outcome) =>
            outcome == PendingPurchaseWriteOutcome.OtherCharacter ? CharacterSaveResult.CharacterNotFound : CharacterSaveResult.Success;
    }

    /// <summary>
    /// <see cref="ICurrencyService"/> over a real <see cref="CurrencySystem"/> that records every call and can make
    /// <c>AddGold</c> fail (NPC Shop Story 007 AC-8, call-order assertions).
    /// </summary>
    internal sealed class RecordingCurrency : ICurrencyService
    {
        private readonly CurrencySystem _inner;

        /// <summary>Wraps <paramref name="inner"/>.</summary>
        public RecordingCurrency(CurrencySystem inner)
        {
            _inner = inner;
        }

        /// <summary>Calls in order: "TrySpendGold" or "AddGold:&lt;reason&gt;".</summary>
        public List<string> Calls { get; } = new List<string>();

        /// <summary>When set, <c>AddGold</c> records the call and returns this failure without forwarding.</summary>
        public GoldMutationError? AddGoldFailure { get; set; }

        /// <summary>When set, <c>AddGold</c> records the call and throws this (before <see cref="AddGoldFailure"/>).</summary>
        public Exception AddGoldException { get; set; }

        /// <summary>Runs inside each call, after it is recorded.</summary>
        public Action<string> OnCall { get; set; }

        /// <inheritdoc />
        public event Action<GoldSyncEventArgs> OnGoldSync
        {
            add => _inner.OnGoldSync += value;
            remove => _inner.OnGoldSync -= value;
        }

        /// <inheritdoc />
        public void RegisterCharacter(CharacterID charId, uint initialBalance) => _inner.RegisterCharacter(charId, initialBalance);

        /// <inheritdoc />
        public GoldMutationResult AddGold(CharacterID charId, uint amount, GoldTransactionReason reason)
        {
            string call = "AddGold:" + reason;
            Calls.Add(call);
            OnCall?.Invoke(call);
            if (AddGoldException != null)
            {
                throw AddGoldException;
            }

            if (AddGoldFailure.HasValue)
            {
                uint balance = _inner.GetBalance(charId);
                return new GoldMutationResult(false, balance, balance, AddGoldFailure.Value);
            }

            return _inner.AddGold(charId, amount, reason);
        }

        /// <inheritdoc />
        public uint GetBalance(CharacterID charId) => _inner.GetBalance(charId);

        /// <inheritdoc />
        public GoldMutationResult TrySpendGold(CharacterID charId, uint cost, GoldTransactionReason reason)
        {
            Calls.Add("TrySpendGold");
            OnCall?.Invoke("TrySpendGold");
            return _inner.TrySpendGold(charId, cost, reason);
        }

        /// <inheritdoc />
        public GoldMutationResult TransferGold(CharacterID fromId, CharacterID toId, uint amount) =>
            throw new NotSupportedException();
    }

    /// <summary>Builds <see cref="ValidatedNpcShopCatalog"/> instances directly (internal constructor) for shop tests.</summary>
    internal static class NpcShopTestCatalog
    {
        /// <summary>A catalog of the given (item, price, reason) entries with the default ratio.</summary>
        public static ValidatedNpcShopCatalog Make(int quantityCap,
            params (uint ItemId, uint Price, GoldTransactionReason Reason)[] entries)
        {
            var list = new List<ShopCatalogEntry>(entries.Length);
            foreach ((uint itemId, uint price, GoldTransactionReason reason) in entries)
            {
                list.Add(new ShopCatalogEntry(new ItemID(itemId), price, reason));
            }

            return new ValidatedNpcShopCatalog(list, quantityCap, NpcShopCatalog.RATIO_NUMERATOR_DEFAULT,
                NpcShopCatalog.RATIO_DENOMINATOR_DEFAULT);
        }

        /// <summary>An empty-catalog stand-in for tests that never buy (the Sell fixture).</summary>
        public static ValidatedNpcShopCatalog Empty() => Make(NpcShopCatalog.QUANTITY_CAP_DEFAULT);
    }
}
#endif
