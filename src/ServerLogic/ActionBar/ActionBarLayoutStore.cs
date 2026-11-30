using System.Collections.Generic;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.Networking;

namespace IronGrind.ServerLogic.ActionBar
{
    /// <summary>Dictionary-backed <see cref="IActionBarLayoutStore"/>. Tick thread only; not thread-safe.</summary>
    public sealed class ActionBarLayoutStore : IActionBarLayoutStore
    {
        private readonly Dictionary<CharacterID, ActionBarLayout> _layouts = new Dictionary<CharacterID, ActionBarLayout>();

        /// <inheritdoc/>
        public bool TryGet(CharacterID id, out ActionBarLayout layout)
        {
            return _layouts.TryGetValue(id, out layout);
        }

        /// <inheritdoc/>
        public void Set(CharacterID id, ActionBarLayout layout)
        {
            _layouts[id] = layout;
        }

        /// <inheritdoc/>
        public bool Remove(CharacterID id)
        {
            return _layouts.Remove(id);
        }
    }
}
