namespace IronGrind.CharacterPersistence
{
    /// <summary>What one <see cref="PendingPurchaseReconciler.Reconcile"/> run did (NPC Shop Story 008).</summary>
    public readonly struct PurchaseReconcileSummary
    {
        /// <summary>Creates a summary.</summary>
        /// <param name="outstanding">Records the load returned (0 when the load failed).</param>
        /// <param name="refunded">Records refunded and credited.</param>
        /// <param name="failed">Records left outstanding after a definite failure, exhausted retries or an untracked write.</param>
        /// <param name="skippedInFlight">Records skipped because their purchase is still in flight.</param>
        /// <param name="loadFailed">True when <c>LoadOutstandingPurchases</c> failed; nothing was refunded.</param>
        public PurchaseReconcileSummary(int outstanding, int refunded, int failed, int skippedInFlight, bool loadFailed)
        {
            Outstanding = outstanding;
            Refunded = refunded;
            Failed = failed;
            SkippedInFlight = skippedInFlight;
            LoadFailed = loadFailed;
        }

        /// <summary>Records the load returned.</summary>
        public int Outstanding { get; }

        /// <summary>Records refunded and credited.</summary>
        public int Refunded { get; }

        /// <summary>Records left outstanding by a failure; the next reconnect refunds them.</summary>
        public int Failed { get; }

        /// <summary>Records skipped because their purchase is still in flight.</summary>
        public int SkippedInFlight { get; }

        /// <summary>True when the outstanding purchases could not be loaded.</summary>
        public bool LoadFailed { get; }
    }
}
