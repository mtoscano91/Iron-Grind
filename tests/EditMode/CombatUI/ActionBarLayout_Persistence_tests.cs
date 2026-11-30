using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using IronGrind.CharacterPersistence;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.InventorySystem;
using IronGrind.ItemDatabase;
using IronGrind.LevelingSystem;
using IronGrind.Networking;
using IronGrind.ServerLogic.ActionBar;
using IronGrind.SkillSystem;
using IronGrind.Tests.EditMode.CharacterPersistence;
using IronGrind.Tests.EditMode.CharacterStats;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace IronGrind.Tests.EditMode.CombatUI
{
    /// <summary>Shared helpers of the Combat UI Story 002 fixtures: the wired persistence rig, fakes and layout builders.</summary>
    internal static class ActionBarPersistenceKit
    {
        public const byte WARRIOR = 1;
        public const byte OTHER_CLASS = 2;
        public const byte MANY_SKILLS_CLASS = 3;
        public const byte ORDERED_CLASS = 4;
        public const uint SKILL_L1 = 10u;
        public const uint SKILL_L5 = 11u;
        public const uint SKILL_L10 = 12u;
        public const uint OTHER_CLASS_SKILL = 20u;
        public const uint REMOVED_ITEM = 9999u;
        public const uint SCROLL = 35u;
        public const uint HP_SMALL = 29u;
        public const uint HP_MEDIUM = 30u;
        public const uint MP_SMALL = 32u;
        public const int WAIT_MS = 5000;

        public static readonly AccountID ACCOUNT = new AccountID(7u);
        public static readonly ZoneID ZONE = new ZoneID(7u);

        public static ActionSlot Skill(uint id) => new ActionSlot(ActionSlotKind.Skill, id);

        public static ActionSlot Potion(uint id) => new ActionSlot(ActionSlotKind.Potion, id);

        public static ActionBarLayout Layout(bool expanded, params ActionSlot[] slots)
        {
            var all = new ActionSlot[ActionBarLayout.SLOT_COUNT];
            Array.Copy(slots, all, slots.Length);
            return new ActionBarLayout(all, expanded);
        }

        public static byte[] Encode(ActionBarLayout layout)
        {
            var bytes = new byte[ActionBarLayout.BODY_SIZE];
            ActionBarLayoutBodyCodec.Write(bytes, in layout);
            return bytes;
        }

        public static ActionBarLayout Decode(byte[] bytes)
        {
            Assert.IsNotNull(bytes, "the column holds a layout");
            Assert.IsTrue(ActionBarLayoutBodyCodec.TryDecode(bytes, out ActionBarLayout layout));
            return layout;
        }

        public static T Complete<T>(Task<T> task)
        {
            Assert.IsTrue(task.Wait(WAIT_MS), "The task did not complete within 5 s.");
            return task.Result;
        }

        public static void Complete(Task task)
        {
            Assert.IsTrue(task.Wait(WAIT_MS), "The task did not complete within 5 s.");
        }

        /// <summary>A record of the warrior class with the given name, saved layout column and bag.</summary>
        public static CharacterRecord MakeSeed(CharacterID id, string name, byte[] layout, params (int Slot, uint Item, int Count)[] bag)
        {
            CharacterRecord r = CharacterStubDefaults.CreateRecord(ACCOUNT, id, WARRIOR);
            r.CharacterName = name;
            r.LastZoneID = ZONE;
            r.ActionBarLayout = layout;
            foreach ((int slot, uint item, int count) in bag)
            {
                r.InventorySlots[slot] = new ItemID(item);
                r.InventoryItemCounts[slot] = count;
            }

            return r;
        }

        public static (ItemID[] Items, int[] Counts) Bag(params (int Slot, uint Item, int Count)[] entries)
        {
            var items = new ItemID[InventoryConstants.INVENTORY_SLOT_COUNT];
            var counts = new int[InventoryConstants.INVENTORY_SLOT_COUNT];
            foreach ((int slot, uint item, int count) in entries)
            {
                items[slot] = new ItemID(item);
                counts[slot] = count;
            }

            return (items, counts);
        }

        public static ClassRegistry BuildRegistry()
        {
            var registry = new ClassRegistry();
            registry.RegisterClass(WARRIOR, Def(SKILL_L1, SKILL_L5, SKILL_L10));
            registry.RegisterClass(OTHER_CLASS, Def(OTHER_CLASS_SKILL));
            registry.RegisterClass(MANY_SKILLS_CLASS, Def(100u, 101u, 102u, 103u, 104u, 105u, 106u, 107u, 108u));
            // Authored order is NOT unlock order: 41 unlocks at 5, 40 at 1.
            registry.RegisterClass(ORDERED_CLASS, Def(41u, 40u));
            return registry;
        }

        private static ClassDefinition Def(params uint[] skills) => new ClassDefinition(2, 1, 1, 0, 1, skills);

        /// <summary>Skill roster fake: id to unlock level.</summary>
        public sealed class FakeSkillSource : ISkillDefinitionSource
        {
            private readonly Dictionary<uint, int> _unlock = new Dictionary<uint, int>
            {
                { SKILL_L1, 1 }, { SKILL_L5, 5 }, { SKILL_L10, 10 }, { OTHER_CLASS_SKILL, 1 },
                { 100u, 1 }, { 101u, 1 }, { 102u, 1 }, { 103u, 1 }, { 104u, 1 }, { 105u, 1 }, { 106u, 1 }, { 107u, 1 }, { 108u, 1 },
                { 41u, 5 }, { 40u, 1 },
            };

            public bool TryGetDefinition(SkillID id, out SkillDefinition definition)
            {
                if (_unlock.TryGetValue(id.Value, out int level))
                {
                    definition = new SkillDefinition { ID = id.Value, UnlockLevel = level };
                    return true;
                }

                definition = default;
                return false;
            }
        }

#nullable enable
        /// <summary>An item database whose lookups throw, for the "never fails the load" case.</summary>
        public sealed class ThrowingItemDatabase : IItemDatabase
        {
            public bool IsReady => true;

            public event Action OnDatabaseReady { add { } remove { } }

            public ItemDefinition? GetItem(ItemID id) => throw new InvalidOperationException("item database failure (test)");

            public bool TryGetItem(ItemID id, out ItemDefinition? item) => throw new InvalidOperationException("item database failure (test)");

            public IReadOnlyList<ItemDefinition> GetItemsByCategory(ItemCategory category) => throw new InvalidOperationException("item database failure (test)");
        }
#nullable restore

        /// <summary>One complete set of live systems plus the service over them (as the SaveSession fixture builds it).</summary>
        public sealed class Rig
        {
            public CharacterPersistenceService Service;
            public ActionBarLayoutStore Layouts;
            public EntityID Entity;
            public RecordingInventory Inventory;

            public static Rig Create(ICharacterRecordStore store, Func<DateTime> clock, IItemDatabase items, bool wireLayout)
            {
                ClassRegistry registry = BuildRegistry();
                var thresholds = new int[62];
                thresholds[58] = 100;
                thresholds[59] = 200;
                thresholds[60] = 300;
                thresholds[61] = int.MaxValue;
                var leveling = new LevelingService(thresholds, registry);
                IronGrind.CharacterStats.CharacterStats stats = CharacterStatsFixture.CreateWithLeveling(leveling);
                leveling.AttachCharacterStats(stats);
                var rig = new Rig { Entity = CharacterStatsFixture.PlayerEntityId };
                var inventory = new RecordingInventory { ExportResult = InventorySnapshot.Empty };
                rig.Inventory = inventory;
                var currency = new CurrencySystem();
                var zones = new FakeZoneLocator();
                var queue = new CharacterWriteQueue();
                TimeSpan timeout = TimeSpan.FromSeconds(5);
                if (wireLayout)
                {
                    rig.Layouts = new ActionBarLayoutStore();
                    rig.Service = new CharacterPersistenceService(store, stats, leveling, inventory, currency, new FakeEquipmentService(),
                        zones, queue, clock, timeout, rig.Layouts, new ActionBarLayoutResolver(registry, new FakeSkillSource(), items));
                }
                else
                {
                    rig.Service = new CharacterPersistenceService(store, stats, leveling, inventory, currency, new FakeEquipmentService(),
                        zones, queue, clock, timeout);
                }

                return rig;
            }

            /// <summary>LoadCharacter then ApplyLoadedRecord; the load code of the apply step.</summary>
            public CharacterLoadCode Load(CharacterID id)
            {
                CharacterLoadResult result = Complete(Service.LoadCharacter(id, ACCOUNT, CancellationToken.None));
                Assert.AreEqual(CharacterLoadCode.Success, result.Code);
                return Service.ApplyLoadedRecord(Entity, result.Record);
            }

            public ActionBarLayout Held(CharacterID id)
            {
                Assert.IsTrue(Layouts.TryGet(id, out ActionBarLayout layout), "the store holds a layout");
                return layout;
            }
        }
    }

    /// <summary>
    /// Combat UI Story 002 (no database): the load step 5b resolver (first-fill, validation), the service's load, save and
    /// release wiring over the in-memory record store. ACs 2-7 of the story; AC-1 is in the database fixture below.
    /// </summary>
    [TestFixture]
    internal sealed class ActionBarLayout_Persistence_Tests
    {
        private static readonly DateTime T1 = new DateTime(2026, 11, 30, 8, 0, 0, DateTimeKind.Utc);
        private static readonly CharacterID CHAR_A = new CharacterID(101u);

        private MvpItemFixture _items;
        private InMemoryCharacterRecordStore _store;

        [SetUp]
        public void SetUp()
        {
            _items = new MvpItemFixture();
            _store = new InMemoryCharacterRecordStore(() => T1);
        }

        [TearDown]
        public void TearDown()
        {
            _items.Dispose();
        }

        private ActionBarLayoutResolver Resolver() =>
            new ActionBarLayoutResolver(ActionBarPersistenceKit.BuildRegistry(), new ActionBarPersistenceKit.FakeSkillSource(), _items.Database);

        private ActionBarPersistenceKit.Rig Rig(bool wired = true) =>
            ActionBarPersistenceKit.Rig.Create(_store, () => T1, _items.Database, wired);

        private CharacterRecord Stored() => ActionBarPersistenceKit.Complete(_store.FetchAsync(CHAR_A, CancellationToken.None));

        private void Seed(byte[] layout, params (int Slot, uint Item, int Count)[] bag)
        {
            Assert.IsTrue(ActionBarPersistenceKit.Complete(_store.InsertAsync(
                ActionBarPersistenceKit.MakeSeed(CHAR_A, "Brann", layout, bag), CancellationToken.None)));
        }

        private static void ExpectWarning(string pattern) => LogAssert.Expect(LogType.Warning, new Regex(pattern));

        // ------------------------------------------------------------ AC-2 first-fill (resolver)

        [Test]
        public void test_first_fill_qa_case_skill_then_hp_then_mp_by_magnitude()
        {
            (ItemID[] items, int[] counts) = ActionBarPersistenceKit.Bag(
                (0, ActionBarPersistenceKit.HP_SMALL, 5), (1, ActionBarPersistenceKit.MP_SMALL, 3), (2, ActionBarPersistenceKit.HP_MEDIUM, 1));

            ActionBarLayoutResolution r = Resolver().Resolve(CHAR_A, ActionBarPersistenceKit.WARRIOR, 1, null, items, counts);

            Assert.IsTrue(r.FirstFilled);
            Assert.AreEqual(0, r.CorrectionCount);
            Assert.IsFalse(r.Layout.BarIsExpanded);
            Assert.AreEqual(ActionBarPersistenceKit.Skill(ActionBarPersistenceKit.SKILL_L1), r.Layout[0]);
            Assert.AreEqual(ActionBarPersistenceKit.Potion(ActionBarPersistenceKit.HP_SMALL), r.Layout[1]);
            Assert.AreEqual(ActionBarPersistenceKit.Potion(ActionBarPersistenceKit.HP_MEDIUM), r.Layout[2]);
            Assert.AreEqual(ActionBarPersistenceKit.Potion(ActionBarPersistenceKit.MP_SMALL), r.Layout[3]);
            for (int i = 4; i < ActionBarLayout.SLOT_COUNT; i++)
            {
                Assert.AreEqual(ActionSlot.Empty, r.Layout[i], "slot " + i);
            }
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_first_fill_locked_skills_are_not_placed()
        {
            ActionBarLayoutResolution r = Resolver().Resolve(CHAR_A, ActionBarPersistenceKit.WARRIOR, 1, null, null, null);

            Assert.AreEqual(ActionBarPersistenceKit.Skill(ActionBarPersistenceKit.SKILL_L1), r.Layout[0]);
            for (int i = 1; i < ActionBarLayout.SLOT_COUNT; i++)
            {
                Assert.AreEqual(ActionSlot.Empty, r.Layout[i], "slot " + i);
            }
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_first_fill_skills_follow_unlock_level_not_authored_order()
        {
            ActionBarLayoutResolution r = Resolver().Resolve(CHAR_A, ActionBarPersistenceKit.ORDERED_CLASS, 5, null, null, null);

            Assert.AreEqual(ActionBarPersistenceKit.Skill(40u), r.Layout[0]);
            Assert.AreEqual(ActionBarPersistenceKit.Skill(41u), r.Layout[1]);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_first_fill_nine_unlocked_skills_fill_eight_slots_and_no_potion()
        {
            (ItemID[] items, int[] counts) = ActionBarPersistenceKit.Bag((0, ActionBarPersistenceKit.HP_SMALL, 5));

            ActionBarLayoutResolution r = Resolver().Resolve(CHAR_A, ActionBarPersistenceKit.MANY_SKILLS_CLASS, 1, null, items, counts);

            for (int i = 0; i < ActionBarLayout.SLOT_COUNT; i++)
            {
                Assert.AreEqual(ActionBarPersistenceKit.Skill(100u + (uint)i), r.Layout[i], "slot " + i);
            }
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_first_fill_duplicate_stacks_empty_stacks_and_non_restorers_are_skipped()
        {
            (ItemID[] items, int[] counts) = ActionBarPersistenceKit.Bag(
                (0, ActionBarPersistenceKit.HP_SMALL, 3), (1, ActionBarPersistenceKit.HP_SMALL, 2),
                (2, ActionBarPersistenceKit.HP_MEDIUM, 0), (3, ActionBarPersistenceKit.SCROLL, 2), (4, 1u, 1));

            ActionBarLayoutResolution r = Resolver().Resolve(CHAR_A, ActionBarPersistenceKit.OTHER_CLASS, 1, null, items, counts);

            Assert.AreEqual(ActionBarPersistenceKit.Skill(ActionBarPersistenceKit.OTHER_CLASS_SKILL), r.Layout[0]);
            Assert.AreEqual(ActionBarPersistenceKit.Potion(ActionBarPersistenceKit.HP_SMALL), r.Layout[1]);
            Assert.AreEqual(ActionSlot.Empty, r.Layout[2]);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_first_fill_level_zero_places_no_skills()
        {
            ActionBarLayoutResolution r = Resolver().Resolve(CHAR_A, ActionBarPersistenceKit.WARRIOR, 0, null, null, null);

            Assert.IsTrue(r.FirstFilled);
            Assert.AreEqual(ActionBarLayout.Default, r.Layout);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_first_fill_skill_missing_from_roster_is_skipped()
        {
            const uint UNDEFINED_SKILL = 999u;
            var registry = new ClassRegistry();
            registry.RegisterClass(ActionBarPersistenceKit.WARRIOR,
                new ClassDefinition(2, 1, 1, 0, 1, new uint[] { UNDEFINED_SKILL, ActionBarPersistenceKit.SKILL_L1 }));
            var resolver = new ActionBarLayoutResolver(registry, new ActionBarPersistenceKit.FakeSkillSource(), _items.Database);

            ActionBarLayoutResolution r = resolver.Resolve(CHAR_A, ActionBarPersistenceKit.WARRIOR, 1, null, null, null);

            Assert.AreEqual(ActionBarPersistenceKit.Skill(ActionBarPersistenceKit.SKILL_L1), r.Layout[0]);
            Assert.AreEqual(ActionSlot.Empty, r.Layout[1]);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_first_fill_hp_potions_order_small_medium_large_then_mp()
        {
            const uint HP_LARGE = 31u;
            (ItemID[] items, int[] counts) = ActionBarPersistenceKit.Bag(
                (0, ActionBarPersistenceKit.MP_SMALL, 3), (1, HP_LARGE, 1), (2, ActionBarPersistenceKit.HP_MEDIUM, 1), (3, ActionBarPersistenceKit.HP_SMALL, 5));

            ActionBarLayoutResolution r = Resolver().Resolve(CHAR_A, ActionBarPersistenceKit.OTHER_CLASS, 1, null, items, counts);

            Assert.AreEqual(ActionBarPersistenceKit.Skill(ActionBarPersistenceKit.OTHER_CLASS_SKILL), r.Layout[0]);
            Assert.AreEqual(ActionBarPersistenceKit.Potion(ActionBarPersistenceKit.HP_SMALL), r.Layout[1]);
            Assert.AreEqual(ActionBarPersistenceKit.Potion(ActionBarPersistenceKit.HP_MEDIUM), r.Layout[2]);
            Assert.AreEqual(ActionBarPersistenceKit.Potion(HP_LARGE), r.Layout[3]);
            Assert.AreEqual(ActionBarPersistenceKit.Potion(ActionBarPersistenceKit.MP_SMALL), r.Layout[4]);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_first_fill_empty_twenty_slot_bag_places_only_skills()
        {
            var items = new ItemID[InventoryConstants.INVENTORY_SLOT_COUNT];
            var counts = new int[InventoryConstants.INVENTORY_SLOT_COUNT];

            ActionBarLayoutResolution r = Resolver().Resolve(CHAR_A, ActionBarPersistenceKit.WARRIOR, 1, null, items, counts);

            Assert.AreEqual(ActionBarPersistenceKit.Skill(ActionBarPersistenceKit.SKILL_L1), r.Layout[0]);
            for (int i = 1; i < ActionBarLayout.SLOT_COUNT; i++)
            {
                Assert.AreEqual(ActionSlot.Empty, r.Layout[i], "slot " + i);
            }

            LogAssert.NoUnexpectedReceived();
        }

        // ------------------------------------------------------------ AC-3 validation (resolver)

        [Test]
        public void test_validation_potion_slot_holding_a_non_consumable_item_is_reset()
        {
            ActionBarLayout saved = ActionBarPersistenceKit.Layout(false, ActionBarPersistenceKit.Potion(MvpItemFixture.BRONZE_SWORD));
            ExpectWarning("slot 0 reset to Empty");

            ActionBarLayoutResolution r = Resolver().Resolve(
                CHAR_A, ActionBarPersistenceKit.WARRIOR, 1, ActionBarPersistenceKit.Encode(saved), null, null);

            Assert.AreEqual(ActionSlot.Empty, r.Layout[0]);
            Assert.AreEqual(1, r.CorrectionCount);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_validation_qa_case_corrects_three_slots_and_keeps_locked_skill_and_zero_stock_potion()
        {
            ActionBarLayout saved = ActionBarPersistenceKit.Layout(true,
                ActionBarPersistenceKit.Skill(ActionBarPersistenceKit.SKILL_L1),
                ActionBarPersistenceKit.Skill(ActionBarPersistenceKit.OTHER_CLASS_SKILL),
                ActionSlot.Empty,
                ActionBarPersistenceKit.Potion(ActionBarPersistenceKit.HP_SMALL),
                ActionBarPersistenceKit.Potion(ActionBarPersistenceKit.REMOVED_ITEM),
                ActionBarPersistenceKit.Potion(ActionBarPersistenceKit.SCROLL),
                ActionBarPersistenceKit.Skill(ActionBarPersistenceKit.SKILL_L10),
                ActionBarPersistenceKit.Potion(ActionBarPersistenceKit.HP_MEDIUM));
            ExpectWarning("slot 1 reset to Empty");
            ExpectWarning("slot 4 reset to Empty");
            ExpectWarning("slot 5 reset to Empty");

            ActionBarLayoutResolution r = Resolver().Resolve(
                CHAR_A, ActionBarPersistenceKit.WARRIOR, 1, ActionBarPersistenceKit.Encode(saved), null, null);

            Assert.IsFalse(r.FirstFilled);
            Assert.AreEqual(3, r.CorrectionCount);
            Assert.AreEqual(ActionSlot.Empty, r.Layout[1]);
            Assert.AreEqual(ActionSlot.Empty, r.Layout[4]);
            Assert.AreEqual(ActionSlot.Empty, r.Layout[5]);
            Assert.AreEqual(saved[0], r.Layout[0]);
            Assert.AreEqual(saved[3], r.Layout[3]);
            Assert.AreEqual(saved[6], r.Layout[6], "a locked skill of the class is kept");
            Assert.AreEqual(saved[7], r.Layout[7], "a potion with no stock is kept");
            Assert.IsTrue(r.Layout.BarIsExpanded);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_validation_valid_layout_is_returned_unchanged_without_warnings()
        {
            ActionBarLayout saved = ActionBarPersistenceKit.Layout(true,
                ActionBarPersistenceKit.Skill(ActionBarPersistenceKit.SKILL_L1), ActionBarPersistenceKit.Potion(ActionBarPersistenceKit.MP_SMALL));

            ActionBarLayoutResolution r = Resolver().Resolve(
                CHAR_A, ActionBarPersistenceKit.WARRIOR, 1, ActionBarPersistenceKit.Encode(saved), null, null);

            Assert.AreEqual(0, r.CorrectionCount);
            Assert.IsFalse(r.FirstFilled);
            Assert.AreEqual(saved, r.Layout);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_validation_flag_byte_two_gives_collapsed_bar_and_keeps_slots()
        {
            byte[] bytes = ActionBarPersistenceKit.Encode(ActionBarPersistenceKit.Layout(true, ActionBarPersistenceKit.Skill(ActionBarPersistenceKit.SKILL_L1)));
            bytes[ActionBarLayout.BODY_SIZE - 1] = 2;
            ExpectWarning("invalid expanded flag");

            ActionBarLayoutResolution r = Resolver().Resolve(CHAR_A, ActionBarPersistenceKit.WARRIOR, 1, bytes, null, null);

            Assert.IsFalse(r.Layout.BarIsExpanded);
            Assert.AreEqual(1, r.CorrectionCount);
            Assert.AreEqual(ActionBarPersistenceKit.Skill(ActionBarPersistenceKit.SKILL_L1), r.Layout[0]);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_validation_structurally_invalid_slots_become_empty()
        {
            byte[] bytes = ActionBarPersistenceKit.Encode(ActionBarPersistenceKit.Layout(false,
                ActionBarPersistenceKit.Skill(ActionBarPersistenceKit.SKILL_L1), ActionBarPersistenceKit.Skill(ActionBarPersistenceKit.SKILL_L1)));
            bytes[0] = 7;
            bytes[2 * 5 + 1] = 1;
            ExpectWarning("slot 0 reset to Empty");
            ExpectWarning("slot 2 reset to Empty");

            ActionBarLayoutResolution r = Resolver().Resolve(CHAR_A, ActionBarPersistenceKit.WARRIOR, 1, bytes, null, null);

            Assert.AreEqual(2, r.CorrectionCount);
            Assert.AreEqual(ActionSlot.Empty, r.Layout[0]);
            Assert.AreEqual(ActionSlot.Empty, r.Layout[2]);
            Assert.AreEqual(ActionBarPersistenceKit.Skill(ActionBarPersistenceKit.SKILL_L1), r.Layout[1]);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_validation_wrong_length_column_gives_all_empty_with_one_warning()
        {
            ExpectWarning("has 40 bytes");

            ActionBarLayoutResolution r = Resolver().Resolve(CHAR_A, ActionBarPersistenceKit.WARRIOR, 1, new byte[40], null, null);

            Assert.AreEqual(ActionBarLayout.Default, r.Layout);
            Assert.AreEqual(1, r.CorrectionCount);
            Assert.IsFalse(r.FirstFilled);
            LogAssert.NoUnexpectedReceived();
        }

        // ------------------------------------------------------------ AC-4 never fails the load

        [Test]
        public void test_load_with_all_0xFF_column_succeeds_with_all_empty_collapsed_bar()
        {
            var bytes = new byte[ActionBarLayout.BODY_SIZE];
            for (int i = 0; i < bytes.Length; i++)
            {
                bytes[i] = 0xFF;
            }

            Seed(bytes);
            ActionBarPersistenceKit.Rig rig = Rig();
            for (int i = 0; i < ActionBarLayout.SLOT_COUNT; i++)
            {
                ExpectWarning("slot " + i + " reset to Empty");
            }

            ExpectWarning("invalid expanded flag");

            CharacterLoadCode code = rig.Load(CHAR_A);

            Assert.AreEqual(CharacterLoadCode.Success, code);
            Assert.AreEqual(ActionBarLayout.Default, rig.Held(CHAR_A));
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_load_with_throwing_item_database_still_succeeds_with_all_empty()
        {
            Seed(ActionBarPersistenceKit.Encode(ActionBarPersistenceKit.Layout(true, ActionBarPersistenceKit.Potion(ActionBarPersistenceKit.HP_SMALL))));
            ActionBarPersistenceKit.Rig rig = ActionBarPersistenceKit.Rig.Create(
                _store, () => T1, new ActionBarPersistenceKit.ThrowingItemDatabase(), true);
            LogAssert.Expect(LogType.Error, new Regex("Action bar layout step failed"));

            CharacterLoadCode code = rig.Load(CHAR_A);

            Assert.AreEqual(CharacterLoadCode.Success, code);
            Assert.AreEqual(ActionBarLayout.Default, rig.Held(CHAR_A));
        }

        // ------------------------------------------------------------ AC-5 save round trip

        [Test]
        public void test_save_session_clean_logout_then_reload_returns_the_changed_layout()
        {
            Seed(null);
            ActionBarPersistenceKit.Rig rig = Rig();
            Assert.AreEqual(CharacterLoadCode.Success, rig.Load(CHAR_A));
            ActionBarLayout changed = ActionBarPersistenceKit.Layout(true,
                ActionSlot.Empty, ActionBarPersistenceKit.Potion(ActionBarPersistenceKit.MP_SMALL), ActionBarPersistenceKit.Skill(ActionBarPersistenceKit.SKILL_L10));
            rig.Layouts.Set(CHAR_A, changed);

            CharacterSaveResult saved = ActionBarPersistenceKit.Complete(rig.Service.SaveSession(CHAR_A, SessionEndReason.CleanLogout, CancellationToken.None));
            rig.Service.ReleaseSession(CHAR_A, out _);
            Assert.AreEqual(CharacterSaveResult.Success, saved);
            Assert.AreEqual(CharacterLoadCode.Success, rig.Load(CHAR_A));

            Assert.AreEqual(changed, rig.Held(CHAR_A));
            Assert.AreEqual(changed, ActionBarPersistenceKit.Decode(Stored().ActionBarLayout));
        }

        [Test]
        public void test_save_irreversible_outcome_level_up_then_reload_returns_the_changed_layout()
        {
            Seed(null);
            ActionBarPersistenceKit.Rig rig = Rig();
            Assert.AreEqual(CharacterLoadCode.Success, rig.Load(CHAR_A));
            ActionBarLayout changed = ActionBarPersistenceKit.Layout(false,
                ActionBarPersistenceKit.Skill(ActionBarPersistenceKit.SKILL_L5), ActionSlot.Empty, ActionBarPersistenceKit.Potion(ActionBarPersistenceKit.HP_MEDIUM));
            rig.Layouts.Set(CHAR_A, changed);

            CharacterSaveResult saved = ActionBarPersistenceKit.Complete(
                rig.Service.SaveIrreversibleOutcome(CHAR_A, IrreversibleOutcomeTrigger.LevelUp, CancellationToken.None));
            rig.Service.ReleaseSession(CHAR_A, out _);
            Assert.AreEqual(CharacterSaveResult.Success, saved);
            Assert.AreEqual(CharacterLoadCode.Success, rig.Load(CHAR_A));

            Assert.AreEqual(changed, rig.Held(CHAR_A));
        }

        // ------------------------------------------------------------ AC-6 ghost / TTL saves

        [Test]
        public void test_save_session_with_hp_override_ghost_path_persists_the_layout_held_at_disconnect()
        {
            Seed(null);
            ActionBarPersistenceKit.Rig rig = Rig();
            Assert.AreEqual(CharacterLoadCode.Success, rig.Load(CHAR_A));
            ActionBarLayout atDisconnect = ActionBarPersistenceKit.Layout(true, ActionBarPersistenceKit.Potion(ActionBarPersistenceKit.HP_SMALL));
            rig.Layouts.Set(CHAR_A, atDisconnect);

            CharacterSaveResult saved = ActionBarPersistenceKit.Complete(
                rig.Service.SaveSession(CHAR_A, SessionEndReason.GhostDeath, 123f, CancellationToken.None));

            Assert.AreEqual(CharacterSaveResult.Success, saved);
            CharacterRecord stored = Stored();
            Assert.AreEqual(123f, stored.CurrentHP, "the override path ran");
            Assert.AreEqual(atDisconnect, ActionBarPersistenceKit.Decode(stored.ActionBarLayout));
        }

        [Test]
        public void test_save_session_ttl_expiry_persists_the_layout()
        {
            Seed(null);
            ActionBarPersistenceKit.Rig rig = Rig();
            Assert.AreEqual(CharacterLoadCode.Success, rig.Load(CHAR_A));
            ActionBarLayout held = ActionBarPersistenceKit.Layout(false, ActionSlot.Empty, ActionBarPersistenceKit.Skill(ActionBarPersistenceKit.SKILL_L1));
            rig.Layouts.Set(CHAR_A, held);

            ActionBarPersistenceKit.Complete(rig.Service.SaveSession(CHAR_A, SessionEndReason.SessionTTLExpiry, CancellationToken.None));

            Assert.AreEqual(held, ActionBarPersistenceKit.Decode(Stored().ActionBarLayout));
        }

        // ------------------------------------------------------------ AC-7 no refill, dirty write

        [Test]
        public void test_first_filled_layout_is_written_by_the_next_save_and_a_cleared_slot_is_not_refilled()
        {
            Seed(null, (0, ActionBarPersistenceKit.HP_SMALL, 5));
            ActionBarPersistenceKit.Rig rig = Rig();
            Assert.AreEqual(CharacterLoadCode.Success, rig.Load(CHAR_A));
            ActionBarLayout firstFill = rig.Held(CHAR_A);
            Assert.AreEqual(ActionBarPersistenceKit.Skill(ActionBarPersistenceKit.SKILL_L1), firstFill[0]);
            Assert.AreEqual(ActionBarPersistenceKit.Potion(ActionBarPersistenceKit.HP_SMALL), firstFill[1]);
            Assert.IsNull(Stored().ActionBarLayout, "nothing is written before a save");

            ActionBarPersistenceKit.Complete(rig.Service.SaveSession(CHAR_A, SessionEndReason.CleanLogout, CancellationToken.None));
            rig.Service.ReleaseSession(CHAR_A, out _);
            Assert.AreEqual(firstFill, ActionBarPersistenceKit.Decode(Stored().ActionBarLayout), "first-fill written by the next save");

            // Second login: clear S1 (its skill is still unlocked, so a refill would put it back), save, log in again.
            Assert.AreEqual(CharacterLoadCode.Success, rig.Load(CHAR_A));
            ActionBarLayout cleared = ActionBarPersistenceKit.Layout(false, ActionSlot.Empty, firstFill[1]);
            rig.Layouts.Set(CHAR_A, cleared);
            ActionBarPersistenceKit.Complete(rig.Service.SaveSession(CHAR_A, SessionEndReason.CleanLogout, CancellationToken.None));
            rig.Service.ReleaseSession(CHAR_A, out _);
            Assert.AreEqual(CharacterLoadCode.Success, rig.Load(CHAR_A));

            Assert.AreEqual(ActionSlot.Empty, rig.Held(CHAR_A)[0]);
            Assert.AreEqual(cleared, rig.Held(CHAR_A));
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_load_correction_is_written_empty_by_the_next_save()
        {
            Seed(ActionBarPersistenceKit.Encode(ActionBarPersistenceKit.Layout(false,
                ActionBarPersistenceKit.Skill(ActionBarPersistenceKit.SKILL_L1), ActionBarPersistenceKit.Skill(ActionBarPersistenceKit.OTHER_CLASS_SKILL))));
            ActionBarPersistenceKit.Rig rig = Rig();
            ExpectWarning("slot 1 reset to Empty");
            Assert.AreEqual(CharacterLoadCode.Success, rig.Load(CHAR_A));

            ActionBarPersistenceKit.Complete(rig.Service.SaveSession(CHAR_A, SessionEndReason.CleanLogout, CancellationToken.None));

            ActionBarLayout stored = ActionBarPersistenceKit.Decode(Stored().ActionBarLayout);
            Assert.AreEqual(ActionSlot.Empty, stored[1]);
            Assert.AreEqual(ActionBarPersistenceKit.Skill(ActionBarPersistenceKit.SKILL_L1), stored[0]);
            LogAssert.NoUnexpectedReceived();
        }

        // ------------------------------------------------------------ reload paths (review fixes)

        [Test]
        public void test_apply_loaded_record_failing_at_inventory_step_leaves_no_layout_entry()
        {
            Seed(null);
            ActionBarPersistenceKit.Rig rig = Rig();
            rig.Inventory.ImportResult = false;

            CharacterLoadCode code = rig.Load(CHAR_A);

            Assert.AreEqual(CharacterLoadCode.InventoryNotRestored, code);
            Assert.IsFalse(rig.Layouts.TryGet(CHAR_A, out _));
        }

        [Test]
        public void test_reload_failing_at_inventory_step_drops_the_previous_layout()
        {
            Seed(null);
            ActionBarPersistenceKit.Rig rig = Rig();
            Assert.AreEqual(CharacterLoadCode.Success, rig.Load(CHAR_A));
            Assert.IsTrue(rig.Layouts.TryGet(CHAR_A, out _), "the first load holds an entry");
            rig.Inventory.ImportResult = false;

            CharacterLoadCode code = rig.Load(CHAR_A);

            Assert.AreEqual(CharacterLoadCode.InventoryNotRestored, code);
            Assert.IsFalse(rig.Layouts.TryGet(CHAR_A, out _), "the previous session's layout is dropped");
        }

        [Test]
        public void test_reload_of_loaded_character_replaces_the_held_layout()
        {
            ActionBarLayout layoutA = ActionBarPersistenceKit.Layout(false, ActionBarPersistenceKit.Skill(ActionBarPersistenceKit.SKILL_L1));
            ActionBarLayout layoutB = ActionBarPersistenceKit.Layout(true,
                ActionBarPersistenceKit.Skill(ActionBarPersistenceKit.SKILL_L5), ActionBarPersistenceKit.Potion(ActionBarPersistenceKit.MP_SMALL));
            Seed(ActionBarPersistenceKit.Encode(layoutA));
            ActionBarPersistenceKit.Rig rig = Rig();
            Assert.AreEqual(CharacterLoadCode.Success, rig.Load(CHAR_A));
            Assert.AreEqual(layoutA, rig.Held(CHAR_A));
            CharacterRecord reloaded = Stored();
            reloaded.ActionBarLayout = ActionBarPersistenceKit.Encode(layoutB);

            CharacterLoadCode code = rig.Service.ApplyLoadedRecord(rig.Entity, reloaded);

            Assert.AreEqual(CharacterLoadCode.Success, code);
            Assert.AreEqual(layoutB, rig.Held(CHAR_A));
        }

        [Test]
        public void test_first_filled_layout_cleared_potion_slot_is_not_refilled_when_bag_still_holds_potions()
        {
            Seed(null, (0, ActionBarPersistenceKit.HP_SMALL, 5));
            ActionBarPersistenceKit.Rig rig = Rig();
            rig.Inventory.ExportResult = new InventorySnapshot(new List<InventorySnapshotEntry>
            {
                new InventorySnapshotEntry(0, ActionBarPersistenceKit.HP_SMALL, 5, 0),
            });
            Assert.AreEqual(CharacterLoadCode.Success, rig.Load(CHAR_A));
            ActionBarLayout firstFill = rig.Held(CHAR_A);
            Assert.AreEqual(ActionBarPersistenceKit.Skill(ActionBarPersistenceKit.SKILL_L1), firstFill[0]);
            Assert.AreEqual(ActionBarPersistenceKit.Potion(ActionBarPersistenceKit.HP_SMALL), firstFill[1]);
            rig.Layouts.Set(CHAR_A, ActionBarPersistenceKit.Layout(false, firstFill[0]));
            ActionBarPersistenceKit.Complete(rig.Service.SaveSession(CHAR_A, SessionEndReason.CleanLogout, CancellationToken.None));
            rig.Service.ReleaseSession(CHAR_A, out _);
            Assert.AreEqual(5, Stored().InventoryItemCounts[0], "the saved bag still holds the potions");

            Assert.AreEqual(CharacterLoadCode.Success, rig.Load(CHAR_A));

            Assert.AreEqual(ActionSlot.Empty, rig.Held(CHAR_A)[1]);
            Assert.AreEqual(firstFill[0], rig.Held(CHAR_A)[0]);
            LogAssert.NoUnexpectedReceived();
        }

        // ------------------------------------------------------------ unwired service, release, record

        [Test]
        public void test_unwired_service_save_keeps_the_stored_layout()
        {
            byte[] original = ActionBarPersistenceKit.Encode(ActionBarPersistenceKit.Layout(true, ActionBarPersistenceKit.Skill(ActionBarPersistenceKit.SKILL_L1)));
            Seed(original);
            ActionBarPersistenceKit.Rig rig = Rig(wired: false);
            Assert.AreEqual(CharacterLoadCode.Success, rig.Load(CHAR_A));

            CharacterSaveResult saved = ActionBarPersistenceKit.Complete(rig.Service.SaveSession(CHAR_A, SessionEndReason.CleanLogout, CancellationToken.None));

            Assert.AreEqual(CharacterSaveResult.Success, saved);
            CollectionAssert.AreEqual(original, Stored().ActionBarLayout);
        }

        [Test]
        public void test_release_session_removes_the_store_entry()
        {
            Seed(null);
            ActionBarPersistenceKit.Rig rig = Rig();
            Assert.AreEqual(CharacterLoadCode.Success, rig.Load(CHAR_A));
            Assert.IsTrue(rig.Layouts.TryGet(CHAR_A, out _));

            rig.Service.ReleaseSession(CHAR_A, out _);

            Assert.IsFalse(rig.Layouts.TryGet(CHAR_A, out _));
        }

        [Test]
        public void test_record_clone_deep_copies_the_layout_and_keeps_null()
        {
            var withLayout = new CharacterRecord { ActionBarLayout = ActionBarPersistenceKit.Encode(ActionBarPersistenceKit.Layout(true, ActionBarPersistenceKit.Skill(3u))) };

            CharacterRecord copy = withLayout.Clone();

            Assert.AreNotSame(withLayout.ActionBarLayout, copy.ActionBarLayout);
            CollectionAssert.AreEqual(withLayout.ActionBarLayout, copy.ActionBarLayout);
            Assert.IsNull(new CharacterRecord().Clone().ActionBarLayout);
        }
    }

    /// <summary>
    /// Combat UI Story 002 against a real PostgreSQL (migration 005 applied): AC-1 and the store and service round trips.
    /// Explicit; run with -testFilter (tools/postgres/README.md). Each test starts and ends with its rows deleted.
    /// </summary>
    [TestFixture]
    [Explicit("Needs a local PostgreSQL and IRONGRIND_DEV_PG — tools/postgres/README.md")]
    [Category("Database")]
    internal sealed class ActionBarLayout_PersistenceDatabase_Tests
    {
        private const uint ID_A_RAW = 910001u;
        private static readonly CharacterID CHAR_A = new CharacterID(ID_A_RAW);
        private static readonly uint[] USED_IDS = { ID_A_RAW };

        // Migration 004 adds fk_character_records_account: a character row needs its account row. This fixture creates the
        // kit's account (ON CONFLICT keeps an existing one) and deletes only the row it marked with this username (TD-120).
        private const string TEST_ACCOUNT_USERNAME = "ab-layout-db-test";

        private string _connectionString;
        private IDisposable _dataSource;
        private ICharacterRecordStore _store;
        private MvpItemFixture _items;

        [SetUp]
        public void SetUp()
        {
            _connectionString = PgTestDatabase.ConnectionStringOrIgnore();
            PgTestDatabase.DeleteCharacters(_connectionString, USED_IDS);
            PgTestDatabase.Execute(_connectionString,
                "INSERT INTO accounts (account_id, username_lower, password_hash_phc) VALUES ("
                + ActionBarPersistenceKit.ACCOUNT.RawValue + ", '" + TEST_ACCOUNT_USERNAME + "', 'not-a-hash') ON CONFLICT (account_id) DO NOTHING");
            var created = NpgsqlRecordStoreTestAccess.CreateStoreWithOwnedDataSource(_connectionString);
            _store = created.Store;
            _dataSource = created.DataSource;
            _items = new MvpItemFixture();
        }

        [TearDown]
        public void TearDown()
        {
            if (_items != null)
            {
                _items.Dispose();
                _items = null;
            }

            if (_dataSource != null)
            {
                _dataSource.Dispose();
                _dataSource = null;
            }

            if (!string.IsNullOrEmpty(_connectionString))
            {
                PgTestDatabase.DeleteCharacters(_connectionString, USED_IDS);
                PgTestDatabase.Execute(_connectionString,
                    "DELETE FROM accounts WHERE account_id = " + ActionBarPersistenceKit.ACCOUNT.RawValue
                    + " AND username_lower = '" + TEST_ACCOUNT_USERNAME + "' AND NOT EXISTS "
                    + "(SELECT 1 FROM character_records WHERE account_id = " + ActionBarPersistenceKit.ACCOUNT.RawValue + ")");
            }
        }

        private CharacterRecord Fetch() => ActionBarPersistenceKit.Complete(_store.FetchAsync(CHAR_A, CancellationToken.None));

        private void InsertSeed(byte[] layout = null)
        {
            Assert.IsTrue(ActionBarPersistenceKit.Complete(_store.InsertAsync(
                ActionBarPersistenceKit.MakeSeed(CHAR_A, "AbLayoutDbOne", layout), CancellationToken.None)));
        }

        // The insert never writes the layout (CreateStub leaves the column NULL), so a stored layout is seeded with an update.
        private void SeedStoredLayout(byte[] layout)
        {
            InsertSeed();
            CharacterRecord record = Fetch();
            record.ActionBarLayout = layout;
            Assert.AreEqual(1, ActionBarPersistenceKit.Complete(_store.UpdateAsync(record, record.SaveVersion, CancellationToken.None)));
            CollectionAssert.AreEqual(layout, Fetch().ActionBarLayout, "seeded layout stored");
        }

        [Test]
        public void test_create_stub_leaves_the_action_bar_column_null()
        {
            var service = new CharacterPersistenceService(_store);

            ActionBarPersistenceKit.Complete(service.CreateStub(ActionBarPersistenceKit.ACCOUNT, CHAR_A, ActionBarPersistenceKit.WARRIOR, CancellationToken.None));

            Assert.AreEqual(1L, PgTestDatabase.ScalarLong(_connectionString,
                "SELECT count(*) FROM character_records WHERE character_id = " + ID_A_RAW + " AND action_bar_layout IS NULL"));
            Assert.IsNull(Fetch().ActionBarLayout);
        }

        [Test]
        public void test_update_with_a_41_byte_layout_round_trips_exactly()
        {
            InsertSeed();
            byte[] layout = ActionBarPersistenceKit.Encode(ActionBarPersistenceKit.Layout(true,
                ActionBarPersistenceKit.Skill(10u), ActionBarPersistenceKit.Potion(29u), ActionSlot.Empty, ActionBarPersistenceKit.Potion(32u)));
            CharacterRecord record = Fetch();
            record.ActionBarLayout = layout;

            int rows = ActionBarPersistenceKit.Complete(_store.UpdateAsync(record, record.SaveVersion, CancellationToken.None));

            Assert.AreEqual(1, rows);
            CollectionAssert.AreEqual(layout, Fetch().ActionBarLayout);
        }

        [Test]
        public void test_update_with_a_null_layout_keeps_the_stored_bytes()
        {
            InsertSeed();
            byte[] layout = ActionBarPersistenceKit.Encode(ActionBarPersistenceKit.Layout(false, ActionBarPersistenceKit.Skill(10u)));
            CharacterRecord record = Fetch();
            record.ActionBarLayout = layout;
            Assert.AreEqual(1, ActionBarPersistenceKit.Complete(_store.UpdateAsync(record, record.SaveVersion, CancellationToken.None)));
            CharacterRecord second = Fetch();
            second.ActionBarLayout = null;
            second.Level = 2;

            int rows = ActionBarPersistenceKit.Complete(_store.UpdateAsync(second, second.SaveVersion, CancellationToken.None));

            Assert.AreEqual(1, rows);
            CharacterRecord after = Fetch();
            Assert.AreEqual(2, after.Level, "the rest of the record was written");
            CollectionAssert.AreEqual(layout, after.ActionBarLayout);
        }

        [Test]
        public void test_check_constraint_rejects_a_column_of_the_wrong_length()
        {
            InsertSeed();

            Assert.Catch<System.Data.Common.DbException>(() => PgTestDatabase.Execute(_connectionString,
                "UPDATE character_records SET action_bar_layout = '\\x0102'::bytea WHERE character_id = " + ID_A_RAW));
        }

        [Test]
        public void test_service_round_trip_first_fill_save_then_cleared_slot_stays_empty()
        {
            InsertSeed();
            ActionBarPersistenceKit.Rig rig = ActionBarPersistenceKit.Rig.Create(_store, () => DateTime.UtcNow, _items.Database, true);
            Assert.AreEqual(CharacterLoadCode.Success, rig.Load(CHAR_A));
            ActionBarLayout firstFill = rig.Held(CHAR_A);
            Assert.AreEqual(ActionBarPersistenceKit.Skill(ActionBarPersistenceKit.SKILL_L1), firstFill[0]);

            Assert.AreEqual(CharacterSaveResult.Success,
                ActionBarPersistenceKit.Complete(rig.Service.SaveSession(CHAR_A, SessionEndReason.CleanLogout, CancellationToken.None)));
            rig.Service.ReleaseSession(CHAR_A, out _);
            Assert.AreEqual(firstFill, ActionBarPersistenceKit.Decode(Fetch().ActionBarLayout));

            Assert.AreEqual(CharacterLoadCode.Success, rig.Load(CHAR_A));
            ActionBarLayout cleared = ActionBarPersistenceKit.Layout(true);
            rig.Layouts.Set(CHAR_A, cleared);
            Assert.AreEqual(CharacterSaveResult.Success,
                ActionBarPersistenceKit.Complete(rig.Service.SaveSession(CHAR_A, SessionEndReason.CleanLogout, CancellationToken.None)));
            rig.Service.ReleaseSession(CHAR_A, out _);
            Assert.AreEqual(CharacterLoadCode.Success, rig.Load(CHAR_A));

            Assert.AreEqual(cleared, rig.Held(CHAR_A), "no refill, expanded flag restored");
        }

        [Test]
        public void test_save_with_a_40_byte_layout_is_rejected_and_stored_bytes_unchanged()
        {
            byte[] stored = ActionBarPersistenceKit.Encode(ActionBarPersistenceKit.Layout(true, ActionBarPersistenceKit.Skill(10u)));
            SeedStoredLayout(stored);
            CharacterRecord record = Fetch();
            record.ActionBarLayout = new byte[ActionBarLayout.BODY_SIZE - 1];

            Exception thrown = Assert.Catch(() =>
                ActionBarPersistenceKit.Complete(_store.UpdateAsync(record, record.SaveVersion, CancellationToken.None)));

            Exception inner = thrown is AggregateException aggregate ? aggregate.InnerException : thrown;
            Assert.IsInstanceOf<ArgumentException>(inner);
            CollectionAssert.AreEqual(stored, Fetch().ActionBarLayout);
        }

        [Test]
        public void test_unwired_service_save_keeps_the_stored_layout()
        {
            byte[] stored = ActionBarPersistenceKit.Encode(ActionBarPersistenceKit.Layout(true, ActionBarPersistenceKit.Skill(10u)));
            SeedStoredLayout(stored);
            ActionBarPersistenceKit.Rig rig = ActionBarPersistenceKit.Rig.Create(_store, () => DateTime.UtcNow, _items.Database, false);
            Assert.AreEqual(CharacterLoadCode.Success, rig.Load(CHAR_A));

            CharacterSaveResult saved = ActionBarPersistenceKit.Complete(
                rig.Service.SaveSession(CHAR_A, SessionEndReason.CleanLogout, CancellationToken.None));

            Assert.AreEqual(CharacterSaveResult.Success, saved);
            CollectionAssert.AreEqual(stored, Fetch().ActionBarLayout);
        }

        [Test]
        public void test_row_written_without_the_column_loads_with_first_fill()
        {
            PgTestDatabase.Execute(_connectionString,
                "INSERT INTO character_records (character_id, account_id, character_name, class_type) VALUES ("
                + ID_A_RAW + ", " + ActionBarPersistenceKit.ACCOUNT.RawValue + ", 'AbLayoutDbTwo', " + ActionBarPersistenceKit.WARRIOR + ")");
            Assert.IsNull(Fetch().ActionBarLayout, "a row written without the column reads NULL");
            ActionBarPersistenceKit.Rig rig = ActionBarPersistenceKit.Rig.Create(_store, () => DateTime.UtcNow, _items.Database, true);

            CharacterLoadCode code = rig.Load(CHAR_A);

            Assert.AreEqual(CharacterLoadCode.Success, code);
            Assert.AreEqual(ActionBarPersistenceKit.Skill(ActionBarPersistenceKit.SKILL_L1), rig.Held(CHAR_A)[0], "first-fill ran");
        }
    }
}
