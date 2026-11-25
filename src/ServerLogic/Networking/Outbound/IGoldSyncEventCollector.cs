namespace IronGrind.Networking
{
    /// <summary>
    /// Queues <see cref="GoldSyncEvent"/> sub-messages into a client's R-U batch for this tick (Currency Story 008 D2).
    /// Implemented by <see cref="RUBatchOutboundStep"/>; a narrow interface so the gold-sync sink can be tested without
    /// a send seam.
    /// </summary>
    public interface IGoldSyncEventCollector
    {
        /// <summary>
        /// Queues one <see cref="GoldSyncEvent"/> for <paramref name="clientId"/>'s next R-U batch, in call order. Never
        /// throws; a client unknown to the outbox gets nothing, and an event over the per-client bound is dropped with a
        /// warning.
        /// </summary>
        /// <param name="clientId">The owning client's connection id.</param>
        /// <param name="goldSyncEvent">The event (absolute balance, never a delta).</param>
        void EnqueueGoldSyncEvent(uint clientId, in GoldSyncEvent goldSyncEvent);
    }
}
