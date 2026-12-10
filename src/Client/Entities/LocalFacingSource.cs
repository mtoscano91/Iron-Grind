using IronGrind.Client.Movement;

namespace IronGrind.Client.Entities
{
    /// <summary>
    /// <see cref="ILocalFacingSource"/> over the movement controller's <see cref="CharacterFacing"/> (Entity Display Story 009;
    /// ADR-017 Decision 3). The composition owns one; the bootstrap binds it once <c>ClientMovementController</c> has started
    /// (its <c>AutoRunState</c> is created in <c>Start</c>, after the composition exists) and unbinds it at zone exit.
    /// </summary>
    /// <remarks><see cref="YawDeg"/> reads the bound facing on each call (never cached) and is 0 while unbound. Main thread only;
    /// allocates nothing.</remarks>
    public sealed class LocalFacingSource : ILocalFacingSource
    {
        private CharacterFacing _facing;

        /// <summary>True while a facing is bound.</summary>
        public bool IsBound => _facing != null;

        /// <summary>The bound facing, or null (the bootstrap rebinds when the controller's facing object changes).</summary>
        public CharacterFacing BoundFacing => _facing;

        /// <inheritdoc/>
        public float YawDeg => _facing != null ? _facing.YawDeg : 0f;

        /// <summary>Binds the facing to read; null unbinds.</summary>
        /// <param name="facing">The local player's facing (<c>ClientMovementController.State.Facing</c>).</param>
        public void Bind(CharacterFacing facing)
        {
            _facing = facing;
        }

        /// <summary>Unbinds; <see cref="YawDeg"/> returns 0 until the next <see cref="Bind"/>.</summary>
        public void Unbind()
        {
            _facing = null;
        }
    }
}
