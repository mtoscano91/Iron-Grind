using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;
using IronGrind.UI.CombatUI;

namespace IronGrind.HudEditorTools
{
    /// <summary>
    /// Editor menu items that create the Combat UI action bar scaffolding (Combat UI Story 007; ADR-008 PanelSettings
    /// table): <c>SkillBar_PanelSettings</c> (sortingOrder 1, no clear, same scale mode as the HUD), the
    /// <c>CombatUIConfig</c> asset with its defaults, and a <c>CombatUI_ActionBar</c> GameObject with
    /// <see cref="UIDocument"/> + <see cref="SkillBarPresenter"/>; plus the manual test harness.
    /// </summary>
    public static class CombatUIBootstrap
    {
        private const string PanelSettingsPath = "Assets/UI/HUD/CombatUI/SkillBar_PanelSettings.asset";
        private const string HudPanelSettingsPath = "Assets/UI/HUD/HUD_PanelSettings.asset";
        private const string ConfigPath = "Assets/UI/HUD/CombatUI/CombatUIConfig.asset";
        private const string UxmlPath = "Assets/UI/HUD/CombatUI/UI_ActionBar.uxml";
        private const string GameObjectName = "CombatUI_ActionBar";

        /// <summary>Creates (or reuses) the panel settings, config asset and action bar GameObject in the open scene.</summary>
        [MenuItem("Tools/HUD/Bootstrap Combat UI Action Bar")]
        public static void BootstrapActionBar()
        {
            PanelSettings panelSettings = GetOrCreatePanelSettings();
            CombatUIConfig config = GetOrCreateConfig();

            GameObject go = GameObject.Find(GameObjectName);
            if (go == null) go = new GameObject(GameObjectName);
            UIDocument doc = go.GetComponent<UIDocument>();
            if (doc == null) doc = go.AddComponent<UIDocument>();   // explicit check: GetComponent returns a fake null in the Editor
            doc.panelSettings = panelSettings;
            var uxml = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(UxmlPath);
            if (uxml != null)
            {
                doc.visualTreeAsset = uxml;
            }
            else
            {
                Debug.LogWarning($"[CombatUIBootstrap] Could not load '{UxmlPath}' -- re-run after Unity imports it.");
            }

            SkillBarPresenter presenter = go.GetComponent<SkillBarPresenter>();
            if (presenter == null) presenter = go.AddComponent<SkillBarPresenter>();
            var so = new SerializedObject(presenter);
            so.FindProperty("_uiDocument").objectReferenceValue = doc;
            so.FindProperty("_config").objectReferenceValue = config;
            so.ApplyModifiedPropertiesWithoutUndo();

            EditorUtility.SetDirty(go);
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            Debug.Log(
                $"[CombatUIBootstrap] Action bar ready: '{GameObjectName}' with UIDocument ({PanelSettingsPath}, sortingOrder " +
                $"{panelSettings.sortingOrder}) + SkillBarPresenter (config {ConfigPath}). Run Tools/HUD/Add Action Bar " +
                "Test Harness for the debug buttons, then save the scene.");
        }

        /// <summary>Adds <see cref="ActionBarManualTestHarness"/> to the action bar GameObject.</summary>
        [MenuItem("Tools/HUD/Add Action Bar Test Harness")]
        public static void AddHarness()
        {
            GameObject go = GameObject.Find(GameObjectName);
            if (go == null)
            {
                Debug.LogError($"[CombatUIBootstrap] No '{GameObjectName}' in the scene. Run Tools/HUD/Bootstrap Combat UI Action Bar first.");
                return;
            }

            if (go.GetComponent<ActionBarManualTestHarness>() == null)
            {
                go.AddComponent<ActionBarManualTestHarness>();
            }

            if (go.GetComponent<ActionBarManualTestHarness>() == null)
            {
                Debug.LogError("[CombatUIBootstrap] ActionBarManualTestHarness could NOT be added (DevHarness assembly).");
                return;
            }

            EditorUtility.SetDirty(go);
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            Debug.Log("[CombatUIBootstrap] ActionBarManualTestHarness added. Enter Play Mode; buttons are top-left.");
        }

        private static PanelSettings GetOrCreatePanelSettings()
        {
            var existing = AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelSettingsPath);
            if (existing != null)
            {
                return existing;
            }

            var hud = AssetDatabase.LoadAssetAtPath<PanelSettings>(HudPanelSettingsPath);
            var ps = ScriptableObject.CreateInstance<PanelSettings>();
            ps.clearColor = false;          // must not erase the 3D scene (ADR-005 / ADR-008)
            ps.clearDepthStencil = false;
            ps.sortingOrder = 1;            // reserved for Combat UI; HUD is 0 (ADR-008)
            ps.targetDisplay = 0;
            ps.scaleMode = hud != null ? hud.scaleMode : PanelScaleMode.ConstantPixelSize;   // match the HUD (HudBootstrap note)
            if (hud != null)
            {
                ps.referenceResolution = hud.referenceResolution;
                ps.themeStyleSheet = hud.themeStyleSheet;
            }

            AssetDatabase.CreateAsset(ps, PanelSettingsPath);
            AssetDatabase.SaveAssets();
            return ps;
        }

        private static CombatUIConfig GetOrCreateConfig()
        {
            var existing = AssetDatabase.LoadAssetAtPath<CombatUIConfig>(ConfigPath);
            if (existing != null)
            {
                return existing;
            }

            var config = ScriptableObject.CreateInstance<CombatUIConfig>();
            AssetDatabase.CreateAsset(config, ConfigPath);
            AssetDatabase.SaveAssets();
            return config;
        }
    }
}
