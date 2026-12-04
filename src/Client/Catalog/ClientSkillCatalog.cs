using System;
using System.Collections.Generic;
using IronGrind.SkillSystem;
using UnityEngine;

namespace IronGrind.Client.Catalog
{
    /// <summary>
    /// The static half of the local skill view (Client State Mirror Story 005): unlock level, target constraint, cooldown
    /// length and display name per skill, read from the shared <see cref="ISkillCatalog"/> (the server's skill database).
    /// Story 007's skill state mirror delegates <c>ILocalSkillStateView.GetUnlockLevel</c>, <c>GetTargetConstraint</c> and
    /// <c>GetCooldownTicks</c> to it.
    /// </summary>
    /// <remarks>
    /// An unknown or invalid id returns the defaults (unlock level 0, <see cref="TargetConstraint.SingleHostile"/>,
    /// cooldown 0, name null) and logs one warning per id for the life of the catalog; <see cref="SkillID.Invalid"/>
    /// (empty slot) returns the defaults without a warning. Main thread only.
    /// </remarks>
    public sealed class ClientSkillCatalog
    {
        private const string LOG_PREFIX = "[ClientSkillCatalog]";

        private readonly ISkillCatalog _source;
        private readonly HashSet<uint> _warnedIds = new HashSet<uint>();

        /// <summary>Creates the catalog over <paramref name="source"/>.</summary>
        /// <exception cref="ArgumentNullException"><paramref name="source"/> is null.</exception>
        public ClientSkillCatalog(ISkillCatalog source)
        {
            _source = source ?? throw new ArgumentNullException(nameof(source));
        }

        /// <summary>Finds a skill; false (and one warning per id) for an unknown or invalid id.</summary>
        /// <param name="skillId">The skill id.</param>
        /// <param name="entry">The entry when found; default otherwise.</param>
        /// <returns>True when found.</returns>
        public bool TryGetSkill(SkillID skillId, out SkillCatalogEntry entry)
        {
            if (_source.TryGetSkill(skillId, out entry))
            {
                return true;
            }

            // SkillID.Invalid (an empty or unbound slot) is a sentinel, not an unknown id: no warning.
            if (skillId != SkillID.Invalid && _warnedIds.Add(skillId.Value))
            {
                Debug.LogWarning($"{LOG_PREFIX} unknown skill id {skillId.Value}; using defaults (logged once per id).");
            }

            return false;
        }

        /// <summary>The level at which <paramref name="skillId"/> unlocks; 0 when unknown.</summary>
        public int GetUnlockLevel(SkillID skillId) => TryGetSkill(skillId, out SkillCatalogEntry e) ? e.UnlockLevel : 0;

        /// <summary>Who <paramref name="skillId"/> may target; <see cref="TargetConstraint.SingleHostile"/> when unknown.</summary>
        public TargetConstraint GetTargetConstraint(SkillID skillId)
            => TryGetSkill(skillId, out SkillCatalogEntry e) ? e.TargetConstraint : default;

        /// <summary>The cooldown length of <paramref name="skillId"/> in ticks; 0 when unknown.</summary>
        public int GetCooldownTicks(SkillID skillId) => TryGetSkill(skillId, out SkillCatalogEntry e) ? e.CooldownTicks : 0;

        /// <summary>The display name of <paramref name="skillId"/>; null when unknown.</summary>
        public string GetDisplayName(SkillID skillId) => TryGetSkill(skillId, out SkillCatalogEntry e) ? e.DisplayName : null;
    }
}
