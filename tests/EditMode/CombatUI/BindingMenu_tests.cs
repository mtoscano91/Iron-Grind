using System;
using System.Collections.Generic;
using IronGrind.CharacterStats;
using IronGrind.CombatUI;
using IronGrind.ItemDatabase;
using IronGrind.Networking;
using IronGrind.SkillSystem;
using IronGrind.Tests.EditMode.ItemDatabase;
using IronGrind.UI.CombatUI;
using NUnit.Framework;
using UnityEngine;

namespace IronGrind.Tests.EditMode.CombatUI
{
    /// <summary>
    /// Combat UI Story 008 (TR-cui-004; combat-ui.md CR-CUI-11 to 14, action-bar.md Component Inventory): binding menu
    /// content order (AC-2), two-tap select / bind / close (AC-3), caption text, placement clamp on each edge (AC-4),
    /// <see cref="LocalActionBarLayout.SetSlot"/> (AC-5) and the pop / menu motion curves.
    /// </summary>
    [TestFixture]
    internal sealed class BindingMenu_Tests
    {
        private const uint HP_S = 29u, HP_M = 30u, HP_L = 31u, MP_S = 32u, MP_M = 33u, MP_L = 34u;
        private const int S1 = 0, S3 = 2, S5 = 4, S6 = 5;
        private const int LOCKED_LEVEL = 12;

        private FakeCatalog _catalog;
        private FakeSkills _skills;
        private FakePotions _potions;
        private FakePresentation _presentation;
        private FakeItems _items;
        private BindingMenuModel _model;

        [SetUp]
        public void SetUp()
        {
            _catalog = new FakeCatalog();
            for (uint id = 1; id <= 10; id++) _catalog.Skills.Add(new SkillID(id));
            foreach (uint id in new[] { HP_S, HP_M, HP_L, MP_S, MP_M, MP_L }) _catalog.Potions.Add(new ItemID(id));
            _skills = new FakeSkills();
            _potions = new FakePotions();
            _presentation = new FakePresentation();
            _items = new FakeItems();
            _model = new BindingMenuModel();
        }

        [TearDown]
        public void TearDown() => _items.Dispose();

        // ---- Content (AC-2) ----

        [Test]
        public void test_binding_menu_lists_all_10_skills_in_unlock_order_with_ties_in_catalog_order()
        {
            _skills.Levels[new SkillID(3)] = 30;
            _skills.Levels[new SkillID(7)] = 5;
            _skills.Levels[new SkillID(8)] = 5;   // tie with 7: catalog order keeps 7 first

            _model.Open(S1, Layout(), _catalog, _skills, _potions);

            Assert.That(_model.SkillCount, Is.EqualTo(10));
            uint[] order = new uint[10];
            for (int i = 0; i < 10; i++) order[i] = _model.GetSkill(i).Value;
            Assert.That(order, Is.EqualTo(new uint[] { 1, 2, 4, 5, 6, 9, 10, 7, 8, 3 }));
        }

        [Test]
        public void test_binding_menu_locked_skills_are_listed_and_bindable()
        {
            _skills.Locked.Add(new SkillID(10));
            _skills.Levels[new SkillID(10)] = LOCKED_LEVEL;
            _model.Open(S1, Layout(), _catalog, _skills, _potions);
            int cell = CellOfSkill(10);

            _model.TapCell(cell, Layout());
            BindingMenuTap tap = _model.TapCell(cell, Layout());

            Assert.That(tap.Kind, Is.EqualTo(BindingMenuTapKind.Bind));
            Assert.That(tap.Binding, Is.EqualTo(Skill(10)));
        }

        [Test]
        public void test_binding_menu_qa_bag_lists_hp_s_and_hp_m_only_when_opened_elsewhere()
        {
            _potions.Stock[new ItemID(HP_S)] = 12;
            _potions.Stock[new ItemID(HP_M)] = 1;
            ActionBarLayout layout = Layout(s5: Potion(MP_M));

            _model.Open(S3, layout, _catalog, _skills, _potions);

            Assert.That(_model.PotionCount, Is.EqualTo(2));
            Assert.That(_model.GetPotion(0).RawValue, Is.EqualTo(HP_S));
            Assert.That(_model.GetPotionStock(0), Is.EqualTo(12));
            Assert.That(_model.GetPotion(1).RawValue, Is.EqualTo(HP_M));
            Assert.That(_model.GetPotionStock(1), Is.EqualTo(1));
            Assert.That(_model.ShowNoPotions, Is.False);
        }

        [Test]
        public void test_binding_menu_qa_bag_adds_the_slots_own_potion_at_0_in_catalog_order()
        {
            _potions.Stock[new ItemID(HP_S)] = 12;
            _potions.Stock[new ItemID(HP_M)] = 1;
            ActionBarLayout layout = Layout(s5: Potion(MP_M));

            _model.Open(S6, layout, _catalog, _skills, _potions);

            Assert.That(_model.PotionCount, Is.EqualTo(3));
            Assert.That(_model.GetPotion(2).RawValue, Is.EqualTo(MP_M));
            Assert.That(_model.GetPotionStock(2), Is.EqualTo(0));
        }

        [Test]
        public void test_binding_menu_hp_before_mp_small_to_large_in_catalog_order()
        {
            foreach (uint id in new[] { HP_S, HP_M, HP_L, MP_S, MP_M, MP_L }) _potions.Stock[new ItemID(id)] = 3;

            _model.Open(S1, Layout(), _catalog, _skills, _potions);

            Assert.That(_model.PotionCount, Is.EqualTo(6));
            for (int i = 0; i < 6; i++)
            {
                Assert.That(_model.GetPotion(i).RawValue, Is.EqualTo(_catalog.Potions[i].RawValue));
            }
        }

        [Test]
        public void test_binding_menu_empty_bag_shows_no_potions_message()
        {
            _model.Open(S1, Layout(), _catalog, _skills, _potions);

            Assert.That(_model.PotionCount, Is.EqualTo(0));
            Assert.That(_model.ShowNoPotions, Is.True);
        }

        [Test]
        public void test_binding_menu_own_potion_missing_from_catalog_is_still_offered()
        {
            const uint UNKNOWN_POTION = 9999u;
            ActionBarLayout layout = Layout(s0: Potion(UNKNOWN_POTION));

            _model.Open(S1, layout, _catalog, _skills, _potions);

            Assert.That(_model.PotionCount, Is.EqualTo(1));
            Assert.That(_model.GetPotion(0).RawValue, Is.EqualTo(UNKNOWN_POTION));
        }

        [Test]
        public void test_binding_menu_catalog_with_11_skills_lists_first_10()
        {
            _catalog.Skills.Add(new SkillID(11));

            _model.Open(S1, Layout(), _catalog, _skills, _potions);

            Assert.That(_model.SkillCount, Is.EqualTo(BindingMenuModel.MAX_SKILLS));
            Assert.That(CellOfSkill(11), Is.EqualTo(-1));
        }

        [Test]
        public void test_binding_menu_catalog_with_7_potions_lists_first_6()
        {
            const uint EXTRA_POTION = 35u;
            _catalog.Potions.Add(new ItemID(EXTRA_POTION));
            foreach (ItemID id in _catalog.Potions) _potions.Stock[id] = 1;

            _model.Open(S1, Layout(), _catalog, _skills, _potions);

            Assert.That(_model.PotionCount, Is.EqualTo(BindingMenuModel.MAX_POTIONS));
            Assert.That(_model.GetPotion(BindingMenuModel.MAX_POTIONS - 1).RawValue, Is.EqualTo(MP_L));
        }

        [Test]
        public void test_binding_menu_null_catalog_lists_show_nothing_and_no_potions_message()
        {
            var empty = new NullListCatalog();

            _model.Open(S1, Layout(), empty, _skills, _potions);

            Assert.That(_model.SkillCount, Is.EqualTo(0));
            Assert.That(_model.PotionCount, Is.EqualTo(0));
            Assert.That(_model.ShowNoPotions, Is.True);
        }

        [Test]
        public void test_binding_menu_potions_follow_catalog_order_not_sorted()
        {
            _catalog.Potions.Clear();
            foreach (uint id in new[] { MP_L, HP_S }) _catalog.Potions.Add(new ItemID(id));
            foreach (ItemID id in _catalog.Potions) _potions.Stock[id] = 1;

            _model.Open(S1, Layout(), _catalog, _skills, _potions);

            Assert.That(_model.GetPotion(0).RawValue, Is.EqualTo(MP_L));   // IBindingMenuCatalog contract: display order
            Assert.That(_model.GetPotion(1).RawValue, Is.EqualTo(HP_S));
        }

        [Test]
        public void test_binding_menu_open_rejects_slot_index_out_of_range()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => _model.Open(8, Layout(), _catalog, _skills, _potions));
            Assert.Throws<ArgumentOutOfRangeException>(() => _model.Open(-1, Layout(), _catalog, _skills, _potions));
        }

        // ---- Select / bind (AC-3) ----

        [Test]
        public void test_binding_menu_first_tap_selects_and_never_binds()
        {
            _model.Open(S1, Layout(), _catalog, _skills, _potions);

            BindingMenuTap tap = _model.TapCell(3, Layout());

            Assert.That(tap.Kind, Is.EqualTo(BindingMenuTapKind.Selected));
            Assert.That(_model.SelectedCell, Is.EqualTo(3));
        }

        [Test]
        public void test_binding_menu_tap_on_another_cell_moves_the_selection()
        {
            _model.Open(S1, Layout(), _catalog, _skills, _potions);
            _model.TapCell(3, Layout());

            BindingMenuTap tap = _model.TapCell(4, Layout());

            Assert.That(tap.Kind, Is.EqualTo(BindingMenuTapKind.Selected));
            Assert.That(_model.SelectedCell, Is.EqualTo(4));
        }

        [Test]
        public void test_binding_menu_second_tap_on_same_cell_binds_it()
        {
            _model.Open(S1, Layout(), _catalog, _skills, _potions);
            _model.TapCell(3, Layout());

            BindingMenuTap tap = _model.TapCell(3, Layout());

            Assert.That(tap.Kind, Is.EqualTo(BindingMenuTapKind.Bind));
            Assert.That(tap.Binding, Is.EqualTo(Skill(4)));
        }

        [Test]
        public void test_binding_menu_second_tap_on_the_slots_current_binding_closes_with_no_change()
        {
            ActionBarLayout layout = Layout(s0: Skill(4));
            _model.Open(S1, layout, _catalog, _skills, _potions);
            _model.TapCell(3, layout);

            BindingMenuTap tap = _model.TapCell(3, layout);

            Assert.That(tap.Kind, Is.EqualTo(BindingMenuTapKind.CloseNoChange));
        }

        [Test]
        public void test_binding_menu_potion_cell_binds_the_potion()
        {
            _potions.Stock[new ItemID(HP_M)] = 2;
            _model.Open(S3, Layout(), _catalog, _skills, _potions);
            int cell = BindingMenuModel.PotionCell(0);

            _model.TapCell(cell, Layout());
            BindingMenuTap tap = _model.TapCell(cell, Layout());

            Assert.That(tap.Kind, Is.EqualTo(BindingMenuTapKind.Bind));
            Assert.That(tap.Binding, Is.EqualTo(Potion(HP_M)));
        }

        [Test]
        public void test_binding_menu_tap_on_unlisted_cell_does_nothing()
        {
            _model.Open(S1, Layout(), _catalog, _skills, _potions);   // no potions listed

            BindingMenuTap tap = _model.TapCell(BindingMenuModel.PotionCell(0), Layout());

            Assert.That(tap.Kind, Is.EqualTo(BindingMenuTapKind.None));
            Assert.That(_model.SelectedCell, Is.EqualTo(-1));
        }

        [Test]
        public void test_binding_menu_empty_slot_clears_a_bound_slot()
        {
            ActionBarLayout layout = Layout(s0: Skill(1));
            _model.Open(S1, layout, _catalog, _skills, _potions);

            BindingMenuTap tap = _model.TapEmptySlot(layout);

            Assert.That(tap.Kind, Is.EqualTo(BindingMenuTapKind.Bind));
            Assert.That(tap.Binding, Is.EqualTo(ActionSlot.Empty));
        }

        [Test]
        public void test_binding_menu_empty_slot_on_empty_slot_closes_with_no_change()
        {
            _model.Open(S1, Layout(), _catalog, _skills, _potions);

            BindingMenuTap tap = _model.TapEmptySlot(Layout());

            Assert.That(tap.Kind, Is.EqualTo(BindingMenuTapKind.CloseNoChange));
        }

        [Test]
        public void test_binding_menu_taps_when_closed_do_nothing()
        {
            _model.Open(S1, Layout(), _catalog, _skills, _potions);
            _model.Close();

            Assert.That(_model.TapCell(0, Layout()).Kind, Is.EqualTo(BindingMenuTapKind.None));
            Assert.That(_model.TapEmptySlot(Layout()).Kind, Is.EqualTo(BindingMenuTapKind.None));
            Assert.That(_model.SlotIndex, Is.EqualTo(-1));
        }

        [Test]
        public void test_binding_menu_reopen_starts_with_no_selection()
        {
            _model.Open(S1, Layout(), _catalog, _skills, _potions);
            _model.TapCell(2, Layout());
            _model.Close();

            _model.Open(S1, Layout(), _catalog, _skills, _potions);

            Assert.That(_model.SelectedCell, Is.EqualTo(-1));
        }

        // ---- Server layout while open (AC-5) ----

        [Test]
        public void test_binding_menu_refresh_keeps_selection_while_listed()
        {
            _potions.Stock[new ItemID(HP_S)] = 5;
            _potions.Stock[new ItemID(HP_M)] = 5;
            _model.Open(S1, Layout(), _catalog, _skills, _potions);
            _model.TapCell(BindingMenuModel.PotionCell(1), Layout());   // HP M
            _potions.Stock[new ItemID(HP_S)] = 0;                         // HP S leaves the list: HP M shifts left

            _model.Refresh(Layout(), _catalog, _skills, _potions);

            Assert.That(_model.SelectedCell, Is.EqualTo(BindingMenuModel.PotionCell(0)));
            Assert.That(_model.SelectedBinding, Is.EqualTo(Potion(HP_M)));
        }

        [Test]
        public void test_binding_menu_refresh_drops_selection_when_no_longer_listed()
        {
            _potions.Stock[new ItemID(HP_S)] = 5;
            _model.Open(S1, Layout(), _catalog, _skills, _potions);
            _model.TapCell(BindingMenuModel.PotionCell(0), Layout());
            _potions.Stock[new ItemID(HP_S)] = 0;

            _model.Refresh(Layout(), _catalog, _skills, _potions);

            Assert.That(_model.SelectedCell, Is.EqualTo(-1));
            Assert.That(_model.ShowNoPotions, Is.True);
        }

        [Test]
        public void test_binding_menu_refresh_while_closed_does_nothing()
        {
            _model.Open(S1, Layout(), _catalog, _skills, _potions);
            _model.Close();
            _potions.Stock[new ItemID(HP_S)] = 5;

            _model.Refresh(Layout(), _catalog, _skills, _potions);

            Assert.That(_model.IsOpen, Is.False);
            Assert.That(_model.PotionCount, Is.EqualTo(0));
        }

        [Test]
        public void test_binding_menu_refresh_uses_new_layout_for_the_own_potion()
        {
            _model.Open(S1, Layout(), _catalog, _skills, _potions);

            _model.Refresh(Layout(s0: Potion(MP_L)), _catalog, _skills, _potions);

            Assert.That(_model.PotionCount, Is.EqualTo(1));
            Assert.That(_model.GetPotion(0).RawValue, Is.EqualTo(MP_L));
        }

        // ---- Caption ----

        [Test]
        public void test_binding_menu_caption_skill_unlocked_not_bound_is_name_only()
        {
            _presentation.Names[2] = "Bash";

            string caption = Caption(Skill(2), S1, Layout());

            Assert.That(caption, Is.EqualTo("Bash"));
        }

        [Test]
        public void test_binding_menu_caption_locked_skill_bound_elsewhere_shows_level_and_slot()
        {
            _presentation.Names[4] = "Whirlwind";
            _skills.Locked.Add(new SkillID(4));
            _skills.Levels[new SkillID(4)] = LOCKED_LEVEL;
            ActionBarLayout layout = Layout(s4: Skill(4));

            string caption = Caption(Skill(4), S1, layout);

            Assert.That(caption, Is.EqualTo("Whirlwind · Lv 12 · On S5"));
        }

        [Test]
        public void test_binding_menu_caption_does_not_report_the_opened_slot_itself()
        {
            _presentation.Names[4] = "Whirlwind";
            ActionBarLayout layout = Layout(s4: Skill(4));

            string caption = Caption(Skill(4), S5, layout);

            Assert.That(caption, Is.EqualTo("Whirlwind"));
        }

        [Test]
        public void test_binding_menu_caption_reports_lowest_other_slot()
        {
            _presentation.Names[4] = "Whirlwind";
            ActionBarLayout layout = Layout(s3: Skill(4), s4: Skill(4));

            string caption = Caption(Skill(4), S1, layout);

            Assert.That(caption, Is.EqualTo("Whirlwind · On S4"));
        }

        [Test]
        public void test_binding_menu_caption_potion_shows_name_and_count()
        {
            _items.Add(HP_S, "HP Potion (Small)");
            _potions.Stock[new ItemID(HP_S)] = 12;

            string caption = Caption(Potion(HP_S), S3, Layout());

            Assert.That(caption, Is.EqualTo("HP Potion (Small) ×12"));
        }

        [Test]
        public void test_binding_menu_caption_unknown_names_use_fallbacks()
        {
            string skill = Caption(Skill(2), S1, Layout());
            string potion = Caption(Potion(HP_S), S1, Layout());

            Assert.That(skill, Is.EqualTo(ActionBarStrings.CAPTION_UNKNOWN_SKILL));
            Assert.That(potion, Is.EqualTo(ActionBarStrings.CAPTION_UNKNOWN_POTION + " ×0"));
        }

        [Test]
        public void test_binding_menu_title_numbers_slots_from_1()
        {
            Assert.That(ActionBarStrings.MenuTitle(0), Is.EqualTo("Set S1"));
            Assert.That(ActionBarStrings.MenuTitle(7), Is.EqualTo("Set S8"));
        }

        // ---- Placement (AC-4) ----

        // Fixture sizes (iPhone SE screen; the USS menu box ≈ 370 x 308). Placement is size-agnostic: the real size is read
        // from the laid-out panel at run time, so these only need to be realistic.
        private static readonly Rect SafeSe = new Rect(0f, 0f, 667f, 375f);
        private static readonly Vector2 MenuSize = new Vector2(370f, 308f);

        [Test]
        public void test_binding_menu_placement_exact_fit_does_not_shift()
        {
            var safe = new Rect(0f, 0f, MenuSize.x + 2f * MARGIN, MenuSize.y + 2f * MARGIN + GAP + 52f);
            var slot = new Rect(safe.center.x - 26f, MARGIN + MenuSize.y + GAP, 52f, 52f);

            Vector2 at = BindingMenuPlacement.Compute(slot, MenuSize, safe, MARGIN, GAP);

            Assert.That(at.x, Is.EqualTo(MARGIN).Within(1e-3f));
            Assert.That(at.y, Is.EqualTo(MARGIN).Within(1e-3f));
        }
        private const float MARGIN = SkillBarConstants.MENU_EDGE_MARGIN_DP;
        private const float GAP = SkillBarConstants.MENU_SLOT_GAP_DP;

        [Test]
        public void test_binding_menu_placement_centres_above_the_slot_when_it_fits()
        {
            var slot = new Rect(300f, 350f, 52f, 52f);
            var safe = new Rect(0f, 0f, 1000f, 1000f);

            Vector2 at = BindingMenuPlacement.Compute(slot, MenuSize, safe, MARGIN, GAP);

            Assert.That(at.x, Is.EqualTo(326f - 185f).Within(1e-3f));
            Assert.That(at.y, Is.EqualTo(350f - GAP - 308f).Within(1e-3f));
        }

        [Test]
        public void test_binding_menu_placement_clamps_right_edge_for_s4()
        {
            var slot = new Rect(555f, 315f, 52f, 52f);   // S4 on the SE

            Vector2 at = BindingMenuPlacement.Compute(slot, MenuSize, SafeSe, MARGIN, GAP);

            Assert.That(at.x + MenuSize.x, Is.EqualTo(667f - MARGIN).Within(1e-3f));
        }

        [Test]
        public void test_binding_menu_placement_clamps_top_edge()
        {
            var slot = new Rect(375f, 255f, 52f, 52f);   // S5 on the SE: 255 − 8 − 308 < 8

            Vector2 at = BindingMenuPlacement.Compute(slot, MenuSize, SafeSe, MARGIN, GAP);

            Assert.That(at.y, Is.EqualTo(MARGIN).Within(1e-3f));
        }

        [Test]
        public void test_binding_menu_placement_clamps_left_edge()
        {
            var slot = new Rect(10f, 600f, 52f, 52f);
            var safe = new Rect(44f, 0f, 1000f, 1000f);   // notch inset on the left

            Vector2 at = BindingMenuPlacement.Compute(slot, MenuSize, safe, MARGIN, GAP);

            Assert.That(at.x, Is.EqualTo(44f + MARGIN).Within(1e-3f));
        }

        [Test]
        public void test_binding_menu_placement_clamps_bottom_edge()
        {
            var slot = new Rect(300f, 990f, 52f, 52f);
            var safe = new Rect(0f, 0f, 1000f, 500f);   // slot below the safe area's bottom

            Vector2 at = BindingMenuPlacement.Compute(slot, MenuSize, safe, MARGIN, GAP);

            Assert.That(at.y + MenuSize.y, Is.EqualTo(500f - MARGIN).Within(1e-3f));
        }

        [Test]
        public void test_binding_menu_placement_taller_caption_grows_upward()
        {
            var slot = new Rect(300f, 700f, 52f, 52f);
            var safe = new Rect(0f, 0f, 1000f, 1000f);
            var taller = new Vector2(MenuSize.x, MenuSize.y + 20f);

            Vector2 normal = BindingMenuPlacement.Compute(slot, MenuSize, safe, MARGIN, GAP);
            Vector2 grown = BindingMenuPlacement.Compute(slot, taller, safe, MARGIN, GAP);

            Assert.That(grown.y, Is.EqualTo(normal.y - 20f).Within(1e-3f));
            Assert.That(grown.y + taller.y, Is.EqualTo(normal.y + MenuSize.y).Within(1e-3f));
        }

        [Test]
        public void test_binding_menu_placement_too_large_keeps_top_left_inside()
        {
            var slot = new Rect(100f, 100f, 52f, 52f);
            var safe = new Rect(0f, 0f, 200f, 200f);

            Vector2 at = BindingMenuPlacement.Compute(slot, MenuSize, safe, MARGIN, GAP);

            Assert.That(at.x, Is.EqualTo(MARGIN).Within(1e-3f));
            Assert.That(at.y, Is.EqualTo(MARGIN).Within(1e-3f));
        }

        // ---- SetSlot (AC-5) ----

        [Test]
        public void test_local_action_bar_layout_set_slot_changes_one_slot_and_raises_local()
        {
            var server = new FakeServerBar(Layout(s0: Skill(1), s1: Skill(2)));
            using var local = new LocalActionBarLayout(server);
            int raised = 0;
            local.LayoutChanged += () => raised++;

            bool changed = local.SetSlot(S1, Potion(HP_S));

            Assert.That(changed, Is.True);
            Assert.That(raised, Is.EqualTo(1));
            Assert.That(local.LastChangeSource, Is.EqualTo(ActionBarLayoutChangeSource.Local));
            Assert.That(local.Layout[S1], Is.EqualTo(Potion(HP_S)));
            Assert.That(local.Layout[1], Is.EqualTo(Skill(2)));
            Assert.That(local.Layout.BarIsExpanded, Is.True);
        }

        [Test]
        public void test_local_action_bar_layout_set_slot_unchanged_returns_false_and_raises_nothing()
        {
            var server = new FakeServerBar(Layout(s0: Skill(1)));
            using var local = new LocalActionBarLayout(server);
            int raised = 0;
            local.LayoutChanged += () => raised++;

            bool changed = local.SetSlot(S1, Skill(1));

            Assert.That(changed, Is.False);
            Assert.That(raised, Is.EqualTo(0));
        }

        [Test]
        public void test_local_action_bar_layout_set_slot_rejects_index_out_of_range()
        {
            var server = new FakeServerBar(Layout());
            using var local = new LocalActionBarLayout(server);

            Assert.Throws<ArgumentOutOfRangeException>(() => local.SetSlot(8, Skill(1)));
            Assert.Throws<ArgumentOutOfRangeException>(() => local.SetSlot(-1, Skill(1)));
        }

        [Test]
        public void test_local_action_bar_layout_set_slot_empty_clears_a_bound_slot()
        {
            var server = new FakeServerBar(Layout(s2: Potion(HP_S)));
            using var local = new LocalActionBarLayout(server);

            bool changed = local.SetSlot(S3, ActionSlot.Empty);

            Assert.That(changed, Is.True);
            Assert.That(local.Layout[S3], Is.EqualTo(ActionSlot.Empty));
        }

        [Test]
        public void test_local_action_bar_layout_set_slot_empty_on_empty_slot_returns_false()
        {
            var server = new FakeServerBar(Layout());
            using var local = new LocalActionBarLayout(server);

            bool changed = local.SetSlot(S3, ActionSlot.Empty);

            Assert.That(changed, Is.False);
        }

        [Test]
        public void test_local_action_bar_layout_set_slot_on_default_layout_binds()
        {
            var server = new FakeServerBar(default);
            using var local = new LocalActionBarLayout(server);

            bool changed = local.SetSlot(S1, Skill(1));

            Assert.That(changed, Is.True);
            Assert.That(local.Layout[S1], Is.EqualTo(Skill(1)));
            Assert.That(local.Layout.BarIsExpanded, Is.False);
        }

        // ---- Motion curves ----

        [TestCase(0f, 1f)]
        [TestCase(80f, 1.1f)]
        [TestCase(40f, 1.05f)]
        [TestCase(160f, 1f)]
        [TestCase(-1f, 1f)]
        public void test_binding_menu_bind_pop_scale_peaks_at_half_time(float elapsedMs, float expected)
        {
            float scale = ActionBarFeedbackMotion.BindPopScale(elapsedMs);

            Assert.That(scale, Is.EqualTo(expected).Within(1e-5f));
        }

        [Test]
        public void test_binding_menu_open_motion_starts_small_and_transparent_and_ends_at_rest()
        {
            Assert.That(ActionBarFeedbackMotion.MenuOpenOpacity(0f, false), Is.EqualTo(0f));
            Assert.That(ActionBarFeedbackMotion.MenuOpenScale(0f, false), Is.EqualTo(0.96f).Within(1e-5f));
            Assert.That(ActionBarFeedbackMotion.MenuOpenOpacity(120f, false), Is.EqualTo(1f));
            Assert.That(ActionBarFeedbackMotion.MenuOpenScale(120f, false), Is.EqualTo(1f));
        }

        [Test]
        public void test_binding_menu_open_with_reduce_motion_is_a_100_ms_fade_without_scale()
        {
            Assert.That(ActionBarFeedbackMotion.MenuOpenScale(0f, true), Is.EqualTo(1f));
            Assert.That(ActionBarFeedbackMotion.MenuOpenOpacity(50f, true), Is.EqualTo(0.5f).Within(1e-5f));
            Assert.That(ActionBarFeedbackMotion.MenuOpenOpacity(100f, true), Is.EqualTo(1f));
        }

        [Test]
        public void test_binding_menu_close_fades_over_100_ms()
        {
            Assert.That(ActionBarFeedbackMotion.MenuCloseOpacity(0f), Is.EqualTo(1f));
            Assert.That(ActionBarFeedbackMotion.MenuCloseOpacity(50f), Is.EqualTo(0.5f).Within(1e-5f));
            Assert.That(ActionBarFeedbackMotion.MenuCloseOpacity(100f), Is.EqualTo(0f));
        }

        // ---- Helpers ----

        private string Caption(ActionSlot selected, int slotIndex, ActionBarLayout layout) =>
            BindingMenuCaption.Build(selected, slotIndex, in layout, _skills, _potions, _presentation, _items);

        private int CellOfSkill(uint id)
        {
            for (int i = 0; i < _model.SkillCount; i++)
            {
                if (_model.GetSkill(i).Value == id) return i;
            }

            return -1;
        }

        private static ActionBarLayout Layout(ActionSlot s0 = default, ActionSlot s1 = default, ActionSlot s2 = default,
            ActionSlot s3 = default, ActionSlot s4 = default, ActionSlot s5 = default, ActionSlot s6 = default,
            ActionSlot s7 = default) =>
            new ActionBarLayout(s0, s1, s2, s3, s4, s5, s6, s7, true);

        private static ActionSlot Skill(uint id) => new ActionSlot(ActionSlotKind.Skill, id);

        private static ActionSlot Potion(uint id) => new ActionSlot(ActionSlotKind.Potion, id);

        private sealed class FakeCatalog : IBindingMenuCatalog
        {
            public readonly List<SkillID> Skills = new List<SkillID>();
            public readonly List<ItemID> Potions = new List<ItemID>();

            public IReadOnlyList<SkillID> ClassSkills => Skills;
            public IReadOnlyList<ItemID> PotionItems => Potions;
        }

        private sealed class NullListCatalog : IBindingMenuCatalog
        {
            public IReadOnlyList<SkillID> ClassSkills => null;
            public IReadOnlyList<ItemID> PotionItems => null;
        }

        private sealed class FakeSkills : ILocalSkillStateView
        {
            public readonly HashSet<SkillID> Locked = new HashSet<SkillID>();
            public readonly Dictionary<SkillID, int> Levels = new Dictionary<SkillID, int>();

            public bool IsUnlocked(SkillID skillId) => !Locked.Contains(skillId);
            public bool HasCooldownData(SkillID skillId) => false;
            public uint GetCooldownExpiryTick(SkillID skillId) => 0u;
            public int GetCooldownTicks(SkillID skillId) => 0;
            public int GetUnlockLevel(SkillID skillId) => Levels.TryGetValue(skillId, out int level) ? level : 1;
            public TargetConstraint GetTargetConstraint(SkillID skillId) => TargetConstraint.Self;
        }

        private sealed class FakePotions : ILocalPotionStateView
        {
            public readonly Dictionary<ItemID, int> Stock = new Dictionary<ItemID, int>();

            public int GetStock(ItemID itemId) => Stock.TryGetValue(itemId, out int s) ? s : 0;
            public float GetCooldownRemaining(EffectType effectType) => 0f;
            public float GetCooldownDurationAtUse(EffectType effectType) => 0f;
        }

        private sealed class FakePresentation : IActionSlotPresentationSource
        {
            public readonly Dictionary<uint, string> Names = new Dictionary<uint, string>();

            public Sprite GetSkillIcon(SkillID skillId) => null;
            public string GetSkillName(SkillID skillId) => Names.TryGetValue(skillId.Value, out string n) ? n : null;
            public Sprite GetItemIcon(ItemID itemId) => null;
            public string GetPotionTierLabel(ItemID itemId) => null;
        }

        private sealed class FakeServerBar : ILocalActionBarView
        {
            public FakeServerBar(ActionBarLayout layout) => Layout = layout;

            public ActionBarLayout Layout { get; }

            public event Action LayoutChanged
            {
                add { }
                remove { }
            }
        }

        private sealed class FakeItems : IItemDatabase, IDisposable
        {
            private readonly Dictionary<ItemID, ItemDefinition> _defs = new Dictionary<ItemID, ItemDefinition>();

            public bool IsReady => true;

            public event Action OnDatabaseReady
            {
                add { }
                remove { }
            }

            public void Add(uint id, string displayName) =>
                _defs[new ItemID(id)] = ItemDefinitionBuilder.Build(id, displayName, ItemCategory.Consumable, stackLimit: 20);

            public ItemDefinition GetItem(ItemID id) => _defs.TryGetValue(id, out ItemDefinition d) ? d : null;

            public bool TryGetItem(ItemID id, out ItemDefinition item) => _defs.TryGetValue(id, out item);

            public IReadOnlyList<ItemDefinition> GetItemsByCategory(ItemCategory category) => Array.Empty<ItemDefinition>();

            public void Dispose()
            {
                foreach (ItemDefinition def in _defs.Values)
                {
                    UnityEngine.Object.DestroyImmediate(def);
                }

                _defs.Clear();
            }
        }
    }
}
