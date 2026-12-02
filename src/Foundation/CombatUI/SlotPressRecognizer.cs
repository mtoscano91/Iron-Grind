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
    /// <para>Times are milliseconds on one monotonic clock (the adapter uses the pointer event timestamp); positions are
    /// dp (panel units under <c>ConstantPixelSize</c>). A move or an up at ≥ 8 dp, a <see cref="Cancel"/> or a hold of
    /// ≥ 500 ms gives no tap. Story 008 adds the long-press on this class.</para>
    /// </remarks>
    public sealed class SlotPressRecognizer
    {
        /// <summary>A press must be released in less than this many milliseconds to be a tap (CR-CUI-11 / TR-cui-004).</summary>
        public const long TAP_MAX_MS = 500;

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
        public bool Up(int pointerId, long timeMs, float x, float y)
        {
            int index = Find(pointerId);
            if (index < 0)
            {
                return false;
            }

            _active[index] = false;
            long elapsed = timeMs - _downMs[index];
            return elapsed < TAP_MAX_MS && !IsOutsideSlop(index, x, y);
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
