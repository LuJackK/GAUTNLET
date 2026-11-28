using System;
using System.Diagnostics;
using System.IO;
using GAUNTLET.Networking;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

// Writes the build id (git short hash, "-dirty" with uncommitted changes) into
// Assets/Resources/BuildId.txt for the duration of every player build, so the player can
// report it (GAUNTLET.Networking.BuildIdentity) and the login check can compare it. The file
// is removed again afterwards and is in .gitignore, so it never shows up as a change.
// The id is also written next to the build as build-id.txt, for the deploy scripts.
public sealed class BuildIdentityStamp : IPreprocessBuildWithReport, IPostprocessBuildWithReport {
    public const string AssetPath = "Assets/Resources/" + BuildIdentity.ResourceName + ".txt";
    public const string SidecarName = "build-id.txt";

    public int callbackOrder => -100;

    /// <summary>The id the next build gets. Computed once per build.</summary>
    public static string CurrentId { get; private set; }

    public void OnPreprocessBuild(BuildReport report) {
        CurrentId = Compute();
        Directory.CreateDirectory(Path.GetDirectoryName(AssetPath));
        File.WriteAllText(AssetPath, CurrentId);
        AssetDatabase.ImportAsset(AssetPath, ImportAssetOptions.ForceSynchronousImport);
        UnityEngine.Debug.Log($"[BuildIdentity] Building {report.summary.platform} as build {CurrentId}.");
    }

    public void OnPostprocessBuild(BuildReport report) {
        try {
            string output = report.summary.outputPath;
            string directory = Directory.Exists(output) ? output : Path.GetDirectoryName(output);
            if (!string.IsNullOrEmpty(directory) && Directory.Exists(directory) && CurrentId != null)
                File.WriteAllText(Path.Combine(directory, SidecarName), CurrentId + "\n");
        } finally {
            Remove();
        }
    }

    // A failed or cancelled build skips the postprocessor; the next editor start cleans up.
    [InitializeOnLoadMethod]
    private static void RemoveLeftover() {
        if (!BuildPipeline.isBuildingPlayer && File.Exists(AssetPath))
            EditorApplication.delayCall += () => { if (!BuildPipeline.isBuildingPlayer) Remove(); };
    }

    private static void Remove() {
        if (File.Exists(AssetPath) || File.Exists(AssetPath + ".meta"))
            AssetDatabase.DeleteAsset(AssetPath);
        if (File.Exists(AssetPath)) File.Delete(AssetPath);
        if (File.Exists(AssetPath + ".meta")) File.Delete(AssetPath + ".meta");
    }

    /// <summary>"abc1234", "abc1234-dirty", or "unknown" without git.</summary>
    public static string Compute() {
        string hash = Git("rev-parse --short HEAD", out bool ok).Trim();
        if (!ok || string.IsNullOrEmpty(hash)) return BuildIdentity.UnknownId;
        // Content differences only: line-ending noise that git status lists is not a change.
        Git("diff --quiet HEAD", out bool clean);
        string untracked = Git("ls-files --others --exclude-standard", out _).Trim();
        bool dirty = !clean || untracked.Length > 0;
        return dirty ? hash + "-dirty" : hash;
    }

    private static string Git(string arguments, out bool success) {
        success = false;
        try {
            using (var process = Process.Start(new ProcessStartInfo("git", arguments) {
                WorkingDirectory = Path.GetDirectoryName(Application.dataPath), UseShellExecute = false,
                RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true
            })) {
                string output = process.StandardOutput.ReadToEnd();
                process.StandardError.ReadToEnd();
                if (!process.WaitForExit(15000)) return string.Empty;
                success = process.ExitCode == 0;
                return output;
            }
        } catch (Exception) { return string.Empty; }
    }
}
