using IronGrind.CombatUI;
using NUnit.Framework;

namespace IronGrind.Tests.EditMode.CombatUI
{
    /// <summary>
    /// Combat UI Story 007b AC-1: <see cref="SlotPressRecognizer"/> tap thresholds (&lt; 500 ms, &lt; 8 dp, cancel) per
    /// pointer id (combat-ui.md CR-CUI-11, TR-cui-004). Boundary values are the point, so literals are used.
    /// </summary>
    [TestFixture]
    internal sealed class SlotPressRecognizer_Tests
    {
        private const int FINGER_A = 1;
        private const int FINGER_B = 2;
        private const long DOWN_MS = 10_000;
        private const float X = 100f;
        private const float Y = 50f;

        private SlotPressRecognizer _recognizer;

        [SetUp]
        public void SetUp() => _recognizer = new SlotPressRecognizer();

        // ---- Time ----

        [Test]
        public void test_slot_press_recognizer_up_at_499_ms_is_tap()
        {
            _recognizer.Down(FINGER_A, DOWN_MS, X, Y);

            bool tap = _recognizer.Up(FINGER_A, DOWN_MS + 499, X, Y);

            Assert.That(tap, Is.True);
        }

        [Test]
        public void test_slot_press_recognizer_up_at_500_ms_is_no_tap()
        {
            _recognizer.Down(FINGER_A, DOWN_MS, X, Y);

            bool tap = _recognizer.Up(FINGER_A, DOWN_MS + 500, X, Y);

            Assert.That(tap, Is.False);
        }

        [Test]
        public void test_slot_press_recognizer_up_before_down_time_counts_as_zero_and_is_tap()
        {
            _recognizer.Down(FINGER_A, DOWN_MS, X, Y);

            bool tap = _recognizer.Up(FINGER_A, DOWN_MS - 5, X, Y);

            Assert.That(tap, Is.True);
        }

        // ---- Distance ----

        [Test]
        public void test_slot_press_recognizer_move_7_9_dp_then_up_is_tap()
        {
            _recognizer.Down(FINGER_A, DOWN_MS, X, Y);
            _recognizer.Move(FINGER_A, X + 7.9f, Y);

            bool tap = _recognizer.Up(FINGER_A, DOWN_MS + 100, X + 7.9f, Y);

            Assert.That(tap, Is.True);
        }

        [Test]
        public void test_slot_press_recognizer_move_8_dp_then_back_and_up_is_no_tap()
        {
            _recognizer.Down(FINGER_A, DOWN_MS, X, Y);
            _recognizer.Move(FINGER_A, X + 8f, Y);
            _recognizer.Move(FINGER_A, X, Y);

            bool tap = _recognizer.Up(FINGER_A, DOWN_MS + 100, X, Y);

            Assert.That(tap, Is.False);
            Assert.That(_recognizer.IsPressing(FINGER_A), Is.False);
        }

        [Test]
        public void test_slot_press_recognizer_diagonal_move_uses_euclidean_distance()
        {
            _recognizer.Down(FINGER_A, DOWN_MS, X, Y);
            _recognizer.Move(FINGER_A, X + 6f, Y + 6f);   // 8.49 dp

            Assert.That(_recognizer.IsPressing(FINGER_A), Is.False);
        }

        [Test]
        public void test_slot_press_recognizer_up_8_dp_away_without_move_is_no_tap()
        {
            _recognizer.Down(FINGER_A, DOWN_MS, X, Y);

            bool tap = _recognizer.Up(FINGER_A, DOWN_MS + 100, X, Y - 8f);

            Assert.That(tap, Is.False);
        }

        [Test]
        public void test_slot_press_recognizer_up_7_9_dp_in_negative_direction_is_tap()
        {
            _recognizer.Down(FINGER_A, DOWN_MS, X, Y);

            bool tap = _recognizer.Up(FINGER_A, DOWN_MS + 100, X - 7.9f, Y);

            Assert.That(tap, Is.True);
        }

        // ---- Cancel and stray events ----

        [Test]
        public void test_slot_press_recognizer_move_before_down_is_ignored()
        {
            _recognizer.Move(FINGER_A, X + 50f, Y);

            bool pressing = _recognizer.IsPressing(FINGER_A);
            _recognizer.Down(FINGER_A, DOWN_MS, X, Y);
            bool tap = _recognizer.Up(FINGER_A, DOWN_MS + 100, X, Y);

            Assert.That(pressing, Is.False);
            Assert.That(tap, Is.True);
        }

        [Test]
        public void test_slot_press_recognizer_cancel_then_up_is_no_tap()
        {
            _recognizer.Down(FINGER_A, DOWN_MS, X, Y);
            _recognizer.Cancel(FINGER_A);

            bool tap = _recognizer.Up(FINGER_A, DOWN_MS + 100, X, Y);

            Assert.That(tap, Is.False);
            Assert.That(_recognizer.AnyPressActive, Is.False);
        }

        [Test]
        public void test_slot_press_recognizer_up_without_down_is_no_tap()
        {
            bool tap = _recognizer.Up(FINGER_A, DOWN_MS, X, Y);

            Assert.That(tap, Is.False);
        }

        [Test]
        public void test_slot_press_recognizer_second_up_after_tap_is_no_tap()
        {
            _recognizer.Down(FINGER_A, DOWN_MS, X, Y);
            _recognizer.Up(FINGER_A, DOWN_MS + 100, X, Y);

            bool second = _recognizer.Up(FINGER_A, DOWN_MS + 150, X, Y);

            Assert.That(second, Is.False);
        }

        [Test]
        public void test_slot_press_recognizer_reset_ends_every_press()
        {
            _recognizer.Down(FINGER_A, DOWN_MS, X, Y);
            _recognizer.Down(FINGER_B, DOWN_MS, X, Y);

            _recognizer.Reset();

            Assert.That(_recognizer.AnyPressActive, Is.False);
            Assert.That(_recognizer.Up(FINGER_A, DOWN_MS + 100, X, Y), Is.False);
            Assert.That(_recognizer.Up(FINGER_B, DOWN_MS + 100, X, Y), Is.False);
        }

        // ---- Several pointers ----

        [Test]
        public void test_slot_press_recognizer_two_pointers_interleaved_are_independent_taps()
        {
            _recognizer.Down(FINGER_A, DOWN_MS, X, Y);
            _recognizer.Down(FINGER_B, DOWN_MS + 50, X + 20f, Y);
            _recognizer.Move(FINGER_B, X + 21f, Y);

            bool tapA = _recognizer.Up(FINGER_A, DOWN_MS + 120, X, Y);
            bool stillPressingB = _recognizer.IsPressing(FINGER_B);
            bool tapB = _recognizer.Up(FINGER_B, DOWN_MS + 200, X + 21f, Y);

            Assert.That(tapA, Is.True);
            Assert.That(stillPressingB, Is.True);
            Assert.That(tapB, Is.True);
        }

        [Test]
        public void test_slot_press_recognizer_move_of_one_pointer_does_not_cancel_the_other()
        {
            _recognizer.Down(FINGER_A, DOWN_MS, X, Y);
            _recognizer.Down(FINGER_B, DOWN_MS, X, Y);

            _recognizer.Move(FINGER_B, X + 30f, Y);

            Assert.That(_recognizer.IsPressing(FINGER_A), Is.True);
            Assert.That(_recognizer.IsPressing(FINGER_B), Is.False);
            Assert.That(_recognizer.AnyPressActive, Is.True);
        }

        [Test]
        public void test_slot_press_recognizer_new_down_after_finished_press_starts_clean()
        {
            _recognizer.Down(FINGER_A, DOWN_MS, X, Y);
            _recognizer.Move(FINGER_A, X + 20f, Y);   // first press ends without a tap
            _recognizer.Up(FINGER_A, DOWN_MS + 100, X + 20f, Y);

            _recognizer.Down(FINGER_A, DOWN_MS + 2000, X + 20f, Y);
            bool tap = _recognizer.Up(FINGER_A, DOWN_MS + 2100, X + 20f, Y);

            Assert.That(tap, Is.True);
        }

        [Test]
        public void test_slot_press_recognizer_repeated_down_restarts_the_press()
        {
            _recognizer.Down(FINGER_A, DOWN_MS, X, Y);

            _recognizer.Down(FINGER_A, DOWN_MS + 1000, X + 50f, Y);
            bool tap = _recognizer.Up(FINGER_A, DOWN_MS + 1100, X + 50f, Y);

            Assert.That(tap, Is.True);
        }

        [Test]
        public void test_slot_press_recognizer_try_get_active_pointer_lists_only_live_presses()
        {
            _recognizer.Down(FINGER_A, DOWN_MS, X, Y);
            _recognizer.Down(FINGER_B, DOWN_MS, X, Y);
            _recognizer.Cancel(FINGER_A);

            int live = 0;
            int liveId = -1;
            for (int i = 0; i < SlotPressRecognizer.MAX_PRESSES; i++)
            {
                if (_recognizer.TryGetActivePointer(i, out int id))
                {
                    live++;
                    liveId = id;
                }
            }

            bool outOfRange = _recognizer.TryGetActivePointer(SlotPressRecognizer.MAX_PRESSES, out _);

            Assert.That(live, Is.EqualTo(1));
            Assert.That(liveId, Is.EqualTo(FINGER_B));
            Assert.That(outOfRange, Is.False);
        }

        [Test]
        public void test_slot_press_recognizer_down_beyond_capacity_is_ignored()
        {
            for (int id = 0; id < SlotPressRecognizer.MAX_PRESSES; id++)
            {
                Assert.That(_recognizer.Down(id, DOWN_MS, X, Y), Is.True);
            }

            bool extra = _recognizer.Down(SlotPressRecognizer.MAX_PRESSES, DOWN_MS, X, Y);
            bool firstStillPressing = _recognizer.IsPressing(0);
            bool lastStillPressing = _recognizer.IsPressing(SlotPressRecognizer.MAX_PRESSES - 1);

            Assert.That(extra, Is.False);
            Assert.That(firstStillPressing, Is.True);
            Assert.That(lastStillPressing, Is.True);
            Assert.That(_recognizer.Up(SlotPressRecognizer.MAX_PRESSES, DOWN_MS + 100, X, Y), Is.False);
        }
    }
}
