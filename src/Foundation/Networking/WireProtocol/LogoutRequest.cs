using System;

namespace IronGrind.Networking
{
    /// <summary>
    /// Client-to-server logout: the client's explicit disconnect (<c>networking-session.md</c> ST-NET-1, AC-NC-26;
    /// quick spec <c>design/quick-specs/client-logout-2026-12-11.md</c>, TD-103). No body: the wire size is the
    /// 10-byte <see cref="ServerMessageEnvelope"/> alone, with no <c>SenderEntityID</c>. R-OD, connection-level
    /// (ADR-014 Decision 1): never held by the session-ready gate, matched by connection.
    /// </summary>
    /// <remarks>
    /// The server answers with no message: on a successful clean-logout save it removes the entity
    /// (<c>PlayerLeftZone(Graceful)</c> to the others) and closes the transport. On a failed save the session stays
    /// connected and the client closes the transport itself after <c>LOGOUT_CLOSE_TIMEOUT_SECONDS</c>.
    /// Like <see cref="HeartbeatMessage"/>, it has no codec: encode it with <see cref="CreateEnvelope"/> and
    /// <see cref="MessageEnvelopeCodec"/>.
    /// </remarks>
    /// <example>
    /// <code>
    /// Span&lt;byte&gt; buffer = stackalloc byte[LogoutRequest.WireSize];
    /// MessageEnvelopeCodec.Write(buffer, LogoutRequest.CreateEnvelope(sequenceNumber: 40u, serverTickNumber: 9000u));
    /// </code>
    /// </example>
    public readonly struct LogoutRequest : IEquatable<LogoutRequest>
    {
        /// <summary>Wire <c>MessageTypeID</c> (zone-entry block, after <c>SessionHandshake</c> 0xE136; assigned 2026-12-11).</summary>
        public const ushort MessageTypeId = 0xE137;

        /// <summary>Body size in bytes: none.</summary>
        public const int BodySize = 0;

        /// <summary>Total wire size: the envelope only.</summary>
        public const int WireSize = ServerMessageEnvelope.WireSize;

        /// <summary>Builds the envelope of a logout request; there is no body to attach.</summary>
        /// <param name="sequenceNumber">The connection's next outbound sequence number.</param>
        /// <param name="serverTickNumber">The last server tick the client received.</param>
        /// <returns>The envelope with <see cref="MessageTypeId"/>.</returns>
        public static ServerMessageEnvelope CreateEnvelope(uint sequenceNumber, uint serverTickNumber)
            => new ServerMessageEnvelope(MessageTypeId, sequenceNumber, serverTickNumber);

        /// <inheritdoc/>
        public bool Equals(LogoutRequest other) => true;

        /// <inheritdoc/>
        public override bool Equals(object obj) => obj is LogoutRequest;

        /// <inheritdoc/>
        public override int GetHashCode() => MessageTypeId;

        /// <summary>Equality: every value is equal (no fields).</summary>
        public static bool operator ==(LogoutRequest left, LogoutRequest right) => true;

        /// <summary>Inequality: never (no fields).</summary>
        public static bool operator !=(LogoutRequest left, LogoutRequest right) => false;

        /// <inheritdoc/>
        public override string ToString() => "LogoutRequest()";
    }
}
