namespace IronGrind.Networking
{
    /// <summary>
    /// Server-to-owning-client push of the authoritative action bar layout. <b>Wire name: <c>ActionBarLayout</c></b>
    /// (networking-wire-protocol.md "Action Bar Messages"); the code name carries the <c>Message</c> suffix because
    /// <see cref="ActionBarLayout"/> is the value type (precedent: <see cref="EquipResultMessage"/>). 41-byte body, R-OD.
    /// </summary>
    /// <remarks>Wire shape: 10-byte <see cref="ServerMessageEnvelope"/> + 41-byte body = 51 bytes. Id 0xE1A1 confirmed free 2026-11-30.</remarks>
    public readonly struct ActionBarLayoutMessage
    {
        /// <summary>Wire <c>MessageTypeID</c>.</summary>
        public const ushort MessageTypeId = 0xE1A1;

        /// <summary>Body size: <see cref="ActionBarLayout.BODY_SIZE"/> (41).</summary>
        public const int BodySize = ActionBarLayout.BODY_SIZE;

        /// <summary>Total wire size: 10 + 41 = 51 bytes.</summary>
        public const int WireSize = ServerMessageEnvelope.WireSize + BodySize;
    }
}
