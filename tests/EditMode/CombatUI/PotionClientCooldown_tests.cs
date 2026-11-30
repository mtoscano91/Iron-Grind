using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using IronGrind.CharacterStats;
using IronGrind.CombatUI;
using IronGrind.ItemDatabase;
using IronGrind.Networking;
using IronGrind.Tests.EditMode.ItemDatabase;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;

namespace IronGrind.Tests.EditMode.CombatUI
{
    /// <summary>
    /// Combat UI Story 005: client potion cooldown timers, prediction, request ids and stock
    /// (<see cref="PotionClientCooldowns"/>; consumable-use-system.md Rule 3 Steps 2 / 6b, Rules 11–13, EC-1, EC-2, EC-9, EC-15).
    /// </summary>
    [TestFixture]
    public class PotionClientCooldown_tests
    {
        private const uint HP_SMALL = 101u;
        private const uint HP_MEDIUM = 102u;
        private const uint MP_SMALL = 103u;
        private const uint NO_CONSUMABLE = 104u;
        private const uint ZERO_COOLDOWN = 105u;
        private const uint NAN_COOLDOWN = 106u;
        private const uint INFINITE_COOLDOWN = 107u;
        private const uint NEGATIVE_COOLDOWN = 108u;
        private const uint OTHER_EFFECT = 109u;
        private const EffectType UNSUPPORTED_EFFECT = (EffectType)200;
        private const uint UNKNOWN_ITEM = 999u;
        private const float HP_SMALL_COOLDOWN = 20f;
        private const float HP_MEDIUM_COOLDOWN = 30f;
        private const float MP_SMALL_COOLDOWN = 25f;
        private const float TOLERANCE = 1e-4f;
        private const uint UNKNOWN_REQUEST = 99u;

        private FakeItems _items;
        private RecordingSender _sender;
        private PotionClientCooldowns _cooldowns;

        [SetUp]
        public void SetUp()
        {
            _items = new FakeItems();
            _items.Add(HP_SMALL, EffectType.RestoreHP, HP_SMALL_COOLDOWN);
            _items.Add(HP_MEDIUM, EffectType.RestoreHP, HP_MEDIUM_COOLDOWN);
            _items.Add(MP_SMALL, EffectType.RestoreMP, MP_SMALL_COOLDOWN);
            _items.AddWithoutConsumable(NO_CONSUMABLE);
            _items.Add(ZERO_COOLDOWN, EffectType.RestoreHP, 0f);
            _items.Add(NAN_COOLDOWN, EffectType.RestoreHP, float.NaN);
            _items.Add(INFINITE_COOLDOWN, EffectType.RestoreHP, float.PositiveInfinity);
            _items.Add(NEGATIVE_COOLDOWN, EffectType.RestoreHP, -5f);
            _items.Add(OTHER_EFFECT, UNSUPPORTED_EFFECT, HP_SMALL_COOLDOWN);
            _sender = new RecordingSender();
            _cooldowns = new PotionClientCooldowns(_items, _sender);
        }

        [TearDown]
        public void TearDown()
        {
            _items.Dispose();
        }

        // ── Construction ─────────────────────────────────────────────────────

        [Test]
        public void test_potion_cooldown_ctor_null_arguments_throw()
        {
            Assert.Throws<ArgumentNullException>(() => new PotionClientCooldowns(null, _sender));
            Assert.Throws<ArgumentNullException>(() => new PotionClientCooldowns(_items, null));
        }

        [Test]
        public void test_potion_cooldown_new_instance_is_idle()
        {
            AssertTimer(EffectType.RestoreHP, 0f, 0f);
            AssertTimer(EffectType.RestoreMP, 0f, 0f);
            Assert.AreEqual(0, _cooldowns.GetStock(new ItemID(HP_SMALL)));
        }

        // ── AC-1 Use ─────────────────────────────────────────────────────────

        [Test]
        public void test_potion_cooldown_use_hp_medium_predicts_and_sends_request_one()
        {
            _cooldowns.SetStock(new ItemID(HP_MEDIUM), 3);

            PotionUseOutcome outcome = _cooldowns.TryUse(new ItemID(HP_MEDIUM));

            Assert.AreEqual(PotionUseOutcome.Sent, outcome);
            Assert.AreEqual(1, _sender.Sent.Count);
            Assert.AreEqual(1u, _sender.Sent[0].RequestId);
            Assert.AreEqual(new ItemID(HP_MEDIUM), _sender.Sent[0].ItemId);
            AssertTimer(EffectType.RestoreHP, HP_MEDIUM_COOLDOWN, HP_MEDIUM_COOLDOWN);
            AssertTimer(EffectType.RestoreMP, 0f, 0f);
            Assert.AreEqual(3, _cooldowns.GetStock(new ItemID(HP_MEDIUM)), "prediction never changes stock");
        }

        [TestCase(UNKNOWN_ITEM, TestName = "test_potion_cooldown_use_unknown_item_is_invalid")]
        [TestCase(NO_CONSUMABLE, TestName = "test_potion_cooldown_use_item_without_consumable_data_is_invalid")]
        [TestCase(ZERO_COOLDOWN, TestName = "test_potion_cooldown_use_zero_cooldown_is_invalid")]
        [TestCase(NAN_COOLDOWN, TestName = "test_potion_cooldown_use_nan_cooldown_is_invalid")]
        [TestCase(INFINITE_COOLDOWN, TestName = "test_potion_cooldown_use_infinite_cooldown_is_invalid")]
        [TestCase(NEGATIVE_COOLDOWN, TestName = "test_potion_cooldown_use_negative_cooldown_is_invalid")]
        [TestCase(OTHER_EFFECT, TestName = "test_potion_cooldown_use_effect_other_than_hp_mp_is_invalid")]
        public void test_potion_cooldown_invalid_item_sends_nothing(uint itemId)
        {
            PotionUseOutcome outcome = _cooldowns.TryUse(new ItemID(itemId));

            Assert.AreEqual(PotionUseOutcome.InvalidItem, outcome);
            Assert.AreEqual(0, _sender.Sent.Count);
            AssertTimer(EffectType.RestoreHP, 0f, 0f);
            AssertTimer(EffectType.RestoreMP, 0f, 0f);

            Assert.AreEqual(PotionUseOutcome.Sent, _cooldowns.TryUse(new ItemID(HP_SMALL)));
            Assert.AreEqual(1u, _sender.Sent[0].RequestId, "an invalid use must not consume a request id");
        }

        [Test]
        public void test_potion_cooldown_request_ids_increase_per_send()
        {
            _cooldowns.TryUse(new ItemID(HP_SMALL));
            _cooldowns.TryUse(new ItemID(MP_SMALL));

            Assert.AreEqual(2, _sender.Sent.Count);
            Assert.AreEqual(1u, _sender.Sent[0].RequestId);
            Assert.AreEqual(2u, _sender.Sent[1].RequestId);
        }

        // ── AC-2 Tick ────────────────────────────────────────────────────────

        [Test]
        public void test_potion_cooldown_tick_counts_down_and_stops_at_zero()
        {
            _cooldowns.TryUse(new ItemID(HP_MEDIUM));

            _cooldowns.Tick(29.99f);
            Assert.AreEqual(0.01f, _cooldowns.GetCooldownRemaining(EffectType.RestoreHP), TOLERANCE);
            Assert.AreEqual(HP_MEDIUM_COOLDOWN, _cooldowns.GetCooldownDurationAtUse(EffectType.RestoreHP));

            _cooldowns.Tick(0.02f);
            AssertTimer(EffectType.RestoreHP, 0f, 0f);
        }

        [Test]
        public void test_potion_cooldown_tick_exactly_to_zero_clears_duration()
        {
            _cooldowns.TryUse(new ItemID(HP_SMALL));

            _cooldowns.Tick(HP_SMALL_COOLDOWN);

            AssertTimer(EffectType.RestoreHP, 0f, 0f);
        }

        [TestCase(-1f, TestName = "test_potion_cooldown_tick_negative_delta_is_ignored")]
        [TestCase(float.NaN, TestName = "test_potion_cooldown_tick_nan_delta_is_ignored")]
        [TestCase(float.PositiveInfinity, TestName = "test_potion_cooldown_tick_infinite_delta_is_ignored")]
        [TestCase(float.NegativeInfinity, TestName = "test_potion_cooldown_tick_negative_infinite_delta_is_ignored")]
        public void test_potion_cooldown_tick_bad_delta_is_ignored(float delta)
        {
            _cooldowns.TryUse(new ItemID(HP_MEDIUM));

            _cooldowns.Tick(delta);

            AssertTimer(EffectType.RestoreHP, HP_MEDIUM_COOLDOWN, HP_MEDIUM_COOLDOWN);
        }

        [Test]
        public void test_potion_cooldown_tick_on_idle_timers_stays_zero()
        {
            _cooldowns.Tick(5f);

            AssertTimer(EffectType.RestoreHP, 0f, 0f);
            AssertTimer(EffectType.RestoreMP, 0f, 0f);
        }

        [Test]
        public void test_potion_cooldown_tick_runs_both_timers_independently()
        {
            _cooldowns.TryUse(new ItemID(HP_SMALL));   // 20 s
            _cooldowns.TryUse(new ItemID(MP_SMALL));   // 25 s

            _cooldowns.Tick(21f);

            AssertTimer(EffectType.RestoreHP, 0f, 0f);
            AssertTimer(EffectType.RestoreMP, 4f, MP_SMALL_COOLDOWN);
        }

        // ── AC-3 Rejected ────────────────────────────────────────────────────

        [Test]
        public void test_potion_cooldown_rejected_clears_timer_and_duration()
        {
            _cooldowns.SetStock(new ItemID(HP_MEDIUM), 3);
            _cooldowns.TryUse(new ItemID(HP_MEDIUM));

            _cooldowns.OnRejected(1u, UseItemRejectedReason.RejectedOnCooldown, out _);

            AssertTimer(EffectType.RestoreHP, 0f, 0f);
            Assert.AreEqual(3, _cooldowns.GetStock(new ItemID(HP_MEDIUM)), "a rejection never changes stock");
        }

        private static readonly UseItemRejectedReason[] ALL_REASONS =
            (UseItemRejectedReason[])Enum.GetValues(typeof(UseItemRejectedReason));

        [TestCaseSource(nameof(ALL_REASONS))]
        public void test_potion_cooldown_rejected_for_every_reason_clears_timer(UseItemRejectedReason reason)
        {
            _cooldowns.TryUse(new ItemID(HP_SMALL));

            _cooldowns.OnRejected(1u, reason, out _);

            AssertTimer(EffectType.RestoreHP, 0f, 0f);
        }

        [Test]
        public void test_potion_cooldown_late_rejection_of_older_request_keeps_newer_prediction()
        {
            _cooldowns.TryUse(new ItemID(HP_SMALL));    // request 1, 20 s
            _cooldowns.Tick(HP_SMALL_COOLDOWN);         // expired locally, no reply yet
            _cooldowns.TryUse(new ItemID(HP_MEDIUM));   // request 2, 30 s

            _cooldowns.OnRejected(1u, UseItemRejectedReason.ServerError, out _);

            AssertTimer(EffectType.RestoreHP, HP_MEDIUM_COOLDOWN, HP_MEDIUM_COOLDOWN);
            LogAssert.Expect(LogType.Warning, new Regex("unknown requestId 1"));
            _cooldowns.OnRejected(1u, UseItemRejectedReason.ServerError, out _);   // removed from pending all the same
        }

        [Test]
        public void test_potion_cooldown_rejection_of_newest_request_clears_with_older_still_pending()
        {
            _cooldowns.TryUse(new ItemID(HP_SMALL));    // request 1
            _cooldowns.Tick(HP_SMALL_COOLDOWN);
            _cooldowns.TryUse(new ItemID(HP_MEDIUM));   // request 2

            _cooldowns.OnRejected(2u, UseItemRejectedReason.RejectedOnCooldown, out _);

            AssertTimer(EffectType.RestoreHP, 0f, 0f);
            _cooldowns.OnResult(1u, new ItemID(HP_SMALL), 4);
            Assert.AreEqual(4, _cooldowns.GetStock(new ItemID(HP_SMALL)), "request 1 is still pending");
        }

        [Test]
        public void test_potion_cooldown_rejected_clears_only_its_effect_type()
        {
            _cooldowns.TryUse(new ItemID(HP_SMALL));   // request 1
            _cooldowns.TryUse(new ItemID(MP_SMALL));   // request 2

            _cooldowns.OnRejected(2u, UseItemRejectedReason.RejectedInvalidTarget, out _);

            AssertTimer(EffectType.RestoreHP, HP_SMALL_COOLDOWN, HP_SMALL_COOLDOWN);
            AssertTimer(EffectType.RestoreMP, 0f, 0f);
        }

        [Test]
        public void test_potion_cooldown_rejected_unknown_request_is_ignored_with_warning()
        {
            _cooldowns.TryUse(new ItemID(HP_MEDIUM));
            LogAssert.Expect(LogType.Warning, new Regex("unknown requestId 99"));

            _cooldowns.OnRejected(UNKNOWN_REQUEST, UseItemRejectedReason.RejectedOnCooldown, out _);

            AssertTimer(EffectType.RestoreHP, HP_MEDIUM_COOLDOWN, HP_MEDIUM_COOLDOWN);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_potion_cooldown_rejected_twice_second_is_unknown()
        {
            _cooldowns.TryUse(new ItemID(HP_SMALL));
            _cooldowns.OnRejected(1u, UseItemRejectedReason.ServerError, out _);
            _cooldowns.TryUse(new ItemID(HP_MEDIUM));   // request 2, HP timer 30
            LogAssert.Expect(LogType.Warning, new Regex("unknown requestId 1"));

            _cooldowns.OnRejected(1u, UseItemRejectedReason.ServerError, out _);

            AssertTimer(EffectType.RestoreHP, HP_MEDIUM_COOLDOWN, HP_MEDIUM_COOLDOWN);
        }

        [Test]
        public void test_potion_cooldown_rejected_returns_the_requested_item()
        {
            _cooldowns.TryUse(new ItemID(HP_SMALL));    // request 1
            _cooldowns.TryUse(new ItemID(MP_SMALL));    // request 2

            bool known = _cooldowns.OnRejected(2u, UseItemRejectedReason.RejectedNoItem, out ItemID itemId);

            Assert.IsTrue(known);
            Assert.AreEqual(new ItemID(MP_SMALL), itemId);
        }

        [Test]
        public void test_potion_cooldown_rejected_unknown_request_returns_false_and_no_item()
        {
            LogAssert.Expect(LogType.Warning, new Regex("unknown requestId 99"));

            bool known = _cooldowns.OnRejected(UNKNOWN_REQUEST, UseItemRejectedReason.ServerError, out ItemID itemId);

            Assert.IsFalse(known);
            Assert.AreEqual(ItemID.None, itemId);
        }

        // ── AC-4 Result ──────────────────────────────────────────────────────

        [Test]
        public void test_potion_cooldown_result_sets_stock_and_keeps_timer()
        {
            _cooldowns.SetStock(new ItemID(HP_MEDIUM), 1);
            _cooldowns.TryUse(new ItemID(HP_MEDIUM));

            _cooldowns.OnResult(1u, new ItemID(HP_MEDIUM), 0);

            Assert.AreEqual(0, _cooldowns.GetStock(new ItemID(HP_MEDIUM)));
            AssertTimer(EffectType.RestoreHP, HP_MEDIUM_COOLDOWN, HP_MEDIUM_COOLDOWN);
        }

        [Test]
        public void test_potion_cooldown_late_result_for_out_of_stock_item_still_applies()
        {
            _cooldowns.TryUse(new ItemID(HP_MEDIUM));
            _cooldowns.SetStock(new ItemID(HP_MEDIUM), 0);   // bag use took the last unit first (EC-15)

            _cooldowns.OnResult(1u, new ItemID(HP_MEDIUM), 0);

            Assert.AreEqual(0, _cooldowns.GetStock(new ItemID(HP_MEDIUM)));
            AssertTimer(EffectType.RestoreHP, HP_MEDIUM_COOLDOWN, HP_MEDIUM_COOLDOWN);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_potion_cooldown_result_unknown_request_is_ignored_with_warning()
        {
            _cooldowns.SetStock(new ItemID(HP_MEDIUM), 4);
            LogAssert.Expect(LogType.Warning, new Regex("unknown requestId 99"));

            _cooldowns.OnResult(UNKNOWN_REQUEST, new ItemID(HP_MEDIUM), 0);

            Assert.AreEqual(4, _cooldowns.GetStock(new ItemID(HP_MEDIUM)));
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_potion_cooldown_result_trusts_the_server_item_id()
        {
            _cooldowns.SetStock(new ItemID(HP_SMALL), 3);
            _cooldowns.TryUse(new ItemID(HP_SMALL));

            _cooldowns.OnResult(1u, new ItemID(MP_SMALL), 9);

            Assert.AreEqual(9, _cooldowns.GetStock(new ItemID(MP_SMALL)));
            Assert.AreEqual(3, _cooldowns.GetStock(new ItemID(HP_SMALL)));
        }

        [Test]
        public void test_potion_cooldown_result_then_rejected_for_same_request_is_unknown()
        {
            _cooldowns.TryUse(new ItemID(HP_MEDIUM));
            _cooldowns.OnResult(1u, new ItemID(HP_MEDIUM), 2);
            LogAssert.Expect(LogType.Warning, new Regex("unknown requestId 1"));

            _cooldowns.OnRejected(1u, UseItemRejectedReason.ServerError, out _);

            AssertTimer(EffectType.RestoreHP, HP_MEDIUM_COOLDOWN, HP_MEDIUM_COOLDOWN);
        }

        // ── AC-5 Zone entry ──────────────────────────────────────────────────

        [Test]
        public void test_potion_cooldown_zone_entry_resets_timers_and_keeps_stock()
        {
            _cooldowns.SetStock(new ItemID(HP_MEDIUM), 7);
            _cooldowns.TryUse(new ItemID(HP_MEDIUM));
            _cooldowns.TryUse(new ItemID(MP_SMALL));
            _cooldowns.Tick(15f);   // HP 15, MP 10

            _cooldowns.OnZoneEntry();

            AssertTimer(EffectType.RestoreHP, 0f, 0f);
            AssertTimer(EffectType.RestoreMP, 0f, 0f);
            Assert.AreEqual(7, _cooldowns.GetStock(new ItemID(HP_MEDIUM)));
        }

        [Test]
        public void test_potion_cooldown_zone_entry_restarts_request_ids_at_one()
        {
            _cooldowns.TryUse(new ItemID(HP_SMALL));
            _cooldowns.TryUse(new ItemID(MP_SMALL));

            _cooldowns.OnZoneEntry();
            _cooldowns.TryUse(new ItemID(HP_SMALL));

            Assert.AreEqual(3, _sender.Sent.Count);
            Assert.AreEqual(1u, _sender.Sent[2].RequestId);
        }

        [Test]
        public void test_potion_cooldown_zone_entry_drops_pending_requests()
        {
            _cooldowns.TryUse(new ItemID(HP_SMALL));   // request 1
            _cooldowns.TryUse(new ItemID(MP_SMALL));   // request 2
            _cooldowns.SetStock(new ItemID(MP_SMALL), 5);
            _cooldowns.OnZoneEntry();
            LogAssert.Expect(LogType.Warning, new Regex("unknown requestId 2"));

            _cooldowns.OnResult(2u, new ItemID(MP_SMALL), 0);

            Assert.AreEqual(5, _cooldowns.GetStock(new ItemID(MP_SMALL)));
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_potion_cooldown_zone_entry_reused_id_matches_the_new_request()
        {
            // Accepted behaviour (class remarks): a pre-entry reply cannot arrive on the new connection, so a reply for a
            // reused id is for the new request.
            _cooldowns.TryUse(new ItemID(HP_SMALL));   // request 1 (old session)
            _cooldowns.OnZoneEntry();
            _cooldowns.TryUse(new ItemID(MP_SMALL));   // request 1 again

            _cooldowns.OnResult(1u, new ItemID(MP_SMALL), 2);

            Assert.AreEqual(2, _cooldowns.GetStock(new ItemID(MP_SMALL)));
            AssertTimer(EffectType.RestoreMP, MP_SMALL_COOLDOWN, MP_SMALL_COOLDOWN);
            AssertTimer(EffectType.RestoreHP, 0f, 0f);
        }

        // ── AC-6 Double use ──────────────────────────────────────────────────

        [Test]
        public void test_potion_cooldown_second_use_of_same_type_is_on_cooldown()
        {
            PotionUseOutcome first = _cooldowns.TryUse(new ItemID(HP_SMALL));
            PotionUseOutcome second = _cooldowns.TryUse(new ItemID(HP_MEDIUM));   // other tier, same type
            PotionUseOutcome other = _cooldowns.TryUse(new ItemID(MP_SMALL));

            Assert.AreEqual(PotionUseOutcome.Sent, first);
            Assert.AreEqual(PotionUseOutcome.OnCooldown, second);
            Assert.AreEqual(PotionUseOutcome.Sent, other);
            Assert.AreEqual(2, _sender.Sent.Count);
            Assert.AreEqual(2u, _sender.Sent[1].RequestId, "an OnCooldown refusal must not consume a request id");
            AssertTimer(EffectType.RestoreHP, HP_SMALL_COOLDOWN, HP_SMALL_COOLDOWN);
        }

        [Test]
        public void test_potion_cooldown_use_after_timer_expires_is_sent()
        {
            _cooldowns.TryUse(new ItemID(HP_SMALL));
            _cooldowns.Tick(HP_SMALL_COOLDOWN);

            Assert.AreEqual(PotionUseOutcome.Sent, _cooldowns.TryUse(new ItemID(HP_SMALL)));
            Assert.AreEqual(2, _sender.Sent.Count);
        }

        [Test]
        public void test_potion_cooldown_use_after_rejection_is_sent()
        {
            _cooldowns.TryUse(new ItemID(HP_SMALL));
            _cooldowns.OnRejected(1u, UseItemRejectedReason.RejectedNoItem, out _);

            Assert.AreEqual(PotionUseOutcome.Sent, _cooldowns.TryUse(new ItemID(HP_SMALL)));
        }

        // ── AC-7 Stock and view ──────────────────────────────────────────────

        [Test]
        public void test_potion_cooldown_set_stock_is_read_back()
        {
            _cooldowns.SetStock(new ItemID(HP_SMALL), 5);

            Assert.AreEqual(5, _cooldowns.GetStock(new ItemID(HP_SMALL)));
            Assert.AreEqual(0, _cooldowns.GetStock(new ItemID(MP_SMALL)), "never-set item reads 0");
        }

        [Test]
        public void test_potion_cooldown_result_overwrites_set_stock()
        {
            _cooldowns.SetStock(new ItemID(HP_SMALL), 5);
            _cooldowns.TryUse(new ItemID(HP_SMALL));

            _cooldowns.OnResult(1u, new ItemID(HP_SMALL), 4);

            Assert.AreEqual(4, _cooldowns.GetStock(new ItemID(HP_SMALL)));
        }

        [Test]
        public void test_potion_cooldown_negative_stock_is_stored_and_reads_out_of_stock()
        {
            _cooldowns.SetStock(new ItemID(HP_SMALL), -1);

            Assert.AreEqual(-1, _cooldowns.GetStock(new ItemID(HP_SMALL)));
            ActionSlotState state = ActionSlotStateModel.DerivePotion(new ActionSlot(ActionSlotKind.Potion, HP_SMALL),
                _cooldowns.GetStock(new ItemID(HP_SMALL)), 0f, 0f, false);
            Assert.AreEqual(ActionSlotVisualState.OutOfStock, state.State);
        }

        [Test]
        public void test_potion_cooldown_many_unanswered_requests_stay_answerable()
        {
            const int REQUESTS = 12;   // above the pre-sized pending capacity of 8
            for (int i = 0; i < REQUESTS; i++)
            {
                Assert.AreEqual(PotionUseOutcome.Sent, _cooldowns.TryUse(new ItemID(HP_SMALL)));
                _cooldowns.Tick(HP_SMALL_COOLDOWN);
            }

            for (uint id = 1u; id <= REQUESTS; id++)
            {
                _cooldowns.OnResult(id, new ItemID(HP_SMALL), (int)id);
            }

            Assert.AreEqual(REQUESTS, _sender.Sent.Count);
            Assert.AreEqual(REQUESTS, _cooldowns.GetStock(new ItemID(HP_SMALL)));
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_potion_cooldown_unknown_effect_type_reads_zero()
        {
            _cooldowns.TryUse(new ItemID(HP_SMALL));

            Assert.AreEqual(0f, _cooldowns.GetCooldownRemaining((EffectType)200));
            Assert.AreEqual(0f, _cooldowns.GetCooldownDurationAtUse((EffectType)200));
        }

        [Test]
        public void test_potion_cooldown_feeds_the_action_slot_state_model()
        {
            _cooldowns.SetStock(new ItemID(HP_MEDIUM), 2);
            _cooldowns.TryUse(new ItemID(HP_SMALL));
            _cooldowns.Tick(8f);   // HP 12 of 20 → 0.6, shared by every HP slot

            ActionSlotState state = ActionSlotStateModel.DerivePotion(
                new ActionSlot(ActionSlotKind.Potion, HP_MEDIUM), _cooldowns.GetStock(new ItemID(HP_MEDIUM)),
                _cooldowns.GetCooldownRemaining(EffectType.RestoreHP),
                _cooldowns.GetCooldownDurationAtUse(EffectType.RestoreHP), false);

            Assert.AreEqual(ActionSlotVisualState.OnCooldown, state.State);
            Assert.AreEqual(0.6f, state.Fraction, TOLERANCE);
            Assert.AreEqual(12, state.CountdownSeconds);
        }

        // ── Performance ──────────────────────────────────────────────────────

        [Test]
        public void test_potion_cooldown_tick_and_messages_do_not_allocate_after_warm_up()
        {
            _cooldowns.SetStock(new ItemID(HP_SMALL), 3);
            _cooldowns.TryUse(new ItemID(HP_SMALL));
            _cooldowns.OnResult(1u, new ItemID(HP_SMALL), 2);
            _cooldowns.Tick(HP_SMALL_COOLDOWN);
            _cooldowns.GetCooldownRemaining(EffectType.RestoreHP);
            _cooldowns.GetCooldownDurationAtUse(EffectType.RestoreHP);
            _cooldowns.GetStock(new ItemID(HP_SMALL));
            _sender.Sent.Capacity = 16;

            // GC.GetAllocatedBytesForCurrentThread reports nothing on Unity's Mono (measured 2026-11-30); the Unity Test
            // Framework constraint uses the profiler's GC.Alloc recorder instead.
            Assert.That(() =>
            {
                for (int i = 0; i < 4; i++)
                {
                    _cooldowns.TryUse(new ItemID(HP_SMALL));
                    _cooldowns.Tick(1f);
                    _cooldowns.GetCooldownRemaining(EffectType.RestoreHP);
                    _cooldowns.GetCooldownDurationAtUse(EffectType.RestoreHP);
                    _cooldowns.GetStock(new ItemID(HP_SMALL));
                    _cooldowns.OnResult(_sender.Sent[_sender.Sent.Count - 1].RequestId, new ItemID(HP_SMALL), 2);
                    _cooldowns.Tick(HP_SMALL_COOLDOWN);
                }
            }, Is.Not.AllocatingGCMemory());
        }

        [Test]
        public void test_potion_cooldown_allocation_check_detects_an_allocation()
        {
            // Guards the check above: it must fail on code that does allocate.
            Assert.That(() => GC.KeepAlive(new byte[1024]),
                Is.AllocatingGCMemory());
        }

        // ── Helpers ──────────────────────────────────────────────────────────

        private void AssertTimer(EffectType effectType, float remaining, float durationAtUse)
        {
            Assert.AreEqual(remaining, _cooldowns.GetCooldownRemaining(effectType), TOLERANCE,
                effectType + " remaining");
            Assert.AreEqual(durationAtUse, _cooldowns.GetCooldownDurationAtUse(effectType), TOLERANCE,
                effectType + " duration at use");
        }

        private readonly struct SentRequest
        {
            public readonly uint RequestId;
            public readonly ItemID ItemId;

            public SentRequest(uint requestId, ItemID itemId)
            {
                RequestId = requestId;
                ItemId = itemId;
            }
        }

        private sealed class RecordingSender : IUseItemRequestSender
        {
            public readonly List<SentRequest> Sent = new List<SentRequest>();

            public void SendUseItemRequest(uint requestId, ItemID itemId) =>
                Sent.Add(new SentRequest(requestId, itemId));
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
