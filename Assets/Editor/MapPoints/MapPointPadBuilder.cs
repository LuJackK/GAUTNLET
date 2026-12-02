using System;
using System.Collections.Generic;
using System.IO;
using GAUNTLET.Gameplay.Pickups;
using GAUNTLET.Networking;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// Builds the map point pads: one pad model with four floor colours. Green is a player spawn point
// (SpawnPoint); white, red and blue are item points (PickupSpawnLocation), each with its own random
// pool. GAUNTLET > Map Points. A prefab is built only while it does not exist, so values tuned on it
// (pool, interval, team) stay; delete it to rebuild, or use Rebuild, which overwrites all four.
// Replace Spots With Pads puts a pad on the ground under every old SpawnPoint and
// PickupSpawnLocation in the open scene and removes the old marker.
// Unity -batchmode -quit -executeMethod MapPointPadBuilder.BuildBatch
public static class MapPointPadBuilder {
    private const string ModelFolder = "Assets/Art/Models/MapPoints";
    private const string ModelPath = ModelFolder + "/MapPointPad.obj";
    private const string MaterialFolder = "Assets/Art/Materials/MapPoints";
    private const string PrefabFolder = "Assets/Prefabs/MapPoints";

    // The model is 12.6 m across; this makes the pad about 2.5 m. Its floor disc is the model's
    // y = 0, raised a little over the root so it does not z-fight the map's floor. The body below
    // it sinks into the ground. The root is the ground the pad stands on.
    private const float ModelScale = 0.2f;
    private const float FloorLift = 0.02f;
    // Where an item point's pickup appears, above the root.
    private const float PickupHeight = 1.0f;
    // Where a player spawns, above the root. The player's origin is the middle of its 2 m body.
    private const float SpawnHeight = 1.2f;

    public const string SpawnPadName = "SpawnPad_Green";
    public static readonly string[] ItemPadNames = { "ItemPad_White", "ItemPad_Red", "ItemPad_Blue" };

    private sealed class Pad {
        public string Name;
        public string FloorTexture;
        public Color Gizmo;
        public float IntervalSeconds;
        public string[] Pool; // PickupDefinition asset names; null for the spawn pad
    }

    // Pools are a first guess (support, offence, defence); edit them on the prefabs.
    private static readonly Pad[] Pads = {
        new Pad { Name = "SpawnPad_Green", FloorTexture = "MapPointPad_Floor_Green", Gizmo = Color.green },
        new Pad { Name = "ItemPad_White", FloorTexture = "MapPointPad_Floor_White", Gizmo = new Color(1f, 0.95f, 0.8f), IntervalSeconds = 20f,
            Pool = new[] { "HealthDef", "regen", "maxStamm", "JetpackPickup" } },
        new Pad { Name = "ItemPad_Red", FloorTexture = "MapPointPad_Floor_Red", Gizmo = new Color(1f, 0.2f, 0.2f), IntervalSeconds = 25f,
            Pool = new[] { "MeleeCooldownPickup", "ShieldPiercePickup", "ParryBreakPickup" } },
        new Pad { Name = "ItemPad_Blue", FloorTexture = "MapPointPad_Floor_Blue", Gizmo = new Color(0.3f, 0.4f, 1f), IntervalSeconds = 25f,
            Pool = new[] { "ShieldPickup", "ParryBoostPickup" } },
    };

    [MenuItem("GAUNTLET/Map Points/Build Map Point Prefabs")]
    public static void BuildMissing() => Build(overwrite: false);

    [MenuItem("GAUNTLET/Map Points/Rebuild Map Point Prefabs (overwrites tuning)")]
    public static void Rebuild() => Build(overwrite: true);

    public static void Build(bool overwrite) {
        EnsureFolder(MaterialFolder);
        EnsureFolder(PrefabFolder);
        PrepareModelImport();

        GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
        if (model == null)
            throw new InvalidOperationException($"[MapPointPadBuilder] No model at {ModelPath}.");

        Material body = EnsureMaterial("M_MapPointPad_Body", "MapPointPad_Body", lit: true);
        Material outline = EnsureMaterial("M_MapPointPad_Outline", null, lit: false, Color.black);

        foreach (Pad pad in Pads) {
            string path = $"{PrefabFolder}/{pad.Name}.prefab";
            if (!overwrite && AssetDatabase.LoadAssetAtPath<GameObject>(path) != null) {
                Debug.Log($"[MapPointPadBuilder] {path} already exists; delete it to rebuild.");
                continue;
            }
            Material floor = EnsureMaterial($"M_{pad.Name}_Floor", pad.FloorTexture, lit: false);
            BuildPrefab(pad, path, model, body, floor, outline);
        }
        AssetDatabase.SaveAssets();
    }

    public static void BuildBatch() {
        try {
            Build(overwrite: false);
        } catch (Exception exception) {
            Debug.LogException(exception);
            EditorApplication.Exit(1);
        }
    }

    private static void BuildPrefab(Pad pad, string path, GameObject model, Material body, Material floor, Material outline) {
        GameObject root = new GameObject(pad.Name);
        try {
            GameObject visual = new GameObject("Visual");
            visual.transform.SetParent(root.transform, false);
            visual.transform.localPosition = new Vector3(0f, FloorLift, 0f);
            visual.transform.localScale = Vector3.one * ModelScale;
            CopyModel(model.transform, visual.transform, body, floor, outline);

            if (pad.Pool == null) {
                GameObject point = new GameObject("SpawnPoint");
                point.transform.SetParent(root.transform, false);
                point.transform.localPosition = new Vector3(0f, SpawnHeight, 0f);
                SpawnPoint spawn = point.AddComponent<SpawnPoint>();
                SerializedObject serialized = new SerializedObject(spawn);
                serialized.FindProperty("gizmoColor").colorValue = pad.Gizmo;
                serialized.ApplyModifiedPropertiesWithoutUndo();
            } else {
                Transform item = new GameObject("ItemPoint").transform;
                item.SetParent(root.transform, false);
                item.localPosition = new Vector3(0f, PickupHeight, 0f);

                PickupSpawnLocation location = root.AddComponent<PickupSpawnLocation>();
                SerializedObject serialized = new SerializedObject(location);
                serialized.FindProperty("locationId").stringValue = pad.Name;
                serialized.FindProperty("spawnPointOverride").objectReferenceValue = item;
                serialized.FindProperty("spawnIntervalSeconds").floatValue = pad.IntervalSeconds;
                serialized.FindProperty("randomizePoolSelection").boolValue = true;
                serialized.FindProperty("gizmoColor").colorValue = pad.Gizmo;
                SerializedProperty pool = serialized.FindProperty("pickupPool");
                pool.arraySize = 0;
                foreach (string name in pad.Pool) {
                    PickupDefinition definition = FindDefinition(name);
                    if (definition == null) {
                        Debug.LogWarning($"[MapPointPadBuilder] No PickupDefinition named '{name}' for {pad.Name}.");
                        continue;
                    }
                    pool.arraySize++;
                    pool.GetArrayElementAtIndex(pool.arraySize - 1).objectReferenceValue = definition;
                }
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }

            // Saving over an existing prefab keeps its GUID, so placed pads keep pointing at it.
            PrefabUtility.SaveAsPrefabAsset(root, path);
            Debug.Log($"[MapPointPadBuilder] Built {path}.");
        } finally {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    [MenuItem("GAUNTLET/Map Points/Replace Spots With Pads In Open Scene")]
    public static void ReplaceSpotsInOpenScene() {
        Scene scene = SceneManager.GetActiveScene();
        ReplaceSpots(scene);
        EditorSceneManager.MarkSceneDirty(scene);
    }

    // Every SpawnPoint becomes a green pad and every PickupSpawnLocation an item pad (white, red,
    // blue in turn), on the ground under the old marker, under one "MapPoints" object. Spots that
    // are already pads are left alone. Returns the number of pads placed.
    public static int ReplaceSpots(Scene scene) {
        Physics.SyncTransforms();
        var spawns = new List<SpawnPoint>();
        var items = new List<PickupSpawnLocation>();
        foreach (GameObject root in scene.GetRootGameObjects()) {
            spawns.AddRange(root.GetComponentsInChildren<SpawnPoint>(true));
            items.AddRange(root.GetComponentsInChildren<PickupSpawnLocation>(true));
        }
        spawns.RemoveAll(IsPad);
        items.RemoveAll(IsPad);
        spawns.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
        items.Sort((a, b) => string.CompareOrdinal(a.name, b.name));

        int placed = 0;
        foreach (SpawnPoint spawn in spawns) {
            GameObject pad = PlacePad(scene, SpawnPadName, spawn.transform.position, spawn.transform.eulerAngles.y, SpawnHeight);
            SpawnPoint padSpawn = pad.GetComponentInChildren<SpawnPoint>();
            SerializedObject serialized = new SerializedObject(padSpawn);
            serialized.FindProperty("team").intValue = spawn.Team;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            RemoveMarker(spawn);
            placed++;
        }
        for (int i = 0; i < items.Count; i++) {
            PlacePad(scene, ItemPadNames[i % ItemPadNames.Length], items[i].transform.position, items[i].transform.eulerAngles.y, PickupHeight);
            RemoveMarker(items[i]);
            placed++;
        }
        Debug.Log($"[MapPointPadBuilder] '{scene.name}': replaced {spawns.Count} spawn points and {items.Count} item spots with pads.");
        return placed;
    }

    // Puts a pad on the ground under `spot` (within 50 m), tilted to the surface on a slope. With no
    // ground under it, the pad goes `heightAboveRoot` below the spot so the point stays where it was.
    public static GameObject PlacePad(Scene scene, string padName, Vector3 spot, float yaw, float heightAboveRoot) {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabFolder}/{padName}.prefab");
        if (prefab == null)
            throw new InvalidOperationException($"[MapPointPadBuilder] No prefab {padName}; build the map point prefabs first.");

        Vector3 position;
        Quaternion rotation = Quaternion.Euler(0f, yaw, 0f);
        if (Physics.Raycast(spot + Vector3.up * 0.5f, Vector3.down, out RaycastHit hit, 50f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) {
            position = hit.point;
            if (hit.normal.y < 0.97f)
                rotation = Quaternion.FromToRotation(Vector3.up, hit.normal) * rotation;
        } else {
            position = spot - Vector3.up * heightAboveRoot;
            Debug.LogWarning($"[MapPointPadBuilder] '{scene.name}': no ground under {spot}; {padName} placed in the air. Move it.");
        }

        GameObject pad = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
        pad.transform.SetPositionAndRotation(position, rotation);
        pad.transform.SetParent(MapPointsRoot(scene), true);
        Undo.RegisterCreatedObjectUndo(pad, "Place Map Point Pad");
        return pad;
    }

    private static Transform MapPointsRoot(Scene scene) {
        foreach (GameObject root in scene.GetRootGameObjects())
            if (root.name == "MapPoints")
                return root.transform;
        GameObject created = new GameObject("MapPoints");
        SceneManager.MoveGameObjectToScene(created, scene);
        return created.transform;
    }

    private static bool IsPad(Component component) {
        string path = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(component.gameObject);
        return !string.IsNullOrEmpty(path) && path.StartsWith(PrefabFolder + "/", StringComparison.Ordinal);
    }

    // The old marker's object goes if the marker was all it held; otherwise only the component does.
    private static void RemoveMarker(Component marker) {
        GameObject go = marker.gameObject;
        if (go.transform.childCount == 0 && go.GetComponents<Component>().Length == 2)
            Undo.DestroyObjectImmediate(go);
        else
            Undo.DestroyObjectImmediate(marker);
    }

    // Copies the imported model's meshes under the pad with our materials. Unity makes one child per
    // OBJ group, named after it (Body, Floor, Outline, OutlineBlack), and the material is picked by
    // that name. The two outlines are the same inverted hull, so both are drawn black.
    private static void CopyModel(Transform source, Transform target, Material body, Material floor, Material outline) {
        foreach (MeshFilter filter in source.GetComponentsInChildren<MeshFilter>(true)) {
            if (filter.sharedMesh == null)
                continue;

            GameObject part = new GameObject(filter.name);
            part.transform.SetParent(target, false);
            if (filter.transform != source) {
                part.transform.localPosition = filter.transform.localPosition;
                part.transform.localRotation = filter.transform.localRotation;
                part.transform.localScale = filter.transform.localScale;
            }
            part.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
            MeshRenderer copy = part.AddComponent<MeshRenderer>();
            copy.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            string name = filter.name;
            copy.sharedMaterial = name.Contains("Floor") ? floor
                : name.Contains("Outline") ? outline
                : body;
        }
    }

    // The builder makes its own materials, so none are imported from the model.
    private static void PrepareModelImport() {
        if (AssetImporter.GetAtPath(ModelPath) is ModelImporter importer
            && importer.materialImportMode != ModelImporterMaterialImportMode.None) {
            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            importer.SaveAndReimport();
        }
    }

    private static Material EnsureMaterial(string name, string textureName, bool lit, Color? color = null) {
        string path = $"{MaterialFolder}/{name}.mat";
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material != null)
            return material;

        Shader shader = lit
            ? Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard")
            : Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Texture");
        Color tint = color ?? Color.white;
        material = new Material(shader) { color = tint };
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", tint);
        if (textureName != null) {
            Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>($"{ModelFolder}/{textureName}.png");
            if (texture == null)
                Debug.LogWarning($"[MapPointPadBuilder] No texture {textureName}.png in {ModelFolder}.");
            if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", texture);
            if (material.HasProperty("_MainTex")) material.SetTexture("_MainTex", texture);
        }
        if (lit && material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 0.2f);
        AssetDatabase.CreateAsset(material, path);
        return material;
    }

    private static PickupDefinition FindDefinition(string assetName) {
        foreach (string guid in AssetDatabase.FindAssets($"{assetName} t:PickupDefinition")) {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (Path.GetFileNameWithoutExtension(path) == assetName)
                return AssetDatabase.LoadAssetAtPath<PickupDefinition>(path);
        }
        return null;
    }

    private static void EnsureFolder(string folder) {
        if (AssetDatabase.IsValidFolder(folder))
            return;
        string parent = Path.GetDirectoryName(folder).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
    }
}
