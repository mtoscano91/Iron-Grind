using System.Collections.Generic;
using IronGrind.Client.Entities;

namespace IronGrind.DevHarness.ClientBootstrap
{
    /// <summary>
    /// Entity Display Story 010: picks the nearest living mob from the client entity registry, so the harness can target
    /// mobs that spawned after entry (the entry snapshot copy in <see cref="SnapshotNearestMob"/> does not see them).
    /// Distance is measured on the XZ plane from the local player's registry position.
    /// </summary>
    public static class RegistryNearestMob
    {
        /// <summary>Finds the nearest living mob.</summary>
        /// <param name="registry">The client entity registry.</param>
        /// <param name="localEntityId">The local player's id; when unknown to the registry, the origin is used.</param>
        /// <param name="scratch">A caller-owned list, filled with the registry's ids (cleared by <see cref="IClientEntityRegistry.CopyIds"/>).</param>
        /// <param name="mobId">The nearest living mob's id, or 0.</param>
        /// <returns>True when a living mob was found.</returns>
        public static bool TryFind(IClientEntityRegistry registry, uint localEntityId, List<uint> scratch, out uint mobId)
        {
            mobId = 0u;
            if (registry == null || scratch == null)
            {
                return false;
            }

            float originX = 0f;
            float originZ = 0f;
            if (localEntityId != 0u && registry.TryGet(localEntityId, out ClientEntity local))
            {
                originX = local.Position.x;
                originZ = local.Position.z;
            }

            registry.CopyIds(scratch);
            float best = float.MaxValue;
            for (int i = 0; i < scratch.Count; i++)
            {
                if (!registry.TryGet(scratch[i], out ClientEntity e) || e.Kind != ClientEntityKind.Mob || e.IsDead)
                {
                    continue;
                }

                float dx = e.Position.x - originX;
                float dz = e.Position.z - originZ;
                float d = dx * dx + dz * dz;
                // Ties go to the lower id, so the pick does not depend on the registry's iteration order.
                if (d < best || (d == best && e.EntityId < mobId))
                {
                    best = d;
                    mobId = e.EntityId;
                }
            }

            return mobId != 0u;
        }
    }
}
