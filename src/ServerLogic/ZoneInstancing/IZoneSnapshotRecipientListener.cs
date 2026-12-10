namespace IronGrind.ServerLogic.ZoneInstancing
{
    /// <summary>
    /// Told when a client's zone state snapshot has been enqueued (Entity Display Story 003). Called by
    /// <see cref="ZoneSnapshotBuilder.SendSnapshot"/> right after the client's last fragment, for a first entry, a
    /// token-path reconnect and a snapshot re-request alike. Tick thread only; must not throw.
    /// </summary>
    /// <example>
    /// <code>
    /// builder.SetRecipientListener(gatedSink);   // gatedSink starts sending mob lifecycle messages to the client
    /// </code>
    /// </example>
    public interface IZoneSnapshotRecipientListener
    {
        /// <summary>The client's snapshot fragments are all in its outbox queue.</summary>
        /// <param name="clientId">The connection that received the snapshot.</param>
        void OnSnapshotSent(uint clientId);
    }
}
