using System;
using System.Globalization;
using IronGrind.Client.Entities;

namespace IronGrind.DevHarness.ClientBootstrap
{
    /// <summary>
    /// Entity Display Story 010 (AC-4): logs <c>target hp=&lt;current&gt;/&lt;max&gt; id=&lt;id&gt;</c> each time the hostile
    /// target's HP changes in the client entity registry (<c>EntityHealthUpdate</c>, <c>EntityDied</c>, snapshot). A line is
    /// written only when the target id or its HP differs from the last line, so other state changes (position, name) are
    /// silent. Dispose unsubscribes.
    /// </summary>
    public sealed class TargetHealthLog : IDisposable
    {
        private readonly IClientEntityRegistry _registry;
        private readonly Func<uint> _hostileTarget;
        private readonly Action<string> _log;
        private uint _lastId;
        private int _lastHp = -1;
        private int _lastMaxHp = -1;
        private bool _disposed;

        /// <summary>Subscribes to <see cref="IClientEntityRegistry.StateChanged"/>.</summary>
        /// <param name="registry">The client entity registry.</param>
        /// <param name="hostileTarget">Reads the current hostile target id (0 = none).</param>
        /// <param name="log">Writes one line.</param>
        public TargetHealthLog(IClientEntityRegistry registry, Func<uint> hostileTarget, Action<string> log)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
            _hostileTarget = hostileTarget ?? throw new ArgumentNullException(nameof(hostileTarget));
            _log = log ?? throw new ArgumentNullException(nameof(log));
            _registry.StateChanged += OnStateChanged;
        }

        /// <summary>Handles one registry state change (public for tests).</summary>
        /// <param name="entityId">The changed entity's id.</param>
        public void OnStateChanged(uint entityId)
        {
            if (_disposed || entityId == 0u || entityId != _hostileTarget())
            {
                return;
            }

            if (!_registry.TryGet(entityId, out ClientEntity e))
            {
                return;
            }

            if (entityId == _lastId && e.CurrentHP == _lastHp && e.MaxHP == _lastMaxHp)
            {
                return;
            }

            _lastId = entityId;
            _lastHp = e.CurrentHP;
            _lastMaxHp = e.MaxHP;
            _log("target hp=" + e.CurrentHP.ToString(CultureInfo.InvariantCulture) + "/"
                 + e.MaxHP.ToString(CultureInfo.InvariantCulture) + " id=" + entityId.ToString(CultureInfo.InvariantCulture)
                 + (e.IsDead ? " dead" : ""));
        }

        /// <summary>Unsubscribes; idempotent.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _registry.StateChanged -= OnStateChanged;
        }
    }
}
