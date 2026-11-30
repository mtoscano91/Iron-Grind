using System;
using System.Collections.Generic;
using IronGrind.CharacterStats;
using IronGrind.ItemDatabase;
using IronGrind.Networking;

namespace IronGrind.CombatUI
{
    /// <summary>
    /// The client half of the Consumable Use System (Combat UI Story 005; consumable-use-system.md Rule 3 Steps 2 and 6b,
    /// Rules 11–13; Consumable Use epic D1). Keeps the two predicted per-effect-type cooldown timers, the
    /// <c>requestId</c> counter, the pending requests and the bag stock the action bar reads. The server stays
    /// authoritative: a rejection clears the prediction, a result sets the stock.
    /// </summary>
    /// <remarks>
    /// <para>Inputs are plain method calls so the Client State Mirror can wire the network messages later. Not thread-safe;
    /// call from the main thread. <see cref="Tick"/> and the message inputs allocate nothing after warm-up while at most
    /// 8 requests are pending; requests the server never answers stay pending until <see cref="OnZoneEntry"/>, and past 8
    /// the pending map grows (allocates) once.</para>
    /// <para>Request ids restart at 1 on zone entry (Consumable Use epic D3). A reply from before the entry cannot reach this
    /// session — a zone change or reconnect is a new connection — so an id reused after entry is not ambiguous in practice.</para>
    /// </remarks>
    public sealed class PotionClientCooldowns : ILocalPotionStateView
    {
        /// <summary>Number of potion effect types with a timer (RestoreHP, RestoreMP); see <see cref="TryGetEffectIndex"/>.</summary>
        internal const int EFFECT_TYPE_COUNT = 2;
        private const int PENDING_CAPACITY = 8;
        private const int STOCK_CAPACITY = 16;

        private readonly IItemDatabase _items;
        private readonly IUseItemRequestSender _sender;
        private readonly float[] _remaining = new float[EFFECT_TYPE_COUNT];
        private readonly float[] _durationAtUse = new float[EFFECT_TYPE_COUNT];
        private readonly uint[] _latestRequestId = new uint[EFFECT_TYPE_COUNT];   // 0 = none since zone entry
        private readonly Dictionary<uint, PendingUse> _pending = new Dictionary<uint, PendingUse>(PENDING_CAPACITY);
        private readonly Dictionary<ItemID, int> _stock = new Dictionary<ItemID, int>(STOCK_CAPACITY);
        private uint _nextRequestId = 1u;

        /// <summary>Creates the timers, all idle, with the request counter at 1.</summary>
        /// <param name="items">Source of <c>ConsumableData.CooldownSeconds</c> and <c>EffectType</c>.</param>
        /// <param name="sender">Sends the <c>UseItemRequest</c> on <see cref="PotionUseOutcome.Sent"/>.</param>
        /// <exception cref="ArgumentNullException">Either argument is null.</exception>
        public PotionClientCooldowns(IItemDatabase items, IUseItemRequestSender sender)
        {
            _items = items ?? throw new ArgumentNullException(nameof(items));
            _sender = sender ?? throw new ArgumentNullException(nameof(sender));
        }

        /// <summary>
        /// Uses one <paramref name="itemId"/> (Rule 3 Step 2). Invalid item → <see cref="PotionUseOutcome.InvalidItem"/>;
        /// the effect type's timer above 0 → <see cref="PotionUseOutcome.OnCooldown"/> (EC-1). Otherwise takes the next
        /// <c>requestId</c>, starts the timer and its duration-at-use at <c>CooldownSeconds</c>, records the request as
        /// pending and sends it. Stock is never changed here.
        /// </summary>
        public PotionUseOutcome TryUse(ItemID itemId)
        {
            if (!_items.TryGetItem(itemId, out ItemDefinition item) || item == null)
            {
                return PotionUseOutcome.InvalidItem;
            }

            ConsumableData consumable = item.ConsumableData;
            if (consumable == null)
            {
                return PotionUseOutcome.InvalidItem;
            }

            int index = IndexOf(consumable.EffectType);
            float cooldown = consumable.CooldownSeconds;
            if (index < 0 || !(cooldown > 0f) || float.IsInfinity(cooldown))
            {
                return PotionUseOutcome.InvalidItem;
            }

            if (_remaining[index] > 0f)
            {
                return PotionUseOutcome.OnCooldown;
            }

            uint requestId = _nextRequestId++;
            _remaining[index] = cooldown;
            _durationAtUse[index] = cooldown;
            _latestRequestId[index] = requestId;
            _pending[requestId] = new PendingUse(consumable.EffectType, itemId);
            _sender.SendUseItemRequest(requestId, itemId);
            return PotionUseOutcome.Sent;
        }

        /// <summary>
        /// Counts both timers down by <paramref name="deltaSeconds"/>; a timer that reaches <c>&lt;= 0</c> becomes 0 together
        /// with its duration-at-use. A negative, NaN or infinite delta is ignored.
        /// </summary>
        public void Tick(float deltaSeconds)
        {
            if (!(deltaSeconds >= 0f) || float.IsInfinity(deltaSeconds))
            {
                return;
            }

            for (int i = 0; i < EFFECT_TYPE_COUNT; i++)
            {
                if (_remaining[i] <= 0f)
                {
                    continue;
                }

                float next = _remaining[i] - deltaSeconds;
                if (next <= 0f)
                {
                    _remaining[i] = 0f;
                    _durationAtUse[i] = 0f;
                }
                else
                {
                    _remaining[i] = next;
                }
            }
        }

        /// <summary>
        /// <c>UseItemResult</c> (Rule 3 Step 6a): for a pending <paramref name="requestId"/> the timer is kept, the stock of
        /// <paramref name="itemId"/> becomes <paramref name="newInventoryQuantity"/> (also when already 0 — EC-15) and the
        /// request stops being pending. <c>newResourceValue</c> is not handled here. Unknown id → ignored, one warning.
        /// The server's <paramref name="itemId"/> is trusted even if it differs from the requested item, and the quantity is
        /// stored as sent (a negative value reads as out of stock in <see cref="ActionSlotStateModel"/>).
        /// </summary>
        public void OnResult(uint requestId, ItemID itemId, int newInventoryQuantity)
        {
            if (!_pending.Remove(requestId))
            {
                UnityEngine.Debug.LogWarning(
                    $"[PotionClientCooldowns] UseItemResult for unknown requestId {requestId} (item {itemId.RawValue}) ignored.");
                return;
            }

            _stock[itemId] = newInventoryQuantity;
        }

        /// <summary>
        /// <c>UseItemRejected</c> (Rule 3 Step 6b, EC-2): the pending <paramref name="requestId"/> stops being pending and,
        /// when it is the newest request of its effect type, that type's timer and duration-at-use become 0 whatever the
        /// <paramref name="reason"/>. A late rejection of an older request (its timer already ran out and a newer use of the
        /// same type is running) leaves the newer prediction alone. Unknown id → ignored, one warning.
        /// </summary>
        /// <param name="requestId">The rejected request.</param>
        /// <param name="reason">The server's reason (logged on the unknown-id path only).</param>
        /// <param name="itemId">The item the request used (Combat UI Story 006 names it in feedback); <see cref="ItemID.None"/> when unknown.</param>
        /// <returns>True when <paramref name="requestId"/> was pending.</returns>
        public bool OnRejected(uint requestId, UseItemRejectedReason reason, out ItemID itemId)
        {
            if (!_pending.Remove(requestId, out PendingUse use))
            {
                UnityEngine.Debug.LogWarning(
                    $"[PotionClientCooldowns] UseItemRejected ({reason}) for unknown requestId {requestId} ignored.");
                itemId = ItemID.None;
                return false;
            }

            itemId = use.ItemId;
            int index = IndexOf(use.EffectType);
            if (_latestRequestId[index] == requestId)
            {
                _remaining[index] = 0f;
                _durationAtUse[index] = 0f;
            }

            return true;
        }

        /// <summary>
        /// Zone entry, including a same-zone reconnect (Rule 13, EC-9; Consumable Use epic D3): both timers and durations
        /// become 0, pending requests are dropped and the next <c>requestId</c> is 1. Stock is kept.
        /// </summary>
        public void OnZoneEntry()
        {
            Array.Clear(_remaining, 0, EFFECT_TYPE_COUNT);
            Array.Clear(_durationAtUse, 0, EFFECT_TYPE_COUNT);
            Array.Clear(_latestRequestId, 0, EFFECT_TYPE_COUNT);
            _pending.Clear();
            _nextRequestId = 1u;
        }

        /// <summary>
        /// Sets the bag total of <paramref name="itemId"/> (Client State Mirror input for pickups and purchases, TD-118).
        /// Stored as given; a negative value reads as out of stock in <see cref="ActionSlotStateModel"/>.
        /// </summary>
        public void SetStock(ItemID itemId, int quantity)
        {
            _stock[itemId] = quantity;
        }

        /// <inheritdoc/>
        /// <remarks>An item never set reads 0.</remarks>
        public int GetStock(ItemID itemId) => _stock.TryGetValue(itemId, out int quantity) ? quantity : 0;

        /// <inheritdoc/>
        public float GetCooldownRemaining(EffectType effectType)
        {
            int index = IndexOf(effectType);
            return index < 0 ? 0f : _remaining[index];
        }

        /// <inheritdoc/>
        public float GetCooldownDurationAtUse(EffectType effectType)
        {
            int index = IndexOf(effectType);
            return index < 0 ? 0f : _durationAtUse[index];
        }

        private readonly struct PendingUse
        {
            public readonly EffectType EffectType;
            public readonly ItemID ItemId;

            public PendingUse(EffectType effectType, ItemID itemId)
            {
                EffectType = effectType;
                ItemId = itemId;
            }
        }

        /// <summary>
        /// Maps a potion effect type to its timer index (RestoreHP 0, RestoreMP 1). Shared with <see cref="ActionBarTapPipeline"/>
        /// so both stay in step when an effect type is added.
        /// </summary>
        internal static bool TryGetEffectIndex(EffectType effectType, out int index)
        {
            index = IndexOf(effectType);
            return index >= 0;
        }

        private static int IndexOf(EffectType effectType)
        {
            switch (effectType)
            {
                case EffectType.RestoreHP:
                    return 0;
                case EffectType.RestoreMP:
                    return 1;
                default:
                    return -1;
            }
        }
    }
}
