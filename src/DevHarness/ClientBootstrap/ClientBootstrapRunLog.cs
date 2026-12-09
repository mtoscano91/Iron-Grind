using System;
using System.Collections.Generic;
using System.Globalization;
using IronGrind.CharacterStats;
using IronGrind.Client.Composition;
using IronGrind.Client.Session;
using IronGrind.CombatUI;
using IronGrind.Networking;
using IronGrind.SkillSystem;

namespace IronGrind.DevHarness.ClientBootstrap
{
    /// <summary>
    /// Editor-only Console log for the Client State Mirror Story 013 manual run: what the client received, with the
    /// extrapolated client tick, so the evidence can be read from the Console. Logs cast results, item-use rejections,
    /// every change of a skill's cooldown expiry tick, the first frame the client tick reaches that expiry ("cooldown
    /// over", with the previous frame's tick to tell a late clock from a slow frame), HP and MP changes, bag total changes, every server layout message ("server layout") and every change of the bar
    /// the player sees ("bar layout", local edits included). Polled once per frame while the session is Entered; it
    /// changes nothing.
    /// </summary>
    public sealed class ClientBootstrapRunLog : IDisposable
    {
        private readonly ClientComposition _composition;
        private readonly ClientZoneSession _session;
        private readonly SkillID[] _skills;
        private readonly ItemID[] _items;
        private readonly Action<string> _log;
        private readonly uint[] _lastExpiry;
        private readonly bool[] _over;
        private readonly int[] _lastBag;
        private readonly Func<ILocalActionBarView> _localBar;
        private ActionBarLayout _lastBar;
        private bool _hasBar;
        private int _lastHp = -1;
        private int _lastMp = -1;
        private uint _previousTick;
        private bool _disposed;

        /// <summary>Subscribes to the composition's local cast results and item-use rejections.</summary>
        /// <param name="composition">The client composition to watch.</param>
        /// <param name="session">Its zone session (polling runs only while Entered).</param>
        /// <param name="skills">The local class's skills to watch for cooldown changes.</param>
        /// <param name="items">The items whose bag totals are watched.</param>
        /// <param name="localBar">Returns the presenter's local bar (null before the presenter is wired).</param>
        /// <param name="log">The harness log sink (one line per event).</param>
        public ClientBootstrapRunLog(ClientComposition composition, ClientZoneSession session, IReadOnlyList<SkillID> skills,
            IReadOnlyList<ItemID> items, Func<ILocalActionBarView> localBar, Action<string> log)
        {
            _composition = composition ?? throw new ArgumentNullException(nameof(composition));
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _log = log ?? throw new ArgumentNullException(nameof(log));
            _localBar = localBar ?? throw new ArgumentNullException(nameof(localBar));
            _skills = Copy(skills ?? throw new ArgumentNullException(nameof(skills)));
            _items = Copy(items ?? throw new ArgumentNullException(nameof(items)));
            _lastExpiry = new uint[_skills.Length];
            _over = new bool[_skills.Length];
            // No cooldown known yet (expiry 0): nothing to report as "over" until an expiry is received.
            for (int i = 0; i < _over.Length; i++)
            {
                _over[i] = true;
            }

            _lastBag = new int[_items.Length];
            _composition.Skills.LocalCastResult += OnCastResult;
            _composition.Inventory.LocalUseItemRejected += OnUseItemRejected;
            _composition.Layout.LayoutChanged += OnServerLayout;
        }

        /// <summary>Logs what changed since the last frame. Call once per frame, after the composition's tick.</summary>
        public void Tick()
        {
            if (_disposed || _session.State != ClientZoneSessionState.Entered)
            {
                return;
            }

            uint tick = _composition.TickClock.CurrentTick;
            for (int i = 0; i < _skills.Length; i++)
            {
                TickSkill(i, tick);
            }

            int hp = _composition.Resources.CurrentHP;
            if (hp != _lastHp)
            {
                _log("hp " + Num(_lastHp) + " -> " + Num(hp) + " / " + Num(_composition.Resources.MaxHP) + " clientTick=" + Num(tick));
                _lastHp = hp;
            }

            for (int i = 0; i < _items.Length; i++)
            {
                int total = _composition.Inventory.GetBagTotal(_items[i]);
                if (total != _lastBag[i])
                {
                    _log("bag item=" + Num(_items[i].RawValue) + " total " + Num(_lastBag[i]) + " -> " + Num(total) + " clientTick=" + Num(tick));
                    _lastBag[i] = total;
                }
            }

            ILocalActionBarView bar = _localBar();
            if (bar != null && (!_hasBar || bar.Layout != _lastBar))
            {
                _log("bar layout " + Describe(bar.Layout) + " clientTick=" + Num(tick));
                _lastBar = bar.Layout;
                _hasBar = true;
            }

            int mp = _composition.Resources.CurrentMP;
            if (mp != _lastMp)
            {
                _log("mp " + Num(_lastMp) + " -> " + Num(mp) + " / " + Num(_composition.Resources.MaxMP) + " clientTick=" + Num(tick));
                _lastMp = mp;
            }

            _previousTick = tick;
        }

        /// <summary>Unsubscribes. Idempotent.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _composition.Skills.LocalCastResult -= OnCastResult;
            _composition.Inventory.LocalUseItemRejected -= OnUseItemRejected;
            _composition.Layout.LayoutChanged -= OnServerLayout;
        }

        private void TickSkill(int i, uint tick)
        {
            uint expiry = _composition.Skills.GetCooldownExpiryTick(_skills[i]);
            if (expiry != _lastExpiry[i])
            {
                int remaining = unchecked((int)(expiry - tick));
                _log("cooldown skill=" + Num(_skills[i].Value) + " expiry=" + Num(expiry) + " clientTick=" + Num(tick)
                     + " remaining=" + Num(remaining) + " ticks");
                _lastExpiry[i] = expiry;
                _over[i] = remaining <= 0;
                return;
            }

            if (!_over[i] && unchecked((int)(tick - expiry)) >= 0)
            {
                _log("cooldown over skill=" + Num(_skills[i].Value) + " expiry=" + Num(expiry) + " clientTick=" + Num(tick)
                     + " previousFrameTick=" + Num(_previousTick));
                _over[i] = true;
            }
        }

        private void OnCastResult(SkillID skill, bool accepted, SkillCastRejectionCode code)
        {
            _log("cast result skill=" + Num(skill.Value) + (accepted ? " accepted" : " rejected code=" + code)
                 + " clientTick=" + Num(_composition.TickClock.CurrentTick));
        }

        private void OnUseItemRejected(uint requestId, UseItemRejectedReason reason)
        {
            _log("use item rejected request=" + Num(requestId) + " reason=" + reason
                 + " clientTick=" + Num(_composition.TickClock.CurrentTick));
        }

        private void OnServerLayout()
        {
            _log("server layout " + Describe(_composition.Layout.Layout));
        }

        private static string Describe(in ActionBarLayout layout)
        {
            var text = new System.Text.StringBuilder();
            for (int i = 0; i < ActionBarLayout.SLOT_COUNT; i++)
            {
                ActionSlot slot = layout[i];
                text.Append("s").Append(Num(i + 1)).Append('=');
                text.Append(slot.Kind == ActionSlotKind.Empty ? "Empty" : slot.Kind + " " + Num(slot.Id));
                text.Append(' ');
            }

            return text.Append("expanded=").Append(layout.BarIsExpanded ? "yes" : "no").ToString();
        }

        private static T[] Copy<T>(IReadOnlyList<T> source)
        {
            var copy = new T[source.Count];
            for (int i = 0; i < copy.Length; i++)
            {
                copy[i] = source[i];
            }

            return copy;
        }

        private static string Num(long value) => value.ToString(CultureInfo.InvariantCulture);
    }
}
