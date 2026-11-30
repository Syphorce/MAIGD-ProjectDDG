using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace DeathDebt.Editor
{
    /// <summary>
    /// G5 reproducible Windows x64 builds (GDD §13.4 G5 / workstream E). The Release Candidate is a non-development
    /// player: no QA keys, no DEV journey drivers. The QA harness build is the same scenes and settings with
    /// <see cref="BuildOptions.Development"/> (adds -ddSmoke / -ddSmokeFull / -ddNormalRules).
    /// Each build goes into a fresh folder and gets <c>BUILD_INFO.txt</c> (build id, UTC time, commit, Unity version,
    /// scenes, file list) plus the playtest-profile launchers. Zipping and the archive SHA-256 happen outside Unity.
    /// The Unity side effect of adding the Input System actions to PlayerSettings preloaded assets is undone after the build.
    /// Batchmode: <c>-executeMethod DeathDebt.Editor.ReleaseBuilder.BuildFromCommandLine -ddBuildOut &lt;dir&gt; [-ddBuildId &lt;id&gt;] [-ddDevelopment]</c>.
    /// </summary>
    public static class ReleaseBuilder
    {
        public const string ExeName = "TheNextContestant.exe";

        [MenuItem("Death Debt/Build/Windows Release Candidate...")]
        static void BuildReleaseMenu() => BuildMenu(false);

        [MenuItem("Death Debt/Build/Windows Development (QA harness)...")]
        static void BuildDevelopmentMenu() => BuildMenu(true);

        static void BuildMenu(bool development)
        {
            string dir = EditorUtility.SaveFolderPanel("Build output folder (outside the repo)", "", "");
            if (string.IsNullOrEmpty(dir)) return;
            Build(dir, DefaultBuildId(development), development);
        }

        public static void BuildFromCommandLine()
        {
            var args = Environment.GetCommandLineArgs();
            string Arg(string name) { int i = Array.IndexOf(args, name); return i >= 0 && i < args.Length - 1 ? args[i + 1] : null; }
            bool dev = args.Contains("-ddDevelopment");
            string outDir = Arg("-ddBuildOut") ?? throw new ArgumentException("-ddBuildOut <dir> is required");
            var report = Build(outDir, Arg("-ddBuildId") ?? DefaultBuildId(dev), dev);
            EditorApplication.Exit(report.summary.result == BuildResult.Succeeded ? 0 : 1);
        }

        public static string DefaultBuildId(bool development) =>
            $"TNC-G5-RC-{Git("rev-parse --short=8 HEAD")}{(development ? "-dev" : "")}";

        /// <summary>ART-03 review candidate scenes (first = entry scene), passed as a scenes override so Build Settings are never changed.</summary>
        public static readonly string[] Art03Scenes =
        {
            "Assets/DeathDebt/Scenes/Prebuilt Staged Scenes/ART03_Synty_Arena.unity",
            "Assets/DeathDebt/Scenes/Experimental Scenes/Exp1B_Arena.unity",
        };

        [MenuItem("Death Debt/Build/ART-03 Candidate Windows Build (uncommitted source)...")]
        static void BuildArt03Menu()
        {
            string dir = EditorUtility.SaveFolderPanel("ART-03 build output folder (outside the repo)", "", "");
            if (string.IsNullOrEmpty(dir)) return;
            Build(dir, "TNC-ART03-" + Git("rev-parse --short=8 HEAD"), false, Art03Scenes, true);
        }

        public static BuildReport Build(string outDir, string buildId, bool development, string[] scenesOverride = null, bool allowDirty = false)
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..")).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            string fullOut = Path.GetFullPath(outDir).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            if (fullOut.StartsWith(projectRoot, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Build output must be outside the repository: " + outDir);
            // The folder is wiped before building, so only an empty folder or a previous build of this game may be reused.
            if (Directory.Exists(outDir) && Directory.EnumerateFileSystemEntries(outDir).Any()
                && !(File.Exists(Path.Combine(outDir, ExeName)) && File.Exists(Path.Combine(outDir, "BUILD_INFO.txt"))))
                throw new ArgumentException("Build output folder is not empty and is not a previous The Next Contestant build (TheNextContestant.exe + BUILD_INFO.txt); choose a new folder: " + outDir);
            // A player build packs the Editor's in-memory assets, so unsaved Inspector edits would ship without being in
            // any commit (found at G5 start). The Release Candidate must come from exactly the committed source.
            string unsaved = UnsavedChanges();
            if (unsaved.Length > 0)
            {
                if (!development && !allowDirty) throw new InvalidOperationException("Release Candidate refused: " + unsaved);
                Debug.LogWarning("[ReleaseBuilder] Development build from a non-snapshot state: " + unsaved);
            }
            var scenes = scenesOverride ?? EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
            // ART-03 D1: a scene component whose assembly is excluded from the player ships as a missing script. Refuse before building.
            var auditText = new StringWriter();
            var inclusion = BuildInclusionAudit.Audit(scenes, development, auditText);
            foreach (var f in inclusion) auditText.WriteLine("FINDING: " + f);
            if (inclusion.Count > 0 && !development)
                throw new InvalidOperationException("Build refused: scene scripts are not compiled into a release player:\n" + string.Join("\n", inclusion));

            if (Directory.Exists(outDir)) Directory.Delete(outDir, true);
            Directory.CreateDirectory(outDir);
            var preloaded = PlayerSettings.GetPreloadedAssets();
            BuildReport report;
            try
            {
                report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = scenes,
                    locationPathName = Path.Combine(outDir, ExeName),
                    target = BuildTarget.StandaloneWindows64,
                    targetGroup = BuildTargetGroup.Standalone,
                    options = development ? BuildOptions.Development : BuildOptions.None,
                });
            }
            finally
            {
                PlayerSettings.SetPreloadedAssets(preloaded);
                AssetDatabase.SaveAssets();
            }

            var s = report.summary;
            if (s.result == BuildResult.Succeeded)
            {
                // Burst debug symbols are named "DoNotShip" by Unity; never part of a player distribution.
                foreach (var d in Directory.GetDirectories(outDir, "*_DoNotShip")) Directory.Delete(d, true);
                File.WriteAllText(Path.Combine(outDir, "Play - QA Classmate Playtest Profile.bat"),
                    "@echo off\r\nrem The Next Contestant: separate, labeled test profile (debt $0, Final Gauntlet unlocked). Never touches the normal save.\r\nstart \"\" \"%~dp0" + ExeName + "\" -ddPlaytest\r\n");
                File.WriteAllText(Path.Combine(outDir, "Play - Reset QA Classmate Playtest Profile.bat"),
                    "@echo off\r\nrem The Next Contestant: resets ONLY the labeled test profile to debt $0 / Final Gauntlet unlocked, then starts the game.\r\nstart \"\" \"%~dp0" + ExeName + "\" -ddPlaytest -ddPlaytestReset\r\n");
                File.WriteAllText(Path.Combine(outDir, "Play - QA FRESH NORMAL RULES (isolated slot qa_normal).bat"),
                    "@echo off\r\nrem The Next Contestant QA: NORMAL rules (debt $1,000,000, finale locked until earned, no invulnerability, normal timing) in the isolated slot qa_normal. Never touches the normal save or the seeded playtest slot. Delete profiles\\qa_normal.json to start over.\r\nstart \"\" \"%~dp0" + ExeName + "\" -ddProfile qa_normal\r\n");
                File.WriteAllText(Path.Combine(outDir, "Play - QA SEEDED ENDING (slot playtest, debt 0).bat"),
                    "@echo off\r\nrem The Next Contestant QA: SEEDED profile (debt $0, finale unlocked) in slot playtest, reset at launch. Tests the finale/ending quickly; it does NOT prove normal economy/unlock progression.\r\nstart \"\" \"%~dp0" + ExeName + "\" -ddPlaytest -ddPlaytestReset\r\n");
                File.WriteAllText(Path.Combine(outDir, "ASSEMBLY_INCLUSION_AUDIT.txt"), auditText.ToString(), new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(outDir, "BUILD_INFO.txt"), Info(outDir, buildId, development, scenes, s), new UTF8Encoding(false));
            }
            Debug.Log($"[ReleaseBuilder] {buildId}: {s.result} errors={s.totalErrors} warnings={s.totalWarnings} {s.totalSize / 1048576} MB in {s.totalTime} -> {outDir}");
            return report;
        }

        static string Info(string outDir, string buildId, bool development, string[] scenes, BuildSummary s)
        {
            var sb = new StringBuilder();
            sb.AppendLine("THE NEXT CONTESTANT (TNC) - Windows build - Team Soup LLC");
            sb.AppendLine($"Build id:        {buildId}");
            sb.AppendLine($"Build type:      {(development ? "DEVELOPMENT (QA harness; not for distribution)" : "Release Candidate (non-development player)")}");
            // buildEndedAt is already UTC (Kind unspecified); ToUniversalTime() shifted it by the local offset (+4 h in EDT).
            sb.AppendLine($"Built (UTC):     {DateTime.SpecifyKind(s.buildEndedAt, DateTimeKind.Utc):yyyy-MM-ddTHH:mm:ssZ} (local {DateTime.SpecifyKind(s.buildEndedAt, DateTimeKind.Utc).ToLocalTime():yyyy-MM-ddTHH:mm:sszzz})");
            sb.AppendLine($"Source commit:   {Git("rev-parse HEAD")}");
            string dirty = Git("status --porcelain --untracked-files=no");
            sb.AppendLine($"Working tree:    {(dirty.Length == 0 ? "clean" : "MODIFIED (not a reproducible snapshot)")}");
            sb.AppendLine($"Branch:          {Git("rev-parse --abbrev-ref HEAD")}");
            sb.AppendLine($"Unity:           {Application.unityVersion}");
            sb.AppendLine($"Target:          Windows x64 (StandaloneWindows64), {PlayerSettings.GetScriptingBackend(UnityEditor.Build.NamedBuildTarget.Standalone)}");
            sb.AppendLine($"Company/Product: {PlayerSettings.companyName} / {PlayerSettings.productName} {PlayerSettings.bundleVersion}");
            sb.AppendLine($"Save folder:     %USERPROFILE%\\AppData\\LocalLow\\{PlayerSettings.companyName}\\{PlayerSettings.productName}\\");
            sb.AppendLine("Scenes:          " + string.Join(", ", scenes));
            sb.AppendLine();
            sb.AppendLine("HOW TO PLAY");
            sb.AppendLine("  Extract the whole folder anywhere, then run TheNextContestant.exe (no Unity install needed).");
            sb.AppendLine("  Your progress saves automatically to the save folder above (profiles\\profile.json).");
            sb.AppendLine("  'Play - QA Classmate Playtest Profile.bat' starts a separate, labeled test profile with the debt at $0");
            sb.AppendLine("  and the Final Gauntlet unlocked. It never reads or writes your normal save.");
            sb.AppendLine("  'Play - Reset QA Classmate Playtest Profile.bat' resets only that test profile.");
            sb.AppendLine("  Quit from the Title screen (QUIT), or Alt+F4. Esc pauses during a run.");
            sb.AppendLine();
            sb.AppendLine("FILES");
            foreach (var f in Directory.GetFiles(outDir, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
            {
                string rel = f.Substring(outDir.Length).TrimStart('\\', '/').Replace('\\', '/');
                if (rel == "BUILD_INFO.txt") continue;
                sb.AppendLine($"  {new FileInfo(f).Length,12}  {rel}");
            }
            return sb.ToString();
        }

        /// <summary>Empty when the tracked working tree is clean and no project asset or open scene has unsaved edits.</summary>
        public static string UnsavedChanges()
        {
            var problems = new StringBuilder();
            string tree = Git("status --porcelain --untracked-files=no");
            if (tree.Length > 0) problems.Append("modified tracked files: ").Append(tree.Replace('\n', ';')).Append(". ");
            for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
            {
                var scene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                if (scene.isDirty) problems.Append("unsaved scene ").Append(scene.path).Append(". ");
            }
            foreach (var o in Resources.FindObjectsOfTypeAll<UnityEngine.Object>())
            {
                // Main assets only: transient sub-objects (e.g. a ThemeStyleSheet's inline sheets) can carry a dirty flag
                // with nothing to save.
                if (!EditorUtility.IsDirty(o) || !AssetDatabase.IsMainAsset(o)) continue;
                string path = AssetDatabase.GetAssetPath(o);
                if (path.StartsWith("Assets/", StringComparison.Ordinal)) problems.Append("unsaved asset ").Append(path).Append(". ");
            }
            return problems.ToString();
        }

        static string Git(string args)
        {
            try
            {
                var psi = new ProcessStartInfo("git", args)
                {
                    WorkingDirectory = Path.GetFullPath(Path.Combine(Application.dataPath, "..")),
                    RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true,
                };
                using var p = Process.Start(psi);
                string o = p.StandardOutput.ReadToEnd().Trim();
                p.WaitForExit();
                return o;
            }
            catch (Exception e) { return "unknown (" + e.Message + ")"; }
        }
    }
}
