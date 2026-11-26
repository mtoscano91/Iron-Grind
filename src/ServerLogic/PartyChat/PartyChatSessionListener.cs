using System;
using IronGrind.CharacterStats;
using IronGrind.ServerLogic.ZoneInstancing;
using UnityEngine;

namespace IronGrind.ServerLogic.PartyChat
{
    /// <summary>
    /// Drops a character's party chat throttle state when the character's zone slot is released (logout, TTL expiry;
    /// party-chat.md CR-PC-4; Party Chat Story 006 AC-3). There is no session-grant hook: a Ghost or a reconnect does
    /// not release the slot, so the throttle window deliberately carries across a reconnect.
    /// </summary>
    /// <remarks>
    /// The throttle is keyed by character, the hook passes an <see cref="EntityID"/>, so the pool maps one to the
    /// other; an entity with no player slot (unknown, or a mob) is ignored. Main thread only; never throws.
    /// </remarks>
    public sealed class PartyChatSessionListener : IZoneSlotReleaseListener
    {
        private const string LOG_PREFIX = "[PartyChatSessionListener]";

        private readonly IPartyChatSessionState _state;
        private readonly ZoneSlotPool _pool;

        /// <summary>Creates the listener.</summary>
        /// <param name="state">The per-character chat state (the <see cref="PartyChatThrottle"/>) to drop.</param>
        /// <param name="pool">The zone's slot pool (entity to character).</param>
        /// <exception cref="ArgumentNullException">Either argument is null.</exception>
        public PartyChatSessionListener(IPartyChatSessionState state, ZoneSlotPool pool)
        {
            _state = state ?? throw new ArgumentNullException(nameof(state));
            _pool = pool ?? throw new ArgumentNullException(nameof(pool));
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

                _state.Release(player.Character);
            }
            catch (Exception exception)
            {
                Debug.LogError($"{LOG_PREFIX} ReleaseFailed: entity={id} - {exception.GetType().Name}: {exception.Message}");
            }
        }
    }
}
