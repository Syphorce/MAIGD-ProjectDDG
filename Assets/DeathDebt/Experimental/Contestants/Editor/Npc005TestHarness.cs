using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants.Editor
{
    /// <summary>
    /// TNC-NPC-005 QA-003 corrective action (replaces the synchronous TestRunnerApi call that stalled 970 s in NPC-004).
    /// <para><b>Start</b> returns at once: it launches an ASYNCHRONOUS run and writes a status file. A watchdog on
    /// <see cref="EditorApplication.update"/> covers the whole invocation from launch: if the run has not FINISHED by the deadline
    /// (not started, still initialising, or running), it cancels the run (<see cref="TestRunnerApi.CancelTestRun"/>), leaves Play Mode
    /// if a test entered it, and writes TIMEOUT (never PASS). While waiting it pumps <see cref="EditorApplication.delayCall"/> and
    /// queues player-loop updates, because an unfocused Editor does not run delayed calls (the cause of the NPC-004 stall: an
    /// unfocused Editor never started the run). The caller polls the status file with its own wall-clock timeout (≤ 300 s), so the
    /// recorded duration is the full invocation (launch → result), not only the test time.</para>
    /// <para>Status file: <c>&lt;dir&gt;/&lt;runId&gt;.status.txt</c> — first line LAUNCHED / RUNNING / PASS / FAIL / TIMEOUT / ERROR,
    /// then counts and wall seconds.</para>
    /// <para>Limit: a test that blocks the main thread without yielding cannot be interrupted in-process; the caller's watchdog then
    /// reports TIMEOUT and the Editor must be restarted (documented recovery). Cooperative stalls (coroutines, waiting) are cancelled.</para>
    /// </summary>
    public static class Npc005TestHarness
    {
        public const string DefaultDir = @"D:\3 - MAIGD\MAIGD-ProjectDDG-logs\TNC-NPC-005_2026-11-28\test-results\harness";
        const string PrefKey = "DeathDebt.NPC005.Harness";

        static string runId, dir, guid;
        static double launchedAt, deadline;
        static bool active, started;
        static TestRunnerApi api;
        static Callbacks callbacks;
        static int pass, fail, skip;
        static readonly StringBuilder failures = new StringBuilder();
        static readonly System.Collections.Generic.HashSet<string> seen = new System.Collections.Generic.HashSet<string>();

        public static string StatusPath(string id, string d = null) => Path.Combine(d ?? DefaultDir, id + ".status.txt");

        /// <summary>Launches an async EditMode run of the given test names (full names, or a prefix filter via groupNames regex) and returns at once.</summary>
        public static string Start(string id, string[] testNames, string[] groupNames, float timeoutSeconds, string outDir = null)
        {
            if (active) return "REFUSED: a harness run is already active (" + runId + ")";
            if (timeoutSeconds <= 0f || timeoutSeconds > 290f) return "REFUSED: timeout must be in (0, 290] s (QA-003: ≤ 300 s per invocation including polling)";
            runId = id; dir = outDir ?? DefaultDir;
            Directory.CreateDirectory(dir);
            pass = fail = skip = 0; failures.Clear(); seen.Clear(); started = false;
            launchedAt = EditorApplication.timeSinceStartup;
            deadline = launchedAt + timeoutSeconds;
            Write("LAUNCHED", $"timeout {timeoutSeconds:0} s; filter tests [{string.Join(", ", testNames ?? new string[0])}] groups [{string.Join(", ", groupNames ?? new string[0])}]");
            api = ScriptableObject.CreateInstance<TestRunnerApi>();
            callbacks = new Callbacks(id); // per-run owner: callback sets left registered by earlier runs ignore this run
            api.RegisterCallbacks(callbacks);
            var filter = new Filter { testMode = TestMode.EditMode, testNames = testNames, groupNames = groupNames };
            active = true;
            EditorApplication.update -= Watch;
            EditorApplication.update += Watch;
            try { guid = api.Execute(new ExecutionSettings(filter) { runSynchronously = false }); }
            catch (Exception e) { Finish("ERROR", "launch threw: " + e.Message); return "ERROR " + e.Message; }
            return $"LAUNCHED {runId} guid {guid}; poll {StatusPath(runId, dir)}";
        }

        static void Watch()
        {
            if (!active) { EditorApplication.update -= Watch; return; }
            // Keep an unfocused Editor moving: run pending delayed calls (the async run starts from one) and tick the player loop.
            var dc = EditorApplication.delayCall;
            if (dc != null) { EditorApplication.delayCall = null; try { dc(); } catch (Exception e) { Debug.LogException(e); } }
            EditorApplication.QueuePlayerLoopUpdate();
            if (EditorApplication.timeSinceStartup < deadline) return;
            // Deadline: cancel whatever state the invocation is in.
            bool cancelled = false;
            try { if (!string.IsNullOrEmpty(guid)) cancelled = TestRunnerApi.CancelTestRun(guid); } catch (Exception e) { Debug.LogWarning("[NPC005 harness] cancel threw: " + e.Message); }
            if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
            Finish("TIMEOUT", $"{(started ? "run started but did not finish" : "run never started")}; cancel {(cancelled ? "accepted" : "not accepted / nothing to cancel")}; passed so far {pass}, failed {fail}");
        }

        static void Finish(string status, string detail)
        {
            if (!active) return;
            active = false;
            EditorApplication.update -= Watch;
            try { if (api != null && callbacks != null) api.UnregisterCallbacks(callbacks); } catch { }
            Write(status, detail);
            Debug.Log($"[NPC005 harness] {runId}: {status} — {detail}");
        }

        static void Write(string status, string detail)
        {
            double wall = EditorApplication.timeSinceStartup - launchedAt;
            var text = $"{status}\nrun {runId}\nwall {wall:0.00} s (from launch)\npassed {pass} failed {fail} skipped {skip}\n{detail}\n{failures}";
            try { File.WriteAllText(StatusPath(runId, dir), text); } catch (Exception e) { Debug.LogWarning("[NPC005 harness] write failed: " + e.Message); }
        }

        class Callbacks : ICallbacks
        {
            readonly string owner;
            public Callbacks(string owner) { this.owner = owner; }
            bool Mine => active && owner == runId;
            public void RunStarted(ITestAdaptor testsToRun) { if (!Mine) return; started = true; Write("RUNNING", $"{testsToRun.TestCaseCount} test case(s)"); }
            public void RunFinished(ITestResultAdaptor result)
            {
                if (!Mine) return;
                string status = fail > 0 ? "FAIL" : pass > 0 ? "PASS" : "FAIL";
                Finish(status, $"result {result.TestStatus}; duration {result.Duration:0.00} s (test time)" + (pass + fail == 0 ? "; NO TESTS RAN" : ""));
            }
            public void TestStarted(ITestAdaptor test) { }
            public void TestFinished(ITestResultAdaptor result)
            {
                if (!Mine || result.HasChildren || !seen.Add(result.FullName)) return;
                if (result.TestStatus == TestStatus.Passed) pass++;
                else if (result.TestStatus == TestStatus.Failed) { fail++; failures.AppendLine($"FAIL {result.FullName}: {result.Message}"); }
                else skip++;
            }
        }
    }
}
