namespace IronGrind.Networking
{
    /// <summary>
    /// Reason byte carried by <see cref="UseItemRejected"/> (Consumable Use Story 001).
    /// Values are wire-stable; new reasons must take new numbers.
    /// </summary>
    /// <remarks>
    /// <see cref="UseItemRejected.TryRead"/> range-checks the byte with an explicit guard (<c>0..5</c> or <c>255</c>,
    /// CR-NET-7.4, no <c>Enum.IsDefined</c>): a new reason must also be added to that guard.
    /// </remarks>
    public enum UseItemRejectedReason : byte
    {
        /// <summary>The character is Dead or Respawning (validation Step 4a, EC-8).</summary>
        CharacterDead = 0,

        /// <summary>The consumable cooldown is still running (Step 4c).</summary>
        RejectedOnCooldown = 1,

        /// <summary>The character holds none of the requested item (Step 4b).</summary>
        RejectedNoItem = 2,

        /// <summary>The resource is not usable: MaxHP or MaxMP is 0 (Step 4e).</summary>
        RejectedInvalidTarget = 3,

        /// <summary>
        /// The item is not a usable consumable (Step 4d): null ConsumableData, non-consumable item,
        /// EffectType not RestoreHP/RestoreMP, or EffectMagnitude &lt;= 0.
        /// </summary>
        RejectedInvalidItem = 4,

        /// <summary>The 11th new request within 1 second (ADR-001 rate limit).</summary>
        RejectedRateLimited = 5,

        /// <summary>Unexpected server fault (ADR-001), or a request whose quantity is not 1.</summary>
        ServerError = 255
    }
}
