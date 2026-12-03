using IronGrind.CombatUI;
using IronGrind.UI.CombatUI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace IronGrind.Tests.EditMode.CombatUI
{
    /// <summary>
    /// Combat UI Story 007 AC-2 / AC-3: <see cref="ActionSlotView"/> on a bare element (no panel) — state classes, lock,
    /// countdown, arc visibility, stock badge (red at 1), tier chip, picking on leaves — and the
    /// <see cref="CooldownArcElement"/> fraction clamp.
    /// </summary>
    [TestFixture]
    internal sealed class ActionSlotView_Tests
    {
        private VisualElement _slotRoot;
        private ActionSlotView _view;

        [SetUp]
        public void SetUp()
        {
            _slotRoot = new VisualElement();
            _view = new ActionSlotView(_slotRoot, Color.white);
        }

        [TearDown]
        public void TearDown() => _view.Dispose();

        [Test]
        public void test_action_slot_view_children_ignore_picking_and_root_stays_pickable()
        {
            Assert.AreEqual(PickingMode.Position, _slotRoot.pickingMode, "the slot is the Story 007b tap target");
            foreach (VisualElement child in _slotRoot.Children())
            {
                Assert.AreEqual(PickingMode.Ignore, child.pickingMode, string.Join(",", child.GetClasses()));
            }

            Assert.AreEqual(11, _slotRoot.childCount);   // + tint, outline, SilencedX (Story 007b), long-press ring (Story 008)
        }

        [TestCase(ActionSlotVisualState.Empty, ActionSlotView.CLASS_EMPTY)]
        [TestCase(ActionSlotVisualState.Locked, ActionSlotView.CLASS_LOCKED)]
        [TestCase(ActionSlotVisualState.Ready, ActionSlotView.CLASS_READY)]
        [TestCase(ActionSlotVisualState.OnCooldown, ActionSlotView.CLASS_COOLDOWN)]
        [TestCase(ActionSlotVisualState.OutOfStock, ActionSlotView.CLASS_OUT_OF_STOCK)]
        [TestCase(ActionSlotVisualState.OutOfStockOnCooldown, ActionSlotView.CLASS_OUT_OF_STOCK_COOLDOWN)]
        public void test_action_slot_view_state_sets_exactly_one_state_class(ActionSlotVisualState state, string expected)
        {
            _view.SetState(state, 3, 0.5f);

            string[] all =
            {
                ActionSlotView.CLASS_EMPTY, ActionSlotView.CLASS_LOCKED, ActionSlotView.CLASS_READY,
                ActionSlotView.CLASS_COOLDOWN, ActionSlotView.CLASS_OUT_OF_STOCK, ActionSlotView.CLASS_OUT_OF_STOCK_COOLDOWN,
            };
            foreach (string c in all)
            {
                Assert.AreEqual(c == expected, _slotRoot.ClassListContains(c), c);
            }
        }

        [Test]
        public void test_action_slot_view_switching_state_removes_previous_class()
        {
            _view.SetState(ActionSlotVisualState.OnCooldown, 3, 0.5f);
            _view.SetState(ActionSlotVisualState.Ready, 0, 0f);

            Assert.IsFalse(_slotRoot.ClassListContains(ActionSlotView.CLASS_COOLDOWN));
            Assert.IsTrue(_slotRoot.ClassListContains(ActionSlotView.CLASS_READY));
        }

        [Test]
        public void test_action_slot_view_locked_shows_lock_other_states_hide_it()
        {
            _view.SetState(ActionSlotVisualState.Locked, 0, 0f);
            Assert.AreEqual(DisplayStyle.Flex, _view.LockGlyph.style.display.value);

            _view.SetState(ActionSlotVisualState.Ready, 0, 0f);
            Assert.AreEqual(DisplayStyle.None, _view.LockGlyph.style.display.value);
        }

        [Test]
        public void test_action_slot_view_cooldown_shows_arc_fraction_and_seconds()
        {
            _view.SetState(ActionSlotVisualState.OnCooldown, 4, 0.75f);

            Assert.AreEqual(DisplayStyle.Flex, _view.Arc.style.display.value);
            Assert.AreEqual(0.75f, _view.Arc.Fraction);
            Assert.AreEqual(DisplayStyle.Flex, _view.Countdown.style.display.value);
            Assert.AreEqual("4", _view.Countdown.text);
        }

        [Test]
        public void test_action_slot_view_out_of_stock_cooldown_shows_arc()
        {
            _view.SetState(ActionSlotVisualState.OutOfStockOnCooldown, 9, 0.2f);

            Assert.AreEqual(DisplayStyle.Flex, _view.Arc.style.display.value);
            Assert.AreEqual("9", _view.Countdown.text);
        }

        [Test]
        public void test_action_slot_view_ready_or_zero_fraction_hides_arc_and_countdown()
        {
            _view.SetState(ActionSlotVisualState.OnCooldown, 4, 0.75f);
            _view.SetState(ActionSlotVisualState.Ready, 0, 0f);

            Assert.AreEqual(DisplayStyle.None, _view.Arc.style.display.value);
            Assert.AreEqual(0f, _view.Arc.Fraction);
            Assert.AreEqual(DisplayStyle.None, _view.Countdown.style.display.value);

            _view.SetState(ActionSlotVisualState.OnCooldown, 1, 0f);   // fraction 0: hidden even in a cooldown state
            Assert.AreEqual(DisplayStyle.None, _view.Arc.style.display.value);
            Assert.AreEqual(DisplayStyle.None, _view.Countdown.style.display.value);
        }

        [Test]
        public void test_action_slot_view_locked_with_fraction_does_not_show_arc()
        {
            _view.SetState(ActionSlotVisualState.Locked, 3, 0.5f);

            Assert.AreEqual(DisplayStyle.None, _view.Arc.style.display.value);
        }

        [Test]
        public void test_action_slot_view_three_digit_countdown_uses_cached_text()
        {
            _view.SetState(ActionSlotVisualState.OnCooldown, 999, 1f);
            string first = _view.Countdown.text;
            _view.SetState(ActionSlotVisualState.OnCooldown, 998, 1f);
            _view.SetState(ActionSlotVisualState.OnCooldown, 999, 1f);

            Assert.AreEqual("999", first);
            Assert.AreSame(first, _view.Countdown.text, "0-999 come from the cache (no allocation per second)");
        }

        [Test]
        public void test_action_slot_view_stock_one_is_red_twelve_is_not()
        {
            _view.SetStock(1);
            Assert.AreEqual("1", _view.StockBadge.text);
            Assert.IsTrue(_view.StockBadge.ClassListContains(ActionSlotView.CLASS_STOCK_LOW));

            _view.SetStock(12);
            Assert.AreEqual("12", _view.StockBadge.text);
            Assert.IsFalse(_view.StockBadge.ClassListContains(ActionSlotView.CLASS_STOCK_LOW));
        }

        [Test]
        public void test_action_slot_view_stock_zero_shows_zero_badge()
        {
            _view.SetStock(0);

            Assert.AreEqual(DisplayStyle.Flex, _view.StockBadge.style.display.value);
            Assert.AreEqual("0", _view.StockBadge.text);
            Assert.IsFalse(_view.StockBadge.ClassListContains(ActionSlotView.CLASS_STOCK_LOW));
        }

        [Test]
        public void test_action_slot_view_negative_stock_hides_badge()
        {
            _view.SetStock(5);
            _view.SetStock(-1);

            Assert.AreEqual(DisplayStyle.None, _view.StockBadge.style.display.value);
        }

        [Test]
        public void test_action_slot_view_tier_chip_shown_then_hidden()
        {
            _view.SetTier("M");
            Assert.AreEqual(DisplayStyle.Flex, _view.TierChip.style.display.value);
            Assert.AreEqual("M", _view.TierChip.text);

            _view.SetTier(null);
            Assert.AreEqual(DisplayStyle.None, _view.TierChip.style.display.value);
        }

        [Test]
        public void test_action_slot_view_null_icon_uses_placeholder_class()
        {
            _view.SetIcon(null);

            Assert.IsTrue(_view.Icon.ClassListContains(ActionSlotView.CLASS_ICON_PLACEHOLDER));
        }

        [Test]
        public void test_action_slot_view_flash_ready_adds_flash_class()
        {
            _view.FlashReady(120);

            Assert.IsTrue(_view.Flash.ClassListContains(ActionSlotView.CLASS_FLASH_ON));
        }

        [TestCase(-0.5f, 0f)]
        [TestCase(0f, 0f)]
        [TestCase(0.25f, 0.25f)]
        [TestCase(1f, 1f)]
        [TestCase(1.5f, 1f)]
        [TestCase(float.NaN, 0f)]
        [TestCase(float.PositiveInfinity, 1f)]
        [TestCase(float.NegativeInfinity, 0f)]
        public void test_cooldown_arc_element_fraction_is_clamped(float input, float expected)
        {
            var arc = new CooldownArcElement { Fraction = input };

            Assert.AreEqual(expected, arc.Fraction);
            Assert.AreEqual(PickingMode.Ignore, arc.pickingMode);
        }
    }
}
