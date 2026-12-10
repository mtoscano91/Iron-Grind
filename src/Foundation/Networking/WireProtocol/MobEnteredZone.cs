namespace IronGrind.Networking
{
    /// <summary>
    /// Server-to-all-zone-clients notice that a mob spawned after the zone became Active. <b>Wire name:
    /// <c>MobEnteredZone</c></b> (networking-wire-protocol.md after <c>PlayerLeftZone</c>; quick spec
    /// <c>design/quick-specs/mob-lifecycle-messages-2026-12-10.md</c> R1):
    /// <c>{ uint entityId; ushort mobTypeId; short posX, posY, posZ; short facingAngle; int currentHP; int maxHP; }</c>
    /// (position as <c>WireFixedPointCodec</c> x100, facing in tenths of a degree 0-3599) - 22-byte body,
    /// S-to-ALL (this zone's clients), R-OD priority path, not cap-exempt.
    /// </summary>
    /// <remarks>
    /// <see cref="MessageTypeId"/> <c>0xE1B0</c>; 0xE1B0-0xE1BF is reserved for mob lifecycle messages
    /// (Entity Display Story 001, 2026-12-10). The client creates the mob, or overwrites it if the id is already known.
    /// </remarks>
    public readonly struct MobEnteredZone
    {
        /// <summary>Wire <c>MessageTypeID</c> - see type-level remarks.</summary>
        public const ushort MessageTypeId = 0xE1B0;

        /// <summary>Wire size of the body only: 4 + 2 + 6 + 2 + 4 + 4 = 22 bytes.</summary>
        public const int BodySize = 22;

        /// <summary>Largest valid <c>facingAngle</c> (tenths of a degree, 359.9 degrees).</summary>
        public const short MaxFacingAngle = 3599;
    }
}
