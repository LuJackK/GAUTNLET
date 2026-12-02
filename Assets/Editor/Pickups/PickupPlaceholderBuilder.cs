using System;
using System.IO;
using System.Reflection;
using FishNet.Object;
using Fragsurf.Movement;
using GAUNTLET.Gameplay.Pickups;
using UnityEditor;
using UnityEngine;

// Builds the placeholder pickups: one capsule prefab per pickup, told apart by colour, with its
// material, effect and definition. Tools > Pickups > Build Placeholder Pickups, or in batch mode
// Unity -batchmode -quit -executeMethod PickupPlaceholderBuilder.BuildBatch.
//
// Safe to run again. It creates what is missing and never overwrites an existing effect or
// definition, so values tuned in the inspector stay. A prefab is rebuilt only while it still has
// its mesh on the root (the old sphere pickups). To add a pickup, add a line to Pickups and run it.
// A pickup whose definition this run creates is also added to the drop crate's reward pool, if the
// crate prefab exists; one taken out of the pool by hand is not added back.
public static class PickupPlaceholderBuilder {
    private const string PrefabFolder = "Assets/Prefabs/Pickups";
    private const string MaterialFolder = "Assets/Art/Materials/Pickups";
    private const string DataFolder = "Assets/Data/Pickups";
    private const float CapsuleScale = 0.5f; // 1 m tall, 0.5 m across.

    private readonly struct Pickup {
        public readonly string Name, DisplayName, ExistingDefinition;
        public readonly Color Color;
        public readonly PickupBuffKind? Buff;
        public readonly float Seconds, Amount, Cap;
        public readonly PickupBuffStacking Stacking;

        // A pickup whose definition and effect already exist; only the prefab is replaced.
        public Pickup(string name, string displayName, Color color, string existingDefinition) {
            Name = name; DisplayName = displayName; Color = color; ExistingDefinition = existingDefinition;
            Buff = null; Seconds = Amount = Cap = 0f; Stacking = PickupBuffStacking.Refresh;
        }

        public Pickup(string name, string displayName, Color color, PickupBuffKind buff, float seconds,
                      float amount = 1f, PickupBuffStacking stacking = PickupBuffStacking.Refresh, float cap = 0f) {
            Name = name; DisplayName = displayName; Color = color; ExistingDefinition = null;
            Buff = buff; Seconds = seconds; Amount = amount; Stacking = stacking; Cap = cap;
        }
    }

    private static readonly Pickup[] Pickups = {
        new Pickup("Health", "Health", new Color(0.20f, 0.85f, 0.30f), "HealthDef"),
        new Pickup("StaminaRegen", "Stamina Regen", new Color(1.00f, 0.85f, 0.10f), "regen"),
        new Pickup("MaxStamina", "Max Stamina", new Color(1.00f, 0.50f, 0.05f), "maxStamm"),
        new Pickup("MeleeCooldown", "Fast Melee", new Color(0.95f, 0.15f, 0.15f), PickupBuffKind.MeleeCooldown, 20f),
        new Pickup("ShieldPierce", "Shield Pierce", new Color(0.60f, 0.25f, 0.95f), PickupBuffKind.ShieldPierce, 20f),
        new Pickup("ParryBoost", "Parry Boost", new Color(0.10f, 0.90f, 0.90f), PickupBuffKind.ParryBoost, 20f),
        new Pickup("ParryBreak", "Parry Break", new Color(1.00f, 0.25f, 0.75f), PickupBuffKind.ParryBreak, 0f, 1f),
        new Pickup("Jetpack", "Jetpack", new Color(0.92f, 0.92f, 0.92f), PickupBuffKind.Jetpack, 0f, 6f, PickupBuffStacking.Add, 12f),
        new Pickup("Shield", "Shield", new Color(0.15f, 0.40f, 1.00f), PickupBuffKind.Shield, 30f, 1f),
        new Pickup("Slam", "Slam", new Color(0.55f, 0.30f, 0.10f), PickupBuffKind.Slam, 0f, 1f, PickupBuffStacking.Add, 3f),
    };

    private const string DropCratePrefabPath = "Assets/Prefabs/Objectives/DropCrate.prefab";

    [MenuItem("Tools/Pickups/Build Placeholder Pickups")]
    public static void Build() {
        EnsureFolder(PrefabFolder);
        EnsureFolder(MaterialFolder);
        EnsureFolder(DataFolder);

        var definitions = new System.Collections.Generic.List<PickupDefinition>();
        foreach (Pickup pickup in Pickups) {
            Material material = EnsureMaterial(pickup);
            GameObject prefab = EnsurePrefab(pickup, material);
            PickupDefinition definition = EnsureDefinition(pickup, prefab, out bool created);
            if (created)
                definitions.Add(definition);
        }

        AssetDatabase.SaveAssets();
        AddToDropCrateRewards(definitions);
        RegisterNetworkPrefabs();
        AssetDatabase.SaveAssets();
        Debug.Log($"[PickupPlaceholderBuilder] Built {Pickups.Length} pickups.");
    }

    public static void BuildBatch() {
        try {
            Build();
        } catch (Exception exception) {
            Debug.LogException(exception);
            EditorApplication.Exit(1);
        }
    }

    private static Material EnsureMaterial(Pickup pickup) {
        string path = $"{MaterialFolder}/M_Pickup_{pickup.Name}.mat";
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material != null)
            return material;

        Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        material = new Material(shader) { color = pickup.Color };
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", pickup.Color);
        // A little glow, so the colour reads in shadow.
        if (material.HasProperty("_EmissionColor")) {
            material.EnableKeyword("_EMISSION");
            material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            material.SetColor("_EmissionColor", pickup.Color * 0.5f);
        }
        AssetDatabase.CreateAsset(material, path);
        return material;
    }

    private static GameObject EnsurePrefab(Pickup pickup, Material material) {
        string path = $"{PrefabFolder}/Pickup_{pickup.Name}.prefab";
        GameObject existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (existing != null && existing.GetComponent<MeshFilter>() == null)
            return existing;

        // Editing the old prefab in place keeps its GUID and its NetworkObject.
        GameObject root = existing != null ? PrefabUtility.LoadPrefabContents(path) : new GameObject($"Pickup_{pickup.Name}");
        try {
            Remove<MeshRenderer>(root);
            Remove<MeshFilter>(root);
            foreach (Collider collider in root.GetComponents<Collider>())
                UnityEngine.Object.DestroyImmediate(collider);
            root.transform.localScale = Vector3.one;

            if (root.GetComponent<NetworkObject>() == null) root.AddComponent<NetworkObject>();
            root.AddComponent<CapsuleCollider>().isTrigger = true;
            PickupWorldItem item = root.GetComponent<PickupWorldItem>();
            if (item == null) item = root.AddComponent<PickupWorldItem>();

            GameObject visual = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            visual.name = "Visual";
            UnityEngine.Object.DestroyImmediate(visual.GetComponent<Collider>());
            visual.transform.SetParent(root.transform, false);
            visual.transform.localScale = Vector3.one * CapsuleScale;
            visual.GetComponent<MeshRenderer>().sharedMaterial = material;

            SerializedObject serialized = new SerializedObject(item);
            serialized.FindProperty("visual").objectReferenceValue = visual.transform;
            serialized.FindProperty("fitTriggerToVisual").boolValue = true;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            item.FitTrigger();

            return PrefabUtility.SaveAsPrefabAsset(root, path);
        } finally {
            if (existing != null) PrefabUtility.UnloadPrefabContents(root);
            else UnityEngine.Object.DestroyImmediate(root);
        }
    }

    private static PickupDefinition EnsureDefinition(Pickup pickup, GameObject prefab, out bool created) {
        PickupDefinition definition = pickup.ExistingDefinition != null
            ? FindDefinition(pickup.ExistingDefinition)
            : AssetDatabase.LoadAssetAtPath<PickupDefinition>($"{DataFolder}/{pickup.Name}Pickup.asset");
        created = definition == null;

        if (created) {
            if (pickup.Buff == null) {
                Debug.LogWarning($"[PickupPlaceholderBuilder] Definition '{pickup.ExistingDefinition}' not found; '{pickup.Name}' has a prefab but no definition.");
                created = false;
                return null;
            }
            definition = ScriptableObject.CreateInstance<PickupDefinition>();
            AssetDatabase.CreateAsset(definition, $"{DataFolder}/{pickup.Name}Pickup.asset");
        }

        SerializedObject serialized = new SerializedObject(definition);
        serialized.FindProperty("pickupPrefab").objectReferenceValue = prefab;
        if (created || serialized.FindProperty("pickupId").stringValue == "pickup") {
            serialized.FindProperty("pickupId").stringValue = ToId(pickup.Name);
            serialized.FindProperty("displayName").stringValue = pickup.DisplayName;
        }
        if (created) {
            serialized.FindProperty("upgradeKind").enumValueIndex = (int)PickupUpgradeKind.Buff;
            serialized.FindProperty("effect").objectReferenceValue = EnsureBuffEffect(pickup);
        }
        serialized.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(definition);
        return definition;
    }

    // Adds newly created pickup definitions to the drop crate prefab's reward pool.
    private static void AddToDropCrateRewards(System.Collections.Generic.List<PickupDefinition> definitions) {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(DropCratePrefabPath) == null)
            return;
        GameObject root = PrefabUtility.LoadPrefabContents(DropCratePrefabPath);
        try {
            GAUNTLET.Gameplay.Objectives.DropCrate crate = root.GetComponent<GAUNTLET.Gameplay.Objectives.DropCrate>();
            if (crate == null)
                return;
            SerializedObject serialized = new SerializedObject(crate);
            SerializedProperty pool = serialized.FindProperty("rewardPool");
            int added = 0;
            foreach (PickupDefinition definition in definitions) {
                bool listed = false;
                for (int i = 0; i < pool.arraySize && !listed; i++)
                    listed = pool.GetArrayElementAtIndex(i).objectReferenceValue == definition;
                if (listed)
                    continue;
                pool.arraySize++;
                pool.GetArrayElementAtIndex(pool.arraySize - 1).objectReferenceValue = definition;
                added++;
            }
            if (added == 0)
                return;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.SaveAsPrefabAsset(root, DropCratePrefabPath);
            Debug.Log($"[PickupPlaceholderBuilder] Added {added} pickup(s) to the drop crate's reward pool.");
        } finally {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    private static BuffPickupEffectDefinition EnsureBuffEffect(Pickup pickup) {
        string path = $"{DataFolder}/{pickup.Name}Effect.asset";
        BuffPickupEffectDefinition effect = AssetDatabase.LoadAssetAtPath<BuffPickupEffectDefinition>(path);
        if (effect != null)
            return effect;

        effect = ScriptableObject.CreateInstance<BuffPickupEffectDefinition>();
        AssetDatabase.CreateAsset(effect, path);
        SerializedObject serialized = new SerializedObject(effect);
        serialized.FindProperty("effectId").stringValue = ToId(pickup.Name);
        serialized.FindProperty("buff").enumValueIndex = (int)pickup.Buff.Value;
        serialized.FindProperty("durationSeconds").floatValue = pickup.Seconds;
        serialized.FindProperty("amount").floatValue = pickup.Amount;
        serialized.FindProperty("stacking").enumValueIndex = (int)pickup.Stacking;
        serialized.FindProperty("cap").floatValue = pickup.Cap;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(effect);
        return effect;
    }

    private static PickupDefinition FindDefinition(string assetName) {
        foreach (string guid in AssetDatabase.FindAssets($"{assetName} t:PickupDefinition")) {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (Path.GetFileNameWithoutExtension(path) == assetName)
                return AssetDatabase.LoadAssetAtPath<PickupDefinition>(path);
        }
        return null;
    }

    // FishNet spawns only prefabs listed in DefaultPrefabObjects. Its generator normally runs
    // when assets are imported; this forces it, so a batch run leaves the list complete.
    private static void RegisterNetworkPrefabs() {
        Type generator = typeof(NetworkObject).Assembly.GetType("FishNet.Editing.PrefabCollectionGenerator.Generator");
        MethodInfo generate = generator?.GetMethod("GenerateFull", BindingFlags.Public | BindingFlags.Static);
        if (generate == null) {
            Debug.LogWarning("[PickupPlaceholderBuilder] FishNet prefab generator not found. Refresh Default Prefabs from the FishNet menu.");
            return;
        }
        generate.Invoke(null, new object[] { null, true, true });
    }

    private static void Remove<T>(GameObject root) where T : Component {
        T component = root.GetComponent<T>();
        if (component != null) UnityEngine.Object.DestroyImmediate(component);
    }

    private static string ToId(string name) {
        System.Text.StringBuilder id = new System.Text.StringBuilder();
        foreach (char c in name) {
            if (char.IsUpper(c) && id.Length > 0) id.Append('_');
            id.Append(char.ToLowerInvariant(c));
        }
        return id.ToString();
    }

    private static void EnsureFolder(string folder) {
        if (AssetDatabase.IsValidFolder(folder))
            return;
        string parent = Path.GetDirectoryName(folder).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
    }
}
