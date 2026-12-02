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
    /// <para>Clock: the event's <c>timestamp</c> (ms). Positions: <c>evt.position</c> in panel units, which are dp on the
    /// <c>ConstantPixelSize</c> Combat UI panel. The pointer is captured on down, so moves and the release reach the slot
    /// even off its rect; losing the capture (<see cref="PointerCaptureOutEvent"/>) cancels the press like a
    /// <see cref="PointerCancelEvent"/>.</para>
    /// <para>The callbacks only update the recognizer and report through <c>onPressChanged</c> / <c>onTap</c>; the
    /// presenter queues them and does every VisualElement write in its <c>Update</c>.</para>
    /// <para>One instance per slot index lives as long as the presenter: <see cref="Attach"/> binds it to the slot element
    /// of the current tree and <see cref="Detach"/> unbinds it, so a re-wire allocates no new handlers.</para>
    /// </remarks>
    public sealed class SlotPressInput : IDisposable
    {
        private readonly int _slotIndex;
        private readonly Action<int> _onTap;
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
        /// <param name="onPressChanged">Called when the slot goes from no press to a press and back (press scale).</param>
        /// <exception cref="ArgumentNullException">A callback is null.</exception>
        public SlotPressInput(int slotIndex, Action<int> onTap, Action<int, bool> onPressChanged)
        {
            _onTap = onTap ?? throw new ArgumentNullException(nameof(onTap));
            _onPressChanged = onPressChanged ?? throw new ArgumentNullException(nameof(onPressChanged));
            _slotIndex = slotIndex;
            _onDown = OnPointerDown;
            _onMove = OnPointerMove;
            _onUp = OnPointerUp;
            _onCancel = OnPointerCancel;
            _onCaptureOut = OnPointerCaptureOut;
        }

        /// <summary>The recognizer (Story 008 adds the long-press to it).</summary>
        public SlotPressRecognizer Recognizer => _recognizer;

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
            if (_recognizer.Down(evt.pointerId, evt.timestamp, evt.position.x, evt.position.y))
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

            bool tap = _recognizer.Up(evt.pointerId, evt.timestamp, evt.position.x, evt.position.y);
            Release(evt.pointerId);
            if (tap)
            {
                _onTap(_slotIndex);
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
