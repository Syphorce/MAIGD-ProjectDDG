// TNC-FINAL-001 (OD-02): the production WebGL release build, in the repo so the final build is reproducible from committed source.
// Derived from the copy-only IsolatedWebGLBuild.cs used for TNC-A7-WEB-CAND1 (same settings). Run it in BATCHMODE on an isolated
// copy of the committed tree (never on the live Editor project):
//   Unity.exe -batchmode -quit -buildTarget WebGL -projectPath <copy> -executeMethod DeathDebt.Experimental.Contestants.Editor.TncReleaseWebGLBuild.Build -outDir <dir> [-dev]
// Release = Brotli, no decompression fallback, no debug symbols, single-threaded, 2048 MB max memory (itch.io-compatible).
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants.Editor
{
    public static class TncReleaseWebGLBuild
    {
        /// <summary>The one production scene (TNC A7 path: R1 → R2 → R3 → Final Gauntlet).</summary>
        public const string ProductionScene = "Assets/DeathDebt/Scenes/Experimental Scenes/TNC_NPC001_ART03_Survival_Exp.unity";

        public static void Build()
        {
            var args = Environment.GetCommandLineArgs();
            string Arg(string n) { int i = Array.IndexOf(args, n); return i >= 0 && i < args.Length - 1 ? args[i + 1] : null; }
            string outDir = Arg("-outDir") ?? throw new ArgumentException("-outDir required");
            bool dev = args.Contains("-dev");
            var t0 = DateTime.Now;
            PlayerSettings.WebGL.compressionFormat = dev ? WebGLCompressionFormat.Disabled : WebGLCompressionFormat.Brotli;
            PlayerSettings.WebGL.decompressionFallback = false;
            PlayerSettings.WebGL.maximumMemorySize = 2048;
            PlayerSettings.WebGL.exceptionSupport = WebGLExceptionSupport.ExplicitlyThrownExceptionsOnly;
            PlayerSettings.WebGL.debugSymbolMode = WebGLDebugSymbolMode.Off;
            PlayerSettings.WebGL.threadsSupport = false;
            PlayerSettings.WebGL.dataCaching = true;
            PlayerSettings.WebGL.nameFilesAsHashes = false;
            Directory.CreateDirectory(outDir);
            BuildReport r = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ProductionScene },
                locationPathName = outDir,
                target = BuildTarget.WebGL,
                targetGroup = BuildTargetGroup.WebGL,
                options = dev ? BuildOptions.Development : BuildOptions.None,
            });
            var s = r.summary;
            // TNC-FINAL-001 A01 (FINAL-BUG-003): the default Web template titles the page "Unity WebGL Player | <product>"; the browser tab
            // and page show only the product identity (The Next Contestant).
            string titleFix = "n/a";
            var index = Path.Combine(outDir, "index.html");
            if (s.result == BuildResult.Succeeded && File.Exists(index))
            {
                var html = File.ReadAllText(index);
                // Unity 6 templates say "Unity Web Player | <product>"; older ones "Unity WebGL Player | <product>".
                var fixedHtml = html.Replace("Unity WebGL Player | " + PlayerSettings.productName, PlayerSettings.productName)
                                    .Replace("Unity Web Player | " + PlayerSettings.productName, PlayerSettings.productName);
                File.WriteAllText(index, fixedHtml);
                titleFix = fixedHtml != html ? "patched" : "unchanged (no default prefix found)";
            }
            string info = $"result {s.result}\nerrors {s.totalErrors} warnings {s.totalWarnings}\nsize {s.totalSize}\nbuild time {s.totalTime}\nwall {(DateTime.Now - t0).TotalSeconds:0} s\nscene {ProductionScene}\ndev {dev}\n"
                + $"company {PlayerSettings.companyName}\nproduct {PlayerSettings.productName}\nversion {PlayerSettings.bundleVersion}\ncompression {PlayerSettings.WebGL.compressionFormat}\ndecompressionFallback {PlayerSettings.WebGL.decompressionFallback}\n"
                + $"threads {PlayerSettings.WebGL.threadsSupport}\ndebugSymbols {PlayerSettings.WebGL.debugSymbolMode}\nmaxMemoryMB {PlayerSettings.WebGL.maximumMemorySize}\nstripping {PlayerSettings.GetManagedStrippingLevel(UnityEditor.Build.NamedBuildTarget.WebGL)}\nunity {Application.unityVersion}\npage title {titleFix}\n";
            foreach (var step in r.steps) foreach (var m in step.messages.Where(m => m.type == LogType.Error || m.type == LogType.Exception)) info += "ERROR " + m.content + "\n";
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(outDir.TrimEnd('\\', '/')), Path.GetFileName(outDir.TrimEnd('\\', '/')) + "_BUILD_RESULT.txt"), info);
            EditorApplication.Exit(s.result == BuildResult.Succeeded ? 0 : 1);
        }
    }
}
