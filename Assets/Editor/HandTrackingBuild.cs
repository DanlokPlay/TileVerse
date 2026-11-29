using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

public sealed class HandTrackingBuild : IPreprocessBuildWithReport, IPostprocessBuildWithReport
{
    private const string RuntimeFolder = "HandTracking/Runtime";
    private static string RuntimePath => Path.GetFullPath(Path.Combine(Application.dataPath, "..", RuntimeFolder));

    private static readonly string[] RequiredRuntimeFiles =
    {
        "TileVerse.HandTracking/TileVerse.HandTracking.exe",
        "TileVerse.HandTracking/_internal/assets/hand_landmarker.task",
        "reHand-HaMeR/data/hamer.ckpt",
        "reHand-HaMeR/data/mano/MANO_RIGHT.pkl",
        "reHand-HaMeR/data/model-config.yaml",
        "reHand-HaMeR/data/mano_mean_params.npz",
        "reHand-HaMeR/runtime/python/python.exe",
        "reHand-HaMeR/runtime/vendor/hamer/__init__.py",
        "reHand-HaMeR/worker/hamer_worker.py"
    };

    public int callbackOrder => 0;

    public void OnPreprocessBuild(BuildReport report)
    {
        var platform = report.summary.platform;
        if (platform == BuildTarget.StandaloneWindows)
            throw new BuildFailedException("TileVerse Hand Tracking requires a Windows x64 build.");
        if (platform != BuildTarget.StandaloneWindows64) return;

        var missing = RequiredRuntimeFiles.Where(name => !File.Exists(Path.Combine(RuntimePath, name))).ToArray();
        if (missing.Length > 0)
            throw new BuildFailedException("Prepare the TileVerse hand tracking runtime with HandTracking/PrepareRuntime.ps1. Missing files: " +
                                           string.Join(", ", missing));
    }

    public void OnPostprocessBuild(BuildReport report)
    {
        if (report.summary.platform != BuildTarget.StandaloneWindows64) return;
        var exe = Path.GetFullPath(report.summary.outputPath);
        var data = Path.GetFileNameWithoutExtension(exe) + "_Data";
        var target = Path.Combine(Path.GetDirectoryName(exe), data, "StreamingAssets", "HandTracking");
        var source = RuntimePath;
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var destination = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            var existing = new FileInfo(destination);
            var original = new FileInfo(file);
            if (existing.Exists && existing.Length == original.Length &&
                existing.LastWriteTimeUtc == original.LastWriteTimeUtc) continue;
            File.Copy(file, destination, true);
            File.SetLastWriteTimeUtc(destination, original.LastWriteTimeUtc);
        }
    }

    // Unity batch mode entry point. Set TILEVERSE_BUILD_PATH to choose another output.
    public static void BuildWindows()
    {
        var destination = Environment.GetEnvironmentVariable("TILEVERSE_BUILD_PATH");
        if (string.IsNullOrEmpty(destination)) destination = "Builds/HandTracking/TileVerse.exe";
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray(),
            locationPathName = destination,
            target = BuildTarget.StandaloneWindows64
        });
        if (report.summary.result != BuildResult.Succeeded)
            throw new BuildFailedException("TileVerse Windows build: " + report.summary.result);
    }
}
