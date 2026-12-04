namespace IronGrind.Networking
{
    /// <summary>
    /// The batch-header <c>MessageTypeID</c>s (CR-NET-7.7), declared once so the server writers and the client
    /// dispatcher read the same values (ADR-012, Client State Mirror Story 001). Every id in
    /// <see cref="RANGE_MIN"/>–<see cref="RANGE_MAX"/> is a batch: a 12-byte <see cref="BatchHeaderCodec"/> header
    /// followed by sub-messages framed by <see cref="BatchSubMessageFraming"/>.
    /// </summary>
    /// <example>
    /// <code>
    /// if (BatchMessageTypeIds.IsBatch(envelope.MessageTypeId)) { /* unpack sub-messages */ }
    /// </code>
    /// </example>
    public static class BatchMessageTypeIds
    {
        /// <summary>Per-tick R-U batch packet (Path 2a); written by <c>RUBatchWriter</c>.</summary>
        public const ushort TICK_BATCH_RU = 0x0101;

        /// <summary>Per-tick Position U-U packet (Path 2b-ii); written by <c>PositionPacketWriter</c>.</summary>
        public const ushort TICK_BATCH_UU = 0x0102;

        /// <summary>Per-tick CycleBroadcast U-U packet (Path 2b-i); written by <c>CycleBroadcastPacketWriter</c>.</summary>
        public const ushort TICK_BATCH_UU_CYCLE = 0x0103;

        /// <summary>First id of the batch-header range (CR-NET-7.7).</summary>
        public const ushort RANGE_MIN = 0x0100;

        /// <summary>Last id of the batch-header range (CR-NET-7.7).</summary>
        public const ushort RANGE_MAX = 0x01FF;

        /// <summary>True when <paramref name="messageTypeId"/> is in the batch-header range.</summary>
        /// <param name="messageTypeId">An envelope's message type id.</param>
        /// <returns>True for 0x0100–0x01FF.</returns>
        public static bool IsBatch(ushort messageTypeId) => messageTypeId >= RANGE_MIN && messageTypeId <= RANGE_MAX;
    }
}
