namespace IronGrind.CombatUI
{
    /// <summary>
    /// Tap recognition for one action slot (Combat UI Story 007b AC-1; combat-ui.md CR-CUI-11 / 16, action-bar.md
    /// Interaction Map): a press released within <see cref="TAP_MAX_MS"/> that never moved <see cref="TAP_SLOP_DP"/> or
    /// more from where it went down is a tap. Pure logic, no UnityEngine types: the <c>SlotPressInput</c> adapter feeds it
    /// pointer events.
    /// </summary>
    /// <remarks>
    /// <para>State is kept per pointer id, so two fingers on two slots (two recognizers) or two fingers on one slot are
    /// independent. At most <see cref="MAX_PRESSES"/> presses are tracked per slot; a further <see cref="Down"/> is ignored.
    /// No allocation after construction.</para>
    /// <para>Times are milliseconds on one monotonic clock (the adapter's <c>SlotPressInput.NowMs</c> for events and
    /// ticks alike); positions are dp (panel units under <c>ConstantPixelSize</c>). A move or an up at ≥ 8 dp, a
    /// <see cref="Cancel"/> or a hold of ≥ 500 ms gives no tap.</para>
    /// <para>Long-press (Story 008, CR-CUI-11): a press still within 8 dp after <see cref="LONG_PRESS_MS"/> is completed by
    /// <see cref="TryCompleteLongPress"/> (polled every frame; this is the "scheduled callback" a cancel clears), which ends
    /// the press so its later up is no tap. A release at ≥ 500 ms that no tick completed yet reports
    /// <see cref="SlotPressOutcome.LongPress"/> instead. <see cref="RingProgress"/> drives the progress ring from
    /// <see cref="LONG_PRESS_RING_START_MS"/>.</para>
    /// </remarks>
    public sealed class SlotPressRecognizer
    {
        /// <summary>A press must be released in less than this many milliseconds to be a tap (CR-CUI-11 / TR-cui-004).</summary>
        public const long TAP_MAX_MS = 500;

        /// <summary>A press held this long (ms) within <see cref="TAP_SLOP_DP"/> opens the binding menu (CR-CUI-11).</summary>
        public const long LONG_PRESS_MS = 500;

        /// <summary>The progress ring starts filling after this many ms of hold (action-bar.md Interaction Map).</summary>
        public const long LONG_PRESS_RING_START_MS = 200;

        /// <summary>A press that moves this far (dp) or farther from its down position is no tap (CR-CUI-11).</summary>
        public const float TAP_SLOP_DP = 8f;

        /// <summary>Presses tracked at once on one slot.</summary>
        public const int MAX_PRESSES = 4;

        private const float TAP_SLOP_SQUARED = TAP_SLOP_DP * TAP_SLOP_DP;

        private readonly bool[] _active = new bool[MAX_PRESSES];
        private readonly int[] _pointerIds = new int[MAX_PRESSES];
        private readonly long[] _downMs = new long[MAX_PRESSES];
        private readonly float[] _downX = new float[MAX_PRESSES];
        private readonly float[] _downY = new float[MAX_PRESSES];

        /// <summary>True while at least one press on this slot is still a tap candidate.</summary>
        public bool AnyPressActive
        {
            get
            {
                for (int i = 0; i < MAX_PRESSES; i++)
                {
                    if (_active[i]) return true;
                }

                return false;
            }
        }

        /// <summary>
        /// The pointer id held in press slot <paramref name="index"/> (0 to <see cref="MAX_PRESSES"/> − 1), if that slot
        /// holds an active press (the adapter releases these captures when it detaches).
        /// </summary>
        public bool TryGetActivePointer(int index, out int pointerId)
        {
            bool active = index >= 0 && index < MAX_PRESSES && _active[index];
            pointerId = active ? _pointerIds[index] : 0;
            return active;
        }

        /// <summary>True while the press of <paramref name="pointerId"/> is still a tap candidate.</summary>
        public bool IsPressing(int pointerId) => Find(pointerId) >= 0;

        /// <summary>
        /// Starts a press. A down for a pointer id that is already pressing restarts it.
        /// </summary>
        /// <returns>True when the press is tracked; false when <see cref="MAX_PRESSES"/> presses are already active.</returns>
        public bool Down(int pointerId, long timeMs, float x, float y)
        {
            int index = Find(pointerId);
            if (index < 0)
            {
                index = FindFree();
                if (index < 0)
                {
                    return false;
                }
            }

            _active[index] = true;
            _pointerIds[index] = pointerId;
            _downMs[index] = timeMs;
            _downX[index] = x;
            _downY[index] = y;
            return true;
        }

        /// <summary>A move of <paramref name="pointerId"/>: ≥ <see cref="TAP_SLOP_DP"/> from the down position ends the press.</summary>
        public void Move(int pointerId, float x, float y)
        {
            int index = Find(pointerId);
            if (index >= 0 && IsOutsideSlop(index, x, y))
            {
                _active[index] = false;
            }
        }

        /// <summary>
        /// The release of <paramref name="pointerId"/>. Ends the press either way.
        /// </summary>
        /// <returns>True for a tap: the press was still active, is released less than <see cref="TAP_MAX_MS"/> after its
        /// down (a time before the down counts as 0 ms) and less than <see cref="TAP_SLOP_DP"/> from its down position.</returns>
        public bool Up(int pointerId, long timeMs, float x, float y) => Release(pointerId, timeMs, x, y) == SlotPressOutcome.Tap;

        /// <summary>
        /// The release of <paramref name="pointerId"/>, telling a tap from a long-press that no
        /// <see cref="TryCompleteLongPress"/> completed yet. Ends the press either way.
        /// </summary>
        /// <returns><see cref="SlotPressOutcome.Tap"/> below <see cref="TAP_MAX_MS"/>, <see cref="SlotPressOutcome.LongPress"/>
        /// at ≥ <see cref="LONG_PRESS_MS"/> (both within <see cref="TAP_SLOP_DP"/>), otherwise
        /// <see cref="SlotPressOutcome.None"/>.</returns>
        public SlotPressOutcome Release(int pointerId, long timeMs, float x, float y)
        {
            int index = Find(pointerId);
            if (index < 0)
            {
                return SlotPressOutcome.None;
            }

            _active[index] = false;
            if (IsOutsideSlop(index, x, y))
            {
                return SlotPressOutcome.None;
            }

            long elapsed = timeMs - _downMs[index];
            if (elapsed < TAP_MAX_MS)
            {
                return SlotPressOutcome.Tap;
            }

            return elapsed >= LONG_PRESS_MS ? SlotPressOutcome.LongPress : SlotPressOutcome.None;
        }

        /// <summary>
        /// Completes the first press held ≥ <see cref="LONG_PRESS_MS"/> at <paramref name="nowMs"/> (still within
        /// <see cref="TAP_SLOP_DP"/>: a farther move already ended it) and ends it, so its later up is no tap. Call every
        /// frame; call again while it returns true to complete more than one.
        /// </summary>
        /// <param name="nowMs">Now, on the clock of the down times.</param>
        /// <param name="pointerId">The completed press's pointer id (0 when none).</param>
        /// <returns>True when a press was completed.</returns>
        public bool TryCompleteLongPress(long nowMs, out int pointerId)
        {
            for (int i = 0; i < MAX_PRESSES; i++)
            {
                if (_active[i] && nowMs - _downMs[i] >= LONG_PRESS_MS)
                {
                    _active[i] = false;
                    pointerId = _pointerIds[i];
                    return true;
                }
            }

            pointerId = 0;
            return false;
        }

        /// <summary>
        /// The progress ring fill in [0, 1] at <paramref name="nowMs"/>: the most advanced active press, 0 before
        /// <see cref="LONG_PRESS_RING_START_MS"/> and with no active press, 1 at <see cref="LONG_PRESS_MS"/>.
        /// </summary>
        public float RingProgress(long nowMs)
        {
            long longest = -1;
            for (int i = 0; i < MAX_PRESSES; i++)
            {
                if (_active[i] && nowMs - _downMs[i] > longest)
                {
                    longest = nowMs - _downMs[i];
                }
            }

            return longest < 0 ? 0f : RingProgressAt(longest);
        }

        /// <summary>Ring fill after <paramref name="heldMs"/> of hold: (held − 200) / 300, clamped to [0, 1].</summary>
        public static float RingProgressAt(long heldMs)
        {
            if (heldMs <= LONG_PRESS_RING_START_MS)
            {
                return 0f;
            }

            if (heldMs >= LONG_PRESS_MS)
            {
                return 1f;
            }

            return (float)(heldMs - LONG_PRESS_RING_START_MS) / (LONG_PRESS_MS - LONG_PRESS_RING_START_MS);
        }

        /// <summary>Ends the press of <paramref name="pointerId"/> without a tap (<c>PointerCancelEvent</c>, capture lost).</summary>
        public void Cancel(int pointerId)
        {
            int index = Find(pointerId);
            if (index >= 0)
            {
                _active[index] = false;
            }
        }

        /// <summary>Ends every press without a tap (presenter re-wire).</summary>
        public void Reset()
        {
            for (int i = 0; i < MAX_PRESSES; i++)
            {
                _active[i] = false;
            }
        }

        private bool IsOutsideSlop(int index, float x, float y)
        {
            float dx = x - _downX[index];
            float dy = y - _downY[index];
            return dx * dx + dy * dy >= TAP_SLOP_SQUARED;
        }

        private int Find(int pointerId)
        {
            for (int i = 0; i < MAX_PRESSES; i++)
            {
                if (_active[i] && _pointerIds[i] == pointerId) return i;
            }

            return -1;
        }

        private int FindFree()
        {
            for (int i = 0; i < MAX_PRESSES; i++)
            {
                if (!_active[i]) return i;
            }

            return -1;
        }
    }
}
