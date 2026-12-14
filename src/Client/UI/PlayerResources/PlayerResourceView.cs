using UnityEngine.UIElements;

namespace IronGrind.UI.PlayerResources
{
    /// <summary>
    /// The player's HP and MP panel (quick spec <c>player-resource-bars-2026-12-14</c>). Built in code; styled by the
    /// <c>player-resources</c> and <c>resource-bar</c> classes of <c>USS_CombatUI.uss</c>. Touches pass through it.
    /// </summary>
    public sealed class PlayerResourceView
    {
        /// <summary>Modifier on the HP bar at low health: red fill.</summary>
        public const string CLASS_CRITICAL = "resource-bar--critical";

        /// <summary>Modifier on the HP bar while its border is lit.</summary>
        public const string CLASS_ALERT_BORDER = "resource-bar--alert-border";

        /// <summary>Modifier on the MP bar while it flashes.</summary>
        public const string CLASS_FLASH = "resource-bar--flash";

        /// <summary>Builds the panel with two empty bars.</summary>
        public PlayerResourceView()
        {
            Root = new VisualElement { name = "PlayerResources", pickingMode = PickingMode.Ignore };
            Root.AddToClassList("player-resources");
            Hp = new PlayerResourceBar("PlayerHpBar", "resource-bar--hp");
            Mp = new PlayerResourceBar("PlayerMpBar", "resource-bar--mp");
            Root.Add(Hp.Root);
            Root.Add(Mp.Root);
        }

        /// <summary>The element to add to the HUD root.</summary>
        public VisualElement Root { get; }

        /// <summary>The HP bar.</summary>
        public PlayerResourceBar Hp { get; }

        /// <summary>The MP bar.</summary>
        public PlayerResourceBar Mp { get; }

        /// <summary>True while the HP bar shows low health.</summary>
        public bool IsCritical { get; private set; }

        /// <summary>True while the HP bar's border is lit.</summary>
        public bool IsAlertBorderLit { get; private set; }

        /// <summary>True while the MP bar flashes.</summary>
        public bool IsMpFlashing { get; private set; }

        /// <summary>Sets the low-health look.</summary>
        /// <param name="critical">True for the red fill.</param>
        /// <param name="borderLit">True for the red border.</param>
        internal void SetCritical(bool critical, bool borderLit)
        {
            if (critical != IsCritical)
            {
                IsCritical = critical;
                Hp.Root.EnableInClassList(CLASS_CRITICAL, critical);
            }

            if (borderLit != IsAlertBorderLit)
            {
                IsAlertBorderLit = borderLit;
                Hp.Root.EnableInClassList(CLASS_ALERT_BORDER, borderLit);
            }
        }

        /// <summary>Starts or ends the MP flash.</summary>
        /// <param name="flashing">True while flashing.</param>
        internal void SetMpFlash(bool flashing)
        {
            if (flashing != IsMpFlashing)
            {
                IsMpFlashing = flashing;
                Mp.Root.EnableInClassList(CLASS_FLASH, flashing);
            }
        }
    }
}
