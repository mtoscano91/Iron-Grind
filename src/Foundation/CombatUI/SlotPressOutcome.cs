namespace IronGrind.CombatUI
{
    /// <summary>What a released press on an action slot was (<see cref="SlotPressRecognizer.Release"/>; Combat UI Story 008).</summary>
    public enum SlotPressOutcome : byte
    {
        /// <summary>No tap and no long-press: moved ≥ 8 dp, cancelled, or not a tracked press.</summary>
        None = 0,

        /// <summary>Released within <see cref="SlotPressRecognizer.TAP_MAX_MS"/> and 8 dp: a tap (CR-CUI-16 pipeline).</summary>
        Tap = 1,

        /// <summary>
        /// Held ≥ <see cref="SlotPressRecognizer.LONG_PRESS_MS"/> within 8 dp and released before a tick completed it: the
        /// binding menu opens (CR-CUI-11).
        /// </summary>
        LongPress = 2,
    }
}
