using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using IronGrind.CharacterStats;
using IronGrind.Client.Catalog;
using IronGrind.ItemDatabase;
using IronGrind.LevelingSystem;
using IronGrind.SkillSystem;
using IronGrind.Tests.EditMode.ItemDatabase;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;
using ItemDb = IronGrind.ItemDatabase.ItemDatabase;

namespace IronGrind.Tests.EditMode.ClientStateMirror
{
    /// <summary>Client State Mirror Story 005: the client skill and item catalog.</summary>
    [TestFixture]
    internal sealed class ClientSkillItemCatalog_Tests
    {
        private const string SKILL_DATABASE_PATH = "Assets/data/Skills/SkillDatabase.asset";
        private const string CLASS_DATABASE_PATH = "Assets/data/Classes/ClassDatabase.asset";
        private const uint KNOWN_SKILL = 101u;
        private const uint UNKNOWN_SKILL = 9999u;
        private const uint UNKNOWN_ITEM = 777777u;
        private static readonly uint[] WarriorIds = { 101, 102, 103, 104, 105, 106, 107, 108, 109, 110 };

        private readonly List<ScriptableObject> _created = new List<ScriptableObject>();

        private sealed class FakeSkillCatalog : ISkillCatalog
        {
            public readonly Dictionary<uint, SkillCatalogEntry> Entries = new Dictionary<uint, SkillCatalogEntry>();

            public bool TryGetSkill(SkillID id, out SkillCatalogEntry entry) => Entries.TryGetValue(id.Value, out entry);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (ScriptableObject so in _created)
            {
                UnityEngine.Object.DestroyImmediate(so);
            }

            _created.Clear();
        }

        // ---------- AC Foundation interface ----------

        [Test]
        public void test_catalog_skill_database_entries_match_its_definitions_for_every_warrior_skill()
        {
            // Arrange
            var database = AssetDatabase.LoadAssetAtPath<SkillDatabase>(SKILL_DATABASE_PATH);
            Assert.IsNotNull(database, "SkillDatabase asset missing at " + SKILL_DATABASE_PATH);
            ISkillCatalog catalog = database;

            foreach (uint raw in WarriorIds)
            {
                // Act
                bool found = catalog.TryGetSkill(new SkillID(raw), out SkillCatalogEntry entry);

                // Assert
                Assert.That(database.TryGetDefinition(new SkillID(raw), out SkillDefinition definition), Is.True, $"skill {raw}");
                Assert.That(found, Is.True, $"skill {raw}");
                Assert.That(entry.Id, Is.EqualTo(new SkillID(raw)));
                Assert.That(entry.DisplayName, Is.EqualTo(definition.DisplayName), $"skill {raw} name");
                Assert.That(entry.UnlockLevel, Is.EqualTo(definition.UnlockLevel), $"skill {raw} unlock level");
                Assert.That(entry.CooldownTicks, Is.EqualTo(definition.CooldownTicks), $"skill {raw} cooldown");
                Assert.That(entry.TargetConstraint, Is.EqualTo(definition.TargetConstraint), $"skill {raw} constraint");
            }
        }

        [Test]
        public void test_catalog_skill_database_invalid_and_unknown_ids_return_false()
        {
            // Arrange
            ISkillCatalog catalog = AssetDatabase.LoadAssetAtPath<SkillDatabase>(SKILL_DATABASE_PATH);
            Assert.IsNotNull(catalog);

            // Act
            bool invalid = catalog.TryGetSkill(SkillID.Invalid, out SkillCatalogEntry invalidEntry);
            bool unknown = catalog.TryGetSkill(new SkillID(UNKNOWN_SKILL), out SkillCatalogEntry unknownEntry);

            // Assert
            Assert.That(invalid, Is.False);
            Assert.That(invalidEntry, Is.EqualTo(default(SkillCatalogEntry)));
            Assert.That(unknown, Is.False);
            Assert.That(unknownEntry, Is.EqualTo(default(SkillCatalogEntry)));
        }

        // ---------- AC Skill view, static half ----------

        [Test]
        public void test_catalog_known_skill_returns_the_entry_values()
        {
            // Arrange
            var fake = new FakeSkillCatalog();
            fake.Entries[KNOWN_SKILL] = new SkillCatalogEntry(new SkillID(KNOWN_SKILL), "Cleave", 5, 40, TargetConstraint.Self);
            var catalog = new ClientSkillCatalog(fake);

            // Act / Assert
            Assert.That(catalog.GetUnlockLevel(new SkillID(KNOWN_SKILL)), Is.EqualTo(5));
            Assert.That(catalog.GetCooldownTicks(new SkillID(KNOWN_SKILL)), Is.EqualTo(40));
            Assert.That(catalog.GetTargetConstraint(new SkillID(KNOWN_SKILL)), Is.EqualTo(TargetConstraint.Self));
            Assert.That(catalog.GetDisplayName(new SkillID(KNOWN_SKILL)), Is.EqualTo("Cleave"));
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_catalog_unknown_skill_returns_defaults_and_warns_once_per_id()
        {
            // Arrange
            var catalog = new ClientSkillCatalog(new FakeSkillCatalog());
            var unknown = new SkillID(UNKNOWN_SKILL);
            LogAssert.Expect(LogType.Warning, new Regex(@"\[ClientSkillCatalog\] unknown skill id 9999"));
            LogAssert.Expect(LogType.Warning, new Regex(@"\[ClientSkillCatalog\] unknown skill id 9998"));

            // Act
            int unlock = catalog.GetUnlockLevel(unknown);
            int cooldown = catalog.GetCooldownTicks(unknown);
            TargetConstraint constraint = catalog.GetTargetConstraint(unknown);
            string name = catalog.GetDisplayName(unknown);
            catalog.GetUnlockLevel(new SkillID(UNKNOWN_SKILL - 1));

            // Assert
            Assert.That(unlock, Is.EqualTo(0));
            Assert.That(cooldown, Is.EqualTo(0));
            Assert.That(constraint, Is.EqualTo(TargetConstraint.SingleHostile));
            Assert.That(name, Is.Null);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_catalog_invalid_skill_id_returns_defaults_without_a_warning()
        {
            // Arrange
            var catalog = new ClientSkillCatalog(new FakeSkillCatalog());

            // Act
            int first = catalog.GetUnlockLevel(SkillID.Invalid);
            int second = catalog.GetUnlockLevel(SkillID.Invalid);
            string name = catalog.GetDisplayName(SkillID.Invalid);

            // Assert
            Assert.That(first, Is.EqualTo(0));
            Assert.That(second, Is.EqualTo(0));
            Assert.That(name, Is.Null);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_catalog_null_source_throws()
        {
            Assert.Throws<ArgumentNullException>(() => new ClientSkillCatalog(null));
        }

        // ---------- AC Binding menu catalog ----------

        [Test]
        public void test_binding_menu_warrior_class_skills_come_from_the_class_registry()
        {
            // Arrange
            var classes = AssetDatabase.LoadAssetAtPath<ClassDatabase>(CLASS_DATABASE_PATH);
            Assert.IsNotNull(classes, "ClassDatabase asset missing at " + CLASS_DATABASE_PATH);
            var registry = new ClassRegistry();
            classes.RegisterAll(registry);
            ItemDb items = ReadyItems();

            // Act
            using var catalog = new ClientBindingMenuCatalog(registry, items, (byte)ClassType.Warrior);

            // Assert
            Assert.That(catalog.ClassSkills, Is.EqualTo(registry.GetClassSkills((byte)ClassType.Warrior)));
            Assert.That(catalog.ClassSkills.Count, Is.EqualTo(10));
            for (int i = 0; i < WarriorIds.Length; i++)
            {
                Assert.That(catalog.ClassSkills[i], Is.EqualTo(new SkillID(WarriorIds[i])));
            }
        }

        [Test]
        public void test_binding_menu_unknown_class_gives_no_skills_and_one_warning()
        {
            // Arrange
            var registry = new ClassRegistry();
            LogAssert.Expect(LogType.Warning, new Regex(@"\[ClientBindingMenuCatalog\] unknown class 42"));

            // Act
            using var catalog = new ClientBindingMenuCatalog(registry, ReadyItems(), 42);

            // Assert
            Assert.That(catalog.ClassSkills, Is.Empty);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_binding_menu_potions_mvp_item_data_hp_then_mp_small_to_large()
        {
            // Arrange
            var items = new ItemDb();
            List<ItemDefinition> records = MvpItemRecordData.BuildAll();
            _created.AddRange(records);
            items.Initialize(records);

            // Act
            using var catalog = new ClientBindingMenuCatalog(new ClassRegistry(), items, 0);

            // Assert
            string[] expected =
            {
                "HP Potion (Small)", "HP Potion (Medium)", "HP Potion (Large)",
                "MP Potion (Small)", "MP Potion (Medium)", "MP Potion (Large)",
            };
            Assert.That(catalog.PotionItems.Count, Is.EqualTo(expected.Length));
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.That(items.GetItem(catalog.PotionItems[i]).DisplayName, Is.EqualTo(expected[i]), $"position {i}");
            }
        }

        [Test]
        public void test_binding_menu_potions_shuffled_input_gives_the_same_order_and_skips_other_items()
        {
            // Arrange: ids out of order, MP before HP, plus a scroll-like consumable and an equipment item.
            ItemDb items = Items(
                Potion(60, EffectType.RestoreMP, 500f), Potion(10, EffectType.RestoreHP, 220f),
                Potion(50, EffectType.RestoreMP, 80f), Potion(30, EffectType.RestoreHP, 500f),
                Potion(40, EffectType.RestoreMP, 220f), Potion(20, EffectType.RestoreHP, 80f),
                Track(ItemDefinitionBuilder.Build(70, "Scroll", ItemCategory.Consumable)),
                Track(ItemDefinitionBuilder.Build(80, "Sword", ItemCategory.Equipment)));

            // Act
            using var catalog = new ClientBindingMenuCatalog(new ClassRegistry(), items, 0);

            // Assert
            Assert.That(Raw(catalog.PotionItems), Is.EqualTo(new uint[] { 20, 10, 30, 50, 40, 60 }));
        }

        [Test]
        public void test_binding_menu_potions_built_when_the_item_database_becomes_ready()
        {
            // Arrange
            var items = new ItemDb();
            using var catalog = new ClientBindingMenuCatalog(new ClassRegistry(), items, 0);
            Assert.That(catalog.PotionItems, Is.Empty, "empty before the database is ready");

            // Act
            items.Initialize(new[] { Potion(2, EffectType.RestoreMP, 80f), Potion(1, EffectType.RestoreHP, 80f) });

            // Assert
            Assert.That(Raw(catalog.PotionItems), Is.EqualTo(new uint[] { 1, 2 }));
        }

        [Test]
        public void test_binding_menu_reading_the_lists_allocates_nothing()
        {
            // Arrange: real Warrior skills so the class-skill read is not an empty array.
            var classes = AssetDatabase.LoadAssetAtPath<ClassDatabase>(CLASS_DATABASE_PATH);
            Assert.IsNotNull(classes);
            var registry = new ClassRegistry();
            classes.RegisterAll(registry);
            using var catalog = new ClientBindingMenuCatalog(registry,
                Items(Potion(1, EffectType.RestoreHP, 80f), Potion(2, EffectType.RestoreMP, 80f)), (byte)ClassType.Warrior);
            int sink = 0;
            void Read()
            {
                IReadOnlyList<ItemID> potions = catalog.PotionItems;
                for (int i = 0; i < potions.Count; i++)
                {
                    sink += (int)potions[i].RawValue;
                }

                IReadOnlyList<SkillID> skills = catalog.ClassSkills;
                for (int i = 0; i < skills.Count; i++)
                {
                    sink += (int)skills[i].Value;
                }
            }

            Read(); // warm-up

            // Act / Assert
            Assert.That(() => Read(), Is.Not.AllocatingGCMemory());
            Assert.That(catalog.ClassSkills.Count, Is.EqualTo(10));
            Assert.That(sink, Is.GreaterThan(0));
        }

        [Test]
        public void test_binding_menu_dispose_before_ready_ignores_a_later_ready_event()
        {
            // Arrange
            var items = new ItemDb();
            var catalog = new ClientBindingMenuCatalog(new ClassRegistry(), items, 0);
            catalog.Dispose();

            // Act
            items.Initialize(new[] { Potion(1, EffectType.RestoreHP, 80f) });
            catalog.Dispose();

            // Assert
            Assert.That(catalog.PotionItems, Is.Empty);
        }

        [Test]
        public void test_potion_catalog_fourth_tier_is_listed_without_a_label_and_warns()
        {
            // Arrange
            ItemDb items = Items(Potion(1, EffectType.RestoreHP, 80f), Potion(2, EffectType.RestoreHP, 220f),
                Potion(3, EffectType.RestoreHP, 500f), Potion(4, EffectType.RestoreHP, 900f));
            LogAssert.Expect(LogType.Warning, new Regex(@"potion 4 is tier 4"));

            // Act
            using var source = new ClientActionSlotPresentationSource(new ClientSkillCatalog(new FakeSkillCatalog()), items);
            LogAssert.Expect(LogType.Warning, new Regex(@"unknown class 0"));   // empty registry, not under test here
            LogAssert.Expect(LogType.Warning, new Regex(@"potion 4 is tier 4"));
            using var catalog = new ClientBindingMenuCatalog(new ClassRegistry(), items, 0);

            // Assert
            Assert.That(source.GetPotionTierLabel(new ItemID(3)), Is.EqualTo("L"));
            Assert.That(source.GetPotionTierLabel(new ItemID(4)), Is.Null);
            Assert.That(Raw(catalog.PotionItems), Is.EqualTo(new uint[] { 1, 2, 3, 4 }));
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_potion_catalog_equal_magnitudes_order_by_item_id()
        {
            // Arrange
            ItemDb items = Items(Potion(9, EffectType.RestoreHP, 80f), Potion(3, EffectType.RestoreHP, 80f));

            // Act
            using var catalog = new ClientBindingMenuCatalog(new ClassRegistry(), items, 0);
            using var source = new ClientActionSlotPresentationSource(new ClientSkillCatalog(new FakeSkillCatalog()), items);

            // Assert
            Assert.That(Raw(catalog.PotionItems), Is.EqualTo(new uint[] { 3, 9 }));
            Assert.That(source.GetPotionTierLabel(new ItemID(3)), Is.EqualTo("S"));
            Assert.That(source.GetPotionTierLabel(new ItemID(9)), Is.EqualTo("M"));
        }

        // ---------- AC Presentation source ----------

        [Test]
        public void test_presentation_skill_name_from_the_catalog_unknown_is_null_with_one_warning()
        {
            // Arrange
            var fake = new FakeSkillCatalog();
            fake.Entries[KNOWN_SKILL] = new SkillCatalogEntry(new SkillID(KNOWN_SKILL), "Cleave", 1, 0, TargetConstraint.SingleHostile);
            using var source = new ClientActionSlotPresentationSource(new ClientSkillCatalog(fake), ReadyItems());
            LogAssert.Expect(LogType.Warning, new Regex(@"unknown skill id 9999"));

            // Act
            string known = source.GetSkillName(new SkillID(KNOWN_SKILL));
            string unknownFirst = source.GetSkillName(new SkillID(UNKNOWN_SKILL));
            string unknownSecond = source.GetSkillName(new SkillID(UNKNOWN_SKILL));

            // Assert
            Assert.That(known, Is.EqualTo("Cleave"));
            Assert.That(unknownFirst, Is.Null);
            Assert.That(unknownSecond, Is.Null);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_presentation_tier_labels_by_rank_in_family_non_potion_is_null()
        {
            // Arrange
            ItemDb items = Items(
                Potion(1, EffectType.RestoreHP, 80f), Potion(2, EffectType.RestoreHP, 220f), Potion(3, EffectType.RestoreHP, 500f),
                Potion(4, EffectType.RestoreMP, 80f), Potion(5, EffectType.RestoreMP, 220f), Potion(6, EffectType.RestoreMP, 500f),
                Track(ItemDefinitionBuilder.Build(80, "Sword", ItemCategory.Equipment)));
            using var source = new ClientActionSlotPresentationSource(new ClientSkillCatalog(new FakeSkillCatalog()), items);

            // Act / Assert
            Assert.That(source.GetPotionTierLabel(new ItemID(1)), Is.EqualTo("S"));
            Assert.That(source.GetPotionTierLabel(new ItemID(2)), Is.EqualTo("M"), "HP Medium");
            Assert.That(source.GetPotionTierLabel(new ItemID(3)), Is.EqualTo("L"));
            Assert.That(source.GetPotionTierLabel(new ItemID(4)), Is.EqualTo("S"));
            Assert.That(source.GetPotionTierLabel(new ItemID(5)), Is.EqualTo("M"));
            Assert.That(source.GetPotionTierLabel(new ItemID(6)), Is.EqualTo("L"), "MP Large");
            Assert.That(source.GetPotionTierLabel(new ItemID(80)), Is.Null, "non-potion item");
            Assert.That(source.GetPotionTierLabel(ItemID.Invalid), Is.Null, "empty slot");
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_presentation_unknown_item_tier_label_is_null_with_one_warning()
        {
            // Arrange
            using var source = new ClientActionSlotPresentationSource(new ClientSkillCatalog(new FakeSkillCatalog()), ReadyItems());
            LogAssert.Expect(LogType.Warning, new Regex(@"unknown item id 777777"));

            // Act
            string first = source.GetPotionTierLabel(new ItemID(UNKNOWN_ITEM));
            string second = source.GetPotionTierLabel(new ItemID(UNKNOWN_ITEM));

            // Assert
            Assert.That(first, Is.Null);
            Assert.That(second, Is.Null);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_presentation_icons_are_null()
        {
            // Arrange
            using var source = new ClientActionSlotPresentationSource(
                new ClientSkillCatalog(new FakeSkillCatalog()), Items(Potion(1, EffectType.RestoreHP, 80f)));

            // Act / Assert
            Assert.That(source.GetSkillIcon(new SkillID(KNOWN_SKILL)), Is.Null);
            Assert.That(source.GetItemIcon(new ItemID(1)), Is.Null);
        }

        [Test]
        public void test_presentation_tier_labels_built_when_the_item_database_becomes_ready()
        {
            // Arrange
            var items = new ItemDb();
            using var source = new ClientActionSlotPresentationSource(new ClientSkillCatalog(new FakeSkillCatalog()), items);

            // Act
            items.Initialize(new[] { Potion(1, EffectType.RestoreHP, 80f) });

            // Assert
            Assert.That(source.GetPotionTierLabel(new ItemID(1)), Is.EqualTo("S"));
        }

        [Test]
        public void test_presentation_dispose_before_ready_ignores_a_later_ready_event()
        {
            // Arrange
            var items = new ItemDb();
            var source = new ClientActionSlotPresentationSource(new ClientSkillCatalog(new FakeSkillCatalog()), items);
            source.Dispose();

            // Act
            items.Initialize(new[] { Potion(1, EffectType.RestoreHP, 80f) });
            source.Dispose();
            string label = source.GetPotionTierLabel(new ItemID(1));

            // Assert: never built, and the item is known, so no label and no warning.
            Assert.That(label, Is.Null);
            LogAssert.NoUnexpectedReceived();
        }

        // ---------- helpers ----------

        private ItemDb ReadyItems() => Items();

        private ItemDb Items(params ItemDefinition[] records)
        {
            var items = new ItemDb();
            items.Initialize(records);
            return items;
        }

        private ItemDefinition Potion(uint id, EffectType effect, float magnitude)
            => Track(ItemDefinitionBuilder.Build(id, "Potion " + id, ItemCategory.Consumable, stackLimit: 20,
                consumableData: ConsumableData.CreateForTesting(effect, magnitude, 20f)));

        private ItemDefinition Track(ItemDefinition definition)
        {
            _created.Add(definition);
            return definition;
        }

        private static uint[] Raw(IReadOnlyList<ItemID> ids)
        {
            var raw = new uint[ids.Count];
            for (int i = 0; i < raw.Length; i++)
            {
                raw[i] = ids[i].RawValue;
            }

            return raw;
        }
    }
}
