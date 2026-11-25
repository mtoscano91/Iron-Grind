using IronGrind.Currency;

namespace IronGrind.CharacterPersistence
{
    /// <summary>
    /// Reports no purchase in flight. The default of <see cref="PendingPurchaseReconciler"/> until the zone composes the
    /// shop-backed query (NPC Shop Story 009 AC-4), and the test default.
    /// </summary>
    public sealed class NoPurchaseInFlight : IPurchaseInFlightQuery
    {
        /// <summary>The shared instance; the class has no state.</summary>
        public static readonly NoPurchaseInFlight Instance = new NoPurchaseInFlight();

        private NoPurchaseInFlight()
        {
        }

        /// <inheritdoc/>
        public bool IsInFlight(CharacterID charId, uint requestId) => false;
    }
}
