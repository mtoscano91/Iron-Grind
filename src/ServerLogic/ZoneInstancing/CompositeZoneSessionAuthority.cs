using System;
using IronGrind.CharacterStats;
using UnityEngine;

namespace IronGrind.ServerLogic.ZoneInstancing
{
    /// <summary>
    /// Fans one <see cref="IZoneSessionAuthority.GrantSession"/> out to several authorities in a fixed order
    /// (Consumable Use Story 006; admission and reclamation each take a single authority). The guard-chain authority
    /// goes first, so the connection is session-ready before any later member runs.
    /// </summary>
    /// <remarks>Members are expected not to throw (the production members catch and log their own faults); the
    /// per-member catch is only a safety net: an exception from one member is logged as one error naming the member
    /// type, and the next member still runs.</remarks>
    public sealed class CompositeZoneSessionAuthority : IZoneSessionAuthority
    {
        private const string LOG_PREFIX = "[CompositeZoneSessionAuthority]";

        private readonly IZoneSessionAuthority[] _members;

        /// <summary>Test seam: the members in call order.</summary>
        internal System.Collections.Generic.IReadOnlyList<IZoneSessionAuthority> Members => _members;

        /// <summary>Creates the composite. The array is copied.</summary>
        /// <param name="members">Members in call order.</param>
        /// <exception cref="ArgumentNullException">The array or an element is null.</exception>
        public CompositeZoneSessionAuthority(params IZoneSessionAuthority[] members)
        {
            if (members == null)
                throw new ArgumentNullException(nameof(members));

            _members = new IZoneSessionAuthority[members.Length];
            for (int i = 0; i < members.Length; i++)
            {
                _members[i] = members[i] ?? throw new ArgumentNullException(nameof(members), $"element {i} is null");
            }
        }

        /// <inheritdoc/>
        public void GrantSession(uint clientId, EntityID entityId)
        {
            for (int i = 0; i < _members.Length; i++)
            {
                try
                {
                    _members[i].GrantSession(clientId, entityId);
                }
                catch (Exception ex)
                {
                    Debug.LogError($"{LOG_PREFIX} member {i} ({_members[i].GetType().Name}) threw for client {clientId} entity {entityId.RawValue}; continuing.\n{ex}");
                }
            }
        }
    }
}
