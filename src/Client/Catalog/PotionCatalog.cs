using System.Collections.Generic;
using IronGrind.CharacterStats;
using IronGrind.ItemDatabase;
using UnityEngine;

namespace IronGrind.Client.Catalog
{
    /// <summary>
    /// The potion order and tier labels (Client State Mirror Story 005; combat-ui.md CR-CUI-12, action-bar.md AC-AB-10):
    /// every <see cref="ItemCategory.Consumable"/> item whose effect is <see cref="EffectType.RestoreHP"/> or
    /// <see cref="EffectType.RestoreMP"/>, HP before MP, then by <c>EffectMagnitude</c> ascending (Small → Medium → Large;
    /// the item data has no tier field). The tier label is the rank within the family: "S", "M", "L".
    /// </summary>
    /// <remarks>Built once from a ready item database. Main thread only.</remarks>
    internal sealed class PotionCatalog
    {
        private const string LOG_PREFIX = "[PotionCatalog]";

        /// <summary>Tier labels by rank within a family (CR-CUI-12 tier chip).</summary>
        private static readonly string[] TierLabels = { "S", "M", "L" };

        private readonly List<ItemID> _ordered = new List<ItemID>();
        private readonly Dictionary<uint, string> _labels = new Dictionary<uint, string>();

        /// <summary>The potion items in display order. Empty until <see cref="Build"/> ran.</summary>
        public IReadOnlyList<ItemID> Ordered => _ordered;

        /// <summary>True once <see cref="Build"/> ran.</summary>
        public bool IsBuilt { get; private set; }

        /// <summary>The tier label of a potion item; false for any other item or before <see cref="Build"/>.</summary>
        public bool TryGetTierLabel(ItemID itemId, out string label) => _labels.TryGetValue(itemId.RawValue, out label);

        /// <summary>Builds the order and labels from <paramref name="items"/>, which must be ready. Runs once.</summary>
        public void Build(IItemDatabase items)
        {
            if (IsBuilt)
            {
                return;
            }

            IsBuilt = true;
            var potions = new List<ItemDefinition>();
            IReadOnlyList<ItemDefinition> consumables = items.GetItemsByCategory(ItemCategory.Consumable);
            for (int i = 0; i < consumables.Count; i++)
            {
                ItemDefinition item = consumables[i];
                if (item == null || item.ConsumableData == null)
                {
                    continue;
                }

                EffectType effect = item.ConsumableData.EffectType;
                if (effect == EffectType.RestoreHP || effect == EffectType.RestoreMP)
                {
                    potions.Add(item);
                }
            }

            potions.Sort(Compare);
            int rank = 0;
            for (int i = 0; i < potions.Count; i++)
            {
                ItemDefinition item = potions[i];
                if (i > 0 && potions[i - 1].ConsumableData.EffectType != item.ConsumableData.EffectType)
                {
                    rank = 0;
                }

                _ordered.Add(item.ItemId);
                if (rank < TierLabels.Length)
                {
                    _labels[item.ItemId.RawValue] = TierLabels[rank];
                }
                else
                {
                    Debug.LogWarning($"{LOG_PREFIX} potion {item.ItemId.RawValue} is tier {rank + 1} of its family; "
                        + "only S / M / L have a label.");
                }

                rank++;
            }
        }

        // HP before MP, then smaller magnitude first; equal magnitudes fall back to the id so the order is stable.
        private static int Compare(ItemDefinition a, ItemDefinition b)
        {
            int byEffect = FamilyOrder(a.ConsumableData.EffectType).CompareTo(FamilyOrder(b.ConsumableData.EffectType));
            if (byEffect != 0)
            {
                return byEffect;
            }

            int byMagnitude = a.ConsumableData.EffectMagnitude.CompareTo(b.ConsumableData.EffectMagnitude);
            return byMagnitude != 0 ? byMagnitude : a.ItemId.RawValue.CompareTo(b.ItemId.RawValue);
        }

        // HP before MP (CR-CUI-12), stated here so it does not depend on the enum's numeric order.
        private static int FamilyOrder(EffectType effect) => effect == EffectType.RestoreHP ? 0 : 1;
    }
}
