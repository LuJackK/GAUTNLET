using System.Collections.Generic;
using System.IO;
using Fragsurf.Movement;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.ProBuilder;
using UnityEngine.SceneManagement;

// Blockout pieces on the movement grid, and the gym scene built from them.
// One cell is 0.8128 m (32 Deadlock units): the mantle types are 1, 2, 3 and 4 cells high.
// Pieces are ProBuilder meshes at real size (scale 1) with the pivot on their lowest corner,
// so they snap to the grid and stay editable with the ProBuilder tools.
public static class BlockoutKit {
    public const float Cell = 0.8128f;
    private const string Folder = "Assets/Art/Blockout";
    private const string GymScene = "Assets/Scenes/Dev/BlockoutGym.unity";

    private enum Tint { Floor, Wall, Ledge, Ramp, Blocked, Bounce }
    private static readonly Color[] Tints = {
        new Color(0.55f, 0.55f, 0.55f), new Color(0.85f, 0.85f, 0.8f), new Color(0.45f, 0.65f, 0.9f),
        new Color(0.95f, 0.65f, 0.3f), new Color(0.9f, 0.35f, 0.3f), new Color(0.4f, 0.9f, 0.45f),
    };

    // ---- Menu: pieces -------------------------------------------------------------------

    [MenuItem("GAUNTLET/Blockout/Add Block (1 x 1 x 1 cell)")]
    private static void AddBlock() => Place(Block("Block", Vector3.zero, Vector3.one, Tint.Ledge, null));

    [MenuItem("GAUNTLET/Blockout/Add Floor (8 x 8 cells)")]
    private static void AddFloor() => Place(Block("Floor", new Vector3(0f, -0.5f, 0f), new Vector3(8f, 0.5f, 8f), Tint.Floor, null));

    [MenuItem("GAUNTLET/Blockout/Add Wall (4 long, 4 high, half a cell thick)")]
    private static void AddWall() => Place(Block("Wall", Vector3.zero, new Vector3(4f, 4f, 0.5f), Tint.Wall, null));

    [MenuItem("GAUNTLET/Blockout/Add Ramp 14 deg (rise 1, run 4)")]
    private static void AddRampShallow() => Place(Ramp("Ramp 14", Vector3.zero, 4f, 1f, 4f, Tint.Ramp, null));

    [MenuItem("GAUNTLET/Blockout/Add Ramp 27 deg (rise 2, run 4)")]
    private static void AddRampMedium() => Place(Ramp("Ramp 27", Vector3.zero, 4f, 2f, 4f, Tint.Ramp, null));

    [MenuItem("GAUNTLET/Blockout/Add Ramp 45 deg (rise 2, run 2)")]
    private static void AddRampSteep() => Place(Ramp("Ramp 45", Vector3.zero, 4f, 2f, 2f, Tint.Ramp, null));

    [MenuItem("GAUNTLET/Blockout/Add Bounce Pad (4 x 4 cells, quarter cell high)")]
    private static void AddBouncePad() => Place(Bouncy(Block("Bounce pad", Vector3.zero, new Vector3(4f, 0.25f, 4f), Tint.Bounce, null), 14f, 0.8f));

    [MenuItem("GAUNTLET/Blockout/Make Selection Bouncy")]
    private static void MakeBouncy() {
        foreach (GameObject go in Selection.gameObjects) {
            if (go.GetComponent<Collider>() == null || go.GetComponent<BounceSurface>() != null) continue;
            Undo.AddComponent<BounceSurface>(go);
            if (go.TryGetComponent(out MeshRenderer renderer)) {
                Undo.RecordObject(renderer, "Make bouncy");
                renderer.sharedMaterial = Material(Tint.Bounce);
            }
        }
    }

    [MenuItem("GAUNTLET/Blockout/Use Blockout Grid Snapping")]
    private static void UseGrid() {
        EditorSnapSettings.gridSize = Vector3.one * (Cell * 0.5f);
        EditorSnapSettings.gridSnapEnabled = true;
        Debug.Log($"Grid snapping on at {Cell * 0.5f} m (half a cell). Use the Move tool in Global mode.");
    }

    // Drops a new piece at the scene view's pivot, snapped to the half-cell grid.
    private static void Place(GameObject piece) {
        Vector3 at = SceneView.lastActiveSceneView != null ? SceneView.lastActiveSceneView.pivot : Vector3.zero;
        float step = Cell * 0.5f;
        piece.transform.position += new Vector3(Mathf.Round(at.x / step), Mathf.Round(at.y / step), Mathf.Round(at.z / step)) * step;
        Undo.RegisterCreatedObjectUndo(piece, "Add blockout piece");
        Selection.activeGameObject = piece;
        EditorSceneManager.MarkSceneDirty(piece.scene);
    }

    // ---- Pieces (all arguments in cells) ------------------------------------------------

    private static GameObject Block(string name, Vector3 min, Vector3 size, Tint tint, Transform parent) {
        Vector3 s = size * Cell;
        Vector3 a = Vector3.zero, b = new Vector3(s.x, 0f, 0f), c = new Vector3(s.x, 0f, s.z), d = new Vector3(0f, 0f, s.z);
        Vector3 up = Vector3.up * s.y;
        var verts = new List<Vector3>();
        var faces = new List<Face>();
        Poly(verts, faces, Vector3.down, a, b, c, d);
        Poly(verts, faces, Vector3.up, a + up, b + up, c + up, d + up);
        Poly(verts, faces, Vector3.back, a, b, b + up, a + up);
        Poly(verts, faces, Vector3.forward, d, c, c + up, d + up);
        Poly(verts, faces, Vector3.left, a, d, d + up, a + up);
        Poly(verts, faces, Vector3.right, b, c, c + up, b + up);
        return Finish(name, min, verts, faces, tint, parent);
    }

    // A wedge that rises toward +z. Rotate the object in 90 degree steps for other directions.
    private static GameObject Ramp(string name, Vector3 min, float width, float rise, float run, Tint tint, Transform parent) {
        float w = width * Cell, h = rise * Cell, l = run * Cell;
        Vector3 a0 = Vector3.zero, a1 = new Vector3(w, 0f, 0f), b0 = new Vector3(0f, 0f, l), b1 = new Vector3(w, 0f, l);
        Vector3 c0 = new Vector3(0f, h, l), c1 = new Vector3(w, h, l);
        var verts = new List<Vector3>();
        var faces = new List<Face>();
        Poly(verts, faces, Vector3.down, a0, a1, b1, b0);
        Poly(verts, faces, Vector3.forward, b0, b1, c1, c0);
        Poly(verts, faces, new Vector3(0f, l, -h), a0, a1, c1, c0);
        Poly(verts, faces, Vector3.left, a0, b0, c0);
        Poly(verts, faces, Vector3.right, a1, b1, c1);
        return Finish(name, min, verts, faces, tint, parent);
    }

    // Makes a piece a bounce surface. faceAngle 60: only faces near the piece's up axis bounce.
    private static GameObject Bouncy(GameObject piece, float minSpeed, float bounciness, float faceAngle = 60f) {
        BounceSurface surface = piece.AddComponent<BounceSurface>();
        surface.minSpeed = minSpeed;
        surface.bounciness = bounciness;
        surface.faceAngle = faceAngle;
        return piece;
    }

    // Adds one flat polygon with its own vertices (hard edges), wound to face along normal.
    private static void Poly(List<Vector3> verts, List<Face> faces, Vector3 normal, params Vector3[] points) {
        if (Vector3.Dot(Vector3.Cross(points[1] - points[0], points[2] - points[0]), normal) < 0f)
            System.Array.Reverse(points);
        int i = verts.Count;
        verts.AddRange(points);
        faces.Add(new Face(points.Length == 3 ? new[] { i, i + 1, i + 2 } : new[] { i, i + 1, i + 2, i, i + 2, i + 3 }));
    }

    private static GameObject Finish(string name, Vector3 min, List<Vector3> verts, List<Face> faces, Tint tint, Transform parent) {
        // World-space UVs: the grid texture lines up across pieces and shows real size.
        AutoUnwrapSettings uv = AutoUnwrapSettings.tile;
        uv.useWorldSpace = true;
        foreach (Face face in faces) { face.uv = uv; face.manualUV = false; }
        ProBuilderMesh mesh = ProBuilderMesh.Create(verts, faces);
        GameObject go = mesh.gameObject;
        go.name = name;
        go.layer = LayerMask.NameToLayer("Ground");
        go.transform.SetParent(parent, false);
        go.transform.position = min * Cell;
        go.GetComponent<MeshRenderer>().sharedMaterial = Material(tint);
        MeshCollider collider = go.AddComponent<MeshCollider>();
        mesh.ToMesh();
        mesh.Refresh();
        collider.sharedMesh = go.GetComponent<MeshFilter>().sharedMesh;
        return go;
    }

    // ---- Materials ----------------------------------------------------------------------

    private static Material Material(Tint tint) {
        string path = $"{Folder}/M_Blockout_{tint}.mat";
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material != null) return material;
        material = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = $"M_Blockout_{tint}" };
        material.SetTexture("_BaseMap", GridTexture());
        material.SetTextureScale("_BaseMap", Vector2.one / Cell);   // one tile per cell
        material.SetColor("_BaseColor", Tints[(int)tint]);
        material.SetFloat("_Smoothness", 0f);
        AssetDatabase.CreateAsset(material, path);
        return material;
    }

    // One tile is one cell: a dark border, a lighter cross at the half cell.
    private static Texture2D GridTexture() {
        string path = $"{Folder}/T_BlockoutGrid.png";
        Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        if (texture != null) return texture;
        Directory.CreateDirectory(Folder);
        const int size = 256;
        var image = new Texture2D(size, size, TextureFormat.RGB24, false);
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++) {
                bool border = x < 3 || y < 3 || x >= size - 3 || y >= size - 3;
                bool half = Mathf.Abs(x - size / 2) < 1 || Mathf.Abs(y - size / 2) < 1;
                float v = border ? 0.45f : half ? 0.8f : 1f;
                image.SetPixel(x, y, new Color(v, v, v));
            }
        File.WriteAllBytes(path, image.EncodeToPNG());
        Object.DestroyImmediate(image);
        AssetDatabase.ImportAsset(path);
        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.anisoLevel = 8;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    // ---- Gym scene ----------------------------------------------------------------------

    [MenuItem("GAUNTLET/Blockout/Rebuild Gym Scene (overwrites BlockoutGym)")]
    public static void BuildGym() {
        if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        var light = new GameObject("Directional Light").AddComponent<Light>();
        light.type = LightType.Directional;
        light.shadows = LightShadows.Soft;
        light.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

        Transform root = new GameObject("Blockout").transform;
        Block("Floor", new Vector3(-48f, -1f, -8f), new Vector3(96f, 1f, 80f), Tint.Floor, root);

        // Mantle heights. From the ground a mantle reaches 3.05 m; in the air 3.66 m.
        Transform mantle = Group("Mantle ledges", root);
        float[] heights = { 1f, 2f, 3f, 3.75f, 4.5f };
        string[] notes = { "", "", "", "\nground mantle limit", "\nair mantle only" };
        for (int i = 0; i < heights.Length; i++) {
            float x = -44f + i * 5f;
            Block($"Ledge {heights[i] * Cell:0.00} m", new Vector3(x, 0f, 4f), new Vector3(4f, heights[i], 4f),
                i < 3 ? Tint.Ledge : i == 3 ? Tint.Ramp : Tint.Blocked, mantle);
            Label($"{heights[i] * Cell:0.00} m{notes[i]}", new Vector3(x + 2f, heights[i] + 1f, 4f), 3f, mantle);
        }
        Label("MANTLE", new Vector3(-32f, 7f, 4f), 8f, mantle);

        // Ramps, each 2 cells up to a platform. Walkable limit on the prefab is 60.9 degrees.
        Transform ramps = Group("Ramps", root);
        float[] runs = { 8f, 4f, 2f, 1f };
        for (int i = 0; i < runs.Length; i++) {
            float x = -16f + i * 5f;
            float angle = Mathf.Atan2(2f, runs[i]) * Mathf.Rad2Deg;
            Ramp($"Ramp {angle:0} deg", new Vector3(x, 0f, 4f), 4f, 2f, runs[i], angle > 60.9f ? Tint.Blocked : Tint.Ramp, ramps);
            Block("Platform", new Vector3(x, 0f, 4f + runs[i]), new Vector3(4f, 2f, 4f), Tint.Ledge, ramps);
            Label($"{angle:0} deg{(angle > 60.9f ? "\ntoo steep" : "")}", new Vector3(x + 2f, 3.5f, 4f + runs[i]), 3f, ramps);
        }
        Label("RAMPS", new Vector3(-6f, 7f, 4f), 8f, ramps);

        // A long slope for slides: 8 cells up over 16 (27 degrees).
        Transform slide = Group("Slide slope", root);
        Ramp("Slope 27 deg", new Vector3(8f, 0f, 4f), 8f, 8f, 16f, Tint.Ramp, slide);
        Block("Top", new Vector3(8f, 0f, 20f), new Vector3(8f, 8f, 8f), Tint.Ledge, slide);
        Label("SLIDE SLOPE", new Vector3(12f, 11f, 20f), 8f, slide);

        // Gaps between platforms 2 cells high.
        Transform gaps = Group("Gaps", root);
        float[] starts = { 4f, 14f, 30f, 58f };
        for (int i = 0; i < starts.Length; i++) {
            Block("Platform", new Vector3(22f, 0f, starts[i]), new Vector3(4f, 2f, 4f), Tint.Ledge, gaps);
            if (i == 0) continue;
            float gap = (starts[i] - starts[i - 1] - 4f) * Cell;
            Label($"{gap:0.0} m gap", new Vector3(24f, 3.5f, starts[i]), 3f, gaps);
        }
        Label("GAPS", new Vector3(24f, 7f, 4f), 8f, gaps);

        // Two facing walls, 5 cells apart.
        Transform walls = Group("Wall jump", root);
        Block("Wall", new Vector3(30f, 0f, 4f), new Vector3(0.5f, 12f, 12f), Tint.Wall, walls);
        Block("Wall", new Vector3(35.5f, 0f, 4f), new Vector3(0.5f, 12f, 12f), Tint.Wall, walls);
        Label("WALL JUMP", new Vector3(33f, 13.5f, 4f), 8f, walls);

        // A corner: the second wall butts against the first instead of overlapping it.
        Transform corner = Group("Corner", root);
        Block("Wall along x", new Vector3(38f, 0f, 4f), new Vector3(6f, 4f, 0.5f), Tint.Wall, corner);
        Block("Wall along z", new Vector3(43.5f, 0f, 4.5f), new Vector3(0.5f, 4f, 5.5f), Tint.Wall, corner);
        Label("CORNER", new Vector3(41f, 5.5f, 4f), 8f, corner);

        // A building: four walls, a doorway 2 cells wide and 3 high, and a roof you can mantle onto.
        Transform building = Group("Building", root);
        Block("South wall left", new Vector3(36f, 0f, 24f), new Vector3(3f, 3.25f, 0.5f), Tint.Wall, building);
        Block("South wall right", new Vector3(41f, 0f, 24f), new Vector3(3f, 3.25f, 0.5f), Tint.Wall, building);
        Block("Door lintel", new Vector3(39f, 3f, 24f), new Vector3(2f, 0.25f, 0.5f), Tint.Wall, building);
        Block("North wall", new Vector3(36f, 0f, 31.5f), new Vector3(8f, 3.25f, 0.5f), Tint.Wall, building);
        Block("West wall", new Vector3(36f, 0f, 24.5f), new Vector3(0.5f, 3.25f, 7f), Tint.Wall, building);
        Block("East wall", new Vector3(43.5f, 0f, 24.5f), new Vector3(0.5f, 3.25f, 7f), Tint.Wall, building);
        Block("Roof", new Vector3(36f, 3.25f, 24f), new Vector3(8f, 0.25f, 8f), Tint.Ledge, building);
        Label("BUILDING", new Vector3(40f, 5f, 24f), 8f, building);

        // Bounce pads, a quarter cell high with a walk-on ramp (the prefab has no step-up).
        // Heights are for the prefab's gravity, 20.32 m/s².
        Transform bounce = Group("Bounce", root);
        float[] launch = { 10f, 14f, 20f, 10f };
        float[] returned = { 0f, 0f, 0f, 1f };
        for (int i = 0; i < launch.Length; i++) {
            float x = -44f + i * 5f;
            Bouncy(Block($"Bounce pad {launch[i]:0} m/s", new Vector3(x, 0f, 24f), new Vector3(4f, 0.25f, 4f), Tint.Bounce, bounce),
                launch[i], returned[i]);
            Ramp("Pad ramp", new Vector3(x, 0f, 23f), 4f, 0.25f, 1f, Tint.Ramp, bounce);
            float apex = launch[i] * launch[i] / (2f * 20.32f);
            Label(returned[i] > 0f ? $"{launch[i]:0} m/s or more\nreturns your fall" : $"{launch[i]:0} m/s\n{apex:0.0} m up",
                new Vector3(x + 2f, 2.5f, 24f), 3f, bounce);
        }
        // A sloped pad throws along its normal: up and back toward the spawn.
        Bouncy(Ramp("Bounce ramp 45 deg", new Vector3(-24f, 0f, 24f), 4f, 2f, 2f, Tint.Bounce, bounce), 14f, 0.8f);
        Label("45 deg\nthrows along its normal", new Vector3(-22f, 3.5f, 24f), 3f, bounce);
        // A bumper: every face bounces, so it pushes off sideways.
        Bouncy(Block("Bounce wall", new Vector3(-19f, 0f, 25f), new Vector3(4f, 3f, 0.5f), Tint.Bounce, bounce), 12f, 0.8f, 180f);
        Label("bumper\nall faces", new Vector3(-17f, 4f, 25f), 3f, bounce);
        Label("BOUNCE", new Vector3(-30f, 7f, 24f), 8f, bounce);

        // No player in the scene: the network spawns it on a spawn point. GameSession starts a
        // local host when Play is pressed with a scene that has spawn points open.
        Transform spawns = new GameObject("Spawns").transform;
        for (int i = 0; i < 2; i++) {
            var spawn = new GameObject($"Spawn {i + 1}").AddComponent<GAUNTLET.Networking.SpawnPoint>();
            spawn.transform.SetParent(spawns);
            spawn.transform.position = new Vector3((i * 2 - 1) * 4f * Cell, 1.5f, -4f * Cell);
        }

        EditorSceneManager.SaveScene(scene, GymScene);
        AssetDatabase.SaveAssets();
        Debug.Log($"Built {GymScene}. Measured checks {(Verify() ? "passed" : "FAILED, see the BLOCKOUT CHECK lines")}.");
    }

    private static Transform Group(string name, Transform parent) {
        Transform group = new GameObject(name).transform;
        group.SetParent(parent, false);
        return group;
    }

    // Text facing -z, readable from the spawn. Position in cells, size in TextMeshPro font size.
    private static void Label(string text, Vector3 at, float size, Transform parent) {
        var label = new GameObject($"Label {text.Replace('\n', ' ')}").AddComponent<TextMeshPro>();
        label.transform.SetParent(parent, false);
        label.transform.position = at * Cell + Vector3.back * 0.05f;
        label.text = text;
        label.fontSize = size;
        label.alignment = TextAlignmentOptions.Center;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.rectTransform.sizeDelta = new Vector2(1f, 1f);
        label.color = Color.white;
    }

    // ---- Batch entry (-executeMethod BlockoutKit.BuildBatch) ----------------------------------

    public static void BuildBatch() {
        BuildGym();
        Physics.SyncTransforms();
        EditorApplication.Exit(Verify() ? 0 : 1);
    }

    // Measures the built gym with physics queries: heights, slope angles, the doorway.
    private static bool Verify() {
        Physics.SyncTransforms();
        int mask = LayerMask.GetMask("Default", "Ground", "Player clip");
        bool ok = true;
        void Check(string what, float x, float z, float height, float angle) {
            bool hit = Physics.Raycast(new Vector3(x, 50f, z) * Cell, Vector3.down, out RaycastHit info, 200f, mask);
            float slope = hit ? Vector3.Angle(Vector3.up, info.normal) : -1f;
            bool pass = hit && Mathf.Abs(info.point.y - height * Cell) < 0.002f && Mathf.Abs(slope - angle) < 0.1f;
            ok &= pass;
            Debug.Log($"BLOCKOUT CHECK {(pass ? "ok" : "FAIL")} {what}: y={(hit ? info.point.y : float.NaN):0.0000} m, slope={slope:0.0} deg");
        }
        Check("floor at spawn", 0f, -4f, 0f, 0f);
        Check("ledge 1 cell", -42f, 6f, 1f, 0f);
        Check("ledge 3.75 cells (3.048 m)", -27f, 6f, 3.75f, 0f);
        Check("ramp 14 deg midpoint", -14f, 8f, 1f, Mathf.Atan2(2f, 8f) * Mathf.Rad2Deg);
        Check("ramp 45 deg midpoint", -4f, 5f, 1f, 45f);
        Check("ramp 63 deg midpoint", 1f, 4.5f, 1f, Mathf.Atan2(2f, 1f) * Mathf.Rad2Deg);
        Check("slide slope midpoint", 12f, 12f, 4f, Mathf.Atan2(8f, 16f) * Mathf.Rad2Deg);
        Check("gap floor", 24f, 20f, 0f, 0f);
        Check("wall top", 30.25f, 10f, 12f, 0f);
        Check("building roof", 40f, 28f, 3.5f, 0f);
        Check("bounce pad top", -42f, 26f, 0.25f, 0f);
        bool bouncy = Physics.Raycast(new Vector3(-42f, 50f, 26f) * Cell, Vector3.down, out RaycastHit pad, 200f, mask) &&
                      pad.collider.GetComponent<BounceSurface>() != null;
        Debug.Log($"BLOCKOUT CHECK {(bouncy ? "ok" : "FAIL")} bounce pad has a BounceSurface");
        ok &= bouncy;
        bool doorway = !Physics.CheckBox(new Vector3(40f, 1.5f, 24.25f) * Cell, new Vector3(0.4f, 0.9f, 0.4f), Quaternion.identity, mask);
        Debug.Log($"BLOCKOUT CHECK {(doorway ? "ok" : "FAIL")} doorway fits the 0.8 x 1.8 m player hull");
        return ok && doorway;
    }
}
