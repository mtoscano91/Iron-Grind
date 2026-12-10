using System;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.LootTableSystem;
using IronGrind.Networking;
using IronGrind.ServerLogic.DeathAndRespawn;
using IronGrind.ServerLogic.EnemyAI;
using IronGrind.ServerLogic.PartySystem;
using IronGrind.ServerLogic.ZoneInstancing;
using UnityEngine;

namespace IronGrind.ServerLogic.ZoneServer
{
    /// <summary>Seam: whether two entities are in the same real (non-solo) party — the RFR-1 separation invariant check.</summary>
    public interface IEntityPartyMembership
    {
        /// <summary>True when both entities are registered players in the same real party. Allocation-free.</summary>
        /// <param name="a">One entity.</param>
        /// <param name="b">The other entity.</param>
        /// <returns>Whether they share a real party; false for a mob, an unregistered entity or a solo party.</returns>
        bool AreInSameRealParty(EntityID a, EntityID b);
    }

    /// <summary>Production <see cref="IEntityPartyMembership"/> over the zone's <see cref="PartyRegistry"/>.</summary>
    public sealed class PartyRegistryEntityPartyMembership : IEntityPartyMembership
    {
        private readonly PartyRegistry _registry;

        /// <summary>Creates the adapter.</summary>
        /// <param name="registry">The zone's party registry.</param>
        /// <exception cref="ArgumentNullException"><paramref name="registry"/> is null.</exception>
        public PartyRegistryEntityPartyMembership(PartyRegistry registry)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        }

        /// <inheritdoc />
        public bool AreInSameRealParty(EntityID a, EntityID b)
        {
            if (!_registry.TryGetCharacter(a, out CharacterID charA) || !_registry.TryGetCharacter(b, out CharacterID charB))
            {
                return false;
            }

            PartyID party = _registry.GetPartyID(charA);
            return party != PartyID.Uninitialized && party == _registry.GetPartyID(charB)
                && _registry.TryGetParty(party, out PartyState state) && !state.IsSoloParty;
        }
    }

    /// <summary>
    /// The relevance-filtered HP and self-position producer (Entity Display Story 004; TR-ent-003, TR-ent-004 server half;
    /// networking-relevance-filter.md RFR-1/2/5/6; networking-wire-protocol.md <c>EntityHealthUpdate</c>,
    /// <c>SelfPositionUpdate</c>). Once per tick <see cref="Run"/> puts into each Entered client's R-U batch:
    /// <list type="bullet">
    /// <item>an <see cref="EntityHealthUpdate"/> for the client's own entity (self-slot, RFR-5), always;</item>
    /// <item>an <see cref="EntityHealthUpdate"/> for the client's current target (<see cref="TargetSlotTracker"/>) when it is
    /// not the client itself, is still in the zone's live entity set, and is not in the client's real party (separation
    /// invariant — party HP goes through <c>PartyHealthStreamStep</c>);</item>
    /// <item>one <see cref="SelfPositionUpdate"/> with the committed position, except while the player is Dead or Respawning
    /// and in the first run after that ends (resumes the tick after <c>RespawnConfirmed</c>).</item>
    /// </list>
    /// </summary>
    /// <remarks>
    /// <para>
    /// Sends no <see cref="PartyMemberHealthUpdate"/> and does not call <c>RelevanceFilter.BuildHealthUpdateSubMessages</c>
    /// (story readiness 2026-12-10: that would duplicate the party stream and allocate). Bodies are written into stack
    /// spans and copied by <see cref="IRUBatchCollector.Enqueue"/>; <see cref="RUBatchWriter"/> orders and drops by category.
    /// </para>
    /// <para>
    /// Dead / Respawning come from <see cref="IPlayerDeathStateReader.IsDead"/> (Death and Respawn), not from
    /// <c>ZoneSessionState</c>, which the slot pool never sets to Dead or Respawning. The respawn transition clears
    /// <c>IsDead</c> in the tick <c>RespawnConfirmed</c> is queued, so a player dead in the previous run is skipped once more.
    /// The death state is read and recorded first, so a failing HP or target read cannot lose it; a throwing death reader
    /// counts as dead (no position). If the recipient read itself fails, the previous run's dead list is kept.
    /// </para>
    /// <para>
    /// Faults are isolated: the self HP, the target HP and the position each have their own <c>try</c>, so a bad target
    /// does not suppress the client's own updates. A non-finite position is not sent. Errors and position warnings
    /// (<c>SelfPositionEncodeOverflow</c>, non-finite) are logged once, then again only after a run without them.
    /// </para>
    /// <para>
    /// A dead or removed target is skipped, not cleared: the tracker slot stays until the client deselects (client clear:
    /// story 007); a dead mob still listed gets its HP (0). HP = <see cref="ResourceWireValue.ToWire"/> of the current HP;
    /// MaxHP = effective MaxHP floored at 0. Storage is sized at construction; steady state (absent faults) allocates
    /// nothing. Tick thread only.
    /// </para>
    /// </remarks>
    /// <example>
    /// <code>
    /// var step = new EntityHealthSelfPositionStep(stats, recipients, targets, liveEntities, party, positions, death,
    ///     ruBatch, zoneCapacity: pool.MaxPlayers);
    /// step.Run(currentTick, deltaTime);   // once per tick, before the R-U flush
    /// </code>
    /// </example>
    public sealed class EntityHealthSelfPositionStep : IZoneSimulationStep
    {
        /// <summary>Log prefix.</summary>
        public const string LOG_PREFIX = "[EntityHealthSelfPosition] ";

        private readonly IZoneEntityStatReader _stats;
        private readonly ISelfResourceRecipientSource _recipients;
        private readonly TargetSlotTracker _targets;
        private readonly ZoneEntityIdView _liveEntities;
        private readonly IEntityPartyMembership _party;
        private readonly IZonePlayerPositionReader _positions;
        private readonly IPlayerDeathStateReader _death;
        private readonly IRUBatchCollector _collector;
        private readonly SelfResourceRecipient[] _buffer;
        private uint[] _deadPrevious;
        private uint[] _deadCurrent;
        private int _deadPreviousCount;
        private int _deadCurrentCount;
        // Fault logs: logged once, then again only after a run without that fault (a run is one tick).
        private bool _errorThisRun;
        private bool _errorLogged;
        private bool _positionWarningThisRun;
        private bool _positionWarningLogged;

        /// <summary>Creates the step and pre-sizes its buffers.</summary>
        /// <param name="stats">HP and MaxHP of players and mobs.</param>
        /// <param name="recipients">The Entered clients and their entities.</param>
        /// <param name="targets">Each client's current target slot.</param>
        /// <param name="liveEntities">The zone's live players and mobs (the set <c>SetTargetRequestHandler</c> validates against).</param>
        /// <param name="party">Real-party membership for the separation invariant.</param>
        /// <param name="positions">Movement's committed player positions.</param>
        /// <param name="death">Whether a player is Dead or Respawning.</param>
        /// <param name="collector">The R-U batch intake.</param>
        /// <param name="zoneCapacity">The zone's player capacity (at least 1).</param>
        /// <exception cref="ArgumentNullException">A reference argument is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="zoneCapacity"/> is below 1.</exception>
        public EntityHealthSelfPositionStep(IZoneEntityStatReader stats, ISelfResourceRecipientSource recipients,
            TargetSlotTracker targets, ZoneEntityIdView liveEntities, IEntityPartyMembership party,
            IZonePlayerPositionReader positions, IPlayerDeathStateReader death, IRUBatchCollector collector, int zoneCapacity)
        {
            _stats = stats ?? throw new ArgumentNullException(nameof(stats));
            _recipients = recipients ?? throw new ArgumentNullException(nameof(recipients));
            _targets = targets ?? throw new ArgumentNullException(nameof(targets));
            _liveEntities = liveEntities ?? throw new ArgumentNullException(nameof(liveEntities));
            _party = party ?? throw new ArgumentNullException(nameof(party));
            _positions = positions ?? throw new ArgumentNullException(nameof(positions));
            _death = death ?? throw new ArgumentNullException(nameof(death));
            _collector = collector ?? throw new ArgumentNullException(nameof(collector));
            if (zoneCapacity < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(zoneCapacity), zoneCapacity, "zoneCapacity must be at least 1.");
            }

            _buffer = new SelfResourceRecipient[zoneCapacity];
            _deadPrevious = new uint[zoneCapacity];
            _deadCurrent = new uint[zoneCapacity];
        }

        /// <inheritdoc />
        public void Run(uint currentTick, float deltaTime)
        {
            _errorThisRun = false;
            _positionWarningThisRun = false;
            _deadCurrentCount = 0;
            bool completed = false;
            try
            {
                int count = _recipients.CopyRecipients(_buffer);
                for (int i = 0; i < count; i++)
                {
                    Process(_buffer[i]);
                }

                completed = true;
            }
            catch (Exception ex)
            {
                LogError(EntityID.Invalid, ex);
            }
            finally
            {
                // A failed recipient read keeps the previous dead list, so nobody dead resumes early.
                if (completed)
                {
                    uint[] swap = _deadPrevious;
                    _deadPrevious = _deadCurrent;
                    _deadCurrent = swap;
                    _deadPreviousCount = _deadCurrentCount;
                }

                _errorLogged &= _errorThisRun;
                _positionWarningLogged &= _positionWarningThisRun;
            }
        }

        // Death first (recorded before any read that can throw), then self HP, target HP and position, each isolated.
        private void Process(SelfResourceRecipient recipient)
        {
            EntityID self = recipient.Entity;
            bool dead = ReadAndRecordDeath(self);
            try
            {
                SendHealth(recipient.ClientId, self);
            }
            catch (Exception ex)
            {
                LogError(self, ex);
            }

            SendTargetHealth(recipient.ClientId, self);
            if (dead || WasDeadLastRun(self.RawValue))
            {
                return;
            }

            try
            {
                if (_positions.TryGetPosition(self, out Vector3 position))
                {
                    SendPosition(recipient.ClientId, self, position);
                }
            }
            catch (Exception ex)
            {
                LogError(self, ex);
            }
        }

        // RFR-2 target slot: not self, still in the zone, not in the client's real party (separation invariant).
        private void SendTargetHealth(uint clientId, EntityID self)
        {
            try
            {
                EntityID target = _targets.GetTarget(clientId);
                if (target != EntityID.Invalid && target != self && _liveEntities.Contains(target)
                    && !_party.AreInSameRealParty(self, target))
                {
                    SendHealth(clientId, target);
                }
            }
            catch (Exception ex)
            {
                LogError(self, ex);
            }
        }

        // A throwing reader counts as dead: no position this run nor the next.
        private bool ReadAndRecordDeath(EntityID self)
        {
            bool dead;
            try
            {
                dead = _death.IsDead(self);
            }
            catch (Exception ex)
            {
                LogError(self, ex);
                dead = true;
            }

            // The dead list has the recipient buffer's size and one entry per recipient, so it cannot overflow.
            if (dead && _deadCurrentCount < _deadCurrent.Length)
            {
                _deadCurrent[_deadCurrentCount++] = self.RawValue;
            }

            return dead;
        }

        private bool WasDeadLastRun(uint raw)
        {
            for (int i = 0; i < _deadPreviousCount; i++)
            {
                if (_deadPrevious[i] == raw)
                {
                    return true;
                }
            }

            return false;
        }

        private void SendHealth(uint clientId, EntityID entity)
        {
            int hp = ResourceWireValue.ToWire(_stats.GetCurrentHP(entity));
            int maxHp = Math.Max(0, _stats.GetEffectiveStat(entity, StatID.MaxHP));
            var update = new EntityHealthUpdate(entity, hp, maxHp);
            Span<byte> body = stackalloc byte[EntityHealthUpdate.BodySize];
            BatchSubMessageCodec.WriteEntityHealthUpdateBody(body, in update);
            _collector.Enqueue(clientId, RUBatchCategory.EntityHealthUpdate, EntityHealthUpdate.MessageTypeId, body);
        }

        private void SendPosition(uint clientId, EntityID entity, Vector3 position)
        {
            if (!IsFinite(position.x) || !IsFinite(position.y) || !IsFinite(position.z))
            {
                WarnPosition("SelfPositionNonFinite: entity ", entity, position, "is not finite; not sent.");
                return;
            }

            bool clamped = false;
            short x = ToWire(position.x, ref clamped);
            short y = ToWire(position.y, ref clamped);
            short z = ToWire(position.z, ref clamped);
            if (clamped)
            {
                WarnPosition("SelfPositionEncodeOverflow: entity ", entity, position,
                    "is outside ±" + WireFixedPointCodec.MaxPositionMeters + " m; clamped before encoding.");
            }

            var update = new SelfPositionUpdate(entity, x, y, z);
            Span<byte> body = stackalloc byte[SelfPositionUpdate.BodySize];
            BatchSubMessageCodec.WriteSelfPositionUpdateBody(body, in update);
            _collector.Enqueue(clientId, RUBatchCategory.SelfPositionUpdate, SelfPositionUpdate.MessageTypeId, body);
        }

        // CR-NET-7.2: clamp to ±327.67 m, then round to the nearest centimetre (same as PositionBroadcastStep).
        private static short ToWire(float meters, ref bool clamped)
        {
            float limited = Mathf.Clamp(meters, -WireFixedPointCodec.MaxPositionMeters, WireFixedPointCodec.MaxPositionMeters);
            if (limited != meters)
            {
                clamped = true;
            }

            return (short)Mathf.RoundToInt(limited * 100f);
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        private void WarnPosition(string what, EntityID entity, Vector3 position, string detail)
        {
            _positionWarningThisRun = true;
            if (_positionWarningLogged)
            {
                return;
            }

            _positionWarningLogged = true;
            Debug.LogWarning(LOG_PREFIX + what + entity.RawValue + " position " + position + " " + detail
                + " (logged again only after a tick without a position warning).");
        }

        private void LogError(EntityID entity, Exception ex)
        {
            _errorThisRun = true;
            if (_errorLogged)
            {
                return;
            }

            _errorLogged = true;
            Debug.LogError(LOG_PREFIX + "read or enqueue threw for " + entity + ": " + ex.GetType().Name + ": " + ex.Message
                + " (logged again only after a tick without errors).");
        }
    }
}
