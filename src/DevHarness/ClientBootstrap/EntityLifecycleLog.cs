using System;
using System.Globalization;
using IronGrind.Client.Entities;

namespace IronGrind.DevHarness.ClientBootstrap
{
    /// <summary>
    /// Entity Display Story 010 (AC-2, AC-3, AC-5): logs entities added to and removed from the client entity registry,
    /// so the two-client run has log proof of spawns (<c>MobEnteredZone</c>, <c>PlayerJoinedZone</c>) and removals
    /// (<c>MobLeftZone</c> after the corpse linger, <c>PlayerLeftZone</c>). Lines:
    /// <c>entity added id=&lt;id&gt; kind=&lt;kind&gt; [type=&lt;mobType&gt; ]hp=&lt;current&gt;/&lt;max&gt;[ dead]</c> and
    /// <c>entity removed id=&lt;id&gt;</c>. The local player's own add is logged like any other. Entities from a snapshot
    /// are logged too, so the entry snapshot writes one line per entity. Dispose unsubscribes.
    /// </summary>
    public sealed class EntityLifecycleLog : IDisposable
    {
        private readonly IClientEntityRegistry _registry;
        private readonly Action<string> _log;
        private bool _disposed;

        /// <summary>Subscribes to <see cref="IClientEntityRegistry.Added"/> and <see cref="IClientEntityRegistry.Removed"/>.</summary>
        /// <param name="registry">The client entity registry.</param>
        /// <param name="log">Writes one line.</param>
        public EntityLifecycleLog(IClientEntityRegistry registry, Action<string> log)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
            _log = log ?? throw new ArgumentNullException(nameof(log));
            _registry.Added += OnAdded;
            _registry.Removed += OnRemoved;
        }

        /// <summary>Handles one add (public for tests).</summary>
        /// <param name="entityId">The added entity's id.</param>
        public void OnAdded(uint entityId)
        {
            if (_disposed)
            {
                return;
            }

            string id = entityId.ToString(CultureInfo.InvariantCulture);
            if (!_registry.TryGet(entityId, out ClientEntity e))
            {
                _log("entity added id=" + id);
                return;
            }

            _log("entity added id=" + id + " kind=" + e.Kind
                 + (e.Kind == ClientEntityKind.Mob ? " type=" + e.MobTypeId.ToString(CultureInfo.InvariantCulture) : "")
                 + " hp=" + e.CurrentHP.ToString(CultureInfo.InvariantCulture) + "/" + e.MaxHP.ToString(CultureInfo.InvariantCulture)
                 + (e.IsDead ? " dead" : ""));
        }

        /// <summary>Handles one removal (public for tests).</summary>
        /// <param name="entityId">The removed entity's id.</param>
        public void OnRemoved(uint entityId)
        {
            if (_disposed)
            {
                return;
            }

            _log("entity removed id=" + entityId.ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>Unsubscribes; idempotent.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _registry.Added -= OnAdded;
            _registry.Removed -= OnRemoved;
        }
    }
}
