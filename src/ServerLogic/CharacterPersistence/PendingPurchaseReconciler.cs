using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using IronGrind.Currency;
using IronGrind.Networking;
using UnityEngine;

namespace IronGrind.CharacterPersistence
{
    /// <summary>
    /// Reconnect reconciliation of outstanding purchases (ADR-001 Decision 4, Amendment A2; CR-NET-6.4 step 2;
    /// NPC Shop Story 008, TR-shop-007). Shop-agnostic: Consumable Use will share it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="Reconcile"/> loads every <c>GoldDebited</c> record of the character and refunds each once, one after
    /// the other, <b>store first</b>: <c>RefundPurchase(id, charId, min(GOLD_CAP, balance + totalCost), version + 1)</c>
    /// with the balance and version read from <see cref="IPurchaseRefundGold.TryGetGold"/> just before the refund's first
    /// attempt (frozen across retries), then <see cref="IPurchaseRefundGold.Credit"/> only on
    /// <see cref="CharacterSaveResult.Success"/>, then one <c>PendingPurchaseReconciled</c> log line.
    /// </para>
    /// <para>
    /// <b>Outcomes per record (Story 008 D3, same rules as Story 007 D2/D3).</b> <c>OutcomeUnknown</c>, a task that did not
    /// complete (timed out, faulted, cancelled, a synchronous throw), or a <c>DatabaseError</c> after an unknown attempt
    /// → <c>PurchaseReconcileRetry</c> warning and the same call again, up to <see cref="PurchaseWriteRetry.ATTEMPTS"/>,
    /// then <c>CRITICAL PurchaseReconcileExhausted</c>. Any other non-Success result → <c>CRITICAL PurchaseReconcileFailed</c>.
    /// In both cases the record stays, nothing is credited, and the next record is processed. A load failure →
    /// <c>CRITICAL PurchaseReconcileLoadFailed</c> and no refund. Records reported by <see cref="IPurchaseInFlightQuery"/>
    /// are skipped (D2). More than one outstanding record → one <c>PendingPurchaseReconcileMultiple</c> warning (ADR-001
    /// Performance note: n &gt; 1 is systemic).
    /// </para>
    /// <para>
    /// <b>Tick thread only.</b> Every store call is started and passed to <see cref="ITickCompletionQueue.Track{T}"/> in
    /// the same statement (ADR-011); completions run on the tick. The completion callback is invoked exactly once per
    /// run, on the tick — or synchronously from <see cref="Reconcile"/> when the first <c>Track</c> throws; the run is no
    /// longer running when it is called, and an exception it throws is logged (<c>PurchaseReconcileCallbackThrew</c>), never
    /// rethrown. A throwing seam (<see cref="IPurchaseInFlightQuery"/>, <see cref="IPurchaseRefundGold"/>) fails only its
    /// record (<c>PurchaseReconcileFailed</c> / <c>PurchaseReconcileCreditLost</c>), so a run always ends. A run is never
    /// cancelled: a write already started may commit, so its credit must still run (Story 008 D4).
    /// </para>
    /// </remarks>
    public sealed class PendingPurchaseReconciler
    {
        private const string LOG_PREFIX = "[PendingPurchaseReconciler]";

        private sealed class Run
        {
            public CharacterID CharId;
            public IPurchaseRefundGold Gold;
            public Action<PurchaseReconcileSummary> OnDone;
            public IReadOnlyList<PendingPurchaseRecord> Records = Array.Empty<PendingPurchaseRecord>();
            public int Index;
            public int Attempts;
            public uint RefundBalance;
            public uint RefundVersion;
            public int Refunded;
            public int Failed;
            public int Skipped;
            public bool LoadFailed;
        }

        private readonly ICharacterPersistence _persistence;
        private readonly ITickCompletionQueue _queue;
        private readonly IPurchaseInFlightQuery _inFlight;
        private readonly Dictionary<CharacterID, Run> _running = new Dictionary<CharacterID, Run>();

        /// <summary>Creates the reconciler of one zone.</summary>
        /// <param name="persistence"><c>LoadOutstandingPurchases</c> and <c>RefundPurchase</c>.</param>
        /// <param name="queue">Hands the store results back on the tick.</param>
        /// <param name="inFlight">Purchases still handled in this process; null means none (<see cref="NoPurchaseInFlight"/>).</param>
        /// <exception cref="ArgumentNullException"><paramref name="persistence"/> or <paramref name="queue"/> is null.</exception>
        public PendingPurchaseReconciler(ICharacterPersistence persistence, ITickCompletionQueue queue,
            IPurchaseInFlightQuery inFlight = null)
        {
            _persistence = persistence ?? throw new ArgumentNullException(nameof(persistence));
            _queue = queue ?? throw new ArgumentNullException(nameof(queue));
            _inFlight = inFlight ?? NoPurchaseInFlight.Instance;
        }

        /// <summary>The in-flight query in use (test seam: NPC Shop Story 009 checks the composed one).</summary>
        internal IPurchaseInFlightQuery InFlightQuery => _inFlight;

        /// <summary>Number of characters with a run in progress.</summary>
        public int RunningCount => _running.Count;

        /// <summary>True while a run for <paramref name="charId"/> is in progress.</summary>
        /// <param name="charId">The character.</param>
        public bool IsRunning(CharacterID charId) => _running.ContainsKey(charId);

        /// <summary>
        /// Starts the reconciliation of <paramref name="charId"/>. See the class remarks for the order and the outcomes.
        /// </summary>
        /// <param name="charId">The character entering or reconnecting.</param>
        /// <param name="gold">Where the refunds start from and are credited.</param>
        /// <param name="onDone">Called once when every record was handled (or the load failed).</param>
        /// <exception cref="ArgumentNullException"><paramref name="gold"/> or <paramref name="onDone"/> is null.</exception>
        /// <exception cref="InvalidOperationException">A run for <paramref name="charId"/> is already in progress.</exception>
        public void Reconcile(CharacterID charId, IPurchaseRefundGold gold, Action<PurchaseReconcileSummary> onDone)
        {
            if (gold == null)
                throw new ArgumentNullException(nameof(gold));
            if (onDone == null)
                throw new ArgumentNullException(nameof(onDone));
            if (_running.ContainsKey(charId))
                throw new InvalidOperationException($"{LOG_PREFIX} a reconciliation of {charId} is already running.");

            var run = new Run { CharId = charId, Gold = gold, OnDone = onDone };
            _running.Add(charId, run);

            var cts = new CancellationTokenSource();
            Task<IReadOnlyList<PendingPurchaseRecord>> task;
            try
            {
                task = _persistence.LoadOutstandingPurchases(charId, cts.Token);
            }
            catch (Exception exception)
            {
                task = Task.FromException<IReadOnlyList<PendingPurchaseRecord>>(exception);
            }

            try
            {
                _queue.Track(task, cts, result => OnLoaded(run, cts, result));
            }
            catch (Exception exception)
            {
                cts.Dispose();
                Debug.LogError($"{LOG_PREFIX} CRITICAL PurchaseReconcileLoadFailed: charId={charId} Track threw " +
                    $"({exception}) - no refund; outstanding records stay for the next reconnect.");
                run.LoadFailed = true;
                Finish(run);
            }
        }

        private void OnLoaded(Run run, CancellationTokenSource cts, TickTaskResult<IReadOnlyList<PendingPurchaseRecord>> result)
        {
            cts.Dispose();
            if (result.Status != TickTaskStatus.Completed)
            {
                Debug.LogError($"{LOG_PREFIX} CRITICAL PurchaseReconcileLoadFailed: charId={run.CharId} status {result.Status} " +
                    $"({result.Error}) - no refund; outstanding records stay for the next reconnect.");
                run.LoadFailed = true;
                Finish(run);
                return;
            }

            run.Records = result.Value ?? Array.Empty<PendingPurchaseRecord>();
            if (run.Records.Count > 1)
            {
                Debug.LogWarning($"{LOG_PREFIX} PendingPurchaseReconcileMultiple: charId={run.CharId} " +
                    $"count={run.Records.Count} - more than one outstanding purchase indicates a systemic issue (ADR-001).");
            }

            StartNext(run);
        }

        // Starts the refund of the next record that needs one; finishes the run when none is left.
        private void StartNext(Run run)
        {
            while (run.Index < run.Records.Count)
            {
                PendingPurchaseRecord record = run.Records[run.Index];
                if (!TryReadRefundBase(run, record, out uint balance, out uint version))
                {
                    run.Index++;
                    continue;
                }

                ulong refunded = (ulong)balance + record.TotalCost;
                run.RefundBalance = refunded > CurrencySystem.GOLD_CAP ? CurrencySystem.GOLD_CAP : (uint)refunded;
                run.RefundVersion = unchecked(version + 1u);
                run.Attempts = 0;
                Attempt(run, record);
                return;
            }

            Finish(run);
        }

        // In-flight check and refund base of one record. False (counted, logged) when the record is skipped or cannot be
        // refunded; a throwing seam fails only this record, never the run (a stuck run would hold the character's entry).
        private bool TryReadRefundBase(Run run, PendingPurchaseRecord record, out uint balance, out uint version)
        {
            balance = 0u;
            version = 0u;
            try
            {
                if (_inFlight.IsInFlight(run.CharId, record.RequestId))
                {
                    Debug.Log($"{LOG_PREFIX} PurchaseReconcileSkippedInFlight: charId={run.CharId} " +
                        $"requestId={record.RequestId} purchaseId={record.Id} - still in flight, it resolves itself.");
                    run.Skipped++;
                    return false;
                }

                if (!run.Gold.TryGetGold(out balance, out version))
                {
                    LogFailed(run, record, "gold state unreadable");
                    return false;
                }

                return true;
            }
            catch (Exception exception)
            {
                LogFailed(run, record, "exception " + exception);
                return false;
            }
        }

        // One RefundPurchase attempt with the frozen values; a synchronous throw is handled as an unknown attempt on the tick.
        private void Attempt(Run run, PendingPurchaseRecord record)
        {
            run.Attempts++;
            var cts = new CancellationTokenSource();
            Task<CharacterSaveResult> task;
            try
            {
                task = _persistence.RefundPurchase(record.Id, run.CharId, run.RefundBalance, run.RefundVersion, cts.Token);
            }
            catch (Exception exception)
            {
                task = Task.FromException<CharacterSaveResult>(exception);
            }

            try
            {
                _queue.Track(task, cts, result => OnRefunded(run, record, cts, result));
            }
            catch (Exception exception)
            {
                cts.Dispose();
                Debug.LogError($"{LOG_PREFIX} CRITICAL PurchaseReconcileUntracked: charId={run.CharId} requestId={record.RequestId} " +
                    $"purchaseId={record.Id} totalCost={record.TotalCost} attempt={run.Attempts} exception={exception} - the " +
                    "write may still commit; memory not credited.");
                run.Failed++;
                Advance(run);
            }
        }

        private void OnRefunded(Run run, PendingPurchaseRecord record, CancellationTokenSource cts, TickTaskResult<CharacterSaveResult> result)
        {
            cts.Dispose();
            bool unknown = result.Status != TickTaskStatus.Completed || result.Value == CharacterSaveResult.OutcomeUnknown
                || (result.Value == CharacterSaveResult.DatabaseError && run.Attempts > 1);
            string outcome = result.Status == TickTaskStatus.Completed
                ? "result " + result.Value
                : "status " + result.Status + " (" + result.Error + ")";
            if (unknown)
            {
                OnUnknown(run, record, outcome);
                return;
            }

            if (result.Value != CharacterSaveResult.Success)
            {
                LogFailed(run, record, outcome);
                Advance(run);
                return;
            }

            // Store first done (ADR-001 A2): now credit, once. Credit must not throw; if it does, the store keeps the refund.
            try
            {
                run.Gold.Credit(record.TotalCost, run.RefundBalance, run.RefundVersion, record.RequestId);
            }
            catch (Exception exception)
            {
                Debug.LogError($"{LOG_PREFIX} CRITICAL PurchaseReconcileCreditLost: charId={run.CharId} requestId={record.RequestId} " +
                    $"totalCost={record.TotalCost} storedBalance={run.RefundBalance} storedVersion={run.RefundVersion} " +
                    $"exception={exception} - the store holds the refund, memory was not credited.");
                run.Failed++;
                Advance(run);
                return;
            }

            run.Refunded++;
            Debug.Log($"{LOG_PREFIX} PendingPurchaseReconciled: charId={run.CharId} itemId={record.ItemId} " +
                $"quantity={record.Quantity} totalCost={record.TotalCost} requestId={record.RequestId} purchaseId={record.Id} " +
                $"storedBalance={run.RefundBalance} storedVersion={run.RefundVersion}");
            Advance(run);
        }

        private void OnUnknown(Run run, PendingPurchaseRecord record, string outcome)
        {
            if (run.Attempts < PurchaseWriteRetry.ATTEMPTS)
            {
                Debug.LogWarning($"{LOG_PREFIX} PurchaseReconcileRetry: charId={run.CharId} purchaseId={record.Id} " +
                    $"attempt={run.Attempts} {outcome} - outcome unknown, retrying with the same arguments.");
                Attempt(run, record);
                return;
            }

            Debug.LogError($"{LOG_PREFIX} CRITICAL PurchaseReconcileExhausted: charId={run.CharId} requestId={record.RequestId} " +
                $"purchaseId={record.Id} totalCost={record.TotalCost} attempts={run.Attempts} last={outcome} - memory not " +
                "credited; the record (if still outstanding) is refunded at the next reconnect.");
            run.Failed++;
            Advance(run);
        }

        private static void LogFailed(Run run, PendingPurchaseRecord record, string outcome)
        {
            Debug.LogError($"{LOG_PREFIX} CRITICAL PurchaseReconcileFailed: charId={run.CharId} requestId={record.RequestId} " +
                $"purchaseId={record.Id} totalCost={record.TotalCost} {outcome} - memory not credited, the record stays " +
                "for the next reconnect.");
            run.Failed++;
        }

        private void Advance(Run run)
        {
            run.Index++;
            StartNext(run);
        }

        // The run is removed before the callback, and a throwing callback is logged, never rethrown: Reconcile's caller must
        // not see the callback's exception (it may run synchronously from Reconcile), and the character is never left running.
        private void Finish(Run run)
        {
            _running.Remove(run.CharId);
            try
            {
                run.OnDone(new PurchaseReconcileSummary(run.Records.Count, run.Refunded, run.Failed, run.Skipped, run.LoadFailed));
            }
            catch (Exception exception)
            {
                Debug.LogError($"{LOG_PREFIX} PurchaseReconcileCallbackThrew: charId={run.CharId} exception={exception}");
            }
        }
    }
}
