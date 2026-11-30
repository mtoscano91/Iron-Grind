using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using IronGrind.CharacterStats;
using IronGrind.CombatUI;
using IronGrind.ItemDatabase;
using IronGrind.Networking;
using IronGrind.SkillSystem;
using IronGrind.Tests.EditMode.ItemDatabase;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;

namespace IronGrind.Tests.EditMode.CombatUI
{
    /// <summary>
    /// Combat UI Story 006: tap pre-checks, request sending, result feedback, once-per-cooldown line and layout send
    /// debounce (<see cref="ActionBarTapPipeline"/>; combat-ui.md CR-CUI-10, 14, 16–18, EC-CUI-7, 9; action-bar.md States;
    /// action-bar layout quick spec rules 4–5).
    /// </summary>
    [TestFixture]
    public class ActionBarTapPipeline_tests
    {
        private const uint STAB = 11u;                 // SingleHostile, 40-tick cooldown
        private const uint HEAL = 12u;                 // SingleFriendly, 60-tick cooldown
        private const uint GUARD = 13u;                // Self, 100-tick cooldown
        private const uint SLASH = 14u;                // SingleHostile, no cooldown
        private const uint LOCKED_SKILL = 15u;         // unlocks at level 5
        private const uint HP_SMALL = 101u;
        private const uint MP_SMALL = 102u;
        private const uint BROKEN_POTION = 103u;       // no ConsumableData
        private const uint MISSING_POTION = 999u;      // not in the item database
        private const int STAB_COOLDOWN_TICKS = 40;
        private const int HEAL_COOLDOWN_TICKS = 60;
        private const int GUARD_COOLDOWN_TICKS = 100;
        private const int LOCKED_SKILL_LEVEL = 5;
        private const float HP_SMALL_COOLDOWN = 20f;
        private const float MP_SMALL_COOLDOWN = 25f;
        private const uint NOW = 4000u;
        private const uint HOSTILE = 501u;
        private const uint FRIEND = 502u;
        private const uint ME = 500u;
        private const int DEBOUNCE_MS = 300;
        private const float FRAME = 0.05f;

        private FakeBar _bar;
        private FakeSkills _skills;
        private FakeDeath _death;
        private FakeTargets _targets;
        private FakeParty _party;
        private FakeResources _resources;
        private FakeItems _items;
        private RecordingUseSender _useSender;
        private PotionClientCooldowns _potions;
        private RecordingSkillSender _skillSender;
        private RecordingPrediction _prediction;
        private RecordingLayoutSender _layoutSender;
        private ActionBarTapPipeline _pipeline;

        [SetUp]
        public void SetUp()
        {
            _bar = new FakeBar();
            _skills = new FakeSkills();
            _skills.Add(STAB, TargetConstraint.SingleHostile, STAB_COOLDOWN_TICKS, 1);
            _skills.Add(HEAL, TargetConstraint.SingleFriendly, HEAL_COOLDOWN_TICKS, 1);
            _skills.Add(GUARD, TargetConstraint.Self, GUARD_COOLDOWN_TICKS, 1);
            _skills.Add(SLASH, TargetConstraint.SingleHostile, 0, 1);
            _skills.Add(LOCKED_SKILL, TargetConstraint.SingleHostile, STAB_COOLDOWN_TICKS, LOCKED_SKILL_LEVEL);
            _skills.Unlocked.Remove(new SkillID(LOCKED_SKILL));
            _death = new FakeDeath();
            _targets = new FakeTargets { LocalPlayerEntityId = ME };
            _party = new FakeParty();
            _resources = new FakeResources { CurrentHP = 50, MaxHP = 100, CurrentMP = 20, MaxMP = 80 };
            _items = new FakeItems();
            _items.Add(HP_SMALL, EffectType.RestoreHP, HP_SMALL_COOLDOWN);
            _items.Add(MP_SMALL, EffectType.RestoreMP, MP_SMALL_COOLDOWN);
            _items.AddWithoutConsumable(BROKEN_POTION);
            _useSender = new RecordingUseSender();
            _potions = new PotionClientCooldowns(_items, _useSender);
            _potions.SetStock(new ItemID(HP_SMALL), 3);
            _potions.SetStock(new ItemID(MP_SMALL), 3);
            _skillSender = new RecordingSkillSender();
            _prediction = new RecordingPrediction();
            _layoutSender = new RecordingLayoutSender();
            _pipeline = NewPipeline(DEBOUNCE_MS);
        }

        [TearDown]
        public void TearDown()
        {
            _items.Dispose();
        }

        // ── Construction ─────────────────────────────────────────────────────

        [TestCase(99, TestName = "test_tap_pipeline_debounce_99_ms_throws")]
        [TestCase(1001, TestName = "test_tap_pipeline_debounce_1001_ms_throws")]
        public void test_tap_pipeline_debounce_out_of_range_throws(int debounceMs)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => NewPipeline(debounceMs));
        }

        [TestCase(100, TestName = "test_tap_pipeline_debounce_100_ms_is_accepted")]
        [TestCase(1000, TestName = "test_tap_pipeline_debounce_1000_ms_is_accepted")]
        public void test_tap_pipeline_debounce_bounds_are_accepted(int debounceMs)
        {
            Assert.DoesNotThrow(() => NewPipeline(debounceMs));
        }

        [Test]
        public void test_tap_pipeline_null_dependency_throws()
        {
            Assert.Throws<ArgumentNullException>(() => new ActionBarTapPipeline(null, _skills, _death, _targets, _party,
                _resources, _items, _potions, _skillSender, _prediction, _layoutSender, DEBOUNCE_MS));
            Assert.Throws<ArgumentNullException>(() => new ActionBarTapPipeline(_bar, _skills, _death, _targets, _party,
                _resources, _items, _potions, _skillSender, _prediction, null, DEBOUNCE_MS));
        }

        // ── AC-1 Skill tap order ─────────────────────────────────────────────

        [Test]
        public void test_tap_pipeline_empty_slot_gives_hint()
        {
            ActionBarTapDecision decision = _pipeline.OnSlotTapped(0, NOW);

            AssertFeedback(decision, ActionBarFeedback.EmptySlotHint);
            AssertNothingSent();
        }

        [Test]
        public void test_tap_pipeline_locked_skill_pulses_with_unlock_level()
        {
            BindSkill(0, LOCKED_SKILL);

            ActionBarTapDecision decision = _pipeline.OnSlotTapped(0, NOW);

            AssertFeedback(decision, ActionBarFeedback.LockedPulse);
            Assert.AreEqual(LOCKED_SKILL_LEVEL, decision.UnlockLevel);
            Assert.AreEqual(new SkillID(LOCKED_SKILL), decision.SkillId);
            AssertNothingSent();
        }

        [Test]
        public void test_tap_pipeline_locked_and_dead_pulses()
        {
            BindSkill(0, LOCKED_SKILL);
            _death.IsDeadOrRespawning = true;

            AssertFeedback(_pipeline.OnSlotTapped(0, NOW), ActionBarFeedback.LockedPulse);
        }

        [Test]
        public void test_tap_pipeline_locked_and_on_cooldown_pulses()
        {
            BindSkill(0, LOCKED_SKILL);
            StartSkillCooldown(LOCKED_SKILL, NOW + 20u);

            AssertFeedback(_pipeline.OnSlotTapped(0, NOW), ActionBarFeedback.LockedPulse);
        }

        [Test]
        public void test_tap_pipeline_dead_skill_tap_shakes()
        {
            BindSkill(0, STAB);
            _targets.HostileTargetId = HOSTILE;
            _death.IsDeadOrRespawning = true;

            AssertFeedback(_pipeline.OnSlotTapped(0, NOW), ActionBarFeedback.Shake);
            AssertNothingSent();
        }

        [Test]
        public void test_tap_pipeline_dead_and_on_cooldown_shakes()
        {
            BindSkill(0, STAB);
            StartSkillCooldown(STAB, NOW + 20u);
            _death.IsDeadOrRespawning = true;

            AssertFeedback(_pipeline.OnSlotTapped(0, NOW), ActionBarFeedback.Shake);
        }

        [Test]
        public void test_tap_pipeline_skill_on_cooldown_writes_toast_solo_and_sends_nothing()
        {
            BindSkill(0, STAB);
            StartSkillCooldown(STAB, NOW + 20u);
            _targets.HostileTargetId = HOSTILE;

            ActionBarTapDecision decision = _pipeline.OnSlotTapped(0, NOW);

            AssertFeedback(decision, ActionBarFeedback.CooldownToast);
            Assert.AreEqual(new SkillID(STAB), decision.SkillId);
            AssertNothingSent();
        }

        [Test]
        public void test_tap_pipeline_skill_on_cooldown_in_party_writes_chat_line()
        {
            BindSkill(0, STAB);
            StartSkillCooldown(STAB, NOW + 20u);
            _party.IsInParty = true;

            AssertFeedback(_pipeline.OnSlotTapped(0, NOW), ActionBarFeedback.CooldownLine);
        }

        [Test]
        public void test_tap_pipeline_hostile_skill_without_target_asks_for_one()
        {
            BindSkill(0, STAB);

            AssertFeedback(_pipeline.OnSlotTapped(0, NOW), ActionBarFeedback.SelectTarget);
            AssertNothingSent();
        }

        [Test]
        public void test_tap_pipeline_friendly_skill_without_target_in_party_asks_for_one()
        {
            BindSkill(0, HEAL);
            _party.IsInParty = true;

            AssertFeedback(_pipeline.OnSlotTapped(0, NOW), ActionBarFeedback.SelectTarget);
            AssertNothingSent();
        }

        [Test]
        public void test_tap_pipeline_friendly_skill_solo_targets_self()
        {
            BindSkill(0, HEAL);

            ActionBarTapDecision decision = _pipeline.OnSlotTapped(0, NOW);

            Assert.AreEqual(ActionBarTapDecisionKind.SentSkillCast, decision.Kind);
            AssertSkillSent(HEAL, ME);
        }

        [Test]
        public void test_tap_pipeline_friendly_skill_with_target_targets_it()
        {
            BindSkill(0, HEAL);
            _party.IsInParty = true;
            _targets.FriendlyTargetId = FRIEND;

            _pipeline.OnSlotTapped(0, NOW);

            AssertSkillSent(HEAL, FRIEND);
        }

        [Test]
        public void test_tap_pipeline_self_skill_targets_self_without_check()
        {
            BindSkill(0, GUARD);
            _party.IsInParty = true;

            _pipeline.OnSlotTapped(0, NOW);

            AssertSkillSent(GUARD, ME);
        }

        [Test]
        public void test_tap_pipeline_skill_pass_sends_once_and_predicts_cooldown()
        {
            BindSkill(0, STAB);
            _targets.HostileTargetId = HOSTILE;

            ActionBarTapDecision decision = _pipeline.OnSlotTapped(0, NOW);

            Assert.AreEqual(ActionBarTapDecisionKind.SentSkillCast, decision.Kind);
            Assert.AreEqual(ActionBarFeedback.None, decision.Feedback);
            Assert.AreEqual(new SkillID(STAB), decision.SkillId);
            AssertSkillSent(STAB, HOSTILE);
            Assert.AreEqual(1, _prediction.Predicted.Count);
            Assert.AreEqual(new SkillID(STAB), _prediction.Predicted[0].SkillId);
            Assert.AreEqual(NOW + (uint)STAB_COOLDOWN_TICKS, _prediction.Predicted[0].ExpiryTick);
        }

        [Test]
        public void test_tap_pipeline_skill_without_cooldown_sends_without_prediction()
        {
            BindSkill(0, SLASH);
            _targets.HostileTargetId = HOSTILE;

            _pipeline.OnSlotTapped(0, NOW);

            AssertSkillSent(SLASH, HOSTILE);
            Assert.AreEqual(0, _prediction.Predicted.Count);
        }

        [Test]
        public void test_tap_pipeline_skill_with_expired_cooldown_sends()
        {
            BindSkill(0, STAB);
            StartSkillCooldown(STAB, NOW);   // expires exactly now
            _targets.HostileTargetId = HOSTILE;

            Assert.AreEqual(ActionBarTapDecisionKind.SentSkillCast, _pipeline.OnSlotTapped(0, NOW).Kind);
        }

        [Test]
        public void test_tap_pipeline_skill_cold_start_without_cooldown_data_sends()
        {
            BindSkill(0, STAB);
            _skills.Expiry[new SkillID(STAB)] = NOW + 20u;   // no HasCooldownData → Ready (CR-CUI-20)
            _targets.HostileTargetId = HOSTILE;

            Assert.AreEqual(ActionBarTapDecisionKind.SentSkillCast, _pipeline.OnSlotTapped(0, NOW).Kind);
        }

        // ── AC-2 Potion tap order ────────────────────────────────────────────

        [Test]
        public void test_tap_pipeline_dead_potion_tap_shakes()
        {
            BindPotion(0, HP_SMALL);
            _death.IsDeadOrRespawning = true;

            AssertFeedback(_pipeline.OnSlotTapped(0, NOW), ActionBarFeedback.Shake);
            Assert.AreEqual(0, _useSender.Count);
        }

        [Test]
        public void test_tap_pipeline_potion_on_cooldown_and_out_of_stock_writes_cooldown_line()
        {
            BindPotion(0, HP_SMALL);
            _pipeline.OnSlotTapped(0, NOW);              // HP timer starts
            _potions.SetStock(new ItemID(HP_SMALL), 0);

            ActionBarTapDecision decision = _pipeline.OnSlotTapped(0, NOW);

            AssertFeedback(decision, ActionBarFeedback.CooldownToast);
            Assert.AreEqual(new ItemID(HP_SMALL), decision.ItemId);
            Assert.AreEqual(1, _useSender.Count);
        }

        [Test]
        public void test_tap_pipeline_potion_out_of_stock_and_full_hp_says_no_potions()
        {
            BindPotion(0, HP_SMALL);
            _potions.SetStock(new ItemID(HP_SMALL), 0);
            _resources.CurrentHP = _resources.MaxHP;

            AssertFeedback(_pipeline.OnSlotTapped(0, NOW), ActionBarFeedback.NoPotionsLeft);
            Assert.AreEqual(0, _useSender.Count);
        }

        [Test]
        public void test_tap_pipeline_potion_at_full_hp_is_refused()
        {
            BindPotion(0, HP_SMALL);
            _resources.CurrentHP = _resources.MaxHP;

            AssertFeedback(_pipeline.OnSlotTapped(0, NOW), ActionBarFeedback.FullHp);
            Assert.AreEqual(0, _useSender.Count);
        }

        [Test]
        public void test_tap_pipeline_mp_potion_at_full_mp_is_refused_even_with_hp_missing()
        {
            BindPotion(0, MP_SMALL);
            _resources.CurrentMP = _resources.MaxMP;

            AssertFeedback(_pipeline.OnSlotTapped(0, NOW), ActionBarFeedback.FullMp);
        }

        [Test]
        public void test_tap_pipeline_potion_pass_sends_and_starts_type_timer()
        {
            BindPotion(0, HP_SMALL);

            ActionBarTapDecision decision = _pipeline.OnSlotTapped(0, NOW);

            Assert.AreEqual(ActionBarTapDecisionKind.SentUseItem, decision.Kind);
            Assert.AreEqual(new ItemID(HP_SMALL), decision.ItemId);
            Assert.AreEqual(1, _useSender.Count);
            Assert.AreEqual(HP_SMALL_COOLDOWN, _potions.GetCooldownRemaining(EffectType.RestoreHP));
            Assert.AreEqual(0, _skillSender.Sent.Count);
        }

        [TestCase(MISSING_POTION, TestName = "test_tap_pipeline_potion_missing_from_database_went_wrong")]
        [TestCase(BROKEN_POTION, TestName = "test_tap_pipeline_potion_without_consumable_data_went_wrong")]
        public void test_tap_pipeline_unusable_potion_went_wrong(uint itemId)
        {
            BindPotion(0, itemId);
            _potions.SetStock(new ItemID(itemId), 3);
            LogAssert.Expect(LogType.Warning, new Regex("no usable ConsumableData"));

            AssertFeedback(_pipeline.OnSlotTapped(0, NOW), ActionBarFeedback.SomethingWentWrong);
            Assert.AreEqual(0, _useSender.Count);
        }

        // ── AC-3 Once per cooldown ───────────────────────────────────────────

        [Test]
        public void test_tap_pipeline_six_taps_in_one_skill_cooldown_write_one_line()
        {
            BindSkill(0, STAB);
            StartSkillCooldown(STAB, NOW + 30u);
            _party.IsInParty = true;

            AssertFeedback(_pipeline.OnSlotTapped(0, NOW), ActionBarFeedback.CooldownLine);
            for (int i = 1; i < 6; i++)
            {
                AssertFeedback(_pipeline.OnSlotTapped(0, NOW + (uint)i), ActionBarFeedback.Silent);
            }
        }

        [Test]
        public void test_tap_pipeline_new_skill_cooldown_writes_the_line_again()
        {
            BindSkill(0, STAB);
            StartSkillCooldown(STAB, NOW + 30u);
            _party.IsInParty = true;
            _pipeline.OnSlotTapped(0, NOW);   // line for the first cooldown

            StartSkillCooldown(STAB, NOW + 130u);   // a new cast, a new expiry (30 ticks left at NOW + 100)

            AssertFeedback(_pipeline.OnSlotTapped(0, NOW + 100u), ActionBarFeedback.CooldownLine);
        }

        [Test]
        public void test_tap_pipeline_duplicate_skill_slots_share_one_line()
        {
            BindSkill(0, STAB);
            BindSkill(1, STAB);
            StartSkillCooldown(STAB, NOW + 30u);

            AssertFeedback(_pipeline.OnSlotTapped(0, NOW), ActionBarFeedback.CooldownToast);
            AssertFeedback(_pipeline.OnSlotTapped(1, NOW), ActionBarFeedback.Silent);
        }

        [Test]
        public void test_tap_pipeline_potion_line_once_until_next_use_is_sent()
        {
            BindPotion(0, HP_SMALL);
            _pipeline.OnSlotTapped(0, NOW);                                        // Sent, HP timer 20 s

            AssertFeedback(_pipeline.OnSlotTapped(0, NOW), ActionBarFeedback.CooldownToast);
            AssertFeedback(_pipeline.OnSlotTapped(0, NOW), ActionBarFeedback.Silent);

            _potions.Tick(HP_SMALL_COOLDOWN);
            Assert.AreEqual(ActionBarTapDecisionKind.SentUseItem, _pipeline.OnSlotTapped(0, NOW).Kind);
            AssertFeedback(_pipeline.OnSlotTapped(0, NOW), ActionBarFeedback.CooldownToast);
        }

        [Test]
        public void test_tap_pipeline_hp_and_mp_lines_are_independent()
        {
            BindPotion(0, HP_SMALL);
            BindPotion(1, MP_SMALL);
            _pipeline.OnSlotTapped(0, NOW);
            _pipeline.OnSlotTapped(1, NOW);

            AssertFeedback(_pipeline.OnSlotTapped(0, NOW), ActionBarFeedback.CooldownToast);
            AssertFeedback(_pipeline.OnSlotTapped(1, NOW), ActionBarFeedback.CooldownToast);
        }

        [Test]
        public void test_tap_pipeline_server_on_cooldown_after_tap_line_is_silent()
        {
            BindPotion(0, HP_SMALL);
            _pipeline.OnSlotTapped(0, NOW);                                        // request 1
            AssertFeedback(_pipeline.OnSlotTapped(0, NOW), ActionBarFeedback.CooldownToast);

            ActionBarTapDecision decision = _pipeline.OnUseItemRejected(1u, UseItemRejectedReason.RejectedOnCooldown);

            AssertFeedback(decision, ActionBarFeedback.Silent);
            Assert.AreEqual(0f, _potions.GetCooldownRemaining(EffectType.RestoreHP), "the prediction is cleared");
        }

        // ── AC-4 Skill results ───────────────────────────────────────────────

        [Test]
        public void test_tap_pipeline_accepted_skill_result_is_silent_without_revert()
        {
            AssertFeedback(_pipeline.OnSkillCastResult(new SkillID(STAB), true, default), ActionBarFeedback.Silent);
            Assert.AreEqual(0, _prediction.Reverted.Count);
        }

        [TestCase(SkillCastRejectionCode.SkillLocked, ActionBarFeedback.LockedPulse,
            TestName = "test_tap_pipeline_skill_locked_result_pulses")]
        [TestCase(SkillCastRejectionCode.OnCooldown, ActionBarFeedback.CooldownToast,
            TestName = "test_tap_pipeline_skill_on_cooldown_result_writes_line")]
        [TestCase(SkillCastRejectionCode.InvalidTarget, ActionBarFeedback.NoValidTarget,
            TestName = "test_tap_pipeline_skill_invalid_target_result_toasts")]
        [TestCase(SkillCastRejectionCode.OutOfRange, ActionBarFeedback.OutOfRange,
            TestName = "test_tap_pipeline_skill_out_of_range_result_toasts")]
        [TestCase(SkillCastRejectionCode.InsufficientMana, ActionBarFeedback.InsufficientManaFlash,
            TestName = "test_tap_pipeline_skill_insufficient_mana_result_flashes")]
        [TestCase(SkillCastRejectionCode.ServerError, ActionBarFeedback.ServerErrorToast,
            TestName = "test_tap_pipeline_skill_server_error_result_toasts")]
        [TestCase(SkillCastRejectionCode.Silenced, ActionBarFeedback.SilencedFlash,
            TestName = "test_tap_pipeline_skill_silenced_result_flashes")]
        [TestCase(SkillCastRejectionCode.CasterNotAlive, ActionBarFeedback.Shake,
            TestName = "test_tap_pipeline_skill_caster_not_alive_result_shakes")]
        public void test_tap_pipeline_skill_rejection_maps_and_reverts(SkillCastRejectionCode code,
            ActionBarFeedback expected)
        {
            ActionBarTapDecision decision = _pipeline.OnSkillCastResult(new SkillID(STAB), false, code);

            AssertFeedback(decision, expected);
            Assert.AreEqual(new SkillID(STAB), decision.SkillId);
            Assert.AreEqual(1, _prediction.Reverted.Count);
            Assert.AreEqual(new SkillID(STAB), _prediction.Reverted[0]);
        }

        [Test]
        public void test_tap_pipeline_skill_locked_result_carries_unlock_level()
        {
            ActionBarTapDecision decision = _pipeline.OnSkillCastResult(new SkillID(LOCKED_SKILL), false,
                SkillCastRejectionCode.SkillLocked);

            Assert.AreEqual(LOCKED_SKILL_LEVEL, decision.UnlockLevel);
        }

        [Test]
        public void test_tap_pipeline_skill_invalid_skill_result_is_silent_with_warning()
        {
            LogAssert.Expect(LogType.Warning, new Regex("InvalidSkill"));

            ActionBarTapDecision decision = _pipeline.OnSkillCastResult(new SkillID(STAB), false,
                SkillCastRejectionCode.InvalidSkill);

            AssertFeedback(decision, ActionBarFeedback.Silent);
            Assert.AreEqual(1, _prediction.Reverted.Count);
        }

        [Test]
        public void test_tap_pipeline_skill_unknown_code_is_server_error_with_warning()
        {
            LogAssert.Expect(LogType.Warning, new Regex("unknown rejection code 200"));

            ActionBarTapDecision decision = _pipeline.OnSkillCastResult(new SkillID(STAB), false,
                (SkillCastRejectionCode)200);

            AssertFeedback(decision, ActionBarFeedback.ServerErrorToast);
            Assert.AreEqual(1, _prediction.Reverted.Count);
        }

        [Test]
        public void test_tap_pipeline_skill_on_cooldown_result_follows_once_rule()
        {
            BindSkill(0, STAB);
            StartSkillCooldown(STAB, NOW + 30u);
            AssertFeedback(_pipeline.OnSlotTapped(0, NOW), ActionBarFeedback.CooldownToast);

            AssertFeedback(_pipeline.OnSkillCastResult(new SkillID(STAB), false, SkillCastRejectionCode.OnCooldown),
                ActionBarFeedback.Silent);
        }

        // ── AC-5 Potion rejections ───────────────────────────────────────────

        [TestCase(UseItemRejectedReason.RejectedNoItem, ActionBarFeedback.NoPotionsLeftToast,
            TestName = "test_tap_pipeline_potion_no_item_rejection_toasts")]
        [TestCase(UseItemRejectedReason.RejectedInvalidTarget, ActionBarFeedback.NoMpToRestore,
            TestName = "test_tap_pipeline_potion_invalid_target_rejection_toasts")]
        [TestCase(UseItemRejectedReason.RejectedOnCooldown, ActionBarFeedback.CooldownToast,
            TestName = "test_tap_pipeline_potion_on_cooldown_rejection_writes_line")]
        [TestCase(UseItemRejectedReason.CharacterDead, ActionBarFeedback.Shake,
            TestName = "test_tap_pipeline_potion_character_dead_rejection_shakes")]
        [TestCase(UseItemRejectedReason.RejectedInvalidItem, ActionBarFeedback.SomethingWentWrong,
            TestName = "test_tap_pipeline_potion_invalid_item_rejection_went_wrong")]
        [TestCase(UseItemRejectedReason.ServerError, ActionBarFeedback.SomethingWentWrong,
            TestName = "test_tap_pipeline_potion_server_error_rejection_went_wrong")]
        [TestCase(UseItemRejectedReason.RejectedRateLimited, ActionBarFeedback.Silent,
            TestName = "test_tap_pipeline_potion_rate_limited_rejection_is_silent")]
        public void test_tap_pipeline_potion_rejection_maps_and_clears(UseItemRejectedReason reason,
            ActionBarFeedback expected)
        {
            BindPotion(0, MP_SMALL);
            _pipeline.OnSlotTapped(0, NOW);   // request 1

            ActionBarTapDecision decision = _pipeline.OnUseItemRejected(1u, reason);

            AssertFeedback(decision, expected);
            Assert.AreEqual(0f, _potions.GetCooldownRemaining(EffectType.RestoreMP));
            if (expected != ActionBarFeedback.Silent)
            {
                Assert.AreEqual(new ItemID(MP_SMALL), decision.ItemId);
            }
        }

        [Test]
        public void test_tap_pipeline_potion_unknown_request_rejection_is_silent()
        {
            LogAssert.Expect(LogType.Warning, new Regex("unknown requestId 42"));

            AssertFeedback(_pipeline.OnUseItemRejected(42u, UseItemRejectedReason.RejectedNoItem), ActionBarFeedback.Silent);
        }

        // ── AC-6 Collapsed and multi-touch ───────────────────────────────────

        [Test]
        public void test_tap_pipeline_expanded_row_tap_while_collapsed_is_ignored()
        {
            BindSkill(5, STAB);
            _targets.HostileTargetId = HOSTILE;

            ActionBarTapDecision decision = _pipeline.OnSlotTapped(5, NOW);

            Assert.AreEqual(ActionBarTapDecision.Ignored, decision);
            AssertNothingSent();
        }

        [Test]
        public void test_tap_pipeline_expanded_row_tap_while_expanded_acts()
        {
            BindSkill(5, STAB);
            _bar.SetExpanded(true);
            _targets.HostileTargetId = HOSTILE;

            Assert.AreEqual(ActionBarTapDecisionKind.SentSkillCast, _pipeline.OnSlotTapped(5, NOW).Kind);
        }

        [Test]
        public void test_tap_pipeline_empty_expanded_slot_while_collapsed_is_ignored()
        {
            Assert.AreEqual(ActionBarTapDecision.Ignored, _pipeline.OnSlotTapped(7, NOW));
        }

        [Test]
        public void test_tap_pipeline_two_taps_in_one_frame_send_two_requests()
        {
            BindSkill(0, STAB);
            BindPotion(1, HP_SMALL);
            _targets.HostileTargetId = HOSTILE;

            ActionBarTapDecision first = _pipeline.OnSlotTapped(0, NOW);
            ActionBarTapDecision second = _pipeline.OnSlotTapped(1, NOW);

            Assert.AreEqual(ActionBarTapDecisionKind.SentSkillCast, first.Kind);
            Assert.AreEqual(ActionBarTapDecisionKind.SentUseItem, second.Kind);
            Assert.AreEqual(1, _skillSender.Sent.Count);
            Assert.AreEqual(1, _useSender.Count);
        }

        [TestCase(-1, TestName = "test_tap_pipeline_slot_index_minus_one_throws")]
        [TestCase(8, TestName = "test_tap_pipeline_slot_index_eight_throws")]
        public void test_tap_pipeline_slot_index_out_of_range_throws(int slotIndex)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => _pipeline.OnSlotTapped(slotIndex, NOW));
        }

        // ── AC-7 Layout send debounce ────────────────────────────────────────

        [Test]
        public void test_tap_pipeline_five_edits_in_300_ms_send_one_final_layout()
        {
            for (uint i = 1u; i <= 5u; i++)
            {
                _pipeline.OnLocalLayoutEdited(LayoutWithSkillInS1(i));
                _pipeline.Tick(FRAME);
            }

            Assert.AreEqual(0, _layoutSender.Sent.Count, "no send inside the burst");
            Assert.IsTrue(_pipeline.IsLayoutSendPending);

            _pipeline.Tick(0.2f);    // 0.25 s since the last edit
            Assert.AreEqual(0, _layoutSender.Sent.Count);
            _pipeline.Tick(0.1f);    // 0.35 s (past 0.30 s without relying on exact float sums)
            Assert.AreEqual(1, _layoutSender.Sent.Count);
            Assert.AreEqual(LayoutWithSkillInS1(5u), _layoutSender.Sent[0]);
            Assert.IsFalse(_pipeline.IsLayoutSendPending);

            _pipeline.Tick(1f);
            Assert.AreEqual(1, _layoutSender.Sent.Count, "sent once only");
        }

        [Test]
        public void test_tap_pipeline_server_push_cancels_pending_send()
        {
            _pipeline.OnLocalLayoutEdited(LayoutWithSkillInS1(STAB));
            _pipeline.Tick(FRAME);

            _pipeline.OnServerLayoutApplied(LayoutWithSkillInS1(HEAL));
            _pipeline.Tick(1f);

            Assert.AreEqual(0, _layoutSender.Sent.Count);
            Assert.IsFalse(_pipeline.IsLayoutSendPending);
        }

        [Test]
        public void test_tap_pipeline_server_push_alone_sends_nothing()
        {
            _pipeline.OnServerLayoutApplied(LayoutWithSkillInS1(STAB));
            _pipeline.Tick(1f);

            Assert.AreEqual(0, _layoutSender.Sent.Count);
        }

        [Test]
        public void test_tap_pipeline_edit_after_server_push_sends_again()
        {
            _pipeline.OnServerLayoutApplied(LayoutWithSkillInS1(STAB));
            _pipeline.OnLocalLayoutEdited(LayoutWithSkillInS1(HEAL));
            _pipeline.Tick(0.31f);   // past the 300 ms debounce, off the exact float boundary

            Assert.AreEqual(1, _layoutSender.Sent.Count);
            Assert.AreEqual(LayoutWithSkillInS1(HEAL), _layoutSender.Sent[0]);
        }

        [Test]
        public void test_tap_pipeline_edit_push_edit_sends_the_second_edit_once()
        {
            _pipeline.OnLocalLayoutEdited(LayoutWithSkillInS1(STAB));
            _pipeline.Tick(FRAME);
            _pipeline.OnServerLayoutApplied(LayoutWithSkillInS1(HEAL));
            _pipeline.OnLocalLayoutEdited(LayoutWithSkillInS1(GUARD));

            _pipeline.Tick(0.31f);
            _pipeline.Tick(1f);

            Assert.AreEqual(1, _layoutSender.Sent.Count);
            Assert.AreEqual(LayoutWithSkillInS1(GUARD), _layoutSender.Sent[0]);
        }

        [Test]
        public void test_tap_pipeline_tick_with_nothing_pending_sends_nothing()
        {
            _pipeline.Tick(0f);
            _pipeline.Tick(1f);

            Assert.AreEqual(0, _layoutSender.Sent.Count);
            Assert.IsFalse(_pipeline.IsLayoutSendPending);
        }

        [TestCase(-1f, TestName = "test_tap_pipeline_debounce_negative_delta_is_ignored")]
        [TestCase(float.NaN, TestName = "test_tap_pipeline_debounce_nan_delta_is_ignored")]
        [TestCase(float.PositiveInfinity, TestName = "test_tap_pipeline_debounce_infinite_delta_is_ignored")]
        public void test_tap_pipeline_debounce_bad_delta_is_ignored(float delta)
        {
            _pipeline.OnLocalLayoutEdited(LayoutWithSkillInS1(STAB));

            _pipeline.Tick(delta);

            Assert.AreEqual(0, _layoutSender.Sent.Count);
            Assert.IsTrue(_pipeline.IsLayoutSendPending);
        }

        [Test]
        public void test_tap_pipeline_debounce_uses_the_configured_length()
        {
            ActionBarTapPipeline pipeline = NewPipeline(1000);
            pipeline.OnLocalLayoutEdited(LayoutWithSkillInS1(STAB));

            pipeline.Tick(0.9f);
            Assert.AreEqual(0, _layoutSender.Sent.Count);
            pipeline.Tick(0.2f);
            Assert.AreEqual(1, _layoutSender.Sent.Count);
        }

        [Test]
        public void test_tap_pipeline_tick_does_not_allocate()
        {
            _layoutSender.Sent.Capacity = 4;
            _pipeline.OnLocalLayoutEdited(LayoutWithSkillInS1(STAB));   // warm-up: one full edit + send cycle
            _pipeline.Tick(1f);
            _pipeline.OnLocalLayoutEdited(LayoutWithSkillInS1(HEAL));
            _pipeline.Tick(FRAME);

            Assert.That(() =>
            {
                _pipeline.Tick(FRAME);
                _pipeline.Tick(1f);   // sends
                _pipeline.Tick(FRAME);
            }, Is.Not.AllocatingGCMemory());
            Assert.AreEqual(2, _layoutSender.Sent.Count);
        }

        [Test]
        public void test_tap_pipeline_tap_paths_do_not_allocate_after_warm_up()
        {
            BindSkill(0, STAB);
            BindSkill(1, HEAL);
            BindPotion(2, HP_SMALL);
            _targets.HostileTargetId = HOSTILE;
            _skillSender.Sent.Capacity = 16;
            _prediction.Predicted.Capacity = 16;
            _prediction.Reverted.Capacity = 16;
            _pipeline.OnSlotTapped(0, NOW);   // warm-up: send, feedback, result paths
            _pipeline.OnSlotTapped(2, NOW);
            _pipeline.OnSlotTapped(2, NOW);
            _pipeline.OnSlotTapped(3, NOW);
            _pipeline.OnSkillCastResult(new SkillID(STAB), false, SkillCastRejectionCode.OutOfRange);
            _party.IsInParty = true;
            _pipeline.OnSlotTapped(1, NOW);

            Assert.That(() =>
            {
                _pipeline.OnSlotTapped(0, NOW);                // sends (fake prediction does not set a cooldown)
                _pipeline.OnSlotTapped(1, NOW);                // SelectTarget (in party, no friendly target)
                _pipeline.OnSlotTapped(2, NOW);                // potion on cooldown → Silent
                _pipeline.OnSlotTapped(3, NOW);                // empty
                _pipeline.OnSkillCastResult(new SkillID(STAB), false, SkillCastRejectionCode.OutOfRange);
            }, Is.Not.AllocatingGCMemory());
        }

        // ── Review additions (code review 2026-11-30) ───────────────────────

        [Test]
        public void test_tap_pipeline_unknown_target_constraint_is_refused_with_warning()
        {
            const uint ODD_SKILL = 16u;
            _skills.Add(ODD_SKILL, (TargetConstraint)99, STAB_COOLDOWN_TICKS, 1);
            BindSkill(0, ODD_SKILL);
            _targets.HostileTargetId = HOSTILE;
            LogAssert.Expect(LogType.Warning, new Regex("Unknown TargetConstraint 99"));

            ActionBarTapDecision decision = _pipeline.OnSlotTapped(0, NOW);

            AssertFeedback(decision, ActionBarFeedback.SelectTarget);
            AssertNothingSent();
        }

        [Test]
        public void test_tap_pipeline_potion_with_unsupported_effect_went_wrong()
        {
            const uint ODD_POTION = 104u;
            _items.Add(ODD_POTION, (EffectType)200, HP_SMALL_COOLDOWN);
            BindPotion(0, ODD_POTION);
            _potions.SetStock(new ItemID(ODD_POTION), 3);
            LogAssert.Expect(LogType.Warning, new Regex("no usable ConsumableData"));

            AssertFeedback(_pipeline.OnSlotTapped(0, NOW), ActionBarFeedback.SomethingWentWrong);
            Assert.AreEqual(0, _useSender.Count);
        }

        [Test]
        public void test_tap_pipeline_potion_refused_by_try_use_went_wrong()
        {
            const uint ZERO_COOLDOWN_POTION = 105u;
            _items.Add(ZERO_COOLDOWN_POTION, EffectType.RestoreHP, 0f);
            BindPotion(0, ZERO_COOLDOWN_POTION);
            _potions.SetStock(new ItemID(ZERO_COOLDOWN_POTION), 3);
            LogAssert.Expect(LogType.Warning, new Regex("refused potion 105 as invalid"));

            AssertFeedback(_pipeline.OnSlotTapped(0, NOW), ActionBarFeedback.SomethingWentWrong);
            Assert.AreEqual(0, _useSender.Count);
        }

        [Test]
        public void test_tap_pipeline_on_cooldown_rejection_for_removed_item_is_silent()
        {
            BindPotion(0, HP_SMALL);
            _pipeline.OnSlotTapped(0, NOW);   // request 1
            _items.Remove(HP_SMALL);

            ActionBarTapDecision decision = _pipeline.OnUseItemRejected(1u, UseItemRejectedReason.RejectedOnCooldown);

            AssertFeedback(decision, ActionBarFeedback.Silent);
            Assert.AreEqual(ItemID.None, decision.ItemId);
            Assert.AreEqual(0f, _potions.GetCooldownRemaining(EffectType.RestoreHP), "prediction cleared all the same");
        }

        [Test]
        public void test_tap_pipeline_out_of_stock_tap_shakes_but_no_item_rejection_only_toasts()
        {
            BindPotion(0, HP_SMALL);
            _pipeline.OnSlotTapped(0, NOW);   // request 1
            ActionBarTapDecision rejected = _pipeline.OnUseItemRejected(1u, UseItemRejectedReason.RejectedNoItem);
            _potions.SetStock(new ItemID(HP_SMALL), 0);

            ActionBarTapDecision tapped = _pipeline.OnSlotTapped(0, NOW);

            AssertFeedback(rejected, ActionBarFeedback.NoPotionsLeftToast);
            AssertFeedback(tapped, ActionBarFeedback.NoPotionsLeft);
        }

        [Test]
        public void test_tap_pipeline_server_on_cooldown_rejections_in_party_write_chat_lines()
        {
            BindPotion(0, MP_SMALL);
            _party.IsInParty = true;
            _pipeline.OnSlotTapped(0, NOW);   // request 1

            AssertFeedback(_pipeline.OnUseItemRejected(1u, UseItemRejectedReason.RejectedOnCooldown),
                ActionBarFeedback.CooldownLine);
            AssertFeedback(_pipeline.OnSkillCastResult(new SkillID(STAB), false, SkillCastRejectionCode.OnCooldown),
                ActionBarFeedback.CooldownLine);
        }

        [Test]
        public void test_tap_pipeline_dead_player_tapping_empty_slot_gets_hint()
        {
            _death.IsDeadOrRespawning = true;

            AssertFeedback(_pipeline.OnSlotTapped(0, NOW), ActionBarFeedback.EmptySlotHint);
        }

        [Test]
        public void test_tap_pipeline_friendly_skill_solo_with_friendly_target_uses_it()
        {
            BindSkill(0, HEAL);
            _targets.FriendlyTargetId = FRIEND;

            _pipeline.OnSlotTapped(0, NOW);

            AssertSkillSent(HEAL, FRIEND);
        }

        [Test]
        public void test_tap_pipeline_mp_potion_without_mp_pool_says_no_mp_to_restore()
        {
            BindPotion(0, MP_SMALL);
            _resources.CurrentMP = 0;
            _resources.MaxMP = 0;

            AssertFeedback(_pipeline.OnSlotTapped(0, NOW), ActionBarFeedback.NoMpToRestore);
            Assert.AreEqual(0, _useSender.Count);
        }

        [Test]
        public void test_tap_pipeline_blocked_skill_taps_carry_the_skill_and_send_nothing()
        {
            BindSkill(0, STAB);

            ActionBarTapDecision noTarget = _pipeline.OnSlotTapped(0, NOW);
            StartSkillCooldown(STAB, NOW + 20u);
            ActionBarTapDecision cooldown = _pipeline.OnSlotTapped(0, NOW);
            _death.IsDeadOrRespawning = true;
            ActionBarTapDecision dead = _pipeline.OnSlotTapped(0, NOW);

            Assert.AreEqual(new SkillID(STAB), noTarget.SkillId);
            Assert.AreEqual(new SkillID(STAB), cooldown.SkillId);
            Assert.AreEqual(new SkillID(STAB), dead.SkillId);
            AssertNothingSent();
            Assert.AreEqual(0, _prediction.Reverted.Count);
        }

        // ── Helpers ──────────────────────────────────────────────────────────

        private ActionBarTapPipeline NewPipeline(int debounceMs) =>
            new ActionBarTapPipeline(_bar, _skills, _death, _targets, _party, _resources, _items, _potions, _skillSender,
                _prediction, _layoutSender, debounceMs);

        private void BindSkill(int index, uint skillId) => _bar.Set(index, new ActionSlot(ActionSlotKind.Skill, skillId));

        private void BindPotion(int index, uint itemId) => _bar.Set(index, new ActionSlot(ActionSlotKind.Potion, itemId));

        private void StartSkillCooldown(uint skillId, uint expiryTick)
        {
            _skills.WithData.Add(new SkillID(skillId));
            _skills.Expiry[new SkillID(skillId)] = expiryTick;
        }

        private static ActionBarLayout LayoutWithSkillInS1(uint skillId)
        {
            var slots = new ActionSlot[ActionBarLayout.SLOT_COUNT];
            slots[0] = new ActionSlot(ActionSlotKind.Skill, skillId);
            return new ActionBarLayout(slots, false);
        }

        private static void AssertFeedback(ActionBarTapDecision decision, ActionBarFeedback expected)
        {
            Assert.AreEqual(ActionBarTapDecisionKind.Feedback, decision.Kind, decision.ToString());
            Assert.AreEqual(expected, decision.Feedback, decision.ToString());
        }

        private void AssertNothingSent()
        {
            Assert.AreEqual(0, _skillSender.Sent.Count, "no SkillCastRequest");
            Assert.AreEqual(0, _useSender.Count, "no UseItemRequest");
            Assert.AreEqual(0, _prediction.Predicted.Count, "no prediction");
        }

        private void AssertSkillSent(uint skillId, uint targetId)
        {
            Assert.AreEqual(1, _skillSender.Sent.Count);
            Assert.AreEqual(new SkillID(skillId), _skillSender.Sent[0].SkillId);
            Assert.AreEqual(targetId, _skillSender.Sent[0].TargetId);
        }

        // ── Fakes ────────────────────────────────────────────────────────────

        private sealed class FakeBar : ILocalActionBarView
        {
            private readonly ActionSlot[] _slots = new ActionSlot[ActionBarLayout.SLOT_COUNT];
            private bool _expanded;

            public ActionBarLayout Layout => new ActionBarLayout(_slots, _expanded);

            public event Action LayoutChanged
            {
                add { }
                remove { }
            }

            public void Set(int index, ActionSlot slot) => _slots[index] = slot;

            public void SetExpanded(bool expanded) => _expanded = expanded;
        }

        private sealed class FakeSkills : ILocalSkillStateView
        {
            public readonly HashSet<SkillID> Unlocked = new HashSet<SkillID>();
            public readonly HashSet<SkillID> WithData = new HashSet<SkillID>();
            public readonly Dictionary<SkillID, uint> Expiry = new Dictionary<SkillID, uint>();
            private readonly Dictionary<SkillID, int> _ticks = new Dictionary<SkillID, int>();
            private readonly Dictionary<SkillID, int> _levels = new Dictionary<SkillID, int>();
            private readonly Dictionary<SkillID, TargetConstraint> _constraints = new Dictionary<SkillID, TargetConstraint>();

            public void Add(uint id, TargetConstraint constraint, int cooldownTicks, int unlockLevel)
            {
                var skillId = new SkillID(id);
                Unlocked.Add(skillId);
                _ticks[skillId] = cooldownTicks;
                _levels[skillId] = unlockLevel;
                _constraints[skillId] = constraint;
            }

            public bool IsUnlocked(SkillID skillId) => Unlocked.Contains(skillId);

            public bool HasCooldownData(SkillID skillId) => WithData.Contains(skillId);

            public uint GetCooldownExpiryTick(SkillID skillId) => Expiry.TryGetValue(skillId, out uint v) ? v : 0u;

            public int GetCooldownTicks(SkillID skillId) => _ticks.TryGetValue(skillId, out int v) ? v : 0;

            public int GetUnlockLevel(SkillID skillId) => _levels.TryGetValue(skillId, out int v) ? v : 0;

            public TargetConstraint GetTargetConstraint(SkillID skillId) =>
                _constraints.TryGetValue(skillId, out TargetConstraint v) ? v : TargetConstraint.SingleHostile;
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

        private sealed class FakeTargets : ILocalTargetView
        {
            public uint HostileTargetId { get; set; }

            public uint FriendlyTargetId { get; set; }

            public uint LocalPlayerEntityId { get; set; }
        }

        private sealed class FakeParty : ILocalPartyView
        {
            public bool IsInParty { get; set; }
        }

        private sealed class FakeResources : ILocalResourceView
        {
            public int CurrentHP { get; set; }

            public int MaxHP { get; set; }

            public int CurrentMP { get; set; }

            public int MaxMP { get; set; }
        }

        private readonly struct SentCast
        {
            public readonly SkillID SkillId;
            public readonly uint TargetId;

            public SentCast(SkillID skillId, uint targetId)
            {
                SkillId = skillId;
                TargetId = targetId;
            }
        }

        private sealed class RecordingSkillSender : ISkillCastRequestSender
        {
            public readonly List<SentCast> Sent = new List<SentCast>();

            public void SendSkillCastRequest(SkillID skillId, uint targetEntityId) =>
                Sent.Add(new SentCast(skillId, targetEntityId));
        }

        private sealed class RecordingUseSender : IUseItemRequestSender
        {
            public int Count { get; private set; }

            public void SendUseItemRequest(uint requestId, ItemID itemId) => Count++;
        }

        private readonly struct PredictedCooldown
        {
            public readonly SkillID SkillId;
            public readonly uint ExpiryTick;

            public PredictedCooldown(SkillID skillId, uint expiryTick)
            {
                SkillId = skillId;
                ExpiryTick = expiryTick;
            }
        }

        private sealed class RecordingPrediction : ISkillCooldownPrediction
        {
            public readonly List<PredictedCooldown> Predicted = new List<PredictedCooldown>();
            public readonly List<SkillID> Reverted = new List<SkillID>();

            public void Predict(SkillID skillId, uint expiryTick) => Predicted.Add(new PredictedCooldown(skillId, expiryTick));

            public void Revert(SkillID skillId) => Reverted.Add(skillId);
        }

        private sealed class RecordingLayoutSender : IActionBarLayoutSender
        {
            public readonly List<ActionBarLayout> Sent = new List<ActionBarLayout>();

            public void SendLayout(in ActionBarLayout layout) => Sent.Add(layout);
        }

        private sealed class FakeItems : IItemDatabase, IDisposable
        {
            private readonly Dictionary<ItemID, ItemDefinition> _items = new Dictionary<ItemID, ItemDefinition>();

            public bool IsReady => true;

            public event Action OnDatabaseReady
            {
                add { }
                remove { }
            }

            public void Add(uint id, EffectType effect, float cooldownSeconds) =>
                Register(id, ConsumableData.CreateForTesting(effect, 50f, cooldownSeconds));

            public void AddWithoutConsumable(uint id) => Register(id, null);

            public void Remove(uint id)
            {
                var key = new ItemID(id);
                if (_items.TryGetValue(key, out ItemDefinition def))
                {
                    UnityEngine.Object.DestroyImmediate(def);
                    _items.Remove(key);
                }
            }

            public ItemDefinition GetItem(ItemID id) => _items.TryGetValue(id, out ItemDefinition d) ? d : null;

            public bool TryGetItem(ItemID id, out ItemDefinition item) => _items.TryGetValue(id, out item);

            public IReadOnlyList<ItemDefinition> GetItemsByCategory(ItemCategory category) =>
                Array.Empty<ItemDefinition>();

            public void Dispose()
            {
                foreach (ItemDefinition def in _items.Values)
                {
                    UnityEngine.Object.DestroyImmediate(def);
                }

                _items.Clear();
            }

            private void Register(uint id, ConsumableData consumable)
            {
                _items[new ItemID(id)] = ItemDefinitionBuilder.Build(id, "Item " + id, ItemCategory.Consumable,
                    stackLimit: 20, consumableData: consumable);
            }
        }
    }
}
