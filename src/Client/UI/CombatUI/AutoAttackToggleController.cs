using System;
using IronGrind.CombatUI;

namespace IronGrind.UI.CombatUI
{
    /// <summary>What the auto-attack toggle shows this frame (Combat UI Story 009): applied by the presenter to the view.</summary>
    public readonly struct AutoAttackToggleFrame
    {
        /// <summary>Creates a frame.</summary>
        public AutoAttackToggleFrame(AutoAttackToggleVisual visual, float scale, bool outline)
        {
            Visual = visual;
            Scale = scale;
            Outline = outline;
        }

        /// <summary>The look (ON / OFF / combat / prohibited).</summary>
        public AutoAttackToggleVisual Visual { get; }

        /// <summary>The punch / pulse scale (1.0 at rest).</summary>
        public float Scale { get; }

        /// <summary>True while the dead-tap red outline shows.</summary>
        public bool Outline { get; }
    }

    /// <summary>
    /// The auto-attack toggle's per-frame logic (Combat UI Story 009 AC-3 / AC-4 / AC-7), engine-free so it is unit
    /// tested: queued taps go through <see cref="AutoAttackToggleModel"/> (dead → red outline, otherwise flip + one send +
    /// punch), the look is resolved in the same frame, and a <see cref="ILocalAutoAttackView.BeatSerial"/> change starts
    /// the beat pulse. <see cref="SkillBarPresenter"/> enqueues taps from the Button and applies the returned frame.
    /// </summary>
    public sealed class AutoAttackToggleController
    {
        /// <summary>Taps kept between two frames; more are dropped (same cap as the slot input queue).</summary>
        public const int TAP_QUEUE_CAPACITY = 16;

        private readonly AutoAttackToggleModel _model;
        private readonly ILocalAutoAttackView _view;
        private readonly AutoAttackToggleAnimator _animator = new AutoAttackToggleAnimator();
        private int _pendingTaps;
        private int _lastBeatSerial;

        /// <summary>Creates the controller; the beat serial is read now, so a serial that is already non-zero does not pulse.</summary>
        /// <exception cref="ArgumentNullException">An argument is null.</exception>
        public AutoAttackToggleController(AutoAttackToggleModel model, ILocalAutoAttackView view)
        {
            _model = model ?? throw new ArgumentNullException(nameof(model));
            _view = view ?? throw new ArgumentNullException(nameof(view));
            _lastBeatSerial = view.BeatSerial;
        }

        /// <summary>Raised from <see cref="Tick"/> for each tap handled, with its outcome (DevHarness log).</summary>
        public event Action<AutoAttackTapOutcome> Tapped;

        /// <summary>The client-owned flag.</summary>
        public AutoAttackToggleModel Model => _model;

        /// <summary>Taps waiting for the next <see cref="Tick"/>.</summary>
        public int PendingTaps => _pendingTaps;

        /// <summary>Queues one tap (called from the Button's <c>clicked</c>); dropped past <see cref="TAP_QUEUE_CAPACITY"/>.</summary>
        public void EnqueueTap()
        {
            if (_pendingTaps < TAP_QUEUE_CAPACITY)
            {
                _pendingTaps++;
            }
        }

        /// <summary>
        /// Drops queued taps and animations and re-reads the beat serial (re-wire after disable / enable), so beats that
        /// happened while disabled do not pulse. The ON / OFF flag is kept.
        /// </summary>
        public void Reset()
        {
            _pendingTaps = 0;
            _animator.Reset();
            _lastBeatSerial = _view.BeatSerial;
        }

        /// <summary>Handles the queued taps, the beat and the animations for one frame.</summary>
        public AutoAttackToggleFrame Tick(double nowMs, bool reduceMotion, bool deadOrRespawning, bool hasTarget = true)
        {
            int taps = _pendingTaps;   // count first: a throwing subscriber never replays a tap
            _pendingTaps = 0;
            for (int i = 0; i < taps; i++)
            {
                AutoAttackTapOutcome outcome = _model.Tap(deadOrRespawning);
                if (outcome == AutoAttackTapOutcome.BlockedDead)
                {
                    _animator.StartOutline(nowMs);
                }
                else
                {
                    _animator.StartPunch(nowMs, reduceMotion);
                }

                Tapped?.Invoke(outcome);
            }

            AutoAttackToggleVisual visual =
                AutoAttackToggleModel.Resolve(_model.IsOn, _view.IsInCombat, _view.IsProhibited, hasTarget);

            int beat = _view.BeatSerial;
            if (beat != _lastBeatSerial)
            {
                _lastBeatSerial = beat;   // consumed even while dead, so revival never replays a stale pulse
                if (!deadOrRespawning)
                {
                    _animator.OnBeat(nowMs, reduceMotion, visual);   // no pulse on the disabled (dimmed) bar
                }
            }

            return new AutoAttackToggleFrame(visual, _animator.ScaleAt(nowMs, reduceMotion), _animator.OutlineAt(nowMs));
        }
    }
}
