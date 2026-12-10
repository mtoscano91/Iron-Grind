using System;
using IronGrind.CharacterPersistence;
using IronGrind.CharacterStats;
using IronGrind.Events;
using IronGrind.Networking;
using IronGrind.ServerLogic.EnemyAI;
using IronGrind.ServerLogic.ZoneInstancing;
using UnityEngine;

namespace IronGrind.ServerLogic.ZoneServer
{
    /// <summary>
    /// Announces mob spawns, deaths and despawns to every client of the zone (Entity Display Story 002; quick spec
    /// mob-lifecycle-messages R1-R3; TR-ent-002; ADR-014). <c>MobEnteredZone</c> on <see cref="MobEventBus.OnMobSpawned"/>,
    /// <c>EntityDied</c> on <see cref="MobEventBus.OnMobDied"/>, <c>MobLeftZone</c> on
    /// <see cref="IZoneMobRemovalListener.OnMobRemoved"/> (from <see cref="AnnouncingZoneMobRoster"/>). Each goes
    /// through <see cref="IZoneClientBroadcastSink.EnqueueToAllClients"/>, not cap-exempt, in the tick it happens.
    /// </summary>
    /// <remarks>
    /// <para>Starts disarmed and sends nothing until <see cref="Arm"/>: the composition arms it right after the T-2
    /// initial fill, so the fill is not announced (the joiner's snapshot carries those mobs).</para>
    /// <para>Must be built after <see cref="MobRuntimeStore"/> (the production <see cref="IMobFacingSource"/>): the bus
    /// calls handlers in subscription order, and the store seeds the mob's stats and runtime entry in its own spawn
    /// handler. A spawn with no store entry (unknown
    /// type, not seeded) or a type id above the 16-bit wire field is not announced; each of the two warnings is logged
    /// once per emitter, so a bad registry cannot flood the log.</para>
    /// <para>HP uses the snapshot's conversion (<c>FloorToInt(GetCurrentHP)</c>, effective MaxHP). A send fault is
    /// logged once per emitter (with the message type and mob) and never thrown. Facing outside 0-3599 is wrapped into
    /// that range. Tick thread only; allocation-free except on log paths.</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// var emitter = new MobLifecycleMessageEmitter(zone, mobBus, mobStore, statReader, outbox);
    /// var roster = new AnnouncingZoneMobRoster(wiring.MobRoster, zone, emitter);   // handed to the spawner
    /// spawner.PopulateOnActive();
    /// emitter.Arm();
    /// </code>
    /// </example>
    public sealed class MobLifecycleMessageEmitter : IZoneMobRemovalListener, IDisposable
    {
        private const string LOG_PREFIX = "[MobLifecycleMessageEmitter]";
        private const short FACING_TENTHS_PER_TURN = 3600;

        private readonly ZoneID _zone;
        private readonly MobEventBus _bus;
        private readonly IMobFacingSource _facing;
        private readonly IZoneEntityStatReader _stats;
        private readonly IZoneClientBroadcastSink _sink;
        private bool _armed;
        private bool _disposed;
        private bool _loggedFault;
        private bool _warnedNotSeeded;
        private bool _warnedWideType;

        /// <summary>Creates the emitter (disarmed) and subscribes to the bus.</summary>
        /// <param name="zone">The zone; events for another zone are ignored.</param>
        /// <param name="bus">The zone's mob event bus.</param>
        /// <param name="facing">Facing source (the mob runtime store, which must already be subscribed to <paramref name="bus"/>).</param>
        /// <param name="stats">Current and max HP.</param>
        /// <param name="sink">The zone-wide send path (the zone's outbox).</param>
        /// <exception cref="ArgumentNullException">A reference argument is null.</exception>
        public MobLifecycleMessageEmitter(ZoneID zone, MobEventBus bus, IMobFacingSource facing,
            IZoneEntityStatReader stats, IZoneClientBroadcastSink sink)
        {
            _bus = bus ?? throw new ArgumentNullException(nameof(bus));
            _facing = facing ?? throw new ArgumentNullException(nameof(facing));
            _stats = stats ?? throw new ArgumentNullException(nameof(stats));
            _sink = sink ?? throw new ArgumentNullException(nameof(sink));
            _zone = zone;
            _bus.OnMobSpawned += HandleMobSpawned;
            _bus.OnMobDied += HandleMobDied;
        }

        /// <summary>True once <see cref="Arm"/> has run.</summary>
        public bool IsArmed => _armed;

        /// <summary>Starts sending. The composition calls it once, right after the T-2 initial fill; the emitter stays
        /// armed, so a repeated call changes nothing. There is no disarm.</summary>
        public void Arm()
        {
            _armed = true;
        }

        /// <inheritdoc />
        public void OnMobRemoved(ZoneID zone, EntityID id)
        {
            if (!_armed || !zone.Equals(_zone))
            {
                return;
            }

            try
            {
                Span<byte> body = stackalloc byte[MobLeftZone.BodySize];
                int length = MobLeftZoneCodec.WriteBody(body, id.RawValue);
                _sink.EnqueueToAllClients(MobLeftZone.MessageTypeId, body.Slice(0, length), isCapExempt: false);
            }
            catch (Exception ex)
            {
                LogFaultOnce("MobLeftZone", id, ex);
            }
        }

        /// <summary>Unsubscribes from the bus. Idempotent.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _bus.OnMobSpawned -= HandleMobSpawned;
            _bus.OnMobDied -= HandleMobDied;
        }

        private void HandleMobSpawned(MobSpawnedArgs args)
        {
            if (!_armed || !args.Zone.Equals(_zone))
            {
                return;
            }

            EntityID id = args.Entity;
            if (!_facing.TryGetFacing(id, out short facing))
            {
                WarnOnce(ref _warnedNotSeeded, $"mob {id} has no runtime entry (not seeded)");
                return;
            }

            uint type = args.MobType.RawValue;
            if (type > ushort.MaxValue)
            {
                WarnOnce(ref _warnedWideType, $"mob {id} has type id {type}, above the 16-bit wire field");
                return;
            }

            try
            {
                int currentHp = Mathf.FloorToInt(_stats.GetCurrentHP(id));
                int maxHp = _stats.GetEffectiveStat(id, StatID.MaxHP);
                Span<byte> body = stackalloc byte[MobEnteredZone.BodySize];
                int length = MobEnteredZoneCodec.WriteBody(body, id.RawValue, (ushort)type, args.SpawnPosition,
                    NormalizeFacing(facing), currentHp, maxHp);
                _sink.EnqueueToAllClients(MobEnteredZone.MessageTypeId, body.Slice(0, length), isCapExempt: false);
            }
            catch (Exception ex)
            {
                LogFaultOnce("MobEnteredZone", id, ex);
            }
        }

        private void HandleMobDied(MobDiedArgs args)
        {
            if (!_armed || !args.Zone.Equals(_zone))
            {
                return;
            }

            try
            {
                Span<byte> body = stackalloc byte[EntityDied.BodySize];
                int length = EntityDiedCodec.WriteBody(body, args.Entity.RawValue);
                _sink.EnqueueToAllClients(EntityDied.MessageTypeId, body.Slice(0, length), isCapExempt: false);
            }
            catch (Exception ex)
            {
                LogFaultOnce("EntityDied", args.Entity, ex);
            }
        }

        // The wire field is 0-3599; wrap anything else into that range so the client never drops the message.
        private static short NormalizeFacing(short facing)
        {
            int wrapped = facing % FACING_TENTHS_PER_TURN;
            return (short)(wrapped < 0 ? wrapped + FACING_TENTHS_PER_TURN : wrapped);
        }

        // One warning per kind per emitter; later ones are dropped (the first names the mob).
        private static void WarnOnce(ref bool warned, string what)
        {
            if (warned)
            {
                return;
            }

            warned = true;
            Debug.LogWarning($"{LOG_PREFIX} {what}; MobEnteredZone not sent (further warnings of this kind are silent).");
        }

        private void LogFaultOnce(string what, EntityID mob, Exception ex)
        {
            if (_loggedFault)
            {
                return;
            }

            _loggedFault = true;
            Debug.LogError($"{LOG_PREFIX} {what} send for mob {mob} threw: {ex.GetType().Name}: {ex.Message} (logged once).");
        }
    }
}
