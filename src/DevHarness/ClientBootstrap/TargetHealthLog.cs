using System;
using System.Globalization;
using IronGrind.Client.Entities;

namespace IronGrind.DevHarness.ClientBootstrap
{
    /// <summary>
    /// Entity Display Story 010 (AC-3, AC-4): logs the hostile target's HP and death from the client entity registry.
    /// <list type="bullet">
    /// <item><c>target hp=&lt;current&gt;/&lt;max&gt; id=&lt;id&gt;[ dead]</c> when the target's HP, max HP or dead flag changes
    /// (<c>EntityHealthUpdate</c>, <c>EntityDied</c>). The registry raises <see cref="IClientEntityRegistry.StateChanged"/>
    /// only on a change, so a full-health mob's first line comes with its first hit.</item>
    /// <item><c>target set id=&lt;id&gt; hp=&lt;current&gt;/&lt;max&gt;</c> and <c>target cleared id=&lt;id&gt;</c> from
    /// <see cref="Tick"/>, which compares the hostile target id with the last one seen (the target mirror has no event).</item>
    /// </list>
    /// A death that arrives in the same frame as the target clear is still logged: the <c>dead</c> line is written for the
    /// id that was the target at the last <see cref="Tick"/> or is the target now. Dispose unsubscribes.
    /// </summary>
    public sealed class TargetHealthLog : IDisposable
    {
        private readonly IClientEntityRegistry _registry;
        private readonly Func<uint> _hostileTarget;
        private readonly Action<string> _log;
        private uint _seenTarget;
        private uint _lastId;
        private int _lastHp = -1;
        private int _lastMaxHp = -1;
        private bool _lastDead;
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
            if (_disposed || entityId == 0u)
            {
                return;
            }

            // The previous target counts too: the mirror may clear the target on EntityDied before this handler runs.
            if (entityId != _hostileTarget() && entityId != _seenTarget)
            {
                return;
            }

            if (!_registry.TryGet(entityId, out ClientEntity e))
            {
                return;
            }

            if (entityId == _lastId && e.CurrentHP == _lastHp && e.MaxHP == _lastMaxHp && e.IsDead == _lastDead)
            {
                return;
            }

            Remember(entityId, e);
            _log("target hp=" + Hp(e) + " id=" + Id(entityId) + (e.IsDead ? " dead" : ""));
        }

        /// <summary>Logs a target change since the last call; call once per frame.</summary>
        public void Tick()
        {
            if (_disposed)
            {
                return;
            }

            uint target = _hostileTarget();
            if (target == _seenTarget)
            {
                return;
            }

            if (_seenTarget != 0u)
            {
                _log("target cleared id=" + Id(_seenTarget));
            }

            _seenTarget = target;
            if (target == 0u)
            {
                return;
            }

            if (_registry.TryGet(target, out ClientEntity e))
            {
                Remember(target, e);
                _log("target set id=" + Id(target) + " hp=" + Hp(e) + (e.IsDead ? " dead" : ""));
            }
            else
            {
                _log("target set id=" + Id(target) + " (unknown to the registry)");
            }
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

        private void Remember(uint id, ClientEntity e)
        {
            _lastId = id;
            _lastHp = e.CurrentHP;
            _lastMaxHp = e.MaxHP;
            _lastDead = e.IsDead;
        }

        private static string Hp(ClientEntity e)
        {
            return e.CurrentHP.ToString(CultureInfo.InvariantCulture) + "/" + e.MaxHP.ToString(CultureInfo.InvariantCulture);
        }

        private static string Id(uint id)
        {
            return id.ToString(CultureInfo.InvariantCulture);
        }
    }
}
