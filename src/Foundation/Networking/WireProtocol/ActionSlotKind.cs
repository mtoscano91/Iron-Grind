namespace IronGrind.Networking
{
    /// <summary>
    /// What an action bar slot holds (Combat UI Story 001, quick spec action-bar-layout-save rule 1). One byte on the wire.
    /// </summary>
    /// <remarks>
    /// Decoding keeps the raw byte, so a value above <see cref="Potion"/> can appear in a decoded
    /// <see cref="ActionSlot"/>; <see cref="ActionBarLayoutBodyCodec"/> reports those slots in its structural check.
    /// </remarks>
    public enum ActionSlotKind : byte
    {
        /// <summary>No assignment. The id must be 0.</summary>
        Empty = 0,

        /// <summary>A skill; the id is a skill id.</summary>
        Skill = 1,

        /// <summary>A potion; the id is an item id.</summary>
        Potion = 2,
    }
}
