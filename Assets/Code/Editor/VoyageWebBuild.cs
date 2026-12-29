#if UNITY_WEBGL
using System.IO;
using System.IO.Compression;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.WebGL;
using UnityEngine;

internal static class VoyageWebBuild
{
    [MenuItem("Isles of Wealth/WebGL/Schneller Testbuild")]
    public static void Quick() => Build(true);

    [MenuItem("Isles of Wealth/WebGL/Kompakter Release")]
    public static void Release()
    {
        Build(false);
        const string folder = "Builds/WebGL-Release";
        const string archive = "Builds/IslesOfWealth-WebGL.zip";
        string temporary = archive + ".tmp";
        if (!File.Exists(Path.Combine(folder, "index.html")))
            throw new BuildFailedException("WebGL: index.html fehlt.");
        using (var stream = File.Create(temporary))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            foreach (string file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            {
                string entry = file.Substring(folder.Length + 1).Replace('\\', '/');
                if (entry.Contains("_DoNotShip/") || entry.EndsWith(".meta")) continue;
                zip.CreateEntryFromFile(file, entry, System.IO.Compression.CompressionLevel.Fastest);
            }
        }
        if (File.Exists(archive)) File.Replace(temporary, archive, null);
        else File.Move(temporary, archive);
        Debug.Log("itch.io: " + Path.GetFullPath(archive));
    }

    static void Build(bool quick)
    {
        var optimization = UserBuildSettings.codeOptimization;
        var compression = PlayerSettings.WebGL.compressionFormat;
        var fallback = PlayerSettings.WebGL.decompressionFallback;
        try
        {
            UserBuildSettings.codeOptimization = quick ? WasmCodeOptimization.BuildTimes : WasmCodeOptimization.DiskSize;
            PlayerSettings.WebGL.compressionFormat = quick ? WebGLCompressionFormat.Disabled : WebGLCompressionFormat.Gzip;
            PlayerSettings.WebGL.decompressionFallback = !quick;
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray(),
                target = BuildTarget.WebGL,
                locationPathName = quick ? "Builds/WebGL-Test" : "Builds/WebGL-Release",
                options = BuildOptions.None
            });
            var summary = report.summary;
            if (summary.result != BuildResult.Succeeded)
                throw new BuildFailedException($"WebGL: {summary.result}, {summary.totalErrors} Fehler");
            Debug.Log($"WebGL: {summary.outputPath}, {summary.totalSize / 1048576.0:F1} MiB in {summary.totalTime.TotalSeconds:F1} s");
        }
        finally
        {
            UserBuildSettings.codeOptimization = optimization;
            PlayerSettings.WebGL.compressionFormat = compression;
            PlayerSettings.WebGL.decompressionFallback = fallback;
        }
    }
}
#endif
