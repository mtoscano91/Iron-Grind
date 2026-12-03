using UnityEngine;
using UnityEngine.UIElements;
using IronGrind.CombatUI;

namespace IronGrind.UI.CombatUI
{
    /// <summary>
    /// The visual tree of one action slot (action-bar.md Component Inventory, States table): icon, cooldown arc,
    /// whole-second countdown, lock, potion tier chip, stock badge and the ready rim flash. Writes only on change.
    /// </summary>
    /// <remarks>
    /// Built into the slot element from the UXML (<c>Slot0</c>–<c>Slot7</c>). Story 007b adds the feedback overlays (red /
    /// purple tint, red outline, <see cref="SilencedXElement"/>), driven by <see cref="SlotFeedbackAnimator"/>; Story 008 adds
    /// the long-press <see cref="LongPressRingElement"/> (last child, drawn just outside the slot). Every child is
    /// <see cref="PickingMode.Ignore"/>; the slot element itself stays pickable for the taps of Story 007b. State looks are
    /// USS classes (<c>action-slot--empty</c>, <c>--locked</c>, <c>--ready</c>, <c>--cooldown</c>, <c>--out-of-stock</c>,
    /// <c>--out-of-stock-cooldown</c>) in <c>USS_CombatUI.uss</c>.
    /// </remarks>
    public sealed class ActionSlotView
    {
        internal const string CLASS_SLOT = "action-slot";
        internal const string CLASS_EMPTY = "action-slot--empty";
        internal const string CLASS_LOCKED = "action-slot--locked";
        internal const string CLASS_READY = "action-slot--ready";
        internal const string CLASS_COOLDOWN = "action-slot--cooldown";
        internal const string CLASS_OUT_OF_STOCK = "action-slot--out-of-stock";
        internal const string CLASS_OUT_OF_STOCK_COOLDOWN = "action-slot--out-of-stock-cooldown";
        internal const string CLASS_STOCK_LOW = "action-slot__stock--low";
        internal const string CLASS_ICON_PLACEHOLDER = "action-slot__icon--placeholder";
        internal const string CLASS_FLASH_ON = "action-slot__flash--on";
        internal const string CLASS_TINT_RED = "action-slot__tint--red";
        internal const string CLASS_TINT_PURPLE = "action-slot__tint--purple";
        internal const string CLASS_OUTLINE_ON = "action-slot__outline--on";
        internal const string CLASS_TINT_BRIGHT = "action-slot__tint--bright";

        private const int CACHED_NUMBER_COUNT = 1000;   // countdowns and stock up to 999 never allocate
        private static readonly string[] NumberStrings = BuildNumberStrings();

        private readonly VisualElement _root;
        private readonly VisualElement _icon;
        private readonly CooldownArcElement _arc;
        private readonly Label _countdown;
        private readonly LockGlyphElement _lock;
        private readonly Label _tierChip;
        private readonly Label _stockBadge;
        private readonly VisualElement _flash;
        private readonly VisualElement _tint;
        private readonly VisualElement _outline;
        private readonly SilencedXElement _silencedX;
        private readonly LongPressRingElement _ring;
        private readonly IVisualElementScheduledItem _flashOffItem;

        private ActionSlotVisualState _renderedBase = (ActionSlotVisualState)255;
        private int _renderedCountdown = -1;
        private int _renderedStock = int.MinValue;
        private bool _arcVisible = true;
        private string _renderedTier;

        /// <summary>Builds the children inside <paramref name="slotRoot"/>.</summary>
        public ActionSlotView(VisualElement slotRoot, Color arcColor)
        {
            _root = slotRoot;
            _root.AddToClassList(CLASS_SLOT);

            _icon = Leaf(new VisualElement(), "action-slot__icon");
            _arc = new CooldownArcElement { ArcColor = arcColor };
            _arc.AddToClassList("action-slot__arc");
            _countdown = Leaf(new Label(), "action-slot__countdown");
            _lock = new LockGlyphElement();
            _lock.AddToClassList("action-slot__lock");
            _tierChip = Leaf(new Label(), "action-slot__tier");
            _stockBadge = Leaf(new Label(), "action-slot__stock");
            _flash = Leaf(new VisualElement(), "action-slot__flash");
            _tint = Leaf(new VisualElement(), "action-slot__tint");
            _outline = Leaf(new VisualElement(), "action-slot__outline");
            _silencedX = new SilencedXElement();
            _silencedX.AddToClassList("action-slot__silenced-x");
            _ring = new LongPressRingElement();
            _ring.AddToClassList("action-slot__ring");

            _root.Add(_icon);
            _root.Add(_tint);
            _root.Add(_arc);
            _root.Add(_countdown);
            _root.Add(_lock);
            _root.Add(_tierChip);
            _root.Add(_stockBadge);
            _root.Add(_flash);
            _root.Add(_outline);
            _root.Add(_silencedX);
            _root.Add(_ring);

            _flashOffItem = _root.schedule.Execute(() => _flash.RemoveFromClassList(CLASS_FLASH_ON));
            _flashOffItem.Pause();

            SetArcVisible(false);
        }

        /// <summary>The slot element (tap target in Story 007b).</summary>
        public VisualElement Root => _root;

        /// <summary>Stops the pending flash-off item (presenter re-wire).</summary>
        public void Dispose() => _flashOffItem.Pause();

        internal Label Countdown => _countdown;
        internal Label TierChip => _tierChip;
        internal Label StockBadge => _stockBadge;
        internal LockGlyphElement LockGlyph => _lock;
        internal VisualElement Icon => _icon;
        internal VisualElement Flash => _flash;

        /// <summary>Red / purple fill flash overlay (Story 007b).</summary>
        internal VisualElement Tint => _tint;

        /// <summary>Red outline overlay (blocked tap, Story 007b).</summary>
        internal VisualElement Outline => _outline;

        /// <summary>The <c>Silenced</c> X overlay (Story 007b).</summary>
        internal SilencedXElement SilencedX => _silencedX;

        /// <summary>The arc element (tests and harness measurements).</summary>
        public CooldownArcElement Arc => _arc;

        /// <summary>The long-press progress ring (Story 008; tests and harness measurements).</summary>
        public LongPressRingElement Ring => _ring;

        /// <summary>Sets the long-press ring fill (0 hides it); repaints only on change (Story 008 AC-1).</summary>
        public void SetRingProgress(float progress) => _ring.Progress = progress;

        /// <summary>Sets the icon; null shows the placeholder look.</summary>
        public void SetIcon(Sprite icon)
        {
            if (icon != null)
            {
                _icon.style.backgroundImage = new StyleBackground(icon);
                _icon.RemoveFromClassList(CLASS_ICON_PLACEHOLDER);
            }
            else
            {
                _icon.style.backgroundImage = StyleKeyword.None;
                _icon.AddToClassList(CLASS_ICON_PLACEHOLDER);
            }
        }

        /// <summary>Sets the potion tier chip ("S" / "M" / "L"); null or empty hides it.</summary>
        public void SetTier(string tier)
        {
            if (tier == _renderedTier)
            {
                return;
            }

            _renderedTier = tier;
            bool show = !string.IsNullOrEmpty(tier);
            _tierChip.text = show ? tier : string.Empty;
            _tierChip.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
        }

        /// <summary>Sets the stock badge; a negative value hides it (skills, empty slots). Red at 1 (AC-AB-04).</summary>
        public void SetStock(int stock)
        {
            if (stock == _renderedStock)
            {
                return;
            }

            _renderedStock = stock;
            if (stock < 0)
            {
                _stockBadge.style.display = DisplayStyle.None;
                return;
            }

            _stockBadge.style.display = DisplayStyle.Flex;
            _stockBadge.text = NumberText(stock);
            _stockBadge.EnableInClassList(CLASS_STOCK_LOW, stock == 1);
        }

        /// <summary>
        /// Applies the slot's base state (the bar-wide Disabled look is on the bar), countdown seconds and arc fraction.
        /// </summary>
        public void SetState(ActionSlotVisualState baseState, int countdownSeconds, float arcFraction)
        {
            if (baseState != _renderedBase)
            {
                _renderedBase = baseState;
                _root.EnableInClassList(CLASS_EMPTY, baseState == ActionSlotVisualState.Empty);
                _root.EnableInClassList(CLASS_LOCKED, baseState == ActionSlotVisualState.Locked);
                _root.EnableInClassList(CLASS_READY, baseState == ActionSlotVisualState.Ready);
                _root.EnableInClassList(CLASS_COOLDOWN, baseState == ActionSlotVisualState.OnCooldown);
                _root.EnableInClassList(CLASS_OUT_OF_STOCK, baseState == ActionSlotVisualState.OutOfStock);
                _root.EnableInClassList(CLASS_OUT_OF_STOCK_COOLDOWN,
                    baseState == ActionSlotVisualState.OutOfStockOnCooldown);
                _lock.style.display = baseState == ActionSlotVisualState.Locked ? DisplayStyle.Flex : DisplayStyle.None;
            }

            bool cooling = (baseState == ActionSlotVisualState.OnCooldown
                            || baseState == ActionSlotVisualState.OutOfStockOnCooldown) && arcFraction > 0f;
            SetArcVisible(cooling);
            if (cooling)
            {
                _arc.Fraction = arcFraction;
            }

            int seconds = cooling ? countdownSeconds : 0;
            if (seconds != _renderedCountdown)
            {
                _renderedCountdown = seconds;
                _countdown.text = seconds > 0 ? NumberText(seconds) : string.Empty;
                _countdown.style.display = seconds > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }

        /// <summary>One white rim flash for <paramref name="durationMs"/> (cooldown ended / restock, action-bar.md).</summary>
        public void FlashReady(int durationMs)
        {
            _flash.AddToClassList(CLASS_FLASH_ON);
            _flashOffItem.ExecuteLater(durationMs);
        }

        private void SetArcVisible(bool visible)
        {
            if (visible == _arcVisible)
            {
                return;
            }

            _arcVisible = visible;
            _arc.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            if (!visible)
            {
                _arc.Fraction = 0f;
            }
        }

        private static T Leaf<T>(T element, string className) where T : VisualElement
        {
            element.pickingMode = PickingMode.Ignore;
            element.AddToClassList(className);
            return element;
        }

        private static string NumberText(int value) =>
            value >= 0 && value < CACHED_NUMBER_COUNT ? NumberStrings[value] : value.ToString(System.Globalization.CultureInfo.InvariantCulture);

        private static string[] BuildNumberStrings()
        {
            var strings = new string[CACHED_NUMBER_COUNT];
            for (int i = 0; i < CACHED_NUMBER_COUNT; i++)
            {
                strings[i] = i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }

            return strings;
        }
    }
}
