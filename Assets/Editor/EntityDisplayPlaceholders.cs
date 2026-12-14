using System.Collections.Generic;
using IronGrind.Client.Entities;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace IronGrind.HudEditorTools
{
    /// <summary>
    /// Generates the Entity Display placeholder assets (ADR-017 Decision 6; Entity Display Story 008): shared URP Lit
    /// materials and capsule prefabs under <c>Assets/Prefabs/Entities/</c>, and the <see cref="EntityVisualCatalog"/> at
    /// <c>Assets/data/EntityDisplay/EntityVisualCatalog.asset</c>, and (Story 009, when missing) a default
    /// <see cref="EntityDisplayConfig"/> at <c>Assets/data/EntityDisplay/EntityDisplayConfig.asset</c>.
    /// </summary>
    /// <remarks>
    /// <para><b>Why an editor script.</b> No prefab or material had been authored in the project, and hand-written prefab /
    /// material YAML for Unity 6.3 risks a corrupt asset (the <see cref="HudBootstrap"/> precedent). Assets are built
    /// through <see cref="PrefabUtility.SaveAsPrefabAsset(GameObject, string)"/> and <see cref="AssetDatabase.CreateAsset"/>.</para>
    /// <para><b>Idempotent.</b> Re-running overwrites the prefabs and updates the materials and catalog in place, keeping
    /// their GUIDs. Batch mode: <c>-executeMethod IronGrind.HudEditorTools.EntityDisplayPlaceholders.CreatePlaceholderAssets</c>.</para>
    /// <para><b>Placeholder content.</b> Mob types 1–3 (MobRoster Common / Uncommon / Rare) use the mob capsule; type 4
    /// (Giant Bandicoot, <c>MobTier.Elite</c>) the larger elite capsule. Weights: each mob type 1, elite 0, remote player 1,
    /// local player 0 (the local view is rented once). Every renderer casts no shadows (ADR-017 Decision 8).</para>
    /// </remarks>
    public static class EntityDisplayPlaceholders
    {
        private const string LOG_PREFIX = "[EntityDisplayPlaceholders] ";
        private const string PREFAB_FOLDER = "Assets/Prefabs/Entities";
        private const string CATALOG_FOLDER = "Assets/data/EntityDisplay";
        private const string CATALOG_PATH = CATALOG_FOLDER + "/EntityVisualCatalog.asset";
        private const string CONFIG_PATH = CATALOG_FOLDER + "/EntityDisplayConfig.asset";
        private const string LIT_SHADER = "Universal Render Pipeline/Lit";
        private const string BASE_COLOR = "_BaseColor";
        private const float ELITE_SCALE = 1.4f;

        private static readonly ushort[] MOB_TYPES = { 1, 2, 3 };
        private const ushort ELITE_MOB_TYPE = 4;

        /// <summary>Creates or refreshes every placeholder asset.</summary>
        [MenuItem("IronGrind/Entity Display/Create Placeholder Assets")]
        public static void CreatePlaceholderAssets()
        {
            Shader lit = Shader.Find(LIT_SHADER);
            if (lit == null)
            {
                Debug.LogError(LOG_PREFIX + "shader '" + LIT_SHADER + "' not found; nothing created");
                return;
            }

            EnsureFolder("Assets", "Prefabs");
            EnsureFolder("Assets/Prefabs", "Entities");
            EnsureFolder("Assets", "data");
            EnsureFolder("Assets/data", "EntityDisplay");

            Material local = GetOrCreateMaterial("EntityLocalPlayer", lit, new Color(0.20f, 0.55f, 1.00f));
            Material remote = GetOrCreateMaterial("EntityRemotePlayer", lit, new Color(0.25f, 0.80f, 0.35f));
            Material mob = GetOrCreateMaterial("EntityMob", lit, new Color(0.90f, 0.40f, 0.15f));
            Material elite = GetOrCreateMaterial("EntityEliteMob", lit, new Color(0.60f, 0.25f, 0.85f));
            Material dead = GetOrCreateMaterial("EntityDead", lit, new Color(0.35f, 0.35f, 0.35f));

            GameObject localPrefab = SaveCapsulePrefab("EntityLocalPlayer", local, 1f);
            GameObject remotePrefab = SaveCapsulePrefab("EntityRemotePlayer", remote, 1f);
            GameObject mobPrefab = SaveCapsulePrefab("EntityMob", mob, 1f);
            GameObject elitePrefab = SaveCapsulePrefab("EntityEliteMob", elite, ELITE_SCALE);

            // Names are authored in the asset: regenerating the placeholders keeps them.
            var existing = AssetDatabase.LoadAssetAtPath<EntityVisualCatalog>(CATALOG_PATH);
            string NameOf(ushort type) => existing != null ? existing.GetMobName(type) : null;
            var mobs = new List<MobVisualEntry>();
            foreach (ushort type in MOB_TYPES)
            {
                mobs.Add(new MobVisualEntry(type, new EntityVisualEntry(mobPrefab, mob, dead, 1f), NameOf(type)));
            }

            mobs.Add(new MobVisualEntry(ELITE_MOB_TYPE, new EntityVisualEntry(elitePrefab, elite, dead, 0f), NameOf(ELITE_MOB_TYPE)));

            EntityVisualCatalog catalog = AssetDatabase.LoadAssetAtPath<EntityVisualCatalog>(CATALOG_PATH);
            if (catalog == null)
            {
                catalog = ScriptableObject.CreateInstance<EntityVisualCatalog>();
                AssetDatabase.CreateAsset(catalog, CATALOG_PATH);
            }

            catalog.Configure(
                new EntityVisualEntry(localPrefab, local, dead, 0f),
                new EntityVisualEntry(remotePrefab, remote, dead, 1f),
                new EntityVisualEntry(mobPrefab, mob, dead, 0f),
                mobs);
            EditorUtility.SetDirty(catalog);

            // Story 009: the pool needs a config asset; created with defaults only when missing (keeps tuned values).
            if (AssetDatabase.LoadAssetAtPath<EntityDisplayConfig>(CONFIG_PATH) == null)
            {
                AssetDatabase.CreateAsset(ScriptableObject.CreateInstance<EntityDisplayConfig>(), CONFIG_PATH);
            }

            AssetDatabase.SaveAssets();
            Debug.Log(LOG_PREFIX + "placeholder assets written to " + PREFAB_FOLDER + ", " + CATALOG_PATH + " and " + CONFIG_PATH);
        }

        private static void EnsureFolder(string parent, string name)
        {
            if (!AssetDatabase.IsValidFolder(parent + "/" + name))
            {
                AssetDatabase.CreateFolder(parent, name);
            }
        }

        private static Material GetOrCreateMaterial(string name, Shader shader, Color color)
        {
            string path = PREFAB_FOLDER + "/" + name + ".mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, path);
            }
            else
            {
                material.shader = shader;
            }

            material.SetColor(BASE_COLOR, color);
            EditorUtility.SetDirty(material);
            return material;
        }

        private static GameObject SaveCapsulePrefab(string name, Material material, float scale)
        {
            // The root is the entity's ground point (server positions are feet); the 2 m capsule's pivot is its centre.
            var root = new GameObject(name);
            try
            {
                GameObject capsule = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                capsule.name = "Body";
                Object.DestroyImmediate(capsule.GetComponent<Collider>());
                capsule.transform.SetParent(root.transform, false);
                capsule.transform.localPosition = new Vector3(0f, scale, 0f);
                capsule.transform.localScale = Vector3.one * scale;
                var renderer = capsule.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                return PrefabUtility.SaveAsPrefabAsset(root, PREFAB_FOLDER + "/" + name + ".prefab");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
