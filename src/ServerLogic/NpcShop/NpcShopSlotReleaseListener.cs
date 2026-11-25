using System;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.NpcInteraction;
using IronGrind.ServerLogic.ZoneInstancing;
using UnityEngine;

namespace IronGrind.ServerLogic.NpcShop
{
    /// <summary>
    /// Ends a player's NPC and shop state when the player's slot is released (NPC Shop Story 009 D6; CR-SHOP-4,
    /// CR-ENH-17). A player slot is released at session end — logout, ghost expiry, transfer out of the zone or zone
    /// close — and not at disconnect, so this one hook covers both the "zone transition" and the "session ended" close
    /// triggers (the tracker clears the session the same way for both).
    /// </summary>
    /// <remarks>
    /// Calls, in order and each in its own try/catch (a release listener must not throw): the tracker's, the request
    /// cache's and the shop service's <c>NotifySessionEnded</c>. A purchase in flight is not affected (Story 005: its
    /// completion still runs). Mob releases and unknown EntityIDs do nothing. Main thread only; allocates nothing.
    /// </remarks>
    public sealed class NpcShopSlotReleaseListener : IZoneSlotReleaseListener
    {
        private const string LOG_PREFIX = "[NpcShopSlotReleaseListener]";

        private readonly ZoneSlotPool _pool;
        private readonly Action<CharacterID> _endTrackerSession;
        private readonly Action<CharacterID> _endCacheSession;
        private readonly Action<CharacterID> _endServiceSession;

        /// <summary>Creates the listener.</summary>
        /// <param name="pool">The zone's slot pool (EntityID → CharacterID; its lookups still work during the call).</param>
        /// <param name="tracker">The zone's one NPC session tracker.</param>
        /// <param name="cache">The shop request cache.</param>
        /// <param name="service">The shop service.</param>
        /// <exception cref="ArgumentNullException">Any argument is null.</exception>
        public NpcShopSlotReleaseListener(ZoneSlotPool pool, NpcInteractionSessionTracker tracker, ShopRequestCache cache,
            NpcShopService service)
            : this(pool,
                (tracker ?? throw new ArgumentNullException(nameof(tracker))).NotifySessionEnded,
                (cache ?? throw new ArgumentNullException(nameof(cache))).NotifySessionEnded,
                (service ?? throw new ArgumentNullException(nameof(service))).NotifySessionEnded)
        {
        }

        /// <summary>Test seam: the three session-end calls as callbacks, so a test can make one throw.</summary>
        /// <param name="pool">The zone's slot pool.</param>
        /// <param name="endTrackerSession">The tracker's session end.</param>
        /// <param name="endCacheSession">The request cache's session end.</param>
        /// <param name="endServiceSession">The shop service's session end.</param>
        /// <exception cref="ArgumentNullException">Any argument is null.</exception>
        internal NpcShopSlotReleaseListener(ZoneSlotPool pool, Action<CharacterID> endTrackerSession,
            Action<CharacterID> endCacheSession, Action<CharacterID> endServiceSession)
        {
            _pool = pool ?? throw new ArgumentNullException(nameof(pool));
            _endTrackerSession = endTrackerSession ?? throw new ArgumentNullException(nameof(endTrackerSession));
            _endCacheSession = endCacheSession ?? throw new ArgumentNullException(nameof(endCacheSession));
            _endServiceSession = endServiceSession ?? throw new ArgumentNullException(nameof(endServiceSession));
        }

        /// <inheritdoc/>
        public void BeforeRelease(EntityID id)
        {
            if (!_pool.TryGetPlayer(id, out ZonePlayerSlot player))
            {
                return;
            }

            CharacterID charId = player.Character;
            End(_endTrackerSession, charId, "tracker");
            End(_endCacheSession, charId, "cache");
            End(_endServiceSession, charId, "service");
        }

        private static void End(Action<CharacterID> end, CharacterID charId, string target)
        {
            try
            {
                end(charId);
            }
            catch (Exception exception)
            {
                Debug.LogError($"{LOG_PREFIX} {target} NotifySessionEnded failed for {charId}: {exception}");
            }
        }
    }
}
