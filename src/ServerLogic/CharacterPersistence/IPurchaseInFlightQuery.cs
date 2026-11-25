using IronGrind.Currency;

namespace IronGrind.CharacterPersistence
{
    /// <summary>
    /// Tells <see cref="PendingPurchaseReconciler"/> which outstanding purchases are still being handled in this process
    /// (NPC Shop Story 008 D2). A purchase in flight resolves itself (grant and <c>CompletePurchase</c>, or its own refund),
    /// so reconciliation skips it; refunding it would let the player keep both the item and the gold.
    /// </summary>
    public interface IPurchaseInFlightQuery
    {
        /// <summary>True while the purchase of <paramref name="charId"/> with <paramref name="requestId"/> is in flight.</summary>
        /// <param name="charId">The purchasing character.</param>
        /// <param name="requestId">The purchase's client request id (<see cref="PendingPurchaseRecord.RequestId"/>).</param>
        bool IsInFlight(CharacterID charId, uint requestId);
    }
}
