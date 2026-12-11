using System;
using System.Collections.Generic;
using IronGrind.Client.Entities;
using IronGrind.DevHarness.ClientBootstrap;
using NUnit.Framework;
using UnityEngine;

namespace IronGrind.Tests.EditMode.EntityDisplay
{
    /// <summary>
    /// Entity Display Story 010: the ClientBootstrap harness helpers for the two-client run — virtual player names
    /// (Multiplayer Play Mode), nearest living mob from the registry, and the target HP log (AC-4).
    /// </summary>
    [TestFixture]
    internal sealed class TwoClientHarness_VirtualPlayerNames_Tests
    {
        [Test]
        public void test_virtualPlayerNames_mainEditorPath_noSuffix()
        {
            Assert.That(VirtualPlayerNames.GetSuffix("C:/Users/dev/Claude-Code-Game-Studios/Assets"), Is.Null);
        }

        [Test]
        public void test_virtualPlayerNames_nullOrEmptyPath_noSuffix()
        {
            Assert.That(VirtualPlayerNames.GetSuffix(null), Is.Null);
            Assert.That(VirtualPlayerNames.GetSuffix(""), Is.Null);
        }

        [Test]
        public void test_virtualPlayerNames_virtualPlayerPath_suffixFromFolderTail()
        {
            Assert.That(VirtualPlayerNames.GetSuffix("C:/proj/Library/VP/mppm6B3F/Assets"), Is.EqualTo("_v3f"));
        }

        [Test]
        public void test_virtualPlayerNames_backslashPath_sameSuffix()
        {
            Assert.That(VirtualPlayerNames.GetSuffix(@"C:\proj\Library\VP\mppm6B3F\Assets"), Is.EqualTo("_v3f"));
        }

        [Test]
        public void test_virtualPlayerNames_folderTailHasSymbols_onlyLettersAndDigitsKept()
        {
            Assert.That(VirtualPlayerNames.GetSuffix("C:/proj/Library/VP/ab-c_/Assets"), Is.EqualTo("_vbc"));
        }

        [Test]
        public void test_virtualPlayerNames_folderWithoutLettersOrDigits_fixedSuffix()
        {
            Assert.That(VirtualPlayerNames.GetSuffix("C:/proj/Library/VP/__/Assets"), Is.EqualTo("_v1"));
        }

        [Test]
        public void test_virtualPlayerNames_twoDifferentFolders_differentSuffixes()
        {
            Assert.That(VirtualPlayerNames.GetSuffix("C:/p/Library/VP/mppm01/Assets"),
                Is.Not.EqualTo(VirtualPlayerNames.GetSuffix("C:/p/Library/VP/mppm02/Assets")));
        }

        [Test]
        public void test_virtualPlayerNames_applyShortName_suffixAppended()
        {
            Assert.That(VirtualPlayerNames.Apply("zetest", "_v3f", VirtualPlayerNames.USERNAME_MAX_LENGTH), Is.EqualTo("zetest_v3f"));
        }

        [Test]
        public void test_virtualPlayerNames_applyLongName_cutToMaxLength()
        {
            // Boundary: 16 = CHARACTER_NAME_MAX_LENGTH; a 16-char name keeps 12 chars + the 4-char suffix.
            string result = VirtualPlayerNames.Apply("Abcdefghijklmnop", "_v3f", VirtualPlayerNames.CHARACTER_NAME_MAX_LENGTH);

            Assert.That(result, Is.EqualTo("Abcdefghijkl_v3f"));
            Assert.That(result.Length, Is.EqualTo(VirtualPlayerNames.CHARACTER_NAME_MAX_LENGTH));
        }

        [Test]
        public void test_virtualPlayerNames_applyNoSuffix_nameUnchanged()
        {
            Assert.That(VirtualPlayerNames.Apply("Juanperez", null, VirtualPlayerNames.CHARACTER_NAME_MAX_LENGTH), Is.EqualTo("Juanperez"));
            Assert.That(VirtualPlayerNames.Apply("Juanperez", "", VirtualPlayerNames.CHARACTER_NAME_MAX_LENGTH), Is.EqualTo("Juanperez"));
        }
    }

    [TestFixture]
    internal sealed class TwoClientHarness_RegistryNearestMob_Tests
    {
        private const uint LOCAL_ID = 7u;

        [Test]
        public void test_registryNearestMob_severalMobs_nearestToLocalReturned()
        {
            var registry = new TwoClientFakeRegistry();
            registry.Put(TwoClientFakeRegistry.Player(LOCAL_ID, 10f, 10f));
            registry.Put(TwoClientFakeRegistry.Mob(20u, 0f, 0f, 50, false));
            registry.Put(TwoClientFakeRegistry.Mob(21u, 12f, 9f, 50, false));
            registry.Put(TwoClientFakeRegistry.Mob(22u, 30f, 30f, 50, false));

            bool found = RegistryNearestMob.TryFind(registry, LOCAL_ID, new List<uint>(), out uint id);

            Assert.That(found, Is.True);
            Assert.That(id, Is.EqualTo(21u));
        }

        [Test]
        public void test_registryNearestMob_nearestIsDead_nextLivingReturned()
        {
            var registry = new TwoClientFakeRegistry();
            registry.Put(TwoClientFakeRegistry.Player(LOCAL_ID, 0f, 0f));
            registry.Put(TwoClientFakeRegistry.Mob(20u, 1f, 0f, 0, true));
            registry.Put(TwoClientFakeRegistry.Mob(21u, 5f, 0f, 50, false));

            RegistryNearestMob.TryFind(registry, LOCAL_ID, new List<uint>(), out uint id);

            Assert.That(id, Is.EqualTo(21u));
        }

        [Test]
        public void test_registryNearestMob_onlyPlayers_falseAndZero()
        {
            var registry = new TwoClientFakeRegistry();
            registry.Put(TwoClientFakeRegistry.Player(LOCAL_ID, 0f, 0f));
            registry.Put(TwoClientFakeRegistry.Player(8u, 1f, 0f));

            bool found = RegistryNearestMob.TryFind(registry, LOCAL_ID, new List<uint>(), out uint id);

            Assert.That(found, Is.False);
            Assert.That(id, Is.EqualTo(0u));
        }

        [Test]
        public void test_registryNearestMob_heightIgnored_xzDistanceUsed()
        {
            var registry = new TwoClientFakeRegistry();
            registry.Put(TwoClientFakeRegistry.Player(LOCAL_ID, 0f, 0f));
            registry.Put(new ClientEntity(20u, ClientEntityKind.Mob, 1, new Vector3(2f, 100f, 0f), 0f, 0u, 50, 50, false, 1));
            registry.Put(TwoClientFakeRegistry.Mob(21u, 3f, 0f, 50, false));

            RegistryNearestMob.TryFind(registry, LOCAL_ID, new List<uint>(), out uint id);

            Assert.That(id, Is.EqualTo(20u));
        }

        [Test]
        public void test_registryNearestMob_equalDistance_lowerIdReturned()
        {
            var registry = new TwoClientFakeRegistry();
            registry.Put(TwoClientFakeRegistry.Player(LOCAL_ID, 0f, 0f));
            registry.Put(TwoClientFakeRegistry.Mob(31u, 4f, 0f, 50, false));
            registry.Put(TwoClientFakeRegistry.Mob(30u, -4f, 0f, 50, false));

            RegistryNearestMob.TryFind(registry, LOCAL_ID, new List<uint>(), out uint id);

            Assert.That(id, Is.EqualTo(30u));
        }

        [Test]
        public void test_registryNearestMob_localUnknown_originUsed()
        {
            var registry = new TwoClientFakeRegistry();
            registry.Put(TwoClientFakeRegistry.Mob(20u, 50f, 0f, 50, false));
            registry.Put(TwoClientFakeRegistry.Mob(21u, 1f, 1f, 50, false));

            RegistryNearestMob.TryFind(registry, LOCAL_ID, new List<uint>(), out uint id);

            Assert.That(id, Is.EqualTo(21u));
        }

        [Test]
        public void test_registryNearestMob_nullArguments_false()
        {
            Assert.That(RegistryNearestMob.TryFind(null, LOCAL_ID, new List<uint>(), out _), Is.False);
            Assert.That(RegistryNearestMob.TryFind(new TwoClientFakeRegistry(), LOCAL_ID, null, out _), Is.False);
        }
    }

    [TestFixture]
    internal sealed class TwoClientHarness_TargetHealthLog_Tests
    {
        private const uint MOB_ID = 20u;
        private const uint OTHER_MOB_ID = 21u;
        private const int MAX_HP = 50;

        private TwoClientFakeRegistry _registry;
        private List<string> _lines;
        private uint _target;
        private TargetHealthLog _log;

        [SetUp]
        public void SetUp()
        {
            _registry = new TwoClientFakeRegistry();
            _lines = new List<string>();
            _target = MOB_ID;
            _log = new TargetHealthLog(_registry, () => _target, _lines.Add);
        }

        [TearDown]
        public void TearDown()
        {
            _log.Dispose();
        }

        [Test]
        public void test_targetHealthLog_targetHpChanges_oneLinePerChange()
        {
            _registry.Change(TwoClientFakeRegistry.Mob(MOB_ID, 0f, 0f, 40, false));
            _registry.Change(TwoClientFakeRegistry.Mob(MOB_ID, 0f, 0f, 25, false));

            Assert.That(_lines, Is.EqualTo(new[] { "target hp=40/50 id=20", "target hp=25/50 id=20" }));
        }

        [Test]
        public void test_targetHealthLog_targetDies_zeroHpAndDeadLogged()
        {
            _registry.Change(TwoClientFakeRegistry.Mob(MOB_ID, 0f, 0f, 0, true));

            Assert.That(_lines, Is.EqualTo(new[] { "target hp=0/50 id=20 dead" }));
        }

        [Test]
        public void test_targetHealthLog_sameHpAgain_noSecondLine()
        {
            // A position-only change raises StateChanged with the same HP.
            _registry.Change(TwoClientFakeRegistry.Mob(MOB_ID, 0f, 0f, 40, false));
            _registry.Change(TwoClientFakeRegistry.Mob(MOB_ID, 3f, 0f, 40, false));

            Assert.That(_lines.Count, Is.EqualTo(1));
        }

        [Test]
        public void test_targetHealthLog_otherEntityChanges_silent()
        {
            _registry.Change(TwoClientFakeRegistry.Mob(OTHER_MOB_ID, 0f, 0f, 10, false));

            Assert.That(_lines, Is.Empty);
        }

        [Test]
        public void test_targetHealthLog_noTarget_silent()
        {
            _target = 0u;
            _registry.Change(TwoClientFakeRegistry.Mob(MOB_ID, 0f, 0f, 10, false));

            Assert.That(_lines, Is.Empty);
        }

        [Test]
        public void test_targetHealthLog_newTargetWithSameHp_logged()
        {
            _registry.Change(TwoClientFakeRegistry.Mob(MOB_ID, 0f, 0f, 40, false));
            _target = OTHER_MOB_ID;
            _registry.Change(TwoClientFakeRegistry.Mob(OTHER_MOB_ID, 0f, 0f, 40, false));

            Assert.That(_lines, Is.EqualTo(new[] { "target hp=40/50 id=20", "target hp=40/50 id=21" }));
        }

        [Test]
        public void test_targetHealthLog_afterDispose_silentAndUnsubscribed()
        {
            _log.Dispose();
            _log.Dispose();
            _registry.Change(TwoClientFakeRegistry.Mob(MOB_ID, 0f, 0f, 10, false));

            Assert.That(_lines, Is.Empty);
            Assert.That(_registry.StateChangedSubscriberCount, Is.EqualTo(0));
        }

        [Test]
        public void test_targetHealthLog_nullArguments_throw()
        {
            Assert.Throws<ArgumentNullException>(() => new TargetHealthLog(null, () => 0u, _ => { }));
            Assert.Throws<ArgumentNullException>(() => new TargetHealthLog(_registry, null, _ => { }));
            Assert.Throws<ArgumentNullException>(() => new TargetHealthLog(_registry, () => 0u, null));
        }
    }

    /// <summary>Minimal registry for the story 010 harness helpers.</summary>
    internal sealed class TwoClientFakeRegistry : IClientEntityRegistry
    {
        private const int MOB_MAX_HP = 50;
        private readonly Dictionary<uint, ClientEntity> _entities = new Dictionary<uint, ClientEntity>();
        private Action<uint> _stateChanged;

        public int Count => _entities.Count;
        public event Action<uint> Added { add { } remove { } }
        public event Action<uint> Removed { add { } remove { } }

        public event Action<uint> StateChanged
        {
            add => _stateChanged += value;
            remove => _stateChanged -= value;
        }

        public int StateChangedSubscriberCount => _stateChanged == null ? 0 : _stateChanged.GetInvocationList().Length;

        public static ClientEntity Player(uint id, float x, float z)
        {
            return new ClientEntity(id, ClientEntityKind.RemotePlayer, 0, new Vector3(x, 0f, z), 0f, 0u, 100, 100, false, 1);
        }

        public static ClientEntity Mob(uint id, float x, float z, int hp, bool dead)
        {
            return new ClientEntity(id, ClientEntityKind.Mob, 1, new Vector3(x, 0f, z), 0f, 0u, hp, MOB_MAX_HP, dead, 1);
        }

        public bool TryGet(uint entityId, out ClientEntity entity) => _entities.TryGetValue(entityId, out entity);

        public string GetName(uint entityId) => null;

        public void CopyIds(List<uint> into)
        {
            into.Clear();
            into.AddRange(_entities.Keys);
        }

        public void Put(ClientEntity entity) => _entities[entity.EntityId] = entity;

        public void Change(ClientEntity entity)
        {
            _entities[entity.EntityId] = entity;
            _stateChanged?.Invoke(entity.EntityId);
        }
    }
}
