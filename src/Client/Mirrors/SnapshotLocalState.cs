using System;
using IronGrind.Networking;

namespace IronGrind.Client.Mirrors
{
    /// <summary>Walks an assembled zone snapshot for the mirrors (Client State Mirror Story 006).</summary>
    internal static class SnapshotLocalState
    {
        /// <summary>
        /// Finds the entry whose entity id is <paramref name="localEntityId"/>. Stops quietly at the first entry that fails
        /// to decode (a corrupt snapshot yields what was readable before it).
        /// </summary>
        /// <param name="snapshot">The assembled payload (exact length).</param>
        /// <param name="localEntityId">The raw local entity id; 0 never matches.</param>
        /// <param name="local">The local entry when found.</param>
        /// <returns>True when the local entry was found.</returns>
        public static bool TryFindLocal(ReadOnlySpan<byte> snapshot, uint localEntityId, out EntityState local)
        {
            local = default;
            if (localEntityId == 0u)
            {
                return false;
            }

            int offset = 0;
            while (offset < snapshot.Length)
            {
                if (!EntityStateCodec.TryReadBody(snapshot.Slice(offset), out EntityState state, out int consumed) || consumed <= 0)
                {
                    return false;
                }

                if (state.EntityId.RawValue == localEntityId)
                {
                    local = state;
                    return true;
                }

                offset += consumed;
            }

            return false;
        }

        /// <summary>The first four bytes of a body as a little-endian entity id, for bodies that start with one.</summary>
        public static bool TryReadLeadingEntityId(ReadOnlySpan<byte> body, out uint entityId)
        {
            if (body.Length < WireIdCodec.EntityIdWireSize)
            {
                entityId = 0u;
                return false;
            }

            entityId = WireIdCodec.DeserializeEntityId(body).RawValue;
            return true;
        }
    }
}
