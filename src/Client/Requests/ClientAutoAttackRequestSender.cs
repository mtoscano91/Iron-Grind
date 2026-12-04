using System;
using IronGrind.CombatUI;
using IronGrind.Client.Session;
using IronGrind.Networking;

namespace IronGrind.Client.Requests
{
    /// <summary>Client implementation of <see cref="IAutoAttackRequestSender"/>: encodes and sends <c>SetAutoAttack</c> (0xE050). Main thread only.</summary>
    public sealed class ClientAutoAttackRequestSender : IAutoAttackRequestSender
    {
        private readonly ClientRequestChannel _channel;
        private readonly byte[] _scratch = new byte[SetAutoAttack.WireSize];

        /// <summary>Creates the sender.</summary>
        /// <param name="session">The zone session that carries the request.</param>
        public ClientAutoAttackRequestSender(ClientZoneSession session)
        {
            _channel = new ClientRequestChannel(session, nameof(ClientAutoAttackRequestSender));
        }

        /// <summary>Sends the toggle's new value. Nothing is sent (one warning per entry) while the session is not Entered.</summary>
        /// <param name="enabled">The new auto-attack flag.</param>
        public void SendSetAutoAttack(bool enabled)
        {
            // The codec writes envelope plus body; only the body is passed on, the session writes the real envelope.
            SetAutoAttackCodec.Write(_scratch, 0u, 0u, 0u, enabled);
            _channel.Send(SetAutoAttack.MessageTypeId, new ReadOnlySpan<byte>(_scratch, ClientEntityMessageEnvelope.WireSize, SetAutoAttack.BodySize));
        }
    }
}
