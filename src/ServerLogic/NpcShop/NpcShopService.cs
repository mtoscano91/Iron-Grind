using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Threading;
using IronGrind.CharacterPersistence;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.InventorySystem;
using IronGrind.ItemDatabase;
using IronGrind.Networking;
using IronGrind.NpcInteraction;
using UnityEngine;
using PurchaseRecord = IronGrind.CharacterPersistence.PendingPurchaseRecord;

namespace IronGrind.ServerLogic.NpcShop
{
    /// <summary>
    /// Server-side NPC shop transactions (npc-shop.md CR-SHOP-2 to 9; TR-shop-003, TR-shop-004). Story 005
    /// adds the sell path, <see cref="HandleSell"/>; Story 006 adds the buy path, <see cref="HandleBuy"/>
    /// (happy path and pre-gold rejections; Story 007 adds the failure and refund paths). Runs on the zone
    /// tick (ADR-014). A sell changes only the in-memory bag and gold, which <c>SaveSession</c> persists
    /// together; there is no store write and no <c>PendingSell</c> record (ADR-001, note 2026-11-19). A buy
    /// debits gold in memory, then makes the debit durable with a pending-purchase record before granting
    /// (ADR-001 Amendment A2); the store calls are tracked through <see cref="ITickCompletionQueue"/> and
    /// the tick never awaits (ADR-011).
    /// </summary>
    /// <remarks>
    /// <para>Every request first goes through <see cref="ShopRequestCache.TryBegin"/> (Story 004):
    /// a repeat of a finished request gets its cached reply again, a request still running gets nothing,
    /// and a new request over the rate limit gets <see cref="RejectedRateLimited"/> (not cached). Every
    /// reply to a new request — a result or a <c>Rejected*</c> message — is stored with
    /// <see cref="ShopRequestCache.Complete"/> before it is sent. Server faults (inventory or currency
    /// refusing an operation the checks allowed, a failed purchase write, or any exception) leave no reply
    /// and <see cref="ShopRequestCache.Abandon"/> the entry so a retry runs again; an exception is rethrown
    /// for the dispatcher (or the tick completion queue) to log. A buy's entry stays in flight from
    /// <c>TryBegin</c> until its <c>BeginPurchase</c> completes on a later tick.</para>
    /// <para>All replies are cap-exempt: each one releases the client's pending transaction (CR-NET-7.7).
    /// Reply bodies are written to stack buffers; a sell allocates nothing outside the error logs, a buy
    /// allocates one per-purchase state object (plus its cancellation sources).</para>
    /// <para>Composition (Story 009) calls <see cref="NotifySessionEnded"/> on session end, next to the
    /// tracker's and the cache's.</para>
    /// </remarks>
    public sealed class NpcShopService
    {
        /// <summary>
        /// Body size of every shop rejection: the 4-byte little-endian <c>requestId</c> (Story 003 shared
        /// schema; pinned by a test against each <c>Rejected*.BodySize</c>).
        /// </summary>
        public const int REJECTION_BODY_BYTES = 4;

        /// <summary>
        /// Attempts of <c>CompletePurchase</c> after a granted buy: the first call plus one retry on a
        /// non-<see cref="CharacterSaveResult.Success"/> result (story 006 AC-5; the call is idempotent).
        /// </summary>
        public const int COMPLETE_PURCHASE_ATTEMPTS = 2;

        private const ushort NO_REJECTION = 0;
        private const string LOG_PREFIX = "[NpcShopService]";

        private readonly INpcInteractionSessions _sessions;
        private readonly IInventoryService _inventory;
        private readonly IItemDatabase _items;
        private readonly ICurrencyService _currency;
        private readonly ICurrencyStateRestore _currencyState;
        private readonly ValidatedNpcShopCatalog _catalog;
        private readonly ICharacterPersistence _persistence;
        private readonly ITickCompletionQueue _completions;
        private readonly ShopRequestCache _cache;
        private readonly IClientMessageOutbox _outbox;
        private readonly HashSet<CharacterID> _unknownItemWarned = new HashSet<CharacterID>();

        /// <summary>Creates the service over its seams.</summary>
        /// <param name="sessions">Open NPC sessions (first check of both paths).</param>
        /// <param name="inventory">The bag: slot reads, lock reads, <c>SellItem</c> and <c>Pickup</c>.</param>
        /// <param name="items">Item definitions, for <c>SellPriceGold</c>.</param>
        /// <param name="currency">Gold: <c>AddGold(…, ItemSell)</c> and <c>TrySpendGold</c>.</param>
        /// <param name="currencyState">The in-memory balance and gold version after a buy's debit (ADR-001 A2).</param>
        /// <param name="catalog">The validated shop catalog: buy prices, gold reasons and the quantity cap.</param>
        /// <param name="persistence">Purchase writes: <c>BeginPurchase</c> and <c>CompletePurchase</c>.</param>
        /// <param name="completions">Hands the purchase writes' results back on the tick (ADR-011).</param>
        /// <param name="cache">The request dedup and rate-limit cache (Story 004).</param>
        /// <param name="outbox">Outbound client messages.</param>
        /// <exception cref="ArgumentNullException">Any argument is null.</exception>
        public NpcShopService(INpcInteractionSessions sessions, IInventoryService inventory, IItemDatabase items,
            ICurrencyService currency, ICurrencyStateRestore currencyState, ValidatedNpcShopCatalog catalog,
            ICharacterPersistence persistence, ITickCompletionQueue completions, ShopRequestCache cache,
            IClientMessageOutbox outbox)
        {
            _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
            _inventory = inventory ?? throw new ArgumentNullException(nameof(inventory));
            _items = items ?? throw new ArgumentNullException(nameof(items));
            _currency = currency ?? throw new ArgumentNullException(nameof(currency));
            _currencyState = currencyState ?? throw new ArgumentNullException(nameof(currencyState));
            _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            _persistence = persistence ?? throw new ArgumentNullException(nameof(persistence));
            _completions = completions ?? throw new ArgumentNullException(nameof(completions));
            _cache = cache ?? throw new ArgumentNullException(nameof(cache));
            _outbox = outbox ?? throw new ArgumentNullException(nameof(outbox));
        }

        /// <summary>
        /// Handles <see cref="SellRequest"/> (CR-SHOP-7 steps 15–17). Checks run in GDD order and stop at
        /// the first failure: session → <see cref="RejectedNoNPCSession"/>; slot outside the bag →
        /// <see cref="RejectedInvalidSlot"/>; slot not holding <c>itemId</c> → <see cref="RejectedItemMismatch"/>;
        /// slot locked → <see cref="RejectedSlotLocked"/>; unknown item or <c>SellPriceGold</c> 0 →
        /// <see cref="RejectedUnsellable"/>; quantity outside 1..stack → <see cref="RejectedInvalidQuantity"/>.
        /// On success the slot loses the units sold, <c>AddGold(SellPriceGold × quantitySold, ItemSell)</c>
        /// runs and <see cref="SellResult"/> carries the amount actually credited (GOLD_CAP clamp). Enhanced
        /// gear sells at its base price (CR-SHOP-9). A malformed body logs one warning and gets no reply.
        /// </summary>
        /// <param name="context">The request context.</param>
        /// <param name="body">The 10-byte <see cref="SellRequest"/> body.</param>
        public void HandleSell(in InboundRequestContext context, ReadOnlySpan<byte> body)
        {
            if (!TryReadSell(in context, body, out SellRequest request)
                || !TryBeginRequest(in context, SellRequest.MessageTypeId, request.RequestId, out ShopRequestTicket ticket))
            {
                return;
            }

            try
            {
                ushort rejection = ValidateSell(context.CharacterId, in request, out ItemDefinition definition);
                if (rejection != NO_REJECTION)
                {
                    SendRejection(context.ClientId, in ticket, rejection, request.RequestId);
                    return;
                }

                ExecuteSell(in context, in ticket, in request, definition);
            }
            catch
            {
                // Abandon is a no-op once Complete has run; otherwise a retry would be dropped as in flight for the whole window.
                _cache.Abandon(in ticket);
                throw;
            }
        }

        /// <summary>
        /// Handles <see cref="BuyRequest"/> (CR-SHOP-2, CR-SHOP-5; ADR-001 A2). Checks run in GDD order, with
        /// no gold or store call, and stop at the first failure: session → <see cref="RejectedNoNPCSession"/>;
        /// quantity outside 1..<see cref="ValidatedNpcShopCatalog.QuantityCap"/> → <see cref="RejectedInvalidQuantity"/>
        /// (the wire quantity is a byte, so a negative value cannot arrive — AC-NS-37); item not in the catalog →
        /// <see cref="RejectedItemNotInCatalog"/>. Then <c>TrySpendGold(price × quantity, entry reason)</c>
        /// (F-NS-1); insufficient funds → <see cref="RejectedInsufficientFunds"/>, store not called. Then
        /// <c>BeginPurchase</c> with the post-debit in-memory balance and version, tracked on the tick
        /// completion queue; on its completion the item is granted with <c>Pickup</c>,
        /// <see cref="BuyResult"/> is sent, and <c>CompletePurchase</c> deletes the record (one retry, then
        /// an error log). A malformed body logs one warning and gets no reply.
        /// </summary>
        /// <remarks>
        /// Interim until Story 007 (story 006 AC-5b): a failed or timed-out <c>BeginPurchase</c>, or a failed
        /// <c>Pickup</c>, logs one error, abandons the cache entry and sends no reply; the debit is not refunded here.
        /// </remarks>
        /// <param name="context">The request context.</param>
        /// <param name="body">The 9-byte <see cref="BuyRequest"/> body.</param>
        public void HandleBuy(in InboundRequestContext context, ReadOnlySpan<byte> body)
        {
            if (!TryReadBuy(in context, body, out BuyRequest request)
                || !TryBeginRequest(in context, BuyRequest.MessageTypeId, request.RequestId, out ShopRequestTicket ticket))
            {
                return;
            }

            try
            {
                ushort rejection = ValidateBuy(context.CharacterId, in request, out ShopCatalogEntry entry);
                if (rejection != NO_REJECTION)
                {
                    SendRejection(context.ClientId, in ticket, rejection, request.RequestId);
                    return;
                }

                StartPurchase(in context, in ticket, in request, in entry);
            }
            catch
            {
                _cache.Abandon(in ticket);
                throw;
            }
        }

        /// <summary>
        /// Forgets the character's "unknown item already logged" flag (the one per-character state this
        /// service keeps). Composition calls it on session end (Story 009). No effect for an unknown character.
        /// A purchase in flight is not affected: its completion still runs (the debit is durable either way).
        /// </summary>
        /// <param name="charId">The character whose session ended.</param>
        public void NotifySessionEnded(CharacterID charId)
        {
            _unknownItemWarned.Remove(charId);
        }

        private static bool TryReadSell(in InboundRequestContext context, ReadOnlySpan<byte> body, out SellRequest request)
        {
            if (body.Length == SellRequest.BodySize && SellRequest.TryRead(body, out request))
            {
                return true;
            }

            request = default;
            WarnMalformed(in context, SellRequest.MessageTypeId, body.Length, SellRequest.BodySize);
            return false;
        }

        private static bool TryReadBuy(in InboundRequestContext context, ReadOnlySpan<byte> body, out BuyRequest request)
        {
            if (body.Length == BuyRequest.BodySize && BuyRequest.TryRead(body, out request))
            {
                return true;
            }

            request = default;
            WarnMalformed(in context, BuyRequest.MessageTypeId, body.Length, BuyRequest.BodySize);
            return false;
        }

        private static void WarnMalformed(in InboundRequestContext context, ushort messageType, int length, int expected)
        {
            Debug.LogWarning($"{LOG_PREFIX} InboundMessageMalformed: clientId={context.ClientId} " +
                $"charId={context.CharacterId} messageType=0x{messageType:X4} - body length {length}, " +
                $"expected {expected}.");
        }

        /// <summary>Runs the cache step; returns true only for a new request the caller must handle.</summary>
        private bool TryBeginRequest(in InboundRequestContext context, ushort messageType, uint requestId,
            out ShopRequestTicket ticket)
        {
            ShopRequestBeginResult begin = _cache.TryBegin(context.CharacterId, messageType, requestId,
                out ticket, out ShopCachedReply cached);
            switch (begin)
            {
                case ShopRequestBeginResult.New:
                    return true;
                case ShopRequestBeginResult.Hit:
                    _outbox.Enqueue(context.ClientId, cached.MessageType, cached.Body, true);
                    return false;
                case ShopRequestBeginResult.RateLimited:
                {
                    Span<byte> limited = stackalloc byte[REJECTION_BODY_BYTES];
                    BinaryPrimitives.WriteUInt32LittleEndian(limited, requestId);
                    _outbox.Enqueue(context.ClientId, RejectedRateLimited.MessageTypeId, limited, true);
                    return false;
                }
                default: // InFlight: the original request will answer.
                    return false;
            }
        }

        // ---- sell ----

        /// <summary>Checks a–f in GDD order; returns the rejection message type, or <see cref="NO_REJECTION"/>.</summary>
        private ushort ValidateSell(CharacterID charId, in SellRequest request, out ItemDefinition definition)
        {
            definition = null;
            if (!_sessions.IsActive(charId))
            {
                return RejectedNoNPCSession.MessageTypeId;
            }

            ushort slotRejection = ValidateSlot(charId, in request, out InventorySlot slot);
            if (slotRejection != NO_REJECTION)
            {
                return slotRejection;
            }

            return ValidateItem(charId, in request, in slot, out definition);
        }

        /// <summary>Checks b–d: slot inside the bag (the wire byte is never negative), holds <c>itemId</c>, not locked.</summary>
        private ushort ValidateSlot(CharacterID charId, in SellRequest request, out InventorySlot slot)
        {
            slot = InventorySlot.Empty;
            int slotIndex = request.SlotIndex;
            if (slotIndex >= InventoryConstants.INVENTORY_SLOT_COUNT)
            {
                return RejectedInvalidSlot.MessageTypeId;
            }

            slot = _inventory.GetSlot(charId, slotIndex);
            var itemId = new ItemID(request.ItemId);
            if (itemId == ItemID.Invalid || slot.IsEmpty || slot.ItemId != itemId)
            {
                return RejectedItemMismatch.MessageTypeId;
            }

            return _inventory.IsSlotLocked(charId, slotIndex) ? RejectedSlotLocked.MessageTypeId : NO_REJECTION;
        }

        /// <summary>Checks e–f: the item has a sell price, and 1 &lt;= quantity &lt;= stack.</summary>
        private ushort ValidateItem(CharacterID charId, in SellRequest request, in InventorySlot slot, out ItemDefinition definition)
        {
            definition = _items.GetItem(slot.ItemId);
            if (definition == null)
            {
                WarnUnknownItem(charId, slot.ItemId, request.SlotIndex);
                return RejectedUnsellable.MessageTypeId;
            }

            if (definition.SellPriceGold <= 0)
            {
                return RejectedUnsellable.MessageTypeId;
            }

            int quantity = request.Quantity;
            return quantity < 1 || quantity > slot.Quantity ? RejectedInvalidQuantity.MessageTypeId : NO_REJECTION;
        }

        /// <summary>Sells, credits gold and replies; a refusal after the checks logs, abandons and sends nothing.</summary>
        private void ExecuteSell(in InboundRequestContext context, in ShopRequestTicket ticket, in SellRequest request,
            ItemDefinition definition)
        {
            CharacterID charId = context.CharacterId;
            var itemId = new ItemID(request.ItemId);
            SellItemResult sold = _inventory.SellItem(charId, request.SlotIndex, itemId, request.Quantity);
            if (!sold.Success || sold.QuantitySold <= 0)
            {
                Debug.LogError($"{LOG_PREFIX} SellItemFailedAfterChecks: charId={charId} slot={request.SlotIndex} " +
                    $"itemId={request.ItemId} quantity={request.Quantity} success={sold.Success} reason={sold.Reason} " +
                    $"quantitySold={sold.QuantitySold} - no gold credited, no reply.");
                _cache.Abandon(in ticket);
                return;
            }

            long goldAmount = (long)definition.SellPriceGold * sold.QuantitySold;
            uint credit = goldAmount > uint.MaxValue ? uint.MaxValue : (uint)goldAmount;
            GoldMutationResult gold = _currency.AddGold(charId, credit, GoldTransactionReason.ItemSell);
            if (!gold.Success)
            {
                // No rollback (story AC-6b): the items are gone; this error is the alert.
                Debug.LogError($"{LOG_PREFIX} SellGoldCreditFailed: charId={charId} itemId={request.ItemId} " +
                    $"quantitySold={sold.QuantitySold} amount={credit} error={gold.Error} - the items are gone and " +
                    "no gold was credited; no reply.");
                _cache.Abandon(in ticket);
                return;
            }

            uint goldEarned = gold.NewBalance - gold.PreviousBalance;
            Span<byte> result = stackalloc byte[SellResult.BodySize];
            new SellResult(request.RequestId, request.ItemId, (byte)sold.QuantitySold, goldEarned, gold.NewBalance).Write(result);
            Reply(context.ClientId, in ticket, SellResult.MessageTypeId, result);
        }

        /// <summary>Logs the unknown-item error once per character until <see cref="NotifySessionEnded"/>.</summary>
        private void WarnUnknownItem(CharacterID charId, ItemID itemId, int slotIndex)
        {
            if (!_unknownItemWarned.Add(charId))
            {
                return;
            }

            Debug.LogError($"{LOG_PREFIX} SellItemNotInDatabase: charId={charId} itemId={itemId.RawValue} " +
                $"slot={slotIndex} - the bag holds an item the Item Database does not know (logged once per session).");
        }

        // ---- buy ----

        /// <summary>Checks a–c in GDD order, before any gold call; returns the rejection, or <see cref="NO_REJECTION"/>.</summary>
        private ushort ValidateBuy(CharacterID charId, in BuyRequest request, out ShopCatalogEntry entry)
        {
            entry = default;
            if (!_sessions.IsActive(charId))
            {
                return RejectedNoNPCSession.MessageTypeId;
            }

            int quantity = request.Quantity;
            if (quantity < 1 || quantity > _catalog.QuantityCap)
            {
                return RejectedInvalidQuantity.MessageTypeId;
            }

            return _catalog.TryGetEntry(new ItemID(request.ItemId), out entry)
                ? NO_REJECTION
                : RejectedItemNotInCatalog.MessageTypeId;
        }

        /// <summary>
        /// Step d onward on the request tick: the in-memory debit, then the tracked <c>BeginPurchase</c>. The
        /// cache entry stays in flight until <see cref="OnPurchaseBegun"/>.
        /// </summary>
        private void StartPurchase(in InboundRequestContext context, in ShopRequestTicket ticket, in BuyRequest request,
            in ShopCatalogEntry entry)
        {
            if (!TrySpend(in context, in ticket, in request, in entry, out uint totalCost, out uint balance, out uint version))
            {
                return;
            }

            var purchase = new PurchaseInFlight(ticket, context.ClientId, context.CharacterId, request.RequestId,
                request.ItemId, request.Quantity, totalCost, balance);
            BeginPurchaseTracked(purchase, version);
        }

        /// <summary>
        /// F-NS-1 total, the in-memory debit and the post-debit state read. Returns true when gold was debited and
        /// <paramref name="balance"/> / <paramref name="version"/> are the values after it; otherwise the request
        /// was answered (insufficient funds) or abandoned (server fault) and the caller stops.
        /// </summary>
        private bool TrySpend(in InboundRequestContext context, in ShopRequestTicket ticket, in BuyRequest request,
            in ShopCatalogEntry entry, out uint totalCost, out uint balance, out uint version)
        {
            balance = 0u;
            version = 0u;
            CharacterID charId = context.CharacterId;
            ulong total = (ulong)entry.BuyPrice * request.Quantity; // F-NS-1
            totalCost = total > uint.MaxValue ? uint.MaxValue : (uint)total;
            if (total > uint.MaxValue)
            {
                // Cannot be afforded: the balance is a uint capped at GOLD_CAP.
                SendRejection(context.ClientId, in ticket, RejectedInsufficientFunds.MessageTypeId, request.RequestId);
                return false;
            }

            GoldMutationResult spent = _currency.TrySpendGold(charId, totalCost, entry.Reason);
            if (!spent.Success)
            {
                if (spent.Error == GoldMutationError.InsufficientFunds)
                {
                    SendRejection(context.ClientId, in ticket, RejectedInsufficientFunds.MessageTypeId, request.RequestId);
                    return false;
                }

                Debug.LogError($"{LOG_PREFIX} BuySpendFailed: charId={charId} itemId={request.ItemId} " +
                    $"quantity={request.Quantity} totalCost={totalCost} error={spent.Error} - nothing debited, no reply.");
                _cache.Abandon(in ticket);
                return false;
            }

            if (_currencyState.TryGetState(charId, out balance, out version))
            {
                return true;
            }

            // Unreachable on the tick thread: TrySpendGold just succeeded for this character.
            Debug.LogError($"{LOG_PREFIX} BuyGoldStateMissing: charId={charId} itemId={request.ItemId} " +
                $"totalCost={totalCost} - gold was debited in memory but its state could not be read; no record " +
                "written (a reconnect cannot refund it), no reply.");
            _cache.Abandon(in ticket);
            return false;
        }

        /// <summary>Writes the pending-purchase record with the post-debit gold, tracked on the tick completion queue.</summary>
        private void BeginPurchaseTracked(PurchaseInFlight purchase, uint version)
        {
            var record = new PurchaseRecord(0L, purchase.CharId, purchase.RequestId, purchase.ItemId, purchase.Quantity,
                purchase.TotalCost, PendingPurchaseState.GoldDebited);
            var cts = new CancellationTokenSource();
            try
            {
                _completions.Track(
                    _persistence.BeginPurchase(purchase.CharId, record, purchase.BalanceAfter, version, cts.Token), cts,
                    result => OnPurchaseBegun(purchase, cts, result));
            }
            catch (Exception exception)
            {
                cts.Dispose();
                Debug.LogError($"{LOG_PREFIX} BuyBeginPurchaseThrew: charId={purchase.CharId} requestId={purchase.RequestId} " +
                    $"itemId={purchase.ItemId} totalCost={purchase.TotalCost} exception={exception.GetType().Name} - gold " +
                    "was debited in memory and no record is known to be written (a reconnect cannot refund it); no reply.");
                throw;
            }
        }

        /// <summary>
        /// Completion of <c>BeginPurchase</c>, on the tick: grant, reply, then delete the record. A failure
        /// is the Story 007 territory; until then it logs, abandons and sends nothing (story 006 AC-5b). Once the
        /// item is granted, <c>CompletePurchase</c> is always started, even if the reply throws, and the cache
        /// entry is no longer abandoned (a retry must not buy twice).
        /// </summary>
        private void OnPurchaseBegun(PurchaseInFlight purchase, CancellationTokenSource cts,
            TickTaskResult<PendingPurchaseBeginResult> result)
        {
            cts.Dispose();
            long purchaseId;
            try
            {
                if (!IsBegun(purchase, in result))
                {
                    _cache.Abandon(in purchase.Ticket);
                    return;
                }

                purchaseId = result.Value.PurchaseId;
                if (!TryGrant(purchase, purchaseId))
                {
                    _cache.Abandon(in purchase.Ticket);
                    return;
                }
            }
            catch
            {
                _cache.Abandon(in purchase.Ticket);
                throw;
            }

            try
            {
                Span<byte> body = stackalloc byte[BuyResult.BodySize];
                new BuyResult(purchase.RequestId, purchase.ItemId, (byte)purchase.Quantity, purchase.BalanceAfter).Write(body);
                Reply(purchase.ClientId, in purchase.Ticket, BuyResult.MessageTypeId, body);
            }
            finally
            {
                StartCompletePurchase(purchase, purchaseId, 1);
            }
        }

        /// <summary>True when <c>BeginPurchase</c> completed with Success; otherwise logs the interim AC-5b error.</summary>
        private static bool IsBegun(PurchaseInFlight purchase, in TickTaskResult<PendingPurchaseBeginResult> result)
        {
            if (result.Status == TickTaskStatus.Completed && result.Value.Result == PendingPurchaseResult.Success)
            {
                return true;
            }

            string outcome = result.Status == TickTaskStatus.Completed
                ? "result " + result.Value.Result
                : "status " + result.Status + " (" + result.Error + ")";
            Debug.LogError($"{LOG_PREFIX} BuyBeginPurchaseFailed: charId={purchase.CharId} requestId={purchase.RequestId} " +
                $"itemId={purchase.ItemId} totalCost={purchase.TotalCost} {outcome} - gold stays debited in memory, no " +
                "grant, no reply (refund: Story 007; a timed-out write may still commit later).");
            return false;
        }

        /// <summary>Grants the bought units; on failure logs the interim AC-5b error and returns false.</summary>
        private bool TryGrant(PurchaseInFlight purchase, long purchaseId)
        {
            PickupResult granted = _inventory.Pickup(purchase.CharId, new ItemID(purchase.ItemId), purchase.Quantity);
            if (granted.Success)
            {
                return true;
            }

            Debug.LogError($"{LOG_PREFIX} BuyGrantFailed: charId={purchase.CharId} requestId={purchase.RequestId} " +
                $"purchaseId={purchaseId} itemId={purchase.ItemId} quantity={purchase.Quantity} reason={granted.Reason} " +
                "- the purchase record stays outstanding, no reply (refund: Story 007).");
            return false;
        }

        /// <summary>Deletes the record of a granted purchase; the reply was already sent and does not wait for this.</summary>
        private void StartCompletePurchase(PurchaseInFlight purchase, long purchaseId, int attempt)
        {
            var cts = new CancellationTokenSource();
            try
            {
                _completions.Track(_persistence.CompletePurchase(purchaseId, purchase.CharId, cts.Token), cts,
                    result => OnPurchaseCompleted(purchase, purchaseId, attempt, cts, result));
            }
            catch (Exception exception)
            {
                cts.Dispose();
                OnCompletePurchaseAttemptFailed(purchase, purchaseId, attempt, "exception " + exception);
            }
        }

        /// <summary>Completion of <c>CompletePurchase</c>, on the tick: anything but Success goes to the retry / error path.</summary>
        private void OnPurchaseCompleted(PurchaseInFlight purchase, long purchaseId, int attempt, CancellationTokenSource cts,
            TickTaskResult<CharacterSaveResult> result)
        {
            cts.Dispose();
            if (result.Status == TickTaskStatus.Completed && result.Value == CharacterSaveResult.Success)
            {
                return;
            }

            string outcome = result.Status == TickTaskStatus.Completed
                ? "result " + result.Value
                : "status " + result.Status + " (" + result.Error + ")";
            OnCompletePurchaseAttemptFailed(purchase, purchaseId, attempt, outcome);
        }

        private void OnCompletePurchaseAttemptFailed(PurchaseInFlight purchase, long purchaseId, int attempt, string outcome)
        {
            if (attempt < COMPLETE_PURCHASE_ATTEMPTS)
            {
                StartCompletePurchase(purchase, purchaseId, attempt + 1);
                return;
            }

            // Accepted residual risk (story 006 AC-5): the record stays GoldDebited, so the next reconnect refunds
            // totalCost while the player keeps the item.
            Debug.LogError($"{LOG_PREFIX} BuyCompletePurchaseFailed: purchaseId={purchaseId} charId={purchase.CharId} " +
                $"requestId={purchase.RequestId} itemId={purchase.ItemId} quantity={purchase.Quantity} " +
                $"totalCost={purchase.TotalCost} attempts={attempt} last={outcome} - the item was granted and the record " +
                "is still outstanding; the next reconnect will refund it.");
        }

        // ---- shared ----

        private void SendRejection(uint clientId, in ShopRequestTicket ticket, ushort rejectionType, uint requestId)
        {
            Span<byte> body = stackalloc byte[REJECTION_BODY_BYTES];
            BinaryPrimitives.WriteUInt32LittleEndian(body, requestId);
            Reply(clientId, in ticket, rejectionType, body);
        }

        private void Reply(uint clientId, in ShopRequestTicket ticket, ushort messageType, ReadOnlySpan<byte> body)
        {
            _cache.Complete(in ticket, messageType, body);
            _outbox.Enqueue(clientId, messageType, body, true);
        }

        /// <summary>One buy between its debit and its last store write; immutable.</summary>
        private sealed class PurchaseInFlight
        {
            public readonly ShopRequestTicket Ticket;
            public readonly uint ClientId;
            public readonly CharacterID CharId;
            public readonly uint RequestId;
            public readonly uint ItemId;
            public readonly int Quantity;
            public readonly uint TotalCost;
            public readonly uint BalanceAfter;

            public PurchaseInFlight(ShopRequestTicket ticket, uint clientId, CharacterID charId, uint requestId, uint itemId,
                int quantity, uint totalCost, uint balanceAfter)
            {
                Ticket = ticket;
                ClientId = clientId;
                CharId = charId;
                RequestId = requestId;
                ItemId = itemId;
                Quantity = quantity;
                TotalCost = totalCost;
                BalanceAfter = balanceAfter;
            }
        }
    }
}
