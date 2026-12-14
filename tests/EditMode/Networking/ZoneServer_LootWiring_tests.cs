using System.Collections.Generic;
using System.Text.RegularExpressions;
using IronGrind.AutoAttackCombat;
using IronGrind.CharacterPersistence;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.Events;
using IronGrind.DamageCalculation;
using IronGrind.ItemDatabase;
using IronGrind.LootTableSystem;
using IronGrind.Networking;
using IronGrind.ServerLogic.EnemyAI;
using IronGrind.ServerLogic.PartySystem;
using IronGrind.ServerLogic.ZoneInstancing;
using IronGrind.ServerLogic.ZoneServer;
using IronGrind.Tests.EditMode.EnemyAI;
using IronGrind.Tests.EditMode.Navigation;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;
using Object = UnityEngine.Object;

namespace IronGrind.Tests.EditMode.Networking
{
    /// <summary>
    /// TD-107 (quick spec <c>loot-zone-wiring-2026-12-14</c>): the Loot Table System in the zone composition, over the real
    /// inventory, currency, party registry, movement and mob store. Drop chance 1 and a one-value gold range make every kill
    /// deterministic with the production random provider.
    /// </summary>
    [TestFixture]
    internal sealed class ZoneServer_LootWiring_Tests
    {
        private const string ITEMS_FOLDER = "Assets/data/items";
        private const string LOOT_PATH = "Assets/data/Loot/LootTables.asset";
        private const string ROSTER_PATH = "Assets/data/Mobs/MobRoster.asset";
        private const string SERVER_SCENE_PATH = "Assets/Scenes/Server/ZoneServer.unity";
        private const uint POTION_RAW = 29u;
        private const uint STEEL_SWORD_RAW = 3u;
        private const uint ACCOUNT_OFFSET = 1000u;
        private const int GOLD = 8;
        private const int ENTRIES_PER_SHIPPED_TABLE = 9;
        private const float TICK_SECONDS = 0.05f;

        private static readonly CharacterID CharA = new CharacterID(11u);
        private static readonly CharacterID CharB = new CharacterID(12u);
        private static readonly Vector3 MobPosition = Vector3.zero;
        private static readonly Vector3 OutOfReach = new Vector3(30f, 0f, 0f);

        private readonly List<NavCompositionRig> _rigs = new List<NavCompositionRig>();
        private readonly List<Object> _created = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (NavCompositionRig rig in _rigs)
            {
                rig.Destroy();
            }

            foreach (Object obj in _created)
            {
                Object.DestroyImmediate(obj);
            }

            _rigs.Clear();
            _created.Clear();
        }

        // ---------------------------------------------------------------- helpers

        private static IItemDatabase ShippedDatabase()
        {
            var items = new List<ItemDefinition>();
            foreach (string guid in AssetDatabase.FindAssets("t:ItemDefinition", new[] { ITEMS_FOLDER }))
            {
                items.Add(AssetDatabase.LoadAssetAtPath<ItemDefinition>(AssetDatabase.GUIDToAssetPath(guid)));
            }

            Assert.IsTrue(ZoneItemDataLoader.TryBuild(items, out IronGrind.ItemDatabase.ItemDatabase database, out string reason), reason);
            return database;
        }

        private static LootTableRegistry Tables(IItemDatabase items, uint itemRaw)
        {
            var definition = new LootTableDefinition(new[] { new LootTableEntry(new ItemID(itemRaw), 1f) }, GOLD, GOLD);
            Assert.IsTrue(LootTableRegistry.TryCreate(
                new[] { new KeyValuePair<MobTypeID, LootTableDefinition>(EnemyAICompositionFixtures.MobType, definition) },
                items, false, out LootTableRegistry registry, out _));
            return registry;
        }

        private NavCompositionRig StartedRig(uint itemRaw = POTION_RAW)
        {
            var rig = new NavCompositionRig();
            _rigs.Add(rig);
            IItemDatabase items = ShippedDatabase();
            rig.Comp.ItemDatabaseOverride = items;
            rig.Comp.LootTablesOverride = Tables(items, itemRaw);
            rig.Start();
            Assert.IsNotNull(rig.Comp.Loot);
            return rig;
        }

        private ZoneServerComposition StartedZone(uint itemRaw = POTION_RAW) => StartedRig(itemRaw).Comp;

        private static EntityID AddPlayer(ZoneServerComposition comp, CharacterID character, Vector3 position)
        {
            ZoneSlotPool pool = comp.ZoneInstancing.Pool;
            Assert.IsTrue(pool.TryAllocatePlayer(pool.Zone, character, new AccountID(ACCOUNT_OFFSET + character.RawValue),
                character.RawValue, out var slot, out EntityID entity));
            Assert.AreEqual(PartyRegistryResult.Ok, comp.PartyRegistry.RegisterPlayer(character, entity, out _));
            comp.ZoneInventory.RegisterCharacter(character);
            comp.ZoneCurrency.RegisterCharacter(character, 0u);
            comp.Movement.SeedForTesting((int)slot, entity, position, 0);
            return entity;
        }

        private static EntityID SpawnMob(ZoneServerComposition comp)
        {
            ZoneInstancingWiring wiring = comp.ZoneInstancing;
            EntityID mob = wiring.MobRoster.TryAddMob(wiring.Pool.Zone, EnemyAICompositionFixtures.MobType, MobPosition);
            comp.MobEvents.RaiseMobSpawned(new MobSpawnedArgs(comp.ZoneId, mob, EnemyAICompositionFixtures.MobType, MobPosition));
            return mob;
        }

        private static DamageResult Hit(int damage) => new DamageResult(damage, 0, damage, false, false, default, false);

        // The hit goes through the applier Combat and Skill share; the death is reported the way Combat reports it.
        private static void Kill(ZoneServerComposition comp, EntityID killer, EntityID mob, uint tick)
        {
            comp.AutoAttackInnerDamageApplier.Apply(killer, mob, Hit(EnemyAICompositionFixtures.MOB_HP));
            comp.AutoAttackCombat.ReportKill(killer, mob, MobPosition);
            comp.EnemyAI.Run(tick, TICK_SECONDS);
        }

        private static void RunLoot(ZoneServerComposition comp, uint tick) => comp.Loot.Run(tick, TICK_SECONDS);

        private static PartyID MakeParty(ZoneServerComposition comp)
        {
            Assert.AreEqual(PartyRegistryResult.Ok, comp.PartyRegistry.TryCreateParty(CharA, out PartyID party));
            Assert.AreEqual(PartyRegistryResult.Ok, comp.PartyRegistry.TryAddMember(party, CharB));
            return party;
        }

        // ---------------------------------------------------------------- AC-1 to AC-5

        [Test]
        public void test_loot_wiring_solo_kill_pays_gold_once_and_delivers_only_in_reach()
        {
            ZoneServerComposition comp = StartedZone();
            var potion = new ItemID(POTION_RAW);
            EntityID player = AddPlayer(comp, CharA, OutOfReach);

            Kill(comp, player, SpawnMob(comp), 1u);
            comp.EnemyAI.Run(2u, TICK_SECONDS);
            Assert.AreEqual((uint)GOLD, comp.ZoneCurrency.GetBalance(CharA));

            RunLoot(comp, 2u);
            RunLoot(comp, 3u);
            Assert.IsFalse(comp.ZoneInventory.HasItem(CharA, potion), "out of reach");

            Assert.IsTrue(comp.Movement.TryGetPosition(player, out _));
            comp.Movement.SeedForTesting(0, player, MobPosition + Vector3.right, 0);
            RunLoot(comp, 4u);
            Assert.IsTrue(comp.ZoneInventory.HasItem(CharA, potion), "in reach");
        }

        [Test]
        public void test_loot_wiring_combat_and_skill_share_the_recording_applier()
        {
            ZoneServerComposition comp = StartedZone();

            Assert.IsInstanceOf<LootDamageRecordingApplier>(comp.AutoAttackInnerDamageApplier);
            Assert.IsInstanceOf<DamageOutputApplier>(comp.AutoAttackDamageApplier);
        }

        [Test]
        public void test_loot_recording_applier_records_each_player_hit_on_a_mob_once_and_nothing_else()
        {
            ZoneServerComposition comp = StartedZone();
            EntityID player = AddPlayer(comp, CharA, OutOfReach);
            EntityID other = AddPlayer(comp, CharB, OutOfReach);
            EntityID mob = SpawnMob(comp);
            var loot = new RecordingLoot();
            var inner = new CountingApplier();
            var applier = new LootDamageRecordingApplier(inner, loot, comp.PartyRegistry, comp.MobStore);

            applier.Apply(player, mob, Hit(7));
            applier.Apply(player, mob, Hit(0));
            applier.Apply(player, other, Hit(5));
            applier.Apply(mob, mob, Hit(5));

            CollectionAssert.AreEqual(new[] { mob + "/" + CharA + "/7" }, loot.Records);
            Assert.AreEqual(4, inner.Calls);
        }

        [Test]
        public void test_loot_wiring_party_kill_splits_gold_and_alternates_common_drops()
        {
            ZoneServerComposition comp = StartedZone();
            EntityID a = AddPlayer(comp, CharA, MobPosition);
            AddPlayer(comp, CharB, MobPosition);
            MakeParty(comp);
            var assigned = new List<CharacterID>();
            comp.Loot.GroundItems.OnGroundItemSpawned += args => assigned.Add(args.AssignedTo);

            Kill(comp, a, SpawnMob(comp), 1u);
            Kill(comp, a, SpawnMob(comp), 2u);

            // Two kills of 8 gold, split in two.
            Assert.AreEqual((uint)GOLD, comp.ZoneCurrency.GetBalance(CharA));
            Assert.AreEqual((uint)GOLD, comp.ZoneCurrency.GetBalance(CharB));
            CollectionAssert.AreEquivalent(new[] { CharA, CharB }, assigned);
        }

        [Test]
        public void test_loot_wiring_rare_party_drop_without_bids_goes_round_robin_after_the_window()
        {
            ZoneServerComposition comp = StartedZone(STEEL_SWORD_RAW);
            var sword = new ItemID(STEEL_SWORD_RAW);
            EntityID a = AddPlayer(comp, CharA, MobPosition);
            AddPlayer(comp, CharB, MobPosition);
            MakeParty(comp);
            Kill(comp, a, SpawnMob(comp), 1u);

            RunLoot(comp, 2u);
            uint close = 2u + (uint)LootTableConstants.AUCTION_WINDOW_TICKS;
            RunLoot(comp, close - 1u);
            Assert.IsFalse(comp.ZoneInventory.HasItem(CharA, sword) || comp.ZoneInventory.HasItem(CharB, sword));
            RunLoot(comp, close);
            RunLoot(comp, close + 1u);

            Assert.IsTrue(comp.ZoneInventory.HasItem(CharA, sword) ^ comp.ZoneInventory.HasItem(CharB, sword));
        }

        // ---------------------------------------------------------------- AC-6, AC-8, AC-9, AC-12

        [Test]
        public void test_loot_delivery_gate_blocks_on_a_held_gate_and_on_a_session_end_in_flight()
        {
            ZoneServerComposition comp = StartedZone();
            AddPlayer(comp, CharA, OutOfReach);
            var mutation = new CharacterMutationGate();
            uint ending = 0u;
            var gate = new ZoneLootDeliveryGate(mutation, account => account == ending, comp.PartyRegistry,
                comp.ZoneInstancing.Pool);

            Assert.IsFalse(gate.IsBlocked(CharA));
            mutation.Close(CharA);
            Assert.IsTrue(gate.IsBlocked(CharA));
            mutation.Open(CharA);
            ending = ACCOUNT_OFFSET + CharA.RawValue;
            Assert.IsTrue(gate.IsBlocked(CharA));
            Assert.IsFalse(gate.IsBlocked(CharB));
        }

        [Test]
        public void test_loot_module_mob_spawn_drops_the_record_of_a_reused_entity_id()
        {
            ZoneServerComposition comp = StartedZone();
            AddPlayer(comp, CharA, OutOfReach);
            EntityID mob = SpawnMob(comp);
            var bus = new MobEventBus();
            using (var module = new ZoneLootModule(new ZoneLootModule.Dependencies
            {
                Tables = comp.LootTablesOverride,
                Items = comp.ItemDatabaseInUse,
                Inventory = comp.ZoneInventory,
                Currency = comp.ZoneCurrency,
                Parties = comp.PartyRegistry,
                Pool = comp.ZoneInstancing.Pool,
                Mobs = comp.MobStore,
                MobEvents = bus,
                Stats = comp.ZoneCharacterStats,
                Positions = new MovementPlayerPositionReader(comp.Movement),
                Gate = new ZoneLootDeliveryGate(new CharacterMutationGate(), _ => false, comp.PartyRegistry,
                    comp.ZoneInstancing.Pool),
                Random = comp.RandomProvider,
                CurrentTick = () => 1u
            }))
            {
                module.LootTable.RecordDamage(mob, CharA, 50u);
                bus.RaiseMobSpawned(new MobSpawnedArgs(comp.ZoneId, mob, EnemyAICompositionFixtures.MobType, MobPosition));

                module.LootTable.ResolveMobDrop(mob, 0);
            }

            Assert.AreEqual(0u, comp.ZoneCurrency.GetBalance(CharA));
        }

        [Test]
        public void test_loot_wiring_zone_close_flushes_loot_while_the_players_still_hold_their_slots()
        {
            NavCompositionRig rig = StartedRig();
            ZoneServerComposition comp = rig.Comp;
            EntityID player = AddPlayer(comp, CharA, OutOfReach);
            Kill(comp, player, SpawnMob(comp), 1u);
            ZoneSlotPool pool = comp.ZoneInstancing.Pool;
            bool? heldSlot = null;
            comp.Loot.GroundItems.OnGroundItemDespawned += _ => heldSlot = pool.TryGetPlayer(player, out ZonePlayerSlot _);

            // The rig has no database: the closing save of this player fails and is logged.
            LogAssert.ignoreFailingMessages = true;
            try
            {
                rig.Teardown();
            }
            finally
            {
                LogAssert.ignoreFailingMessages = false;
            }

            Assert.AreEqual(true, heldSlot);
            Assert.IsNull(comp.Loot);
        }

        [Test]
        public void test_loot_step_with_nothing_on_the_ground_allocates_nothing()
        {
            ZoneLootModule loot = StartedZone().Loot;
            loot.Run(1u, TICK_SECONDS);
            loot.Run(2u, TICK_SECONDS);

            Assert.That(() => loot.Run(3u, TICK_SECONDS), Is.Not.AllocatingGCMemory());
        }

        [Test]
        public void test_loot_wiring_step_runs_right_after_the_skill_step()
        {
            ZoneServerComposition comp = StartedZone();

            int skill = comp.SimulationSteps.IndexOf(comp.SkillStep);

            Assert.GreaterOrEqual(skill, 0);
            Assert.AreSame(comp.Loot, comp.SimulationSteps[skill + 1]);
        }

        // Mob healing and retaliation quick spec, AC-5 and AC-8 through the production wiring.
        [Test]
        public void test_mob_healing_wiring_hit_mob_fights_back_and_a_fully_healed_mob_owes_no_loot()
        {
            ZoneServerComposition comp = StartedZone();
            EntityID first = AddPlayer(comp, CharA, OutOfReach);
            EntityID second = AddPlayer(comp, CharB, OutOfReach);
            foreach (EntityID player in new[] { first, second })
            {
                comp.ZoneCharacterStats.SetBaseStat(player, StatID.MaxHP, 100);
                comp.ZoneCharacterStats.SetCurrentHP(player, 100f);
            }

            EntityID mob = SpawnMob(comp);

            // Out of leash reach (30 m against 20 m): no chase, and 60 HP come back at the faster rate within 7 seconds.
            comp.AutoAttackInnerDamageApplier.Apply(first, mob, Hit(60));
            uint tick = 0u;
            while (tick < EnemyAISystem.REGEN_INTERVAL_TICKS * 7u)
            {
                comp.EnemyAI.Run(++tick, TICK_SECONDS);
            }

            Assert.AreEqual((float)EnemyAICompositionFixtures.MOB_HP, comp.ZoneCharacterStats.GetCurrentHP(mob));

            // 60 damage would hold the tag; after the full heal a 40-damage hit by another player is the whole record.
            comp.AutoAttackInnerDamageApplier.Apply(second, mob, Hit(40));
            Assert.IsTrue(comp.ZoneInstancing.Pool.TryGetPlayerSlot(second, out byte slot));
            comp.Movement.SeedForTesting(slot, second, MobPosition + Vector3.right * 15f, 0);
            comp.EnemyAI.Run(++tick, TICK_SECONDS);
            Assert.IsTrue(comp.EnemyAI.TryGetMobState(mob, out MobState state));
            Assert.AreEqual(MobState.Pursuing, state);

            comp.AutoAttackCombat.ReportKill(second, mob, MobPosition);
            comp.EnemyAI.Run(++tick, TICK_SECONDS);
            Assert.AreEqual(0u, comp.ZoneCurrency.GetBalance(CharA));
            Assert.AreEqual((uint)GOLD, comp.ZoneCurrency.GetBalance(CharB));
        }

        // ---------------------------------------------------------------- AC-10, AC-11

        [Test]
        public void test_loot_loader_shipped_tables_validate_and_cover_every_roster_mob()
        {
            var roster = AssetDatabase.LoadAssetAtPath<MobRoster>(ROSTER_PATH);
            var tables = AssetDatabase.LoadAssetAtPath<LootTableSet>(LOOT_PATH);
            Assert.IsNotNull(tables, LOOT_PATH);
            var loader = new ZoneLootDataLoader(tables, roster, new FakeRest(roster, ShippedDatabase()));

            Assert.IsTrue(loader.LoadAndValidate());

            foreach (MobDefinition mob in roster.ToDefinitions())
            {
                Assert.IsTrue(loader.LoadedLootTables.TryGetTable(mob.MobTypeID, out LootTableDefinition table), mob.DisplayName);
                Assert.AreEqual(ENTRIES_PER_SHIPPED_TABLE, table.Entries.Count, mob.DisplayName);
            }

            Assert.IsNotNull(loader.LoadedMobRegistry);
            Assert.IsNotNull(loader.LoadedItemDatabase);
        }

        [Test]
        public void test_loot_loader_missing_asset_fails_with_one_error()
        {
            LogAssert.Expect(LogType.Error, "[ZoneServer] S2: loot tables: asset missing");

            Assert.IsFalse(new ZoneLootDataLoader(null, null, null).LoadAndValidate());
        }

        [Test]
        public void test_loot_loader_unknown_item_bad_gold_and_missing_mob_fail()
        {
            var roster = AssetDatabase.LoadAssetAtPath<MobRoster>(ROSTER_PATH);
            IItemDatabase items = ShippedDatabase();
            LogAssert.Expect(LogType.Error, new Regex("loot tables: .*GoldMin"));
            Assert.IsFalse(Loader(roster, items, goldMin: 1, itemRaw: POTION_RAW).LoadAndValidate());
            LogAssert.Expect(LogType.Error, new Regex("loot tables: .*not in the item database"));
            Assert.IsFalse(Loader(roster, items, goldMin: GOLD, itemRaw: 9999u).LoadAndValidate());

            // Only mob 1 has a table: mobs 2, 3 and 4 are reported.
            for (int i = 0; i < 3; i++)
            {
                LogAssert.Expect(LogType.Error, new Regex("loot tables: .*has no loot table"));
            }

            ZoneLootDataLoader loader = Loader(roster, items, goldMin: GOLD, itemRaw: POTION_RAW);
            Assert.IsFalse(loader.LoadAndValidate());
            Assert.IsNull(loader.LoadedLootTables);
        }

        [Test]
        public void test_server_scene_host_loot_tables_is_the_shipped_asset()
        {
            var expected = AssetDatabase.LoadAssetAtPath<LootTableSet>(LOOT_PATH);
            Assert.IsNotNull(expected, LOOT_PATH);
            Scene scene = EditorSceneManager.OpenScene(SERVER_SCENE_PATH, OpenSceneMode.Additive);
            try
            {
                ZoneServerHost host = null;
                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    host = host != null ? host : root.GetComponentInChildren<ZoneServerHost>(true);
                }

                Assert.IsNotNull(host);
                Assert.AreSame(expected, new SerializedObject(host).FindProperty("_lootTables").objectReferenceValue);
            }
            finally
            {
                EditorSceneManager.CloseScene(scene, true);
            }
        }

        private ZoneLootDataLoader Loader(MobRoster roster, IItemDatabase items, int goldMin, uint itemRaw)
        {
            var set = ScriptableObject.CreateInstance<LootTableSet>();
            _created.Add(set);
            set.SetTablesForTesting(new[]
            {
                new LootTableSetEntry
                {
                    MobTypeId = 1u,
                    GoldMin = goldMin,
                    GoldMax = GOLD,
                    Drops = new[] { new LootTableSetDrop { ItemId = itemRaw, DropChance = 0.5f } }
                }
            });
            return new ZoneLootDataLoader(set, roster, new FakeRest(roster, items));
        }

        // ---------------------------------------------------------------- fakes

        private sealed class FakeRest : IZoneStaticDataLoader, IZoneItemData, IZoneMobData
        {
            public FakeRest(MobRoster roster, IItemDatabase items)
            {
                LoadedItemDatabase = items;
                LoadedMobRegistry = MobDefinitionRegistry.Build(roster.ToDefinitions());
            }

            public IItemDatabase LoadedItemDatabase { get; }

            public IMobDefinitionRegistry LoadedMobRegistry { get; }

            public bool LoadAndValidate() => true;
        }

        private sealed class CountingApplier : IAutoAttackDamageApplier
        {
            public int Calls;

            public void Apply(EntityID attacker, EntityID target, in DamageResult result) => Calls++;
        }

        private sealed class RecordingLoot : ILootTableService
        {
            public readonly List<string> Records = new List<string>();

            public void RecordDamage(EntityID mobEntityId, CharacterID attacker, uint finalDamage) =>
                Records.Add(mobEntityId + "/" + attacker + "/" + finalDamage);

            public void ClearMob(EntityID mobEntityId) { }

            public void ResolveMobDrop(EntityID mobEntityID, int tierShift) { }

            public void Clear() { }
        }
    }
}
