using System;
using IronGrind.Client.Session;
using IronGrind.CombatUI;
using IronGrind.ItemDatabase;
using IronGrind.Networking;
using UnityEngine;

namespace IronGrind.Client.Mirrors
{
    /// <summary>
    /// The local player's HP and MP, filled from the zone snapshot's local <see cref="EntityState"/> and then from each
    /// <see cref="SelfResourceUpdate"/> (Client State Mirror Story 006, TR-cui-010). Presenters read
    /// <see cref="ILocalResourceView"/> only; the mirror never writes to the server.
    /// </summary>
    /// <remarks>
    /// The mirror does not register itself with the dispatcher: composition (story 012) wires the handler and the
    /// snapshot event. All four values read 0 until the first snapshot or update, and again after
    /// <see cref="OnZoneExit"/>. A malformed <c>SelfResourceUpdate</c> body is ignored and logged once per mirror.
    /// </remarks>
    /// <example>
    /// <code>
    /// var resources = new ClientResourceMirror(session);
    /// dispatcher.Register(SelfResourceUpdate.MessageTypeId, resources.OnSelfResourceUpdate);
    /// dispatcher.AddZoneExitListener(resources);
    /// session.SnapshotAssembled += resources.OnSnapshotAssembled;
    /// </code>
    /// </example>
    public sealed class ClientResourceMirror : ILocalResourceView, IClientZoneExitListener
    {
        private readonly ClientZoneSession _session;
        private bool _warnedMalformed;

        /// <summary>Creates the mirror.</summary>
        /// <param name="session">The session whose <see cref="ClientZoneSession.LocalEntityId"/> names the local entry.</param>
        /// <exception cref="ArgumentNullException"><paramref name="session"/> is null.</exception>
        public ClientResourceMirror(ClientZoneSession session)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
        }

        /// <inheritdoc/>
        public int CurrentHP { get; private set; }

        /// <inheritdoc/>
        public int MaxHP { get; private set; }

        /// <inheritdoc/>
        public int CurrentMP { get; private set; }

        /// <inheritdoc/>
        public int MaxMP { get; private set; }

        /// <summary>Handler for <see cref="SelfResourceUpdate.MessageTypeId"/> (body without the sub-message framing).</summary>
        /// <param name="serverTick">The batch's server tick (unused).</param>
        /// <param name="body">The 16-byte body: current HP, max HP, current MP, max MP, little-endian.</param>
        public void OnSelfResourceUpdate(uint serverTick, ReadOnlySpan<byte> body)
        {
            if (!BatchSubMessageCodec.TryReadSelfResourceUpdateBody(body, out SelfResourceUpdate message))
            {
                if (!_warnedMalformed)
                {
                    _warnedMalformed = true;
                    Debug.LogWarning("[ClientResourceMirror] ignoring a malformed SelfResourceUpdate body (" + body.Length + " bytes); logged once");
                }

                return;
            }

            CurrentHP = message.CurrentHP;
            MaxHP = message.MaxHP;
            CurrentMP = message.CurrentMP;
            MaxMP = message.MaxMP;
        }

        /// <summary>Handler for <see cref="ClientZoneSession.SnapshotAssembled"/>: takes all four values from the local entry.</summary>
        /// <param name="buffer">The assembled snapshot buffer.</param>
        /// <param name="length">The payload length within <paramref name="buffer"/>.</param>
        public void OnSnapshotAssembled(byte[] buffer, int length)
        {
            if (buffer == null || !SnapshotLocalState.TryFindLocal(new ReadOnlySpan<byte>(buffer, 0, length), _session.LocalEntityId, out EntityState local))
            {
                return;
            }

            CurrentHP = local.CurrentHp;
            MaxHP = local.MaxHp;
            CurrentMP = local.CurrentMp;
            MaxMP = local.MaxMp;
        }

        /// <summary>
        /// Applies the authoritative value of a <see cref="UseItemResult"/> (consumable-use-system.md Rule 3 Step 6a;
        /// Client State Mirror Story 008): <see cref="EffectType.RestoreHP"/> sets <see cref="CurrentHP"/>,
        /// <see cref="EffectType.RestoreMP"/> sets <see cref="CurrentMP"/>. Any other effect type changes nothing and
        /// returns false. The value is stored as sent; the last message wins against <see cref="OnSelfResourceUpdate"/>
        /// and <see cref="OnSnapshotAssembled"/>.
        /// </summary>
        /// <param name="effectType">The used item's effect type.</param>
        /// <param name="newResourceValue">The resource value after the restore.</param>
        /// <returns>True when HP or MP was set.</returns>
        public bool ApplyItemRestore(EffectType effectType, int newResourceValue)
        {
            switch (effectType)
            {
                case EffectType.RestoreHP:
                    CurrentHP = newResourceValue;
                    return true;
                case EffectType.RestoreMP:
                    CurrentMP = newResourceValue;
                    return true;
                default:
                    return false;
            }
        }

        /// <inheritdoc/>
        public void OnZoneExit()
        {
            CurrentHP = 0;
            MaxHP = 0;
            CurrentMP = 0;
            MaxMP = 0;
        }
    }
}
