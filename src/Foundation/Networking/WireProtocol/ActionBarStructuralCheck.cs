namespace IronGrind.Networking
{
    /// <summary>
    /// Result of the registry-free structural check on a decoded layout body (quick spec rule 4): which slots are
    /// malformed and whether the expanded flag byte was out of range. Registry checks (unknown ids) are server-side.
    /// Produced by <see cref="ActionBarLayoutBodyCodec.TryDecode(System.ReadOnlySpan{byte}, out ActionBarLayout, out ActionBarStructuralCheck)"/>.
    /// </summary>
    public readonly struct ActionBarStructuralCheck
    {
        /// <summary>Bit i set = slot i is structurally invalid (kind above 2, or Empty with a non-zero id).</summary>
        public readonly byte InvalidSlotMask;

        /// <summary>True when the flag byte was greater than 1.</summary>
        public readonly bool FlagInvalid;

        /// <summary>Creates a result.</summary>
        public ActionBarStructuralCheck(byte invalidSlotMask, bool flagInvalid)
        {
            InvalidSlotMask = invalidSlotMask;
            FlagInvalid = flagInvalid;
        }

        /// <summary>True when nothing failed.</summary>
        public bool IsValid => InvalidSlotMask == 0 && !FlagInvalid;

        /// <summary>True when slot <paramref name="index"/> (0-7) failed.</summary>
        public bool IsSlotInvalid(int index) =>
            index >= 0 && index < ActionBarLayout.SLOT_COUNT && (InvalidSlotMask & (1 << index)) != 0;
    }
}
