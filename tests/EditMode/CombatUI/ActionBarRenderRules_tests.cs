using IronGrind.CombatUI;
using IronGrind.UI.CombatUI;
using NUnit.Framework;

namespace IronGrind.Tests.EditMode.CombatUI
{
    /// <summary>
    /// Combat UI Story 007 AC-3: tick interpolation for the 60 fps skill arc (CR-CUI-19) and the ready rim flash rule
    /// (action-bar.md Transitions &amp; Animations). Boundary values are the point, so literals are used.
    /// </summary>
    [TestFixture]
    internal sealed class ActionBarRenderRules_Tests
    {
        private const uint TICK_RATE = 20u;
        private const int COOLDOWN_TICKS = 40;          // 2 s skill
        private const uint EXPIRY = 1040u;
        private const uint HALFWAY_TICK = 1020u;        // 20 ticks remaining → model fraction 0.5

        // ---- TickAlpha ----

        [Test]
        public void test_action_bar_render_rules_tick_alpha_at_tick_start_is_zero()
        {
            Assert.AreEqual(0f, ActionBarRenderRules.TickAlpha(10f, 10f, TICK_RATE));
        }

        [Test]
        public void test_action_bar_render_rules_tick_alpha_half_tick_is_half()
        {
            Assert.AreEqual(0.5f, ActionBarRenderRules.TickAlpha(10.025f, 10f, TICK_RATE), 1e-4f);
        }

        [Test]
        public void test_action_bar_render_rules_tick_alpha_late_tick_clamps_below_one()
        {
            Assert.AreEqual(ActionBarRenderRules.MAX_TICK_ALPHA, ActionBarRenderRules.TickAlpha(11f, 10f, TICK_RATE));
        }

        [Test]
        public void test_action_bar_render_rules_tick_alpha_clock_backwards_or_nan_is_zero()
        {
            Assert.AreEqual(0f, ActionBarRenderRules.TickAlpha(9f, 10f, TICK_RATE));
            Assert.AreEqual(0f, ActionBarRenderRules.TickAlpha(float.NaN, 10f, TICK_RATE));
        }

        // ---- SmoothSkillFraction ----

        [Test]
        public void test_action_bar_render_rules_smooth_fraction_alpha_zero_equals_model()
        {
            float f = ActionBarRenderRules.SmoothSkillFraction(EXPIRY, COOLDOWN_TICKS, HALFWAY_TICK, 0f, 0.5f);

            Assert.AreEqual(0.5f, f, 1e-6f);
        }

        [Test]
        public void test_action_bar_render_rules_smooth_fraction_half_tick_subtracts_half_a_tick()
        {
            float f = ActionBarRenderRules.SmoothSkillFraction(EXPIRY, COOLDOWN_TICKS, HALFWAY_TICK, 0.5f, 0.5f);

            Assert.AreEqual(19.5f / 40f, f, 1e-6f);
        }

        [Test]
        public void test_action_bar_render_rules_smooth_fraction_is_continuous_across_tick_boundary()
        {
            float beforeTick = ActionBarRenderRules.SmoothSkillFraction(EXPIRY, COOLDOWN_TICKS, HALFWAY_TICK,
                ActionBarRenderRules.MAX_TICK_ALPHA, 0.5f);
            float afterTick = ActionBarRenderRules.SmoothSkillFraction(EXPIRY, COOLDOWN_TICKS, HALFWAY_TICK + 1u, 0f,
                19f / 40f);

            Assert.AreEqual(afterTick, beforeTick, 0.001f / 40f + 1e-6f, "no visible step at the 20 Hz tick");
            Assert.GreaterOrEqual(beforeTick, afterTick);
        }

        [Test]
        public void test_action_bar_render_rules_smooth_fraction_never_above_model()
        {
            // Model fraction lower than the raw value (e.g. a clamp upstream): the smooth value must not exceed it.
            float f = ActionBarRenderRules.SmoothSkillFraction(EXPIRY, COOLDOWN_TICKS, HALFWAY_TICK, 0f, 0.3f);

            Assert.AreEqual(0.3f, f, 1e-6f);
        }

        [Test]
        public void test_action_bar_render_rules_smooth_fraction_last_tick_never_below_zero()
        {
            float f = ActionBarRenderRules.SmoothSkillFraction(EXPIRY, COOLDOWN_TICKS, EXPIRY - 1u,
                ActionBarRenderRules.MAX_TICK_ALPHA, 1f / 40f);

            Assert.GreaterOrEqual(f, 0f);
            Assert.Less(f, 1f / 40f);
        }

        [Test]
        public void test_action_bar_render_rules_smooth_fraction_model_zero_stays_zero()
        {
            // The model already said expired or wrap-guarded (fraction 0): no arc, whatever the raw ticks say.
            Assert.AreEqual(0f, ActionBarRenderRules.SmoothSkillFraction(EXPIRY, COOLDOWN_TICKS, HALFWAY_TICK, 0.5f, 0f));
        }

        [Test]
        public void test_action_bar_render_rules_smooth_fraction_bad_cooldown_ticks_returns_model()
        {
            Assert.AreEqual(0.5f, ActionBarRenderRules.SmoothSkillFraction(EXPIRY, 0, HALFWAY_TICK, 0.5f, 0.5f));
            Assert.AreEqual(0.5f, ActionBarRenderRules.SmoothSkillFraction(EXPIRY, -5, HALFWAY_TICK, 0.5f, 0.5f));
        }

        [Test]
        public void test_action_bar_render_rules_smooth_fraction_nan_model_is_zero()
        {
            Assert.AreEqual(0f, ActionBarRenderRules.SmoothSkillFraction(EXPIRY, COOLDOWN_TICKS, HALFWAY_TICK, 0f, float.NaN));
        }

        // ---- IsReadyAfterWait ----

        [TestCase(ActionSlotVisualState.OnCooldown, ActionSlotVisualState.Ready, true)]
        [TestCase(ActionSlotVisualState.OutOfStock, ActionSlotVisualState.Ready, true)]
        [TestCase(ActionSlotVisualState.OutOfStockOnCooldown, ActionSlotVisualState.Ready, true)]
        [TestCase(ActionSlotVisualState.OutOfStockOnCooldown, ActionSlotVisualState.OutOfStock, false)]
        [TestCase(ActionSlotVisualState.OutOfStockOnCooldown, ActionSlotVisualState.OnCooldown, false)]
        [TestCase(ActionSlotVisualState.Locked, ActionSlotVisualState.Ready, false)]
        [TestCase(ActionSlotVisualState.Empty, ActionSlotVisualState.Ready, false)]
        [TestCase(ActionSlotVisualState.Ready, ActionSlotVisualState.Ready, false)]
        [TestCase(ActionSlotVisualState.Ready, ActionSlotVisualState.OnCooldown, false)]
        [TestCase(ActionSlotVisualState.Disabled, ActionSlotVisualState.Ready, false)]
        public void test_action_bar_render_rules_ready_flash_matrix(ActionSlotVisualState previous,
            ActionSlotVisualState current, bool expected)
        {
            Assert.AreEqual(expected, ActionBarRenderRules.IsReadyAfterWait(previous, current));
        }
    }
}
