using System;
using IronGrind.CombatUI;
using IronGrind.Client.Session;
using IronGrind.Networking;

namespace IronGrind.Client.Requests
{
    /// <summary>Client implementation of <see cref="ITargetRequestSender"/>: encodes and sends <c>SetTarget</c> (0xE040) and records the id. Main thread only.</summary>
    public sealed class ClientTargetRequestSender : ITargetRequestSender
    {
        private readonly ClientRequestChannel _channel;
        private readonly ClientTargetSelection _selection;
        private readonly byte[] _scratch = new byte[SetTarget.WireSize];

        /// <summary>Creates the sender.</summary>
        /// <param name="session">The zone session that carries the request.</param>
        /// <param name="selection">Receives the id after each successful send.</param>
        public ClientTargetRequestSender(ClientZoneSession session, ClientTargetSelection selection)
        {
            _channel = new ClientRequestChannel(session, nameof(ClientTargetRequestSender));
            _selection = selection ?? throw new ArgumentNullException(nameof(selection));
        }

        /// <summary>
        /// Sends <c>SetTarget</c>. <see cref="ClientTargetSelection.LastSentTargetId"/> is updated only when the send succeeded;
        /// while the session is not Entered nothing is sent (one warning per entry).
        /// </summary>
        /// <param name="targetEntityId">The target entity id; 0 clears.</param>
        public void SendSetTarget(uint targetEntityId)
        {
            SetTargetCodec.Write(_scratch, 0u, 0u, 0u, targetEntityId);
            if (_channel.Send(SetTarget.MessageTypeId, new ReadOnlySpan<byte>(_scratch, ClientEntityMessageEnvelope.WireSize, SetTarget.BodySize)))
            {
                _selection.RecordSent(targetEntityId);
            }
        }
    }
}
