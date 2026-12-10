using IronGrind.Client.Entities;
using IronGrind.Client.Movement;
using IronGrind.DevHarness.ClientBootstrap;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace IronGrind.HudEditorTools
{
    /// <summary>
    /// Wires the ClientBootstrap dev scene for Entity Display Story 009 (AC-5): an inactive <c>Movement</c> GameObject with the
    /// movement HUD <see cref="UIDocument"/> and <see cref="ClientMovementController"/>, <see cref="MovementCameraFollow"/> on
    /// the Main Camera, and the harness's entity catalog, entity config, movement and camera fields.
    /// </summary>
    /// <remarks>
    /// <para><b>Why an editor script.</b> Hand-written scene YAML for Unity 6.3 risks a corrupt scene (the
    /// <see cref="EntityDisplayPlaceholders"/> precedent). Idempotent: re-running finds the existing objects and components.
    /// Runs <see cref="EntityDisplayPlaceholders.CreatePlaceholderAssets"/> first when the catalog or config asset is missing.
    /// Batch mode: <c>-executeMethod IronGrind.HudEditorTools.ClientBootstrapSceneSetup.Setup</c>.</para>
    /// </remarks>
    public static class ClientBootstrapSceneSetup
    {
        private const string LOG_PREFIX = "[ClientBootstrapSceneSetup] ";
        private const string SCENE_PATH = "Assets/Scenes/DevHarness/ClientBootstrap.unity";
        private const string CATALOG_PATH = "Assets/data/EntityDisplay/EntityVisualCatalog.asset";
        private const string CONFIG_PATH = "Assets/data/EntityDisplay/EntityDisplayConfig.asset";
        private const string MOVEMENT_UXML_PATH = "Assets/UI/HUD/Movement/MovementHud.uxml";
        private const string HUD_PANEL_SETTINGS_PATH = "Assets/UI/HUD/HUD_PanelSettings.asset";
        private const string MOVEMENT_OBJECT_NAME = "Movement";

        /// <summary>Opens the scene, wires it and saves it.</summary>
        [MenuItem("IronGrind/Entity Display/Set Up ClientBootstrap Scene")]
        public static void Setup()
        {
            if (AssetDatabase.LoadAssetAtPath<EntityVisualCatalog>(CATALOG_PATH) == null
                || AssetDatabase.LoadAssetAtPath<EntityDisplayConfig>(CONFIG_PATH) == null)
            {
                EntityDisplayPlaceholders.CreatePlaceholderAssets();
            }

            // Opening in Single mode discards unsaved changes in the open scenes: ask first (always true in batch mode).
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                Debug.Log(LOG_PREFIX + "cancelled; nothing changed");
                return;
            }

            // Load after OpenScene: opening a scene in Single mode unloads unused assets, which would leave these references
            // pointing at unloaded objects (saved as {fileID: 0}).
            Scene scene = EditorSceneManager.OpenScene(SCENE_PATH, OpenSceneMode.Single);
            var catalog = AssetDatabase.LoadAssetAtPath<EntityVisualCatalog>(CATALOG_PATH);
            var config = AssetDatabase.LoadAssetAtPath<EntityDisplayConfig>(CONFIG_PATH);
            var uxml = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(MOVEMENT_UXML_PATH);
            var panelSettings = AssetDatabase.LoadAssetAtPath<PanelSettings>(HUD_PANEL_SETTINGS_PATH);
            if (catalog == null || config == null || uxml == null || panelSettings == null)
            {
                Debug.LogError(LOG_PREFIX + "missing asset (catalog, config, movement UXML or HUD panel settings); nothing changed");
                return;
            }

            ClientBootstrapDevHarness harness = Object.FindFirstObjectByType<ClientBootstrapDevHarness>(FindObjectsInactive.Include);
            Camera camera = Camera.main != null ? Camera.main : Object.FindFirstObjectByType<Camera>(FindObjectsInactive.Include);
            if (harness == null || camera == null)
            {
                Debug.LogError(LOG_PREFIX + "the scene has no ClientBootstrapDevHarness or no camera; nothing changed");
                return;
            }

            MovementCameraFollow follow = camera.GetComponent<MovementCameraFollow>();
            if (follow == null)
            {
                follow = camera.gameObject.AddComponent<MovementCameraFollow>();
            }

            ClientMovementController movement = Object.FindFirstObjectByType<ClientMovementController>(FindObjectsInactive.Include);
            if (movement == null)
            {
                var go = new GameObject(MOVEMENT_OBJECT_NAME);
                SceneManager.MoveGameObjectToScene(go, scene);
                go.AddComponent<UIDocument>();
                movement = go.AddComponent<ClientMovementController>();
            }

            // Set on every run, so an object from an earlier run is repaired too.
            var document = movement.GetComponent<UIDocument>();
            if (document == null)
            {
                document = movement.gameObject.AddComponent<UIDocument>();
            }

            document.panelSettings = panelSettings;
            document.visualTreeAsset = uxml;
            EditorUtility.SetDirty(document);

            var movementSo = new SerializedObject(movement);
            if (!SetReference(movementSo, "_cameraFollow", follow))
            {
                return;
            }

            movementSo.ApplyModifiedPropertiesWithoutUndo();
            movement.gameObject.SetActive(false);

            var harnessSo = new SerializedObject(harness);
            if (!SetReference(harnessSo, "_entityCatalog", catalog) || !SetReference(harnessSo, "_entityConfig", config)
                || !SetReference(harnessSo, "_movement", movement) || !SetReference(harnessSo, "_cameraFollow", follow))
            {
                return;
            }

            harnessSo.ApplyModifiedPropertiesWithoutUndo();

            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene))
            {
                Debug.LogError(LOG_PREFIX + "saving " + SCENE_PATH + " failed; the changes are only in the open scene");
                return;
            }

            Debug.Log(LOG_PREFIX + "ClientBootstrap scene wired (movement inactive, camera follow, entity catalog / config)");
        }

        // Sets a serialized object reference by field name; logs the name and returns false when the field is missing (renamed).
        private static bool SetReference(SerializedObject target, string field, Object value)
        {
            SerializedProperty property = target.FindProperty(field);
            if (property == null)
            {
                Debug.LogError(LOG_PREFIX + target.targetObject.GetType().Name + " has no serialized field '" + field
                               + "'; the scene was not saved");
                return false;
            }

            property.objectReferenceValue = value;
            return true;
        }
    }
}
