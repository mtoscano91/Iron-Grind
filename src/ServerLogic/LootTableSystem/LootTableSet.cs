using System;
using System.Collections.Generic;
using IronGrind.CharacterStats;
using UnityEngine;

namespace IronGrind.LootTableSystem
{
    /// <summary>One authored drop row: an item and its chance per kill.</summary>
    /// <remarks>Public fields on purpose: they are the YAML keys of the asset.</remarks>
    [Serializable]
    public sealed class LootTableSetDrop
    {
        /// <summary>Raw <see cref="ItemID"/> value.</summary>
        public uint ItemId;

        /// <summary>Chance per kill in [0, 1]. For gear this is the chance of this piece, not of the whole tier.</summary>
        public float DropChance;
    }

    /// <summary>The authored loot table of one mob type.</summary>
    /// <remarks>Public fields on purpose: they are the YAML keys of the asset.</remarks>
    [Serializable]
    public sealed class LootTableSetEntry
    {
        /// <summary>Raw <see cref="MobTypeID"/> value; 0 is invalid.</summary>
        public uint MobTypeId;

        /// <summary>Lowest gold per kill, before the party split.</summary>
        public int GoldMin;

        /// <summary>Highest gold per kill, before the party split.</summary>
        public int GoldMax;

        /// <summary>The independent drop rolls of the table.</summary>
        public LootTableSetDrop[] Drops;
    }

    /// <summary>
    /// The loot tables of a zone as one asset (loot-table-system.md CR-LT-2; quick spec <c>loot-zone-wiring-2026-12-14</c>).
    /// Holds raw authored values; they are checked at startup by <see cref="LootTableValidator"/> and the zone's loader.
    /// </summary>
    /// <example>
    /// <code>
    /// LootTableRegistry.TryCreate(set.ToTables(), itemDatabase, false, out var registry, out var issues);
    /// </code>
    /// </example>
    [CreateAssetMenu(fileName = "LootTables", menuName = "Iron Grind/Loot Table Set")]
    public sealed class LootTableSet : ScriptableObject
    {
        [SerializeField, TextArea] private string _notes;
        [SerializeField] private LootTableSetEntry[] _tables;

        /// <summary>Authoring notes; not used at runtime.</summary>
        public string Notes => _notes;

        /// <summary>The number of authored tables.</summary>
        public int Count => _tables == null ? 0 : _tables.Length;

        /// <summary>Converts the authored rows. A null row becomes an invalid table, so validation reports it.</summary>
        public IReadOnlyList<KeyValuePair<MobTypeID, LootTableDefinition>> ToTables()
        {
            var tables = new List<KeyValuePair<MobTypeID, LootTableDefinition>>(Count);
            for (int i = 0; i < Count; i++)
            {
                LootTableSetEntry row = _tables[i];
                tables.Add(row == null
                    ? new KeyValuePair<MobTypeID, LootTableDefinition>(MobTypeID.Invalid, null)
                    : new KeyValuePair<MobTypeID, LootTableDefinition>(new MobTypeID(row.MobTypeId), ToDefinition(row)));
            }

            return tables;
        }

        private static LootTableDefinition ToDefinition(LootTableSetEntry row)
        {
            var entries = new List<LootTableEntry>();
            if (row.Drops != null)
            {
                foreach (LootTableSetDrop drop in row.Drops)
                {
                    entries.Add(drop == null
                        ? new LootTableEntry(ItemID.Invalid, 0f)
                        : new LootTableEntry(new ItemID(drop.ItemId), drop.DropChance));
                }
            }

            return new LootTableDefinition(entries, row.GoldMin, row.GoldMax);
        }

        /// <summary>Replaces the authored rows (tests only).</summary>
        /// <param name="tables">The rows to use.</param>
        internal void SetTablesForTesting(LootTableSetEntry[] tables)
        {
            _tables = tables;
        }
    }
}
