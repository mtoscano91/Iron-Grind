using IronGrind.CharacterStats;

namespace IronGrind.ServerLogic.ActionBar
{
    /// <summary>The character's current class type, for validating a client layout (Combat UI Story 003).</summary>
    public interface IActionBarClassSource
    {
        /// <summary>Finds the class type of a player entity.</summary>
        /// <param name="entityId">The player entity.</param>
        /// <param name="classType">The class type when found; 0 otherwise.</param>
        /// <returns>True when the entity has a registered class type.</returns>
        bool TryGetClassType(EntityID entityId, out byte classType);
    }
}
