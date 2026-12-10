using System;
using IronGrind.CharacterPersistence;
using IronGrind.CharacterStats;
using IronGrind.LootTableSystem;
using UnityEngine;

namespace IronGrind.ServerLogic.ZoneInstancing
{
    /// <summary>
    /// <see cref="IZoneMobRoster"/> decorator that tells an <see cref="IZoneMobRemovalListener"/> about every mob it
    /// removes (Entity Display Story 002, quick spec mob-lifecycle-messages R3). Every member forwards to the inner
    /// roster unchanged; <see cref="RemoveMob"/> also notifies the listener when the inner roster held the mob.
    /// </summary>
    /// <remarks>
    /// The check uses <see cref="IZoneMobRoster.TryGetMob"/> before the removal, so an unknown or already removed id
    /// is not announced (the inner roster logs it as before). A foreign zone is not announced either. Tick thread only;
    /// allocation-free.
    /// </remarks>
    /// <example>
    /// <code>
    /// IZoneMobRoster roster = new AnnouncingZoneMobRoster(wiring.MobRoster, mobLifecycleEmitter);
    /// roster.RemoveMob(zone, mobId);   // removes, then emitter.OnMobRemoved(zone, mobId)
    /// </code>
    /// </example>
    public sealed class AnnouncingZoneMobRoster : IZoneMobRoster
    {
        private readonly IZoneMobRoster _inner;
        private readonly ZoneID _zone;
        private readonly IZoneMobRemovalListener _listener;

        /// <summary>Wraps <paramref name="inner"/>.</summary>
        /// <param name="inner">The roster that does the work.</param>
        /// <param name="zone">The zone the inner roster serves; a removal for another zone is not announced.</param>
        /// <param name="listener">Told of each removed mob.</param>
        /// <exception cref="ArgumentNullException"><paramref name="inner"/> or <paramref name="listener"/> is null.</exception>
        public AnnouncingZoneMobRoster(IZoneMobRoster inner, ZoneID zone, IZoneMobRemovalListener listener)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
            _listener = listener ?? throw new ArgumentNullException(nameof(listener));
            _zone = zone;
        }

        /// <inheritdoc />
        public EntityID TryAddMob(ZoneID zone, MobTypeID type, Vector3 spawnPosition) =>
            _inner.TryAddMob(zone, type, spawnPosition);

        /// <inheritdoc />
        public void RemoveMob(ZoneID zone, EntityID id)
        {
            bool announce = zone.Equals(_zone) && _inner.TryGetMob(id, out _, out _);
            _inner.RemoveMob(zone, id);
            if (announce)
            {
                _listener.OnMobRemoved(zone, id);
            }
        }

        /// <inheritdoc />
        public int GetMobCount(ZoneID zone) => _inner.GetMobCount(zone);

        /// <inheritdoc />
        public bool TryGetMob(EntityID id, out MobTypeID type, out Vector3 spawnPosition) =>
            _inner.TryGetMob(id, out type, out spawnPosition);
    }
}
