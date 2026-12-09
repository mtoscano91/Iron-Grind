using System;
using IronGrind.UI.CombatUI;
using UnityEngine;

namespace IronGrind.Client.Composition
{
    /// <summary>
    /// MonoBehaviour shell around one <see cref="ClientComposition"/> (Client State Mirror Story 012): ticks it every frame
    /// and disposes it on destroy. The execution order is lower than the default so the tick (session update, dispatcher
    /// drain, mirror ticks) runs before <see cref="SkillBarPresenter"/>'s <c>Update</c>.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public sealed class ClientCompositionRoot : MonoBehaviour
    {
        private ClientComposition _composition;

        /// <summary>
        /// Hands the shell its composition and wires <paramref name="presenter"/> to it. Call once.
        /// </summary>
        /// <param name="composition">The built composition; the shell disposes it on destroy.</param>
        /// <param name="presenter">The action bar presenter to wire.</param>
        /// <exception cref="ArgumentNullException">An argument is null.</exception>
        /// <exception cref="InvalidOperationException">Attach was already called.</exception>
        public void Attach(ClientComposition composition, SkillBarPresenter presenter)
        {
            if (composition == null) throw new ArgumentNullException(nameof(composition));
            if (presenter == null) throw new ArgumentNullException(nameof(presenter));
            if (_composition != null)
            {
                throw new InvalidOperationException("ClientCompositionRoot already has a composition.");
            }

            composition.WirePresenter(presenter);
            _composition = composition;
        }

        private void Update()
        {
            // Unscaled, like the presenter: potion cooldowns keep running at timeScale 0.
            _composition?.Tick(Time.unscaledDeltaTime);
        }

        private void OnDestroy()
        {
            _composition?.Dispose();
            _composition = null;
        }
    }
}
