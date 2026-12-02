namespace IronGrind.UI.CombatUI
{
    /// <summary>
    /// The single replacing action bar toast (Combat UI Story 007b AC-5; action-bar.md Toast Notification): a new toast
    /// replaces the showing one and restarts the timer (no queue); it hides at exactly show time + duration. Pure; the
    /// presenter mirrors it onto the label.
    /// </summary>
    public sealed class ToastState
    {
        /// <summary>The text showing (or last shown).</summary>
        public string Text { get; private set; } = string.Empty;

        /// <summary>True while the toast is visible.</summary>
        public bool IsVisible { get; private set; }

        /// <summary>When the toast hides (ms, same clock as <see cref="Show"/>).</summary>
        public double HideAtMs { get; private set; }

        /// <summary>Shows <paramref name="text"/> for <paramref name="durationMs"/> from <paramref name="nowMs"/>.</summary>
        public void Show(string text, double nowMs, int durationMs)
        {
            Text = text ?? string.Empty;
            HideAtMs = nowMs + durationMs;
            IsVisible = true;
        }

        /// <summary>Hides the toast once <paramref name="nowMs"/> reaches <see cref="HideAtMs"/>.</summary>
        /// <returns>True when this call hid it.</returns>
        public bool Tick(double nowMs)
        {
            if (!IsVisible || nowMs < HideAtMs)
            {
                return false;
            }

            IsVisible = false;
            return true;
        }

        /// <summary>Hides at once (presenter shutdown).</summary>
        public void Hide() => IsVisible = false;
    }
}
