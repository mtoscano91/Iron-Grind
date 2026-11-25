using IronGrind.CharacterStats;

namespace IronGrind.ServerLogic.ZoneInstancing
{
    /// <summary>
    /// Opens a client's request authority over its player entity (ADR-004 Decision 4's <c>clientId ↔ EntityID</c> mapping,
    /// Cross-Cutting Constraints 1 and 2). <see cref="ZoneEntryCompletion"/> calls it right after <c>SessionReady</c> and the
    /// cooldown snapshot (CR-ZI-8 step 7) on admission and on token reconnect; <see cref="ZoneEntryReclamation"/> calls it
    /// for the ghost's connection when a rebound slot is reverted to the ghost. NPC Shop Story 010 finding: before this
    /// hook nothing in production registered ownership, so every entity RPC from a really admitted player was dropped.
    /// </summary>
    /// <remarks>Main thread only. Implementations must not throw.</remarks>
    public interface IZoneSessionAuthority
    {
        /// <summary>
        /// Makes <paramref name="clientId"/> the owner of <paramref name="entityId"/> and marks it session-ready. A different
        /// client that owned the entity before loses its session-ready flag (the connection it replaced).
        /// </summary>
        /// <param name="clientId">The client that now controls the entity.</param>
        /// <param name="entityId">The player's entity.</param>
        void GrantSession(uint clientId, EntityID entityId);
    }
}
