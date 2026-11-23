using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.InventorySystem;
using IronGrind.ItemDatabase;
using IronGrind.Networking;
using IronGrind.NpcInteraction;
using UnityEngine;

namespace IronGrind.ServerLogic.NpcShop
{
    /// <summary>
    /// Server-side NPC shop transactions (npc-shop.md CR-SHOP-7 to 9; TR-shop-004). Story 005 adds the
    /// sell path, <see cref="HandleSell"/>; buy (Stories 006–007) joins it here. Runs on the zone tick
    /// (ADR-014). A sell changes only the in-memory bag and gold, which <c>SaveSession</c> persists
    /// together; there is no store write and no <c>PendingSell</c> record (ADR-001, note 2026-11-19).
    /// </summary>
    /// <remarks>
    /// <para>Every request first goes through <see cref="ShopRequestCache.TryBegin"/> (Story 004):
    /// a repeat of a finished request gets its cached reply again, a request still running gets nothing,
    /// and a new request over the rate limit gets <see cref="RejectedRateLimited"/> (not cached). Every
    /// reply to a new request — <see cref="SellResult"/> or a <c>Rejected*</c> message — is stored with
    /// <see cref="ShopRequestCache.Complete"/> before it is sent. Server faults (inventory or currency
    /// refusing a sell the checks allowed, or any exception) leave no reply and
    /// <see cref="ShopRequestCache.Abandon"/> the entry so a retry runs again; an exception is rethrown
    /// for the dispatcher to log.</para>
    /// <para>All replies are cap-exempt: each one releases the client's pending transaction (CR-NET-7.7).
    /// Reply bodies are written to stack buffers; a request allocates nothing outside the error logs.</para>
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

        private const ushort NO_REJECTION = 0;
        private const string LOG_PREFIX = "[NpcShopService]";

        private readonly INpcInteractionSessions _sessions;
        private readonly IInventoryService _inventory;
        private readonly IItemDatabase _items;
        private readonly ICurrencyService _currency;
        private readonly ShopRequestCache _cache;
        private readonly IClientMessageOutbox _outbox;
        private readonly HashSet<CharacterID> _unknownItemWarned = new HashSet<CharacterID>();

        /// <summary>Creates the service over its seams.</summary>
        /// <param name="sessions">Open NPC sessions (check a).</param>
        /// <param name="inventory">The bag: slot reads, lock reads and <c>SellItem</c>.</param>
        /// <param name="items">Item definitions, for <c>SellPriceGold</c>.</param>
        /// <param name="currency">Gold: <c>AddGold(…, ItemSell)</c>.</param>
        /// <param name="cache">The request dedup and rate-limit cache (Story 004).</param>
        /// <param name="outbox">Outbound client messages.</param>
        /// <exception cref="ArgumentNullException">Any argument is null.</exception>
        public NpcShopService(INpcInteractionSessions sessions, IInventoryService inventory, IItemDatabase items,
            ICurrencyService currency, ShopRequestCache cache, IClientMessageOutbox outbox)
        {
            _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
            _inventory = inventory ?? throw new ArgumentNullException(nameof(inventory));
            _items = items ?? throw new ArgumentNullException(nameof(items));
            _currency = currency ?? throw new ArgumentNullException(nameof(currency));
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
                || !TryBeginRequest(in context, request.RequestId, out ShopRequestTicket ticket))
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
        /// Forgets the character's "unknown item already logged" flag (the one per-character state this
        /// service keeps). Composition calls it on session end (Story 009). No effect for an unknown character.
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
            Debug.LogWarning($"{LOG_PREFIX} InboundMessageMalformed: clientId={context.ClientId} " +
                $"charId={context.CharacterId} messageType=0x{SellRequest.MessageTypeId:X4} - body length {body.Length}, " +
                $"expected {SellRequest.BodySize}.");
            return false;
        }

        /// <summary>Runs the cache step; returns true only for a new request the caller must handle.</summary>
        private bool TryBeginRequest(in InboundRequestContext context, uint requestId, out ShopRequestTicket ticket)
        {
            ShopRequestBeginResult begin = _cache.TryBegin(context.CharacterId, SellRequest.MessageTypeId, requestId,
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
    }
}
