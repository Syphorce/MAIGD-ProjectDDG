using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DeathDebt.Experimental.CourseKit.Editor
{
    public sealed class CourseCheckReport
    {
        public string scenePath;
        public List<ValidationIssue> issues = new List<ValidationIssue>();
        public int errors, warnings, moduleCount, pieceCount;
        public string text;
    }

    /// <summary>
    /// Reports problems in a hand-built course. It reads the active scene and never changes it
    /// (no generating, placing or fixing).
    /// </summary>
    public static class CourseAuthoringCheck
    {
        const float MaxSeam = 1.0f;
        const float OverlapTolerance = 0.25f;
        // Socket probe: a capsule-sized sphere one metre above the socket, so the floor itself does not count.
        const float ProbeHeight = 1.0f;
        const float ProbeRadius = 0.3f;

        [MenuItem("Death Debt/Course Kit/Validate Active Course")]
        static void ValidateMenu()
        {
            var report = Run();
            string summary = "Course authoring check: " + report.errors + " error(s), " + report.warnings + " warning(s), "
                             + report.moduleCount + " module(s), " + report.pieceCount + " piece(s).";
            if (report.errors > 0) Debug.LogError(summary + "\n" + report.text);
            else if (report.warnings > 0) Debug.LogWarning(summary + "\n" + report.text);
            else Debug.Log(summary + "\n" + report.text);

            try
            {
                string file = Path.Combine(ReportFolder(), "CourseAuthoringCheck_" + SafeName(SceneName()) + ".txt");
                File.WriteAllText(file, report.text, new UTF8Encoding(false));
                Debug.Log("Course authoring check written to " + file);
            }
            catch (Exception e)
            {
                Debug.LogWarning("Could not write the authoring check report: " + e.Message);
            }
        }

        public static CourseCheckReport Run()
        {
            var scene = SceneManager.GetActiveScene();
            var report = new CourseCheckReport { scenePath = scene.path };

            var modules = new List<CourseModule>();
            foreach (var m in UnityEngine.Object.FindObjectsByType<CourseModule>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (m.gameObject.scene == scene) modules.Add(m);
            modules.Sort((a, b) => a.order.CompareTo(b.order));

            var pieces = new List<CoursePiece>();
            foreach (var p in UnityEngine.Object.FindObjectsByType<CoursePiece>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (p.gameObject.scene == scene) pieces.Add(p);

            report.moduleCount = modules.Count;
            report.pieceCount = pieces.Count;

            // Edit Mode does not push moved transforms to the physics scene by itself.
            Physics.SyncTransforms();
            Func<Vector3, bool> blocked = p =>
                Physics.CheckSphere(p + Vector3.up * ProbeHeight, ProbeRadius, ~0, QueryTriggerInteraction.Ignore);

            var snapshots = new List<ModuleSnapshot>(modules.Count);
            foreach (var m in modules) snapshots.Add(m.ToSnapshot(blocked));
            report.issues.AddRange(CourseValidation.Validate(snapshots, MaxSeam, OverlapTolerance));

            CheckRun(report, scene);
            CheckPieces(report, pieces);
            CheckModules(report, modules);

            report.errors = CourseValidation.Count(report.issues, CourseValidation.Error);
            report.warnings = CourseValidation.Count(report.issues, CourseValidation.Warning);
            report.text = Format(report);
            return report;
        }

        public static string Format(CourseCheckReport r)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Course authoring check");
            sb.AppendLine("Scene: " + (string.IsNullOrEmpty(r.scenePath) ? "(unsaved scene)" : r.scenePath));
            sb.AppendLine("Modules: " + r.moduleCount + "   Pieces: " + r.pieceCount);
            sb.AppendLine("Result: " + r.errors + " error(s), " + r.warnings + " warning(s)");
            sb.AppendLine();
            if (r.issues.Count == 0)
            {
                sb.AppendLine("No issues found.");
                return sb.ToString();
            }
            // Errors first, so the list reads top-down by importance.
            foreach (var i in r.issues) if (i.severity == CourseValidation.Error) sb.AppendLine(i.ToString());
            foreach (var i in r.issues) if (i.severity != CourseValidation.Error) sb.AppendLine(i.ToString());
            return sb.ToString();
        }

        // ---- Checks the pure-C# validator cannot do ----------------------------------------------------
        static void CheckRun(CourseCheckReport report, Scene scene)
        {
            var runs = new List<CourseRun>();
            foreach (var r in UnityEngine.Object.FindObjectsByType<CourseRun>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (r.gameObject.scene == scene) runs.Add(r);

            if (runs.Count == 0) { Add(report, CourseValidation.Error, "NO_COURSE_RUN", null, "The scene has no CourseRun."); return; }
            if (runs.Count > 1) Add(report, CourseValidation.Error, "MULTIPLE_COURSE_RUN", null, "The scene has " + runs.Count + " CourseRun components; only one may exist.");

            var run = runs[0];
            if (run.ruleset == null) Add(report, CourseValidation.Error, "RUN_NO_RULESET", null, "CourseRun has no ruleset.");
            if (run.actor == null) Add(report, CourseValidation.Error, "RUN_NO_ACTOR", null, "CourseRun has no actor.");
            if (run.startZone == null) Add(report, CourseValidation.Error, "RUN_NO_START_ZONE", null, "CourseRun has no start zone.");
            if (run.finishZone == null) Add(report, CourseValidation.Error, "RUN_NO_FINISH_ZONE", null, "CourseRun has no finish zone.");

            if (run.checkpoints == null || run.checkpoints.Length == 0)
            {
                Add(report, CourseValidation.Error, "RUN_NO_CHECKPOINTS", null, "CourseRun has no checkpoints.");
                return;
            }
            var orders = new HashSet<int>();
            for (int i = 0; i < run.checkpoints.Length; i++)
            {
                var cp = run.checkpoints[i];
                if (cp == null) { Add(report, CourseValidation.Error, "RUN_NULL_CHECKPOINT", null, "CourseRun checkpoint " + i + " is empty."); continue; }
                if (!orders.Add(cp.order))
                    Add(report, CourseValidation.Error, "RUN_DUPLICATE_ORDER", null, "Checkpoint '" + cp.name + "' repeats order " + cp.order + ". Progress would be ambiguous.");
            }
        }

        static void CheckPieces(CourseCheckReport report, List<CoursePiece> pieces)
        {
            var ids = new Dictionary<string, CoursePiece>(StringComparer.Ordinal);
            foreach (var p in pieces)
            {
                string moduleId = OwningModuleId(p);

                string problem = SafeValidate(p);
                if (!string.IsNullOrEmpty(problem))
                    Add(report, CourseValidation.Error, "PIECE_CONFIG", moduleId, HierarchyPath(p.transform) + " (" + p.GetType().Name + "): " + problem);

                if (string.IsNullOrEmpty(p.pieceId)) continue;
                CoursePiece first;
                if (ids.TryGetValue(p.pieceId, out first))
                    Add(report, CourseValidation.Error, "DUPLICATE_PIECE_ID", moduleId, "pieceId '" + p.pieceId + "' is used by " + HierarchyPath(first.transform) + " and " + HierarchyPath(p.transform) + ".");
                else
                    ids[p.pieceId] = p;
            }
        }

        static void CheckModules(CourseCheckReport report, List<CourseModule> modules)
        {
            foreach (var m in modules)
            {
                string id = string.IsNullOrEmpty(m.moduleId) ? m.name : m.moduleId;

                foreach (var t in m.GetComponentsInChildren<Transform>(true))
                {
                    int missing = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject);
                    if (missing > 0)
                        Add(report, CourseValidation.Error, "MISSING_SCRIPT", id, HierarchyPath(t) + " has " + missing + " missing script(s).");
                }

                bool noPieces = m.pieces == null || m.pieces.Length == 0;
                if (noPieces && string.IsNullOrWhiteSpace(m.designNotes))
                    Add(report, CourseValidation.Warning, "EMPTY_MODULE", id, "No pieces and no design note. An empty lane is fine, but say so in the design notes.");
            }
        }

        // ---- Helpers (shared with the exporter) ----------------------------------------------------------
        static void Add(CourseCheckReport report, string severity, string code, string moduleId, string message)
        {
            report.issues.Add(new ValidationIssue { severity = severity, code = code, moduleId = moduleId, message = message });
        }

        /// <summary>A piece must never be able to break the check itself.</summary>
        static string SafeValidate(CoursePiece piece)
        {
            try { return piece.ValidateConfiguration(); }
            catch (Exception e) { return "ValidateConfiguration threw " + e.GetType().Name; }
        }

        static string OwningModuleId(CoursePiece p)
        {
            var m = p.GetComponentInParent<CourseModule>(true);
            return m == null ? null : (string.IsNullOrEmpty(m.moduleId) ? m.name : m.moduleId);
        }

        internal static string HierarchyPath(Transform t)
        {
            if (t == null) return "(none)";
            var sb = new StringBuilder(t.name);
            for (var p = t.parent; p != null; p = p.parent) sb.Insert(0, p.name + "/");
            return sb.ToString();
        }

        internal static string SceneName()
        {
            string n = SceneManager.GetActiveScene().name;
            return string.IsNullOrEmpty(n) ? "Untitled" : n;
        }

        internal static string SafeName(string s)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s;
        }

        /// <summary>Test-report folder if configured, else Library/CourseKit. Never under Assets.</summary>
        internal static string ReportFolder()
        {
            string dir = EditorPrefs.GetString("DeathDebt.TestReportDir", "");
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Library", "CourseKit"));
            Directory.CreateDirectory(dir);
            return dir;
        }
    }
}
