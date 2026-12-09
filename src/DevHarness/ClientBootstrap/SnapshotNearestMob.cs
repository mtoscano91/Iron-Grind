using System;
using IronGrind.Networking;

namespace IronGrind.DevHarness.ClientBootstrap
{
    /// <summary>
    /// Unity-free helper for the client bootstrap harness: picks the mob nearest the local player in a zone snapshot.
    /// The pick can be stale: mobs move after zone entry and spawns and deaths are not on the wire (TD-128).
    /// Dev harness only.
    /// </summary>
    public static class SnapshotNearestMob
    {
        /// <summary>
        /// Finds the Mob entry whose snapshot position is nearest the local player's (squared distance over raw
        /// PosX/PosY/PosZ; ties go to the lowest entity id). A malformed entry stops the walk and the result is
        /// computed from what was read before it.
        /// </summary>
        /// <param name="snapshot">The reassembled payload (exact length).</param>
        /// <param name="localEntityId">The local player's raw entity id.</param>
        /// <param name="mobEntityId">The nearest mob's raw entity id when found.</param>
        /// <returns>True when both the local player and at least one mob were read.</returns>
        public static bool TryFind(ReadOnlySpan<byte> snapshot, uint localEntityId, out uint mobEntityId)
        {
            mobEntityId = 0u;
            if (localEntityId == 0u)
            {
                return false;
            }

            bool haveLocal = false;
            short lx = 0, ly = 0, lz = 0;
            bool haveMob = false;
            long bestDistance = 0;
            uint bestId = 0u;

            // Mobs are compared after the walk because the local entry may come after some mobs.
            int offset = 0;
            while (offset < snapshot.Length)
            {
                if (!EntityStateCodec.TryReadBody(snapshot.Slice(offset), out EntityState state, out int consumed) || consumed <= 0)
                {
                    break;
                }

                offset += consumed;
                if (state.EntityId.RawValue == localEntityId)
                {
                    haveLocal = true;
                    lx = state.PosX;
                    ly = state.PosY;
                    lz = state.PosZ;
                }
            }

            if (!haveLocal)
            {
                return false;
            }

            offset = 0;
            while (offset < snapshot.Length)
            {
                if (!EntityStateCodec.TryReadBody(snapshot.Slice(offset), out EntityState state, out int consumed) || consumed <= 0)
                {
                    break;
                }

                offset += consumed;
                if (state.Type != EntityType.Mob)
                {
                    continue;
                }

                long dx = state.PosX - lx;
                long dy = state.PosY - ly;
                long dz = state.PosZ - lz;
                long distance = dx * dx + dy * dy + dz * dz;
                uint id = state.EntityId.RawValue;
                if (!haveMob || distance < bestDistance || (distance == bestDistance && id < bestId))
                {
                    haveMob = true;
                    bestDistance = distance;
                    bestId = id;
                }
            }

            mobEntityId = haveMob ? bestId : 0u;
            return haveMob;
        }
    }
}
