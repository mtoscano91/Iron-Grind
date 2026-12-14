using System;
using IronGrind.Client.Entities;
using IronGrind.CombatUI;
using UnityEngine.UIElements;

namespace IronGrind.UI.TargetFrame
{
    /// <summary>
    /// Shows the selected mob's name and health in a <see cref="TargetFrameView"/> (hud.md CR-HUD-11; quick spec
    /// <c>target-frame-2026-12-14</c>). Polled once per frame; touches the view only when a shown value changed.
    /// </summary>
    /// <example>
    /// <code>
    /// var frame = new TargetFrameController(targets, entities, death, catalog.GetMobName, () => sender.SendSetTarget(0u));
    /// frame.Attach(hudRoot);       // every frame is fine: does nothing while already attached
    /// frame.Tick(reduceMotion);
    /// </code>
    /// </example>
    public sealed class TargetFrameController : IDisposable
    {
        private readonly ILocalTargetView _targets;
        private readonly IClientEntityRegistry _entities;
        private readonly ILocalDeathStateView _death;
        private readonly Func<ushort, string> _mobName;
        private readonly TargetFrameView _view;
        private uint _shownId;
        private int _shownHp;
        private int _shownMaxHp;

        /// <summary>Creates the controller and its view (not attached yet).</summary>
        /// <param name="targets">The local player's target.</param>
        /// <param name="entities">The client's entities (health, mob type).</param>
        /// <param name="death">The local death state; the frame is hidden while dead or respawning.</param>
        /// <param name="mobName">Display name of a mob type.</param>
        /// <param name="deselect">Called on a tap; clears the target.</param>
        /// <exception cref="ArgumentNullException">Any argument is null.</exception>
        public TargetFrameController(ILocalTargetView targets, IClientEntityRegistry entities, ILocalDeathStateView death,
            Func<ushort, string> mobName, Action deselect)
        {
            _targets = targets ?? throw new ArgumentNullException(nameof(targets));
            _entities = entities ?? throw new ArgumentNullException(nameof(entities));
            _death = death ?? throw new ArgumentNullException(nameof(death));
            _mobName = mobName ?? throw new ArgumentNullException(nameof(mobName));
            _view = new TargetFrameView(deselect ?? throw new ArgumentNullException(nameof(deselect)));
        }

        /// <summary>The view (tests).</summary>
        public TargetFrameView View => _view;

        /// <summary>Puts the frame under <paramref name="root"/>; moves it when the HUD document was rebuilt.</summary>
        /// <param name="root">The safe-area root of the HUD; null is ignored.</param>
        public void Attach(VisualElement root)
        {
            if (root != null && _view.Root.parent != root)
            {
                root.Add(_view.Root);
            }
        }

        /// <summary>Updates the frame from the current target.</summary>
        /// <param name="reduceMotion">True shows the frame without the slide.</param>
        public void Tick(bool reduceMotion)
        {
            uint id = _targets.HostileTargetId;
            if (id == 0u || _death.IsDeadOrRespawning || !_entities.TryGet(id, out ClientEntity entity) || entity.IsDead)
            {
                _shownId = 0u;
                _view.Hide();
                return;
            }

            if (id != _shownId)
            {
                _view.SetName(_mobName(entity.MobTypeId));
                _view.SetHealth(entity.CurrentHP, entity.MaxHP);
            }
            else if (entity.CurrentHP != _shownHp || entity.MaxHP != _shownMaxHp)
            {
                _view.SetHealth(entity.CurrentHP, entity.MaxHP);
            }

            _shownId = id;
            _shownHp = entity.CurrentHP;
            _shownMaxHp = entity.MaxHP;
            _view.Show(reduceMotion);
        }

        /// <summary>Removes the frame from the HUD.</summary>
        public void Dispose()
        {
            _shownId = 0u;
            _view.Hide();
            _view.Root.RemoveFromHierarchy();
        }
    }
}
