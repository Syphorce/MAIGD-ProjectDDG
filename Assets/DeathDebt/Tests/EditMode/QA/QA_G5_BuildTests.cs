using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Build.Player;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DeathDebt.Tests.QA
{
    /// <summary>
    /// Independent QA (G5, Release Candidate Stabilization, workstream E: release-build hygiene), Unity EditMode.
    /// Derived from the HCD G5 authorization (non-development Release Candidate: no QA keys, no DEV journey drivers, the
    /// required scene only, unused SampleScene removed from the build, identity DeathDebtCapstone/DeathDebt, builds go
    /// outside the repository). Read-only: no asset, setting or scene is saved; the arena scene is opened additively only
    /// when it is not already loaded and is closed again without saving. No player build is run. G5E09 compiles the player
    /// scripts (no player build) into a temp folder outside the repo.
    /// </summary>
    public class QA_G5_BuildTests
    {
        const string ArenaScene = "Assets/DeathDebt/Scenes/Experimental Scenes/Exp1B_Arena.unity";
        const string SampleScene = "Assets/Scenes/SampleScene.unity";
        const string DevGuard = "#if DEVELOPMENT_BUILD || UNITY_EDITOR";
        static readonly string[] DevDrivers = { "DevJourneyRunner", "DevSmokeRunner", "DevNormalRulesRunner" };

        static string ProjectRoot { get { return Path.GetFullPath(Path.Combine(Application.dataPath, "..")); } }
        static string Diagnostics { get { return Path.Combine(Application.dataPath, "DeathDebt", "Scripts", "Runtime", "Diagnostics"); } }
        static string RuntimeScripts { get { return Path.Combine(Application.dataPath, "DeathDebt", "Scripts", "Runtime"); } }

        // ------------------------------------------------------------------ build content / identity

        [Test]
        public void G5E01_BuildSettings_ExactlyTheArenaScene_Enabled_NoSampleScene_EntryValid()
        {
            var all = EditorBuildSettings.scenes;
            var enabled = all.Where(s => s.enabled).Select(s => s.path).ToArray();
            CollectionAssert.AreEqual(new[] { ArenaScene }, enabled, "the build contains exactly the required scene");
            Assert.IsFalse(all.Any(s => string.Equals(s.path, SampleScene, StringComparison.OrdinalIgnoreCase)),
                "the unused SampleScene is not listed in the build settings (not even disabled)");
            Assert.AreEqual(1, all.Length, "no disabled leftovers in the scene list: " + string.Join(", ", all.Select(s => s.path + (s.enabled ? "" : " (disabled)"))));
            var arena = all[0];
            Assert.IsTrue(File.Exists(Path.Combine(ProjectRoot, arena.path)), "scene file exists: " + arena.path);
            Assert.AreEqual(AssetDatabase.AssetPathToGUID(arena.path), arena.guid.ToString(), "build entry GUID matches the scene asset");
        }

        [Test]
        public void G5E02_PlayerIdentity_DeathDebtCapstone_DeathDebt()
        {
            Assert.AreEqual("Team Soup LLC", PlayerSettings.companyName); // TNC-FINAL-001 A01: HCD identity change
            Assert.AreEqual("The Next Contestant", PlayerSettings.productName); // TNC-FINAL-001 A01
        }

        [Test]
        public void G5E03_ArenaScene_NoMissingScripts_NoDevDriverPlacedInScene()
        {
            var existing = SceneManager.GetSceneByPath(ArenaScene);
            bool openedHere = !(existing.IsValid() && existing.isLoaded);
            var scene = openedHere ? EditorSceneManager.OpenScene(ArenaScene, OpenSceneMode.Additive) : existing;
            try
            {
                Assert.IsTrue(scene.IsValid() && scene.isLoaded, "scene loaded");
                int missing = 0, objects = 0;
                var missingAt = new List<string>();
                var devAt = new List<string>();
                foreach (var root in scene.GetRootGameObjects())
                    foreach (var t in root.GetComponentsInChildren<Transform>(true))
                    {
                        objects++;
                        int n = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject);
                        if (n > 0) { missing += n; missingAt.Add(HierarchyPath(t) + " x" + n); }
                        foreach (var mb in t.GetComponents<MonoBehaviour>())
                            if (mb != null && DevDrivers.Contains(mb.GetType().Name)) devAt.Add(HierarchyPath(t) + " : " + mb.GetType().Name);
                    }
                Assert.Greater(objects, 0, "scene has objects");
                Assert.AreEqual(0, missing, "missing-script components: " + string.Join("; ", missingAt));
                // A DEV-only driver placed in the scene would become a missing script in the non-development player.
                CollectionAssert.IsEmpty(devAt, "DEV drivers must be created at runtime by their flag, never placed in the scene");
            }
            finally
            {
                if (openedHere && scene.IsValid()) EditorSceneManager.CloseScene(scene, true);
            }
        }

        static string HierarchyPath(Transform t)
        {
            var sb = new StringBuilder(t.name);
            for (var p = t.parent; p != null; p = p.parent) sb.Insert(0, p.name + "/");
            return sb.ToString();
        }

        // ------------------------------------------------------------------ DEV/QA code excluded from the release player

        /// <summary>The whole file (after leading comments) sits inside one DEVELOPMENT_BUILD || UNITY_EDITOR block with no #else/#elif branch.</summary>
        static void AssertWholeFileDevOnly(string file)
        {
            Assert.IsTrue(File.Exists(file), "missing " + file);
            var lines = File.ReadAllLines(file).Select(l => l.Trim()).ToList();
            Func<string, bool> code = l => l.Length > 0 && !l.StartsWith("//", StringComparison.Ordinal);
            int first = lines.FindIndex(l => code(l));
            int last = lines.FindLastIndex(l => code(l));
            string name = Path.GetFileName(file);
            Assert.GreaterOrEqual(first, 0, name + " is empty");
            Assert.AreEqual(DevGuard, lines[first], name + ": first code line must be the DEV guard");
            int depth = 0, close = -1;
            for (int i = first; i < lines.Count && close < 0; i++)
            {
                string l = lines[i];
                if (l.StartsWith("#if", StringComparison.Ordinal)) depth++;
                else if (l.StartsWith("#endif", StringComparison.Ordinal)) { depth--; if (depth == 0) close = i; }
                else if (depth == 1 && (l.StartsWith("#else", StringComparison.Ordinal) || l.StartsWith("#elif", StringComparison.Ordinal)))
                    Assert.Fail(name + ": the DEV guard has an #else/#elif branch at line " + (i + 1) + " that would compile into the release player");
            }
            Assert.AreEqual(last, close, name + ": the DEV guard's #endif must be the last code line (nothing outside the guard)");
        }

        [Test]
        public void G5E04_DevDrivers_WhollyInsideDevelopmentOrEditorGuard()
        {
            foreach (var d in DevDrivers) AssertWholeFileDevOnly(Path.Combine(Diagnostics, d + ".cs"));
        }

        [Test]
        public void G5E05_HazardQASpawner_DisablesItselfOutsideDebugBuilds_BeforeAnyKeyIsRead()
        {
            string src = File.ReadAllText(Path.Combine(RuntimeScripts, "Hazards", "HazardQASpawner.cs"));
            var awake = Regex.Match(src, @"void\s+Awake\s*\(\s*\)\s*\{(?<body>[^}]*)\}", RegexOptions.Singleline);
            Assert.IsTrue(awake.Success, "HazardQASpawner has an Awake");
            StringAssert.IsMatch(@"if\s*\(\s*!\s*Debug\.isDebugBuild\s*\)\s*enabled\s*=\s*false\s*;", awake.Groups["body"].Value,
                "Awake disables the QA keys when !Debug.isDebugBuild");
            // Keys are read only in Update (which a disabled component never receives) - not in Awake/OnEnable/Start.
            foreach (var m in new[] { "OnEnable", "Start", "Awake" })
            {
                var body = Regex.Match(src, @"void\s+" + m + @"\s*\(\s*\)\s*\{(?<body>[^}]*)\}", RegexOptions.Singleline);
                if (body.Success) StringAssert.DoesNotContain("Key.", body.Groups["body"].Value, m + " must not read QA keys");
            }
        }

        [Test]
        public void G5E06_OnlyDevCodeOrTheQaSpawnerEverSetsInvulnerability()
        {
            var writers = Directory.GetFiles(RuntimeScripts, "*.cs", SearchOption.AllDirectories)
                .Where(f => Regex.IsMatch(File.ReadAllText(f), @"\bInvulnerable\s*=(?![=>])"))
                .ToList();
            foreach (var f in writers)
            {
                string name = Path.GetFileName(f);
                if (name == "HazardQASpawner.cs") continue; // self-disabled outside debug builds (G5E05)
                Assert.IsTrue(DevDrivers.Any(d => name == d + ".cs"),
                    "QA invulnerability is set in " + f + ", which is neither a DEV driver nor the self-disabling QA spawner");
                AssertWholeFileDevOnly(f);
            }
        }

        /// <summary>
        /// The non-development player's scripts compile (no DEVELOPMENT_BUILD define) and the DEV drivers are not in them;
        /// Editor and test assemblies are not part of the player. Compiles scripts only (no player build), into a temp folder.
        /// </summary>
        [Test, Timeout(600000), Category("G5Slow")]
        public void G5E09_ReleasePlayerScripts_CompileWithoutDevDefines_DevDriversExcluded()
        {
            string outDir = Path.Combine(Path.GetTempPath(), "qa_g5_playerscripts_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(outDir);
            try
            {
                var settings = new ScriptCompilationSettings
                {
                    target = BuildTarget.StandaloneWindows64,
                    group = BuildTargetGroup.Standalone,
                    options = ScriptCompilationOptions.None,
                };
                var result = PlayerBuildInterface.CompilePlayerScripts(settings, outDir);
                var asms = result.assemblies.ToList();
                CollectionAssert.Contains(asms, "DeathDebt.Runtime.dll", "release player scripts compiled: " + string.Join(", ", asms));
                CollectionAssert.Contains(asms, "DeathDebt.Core.dll");
                foreach (var editorOnly in new[] { "DeathDebt.Editor.dll", "DeathDebt.Tests.EditMode.dll", "DeathDebt.Tests.PlayMode.dll" })
                    CollectionAssert.DoesNotContain(asms, editorOnly, editorOnly + " must not be part of the player");

                byte[] runtime = File.ReadAllBytes(Path.Combine(outDir, "DeathDebt.Runtime.dll"));
                Assert.IsTrue(Contains(runtime, "HazardQASpawner"), "sanity: type names are found in the compiled assembly");
                foreach (var dll in Directory.GetFiles(outDir, "DeathDebt*.dll"))
                {
                    byte[] bytes = File.ReadAllBytes(dll);
                    foreach (var d in DevDrivers)
                        Assert.IsFalse(Contains(bytes, d), d + " is compiled into the release player (" + Path.GetFileName(dll) + ")");
                }
            }
            finally
            {
                try { Directory.Delete(outDir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }

        static bool Contains(byte[] haystack, string ascii)
        {
            byte[] n = Encoding.ASCII.GetBytes(ascii);
            for (int i = 0; i + n.Length <= haystack.Length; i++)
            {
                int j = 0;
                while (j < n.Length && haystack[i + j] == n[j]) j++;
                if (j == n.Length) return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ ReleaseBuilder

        static string ReleaseBuilderSource()
        {
            return File.ReadAllText(Path.Combine(Application.dataPath, "DeathDebt", "Scripts", "Editor", "ReleaseBuilder.cs"));
        }

        [Test]
        public void G5E07_ReleaseBuilder_RefusesOutputInsideTheRepository_BeforeTouchingAnything()
        {
            // Precondition (source order): the guard must come before any delete/create/build, otherwise calling Build below
            // could delete or build. If this fails, Build is NOT invoked.
            string src = ReleaseBuilderSource();
            int b = src.IndexOf("public static BuildReport Build(", StringComparison.Ordinal);
            Assert.GreaterOrEqual(b, 0, "ReleaseBuilder.Build(outDir, buildId, development) exists");
            string body = src.Substring(b);
            int guard = body.IndexOf("throw new ArgumentException", StringComparison.Ordinal);
            Assert.GreaterOrEqual(guard, 0, "Build has an ArgumentException guard");
            foreach (var op in new[] { "Directory.Delete", "Directory.CreateDirectory", "BuildPipeline.BuildPlayer" })
            {
                int at = body.IndexOf(op, StringComparison.Ordinal);
                Assert.IsTrue(at < 0 || guard < at, "the repository guard must precede " + op);
            }
            StringAssert.Contains("OrdinalIgnoreCase", body.Substring(0, guard), "the guard compares paths case-insensitively");

            // Behaviour: non-existent probe folders inside the repo (Unity's Temp folder), by several spellings.
            string probe = Path.Combine(ProjectRoot, "Temp", "qa_g5_releasebuilder_probe_" + Guid.NewGuid().ToString("N"));
            var spellings = new[]
            {
                probe,
                probe.ToUpperInvariant(),
                Path.Combine(ProjectRoot, "Temp", "..", "Temp", Path.GetFileName(probe) + "_dots"),
                Path.Combine(ProjectRoot, "Assets", "..", "Temp", Path.GetFileName(probe) + "_assets"),
            };
            try
            {
                foreach (var dir in spellings)
                {
                    Assert.Throws<ArgumentException>(() => global::DeathDebt.Editor.ReleaseBuilder.Build(dir, "qa-g5-probe", false),
                        "output inside the repository must be refused: " + dir);
                    Assert.IsFalse(Directory.Exists(dir), "nothing created for a refused output: " + dir);
                }
            }
            finally
            {
                foreach (var dir in spellings) if (Directory.Exists(dir)) try { Directory.Delete(dir, true); } catch (IOException) { }
            }
        }

        [Test]
        public void G5E08_ReleaseCandidate_IsANonDevelopmentWindowsX64Player()
        {
            string src = ReleaseBuilderSource();
            StringAssert.IsMatch(@"development\s*\?\s*BuildOptions\.Development\s*:\s*BuildOptions\.None", src,
                "the Release Candidate (development=false) builds with BuildOptions.None");
            StringAssert.IsMatch(@"static\s+void\s+BuildReleaseMenu\s*\(\s*\)\s*=>\s*BuildMenu\s*\(\s*false\s*\)", src,
                "the Release Candidate menu builds a non-development player");
            StringAssert.Contains("BuildTarget.StandaloneWindows64", src);
            StringAssert.Contains("EditorBuildSettings.scenes.Where(s => s.enabled)", src, "the build uses the enabled build-settings scenes (G5E01)");
        }
    }
}
