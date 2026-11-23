using System;
using IronGrind.Currency;
using IronGrind.NpcInteraction;
using UnityEngine;

namespace IronGrind.ServerLogic.ZoneInstancing
{
    /// <summary>
    /// Production <see cref="ITownHubQuery"/>: answers from the <see cref="ZoneDefinition.IsTownHub"/> flag of the zone
    /// this process hosts, read through the <see cref="ZoneDefinitionSlot"/> the scene loader fills (npc-shop.md
    /// CR-SHOP-3 step 2; enhancement-system.md CR-ENH-16). NPC Shop Story 002.
    /// </summary>
    /// <remarks>
    /// One zone per process, so the character id is not used: every character this process serves is in its zone.
    /// With no definition loaded yet the query fails closed: it logs one <c>TownHubQueryNoDefinition</c> error and
    /// returns false, so an open is answered <c>RejectedNotInTownHub</c>. Never throws. Main thread only.
    /// </remarks>
    /// <example>
    /// <code>
    /// var townHub = new ZoneDefinitionSlotTownHubQuery(slot);
    /// var tracker = new NpcInteractionSessionTracker(townHub, clock, lifetimeSeconds);
    /// </code>
    /// </example>
    public sealed class ZoneDefinitionSlotTownHubQuery : ITownHubQuery
    {
        private const string LOG_PREFIX = "[ZoneInstancing]";

        private readonly ZoneDefinitionSlot _slot;

        /// <summary>Creates the query.</summary>
        /// <param name="slot">The holder the scene loader fills.</param>
        /// <exception cref="ArgumentNullException"><paramref name="slot"/> is null.</exception>
        public ZoneDefinitionSlotTownHubQuery(ZoneDefinitionSlot slot)
        {
            _slot = slot ?? throw new ArgumentNullException(nameof(slot));
        }

        /// <summary>
        /// True iff the loaded zone definition is a town hub. False, with one error logged, when no definition is
        /// loaded yet.
        /// </summary>
        /// <param name="charId">Not used: one zone per process.</param>
        /// <returns>The loaded zone's <see cref="ZoneDefinition.IsTownHub"/>; false when none is loaded.</returns>
        public bool IsInTownHub(CharacterID charId)
        {
            ZoneDefinition definition = _slot.Current;
            if (definition == null)
            {
                Debug.LogError(LOG_PREFIX + " TownHubQueryNoDefinition: no zone definition is loaded yet; answering not in town hub");
                return false;
            }

            return definition.IsTownHub;
        }
    }
}
