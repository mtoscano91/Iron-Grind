using System;
using IronGrind.CharacterStats;
using IronGrind.ServerLogic.ZoneInstancing;
using UnityEngine;

namespace IronGrind.ServerLogic.ConsumableUse
{
    /// <summary>
    /// Ties the Consumable Use per-character state to the zone's player lifecycle (consumable-use-system.md Rule 5.13,
    /// EC-9; epic D3; Consumable Use Story 005). <see cref="GrantSession"/> fires on admission, token reconnect and the
    /// revert of a rebound slot to its ghost, always right after <c>SessionReady</c>; the client sends requests only
    /// after it receives <c>SessionReady</c>, so the reset (both cooldowns to 0, dedup entries cleared) precedes any
    /// <c>UseItemRequest</c> of the new connection. <see cref="BeforeRelease"/> (logout, TTL expiry) drops the
    /// character's state.
    /// </summary>
    /// <remarks>
    /// Registration (CompositeZoneSessionAuthority and the release-listener list) is Story 006. The consumable state is
    /// keyed by <see cref="CharacterID"/>, the hooks pass an <see cref="EntityID"/>, so the pool maps one to the other;
    /// an entity with no player slot (unknown, or a mob) is ignored. Main thread only; never throws; allocates nothing on the normal path (only the error log builds a string).
    /// </remarks>
    public sealed class ConsumableSessionListener : IZoneSessionAuthority, IZoneSlotReleaseListener
    {
        private const string LOG_PREFIX = "[ConsumableSessionListener]";

        private readonly IConsumableSessionState _state;
        private readonly ZoneSlotPool _pool;

        /// <summary>Creates the listener.</summary>
        /// <param name="state">The per-character consumable state (the <see cref="ConsumableUseService"/>) to reset / drop.</param>
        /// <param name="pool">The zone's slot pool (entity to character).</param>
        /// <exception cref="ArgumentNullException">Either argument is null.</exception>
        public ConsumableSessionListener(IConsumableSessionState state, ZoneSlotPool pool)
        {
            _state = state ?? throw new ArgumentNullException(nameof(state));
            _pool = pool ?? throw new ArgumentNullException(nameof(pool));
        }

        /// <inheritdoc/>
        public void GrantSession(uint clientId, EntityID entityId)
        {
            try
            {
                if (!_pool.TryGetPlayer(entityId, out ZonePlayerSlot player))
                {
                    return;
                }

                _state.NotifySessionStarted(player.Character);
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

                _state.NotifySessionEnded(player.Character);
            }
            catch (Exception exception)
            {
                Debug.LogError($"{LOG_PREFIX} ReleaseFailed: entity={id} - {exception.GetType().Name}: {exception.Message}");
            }
        }
    }
}
