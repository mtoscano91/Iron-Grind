using IronGrind.CharacterStats;
using IronGrind.CombatUI;
using IronGrind.Client.Session;
using IronGrind.Networking;

namespace IronGrind.Client.Requests
{
    /// <summary>Client implementation of <see cref="IUseItemRequestSender"/>: encodes and sends <c>UseItemRequest</c> (0xE18E, quantity 1). Main thread only.</summary>
    public sealed class ClientUseItemRequestSender : IUseItemRequestSender
    {
        private const byte QUANTITY = 1;
        private readonly ClientRequestChannel _channel;
        private readonly byte[] _body = new byte[UseItemRequest.BodySize];

        /// <summary>Creates the sender.</summary>
        /// <param name="session">The zone session that carries the request.</param>
        public ClientUseItemRequestSender(ClientZoneSession session)
        {
            _channel = new ClientRequestChannel(session, nameof(ClientUseItemRequestSender));
        }

        /// <summary>Sends a use request for one <paramref name="itemId"/>. Nothing is sent (one warning per entry) while the session is not Entered.</summary>
        /// <param name="requestId">Per-zone-session request id.</param>
        /// <param name="itemId">The item to use.</param>
        public void SendUseItemRequest(uint requestId, ItemID itemId)
        {
            new UseItemRequest(requestId, itemId.RawValue, QUANTITY).Write(_body);
            _channel.Send(UseItemRequest.MessageTypeId, _body);
        }
    }
}
