using IronGrind.Networking;

namespace IronGrind.CombatUI
{
    /// <summary>Sends the edited layout to the server as <c>SetActionBarLayout</c> (Combat UI Story 004).</summary>
    public interface IActionBarLayoutSender
    {
        /// <summary>Sends <paramref name="layout"/>.</summary>
        void SendLayout(in ActionBarLayout layout);
    }
}
