using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Reflection;
using IronGrind.CharacterStats;
using IronGrind.Client.Composition;
using IronGrind.Client.Entities;
using IronGrind.Client.Movement;
using IronGrind.Client.Session;
using IronGrind.ItemDatabase;
using IronGrind.LevelingSystem;
using IronGrind.Networking;
using IronGrind.SkillSystem;
using IronGrind.UI.CombatUI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace IronGrind.Tests.EditMode.EntityDisplay
{
    /// <summary>
    /// Entity Display Story 009: <see cref="ClientComposition"/> builds and wires the entity registry (snapshot, direct
    /// handlers, fan-out with the target mirror, zone exit), the local facing adapter, the movement sender; execution order
    /// attributes; the movement hit test's extra root and the touch-blocker classes.
    /// </summary>
    [TestFixture]
    internal sealed class EntityDisplayComposition_Tests
    {
        private const uint L = RegistrySessionKit.LOCAL;
        private const uint P = 50u;
        private const uint M = 100u;
        private const uint M2 = 101u;
        private const ushort MOB_TYPE = 1;
        private const byte WARRIOR = 1;
        private const uint SNAPSHOT_TICK = 500u;
        private const uint LATER_TICK = 510u;
        private const int ENVELOPE = ServerMessageEnvelope.WireSize;
        private const short LOCAL_SNAPSHOT_FACING = 2700; // 270.0° in the snapshot: the render pose must ignore it
        private const short REMOTE_SNAPSHOT_FACING = 450; // 45.0°

        private sealed class FakeClock : IClientSessionClock
        {
            public double Now { get; set; }
        }

        private sealed class FakeSkillCatalog : ISkillCatalog
        {
            public bool TryGetSkill(SkillID id, out SkillCatalogEntry entry)
            {
                entry = default;
                return false;
            }
        }

        private sealed class FakeClasses : IClassRegistry
        {
            public bool TryGetClass(byte classType, out ClassDefinition definition)
            {
                definition = default;
                return classType == WARRIOR;
            }

            public IReadOnlyList<SkillID> GetClassSkills(byte classType) => new List<SkillID>();
        }

        private sealed class FakeItems : IItemDatabase
        {
            public bool IsReady => true;

            public event Action OnDatabaseReady
            {
                add { }
                remove { }
            }

            public ItemDefinition GetItem(ItemID id) => null;

            public bool TryGetItem(ItemID id, out ItemDefinition item)
            {
                item = null;
                return false;
            }

            public IReadOnlyList<ItemDefinition> GetItemsByCategory(ItemCategory category) => Array.Empty<ItemDefinition>();
        }

        private RegistrySessionKit _kit;
        private ClientComposition _comp;

        [SetUp]
        public void SetUp()
        {
            _kit = new RegistrySessionKit();
            _comp = new ClientComposition(_kit.Session, new FakeClock(), new FakeSkillCatalog(), new FakeClasses(),
                new FakeItems(), WARRIOR);
        }

        [TearDown]
        public void TearDown()
        {
            _comp?.Dispose();
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>Connects and enters with a snapshot holding the local player, remote player P and mob M.</summary>
        private void EnterWithSnapshot()
        {
            _kit.ConnectWithIdentity();
            byte[] payload = RegistrySessionKit.Snapshot(
                RegistrySessionKit.Player(L, 0, 0, 100, 100, false, "Local", 1, facing: LOCAL_SNAPSHOT_FACING),
                RegistrySessionKit.Player(P, 200, 300, 70, 120, false, "Remote", 5, facing: REMOTE_SNAPSHOT_FACING),
                RegistrySessionKit.Mob(M, MOB_TYPE, -100, 50, 30, 60));
            _kit.Feed(RegistrySessionKit.SnapshotFragment(payload, SNAPSHOT_TICK));
            Assert.AreEqual(ClientZoneSessionState.Entered, _kit.Session.State);
            Drain();
        }

        private void Drain() => _comp.Tick(0f);

        private void Deliver(ushort type, byte[] body, uint tick = LATER_TICK)
        {
            _kit.Feed(RegistrySessionKit.Message(type, tick, body));
            Drain();
        }

        private void DeliverBatch(ushort batchType, ushort subType, byte[] subBody, uint tick = LATER_TICK)
        {
            int frame = BatchSubMessageFraming.SubMessageHeaderSize;
            var body = new byte[2 + frame + subBody.Length];
            BinaryPrimitives.WriteUInt16LittleEndian(body, 1);
            BatchSubMessageFraming.WriteHeader(body.AsSpan(2), (ushort)subBody.Length, subType);
            subBody.CopyTo(body, 2 + frame);
            Deliver(batchType, body, tick);
        }

        private ClientEntity Get(uint id)
        {
            Assert.IsTrue(_comp.Entities.TryGet(id, out ClientEntity entity), "entity " + id + " present");
            return entity;
        }

        private static byte[] PositionBody(uint id, short x, short y, short z)
        {
            var subMessage = new byte[EntityPositionUpdate.BatchSize];
            BatchSubMessageCodec.WriteEntityPositionUpdate(subMessage, new EntityPositionUpdate(new EntityID(id), x, y, z));
            return subMessage.AsSpan(BatchSubMessageFraming.SubMessageHeaderSize).ToArray();
        }

        private static byte[] SelfPositionBody(uint id, short x, short y, short z)
        {
            var body = new byte[SelfPositionUpdate.BodySize];
            BatchSubMessageCodec.WriteSelfPositionUpdateBody(body, new SelfPositionUpdate(new EntityID(id), x, y, z));
            return body;
        }

        // ------------------------------------------------------------------ AC-2: composition builds and wires

        [Test]
        public void test_entityDisplayComposition_builds_registry_facing_position_source_and_sender()
        {
            Assert.IsNotNull(_comp.Entities);
            Assert.IsNotNull(_comp.LocalFacing);
            Assert.IsNotNull(_comp.PositionSource);
            Assert.IsNotNull(_comp.MovementSender);
            Assert.AreEqual(0, _comp.Entities.Count);
        }

        [Test]
        public void test_entityDisplayComposition_snapshot_populates_the_registry()
        {
            EnterWithSnapshot();

            Assert.AreEqual(3, _comp.Entities.Count);
            Assert.AreEqual(ClientEntityKind.LocalPlayer, Get(L).Kind);
            Assert.AreEqual(ClientEntityKind.RemotePlayer, Get(P).Kind);
            Assert.AreEqual(ClientEntityKind.Mob, Get(M).Kind);
        }

        [Test]
        public void test_entityDisplayComposition_mob_entered_zone_routed_adds_the_mob()
        {
            EnterWithSnapshot();

            Deliver(MobEnteredZone.MessageTypeId, RegistrySessionKit.MobEntered(M2, MOB_TYPE, new Vector3(1f, 0f, 2f), 0, 40, 40));

            Assert.AreEqual(ClientEntityKind.Mob, Get(M2).Kind);
            Assert.AreEqual(40, Get(M2).CurrentHP);
        }

        [Test]
        public void test_entityDisplayComposition_entity_respawned_routed_clears_dead()
        {
            EnterWithSnapshot();
            Deliver(EntityDied.MessageTypeId, RegistrySessionKit.Died(P));
            Assert.IsTrue(Get(P).IsDead);

            Deliver(EntityRespawned.MessageTypeId, RegistrySessionKit.Respawned(P, new Vector3(3f, 0f, 4f)));

            Assert.IsFalse(Get(P).IsDead);
        }

        [Test]
        public void test_entityDisplayComposition_entity_health_update_in_ru_batch_changes_hp()
        {
            EnterWithSnapshot();

            DeliverBatch(BatchMessageTypeIds.TICK_BATCH_RU, EntityHealthUpdate.MessageTypeId, RegistrySessionKit.Health(M, 12, 60));

            Assert.AreEqual(12, Get(M).CurrentHP);
        }

        [Test]
        public void test_entityDisplayComposition_entity_position_update_in_uu_batch_moves_the_entity()
        {
            EnterWithSnapshot();

            DeliverBatch(BatchMessageTypeIds.TICK_BATCH_UU, EntityPositionUpdate.MessageTypeId, PositionBody(P, 150, 0, -200));

            Assert.AreEqual(1.5f, Get(P).Position.x, 0.0001f);
            Assert.AreEqual(-2f, Get(P).Position.z, 0.0001f);
        }

        [Test]
        public void test_entityDisplayComposition_self_position_update_in_ru_batch_moves_the_local_player()
        {
            EnterWithSnapshot();

            DeliverBatch(BatchMessageTypeIds.TICK_BATCH_RU, SelfPositionUpdate.MessageTypeId, SelfPositionBody(L, 300, 0, 400));

            Assert.AreEqual(3f, Get(L).Position.x, 0.0001f);
            Assert.AreEqual(4f, Get(L).Position.z, 0.0001f);
        }

        [Test]
        public void test_entityDisplayComposition_zone_exit_clears_the_registry()
        {
            EnterWithSnapshot();

            _kit.Session.Leave();
            Drain();

            Assert.AreEqual(0, _comp.Entities.Count);
        }

        [Test]
        public void test_entityDisplayComposition_dispose_stops_snapshots_reaching_the_registry()
        {
            _comp.Dispose();
            _kit.ConnectWithIdentity();
            byte[] payload = RegistrySessionKit.Snapshot(RegistrySessionKit.Mob(M, MOB_TYPE, 0, 0, 10, 10));

            _kit.Feed(RegistrySessionKit.SnapshotFragment(payload, SNAPSHOT_TICK));

            Assert.AreEqual(0, _comp.Entities.Count);
        }

        // ------------------------------------------------------------------ AC-2b: fan-out

        [Test]
        public void test_entityDisplayComposition_entity_died_reaches_registry_and_clears_hostile_target()
        {
            EnterWithSnapshot();
            _comp.TargetSender.SendSetTarget(M);
            Assert.AreEqual(M, _comp.Targets.HostileTargetId);

            Deliver(EntityDied.MessageTypeId, RegistrySessionKit.Died(M));

            Assert.IsTrue(Get(M).IsDead);
            Assert.AreEqual(0u, _comp.Targets.HostileTargetId);
        }

        [Test]
        public void test_entityDisplayComposition_mob_left_zone_reaches_registry_and_clears_hostile_target()
        {
            EnterWithSnapshot();
            _comp.TargetSender.SendSetTarget(M);

            Deliver(MobLeftZone.MessageTypeId, RegistrySessionKit.MobLeft(M));

            Assert.IsFalse(_comp.Entities.TryGet(M, out _));
            Assert.AreEqual(0u, _comp.Targets.HostileTargetId);
        }

        [Test]
        public void test_entityDisplayComposition_player_joined_reaches_registry_and_target_mirror_knows_the_player()
        {
            const uint joiner = 60u;
            EnterWithSnapshot();

            Deliver(PlayerJoinedZone.MessageTypeId, RegistrySessionKit.Joined(joiner, "Joiner", 4, 10, 20));
            _comp.TargetSender.SendSetTarget(joiner);

            Assert.AreEqual(ClientEntityKind.RemotePlayer, Get(joiner).Kind);
            Assert.AreEqual(joiner, _comp.Targets.FriendlyTargetId);
            Assert.AreEqual(0u, _comp.Targets.HostileTargetId);
        }

        [Test]
        public void test_entityDisplayComposition_player_left_reaches_registry_and_clears_friendly_target()
        {
            const uint joiner = 60u;
            EnterWithSnapshot();
            Deliver(PlayerJoinedZone.MessageTypeId, RegistrySessionKit.Joined(joiner, "Joiner", 4, 10, 20));
            _comp.TargetSender.SendSetTarget(joiner);
            Assert.AreEqual(joiner, _comp.Targets.FriendlyTargetId);

            Deliver(PlayerLeftZone.MessageTypeId, RegistrySessionKit.Left(joiner));

            Assert.IsFalse(_comp.Entities.TryGet(joiner, out _));
            Assert.AreEqual(0u, _comp.Targets.FriendlyTargetId);
        }

        // ------------------------------------------------------------------ AC-2c: local facing

        [Test]
        public void test_entityDisplayComposition_local_facing_unbound_is_zero_and_bound_reads_live()
        {
            var facing = new CharacterFacing();
            LocalFacingSource source = _comp.LocalFacing;
            Assert.IsFalse(source.IsBound);
            Assert.AreEqual(0f, source.YawDeg);

            source.Bind(facing);
            facing.Face(new Vector3(1f, 0f, 0f));
            Assert.IsTrue(source.IsBound);
            Assert.AreEqual(90f, source.YawDeg, 0.01f);

            facing.Face(new Vector3(0f, 0f, -1f));
            Assert.AreEqual(180f, source.YawDeg, 0.01f);

            source.Unbind();
            Assert.IsFalse(source.IsBound);
            Assert.AreEqual(0f, source.YawDeg);
        }

        [Test]
        public void test_entityDisplayComposition_position_source_faces_the_local_player_from_the_bound_facing()
        {
            EnterWithSnapshot();
            var facing = new CharacterFacing();
            facing.Face(new Vector3(1f, 0f, 0f));
            _comp.LocalFacing.Bind(facing);

            Assert.IsTrue(_comp.PositionSource.TryGetRenderPose(L, out _, out float yaw));

            Assert.AreEqual(90f, yaw, 0.01f);
        }

        // ------------------------------------------------------------------ AC-4: execution order

        [Test]
        public void test_entityDisplayComposition_execution_order_root_pool_camera()
        {
            Assert.AreEqual(-100, OrderOf(typeof(ClientCompositionRoot)));
            Assert.AreEqual(-50, OrderOf(typeof(EntityViewPool)));
            Assert.AreEqual(50, OrderOf(typeof(MovementCameraFollow)));
            Assert.AreEqual(MovementCameraFollow.EXECUTION_ORDER, OrderOf(typeof(MovementCameraFollow)));
        }

        private static int OrderOf(Type type)
        {
            var attribute = type.GetCustomAttribute<DefaultExecutionOrder>();
            Assert.IsNotNull(attribute, type.Name + " has DefaultExecutionOrder");
            return attribute.order;
        }

        // ------------------------------------------------------------------ AC-3: camera target

        [Test]
        public void test_entityDisplayComposition_camera_follow_set_target_and_clear()
        {
            var cameraGo = new GameObject("CameraFollowTest");
            var targetGo = new GameObject("CameraTargetTest");
            try
            {
                var follow = cameraGo.AddComponent<MovementCameraFollow>();
                Assert.IsNull(follow.Target);

                follow.SetTarget(targetGo.transform);
                Assert.AreSame(targetGo.transform, follow.Target);

                follow.SetTarget(null);
                Assert.IsNull(follow.Target);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(cameraGo);
                UnityEngine.Object.DestroyImmediate(targetGo);
            }
        }

        // ------------------------------------------------------------------ AC-5b: touch blockers

        [Test]
        public void test_entityDisplayComposition_action_bar_slots_and_toggles_are_touch_blockers()
        {
#if UNITY_EDITOR
            var tree = UnityEditor.AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/UI/HUD/CombatUI/UI_ActionBar.uxml");
            Assert.IsNotNull(tree, "action bar UXML");
            VisualElement root = tree.Instantiate();
            string[] names = { "Slot0", "Slot1", "Slot2", "Slot3", "Slot4", "Slot5", "Slot6", "Slot7", "ExpandToggle", "AutoAttackToggle" };
            foreach (string name in names)
            {
                VisualElement element = root.Q(name);
                Assert.IsNotNull(element, name);
                Assert.IsTrue(UiToolkitHitTest.HasBlockerInAncestry(element), name + " is a touch blocker");
            }

            Assert.IsFalse(UiToolkitHitTest.HasBlockerInAncestry(root.Q("ActionBar")), "the bar container is not a blocker");
#else
            Assert.Ignore("Editor only");
#endif
        }

        [Test]
        public void test_entityDisplayComposition_binding_menu_blocker_and_bag_button_are_touch_blockers()
        {
            // Arrange
            var root = new VisualElement();
            var view = new BindingMenuView(root, root, _ => { });
            try
            {
                // Act
                VisualElement blocker = root.Q("BindingMenuBlocker");
                Button bag = root.Query<Button>().Where(b => b.text == ActionBarStrings.MENU_OPEN_BAG).First();

                // Assert
                Assert.IsNotNull(blocker, "blocker");
                Assert.IsNotNull(bag, "bag button");
                Assert.IsTrue(UiToolkitHitTest.HasBlockerInAncestry(blocker), "the menu blocker stops the joystick");
                Assert.IsTrue(UiToolkitHitTest.HasBlockerInAncestry(bag), "the bag button stops the joystick");
                Assert.IsFalse(UiToolkitHitTest.HasBlockerInAncestry(root), "the document root is not a blocker");
            }
            finally
            {
                view.Dispose();
            }
        }

        // ------------------------------------------------------------------ AC-1 through the composition: real tick clock

        [Test]
        public void test_entityDisplayComposition_movement_sender_stamps_the_session_tick_not_the_producer_counter()
        {
            // Arrange
            const uint producerTick = 77u;
            EnterWithSnapshot();
            int before = _kit.SendCount;
            MovementIntentMessage intent = MovementIntentProducer.BuildMessage(new Vector3(0f, 0f, 1f), 0f, producerTick);

            // Act
            _comp.MovementSender.Send(in intent);

            // Assert
            Assert.AreEqual(before + 1, _kit.SendCount);
            Assert.IsTrue(MovementIntentMessageCodec.TryRead(_kit.LastSent, out ClientEntityMessageEnvelope envelope,
                out MovementIntentMessage sent));
            Assert.AreEqual(L, envelope.SenderEntityId);
            Assert.AreNotEqual(producerTick, sent.TickNumber);
            Assert.GreaterOrEqual(sent.TickNumber, SNAPSHOT_TICK, "at or after the entry snapshot tick, so the server does not drop it as stale");
        }

        // ------------------------------------------------------------------ AC-2c: facing only for the local player

        [Test]
        public void test_entityDisplayComposition_local_pose_is_zero_while_unbound_and_ignores_the_snapshot_facing()
        {
            EnterWithSnapshot();

            Assert.IsTrue(_comp.PositionSource.TryGetRenderPose(L, out _, out float yaw));

            Assert.AreEqual(0f, yaw, 0.01f);
        }

        [Test]
        public void test_entityDisplayComposition_bound_local_facing_does_not_change_a_remote_pose()
        {
            EnterWithSnapshot();
            var facing = new CharacterFacing();
            facing.Face(new Vector3(1f, 0f, 0f));
            _comp.LocalFacing.Bind(facing);

            Assert.IsTrue(_comp.PositionSource.TryGetRenderPose(P, out _, out float yaw));

            Assert.AreEqual(45f, yaw, 0.01f);
        }

        // ------------------------------------------------------------------ AC-2: re-entry

        [Test]
        public void test_entityDisplayComposition_reentry_snapshot_replaces_the_entities()
        {
            // Arrange
            EnterWithSnapshot();

            // Act: the connection drops (zone exit), then the reconnect entry brings a different zone state
            _kit.ReconnectWithIdentity();
            Drain();
            Assert.AreEqual(0, _comp.Entities.Count, "zone exit cleared the registry");
            byte[] payload = RegistrySessionKit.Snapshot(
                RegistrySessionKit.Player(L, 0, 0, 100, 100, false, "Local", 1),
                RegistrySessionKit.Mob(M2, MOB_TYPE, 10, 10, 5, 5));
            _kit.Feed(RegistrySessionKit.SnapshotFragment(payload, LATER_TICK));
            Drain();

            // Assert
            Assert.AreEqual(ClientZoneSessionState.Entered, _kit.Session.State);
            Assert.AreEqual(2, _comp.Entities.Count);
            Assert.AreEqual(ClientEntityKind.Mob, Get(M2).Kind);
            Assert.IsFalse(_comp.Entities.TryGet(M, out _));
            Assert.IsFalse(_comp.Entities.TryGet(P, out _));
        }

        // ------------------------------------------------------------------ AC-3 / AC-5: ClientBootstrap scene wiring

        [Test]
        public void test_entityDisplayComposition_client_bootstrap_scene_is_wired()
        {
#if UNITY_EDITOR
            const string scenePath = "Assets/Scenes/DevHarness/ClientBootstrap.unity";
            UnityEngine.SceneManagement.Scene scene = UnityEditor.SceneManagement.EditorSceneManager.OpenScene(scenePath,
                UnityEditor.SceneManagement.OpenSceneMode.Additive);
            try
            {
                var harness = FindInScene<IronGrind.DevHarness.ClientBootstrap.ClientBootstrapDevHarness>(scene);
                var movement = FindInScene<ClientMovementController>(scene);
                var presenter = FindInScene<SkillBarPresenter>(scene);
                Assert.IsNotNull(harness, "harness");
                Assert.IsNotNull(movement, "movement controller");
                Assert.IsNotNull(presenter, "action bar presenter");

                var harnessSo = new UnityEditor.SerializedObject(harness);
                Assert.IsNotNull(harnessSo.FindProperty("_entityCatalog").objectReferenceValue, "entity catalog");
                Assert.IsNotNull(harnessSo.FindProperty("_entityConfig").objectReferenceValue, "entity config");
                Assert.AreSame(movement, harnessSo.FindProperty("_movement").objectReferenceValue, "movement");
                var follow = harnessSo.FindProperty("_cameraFollow").objectReferenceValue as MovementCameraFollow;
                Assert.IsNotNull(follow, "camera follow");
                Assert.IsNotNull(follow.GetComponent<Camera>(), "the camera follow sits on a camera");
                Assert.AreSame(follow, new UnityEditor.SerializedObject(movement).FindProperty("_cameraFollow").objectReferenceValue,
                    "the controller turns the same camera");

                Assert.IsFalse(movement.gameObject.activeSelf, "the controller starts inactive");
                var movementDoc = movement.GetComponent<UIDocument>();
                Assert.IsNotNull(movementDoc, "movement HUD document");
                Assert.IsNotNull(movementDoc.visualTreeAsset, "movement HUD UXML");
                Assert.AreEqual("MovementHud", movementDoc.visualTreeAsset.name);
                Assert.IsNotNull(movementDoc.panelSettings, "movement HUD panel settings");

                // AC-5b deviation: two Panel Settings, so the controller tests the action bar document as an extra panel.
                var barDoc = presenter.GetComponent<UIDocument>();
                Assert.IsNotNull(barDoc, "action bar document");
                Assert.AreNotSame(barDoc.panelSettings, movementDoc.panelSettings, "the documents are on separate panels");
            }
            finally
            {
                UnityEditor.SceneManagement.EditorSceneManager.CloseScene(scene, true);
            }
#else
            Assert.Ignore("Editor only");
#endif
        }

        private static T FindInScene<T>(UnityEngine.SceneManagement.Scene scene) where T : Component
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                T found = root.GetComponentInChildren<T>(true);
                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }
    }
}
