using System;
using System.Collections.Generic;
using IronGrind.CharacterStats;
using IronGrind.Client.Session;
using IronGrind.CombatUI;
using IronGrind.InventorySystem;
using IronGrind.ItemDatabase;
using IronGrind.Networking;
using UnityEngine;

namespace IronGrind.Client.Mirrors
{
    /// <summary>
    /// The local player's bag as the action bar needs it, and the message inputs of <see cref="PotionClientCooldowns"/>
    /// (Client State Mirror Story 008; consumable-use-system.md Rules 3 and 5, EC-15; TR-cui-010, TD-118).
    /// <see cref="InventoryFullSync"/> replaces the bag and sets every potion's stock to its bag total;
    /// <see cref="InventorySlotUpdate"/> replaces the listed slots and sets the stock of each potion whose bag total
    /// changed (<see cref="PotionClientCooldowns.SetStock"/>). A <see cref="UseItemResult"/> may set the stock before its
    /// slot update; an unrelated slot update in between leaves it alone, so either order ends on the same stock.
    /// <see cref="UseItemResult"/> goes to <see cref="PotionClientCooldowns.OnResult"/> and its resource value to
    /// <see cref="ClientResourceMirror.ApplyItemRestore"/>; <see cref="UseItemRejected"/> is raised as
    /// <see cref="LocalUseItemRejected"/> for the tap pipeline, which clears the prediction itself.
    /// </summary>
    /// <remarks>
    /// <para>The mirror does not register itself: composition (story 012) wires the handlers, the zone exit listener and
    /// the event. It never calls <see cref="PotionClientCooldowns.OnRejected"/> — <c>ActionBarTapPipeline.OnUseItemRejected</c>
    /// does, once, and names the item in the feedback.</para>
    /// <para>The potion list is read when a message arrives, so it may be a catalog's list that is filled after
    /// construction (<c>PotionCatalog.Ordered</c>). Only potions on it reach <see cref="PotionClientCooldowns.SetStock"/>.</para>
    /// <para>A slot with <see cref="ItemID.None"/> or a quantity ≤ 0 is empty. An entry whose slot index is outside the bag
    /// is skipped (one warning). A body a decoder rejects is ignored, one mirror warning per message type
    /// (<c>InventoryFullSyncCodec</c> also logs a wrong count byte itself, each time). Handlers allocate nothing after
    /// warm-up. Main thread only.</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// var bag = new ClientInventoryPotionMirror(potions, potionCatalog.Ordered, itemDatabase, resources);
    /// dispatcher.Register(InventoryFullSync.MessageTypeId, bag.OnInventoryFullSync);
    /// dispatcher.Register(InventorySlotUpdate.MessageTypeId, bag.OnInventorySlotUpdate);
    /// dispatcher.Register(UseItemResult.MessageTypeId, bag.OnUseItemResult);
    /// dispatcher.Register(UseItemRejected.MessageTypeId, bag.OnUseItemRejected);
    /// dispatcher.AddZoneExitListener(bag);
    /// bag.LocalUseItemRejected += skillBarPresenter.OnUseItemRejected;
    /// </code>
    /// </example>
    public sealed class ClientInventoryPotionMirror : IClientZoneExitListener
    {
        private const string LOG_PREFIX = "[ClientInventoryPotionMirror]";
        private const int SLOT_COUNT = InventoryConstants.INVENTORY_SLOT_COUNT;
        private const int STOCK_CAPACITY = 16;

        private readonly PotionClientCooldowns _potions;
        private readonly IReadOnlyList<ItemID> _potionItems;
        private readonly IItemDatabase _items;
        private readonly ClientResourceMirror _resources;

        private readonly ItemID[] _slotItems = new ItemID[SLOT_COUNT];
        private readonly int[] _slotQuantities = new int[SLOT_COUNT];
        private readonly InventorySlotEntry[] _entries = new InventorySlotEntry[SLOT_COUNT];

        // The bag total of each potion after the last bag message (not the stock: a UseItemResult may set the stock
        // ahead of the slot update, and an unrelated slot update must not push the old total back). Missing = 0.
        private readonly Dictionary<ItemID, int> _lastBagTotal = new Dictionary<ItemID, int>(STOCK_CAPACITY);

        private bool _warnedMalformedFullSync;
        private bool _warnedMalformedSlotUpdate;
        private bool _warnedMalformedResult;
        private bool _warnedMalformedRejected;
        private bool _warnedSlotIndex;
        private bool _warnedNoRestore;

        /// <summary>Creates the mirror with an empty bag.</summary>
        /// <param name="potions">The potion timers and stock the action bar reads.</param>
        /// <param name="potionItems">The potion items (<c>PotionCatalog.Ordered</c>); read live, may fill later.</param>
        /// <param name="items">Source of the used item's <c>ConsumableData.EffectType</c>.</param>
        /// <param name="resources">Receives the resource value of a <see cref="UseItemResult"/>.</param>
        /// <exception cref="ArgumentNullException">Any argument is null.</exception>
        public ClientInventoryPotionMirror(PotionClientCooldowns potions, IReadOnlyList<ItemID> potionItems,
            IItemDatabase items, ClientResourceMirror resources)
        {
            _potions = potions ?? throw new ArgumentNullException(nameof(potions));
            _potionItems = potionItems ?? throw new ArgumentNullException(nameof(potionItems));
            _items = items ?? throw new ArgumentNullException(nameof(items));
            _resources = resources ?? throw new ArgumentNullException(nameof(resources));
        }

        /// <summary>
        /// Raised for each well-formed <see cref="UseItemRejected"/>: request id and reason, the shape of
        /// <c>SkillBarPresenter.OnUseItemRejected</c>.
        /// </summary>
        public event Action<uint, UseItemRejectedReason> LocalUseItemRejected;

        /// <summary>The bag total of <paramref name="itemId"/> across all slots (0 for <see cref="ItemID.None"/>).</summary>
        public int GetBagTotal(ItemID itemId)
        {
            if (itemId == ItemID.None)
            {
                return 0;
            }

            int total = 0;
            for (int i = 0; i < SLOT_COUNT; i++)
            {
                if (_slotItems[i] == itemId)
                {
                    total += _slotQuantities[i];
                }
            }

            return total;
        }

        /// <summary>Handler for <see cref="InventoryFullSync.MessageTypeId"/>: replaces the whole bag.</summary>
        /// <param name="serverTick">The envelope's server tick (unused).</param>
        /// <param name="body">The message body.</param>
        public void OnInventoryFullSync(uint serverTick, ReadOnlySpan<byte> body)
        {
            if (!InventoryFullSyncCodec.TryReadBody(body, _entries))
            {
                WarnOnce(ref _warnedMalformedFullSync, "InventoryFullSync", body.Length);
                return;
            }

            Array.Clear(_slotItems, 0, SLOT_COUNT);
            Array.Clear(_slotQuantities, 0, SLOT_COUNT);
            ApplyEntries(SLOT_COUNT);
            PushStock(force: true);
        }

        /// <summary>Handler for <see cref="InventorySlotUpdate.MessageTypeId"/>: replaces the listed slots.</summary>
        /// <param name="serverTick">The envelope's server tick (unused).</param>
        /// <param name="body">The message body.</param>
        public void OnInventorySlotUpdate(uint serverTick, ReadOnlySpan<byte> body)
        {
            if (!InventorySlotUpdateCodec.TryReadBody(body, _entries, out int count))
            {
                WarnOnce(ref _warnedMalformedSlotUpdate, "InventorySlotUpdate", body.Length);
                return;
            }

            ApplyEntries(count);
            PushStock(force: false);
        }

        /// <summary>
        /// Handler for <see cref="UseItemResult.MessageTypeId"/>: <see cref="PotionClientCooldowns.OnResult"/>, then the
        /// resource value by the item's effect type — also for a request id the timers do not know (the value is
        /// server-authoritative). An item that is unknown or has no HP / MP restore effect changes no resource (one warning).
        /// </summary>
        /// <param name="serverTick">The envelope's server tick (unused).</param>
        /// <param name="body">The 16-byte message body.</param>
        public void OnUseItemResult(uint serverTick, ReadOnlySpan<byte> body)
        {
            if (!UseItemResult.TryRead(body, out UseItemResult message))
            {
                WarnOnce(ref _warnedMalformedResult, "UseItemResult", body.Length);
                return;
            }

            var itemId = new ItemID(message.ItemId);
            _potions.OnResult(message.RequestId, itemId, message.NewInventoryQuantity);

            bool applied = _items.TryGetItem(itemId, out ItemDefinition item) && item != null && item.ConsumableData != null
                && _resources.ApplyItemRestore(item.ConsumableData.EffectType, message.NewResourceValue);
            if (!applied && !_warnedNoRestore)
            {
                _warnedNoRestore = true;
                Debug.LogWarning($"{LOG_PREFIX} UseItemResult item {message.ItemId} is unknown or has no HP / MP restore effect; "
                    + "resource not changed (logged once).");
            }
        }

        /// <summary>Handler for <see cref="UseItemRejected.MessageTypeId"/>: raises <see cref="LocalUseItemRejected"/>.</summary>
        /// <param name="serverTick">The envelope's server tick (unused).</param>
        /// <param name="body">The 5-byte message body.</param>
        public void OnUseItemRejected(uint serverTick, ReadOnlySpan<byte> body)
        {
            if (!UseItemRejected.TryRead(body, out UseItemRejected message))
            {
                WarnOnce(ref _warnedMalformedRejected, "UseItemRejected", body.Length);
                return;
            }

            LocalUseItemRejected?.Invoke(message.RequestId, message.Reason);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Clears the bag, sets every potion's stock to 0 and calls <see cref="PotionClientCooldowns.OnZoneEntry"/>
        /// (timers and pending requests reset; every entry and reconnect follows an exit). Stock reads 0 until the next
        /// <see cref="InventoryFullSync"/>.
        /// </remarks>
        public void OnZoneExit()
        {
            Array.Clear(_slotItems, 0, SLOT_COUNT);
            Array.Clear(_slotQuantities, 0, SLOT_COUNT);
            _lastBagTotal.Clear();
            for (int i = 0; i < _potionItems.Count; i++)
            {
                _potions.SetStock(_potionItems[i], 0);
            }

            _potions.OnZoneEntry();
        }

        private void ApplyEntries(int count)
        {
            for (int i = 0; i < count; i++)
            {
                InventorySlotEntry entry = _entries[i];
                if (entry.SlotIndex >= SLOT_COUNT)
                {
                    if (!_warnedSlotIndex)
                    {
                        _warnedSlotIndex = true;
                        Debug.LogWarning($"{LOG_PREFIX} slot index {entry.SlotIndex} is outside the bag "
                            + $"(0–{SLOT_COUNT - 1}); entry skipped (logged once).");
                    }

                    continue;
                }

                bool empty = entry.ItemId == ItemID.None || entry.Quantity <= 0;
                _slotItems[entry.SlotIndex] = empty ? ItemID.None : entry.ItemId;
                _slotQuantities[entry.SlotIndex] = empty ? 0 : entry.Quantity;
            }
        }

        // A full sync is a complete snapshot, so it sets every potion (force); a slot update sets only the potions whose
        // bag total changed since the last bag message.
        private void PushStock(bool force)
        {
            for (int i = 0; i < _potionItems.Count; i++)
            {
                ItemID potion = _potionItems[i];
                int total = GetBagTotal(potion);
                int last = _lastBagTotal.TryGetValue(potion, out int value) ? value : 0;
                if (force || total != last)
                {
                    _potions.SetStock(potion, total);
                    _lastBagTotal[potion] = total;
                }
            }
        }

        private static void WarnOnce(ref bool warned, string messageName, int length)
        {
            if (warned)
            {
                return;
            }

            warned = true;
            Debug.LogWarning($"{LOG_PREFIX} ignoring a malformed {messageName} body ({length} bytes); logged once.");
        }
    }
}
