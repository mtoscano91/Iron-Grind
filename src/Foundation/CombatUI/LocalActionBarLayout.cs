using System;
using IronGrind.Networking;

namespace IronGrind.CombatUI
{
    /// <summary>Where the last <see cref="LocalActionBarLayout"/> change came from.</summary>
    public enum ActionBarLayoutChangeSource : byte
    {
        /// <summary>No change yet (the layout is the server view's layout at construction).</summary>
        None = 0,

        /// <summary>A local edit on this client (expand / collapse, later a binding).</summary>
        Local = 1,

        /// <summary>A layout from the server view (zone entry push or a correction).</summary>
        Server = 2,
    }

    /// <summary>
    /// The client's working copy of the action bar layout (Combat UI Story 007): local edits apply at once, and every
    /// layout from the server view replaces the copy (quick spec rule 5, full-state replace). The tap pipeline and the
    /// presenter both read this view, so an expanded S5–S8 accepts taps before any server echo.
    /// </summary>
    /// <remarks>
    /// Raises <see cref="LayoutChanged"/> after every change, synchronously; read <see cref="LastChangeSource"/> inside
    /// the handler to tell a local edit (animate) from a server layout (apply without animation). Not thread-safe.
    /// Dispose to unsubscribe from the server view.
    /// </remarks>
    public sealed class LocalActionBarLayout : ILocalActionBarView, IDisposable
    {
        private readonly ILocalActionBarView _server;
        private ActionBarLayout _layout;
        private bool _disposed;

        /// <summary>Creates the copy from the server view's current layout.</summary>
        /// <exception cref="ArgumentNullException"><paramref name="server"/> is null.</exception>
        public LocalActionBarLayout(ILocalActionBarView server)
        {
            _server = server ?? throw new ArgumentNullException(nameof(server));
            _layout = server.Layout;
            _server.LayoutChanged += OnServerLayoutChanged;
        }

        /// <inheritdoc />
        public ActionBarLayout Layout => _layout;

        /// <summary>Where the last change came from; <see cref="ActionBarLayoutChangeSource.None"/> before any change.</summary>
        public ActionBarLayoutChangeSource LastChangeSource { get; private set; }

        /// <inheritdoc />
        public event Action LayoutChanged;

        /// <summary>
        /// Sets the expanded flag locally (CR-CUI-7 / CR-CUI-9). Returns false and raises nothing when the flag already
        /// has that value.
        /// </summary>
        public bool SetExpanded(bool expanded)
        {
            if (_layout.BarIsExpanded == expanded)
            {
                return false;
            }

            ActionBarLayout l = _layout;
            _layout = new ActionBarLayout(l[0], l[1], l[2], l[3], l[4], l[5], l[6], l[7], expanded);
            Raise(ActionBarLayoutChangeSource.Local);
            return true;
        }

        /// <summary>
        /// Binds <paramref name="slot"/> to slot <paramref name="index"/> locally (binding menu, Combat UI Story 008;
        /// CR-CUI-12). Returns false and raises nothing when the slot already holds it; the caller sends the layout
        /// (<c>ActionBarTapPipeline.OnLocalLayoutEdited</c>) only on true.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is outside 0 to
        /// <see cref="ActionBarLayout.SLOT_COUNT"/> − 1.</exception>
        public bool SetSlot(int index, ActionSlot slot)
        {
            if (index < 0 || index >= ActionBarLayout.SLOT_COUNT)
            {
                throw new ArgumentOutOfRangeException(nameof(index), index, "Slot index must be 0-7.");
            }

            ActionBarLayout l = _layout;
            if (l[index].Equals(slot))
            {
                return false;
            }

            _layout = new ActionBarLayout(
                index == 0 ? slot : l[0], index == 1 ? slot : l[1], index == 2 ? slot : l[2], index == 3 ? slot : l[3],
                index == 4 ? slot : l[4], index == 5 ? slot : l[5], index == 6 ? slot : l[6], index == 7 ? slot : l[7],
                l.BarIsExpanded);
            Raise(ActionBarLayoutChangeSource.Local);
            return true;
        }

        /// <summary>Unsubscribes from the server view. Later server changes are ignored.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _server.LayoutChanged -= OnServerLayoutChanged;
        }

        private void OnServerLayoutChanged()
        {
            // Always raised, even when equal to the local copy: the pipeline must cancel a pending send (rule 5).
            _layout = _server.Layout;
            Raise(ActionBarLayoutChangeSource.Server);
        }

        private void Raise(ActionBarLayoutChangeSource source)
        {
            LastChangeSource = source;
            LayoutChanged?.Invoke();
        }
    }
}
