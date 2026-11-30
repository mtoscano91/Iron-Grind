using System;
using System.Collections.Generic;
using IronGrind.CharacterStats;
using IronGrind.CombatUI;
using IronGrind.ItemDatabase;
using IronGrind.Networking;
using IronGrind.SkillSystem;
using IronGrind.Tests.EditMode.ItemDatabase;
using NUnit.Framework;

namespace IronGrind.Tests.EditMode.CombatUI
{
    /// <summary>
    /// Combat UI Story 004: slot state model, F-CUI-1 cooldown fraction, countdown seconds, duplicate bindings, cold start,
    /// and <see cref="ActionSlotStateModel.Fill"/> through fake views.
    /// </summary>
    [TestFixture]
    internal sealed class ActionSlotState_Tests
    {
        private const uint STAB = 11u;
        private const uint LOCKED_SKILL = 12u;
        private const uint HP_SMALL = 101u;
        private const uint HP_MEDIUM = 102u;
        private const uint MP_SMALL = 103u;
        private const uint NON_CONSUMABLE_ITEM = 104u;
        private const uint UNKNOWN_ITEM = 999u;
        private const int STAB_COOLDOWN_TICKS = 40;
        private const uint CAST_TICK = 4000u;
        private const uint STAB_EXPIRY = 4040u;                              // CAST_TICK + STAB_COOLDOWN_TICKS
        private const uint NOW = 4020u;                                     // halfway through Stab's cooldown
        private const uint TWICE_STAB_COOLDOWN = 80u;                       // wrap guard boundary: 2 x STAB_COOLDOWN_TICKS
        private const float HP_DURATION = 30f;
        private const float HP_REMAINING = 18f;
        private const uint WRAP_HIGH_TICK = 4294967290u;                    // EC-CUI-8: uint.MaxValue - 5

        private static readonly ActionSlot SkillSlot = new ActionSlot(ActionSlotKind.Skill, STAB);
        private static readonly ActionSlot PotionSlot = new ActionSlot(ActionSlotKind.Potion, HP_SMALL);

        private Fakes _fakes;

        [SetUp]
        public void SetUp()
        {
            _fakes = new Fakes();
        }

        [TearDown]
        public void TearDown()
        {
            _fakes.Dispose();
        }

        // AC-1 states table

        [Test]
        public void test_action_slot_state_empty_slot_is_empty()
        {
            // Act
            ActionSlotState[] result = FillWith(ActionBarLayout.Default, NOW);

            // Assert
            Assert.AreEqual(ActionSlotVisualState.Empty, result[0].State);
            Assert.AreEqual(ActionSlotVisualState.Empty, result[0].BaseState);
            Assert.AreEqual(0f, result[0].Fraction);
            Assert.AreEqual(0, result[0].CountdownSeconds);
        }

        [Test]
        public void test_action_slot_state_skill_not_unlocked_is_locked_without_fraction()
        {
            // Act
            ActionSlotState s = ActionSlotStateModel.DeriveSkill(SkillSlot, false, true, STAB_EXPIRY,
                STAB_COOLDOWN_TICKS, NOW, false);

            // Assert
            Assert.AreEqual(ActionSlotVisualState.Locked, s.State);
            Assert.AreEqual(0f, s.Fraction);
            Assert.AreEqual(0, s.CountdownSeconds);
        }

        [Test]
        public void test_action_slot_state_skill_cooldown_expired_is_ready()
        {
            // Act
            ActionSlotState s = ActionSlotStateModel.DeriveSkill(SkillSlot, true, true, CAST_TICK,
                STAB_COOLDOWN_TICKS, NOW, false);

            // Assert
            Assert.AreEqual(ActionSlotVisualState.Ready, s.State);
            Assert.AreEqual(0f, s.Fraction);
            Assert.AreEqual(0, s.CountdownSeconds);
        }

        [Test]
        public void test_action_slot_state_skill_cooldown_running_is_on_cooldown_at_half()
        {
            // Act
            ActionSlotState s = ActionSlotStateModel.DeriveSkill(SkillSlot, true, true, STAB_EXPIRY,
                STAB_COOLDOWN_TICKS, NOW, false);

            // Assert
            Assert.AreEqual(ActionSlotVisualState.OnCooldown, s.State);
            Assert.AreEqual(ActionSlotVisualState.OnCooldown, s.BaseState);
            Assert.AreEqual(0.5f, s.Fraction, 0.0001f);
            Assert.AreEqual(1, s.CountdownSeconds);
        }

        [Test]
        public void test_action_slot_state_potion_stock_and_no_timer_is_ready()
        {
            // Act
            ActionSlotState s = ActionSlotStateModel.DerivePotion(PotionSlot, 3, 0f, 0f, false);

            // Assert
            Assert.AreEqual(ActionSlotVisualState.Ready, s.State);
            Assert.AreEqual(0f, s.Fraction);
            Assert.AreEqual(0, s.CountdownSeconds);
        }

        [Test]
        public void test_action_slot_state_potion_stock_and_timer_is_on_cooldown_with_countdown()
        {
            // Act
            ActionSlotState s = ActionSlotStateModel.DerivePotion(PotionSlot, 3, HP_REMAINING, HP_DURATION, false);

            // Assert
            Assert.AreEqual(ActionSlotVisualState.OnCooldown, s.State);
            Assert.AreEqual(0.6f, s.Fraction, 0.0001f);
            Assert.AreEqual(18, s.CountdownSeconds);
        }

        [Test]
        public void test_action_slot_state_potion_no_stock_and_no_timer_is_out_of_stock()
        {
            // Act
            ActionSlotState s = ActionSlotStateModel.DerivePotion(PotionSlot, 0, 0f, 0f, false);

            // Assert
            Assert.AreEqual(ActionSlotVisualState.OutOfStock, s.State);
            Assert.AreEqual(0f, s.Fraction);
            Assert.AreEqual(0, s.CountdownSeconds);
        }

        [Test]
        public void test_action_slot_state_potion_no_stock_and_timer_is_out_of_stock_on_cooldown()
        {
            // Act
            ActionSlotState s = ActionSlotStateModel.DerivePotion(PotionSlot, 0, HP_REMAINING, HP_DURATION, false);

            // Assert
            Assert.AreEqual(ActionSlotVisualState.OutOfStockOnCooldown, s.State);
            Assert.AreEqual(0.6f, s.Fraction, 0.0001f);
            Assert.AreEqual(18, s.CountdownSeconds);
        }

        [Test]
        public void test_action_slot_state_potion_negative_stock_is_out_of_stock()
        {
            // Act
            ActionSlotState s = ActionSlotStateModel.DerivePotion(PotionSlot, -1, 0f, 0f, false);

            // Assert
            Assert.AreEqual(ActionSlotVisualState.OutOfStock, s.State);
        }

        [Test]
        public void test_action_slot_state_potion_no_stock_and_zero_duration_is_out_of_stock()
        {
            // Act
            ActionSlotState s = ActionSlotStateModel.DerivePotion(PotionSlot, 0, 5f, 0f, false);

            // Assert
            Assert.AreEqual(ActionSlotVisualState.OutOfStock, s.State);
            Assert.AreEqual(0, s.CountdownSeconds);
        }

        [Test]
        public void test_action_slot_state_dead_overrides_on_cooldown_and_keeps_the_base_state()
        {
            // Act
            ActionSlotState s = ActionSlotStateModel.DeriveSkill(SkillSlot, true, true, STAB_EXPIRY,
                STAB_COOLDOWN_TICKS, NOW, true);

            // Assert
            Assert.AreEqual(ActionSlotVisualState.Disabled, s.State);
            Assert.AreEqual(ActionSlotVisualState.OnCooldown, s.BaseState);
            Assert.AreEqual(0.5f, s.Fraction, 0.0001f);
        }

        [Test]
        public void test_action_slot_state_dead_potion_on_cooldown_is_disabled_and_keeps_fraction()
        {
            // Act
            ActionSlotState s = ActionSlotStateModel.DerivePotion(PotionSlot, 3, HP_REMAINING, HP_DURATION, true);

            // Assert
            Assert.AreEqual(ActionSlotVisualState.Disabled, s.State);
            Assert.AreEqual(ActionSlotVisualState.OnCooldown, s.BaseState);
            Assert.AreEqual(0.6f, s.Fraction, 0.0001f);
            Assert.AreEqual(18, s.CountdownSeconds);
        }

        [Test]
        public void test_action_slot_state_dead_empty_bar_is_disabled_on_every_slot()
        {
            // Arrange
            _fakes.Death.IsDeadOrRespawning = true;

            // Act
            ActionSlotState[] result = FillWith(ActionBarLayout.Default, NOW);

            // Assert
            for (int i = 0; i < ActionBarLayout.SLOT_COUNT; i++)
            {
                Assert.AreEqual(ActionSlotVisualState.Disabled, result[i].State, "slot " + i);
                Assert.AreEqual(ActionSlotVisualState.Empty, result[i].BaseState, "slot " + i);
            }
        }

        [Test]
        public void test_action_slot_state_dead_locked_slot_is_disabled_with_locked_base()
        {
            // Act
            ActionSlotState s = ActionSlotStateModel.DeriveSkill(SkillSlot, false, false, 0u, 0, NOW, true);

            // Assert
            Assert.AreEqual(ActionSlotVisualState.Disabled, s.State);
            Assert.AreEqual(ActionSlotVisualState.Locked, s.BaseState);
        }

        // AC-2 F-CUI-1

        [TestCase(NOW, 0.5f)]
        [TestCase(CAST_TICK - 2u, 1.0f)] // client lag: now 2 ticks before the cast tick
        public void test_cooldown_fraction_cast_at_4000_cooldown_40_returns_expected(uint now, float expected)
        {
            // Act
            float f = CooldownFraction.Skill(STAB_EXPIRY, now, STAB_COOLDOWN_TICKS, out bool wrap);

            // Assert
            Assert.AreEqual(expected, f, 0.0001f);
            Assert.IsFalse(wrap);
        }

        [Test]
        public void test_cooldown_fraction_at_expiry_tick_is_hidden()
        {
            // Act
            float f = CooldownFraction.Skill(STAB_EXPIRY, STAB_EXPIRY, STAB_COOLDOWN_TICKS, out bool wrap);

            // Assert
            Assert.AreEqual(0f, f);
            Assert.IsFalse(wrap);
        }

        [Test]
        public void test_cooldown_fraction_cooldown_ticks_zero_has_no_overlay()
        {
            // Act
            float f = CooldownFraction.Skill(STAB_EXPIRY, NOW, 0, out bool wrap);

            // Assert
            Assert.AreEqual(0f, f);
            Assert.IsFalse(wrap);
        }

        [Test]
        public void test_action_slot_state_cooldown_ticks_zero_is_ready_without_overlay()
        {
            // Act
            ActionSlotState s = ActionSlotStateModel.DeriveSkill(SkillSlot, true, true, STAB_EXPIRY, 0, NOW, false);

            // Assert
            Assert.AreEqual(ActionSlotVisualState.Ready, s.State);
            Assert.AreEqual(0f, s.Fraction);
            Assert.AreEqual(0, s.CountdownSeconds);
        }

        [Test]
        public void test_action_slot_state_client_tick_wrapped_is_ready_with_warning()
        {
            // Act
            ActionSlotState s = ActionSlotStateModel.DeriveSkill(SkillSlot, true, true, WRAP_HIGH_TICK,
                STAB_COOLDOWN_TICKS, 10u, false);

            // Assert
            Assert.AreEqual(ActionSlotVisualState.Ready, s.State);
            Assert.AreEqual(0f, s.Fraction);
            Assert.AreEqual(0, s.CountdownSeconds);
            Assert.IsTrue(s.WrapWarning);
        }

        [Test]
        public void test_action_slot_state_expiry_wrapped_behind_now_is_ready_without_warning()
        {
            // Act
            ActionSlotState s = ActionSlotStateModel.DeriveSkill(SkillSlot, true, true, 10u,
                STAB_COOLDOWN_TICKS, WRAP_HIGH_TICK, false);

            // Assert
            Assert.AreEqual(ActionSlotVisualState.Ready, s.State);
            Assert.IsFalse(s.WrapWarning);
        }

        [Test]
        public void test_cooldown_fraction_remaining_exactly_twice_cooldown_is_full_without_warning()
        {
            // Act — boundary of the wrap guard (remaining > CooldownTicks x 2)
            float f = CooldownFraction.Skill(NOW + TWICE_STAB_COOLDOWN, NOW, STAB_COOLDOWN_TICKS, out bool wrap);

            // Assert
            Assert.AreEqual(1.0f, f);
            Assert.IsFalse(wrap);
        }

        [Test]
        public void test_cooldown_fraction_remaining_one_over_twice_cooldown_is_hidden_with_warning()
        {
            // Act
            ActionSlotState s = ActionSlotStateModel.DeriveSkill(SkillSlot, true, true,
                NOW + TWICE_STAB_COOLDOWN + 1u, STAB_COOLDOWN_TICKS, NOW, false);

            // Assert
            Assert.AreEqual(ActionSlotVisualState.Ready, s.State);
            Assert.AreEqual(0f, s.Fraction);
            Assert.IsTrue(s.WrapWarning);
        }

        // AC-3 potion

        [Test]
        public void test_action_slot_state_hp_timer_applies_to_both_hp_slots_and_not_mp()
        {
            // Arrange
            SetHpTimer();
            _fakes.Potions.Stock[new ItemID(HP_SMALL)] = 2;
            _fakes.Potions.Stock[new ItemID(HP_MEDIUM)] = 2;
            _fakes.Potions.Stock[new ItemID(MP_SMALL)] = 2;
            _fakes.AddItem(HP_SMALL, EffectType.RestoreHP);
            _fakes.AddItem(HP_MEDIUM, EffectType.RestoreHP);
            _fakes.AddItem(MP_SMALL, EffectType.RestoreMP);
            ActionBarLayout layout = Layout(
                new ActionSlot(ActionSlotKind.Potion, HP_SMALL),
                new ActionSlot(ActionSlotKind.Potion, HP_MEDIUM),
                new ActionSlot(ActionSlotKind.Potion, MP_SMALL));

            // Act
            ActionSlotState[] result = FillWith(layout, NOW);

            // Assert
            Assert.AreEqual(0.6f, result[0].Fraction, 0.0001f);
            Assert.AreEqual(0.6f, result[1].Fraction, 0.0001f);
            Assert.AreEqual(0f, result[2].Fraction);
            Assert.AreEqual(ActionSlotVisualState.OnCooldown, result[0].State);
            Assert.AreEqual(ActionSlotVisualState.Ready, result[2].State);
        }

        [TestCase(40f, 30f, 1.0f)]
        [TestCase(5f, 0f, 0f)]
        [TestCase(0f, 30f, 0f)]
        public void test_cooldown_fraction_potion_clamps_and_hides(float remaining, float duration, float expected)
        {
            // Act
            float f = CooldownFraction.Potion(remaining, duration);

            // Assert
            Assert.AreEqual(expected, f, 0.0001f);
        }

        // AC-4 countdown

        [TestCase(39L, 2)]
        [TestCase(20L, 1)]
        [TestCase(0L, 0)]
        public void test_cooldown_fraction_skill_countdown_rounds_up_to_whole_seconds(long remaining, int expected)
        {
            // Act / Assert
            Assert.AreEqual(expected, CooldownFraction.SkillCountdownSeconds(remaining));
        }

        [TestCase(0.2f, 1)]
        [TestCase(0f, 0)]
        [TestCase(float.NaN, 0)]
        [TestCase(float.PositiveInfinity, int.MaxValue)]
        public void test_cooldown_fraction_potion_countdown_rounds_up_and_clamps(float remaining, int expected)
        {
            // Act / Assert
            Assert.AreEqual(expected, CooldownFraction.PotionCountdownSeconds(remaining));
        }

        [Test]
        public void test_action_slot_state_potion_countdown_is_zero_when_fraction_is_zero()
        {
            // Act — remaining > 0 but no duration: fraction 0, so the label hides too
            ActionSlotState potion = ActionSlotStateModel.DerivePotion(PotionSlot, 1, 5f, 0f, false);

            // Assert
            Assert.AreEqual(0f, potion.Fraction);
            Assert.AreEqual(0, potion.CountdownSeconds);
        }

        [TestCase(39u, 2)]
        [TestCase(20u, 1)]
        public void test_action_slot_state_skill_on_cooldown_reports_countdown_seconds(uint remaining, int expected)
        {
            // Act
            ActionSlotState s = ActionSlotStateModel.DeriveSkill(SkillSlot, true, true, NOW + remaining,
                60, NOW, false);

            // Assert
            Assert.AreEqual(ActionSlotVisualState.OnCooldown, s.State);
            Assert.AreEqual(expected, s.CountdownSeconds);
        }

        // AC-5 duplicates

        [Test]
        public void test_action_slot_state_duplicate_skill_in_s1_and_s8_gives_equal_states()
        {
            // Arrange
            SetStabOnCooldown();
            ActionBarLayout layout = Layout(SkillSlot, ActionSlot.Empty, ActionSlot.Empty, ActionSlot.Empty,
                ActionSlot.Empty, ActionSlot.Empty, ActionSlot.Empty, SkillSlot);

            // Act
            ActionSlotState[] result = FillWith(layout, NOW);

            // Assert
            Assert.AreEqual(ActionSlotVisualState.OnCooldown, result[0].State);
            Assert.AreEqual(result[0], result[7]);
        }

        [Test]
        public void test_action_slot_state_duplicate_potion_in_two_slots_gives_equal_states()
        {
            // Arrange
            _fakes.Potions.Stock[new ItemID(HP_SMALL)] = 1;
            SetHpTimer();
            _fakes.AddItem(HP_SMALL, EffectType.RestoreHP);
            ActionBarLayout layout = Layout(PotionSlot, PotionSlot);

            // Act
            ActionSlotState[] result = FillWith(layout, NOW);

            // Assert
            Assert.AreEqual(ActionSlotVisualState.OnCooldown, result[0].State);
            Assert.AreEqual(0.6f, result[0].Fraction, 0.0001f);
            Assert.AreEqual(result[0], result[1]);
        }

        // AC-6 cold start

        [Test]
        public void test_action_slot_state_cold_start_without_cooldown_data_is_ready_even_with_future_expiry()
        {
            // Act
            ActionSlotState s = ActionSlotStateModel.DeriveSkill(SkillSlot, true, false, STAB_EXPIRY,
                STAB_COOLDOWN_TICKS, NOW, false);

            // Assert
            Assert.AreEqual(ActionSlotVisualState.Ready, s.State);
            Assert.AreEqual(0f, s.Fraction);
        }

        // Fill (AC-7 views end to end)

        [TestCase(0)]
        [TestCase(7)]
        [TestCase(9)]
        public void test_action_slot_state_fill_wrong_destination_length_throws(int length)
        {
            // Arrange
            var destination = new ActionSlotState[length];

            // Act / Assert
            Assert.Throws<ArgumentException>(() => ActionSlotStateModel.Fill(ActionBarLayout.Default, _fakes.Skills,
                _fakes.Potions, _fakes.Death, _fakes.Items, NOW, destination));
        }

        [Test]
        public void test_action_slot_state_fill_mixed_layout_reads_the_views()
        {
            // Arrange
            SetStabOnCooldown();
            _fakes.Potions.Stock[new ItemID(HP_SMALL)] = 0;
            SetHpTimer();
            _fakes.AddItem(HP_SMALL, EffectType.RestoreHP);
            ActionBarLayout layout = Layout(
                SkillSlot,
                new ActionSlot(ActionSlotKind.Skill, LOCKED_SKILL),
                PotionSlot);

            // Act
            ActionSlotState[] result = FillWith(layout, NOW);

            // Assert
            Assert.AreEqual(ActionSlotVisualState.OnCooldown, result[0].State);
            Assert.AreEqual(0.5f, result[0].Fraction, 0.0001f);
            Assert.AreEqual(ActionSlotVisualState.Locked, result[1].State);
            Assert.AreEqual(ActionSlotVisualState.OutOfStockOnCooldown, result[2].State);
            Assert.AreEqual(ActionSlotVisualState.Empty, result[3].State);
        }

        [Test]
        public void test_action_slot_state_fill_dead_player_with_running_cooldown_keeps_fraction_and_countdown()
        {
            // Arrange
            SetStabOnCooldown();
            _fakes.Death.IsDeadOrRespawning = true;

            // Act
            ActionSlotState[] result = FillWith(Layout(SkillSlot), NOW);

            // Assert
            Assert.AreEqual(ActionSlotVisualState.Disabled, result[0].State);
            Assert.AreEqual(ActionSlotVisualState.OnCooldown, result[0].BaseState);
            Assert.AreEqual(0.5f, result[0].Fraction, 0.0001f);
            Assert.AreEqual(1, result[0].CountdownSeconds);
        }

        [Test]
        public void test_action_slot_state_fill_unknown_slot_kind_is_empty()
        {
            // Arrange — an out-of-range kind byte, as a decoder could produce
            ActionBarLayout layout = Layout(new ActionSlot((ActionSlotKind)200, 5u));

            // Act
            ActionSlotState[] result = FillWith(layout, NOW);

            // Assert
            Assert.AreEqual(ActionSlotVisualState.Empty, result[0].State);
            Assert.AreEqual(ActionSlotVisualState.Empty, result[0].BaseState);
        }

        [Test]
        public void test_action_slot_state_fill_potion_with_unknown_item_uses_stock_and_no_cooldown()
        {
            // Arrange
            _fakes.Potions.Stock[new ItemID(UNKNOWN_ITEM)] = 4;
            SetHpTimer();

            // Act
            ActionSlotState[] result = FillWith(Layout(new ActionSlot(ActionSlotKind.Potion, UNKNOWN_ITEM)), NOW);

            // Assert
            Assert.AreEqual(ActionSlotVisualState.Ready, result[0].State);
            Assert.AreEqual(0f, result[0].Fraction);
        }

        [Test]
        public void test_action_slot_state_fill_item_without_consumable_data_uses_stock_and_no_cooldown()
        {
            // Arrange
            _fakes.Potions.Stock[new ItemID(NON_CONSUMABLE_ITEM)] = 2;
            SetHpTimer();
            _fakes.AddItem(NON_CONSUMABLE_ITEM, null);

            // Act
            ActionSlotState[] result =
                FillWith(Layout(new ActionSlot(ActionSlotKind.Potion, NON_CONSUMABLE_ITEM)), NOW);

            // Assert
            Assert.AreEqual(ActionSlotVisualState.Ready, result[0].State);
            Assert.AreEqual(0f, result[0].Fraction);
        }

        [Test]
        public void test_action_slot_state_fill_overwrites_every_destination_slot()
        {
            // Arrange — destination pre-filled with stale Disabled states
            var stale = new ActionSlotState(SkillSlot, ActionSlotVisualState.Disabled, ActionSlotVisualState.OnCooldown,
                0.9f, 9, true);
            var destination = new ActionSlotState[ActionBarLayout.SLOT_COUNT];
            for (int i = 0; i < destination.Length; i++)
            {
                destination[i] = stale;
            }

            // Act
            ActionSlotStateModel.Fill(ActionBarLayout.Default, _fakes.Skills, _fakes.Potions, _fakes.Death,
                _fakes.Items, NOW, destination);

            // Assert
            for (int i = 0; i < destination.Length; i++)
            {
                Assert.AreEqual(new ActionSlotState(ActionSlot.Empty, ActionSlotVisualState.Empty,
                    ActionSlotVisualState.Empty, 0f, 0, false), destination[i], "slot " + i);
            }
        }

        // Helpers

        private void SetStabOnCooldown()
        {
            var id = new SkillID(STAB);
            _fakes.Skills.Unlocked.Add(id);
            _fakes.Skills.WithData.Add(id);
            _fakes.Skills.Expiry[id] = STAB_EXPIRY;
            _fakes.Skills.Ticks[id] = STAB_COOLDOWN_TICKS;
        }

        private void SetHpTimer()
        {
            _fakes.Potions.Remaining[EffectType.RestoreHP] = HP_REMAINING;
            _fakes.Potions.Duration[EffectType.RestoreHP] = HP_DURATION;
        }

        private static ActionBarLayout Layout(params ActionSlot[] slots)
        {
            var all = new ActionSlot[ActionBarLayout.SLOT_COUNT];
            Array.Copy(slots, all, slots.Length);
            return new ActionBarLayout(all, true);
        }

        private ActionSlotState[] FillWith(ActionBarLayout layout, uint now)
        {
            var destination = new ActionSlotState[ActionBarLayout.SLOT_COUNT];
            ActionSlotStateModel.Fill(layout, _fakes.Skills, _fakes.Potions, _fakes.Death, _fakes.Items, now,
                destination);
            return destination;
        }

        private sealed class Fakes : IDisposable
        {
            public readonly FakeSkills Skills = new FakeSkills();
            public readonly FakePotions Potions = new FakePotions();
            public readonly FakeItems Items = new FakeItems();
            public readonly FakeDeath Death = new FakeDeath();

            private readonly List<ItemDefinition> _created = new List<ItemDefinition>();

            /// <summary>Registers an item; <paramref name="effect"/> null builds one without ConsumableData.</summary>
            public void AddItem(uint id, EffectType? effect)
            {
                ConsumableData consumable = effect.HasValue
                    ? ConsumableData.CreateForTesting(effect.Value, 50f, HP_DURATION)
                    : null;
                ItemDefinition def = ItemDefinitionBuilder.Build(id, "Item " + id, ItemCategory.Consumable,
                    stackLimit: 20, consumableData: consumable);
                Items.Items[new ItemID(id)] = def;
                _created.Add(def);
            }

            public void Dispose()
            {
                foreach (ItemDefinition def in _created)
                {
                    UnityEngine.Object.DestroyImmediate(def);
                }

                _created.Clear();
            }
        }

        private sealed class FakeSkills : ILocalSkillStateView
        {
            public readonly HashSet<SkillID> Unlocked = new HashSet<SkillID>();
            public readonly HashSet<SkillID> WithData = new HashSet<SkillID>();
            public readonly Dictionary<SkillID, uint> Expiry = new Dictionary<SkillID, uint>();
            public readonly Dictionary<SkillID, int> Ticks = new Dictionary<SkillID, int>();

            public bool IsUnlocked(SkillID skillId) => Unlocked.Contains(skillId);

            public bool HasCooldownData(SkillID skillId) => WithData.Contains(skillId);

            public uint GetCooldownExpiryTick(SkillID skillId) => Expiry.TryGetValue(skillId, out uint v) ? v : 0u;

            public int GetCooldownTicks(SkillID skillId) => Ticks.TryGetValue(skillId, out int v) ? v : 0;

            public int GetUnlockLevel(SkillID skillId) => 1;

            public TargetConstraint GetTargetConstraint(SkillID skillId) => TargetConstraint.SingleHostile;
        }

        private sealed class FakePotions : ILocalPotionStateView
        {
            public readonly Dictionary<ItemID, int> Stock = new Dictionary<ItemID, int>();
            public readonly Dictionary<EffectType, float> Remaining = new Dictionary<EffectType, float>();
            public readonly Dictionary<EffectType, float> Duration = new Dictionary<EffectType, float>();

            public int GetStock(ItemID itemId) => Stock.TryGetValue(itemId, out int v) ? v : 0;

            public float GetCooldownRemaining(EffectType effectType) =>
                Remaining.TryGetValue(effectType, out float v) ? v : 0f;

            public float GetCooldownDurationAtUse(EffectType effectType) =>
                Duration.TryGetValue(effectType, out float v) ? v : 0f;
        }

        private sealed class FakeDeath : ILocalDeathStateView
        {
            public bool IsDeadOrRespawning { get; set; }

            public event Action DeathStateChanged
            {
                add { }
                remove { }
            }
        }

        private sealed class FakeItems : IItemDatabase
        {
            public readonly Dictionary<ItemID, ItemDefinition> Items = new Dictionary<ItemID, ItemDefinition>();

            public bool IsReady => true;

            public event Action OnDatabaseReady
            {
                add { }
                remove { }
            }

            public ItemDefinition GetItem(ItemID id) => Items.TryGetValue(id, out ItemDefinition d) ? d : null;

            public bool TryGetItem(ItemID id, out ItemDefinition item) => Items.TryGetValue(id, out item);

            public IReadOnlyList<ItemDefinition> GetItemsByCategory(ItemCategory category) =>
                Array.Empty<ItemDefinition>();
        }
    }
}
