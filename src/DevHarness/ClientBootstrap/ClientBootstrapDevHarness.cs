using System;
using System.Collections.Generic;
using System.Globalization;
using IronGrind.Authentication;
using IronGrind.CharacterStats;
using IronGrind.Client.Auth;
using IronGrind.Client.Composition;
using IronGrind.Client.Session;
using IronGrind.DevHarness.Session;
using IronGrind.ItemDatabase;
using IronGrind.LevelingSystem;
using IronGrind.SkillSystem;
using IronGrind.UI.CombatUI;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;

namespace IronGrind.DevHarness.ClientBootstrap
{
    /// <summary>
    /// Editor-only dev bootstrap for Client State Mirror Story 012: registers if needed, logs in, enters the zone and wires
    /// the action bar presenter to a real <see cref="ClientComposition"/>. Never logs the password or the token.
    /// Settings come from a <see cref="ZoneEntryHarnessConfig"/> asset with the same command-line overrides as
    /// <see cref="ZoneEntryDevHarness"/>. The local class is the config's class (user decision 2026-12-09, TD-130).
    /// Story 013 adds <see cref="ClientBootstrapRunLog"/> Console lines and an optional Editor pause at the first snapshot.
    /// </summary>
    public sealed class ClientBootstrapDevHarness : MonoBehaviour
    {
        private const string LOG_PREFIX = "[ClientBootstrap] ";
        private const string TIMESTAMP_FORMAT = "yyyy-MM-ddTHH:mm:ss.fffZ";
        private const string ITEM_ASSET_FOLDER = "Assets/data/items";
        private const int HARNESS_FRAME_RATE = 30;
        private const float BUTTON_X = 10f;
        private const float TARGET_BUTTON_Y = 10f;
        private const float LEAVE_BUTTON_Y = 60f;
        private const float DROP_BUTTON_Y = 110f;
        private const float BUTTON_WIDTH = 160f;
        private const float BUTTON_HEIGHT = 40f;

        [SerializeField] private ZoneEntryHarnessConfig _config;
        [SerializeField] private SkillDatabase _skillDatabase;
        [SerializeField] private ClassDatabase _classDatabase;
        [SerializeField] private SkillBarPresenter _presenter;
        [SerializeField] private ClientCompositionRoot _root;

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

            ZoneEntryHarnessSettings settings = ZoneEntryHarnessSettings.Resolve(
                Environment.GetCommandLineArgs(), _config.Username, _config.Password, _config.CharacterName,
                _config.GatewayBaseUrl, _config.ZoneHostOverride, false);
            _username = settings.Username;
            _password = settings.Password;
            _gatewayUrl = settings.GatewayUrl;
            _zoneHostOverride = settings.ZoneHostOverride;

            if (!TryBuildAuth())
            {
                enabled = false;
                return;
            }

            RegisterThenStartSession(settings.CharacterName);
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

        private void OnGUI()
        {
            if (_session == null || _composition == null || _session.State == ClientZoneSessionState.Ended)
            {
                return;
            }

            if (GUI.Button(new Rect(BUTTON_X, TARGET_BUTTON_Y, BUTTON_WIDTH, BUTTON_HEIGHT), "Target nearest mob"))
            {
                // The pick can be stale: mobs move after entry and spawns/deaths are not on the wire (TD-128).
                if (SnapshotNearestMob.TryFind(new ReadOnlySpan<byte>(_lastSnapshot, 0, _lastSnapshotLength),
                        _session.LocalEntityId, out uint mobId))
                {
                    _composition.TargetSender.SendSetTarget(mobId);
                    Milestone("SetTarget sent id=" + mobId.ToString(CultureInfo.InvariantCulture));
                }
                else
                {
                    Milestone("no mob in snapshot");
                }
            }

            if (GUI.Button(new Rect(BUTTON_X, LEAVE_BUTTON_Y, BUTTON_WIDTH, BUTTON_HEIGHT), "Leave"))
            {
                _session.Leave();
            }

            // Story 013 (AC-CUI-9): an unexpected drop, not a Leave. The session stops the transport (the server sees the
            // connection close and keeps the slot, with its cooldowns) and reconnects with its token, as on a real network
            // drop. A Leave would release the slot and its cooldowns (skill-system.md EC-SK-13: cooldowns are not saved).
            if (_session.State == ClientZoneSessionState.Entered
                && GUI.Button(new Rect(BUTTON_X, DROP_BUTTON_Y, BUTTON_WIDTH, BUTTON_HEIGHT), "Drop connection"))
            {
                Milestone("dropping the connection (token reconnect)");
                ((IZoneClientTransportListener)_session).OnDisconnected();
            }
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
                _session.Leave();
                _session = null;
            }

            // The root also disposes it on its own OnDestroy (Dispose is idempotent); disposing here makes the teardown
            // independent of the two components' OnDestroy order and lets the evidence run see it in the Console.
            _runLog?.Dispose();
            _runLog = null;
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
