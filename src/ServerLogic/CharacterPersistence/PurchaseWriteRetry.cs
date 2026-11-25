namespace IronGrind.CharacterPersistence
{
    /// <summary>
    /// Retry bound shared by every caller of a purchase write whose outcome can be unknown (ADR-001 A2 addendum 2):
    /// the NPC Shop's <c>BeginPurchase</c> / <c>RefundPurchase</c> loops (Story 007 D2) and
    /// <see cref="PendingPurchaseReconciler"/> (Story 008 D3).
    /// </summary>
    public static class PurchaseWriteRetry
    {
        /// <summary>
        /// Attempts of one purchase write while its outcome stays unknown: the first call plus four retries with the
        /// same arguments, each on a later tick.
        /// </summary>
        public const int ATTEMPTS = 5;
    }
}
