using System;
using IronGrind.Currency;
using UnityEngine;

namespace IronGrind.CharacterPersistence
{
    /// <summary>
    /// Refund gold of the re-auth path (NPC Shop Story 008 D1): the base is the live Currency state of the character
    /// (<see cref="ICurrencyStateRestore.TryGetState"/>), and the credit is
    /// <c>AddGold(totalCost, CompensatingRefund)</c>. A failed credit — the state is gone (the session ended while the
    /// write ran) or <c>AddGold</c> failed or threw — is logged as <c>CRITICAL PurchaseReconcileCreditLost</c>: the store
    /// already holds the refunded gold, so the next load reads it.
    /// </summary>
    public sealed class CurrencyRefundGold : IPurchaseRefundGold
    {
        private const string LOG_PREFIX = "[PendingPurchaseReconciler]";

        private readonly CharacterID _charId;
        private readonly ICurrencyService _currency;
        private readonly ICurrencyStateRestore _state;

        /// <summary>Binds the character's live Currency state.</summary>
        /// <param name="charId">The reconnecting character.</param>
        /// <param name="currency">Credits the refund in memory.</param>
        /// <param name="state">Reads the balance and version the refund starts from.</param>
        /// <exception cref="ArgumentNullException">A reference argument is null.</exception>
        public CurrencyRefundGold(CharacterID charId, ICurrencyService currency, ICurrencyStateRestore state)
        {
            _charId = charId;
            _currency = currency ?? throw new ArgumentNullException(nameof(currency));
            _state = state ?? throw new ArgumentNullException(nameof(state));
        }

        /// <inheritdoc/>
        public bool TryGetGold(out uint balance, out uint version) => _state.TryGetState(_charId, out balance, out version);

        /// <inheritdoc/>
        public void Credit(uint totalCost, uint storedBalance, uint storedVersion, uint requestId)
        {
            string failure;
            try
            {
                GoldMutationResult credited = _currency.AddGold(_charId, totalCost, GoldTransactionReason.CompensatingRefund);
                if (credited.Success)
                {
                    return;
                }

                failure = "error=" + credited.Error;
            }
            catch (Exception exception)
            {
                failure = "exception=" + exception;
            }

            Debug.LogError($"{LOG_PREFIX} CRITICAL PurchaseReconcileCreditLost: charId={_charId} requestId={requestId} " +
                $"totalCost={totalCost} storedBalance={storedBalance} storedVersion={storedVersion} {failure} - the store " +
                "holds the refund, memory was not credited; the next load reads the stored gold.");
        }
    }
}
