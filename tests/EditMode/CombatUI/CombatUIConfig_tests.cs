using System.Collections.Generic;
using IronGrind.UI.CombatUI;
using NUnit.Framework;
using UnityEngine;

namespace IronGrind.Tests.EditMode.CombatUI
{
    /// <summary>
    /// Combat UI Story 007 AC-6: <see cref="CombatUIConfig"/> defaults and clamping (one warning per out-of-range value).
    /// Boundary values are the documented ranges, so the numbers are the point of these tests.
    /// </summary>
    [TestFixture]
    internal sealed class CombatUIConfig_Tests
    {
        private CombatUIConfig _config;
        private List<string> _warnings;

        [SetUp]
        public void SetUp()
        {
            _config = ScriptableObject.CreateInstance<CombatUIConfig>();
            _warnings = new List<string>();
        }

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_config);

        [Test]
        public void test_combat_ui_config_new_asset_resolves_to_documented_defaults_without_warning()
        {
            CombatUISettings s = _config.Resolve(_warnings.Add);

            Assert.AreEqual(300, s.LayoutSendDebounceMs);
            Assert.AreEqual(160, s.ExpandAnimationDurationMs);
            Assert.AreEqual(100, s.CollapseAnimationDurationMs);
            Assert.AreEqual(0.7f, s.CooldownOverlayOpacity);
            Assert.AreEqual(2000, s.ToastDurationMs);
            Assert.IsEmpty(_warnings);
        }

        [Test]
        public void test_combat_ui_config_defaults_property_matches_new_asset()
        {
            CombatUISettings fromAsset = _config.Resolve(_warnings.Add);
            CombatUISettings defaults = CombatUISettings.Defaults;

            Assert.AreEqual(defaults.LayoutSendDebounceMs, fromAsset.LayoutSendDebounceMs);
            Assert.AreEqual(defaults.ExpandAnimationDurationMs, fromAsset.ExpandAnimationDurationMs);
            Assert.AreEqual(defaults.CollapseAnimationDurationMs, fromAsset.CollapseAnimationDurationMs);
            Assert.AreEqual(defaults.CooldownOverlayOpacity, fromAsset.CooldownOverlayOpacity);
            Assert.AreEqual(defaults.ToastDurationMs, fromAsset.ToastDurationMs);
        }

        [Test]
        public void test_combat_ui_config_range_edges_kept_without_warning()
        {
            _config.SetRawValues(100, 400, 50, 0.4f, 5000);
            CombatUISettings low = _config.Resolve(_warnings.Add);
            _config.SetRawValues(1000, 100, 400, 0.9f, 500);
            CombatUISettings high = _config.Resolve(_warnings.Add);

            Assert.AreEqual(100, low.LayoutSendDebounceMs);
            Assert.AreEqual(400, low.ExpandAnimationDurationMs);
            Assert.AreEqual(50, low.CollapseAnimationDurationMs);
            Assert.AreEqual(0.4f, low.CooldownOverlayOpacity);
            Assert.AreEqual(5000, low.ToastDurationMs);
            Assert.AreEqual(1000, high.LayoutSendDebounceMs);
            Assert.AreEqual(0.9f, high.CooldownOverlayOpacity);
            Assert.IsEmpty(_warnings);
        }

        [Test]
        public void test_combat_ui_config_values_below_range_clamped_to_minimum_one_warning_each()
        {
            _config.SetRawValues(99, 99, 49, 0.39f, 499);

            CombatUISettings s = _config.Resolve(_warnings.Add);

            Assert.AreEqual(100, s.LayoutSendDebounceMs);
            Assert.AreEqual(100, s.ExpandAnimationDurationMs);
            Assert.AreEqual(50, s.CollapseAnimationDurationMs);
            Assert.AreEqual(0.4f, s.CooldownOverlayOpacity);
            Assert.AreEqual(500, s.ToastDurationMs);
            Assert.AreEqual(5, _warnings.Count);
        }

        [Test]
        public void test_combat_ui_config_values_above_range_clamped_to_maximum_one_warning_each()
        {
            _config.SetRawValues(1001, 401, 401, 0.91f, 5001);

            CombatUISettings s = _config.Resolve(_warnings.Add);

            Assert.AreEqual(1000, s.LayoutSendDebounceMs);
            Assert.AreEqual(400, s.ExpandAnimationDurationMs);
            Assert.AreEqual(400, s.CollapseAnimationDurationMs);
            Assert.AreEqual(0.9f, s.CooldownOverlayOpacity);
            Assert.AreEqual(5000, s.ToastDurationMs);
            Assert.AreEqual(5, _warnings.Count);
        }

        [Test]
        public void test_combat_ui_config_one_bad_value_warns_once_and_names_it()
        {
            _config.SetRawValues(300, 1000, 100, 0.7f, 2000);

            CombatUISettings s = _config.Resolve(_warnings.Add);

            Assert.AreEqual(400, s.ExpandAnimationDurationMs);
            Assert.AreEqual(1, _warnings.Count);
            StringAssert.Contains("ExpandAnimationDurationMs", _warnings[0]);
        }

        [Test]
        public void test_combat_ui_config_nan_opacity_uses_default_with_warning()
        {
            _config.SetRawValues(300, 160, 100, float.NaN, 2000);

            CombatUISettings s = _config.Resolve(_warnings.Add);

            Assert.AreEqual(0.7f, s.CooldownOverlayOpacity);
            Assert.AreEqual(1, _warnings.Count);
        }

        [Test]
        public void test_combat_ui_config_resolved_debounce_is_accepted_by_tap_pipeline_range()
        {
            Assert.AreEqual(IronGrind.CombatUI.ActionBarTapPipeline.LAYOUT_SEND_DEBOUNCE_MS_MIN,
                CombatUIConfig.LAYOUT_SEND_DEBOUNCE_MS_MIN);
            Assert.AreEqual(IronGrind.CombatUI.ActionBarTapPipeline.LAYOUT_SEND_DEBOUNCE_MS_MAX,
                CombatUIConfig.LAYOUT_SEND_DEBOUNCE_MS_MAX);
        }
    }
}
