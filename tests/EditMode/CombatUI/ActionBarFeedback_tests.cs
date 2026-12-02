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
using UnityEngine.UIElements;

namespace IronGrind.Tests.EditMode.CombatUI
{
    /// <summary>
    /// Combat UI Story 007b AC-2 to AC-5: the feedback response table (<see cref="ActionBarFeedbackRules"/>), server-result
    /// slot matching, <see cref="ActionBarStrings"/> templates and fallbacks, text building with name resolution
    /// (<see cref="ActionBarFeedbackText"/>), the replacing toast (<see cref="ToastState"/>), the motion curves
    /// (<see cref="ActionBarFeedbackMotion"/>) and <see cref="SlotFeedbackAnimator"/> on a bare slot (no panel) including
    /// the Reduce Motion replacements. Expected strings are the story's exact English text; boundary times are literals.
    /// </summary>
    [TestFixture]
    internal sealed class ActionBarFeedback_Tests
    {
        private const uint SKILL = 7u;
        private const uint OTHER_SKILL = 3u;
        private const uint POTION = 29u;
        private const uint UNKNOWN_POTION = 9999u;
        private const double T0 = 1000d;

        private readonly List<ActionSlotView> _views = new List<ActionSlotView>();
        private FakeItems _items;

        [SetUp]
        public void SetUp() => _items = new FakeItems();

        [TearDown]
        public void TearDown()
        {
            foreach (ActionSlotView view in _views)
            {
                view.Dispose();
            }

            _views.Clear();
            _items.Dispose();
        }

        // ---- AC-3 response table ----

        private static readonly object[] ToastRows =
        {
            new object[] { ActionBarFeedback.EmptySlotHint, "Hold to set this slot.", SlotFeedbackEffects.None },
            new object[] { ActionBarFeedback.SelectTarget, "Select a target", SlotFeedbackEffects.None },
            new object[] { ActionBarFeedback.NoPotionsLeft, "No potions left.", SlotFeedbackEffects.RedOutline },
            new object[] { ActionBarFeedback.NoPotionsLeftToast, "No potions left.", SlotFeedbackEffects.None },
            new object[] { ActionBarFeedback.FullHp, "Already at full HP.", SlotFeedbackEffects.RedOutline },
            new object[] { ActionBarFeedback.FullMp, "Already at full MP.", SlotFeedbackEffects.RedOutline },
            new object[] { ActionBarFeedback.NoMpToRestore, "You have no MP to restore.", SlotFeedbackEffects.None },
            new object[] { ActionBarFeedback.SomethingWentWrong, "Something went wrong. Try again.", SlotFeedbackEffects.None },
            new object[] { ActionBarFeedback.NoValidTarget, "No valid target", SlotFeedbackEffects.None },
            new object[] { ActionBarFeedback.OutOfRange, "Target out of range", SlotFeedbackEffects.None },
            new object[] { ActionBarFeedback.SilencedFlash, "Cannot cast while silenced", SlotFeedbackEffects.SilencedFlash },
            new object[] { ActionBarFeedback.ServerErrorToast, "Server error", SlotFeedbackEffects.None },
        };

        [TestCaseSource(nameof(ToastRows))]
        public void test_feedback_rules_fixed_toast_rows_match_story_table(ActionBarFeedback feedback, string text,
            SlotFeedbackEffects effects)
        {
            ActionBarFeedbackResponse r = ActionBarFeedbackRules.Resolve(feedback);

            Assert.That(r.Known, Is.True);
            Assert.That(r.TextKind, Is.EqualTo(FeedbackTextKind.Fixed));
            Assert.That(r.TextTarget, Is.EqualTo(FeedbackTextTarget.Toast));
            Assert.That(r.FixedText, Is.EqualTo(text));
            Assert.That(r.Effects, Is.EqualTo(effects));
            Assert.That(r.FlashMpBar, Is.False);
        }

        [TestCase(ActionBarFeedback.None)]
        [TestCase(ActionBarFeedback.Silent)]
        public void test_feedback_rules_none_and_silent_show_nothing(ActionBarFeedback feedback)
        {
            ActionBarFeedbackResponse r = ActionBarFeedbackRules.Resolve(feedback);

            Assert.That(r.Known, Is.True);
            Assert.That(r.Effects, Is.EqualTo(SlotFeedbackEffects.None));
            Assert.That(r.TextTarget, Is.EqualTo(FeedbackTextTarget.None));
            Assert.That(r.FlashMpBar, Is.False);
        }

        [Test]
        public void test_feedback_rules_shake_value_is_red_outline_without_text()
        {
            ActionBarFeedbackResponse r = ActionBarFeedbackRules.Resolve(ActionBarFeedback.Shake);

            Assert.That(r.Effects, Is.EqualTo(SlotFeedbackEffects.RedOutline));
            Assert.That(r.TextTarget, Is.EqualTo(FeedbackTextTarget.None));
        }

        [Test]
        public void test_feedback_rules_locked_pulse_toasts_unlock_level()
        {
            ActionBarFeedbackResponse r = ActionBarFeedbackRules.Resolve(ActionBarFeedback.LockedPulse);

            Assert.That(r.Effects, Is.EqualTo(SlotFeedbackEffects.LockPulse));
            Assert.That(r.TextKind, Is.EqualTo(FeedbackTextKind.UnlocksAtLevel));
            Assert.That(r.TextTarget, Is.EqualTo(FeedbackTextTarget.Toast));
        }

        [Test]
        public void test_feedback_rules_cooldown_line_goes_to_chat_without_shake()
        {
            ActionBarFeedbackResponse r = ActionBarFeedbackRules.Resolve(ActionBarFeedback.CooldownLine);

            Assert.That(r.Effects, Is.EqualTo(SlotFeedbackEffects.None));
            Assert.That(r.TextKind, Is.EqualTo(FeedbackTextKind.OnCooldown));
            Assert.That(r.TextTarget, Is.EqualTo(FeedbackTextTarget.ChatLine));
        }

        [Test]
        public void test_feedback_rules_cooldown_toast_goes_to_toast_without_shake()
        {
            ActionBarFeedbackResponse r = ActionBarFeedbackRules.Resolve(ActionBarFeedback.CooldownToast);

            Assert.That(r.Effects, Is.EqualTo(SlotFeedbackEffects.None));
            Assert.That(r.TextKind, Is.EqualTo(FeedbackTextKind.OnCooldown));
            Assert.That(r.TextTarget, Is.EqualTo(FeedbackTextTarget.Toast));
        }

        [Test]
        public void test_feedback_rules_insufficient_mana_flashes_slot_and_mp_bar_without_text()
        {
            ActionBarFeedbackResponse r = ActionBarFeedbackRules.Resolve(ActionBarFeedback.InsufficientManaFlash);

            Assert.That(r.Effects, Is.EqualTo(SlotFeedbackEffects.RedFlash));
            Assert.That(r.FlashMpBar, Is.True);
            Assert.That(r.TextTarget, Is.EqualTo(FeedbackTextTarget.None));
        }

        [Test]
        public void test_feedback_rules_unknown_value_is_not_known()
        {
            ActionBarFeedbackResponse r = ActionBarFeedbackRules.Resolve((ActionBarFeedback)200);

            Assert.That(r.Known, Is.False);
        }

        [Test]
        public void test_feedback_rules_every_enum_value_is_known_and_toasts_have_text()
        {
            foreach (ActionBarFeedback value in Enum.GetValues(typeof(ActionBarFeedback)))
            {
                ActionBarFeedbackResponse r = ActionBarFeedbackRules.Resolve(value);
                Assert.That(r.Known, Is.True, value.ToString());
                if (r.TextKind == FeedbackTextKind.Fixed)
                {
                    Assert.That(r.FixedText, Is.Not.Null.And.Not.Empty, value.ToString());
                }
            }
        }

        // ---- AC-2 server-result targets ----

        [Test]
        public void test_feedback_targets_skill_decision_matches_every_slot_with_that_skill_only()
        {
            ActionBarTapDecision d = SkillDecision(ActionBarFeedback.InsufficientManaFlash, SKILL);
            ActionBarLayout layout = new ActionBarLayout(Skill(SKILL), Skill(OTHER_SKILL), Skill(SKILL), Potion(SKILL),
                ActionSlot.Empty, Skill(SKILL), ActionSlot.Empty, ActionSlot.Empty, false);

            bool[] matches = MatchAll(in layout, in d);

            Assert.That(matches, Is.EqualTo(new[] { true, false, true, false, false, true, false, false }));
        }

        [Test]
        public void test_feedback_targets_potion_decision_matches_every_slot_with_that_item_only()
        {
            ActionBarTapDecision d = PotionDecision(ActionBarFeedback.Shake, POTION);
            ActionBarLayout layout = new ActionBarLayout(Potion(POTION), Skill(POTION), Potion(POTION + 1), ActionSlot.Empty,
                ActionSlot.Empty, Potion(POTION), ActionSlot.Empty, ActionSlot.Empty, true);

            bool[] matches = MatchAll(in layout, in d);

            Assert.That(matches, Is.EqualTo(new[] { true, false, false, false, false, true, false, false }));
        }

        [Test]
        public void test_feedback_targets_invalid_skill_matches_nothing()
        {
            var d = new ActionBarTapDecision(ActionBarTapDecisionKind.Feedback, ActionBarFeedback.Shake, SkillID.Invalid,
                ItemID.None, 0);
            ActionBarLayout layout = new ActionBarLayout(Skill(SkillID.Invalid.Value), ActionSlot.Empty, ActionSlot.Empty,
                ActionSlot.Empty, ActionSlot.Empty, ActionSlot.Empty, ActionSlot.Empty, ActionSlot.Empty, false);

            bool[] matches = MatchAll(in layout, in d);

            Assert.That(matches, Has.None.True);
        }

        // ---- AC-4 strings ----

        [Test]
        public void test_action_bar_strings_unlocks_at_level_fills_x()
        {
            string text = ActionBarStrings.UnlocksAtLevel(12);

            Assert.That(text, Is.EqualTo("Unlocks at Level 12."));
        }

        [Test]
        public void test_action_bar_strings_on_cooldown_fills_name()
        {
            string text = ActionBarStrings.OnCooldown("Cleave", false);

            Assert.That(text, Is.EqualTo("Cleave is on cooldown."));
        }

        [TestCase(null, false, "That skill is on cooldown.")]
        [TestCase("", false, "That skill is on cooldown.")]
        [TestCase(null, true, "That potion is on cooldown.")]
        [TestCase("", true, "That potion is on cooldown.")]
        public void test_action_bar_strings_on_cooldown_without_name_uses_fallback(string name, bool isPotion, string expected)
        {
            string text = ActionBarStrings.OnCooldown(name, isPotion);

            Assert.That(text, Is.EqualTo(expected));
        }

        [Test]
        public void test_action_bar_strings_format_replaces_placeholder_anywhere()
        {
            string reordered = ActionBarStrings.Format("En recarga: {name}.", ActionBarStrings.PLACEHOLDER_NAME, "Tajo");

            Assert.That(reordered, Is.EqualTo("En recarga: Tajo."));
        }

        [Test]
        public void test_action_bar_strings_format_null_value_is_empty()
        {
            string text = ActionBarStrings.Format("[{X}]", ActionBarStrings.PLACEHOLDER_LEVEL, null);

            Assert.That(text, Is.EqualTo("[]"));
        }

        // ---- AC-3 / AC-4 text building and name resolution ----

        [Test]
        public void test_feedback_text_skill_cooldown_uses_presentation_name()
        {
            var presentation = new FakePresentation { SkillName = "Cleave" };
            ActionBarTapDecision d = SkillDecision(ActionBarFeedback.CooldownLine, SKILL);

            string text = Build(in d, presentation);

            Assert.That(text, Is.EqualTo("Cleave is on cooldown."));
        }

        [Test]
        public void test_feedback_text_skill_cooldown_without_name_uses_skill_fallback()
        {
            var presentation = new FakePresentation { SkillName = null };
            ActionBarTapDecision d = SkillDecision(ActionBarFeedback.CooldownToast, SKILL);

            string text = Build(in d, presentation);

            Assert.That(text, Is.EqualTo("That skill is on cooldown."));
        }

        [Test]
        public void test_feedback_text_potion_cooldown_uses_item_display_name()
        {
            _items.Add(POTION, "HP Potion (S)");
            ActionBarTapDecision d = PotionDecision(ActionBarFeedback.CooldownToast, POTION);

            string text = Build(in d, new FakePresentation { SkillName = "never used" });

            Assert.That(text, Is.EqualTo("HP Potion (S) is on cooldown."));
        }

        [Test]
        public void test_feedback_text_potion_not_in_database_uses_potion_fallback()
        {
            ActionBarTapDecision d = PotionDecision(ActionBarFeedback.CooldownLine, UNKNOWN_POTION);

            string text = Build(in d, new FakePresentation());

            Assert.That(text, Is.EqualTo("That potion is on cooldown."));
        }

        [Test]
        public void test_feedback_text_locked_pulse_uses_decision_unlock_level()
        {
            var d = new ActionBarTapDecision(ActionBarTapDecisionKind.Feedback, ActionBarFeedback.LockedPulse,
                new SkillID(SKILL), ItemID.None, 15);

            string text = Build(in d, new FakePresentation());

            Assert.That(text, Is.EqualTo("Unlocks at Level 15."));
        }

        [Test]
        public void test_feedback_text_no_text_response_is_empty()
        {
            ActionBarTapDecision d = SkillDecision(ActionBarFeedback.Shake, SKILL);

            string text = Build(in d, new FakePresentation());

            Assert.That(text, Is.Empty);
        }

        // ---- AC-5 toast ----

        [Test]
        public void test_toast_state_visible_until_exactly_duration()
        {
            var toast = new ToastState();
            toast.Show("Select a target", T0, 2000);

            bool hiddenAt1999 = toast.Tick(T0 + 1999d);
            bool visibleAt1999 = toast.IsVisible;
            bool hiddenAt2000 = toast.Tick(T0 + 2000d);

            Assert.That(hiddenAt1999, Is.False);
            Assert.That(visibleAt1999, Is.True);
            Assert.That(hiddenAt2000, Is.True);
            Assert.That(toast.IsVisible, Is.False);
        }

        [Test]
        public void test_toast_state_second_show_replaces_text_and_restarts_timer()
        {
            var toast = new ToastState();
            toast.Show("Select a target", T0, 2000);

            toast.Show("Server error", T0 + 500d, 2000);
            bool hiddenAtFirstEnd = toast.Tick(T0 + 2000d);

            Assert.That(toast.Text, Is.EqualTo("Server error"));
            Assert.That(hiddenAtFirstEnd, Is.False);
            Assert.That(toast.HideAtMs, Is.EqualTo(T0 + 2500d));
        }

        [Test]
        public void test_toast_state_tick_after_hide_reports_nothing()
        {
            var toast = new ToastState();
            toast.Show("Server error", T0, 2000);
            toast.Tick(T0 + 2000d);

            bool again = toast.Tick(T0 + 5000d);

            Assert.That(again, Is.False);
            Assert.That(toast.IsVisible, Is.False);
        }

        [Test]
        public void test_toast_state_hide_stops_at_once()
        {
            var toast = new ToastState();
            toast.Show("Server error", T0, 2000);

            toast.Hide();

            Assert.That(toast.IsVisible, Is.False);
        }

        // ---- Motion curves ----

        [Test]
        public void test_feedback_motion_lock_pulse_peaks_at_half_time()
        {
            Assert.That(ActionBarFeedbackMotion.LockPulseScale(0f), Is.EqualTo(1f));
            Assert.That(ActionBarFeedbackMotion.LockPulseScale(100f), Is.EqualTo(1.2f).Within(0.0001f));
            Assert.That(ActionBarFeedbackMotion.LockPulseScale(199f), Is.GreaterThan(1f));
            Assert.That(ActionBarFeedbackMotion.LockPulseScale(200f), Is.EqualTo(1f));
            Assert.That(ActionBarFeedbackMotion.LockPulseScale(float.NaN), Is.EqualTo(1f));
        }

        [Test]
        public void test_feedback_motion_press_returns_from_0_95_to_1_over_80_ms()
        {
            Assert.That(ActionBarFeedbackMotion.PressReturnScale(0f), Is.EqualTo(0.95f));
            Assert.That(ActionBarFeedbackMotion.PressReturnScale(40f), Is.EqualTo(0.975f).Within(0.0001f));
            Assert.That(ActionBarFeedbackMotion.PressReturnScale(79f), Is.LessThan(1f));
            Assert.That(ActionBarFeedbackMotion.PressReturnScale(80f), Is.EqualTo(1f));
            Assert.That(ActionBarFeedbackMotion.PressReturnScale(float.PositiveInfinity), Is.EqualTo(1f));
            Assert.That(ActionBarFeedbackMotion.PressReturnScale(float.NaN), Is.EqualTo(1f));
        }

        // ---- SlotFeedbackAnimator on a bare slot ----

        [TestCase(false)]
        [TestCase(true)]
        public void test_slot_feedback_animator_red_outline_lasts_200_ms_with_or_without_reduce_motion(bool reduceMotion)
        {
            var (view, animator) = MakeSlot();
            animator.Play(SlotFeedbackEffects.RedOutline, T0, reduceMotion);

            animator.Tick(T0, reduceMotion);
            bool outlineAt0 = view.Outline.ClassListContains(ActionSlotView.CLASS_OUTLINE_ON);
            animator.Tick(T0 + 199d, reduceMotion);
            bool outlineAt199 = view.Outline.ClassListContains(ActionSlotView.CLASS_OUTLINE_ON);
            animator.Tick(T0 + 200d, reduceMotion);
            bool outlineAt200 = view.Outline.ClassListContains(ActionSlotView.CLASS_OUTLINE_ON);

            Assert.That(outlineAt0, Is.True);
            Assert.That(outlineAt199, Is.True);
            Assert.That(outlineAt200, Is.False);
        }

        [Test]
        public void test_slot_feedback_animator_red_outline_never_moves_the_slot()
        {
            var (view, animator) = MakeSlot();
            animator.Play(SlotFeedbackEffects.RedOutline, T0, false);

            animator.Tick(T0 + 15d, false);
            animator.Tick(T0 + 45d, false);

            // The slot shake was removed (user decision 2026-12-02): nothing writes a translate offset.
            Assert.That(view.Root.style.translate.value.x.value, Is.EqualTo(0f));
            Assert.That(view.Outline.ClassListContains(ActionSlotView.CLASS_OUTLINE_ON), Is.True);
        }

        [Test]
        public void test_slot_feedback_animator_lock_pulse_scales_lock()
        {
            var (view, animator) = MakeSlot();
            animator.Play(SlotFeedbackEffects.LockPulse, T0, false);

            animator.Tick(T0, false);
            animator.Tick(T0 + 100d, false);

            Assert.That(view.LockGlyph.style.scale.value.value.x, Is.EqualTo(1.2f).Within(0.001f));
            Assert.That(view.LockGlyph.Tinted, Is.False);
        }

        [Test]
        public void test_slot_feedback_animator_lock_pulse_under_reduce_motion_tints_lock_200_ms()
        {
            var (view, animator) = MakeSlot();
            animator.Play(SlotFeedbackEffects.LockPulse, T0, true);

            animator.Tick(T0 + 199d, true);
            bool tintedAt199 = view.LockGlyph.Tinted;
            animator.Tick(T0 + 200d, true);

            Assert.That(tintedAt199, Is.True);
            Assert.That(view.LockGlyph.Tinted, Is.False);
        }

        [Test]
        public void test_slot_feedback_animator_red_flash_lasts_exactly_300_ms()
        {
            var (view, animator) = MakeSlot();
            animator.Play(SlotFeedbackEffects.RedFlash, T0, false);

            animator.Tick(T0 + 299d, false);
            bool redAt299 = view.Tint.ClassListContains(ActionSlotView.CLASS_TINT_RED);
            animator.Tick(T0 + 300d, false);

            Assert.That(redAt299, Is.True);
            Assert.That(view.Tint.ClassListContains(ActionSlotView.CLASS_TINT_RED), Is.False);
        }

        [Test]
        public void test_slot_feedback_animator_silenced_shows_purple_300_ms_and_x_500_ms()
        {
            var (view, animator) = MakeSlot();
            animator.Play(SlotFeedbackEffects.SilencedFlash, T0, true);   // flashes stay under Reduce Motion

            animator.Tick(T0 + 299d, true);
            bool purpleAt299 = view.Tint.ClassListContains(ActionSlotView.CLASS_TINT_PURPLE);
            animator.Tick(T0 + 300d, true);
            bool purpleAt300 = view.Tint.ClassListContains(ActionSlotView.CLASS_TINT_PURPLE);
            DisplayStyle xAt300 = view.SilencedX.style.display.value;
            animator.Tick(T0 + 499d, true);
            DisplayStyle xAt499 = view.SilencedX.style.display.value;
            animator.Tick(T0 + 500d, true);

            Assert.That(purpleAt299, Is.True);
            Assert.That(purpleAt300, Is.False);
            Assert.That(xAt300, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(xAt499, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(view.SilencedX.style.display.value, Is.EqualTo(DisplayStyle.None));
        }

        [Test]
        public void test_slot_feedback_animator_red_flash_replaces_purple()
        {
            var (view, animator) = MakeSlot();
            animator.Play(SlotFeedbackEffects.SilencedFlash, T0, false);
            animator.Tick(T0 + 50d, false);

            animator.Play(SlotFeedbackEffects.RedFlash, T0 + 100d, false);
            animator.Tick(T0 + 150d, false);

            Assert.That(view.Tint.ClassListContains(ActionSlotView.CLASS_TINT_RED), Is.True);
            Assert.That(view.Tint.ClassListContains(ActionSlotView.CLASS_TINT_PURPLE), Is.False);
        }

        [Test]
        public void test_slot_feedback_animator_press_scales_down_and_returns_over_80_ms()
        {
            var (view, animator) = MakeSlot();
            animator.SetPressed(true, T0);
            animator.Tick(T0 + 10d, false);
            float pressed = view.Root.style.scale.value.value.x;

            animator.SetPressed(false, T0 + 20d);
            animator.Tick(T0 + 99d, false);   // 79 ms after release
            float at79 = view.Root.style.scale.value.value.x;
            animator.Tick(T0 + 100d, false);  // 80 ms after release

            Assert.That(pressed, Is.EqualTo(0.95f));
            Assert.That(at79, Is.LessThan(1f));
            Assert.That(view.Root.style.scale.value.value.x, Is.EqualTo(1f));
        }

        [Test]
        public void test_slot_feedback_animator_reduce_motion_mid_press_restores_scale_1()
        {
            var (view, animator) = MakeSlot();
            animator.SetPressed(true, T0);
            animator.Tick(T0 + 10d, false);

            animator.Tick(T0 + 20d, true);

            Assert.That(view.Root.style.scale.value.value.x, Is.EqualTo(1f));
        }

        [Test]
        public void test_slot_feedback_animator_reset_clears_running_effects()
        {
            var (view, animator) = MakeSlot();
            animator.Play(SlotFeedbackEffects.RedFlash | SlotFeedbackEffects.SilencedFlash, T0, false);
            animator.Tick(T0 + 10d, false);

            animator.Reset();

            Assert.That(view.Tint.ClassListContains(ActionSlotView.CLASS_TINT_RED), Is.False);
            Assert.That(view.Tint.ClassListContains(ActionSlotView.CLASS_TINT_PURPLE), Is.False);
            Assert.That(view.SilencedX.style.display.value, Is.EqualTo(DisplayStyle.None));
        }

        [Test]
        public void test_slot_feedback_animator_play_after_idle_wakes_up_again()
        {
            var (view, animator) = MakeSlot();
            animator.Play(SlotFeedbackEffects.RedFlash, T0, false);
            animator.Tick(T0 + 10d, false);
            animator.Tick(T0 + 400d, false);   // back at rest → idle

            animator.Play(SlotFeedbackEffects.RedFlash, T0 + 1000d, false);
            animator.Tick(T0 + 1010d, false);

            Assert.That(view.Tint.ClassListContains(ActionSlotView.CLASS_TINT_RED), Is.True);
        }

        // ---- Helpers ----

        private (ActionSlotView view, SlotFeedbackAnimator animator) MakeSlot()
        {
            var view = new ActionSlotView(new VisualElement(), Color.white);
            _views.Add(view);
            return (view, new SlotFeedbackAnimator(view));
        }

        private string Build(in ActionBarTapDecision decision, IActionSlotPresentationSource presentation)
        {
            ActionBarFeedbackResponse response = ActionBarFeedbackRules.Resolve(decision.Feedback);
            return ActionBarFeedbackText.Build(in response, in decision, presentation, _items);
        }

        private static bool[] MatchAll(in ActionBarLayout layout, in ActionBarTapDecision decision)
        {
            var result = new bool[ActionBarLayout.SLOT_COUNT];
            for (int i = 0; i < result.Length; i++)
            {
                ActionSlot slot = layout[i];
                result[i] = ActionBarFeedbackRules.IsServerResultTarget(in slot, in decision);
            }

            return result;
        }

        private static ActionBarTapDecision SkillDecision(ActionBarFeedback feedback, uint skillId) =>
            new ActionBarTapDecision(ActionBarTapDecisionKind.Feedback, feedback, new SkillID(skillId), ItemID.None, 0);

        private static ActionBarTapDecision PotionDecision(ActionBarFeedback feedback, uint itemId) =>
            new ActionBarTapDecision(ActionBarTapDecisionKind.Feedback, feedback, SkillID.Invalid, new ItemID(itemId), 0);

        private static ActionSlot Skill(uint id) => new ActionSlot(ActionSlotKind.Skill, id);

        private static ActionSlot Potion(uint id) => new ActionSlot(ActionSlotKind.Potion, id);

        private sealed class FakePresentation : IActionSlotPresentationSource
        {
            public string SkillName { get; set; }

            public Sprite GetSkillIcon(SkillID skillId) => null;
            public string GetSkillName(SkillID skillId) => SkillName;
            public Sprite GetItemIcon(ItemID itemId) => null;
            public string GetPotionTierLabel(ItemID itemId) => null;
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
