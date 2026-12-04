using System;
using IronGrind.CombatUI;
using IronGrind.Client.Session;
using IronGrind.Networking;

namespace IronGrind.Client.Requests
{
    /// <summary>Client implementation of <see cref="IActionBarLayoutSender"/>: encodes and sends <c>SetActionBarLayout</c> (0xE1A0). Main thread only.</summary>
    public sealed class ClientActionBarLayoutSender : IActionBarLayoutSender
    {
        private readonly ClientRequestChannel _channel;
        private readonly byte[] _scratch = new byte[SetActionBarLayout.WireSize];

        /// <summary>Creates the sender.</summary>
        /// <param name="session">The zone session that carries the request.</param>
        public ClientActionBarLayoutSender(ClientZoneSession session)
        {
            _channel = new ClientRequestChannel(session, nameof(ClientActionBarLayoutSender));
        }

        /// <summary>Sends <paramref name="layout"/>. Nothing is sent (one warning per entry) while the session is not Entered.</summary>
        /// <param name="layout">The layout to send.</param>
        public void SendLayout(in ActionBarLayout layout)
        {
            // The codec writes envelope plus body; only the body is passed on, the session writes the real envelope.
            SetActionBarLayoutCodec.Write(_scratch, 0u, 0u, 0u, in layout);
            _channel.Send(SetActionBarLayout.MessageTypeId, new ReadOnlySpan<byte>(_scratch, ClientEntityMessageEnvelope.WireSize, SetActionBarLayout.BodySize));
        }
    }
}
