using System;
using IronGrind.Client.Composition;
using IronGrind.Client.Movement;
using IronGrind.CombatUI;
using IronGrind.UI.PlayerResources;
using NUnit.Framework;
using UnityEngine.TestTools.Constraints;
using UnityEngine.UIElements;
using Is = UnityEngine.TestTools.Constraints.Is;

namespace IronGrind.Tests.EditMode.CombatUI
{
    /// <summary>The player's HP and MP bars (quick spec <c>player-resource-bars-2026-12-14</c>, AC-1 to AC-8).</summary>
    [TestFixture]
    internal sealed class PlayerResourceBars_Tests
    {
        private const float FRAME = 1f / 60f;
        private const float TOLERANCE = 0.001f;
        private const int FLASH_MS = 500;

        private FakeResources _resources;
        private FakeDeath _death;
        private PlayerResourceController _bars;

        [SetUp]
        public void SetUp()
        {
            _resources = new FakeResources();
            _death = new FakeDeath();
            _bars = new PlayerResourceController(_resources, _death);
        }

        private PlayerResourceView View => _bars.View;

        private void Show(int hp, int maxHp, int mp = 50, int maxMp = 100, bool reduceMotion = false)
        {
            _resources.CurrentHP = hp;
            _resources.MaxHP = maxHp;
            _resources.CurrentMP = mp;
            _resources.MaxMP = maxMp;
            _bars.Tick(FRAME, reduceMotion);
        }

        private static bool IsInstant(PlayerResourceBar bar) => bar.Root.ClassListContains(PlayerResourceBar.CLASS_INSTANT);

        // ---------------------------------------------------------------- AC-1, AC-2

        [Test]
        public void test_player_bars_show_fill_and_number_of_both()
        {
            Show(60, 200, 100, 300);

            Assert.AreEqual(0.30f, View.Hp.Fill, TOLERANCE);
            Assert.AreEqual("60 / 200", View.Hp.NumberText);
            Assert.AreEqual(0.333f, View.Mp.Fill, TOLERANCE);
            Assert.AreEqual("100 / 300", View.Mp.NumberText);
            Assert.AreEqual(0.30f, View.Hp.FillElement.style.scale.value.value.x, TOLERANCE);
            Assert.AreEqual(1f, View.Hp.FillElement.style.scale.value.value.y, TOLERANCE);
        }

        [TestCase(0, 0, 0f, "")]
        [TestCase(10, 0, 0f, "")]
        [TestCase(-5, 100, 0f, "0 / 100")]
        [TestCase(130, 100, 1f, "130 / 100")]
        public void test_player_bars_odd_values_are_safe(int current, int max, float fill, string number)
        {
            Show(current, max, current, max);

            Assert.AreEqual(fill, View.Hp.Fill, TOLERANCE);
            Assert.AreEqual(number, View.Hp.NumberText);
            Assert.AreEqual(fill, View.Mp.Fill, TOLERANCE);
            Assert.AreEqual(number, View.Mp.NumberText);
        }

        [Test]
        public void test_player_bars_zone_exit_empties_them_at_once()
        {
            Show(100, 100);

            Show(0, 0, 0, 0);

            Assert.AreEqual(string.Empty, View.Hp.NumberText);
            Assert.AreEqual(string.Empty, View.Mp.NumberText);
            Assert.IsTrue(IsInstant(View.Hp));
            Assert.IsTrue(IsInstant(View.Mp));
            Assert.IsFalse(View.IsCritical);
        }

        // ---------------------------------------------------------------- AC-3

        [Test]
        public void test_player_bars_damage_slides_and_healing_is_instant()
        {
            Show(100, 100);
            Assert.IsTrue(IsInstant(View.Hp), "first value");

            Show(80, 100);
            Assert.IsFalse(IsInstant(View.Hp), "damage");

            Show(90, 100);
            Assert.IsTrue(IsInstant(View.Hp), "healing");
        }

        [Test]
        public void test_player_bars_mana_slides_both_ways_after_the_first_value()
        {
            Show(100, 100, 50);
            Assert.IsTrue(IsInstant(View.Mp), "first value");

            Show(100, 100, 30);
            Assert.IsFalse(IsInstant(View.Mp), "spent");

            Show(100, 100, 60);
            Assert.IsFalse(IsInstant(View.Mp), "restored");
        }

        [Test]
        public void test_player_bars_reduce_motion_moves_both_at_once()
        {
            Show(100, 100, 50, reduceMotion: true);

            Show(80, 100, 30, reduceMotion: true);

            Assert.IsTrue(IsInstant(View.Hp));
            Assert.IsTrue(IsInstant(View.Mp));
        }

        // ---------------------------------------------------------------- AC-4

        [TestCase(30, 100, true)]
        [TestCase(31, 100, false)]
        [TestCase(3, 10, true)]
        [TestCase(0, 100, true)]
        [TestCase(0, 0, false)]
        public void test_player_bars_critical_at_30_percent_or_less(int hp, int maxHp, bool critical)
        {
            Show(hp, maxHp);

            Assert.AreEqual(critical, View.IsCritical);
            Assert.AreEqual(critical, View.IsAlertBorderLit);
            Assert.AreEqual(critical, View.Hp.Root.ClassListContains(PlayerResourceView.CLASS_CRITICAL));
            Assert.AreEqual(critical, View.Hp.Root.ClassListContains(PlayerResourceView.CLASS_ALERT_BORDER));
        }

        [Test]
        public void test_player_bars_critical_border_pulses_at_2_hz()
        {
            const float HALF = PlayerResourceController.CRITICAL_PULSE_HALF_PERIOD_S;
            Assert.AreEqual(0.5f, 2f * HALF, TOLERANCE);
            Show(10, 100);
            Assert.IsTrue(View.IsAlertBorderLit);

            _bars.Tick(HALF, false);
            Assert.IsFalse(View.IsAlertBorderLit);
            Assert.IsTrue(View.IsCritical, "the red fill stays");

            _bars.Tick(HALF, false);
            Assert.IsTrue(View.IsAlertBorderLit);
        }

        [Test]
        public void test_player_bars_critical_with_reduce_motion_keeps_the_border_lit()
        {
            Show(10, 100, reduceMotion: true);

            _bars.Tick(PlayerResourceController.CRITICAL_PULSE_HALF_PERIOD_S, true);

            Assert.IsTrue(View.IsAlertBorderLit);
        }

        [Test]
        public void test_player_bars_healing_above_30_percent_clears_the_alert()
        {
            Show(10, 100);

            Show(50, 100);

            Assert.IsFalse(View.IsCritical);
            Assert.IsFalse(View.IsAlertBorderLit);
        }

        // ---------------------------------------------------------------- AC-5

        [Test]
        public void test_player_bars_flash_lasts_its_duration_and_restarts()
        {
            Show(100, 100);

            _bars.FlashMpBar(FLASH_MS);
            Assert.IsTrue(View.IsMpFlashing);
            Assert.IsTrue(View.Mp.Root.ClassListContains(PlayerResourceView.CLASS_FLASH));
            _bars.Tick(0.4f, false);
            Assert.IsTrue(View.IsMpFlashing);

            _bars.FlashMpBar(FLASH_MS);
            _bars.Tick(0.4f, false);
            Assert.IsTrue(View.IsMpFlashing, "restarted");
            _bars.Tick(0.11f, false);
            Assert.IsFalse(View.IsMpFlashing);
            Assert.IsFalse(View.Mp.Root.ClassListContains(PlayerResourceView.CLASS_FLASH));
        }

        [Test]
        public void test_mp_flash_relay_passes_on_only_while_it_has_a_target()
        {
            var relay = new MpBarFlashRelay();
            Assert.DoesNotThrow(() => relay.FlashMpBar(FLASH_MS));

            relay.SetTarget(_bars);
            relay.FlashMpBar(FLASH_MS);
            Assert.IsTrue(View.IsMpFlashing);

            _bars.Tick(1f, false);
            relay.SetTarget(null);
            relay.FlashMpBar(FLASH_MS);
            Assert.IsFalse(View.IsMpFlashing);
        }

        // ---------------------------------------------------------------- AC-6

        [Test]
        public void test_player_bars_dead_shows_zero_without_the_alert_and_recovers()
        {
            Show(40, 100);

            _death.IsDeadOrRespawning = true;
            _bars.Tick(FRAME, false);
            Assert.AreEqual("0 / 100", View.Hp.NumberText);
            Assert.AreEqual(0f, View.Hp.Fill);
            Assert.IsFalse(View.IsCritical);

            _death.IsDeadOrRespawning = false;
            Show(100, 100);
            Assert.AreEqual("100 / 100", View.Hp.NumberText);
        }

        // ---------------------------------------------------------------- AC-7, AC-8

        [Test]
        public void test_player_bars_never_take_a_touch()
        {
            int count = 0;
            View.Root.Query<VisualElement>().ForEach(element =>
            {
                count++;
                Assert.AreEqual(PickingMode.Ignore, element.pickingMode, element.name);
                Assert.IsFalse(element.ClassListContains(UiToolkitHitTest.TOUCH_BLOCKER_CLASS), element.name);
            });

            Assert.AreEqual(7, count);
        }

        [Test]
        public void test_player_bars_unchanged_tick_allocates_nothing()
        {
            Show(10, 100);
            _bars.Tick(FRAME, false);

            Assert.That(() => _bars.Tick(0f, false), Is.Not.AllocatingGCMemory());
        }

        [Test]
        public void test_player_bars_go_behind_the_hud_follow_a_rebuild_and_leave_on_dispose()
        {
            var first = new VisualElement();
            first.Add(new VisualElement { name = "Other" });
            var second = new VisualElement();

            _bars.Attach(null);
            _bars.Attach(first);
            _bars.Attach(first);
            Assert.AreEqual(2, first.childCount);
            Assert.AreSame(View.Root, first[0]);

            _bars.Attach(second);
            Assert.AreEqual(1, first.childCount);
            Assert.AreEqual(1, second.childCount);

            _bars.Dispose();
            Assert.AreEqual(0, second.childCount);
        }

        // ---------------------------------------------------------------- fakes

        private sealed class FakeResources : ILocalResourceView
        {
            public int CurrentHP { get; set; }

            public int MaxHP { get; set; }

            public int CurrentMP { get; set; }

            public int MaxMP { get; set; }
        }

        private sealed class FakeDeath : ILocalDeathStateView
        {
            public bool IsDeadOrRespawning { get; set; }

            public event Action DeathStateChanged { add { } remove { } }
        }
    }
}
