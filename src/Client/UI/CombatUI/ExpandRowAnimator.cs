using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace IronGrind.UI.CombatUI
{
    /// <summary>
    /// Expand / collapse of the S5–S8 row (combat-ui.md CR-CUI-8, amended 2026-11-30; EC-CUI-5; ADR-008 A1 item 3):
    /// USS transitions on <c>opacity</c> and <c>translate</c>, <c>display: None</c> after the collapse, with an explicit
    /// collapse-pending guard for a <see cref="TransitionEndEvent"/> that never fires.
    /// </summary>
    /// <remarks>
    /// Expand: <c>display: Flex</c>, opacity 0, translate 0 8 dp without a transition; on a later frame the target
    /// (opacity 1, translate 0) is set with the expand duration, ease-out. Collapse: opacity 0, translate 0 8 dp with the
    /// collapse duration, linear, then <c>display: None</c> on the <c>opacity</c> <see cref="TransitionEndEvent"/>, or
    /// from the guard timer (duration + <see cref="SkillBarConstants.COLLAPSE_GUARD_SLACK_MS"/>) if the event is lost.
    /// Reduce Motion: no translate, fade 120 ms in / collapse duration out. Allocates only when a toggle starts.
    /// </remarks>
    public sealed class ExpandRowAnimator
    {
        private static readonly StylePropertyName OpacityProperty = new StylePropertyName("opacity");
        private static readonly StylePropertyName TranslateProperty = new StylePropertyName("translate");

        private readonly VisualElement _row;
        private readonly IVisualElementScheduledItem _startItem;
        private readonly IVisualElementScheduledItem _guardItem;

        private int _expandRequestFrame;
        private int _pendingExpandDurationMs;

        /// <summary>Attaches to <paramref name="row"/>, starting collapsed (hidden, no animation).</summary>
        public ExpandRowAnimator(VisualElement row)
        {
            _row = row;
            _row.RegisterCallback<TransitionEndEvent>(OnTransitionEnd);

            _startItem = _row.schedule.Execute(ApplyExpandTarget).Every(0);
            _startItem.Pause();
            _guardItem = _row.schedule.Execute(OnCollapseGuard);
            _guardItem.Pause();

            Snap(false);
        }

        /// <summary>The state the row is in or moving to.</summary>
        public bool IsExpanded { get; private set; }

        /// <summary>True between a collapse start and the row being hidden (EC-CUI-5 guard state).</summary>
        public bool IsCollapsePending { get; private set; }

        /// <summary>Jumps to <paramref name="expanded"/> with no animation (bind, zone entry, server layout).</summary>
        public void Snap(bool expanded)
        {
            _startItem.Pause();
            _guardItem.Pause();
            IsCollapsePending = false;
            IsExpanded = expanded;

            SetTransition(0, EasingMode.Linear);
            _row.style.opacity = expanded ? 1f : 0f;
            _row.style.translate = new Translate(new Length(0f), new Length(0f));
            _row.style.display = expanded ? DisplayStyle.Flex : DisplayStyle.None;
        }

        /// <summary>Animates the row in over <paramref name="durationMs"/> (ease-out); fade only under Reduce Motion.</summary>
        public void Expand(int durationMs, bool reduceMotion)
        {
            _guardItem.Pause();
            bool collapseRunning = IsCollapsePending;
            IsCollapsePending = false;
            IsExpanded = true;
            _pendingExpandDurationMs = reduceMotion ? SkillBarConstants.REDUCE_MOTION_FADE_IN_MS : durationMs;

            if (collapseRunning)
            {
                // Mid-collapse the row is visible with a resolved style: retarget from where it is, no pop to 0.
                _startItem.Pause();
                SetTransition(_pendingExpandDurationMs, EasingMode.EaseOut);
                _row.style.opacity = 1f;
                _row.style.translate = new Translate(new Length(0f), new Length(0f));
                return;
            }

            // Start pose with no transition; the target is set on a later frame so the change is animated.
            SetTransition(0, EasingMode.Linear);
            _row.style.display = DisplayStyle.Flex;
            _row.style.opacity = 0f;
            _row.style.translate = new Translate(new Length(0f),
                new Length(reduceMotion ? 0f : SkillBarConstants.EXPAND_SLIDE_DP));

            _expandRequestFrame = Time.frameCount;
            _startItem.Resume();
        }

        /// <summary>
        /// Animates the row out over <paramref name="durationMs"/> (linear), then hides it; fade only under Reduce Motion.
        /// </summary>
        public void Collapse(int durationMs, bool reduceMotion)
        {
            _startItem.Pause();
            IsExpanded = false;

            if (_row.resolvedStyle.display == DisplayStyle.None)
            {
                Snap(false);
                return;
            }

            IsCollapsePending = true;
            SetTransition(durationMs, EasingMode.Linear);
            _row.style.opacity = 0f;
            _row.style.translate = new Translate(new Length(0f),
                new Length(reduceMotion ? 0f : SkillBarConstants.EXPAND_SLIDE_DP));
            _guardItem.ExecuteLater(durationMs + SkillBarConstants.COLLAPSE_GUARD_SLACK_MS);
        }

        private void ApplyExpandTarget()
        {
            if (Time.frameCount <= _expandRequestFrame)
            {
                return;   // Same frame as the start pose: the style system has not seen it yet.
            }

            _startItem.Pause();
            SetTransition(_pendingExpandDurationMs, EasingMode.EaseOut);
            _row.style.opacity = 1f;
            _row.style.translate = new Translate(new Length(0f), new Length(0f));
        }

        /// <summary>
        /// Detaches from the row: unregisters the transition callback and stops both scheduled items, so a replaced
        /// animator can no longer hide the row (presenter re-wire).
        /// </summary>
        public void Dispose()
        {
            _row.UnregisterCallback<TransitionEndEvent>(OnTransitionEnd);
            _startItem.Pause();
            _guardItem.Pause();
            IsCollapsePending = false;
        }

        private void OnTransitionEnd(TransitionEndEvent evt)
        {
            // TransitionEndEvent bubbles: a slot's own opacity transition (rim flash, icon brightness) must not end the
            // row's collapse early.
            if (evt.target != _row)
            {
                return;
            }

            if (IsCollapsePending && evt.stylePropertyNames.Contains(OpacityProperty))
            {
                FinishCollapse();
            }
        }

        private void OnCollapseGuard()
        {
            if (IsCollapsePending)
            {
                FinishCollapse();
            }
        }

        private void FinishCollapse()
        {
            IsCollapsePending = false;
            _guardItem.Pause();
            SetTransition(0, EasingMode.Linear);   // the reset below must not start a new (hidden) translate transition
            _row.style.display = DisplayStyle.None;
            _row.style.translate = new Translate(new Length(0f), new Length(0f));
        }

        private void SetTransition(int durationMs, EasingMode easing)
        {
            var duration = new TimeValue(durationMs, TimeUnit.Millisecond);
            _row.style.transitionProperty = new List<StylePropertyName> { OpacityProperty, TranslateProperty };
            _row.style.transitionDuration = new List<TimeValue> { duration, duration };
            _row.style.transitionTimingFunction = new List<EasingFunction>
            {
                new EasingFunction(easing), new EasingFunction(easing),
            };
        }
    }
}
