using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;

// Builds the server-only process (GAUNTLET.Networking.DedicatedServer).
//
// Linux is a real Unity Dedicated Server build: no renderer, no audio, a server with no flags.
// Windows is the ordinary player plus a launcher that passes -batchmode -nographics -server,
// because the Windows Dedicated Server module is not installed for this editor. Any existing
// player build can be run as a server with those same arguments.
public static class DedicatedServerBuild {
    [MenuItem("Tools/Dedicated Server/Build Linux Server")]
    public static void BuildLinuxMenu() => Report(BuildLinux(Path.GetFullPath(Path.Combine("Builds", "Server-Linux"))));

    [MenuItem("Tools/Dedicated Server/Build Windows Server")]
    public static void BuildWindowsMenu() => Report(BuildWindows(Path.GetFullPath(Path.Combine("Builds", "Server-Windows"))));

    // Batch entry point: Unity -batchmode -quit -executeMethod DedicatedServerBuild.BuildBatch
    // [-serverBuildTarget linux|windows] [-serverBuildOutput <folder>]. Exits nonzero on failure.
    public static void BuildBatch() {
        string[] arguments = Environment.GetCommandLineArgs();
        bool linux = !string.Equals(Argument(arguments, "-serverBuildTarget"), "windows", StringComparison.OrdinalIgnoreCase);
        string destination = Argument(arguments, "-serverBuildOutput") ??
            Path.Combine("Builds", linux ? "Server-Linux" : "Server-Windows");
        destination = Path.GetFullPath(destination);
        BuildReport report = linux ? BuildLinux(destination) : BuildWindows(destination);
        if (report.summary.result != BuildResult.Succeeded) EditorApplication.Exit(1);
    }

    private static BuildReport BuildLinux(string destination) {
        return BuildPipeline.BuildPlayer(new BuildPlayerOptions {
            scenes = Scenes(),
            locationPathName = Path.Combine(destination, "GAUTNLET-Server.x86_64"),
            target = BuildTarget.StandaloneLinux64,
            subtarget = (int)StandaloneBuildSubtarget.Server,
            options = BuildOptions.None
        });
    }

    private static BuildReport BuildWindows(string destination) {
        BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
            scenes = Scenes(),
            locationPathName = Path.Combine(destination, "GAUTNLET.exe"),
            target = BuildTarget.StandaloneWindows64,
            subtarget = (int)StandaloneBuildSubtarget.Player,
            options = BuildOptions.None
        });
        if (report.summary.result == BuildResult.Succeeded) {
            // "-logFile -" sends the log to this console instead of the player log file.
            File.WriteAllText(Path.Combine(destination, "run-server.bat"),
                "@echo off\r\n\"%~dp0GAUTNLET.exe\" -batchmode -nographics -server -logFile - %*\r\n");
        }
        return report;
    }

    private static string[] Scenes() =>
        EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();

    private static string Argument(string[] arguments, string name) {
        int index = Array.IndexOf(arguments, name);
        return index >= 0 && index + 1 < arguments.Length ? arguments[index + 1] : null;
    }

    private static void Report(BuildReport report) {
        UnityEngine.Debug.Log($"Dedicated server build {report.summary.result}: {report.summary.outputPath}");
    }
}
