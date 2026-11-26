using System;
using System.Collections.Generic;
using IronGrind.Currency;
using IronGrind.ItemDatabase;

namespace IronGrind.ServerLogic.ConsumableUse
{
    /// <summary>
    /// Per-character, per-type consumable cooldowns: one independent HP cooldown and one independent MP cooldown
    /// per character (consumable-use-system.md Rule 5.11-13, EC-7, EC-9; TR-cus-003; Consumable Use Story 002).
    /// <para>
    /// The duration comes from the caller (the consumed item's <c>ConsumableData.CooldownSeconds</c>); nothing is
    /// hardcoded here. A cooldown is active while <c>now &lt; expiry</c>, i.e. it is expired when the remaining time
    /// is &lt;= 0. State is not persisted. There is no notion of hotbar versus bag: every use path shares this
    /// state (EC-7). Time comes only from the injected clock.
    /// </para>
    /// <para>
    /// Not thread-safe and needs no locking: ADR-014 handles requests on the server tick, one at a time per
    /// character, so the cooldown check and the cooldown set never interleave. After a character's first entry no
    /// call allocates. Story 005 wires <see cref="ResetCharacter"/> (every zone entry, including same-zone
    /// reconnect, EC-9) and <see cref="NotifySessionEnded"/> (session end) into the composition root.
    /// </para>
    /// </summary>
    public sealed class ConsumableCooldowns
    {
        // Expiry times in clock seconds. NegativeInfinity means "no cooldown" for any clock value, including a
        // clock that reads zero or below (a reset or never-started type must never look active).
        private sealed class Expiries
        {
            public double Hp = double.NegativeInfinity;
            public double Mp = double.NegativeInfinity;
        }

        private readonly Func<double> _clockSeconds;
        private readonly Dictionary<CharacterID, Expiries> _byCharacter = new Dictionary<CharacterID, Expiries>();

        /// <summary>Creates the store.</summary>
        /// <param name="clockSeconds">
        /// Server seconds clock (the composition's shared clock, the same shape as the NPC shop request cache's),
        /// assumed non-decreasing; a backward step lengthens active cooldowns. Must not be null.
        /// </param>
        /// <exception cref="ArgumentNullException"><paramref name="clockSeconds"/> is null.</exception>
        public ConsumableCooldowns(Func<double> clockSeconds)
        {
            _clockSeconds = clockSeconds ?? throw new ArgumentNullException(nameof(clockSeconds));
        }

        /// <summary>
        /// Starts (or restarts, overwriting) the character's cooldown of the given type for
        /// <paramref name="cooldownSeconds"/>. Zero is allowed and leaves the cooldown inactive. Because a restart
        /// overwrites (and can shorten) an active cooldown, callers start a cooldown only after the
        /// <see cref="IsActive"/> gate has passed (Stories 003 / 004).
        /// </summary>
        /// <param name="charId">The character.</param>
        /// <param name="effectType">RestoreHP or RestoreMP.</param>
        /// <param name="cooldownSeconds">Finite and not negative.</param>
        /// <exception cref="ArgumentOutOfRangeException">Unsupported effect type, or a non-finite or negative duration.</exception>
        public void Start(CharacterID charId, EffectType effectType, float cooldownSeconds)
        {
            ValidateType(effectType);
            if (float.IsNaN(cooldownSeconds) || float.IsInfinity(cooldownSeconds) || cooldownSeconds < 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(cooldownSeconds), cooldownSeconds,
                    "Cooldown must be finite and not negative.");
            }

            if (!_byCharacter.TryGetValue(charId, out Expiries entry))
            {
                entry = new Expiries();
                _byCharacter.Add(charId, entry);
            }

            double expiry = _clockSeconds() + (double)cooldownSeconds;
            if (effectType == EffectType.RestoreHP)
            {
                entry.Hp = expiry;
            }
            else
            {
                entry.Mp = expiry;
            }
        }

        /// <summary>True while the cooldown has time left (<c>now &lt; expiry</c>). Unknown character: false.</summary>
        /// <param name="charId">The character.</param>
        /// <param name="effectType">RestoreHP or RestoreMP.</param>
        /// <exception cref="ArgumentOutOfRangeException">Unsupported effect type.</exception>
        public bool IsActive(CharacterID charId, EffectType effectType)
        {
            return Remaining(charId, effectType) > 0.0;
        }

        /// <summary>Seconds left on the cooldown, never negative. Unknown character: 0.</summary>
        /// <param name="charId">The character.</param>
        /// <param name="effectType">RestoreHP or RestoreMP.</param>
        /// <exception cref="ArgumentOutOfRangeException">Unsupported effect type.</exception>
        public double Remaining(CharacterID charId, EffectType effectType)
        {
            ValidateType(effectType);
            if (!_byCharacter.TryGetValue(charId, out Expiries entry))
            {
                return 0.0;
            }

            double expiry = effectType == EffectType.RestoreHP ? entry.Hp : entry.Mp;
            double left = expiry - _clockSeconds();
            return left > 0.0 ? left : 0.0;
        }

        /// <summary>
        /// Clears both cooldowns of one character at once (zone entry, EC-9). Other characters are untouched;
        /// an unknown character is a no-op. Called on a session (re)start by the consumable session listener (Story 005).
        /// </summary>
        /// <param name="charId">The character.</param>
        public void ResetCharacter(CharacterID charId)
        {
            if (_byCharacter.TryGetValue(charId, out Expiries entry))
            {
                entry.Hp = double.NegativeInfinity;
                entry.Mp = double.NegativeInfinity;
            }
        }

        /// <summary>Drops all state of the character (session end); later queries report inactive / 0. Called on slot release (logout, TTL expiry) by the consumable session listener (Story 005).</summary>
        /// <param name="charId">The character.</param>
        public void NotifySessionEnded(CharacterID charId)
        {
            _byCharacter.Remove(charId);
        }

        private static void ValidateType(EffectType effectType)
        {
            if (effectType != EffectType.RestoreHP && effectType != EffectType.RestoreMP)
            {
                throw new ArgumentOutOfRangeException(nameof(effectType), effectType, "Unsupported effect type.");
            }
        }
    }
}
