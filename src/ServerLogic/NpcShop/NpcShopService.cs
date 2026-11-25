using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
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
    /// (happy path and pre-gold rejections); Story 007 adds its failure and refund paths. Runs on the zone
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
    /// <see cref="ShopRequestCache.Complete"/> before it is sent. Server faults before anything durable
    /// exists (inventory or currency refusing an operation the checks allowed, or any exception) leave no
    /// reply and <see cref="ShopRequestCache.Abandon"/> the entry so a retry runs again (a buy's debit is
    /// first refunded in memory); an exception is rethrown for the dispatcher (or the tick completion
    /// queue) to log. A buy's failures after the debit — a purchase write that fails or stays unknown, a
    /// grant that fails, a refund that fails — answer <see cref="RejectedInventoryFull"/>, cached like any
    /// reply, so a repeat never debits twice (story 007 D1, D4). A buy's entry stays in flight from
    /// <c>TryBegin</c> until its reply, possibly several ticks later.</para>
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

        /// <summary>
        /// Attempts of <c>BeginPurchase</c>, and separately of <c>RefundPurchase</c>, while the outcome stays
        /// unknown (<c>OutcomeUnknown</c>, timed out, faulted, cancelled, a synchronous throw on a retry, or a
        /// <c>DatabaseError</c> after an unknown attempt): the first call plus four retries with
        /// the same arguments, each on a later tick (story 007 D2, D3; ADR-001 A2 addendum 2). When they run out,
        /// memory is left as it is, a critical error is logged and <see cref="RejectedInventoryFull"/> is sent.
        /// </summary>
        public const int PURCHASE_WRITE_ATTEMPTS = PurchaseWriteRetry.ATTEMPTS;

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
        private readonly ShopPurchasesInFlight _inFlight;
        private readonly HashSet<CharacterID> _unknownItemWarned = new HashSet<CharacterID>();

        /// <summary>Creates the service over its seams.</summary>
        /// <param name="sessions">Open NPC sessions (first check of both paths).</param>
        /// <param name="inventory">The bag: slot reads, lock reads, <c>SellItem</c> and <c>Pickup</c>.</param>
        /// <param name="items">Item definitions, for <c>SellPriceGold</c>.</param>
        /// <param name="currency">Gold: <c>AddGold(…, ItemSell)</c> and <c>TrySpendGold</c>.</param>
        /// <param name="currencyState">The in-memory balance and gold version after a buy's debit (ADR-001 A2).</param>
        /// <param name="catalog">The validated shop catalog: buy prices, gold reasons and the quantity cap.</param>
        /// <param name="persistence">Purchase writes: <c>BeginPurchase</c>, <c>CompletePurchase</c> and <c>RefundPurchase</c>.</param>
        /// <param name="completions">Hands the purchase writes' results back on the tick (ADR-011).</param>
        /// <param name="cache">The request dedup and rate-limit cache (Story 004).</param>
        /// <param name="outbox">Outbound client messages.</param>
        /// <param name="inFlight">
        /// The buys still being handled (Story 009 D1): a buy is added just before its first <c>BeginPurchase</c> and
        /// removed once its last store write ends. The same instance is the reconciler's in-flight query.
        /// </param>
        /// <exception cref="ArgumentNullException">Any argument is null.</exception>
        public NpcShopService(INpcInteractionSessions sessions, IInventoryService inventory, IItemDatabase items,
            ICurrencyService currency, ICurrencyStateRestore currencyState, ValidatedNpcShopCatalog catalog,
            ICharacterPersistence persistence, ITickCompletionQueue completions, ShopRequestCache cache,
            IClientMessageOutbox outbox, ShopPurchasesInFlight inFlight)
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
            _inFlight = inFlight ?? throw new ArgumentNullException(nameof(inFlight));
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
        /// Failure paths (story 007; ADR-001 Decision 3, A2 + addendum): a definite failure of the first <c>BeginPurchase</c> attempt
        /// refunds in memory only; an unknown outcome retries the same call up to <see cref="PURCHASE_WRITE_ATTEMPTS"/>
        /// without touching memory; a failed <c>Pickup</c> (bag full, or a partial fit — pickup is atomic) runs
        /// <c>RefundPurchase</c> first with the current balance plus the cost (GOLD_CAP clamp) and version + 1, and
        /// only on its success <c>AddGold(CompensatingRefund)</c>; a failed refund keeps the record for reconnect
        /// (Story 008) with a critical log. Each of these answers <see cref="RejectedInventoryFull"/>. The session
        /// is read only at the first check: a session that closes after the debit does not stop the completion or
        /// the refund (AC-NS-36).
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
        /// cache entry stays in flight until the purchase reaches a reply (or an abandon).
        /// </summary>
        private void StartPurchase(in InboundRequestContext context, in ShopRequestTicket ticket, in BuyRequest request,
            in ShopCatalogEntry entry)
        {
            if (!TrySpend(in context, in ticket, in request, in entry, out uint totalCost, out uint balance, out uint version))
            {
                return;
            }

            var purchase = new PurchaseInFlight(ticket, context.ClientId, context.CharacterId, request.RequestId,
                request.ItemId, request.Quantity, totalCost, balance, version);
            _inFlight.Add(purchase.CharId, purchase.RequestId);
            BeginPurchaseTracked(purchase);
        }

        /// <summary>
        /// The buy's last store write ended (Story 009 D1): it leaves the in-flight set, once. From now on a record that
        /// is still outstanding is the reconciler's to refund at the next reconnect.
        /// </summary>
        private void EndInFlight(PurchaseInFlight purchase)
        {
            if (purchase.InFlightEnded)
            {
                return;
            }

            purchase.InFlightEnded = true;
            _inFlight.Remove(purchase.CharId, purchase.RequestId);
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

            RefundUnreadableDebit(charId, request.RequestId, request.ItemId, totalCost);
            _cache.Abandon(in ticket);
            return false;
        }

        /// <summary>
        /// <c>BuyGoldStateMissing</c>: unreachable on the tick thread (TrySpendGold just succeeded for this
        /// character). Nothing durable exists yet, so the in-memory refund is safe (story 007 AC-7).
        /// </summary>
        private void RefundUnreadableDebit(CharacterID charId, uint requestId, uint itemId, uint totalCost)
        {
            Debug.LogError($"{LOG_PREFIX} BuyGoldStateMissing: charId={charId} itemId={itemId} " +
                $"totalCost={totalCost} - gold state unreadable after the debit; no record written, refunded in " +
                "memory, no reply.");
            Compensate(charId, requestId, totalCost, "BuyGoldStateMissing");
        }

        // ---- BeginPurchase ----

        /// <summary>
        /// One <c>BeginPurchase</c> attempt with the purchase's frozen arguments, tracked on the tick completion
        /// queue. A synchronous throw on the first attempt means nothing was queued: the debit is refunded in
        /// memory and the exception is rethrown (story 007 AC-7). On a retry an earlier attempt may have
        /// committed, so the throw is tracked as a faulted task and handled as an unknown attempt on the next
        /// tick (D3) — a store that keeps throwing cannot use up every attempt in one tick.
        /// </summary>
        private void BeginPurchaseTracked(PurchaseInFlight purchase)
        {
            purchase.BeginAttempts++;
            var record = new PurchaseRecord(0L, purchase.CharId, purchase.RequestId, purchase.ItemId, purchase.Quantity,
                purchase.TotalCost, PendingPurchaseState.GoldDebited);
            var cts = new CancellationTokenSource();
            Task<PendingPurchaseBeginResult> task;
            try
            {
                task = _persistence.BeginPurchase(purchase.CharId, record, purchase.BalanceAfter, purchase.VersionAfter, cts.Token);
            }
            catch (Exception exception)
            {
                if (purchase.BeginAttempts > 1)
                {
                    task = Task.FromException<PendingPurchaseBeginResult>(exception);
                }
                else
                {
                    cts.Dispose();
                    Debug.LogError($"{LOG_PREFIX} BuyBeginPurchaseThrew: charId={purchase.CharId} requestId={purchase.RequestId} " +
                        $"itemId={purchase.ItemId} totalCost={purchase.TotalCost} exception={exception.GetType().Name} - " +
                        "nothing was queued; refunded in memory, no reply.");
                    EndInFlight(purchase);
                    Compensate(purchase.CharId, purchase.RequestId, purchase.TotalCost, "BuyBeginPurchaseThrew");
                    throw;
                }
            }

            try
            {
                _completions.Track(task, cts, result => OnPurchaseBegun(purchase, cts, result));
            }
            catch (Exception exception)
            {
                cts.Dispose();
                OnWriteUntracked(purchase, "BeginPurchase", purchase.BeginAttempts, exception);
            }
        }

        /// <summary>
        /// Completion of <c>BeginPurchase</c>, on the tick (ADR-001 A2 + addendum). Success → grant; a definite
        /// failure of the first attempt → in-memory refund and <see cref="RejectedInventoryFull"/>; an unknown
        /// outcome, or a <c>DatabaseError</c> after an unknown attempt (the earlier attempt may have committed) →
        /// retry with the same arguments.
        /// </summary>
        private void OnPurchaseBegun(PurchaseInFlight purchase, CancellationTokenSource cts,
            TickTaskResult<PendingPurchaseBeginResult> result)
        {
            cts.Dispose();
            if (result.Status != TickTaskStatus.Completed || result.Value.Result == PendingPurchaseResult.OutcomeUnknown)
            {
                OnBeginUnknown(purchase, Describe(in result));
                return;
            }

            if (result.Value.Result != PendingPurchaseResult.Success)
            {
                if (purchase.BeginAttempts > 1)
                {
                    OnBeginUnknown(purchase, "result " + result.Value.Result + " after an unknown attempt");
                    return;
                }

                OnBeginFailed(purchase, "result " + result.Value.Result);
                return;
            }

            purchase.PurchaseId = result.Value.PurchaseId;
            GrantAndReply(purchase);
        }

        /// <summary>
        /// The record exists: grant, reply <see cref="BuyResult"/>, then delete the record. Once the item is
        /// granted, <c>CompletePurchase</c> is always started, even if the reply throws. A failed grant starts the
        /// store-first refund. A grant that throws leaves it unknown whether units landed: no refund here, the
        /// record stays for reconnect (Story 008), a critical log, and a cached <see cref="RejectedInventoryFull"/>
        /// so a repeat cannot debit again against the same idempotent record.
        /// </summary>
        private void GrantAndReply(PurchaseInFlight purchase)
        {
            bool granted;
            try
            {
                granted = TryGrant(purchase);
            }
            catch (Exception exception)
            {
                Debug.LogError($"{LOG_PREFIX} CRITICAL BuyGrantThrew: charId={purchase.CharId} requestId={purchase.RequestId} " +
                    $"purchaseId={purchase.PurchaseId} itemId={purchase.ItemId} quantity={purchase.Quantity} " +
                    $"totalCost={purchase.TotalCost} exception={exception} - grant state unknown; the record stays for " +
                    "the next reconnect. RejectedInventoryFull sent.");
                EndInFlight(purchase);
                SendRejection(purchase.ClientId, in purchase.Ticket, RejectedInventoryFull.MessageTypeId, purchase.RequestId);
                return;
            }

            if (!granted)
            {
                StartRefund(purchase);
                return;
            }

            try
            {
                Span<byte> body = stackalloc byte[BuyResult.BodySize];
                new BuyResult(purchase.RequestId, purchase.ItemId, (byte)purchase.Quantity, purchase.BalanceAfter).Write(body);
                Reply(purchase.ClientId, in purchase.Ticket, BuyResult.MessageTypeId, body);
            }
            finally
            {
                StartCompletePurchase(purchase, purchase.PurchaseId, 1);
            }
        }

        /// <summary>Definite <c>BeginPurchase</c> failure: nothing was stored, so refund in memory and reject (AC-2).</summary>
        private void OnBeginFailed(PurchaseInFlight purchase, string outcome)
        {
            Debug.LogError($"{LOG_PREFIX} BuyBeginPurchaseFailed: charId={purchase.CharId} requestId={purchase.RequestId} " +
                $"itemId={purchase.ItemId} totalCost={purchase.TotalCost} {outcome} - nothing stored; refunded in memory, " +
                "RejectedInventoryFull sent.");
            EndInFlight(purchase);
            Compensate(purchase.CharId, purchase.RequestId, purchase.TotalCost, "BuyBeginPurchaseFailed");
            SendRejection(purchase.ClientId, in purchase.Ticket, RejectedInventoryFull.MessageTypeId, purchase.RequestId);
        }

        /// <summary>
        /// Unknown <c>BeginPurchase</c> outcome (AC-3): memory is not touched; retry the same call until
        /// <see cref="PURCHASE_WRITE_ATTEMPTS"/>, then a critical log and <see cref="RejectedInventoryFull"/>.
        /// </summary>
        private void OnBeginUnknown(PurchaseInFlight purchase, string outcome)
        {
            if (purchase.BeginAttempts < PURCHASE_WRITE_ATTEMPTS)
            {
                Debug.LogWarning($"{LOG_PREFIX} BuyBeginPurchaseRetry: charId={purchase.CharId} requestId={purchase.RequestId} " +
                    $"attempt={purchase.BeginAttempts} {outcome} - outcome unknown, retrying with the same arguments.");
                BeginPurchaseTracked(purchase);
                return;
            }

            Debug.LogError($"{LOG_PREFIX} CRITICAL BuyBeginPurchaseExhausted: charId={purchase.CharId} " +
                $"requestId={purchase.RequestId} itemId={purchase.ItemId} totalCost={purchase.TotalCost} " +
                $"attempts={purchase.BeginAttempts} last={outcome} - gold stays debited; if the record committed the next " +
                "reconnect refunds it, otherwise remediate by hand. RejectedInventoryFull sent.");
            EndInFlight(purchase);
            SendRejection(purchase.ClientId, in purchase.Ticket, RejectedInventoryFull.MessageTypeId, purchase.RequestId);
        }

        /// <summary>
        /// Grants the bought units. Pickup is atomic (a partial fit fails whole, AC-6). Inventory full is a
        /// normal outcome; any other reason also takes the refund path, with a warning.
        /// </summary>
        private bool TryGrant(PurchaseInFlight purchase)
        {
            PickupResult granted = _inventory.Pickup(purchase.CharId, new ItemID(purchase.ItemId), purchase.Quantity);
            if (granted.Success)
            {
                return true;
            }

            if (granted.Reason != PickupFailReason.InventoryFull)
            {
                Debug.LogWarning($"{LOG_PREFIX} BuyGrantFailed: charId={purchase.CharId} requestId={purchase.RequestId} " +
                    $"purchaseId={purchase.PurchaseId} itemId={purchase.ItemId} quantity={purchase.Quantity} " +
                    $"reason={granted.Reason} - refunding.");
            }

            return false;
        }

        // ---- RefundPurchase ----

        /// <summary>
        /// Starts the store-first refund of a purchase whose grant failed (AC-1, D5): the refund values come
        /// from the current in-memory state, clamped to <see cref="CurrencySystem.GOLD_CAP"/>, and stay frozen
        /// for every retry. An unreadable state takes the AC-4 path.
        /// </summary>
        private void StartRefund(PurchaseInFlight purchase)
        {
            uint balance;
            uint version;
            bool readable;
            try
            {
                readable = _currencyState.TryGetState(purchase.CharId, out balance, out version);
            }
            catch (Exception exception)
            {
                // A throw here would otherwise leave the buy in the in-flight set until restart (Story 009 review).
                OnRefundFailed(purchase, "gold state read threw " + exception.GetType().Name);
                return;
            }

            if (!readable)
            {
                OnRefundFailed(purchase, "gold state unreadable");
                return;
            }

            ulong refunded = (ulong)balance + purchase.TotalCost;
            purchase.RefundBalance = refunded > CurrencySystem.GOLD_CAP ? CurrencySystem.GOLD_CAP : (uint)refunded;
            purchase.RefundVersion = unchecked(version + 1u);
            RefundTracked(purchase);
        }

        /// <summary>
        /// One <c>RefundPurchase</c> attempt with the frozen values. A synchronous throw is tracked as a faulted
        /// task, so it is handled as an unknown attempt on the next tick (D3).
        /// </summary>
        private void RefundTracked(PurchaseInFlight purchase)
        {
            purchase.RefundAttempts++;
            var cts = new CancellationTokenSource();
            Task<CharacterSaveResult> task;
            try
            {
                task = _persistence.RefundPurchase(purchase.PurchaseId, purchase.CharId, purchase.RefundBalance,
                    purchase.RefundVersion, cts.Token);
            }
            catch (Exception exception)
            {
                task = Task.FromException<CharacterSaveResult>(exception);
            }

            try
            {
                _completions.Track(task, cts, result => OnRefunded(purchase, cts, result));
            }
            catch (Exception exception)
            {
                cts.Dispose();
                OnWriteUntracked(purchase, "RefundPurchase", purchase.RefundAttempts, exception);
            }
        }

        /// <summary>
        /// Completion of <c>RefundPurchase</c>, on the tick: Success → <c>AddGold(CompensatingRefund)</c> and
        /// <see cref="RejectedInventoryFull"/>; definite failure → AC-4; unknown, or a <c>DatabaseError</c> after
        /// an unknown attempt (the earlier attempt may have committed) → retry (AC-3).
        /// </summary>
        private void OnRefunded(PurchaseInFlight purchase, CancellationTokenSource cts, TickTaskResult<CharacterSaveResult> result)
        {
            cts.Dispose();
            if (result.Status != TickTaskStatus.Completed || result.Value == CharacterSaveResult.OutcomeUnknown)
            {
                OnRefundUnknown(purchase, Describe(in result));
                return;
            }

            if (result.Value == CharacterSaveResult.DatabaseError && purchase.RefundAttempts > 1)
            {
                OnRefundUnknown(purchase, "result DatabaseError after an unknown attempt");
                return;
            }

            if (result.Value != CharacterSaveResult.Success)
            {
                OnRefundFailed(purchase, "result " + result.Value);
                return;
            }

            // Store first done (ADR-001 A2): now credit memory, once.
            EndInFlight(purchase);
            Compensate(purchase.CharId, purchase.RequestId, purchase.TotalCost, "BuyRefund");
            SendRejection(purchase.ClientId, in purchase.Ticket, RejectedInventoryFull.MessageTypeId, purchase.RequestId);
        }

        /// <summary>Unknown <c>RefundPurchase</c> outcome: no memory change; retry, then a critical log and the rejection.</summary>
        private void OnRefundUnknown(PurchaseInFlight purchase, string outcome)
        {
            if (purchase.RefundAttempts < PURCHASE_WRITE_ATTEMPTS)
            {
                Debug.LogWarning($"{LOG_PREFIX} BuyRefundRetry: charId={purchase.CharId} purchaseId={purchase.PurchaseId} " +
                    $"attempt={purchase.RefundAttempts} {outcome} - outcome unknown, retrying with the same arguments.");
                RefundTracked(purchase);
                return;
            }

            Debug.LogError($"{LOG_PREFIX} CRITICAL BuyRefundExhausted: charId={purchase.CharId} requestId={purchase.RequestId} " +
                $"purchaseId={purchase.PurchaseId} totalCost={purchase.TotalCost} attempts={purchase.RefundAttempts} " +
                $"last={outcome} - memory not credited; the record (if still outstanding) is refunded at the next reconnect. " +
                "RejectedInventoryFull sent.");
            EndInFlight(purchase);
            SendRejection(purchase.ClientId, in purchase.Ticket, RejectedInventoryFull.MessageTypeId, purchase.RequestId);
        }

        /// <summary>Definite refund failure (AC-4): no credit, the record stays for reconnect (Story 008).</summary>
        private void OnRefundFailed(PurchaseInFlight purchase, string outcome)
        {
            Debug.LogError($"{LOG_PREFIX} CRITICAL BuyRefundFailed: charId={purchase.CharId} requestId={purchase.RequestId} " +
                $"purchaseId={purchase.PurchaseId} totalCost={purchase.TotalCost} {outcome} - memory not credited, the " +
                "record stays for the next reconnect. RejectedInventoryFull sent.");
            EndInFlight(purchase);
            SendRejection(purchase.ClientId, in purchase.Ticket, RejectedInventoryFull.MessageTypeId, purchase.RequestId);
        }

        /// <summary>
        /// <c>Track</c> itself threw (a wiring or thread error) after the store call was made: the write may still
        /// commit and its result will never arrive. Memory is left as it is; a critical log and a cached
        /// <see cref="RejectedInventoryFull"/>.
        /// </summary>
        private void OnWriteUntracked(PurchaseInFlight purchase, string write, int attempt, Exception exception)
        {
            Debug.LogError($"{LOG_PREFIX} CRITICAL BuyPurchaseWriteUntracked: write={write} charId={purchase.CharId} " +
                $"requestId={purchase.RequestId} purchaseId={purchase.PurchaseId} totalCost={purchase.TotalCost} " +
                $"attempt={attempt} exception={exception} - the write may still commit; memory not changed. " +
                "RejectedInventoryFull sent.");
            EndInFlight(purchase);
            SendRejection(purchase.ClientId, in purchase.Ticket, RejectedInventoryFull.MessageTypeId, purchase.RequestId);
        }

        /// <summary>
        /// The in-memory <c>AddGold(totalCost, CompensatingRefund)</c>. A failure — a result or an exception — is
        /// logged as critical for manual remediation and not retried (AC-8); it never throws, so the caller always
        /// reaches its reply.
        /// </summary>
        private void Compensate(CharacterID charId, uint requestId, uint totalCost, string branch)
        {
            string failure;
            try
            {
                GoldMutationResult refunded = _currency.AddGold(charId, totalCost, GoldTransactionReason.CompensatingRefund);
                if (refunded.Success)
                {
                    return;
                }

                failure = "error=" + refunded.Error;
            }
            catch (Exception exception)
            {
                failure = "exception=" + exception;
            }

            Debug.LogError($"{LOG_PREFIX} CRITICAL BuyCompensationFailed: charId={charId} requestId={requestId} " +
                $"totalCost={totalCost} {failure} branch={branch} - the debit was not refunded in memory; " +
                "remediate by hand.");
        }

        private static string Describe<T>(in TickTaskResult<T> result)
        {
            return result.Status == TickTaskStatus.Completed
                ? "result " + result.Value
                : "status " + result.Status + " (" + result.Error + ")";
        }

        // ---- CompletePurchase ----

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
                EndInFlight(purchase);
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
            EndInFlight(purchase);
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

        /// <summary>
        /// One buy between its debit and its last store write. The request fields and the post-debit gold are
        /// fixed; the attempt counters, purchase id and frozen refund values change only on the tick thread.
        /// </summary>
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
            public readonly uint VersionAfter;

            public int BeginAttempts;
            public long PurchaseId;
            public int RefundAttempts;
            public uint RefundBalance;
            public uint RefundVersion;
            public bool InFlightEnded;

            public PurchaseInFlight(ShopRequestTicket ticket, uint clientId, CharacterID charId, uint requestId, uint itemId,
                int quantity, uint totalCost, uint balanceAfter, uint versionAfter)
            {
                Ticket = ticket;
                ClientId = clientId;
                CharId = charId;
                RequestId = requestId;
                ItemId = itemId;
                Quantity = quantity;
                TotalCost = totalCost;
                BalanceAfter = balanceAfter;
                VersionAfter = versionAfter;
            }
        }
    }
}
