using System;
using System.Collections.Generic;
using IronGrind.Client.Catalog;
using IronGrind.Client.Session;
using IronGrind.CombatUI;
using IronGrind.Networking;
using IronGrind.SkillSystem;
using UnityEngine;

namespace IronGrind.Client.Mirrors
{
    /// <summary>
    /// The local player's skill state for the action bar (Client State Mirror Story 007, TR-cui-010): unlocked flags and
    /// cooldown expiry ticks from the server messages, plus the optimistic cooldown of the tap pipeline
    /// (<see cref="ISkillCooldownPrediction"/>, CR-CUI-17 / 18). The static half (unlock level, target constraint,
    /// cooldown length) comes from the story 005 <see cref="ClientSkillCatalog"/>.
    /// </summary>
    /// <remarks>
    /// <para><b>Unlocked:</b> set from the snapshot's local level at entry (level ≥ unlock level, the server's own rule;
    /// no message carries the flags), then by <see cref="SkillUnlockNotification"/>, and by a
    /// <see cref="SkillCooldownSnapshot"/> entry with a non-zero expiry (the server sends 0 for a locked skill). The level
    /// rule runs once per entry: the session raises <c>SnapshotAssembled</c> before it reaches <c>Entered</c> and drops
    /// every message before that, so no unlock or cooldown message of the same entry can precede it; zone exit clears
    /// the flags before the next entry.</para>
    /// <para><b>Cooldowns:</b> only <see cref="SkillCooldownSnapshot"/> and <see cref="SkillCooldownUpdate"/> set an expiry
    /// (absolute server ticks, CR-SK-12; <see cref="SkillCastResult"/> carries none). Per skill the mirror keeps the server
    /// tick of the message that last set the expiry; a value from the same or a newer tick applies, an older one is ignored
    /// (<see cref="StaleDiscardComparer"/>, wraparound-safe). Expiry values are never compared.</para>
    /// <para><b>Prediction:</b> <see cref="Predict"/> keeps the state before the first prediction; any applied server value
    /// replaces the prediction, after which <see cref="Revert"/> does nothing.</para>
    /// <para>State lives in fixed arrays for the class skills (at most <see cref="SkillCooldownSnapshot.EntryCount"/>);
    /// handlers and prediction allocate nothing. Skills outside the class list read locked with no cooldown data; a message
    /// for one is ignored and logged once per mirror. A malformed body is ignored and logged once per message type. The
    /// mirror does not register itself: composition (story 012) wires the handlers. Main thread only.</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// var skills = new ClientSkillStateMirror(session, skillCatalog, bindingCatalog.ClassSkills);
    /// dispatcher.Register(SkillCooldownSnapshot.MessageTypeId, skills.OnSkillCooldownSnapshot);
    /// dispatcher.Register(SkillUnlockNotification.MessageTypeId, skills.OnSkillUnlockNotification);
    /// dispatcher.Register(SkillCastResult.MessageTypeId, skills.OnSkillCastResult);
    /// dispatcher.Register(SkillCooldownUpdate.MessageTypeId, skills.OnSkillCooldownUpdate);
    /// dispatcher.AddZoneExitListener(skills);
    /// session.SnapshotAssembled += skills.OnSnapshotAssembled;
    /// skills.LocalCastResult += skillBarPresenter.OnSkillCastResult;
    /// </code>
    /// </example>
    public sealed class ClientSkillStateMirror : ILocalSkillStateView, ISkillCooldownPrediction, IClientZoneExitListener
    {
        private const string LOG_PREFIX = "[ClientSkillStateMirror]";
        private const int MAX_SKILLS = SkillCooldownSnapshot.EntryCount;

        private readonly ClientZoneSession _session;
        private readonly ClientSkillCatalog _catalog;
        private readonly SkillID[] _ids = new SkillID[MAX_SKILLS];
        private readonly int _count;

        private readonly bool[] _unlocked = new bool[MAX_SKILLS];
        private readonly bool[] _hasData = new bool[MAX_SKILLS];
        private readonly uint[] _expiry = new uint[MAX_SKILLS];
        private readonly bool[] _hasServerTick = new bool[MAX_SKILLS];
        private readonly uint[] _serverTick = new uint[MAX_SKILLS];
        private readonly bool[] _predicting = new bool[MAX_SKILLS];
        private readonly bool[] _prevHasData = new bool[MAX_SKILLS];
        private readonly uint[] _prevExpiry = new uint[MAX_SKILLS];

        private bool _warnedNoLocal;
        private bool _warnedUnknownSkill;
        private bool _warnedMalformedSnapshot;
        private bool _warnedMalformedUpdate;
        private bool _warnedMalformedUnlock;
        private bool _warnedMalformedResult;

        /// <summary>Creates the mirror for the local class's skills.</summary>
        /// <param name="session">The session whose <see cref="ClientZoneSession.LocalEntityId"/> names the local player.</param>
        /// <param name="catalog">The static skill data (story 005).</param>
        /// <param name="classSkills">The local class's skills (<c>IClassRegistry.GetClassSkills</c>); at most 10 are kept,
        /// <see cref="SkillID.Invalid"/> entries and repeated ids are skipped.</param>
        /// <exception cref="ArgumentNullException">An argument is null.</exception>
        public ClientSkillStateMirror(ClientZoneSession session, ClientSkillCatalog catalog, IReadOnlyList<SkillID> classSkills)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            if (classSkills == null)
            {
                throw new ArgumentNullException(nameof(classSkills));
            }

            for (int i = 0; i < classSkills.Count; i++)
            {
                if (classSkills[i] == SkillID.Invalid || IndexOf(classSkills[i]) >= 0)
                {
                    continue; // empty entry or duplicate id (a second copy could never be reached)
                }

                if (_count == MAX_SKILLS)
                {
                    Debug.LogWarning($"{LOG_PREFIX} the class lists more than {MAX_SKILLS} skills; the rest are ignored.");
                    break;
                }

                _ids[_count++] = classSkills[i];
            }
        }

        /// <summary>
        /// Raised for a <see cref="SkillCastResult"/> whose caster is the local player: skill, accepted, rejection code
        /// (passed through unchanged, unknown values included). The shape of <c>SkillBarPresenter.OnSkillCastResult</c>.
        /// </summary>
        public event Action<SkillID, bool, SkillCastRejectionCode> LocalCastResult;

        /// <inheritdoc/>
        public bool IsUnlocked(SkillID skillId)
        {
            int i = IndexOf(skillId);
            return i >= 0 && _unlocked[i];
        }

        /// <inheritdoc/>
        public bool HasCooldownData(SkillID skillId)
        {
            int i = IndexOf(skillId);
            return i >= 0 && _hasData[i];
        }

        /// <inheritdoc/>
        public uint GetCooldownExpiryTick(SkillID skillId)
        {
            int i = IndexOf(skillId);
            return i >= 0 ? _expiry[i] : 0u;
        }

        /// <inheritdoc/>
        public int GetCooldownTicks(SkillID skillId) => _catalog.GetCooldownTicks(skillId);

        /// <inheritdoc/>
        public int GetUnlockLevel(SkillID skillId) => _catalog.GetUnlockLevel(skillId);

        /// <inheritdoc/>
        public TargetConstraint GetTargetConstraint(SkillID skillId) => _catalog.GetTargetConstraint(skillId);

        /// <summary>
        /// Handler for <see cref="ClientZoneSession.SnapshotAssembled"/>: each class skill is unlocked when the local
        /// entry's level is at least its unlock level. No local entry → all locked, logged once per mirror.
        /// </summary>
        /// <param name="buffer">The assembled snapshot buffer.</param>
        /// <param name="length">The payload length within <paramref name="buffer"/>.</param>
        public void OnSnapshotAssembled(byte[] buffer, int length)
        {
            if (buffer == null || !SnapshotLocalState.TryFindLocal(new ReadOnlySpan<byte>(buffer, 0, length), _session.LocalEntityId, out EntityState local))
            {
                Array.Clear(_unlocked, 0, MAX_SKILLS);
                if (!_warnedNoLocal)
                {
                    _warnedNoLocal = true;
                    Debug.LogWarning($"{LOG_PREFIX} no local entity in the snapshot; all skills read locked (logged once)");
                }

                return;
            }

            for (int i = 0; i < _count; i++)
            {
                _unlocked[i] = local.Level >= _catalog.GetUnlockLevel(_ids[i]);
            }
        }

        /// <summary>Handler for <see cref="SkillCooldownSnapshot.MessageTypeId"/> (80-byte body).</summary>
        /// <param name="serverTick">The message's server tick (the stale-rule version).</param>
        /// <param name="body">The body without framing.</param>
        public void OnSkillCooldownSnapshot(uint serverTick, ReadOnlySpan<byte> body)
        {
            if (!SkillCooldownSnapshotCodec.TryReadBody(body, out SkillCooldownSnapshot snapshot))
            {
                WarnMalformed(ref _warnedMalformedSnapshot, "SkillCooldownSnapshot", body.Length);
                return;
            }

            for (int e = 0; e < SkillCooldownSnapshot.EntryCount; e++)
            {
                SkillCooldownEntry entry = snapshot.GetEntry(e);
                if (entry.SkillId == 0u)
                {
                    continue; // padding (0, 0)
                }

                int i = IndexOfKnown(entry.SkillId);
                if (i < 0)
                {
                    continue;
                }

                if (TryApplyServerExpiry(i, serverTick, entry.CooldownExpiryTick) && entry.CooldownExpiryTick != 0u)
                {
                    _unlocked[i] = true; // the server sends 0 for a locked skill
                }
            }
        }

        /// <summary>Handler for <see cref="SkillCooldownUpdate.MessageTypeId"/> (8-byte body).</summary>
        /// <param name="serverTick">The batch's server tick (the stale-rule version).</param>
        /// <param name="body">The body without framing.</param>
        public void OnSkillCooldownUpdate(uint serverTick, ReadOnlySpan<byte> body)
        {
            if (!SkillCooldownUpdateCodec.TryReadBody(body, out SkillCooldownUpdate update))
            {
                WarnMalformed(ref _warnedMalformedUpdate, "SkillCooldownUpdate", body.Length);
                return;
            }

            int i = IndexOfKnown(update.SkillId);
            if (i >= 0)
            {
                TryApplyServerExpiry(i, serverTick, update.CooldownExpiryTick);
            }
        }

        /// <summary>Handler for <see cref="SkillUnlockNotification.MessageTypeId"/> (4-byte body): the skill is unlocked at once.</summary>
        /// <param name="serverTick">The message's server tick (unused).</param>
        /// <param name="body">The body without framing.</param>
        public void OnSkillUnlockNotification(uint serverTick, ReadOnlySpan<byte> body)
        {
            if (!SkillUnlockNotificationCodec.TryReadBody(body, out SkillUnlockNotification message))
            {
                WarnMalformed(ref _warnedMalformedUnlock, "SkillUnlockNotification", body.Length);
                return;
            }

            int i = IndexOfKnown(message.SkillId.Value);
            if (i >= 0)
            {
                _unlocked[i] = true;
            }
        }

        /// <summary>
        /// Handler for <see cref="SkillCastResult.MessageTypeId"/> (28-byte body): raises <see cref="LocalCastResult"/> when
        /// the caster is the local player. Never sets a cooldown (the companion <see cref="SkillCooldownUpdate"/> does).
        /// </summary>
        /// <param name="serverTick">The batch's server tick (unused).</param>
        /// <param name="body">The body without framing.</param>
        public void OnSkillCastResult(uint serverTick, ReadOnlySpan<byte> body)
        {
            if (!SkillCastResultCodec.TryReadBody(body, out SkillCastResult result))
            {
                WarnMalformed(ref _warnedMalformedResult, "SkillCastResult", body.Length);
                return;
            }

            uint local = _session.LocalEntityId;
            if (local == 0u || result.CasterId != local)
            {
                return; // bystander copy of another caster's accepted cast
            }

            LocalCastResult?.Invoke(new SkillID(result.SkillId), result.CastAccepted, (SkillCastRejectionCode)result.RejectionCode);
        }

        /// <inheritdoc/>
        /// <remarks>Keeps the state from before the first prediction; a second <c>Predict</c> before a server value only
        /// moves the shown expiry. A skill outside the class list is ignored.</remarks>
        public void Predict(SkillID skillId, uint expiryTick)
        {
            int i = IndexOf(skillId);
            if (i < 0)
            {
                return;
            }

            if (!_predicting[i])
            {
                _predicting[i] = true;
                _prevHasData[i] = _hasData[i];
                _prevExpiry[i] = _expiry[i];
            }

            _expiry[i] = expiryTick;
            _hasData[i] = true;
        }

        /// <inheritdoc/>
        /// <remarks>Does nothing once a server value replaced the prediction, or without a prediction.</remarks>
        public void Revert(SkillID skillId)
        {
            int i = IndexOf(skillId);
            if (i < 0 || !_predicting[i])
            {
                return;
            }

            _predicting[i] = false;
            _hasData[i] = _prevHasData[i];
            _expiry[i] = _prevExpiry[i];
        }

        /// <inheritdoc/>
        /// <remarks>Clears unlocked flags, cooldown data, stored ticks and predictions (CR-CUI-20: Ready until the next snapshot).</remarks>
        public void OnZoneExit()
        {
            Array.Clear(_unlocked, 0, MAX_SKILLS);
            Array.Clear(_hasData, 0, MAX_SKILLS);
            Array.Clear(_expiry, 0, MAX_SKILLS);
            Array.Clear(_hasServerTick, 0, MAX_SKILLS);
            Array.Clear(_serverTick, 0, MAX_SKILLS);
            Array.Clear(_predicting, 0, MAX_SKILLS);
            Array.Clear(_prevHasData, 0, MAX_SKILLS);
            Array.Clear(_prevExpiry, 0, MAX_SKILLS);
        }

        private bool TryApplyServerExpiry(int i, uint serverTick, uint expiryTick)
        {
            if (_hasServerTick[i] && serverTick != _serverTick[i] && !StaleDiscardComparer.IsNewerVersion(_serverTick[i], serverTick))
            {
                return false; // older than the value already applied
            }

            _hasServerTick[i] = true;
            _serverTick[i] = serverTick;
            _expiry[i] = expiryTick;
            _hasData[i] = true;
            _predicting[i] = false; // a server value replaces the prediction
            return true;
        }

        private int IndexOf(SkillID skillId)
        {
            for (int i = 0; i < _count; i++)
            {
                if (_ids[i] == skillId)
                {
                    return i;
                }
            }

            return -1;
        }

        private int IndexOfKnown(uint rawSkillId)
        {
            int i = IndexOf(new SkillID(rawSkillId));
            if (i < 0 && !_warnedUnknownSkill)
            {
                _warnedUnknownSkill = true;
                Debug.LogWarning($"{LOG_PREFIX} ignoring skill id {rawSkillId}, not a skill of the local class (logged once)");
            }

            return i;
        }

        private static void WarnMalformed(ref bool warned, string messageName, int length)
        {
            if (warned)
            {
                return;
            }

            warned = true;
            Debug.LogWarning($"{LOG_PREFIX} ignoring a malformed {messageName} body ({length} bytes); logged once");
        }
    }
}
