using System;

namespace IronGrind.Networking
{
    /// <summary>
    /// R-U batch sub-message carrying the owning player's own current/max HP and MP (Client State Mirror Story 002,
    /// TR-cui-010). Carried in the R-U batch's <see cref="RUBatchCategory.SelfResourceUpdate"/> category via
    /// <c>PendingSubMessage</c>. Sent to the owning client only, never to other players (no entity id on the wire).
    /// </summary>
    /// <remarks>
    /// Absolute values: a dropped message is corrected by the next change or, at the latest, by the next refresh. The server sends one in the tick any of
    /// the four values changes for the player, once after the client's <c>ZoneEntryAck</c>, and every refresh interval while nothing changes. Encoded/decoded via
    /// <see cref="BatchSubMessageCodec.WriteSelfResourceUpdate"/> / <see cref="BatchSubMessageCodec.TryReadSelfResourceUpdate"/>.
    /// </remarks>
    /// <example>
    /// <code>
    /// var update = new SelfResourceUpdate(currentHP: 500, maxHP: 500, currentMP: 40, maxMP: 100);
    /// Span&lt;byte&gt; buffer = stackalloc byte[SelfResourceUpdate.BatchSize];
    /// int written = BatchSubMessageCodec.WriteSelfResourceUpdate(buffer, in update);
    /// </code>
    /// </example>
    public readonly struct SelfResourceUpdate : IEquatable<SelfResourceUpdate>
    {
        /// <summary>Wire size of the body only (excludes the 4-byte sub-message header): 4+4+4+4 = 16 bytes.</summary>
        public const int BodySize = 16;

        /// <summary>Total wire size as an R-U batch sub-message: header + <see cref="BodySize"/> = 20 bytes.</summary>
        public const int BatchSize = BatchSubMessageFraming.SubMessageHeaderSize + BodySize;

        /// <summary>Wire <c>MessageTypeID</c> for <see cref="SelfResourceUpdate"/> (next free in the 0x0301-0x030A combat/HP cluster).</summary>
        public const ushort MessageTypeId = 0x030B;

        /// <summary>The player's current HP (the server sends it floored and clamped to 0..int.MaxValue).</summary>
        public readonly int CurrentHP;

        /// <summary>The player's max HP.</summary>
        public readonly int MaxHP;

        /// <summary>The player's current MP (the server sends it floored and clamped to 0..int.MaxValue).</summary>
        public readonly int CurrentMP;

        /// <summary>The player's max MP.</summary>
        public readonly int MaxMP;

        /// <summary>Initializes a new <see cref="SelfResourceUpdate"/>.</summary>
        public SelfResourceUpdate(int currentHP, int maxHP, int currentMP, int maxMP)
        {
            CurrentHP = currentHP;
            MaxHP = maxHP;
            CurrentMP = currentMP;
            MaxMP = maxMP;
        }

        /// <inheritdoc/>
        public bool Equals(SelfResourceUpdate other)
            => CurrentHP == other.CurrentHP && MaxHP == other.MaxHP && CurrentMP == other.CurrentMP && MaxMP == other.MaxMP;

        /// <inheritdoc/>
        public override bool Equals(object obj) => obj is SelfResourceUpdate other && Equals(other);

        /// <inheritdoc/>
        public override int GetHashCode()
        {
            int h = CurrentHP.GetHashCode();
            h = (h * 397) ^ MaxHP.GetHashCode();
            h = (h * 397) ^ CurrentMP.GetHashCode();
            h = (h * 397) ^ MaxMP.GetHashCode();
            return h;
        }

        /// <summary>Returns true if both updates have identical field values.</summary>
        public static bool operator ==(SelfResourceUpdate left, SelfResourceUpdate right) => left.Equals(right);

        /// <summary>Returns true if the updates differ in any field.</summary>
        public static bool operator !=(SelfResourceUpdate left, SelfResourceUpdate right) => !left.Equals(right);

        /// <inheritdoc/>
        public override string ToString()
            => $"SelfResourceUpdate(CurrentHP={CurrentHP}, MaxHP={MaxHP}, CurrentMP={CurrentMP}, MaxMP={MaxMP})";
    }
}
