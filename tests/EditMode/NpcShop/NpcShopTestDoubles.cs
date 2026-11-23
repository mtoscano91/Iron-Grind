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
    /// is set; <c>CompletePurchase</c> returns the next value of <see cref="CompleteResults"/> (Success when empty).
    /// Every other member throws <see cref="NotSupportedException"/>.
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

        /// <summary>Number of store calls of any purchase method.</summary>
        public int StoreCalls => Begins.Count + Completes.Count;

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

        /// <inheritdoc />
        public Task<CharacterSaveResult> RefundPurchase(long purchaseId, CharacterID charId, uint goldBalance, uint goldVersion,
            CancellationToken ct) => throw new NotSupportedException();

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
