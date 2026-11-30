using IronGrind.SkillSystem;

namespace IronGrind.ServerLogic.ActionBar
{
    /// <summary>An <see cref="ISkillDefinitionSource"/> that finds nothing; used when no skill roster is loaded (tests, stand-in loader).</summary>
    internal sealed class EmptySkillDefinitionSource : ISkillDefinitionSource
    {
        /// <summary>The shared instance.</summary>
        internal static readonly EmptySkillDefinitionSource Instance = new EmptySkillDefinitionSource();

        /// <inheritdoc/>
        public bool TryGetDefinition(SkillID id, out SkillDefinition definition)
        {
            definition = default;
            return false;
        }
    }
}
