using System.Collections.Generic;
using IronGrind.CharacterPersistence;
using IronGrind.Currency;

namespace IronGrind.ServerLogic.NpcShop
{
    /// <summary>
    /// The buys this zone process is still handling, by <c>(character, requestId)</c> (NPC Shop Story 009 D1). The
    /// reconciler (Story 008) skips a pending-purchase record reported here: the buy resolves itself (grant and
    /// <c>CompletePurchase</c>, or its own refund), so refunding it would let the player keep both the item and the gold.
    /// </summary>
    /// <remarks>
    /// <para><see cref="NpcShopService"/> calls <see cref="Add"/> just before a buy's first <c>BeginPurchase</c> and
    /// <see cref="Remove"/> once, when the buy's last store write ends — including the window after <c>BuyResult</c> while
    /// <c>CompletePurchase</c> is still pending. Once removed, a record that is still outstanding is refunded at the next
    /// reconnect (Story 006 AC-5 and Story 007 accepted risks).</para>
    /// <para>A count, not a set: the client's request counter restarts at 0 on every shop open, so two buys of one
    /// character can share a request id. Built by the composition before the Zone Instancing wiring, which hands it to
    /// the reconciler, and shared with the service. Main thread only. Allocates only when a key is first added.</para>
    /// </remarks>
    public sealed class ShopPurchasesInFlight : IPurchaseInFlightQuery
    {
        private readonly Dictionary<(CharacterID, uint), int> _counts = new Dictionary<(CharacterID, uint), int>();

        /// <summary>Number of distinct <c>(character, requestId)</c> keys with a buy in flight (test seam).</summary>
        internal int KeyCount => _counts.Count;

        /// <inheritdoc/>
        public bool IsInFlight(CharacterID charId, uint requestId)
        {
            return _counts.ContainsKey((charId, requestId));
        }

        /// <summary>Records one more buy in flight for the key.</summary>
        /// <param name="charId">The purchasing character.</param>
        /// <param name="requestId">The buy's client request id.</param>
        public void Add(CharacterID charId, uint requestId)
        {
            var key = (charId, requestId);
            _counts.TryGetValue(key, out int count);
            _counts[key] = count + 1;
        }

        /// <summary>Records that one buy of the key ended; the key is dropped at zero. No effect for an unknown key.</summary>
        /// <param name="charId">The purchasing character.</param>
        /// <param name="requestId">The buy's client request id.</param>
        public void Remove(CharacterID charId, uint requestId)
        {
            var key = (charId, requestId);
            if (!_counts.TryGetValue(key, out int count))
            {
                return;
            }

            if (count <= 1)
            {
                _counts.Remove(key);
            }
            else
            {
                _counts[key] = count - 1;
            }
        }
    }
}
