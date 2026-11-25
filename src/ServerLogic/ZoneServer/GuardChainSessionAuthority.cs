using System;
using IronGrind.CharacterStats;
using IronGrind.Networking;
using IronGrind.ServerLogic.ZoneInstancing;
using UnityEngine;

namespace IronGrind.ServerLogic.ZoneServer
{
    /// <summary>
    /// Drives the RPC guard chain's ownership and <c>SessionReady</c> state from the zone's player lifecycle (NPC Shop
    /// Story 010 D6). A grant (admission, token reconnect, a rebound slot reverted to its ghost) registers the client as
    /// owner and marks it ready, and clears the ready flag of the client that owned the entity before, if different. On
    /// slot release (session end) the entity's ownership and its current client's ready flag are removed.
    /// </summary>
    /// <remarks>
    /// A disconnect alone changes nothing here: the slot is kept as a ghost (its client stays the registered owner, so a
    /// revert to the ghost restores the same state) and the dispatcher already drops requests from a removed connection.
    /// Mob releases do nothing. Main thread only; never throws; allocates nothing.
    /// </remarks>
    public sealed class GuardChainSessionAuthority : IZoneSessionAuthority, IZoneSlotReleaseListener
    {
        private const string LOG_PREFIX = "[GuardChainSessionAuthority]";

        private readonly CrossCuttingRpcGuardChain _guardChain;
        private readonly ZoneSlotPool _pool;

        /// <summary>Creates the authority.</summary>
        /// <param name="guardChain">The dispatcher's guard chain.</param>
        /// <param name="pool">The zone's slot pool (entity → current client on release).</param>
        /// <exception cref="ArgumentNullException">Either argument is null.</exception>
        public GuardChainSessionAuthority(CrossCuttingRpcGuardChain guardChain, ZoneSlotPool pool)
        {
            _guardChain = guardChain ?? throw new ArgumentNullException(nameof(guardChain));
            _pool = pool ?? throw new ArgumentNullException(nameof(pool));
        }

        /// <inheritdoc/>
        public void GrantSession(uint clientId, EntityID entityId)
        {
            try
            {
                if (_guardChain.TryGetEntityOwner(entityId, out uint previous) && previous != clientId)
                {
                    _guardChain.ClearSessionReady(previous);
                }

                _guardChain.RegisterEntityOwnership(clientId, entityId);
                _guardChain.MarkSessionReady(clientId);
            }
            catch (Exception exception)
            {
                Debug.LogError($"{LOG_PREFIX} GrantFailed: clientId={clientId} entity={entityId} - {exception.GetType().Name}: {exception.Message}");
            }
        }

        /// <inheritdoc/>
        public void BeforeRelease(EntityID id)
        {
            try
            {
                if (!_pool.TryGetPlayer(id, out ZonePlayerSlot player))
                {
                    return;
                }

                _guardChain.UnregisterEntityOwnership(id);
                _guardChain.ClearSessionReady(player.ClientId);
            }
            catch (Exception exception)
            {
                Debug.LogError($"{LOG_PREFIX} ReleaseFailed: entity={id} - {exception.GetType().Name}: {exception.Message}");
            }
        }
    }
}
