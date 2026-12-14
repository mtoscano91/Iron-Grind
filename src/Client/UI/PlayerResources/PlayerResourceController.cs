using System;
using IronGrind.CombatUI;
using UnityEngine.UIElements;

namespace IronGrind.UI.PlayerResources
{
    /// <summary>
    /// Shows the local player's HP and MP in a <see cref="PlayerResourceView"/> (hud.md CR-HUD-3 to CR-HUD-5; quick spec
    /// <c>player-resource-bars-2026-12-14</c>) and flashes the MP bar when a skill fails for lack of mana. Each tick compares
    /// the mirror's plain numbers with the shown ones and touches the view only when something changed.
    /// </summary>
    /// <example>
    /// <code>
    /// var bars = new PlayerResourceController(composition.Resources, composition.Death);
    /// composition.MpBarFlash.SetTarget(bars);
    /// bars.Attach(hudRoot);       // every frame is fine: does nothing while already attached
    /// bars.Tick(Time.unscaledDeltaTime, reduceMotion);
    /// </code>
    /// </example>
    public sealed class PlayerResourceController : IMpBarFlashSink, IDisposable
    {
        /// <summary>HP is critical at this part of the maximum or below (hud.md F-HUD-4; not a tuning knob).</summary>
        public const float HP_CRITICAL_THRESHOLD = 0.30f;

        /// <summary>Time the critical border stays on, then off: one full pulse takes 0.5 s (2 Hz, hud.md CR-HUD-4).</summary>
        public const float CRITICAL_PULSE_HALF_PERIOD_S = 0.25f;

        private const float MS_PER_SECOND = 1000f;

        private readonly ILocalResourceView _resources;
        private readonly ILocalDeathStateView _death;
        private readonly PlayerResourceView _view = new PlayerResourceView();
        private int _hp;
        private int _maxHp;
        private int _mp;
        private int _maxMp;
        private float _pulseTime;
        private float _flashLeft;

        /// <summary>Creates the controller and its view (not attached yet).</summary>
        /// <param name="resources">The local player's HP and MP.</param>
        /// <param name="death">The local death state; HP shows 0 while dead or respawning.</param>
        /// <exception cref="ArgumentNullException">Any argument is null.</exception>
        public PlayerResourceController(ILocalResourceView resources, ILocalDeathStateView death)
        {
            _resources = resources ?? throw new ArgumentNullException(nameof(resources));
            _death = death ?? throw new ArgumentNullException(nameof(death));
        }

        /// <summary>The view (tests).</summary>
        public PlayerResourceView View => _view;

        /// <summary>
        /// Puts the panel under <paramref name="root"/>, behind everything else there; moves it when the HUD document was rebuilt.
        /// </summary>
        /// <param name="root">The safe-area root of the HUD; null is ignored.</param>
        public void Attach(VisualElement root)
        {
            if (root != null && _view.Root.parent != root)
            {
                root.Insert(0, _view.Root);
            }
        }

        /// <summary>Updates the bars, the low-health pulse and the MP flash.</summary>
        /// <param name="deltaSeconds">Time since the last tick.</param>
        /// <param name="reduceMotion">True moves the bars at once and keeps the low-health border lit.</param>
        public void Tick(float deltaSeconds, bool reduceMotion)
        {
            bool dead = _death.IsDeadOrRespawning;
            int maxHp = _resources.MaxHP;
            int hp = dead ? 0 : _resources.CurrentHP;
            if (hp != _hp || maxHp != _maxHp)
            {
                // Damage slides; healing, and emptying on zone exit, show at once (hud.md Bar Fill Animation).
                bool damage = maxHp > 0 && PlayerResourceBar.FillOf(hp, maxHp) < _view.Hp.Fill;
                _view.Hp.Set(hp, maxHp, reduceMotion || !damage);
                _hp = hp;
                _maxHp = maxHp;
            }

            int mp = _resources.CurrentMP;
            int maxMp = _resources.MaxMP;
            if (mp != _mp || maxMp != _maxMp)
            {
                // Zone entry and exit are not a change of mana: no slide from or to an unknown value.
                _view.Mp.Set(mp, maxMp, reduceMotion || _maxMp <= 0 || maxMp <= 0);
                _mp = mp;
                _maxMp = maxMp;
            }

            TickCritical(deltaSeconds, reduceMotion, !dead && IsCritical(hp, maxHp));
            if (_flashLeft > 0f)
            {
                _flashLeft -= deltaSeconds;
                _view.SetMpFlash(_flashLeft > 0f);
            }
        }

        /// <summary>True when health is low enough for the alert look (hud.md F-HUD-4); false while the maximum is unknown.</summary>
        /// <param name="hp">Current HP.</param>
        /// <param name="maxHp">Maximum HP.</param>
        /// <returns>True at 30% or below.</returns>
        public static bool IsCritical(int hp, int maxHp) => maxHp > 0 && (float)hp / maxHp <= HP_CRITICAL_THRESHOLD;

        /// <inheritdoc/>
        /// <remarks>A flash during a flash starts it again. Ends in the <see cref="Tick"/> that reaches the duration.</remarks>
        public void FlashMpBar(int durationMs)
        {
            _flashLeft = durationMs / MS_PER_SECOND;
            _view.SetMpFlash(_flashLeft > 0f);
        }

        /// <summary>Removes the panel from the HUD.</summary>
        public void Dispose()
        {
            _view.Root.RemoveFromHierarchy();
        }

        private void TickCritical(float deltaSeconds, bool reduceMotion, bool critical)
        {
            if (!critical)
            {
                _pulseTime = 0f;
                _view.SetCritical(false, false);
                return;
            }

            // Lit in the tick it turns critical, then half a period off, and so on.
            _pulseTime = _view.IsCritical ? (_pulseTime + deltaSeconds) % (2f * CRITICAL_PULSE_HALF_PERIOD_S) : 0f;
            _view.SetCritical(true, reduceMotion || _pulseTime < CRITICAL_PULSE_HALF_PERIOD_S);
        }
    }
}
