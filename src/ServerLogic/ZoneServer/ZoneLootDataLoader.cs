using System.Collections.Generic;
using IronGrind.ItemDatabase;
using IronGrind.LevelingSystem;
using IronGrind.LootTableSystem;
using IronGrind.ServerLogic.EnemyAI;
using IronGrind.ServerLogic.NpcShop;
using IronGrind.SkillSystem;
using UnityEngine;

namespace IronGrind.ServerLogic.ZoneServer
{
    /// <summary>The loot tables loaded at startup S2, read by the composition (TD-107).</summary>
    public interface IZoneLootData
    {
        /// <summary>The validated loot tables; null until <c>LoadAndValidate</c> succeeded.</summary>
        LootTableRegistry LoadedLootTables { get; }
    }

    /// <summary>
    /// Startup S2 loader for the loot tables (quick spec <c>loot-zone-wiring-2026-12-14</c> rule 9). Runs the other loaders
    /// first, because validation needs the item database and the mob roster. Logs one
    /// <c>[ZoneServer] S2: loot tables: ...</c> error per problem and returns false: a missing asset, an issue of
    /// <see cref="LootTableValidator"/>, a drop that is not in the item database, or a roster mob without a table.
    /// </summary>
    /// <remarks>The outermost loader of the host chain, so it forwards the data of every loader it wraps.</remarks>
    /// <example>
    /// <code>
    /// var loader = new ZoneLootDataLoader(lootTables, mobRoster, new ZoneMobDataLoader(mobRoster, rest));
    /// if (!loader.LoadAndValidate()) { /* S2 fails */ }
    /// </code>
    /// </example>
    public sealed class ZoneLootDataLoader : IZoneStaticDataLoader, IZoneLootData, IZoneMobData, IZoneClassSkillData,
        IZoneItemData, IZoneShopCatalogData
    {
        private const string LOG_PREFIX = "[ZoneServer] S2: loot tables: ";

        private readonly LootTableSet _tables;
        private readonly MobRoster _roster;
        private readonly IZoneStaticDataLoader _rest;

        /// <summary>Creates the loader.</summary>
        /// <param name="tables">The loot table asset; null fails S2.</param>
        /// <param name="roster">The mob roster whose mobs must each have a table; null skips that check.</param>
        /// <param name="rest">The wrapped loaders; must provide <see cref="IZoneItemData"/> and <see cref="IZoneMobData"/>.</param>
        public ZoneLootDataLoader(LootTableSet tables, MobRoster roster, IZoneStaticDataLoader rest)
        {
            _tables = tables;
            _roster = roster;
            _rest = rest;
        }

        /// <inheritdoc/>
        public LootTableRegistry LoadedLootTables { get; private set; }

        /// <summary>The mob registry of the wrapped loaders; null until success.</summary>
        public IMobDefinitionRegistry LoadedMobRegistry { get; private set; }

        /// <summary>The class registry of the wrapped loaders; null until success.</summary>
        public ClassRegistry LoadedClassRegistry { get; private set; }

        /// <summary>The skill roster of the wrapped loaders; null until success.</summary>
        public SkillDatabase LoadedSkillDatabase { get; private set; }

        /// <summary>The item database of the wrapped loaders; null until success.</summary>
        public IItemDatabase LoadedItemDatabase { get; private set; }

        /// <summary>The shop catalog of the wrapped loaders; null until success.</summary>
        public ValidatedNpcShopCatalog LoadedShopCatalog { get; private set; }

        /// <inheritdoc/>
        public bool LoadAndValidate()
        {
            // A failed reload must not leave the data of an earlier success exposed.
            LoadedLootTables = null;
            LoadedMobRegistry = null;
            LoadedClassRegistry = null;
            LoadedSkillDatabase = null;
            LoadedItemDatabase = null;
            LoadedShopCatalog = null;

            if (_tables == null)
            {
                Debug.LogError(LOG_PREFIX + "asset missing");
                return false;
            }

            if (_rest != null && !_rest.LoadAndValidate())
            {
                return false;
            }

            IItemDatabase items = (_rest as IZoneItemData)?.LoadedItemDatabase;
            if (items == null || !items.IsReady)
            {
                Debug.LogError(LOG_PREFIX + "no item database to validate against");
                return false;
            }

            IMobDefinitionRegistry mobs = (_rest as IZoneMobData)?.LoadedMobRegistry;
            if (!TryBuild(items, mobs, out LootTableRegistry registry))
            {
                return false;
            }

            LoadedLootTables = registry;
            LoadedMobRegistry = mobs;
            LoadedItemDatabase = items;
            LoadedClassRegistry = (_rest as IZoneClassSkillData)?.LoadedClassRegistry;
            LoadedSkillDatabase = (_rest as IZoneClassSkillData)?.LoadedSkillDatabase;
            LoadedShopCatalog = (_rest as IZoneShopCatalogData)?.LoadedShopCatalog;
            return true;
        }

        private bool TryBuild(IItemDatabase items, IMobDefinitionRegistry mobs, out LootTableRegistry registry)
        {
            IReadOnlyList<KeyValuePair<MobTypeID, LootTableDefinition>> tables = _tables.ToTables();
            bool ok = LootTableRegistry.TryCreate(tables, items, LootTableConstants.ALLOW_ENHANCEMENT_SCROLL_DROPS,
                out registry, out IReadOnlyList<LootTableValidationIssue> issues);
            foreach (LootTableValidationIssue issue in issues)
            {
                Debug.LogError(LOG_PREFIX + issue);
            }

            ok &= AllDropsExist(tables, items);
            // Without a registry the roster check would repeat what the issues above already say.
            return ok && EveryMobHasATable(mobs, registry);
        }

        private static bool AllDropsExist(IReadOnlyList<KeyValuePair<MobTypeID, LootTableDefinition>> tables, IItemDatabase items)
        {
            bool ok = true;
            foreach (KeyValuePair<MobTypeID, LootTableDefinition> table in tables)
            {
                if (table.Value == null)
                {
                    continue; // reported by the validator
                }

                foreach (LootTableEntry entry in table.Value.Entries)
                {
                    if (!items.TryGetItem(entry.ItemId, out _))
                    {
                        Debug.LogError(LOG_PREFIX + table.Key + " drops " + entry.ItemId + ", which is not in the item database");
                        ok = false;
                    }
                }
            }

            return ok;
        }

        private bool EveryMobHasATable(IMobDefinitionRegistry mobs, LootTableRegistry registry)
        {
            if (_roster == null || mobs == null)
            {
                return true;
            }

            bool ok = true;
            foreach (MobDefinition mob in _roster.ToDefinitions())
            {
                // A row the mob registry refused never spawns, so it needs no table.
                if (mob == null || mobs.GetDefinition(mob.MobTypeID) == null || registry.TryGetTable(mob.MobTypeID, out _))
                {
                    continue;
                }

                Debug.LogError(LOG_PREFIX + mob.MobTypeID + " (" + mob.DisplayName + ") has no loot table");
                ok = false;
            }

            return ok;
        }
    }
}
