using System;

namespace IronGrind.Networking
{
    /// <summary>Encodes/decodes <see cref="SetActionBarLayout"/>: client envelope followed by the shared 41-byte body.</summary>
    public static class SetActionBarLayoutCodec
    {
        /// <summary>Writes the whole message at offset 0; returns <see cref="SetActionBarLayout.WireSize"/> (55).</summary>
        /// <param name="destination">At least 55 bytes.</param>
        /// <param name="sequenceNumber">The outbound envelope sequence number.</param>
        /// <param name="tickNumber">The client-observed tick.</param>
        /// <param name="senderEntityId">The sending client's own EntityID.</param>
        /// <param name="layout">The layout to send.</param>
        public static int Write(Span<byte> destination, uint sequenceNumber, uint tickNumber, uint senderEntityId, in ActionBarLayout layout)
        {
            var envelope = new ClientEntityMessageEnvelope(SetActionBarLayout.MessageTypeId, sequenceNumber, tickNumber, senderEntityId);
            MessageEnvelopeCodec.Write(destination, in envelope);
            ActionBarLayoutBodyCodec.Write(destination.Slice(ClientEntityMessageEnvelope.WireSize), in layout);
            return SetActionBarLayout.WireSize;
        }

        /// <summary>Decodes a whole message; false on a short envelope, wrong type id, or a body length other than 41.</summary>
        public static bool TryRead(ReadOnlySpan<byte> source, out ClientEntityMessageEnvelope envelope,
            out ActionBarLayout layout, out ActionBarStructuralCheck check)
        {
            if (!MessageEnvelopeCodec.TryRead(source, out envelope) || envelope.MessageTypeId != SetActionBarLayout.MessageTypeId)
            {
                envelope = default;
                layout = default;
                check = default;
                return false;
            }

            return TryReadBody(source.Slice(ClientEntityMessageEnvelope.WireSize), out layout, out check);
        }

        /// <summary>Strict body-only decode used by the inbound dispatcher: exactly 41 bytes or false.</summary>
        public static bool TryReadBody(ReadOnlySpan<byte> body, out ActionBarLayout layout, out ActionBarStructuralCheck check) =>
            ActionBarLayoutBodyCodec.TryDecode(body, out layout, out check);
    }
}
