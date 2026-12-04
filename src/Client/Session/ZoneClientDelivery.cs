using IronGrind.Networking;

namespace IronGrind.Client.Session
{
    /// <summary>Delivery class of an outbound zone message; mapped to the engine's delivery type by the transport adapter.</summary>
    public enum ZoneClientDeliveryClass
    {
        /// <summary>
        /// Mapped to <c>NetworkDelivery.Reliable</c>. UnityTransport runs <c>Reliable</c> and <c>ReliableSequenced</c> on the
        /// same reliable-sequenced pipeline (ADR-004 Amendment 1), so it is ordered in practice; the client deliberately
        /// does not mirror the server's <c>ReliableOrdered → ReliableSequenced</c> mapping.
        /// </summary>
        Reliable,

        /// <summary>Best effort, no retransmit.</summary>
        Unreliable
    }

    /// <summary>
    /// Pure choice of the delivery class for an outbound zone message (Client State Mirror Story 004). It reads the
    /// message's routing entry: a U-U channel is <see cref="ZoneClientDeliveryClass.Unreliable"/>, the Heartbeat too;
    /// everything else, including unknown ids, is <see cref="ZoneClientDeliveryClass.Reliable"/>.
    /// </summary>
    public static class ZoneClientDelivery
    {
        /// <summary>Chooses the delivery class for <paramref name="messageTypeId"/>.</summary>
        /// <param name="messageTypeId">The wire message type id.</param>
        /// <returns>The delivery class.</returns>
        public static ZoneClientDeliveryClass ForMessageType(ushort messageTypeId)
        {
            if (messageTypeId == HeartbeatMessage.MessageTypeId)
            {
                return ZoneClientDeliveryClass.Unreliable;
            }

            if (MessageRoutingRegistry.TryGetEntry(messageTypeId, out MessageRoutingEntry entry)
                && entry.Channel == NetworkChannel.Unreliable)
            {
                return ZoneClientDeliveryClass.Unreliable;
            }

            return ZoneClientDeliveryClass.Reliable;
        }
    }
}
