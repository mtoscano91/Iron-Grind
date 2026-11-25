namespace IronGrind.CharacterPersistence
{
    /// <summary>
    /// Where <see cref="PendingPurchaseReconciler"/> reads the gold a refund starts from and credits it once the store
    /// write succeeded (ADR-001 A2, store first). Two implementations: <see cref="LoadedRecordRefundGold"/> (a freshly
    /// loaded record, before it is applied) and <see cref="CurrencyRefundGold"/> (the live Currency state, re-auth).
    /// </summary>
    public interface IPurchaseRefundGold
    {
        /// <summary>
        /// Reads the current balance and version, the base of the next refund. Called once per refund, before its
        /// first attempt; the values derived from it stay frozen across retries.
        /// </summary>
        /// <param name="balance">The current gold balance.</param>
        /// <param name="version">The current gold version.</param>
        /// <returns>False when the gold state cannot be read; the refund is then not attempted.</returns>
        bool TryGetGold(out uint balance, out uint version);

        /// <summary>
        /// Credits one refund after its <c>RefundPurchase</c> returned <see cref="CharacterSaveResult.Success"/>. Never
        /// called before the store write. Must not throw; a failure is logged by the implementation.
        /// </summary>
        /// <param name="totalCost">The refunded amount.</param>
        /// <param name="storedBalance">The balance the store write persisted.</param>
        /// <param name="storedVersion">The version the store write persisted.</param>
        /// <param name="requestId">The purchase's request id, for the log.</param>
        void Credit(uint totalCost, uint storedBalance, uint storedVersion, uint requestId);
    }
}
