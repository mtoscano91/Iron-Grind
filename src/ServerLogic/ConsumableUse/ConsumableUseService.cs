using System;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.InventorySystem;
using IronGrind.ItemDatabase;
using IronGrind.Networking;
using IronGrind.ServerLogic.DeathAndRespawn;
using IronGrind.ServerLogic.NpcShop;
using UnityEngine;

namespace IronGrind.ServerLogic.ConsumableUse
{
    /// <summary>
    /// Server-side <c>UseItemRequest</c> handler (consumable-use-system.md Rule 3 Steps 3-6, Rule 6, F-CUS-1/2,
    /// EC-6/7/8/11/14; TR-cus-001, TR-cus-002, TR-cus-004, TR-cus-006; Consumable Use Stories 003-004). Runs on the
    /// zone tick (ADR-014), one request at a time per character, so the checks, the consume, the regen and the
    /// cooldown start form one step.
    /// </summary>
    /// <remarks>
    /// <para>Every request first goes through the request cache (a second <see cref="ShopRequestCache"/> instance,
    /// keyed <c>(charId, UseItemRequest type, requestId)</c>): a repeat gets the cached reply again, a request still
    /// running gets nothing, a new request over the rate limit gets <c>RejectedRateLimited</c> (not cached). Every
    /// reply to a new request, result or rejection, is cached with <see cref="ShopRequestCache.Complete"/> before it
    /// is sent.</para>
    /// <para>Check order for a new request (GDD Step 4, EC-8): not dead, quantity is 1, item held, the record has a
    /// RestoreHP / RestoreMP effect (the cooldown check needs the type), cooldown not active, then the rest of the
    /// record (magnitude &gt; 0 and finite, cooldown finite and &gt;= 0), then (e) the effective Max HP / Max MP for the
    /// effect is above 0 (else <c>RejectedInvalidTarget</c>). On success: <c>ConsumeItem(1)</c>, then
    /// <c>ApplyRegen</c> / <c>ApplyManaRegen</c> with the record's magnitude, then the cooldown starts with the
    /// record's duration. An exception after the checks caches a <c>ServerError</c> reply (the consume may have
    /// applied, so a repeat must not run again) and is rethrown. The bag sync for a changed slot comes from the
    /// inventory's own <c>OnInventoryChanged</c>; this class sends no slot update.</para>
    /// <para>Replies are built into one reused buffer: no per-request heap allocation on the success,
    /// cooldown-reject and dedup-hit paths, nor on any other rejection path (Story 004).</para>
    /// </remarks>
    public sealed class ConsumableUseService : IConsumableSessionState
    {
        private const string LOG_PREFIX = "[ConsumableUseService]";

        private readonly IInventoryService _inventory;
        private readonly IConsumableStats _stats;
        private readonly IItemDatabase _items;
        private readonly IPlayerDeathStateReader _death;
        private readonly ConsumableCooldowns _cooldowns;
        private readonly ShopRequestCache _cache;
        private readonly IClientMessageOutbox _outbox;
        private readonly byte[] _reply = new byte[UseItemResult.BodySize];

        /// <summary>Creates the handler over its seams.</summary>
        /// <param name="inventory">The bag: <c>HasItem</c>, <c>ConsumeItem</c>, slot reads.</param>
        /// <param name="stats">Resource restore writes and current-value reads.</param>
        /// <param name="items">Item records (effect type, magnitude, cooldown), read at use time.</param>
        /// <param name="death">Dead / respawning check.</param>
        /// <param name="cooldowns">Per-type HP / MP cooldowns.</param>
        /// <param name="cache">A request cache instance used only by Consumable Use.</param>
        /// <param name="outbox">Outbound client messages.</param>
        /// <exception cref="ArgumentNullException">Any argument is null.</exception>
        public ConsumableUseService(IInventoryService inventory, IConsumableStats stats, IItemDatabase items,
            IPlayerDeathStateReader death, ConsumableCooldowns cooldowns, ShopRequestCache cache,
            IClientMessageOutbox outbox)
        {
            _inventory = inventory ?? throw new ArgumentNullException(nameof(inventory));
            _stats = stats ?? throw new ArgumentNullException(nameof(stats));
            _items = items ?? throw new ArgumentNullException(nameof(items));
            _death = death ?? throw new ArgumentNullException(nameof(death));
            _cooldowns = cooldowns ?? throw new ArgumentNullException(nameof(cooldowns));
            _cache = cache ?? throw new ArgumentNullException(nameof(cache));
            _outbox = outbox ?? throw new ArgumentNullException(nameof(outbox));
        }

        /// <summary>
        /// Handles <see cref="UseItemRequest"/>. A malformed body logs one warning and gets no reply. Otherwise the
        /// request is answered with a <see cref="UseItemResult"/> or a <see cref="UseItemRejected"/>, or (a repeat of
        /// a request still running) with nothing. An exception during the checks abandons the cache entry (a repeat
        /// runs again); an exception once the consume has started caches and sends <c>ServerError</c> (a repeat
        /// replays it). Either way the exception is rethrown.
        /// </summary>
        /// <param name="context">The request context.</param>
        /// <param name="body">The 9-byte <see cref="UseItemRequest"/> body.</param>
        public void HandleUseItem(in InboundRequestContext context, ReadOnlySpan<byte> body)
        {
            if (!UseItemRequest.TryRead(body, out UseItemRequest request))
            {
                Debug.LogWarning($"{LOG_PREFIX} InboundMessageMalformed: clientId={context.ClientId} " +
                    $"charId={context.CharacterId} messageType=0x{UseItemRequest.MessageTypeId:X4} - body length " +
                    $"{body.Length}, expected {UseItemRequest.BodySize}.");
                return;
            }

            ShopRequestBeginResult begin = _cache.TryBegin(context.CharacterId, UseItemRequest.MessageTypeId,
                request.RequestId, out ShopRequestTicket ticket, out ShopCachedReply cached);
            switch (begin)
            {
                case ShopRequestBeginResult.New:
                    break;
                case ShopRequestBeginResult.Hit:
                    _outbox.Enqueue(context.ClientId, cached.MessageType, cached.Body, true);
                    return;
                case ShopRequestBeginResult.RateLimited:
                    WriteRejection(request.RequestId, UseItemRejectedReason.RejectedRateLimited);
                    _outbox.Enqueue(context.ClientId, UseItemRejected.MessageTypeId,
                        new ReadOnlySpan<byte>(_reply, 0, UseItemRejected.BodySize), true);
                    return;
                default: // InFlight: the original request will answer.
                    return;
            }

            try
            {
                Execute(in context, in ticket, in request);
            }
            catch
            {
                _cache.Abandon(in ticket);
                throw;
            }
        }

        /// <summary>
        /// Forwards session end to the request cache and the cooldowns (called by <see cref="ConsumableSessionListener"/> on slot release).
        /// No effect for an unknown character. Zone-entry clearing is <see cref="NotifySessionStarted"/>.
        /// </summary>
        /// <param name="charId">The character whose session ended.</param>
        public void NotifySessionEnded(CharacterID charId)
        {
            _cache.NotifySessionEnded(charId);
            _cooldowns.NotifySessionEnded(charId);
        }

        /// <summary>
        /// Zone entry, same-zone reconnect or revert to ghost (Rule 5.13, EC-9; Story 005): resets the character's HP and
        /// MP cooldowns to 0 and clears its UseItem dedup entries, so a restarted client counter cannot hit a cached
        /// result from before the disconnect. No effect for an unknown character.
        /// </summary>
        /// <param name="charId">The character whose session (re)started.</param>
        public void NotifySessionStarted(CharacterID charId)
        {
            _cooldowns.ResetCharacter(charId);
            _cache.ClearCharacter(charId);
        }

        private void Execute(in InboundRequestContext context, in ShopRequestTicket ticket, in UseItemRequest request)
        {
            CharacterID charId = context.CharacterId;
            var itemId = new ItemID(request.ItemId);

            // GDD Step 4 / EC-8: the dead check runs first, before any other validation.
            if (_death.IsDead(context.SenderEntityId))
            {
                Reject(context.ClientId, in ticket, request.RequestId, UseItemRejectedReason.CharacterDead);
                return;
            }

            if (request.Quantity != 1)
            {
                Reject(context.ClientId, in ticket, request.RequestId, UseItemRejectedReason.ServerError);
                return;
            }

            // Step 4(b).
            if (!_inventory.HasItem(charId, itemId))
            {
                Reject(context.ClientId, in ticket, request.RequestId, UseItemRejectedReason.RejectedNoItem);
                return;
            }

            // Step 4(c) needs the effect type, so only a record with no usable type is rejected before it.
            ItemDefinition definition = _items.GetItem(itemId);
            ConsumableData data = definition == null ? null : definition.ConsumableData; // Unity null check
            if (data == null || (data.EffectType != EffectType.RestoreHP && data.EffectType != EffectType.RestoreMP))
            {
                Reject(context.ClientId, in ticket, request.RequestId, UseItemRejectedReason.RejectedInvalidItem);
                return;
            }

            EffectType effect = data.EffectType;
            if (_cooldowns.IsActive(charId, effect))
            {
                Reject(context.ClientId, in ticket, request.RequestId, UseItemRejectedReason.RejectedOnCooldown);
                return;
            }

            // Step 4(d), the rest: magnitude > 0 and finite; cooldown finite and >= 0 (checked here so that bad data
            // is rejected before anything is consumed, not thrown by ConsumableCooldowns.Start after the consume).
            if (!IsUsableRecord(data))
            {
                Reject(context.ClientId, in ticket, request.RequestId, UseItemRejectedReason.RejectedInvalidItem);
                return;
            }

            // Step 4(e): no pool to restore (Max HP / Max MP not above 0; NaN fails the comparison too). An exception
            // from the stats read takes the Abandon + rethrow path in HandleUseItem (nothing consumed, no reply).
            float max = effect == EffectType.RestoreHP
                ? _stats.GetMaxHP(context.SenderEntityId)
                : _stats.GetMaxMP(context.SenderEntityId);
            if (!(max > 0f))
            {
                Reject(context.ClientId, in ticket, request.RequestId, UseItemRejectedReason.RejectedInvalidTarget);
                return;
            }

            int resourceValue;
            int quantity;
            try
            {
                ConsumeItemResult consumed = _inventory.ConsumeItem(charId, itemId, 1);
                if (!consumed.Success)
                {
                    RejectConsumeFailure(context.ClientId, in ticket, in request, consumed.Reason);
                    return;
                }

                float resource;
                if (effect == EffectType.RestoreHP)
                {
                    _stats.ApplyRegen(context.SenderEntityId, data.EffectMagnitude);
                    resource = _stats.GetCurrentHP(context.SenderEntityId);
                }
                else
                {
                    _stats.ApplyManaRegen(context.SenderEntityId, data.EffectMagnitude);
                    resource = _stats.GetCurrentMP(context.SenderEntityId);
                }

                _cooldowns.Start(charId, effect, data.CooldownSeconds);
                resourceValue = Mathf.FloorToInt(resource);
                quantity = CountItem(charId, itemId);
            }
            catch (Exception exception)
            {
                // The consume may already have applied: cache a ServerError so a repeat of this requestId replays
                // it and never consumes a second unit. Rethrown for the dispatcher (the outer Abandon is then a no-op).
                Debug.LogError($"{LOG_PREFIX} UseItemFailedDuringExecution: charId={charId} " +
                    $"requestId={request.RequestId} itemId={request.ItemId} - {exception}");
                Reject(context.ClientId, in ticket, request.RequestId, UseItemRejectedReason.ServerError);
                throw;
            }

            new UseItemResult(request.RequestId, request.ItemId, resourceValue, quantity).Write(_reply);
            Reply(context.ClientId, in ticket, UseItemResult.MessageTypeId, UseItemResult.BodySize);
        }

        /// <summary>Step 4(d) data checks beyond the effect type (NaN fails every comparison, so it is rejected).</summary>
        private static bool IsUsableRecord(ConsumableData data)
        {
            return data.EffectMagnitude > 0f && !float.IsInfinity(data.EffectMagnitude)
                && data.CooldownSeconds >= 0f && !float.IsInfinity(data.CooldownSeconds);
        }

        /// <summary>
        /// A consume that did not apply changed nothing. Too few unlocked units (every stack locked, GDD Rule 5.12
        /// of the inventory) is <c>RejectedNoItem</c>; any other reason is a server bug: logged, <c>ServerError</c>.
        /// </summary>
        private void RejectConsumeFailure(uint clientId, in ShopRequestTicket ticket, in UseItemRequest request,
            ConsumeItemFailReason reason)
        {
            if (reason == ConsumeItemFailReason.InsufficientQuantity)
            {
                Reject(clientId, in ticket, request.RequestId, UseItemRejectedReason.RejectedNoItem);
                return;
            }

            Debug.LogError($"{LOG_PREFIX} UseItemConsumeFailedAfterChecks: charId={ticket.CharacterId} " +
                $"requestId={request.RequestId} " +
                $"itemId={request.ItemId} reason={reason}.");
            Reject(clientId, in ticket, request.RequestId, UseItemRejectedReason.ServerError);
        }

        /// <summary>Total units of the item across every bag slot (there is no count API on the inventory).</summary>
        private int CountItem(CharacterID charId, ItemID itemId)
        {
            int total = 0;
            for (int i = 0; i < InventoryConstants.INVENTORY_SLOT_COUNT; i++)
            {
                InventorySlot slot = _inventory.GetSlot(charId, i);
                if (slot.ItemId == itemId)
                {
                    total += slot.Quantity;
                }
            }

            return total;
        }

        private void WriteRejection(uint requestId, UseItemRejectedReason reason)
        {
            new UseItemRejected(requestId, reason).Write(_reply);
        }

        private void Reject(uint clientId, in ShopRequestTicket ticket, uint requestId, UseItemRejectedReason reason)
        {
            WriteRejection(requestId, reason);
            Reply(clientId, in ticket, UseItemRejected.MessageTypeId, UseItemRejected.BodySize);
        }

        private void Reply(uint clientId, in ShopRequestTicket ticket, ushort messageType, int length)
        {
            var body = new ReadOnlySpan<byte>(_reply, 0, length);
            _cache.Complete(in ticket, messageType, body);
            _outbox.Enqueue(clientId, messageType, body, true);
        }
    }
}
