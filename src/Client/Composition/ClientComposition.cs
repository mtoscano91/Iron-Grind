using System;
using IronGrind.Client.Catalog;
using IronGrind.Client.Entities;
using IronGrind.Client.Mirrors;
using IronGrind.Client.Requests;
using IronGrind.Client.Session;
using IronGrind.CombatUI;
using IronGrind.ItemDatabase;
using IronGrind.LevelingSystem;
using IronGrind.Networking;
using IronGrind.SkillSystem;
using IronGrind.UI.CombatUI;

namespace IronGrind.Client.Composition
{
    /// <summary>
    /// The client composition root as a pure builder (Client State Mirror Story 012; ADR-012): creates the dispatcher,
    /// catalogs, mirrors, senders and tick clock for one <see cref="ClientZoneSession"/>, registers every mirror's
    /// handlers, and hands the views to <see cref="SkillBarPresenter"/> through <see cref="WirePresenter"/>. Constructor
    /// injection only, no singletons, no UnityEngine objects. A MonoBehaviour shell owns one instance, calls
    /// <see cref="Tick"/> and <see cref="Dispose"/>.
    /// </summary>
    /// <remarks>
    /// <para>The local class is a parameter (user decision 2026-12-09): the client has no wire source for its own class
    /// yet; the dev bootstrap passes its config's class. A wire source for the class is tech debt.</para>
    /// <para>The shell must run <see cref="Tick"/> before the presenter's <c>Update</c> (give the shell a lower
    /// <c>DefaultExecutionOrder</c>), so the dispatcher drain precedes the presenter's reads.</para>
    /// <para>Not thread safe; main thread only. <see cref="Tick"/> does not allocate.</para>
    /// </remarks>
    public sealed class ClientComposition : IDisposable
    {
        private readonly ClientZoneSession _session;
        private bool _disposed;
        private SkillBarPresenter _presenter;

        /// <summary>Builds and wires everything for <paramref name="session"/>.</summary>
        /// <param name="session">The zone session; the composition sets its message dispatcher.</param>
        /// <param name="clock">Monotonic clock for the death, party and chat mirrors and the tick clock's extrapolation.</param>
        /// <param name="skillCatalog">Foundation skill catalog.</param>
        /// <param name="classes">Class registry (class skills for the skill mirror and binding menu).</param>
        /// <param name="items">Item database.</param>
        /// <param name="localClassType">The local player's class byte (parameter until a wire source exists).</param>
        /// <exception cref="ArgumentNullException">A reference argument is null.</exception>
        public ClientComposition(ClientZoneSession session, IClientSessionClock clock, ISkillCatalog skillCatalog,
            IClassRegistry classes, IItemDatabase items, byte localClassType)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
            if (clock == null) throw new ArgumentNullException(nameof(clock));
            if (skillCatalog == null) throw new ArgumentNullException(nameof(skillCatalog));
            if (classes == null) throw new ArgumentNullException(nameof(classes));
            if (items == null) throw new ArgumentNullException(nameof(items));

            Items = items;
            Dispatcher = new ClientMessageDispatcher();
            SkillCatalog = new ClientSkillCatalog(skillCatalog);
            BindingMenuCatalog = new ClientBindingMenuCatalog(classes, items, localClassType);
            Presentation = new ClientActionSlotPresentationSource(SkillCatalog, items);
            TargetSelection = new ClientTargetSelection();
            TickClock = new SessionTickClock(session, clock);
            MpBarFlash = new MpBarFlashRelay();
            ReduceMotion = new ReduceMotionOffSource();

            SkillCastSender = new ClientSkillCastRequestSender(session);
            UseItemSender = new ClientUseItemRequestSender(session);
            TargetSender = new ClientTargetRequestSender(session, TargetSelection);
            AutoAttackSender = new ClientAutoAttackRequestSender(session);
            LayoutSender = new ClientActionBarLayoutSender(session);

            Potions = new PotionClientCooldowns(items, UseItemSender);
            Resources = new ClientResourceMirror(session);
            Targets = new ClientTargetMirror(session, TargetSelection);
            AutoAttack = new ClientAutoAttackMirror(session);
            // BindingMenuCatalog.ClassSkills is classes.GetClassSkills(localClassType), or empty for an unknown class.
            Skills = new ClientSkillStateMirror(session, SkillCatalog, BindingMenuCatalog.ClassSkills);
            Layout = new ClientActionBarLayoutMirror();
            Inventory = new ClientInventoryPotionMirror(Potions, BindingMenuCatalog.PotionItems, items, Resources);
            Death = new ClientDeathStateMirror(session, clock);
            Party = new ClientPartyStateMirror(clock);
            Chat = new ClientChatState(session, clock, Party);

            // Entity Display Story 009: registry, render poses, local facing and the movement intent sender.
            Entities = new ClientEntityRegistry(session);
            LocalFacing = new LocalFacingSource();
            PositionSource = new LastServerPositionSource(Entities, LocalFacing);
            MovementSender = new ClientMovementIntentSender(session, TickClock);

            RegisterMessageHandlers();
            AddZoneExitListeners();
            SubscribeSnapshotHandlers();
            session.SetMessageDispatcher(Dispatcher);
        }

        /// <summary>The message dispatcher (also set on the session).</summary>
        public ClientMessageDispatcher Dispatcher { get; }

        /// <summary>The item database passed in.</summary>
        public IItemDatabase Items { get; }

        /// <summary>Client skill catalog.</summary>
        public ClientSkillCatalog SkillCatalog { get; }

        /// <summary>Binding menu catalog (disposable).</summary>
        public ClientBindingMenuCatalog BindingMenuCatalog { get; }

        /// <summary>Action slot icons and names (disposable).</summary>
        public ClientActionSlotPresentationSource Presentation { get; }

        /// <summary>Last target sent.</summary>
        public ClientTargetSelection TargetSelection { get; }

        /// <summary>Tick clock over the session's last server tick, advanced locally between envelopes (Story 013).</summary>
        public SessionTickClock TickClock { get; }

        /// <summary>Passes the "not enough mana" flash to the HUD MP bar; the HUD sets itself as the target.</summary>
        public MpBarFlashRelay MpBarFlash { get; }

        /// <summary>Placeholder Reduce Motion source, always off (settings epic).</summary>
        public IReduceMotionSource ReduceMotion { get; }

        /// <summary>Skill cast request sender.</summary>
        public ClientSkillCastRequestSender SkillCastSender { get; }

        /// <summary>Use item request sender.</summary>
        public ClientUseItemRequestSender UseItemSender { get; }

        /// <summary>Target request sender.</summary>
        public ClientTargetRequestSender TargetSender { get; }

        /// <summary>Auto-attack request sender.</summary>
        public ClientAutoAttackRequestSender AutoAttackSender { get; }

        /// <summary>Action bar layout sender.</summary>
        public ClientActionBarLayoutSender LayoutSender { get; }

        /// <summary>Potion timers and stock.</summary>
        public PotionClientCooldowns Potions { get; }

        /// <summary>HP / MP mirror.</summary>
        public ClientResourceMirror Resources { get; }

        /// <summary>Target mirror.</summary>
        public ClientTargetMirror Targets { get; }

        /// <summary>Auto-attack mirror.</summary>
        public ClientAutoAttackMirror AutoAttack { get; }

        /// <summary>Skill state mirror.</summary>
        public ClientSkillStateMirror Skills { get; }

        /// <summary>Server action bar layout mirror.</summary>
        public ClientActionBarLayoutMirror Layout { get; }

        /// <summary>Inventory and potion stock mirror.</summary>
        public ClientInventoryPotionMirror Inventory { get; }

        /// <summary>Death state mirror.</summary>
        public ClientDeathStateMirror Death { get; }

        /// <summary>Party mirror.</summary>
        public ClientPartyStateMirror Party { get; }

        /// <summary>Chat state.</summary>
        public ClientChatState Chat { get; }

        /// <summary>Zone entities: players and mobs with kind, position, HP and dead flag (Entity Display Story 009).</summary>
        public ClientEntityRegistry Entities { get; }

        /// <summary>The local player's facing for the render pose; the bootstrap binds it to the movement controller.</summary>
        public LocalFacingSource LocalFacing { get; }

        /// <summary>Render poses for entity views (last server position, ADR-017 Decision 4).</summary>
        public LastServerPositionSource PositionSource { get; }

        /// <summary>Movement intent sender for <c>ClientMovementController</c> (U-U, tick from <see cref="TickClock"/>).</summary>
        public ClientMovementIntentSender MovementSender { get; }

        /// <summary>
        /// Wires <paramref name="presenter"/> with the built views (<c>Initialize</c>, <c>InitializeAutoAttack</c>) and
        /// forwards local skill cast results and use item rejections to it. One presenter per composition.
        /// </summary>
        /// <param name="presenter">The action bar presenter.</param>
        /// <exception cref="ArgumentNullException"><paramref name="presenter"/> is null.</exception>
        /// <exception cref="InvalidOperationException">A presenter was already wired, or the composition is disposed.</exception>
        public void WirePresenter(SkillBarPresenter presenter)
        {
            if (presenter == null) throw new ArgumentNullException(nameof(presenter));
            if (_disposed || _presenter != null)
            {
                throw new InvalidOperationException("The composition is disposed or already has a presenter.");
            }

            presenter.Initialize(Layout, Skills, Potions, Death, Targets, Party, Resources, Items, SkillCastSender, Skills,
                LayoutSender, TickClock, ReduceMotion, Presentation, Chat, MpBarFlash, BindingMenuCatalog);
            presenter.InitializeAutoAttack(AutoAttack, AutoAttackSender);
            _presenter = presenter;
            Skills.LocalCastResult += presenter.OnSkillCastResult;
            Inventory.LocalUseItemRejected += presenter.OnUseItemRejected;
        }

        /// <summary>
        /// Per-frame step, in order: <c>session.Update()</c>, <c>dispatcher.Drain()</c>, <c>death.Tick()</c>,
        /// <c>chat.Tick()</c>, then the potion timers advance by <paramref name="deltaSeconds"/>. Run it before the
        /// presenter's Update. Allocation free.
        /// </summary>
        /// <param name="deltaSeconds">Frame time in seconds for the potion cooldown timers.</param>
        public void Tick(float deltaSeconds)
        {
            if (_disposed)
            {
                return;
            }

            _session.Update();
            Dispatcher.Drain();
            Death.Tick();
            Chat.Tick();
            Potions.Tick(deltaSeconds);
        }

        /// <summary>
        /// Unhooks the presenter events and the mirrors' <c>SnapshotAssembled</c> handlers, detaches the dispatcher from
        /// the session and disposes both catalogs. Idempotent.
        /// </summary>
        /// <remarks>
        /// Subscriptions between objects the composition owns (the chat state on the party mirror, the target mirror on
        /// the target selection, the dispatcher's zone exit listeners) are left in place on purpose: they share the
        /// composition's lifetime and are collected with it.
        /// </remarks>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_presenter != null)
            {
                Skills.LocalCastResult -= _presenter.OnSkillCastResult;
                Inventory.LocalUseItemRejected -= _presenter.OnUseItemRejected;
                _presenter = null;
            }

            _session.SnapshotAssembled -= Resources.OnSnapshotAssembled;
            _session.SnapshotAssembled -= Targets.OnSnapshotAssembled;
            _session.SnapshotAssembled -= AutoAttack.OnSnapshotAssembled;
            _session.SnapshotAssembled -= Skills.OnSnapshotAssembled;
            _session.SnapshotAssembled -= Death.OnSnapshotAssembled;
            _session.SnapshotAssembled -= Entities.OnSnapshotAssembled;
            _session.SetMessageDispatcher(null);
            BindingMenuCatalog.Dispose();
            Presentation.Dispose();
        }

        private void RegisterMessageHandlers()
        {
            ClientMessageDispatcher d = Dispatcher;
            d.Register(SelfResourceUpdate.MessageTypeId, Resources.OnSelfResourceUpdate);
            // One handler per type (dispatcher rule): the registry first, then the target mirror (Entity Display Story 009).
            d.Register(PlayerJoinedZone.MessageTypeId, OnPlayerJoinedZone);
            d.Register(PlayerLeftZone.MessageTypeId, OnPlayerLeftZone);
            d.Register(EntityDied.MessageTypeId, OnEntityDied);
            d.Register(MobLeftZone.MessageTypeId, OnMobLeftZone);
            d.Register(MobEnteredZone.MessageTypeId, Entities.OnMobEnteredZone);
            d.Register(EntityRespawned.MessageTypeId, Entities.OnEntityRespawned);
            d.Register(EntityHealthUpdate.MessageTypeId, Entities.OnEntityHealthUpdate);
            d.Register(EntityPositionUpdate.MessageTypeId, Entities.OnEntityPositionUpdate);
            d.Register(SelfPositionUpdate.MessageTypeId, Entities.OnSelfPositionUpdate);
            d.Register(CycleTimerBroadcast.MessageTypeId, AutoAttack.OnCycleTimerBroadcast);
            d.Register(SkillCooldownSnapshot.MessageTypeId, Skills.OnSkillCooldownSnapshot);
            d.Register(SkillUnlockNotification.MessageTypeId, Skills.OnSkillUnlockNotification);
            d.Register(SkillCastResult.MessageTypeId, Skills.OnSkillCastResult);
            d.Register(SkillCooldownUpdate.MessageTypeId, Skills.OnSkillCooldownUpdate);
            d.Register(ActionBarLayoutMessage.MessageTypeId, Layout.OnActionBarLayoutMessage);
            d.Register(InventoryFullSync.MessageTypeId, Inventory.OnInventoryFullSync);
            d.Register(InventorySlotUpdate.MessageTypeId, Inventory.OnInventorySlotUpdate);
            d.Register(UseItemResult.MessageTypeId, Inventory.OnUseItemResult);
            d.Register(UseItemRejected.MessageTypeId, Inventory.OnUseItemRejected);
            d.Register(DeathStateEntered.MessageTypeId, Death.OnDeathStateEntered);
            d.Register(RespawnConfirmed.MessageTypeId, Death.OnRespawnConfirmed);
            d.Register(PartyStateUpdate.MessageTypeId, Party.OnPartyStateUpdate);
            d.Register(PartyDisbanded.MessageTypeId, Party.OnPartyDisbanded);
            d.Register(PartyMemberHealthUpdate.MessageTypeId, Party.OnPartyMemberHealthUpdate);
            d.Register(PartyInviteReceived.MessageTypeId, Party.OnPartyInviteReceived);
            d.Register(PartyChatMessage.MessageTypeId, Chat.OnPartyChatMessage);
            d.Register(PartyChatRejected.MessageTypeId, Chat.OnPartyChatRejected);
            d.Register(PartyChatThrottled.MessageTypeId, Chat.OnPartyChatThrottled);
        }

        private void AddZoneExitListeners()
        {
            ClientMessageDispatcher d = Dispatcher;
            d.AddZoneExitListener(Resources);
            d.AddZoneExitListener(Targets);
            d.AddZoneExitListener(AutoAttack);
            d.AddZoneExitListener(Skills);
            d.AddZoneExitListener(Inventory);
            d.AddZoneExitListener(Death);
            d.AddZoneExitListener(Party);
            d.AddZoneExitListener(Chat);
            d.AddZoneExitListener(Entities);
        }

        // Shared handlers (fan-out): the target mirror does not subscribe to registry events. A throwing registry handler is
        // logged and the target mirror still runs (a dead or removed mob must not stay targeted).
        private static void LogFanOutError(Exception e)
        {
            UnityEngine.Debug.LogException(e);
        }

        private void OnPlayerJoinedZone(uint serverTick, ReadOnlySpan<byte> body)
        {
            try
            {
                Entities.OnPlayerJoinedZone(serverTick, body);
            }
            catch (Exception e)
            {
                LogFanOutError(e);
            }

            Targets.OnPlayerJoinedZone(serverTick, body);
        }

        private void OnPlayerLeftZone(uint serverTick, ReadOnlySpan<byte> body)
        {
            try
            {
                Entities.OnPlayerLeftZone(serverTick, body);
            }
            catch (Exception e)
            {
                LogFanOutError(e);
            }

            Targets.OnPlayerLeftZone(serverTick, body);
        }

        private void OnEntityDied(uint serverTick, ReadOnlySpan<byte> body)
        {
            try
            {
                Entities.OnEntityDied(serverTick, body);
            }
            catch (Exception e)
            {
                LogFanOutError(e);
            }

            Targets.OnEntityDied(serverTick, body);
        }

        private void OnMobLeftZone(uint serverTick, ReadOnlySpan<byte> body)
        {
            try
            {
                Entities.OnMobLeftZone(serverTick, body);
            }
            catch (Exception e)
            {
                LogFanOutError(e);
            }

            Targets.OnMobLeftZone(serverTick, body);
        }

        private void SubscribeSnapshotHandlers()
        {
            _session.SnapshotAssembled += Resources.OnSnapshotAssembled;
            _session.SnapshotAssembled += Targets.OnSnapshotAssembled;
            _session.SnapshotAssembled += AutoAttack.OnSnapshotAssembled;
            _session.SnapshotAssembled += Skills.OnSnapshotAssembled;
            _session.SnapshotAssembled += Death.OnSnapshotAssembled;
            _session.SnapshotAssembled += Entities.OnSnapshotAssembled;
        }
    }
}
