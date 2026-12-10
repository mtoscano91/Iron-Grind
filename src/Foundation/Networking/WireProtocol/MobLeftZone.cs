namespace IronGrind.Networking
{
    /// <summary>
    /// Server-to-all-zone-clients notice that a mob was removed from the zone (corpse-linger expiry or any other
    /// <c>RemoveMob</c>; not sent at zone teardown). <b>Wire name: <c>MobLeftZone</c></b>
    /// (networking-wire-protocol.md; quick spec <c>design/quick-specs/mob-lifecycle-messages-2026-12-10.md</c> R3):
    /// <c>{ uint entityId; }</c> - 4-byte body, S-to-ALL (this zone's clients), R-OD priority path, not cap-exempt.
    /// </summary>
    /// <remarks><see cref="MessageTypeId"/> <c>0xE1B1</c> (Entity Display Story 001, 2026-12-10).</remarks>
    public readonly struct MobLeftZone
    {
        /// <summary>Wire <c>MessageTypeID</c> - see type-level remarks.</summary>
        public const ushort MessageTypeId = 0xE1B1;

        /// <summary>Wire size of the body only: 4 bytes.</summary>
        public const int BodySize = 4;
    }
}
