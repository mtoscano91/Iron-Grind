using System;
using UnityEngine.UIElements;
using IronGrind.CombatUI;

namespace IronGrind.UI.CombatUI
{
    /// <summary>
    /// Feeds one slot's pointer events to its <see cref="SlotPressRecognizer"/> (Combat UI Story 007b AC-1; ADR-008
    /// Decision 3: Unity 6.0 pointer events).
    /// </summary>
    /// <remarks>
    /// <para>Clock: <see cref="NowMs"/> (real time since startup, ms) when each event is handled and in <see cref="Tick"/>,
    /// so the long-press poll and the event times share one clock (Story 008). Positions: <c>evt.position</c> in panel
    /// units, which are dp on the <c>ConstantPixelSize</c> Combat UI panel. The pointer is captured on down, so moves and the release reach the slot
    /// even off its rect; losing the capture (<see cref="PointerCaptureOutEvent"/>) cancels the press like a
    /// <see cref="PointerCancelEvent"/>.</para>
    /// <para>The callbacks only update the recognizer and report through <c>onPressChanged</c> / <c>onTap</c> /
    /// <c>onLongPress</c>; the presenter queues them and does every VisualElement write in its <c>Update</c>. A completed
    /// long-press releases the pointer capture, so the finger's later up goes to whatever is under it (the menu's
    /// blocker, which needs a down of its own to close).</para>
    /// <para>One instance per slot index lives as long as the presenter: <see cref="Attach"/> binds it to the slot element
    /// of the current tree and <see cref="Detach"/> unbinds it, so a re-wire allocates no new handlers.</para>
    /// </remarks>
    public sealed class SlotPressInput : IDisposable
    {
        private readonly int _slotIndex;
        private readonly Action<int> _onTap;
        private readonly Action<int> _onLongPress;
        private readonly Action<int, bool> _onPressChanged;
        private readonly SlotPressRecognizer _recognizer = new SlotPressRecognizer();
        private readonly EventCallback<PointerDownEvent> _onDown;
        private readonly EventCallback<PointerMoveEvent> _onMove;
        private readonly EventCallback<PointerUpEvent> _onUp;
        private readonly EventCallback<PointerCancelEvent> _onCancel;
        private readonly EventCallback<PointerCaptureOutEvent> _onCaptureOut;
        private VisualElement _slotRoot;
        private bool _reportedPressed;

        /// <summary>Creates the input for one slot; call <see cref="Attach"/> to bind it to an element.</summary>
        /// <param name="slotIndex">0–7, passed back in the callbacks.</param>
        /// <param name="onTap">Called with <paramref name="slotIndex"/> for each tap.</param>
        /// <param name="onLongPress">Called with <paramref name="slotIndex"/> for each long-press (Story 008).</param>
        /// <param name="onPressChanged">Called when the slot goes from no press to a press and back (press scale).</param>
        /// <exception cref="ArgumentNullException">A callback is null.</exception>
        public SlotPressInput(int slotIndex, Action<int> onTap, Action<int> onLongPress, Action<int, bool> onPressChanged)
        {
            _onTap = onTap ?? throw new ArgumentNullException(nameof(onTap));
            _onLongPress = onLongPress ?? throw new ArgumentNullException(nameof(onLongPress));
            _onPressChanged = onPressChanged ?? throw new ArgumentNullException(nameof(onPressChanged));
            _slotIndex = slotIndex;
            _onDown = OnPointerDown;
            _onMove = OnPointerMove;
            _onUp = OnPointerUp;
            _onCancel = OnPointerCancel;
            _onCaptureOut = OnPointerCaptureOut;
        }

        /// <summary>The recognizer (tap and long-press).</summary>
        public SlotPressRecognizer Recognizer => _recognizer;

        /// <summary>The press clock: real time since startup in ms (events and <see cref="Tick"/>).</summary>
        public static long NowMs() => (long)(UnityEngine.Time.realtimeSinceStartupAsDouble * 1000.0);

        /// <summary>
        /// Completes every press held ≥ <see cref="SlotPressRecognizer.LONG_PRESS_MS"/> at <paramref name="nowMs"/>
        /// (<see cref="NowMs"/>): releases its capture and calls <c>onLongPress</c>. Call once per frame (presenter
        /// <c>Update</c>). Does nothing when not attached.
        /// </summary>
        public void Tick(long nowMs)
        {
            if (_slotRoot == null)
            {
                return;
            }

            while (_recognizer.TryCompleteLongPress(nowMs, out int pointerId))
            {
                Release(pointerId);
                _onLongPress(_slotIndex);
            }
        }

        /// <summary>Registers the pointer callbacks on <paramref name="slotRoot"/> (detaching from any previous element).</summary>
        /// <exception cref="ArgumentNullException"><paramref name="slotRoot"/> is null.</exception>
        public void Attach(VisualElement slotRoot)
        {
            if (slotRoot == null)
            {
                throw new ArgumentNullException(nameof(slotRoot));
            }

            Detach();
            _slotRoot = slotRoot;
            _slotRoot.RegisterCallback(_onDown);
            _slotRoot.RegisterCallback(_onMove);
            _slotRoot.RegisterCallback(_onUp);
            _slotRoot.RegisterCallback(_onCancel);
            _slotRoot.RegisterCallback(_onCaptureOut);
        }

        /// <summary>
        /// Unregisters the callbacks, releases any pointer this slot still captures and drops the presses in flight (no
        /// tap). Safe to call when not attached.
        /// </summary>
        public void Detach()
        {
            if (_slotRoot != null)
            {
                _slotRoot.UnregisterCallback(_onDown);
                _slotRoot.UnregisterCallback(_onMove);
                _slotRoot.UnregisterCallback(_onUp);
                _slotRoot.UnregisterCallback(_onCancel);
                _slotRoot.UnregisterCallback(_onCaptureOut);
                ReleaseLiveCaptures();
                _slotRoot = null;
            }

            _recognizer.Reset();
            ReportPressState();
        }

        /// <summary>
        /// Drops every press in flight without a tap or long-press and releases their pointer captures; stays attached
        /// (zone exit: a finger still held must not open the binding menu in the next zone; review 2026-12-02).
        /// </summary>
        public void CancelAllPresses()
        {
            if (_slotRoot != null)
            {
                ReleaseLiveCaptures();
            }

            _recognizer.Reset();
            ReportPressState();
        }

        /// <summary>Same as <see cref="Detach"/>.</summary>
        public void Dispose() => Detach();

        private void ReleaseLiveCaptures()
        {
            for (int i = 0; i < SlotPressRecognizer.MAX_PRESSES; i++)
            {
                if (_recognizer.TryGetActivePointer(i, out int pointerId) && _slotRoot.HasPointerCapture(pointerId))
                {
                    _slotRoot.ReleasePointer(pointerId);   // callbacks already unregistered: no re-entry
                }
            }
        }

        private void OnPointerDown(PointerDownEvent evt)
        {
            if (_recognizer.Down(evt.pointerId, NowMs(), evt.position.x, evt.position.y))
            {
                _slotRoot.CapturePointer(evt.pointerId);
                ReportPressState();
            }
        }

        private void OnPointerMove(PointerMoveEvent evt)
        {
            if (!_recognizer.IsPressing(evt.pointerId))
            {
                return;
            }

            _recognizer.Move(evt.pointerId, evt.position.x, evt.position.y);
            if (!_recognizer.IsPressing(evt.pointerId))
            {
                Release(evt.pointerId);   // moved ≥ 8 dp: no tap
            }
        }

        private void OnPointerUp(PointerUpEvent evt)
        {
            if (!_recognizer.IsPressing(evt.pointerId))
            {
                return;
            }

            SlotPressOutcome outcome = _recognizer.Release(evt.pointerId, NowMs(), evt.position.x, evt.position.y);
            Release(evt.pointerId);
            if (outcome == SlotPressOutcome.Tap)
            {
                _onTap(_slotIndex);
            }
            else if (outcome == SlotPressOutcome.LongPress)
            {
                _onLongPress(_slotIndex);   // held ≥ 500 ms but released before this frame's Tick completed it
            }
        }

        private void OnPointerCancel(PointerCancelEvent evt) => CancelPress(evt.pointerId);

        private void OnPointerCaptureOut(PointerCaptureOutEvent evt) => CancelPress(evt.pointerId);

        private void CancelPress(int pointerId)
        {
            if (!_recognizer.IsPressing(pointerId))
            {
                return;   // our own release after an up or a slop exit also raises PointerCaptureOutEvent
            }

            _recognizer.Cancel(pointerId);
            Release(pointerId);
        }

        private void Release(int pointerId)
        {
            if (_slotRoot.HasPointerCapture(pointerId))
            {
                _slotRoot.ReleasePointer(pointerId);
            }

            ReportPressState();
        }

        private void ReportPressState()
        {
            bool pressed = _recognizer.AnyPressActive;
            if (pressed != _reportedPressed)
            {
                _reportedPressed = pressed;
                _onPressChanged(_slotIndex, pressed);
            }
        }
    }
}
