using System;
using IronGrind.CharacterStats;
using IronGrind.ServerLogic.ZoneInstancing;
using UnityEngine;

namespace IronGrind.ServerLogic.ActionBar
{
    /// <summary>
    /// Drops a character's <c>SetActionBarLayout</c> rate-limit window when its zone slot is released (logout, TTL expiry;
    /// Combat UI Story 003). A Ghost or a reconnect does not release the slot, so the window carries across a reconnect.
    /// The layout itself is dropped by Character Persistence at session release (Story 002).
    /// </summary>
    /// <remarks>An entity with no player slot (unknown, or a mob) is ignored. Tick thread only; never throws.</remarks>
    public sealed class ActionBarSessionListener : IZoneSlotReleaseListener
    {
        private const string LOG_PREFIX = "[ActionBarSessionListener]";

        private readonly ActionBarLayoutRateLimiter _limiter;
        private readonly ZoneSlotPool _pool;

        /// <summary>Creates the listener.</summary>
        /// <param name="limiter">The rate limiter whose windows are dropped.</param>
        /// <param name="pool">The zone's slot pool (entity to character).</param>
        /// <exception cref="ArgumentNullException">Either argument is null.</exception>
        public ActionBarSessionListener(ActionBarLayoutRateLimiter limiter, ZoneSlotPool pool)
        {
            _limiter = limiter ?? throw new ArgumentNullException(nameof(limiter));
            _pool = pool ?? throw new ArgumentNullException(nameof(pool));
        }

        /// <inheritdoc/>
        public void BeforeRelease(EntityID id)
        {
            try
            {
                if (_pool.TryGetPlayer(id, out ZonePlayerSlot player))
                {
                    _limiter.Release(player.Character);
                }
            }
            catch (Exception exception)
            {
                Debug.LogError($"{LOG_PREFIX} ReleaseFailed: entity={id} - {exception.GetType().Name}: {exception.Message}");
            }
        }
    }
}
