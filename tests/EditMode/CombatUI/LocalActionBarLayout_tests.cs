using System;
using System.Collections.Generic;
using IronGrind.CombatUI;
using IronGrind.Networking;
using NUnit.Framework;

namespace IronGrind.Tests.EditMode.CombatUI
{
    /// <summary>
    /// Combat UI Story 007 AC-4: the local layout copy — a local expand / collapse applies at once and is what the tap
    /// pipeline reads (S5–S8 taps before any server echo), the flag reaches the debounced send, and every server layout
    /// replaces the copy and cancels a pending send.
    /// </summary>
    [TestFixture]
    internal sealed class LocalActionBarLayout_Tests
    {
        private const uint SKILL_A = 11u;
        private const uint SKILL_B = 12u;

        private FakeServerBar _server;
        private LocalActionBarLayout _local;
        private List<ActionBarLayoutChangeSource> _changes;

        [SetUp]
        public void SetUp()
        {
            _server = new FakeServerBar();
            _server.Set(Layout(SKILL_A, false));
            _local = new LocalActionBarLayout(_server);
            _changes = new List<ActionBarLayoutChangeSource>();
            _local.LayoutChanged += () => _changes.Add(_local.LastChangeSource);
        }

        [TearDown]
        public void TearDown() => _local.Dispose();

        [Test]
        public void test_local_layout_construction_copies_server_layout_without_change_event()
        {
            Assert.AreEqual(Layout(SKILL_A, false), _local.Layout);
            Assert.AreEqual(ActionBarLayoutChangeSource.None, _local.LastChangeSource);
            Assert.IsEmpty(_changes);
        }

        [Test]
        public void test_local_layout_set_expanded_flips_flag_keeps_slots_and_raises_local()
        {
            bool changed = _local.SetExpanded(true);

            Assert.IsTrue(changed);
            Assert.AreEqual(Layout(SKILL_A, true), _local.Layout);
            CollectionAssert.AreEqual(new[] { ActionBarLayoutChangeSource.Local }, _changes);
            Assert.IsFalse(_server.Layout.BarIsExpanded, "the server view is not written by a local edit");
        }

        [Test]
        public void test_local_layout_set_expanded_same_value_returns_false_and_raises_nothing()
        {
            Assert.IsFalse(_local.SetExpanded(false));
            Assert.IsEmpty(_changes);
        }

        [Test]
        public void test_local_layout_server_push_replaces_copy_and_raises_server()
        {
            _local.SetExpanded(true);

            _server.Push(Layout(SKILL_B, false));

            Assert.AreEqual(Layout(SKILL_B, false), _local.Layout, "full-state replace: the server wins over the local flag");
            CollectionAssert.AreEqual(
                new[] { ActionBarLayoutChangeSource.Local, ActionBarLayoutChangeSource.Server }, _changes);
        }

        [Test]
        public void test_local_layout_server_push_equal_to_copy_still_raises_server()
        {
            _server.Push(Layout(SKILL_A, false));

            CollectionAssert.AreEqual(new[] { ActionBarLayoutChangeSource.Server }, _changes);
        }

        [Test]
        public void test_local_layout_after_dispose_ignores_server_push()
        {
            _local.Dispose();

            _server.Push(Layout(SKILL_B, true));

            Assert.AreEqual(Layout(SKILL_A, false), _local.Layout);
            Assert.IsEmpty(_changes);
            Assert.AreEqual(0, _server.SubscriberCount);
        }

        [Test]
        public void test_local_layout_dispose_twice_is_safe()
        {
            _local.Dispose();
            Assert.DoesNotThrow(() => _local.Dispose());
        }

        [Test]
        public void test_local_layout_null_server_throws()
        {
            Assert.Throws<ArgumentNullException>(() => new LocalActionBarLayout(null));
        }

        [Test]
        public void test_local_layout_local_expand_then_debounce_sends_new_flag()
        {
            var sender = new RecordingLayoutSender();
            ActionBarTapPipeline pipeline = PipelineOver(_local, sender);

            _local.SetExpanded(true);
            pipeline.OnLocalLayoutEdited(_local.Layout);
            pipeline.Tick(0.31f);

            Assert.AreEqual(1, sender.Sent.Count);
            Assert.IsTrue(sender.Sent[0].BarIsExpanded);
        }

        [Test]
        public void test_local_layout_server_push_cancels_pending_expand_send()
        {
            var sender = new RecordingLayoutSender();
            ActionBarTapPipeline pipeline = PipelineOver(_local, sender);
            _local.SetExpanded(true);
            pipeline.OnLocalLayoutEdited(_local.Layout);

            _server.Push(Layout(SKILL_A, false));
            pipeline.OnServerLayoutApplied(_local.Layout);   // what the presenter does on a Server change
            pipeline.Tick(1f);

            Assert.IsEmpty(sender.Sent);
        }

        [Test]
        public void test_local_layout_pipeline_reads_local_expand_so_s5_tap_is_not_ignored()
        {
            var sender = new RecordingLayoutSender();
            _server.Push(new ActionBarLayout(ActionSlot.Empty, ActionSlot.Empty, ActionSlot.Empty, ActionSlot.Empty,
                ActionSlot.Empty, ActionSlot.Empty, ActionSlot.Empty, ActionSlot.Empty, false));
            ActionBarTapPipeline pipeline = PipelineOver(_local, sender);

            ActionBarTapDecision collapsed = pipeline.OnSlotTapped(4, 100u);
            _local.SetExpanded(true);
            ActionBarTapDecision expanded = pipeline.OnSlotTapped(4, 100u);

            Assert.AreEqual(ActionBarTapDecision.Ignored, collapsed, "S5 while collapsed is ignored (CR-CUI-10)");
            Assert.AreEqual(ActionBarFeedback.EmptySlotHint, expanded.Feedback,
                "after a local expand, the S5 tap is decided without waiting for a server echo");
        }

        private static ActionBarLayout Layout(uint firstSkill, bool expanded) =>
            new ActionBarLayout(new ActionSlot(ActionSlotKind.Skill, firstSkill), ActionSlot.Empty, ActionSlot.Empty,
                ActionSlot.Empty, ActionSlot.Empty, ActionSlot.Empty, ActionSlot.Empty, ActionSlot.Empty, expanded);

        private static ActionBarTapPipeline PipelineOver(ILocalActionBarView bar, IActionBarLayoutSender sender) =>
            new ActionBarTapPipeline(bar, new NullViews(), new NullViews(), new NullViews(), new NullViews(),
                new NullViews(), new NullViews(), new PotionClientCooldowns(new NullViews(), new NullViews()),
                new NullViews(), new NullViews(), sender, 300);

        private sealed class FakeServerBar : ILocalActionBarView
        {
            private Action _changed;

            public ActionBarLayout Layout { get; private set; }

            public int SubscriberCount => _changed?.GetInvocationList().Length ?? 0;

            public event Action LayoutChanged
            {
                add => _changed += value;
                remove => _changed -= value;
            }

            public void Set(in ActionBarLayout layout) => Layout = layout;

            public void Push(in ActionBarLayout layout)
            {
                Layout = layout;
                _changed?.Invoke();
            }
        }

        private sealed class RecordingLayoutSender : IActionBarLayoutSender
        {
            public readonly List<ActionBarLayout> Sent = new List<ActionBarLayout>();

            public void SendLayout(in ActionBarLayout layout) => Sent.Add(layout);
        }

        /// <summary>Every other pipeline dependency; none is reached by the cases above.</summary>
        private sealed class NullViews : ILocalSkillStateView, ILocalDeathStateView, ILocalTargetView, ILocalPartyView,
            ILocalResourceView, IronGrind.ItemDatabase.IItemDatabase, ISkillCastRequestSender, ISkillCooldownPrediction,
            IUseItemRequestSender
        {
            public bool IsUnlocked(IronGrind.SkillSystem.SkillID skillId) => true;
            public bool HasCooldownData(IronGrind.SkillSystem.SkillID skillId) => false;
            public uint GetCooldownExpiryTick(IronGrind.SkillSystem.SkillID skillId) => 0u;
            public int GetCooldownTicks(IronGrind.SkillSystem.SkillID skillId) => 0;
            public int GetUnlockLevel(IronGrind.SkillSystem.SkillID skillId) => 1;
            public IronGrind.SkillSystem.TargetConstraint GetTargetConstraint(IronGrind.SkillSystem.SkillID skillId) =>
                IronGrind.SkillSystem.TargetConstraint.Self;

            public bool IsDeadOrRespawning => false;
            public event Action DeathStateChanged { add { } remove { } }

            public uint HostileTargetId => 0u;
            public uint FriendlyTargetId => 0u;
            public uint LocalPlayerEntityId => 1u;
            public bool IsInParty => false;
            public int CurrentHP => 1;
            public int MaxHP => 1;
            public int CurrentMP => 1;
            public int MaxMP => 1;

            public bool IsReady => true;
            public event Action OnDatabaseReady { add { } remove { } }
            public IronGrind.ItemDatabase.ItemDefinition GetItem(IronGrind.CharacterStats.ItemID id) => null;
            public bool TryGetItem(IronGrind.CharacterStats.ItemID id, out IronGrind.ItemDatabase.ItemDefinition item)
            {
                item = null;
                return false;
            }

            public IReadOnlyList<IronGrind.ItemDatabase.ItemDefinition> GetItemsByCategory(
                IronGrind.ItemDatabase.ItemCategory category) => Array.Empty<IronGrind.ItemDatabase.ItemDefinition>();

            public void SendSkillCastRequest(IronGrind.SkillSystem.SkillID skillId, uint targetEntityId) { }
            public void Predict(IronGrind.SkillSystem.SkillID skillId, uint expiryTick) { }
            public void Revert(IronGrind.SkillSystem.SkillID skillId) { }
            public void SendUseItemRequest(uint requestId, IronGrind.CharacterStats.ItemID itemId) { }
        }
    }
}
