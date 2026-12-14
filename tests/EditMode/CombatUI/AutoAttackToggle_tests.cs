using System;
using IronGrind.CombatUI;
using IronGrind.UI.CombatUI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace IronGrind.Tests.EditMode.CombatUI
{
    /// <summary>
    /// Combat UI Story 009: <see cref="AutoAttackToggleModel"/> (AC-3 / AC-4 / AC-7 flag, sends, visual matrix), the
    /// motion curves, <see cref="AutoAttackToggleAnimator"/> timing (AC-3 punch, beat pulse, 200 ms outline, Reduce Motion)
    /// and <see cref="AutoAttackToggleView"/> classes (AC-2).
    /// </summary>
    [TestFixture]
    internal sealed class AutoAttackToggle_Tests
    {
        private sealed class FakeSender : IAutoAttackRequestSender
        {
            public readonly System.Collections.Generic.List<bool> Sent = new System.Collections.Generic.List<bool>();

            public void SendSetAutoAttack(bool enabled) => Sent.Add(enabled);
        }

        // ---- Model ----------------------------------------------------------------------------------------------

        [Test]
        public void test_auto_attack_model_starts_off()
        {
            var model = new AutoAttackToggleModel(new FakeSender());

            Assert.That(model.IsOn, Is.False);
        }

        [Test]
        public void test_auto_attack_model_null_sender_throws()
        {
            Assert.Throws<ArgumentNullException>(() => new AutoAttackToggleModel(null));
        }

        [Test]
        public void test_auto_attack_tap_off_to_on_sends_true_once()
        {
            var sender = new FakeSender();
            var model = new AutoAttackToggleModel(sender);

            AutoAttackTapOutcome outcome = model.Tap(false);

            Assert.That(outcome, Is.EqualTo(AutoAttackTapOutcome.TurnedOn));
            Assert.That(model.IsOn, Is.True);
            Assert.That(sender.Sent.Count, Is.EqualTo(1));
            Assert.That(sender.Sent[0], Is.True);
        }

        [Test]
        public void test_auto_attack_tap_on_to_off_sends_false_once_more()
        {
            var sender = new FakeSender();
            var model = new AutoAttackToggleModel(sender);
            model.Tap(false);

            AutoAttackTapOutcome outcome = model.Tap(false);

            Assert.That(outcome, Is.EqualTo(AutoAttackTapOutcome.TurnedOff));
            Assert.That(model.IsOn, Is.False);
            Assert.That(sender.Sent.Count, Is.EqualTo(2));
            Assert.That(sender.Sent[1], Is.False);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void test_auto_attack_tap_while_dead_sends_nothing_and_keeps_flag(bool startOn)
        {
            var sender = new FakeSender();
            var model = new AutoAttackToggleModel(sender);
            if (startOn)
            {
                model.Tap(false);
                sender.Sent.Clear();
            }

            AutoAttackTapOutcome outcome = model.Tap(true);

            Assert.That(outcome, Is.EqualTo(AutoAttackTapOutcome.BlockedDead));
            Assert.That(model.IsOn, Is.EqualTo(startOn));
            Assert.That(sender.Sent.Count, Is.EqualTo(0));
        }

        [TestCase(false, false, false, AutoAttackToggleVisual.Off)]
        [TestCase(false, true, false, AutoAttackToggleVisual.Off)]
        [TestCase(false, false, true, AutoAttackToggleVisual.Off)]
        [TestCase(false, true, true, AutoAttackToggleVisual.Off)]
        [TestCase(true, false, false, AutoAttackToggleVisual.OnIdle)]
        [TestCase(true, true, false, AutoAttackToggleVisual.OnCombat)]
        [TestCase(true, false, true, AutoAttackToggleVisual.OnProhibited)]
        [TestCase(true, true, true, AutoAttackToggleVisual.OnProhibited)]
        public void test_auto_attack_resolve_matrix(bool isOn, bool inCombat, bool prohibited, AutoAttackToggleVisual expected)
        {
            Assert.That(AutoAttackToggleModel.Resolve(isOn, inCombat, prohibited), Is.EqualTo(expected));
        }

        [TestCase(true, false, false, AutoAttackToggleVisual.OnNoTarget)]
        [TestCase(true, true, false, AutoAttackToggleVisual.OnNoTarget)]
        [TestCase(true, false, true, AutoAttackToggleVisual.OnProhibited)]
        [TestCase(false, false, false, AutoAttackToggleVisual.Off)]
        public void test_auto_attack_resolve_matrix_without_a_target(bool isOn, bool inCombat, bool prohibited, AutoAttackToggleVisual expected)
        {
            Assert.That(AutoAttackToggleModel.Resolve(isOn, inCombat, prohibited, hasTarget: false), Is.EqualTo(expected));
        }

        // ---- Motion curves ----------------------------------------------------------------------------------------

        [Test]
        public void test_toggle_punch_scale_curve()
        {
            Assert.That(ActionBarFeedbackMotion.TogglePunchScale(0f), Is.EqualTo(1f).Within(1e-5f));
            Assert.That(ActionBarFeedbackMotion.TogglePunchScale(40f), Is.EqualTo(1.15f).Within(1e-5f));
            Assert.That(ActionBarFeedbackMotion.TogglePunchScale(80f), Is.EqualTo(1f).Within(1e-5f));
            Assert.That(ActionBarFeedbackMotion.TogglePunchScale(float.NaN), Is.EqualTo(1f));
            Assert.That(ActionBarFeedbackMotion.TogglePunchScale(-5f), Is.EqualTo(1f));
        }

        [Test]
        public void test_beat_pulse_scale_curve()
        {
            Assert.That(ActionBarFeedbackMotion.BeatPulseScale(0f), Is.EqualTo(1f).Within(1e-5f));
            Assert.That(ActionBarFeedbackMotion.BeatPulseScale(40f), Is.EqualTo(1.05f).Within(1e-5f));
            Assert.That(ActionBarFeedbackMotion.BeatPulseScale(80f), Is.EqualTo(1f).Within(1e-5f));
            Assert.That(ActionBarFeedbackMotion.BeatPulseScale(float.NaN), Is.EqualTo(1f));
            Assert.That(ActionBarFeedbackMotion.BeatPulseScale(-5f), Is.EqualTo(1f));
        }

        // ---- Animator ---------------------------------------------------------------------------------------------

        [Test]
        public void test_auto_attack_animator_punch_peaks_and_ends()
        {
            var anim = new AutoAttackToggleAnimator();

            anim.StartPunch(1000.0, false);

            Assert.That(anim.ScaleAt(1040.0, false), Is.EqualTo(1.15f).Within(1e-4f));
            Assert.That(anim.ScaleAt(1080.0, false), Is.EqualTo(1f).Within(1e-5f));
        }

        [Test]
        public void test_auto_attack_animator_punch_with_reduce_motion_stays_one()
        {
            var anim = new AutoAttackToggleAnimator();

            anim.StartPunch(1000.0, true);

            Assert.That(anim.ScaleAt(1040.0, true), Is.EqualTo(1f));
            Assert.That(anim.ScaleAt(1040.0, false), Is.EqualTo(1f), "no punch was ever started");
        }

        [Test]
        public void test_auto_attack_animator_reduce_motion_mid_punch_returns_one_at_once()
        {
            var anim = new AutoAttackToggleAnimator();
            anim.StartPunch(1000.0, false);
            Assert.That(anim.ScaleAt(1040.0, false), Is.GreaterThan(1.1f));

            Assert.That(anim.ScaleAt(1041.0, true), Is.EqualTo(1f));
        }

        [Test]
        public void test_auto_attack_animator_beat_pulses_only_in_combat()
        {
            var anim = new AutoAttackToggleAnimator();

            anim.OnBeat(1000.0, false, AutoAttackToggleVisual.OnIdle);
            Assert.That(anim.ScaleAt(1040.0, false), Is.EqualTo(1f), "idle: no pulse");

            anim.OnBeat(2000.0, false, AutoAttackToggleVisual.OnProhibited);
            Assert.That(anim.ScaleAt(2040.0, false), Is.EqualTo(1f), "prohibited: no pulse");

            anim.OnBeat(3000.0, false, AutoAttackToggleVisual.Off);
            Assert.That(anim.ScaleAt(3040.0, false), Is.EqualTo(1f), "off: no pulse");

            anim.OnBeat(4000.0, false, AutoAttackToggleVisual.OnCombat);
            Assert.That(anim.ScaleAt(4040.0, false), Is.EqualTo(1.05f).Within(1e-4f));
        }

        [Test]
        public void test_auto_attack_animator_beat_with_reduce_motion_does_not_pulse()
        {
            var anim = new AutoAttackToggleAnimator();

            anim.OnBeat(1000.0, true, AutoAttackToggleVisual.OnCombat);

            Assert.That(anim.ScaleAt(1040.0, false), Is.EqualTo(1f));
        }

        [Test]
        public void test_auto_attack_animator_new_beat_restarts_pulse()
        {
            var anim = new AutoAttackToggleAnimator();
            anim.OnBeat(1000.0, false, AutoAttackToggleVisual.OnCombat);

            anim.OnBeat(1060.0, false, AutoAttackToggleVisual.OnCombat);

            Assert.That(anim.ScaleAt(1100.0, false), Is.EqualTo(1.05f).Within(1e-4f), "40 ms into the second pulse");
        }

        [Test]
        public void test_auto_attack_animator_punch_wins_over_pulse()
        {
            var anim = new AutoAttackToggleAnimator();
            anim.OnBeat(1000.0, false, AutoAttackToggleVisual.OnCombat);
            anim.StartPunch(1000.0, false);

            Assert.That(anim.ScaleAt(1040.0, false), Is.EqualTo(1.15f).Within(1e-4f));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void test_auto_attack_animator_outline_is_200_ms(bool reduceMotion)
        {
            var anim = new AutoAttackToggleAnimator();

            anim.StartOutline(1000.0);

            Assert.That(anim.OutlineAt(1000.0), Is.True);
            Assert.That(anim.OutlineAt(1199.0), Is.True);
            Assert.That(anim.OutlineAt(1200.0), Is.False);
            Assert.That(anim.ScaleAt(1100.0, reduceMotion), Is.EqualTo(1f), "the outline never scales");
        }

        [Test]
        public void test_auto_attack_animator_outline_idle_is_off()
        {
            Assert.That(new AutoAttackToggleAnimator().OutlineAt(5000.0), Is.False);
        }

        [Test]
        public void test_auto_attack_animator_new_punch_restarts_punch()
        {
            var anim = new AutoAttackToggleAnimator();
            anim.StartPunch(1000.0, false);

            anim.StartPunch(1060.0, false);

            Assert.That(anim.ScaleAt(1100.0, false), Is.EqualTo(1.15f).Within(1e-4f), "40 ms into the second punch");
        }

        [Test]
        public void test_auto_attack_animator_new_outline_restarts_outline()
        {
            var anim = new AutoAttackToggleAnimator();
            anim.StartOutline(1000.0);

            anim.StartOutline(1150.0);

            Assert.That(anim.OutlineAt(1300.0), Is.True, "150 ms into the second outline");
            Assert.That(anim.OutlineAt(1350.0), Is.False);
        }

        // ---- Controller (presenter per-frame logic) ---------------------------------------------------------------

        private sealed class FakeAutoAttackView : ILocalAutoAttackView
        {
            public bool IsInCombat { get; set; }
            public bool IsProhibited { get; set; }
            public int BeatSerial { get; set; }
        }

        private static AutoAttackToggleController MakeController(FakeSender sender, FakeAutoAttackView view) =>
            new AutoAttackToggleController(new AutoAttackToggleModel(sender), view);

        [Test]
        public void test_auto_attack_controller_null_arguments_throw()
        {
            var view = new FakeAutoAttackView();
            var model = new AutoAttackToggleModel(new FakeSender());

            Assert.Throws<ArgumentNullException>(() => new AutoAttackToggleController(null, view));
            Assert.Throws<ArgumentNullException>(() => new AutoAttackToggleController(model, null));
        }

        [Test]
        public void test_auto_attack_controller_tap_sends_and_shows_on_in_the_same_frame()
        {
            var sender = new FakeSender();
            AutoAttackToggleController controller = MakeController(sender, new FakeAutoAttackView());

            controller.EnqueueTap();
            AutoAttackToggleFrame frame = controller.Tick(1000.0, false, false);

            Assert.That(sender.Sent, Is.EqualTo(new[] { true }));
            Assert.That(frame.Visual, Is.EqualTo(AutoAttackToggleVisual.OnIdle));
            Assert.That(frame.Scale, Is.EqualTo(1f), "punch starts at 1.0");
            Assert.That(controller.Tick(1040.0, false, false).Scale, Is.EqualTo(1.15f).Within(1e-4f));
        }

        [Test]
        public void test_auto_attack_controller_three_taps_in_one_frame_send_three_and_end_on()
        {
            var sender = new FakeSender();
            AutoAttackToggleController controller = MakeController(sender, new FakeAutoAttackView());
            var outcomes = new System.Collections.Generic.List<AutoAttackTapOutcome>();
            controller.Tapped += outcomes.Add;

            controller.EnqueueTap();
            controller.EnqueueTap();
            controller.EnqueueTap();
            AutoAttackToggleFrame frame = controller.Tick(1000.0, false, false);

            Assert.That(sender.Sent, Is.EqualTo(new[] { true, false, true }));
            Assert.That(outcomes, Is.EqualTo(new[]
            {
                AutoAttackTapOutcome.TurnedOn, AutoAttackTapOutcome.TurnedOff, AutoAttackTapOutcome.TurnedOn,
            }));
            Assert.That(frame.Visual, Is.EqualTo(AutoAttackToggleVisual.OnIdle));
            Assert.That(controller.PendingTaps, Is.EqualTo(0));
        }

        [Test]
        public void test_auto_attack_controller_tap_queue_is_capped()
        {
            var sender = new FakeSender();
            AutoAttackToggleController controller = MakeController(sender, new FakeAutoAttackView());

            for (int i = 0; i < AutoAttackToggleController.TAP_QUEUE_CAPACITY + 5; i++)
            {
                controller.EnqueueTap();
            }

            controller.Tick(1000.0, false, false);

            Assert.That(sender.Sent.Count, Is.EqualTo(AutoAttackToggleController.TAP_QUEUE_CAPACITY));
        }

        [Test]
        public void test_auto_attack_controller_dead_tap_sends_nothing_and_shows_outline()
        {
            var sender = new FakeSender();
            AutoAttackToggleController controller = MakeController(sender, new FakeAutoAttackView());

            controller.EnqueueTap();
            AutoAttackToggleFrame frame = controller.Tick(1000.0, false, true);

            Assert.That(sender.Sent, Is.Empty);
            Assert.That(frame.Visual, Is.EqualTo(AutoAttackToggleVisual.Off));
            Assert.That(frame.Outline, Is.True);
            Assert.That(controller.Tick(1040.0, false, true).Scale, Is.EqualTo(1f), "no punch on a blocked tap");
            Assert.That(controller.Tick(1200.0, false, true).Outline, Is.False);
        }

        [Test]
        public void test_auto_attack_controller_tap_with_reduce_motion_sends_without_punch()
        {
            var sender = new FakeSender();
            AutoAttackToggleController controller = MakeController(sender, new FakeAutoAttackView());

            controller.EnqueueTap();
            controller.Tick(1000.0, true, false);

            Assert.That(sender.Sent, Is.EqualTo(new[] { true }));
            Assert.That(controller.Tick(1040.0, true, false).Scale, Is.EqualTo(1f));
        }

        [Test]
        public void test_auto_attack_controller_non_zero_beat_serial_at_start_does_not_pulse()
        {
            var view = new FakeAutoAttackView { IsInCombat = true, BeatSerial = 42 };
            AutoAttackToggleController controller = MakeController(new FakeSender(), view);
            controller.EnqueueTap();
            controller.Tick(1000.0, false, false);

            AutoAttackToggleFrame frame = controller.Tick(1200.0, false, false);

            Assert.That(frame.Visual, Is.EqualTo(AutoAttackToggleVisual.OnCombat));
            Assert.That(frame.Scale, Is.EqualTo(1f));
        }

        [Test]
        public void test_auto_attack_controller_beat_in_combat_pulses()
        {
            var view = new FakeAutoAttackView { IsInCombat = true };
            AutoAttackToggleController controller = MakeController(new FakeSender(), view);
            controller.EnqueueTap();
            controller.Tick(1000.0, false, false);

            view.BeatSerial++;
            controller.Tick(2000.0, false, false);

            Assert.That(controller.Tick(2040.0, false, false).Scale, Is.EqualTo(1.05f).Within(1e-4f));
        }

        [Test]
        public void test_auto_attack_controller_beat_while_off_is_consumed_without_pulse()
        {
            var view = new FakeAutoAttackView { IsInCombat = true };
            AutoAttackToggleController controller = MakeController(new FakeSender(), view);

            view.BeatSerial++;
            AutoAttackToggleFrame offFrame = controller.Tick(1000.0, false, false);
            controller.EnqueueTap();
            controller.Tick(2000.0, false, false);

            Assert.That(offFrame.Visual, Is.EqualTo(AutoAttackToggleVisual.Off));
            Assert.That(offFrame.Scale, Is.EqualTo(1f));
            Assert.That(controller.Tick(2200.0, false, false).Scale, Is.EqualTo(1f),
                "the beat seen while OFF does not pulse later");
        }

        [Test]
        public void test_auto_attack_controller_beat_while_dead_is_consumed_without_pulse()
        {
            // Arrange: toggle ON, in combat
            var view = new FakeAutoAttackView { IsInCombat = true };
            AutoAttackToggleController controller = MakeController(new FakeSender(), view);
            controller.EnqueueTap();
            controller.Tick(1000.0, false, false);

            // Act: a beat arrives while dead, then the player revives
            view.BeatSerial++;
            AutoAttackToggleFrame deadFrame = controller.Tick(2000.0, false, true);
            AutoAttackToggleFrame deadMid = controller.Tick(2040.0, false, true);
            AutoAttackToggleFrame revived = controller.Tick(2060.0, false, false);

            // Assert: flag stays ON, no pulse while dead, no stale pulse after revival
            Assert.That(controller.Model.IsOn, Is.True, "death is not a toggle-off");
            Assert.That(deadFrame.Visual, Is.EqualTo(AutoAttackToggleVisual.OnCombat));
            Assert.That(deadFrame.Scale, Is.EqualTo(1f));
            Assert.That(deadMid.Scale, Is.EqualTo(1f));
            Assert.That(revived.Scale, Is.EqualTo(1f), "the beat seen while dead does not pulse later");
        }

        [Test]
        public void test_auto_attack_controller_reset_drops_taps_and_skips_beats_seen_while_disabled()
        {
            var sender = new FakeSender();
            var view = new FakeAutoAttackView { IsInCombat = true };
            AutoAttackToggleController controller = MakeController(sender, view);
            controller.EnqueueTap();
            controller.Tick(1000.0, false, false);

            controller.EnqueueTap();
            view.BeatSerial += 3;
            controller.Reset();
            AutoAttackToggleFrame frame = controller.Tick(2000.0, false, false);

            Assert.That(sender.Sent, Is.EqualTo(new[] { true }), "the queued tap was dropped");
            Assert.That(controller.Model.IsOn, Is.True, "the flag survives a re-wire");
            Assert.That(frame.Scale, Is.EqualTo(1f));
            Assert.That(controller.Tick(2040.0, false, false).Scale, Is.EqualTo(1f), "no stale pulse");
        }

        [Test]
        public void test_auto_attack_controller_view_ignored_while_off_and_prohibited_wins()
        {
            var view = new FakeAutoAttackView { IsInCombat = true, IsProhibited = true };
            AutoAttackToggleController controller = MakeController(new FakeSender(), view);

            AutoAttackToggleFrame off = controller.Tick(1000.0, false, false);
            controller.EnqueueTap();
            AutoAttackToggleFrame on = controller.Tick(1100.0, false, false);

            Assert.That(off.Visual, Is.EqualTo(AutoAttackToggleVisual.Off));
            Assert.That(on.Visual, Is.EqualTo(AutoAttackToggleVisual.OnProhibited));
        }

        [Test]
        public void test_auto_attack_controller_target_lost_dims_and_keeps_the_toggle_on()
        {
            var sender = new FakeSender();
            AutoAttackToggleController controller = MakeController(sender, new FakeAutoAttackView { IsInCombat = true });
            controller.EnqueueTap();
            AutoAttackToggleFrame fighting = controller.Tick(1000.0, false, false, hasTarget: true);

            AutoAttackToggleFrame afterKill = controller.Tick(1100.0, false, false, hasTarget: false);
            AutoAttackToggleFrame nextTarget = controller.Tick(1200.0, false, false, hasTarget: true);

            Assert.That(fighting.Visual, Is.EqualTo(AutoAttackToggleVisual.OnCombat));
            Assert.That(afterKill.Visual, Is.EqualTo(AutoAttackToggleVisual.OnNoTarget));
            Assert.That(nextTarget.Visual, Is.EqualTo(AutoAttackToggleVisual.OnCombat));
            Assert.That(controller.Model.IsOn, Is.True);
            Assert.That(sender.Sent, Is.EqualTo(new[] { true }), "a kill sends nothing");
        }

        // ---- View -------------------------------------------------------------------------------------------------

        [Test]
        public void test_auto_attack_view_children_ignore_picking()
        {
            var button = new Button();
            var view = new AutoAttackToggleView(button);

            Assert.That(button.pickingMode, Is.EqualTo(PickingMode.Position));
            foreach (VisualElement child in button.Children())
            {
                Assert.That(child.pickingMode, Is.EqualTo(PickingMode.Ignore), string.Join(",", child.GetClasses()));
            }

            Assert.That(view.Outline.ClassListContains(AutoAttackToggleView.CLASS_OUTLINE), Is.True);
        }

        [TestCase(AutoAttackToggleVisual.Off, false, false, false, false)]
        [TestCase(AutoAttackToggleVisual.OnIdle, true, true, false, false)]
        [TestCase(AutoAttackToggleVisual.OnCombat, true, true, false, false)]
        [TestCase(AutoAttackToggleVisual.OnNoTarget, true, true, false, false)]
        [TestCase(AutoAttackToggleVisual.OnProhibited, true, false, true, true)]
        public void test_auto_attack_view_visual_sets_classes_glyph_and_diamond(AutoAttackToggleVisual visual,
            bool filled, bool gold, bool ash, bool diamondShown)
        {
            var button = new Button();
            var view = new AutoAttackToggleView(button);

            view.SetVisual(visual);

            Assert.That(view.Glyph.Filled, Is.EqualTo(filled));
            Assert.That(button.ClassListContains(AutoAttackToggleView.CLASS_ON), Is.EqualTo(gold));
            Assert.That(button.ClassListContains(AutoAttackToggleView.CLASS_PROHIBITED), Is.EqualTo(ash));
            Assert.That(button.ClassListContains(AutoAttackToggleView.CLASS_NO_TARGET), Is.EqualTo(visual == AutoAttackToggleVisual.OnNoTarget));
            Assert.That(view.Diamond.style.display.value, Is.EqualTo(diamondShown ? DisplayStyle.Flex : DisplayStyle.None));
        }

        [Test]
        public void test_auto_attack_view_leaving_prohibited_clears_ash_and_diamond()
        {
            var button = new Button();
            var view = new AutoAttackToggleView(button);
            view.SetVisual(AutoAttackToggleVisual.OnProhibited);

            view.SetVisual(AutoAttackToggleVisual.Off);

            Assert.That(button.ClassListContains(AutoAttackToggleView.CLASS_PROHIBITED), Is.False);
            Assert.That(view.Diamond.style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.That(view.Glyph.Filled, Is.False);
        }

        [Test]
        public void test_auto_attack_view_scale_and_outline_write_style_and_class()
        {
            var button = new Button();
            var view = new AutoAttackToggleView(button);

            view.SetScale(1.15f);
            view.SetOutline(true);

            Assert.That(button.style.scale.value.value.x, Is.EqualTo(1.15f).Within(1e-4f));
            Assert.That(view.Outline.ClassListContains(AutoAttackToggleView.CLASS_OUTLINE_ON), Is.True);

            view.SetOutline(false);
            Assert.That(view.Outline.ClassListContains(AutoAttackToggleView.CLASS_OUTLINE_ON), Is.False);
        }
    }
}
