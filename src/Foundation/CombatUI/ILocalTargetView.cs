namespace IronGrind.CombatUI
{
    /// <summary>
    /// Read-only view of the local player's current targets (Combat UI Story 006, CR-CUI-16 checks 5–6). Entity ids are raw
    /// <c>EntityID</c> values as sent in <c>SkillCastRequest.targetEntityID</c>; 0 means none.
    /// </summary>
    public interface ILocalTargetView
    {
        /// <summary>The selected hostile target, or 0.</summary>
        uint HostileTargetId { get; }

        /// <summary>The selected friendly target, or 0.</summary>
        uint FriendlyTargetId { get; }

        /// <summary>The local player's own entity id (target of <c>Self</c> skills and of solo <c>SingleFriendly</c> casts).</summary>
        uint LocalPlayerEntityId { get; }
    }
}
