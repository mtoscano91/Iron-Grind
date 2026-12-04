using System;
using System.Collections.Generic;
using IronGrind.CharacterStats;
using IronGrind.CombatUI;
using IronGrind.ItemDatabase;
using IronGrind.SkillSystem;
using UnityEngine;

namespace IronGrind.Client.Catalog
{
    /// <summary>
    /// What an action slot shows (Client State Mirror Story 005): the skill name from the <see cref="ClientSkillCatalog"/>
    /// and the potion tier label ("S" / "M" / "L") from the <see cref="PotionCatalog"/> order.
    /// </summary>
    /// <remarks>
    /// Icons return null: no skill icon data exists and item icon addresses are not loaded yet (Story 005 Out of Scope);
    /// the slot view shows its fallback. An unknown skill or item id returns null and logs one warning per id; a known
    /// item that is not a potion returns a null tier label without a warning. Main thread only.
    /// </remarks>
    public sealed class ClientActionSlotPresentationSource : IActionSlotPresentationSource, IDisposable
    {
        private const string LOG_PREFIX = "[ClientActionSlotPresentationSource]";

        private readonly ClientSkillCatalog _skills;
        private readonly IItemDatabase _items;
        private readonly PotionCatalog _potions = new PotionCatalog();
        private readonly HashSet<uint> _warnedItemIds = new HashSet<uint>();
        private bool _subscribed;

        /// <summary>Creates the source over the skill catalog and the item database.</summary>
        /// <exception cref="ArgumentNullException"><paramref name="skills"/> or <paramref name="items"/> is null.</exception>
        public ClientActionSlotPresentationSource(ClientSkillCatalog skills, IItemDatabase items)
        {
            _skills = skills ?? throw new ArgumentNullException(nameof(skills));
            _items = items ?? throw new ArgumentNullException(nameof(items));
            if (_items.IsReady)
            {
                _potions.Build(_items);
            }
            else
            {
                _items.OnDatabaseReady += OnDatabaseReady;
                _subscribed = true;
            }
        }

        /// <summary>Always null: no skill icon data exists yet.</summary>
        public Sprite GetSkillIcon(SkillID skillId) => null;

        /// <summary>The skill's display name; null (one warning per id) when unknown.</summary>
        public string GetSkillName(SkillID skillId) => _skills.GetDisplayName(skillId);

        /// <summary>Always null: item icon addresses are not loaded yet.</summary>
        public Sprite GetItemIcon(ItemID itemId) => null;

        /// <summary>
        /// "S" / "M" / "L" for a potion by its rank in its family; null for any other item. Unknown id → null and one
        /// warning per id.
        /// </summary>
        public string GetPotionTierLabel(ItemID itemId)
        {
            if (_potions.TryGetTierLabel(itemId, out string label))
            {
                return label;
            }

            // ItemID.Invalid (empty slot) is a sentinel, not an unknown id: no warning.
            if (itemId != ItemID.Invalid && _items.IsReady && !_items.TryGetItem(itemId, out _)
                && _warnedItemIds.Add(itemId.RawValue))
            {
                Debug.LogWarning($"{LOG_PREFIX} unknown item id {itemId.RawValue}; no tier label (logged once per id).");
            }

            return null;
        }

        /// <summary>Stops waiting for the item database (if it was not ready at construction).</summary>
        public void Dispose()
        {
            Unsubscribe();
        }

        private void OnDatabaseReady()
        {
            Unsubscribe();
            _potions.Build(_items);
        }

        private void Unsubscribe()
        {
            if (_subscribed)
            {
                _subscribed = false;
                _items.OnDatabaseReady -= OnDatabaseReady;
            }
        }
    }
}
