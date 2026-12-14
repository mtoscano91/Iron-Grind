using System;
using System.Collections.Generic;
using System.Globalization;
using IronGrind.Authentication;
using IronGrind.CharacterStats;
using IronGrind.Client.Auth;
using IronGrind.Client.Composition;
using IronGrind.Client.Entities;
using IronGrind.Client.Mirrors;
using IronGrind.Client.Movement;
using IronGrind.Client.Session;
using IronGrind.Client.Targeting;
using IronGrind.DevHarness.Movement;
using IronGrind.DevHarness.Session;
using IronGrind.ItemDatabase;
using IronGrind.LevelingSystem;
using IronGrind.SkillSystem;
using IronGrind.UI.CombatUI;
using IronGrind.UI.PlayerResources;
using IronGrind.UI.TargetFrame;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.UIElements;

namespace IronGrind.DevHarness.ClientBootstrap
{
    /// <summary>
    /// Editor-only dev bootstrap for Client State Mirror Story 012: registers if needed, logs in, enters the zone and wires
    /// the action bar presenter to a real <see cref="ClientComposition"/>. Never logs the password or the token.
    /// Settings come from a <see cref="ZoneEntryHarnessConfig"/> asset with the same command-line overrides as
    /// <see cref="ZoneEntryDevHarness"/>. The local class is the config's class (user decision 2026-12-09, TD-130).
    /// Story 013 adds <see cref="ClientBootstrapRunLog"/> Console lines and an optional Editor pause at the first snapshot.
    /// Entity Display Story 009 adds the entity views (<see cref="EntityViewPool"/>), the movement controller with the real
    /// intent sender (its GameObject starts inactive and is activated after <c>Initialize</c>, so its <c>Start</c> never falls
    /// back to the logging sink), the camera following the local player's view, and the local facing binding.
    /// TD-135: "Use Mouse Input" feeds the left mouse button to the joystick in the Game view (untick it in the Device
    /// Simulator), and the debug buttons are UI Toolkit buttons on the action bar document with the <c>touch-blocker</c>
    /// class, so a press on them is a click and never starts the joystick (IMGUI buttons are invisible to the hit test).
    /// </summary>
    public sealed class ClientBootstrapDevHarness : MonoBehaviour
    {
        /// <summary>Zone exit (Entity Display Story 009): resets movement, unbinds the facing, drops the camera target.</summary>
        private sealed class ZoneExitAdapter : IClientZoneExitListener
        {
            private readonly ClientBootstrapDevHarness _owner;

            public ZoneExitAdapter(ClientBootstrapDevHarness owner)
            {
                _owner = owner;
            }

            public void OnZoneExit() => _owner.OnZoneExit();
        }

        private const string LOG_PREFIX = "[ClientBootstrap] ";
        private const string TIMESTAMP_FORMAT = "yyyy-MM-ddTHH:mm:ss.fffZ";
        private const string ITEM_ASSET_FOLDER = "Assets/data/items";
        private const int HARNESS_FRAME_RATE = 30;
        private const float BUTTON_X = 10f;
        // Below the player HP / MP panel (8 dp margin + 46 dp).
        private const float BUTTON_TOP = 64f;
        private const float BUTTON_GAP = 10f;
        private const float BUTTON_WIDTH = 160f;
        private const float BUTTON_HEIGHT = 40f;
        private const string DEBUG_PANEL_NAME = "ClientBootstrapDebugButtons";
        private const string HUD_ROOT_NAME = "CombatUI_Root";

        [SerializeField] private ZoneEntryHarnessConfig _config;
        [SerializeField] private SkillDatabase _skillDatabase;
        [SerializeField] private ClassDatabase _classDatabase;
        [SerializeField] private SkillBarPresenter _presenter;
        [SerializeField] private ClientCompositionRoot _root;

        [Header("Entity Display (Story 009)")]
        [Tooltip("Assets/data/EntityDisplay/EntityVisualCatalog.asset")]
        [SerializeField] private EntityVisualCatalog _entityCatalog;
        [Tooltip("Assets/data/EntityDisplay/EntityDisplayConfig.asset")]
        [SerializeField] private EntityDisplayConfig _entityConfig;
        [Tooltip("Movement controller (with the movement HUD UIDocument); its GameObject must start inactive.")]
        [SerializeField] private ClientMovementController _movement;
        [Tooltip("The camera follow on the Main Camera (also assigned to the movement controller).")]
        [SerializeField] private MovementCameraFollow _cameraFollow;
        [Tooltip("TD-135: the left mouse button acts as one finger (the Game view mouse does not reach EnhancedTouch on a "
                 + "machine with a touchscreen). Untick it in the Device Simulator, whose touches go through EnhancedTouch. "
                 + "Can be switched during Play.")]
        [SerializeField] private bool _useMouseInput = true;

        [Tooltip("Story 013 AC-CUI-3: pause the Editor (Debug.Break) at the end of the frame that assembles the first entry "
                 + "snapshot, so the first bar fill can be stepped frame by frame without stepping through the connect.")]
        [SerializeField] private bool _pauseOnFirstSnapshot;

        /// <summary>JsonUtility overlay: sets the private serialized URL field of <see cref="AuthClientConfig"/>.</summary>
        [Serializable]
        private sealed class GatewayUrlOverlay
        {
            // The name must equal AuthClientConfig's private serialized field for JsonUtility.FromJsonOverwrite.
            public string _gatewayBaseUrl;
        }

        private string _username;
        private string _characterName;
        private string _password;
        private string _gatewayUrl;
        private string _zoneHostOverride;
        private AuthClientConfig _authConfig;
        private bool _destroyed;
        private AuthClient _authClient;
        private AuthClientLoginService _login;
        private UnityClientSessionClock _clock;
        private ClientZoneSession _session;
        private ClientComposition _composition;
        private GameObject _networkGo;
        private byte[] _lastSnapshot = new byte[0];
        private int _lastSnapshotLength;
        private bool _pausedOnSnapshot;
        private ClientBootstrapRunLog _runLog;
        private readonly List<ItemID> _itemIds = new List<ItemID>();
        private GameObject _poolGo;
        private EntityViewPool _pool;
        private EntityView _followedView;
        private TargetHealthLog _targetHealthLog;
        private TargetFrameController _targetFrame;
        private TargetRingController _targetRing;
        private PlayerResourceController _playerResources;
        private EntityLifecycleLog _entityLifecycleLog;
        private readonly List<uint> _nearestScratch = new List<uint>();
        private VisualElement _debugRoot;
        private VisualElement _debugPanel;
        private Button _dropButton;
        private bool _appliedMouseInput;

        private bool _overridesApplied;
        private bool _previousRunInBackground;
        private int _previousVSyncCount;
        private int _previousTargetFrameRate;

        private void OnEnable()
        {
            if (_overridesApplied)
            {
                return;
            }

            _previousRunInBackground = Application.runInBackground;
            _previousVSyncCount = QualitySettings.vSyncCount;
            _previousTargetFrameRate = Application.targetFrameRate;
            _overridesApplied = true;
            Application.runInBackground = true;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = HARNESS_FRAME_RATE;
        }

        private void OnDisable()
        {
            RestoreOverrides();
        }

        private void RestoreOverrides()
        {
            if (!_overridesApplied)
            {
                return;
            }

            _overridesApplied = false;
            Application.runInBackground = _previousRunInBackground;
            QualitySettings.vSyncCount = _previousVSyncCount;
            Application.targetFrameRate = _previousTargetFrameRate;
        }

        private void Start()
        {
            if (_config == null || _skillDatabase == null || _classDatabase == null || _presenter == null || _root == null)
            {
                Debug.LogError("ClientBootstrapDevHarness: assign the config, skill database, class database, presenter and root.");
                enabled = false;
                return;
            }

            if (_entityCatalog == null || _entityConfig == null || _movement == null || _cameraFollow == null)
            {
                Debug.LogError("ClientBootstrapDevHarness: assign the entity catalog, entity config, movement controller and "
                               + "camera follow (run IronGrind/Entity Display/Set Up ClientBootstrap Scene).");
                enabled = false;
                return;
            }

            if (_presenter.GetComponent<UnityEngine.UIElements.UIDocument>() == null)
            {
                Debug.LogError("ClientBootstrapDevHarness: the presenter has no UIDocument (the action bar document is the "
                               + "movement controller's second touch-blocker panel).");
                enabled = false;
                return;
            }

            if (_movement.gameObject.activeSelf)
            {
                Debug.LogWarning("ClientBootstrapDevHarness: the movement controller's GameObject should start inactive; "
                                 + "it is deactivated now and re-initialized after the composition is built. A following "
                                 + "'UIDocument has no root' error from ClientMovementController is expected and harmless.");
                _movement.gameObject.SetActive(false);
            }

            ZoneEntryHarnessSettings settings = ZoneEntryHarnessSettings.Resolve(
                Environment.GetCommandLineArgs(), _config.Username, _config.Password, _config.CharacterName,
                _config.GatewayBaseUrl, _config.ZoneHostOverride, false);
            // Story 010: a Multiplayer Play Mode virtual player gets its own account (suffix from its Library/VP folder).
            string vpSuffix = VirtualPlayerNames.GetSuffix(Application.dataPath);
            _username = VirtualPlayerNames.Apply(settings.Username, vpSuffix, VirtualPlayerNames.USERNAME_MAX_LENGTH);
            _characterName = VirtualPlayerNames.Apply(settings.CharacterName, vpSuffix, VirtualPlayerNames.CHARACTER_NAME_MAX_LENGTH);
            Milestone((vpSuffix != null ? "virtual player" : "main editor") + ": user=" + _username
                      + " character=" + _characterName);
            _password = settings.Password;
            _gatewayUrl = settings.GatewayUrl;
            _zoneHostOverride = settings.ZoneHostOverride;

            if (!TryBuildAuth())
            {
                enabled = false;
                return;
            }

            RegisterThenStartSession(_characterName);
        }

        private bool TryBuildAuth()
        {
            try
            {
                _authConfig = ScriptableObject.CreateInstance<AuthClientConfig>();
                JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(new GatewayUrlOverlay { _gatewayBaseUrl = _gatewayUrl }), _authConfig);
                var authTransport = gameObject.AddComponent<UnityWebRequestAuthTransport>();
                _authClient = new AuthClient(_authConfig, authTransport, authTransport);
                _login = new AuthClientLoginService(_authClient);
                _clock = new UnityClientSessionClock();
                return true;
            }
            catch (Exception e)
            {
                Milestone("setup failed: " + e.GetType().Name + ": " + e.Message);
                return false;
            }
        }

        private void RegisterThenStartSession(string character)
        {
            _authClient.Register(_username, _password, character, _config.ClassType, result =>
            {
                if (result.Success)
                {
                    Milestone("register ok user=" + _username);
                    StartSession();
                }
                else if (result.ErrorCode == RegistrationError.UsernameTaken)
                {
                    Milestone("register skipped (username taken) user=" + _username);
                    StartSession();
                }
                else
                {
                    Milestone("register failed user=" + _username + " error=" + result.ErrorCode);
                }
            });
        }

        private void StartSession()
        {
            // The register callback can arrive after play mode was exited: build nothing on a destroyed harness.
            if (_destroyed)
            {
                return;
            }

            try
            {
                var sessionConfig = new ClientZoneSessionConfig
                {
                    HeartbeatIntervalSeconds = _config.HeartbeatIntervalSeconds,
                    FragmentReassemblyTimeoutSeconds = _config.FragmentReassemblyTimeoutSeconds,
                    ConnectTimeoutSeconds = _config.ConnectTimeoutSeconds,
                    MaxClientSnapshotFragments = _config.MaxClientSnapshotFragments,
                    ZoneHostOverride = _zoneHostOverride ?? "",
                    GatewayBaseUrl = _gatewayUrl,
                };

                NgoZoneClientTransport transport = CreateNetworkObjects();
                _session = new ClientZoneSession(sessionConfig, _login, transport, _clock, Milestone);

                var classRegistry = new ClassRegistry();
                _classDatabase.RegisterAll(classRegistry);
                IronGrind.ItemDatabase.ItemDatabase items = LoadAllItems();
                _composition = new ClientComposition(_session, _clock, _skillDatabase, classRegistry, items, _config.ClassType);
                _root.Attach(_composition, _presenter);
                _runLog = new ClientBootstrapRunLog(_composition, _session, _composition.BindingMenuCatalog.ClassSkills,
                    _itemIds, () => _presenter != null ? _presenter.Layout : null, Milestone);
                WireEntityDisplayAndMovement();

                _session.SnapshotAssembled += OnSnapshotAssembled;
                _session.Entered += OnEntered;
                _session.EntryFailed += OnEntryFailed;
                _session.SessionEnded += OnSessionEnded;
                _session.Begin(_username, _password);
            }
            catch (Exception e)
            {
                Milestone("session setup failed: " + e.GetType().Name + ": " + e.Message);
                _runLog?.Dispose();
                _runLog = null;
                // A half-built setup (e.g. WirePresenter threw after the composition attached to the session) is torn
                // down here: the root may never have stored the composition, and the buttons must not show.
                DisposeEntityDisplay();
                // The controller must not keep the sender of the composition disposed below.
                _movement.gameObject.SetActive(false);
                _movement.SetExtraHitTestDocument(null);
                _composition?.Dispose();
                _composition = null;
                _session = null;
                if (_networkGo != null)
                {
                    Destroy(_networkGo);
                    _networkGo = null;
                }
            }
        }

        // Entity Display Story 009 (AC-3, AC-5): view pool, movement controller with the real sender, zone exit adapter.
        private void WireEntityDisplayAndMovement()
        {
            _poolGo = new GameObject("EntityViewPool");
            _pool = _poolGo.AddComponent<EntityViewPool>();
            _pool.Initialize(_composition.Entities, _composition.PositionSource, _entityCatalog, _entityConfig);

            _composition.Dispatcher.AddZoneExitListener(new ZoneExitAdapter(this));
            ClientTargetMirror targets = _composition.Targets;
            _targetHealthLog = new TargetHealthLog(_composition.Entities, () => targets.HostileTargetId, Milestone);
            _entityLifecycleLog = new EntityLifecycleLog(_composition.Entities, Milestone);
            _targetFrame = new TargetFrameController(targets, _composition.Entities, _composition.Death,
                _entityCatalog.GetMobName, OnTargetFrameTapped);
            _targetRing = new TargetRingController(targets, _composition.Entities, _composition.Death, _pool.TryGetView,
                _entityConfig);
            _playerResources = new PlayerResourceController(_composition.Resources, _composition.Death);
            _composition.MpBarFlash.SetTarget(_playerResources);
            var mobTap = new MobTapSelector(_composition.Entities,
                new EntityViewScreenBounds(_pool, _cameraFollow.GetComponent<Camera>()), targets, _composition.Death,
                PixelsPerDp, OnMobTapped);
            _movement.SetWorldTap(mobTap.TryTap);

            // Null prohibited source = never prohibited (no client stun / root state yet; the server refuses movement anyway).
            _movement.Initialize(null, _composition.MovementSender);
            // Set while the controller is inactive: its Awake / OnEnable keep this source and enable it.
            ApplyTouchSource();
            _movement.SetExtraHitTestDocument(_presenter.GetComponent<UIDocument>());
            _movement.gameObject.SetActive(true);
            Milestone("entity view pool and movement controller wired (real MovementIntent sender)");
        }

        // TD-135: the controller reads the mouse (Game view) or EnhancedTouch (Device Simulator, real touch).
        private void ApplyTouchSource()
        {
            _appliedMouseInput = _useMouseInput;
            _movement.SetTouchSource(_useMouseInput ? new MouseTouchSource() : new EnhancedTouchSource());
            Milestone("touch source: " + (_useMouseInput ? "mouse" : "EnhancedTouch"));
        }

        private void Update()
        {
            UpdateDebugButtons();

            // The Inspector checkbox can be switched during Play (Game view ↔ Device Simulator).
            if (_movement != null && _composition != null && _useMouseInput != _appliedMouseInput)
            {
                ApplyTouchSource();
            }

            // Runs after the root's Update (-100): this frame's messages are drained and the pool has rented views.
            if (_composition == null || _session == null || _pool == null)
            {
                return;
            }

            _targetHealthLog?.Tick();
            TickHud();

            // Rebinds when the controller's facing object changed (Initialize after Start rebuilds its AutoRunState).
            if (_session.State == ClientZoneSessionState.Entered && _movement != null && _movement.State != null
                && _composition.LocalFacing.BoundFacing != _movement.State.Facing)
            {
                _composition.LocalFacing.Bind(_movement.State.Facing);
            }

            uint localId = _session.LocalEntityId;
            EntityView view = null;
            if (localId != 0u && _pool.TryGetView(localId, out EntityView found))
            {
                view = found;
            }

            if (view != _followedView)
            {
                _followedView = view;
                _cameraFollow.SetTarget(view != null ? view.transform : null);
                Milestone(view != null
                    ? "camera follows the local view entity=" + localId.ToString(CultureInfo.InvariantCulture)
                    : "camera target cleared (no local view)");
            }
        }

        // On the action bar document: it has the safe-area root and is the movement controller's second touch-blocker panel.
        private void TickHud()
        {
            UIDocument document = _presenter != null ? _presenter.GetComponent<UIDocument>() : null;
            if (_targetFrame == null || _playerResources == null || document == null || document.rootVisualElement == null)
            {
                return;
            }

            VisualElement hudRoot = document.rootVisualElement.Q<VisualElement>(HUD_ROOT_NAME);
            bool reduceMotion = _composition.ReduceMotion.IsReduceMotionOn;
            _playerResources.Attach(hudRoot);
            _playerResources.Tick(Time.unscaledDeltaTime, reduceMotion);
            _targetFrame.Attach(hudRoot);
            _targetFrame.Tick(reduceMotion);
        }

        // Screen pixels per dp of the action bar panel (1 until it is laid out).
        private float PixelsPerDp()
        {
            UIDocument document = _presenter != null ? _presenter.GetComponent<UIDocument>() : null;
            IPanel panel = document != null ? document.rootVisualElement?.panel : null;
            if (panel == null)
            {
                return 1f;
            }

            const float PROBE_PX = 100f;
            float dp = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(PROBE_PX, 0f)).x
                - RuntimePanelUtils.ScreenToPanel(panel, Vector2.zero).x;
            return dp > 0f ? PROBE_PX / dp : 1f;
        }

        private void OnMobTapped(uint mobId)
        {
            _composition?.TargetSender.SendSetTarget(mobId);
            Milestone("SetTarget sent id=" + mobId.ToString(CultureInfo.InvariantCulture) + " (tap)");
        }

        private void OnTargetFrameTapped()
        {
            _composition?.TargetSender.SendSetTarget(0u);
            Milestone("target frame tapped: deselect sent");
        }

        private void OnZoneExit()
        {
            if (_movement != null)
            {
                _movement.ResetMovement();
            }

            _composition?.LocalFacing.Unbind();
            _followedView = null;
            if (_cameraFollow != null)
            {
                _cameraFollow.SetTarget(null);
            }
        }

        private void DisposeEntityDisplay()
        {
            if (_movement != null)
            {
                _movement.SetWorldTap(null);
            }

            _targetFrame?.Dispose();
            _targetFrame = null;
            _targetRing?.Dispose();
            _targetRing = null;
            _composition?.MpBarFlash.SetTarget(null);
            _playerResources?.Dispose();
            _playerResources = null;
            _targetHealthLog?.Dispose();
            _targetHealthLog = null;
            _entityLifecycleLog?.Dispose();
            _entityLifecycleLog = null;
            if (_pool != null)
            {
                _pool.Dispose();
                _pool = null;
            }

            if (_poolGo != null)
            {
                Destroy(_poolGo);
                _poolGo = null;
            }

            _followedView = null;
        }

        private NgoZoneClientTransport CreateNetworkObjects()
        {
            // Inactive first so NetworkManager.Awake reads a NetworkConfig that is already in place.
            _networkGo = new GameObject("ClientBootstrapNetworkManager");
            _networkGo.SetActive(false);
            var manager = _networkGo.AddComponent<NetworkManager>();
            var unityTransport = _networkGo.AddComponent<UnityTransport>();
            // Must equal the zone server's NetworkConfig: NGO compares a config hash on connect.
            manager.NetworkConfig = ZoneEntryDevHarness.CreateNetworkConfig(unityTransport);
            var transport = _networkGo.AddComponent<NgoZoneClientTransport>();
            _networkGo.SetActive(true);
            transport.Init(manager, unityTransport);
            return transport;
        }

        private IronGrind.ItemDatabase.ItemDatabase LoadAllItems()
        {
            var records = new List<ItemDefinition>();
            _itemIds.Clear();
            foreach (string guid in UnityEditor.AssetDatabase.FindAssets("t:ItemDefinition", new[] { ITEM_ASSET_FOLDER }))
            {
                var def = UnityEditor.AssetDatabase.LoadAssetAtPath<ItemDefinition>(UnityEditor.AssetDatabase.GUIDToAssetPath(guid));
                if (def != null)
                {
                    records.Add(def);
                    _itemIds.Add(def.ItemId);
                }
            }

            var db = new IronGrind.ItemDatabase.ItemDatabase();
            db.Initialize(records);
            Milestone("loaded " + records.Count.ToString(CultureInfo.InvariantCulture) + " item definitions");
            return db;
        }

        private void OnSnapshotAssembled(byte[] buffer, int length)
        {
            // The buffer is reused by the session: keep a copy. Reallocates only when a snapshot grows.
            if (_lastSnapshot.Length < length)
            {
                _lastSnapshot = new byte[length];
            }

            Buffer.BlockCopy(buffer, 0, _lastSnapshot, 0, length);
            _lastSnapshotLength = length;
            Milestone("snapshot assembled bytes=" + length.ToString(CultureInfo.InvariantCulture));
            if (_pauseOnFirstSnapshot && !_pausedOnSnapshot)
            {
                _pausedOnSnapshot = true;
                Milestone("pausing the Editor at the end of this frame (Pause On First Snapshot); press Step to advance");
                Debug.Break();
            }
        }

        private void OnEntered()
        {
            Milestone("entered entity=" + _session.LocalEntityId.ToString(CultureInfo.InvariantCulture)
                      + " serverTick=" + _session.LastServerTick.ToString(CultureInfo.InvariantCulture));
        }

        private void LateUpdate()
        {
            // After the root's Update (composition tick) and the presenter's Update: logs what this frame received.
            _runLog?.Tick();
            // After the view pool (-50) moved the views, so the ring sits under the mob as drawn.
            _targetRing?.Tick();
        }

        private void OnEntryFailed(ZoneEntryFailureReason reason)
        {
            Milestone("entry failed reason=" + reason);
        }

        private void OnSessionEnded()
        {
            Milestone("session ended");
            // Forget the old snapshot so the target button cannot send a stale id after a reconnect.
            _lastSnapshotLength = 0;
        }

        // TD-135: debug buttons as UI Toolkit elements on the action bar document (the movement controller's extra hit-test
        // document), each with the touch-blocker class. Re-added when the document rebuilds its tree; shown while a session
        // is live, "Drop connection" only while Entered.
        private void UpdateDebugButtons()
        {
            UIDocument document = _presenter != null ? _presenter.GetComponent<UIDocument>() : null;
            VisualElement root = document != null ? document.rootVisualElement : null;
            if (root == null)
            {
                return;
            }

            if (root != _debugRoot || _debugPanel == null || _debugPanel.parent != root)
            {
                _debugRoot = root;
                BuildDebugButtons(root);
            }

            bool live = _session != null && _composition != null && _session.State != ClientZoneSessionState.Ended;
            _debugPanel.style.display = live ? DisplayStyle.Flex : DisplayStyle.None;
            _dropButton.style.display = live && _session.State == ClientZoneSessionState.Entered
                ? DisplayStyle.Flex
                : DisplayStyle.None;
        }

        private void BuildDebugButtons(VisualElement root)
        {
            root.Q<VisualElement>(DEBUG_PANEL_NAME)?.RemoveFromHierarchy();
            _debugPanel = new VisualElement { name = DEBUG_PANEL_NAME, pickingMode = PickingMode.Ignore };
            _debugPanel.style.position = Position.Absolute;
            _debugPanel.style.left = BUTTON_X;
            _debugPanel.style.top = BUTTON_TOP;
            _debugPanel.Add(MakeDebugButton("Target nearest mob", OnTargetNearestClicked));
            _debugPanel.Add(MakeDebugButton("Leave", OnLeaveClicked));
            _dropButton = MakeDebugButton("Drop connection", OnDropClicked);
            _debugPanel.Add(_dropButton);
            root.Add(_debugPanel);
        }

        private static Button MakeDebugButton(string text, Action onClick)
        {
            var button = new Button(onClick) { text = text };
            button.AddToClassList(UiToolkitHitTest.TOUCH_BLOCKER_CLASS);
            button.style.width = BUTTON_WIDTH;
            button.style.height = BUTTON_HEIGHT;
            button.style.marginBottom = BUTTON_GAP;
            return button;
        }

        private void OnTargetNearestClicked()
        {
            if (_session == null || _composition == null)
            {
                return;
            }

            // Story 010: the registry first (living mobs now, including spawns after entry); the entry snapshot copy
            // only as a fallback (stale: mobs that moved, died or spawned since entry are not reflected).
            if (RegistryNearestMob.TryFind(_composition.Entities, _session.LocalEntityId, _nearestScratch, out uint mobId))
            {
                _composition.TargetSender.SendSetTarget(mobId);
                Milestone("SetTarget sent id=" + mobId.ToString(CultureInfo.InvariantCulture) + " (registry)");
            }
            else if (SnapshotNearestMob.TryFind(new ReadOnlySpan<byte>(_lastSnapshot, 0, _lastSnapshotLength),
                    _session.LocalEntityId, out mobId))
            {
                _composition.TargetSender.SendSetTarget(mobId);
                Milestone("SetTarget sent id=" + mobId.ToString(CultureInfo.InvariantCulture) + " (snapshot)");
            }
            else
            {
                Milestone("no mob in snapshot");
            }
        }

        private void OnLeaveClicked()
        {
            _session?.Leave();
        }

        // Story 013 (AC-CUI-9): an unexpected drop, not a Leave. The session stops the transport (the server sees the
        // connection close and keeps the slot, with its cooldowns) and reconnects with its token, as on a real network
        // drop. A Leave would release the slot and its cooldowns (skill-system.md EC-SK-13: cooldowns are not saved).
        private void OnDropClicked()
        {
            if (_session == null || _session.State != ClientZoneSessionState.Entered)
            {
                return;
            }

            Milestone("dropping the connection (token reconnect)");
            ((IZoneClientTransportListener)_session).OnDisconnected();
        }

        private void OnDestroy()
        {
            _destroyed = true;
            if (_session != null)
            {
                // Unsubscribe first: Leave raises SessionEnded and the harness is going away.
                _session.SnapshotAssembled -= OnSnapshotAssembled;
                _session.Entered -= OnEntered;
                _session.EntryFailed -= OnEntryFailed;
                _session.SessionEnded -= OnSessionEnded;
                _session.LeaveImmediately(); // going away: send the logout, do not wait for the server close (TD-103)
                _session = null;
            }

            // The root also disposes it on its own OnDestroy (Dispose is idempotent); disposing here makes the teardown
            // independent of the two components' OnDestroy order and lets the evidence run see it in the Console.
            _runLog?.Dispose();
            _runLog = null;
            DisposeEntityDisplay();
            if (_composition != null)
            {
                _composition.Dispose();
                _composition = null;
                Milestone("composition disposed (binding menu catalog, slot presentation source)");
            }

            if (_networkGo != null)
            {
                Destroy(_networkGo);
            }

            if (_authConfig != null)
            {
                Destroy(_authConfig);
                _authConfig = null;
            }

            RestoreOverrides();
        }

        private static void Milestone(string line)
        {
            Debug.Log(LOG_PREFIX + DateTime.UtcNow.ToString(TIMESTAMP_FORMAT, CultureInfo.InvariantCulture) + " " + line);
        }
    }
}
