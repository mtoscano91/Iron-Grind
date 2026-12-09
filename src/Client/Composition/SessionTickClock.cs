using System;
using IronGrind.Client.Session;
using IronGrind.CombatUI;

namespace IronGrind.Client.Composition
{
    /// <summary>
    /// <see cref="IClientTickClock"/> over <see cref="ClientZoneSession.LastServerTick"/> (Client State Mirror Story 012).
    /// </summary>
    /// <remarks>
    /// The value moves only when a server envelope arrives, so a cooldown arc may step between messages. Acceptable for
    /// the first client composition; if arc checks look wrong, check this first.
    /// </remarks>
    public sealed class SessionTickClock : IClientTickClock
    {
        private readonly ClientZoneSession _session;

        /// <summary>Creates the clock over <paramref name="session"/>.</summary>
        /// <param name="session">The zone session.</param>
        /// <exception cref="ArgumentNullException"><paramref name="session"/> is null.</exception>
        public SessionTickClock(ClientZoneSession session)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
        }

        /// <inheritdoc/>
        public uint CurrentTick => _session.LastServerTick;
    }
}
