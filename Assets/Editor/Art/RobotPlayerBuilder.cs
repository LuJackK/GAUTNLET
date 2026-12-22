using System;
using System.Collections.Generic;
using System.IO;
using Fragsurf.Movement;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace GAUNTLET.EditorTools
{
    /// <summary>
    /// Builds the cute, chunky, low-poly arena-robot player model ("RobotPlayer") fitted to
    /// CharacterArmature so every existing animation plays unchanged, styled in tune with
    /// ModularGauntlet (GauntletBlue64 / GauntletRed64), featuring a compact helmet with a
    /// glossy curved glass visor and a floating detached gauntlet mount on the right arm.
    /// </summary>
    public static class RobotPlayerBuilder
    {
        public const string OutputDir = "Assets/Art/Testing/RobotPlayer";
        public const string BodyMeshPath = OutputDir + "/RobotBody.asset";
        public const string HelmetMeshPath = OutputDir + "/RobotHelmet.asset";
        public const string BodyTexBluePath = OutputDir + "/RobotBodyBlue.png";
        public const string BodyTexRedPath = OutputDir + "/RobotBodyRed.png";
        public const string HelmetTexBluePath = OutputDir + "/RobotHelmetBlue.png";
        public const string HelmetTexRedPath = OutputDir + "/RobotHelmetRed.png";
        public const string VisorTexPath = OutputDir + "/RobotVisorGlass.png";
        public const string BodyMatBluePath = OutputDir + "/RobotBodyBlue.mat";
        public const string BodyMatRedPath = OutputDir + "/RobotBodyRed.mat";
        public const string HelmetMatBluePath = OutputDir + "/RobotHelmetBlue.mat";
        public const string HelmetMatRedPath = OutputDir + "/RobotHelmetRed.mat";
        public const string VisorMatPath = OutputDir + "/RobotVisorGlass.mat";
        public const string ArtPrefabPath = OutputDir + "/RobotPlayer.prefab";

        private const string PlayerPrefabPath = "Assets/Prefabs/Player/Player.prefab";
        private const string NetworkManagerPrefabPath = "Assets/Resources/NetworkManager.prefab";

        // Floating gauntlet placement on LowerArm.R (child of CharacterArmature at scale 100).
        // The right arm terminates cleanly at a stubby magnetic emitter cuff (y = +0.00135);
        // Holder extends back by 0.264 * 0.0255 = 0.00673, so y = 0.0096 leaves a clean,
        // unmistakable floating air gap (~0.15 char units) between arm cuff and gauntlet!
        public static readonly Vector3 GauntletLocalPos = new Vector3(0f, 0.0096f, 0f);
        public static readonly Vector3 GauntletLocalEuler = new Vector3(0f, 0f, 0f);
        public static readonly Vector3 GauntletLocalScale = new Vector3(0.0255f, 0.0255f, 0.0255f);

        // Snug, cute helmet tucked low over the collar (zero giraffe neck!).
        public static readonly Vector3 HelmetLocalPos = new Vector3(0f, -0.0020f, 0.0001f);
        public static readonly Vector3 HelmetLocalEuler = new Vector3(-17f, 0f, 0f);
        public static readonly Vector3 HelmetLocalScale = new Vector3(0.01f, 0.01f, 0.01f);

        public static readonly string[] CoreBoneNames =
        {
            "Root",
            "Hips",
            "Abdomen",
            "Torso",
            "Neck",
            "Head",
            "Shoulder.L",
            "UpperArm.L",
            "LowerArm.L",
            "Shoulder.R",
            "UpperArm.R",
            "LowerArm.R",
            "UpperLeg.L",
            "LowerLeg.L",
            "Foot.L",
            "UpperLeg.R",
            "LowerLeg.R",
            "Foot.R",
        };

        private struct UvRect
        {
            public float u0, v0, u1, v1;
            public UvRect(float px0, float py0, float px1, float py1, float size = 128f)
            {
                u0 = (px0 + 1.5f) / size;
                u1 = (px1 - 1.5f) / size;
                v0 = (py0 + 1.5f) / size;
                v1 = (py1 - 1.5f) / size;
            }
        }

        // Body 128x128 sheet regions
        private static readonly UvRect BodyArmor       = new UvRect(0, 64, 64, 128);
        private static readonly UvRect BodyCleanArmor  = new UvRect(8, 72, 56, 120); // borderless painted blue/red for crisp bevel chamfers!
        private static readonly UvRect BodyChestCore   = new UvRect(64, 64, 96, 128);
        private static readonly UvRect BodyBackpack    = new UvRect(96, 64, 128, 128);
        private static readonly UvRect BodySteelCyl    = new UvRect(0, 0, 32, 64);
        private static readonly UvRect BodyDarkChassis = new UvRect(32, 0, 64, 64);
        private static readonly UvRect BodyEmitter     = new UvRect(64, 32, 96, 64);
        private static readonly UvRect BodyTrimBand    = new UvRect(96, 32, 128, 64);
        private static readonly UvRect BodyHandSteel   = new UvRect(64, 0, 96, 32);
        private static readonly UvRect BodyBootSole    = new UvRect(96, 0, 128, 32);

        // Helmet 128x128 sheet regions (Slot 0: team armor shell)
        private static readonly UvRect HelmArmor       = new UvRect(0, 64, 64, 128);
        private static readonly UvRect HelmCleanArmor  = new UvRect(8, 72, 56, 120); // smooth borderless painted shell for rounded dome chamfers!
        private static readonly UvRect HelmCrest       = new UvRect(0, 0, 64, 64);
        private static readonly UvRect HelmSteelRim    = new UvRect(64, 64, 128, 128);
        private static readonly UvRect HelmEarPod      = new UvRect(64, 0, 96, 64);
        private static readonly UvRect HelmDarkVent    = new UvRect(96, 0, 128, 64);

        [MenuItem("GAUNTLET/Art/Rebuild Robot Player Assets")]
        public static void BuildAll()
        {
            Directory.CreateDirectory(OutputDir);

            // 1. Generate textures (Body Blue/Red, Helmet Blue/Red, Glossy Glass Visor)
            WriteTexture(BodyTexBluePath, GenerateBodyTexture(isRed: false));
            WriteTexture(BodyTexRedPath, GenerateBodyTexture(isRed: true));
            WriteTexture(HelmetTexBluePath, GenerateHelmetTexture(isRed: false));
            WriteTexture(HelmetTexRedPath, GenerateHelmetTexture(isRed: true));
            WriteTexture(VisorTexPath, GenerateGlassVisorTexture());
            AssetDatabase.Refresh();

            ConfigureTextureImporter(BodyTexBluePath);
            ConfigureTextureImporter(BodyTexRedPath);
            ConfigureTextureImporter(HelmetTexBluePath);
            ConfigureTextureImporter(HelmetTexRedPath);
            ConfigureTextureImporter(VisorTexPath);

            // 2. Materials
            var bodyMatBlue = CreateOrUpdateArmorMaterial(BodyMatBluePath, BodyTexBluePath, "RobotBodyBlue");
            var bodyMatRed = CreateOrUpdateArmorMaterial(BodyMatRedPath, BodyTexRedPath, "RobotBodyRed");
            var helmMatBlue = CreateOrUpdateArmorMaterial(HelmetMatBluePath, HelmetTexBluePath, "RobotHelmetBlue");
            var helmMatRed = CreateOrUpdateArmorMaterial(HelmetMatRedPath, HelmetTexRedPath, "RobotHelmetRed");
            var visorGlassMat = CreateOrUpdateGlassVisorMaterial(VisorMatPath, VisorTexPath);
            AssetDatabase.SaveAssets();

            // 3. Build meshes using the exact rest-pose bone hierarchy from Player.prefab
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var playerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
            var playerInst = (GameObject)PrefabUtility.InstantiatePrefab(playerPrefab);
            playerInst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            Transform charRoot = playerInst.transform.Find("PlayerRotation/character");
            Transform armature = charRoot.Find("CharacterArmature");

            Transform[] coreBones = new Transform[CoreBoneNames.Length];
            for (int i = 0; i < CoreBoneNames.Length; i++)
            {
                coreBones[i] = FindChild(armature, CoreBoneNames[i]);
                if (coreBones[i] == null)
                    throw new Exception($"Missing bone '{CoreBoneNames[i]}' in CharacterArmature.");
            }

            // Build Body Skinned Mesh cleanly in-place (preserving .meta GUIDs!)
            Mesh bodyMesh = BuildRobotBodyMesh(charRoot, coreBones);
            SaveOrReplaceMeshAsset(bodyMesh, BodyMeshPath);
            bodyMesh = AssetDatabase.LoadAssetAtPath<Mesh>(BodyMeshPath);

            // Build Cute Helmet with 2 submeshes: [0] team armor shell, [1] smooth curved glass visor!
            Mesh helmetMesh = BuildRobotHelmetMesh();
            SaveOrReplaceMeshAsset(helmetMesh, HelmetMeshPath);
            helmetMesh = AssetDatabase.LoadAssetAtPath<Mesh>(HelmetMeshPath);

            // 4. Create standalone RobotPlayer.prefab art asset
            BuildArtPrefab(armature, bodyMesh, helmetMesh, bodyMatBlue, helmMatBlue, visorGlassMat);

            UnityEngine.Object.DestroyImmediate(playerInst);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log($"[RobotPlayerBuilder] Built RobotBody ({bodyMesh.vertexCount} verts, {bodyMesh.triangles.Length / 3} tris) and RobotHelmet ({helmetMesh.vertexCount} verts, {helmetMesh.triangles.Length / 3} tris, {helmetMesh.subMeshCount} submeshes).");
        }

        [MenuItem("GAUNTLET/Art/Apply Robot Player To Player & NetworkManager Prefabs")]
        public static void ApplyToGamePrefabs()
        {
            var bodyMesh = AssetDatabase.LoadAssetAtPath<Mesh>(BodyMeshPath);
            var helmetMesh = AssetDatabase.LoadAssetAtPath<Mesh>(HelmetMeshPath);
            var bodyMatBlue = AssetDatabase.LoadAssetAtPath<Material>(BodyMatBluePath);
            var bodyMatRed = AssetDatabase.LoadAssetAtPath<Material>(BodyMatRedPath);
            var helmMatBlue = AssetDatabase.LoadAssetAtPath<Material>(HelmetMatBluePath);
            var helmMatRed = AssetDatabase.LoadAssetAtPath<Material>(HelmetMatRedPath);
            var visorGlassMat = AssetDatabase.LoadAssetAtPath<Material>(VisorMatPath);

            if (bodyMesh == null || helmetMesh == null || bodyMatBlue == null || helmMatBlue == null || visorGlassMat == null)
                throw new Exception("Robot player assets not built yet. Run BuildAll() first.");

            // ---- 1. Update Assets/Prefabs/Player/Player.prefab ----
            GameObject playerRoot = PrefabUtility.LoadPrefabContents(PlayerPrefabPath);
            try
            {
                Transform charRoot = playerRoot.transform.Find("PlayerRotation/character");
                Transform armature = charRoot.Find("CharacterArmature");

                // 1a. Update Panda SkinnedMeshRenderer in-place (preserves PlayerMaterialApplicator.body ref!)
                Transform pandaTr = charRoot.Find("Panda");
                if (pandaTr == null)
                    throw new Exception("Could not find PlayerRotation/character/Panda in Player.prefab.");

                pandaTr.localPosition = Vector3.zero;
                pandaTr.localRotation = Quaternion.identity;
                pandaTr.localScale = Vector3.one;

                // Hide the old debug Pivot cube under Panda if present
                Transform oldPivot = pandaTr.Find("Pivot");
                if (oldPivot != null) oldPivot.gameObject.SetActive(false);

                var smr = pandaTr.GetComponent<SkinnedMeshRenderer>();
                Transform[] bones = new Transform[CoreBoneNames.Length];
                for (int i = 0; i < CoreBoneNames.Length; i++)
                {
                    bones[i] = FindChild(armature, CoreBoneNames[i]);
                    if (bones[i] == null)
                        throw new Exception($"Missing bone '{CoreBoneNames[i]}' in Player.prefab.");
                }
                smr.sharedMesh = bodyMesh;
                smr.sharedMaterials = new[] { bodyMatBlue };
                smr.bones = bones;
                smr.rootBone = bones[0];
                smr.localBounds = bodyMesh.bounds;
                smr.updateWhenOffscreen = true;

                // 1b. Update PilotHemet on Head in-place (preserves PlayerMaterialApplicator.helmet ref!)
                Transform helmetTr = FindChild(armature, "PilotHemet");
                if (helmetTr == null)
                    throw new Exception("Could not find PilotHemet in Player.prefab.");

                helmetTr.localPosition = HelmetLocalPos;
                helmetTr.localRotation = Quaternion.Euler(HelmetLocalEuler);
                helmetTr.localScale = HelmetLocalScale;
                helmetTr.GetComponent<MeshFilter>().sharedMesh = helmetMesh;
                helmetTr.GetComponent<MeshRenderer>().sharedMaterials = new[] { helmMatBlue, visorGlassMat };

                // 1c. Update floating ModularGauntlet mount on LowerArm.R
                Transform gauntletTr = FindChild(armature, "ModularGauntlet");
                if (gauntletTr == null)
                    throw new Exception("Could not find ModularGauntlet in Player.prefab.");

                gauntletTr.localPosition = GauntletLocalPos;
                gauntletTr.localRotation = Quaternion.Euler(GauntletLocalEuler);
                gauntletTr.localScale = GauntletLocalScale;

                // 1d. Update PlayerMaterialApplicator fallbackMaterialSets (Blue & Red)
                var applicator = playerRoot.GetComponentInChildren<PlayerMaterialApplicator>(true);
                if (applicator != null)
                {
                    var so = new SerializedObject(applicator);
                    var setsProp = so.FindProperty("fallbackMaterialSets");
                    if (setsProp != null && setsProp.arraySize >= 2)
                    {
                        SetMaterialSetProps(setsProp.GetArrayElementAtIndex(0), helmMatBlue, bodyMatBlue);
                        SetMaterialSetProps(setsProp.GetArrayElementAtIndex(1), helmMatRed, bodyMatRed);
                    }
                    so.ApplyModifiedPropertiesWithoutUndo();
                }

                PrefabUtility.SaveAsPrefabAsset(playerRoot, PlayerPrefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(playerRoot);
            }

            // ---- 2. Update Assets/Resources/NetworkManager.prefab ----
            GameObject nmRoot = PrefabUtility.LoadPrefabContents(NetworkManagerPrefabPath);
            try
            {
                var matMgr = nmRoot.GetComponentInChildren<PlayerMaterialManager>(true);
                if (matMgr != null)
                {
                    var so = new SerializedObject(matMgr);
                    var setsProp = so.FindProperty("playerMaterialSets");
                    if (setsProp != null && setsProp.arraySize >= 2)
                    {
                        SetMaterialSetProps(setsProp.GetArrayElementAtIndex(0), helmMatBlue, bodyMatBlue);
                        SetMaterialSetProps(setsProp.GetArrayElementAtIndex(1), helmMatRed, bodyMatRed);
                    }
                    so.ApplyModifiedPropertiesWithoutUndo();
                }

                PrefabUtility.SaveAsPrefabAsset(nmRoot, NetworkManagerPrefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(nmRoot);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[RobotPlayerBuilder] Applied RobotPlayer model and team materials to Player.prefab and NetworkManager.prefab.");
        }

        private static void SetMaterialSetProps(SerializedProperty setProp, Material helmetMat, Material bodyMat)
        {
            var h = setProp.FindPropertyRelative("helmet");
            var b = setProp.FindPropertyRelative("body");
            if (h != null) h.objectReferenceValue = helmetMat;
            if (b != null) b.objectReferenceValue = bodyMat;
        }

        public static void BuildApplyAndRenderFinal()
        {
            BuildAll();
            ApplyToGamePrefabs();
            RenderFinalVerification();
        }

        // =========================================================================
        // CUTE CHUNKY BODY MESH BUILDER
        // =========================================================================

        private static Mesh BuildRobotBodyMesh(Transform charRoot, Transform[] bones)
        {
            var mb = new FacetedMeshBuilder(subMeshCount: 1);

            Matrix4x4 BoneToChar(int bi)
            {
                Transform b = bones[bi];
                Vector3 pos = charRoot.InverseTransformPoint(b.position);
                Vector3 x = charRoot.InverseTransformDirection(b.right).normalized;
                Vector3 y = charRoot.InverseTransformDirection(b.up).normalized;
                Vector3 z = charRoot.InverseTransformDirection(b.forward).normalized;
                Matrix4x4 m = Matrix4x4.identity;
                m.SetColumn(0, new Vector4(x.x, x.y, x.z, 0f));
                m.SetColumn(1, new Vector4(y.x, y.y, y.z, 0f));
                m.SetColumn(2, new Vector4(z.x, z.y, z.z, 0f));
                m.SetColumn(3, new Vector4(pos.x, pos.y, pos.z, 1f));
                return m;
            }

            int idxHips = 1, idxAbdomen = 2, idxTorso = 3, idxNeck = 4, idxHead = 5;
            int idxShL = 6, idxUpArmL = 7, idxLoArmL = 8;
            int idxShR = 9, idxUpArmR = 10, idxLoArmR = 11;
            int idxUpLegL = 12, idxLoLegL = 13, idxFootL = 14;
            int idxUpLegR = 15, idxLoLegR = 16, idxFootR = 17;

            // ---- 1. CHUNKY ROUNDED HIPS / PELVIS POD ----
            {
                Matrix4x4 m = BoneToChar(idxHips);
                mb.AddTaperedBevelBox(m, idxHips, 0,
                    center: new Vector3(0f, 0.21f, 0.01f),
                    bottomHalf: new Vector3(0.42f, 0.24f, 0.33f),
                    topHalf: new Vector3(0.47f, 0.24f, 0.36f),
                    bevel: 0.11f,
                    uvSide: BodyArmor, uvBevel: BodyCleanArmor, uvTop: BodyDarkChassis, uvFront: BodyArmor, uvBack: BodyArmor);

                mb.AddTaperedBevelBox(m, idxHips, 0,
                    center: new Vector3(0f, 0.40f, 0.01f),
                    bottomHalf: new Vector3(0.48f, 0.075f, 0.37f),
                    topHalf: new Vector3(0.46f, 0.075f, 0.36f),
                    bevel: 0.032f,
                    uvSide: BodyTrimBand, uvBevel: BodyCleanArmor, uvTop: BodyDarkChassis, uvFront: BodyTrimBand, uvBack: BodyTrimBand);

                mb.AddTaperedBevelBox(m, idxHips, 0,
                    center: new Vector3(0f, 0.38f, 0.34f),
                    bottomHalf: new Vector3(0.14f, 0.10f, 0.07f),
                    topHalf: new Vector3(0.14f, 0.10f, 0.07f),
                    bevel: 0.03f,
                    uvSide: BodySteelCyl, uvBevel: BodySteelCyl, uvTop: BodySteelCyl, uvFront: BodyEmitter, uvBack: BodyDarkChassis);

                mb.AddOctCylinder(m, idxHips, 0,
                    p0: new Vector3(-0.44f, 0.06f, 0.0f),
                    p1: new Vector3(0.44f, 0.06f, 0.0f),
                    r0: 0.15f, r1: 0.15f,
                    uvSide: BodyDarkChassis, uvCap: BodyDarkChassis);
            }

            // ---- 2. PLUMP COMPACT BELLY / ABDOMEN ----
            {
                Matrix4x4 m = BoneToChar(idxAbdomen);
                mb.AddTaperedBevelBox(m, idxAbdomen, 0,
                    center: new Vector3(0f, 0.26f, 0.02f),
                    bottomHalf: new Vector3(0.44f, 0.30f, 0.35f),
                    topHalf: new Vector3(0.50f, 0.30f, 0.39f),
                    bevel: 0.11f,
                    uvSide: BodyArmor, uvBevel: BodyCleanArmor, uvTop: BodyDarkChassis, uvFront: BodyArmor, uvBack: BodyArmor);

                for (int s = -1; s <= 1; s += 2)
                {
                    mb.AddOctCylinder(m, idxAbdomen, 0,
                        p0: new Vector3(s * 0.42f, 0.04f, 0.02f),
                        p1: new Vector3(s * 0.45f, 0.46f, 0.02f),
                        r0: 0.075f, r1: 0.075f,
                        uvSide: BodySteelCyl, uvCap: BodyDarkChassis);
                }
            }

            // ---- 3. CHUBBY HEROIC CHEST POD + CUTE MINI JETPACK ----
            {
                Matrix4x4 m = BoneToChar(idxTorso);

                mb.AddTaperedBevelBox(m, idxTorso, 0,
                    center: new Vector3(0f, 0.24f, 0.03f),
                    bottomHalf: new Vector3(0.49f, 0.35f, 0.39f),
                    topHalf: new Vector3(0.54f, 0.35f, 0.40f),
                    bevel: 0.135f,
                    uvSide: BodyArmor, uvBevel: BodyCleanArmor, uvTop: BodyCleanArmor, uvFront: BodyChestCore, uvBack: BodyArmor);

                mb.AddTaperedBevelBox(m, idxTorso, 0,
                    center: new Vector3(0f, 0.27f, 0.34f),
                    bottomHalf: new Vector3(0.32f, 0.22f, 0.10f),
                    topHalf: new Vector3(0.36f, 0.22f, 0.11f),
                    bevel: 0.06f,
                    uvSide: BodyCleanArmor, uvBevel: BodyCleanArmor, uvTop: BodyTrimBand, uvFront: BodyChestCore, uvBack: BodyDarkChassis);

                mb.AddOctCylinder(m, idxTorso, 0,
                    p0: new Vector3(0f, 0.50f, 0.03f),
                    p1: new Vector3(0f, 0.68f, 0.04f),
                    r0: 0.36f, r1: 0.28f,
                    uvSide: BodyDarkChassis, uvCap: BodyDarkChassis);

                // Cute chunky rounded mini thruster backpack
                mb.AddTaperedBevelBox(m, idxTorso, 0,
                    center: new Vector3(0f, 0.25f, -0.40f),
                    bottomHalf: new Vector3(0.33f, 0.26f, 0.16f),
                    topHalf: new Vector3(0.35f, 0.26f, 0.15f),
                    bevel: 0.08f,
                    uvSide: BodyArmor, uvBevel: BodyCleanArmor, uvTop: BodyTrimBand, uvFront: BodyDarkChassis, uvBack: BodyBackpack);

                for (int s = -1; s <= 1; s += 2)
                {
                    mb.AddOctCylinder(m, idxTorso, 0,
                        p0: new Vector3(s * 0.19f, 0.06f, -0.42f),
                        p1: new Vector3(s * 0.21f, -0.11f, -0.49f),
                        r0: 0.105f, r1: 0.135f,
                        uvSide: BodySteelCyl, uvCap: BodyEmitter);
                }

                for (int s = -1; s <= 1; s += 2)
                {
                    mb.AddOctCylinder(m, idxTorso, 0,
                        p0: new Vector3(s * 0.42f, 0.32f, 0.02f),
                        p1: new Vector3(s * 0.60f, 0.32f, 0.02f),
                        r0: 0.175f, r1: 0.155f,
                        uvSide: BodyDarkChassis, uvCap: BodyDarkChassis);
                }
            }

            // ---- 4. SHORT TUCKED NECK GASKET ----
            {
                Matrix4x4 m = BoneToChar(idxNeck);
                mb.AddOctCylinder(m, idxNeck, 0,
                    p0: new Vector3(0f, -0.06f, 0f),
                    p1: new Vector3(0f, 0.22f, 0f),
                    r0: 0.21f, r1: 0.19f,
                    uvSide: BodyDarkChassis, uvCap: BodyDarkChassis);
            }
            {
                Matrix4x4 m = BoneToChar(idxHead);
                mb.AddOctCylinder(m, idxHead, 0,
                    p0: new Vector3(0f, -0.10f, 0f),
                    p1: new Vector3(0f, 0.14f, 0f),
                    r0: 0.22f, r1: 0.24f,
                    uvSide: BodyDarkChassis, uvCap: BodyDarkChassis);
            }

            // ---- 5. LEFT ARM (Cute Chunky Robot Arm + Plump Mechanical Fist) ----
            {
                Matrix4x4 m = BoneToChar(idxShL);
                mb.AddOctCylinder(m, idxShL, 0,
                    p0: new Vector3(0f, 0.02f, 0f),
                    p1: new Vector3(0f, 0.30f, 0f),
                    r0: 0.16f, r1: 0.175f,
                    uvSide: BodyDarkChassis, uvCap: BodyDarkChassis);
            }
            {
                Matrix4x4 m = BoneToChar(idxUpArmL);
                mb.AddTaperedBevelBox(m, idxUpArmL, 0,
                    center: new Vector3(0f, 0.14f, 0.02f),
                    bottomHalf: new Vector3(0.24f, 0.22f, 0.24f),
                    topHalf: new Vector3(0.21f, 0.22f, 0.21f),
                    bevel: 0.085f,
                    uvSide: BodyArmor, uvBevel: BodyCleanArmor, uvTop: BodyTrimBand, uvFront: BodyArmor, uvBack: BodyArmor);

                mb.AddOctCylinder(m, idxUpArmL, 0,
                    p0: new Vector3(0f, 0.28f, 0f),
                    p1: new Vector3(0f, 0.66f, 0f),
                    r0: 0.14f, r1: 0.135f,
                    uvSide: BodySteelCyl, uvCap: BodyDarkChassis);

                mb.AddOctCylinder(m, idxUpArmL, 0,
                    p0: new Vector3(-0.15f, 0.67f, 0f),
                    p1: new Vector3(0.15f, 0.67f, 0f),
                    r0: 0.14f, r1: 0.14f,
                    uvSide: BodyDarkChassis, uvCap: BodySteelCyl);
            }
            {
                Matrix4x4 m = BoneToChar(idxLoArmL);
                mb.AddTaperedBevelBox(m, idxLoArmL, 0,
                    center: new Vector3(0f, 0.26f, 0f),
                    bottomHalf: new Vector3(0.165f, 0.24f, 0.165f),
                    topHalf: new Vector3(0.205f, 0.24f, 0.205f),
                    bevel: 0.065f,
                    uvSide: BodyArmor, uvBevel: BodyCleanArmor, uvTop: BodyTrimBand, uvFront: BodyArmor, uvBack: BodyArmor);

                mb.AddOctCylinder(m, idxLoArmL, 0,
                    p0: new Vector3(0f, 0.46f, 0f),
                    p1: new Vector3(0f, 0.56f, 0f),
                    r0: 0.13f, r1: 0.13f,
                    uvSide: BodySteelCyl, uvCap: BodyDarkChassis);

                mb.AddTaperedBevelBox(m, idxLoArmL, 0,
                    center: new Vector3(0f, 0.67f, 0.01f),
                    bottomHalf: new Vector3(0.165f, 0.135f, 0.16f),
                    topHalf: new Vector3(0.16f, 0.135f, 0.14f),
                    bevel: 0.055f,
                    uvSide: BodyHandSteel, uvBevel: BodySteelCyl, uvTop: BodyHandSteel, uvFront: BodyCleanArmor, uvBack: BodyHandSteel);

                mb.AddTaperedBevelBox(m, idxLoArmL, 0,
                    center: new Vector3(0.13f, 0.64f, 0.09f),
                    bottomHalf: new Vector3(0.065f, 0.08f, 0.065f),
                    topHalf: new Vector3(0.055f, 0.08f, 0.055f),
                    bevel: 0.024f,
                    uvSide: BodyHandSteel, uvBevel: BodySteelCyl, uvTop: BodyHandSteel, uvFront: BodyHandSteel, uvBack: BodyHandSteel);
            }

            // ---- 6. RIGHT ARM (Bold Cute Pauldron + SHORT MAGNETIC EMITTER STUMP -> FLOATING GLOVE!) ----
            {
                Matrix4x4 m = BoneToChar(idxShR);
                mb.AddOctCylinder(m, idxShR, 0,
                    p0: new Vector3(0f, 0.02f, 0f),
                    p1: new Vector3(0f, 0.30f, 0f),
                    r0: 0.17f, r1: 0.185f,
                    uvSide: BodyDarkChassis, uvCap: BodyDarkChassis);
            }
            {
                Matrix4x4 m = BoneToChar(idxUpArmR);
                mb.AddTaperedBevelBox(m, idxUpArmR, 0,
                    center: new Vector3(0f, 0.15f, 0.02f),
                    bottomHalf: new Vector3(0.27f, 0.24f, 0.27f),
                    topHalf: new Vector3(0.23f, 0.24f, 0.23f),
                    bevel: 0.09f,
                    uvSide: BodyArmor, uvBevel: BodyCleanArmor, uvTop: BodyTrimBand, uvFront: BodyArmor, uvBack: BodyArmor);

                mb.AddOctCylinder(m, idxUpArmR, 0,
                    p0: new Vector3(0f, 0.30f, 0f),
                    p1: new Vector3(0f, 0.66f, 0f),
                    r0: 0.15f, r1: 0.14f,
                    uvSide: BodySteelCyl, uvCap: BodyDarkChassis);

                mb.AddOctCylinder(m, idxUpArmR, 0,
                    p0: new Vector3(-0.16f, 0.67f, 0f),
                    p1: new Vector3(0.16f, 0.67f, 0f),
                    r0: 0.145f, r1: 0.145f,
                    uvSide: BodyDarkChassis, uvCap: BodySteelCyl);
            }
            {
                Matrix4x4 m = BoneToChar(idxLoArmR);

                mb.AddOctCylinder(m, idxLoArmR, 0,
                    p0: new Vector3(0f, -0.02f, 0f),
                    p1: new Vector3(0f, 0.11f, 0f),
                    r0: 0.15f, r1: 0.195f,
                    uvSide: BodyTrimBand, uvCap: BodyDarkChassis);

                mb.AddOctCylinder(m, idxLoArmR, 0,
                    p0: new Vector3(0f, 0.105f, 0f),
                    p1: new Vector3(0f, 0.135f, 0f),
                    r0: 0.155f, r1: 0.14f,
                    uvSide: BodyDarkChassis, uvCap: BodyEmitter);
            }

            // ---- 7. CHUNKY STUBBY LEGS & BIG CUTE MECH BOOTS ----
            void BuildLeg(int idxUp, int idxLo, int idxFt)
            {
                Matrix4x4 mUp = BoneToChar(idxUp);
                mb.AddTaperedBevelBox(mUp, idxUp, 0,
                    center: new Vector3(0f, 0.15f, 0f),
                    bottomHalf: new Vector3(0.22f, 0.17f, 0.23f),
                    topHalf: new Vector3(0.195f, 0.17f, 0.205f),
                    bevel: 0.068f,
                    uvSide: BodyArmor, uvBevel: BodyCleanArmor, uvTop: BodyDarkChassis, uvFront: BodyArmor, uvBack: BodyArmor);

                mb.AddOctCylinder(mUp, idxUp, 0,
                    p0: new Vector3(-0.19f, 0.305f, 0f),
                    p1: new Vector3(0.19f, 0.305f, 0f),
                    r0: 0.13f, r1: 0.13f,
                    uvSide: BodyDarkChassis, uvCap: BodySteelCyl);

                Matrix4x4 mLo = BoneToChar(idxLo);
                mb.AddTaperedBevelBox(mLo, idxLo, 0,
                    center: new Vector3(0f, 0.16f, -0.01f),
                    bottomHalf: new Vector3(0.185f, 0.175f, 0.195f),
                    topHalf: new Vector3(0.24f, 0.175f, 0.255f),
                    bevel: 0.068f,
                    uvSide: BodyArmor, uvBevel: BodyCleanArmor, uvTop: BodyTrimBand, uvFront: BodyTrimBand, uvBack: BodyArmor);

                mb.AddTaperedBevelBox(mLo, idxLo, 0,
                    center: new Vector3(0f, 0.02f, -0.18f),
                    bottomHalf: new Vector3(0.125f, 0.095f, 0.065f),
                    topHalf: new Vector3(0.135f, 0.095f, 0.075f),
                    bevel: 0.036f,
                    uvSide: BodyCleanArmor, uvBevel: BodyCleanArmor, uvTop: BodyCleanArmor, uvFront: BodyTrimBand, uvBack: BodyCleanArmor);

                Matrix4x4 mFt = BoneToChar(idxFt);
                mb.AddTaperedBevelBox(mFt, idxFt, 0,
                    center: new Vector3(0f, 0.15f, -0.005f),
                    bottomHalf: new Vector3(0.24f, 0.34f, 0.05f),
                    topHalf: new Vector3(0.23f, 0.32f, 0.05f),
                    bevel: 0.028f,
                    uvSide: BodyBootSole, uvBevel: BodyBootSole, uvTop: BodyBootSole, uvFront: BodyBootSole, uvBack: BodyBootSole);

                mb.AddTaperedBevelBox(mFt, idxFt, 0,
                    center: new Vector3(0f, 0.14f, 0.12f),
                    bottomHalf: new Vector3(0.235f, 0.30f, 0.11f),
                    topHalf: new Vector3(0.195f, 0.23f, 0.10f),
                    bevel: 0.065f,
                    uvSide: BodyArmor, uvBevel: BodyCleanArmor, uvTop: BodyTrimBand, uvFront: BodyCleanArmor, uvBack: BodyArmor);

                mb.AddOctCylinder(mFt, idxFt, 0,
                    p0: new Vector3(0f, 0.0f, 0.12f),
                    p1: new Vector3(0f, 0.0f, 0.27f),
                    r0: 0.165f, r1: 0.155f,
                    uvSide: BodySteelCyl, uvCap: BodyDarkChassis);
            }

            BuildLeg(idxUpLegL, idxLoLegL, idxFootL);
            BuildLeg(idxUpLegR, idxLoLegR, idxFootR);

            Matrix4x4[] bindposes = new Matrix4x4[bones.Length];
            for (int i = 0; i < bones.Length; i++)
                bindposes[i] = bones[i].worldToLocalMatrix * charRoot.localToWorldMatrix;

            return mb.ToMesh("RobotBody", bindposes);
        }

        // =========================================================================
        // CUTE HELMET WITH GLOSSY CURVED GLASS VISOR (2 Submeshes: Armor + Glass!)
        // =========================================================================

        private static Mesh BuildRobotHelmetMesh()
        {
            var mb = new FacetedMeshBuilder(subMeshCount: 2);
            Matrix4x4 id = Matrix4x4.identity;

            // --- SUBMESH 0: Clean, smooth-bevelled team-colored cute helmet shell ---
            mb.AddTaperedBevelBox(id, 0, 0,
                center: new Vector3(0f, 0.26f, -0.02f),
                bottomHalf: new Vector3(0.41f, 0.21f, 0.42f),
                topHalf: new Vector3(0.45f, 0.21f, 0.44f),
                bevel: 0.14f,
                uvSide: HelmArmor, uvBevel: HelmCleanArmor, uvTop: HelmCleanArmor, uvFront: HelmDarkVent, uvBack: HelmArmor);

            // Softly rounded upper crown dome (clean borderless painted facets so it reads as one smooth cute helmet!)
            mb.AddTaperedBevelBox(id, 0, 0,
                center: new Vector3(0f, 0.54f, -0.03f),
                bottomHalf: new Vector3(0.43f, 0.13f, 0.42f),
                topHalf: new Vector3(0.32f, 0.13f, 0.32f),
                bevel: 0.105f,
                uvSide: HelmCleanArmor, uvBevel: HelmCleanArmor, uvTop: HelmCleanArmor, uvFront: HelmCleanArmor, uvBack: HelmCleanArmor);

            mb.AddTaperedBevelBox(id, 0, 0,
                center: new Vector3(0f, 0.70f, -0.04f),
                bottomHalf: new Vector3(0.30f, 0.08f, 0.30f),
                topHalf: new Vector3(0.18f, 0.08f, 0.18f),
                bevel: 0.06f,
                uvSide: HelmCleanArmor, uvBevel: HelmCleanArmor, uvTop: HelmCrest, uvFront: HelmCleanArmor, uvBack: HelmCleanArmor);

            // Cute sleek center racing crest stripe on top
            mb.AddTaperedBevelBox(id, 0, 0,
                center: new Vector3(0f, 0.78f, -0.05f),
                bottomHalf: new Vector3(0.085f, 0.055f, 0.28f),
                topHalf: new Vector3(0.055f, 0.055f, 0.20f),
                bevel: 0.024f,
                uvSide: HelmCrest, uvBevel: HelmCleanArmor, uvTop: HelmCrest, uvFront: HelmCrest, uvBack: HelmCrest);

            // Metallic-trimmed visor hood brow right above glass visor
            mb.AddTaperedBevelBox(id, 0, 0,
                center: new Vector3(0f, 0.50f, 0.30f),
                bottomHalf: new Vector3(0.37f, 0.05f, 0.15f),
                topHalf: new Vector3(0.32f, 0.05f, 0.12f),
                bevel: 0.026f,
                uvSide: HelmCleanArmor, uvBevel: HelmCleanArmor, uvTop: HelmCrest, uvFront: HelmSteelRim, uvBack: HelmDarkVent);

            // Cute rounded chin rim under glass visor
            mb.AddTaperedBevelBox(id, 0, 0,
                center: new Vector3(0f, 0.07f, 0.22f),
                bottomHalf: new Vector3(0.28f, 0.075f, 0.22f),
                topHalf: new Vector3(0.35f, 0.075f, 0.25f),
                bevel: 0.055f,
                uvSide: HelmCleanArmor, uvBevel: HelmCleanArmor, uvTop: HelmSteelRim, uvFront: HelmSteelRim, uvBack: HelmDarkVent);

            // Twin chunky cute headphone-style ear-pods on left & right sides
            for (int s = -1; s <= 1; s += 2)
            {
                mb.AddOctCylinder(id, 0, 0,
                    p0: new Vector3(s * 0.38f, 0.28f, -0.02f),
                    p1: new Vector3(s * 0.52f, 0.28f, -0.02f),
                    r0: 0.185f, r1: 0.15f,
                    uvSide: HelmCleanArmor, uvCap: HelmEarPod);
            }

            // Cute stubby little bobble antenna on left ear pod
            mb.AddOctCylinder(id, 0, 0,
                p0: new Vector3(-0.47f, 0.36f, -0.03f),
                p1: new Vector3(-0.53f, 0.68f, -0.08f),
                r0: 0.034f, r1: 0.022f,
                uvSide: HelmDarkVent, uvCap: HelmSteelRim);
            mb.AddTaperedBevelBox(id, 0, 0,
                center: new Vector3(-0.535f, 0.71f, -0.085f),
                bottomHalf: new Vector3(0.052f, 0.052f, 0.052f),
                topHalf: new Vector3(0.052f, 0.052f, 0.052f),
                bevel: 0.022f,
                uvSide: HelmCrest, uvBevel: HelmCleanArmor, uvTop: HelmCrest, uvFront: HelmCrest, uvBack: HelmCrest);

            // Compact rounded rear helmet vent pod
            mb.AddTaperedBevelBox(id, 0, 0,
                center: new Vector3(0f, 0.27f, -0.42f),
                bottomHalf: new Vector3(0.24f, 0.15f, 0.09f),
                topHalf: new Vector3(0.20f, 0.15f, 0.07f),
                bevel: 0.042f,
                uvSide: HelmCleanArmor, uvBevel: HelmCleanArmor, uvTop: HelmCrest, uvFront: HelmDarkVent, uvBack: HelmDarkVent);

            // --- SUBMESH 1: SMOOTH CURVED GLOSSY GLASS VISOR DOME! ---
            mb.AddCurvedGlassVisor(
                subMesh: 1,
                boneIndex: 0,
                center: new Vector3(0f, 0.29f, 0.10f),
                radiusX: 0.435f,
                radiusY: 0.245f,
                radiusZ: 0.425f,
                horizArcDeg: 132f,
                vertMinDeg: -42f,
                vertMaxDeg: 46f,
                segH: 12,
                segV: 6);

            return mb.ToMesh("RobotHelmet", null);
        }

        // =========================================================================
        // CRUNCHY 128x128 PIXEL-PAINTED TEXTURES + GLOSSY GLASS VISOR TEXTURE
        // =========================================================================

        private static Texture2D GenerateBodyTexture(bool isRed)
        {
            const int S = 128;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, true, false);
            var px = new Color32[S * S];

            Color32 teamDark    = isRed ? C(116, 16, 20) : C(15, 36, 146);
            Color32 teamMid     = isRed ? C(198, 28, 34) : C(25, 68, 224);
            Color32 teamBright  = isRed ? C(236, 52, 54) : C(46, 108, 255);
            Color32 teamHi      = isRed ? C(255, 132, 118) : C(118, 174, 255);

            Color32 seam        = C(11, 16, 28);
            Color32 softSeam    = isRed ? C(72, 12, 18) : C(12, 26, 86);
            Color32 darkBase    = C(22, 29, 44);
            Color32 darkMid     = C(36, 46, 66);
            Color32 steelDark   = C(44, 54, 72);
            Color32 steelMid    = C(94, 112, 136);
            Color32 steelBright = C(172, 190, 212);
            Color32 steelSpec   = C(228, 238, 248);

            Color32 cyanDark    = C(18, 128, 168);
            Color32 cyanBright  = C(62, 232, 255);
            Color32 cyanHot     = C(218, 252, 255);

            void Set(int x, int y, Color32 c)
            {
                if (x >= 0 && x < S && y >= 0 && y < S) px[y * S + x] = c;
            }
            void FillRect(int x0, int y0, int x1, int y1, Color32 c)
            {
                for (int y = y0; y < y1; y++)
                    for (int x = x0; x < x1; x++)
                        Set(x, y, c);
            }

            FillRect(0, 0, S, S, seam);

            // 1. BodyArmor [0..64, 64..128] — clean painted armor matching GauntletBlue64 smoothness,
            // with inner [8..56, 72..120] completely borderless for chamfer bevels!
            for (int y = 64; y < 128; y++)
            {
                int ly = y - 64;
                for (int x = 0; x < 64; x++)
                {
                    if (x < 2 || x >= 62 || ly < 2 || ly >= 62) { Set(x, y, softSeam); continue; }
                    float t = (ly / 64f) * 0.65f + (1f - x / 64f) * 0.35f;
                    int dither = ((x + y) & 1) == 0 ? 1 : -1;
                    t = Mathf.Clamp01(t + dither * 0.025f);
                    Color32 col = t > 0.58f ? teamBright : (t > 0.22f ? teamMid : teamDark);
                    if (ly >= 60 || x <= 3) col = teamHi;
                    else if (ly <= 4 || x >= 60) col = teamDark;
                    Set(x, y, col);
                }
            }
            // Subtle outer corner rivets outside the inner BodyCleanArmor region
            foreach (int rx in new[] { 5, 58 })
                foreach (int ry in new[] { 69, 122 })
                {
                    Set(rx, ry, steelBright);
                    Set(rx + 1, ry, steelDark);
                }

            // 2. BodyChestCore [64..96, 64..128]
            for (int y = 64; y < 128; y++)
            {
                int ly = y - 64;
                for (int x = 64; x < 96; x++)
                {
                    int lx = x - 64;
                    if (lx < 2 || lx >= 30 || ly < 2 || ly >= 62) { Set(x, y, softSeam); continue; }
                    float t = ly / 64f;
                    Color32 col = t > 0.56f ? teamBright : (t > 0.22f ? teamMid : teamDark);
                    if (ly >= 59 || lx == 2) col = teamHi;
                    else if (ly <= 4 || lx == 29) col = teamDark;
                    Set(x, y, col);
                }
            }
            for (int y = 64 + 16; y < 64 + 52; y++)
            {
                for (int x = 64 + 4; x < 64 + 28; x++)
                {
                    float dx = (x - (64 + 16f)) / 9.5f;
                    float dy = (y - (64 + 36f)) / 12.5f;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    if (r < 0.36f) Set(x, y, cyanHot);
                    else if (r < 0.65f) Set(x, y, cyanBright);
                    else if (r < 0.78f) Set(x, y, cyanDark);
                    else if (r < 0.92f) Set(x, y, seam);
                    else if (r < 1.08f) Set(x, y, steelBright);
                    else if (r < 1.18f) Set(x, y, seam);
                }
            }
            FillRect(64 + 7, 64 + 10, 64 + 25, 64 + 14, seam);
            FillRect(64 + 8, 64 + 11, 64 + 24, 64 + 13, steelBright);

            // 3. BodyBackpack [96..128, 64..128]
            for (int y = 64; y < 128; y++)
            {
                int ly = y - 64;
                for (int x = 96; x < 128; x++)
                {
                    int lx = x - 96;
                    if (lx < 2 || lx >= 30 || ly < 2 || ly >= 62) { Set(x, y, softSeam); continue; }
                    Color32 col = ly > 36 ? teamBright : teamMid;
                    if (ly >= 59) col = teamHi;
                    if (ly <= 5) col = teamDark;
                    Set(x, y, col);
                }
            }
            FillRect(96 + 5, 64 + 16, 96 + 27, 64 + 44, seam);
            for (int gy = 18; gy < 42; gy += 4)
            {
                FillRect(96 + 7, 64 + gy, 96 + 25, 64 + gy + 2, steelMid);
                FillRect(96 + 8, 64 + gy + 1, 96 + 24, 64 + gy + 2, steelBright);
            }
            FillRect(96 + 7, 64 + 49, 96 + 25, 64 + 56, seam);
            FillRect(96 + 8, 64 + 50, 96 + 24, 64 + 55, cyanBright);
            FillRect(96 + 10, 64 + 51, 96 + 22, 64 + 54, cyanHot);

            // 4. BodySteelCyl [0..32, 0..64]
            for (int y = 0; y < 64; y++)
            {
                bool rib = (y % 12 == 0) || (y % 12 == 1);
                bool ribHi = (y % 12 == 2);
                for (int x = 0; x < 32; x++)
                {
                    float u = x / 31f;
                    float shade = Mathf.Sin(u * Mathf.PI);
                    Color32 col;
                    if (rib) col = seam;
                    else if (shade > 0.88f) col = steelSpec;
                    else if (shade > 0.62f) col = steelBright;
                    else if (shade > 0.30f) col = steelMid;
                    else col = steelDark;
                    if (ribHi && shade > 0.35f) col = steelSpec;
                    Set(x, y, col);
                }
            }

            // 5. BodyDarkChassis [32..64, 0..64]
            for (int y = 0; y < 64; y++)
            {
                for (int x = 32; x < 64; x++)
                {
                    int lx = x - 32;
                    if (lx < 2 || lx >= 30 || y < 2 || y >= 62) { Set(x, y, seam); continue; }
                    bool hi = lx == 2 || y == 61;
                    bool grid = (y % 16 == 0) || (lx == 16 && y > 8 && y < 56);
                    Color32 col = grid ? seam : (hi ? steelMid : (((x + y) & 1) == 0 ? darkBase : darkMid));
                    Set(x, y, col);
                }
            }

            // 6. BodyEmitter [64..96, 32..64]
            for (int y = 32; y < 64; y++)
            {
                for (int x = 64; x < 96; x++)
                {
                    float dx = (x - 80f) / 14.5f;
                    float dy = (y - 48f) / 14.5f;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    Color32 col;
                    if (r < 0.38f) col = cyanHot;
                    else if (r < 0.66f) col = cyanBright;
                    else if (r < 0.78f) col = cyanDark;
                    else if (r < 0.88f) col = seam;
                    else if (r < 0.98f) col = steelBright;
                    else col = steelDark;
                    Set(x, y, col);
                }
            }

            // 7. BodyTrimBand [96..128, 32..64]
            for (int y = 32; y < 64; y++)
            {
                int ly = y - 32;
                for (int x = 96; x < 128; x++)
                {
                    Color32 col;
                    if (ly < 2 || ly >= 30) col = softSeam;
                    else if (ly >= 12 && ly <= 19)
                    {
                        if (ly == 12 || ly == 19) col = seam;
                        else if (ly >= 15 && ly <= 17) col = steelSpec;
                        else col = steelMid;
                    }
                    else
                    {
                        col = ly > 19 ? teamBright : teamMid;
                        if (ly == 29) col = teamHi;
                        if (ly == 2) col = teamDark;
                    }
                    Set(x, y, col);
                }
            }

            // 8. BodyHandSteel [64..96, 0..32]
            for (int y = 0; y < 32; y++)
            {
                for (int x = 64; x < 96; x++)
                {
                    int lx = x - 64;
                    int finger = lx % 8;
                    if (y < 2 || y >= 30 || finger == 0 || finger == 7) { Set(x, y, seam); continue; }
                    if (y == 15 || y == 16) { Set(x, y, seam); continue; }
                    float f = (finger - 1) / 5f;
                    float s = Mathf.Sin(f * Mathf.PI);
                    Color32 col = s > 0.8f ? steelSpec : (s > 0.45f ? steelBright : steelDark);
                    Set(x, y, col);
                }
            }

            // 9. BodyBootSole [96..128, 0..32]
            for (int y = 0; y < 32; y++)
            {
                for (int x = 96; x < 128; x++)
                {
                    bool tread = (y % 6 == 2 || y % 6 == 3) && (x > 98 && x < 126);
                    Set(x, y, tread ? steelDark : darkBase);
                }
            }

            tex.SetPixels32(px);
            tex.Apply(true, false);
            return tex;
        }

        private static Texture2D GenerateHelmetTexture(bool isRed)
        {
            const int S = 128;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, true, false);
            var px = new Color32[S * S];

            Color32 teamDark    = isRed ? C(116, 16, 20) : C(15, 36, 146);
            Color32 teamMid     = isRed ? C(198, 28, 34) : C(25, 68, 224);
            Color32 teamBright  = isRed ? C(236, 52, 54) : C(46, 108, 255);
            Color32 teamHi      = isRed ? C(255, 132, 118) : C(118, 174, 255);

            Color32 seam        = C(11, 16, 28);
            Color32 softSeam    = isRed ? C(72, 12, 18) : C(12, 26, 86);
            Color32 visorDark   = C(12, 18, 30);
            Color32 steelDark   = C(44, 54, 72);
            Color32 steelMid    = C(98, 116, 140);
            Color32 steelBright = C(186, 202, 222);
            Color32 steelSpec   = C(236, 244, 252);

            void Set(int x, int y, Color32 c)
            {
                if (x >= 0 && x < S && y >= 0 && y < S) px[y * S + x] = c;
            }
            void FillRect(int x0, int y0, int x1, int y1, Color32 c)
            {
                for (int y = y0; y < y1; y++)
                    for (int x = x0; x < x1; x++)
                        Set(x, y, c);
            }

            FillRect(0, 0, S, S, seam);

            // 1. HelmArmor [0..64, 64..128] — clean, smooth painted helmet dome!
            for (int y = 64; y < 128; y++)
            {
                int ly = y - 64;
                for (int x = 0; x < 64; x++)
                {
                    if (x < 2 || x >= 62 || ly < 2 || ly >= 62) { Set(x, y, softSeam); continue; }
                    float t = ly / 63f;
                    int dither = ((x + y) & 1) == 0 ? 1 : -1;
                    t = Mathf.Clamp01(t + dither * 0.025f);
                    Color32 col = t > 0.55f ? teamBright : (t > 0.22f ? teamMid : teamDark);
                    if (ly >= 60 || x <= 3) col = teamHi;
                    else if (ly <= 4 || x >= 60) col = teamDark;
                    Set(x, y, col);
                }
            }

            // 2. HelmCrest [0..64, 0..64] — crisp team shell with white/steel center stripe
            for (int y = 0; y < 64; y++)
            {
                for (int x = 0; x < 64; x++)
                {
                    if (x < 2 || x >= 62 || y < 2 || y >= 62) { Set(x, y, softSeam); continue; }
                    Color32 col = y > 34 ? teamBright : teamMid;
                    if (x >= 22 && x < 42)
                    {
                        if (x == 22 || x == 41) col = seam;
                        else if (x >= 26 && x < 38) col = steelSpec;
                        else col = steelBright;
                    }
                    else if (y >= 59) col = teamHi;
                    else if (y <= 4) col = teamDark;
                    Set(x, y, col);
                }
            }

            // 3. HelmSteelRim [64..128, 64..128] — bright brushed steel visor bezel trim
            for (int y = 64; y < 128; y++)
            {
                int ly = y - 64;
                for (int x = 64; x < 128; x++)
                {
                    int lx = x - 64;
                    if (lx < 2 || lx >= 62 || ly < 2 || ly >= 62) { Set(x, y, seam); continue; }
                    Color32 col = ly > 44 ? steelSpec : (ly > 24 ? steelBright : (ly > 10 ? steelMid : steelDark));
                    Set(x, y, col);
                }
            }

            // 4. HelmEarPod [64..96, 0..64]
            for (int y = 0; y < 64; y++)
            {
                for (int x = 64; x < 96; x++)
                {
                    float dx = (x - 80f) / 14f;
                    float dy = (y - 32f) / 28f;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    Color32 col;
                    if (r < 0.34f) col = steelSpec;
                    else if (r < 0.58f) col = steelBright;
                    else if (r < 0.70f) col = seam;
                    else if (r < 0.90f) col = teamBright;
                    else col = softSeam;
                    Set(x, y, col);
                }
            }

            // 5. HelmDarkVent [96..128, 0..64]
            for (int y = 0; y < 64; y++)
            {
                for (int x = 96; x < 128; x++)
                {
                    int lx = x - 96;
                    if (lx < 2 || lx >= 30 || y < 2 || y >= 62) { Set(x, y, seam); continue; }
                    bool slat = (y % 8 == 3 || y % 8 == 4) && lx >= 5 && lx < 27;
                    Set(x, y, slat ? steelMid : (y % 8 == 2 ? seam : visorDark));
                }
            }

            tex.SetPixels32(px);
            tex.Apply(true, false);
            return tex;
        }

        private static Texture2D GenerateGlassVisorTexture()
        {
            const int S = 128;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, true, false);
            var px = new Color32[S * S];

            Color32 rimDark     = C(12, 18, 30);
            Color32 rimSteel    = C(92, 114, 140);
            Color32 glassDeep   = C(10, 26, 50);
            Color32 glassMid    = C(18, 52, 92);
            Color32 glassTop    = C(40, 96, 152);
            Color32 glareSoft   = C(128, 198, 238);
            Color32 glareBright = C(230, 249, 255);

            Color32 eyeHalo     = C(24, 174, 222);
            Color32 eyeMid      = C(96, 242, 255);
            Color32 eyeCore     = C(240, 255, 255);

            for (int y = 0; y < S; y++)
            {
                float v = y / (float)(S - 1);
                for (int x = 0; x < S; x++)
                {
                    float u = x / (float)(S - 1);

                    if (x < 4 || x >= S - 4 || y < 4 || y >= S - 4)
                    {
                        bool innerRim = x >= 2 && x < S - 2 && y >= 2 && y < S - 2;
                        px[y * S + x] = innerRim ? rimSteel : rimDark;
                        continue;
                    }

                    Color c = Color.Lerp(
                        new Color(glassDeep.r / 255f, glassDeep.g / 255f, glassDeep.b / 255f),
                        new Color(glassMid.r / 255f, glassMid.g / 255f, glassMid.b / 255f),
                        Mathf.SmoothStep(0.12f, 0.78f, v));
                    if (v > 0.70f)
                    {
                        c = Color.Lerp(c,
                            new Color(glassTop.r / 255f, glassTop.g / 255f, glassTop.b / 255f),
                            Mathf.SmoothStep(0.70f, 0.96f, v));
                    }

                    // Cute softly glowing rounded pill LED eyes behind the glossy curved glass!
                    float exL = (u - 0.355f) / 0.068f;
                    float exR = (u - 0.645f) / 0.068f;
                    float ey  = (v - 0.49f) / 0.145f;
                    float dEye = Mathf.Min(Mathf.Sqrt(exL * exL + ey * ey), Mathf.Sqrt(exR * exR + ey * ey));

                    if (dEye < 1.38f)
                    {
                        Color ec = dEye < 0.56f
                            ? new Color(eyeCore.r / 255f, eyeCore.g / 255f, eyeCore.b / 255f)
                            : (dEye < 0.90f
                                ? new Color(eyeMid.r / 255f, eyeMid.g / 255f, eyeMid.b / 255f)
                                : new Color(eyeHalo.r / 255f, eyeHalo.g / 255f, eyeHalo.b / 255f));
                        float alpha = dEye < 0.90f ? 0.96f : Mathf.InverseLerp(1.38f, 0.90f, dEye) * 0.55f;
                        c = Color.Lerp(c, ec, alpha);
                    }

                    // Crisp glass specular reflection streaks
                    float diag = (u * 0.85f + v * 0.55f);
                    bool mainStreak = diag > 0.78f && diag < 0.855f && v > 0.24f && v < 0.93f;
                    bool thinStreak = diag > 0.885f && diag < 0.915f && v > 0.30f && v < 0.91f;
                    bool topHorizon = v > 0.83f && v < 0.91f && u > 0.12f && u < 0.88f;
                    if (mainStreak)
                        c = Color.Lerp(c, new Color(glareBright.r / 255f, glareBright.g / 255f, glareBright.b / 255f), 0.74f);
                    else if (thinStreak)
                        c = Color.Lerp(c, new Color(glareSoft.r / 255f, glareSoft.g / 255f, glareSoft.b / 255f), 0.55f);
                    else if (topHorizon)
                        c = Color.Lerp(c, new Color(glareSoft.r / 255f, glareSoft.g / 255f, glareSoft.b / 255f), 0.30f);

                    px[y * S + x] = (Color32)c;
                }
            }

            tex.SetPixels32(px);
            tex.Apply(true, false);
            return tex;
        }

        private static Color32 C(byte r, byte g, byte b) => new Color32(r, g, b, 255);

        // =========================================================================
        // ART PREFAB & ASSET HELPERS
        // =========================================================================

        private static void BuildArtPrefab(
            Transform sourceArmature, Mesh bodyMesh, Mesh helmetMesh,
            Material bodyMat, Material helmetMat, Material visorGlassMat)
        {
            var root = new GameObject("RobotPlayer");
            var armCopy = UnityEngine.Object.Instantiate(sourceArmature.gameObject, root.transform);
            armCopy.name = "CharacterArmature";
            armCopy.transform.localPosition = Vector3.zero;
            armCopy.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
            armCopy.transform.localScale = new Vector3(100f, 100f, 100f);

            Transform oldHead = FindChild(armCopy.transform, "Head");
            Transform oldHelmet = FindChild(armCopy.transform, "PilotHemet");
            if (oldHelmet != null) UnityEngine.Object.DestroyImmediate(oldHelmet.gameObject);
            Transform oldGlove = FindChild(armCopy.transform, "BLUEglove (2)");
            if (oldGlove != null) UnityEngine.Object.DestroyImmediate(oldGlove.gameObject);
            Transform oldModG = FindChild(armCopy.transform, "ModularGauntlet");
            if (oldModG != null) UnityEngine.Object.DestroyImmediate(oldModG.gameObject);

            var bodyGo = new GameObject("Body");
            bodyGo.transform.SetParent(root.transform, false);
            var smr = bodyGo.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = bodyMesh;
            smr.sharedMaterial = bodyMat;
            Transform[] bones = new Transform[CoreBoneNames.Length];
            for (int i = 0; i < CoreBoneNames.Length; i++)
                bones[i] = FindChild(armCopy.transform, CoreBoneNames[i]);
            smr.bones = bones;
            smr.rootBone = bones[0];
            smr.updateWhenOffscreen = true;

            var helmGo = new GameObject("Helmet");
            helmGo.transform.SetParent(oldHead, false);
            helmGo.transform.localPosition = HelmetLocalPos;
            helmGo.transform.localRotation = Quaternion.Euler(HelmetLocalEuler);
            helmGo.transform.localScale = HelmetLocalScale;
            helmGo.AddComponent<MeshFilter>().sharedMesh = helmetMesh;
            var helmRend = helmGo.AddComponent<MeshRenderer>();
            helmRend.sharedMaterials = new[] { helmetMat, visorGlassMat };

            Transform lowerArmR = FindChild(armCopy.transform, "LowerArm.R");
            var gauntletPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Art/ModularGauntlet/ModularGauntlet.prefab");
            var gInst = (GameObject)PrefabUtility.InstantiatePrefab(gauntletPrefab, lowerArmR);
            gInst.name = "ModularGauntlet";
            gInst.transform.localPosition = GauntletLocalPos;
            gInst.transform.localRotation = Quaternion.Euler(GauntletLocalEuler);
            gInst.transform.localScale = GauntletLocalScale;

            PrefabUtility.SaveAsPrefabAsset(root, ArtPrefabPath);
            UnityEngine.Object.DestroyImmediate(root);
        }

        private static void WriteTexture(string assetPath, Texture2D tex)
        {
            File.WriteAllBytes(assetPath, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
        }

        private static void ConfigureTextureImporter(string assetPath)
        {
            var imp = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (imp == null) return;
            imp.textureType = TextureImporterType.Default;
            imp.sRGBTexture = true;
            imp.filterMode = FilterMode.Bilinear;
            imp.wrapMode = TextureWrapMode.Clamp;
            imp.mipmapEnabled = true;
            imp.textureCompression = TextureImporterCompression.Uncompressed;
            imp.SaveAndReimport();
        }

        private static Material CreateOrUpdateArmorMaterial(string matPath, string texPath, string matName)
        {
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
            var existing = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            var refMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Materials/a_N000Op0_10.mat");
            Shader shader = refMat != null ? refMat.shader : Shader.Find("Universal Render Pipeline/Lit");

            if (existing == null)
            {
                existing = new Material(shader) { name = matName };
                AssetDatabase.CreateAsset(existing, matPath);
            }
            else
            {
                existing.shader = shader;
            }

            existing.SetTexture("_BaseMap", tex);
            existing.SetTexture("_MainTex", tex);
            existing.SetColor("_BaseColor", Color.white);
            existing.SetColor("_Color", Color.white);
            existing.SetFloat("_Metallic", 0.0f);
            existing.SetFloat("_Smoothness", 0.5f);
            EditorUtility.SetDirty(existing);
            return existing;
        }

        private static Material CreateOrUpdateGlassVisorMaterial(string matPath, string texPath)
        {
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
            var existing = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            var refMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Materials/a_N000Op0_10.mat");
            Shader shader = refMat != null ? refMat.shader : Shader.Find("Universal Render Pipeline/Lit");

            if (existing == null)
            {
                existing = new Material(shader) { name = "RobotVisorGlass" };
                AssetDatabase.CreateAsset(existing, matPath);
            }
            else
            {
                existing.shader = shader;
            }

            existing.SetTexture("_BaseMap", tex);
            existing.SetTexture("_MainTex", tex);
            existing.SetColor("_BaseColor", Color.white);
            existing.SetColor("_Color", Color.white);
            existing.SetFloat("_Metallic", 0.28f);
            existing.SetFloat("_Smoothness", 0.96f);
            existing.SetFloat("_SpecularHighlights", 1f);
            existing.SetFloat("_EnvironmentReflections", 1f);
            existing.EnableKeyword("_EMISSION");
            existing.SetTexture("_EmissionMap", tex);
            existing.SetColor("_EmissionColor", new Color(0.28f, 0.35f, 0.44f, 1f));
            EditorUtility.SetDirty(existing);
            return existing;
        }

        private static void SaveOrReplaceMeshAsset(Mesh source, string assetPath)
        {
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);
            if (existing != null)
            {
                existing.Clear();
                existing.name = source.name;
                existing.SetVertices(source.vertices);
                existing.SetNormals(source.normals);
                existing.SetUVs(0, source.uv);
                existing.subMeshCount = source.subMeshCount;
                for (int s = 0; s < source.subMeshCount; s++)
                    existing.SetTriangles(source.GetTriangles(s), s);
                if (source.bindposes != null && source.bindposes.Length > 0)
                {
                    existing.boneWeights = source.boneWeights;
                    existing.bindposes = source.bindposes;
                }
                existing.RecalculateBounds();
                EditorUtility.SetDirty(existing);
                UnityEngine.Object.DestroyImmediate(source);
            }
            else
            {
                AssetDatabase.CreateAsset(source, assetPath);
            }
        }

        private static Transform FindChild(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }

        // =========================================================================
        // FINAL VERIFICATION SHOWCASE (Directly from wired Player.prefab + Palettes!)
        // =========================================================================

        private static string GetPreviewOutputDir() =>
            Path.Combine(Path.GetFullPath(Path.Combine(Application.dataPath, "..")), "Temp", "RobotPlayerPreviews");

        [MenuItem("GAUNTLET/Art/Render Robot Player Verification Previews")]
        public static void RenderFinalVerification()
        {
            string outDir = GetPreviewOutputDir();
            Directory.CreateDirectory(outDir);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var keyGo = new GameObject("KeyLight");
            var key = keyGo.AddComponent<Light>();
            key.type = LightType.Directional;
            key.intensity = 1.7f;
            key.color = new Color(1f, 0.98f, 0.95f);
            keyGo.transform.rotation = Quaternion.Euler(30f, -35f, 0f);

            var fillGo = new GameObject("FillLight");
            var fill = fillGo.AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.intensity = 0.72f;
            fill.color = new Color(0.68f, 0.84f, 1f);
            fillGo.transform.rotation = Quaternion.Euler(18f, 145f, 0f);

            var rimGo = new GameObject("RimLight");
            var rim = rimGo.AddComponent<Light>();
            rim.type = LightType.Directional;
            rim.intensity = 0.5f;
            rim.color = new Color(0.8f, 0.92f, 1f);
            rimGo.transform.rotation = Quaternion.Euler(45f, 180f, 0f);

            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.30f, 0.34f, 0.42f);

            // Instantiate the ACTUAL Player.prefab to verify live game wiring!
            var playerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(playerPrefab);
            inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            foreach (var c in inst.GetComponentsInChildren<Camera>(true)) c.enabled = false;
            var hurtBox = inst.transform.Find("PlayerRotation/HurtBox");
            if (hurtBox != null) hurtBox.gameObject.SetActive(false);

            Transform charRoot = inst.transform.Find("PlayerRotation/character");
            foreach (var smr in charRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                smr.forceMatrixRecalculationPerRender = true;

            AnimationClip idleClip = null, runClip = null;
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath("Assets/Art/Models/character.fbx"))
            {
                if (o is AnimationClip c && !c.name.StartsWith("__preview__"))
                {
                    if (c.name.EndsWith("|Idle")) idleClip = c;
                    if (c.name.EndsWith("|Run")) runClip = c;
                }
            }
            var chargeClip = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/Art/Animations/Charge.anim");
            var lungeClip = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/Art/Animations/Lunge.anim");

            // 1. Wired Player.prefab full turnaround (world space: feet ~ -0.88, head ~ +0.85 -> center ~ 0.0)
            if (idleClip != null) idleClip.SampleAnimation(charRoot.gameObject, 0f);
            RenderAngles(Path.Combine(outDir, "final_player_turnaround.png"),
                new Vector3(0.03f, 0.02f, 0f), 3.65f, new float[] { 0f, 36f, 90f, 146f, 180f });

            // 2. Wired Player.prefab close-up (glass visor + chest + floating glove gap)
            RenderAngles(Path.Combine(outDir, "final_player_closeup.png"),
                new Vector3(0.18f, 0.32f, 0.05f), 1.85f, new float[] { 0f, 34f, 68f, 142f });

            // 3. Wired Player.prefab action poses (Idle, Run, Charge, Lunge)
            RenderPoseStrip(charRoot.gameObject, Path.Combine(outDir, "final_player_poses.png"),
                new[] { (idleClip, 0f, 32f), (runClip, 0.20f, 38f), (chargeClip, 0.15f, 40f), (lungeClip, 0.10f, 46f) });

            // 4. Palette verification (Blue, Red, + PlayerColorizer Green & Purple!)
            var bodyMatBlue = AssetDatabase.LoadAssetAtPath<Material>(BodyMatBluePath);
            var helmMatBlue = AssetDatabase.LoadAssetAtPath<Material>(HelmetMatBluePath);
            var gauntMatBlue = AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Materials/a_N000Op0_10.mat");
            var bodyMatRed = AssetDatabase.LoadAssetAtPath<Material>(BodyMatRedPath);
            var helmMatRed = AssetDatabase.LoadAssetAtPath<Material>(HelmetMatRedPath);
            var gauntMatRed = AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Materials/GauntletRed.mat");

            Color greenCol, purpleCol;
            ColorUtility.TryParseHtmlString("#2FBF4A", out greenCol);
            ColorUtility.TryParseHtmlString("#8E44D9", out purpleCol);

            var palettes = new (Material body, Material helm, Material gaunt)[]
            {
                (bodyMatBlue, helmMatBlue, gauntMatBlue),
                (bodyMatRed, helmMatRed, gauntMatRed),
                (PlayerColorizer.Recolor(bodyMatRed, greenCol), PlayerColorizer.Recolor(helmMatRed, greenCol), PlayerColorizer.Recolor(gauntMatRed, greenCol)),
                (PlayerColorizer.Recolor(bodyMatRed, purpleCol), PlayerColorizer.Recolor(helmMatRed, purpleCol), PlayerColorizer.Recolor(gauntMatRed, purpleCol)),
            };

            if (idleClip != null) idleClip.SampleAnimation(charRoot.gameObject, 0f);
            RenderPaletteStrip(charRoot, Path.Combine(outDir, "final_player_palettes.png"), palettes);

            PlayerColorizer.Clear();
            UnityEngine.Object.DestroyImmediate(inst);
            Debug.Log("[RobotPlayerBuilder] Final verification renders written.");
        }

        private static void RenderAngles(string outPath, Vector3 lookAt, float dist, float[] angles)
        {
            int w = 512, h = 512;
            var camGo = new GameObject("PreviewCam");
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.10f, 0.12f, 0.17f, 1f);
            cam.fieldOfView = 35f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 60f;
            cam.cullingMask = ~0;

            var sheet = new Texture2D(w * angles.Length, h, TextureFormat.RGB24, false);
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
            var tile = new Texture2D(w, h, TextureFormat.RGB24, false);
            cam.targetTexture = rt;

            for (int i = 0; i < angles.Length; i++)
            {
                float rad = angles[i] * Mathf.Deg2Rad;
                Vector3 dir = new Vector3(Mathf.Sin(rad), 0.14f, Mathf.Cos(rad)).normalized;
                cam.transform.position = lookAt + dir * dist;
                cam.transform.LookAt(lookAt, Vector3.up);
                cam.Render();
                RenderTexture.active = rt;
                tile.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                tile.Apply();
                sheet.SetPixels(i * w, 0, w, h, tile.GetPixels());
            }
            sheet.Apply();
            File.WriteAllBytes(outPath, sheet.EncodeToPNG());

            cam.targetTexture = null;
            RenderTexture.active = null;
            UnityEngine.Object.DestroyImmediate(tile);
            UnityEngine.Object.DestroyImmediate(sheet);
            rt.Release();
            UnityEngine.Object.DestroyImmediate(rt);
            UnityEngine.Object.DestroyImmediate(camGo);
        }

        private static void RenderPoseStrip(GameObject target, string outPath, (AnimationClip clip, float t, float angle)[] poses)
        {
            int w = 512, h = 512;
            var camGo = new GameObject("PreviewCam");
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.10f, 0.12f, 0.17f, 1f);
            cam.fieldOfView = 36f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 60f;
            cam.cullingMask = ~0;

            var sheet = new Texture2D(w * poses.Length, h, TextureFormat.RGB24, false);
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
            var tile = new Texture2D(w, h, TextureFormat.RGB24, false);
            cam.targetTexture = rt;

            Vector3 lookAt = new Vector3(0.05f, 0.00f, 0f);
            float dist = 3.75f;

            for (int i = 0; i < poses.Length; i++)
            {
                if (poses[i].clip != null) poses[i].clip.SampleAnimation(target, poses[i].t);
                float rad = poses[i].angle * Mathf.Deg2Rad;
                Vector3 dir = new Vector3(Mathf.Sin(rad), 0.15f, Mathf.Cos(rad)).normalized;
                cam.transform.position = lookAt + dir * dist;
                cam.transform.LookAt(lookAt, Vector3.up);
                cam.Render();
                RenderTexture.active = rt;
                tile.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                tile.Apply();
                sheet.SetPixels(i * w, 0, w, h, tile.GetPixels());
            }
            sheet.Apply();
            File.WriteAllBytes(outPath, sheet.EncodeToPNG());

            cam.targetTexture = null;
            RenderTexture.active = null;
            UnityEngine.Object.DestroyImmediate(tile);
            UnityEngine.Object.DestroyImmediate(sheet);
            rt.Release();
            UnityEngine.Object.DestroyImmediate(rt);
            UnityEngine.Object.DestroyImmediate(camGo);
        }

        private static void RenderPaletteStrip(Transform charRoot, string outPath, (Material body, Material helm, Material gaunt)[] palettes)
        {
            int w = 512, h = 512;
            var camGo = new GameObject("PreviewCam");
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.10f, 0.12f, 0.17f, 1f);
            cam.fieldOfView = 35f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 60f;
            cam.cullingMask = ~0;

            var sheet = new Texture2D(w * palettes.Length, h, TextureFormat.RGB24, false);
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
            var tile = new Texture2D(w, h, TextureFormat.RGB24, false);
            cam.targetTexture = rt;

            Vector3 lookAt = new Vector3(0.03f, 0.02f, 0f);
            float rad = 32f * Mathf.Deg2Rad;
            Vector3 dir = new Vector3(Mathf.Sin(rad), 0.14f, Mathf.Cos(rad)).normalized;
            cam.transform.position = lookAt + dir * 3.65f;
            cam.transform.LookAt(lookAt, Vector3.up);

            for (int i = 0; i < palettes.Length; i++)
            {
                foreach (var r in charRoot.GetComponentsInChildren<Renderer>(true))
                {
                    if (r.name == "Panda" || r.name == "Body")
                        r.sharedMaterial = palettes[i].body;
                    else if (r.name == "PilotHemet" || r.name == "Helmet")
                    {
                        var mats = r.sharedMaterials;
                        if (mats.Length > 0) mats[0] = palettes[i].helm;
                        r.sharedMaterials = mats;
                    }
                    else if (r.name == "Fist" || r.name == "Holder" || r.name == "RocketPod")
                        r.sharedMaterial = palettes[i].gaunt;
                }
                cam.Render();
                RenderTexture.active = rt;
                tile.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                tile.Apply();
                sheet.SetPixels(i * w, 0, w, h, tile.GetPixels());
            }
            sheet.Apply();
            File.WriteAllBytes(outPath, sheet.EncodeToPNG());

            cam.targetTexture = null;
            RenderTexture.active = null;
            UnityEngine.Object.DestroyImmediate(tile);
            UnityEngine.Object.DestroyImmediate(sheet);
            rt.Release();
            UnityEngine.Object.DestroyImmediate(rt);
            UnityEngine.Object.DestroyImmediate(camGo);
        }

        // =========================================================================
        // MULTI-SUBMESH FACETED & SMOOTH-CURVED GEOMETRY BUILDER
        // =========================================================================

        private class FacetedMeshBuilder
        {
            private readonly List<Vector3> _verts = new List<Vector3>();
            private readonly List<Vector3> _norms = new List<Vector3>();
            private readonly List<Vector2> _uvs = new List<Vector2>();
            private readonly List<BoneWeight> _weights = new List<BoneWeight>();
            private readonly List<int>[] _subTris;

            public FacetedMeshBuilder(int subMeshCount)
            {
                _subTris = new List<int>[subMeshCount];
                for (int i = 0; i < subMeshCount; i++)
                    _subTris[i] = new List<int>();
            }

            public void AddQuad(Vector3 botLeft, Vector3 topLeft, Vector3 topRight, Vector3 botRight, UvRect uv, int boneIndex, int subMesh)
            {
                Vector3 n = Vector3.Cross(topLeft - botLeft, topRight - botLeft);
                if (n.sqrMagnitude < 1e-10f) return;
                n.Normalize();

                int baseIdx = _verts.Count;
                _verts.Add(botLeft); _verts.Add(topLeft); _verts.Add(topRight); _verts.Add(botRight);
                _norms.Add(n); _norms.Add(n); _norms.Add(n); _norms.Add(n);
                _uvs.Add(new Vector2(uv.u0, uv.v0));
                _uvs.Add(new Vector2(uv.u0, uv.v1));
                _uvs.Add(new Vector2(uv.u1, uv.v1));
                _uvs.Add(new Vector2(uv.u1, uv.v0));

                var bw = new BoneWeight { boneIndex0 = boneIndex, weight0 = 1f };
                _weights.Add(bw); _weights.Add(bw); _weights.Add(bw); _weights.Add(bw);

                var tris = _subTris[subMesh];
                tris.Add(baseIdx + 0); tris.Add(baseIdx + 1); tris.Add(baseIdx + 2);
                tris.Add(baseIdx + 0); tris.Add(baseIdx + 2); tris.Add(baseIdx + 3);
            }

            public void AddTri(Vector3 a, Vector3 b, Vector3 c, Vector2 ua, Vector2 ub, Vector2 uc, int boneIndex, int subMesh)
            {
                Vector3 n = Vector3.Cross(b - a, c - a);
                if (n.sqrMagnitude < 1e-10f) return;
                n.Normalize();

                int baseIdx = _verts.Count;
                _verts.Add(a); _verts.Add(b); _verts.Add(c);
                _norms.Add(n); _norms.Add(n); _norms.Add(n);
                _uvs.Add(ua); _uvs.Add(ub); _uvs.Add(uc);

                var bw = new BoneWeight { boneIndex0 = boneIndex, weight0 = 1f };
                _weights.Add(bw); _weights.Add(bw); _weights.Add(bw);

                var tris = _subTris[subMesh];
                tris.Add(baseIdx + 0); tris.Add(baseIdx + 1); tris.Add(baseIdx + 2);
            }

            public void AddTaperedBevelBox(
                Matrix4x4 xform, int boneIndex, int subMesh,
                Vector3 center, Vector3 bottomHalf, Vector3 topHalf, float bevel,
                UvRect uvSide, UvRect uvBevel, UvRect uvTop, UvRect uvFront, UvRect uvBack)
            {
                float hy = (bottomHalf.y + topHalf.y) * 0.5f;
                float b = Mathf.Min(bevel, Mathf.Min(hy * 0.45f, Mathf.Min(
                    Mathf.Min(bottomHalf.x, bottomHalf.z) * 0.45f,
                    Mathf.Min(topHalf.x, topHalf.z) * 0.45f)));

                float[] ys = { -hy, -hy + b, hy - b, hy };
                float[] sx = { bottomHalf.x - b, bottomHalf.x, topHalf.x, topHalf.x - b };
                float[] sz = { bottomHalf.z - b, bottomHalf.z, topHalf.z, topHalf.z - b };
                float[] cb = { b * 0.72f, b, b, b * 0.72f };

                Vector3[][] rings = new Vector3[4][];
                for (int r = 0; r < 4; r++)
                {
                    float x = sx[r], z = sz[r], c = Mathf.Min(cb[r], Mathf.Min(x, z) * 0.46f);
                    float y = ys[r];
                    Vector3[] pts =
                    {
                        new Vector3( x - c, y,  z),      // 0 front-left (+X, +Z)
                        new Vector3(-x + c, y,  z),      // 1 front-right (-X, +Z)
                        new Vector3(-x,     y,  z - c),  // 2
                        new Vector3(-x,     y, -z + c),  // 3
                        new Vector3(-x + c, y, -z),      // 4 back-left (-X, -Z)
                        new Vector3( x - c, y, -z),      // 5 back-right (+X, -Z)
                        new Vector3( x,     y, -z + c),  // 6
                        new Vector3( x,     y,  z - c),  // 7
                    };
                    rings[r] = new Vector3[8];
                    for (int k = 0; k < 8; k++)
                        rings[r][k] = xform.MultiplyPoint3x4(center + pts[k]);
                }

                for (int r = 0; r < 3; r++)
                {
                    for (int k = 0; k < 8; k++)
                    {
                        int kn = (k + 1) % 8;
                        UvRect uv;
                        if (r != 1 || (k & 1) == 1)
                            uv = uvBevel; // Clean borderless painted bevel facets matching ModularGauntlet!
                        else if (k == 0)
                            uv = uvFront;
                        else if (k == 4)
                            uv = uvBack;
                        else
                            uv = uvSide;
                        AddQuad(rings[r][k], rings[r + 1][k], rings[r + 1][kn], rings[r][kn], uv, boneIndex, subMesh);
                    }
                }

                Vector3 topCenter = xform.MultiplyPoint3x4(center + new Vector3(0f, hy, 0f));
                Vector2 uvTopC = new Vector2((uvTop.u0 + uvTop.u1) * 0.5f, (uvTop.v0 + uvTop.v1) * 0.5f);
                for (int k = 0; k < 8; k++)
                {
                    int kn = (k + 1) % 8;
                    float a0 = k * Mathf.PI * 0.25f;
                    float a1 = kn * Mathf.PI * 0.25f;
                    Vector2 u0 = new Vector2(Mathf.Lerp(uvTop.u0, uvTop.u1, 0.5f + 0.45f * Mathf.Cos(a0)), Mathf.Lerp(uvTop.v0, uvTop.v1, 0.5f + 0.45f * Mathf.Sin(a0)));
                    Vector2 u1 = new Vector2(Mathf.Lerp(uvTop.u0, uvTop.u1, 0.5f + 0.45f * Mathf.Cos(a1)), Mathf.Lerp(uvTop.v0, uvTop.v1, 0.5f + 0.45f * Mathf.Sin(a1)));
                    AddTri(topCenter, rings[3][kn], rings[3][k], uvTopC, u1, u0, boneIndex, subMesh);
                }

                Vector3 botCenter = xform.MultiplyPoint3x4(center + new Vector3(0f, -hy, 0f));
                for (int k = 0; k < 8; k++)
                {
                    int kn = (k + 1) % 8;
                    float a0 = k * Mathf.PI * 0.25f;
                    float a1 = kn * Mathf.PI * 0.25f;
                    Vector2 u0 = new Vector2(Mathf.Lerp(uvTop.u0, uvTop.u1, 0.5f + 0.45f * Mathf.Cos(a0)), Mathf.Lerp(uvTop.v0, uvTop.v1, 0.5f + 0.45f * Mathf.Sin(a0)));
                    Vector2 u1 = new Vector2(Mathf.Lerp(uvTop.u0, uvTop.u1, 0.5f + 0.45f * Mathf.Cos(a1)), Mathf.Lerp(uvTop.v0, uvTop.v1, 0.5f + 0.45f * Mathf.Sin(a1)));
                    AddTri(botCenter, rings[0][k], rings[0][kn], uvTopC, u0, u1, boneIndex, subMesh);
                }
            }

            public void AddOctCylinder(
                Matrix4x4 xform, int boneIndex, int subMesh,
                Vector3 p0, Vector3 p1, float r0, float r1,
                UvRect uvSide, UvRect uvCap)
            {
                const int N = 8;
                Vector3 axis = p1 - p0;
                if (axis.sqrMagnitude < 1e-8f) return;
                Vector3 dir = axis.normalized;
                Vector3 refUp = Mathf.Abs(Vector3.Dot(dir, Vector3.up)) > 0.92f ? Vector3.forward : Vector3.up;
                Vector3 u = Vector3.Cross(refUp, dir).normalized;
                Vector3 v = Vector3.Cross(dir, u).normalized;

                Vector3[] ring0 = new Vector3[N];
                Vector3[] ring1 = new Vector3[N];
                for (int i = 0; i < N; i++)
                {
                    float ang = -(i + 0.5f) * Mathf.PI * 2f / N;
                    Vector3 radial = Mathf.Cos(ang) * u + Mathf.Sin(ang) * v;
                    ring0[i] = xform.MultiplyPoint3x4(p0 + radial * r0);
                    ring1[i] = xform.MultiplyPoint3x4(p1 + radial * r1);
                }

                for (int i = 0; i < N; i++)
                {
                    int inx = (i + 1) % N;
                    AddQuad(ring0[i], ring1[i], ring1[inx], ring0[inx], uvSide, boneIndex, subMesh);
                }

                Vector3 c0 = xform.MultiplyPoint3x4(p0);
                Vector3 c1 = xform.MultiplyPoint3x4(p1);
                Vector2 capC = new Vector2((uvCap.u0 + uvCap.u1) * 0.5f, (uvCap.v0 + uvCap.v1) * 0.5f);
                for (int i = 0; i < N; i++)
                {
                    int inx = (i + 1) % N;
                    float a0 = (i + 0.5f) * Mathf.PI * 2f / N;
                    float a1 = (inx + 0.5f) * Mathf.PI * 2f / N;
                    Vector2 uv0 = new Vector2(Mathf.Lerp(uvCap.u0, uvCap.u1, 0.5f + 0.48f * Mathf.Cos(a0)), Mathf.Lerp(uvCap.v0, uvCap.v1, 0.5f + 0.48f * Mathf.Sin(a0)));
                    Vector2 uv1 = new Vector2(Mathf.Lerp(uvCap.u0, uvCap.u1, 0.5f + 0.48f * Mathf.Cos(a1)), Mathf.Lerp(uvCap.v0, uvCap.v1, 0.5f + 0.48f * Mathf.Sin(a1)));
                    AddTri(c1, ring1[inx], ring1[i], capC, uv1, uv0, boneIndex, subMesh);
                    AddTri(c0, ring0[i], ring0[inx], capC, uv0, uv1, boneIndex, subMesh);
                }
            }

            public void AddCurvedGlassVisor(
                int subMesh, int boneIndex,
                Vector3 center, float radiusX, float radiusY, float radiusZ,
                float horizArcDeg, float vertMinDeg, float vertMaxDeg,
                int segH, int segV)
            {
                int baseIdx = _verts.Count;
                int cols = segH + 1;
                int rows = segV + 1;
                var bw = new BoneWeight { boneIndex0 = boneIndex, weight0 = 1f };

                for (int j = 0; j < rows; j++)
                {
                    float tv = j / (float)segV;
                    float phi = Mathf.Lerp(vertMinDeg, vertMaxDeg, tv) * Mathf.Deg2Rad;
                    float cosPhi = Mathf.Cos(phi);
                    float sinPhi = Mathf.Sin(phi);

                    for (int i = 0; i < cols; i++)
                    {
                        float tu = i / (float)segH;
                        float theta = Mathf.Lerp(horizArcDeg * 0.5f, -horizArcDeg * 0.5f, tu) * Mathf.Deg2Rad;
                        float sinTh = Mathf.Sin(theta);
                        float cosTh = Mathf.Cos(theta);

                        Vector3 p = new Vector3(
                            center.x + radiusX * cosPhi * sinTh,
                            center.y + radiusY * sinPhi,
                            center.z + radiusZ * cosPhi * cosTh);

                        Vector3 n = new Vector3(
                            (cosPhi * sinTh) / radiusX,
                            sinPhi / radiusY,
                            (cosPhi * cosTh) / radiusZ).normalized;

                        _verts.Add(p);
                        _norms.Add(n);
                        _uvs.Add(new Vector2(tu, tv));
                        _weights.Add(bw);
                    }
                }

                var tris = _subTris[subMesh];
                for (int j = 0; j < segV; j++)
                {
                    for (int i = 0; i < segH; i++)
                    {
                        int bl = baseIdx + j * cols + i;
                        int tl = baseIdx + (j + 1) * cols + i;
                        int tr = baseIdx + (j + 1) * cols + (i + 1);
                        int br = baseIdx + j * cols + (i + 1);
                        tris.Add(bl); tris.Add(tl); tris.Add(tr);
                        tris.Add(bl); tris.Add(tr); tris.Add(br);
                    }
                }
            }

            public Mesh ToMesh(string name, Matrix4x4[] bindposes)
            {
                var mesh = new Mesh { name = name };
                mesh.SetVertices(_verts);
                mesh.SetNormals(_norms);
                mesh.SetUVs(0, _uvs);
                mesh.subMeshCount = _subTris.Length;
                for (int s = 0; s < _subTris.Length; s++)
                    mesh.SetTriangles(_subTris[s], s);
                if (bindposes != null)
                {
                    mesh.boneWeights = _weights.ToArray();
                    mesh.bindposes = bindposes;
                }
                mesh.RecalculateBounds();
                return mesh;
            }
        }
    }
}
