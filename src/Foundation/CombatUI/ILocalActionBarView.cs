using System;
using IronGrind.Networking;

namespace IronGrind.CombatUI
{
    /// <summary>
    /// Read-only view of the local player's action bar layout for the action bar presenter (Combat UI Story 004,
    /// ADR-012 Decision 7). On a real client the implementation is a mirror filled from the layout messages.
    /// </summary>
    public interface ILocalActionBarView
    {
        /// <summary>The current layout (eight slots and the expanded flag).</summary>
        ActionBarLayout Layout { get; }

        /// <summary>Raised after <see cref="Layout"/> changed (a binding or the expanded flag).</summary>
        event Action LayoutChanged;
    }
}
