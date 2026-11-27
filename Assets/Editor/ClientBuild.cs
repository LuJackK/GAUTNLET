using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;

// Builds the Windows desktop client that testers get from itch.io (Tools/Server/publish-client.sh).
// The same scene list as any build; the build id comes from BuildIdentityStamp.
public static class ClientBuild {
    public const string DefaultOutput = "Builds/Client-Windows";

    [MenuItem("Tools/Client/Build Windows Client")]
    public static void BuildMenu() {
        BuildReport report = BuildWindows(Path.GetFullPath(DefaultOutput));
        UnityEngine.Debug.Log($"Client build {report.summary.result}: {report.summary.outputPath}");
    }

    // Batch entry point: Unity -batchmode -quit -executeMethod ClientBuild.BuildBatch
    // [-clientBuildOutput <folder>]. Exits nonzero on failure.
    public static void BuildBatch() {
        string[] arguments = Environment.GetCommandLineArgs();
        int index = Array.IndexOf(arguments, "-clientBuildOutput");
        string destination = index >= 0 && index + 1 < arguments.Length ? arguments[index + 1] : DefaultOutput;
        BuildReport report = BuildWindows(Path.GetFullPath(destination));
        UnityEngine.Debug.Log($"Client build {report.summary.result}: {report.summary.outputPath}");
        if (report.summary.result != BuildResult.Succeeded) EditorApplication.Exit(1);
    }

    private static BuildReport BuildWindows(string destination) {
        // A clean folder: butler pushes the folder as it is, and stale files would ship.
        if (Directory.Exists(destination)) Directory.Delete(destination, true);
        BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
            scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray(),
            locationPathName = Path.Combine(destination, "GAUTNLET.exe"),
            target = BuildTarget.StandaloneWindows64,
            subtarget = (int)StandaloneBuildSubtarget.Player,
            options = BuildOptions.None
        });
        if (report.summary.result == BuildResult.Succeeded) {
            // Debug information Unity puts next to the player; not for testers.
            foreach (string folder in Directory.GetDirectories(destination))
                if (folder.EndsWith("_DoNotShip", StringComparison.OrdinalIgnoreCase) ||
                    folder.EndsWith("_ButDontShipItWithYourGame", StringComparison.OrdinalIgnoreCase))
                    Directory.Delete(folder, true);
        }
        return report;
    }
}
