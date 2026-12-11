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

        [Test]
        public void test_virtualPlayerNames_lowerCaseMarker_suffixFound()
        {
            Assert.That(VirtualPlayerNames.GetSuffix("C:/p/library/vp/mppmAB/Assets"), Is.EqualTo("_vab"));
        }

        [Test]
        public void test_virtualPlayerNames_folderWithOneLetter_oneCharSuffix()
        {
            Assert.That(VirtualPlayerNames.GetSuffix("C:/p/Library/VP/_a_/Assets"), Is.EqualTo("_va"));
        }

        [Test]
        public void test_virtualPlayerNames_pathEndsAtFolder_suffixFromFolder()
        {
            Assert.That(VirtualPlayerNames.GetSuffix("C:/p/Library/VP/mppm6B3F"), Is.EqualTo("_v3f"));
        }

        [Test]
        public void test_virtualPlayerNames_markerWithoutFolder_fixedSuffix()
        {
            Assert.That(VirtualPlayerNames.GetSuffix("C:/p/Library/VP/"), Is.EqualTo("_v1"));
        }

        [Test]
        public void test_virtualPlayerNames_applyNameThatExactlyFits_notCut()
        {
            // Boundary: 12 chars + 4-char suffix = 16 = CHARACTER_NAME_MAX_LENGTH.
            Assert.That(VirtualPlayerNames.Apply("Abcdefghijkl", "_v3f", VirtualPlayerNames.CHARACTER_NAME_MAX_LENGTH),
                Is.EqualTo("Abcdefghijkl_v3f"));
        }

        [Test]
        public void test_virtualPlayerNames_applyNameOneOverFit_lastCharCut()
        {
            Assert.That(VirtualPlayerNames.Apply("Abcdefghijklm", "_v3f", VirtualPlayerNames.CHARACTER_NAME_MAX_LENGTH),
                Is.EqualTo("Abcdefghijkl_v3f"));
        }

        [Test]
        public void test_virtualPlayerNames_applyLongUsername_cutToUsernameLimit()
        {
            // Boundary: 24 = USERNAME_MAX_LENGTH; a 24-char username keeps 20 chars + the suffix.
            string result = VirtualPlayerNames.Apply("abcdefghijklmnopqrstuvwx", "_v3f", VirtualPlayerNames.USERNAME_MAX_LENGTH);

            Assert.That(result, Is.EqualTo("abcdefghijklmnopqrst_v3f"));
            Assert.That(result.Length, Is.EqualTo(VirtualPlayerNames.USERNAME_MAX_LENGTH));
        }

        [Test]
        public void test_virtualPlayerNames_applyNullName_null()
        {
            Assert.That(VirtualPlayerNames.Apply(null, "_v3f", VirtualPlayerNames.USERNAME_MAX_LENGTH), Is.Null);
        }

        [Test]
        public void test_virtualPlayerNames_applySuffixLongerThanLimit_resultCutToLimit()
        {
            Assert.That(VirtualPlayerNames.Apply("abc", "_v3f", 3), Is.EqualTo("_v3"));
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
        public void test_registryNearestMob_allMobsDead_falseAndZero()
        {
            var registry = new TwoClientFakeRegistry();
            registry.Put(TwoClientFakeRegistry.Player(LOCAL_ID, 0f, 0f));
            registry.Put(TwoClientFakeRegistry.Mob(20u, 1f, 0f, 0, true));
            registry.Put(TwoClientFakeRegistry.Mob(21u, 2f, 0f, 0, true));

            bool found = RegistryNearestMob.TryFind(registry, LOCAL_ID, new List<uint>(), out uint id);

            Assert.That(found, Is.False);
            Assert.That(id, Is.EqualTo(0u));
        }

        [Test]
        public void test_registryNearestMob_emptyRegistry_false()
        {
            Assert.That(RegistryNearestMob.TryFind(new TwoClientFakeRegistry(), LOCAL_ID, new List<uint>(), out uint id), Is.False);
            Assert.That(id, Is.EqualTo(0u));
        }

        [Test]
        public void test_registryNearestMob_equalDistanceLowerIdFirst_lowerIdReturned()
        {
            // Reverse insertion order of the other tie test: the result must not depend on iteration order.
            var registry = new TwoClientFakeRegistry();
            registry.Put(TwoClientFakeRegistry.Player(LOCAL_ID, 0f, 0f));
            registry.Put(TwoClientFakeRegistry.Mob(30u, -4f, 0f, 50, false));
            registry.Put(TwoClientFakeRegistry.Mob(31u, 4f, 0f, 50, false));

            RegistryNearestMob.TryFind(registry, LOCAL_ID, new List<uint>(), out uint id);

            Assert.That(id, Is.EqualTo(30u));
        }

        [Test]
        public void test_registryNearestMob_scratchPrefilled_staleIdsIgnored()
        {
            var registry = new TwoClientFakeRegistry();
            registry.Put(TwoClientFakeRegistry.Mob(20u, 1f, 0f, 50, false));
            var scratch = new List<uint> { 999u, 998u };

            RegistryNearestMob.TryFind(registry, LOCAL_ID, scratch, out uint id);

            Assert.That(id, Is.EqualTo(20u));
            Assert.That(scratch, Is.EqualTo(new[] { 20u }));
        }

        [Test]
        public void test_registryNearestMob_localIdZero_originUsed()
        {
            var registry = new TwoClientFakeRegistry();
            registry.Put(TwoClientFakeRegistry.Mob(20u, 50f, 0f, 50, false));
            registry.Put(TwoClientFakeRegistry.Mob(21u, 1f, 1f, 50, false));

            RegistryNearestMob.TryFind(registry, 0u, new List<uint>(), out uint id);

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

        [Test]
        public void test_targetHealthLog_diesWithUnchangedHp_deadLineLogged()
        {
            // EntityDied can arrive with the HP of the last update (the killing EHU may be dropped or come later).
            _registry.Change(TwoClientFakeRegistry.Mob(MOB_ID, 0f, 0f, 27, false));
            _registry.Change(TwoClientFakeRegistry.Mob(MOB_ID, 0f, 0f, 27, true));

            Assert.That(_lines, Is.EqualTo(new[] { "target hp=27/50 id=20", "target hp=27/50 id=20 dead" }));
        }

        [Test]
        public void test_targetHealthLog_targetClearedBeforeDeathEvent_deadLineStillLogged()
        {
            // The mirror clears the hostile target on EntityDied, possibly before the registry's StateChanged reaches us.
            _registry.Put(TwoClientFakeRegistry.Mob(MOB_ID, 0f, 0f, 27, false));
            _log.Tick();
            _lines.Clear();
            _target = 0u;

            _registry.Change(TwoClientFakeRegistry.Mob(MOB_ID, 0f, 0f, 27, true));
            _log.Tick();

            Assert.That(_lines, Is.EqualTo(new[] { "target hp=27/50 id=20 dead", "target cleared id=20" }));
        }

        [Test]
        public void test_targetHealthLog_tickAfterTargetSet_setLineWithHp()
        {
            _registry.Put(TwoClientFakeRegistry.Mob(MOB_ID, 0f, 0f, 50, false));

            _log.Tick();

            Assert.That(_lines, Is.EqualTo(new[] { "target set id=20 hp=50/50" }));
        }

        [Test]
        public void test_targetHealthLog_tickTargetUnknown_setLineSaysUnknown()
        {
            _log.Tick();

            Assert.That(_lines, Is.EqualTo(new[] { "target set id=20 (unknown to the registry)" }));
        }

        [Test]
        public void test_targetHealthLog_tickTargetUnchanged_silent()
        {
            _registry.Put(TwoClientFakeRegistry.Mob(MOB_ID, 0f, 0f, 50, false));
            _log.Tick();
            _lines.Clear();

            _log.Tick();

            Assert.That(_lines, Is.Empty);
        }

        [Test]
        public void test_targetHealthLog_tickTargetSwitched_clearedThenSet()
        {
            _registry.Put(TwoClientFakeRegistry.Mob(MOB_ID, 0f, 0f, 50, false));
            _registry.Put(TwoClientFakeRegistry.Mob(OTHER_MOB_ID, 0f, 0f, 40, false));
            _log.Tick();
            _lines.Clear();
            _target = OTHER_MOB_ID;

            _log.Tick();

            Assert.That(_lines, Is.EqualTo(new[] { "target cleared id=20", "target set id=21 hp=40/50" }));
        }

        [Test]
        public void test_targetHealthLog_setLineThenSameHpChange_noDuplicate()
        {
            _registry.Put(TwoClientFakeRegistry.Mob(MOB_ID, 0f, 0f, 50, false));
            _log.Tick();
            _lines.Clear();

            _registry.Change(TwoClientFakeRegistry.Mob(MOB_ID, 2f, 0f, 50, false));

            Assert.That(_lines, Is.Empty);
        }

        [Test]
        public void test_targetHealthLog_idZero_silent()
        {
            _target = 0u;

            _log.OnStateChanged(0u);

            Assert.That(_lines, Is.Empty);
        }

        [Test]
        public void test_targetHealthLog_targetUnknownToRegistry_silent()
        {
            _log.OnStateChanged(MOB_ID);

            Assert.That(_lines, Is.Empty);
        }

        [Test]
        public void test_targetHealthLog_maxHpOnlyChange_logged()
        {
            _registry.Change(TwoClientFakeRegistry.Mob(MOB_ID, 0f, 0f, 40, false));
            _registry.Change(new ClientEntity(MOB_ID, ClientEntityKind.Mob, 1, Vector3.zero, 0f, 0u, 40, 60, false, 1));

            Assert.That(_lines, Is.EqualTo(new[] { "target hp=40/50 id=20", "target hp=40/60 id=20" }));
        }

        [Test]
        public void test_targetHealthLog_tickOnDeadTarget_setLineWithDead()
        {
            _registry.Put(TwoClientFakeRegistry.Mob(MOB_ID, 0f, 0f, 0, true));

            _log.Tick();

            Assert.That(_lines, Is.EqualTo(new[] { "target set id=20 hp=0/50 dead" }));
        }

        [Test]
        public void test_targetHealthLog_tickTargetToNone_onlyClearedLine()
        {
            _registry.Put(TwoClientFakeRegistry.Mob(MOB_ID, 0f, 0f, 50, false));
            _log.Tick();
            _lines.Clear();
            _target = 0u;

            _log.Tick();

            Assert.That(_lines, Is.EqualTo(new[] { "target cleared id=20" }));
        }

        [Test]
        public void test_targetHealthLog_deathAfterClearedLine_silent()
        {
            // Documented: once Tick has logged "target cleared", the old id is no longer followed.
            _registry.Put(TwoClientFakeRegistry.Mob(MOB_ID, 0f, 0f, 27, false));
            _log.Tick();
            _target = 0u;
            _log.Tick();
            _lines.Clear();

            _registry.Change(TwoClientFakeRegistry.Mob(MOB_ID, 0f, 0f, 27, true));

            Assert.That(_lines, Is.Empty);
        }

        [Test]
        public void test_targetHealthLog_tickAfterDispose_silent()
        {
            _log.Dispose();

            _log.Tick();

            Assert.That(_lines, Is.Empty);
        }
    }

    [TestFixture]
    internal sealed class TwoClientHarness_EntityLifecycleLog_Tests
    {
        private TwoClientFakeRegistry _registry;
        private List<string> _lines;
        private EntityLifecycleLog _log;

        [SetUp]
        public void SetUp()
        {
            _registry = new TwoClientFakeRegistry();
            _lines = new List<string>();
            _log = new EntityLifecycleLog(_registry, _lines.Add);
        }

        [TearDown]
        public void TearDown()
        {
            _log.Dispose();
        }

        [Test]
        public void test_entityLifecycleLog_mobAdded_lineWithTypeAndHp()
        {
            _registry.Add(TwoClientFakeRegistry.Mob(20u, 0f, 0f, 50, false));

            Assert.That(_lines, Is.EqualTo(new[] { "entity added id=20 kind=Mob type=1 hp=50/50" }));
        }

        [Test]
        public void test_entityLifecycleLog_playerAdded_lineWithoutType()
        {
            _registry.Add(TwoClientFakeRegistry.Player(8u, 0f, 0f));

            Assert.That(_lines, Is.EqualTo(new[] { "entity added id=8 kind=RemotePlayer hp=100/100" }));
        }

        [Test]
        public void test_entityLifecycleLog_deadMobAdded_deadSuffix()
        {
            _registry.Add(TwoClientFakeRegistry.Mob(20u, 0f, 0f, 0, true));

            Assert.That(_lines, Is.EqualTo(new[] { "entity added id=20 kind=Mob type=1 hp=0/50 dead" }));
        }

        [Test]
        public void test_entityLifecycleLog_removed_line()
        {
            _registry.Add(TwoClientFakeRegistry.Mob(20u, 0f, 0f, 50, false));
            _lines.Clear();

            _registry.Remove(20u);

            Assert.That(_lines, Is.EqualTo(new[] { "entity removed id=20" }));
        }

        [Test]
        public void test_entityLifecycleLog_addedButUnknown_idOnly()
        {
            _log.OnAdded(99u);

            Assert.That(_lines, Is.EqualTo(new[] { "entity added id=99" }));
        }

        [Test]
        public void test_entityLifecycleLog_afterDispose_silentAndUnsubscribed()
        {
            _log.Dispose();
            _log.Dispose();

            _registry.Add(TwoClientFakeRegistry.Mob(20u, 0f, 0f, 50, false));
            _registry.Remove(20u);
            _log.OnAdded(21u);
            _log.OnRemoved(21u);

            Assert.That(_lines, Is.Empty);
            Assert.That(_registry.AddedSubscriberCount, Is.EqualTo(0));
            Assert.That(_registry.RemovedSubscriberCount, Is.EqualTo(0));
        }

        [Test]
        public void test_entityLifecycleLog_nullArguments_throw()
        {
            Assert.Throws<ArgumentNullException>(() => new EntityLifecycleLog(null, _ => { }));
            Assert.Throws<ArgumentNullException>(() => new EntityLifecycleLog(_registry, null));
        }
    }

    /// <summary>Minimal registry for the story 010 harness helpers.</summary>
    internal sealed class TwoClientFakeRegistry : IClientEntityRegistry
    {
        private const int MOB_MAX_HP = 50;
        private readonly Dictionary<uint, ClientEntity> _entities = new Dictionary<uint, ClientEntity>();
        private Action<uint> _stateChanged;

        public int Count => _entities.Count;
        private Action<uint> _added;
        private Action<uint> _removed;

        public event Action<uint> Added
        {
            add => _added += value;
            remove => _added -= value;
        }

        public event Action<uint> Removed
        {
            add => _removed += value;
            remove => _removed -= value;
        }

        public event Action<uint> StateChanged
        {
            add => _stateChanged += value;
            remove => _stateChanged -= value;
        }

        public int StateChangedSubscriberCount => _stateChanged == null ? 0 : _stateChanged.GetInvocationList().Length;

        public int AddedSubscriberCount => _added == null ? 0 : _added.GetInvocationList().Length;

        public int RemovedSubscriberCount => _removed == null ? 0 : _removed.GetInvocationList().Length;

        public void Add(ClientEntity entity)
        {
            _entities[entity.EntityId] = entity;
            _added?.Invoke(entity.EntityId);
        }

        public void Remove(uint entityId)
        {
            _entities.Remove(entityId);
            _removed?.Invoke(entityId);
        }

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
