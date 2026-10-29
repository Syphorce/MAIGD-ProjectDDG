using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;

namespace DeathDebt.Editor
{
    /// <summary>
    /// QA-002 Level 2 functional smoke test runner (Docs/Governance/QA-002_Gate_Validation_Levels.md).
    /// Runs one profile's smoke category in Play Mode and writes a compact report (Smoke_*.json + .txt) to the
    /// TestReportWriter folder. Wall time runs from this call until the Editor is back in Edit Mode, so Play Mode entry
    /// and teardown count against the 120 s budget. Optional fault injection for validating the harness.
    /// Usage (MCP): DeathDebt.Editor.SmokeTestRunner.Run("MovementLab", gate: "G6") or Death Debt > Tests > Smoke.
    /// </summary>
    [InitializeOnLoad]
    public static class SmokeTestRunner
    {
        public const float BudgetSeconds = 120f;
        public const string FaultEnv = "DD_SMOKE_FAULT";
        const string ActiveKey = "DeathDebt.Smoke.Active", DoneKey = "DeathDebt.Smoke.Done", StartKey = "DeathDebt.Smoke.Start";
        const string ProfileKey = "DeathDebt.Smoke.Profile", FaultKey = "DeathDebt.Smoke.Fault", GateKey = "DeathDebt.Smoke.Gate";
        const string ResultKey = "DeathDebt.Smoke.Result";

        /// <summary>Profile -> (test assembly, NUnit category). A null entry is a planned profile not yet implemented.</summary>
        static readonly Dictionary<string, (string assembly, string category)?> Profiles = new Dictionary<string, (string, string)?>
        {
            { "MovementLab", ("DeathDebt.Experimental.MovementLab.Tests", "Smoke.MovementLab") },
            { "MainArena", null }, // backlog (HCD 2026-10-28): Main Arena profile not built yet
        };

        /// <summary>True from Run until the report is written (survives the Play Mode domain reloads).</summary>
        public static bool IsRunning => SessionState.GetBool(ActiveKey, false);

        static SmokeTestRunner()
        {
            var api = ScriptableObject.CreateInstance<TestRunnerApi>();
            api.RegisterCallbacks(new Callbacks());
            EditorApplication.playModeStateChanged += change =>
            {
                if (change == PlayModeStateChange.EnteredEditMode && IsRunning && SessionState.GetBool(DoneKey, false)) WriteReport();
            };
        }

        [MenuItem("Death Debt/Tests/Smoke/Movement Lab")]
        static void RunMovementLab() => Run("MovementLab");

        [MenuItem("Death Debt/Tests/Smoke/Main Arena")]
        static void RunMainArena() => Run("MainArena");

        [MenuItem("Death Debt/Tests/Smoke/Fault Injection/Movement Lab - Block Lane")]
        static void RunFaultBlockLane() => Run("MovementLab", "BlockLane");

        [MenuItem("Death Debt/Tests/Smoke/Fault Injection/Movement Lab - No Floor Collider")]
        static void RunFaultNoFloor() => Run("MovementLab", "NoFloorCollider");

        /// <summary>Starts a smoke run. Returns false (with the reason logged) if it can't start.</summary>
        public static bool Run(string profile, string fault = null, string gate = null)
        {
            if (TestReportWriter.IsRunning || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogError("[Smoke] Refused: a test run or Play Mode session is already active.");
                return false;
            }
            for (int i = 0; i < EditorSceneManager.sceneCount; i++)
                if (EditorSceneManager.GetSceneAt(i).isDirty)
                {
                    Debug.LogError($"[Smoke] Refused: scene {EditorSceneManager.GetSceneAt(i).path} has unsaved changes.");
                    return false;
                }
            if (!Profiles.TryGetValue(profile, out var target))
            {
                Debug.LogError($"[Smoke] Unknown profile '{profile}'. Known: {string.Join(", ", Profiles.Keys)}");
                return false;
            }

            SessionState.SetBool(ActiveKey, true);
            SessionState.SetBool(DoneKey, false);
            SessionState.SetString(StartKey, DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
            SessionState.SetString(ProfileKey, profile);
            SessionState.SetString(FaultKey, fault ?? "");
            SessionState.SetString(GateKey, gate ?? "");
            SessionState.SetString(ResultKey, "");
            if (target == null)
            {
                // Not implemented yet: report NOT APPLICABLE, never PASS.
                SessionState.SetString(ResultKey, "NA|0|profile not yet implemented (backlog)");
                SessionState.SetBool(DoneKey, true);
                WriteReport();
                return true;
            }
            Environment.SetEnvironmentVariable(FaultEnv, string.IsNullOrEmpty(fault) ? null : fault);
            TestReportWriter.RunCategory(TestMode.PlayMode, target.Value.assembly, $"SmokeRunnerLog_{profile}", target.Value.category);
            return true;
        }

        class Callbacks : ICallbacks
        {
            public void RunStarted(ITestAdaptor testsToRun) { }
            public void TestStarted(ITestAdaptor test) { }
            public void TestFinished(ITestResultAdaptor result) { }

            public void RunFinished(ITestResultAdaptor result)
            {
                if (!IsRunning) return;
                var sb = new StringBuilder();
                sb.Append(result.TestStatus).Append('|').Append(result.Duration.ToString("F2", CultureInfo.InvariantCulture)).Append('|');
                int leaves = Collect(result, sb);
                if (leaves == 0) sb.Append("\nSMOKE-NOTE no smoke test found in the category");
                SessionState.SetString(ResultKey, sb.ToString());
                SessionState.SetBool(DoneKey, true);
                if (!EditorApplication.isPlayingOrWillChangePlaymode) WriteReport();
            }

            static int Collect(ITestResultAdaptor r, StringBuilder sb)
            {
                if (r.HasChildren)
                {
                    int n = 0;
                    foreach (var c in r.Children) n += Collect(c, sb);
                    return n;
                }
                if (!string.IsNullOrEmpty(r.Output))
                    foreach (var line in r.Output.Split('\n'))
                        if (line.StartsWith("SMOKE")) sb.Append('\n').Append(line.Trim());
                if (r.TestStatus == TestStatus.Failed && !string.IsNullOrEmpty(r.Message))
                    sb.Append("\nSMOKE-MESSAGE ").Append(r.Message.Trim().Split('\n')[0]);
                return 1;
            }
        }

        [Serializable]
        class Check { public string id, status, severity, what, detail; }

        [Serializable]
        class Report
        {
            public string gate, profile, fault, startedUtc, testStatus, result, recommendation, message;
            public float wallSeconds, testSeconds, budgetSeconds;
            public bool withinBudget, regressionDetected;
            public int passed, failed, info, notApplicable, notRun, blockingExceptions;
            public List<Check> checks = new List<Check>();
            public List<string> exceptions = new List<string>();
        }

        static void WriteReport()
        {
            Environment.SetEnvironmentVariable(FaultEnv, null);
            SessionState.SetBool(ActiveKey, false);
            var start = new DateTime(long.Parse(SessionState.GetString(StartKey, "0"), CultureInfo.InvariantCulture), DateTimeKind.Utc);
            var rep = new Report
            {
                gate = SessionState.GetString(GateKey, ""),
                profile = SessionState.GetString(ProfileKey, ""),
                fault = SessionState.GetString(FaultKey, ""),
                startedUtc = start.ToString("s", CultureInfo.InvariantCulture),
                wallSeconds = (float)(DateTime.UtcNow - start).TotalSeconds,
                budgetSeconds = BudgetSeconds,
            };
            var lines = SessionState.GetString(ResultKey, "").Split('\n');
            var head = lines[0].Split(new[] { '|' }, 3);
            rep.testStatus = head[0];
            rep.testSeconds = head.Length > 1 ? float.Parse(head[1], CultureInfo.InvariantCulture) : 0f;
            if (head.Length > 2 && head[2].Length > 0) rep.message = head[2];
            for (int i = 1; i < lines.Length; i++)
            {
                string l = lines[i];
                if (l.StartsWith("SMOKE-EXCEPTION ")) rep.exceptions.Add(l.Substring(16));
                else if (l.StartsWith("SMOKE-MESSAGE ") || l.StartsWith("SMOKE-NOTE ")) rep.message = (rep.message == null ? "" : rep.message + " / ") + l.Substring(l.IndexOf(' ') + 1);
                else if (l.StartsWith("SMOKE ") && !l.StartsWith("SMOKE-"))
                {
                    // SMOKE <id> <status> <severity> <what> | <detail>
                    var parts = l.Split(new[] { ' ' }, 5);
                    if (parts.Length < 5) continue;
                    int bar = parts[4].IndexOf(" | ", StringComparison.Ordinal);
                    rep.checks.Add(new Check
                    {
                        id = parts[1], status = parts[2], severity = parts[3],
                        what = bar >= 0 ? parts[4].Substring(0, bar) : parts[4],
                        detail = bar >= 0 ? parts[4].Substring(bar + 3) : "",
                    });
                }
            }
            foreach (var c in rep.checks)
            {
                if (c.status == "PASS") rep.passed++;
                else if (c.status == "FAIL") rep.failed++;
                else if (c.status == "INFO") rep.info++;
                else if (c.status == "NA") rep.notApplicable++;
                else rep.notRun++;
            }
            rep.blockingExceptions = rep.exceptions.Count;
            rep.withinBudget = rep.wallSeconds <= BudgetSeconds;
            rep.regressionDetected = rep.failed > 0;

            if (rep.testStatus == "NA") { rep.result = "NOT APPLICABLE"; rep.recommendation = "n/a (no coverage; not a PASS)"; }
            else if (rep.checks.Count == 0) { rep.result = "INCONCLUSIVE"; rep.recommendation = "Escalate"; }
            else if (rep.failed > 0 || rep.notRun > 0 || rep.blockingExceptions > 0 || rep.testStatus == "Failed") { rep.result = "FAIL"; rep.recommendation = "Fix"; }
            else if (rep.testStatus != "Passed" || !rep.withinBudget) { rep.result = "INCONCLUSIVE"; rep.recommendation = "Escalate"; }
            else { rep.result = "PASS"; rep.recommendation = "Accept"; }

            string dir = EditorPrefs.GetString(TestReportWriter.DirPrefKey, "");
            if (string.IsNullOrEmpty(dir)) dir = Application.temporaryCachePath;
            Directory.CreateDirectory(dir);
            string stem = $"Smoke_{rep.profile}{(rep.fault.Length > 0 ? "_FAULT_" + rep.fault : "")}_{DateTime.Now:yyyyMMdd_HHmmss}";
            File.WriteAllText(Path.Combine(dir, stem + ".json"), JsonUtility.ToJson(rep, true));
            File.WriteAllText(Path.Combine(dir, stem + ".txt"), Summary(rep));
            Debug.Log($"[Smoke] {rep.profile}{(rep.fault.Length > 0 ? " FAULT " + rep.fault : "")}: {rep.result} pass={rep.passed} fail={rep.failed} info={rep.info} na={rep.notApplicable} notrun={rep.notRun} exceptions={rep.blockingExceptions} wall={rep.wallSeconds:F1}s -> {Path.Combine(dir, stem)}.txt");
        }

        /// <summary>The QA-002 routine report fields; details only for checks that didn't pass.</summary>
        static string Summary(Report r)
        {
            var sb = new StringBuilder();
            if (r.fault.Length > 0) sb.AppendLine($"FAULT-INJECTION RUN: {r.fault} (a FAIL is the expected outcome)");
            sb.AppendLine($"Gate: {(r.gate.Length > 0 ? r.gate : "(not set)")}");
            sb.AppendLine($"Test profile: {r.profile}");
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "Duration: {0:F1} s wall (budget {1:F0} s, {2}); test body {3:F1} s",
                r.wallSeconds, r.budgetSeconds, r.withinBudget ? "within" : "EXCEEDED", r.testSeconds));
            sb.AppendLine($"Result: {r.result}");
            sb.AppendLine($"Assertions: {r.passed} passed / {r.failed} failed / {r.notApplicable} not applicable / {r.info} info / {r.notRun} not run");
            sb.AppendLine($"Blocking exceptions: {r.blockingExceptions}");
            sb.AppendLine($"Regression detected: {(r.regressionDetected ? "Yes" : "No")}");
            var limits = r.checks.FindAll(c => c.status == "INFO" || c.status == "NA").ConvertAll(c => $"{c.id} {c.status}");
            sb.AppendLine($"Coverage limitations: {(limits.Count > 0 ? string.Join(", ", limits) + " (see below)" : r.testStatus == "NA" ? "profile not implemented" : "none recorded in this run")}");
            sb.AppendLine($"Recommendation: {r.recommendation}");
            foreach (var c in r.checks)
                if (c.status != "PASS") sb.AppendLine($"  {c.status} {c.id} [{c.severity}] {c.what} | {c.detail}");
            foreach (var e in r.exceptions) sb.AppendLine("  EXCEPTION " + e);
            if (!string.IsNullOrEmpty(r.message)) sb.AppendLine("  Note: " + r.message);
            return sb.ToString();
        }
    }
}
