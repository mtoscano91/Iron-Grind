namespace IronGrind.Networking
{
    /// <summary>
    /// Client-to-server full-state replace of the sender's action bar layout (Combat UI Story 001, quick spec
    /// <c>action-bar-layout-save-2026-11-30.md</c>): 41-byte <see cref="ActionBarLayout"/> body, C to S, R-OD priority
    /// path. No dedup. This type declares no fields; <see cref="SetActionBarLayoutCodec"/> encodes and decodes it.
    /// </summary>
    /// <remarks>Wire shape: 14-byte <see cref="ClientEntityMessageEnvelope"/> + 41-byte body = 55 bytes. Id 0xE1A0 confirmed free 2026-11-30.</remarks>
    public readonly struct SetActionBarLayout
    {
        /// <summary>Wire <c>MessageTypeID</c>.</summary>
        public const ushort MessageTypeId = 0xE1A0;

        /// <summary>Body size: <see cref="ActionBarLayout.BODY_SIZE"/> (41).</summary>
        public const int BodySize = ActionBarLayout.BODY_SIZE;

        /// <summary>Total wire size: 14 + 41 = 55 bytes.</summary>
        public const int WireSize = ClientEntityMessageEnvelope.WireSize + BodySize;
    }
}
