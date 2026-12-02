using System;
using System.IO;
using System.Reflection;
using FishNet.Object;
using GAUNTLET.Gameplay.Objectives;
using GAUNTLET.Gameplay.Pickups;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// PROTOTYPE. Builds the placeholder drop crate (a cube with a red ground marker) and puts a drop
// zone in the open scene. GAUNTLET > Objectives. The prefab is rebuilt only while it does not
// exist, so values tuned on it stay; delete it to rebuild.
public static class DropCratePrototypeBuilder {
    private const string PrefabFolder = "Assets/Prefabs/Objectives";
    private const string MaterialFolder = "Assets/Art/Materials/Objectives";
    private const string PrefabPath = PrefabFolder + "/DropCrate.prefab";

    [MenuItem("GAUNTLET/Objectives/Build Drop Crate Prefab")]
    public static GameObject BuildPrefab() {
        GameObject existing = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        if (existing != null) {
            Debug.Log($"[DropCratePrototypeBuilder] {PrefabPath} already exists; delete it to rebuild.");
            return existing;
        }

        EnsureFolder(PrefabFolder);
        EnsureFolder(MaterialFolder);
        Mesh crateMesh = LoadCrateMesh();
        Texture2D crateTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(CrateTexturePath);
        Material crateMaterial = EnsureMaterial("M_DropCrate", crateMesh != null ? Color.white : new Color(0.85f, 0.55f, 0.2f), lit: true, crateTexture);
        Material ringMaterial = EnsureMaterial("M_DropCrate_Marker", new Color(0.55f, 0.08f, 0.08f), lit: false);
        Material fillMaterial = EnsureMaterial("M_DropCrate_MarkerFill", new Color(1f, 0.2f, 0.1f), lit: false);

        GameObject root = new GameObject("DropCrate");
        try {
            root.AddComponent<NetworkObject>();
            root.AddComponent<BoxCollider>().isTrigger = true;
            DropCrate crate = root.AddComponent<DropCrate>();

            // DropCrate scales and places Visual as a unit cube centred on its pivot. The model is a
            // child fitted into that cube, and the crate's size takes the model's proportions.
            GameObject visual;
            Vector3? modelSize = null;
            if (crateMesh != null) {
                visual = new GameObject("Visual");
                visual.transform.SetParent(root.transform, false);
                GameObject model = new GameObject("Model");
                model.transform.SetParent(visual.transform, false);
                model.AddComponent<MeshFilter>().sharedMesh = crateMesh;
                model.AddComponent<MeshRenderer>().sharedMaterial = crateMaterial;
                Bounds bounds = crateMesh.bounds;
                Vector3 fit = new Vector3(1f / bounds.size.x, 1f / bounds.size.y, 1f / bounds.size.z);
                model.transform.localScale = fit;
                model.transform.localPosition = -Vector3.Scale(bounds.center, fit);
                modelSize = bounds.size * (crate.Size.y / bounds.size.y);
            } else {
                Debug.LogWarning($"[DropCratePrototypeBuilder] No mesh at {CrateModelPath}; using a cube.");
                visual = Primitive(PrimitiveType.Cube, "Visual", root.transform, crateMaterial);
            }

            Transform indicator = new GameObject("Indicator").transform;
            indicator.SetParent(root.transform, false);
            GameObject ring = Primitive(PrimitiveType.Cylinder, "Ring", indicator, ringMaterial);
            ring.transform.localPosition = new Vector3(0f, 0.02f, 0f);
            ring.transform.localScale = new Vector3(1f, 0.01f, 1f);

            Transform fill = new GameObject("Fill").transform;
            fill.SetParent(indicator, false);
            GameObject fillDisc = Primitive(PrimitiveType.Cylinder, "Disc", fill, fillMaterial);
            fillDisc.transform.localPosition = new Vector3(0f, 0.035f, 0f);
            fillDisc.transform.localScale = new Vector3(1f, 0.01f, 1f);

            Vector3 crateSize = modelSize ?? crate.Size;
            GameObject solid = new GameObject("Solid");
            solid.transform.SetParent(root.transform, false);
            solid.layer = LayerMask.NameToLayer("Default");
            BoxCollider solidBox = solid.AddComponent<BoxCollider>();
            solidBox.size = crateSize;
            solidBox.center = new Vector3(0f, crateSize.y * 0.5f, 0f);
            solidBox.enabled = false;

            SerializedObject serialized = new SerializedObject(crate);
            serialized.FindProperty("size").vector3Value = crateSize;
            serialized.FindProperty("visual").objectReferenceValue = visual.transform;
            serialized.FindProperty("indicator").objectReferenceValue = indicator;
            serialized.FindProperty("indicatorFill").objectReferenceValue = fill;
            serialized.FindProperty("solidCollider").objectReferenceValue = solidBox;
            SerializedProperty pool = serialized.FindProperty("rewardPool");
            string[] guids = AssetDatabase.FindAssets("t:PickupDefinition");
            pool.arraySize = 0;
            foreach (string guid in guids) {
                PickupDefinition definition = AssetDatabase.LoadAssetAtPath<PickupDefinition>(AssetDatabase.GUIDToAssetPath(guid));
                if (definition == null || definition.PickupPrefab == null)
                    continue;
                pool.arraySize++;
                pool.GetArrayElementAtIndex(pool.arraySize - 1).objectReferenceValue = definition;
            }
            serialized.ApplyModifiedPropertiesWithoutUndo();

            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            AssetDatabase.SaveAssets();
            RegisterNetworkPrefabs();
            AssetDatabase.SaveAssets();
            Debug.Log($"[DropCratePrototypeBuilder] Built {PrefabPath} with {pool.arraySize} rewards.");
            return prefab;
        } finally {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    // A zone over the open scene's level: 80% of its footprint, from below the floor to above the
    // highest geometry. Move or resize it afterwards (Area Size on the component).
    [MenuItem("GAUNTLET/Objectives/Add Drop Crate Zone To Open Scene")]
    public static void AddZoneToOpenScene() {
        GameObject prefab = BuildPrefab();
        Scene scene = SceneManager.GetActiveScene();

        Bounds level = default;
        bool any = false;
        foreach (Collider collider in UnityEngine.Object.FindObjectsByType<Collider>(FindObjectsSortMode.None)) {
            if (collider.isTrigger || !collider.enabled || collider.gameObject.scene != scene)
                continue;
            if (any) level.Encapsulate(collider.bounds);
            else { level = collider.bounds; any = true; }
        }
        if (!any) {
            Debug.LogWarning("[DropCratePrototypeBuilder] The open scene has no colliders to drop crates on.");
            return;
        }

        GameObject zone = new GameObject("DropCrateZone");
        Undo.RegisterCreatedObjectUndo(zone, "Add Drop Crate Zone");
        zone.transform.position = new Vector3(level.center.x, level.center.y + 5f, level.center.z);
        DropCrateDirector director = zone.AddComponent<DropCrateDirector>();
        director.AreaSize = new Vector3(level.size.x * 0.8f, level.size.y + 10f, level.size.z * 0.8f);

        SerializedObject serialized = new SerializedObject(director);
        serialized.FindProperty("cratePrefab").objectReferenceValue = prefab;
        serialized.ApplyModifiedPropertiesWithoutUndo();

        EditorSceneManager.MarkSceneDirty(scene);
        Selection.activeGameObject = zone;
        Debug.Log($"[DropCratePrototypeBuilder] Added a drop crate zone to '{scene.name}' ({director.AreaSize}). Save the scene to keep it.");
    }

    private const string GymPath = "Assets/Scenes/Dev/BlockoutGym.unity";

    // Batch: builds the prefab and adds a zone to the gym.
    // Unity -batchmode -quit -executeMethod DropCratePrototypeBuilder.BuildBatch
    public static void BuildBatch() {
        try {
            BuildPrefab();
            Scene gym = EditorSceneManager.OpenScene(GymPath, OpenSceneMode.Single);
            if (UnityEngine.Object.FindFirstObjectByType<DropCrateDirector>() == null) {
                AddZoneToOpenScene();
                EditorSceneManager.SaveScene(gym);
            }
        } catch (Exception exception) {
            Debug.LogException(exception);
            EditorApplication.Exit(1);
        }
    }

    private static GameObject Primitive(PrimitiveType type, string name, Transform parent, Material material) {
        GameObject go = GameObject.CreatePrimitive(type);
        go.name = name;
        UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.GetComponent<MeshRenderer>().sharedMaterial = material;
        return go;
    }

    // The crate's model (OBJ) and texture. Materials are not imported from the model; the builder
    // makes M_DropCrate with the texture instead.
    private const string CrateModelPath = "Assets/Art/Models/Objectives/MetalCrate.obj";
    private const string CrateTexturePath = "Assets/Art/Models/Objectives/MetalCrate_Albedo.png";

    private static Mesh LoadCrateMesh() {
        if (AssetImporter.GetAtPath(CrateModelPath) is ModelImporter importer
            && importer.materialImportMode != ModelImporterMaterialImportMode.None) {
            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            importer.SaveAndReimport();
        }
        foreach (UnityEngine.Object asset in AssetDatabase.LoadAllAssetsAtPath(CrateModelPath)) {
            if (asset is Mesh mesh)
                return mesh;
        }
        return null;
    }

    private static Material EnsureMaterial(string name, Color color, bool lit, Texture2D texture = null) {
        string path = $"{MaterialFolder}/{name}.mat";
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material != null)
            return material;

        Shader shader = lit
            ? Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard")
            : Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");
        material = new Material(shader) { color = color };
        if (texture != null) {
            if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", texture);
            if (material.HasProperty("_MainTex")) material.SetTexture("_MainTex", texture);
        }
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
        if (lit && material.HasProperty("_EmissionColor")) {
            material.EnableKeyword("_EMISSION");
            material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            material.SetColor("_EmissionColor", Color.black);
        }
        AssetDatabase.CreateAsset(material, path);
        return material;
    }

    // FishNet spawns only prefabs listed in DefaultPrefabObjects (same as PickupPlaceholderBuilder).
    private static void RegisterNetworkPrefabs() {
        Type generator = typeof(NetworkObject).Assembly.GetType("FishNet.Editing.PrefabCollectionGenerator.Generator");
        MethodInfo generate = generator?.GetMethod("GenerateFull", BindingFlags.Public | BindingFlags.Static);
        if (generate == null) {
            Debug.LogWarning("[DropCratePrototypeBuilder] FishNet prefab generator not found. Refresh Default Prefabs from the FishNet menu.");
            return;
        }
        generate.Invoke(null, new object[] { null, true, true });
    }

    private static void EnsureFolder(string folder) {
        if (AssetDatabase.IsValidFolder(folder))
            return;
        string parent = Path.GetDirectoryName(folder).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
    }
}
