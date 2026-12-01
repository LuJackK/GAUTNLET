using System.Linq;
using GAUNTLET.Networking;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// The lobby hub: a small walled square where players wait, move and fight before a match.
// Built from blockout pieces like the gym, so it can be rebuilt at any time.
public static partial class BlockoutKit {
    private const string HubScene = GAUNTLET.DevScenes.LobbyHub;

    [MenuItem("GAUNTLET/Blockout/Rebuild Lobby Hub (overwrites LobbyHub)")]
    public static void BuildLobbyHub() {
        if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        var light = new GameObject("Directional Light").AddComponent<Light>();
        light.type = LightType.Directional;
        light.shadows = LightShadows.Soft;
        light.transform.rotation = Quaternion.Euler(55f, -40f, 0f);

        // 40 by 40 cells (32.5 m), walled in so nobody falls off.
        Transform root = new GameObject("Hub").transform;
        Block("Floor", new Vector3(-20f, -1f, -20f), new Vector3(40f, 1f, 40f), Tint.Floor, root);
        Transform walls = Group("Walls", root);
        Block("South wall", new Vector3(-20f, 0f, -20f), new Vector3(40f, 4f, 0.5f), Tint.Wall, walls);
        Block("North wall", new Vector3(-20f, 0f, 19.5f), new Vector3(40f, 4f, 0.5f), Tint.Wall, walls);
        Block("West wall", new Vector3(-20f, 0f, -19.5f), new Vector3(0.5f, 4f, 39f), Tint.Wall, walls);
        Block("East wall", new Vector3(19.5f, 0f, -19.5f), new Vector3(0.5f, 4f, 39f), Tint.Wall, walls);

        // A low stage in the middle, with a ramp up from the south.
        Transform middle = Group("Middle", root);
        Block("Stage", new Vector3(-4f, 0f, -4f), new Vector3(8f, 1f, 8f), Tint.Ledge, middle);
        Ramp("Stage ramp", new Vector3(-2f, 0f, -8f), 4f, 1f, 4f, Tint.Ramp, middle);

        // A platform in each corner, two cells up, each with a ramp.
        Transform corners = Group("Corner platforms", root);
        Vector3[] platforms = { new Vector3(-17f, 0f, -13f), new Vector3(11f, 0f, -13f), new Vector3(-17f, 0f, 11f), new Vector3(11f, 0f, 11f) };
        foreach (Vector3 at in platforms) {
            Block("Platform", at, new Vector3(6f, 2f, 6f), Tint.Ledge, corners);
            Ramp("Platform ramp", at + new Vector3(1f, 0f, -4f), 4f, 2f, 4f, Tint.Ramp, corners);
        }

        // Boxes to fight around and mantle onto.
        Transform boxes = Group("Boxes", root);
        Block("Box", new Vector3(-9f, 0f, 7f), new Vector3(2f, 2f, 2f), Tint.Wall, boxes);
        Block("Box", new Vector3(7f, 0f, 7f), new Vector3(2f, 2f, 2f), Tint.Wall, boxes);
        Block("Box", new Vector3(-9f, 0f, -10f), new Vector3(2f, 2f, 2f), Tint.Wall, boxes);
        Block("Box", new Vector3(7f, 0f, -10f), new Vector3(2f, 2f, 2f), Tint.Wall, boxes);
        Block("Small box", new Vector3(-8.5f, 2f, 7.5f), new Vector3(1f, 1f, 1f), Tint.Ledge, boxes);
        Block("Small box", new Vector3(7.5f, 2f, -9.5f), new Vector3(1f, 1f, 1f), Tint.Ledge, boxes);

        // One bounce pad behind the stage.
        Transform bounce = Group("Bounce", root);
        Bouncy(Block("Bounce pad", new Vector3(-2f, 0f, 10f), new Vector3(4f, 0.25f, 4f), Tint.Bounce, bounce), 14f, 0.8f);
        Ramp("Pad ramp", new Vector3(-2f, 0f, 9f), 4f, 0.25f, 1f, Tint.Ramp, bounce);

        HubLabel("LOBBY", new Vector3(0f, 7f, 0f), 0f, root);
        HubLabel("LOBBY", new Vector3(0f, 7f, 0f), 180f, root);
        HubLabel("Tab: players, rules, start", new Vector3(0f, 5.5f, 0f), 0f, root, 4f);
        HubLabel("Tab: players, rules, start", new Vector3(0f, 5.5f, 0f), 180f, root, 4f);

        // Two spawn points per team, one team per side: 0 south, 1 north, 2 west, 3 east. In a
        // free-for-all any of them is used.
        Transform spawns = new GameObject("Spawns").transform;
        Vector2[] sides = { new Vector2(0f, -15f), new Vector2(0f, 15f), new Vector2(-15f, 0f), new Vector2(15f, 0f) };
        for (int team = 0; team < sides.Length; team++) {
            Vector2 side = sides[team];
            Vector2 across = Mathf.Abs(side.x) > 0f ? new Vector2(0f, 1f) : new Vector2(1f, 0f);
            for (int i = 0; i < 2; i++) {
                Vector2 at = side + across * (i == 0 ? -3f : 3f);
                var spawn = new GameObject($"Spawn {LobbyRules.TeamLabel(team)} {i + 1}").AddComponent<SpawnPoint>();
                spawn.transform.SetParent(spawns);
                spawn.transform.position = new Vector3(at.x * Cell, 1.5f, at.y * Cell);
                spawn.transform.rotation = Quaternion.LookRotation(new Vector3(-at.x, 0f, -at.y).normalized, Vector3.up);
                var serialized = new SerializedObject(spawn);
                serialized.FindProperty("team").intValue = team;
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        // A launch can clear the walls; past them is the blast zone.
        AddFittedBlastZone();

        EditorSceneManager.SaveScene(scene, HubScene);
        AddToBuildScenes(HubScene);
        AssetDatabase.SaveAssets();
        Debug.Log($"Built {HubScene}. Checks {(VerifyLobbyHub() ? "passed" : "FAILED, see the HUB CHECK lines")}.");
    }

    // Batch entry: Unity -batchmode -nographics -projectPath . -executeMethod BlockoutKit.BuildLobbyHubBatch
    public static void BuildLobbyHubBatch() {
        BuildLobbyHub();
        Physics.SyncTransforms();
        EditorApplication.Exit(VerifyLobbyHub() ? 0 : 1);
    }

    // In the build (the server loads it by name), but not in the menu's map list.
    private static void AddToBuildScenes(string path) {
        var scenes = EditorBuildSettings.scenes.ToList();
        int index = scenes.FindIndex(s => s.path == path);
        if (index >= 0) {
            if (scenes[index].enabled) return;
            scenes[index] = new EditorBuildSettingsScene(path, true);
        } else {
            scenes.Add(new EditorBuildSettingsScene(path, true));
        }
        EditorBuildSettings.scenes = scenes.ToArray();
    }

    private static void HubLabel(string text, Vector3 at, float yaw, Transform parent, float size = 10f) {
        var label = new GameObject($"Label {text}").AddComponent<TextMeshPro>();
        label.transform.SetParent(parent, false);
        label.transform.SetPositionAndRotation(at * Cell, Quaternion.Euler(0f, yaw, 0f));
        label.text = text;
        label.fontSize = size;
        label.alignment = TextAlignmentOptions.Center;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.rectTransform.sizeDelta = new Vector2(1f, 1f);
        label.color = Color.white;
    }

    // Every spawn point stands over floor, and every team has its own.
    private static bool VerifyLobbyHub() {
        Physics.SyncTransforms();
        int mask = LayerMask.GetMask("Default", "Ground", "Player clip");
        SpawnPoint[] points = Object.FindObjectsByType<SpawnPoint>(FindObjectsSortMode.None);
        bool ok = points.Length == 8;
        Debug.Log($"HUB CHECK {(ok ? "ok" : "FAIL")} spawn points: {points.Length}");
        for (int team = 0; team < LobbyRules.MaxTeams; team++) {
            int count = points.Count(p => p.Team == team);
            ok &= count == 2;
            Debug.Log($"HUB CHECK {(count == 2 ? "ok" : "FAIL")} team {team} spawn points: {count}");
        }
        foreach (SpawnPoint point in points) {
            bool hit = Physics.Raycast(point.transform.position, Vector3.down, out RaycastHit info, 10f, mask);
            bool floor = hit && Mathf.Abs(info.point.y) < 0.01f;
            bool clear = !Physics.CheckBox(point.transform.position + Vector3.up * 0.2f, new Vector3(0.4f, 0.9f, 0.4f), Quaternion.identity, mask);
            ok &= floor && clear;
            Debug.Log($"HUB CHECK {(floor && clear ? "ok" : "FAIL")} {point.name}: floor {(hit ? info.point.y.ToString("0.000") : "none")}, clear {clear}");
        }
        bool inBuild = EditorBuildSettings.scenes.Any(s => s.enabled && s.path == HubScene);
        Debug.Log($"HUB CHECK {(inBuild ? "ok" : "FAIL")} in the build's scene list");
        bool blastZone = VerifyBlastZone("HUB CHECK");
        return ok && inBuild && blastZone;
    }
}
