using System;

namespace IronGrind.Networking
{
    /// <summary>Encodes/decodes <see cref="ActionBarLayoutMessage"/>: server envelope followed by the shared 41-byte body.</summary>
    public static class ActionBarLayoutMessageCodec
    {
        /// <summary>Writes the whole message at offset 0; returns <see cref="ActionBarLayoutMessage.WireSize"/> (51).</summary>
        /// <param name="destination">At least 51 bytes.</param>
        /// <param name="sequenceNumber">The outbound envelope sequence number.</param>
        /// <param name="serverTickNumber">The server tick.</param>
        /// <param name="layout">The authoritative layout.</param>
        public static int Write(Span<byte> destination, uint sequenceNumber, uint serverTickNumber, in ActionBarLayout layout)
        {
            var envelope = new ServerMessageEnvelope(ActionBarLayoutMessage.MessageTypeId, sequenceNumber, serverTickNumber);
            MessageEnvelopeCodec.Write(destination, in envelope);
            ActionBarLayoutBodyCodec.Write(destination.Slice(ServerMessageEnvelope.WireSize), in layout);
            return ActionBarLayoutMessage.WireSize;
        }

        /// <summary>Decodes a whole message; false on a short envelope, wrong type id, or a body length other than 41.</summary>
        public static bool TryRead(ReadOnlySpan<byte> source, out ServerMessageEnvelope envelope,
            out ActionBarLayout layout, out ActionBarStructuralCheck check)
        {
            if (!MessageEnvelopeCodec.TryRead(source, out envelope) || envelope.MessageTypeId != ActionBarLayoutMessage.MessageTypeId)
            {
                envelope = default;
                layout = default;
                check = default;
                return false;
            }

            return TryReadBody(source.Slice(ServerMessageEnvelope.WireSize), out layout, out check);
        }

        /// <summary>Strict body-only decode: exactly 41 bytes or false.</summary>
        public static bool TryReadBody(ReadOnlySpan<byte> body, out ActionBarLayout layout, out ActionBarStructuralCheck check) =>
            ActionBarLayoutBodyCodec.TryDecode(body, out layout, out check);
    }
}
