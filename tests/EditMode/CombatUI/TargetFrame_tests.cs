using System;
using System.Collections.Generic;
using IronGrind.Client.Entities;
using IronGrind.Client.Movement;
using IronGrind.CombatUI;
using IronGrind.UI.TargetFrame;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools.Constraints;
using UnityEngine.UIElements;
using Is = UnityEngine.TestTools.Constraints.Is;

namespace IronGrind.Tests.EditMode.CombatUI
{
    /// <summary>Target frame and auto-run placement (quick spec <c>target-frame-2026-12-14</c>, AC-1 to AC-8).</summary>
    [TestFixture]
    internal sealed class TargetFrame_Tests
    {
        private const uint MOB_A = 13u;
        private const uint MOB_B = 14u;
        private const ushort NAMED_TYPE = 1;
        private const ushort UNNAMED_TYPE = 9;
        private const string CATALOG_PATH = "Assets/data/EntityDisplay/EntityVisualCatalog.asset";
        private const string MOVEMENT_HUD_PATH = "Assets/UI/HUD/Movement/MovementHud.uxml";
        private const float TOLERANCE = 0.01f;

        private FakeTargets _targets;
        private FakeEntities _entities;
        private FakeDeath _death;
        private int _deselects;
        private TargetFrameController _frame;

        [SetUp]
        public void SetUp()
        {
            _targets = new FakeTargets();
            _entities = new FakeEntities();
            _death = new FakeDeath();
            _deselects = 0;
            _frame = new TargetFrameController(_targets, _entities, _death,
                type => type == NAMED_TYPE ? "Bandicoot" : "Monster", () => _deselects++);
        }

        private void PutMob(uint id, int hp, int maxHp, bool dead = false, ushort type = NAMED_TYPE)
        {
            _entities.All[id] = new ClientEntity(id, ClientEntityKind.Mob, type, Vector3.zero, 0f, 0u, hp, maxHp, dead, 0);
        }

        private void Select(uint id)
        {
            _targets.HostileTargetId = id;
            _frame.Tick(false);
        }

        // ---------------------------------------------------------------- AC-1, AC-2, AC-5

        [Test]
        public void test_target_frame_selected_mob_shows_name_number_and_fill()
        {
            PutMob(MOB_A, 11, 55);

            Select(MOB_A);

            Assert.IsTrue(_frame.View.IsVisible);
            Assert.AreEqual("Bandicoot", _frame.View.NameText);
            Assert.AreEqual("11 / 55", _frame.View.HealthText);
            Assert.AreEqual(20f, _frame.View.FillPercent, TOLERANCE);
        }

        [Test]
        public void test_target_frame_health_change_updates_on_the_next_tick()
        {
            PutMob(MOB_A, 55, 55);
            Select(MOB_A);

            PutMob(MOB_A, 22, 55);
            _frame.Tick(false);

            Assert.AreEqual("22 / 55", _frame.View.HealthText);
            Assert.AreEqual(40f, _frame.View.FillPercent, TOLERANCE);
        }

        [Test]
        public void test_target_frame_unchanged_tick_allocates_nothing()
        {
            PutMob(MOB_A, 22, 55);
            Select(MOB_A);
            _frame.Tick(false);

            Assert.That(() => _frame.Tick(false), Is.Not.AllocatingGCMemory());
        }

        [Test]
        public void test_target_frame_switching_targets_shows_the_new_mob_without_a_new_slide()
        {
            PutMob(MOB_A, 55, 55);
            PutMob(MOB_B, 60, 120, type: UNNAMED_TYPE);
            Select(MOB_A);
            _frame.Tick(false);

            Select(MOB_B);

            Assert.AreEqual("Monster", _frame.View.NameText);
            Assert.AreEqual("60 / 120", _frame.View.HealthText);
            Assert.IsTrue(_frame.View.Frame.ClassListContains(TargetFrameView.CLASS_SHOWN));
        }

        [Test]
        public void test_target_frame_slide_starts_one_tick_after_it_appears_and_not_with_reduce_motion()
        {
            PutMob(MOB_A, 55, 55);
            Select(MOB_A);
            Assert.IsFalse(_frame.View.Frame.ClassListContains(TargetFrameView.CLASS_SHOWN));
            _frame.Tick(false);
            Assert.IsTrue(_frame.View.Frame.ClassListContains(TargetFrameView.CLASS_SHOWN));

            Select(0u);
            _targets.HostileTargetId = MOB_A;
            _frame.Tick(reduceMotion: true);

            Assert.IsTrue(_frame.View.Frame.ClassListContains(TargetFrameView.CLASS_SHOWN));
            Assert.IsTrue(_frame.View.Frame.ClassListContains(TargetFrameView.CLASS_NO_MOTION));
        }

        [TestCase(0, 0, "", 0f)]
        [TestCase(-3, 55, "0 / 55", 0f)]
        [TestCase(80, 55, "80 / 55", 100f)]
        public void test_target_frame_odd_health_values_are_safe(int hp, int maxHp, string text, float fill)
        {
            PutMob(MOB_A, hp, maxHp);

            Select(MOB_A);

            Assert.AreEqual(text, _frame.View.HealthText);
            Assert.AreEqual(fill, _frame.View.FillPercent, TOLERANCE);
        }

        // ---------------------------------------------------------------- AC-3, AC-4, AC-7

        [Test]
        public void test_target_frame_hides_on_death_removal_deselect_and_own_death()
        {
            PutMob(MOB_A, 55, 55);
            Select(MOB_A);

            PutMob(MOB_A, 0, 55, dead: true);
            _frame.Tick(false);
            Assert.IsFalse(_frame.View.IsVisible, "mob dead");

            PutMob(MOB_A, 55, 55);
            _frame.Tick(false);
            Assert.IsTrue(_frame.View.IsVisible);
            _entities.All.Clear();
            _frame.Tick(false);
            Assert.IsFalse(_frame.View.IsVisible, "mob gone");

            PutMob(MOB_A, 55, 55);
            _death.IsDeadOrRespawning = true;
            _frame.Tick(false);
            Assert.IsFalse(_frame.View.IsVisible, "player dead");

            _death.IsDeadOrRespawning = false;
            _frame.Tick(false);
            Assert.IsTrue(_frame.View.IsVisible);
            Select(0u);
            Assert.IsFalse(_frame.View.IsVisible, "no target");
        }

        [Test]
        public void test_target_frame_is_one_tap_target_that_blocks_the_camera_and_deselects_once()
        {
            Button frame = _frame.View.Frame;
            Assert.AreEqual(PickingMode.Ignore, _frame.View.Root.pickingMode);
            Assert.IsTrue(UiToolkitHitTest.HasBlockerInAncestry(frame));
            foreach (VisualElement child in frame.Children())
            {
                Assert.AreEqual(PickingMode.Ignore, child.pickingMode);
            }

            // A Button's click needs a panel; its Clickable is what the panel would invoke.
            typeof(Clickable).GetMethod("Invoke", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .Invoke(frame.clickable, new object[] { null });

            Assert.AreEqual(1, _deselects);
        }

        [Test]
        public void test_target_frame_follows_a_rebuilt_document_and_leaves_on_dispose()
        {
            var first = new VisualElement();
            var second = new VisualElement();

            _frame.Attach(null);
            _frame.Attach(first);
            _frame.Attach(first);
            Assert.AreEqual(1, first.childCount);
            _frame.Attach(second);
            Assert.AreEqual(0, first.childCount);
            Assert.AreEqual(1, second.childCount);

            _frame.Dispose();
            Assert.AreEqual(0, second.childCount);
        }

        // ---------------------------------------------------------------- AC-6

        [Test]
        public void test_entity_visual_catalog_every_shipped_mob_has_a_name_and_unknown_types_fall_back()
        {
            var catalog = UnityEditor.AssetDatabase.LoadAssetAtPath<EntityVisualCatalog>(CATALOG_PATH);

            Assert.AreEqual("Bandicoot", catalog.GetMobName(1));
            Assert.AreEqual("Wild Bandicoot", catalog.GetMobName(2));
            Assert.AreEqual("Bandicoot Scavenger", catalog.GetMobName(3));
            Assert.AreEqual("Giant Bandicoot", catalog.GetMobName(4));
            Assert.AreEqual(EntityVisualCatalog.FALLBACK_MOB_NAME, catalog.GetMobName(999));
        }

        // ---------------------------------------------------------------- AC-8

        [TestCase(0f, 0f, true)]
        [TestCase(43.9f, 0f, true)]
        [TestCase(44f, 0f, false)]
        [TestCase(31f, 31f, true)]
        [TestCase(32f, 32f, false)]
        public void test_auto_run_joystick_exclusion_is_a_44_dp_circle(float dx, float dy, bool excluded)
        {
            var center = new Vector2(30f, 281f);

            Assert.AreEqual(excluded, ClientMovementController.IsWithinAutoRunExclusion(center + new Vector2(dx, dy), center));
        }

        [Test]
        public void test_movement_hud_document_still_has_the_auto_run_button()
        {
            var uxml = UnityEditor.AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(MOVEMENT_HUD_PATH);

            Assert.IsNotNull(uxml.CloneTree().Q<Button>("AutoRunButton"));
        }

        // ---------------------------------------------------------------- fakes

        private sealed class FakeTargets : ILocalTargetView
        {
            public uint HostileTargetId { get; set; }

            public uint FriendlyTargetId => 0u;

            public uint LocalPlayerEntityId => 1u;
        }

        private sealed class FakeDeath : ILocalDeathStateView
        {
            public bool IsDeadOrRespawning { get; set; }

            public event Action DeathStateChanged { add { } remove { } }
        }

        private sealed class FakeEntities : IClientEntityRegistry
        {
            public readonly Dictionary<uint, ClientEntity> All = new Dictionary<uint, ClientEntity>();

            public int Count => All.Count;

            public bool TryGet(uint entityId, out ClientEntity entity) => All.TryGetValue(entityId, out entity);

            public string GetName(uint entityId) => string.Empty;

            public void CopyIds(List<uint> into) => into.AddRange(All.Keys);

            public event Action<uint> Added { add { } remove { } }

            public event Action<uint> Removed { add { } remove { } }

            public event Action<uint> StateChanged { add { } remove { } }
        }
    }
}
