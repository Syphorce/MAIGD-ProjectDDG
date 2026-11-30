using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants.Editor
{
    /// <summary>
    /// TNC-NPC-006 Addendum 01 QA tooling: runs a queue of SCRIPTED full-competition journeys, one Play session each
    /// (launch → Play → seeded population → journey probe with its own watchdog → exit Play → next). Every run is its own invocation
    /// under the journey watchdog (≤ 285 s real, QA-003); the runner adds a hard stop at watchdog + 25 s. State lives in SessionState so it
    /// survives the domain reload of entering Play Mode. Status: <see cref="StatusFile"/>. Never saves assets beyond the launch fields.
    /// </summary>
    [InitializeOnLoad]
    public static class Npc006BatchRunner
    {
        const string K = "npc006.batch.";
        const string DefaultStatusFile = @"D:\3 - MAIGD\MAIGD-ProjectDDG-logs\TNC-NPC-006_2026-11-28\addendum\runs\BATCH_status.txt";
        /// <summary>TNC-A7 CAND2: per-machine EditorPref "TNC.BatchStatusFile" overrides the NPC-006 default (QA tool only).</summary>
        public static string StatusFile { get { var p = EditorPrefs.GetString("TNC.BatchStatusFile", ""); return string.IsNullOrEmpty(p) ? DefaultStatusFile : p; } }

        [Serializable] class Job { public string label, file; public int experiment, seed; public float clock = 3f, watchdog = 280f; public bool invulnerable; public int launch = (int)CompetitionLaunch.FullCompetition, stage = 1; public string record = ""; public float recordSeconds = 0f; public bool moments; public float humanTargetWeight = -1f; }
        [Serializable] class Queue { public List<Job> jobs = new List<Job>(); }

        static Npc006BatchRunner() { EditorApplication.update -= Tick; EditorApplication.update += Tick; }

        /// <summary>Spec lines: "label|file|experiment|seed|clock|invulnerable|launch|stage[|record|recordSeconds|moments|humanTargetWeight|watchdog]" (experiment/launch as int; humanTargetWeight -1 = config value, TNC-NPC-007 P0-A).</summary>
        public static string Start(string[] specs)
        {
            if (SessionState.GetBool(K + "active", false)) return "REFUSED: a batch is already active";
            var q = new Queue();
            foreach (var s in specs)
            {
                var p = s.Split('|');
                q.jobs.Add(new Job { label = p[0], file = p[1], experiment = int.Parse(p[2]), seed = int.Parse(p[3]), clock = float.Parse(p[4], System.Globalization.CultureInfo.InvariantCulture), invulnerable = p[5] == "1", launch = p.Length > 6 ? int.Parse(p[6]) : (int)CompetitionLaunch.FullCompetition, stage = p.Length > 7 ? int.Parse(p[7]) : 1,
                                   record = p.Length > 8 ? p[8] : "", recordSeconds = p.Length > 9 ? float.Parse(p[9], System.Globalization.CultureInfo.InvariantCulture) : 0f, moments = p.Length > 10 && p[10] == "1", humanTargetWeight = p.Length > 11 ? float.Parse(p[11], System.Globalization.CultureInfo.InvariantCulture) : -1f,
                                   watchdog = p.Length > 12 ? float.Parse(p[12], System.Globalization.CultureInfo.InvariantCulture) : 280f }); // TNC-FINAL-001: [12] watchdog s (long journeys, HCD D-F-02)
            }
            SessionState.SetString(K + "queue", JsonUtility.ToJson(q));
            SessionState.SetInt(K + "index", 0);
            SessionState.SetInt(K + "phase", 0);
            SessionState.SetBool(K + "active", true);
            Log($"STARTED {q.jobs.Count} jobs");
            return $"started {q.jobs.Count} jobs; status {StatusFile}";
        }

        public static void Stop() { SessionState.SetBool(K + "active", false); Log("STOPPED by request"); if (EditorApplication.isPlaying) EditorApplication.isPlaying = false; }

        static void Log(string s)
        {
            try { Directory.CreateDirectory(Path.GetDirectoryName(StatusFile)); File.AppendAllText(StatusFile, $"[{DateTime.Now:HH:mm:ss}] {s}\n"); } catch { }
        }

        static void Tick()
        {
            if (!SessionState.GetBool(K + "active", false)) return;
            var q = JsonUtility.FromJson<Queue>(SessionState.GetString(K + "queue", "{}"));
            int i = SessionState.GetInt(K + "index", 0), phase = SessionState.GetInt(K + "phase", 0);
            if (q == null || i >= q.jobs.Count)
            {
                if (!EditorApplication.isPlaying && !EditorApplication.isPlayingOrWillChangePlaymode)
                {
                    SessionState.SetBool(K + "active", false);
                    Npc006Launch.Set(CompetitionLaunch.SingleModule, 1, "L02-M05", null);
                    Npc006Launch.Set(CompetitionLaunch.FullCompetition, 1, null, Npc006Preset.Standard, Npc006Experiment.Target);
                    Log("DONE; launch restored to Full Competition, Standard, Target");
                }
                else if (EditorApplication.isPlaying) EditorApplication.isPlaying = false;
                return;
            }
            var j = q.jobs[i];
            double now = EditorApplication.timeSinceStartup;
            switch (phase)
            {
                case 0: // launch + enter Play
                    if (EditorApplication.isPlaying || EditorApplication.isCompiling || EditorApplication.isPlayingOrWillChangePlaymode) return;
                    Npc006Launch.Set((CompetitionLaunch)j.launch, j.stage, null, Npc006Preset.Standard, (Npc006Experiment)j.experiment);
                    SessionState.SetInt(K + "phase", 1);
                    SessionState.SetFloat(K + "t0", (float)now);
                    Log($"job {i + 1}/{q.jobs.Count} '{j.label}': launch {(CompetitionLaunch)j.launch} stage {j.stage}, experiment {(Npc006Experiment)j.experiment}, seed {j.seed}, {j.clock}x");
                    EditorApplication.isPlaying = true;
                    return;
                case 1: // wait for the director, then seed + journey
                    if (!EditorApplication.isPlaying) { if (now - SessionState.GetFloat(K + "t0", (float)now) > 60f) Fail(i, "Play never started"); return; }
                    var d = UnityEngine.Object.FindFirstObjectByType<ContestantDirector>();
                    if (d == null || !d.IsReady) { if (now - SessionState.GetFloat(K + "t0", (float)now) > 90f) Fail(i, "director never ready"); return; }
                    d.QaSetPopulation(19, j.seed);
                    d.config.hazardScheduleSeed = j.seed * 3 + 1;
                    var p = Npc003JourneyProbe.StartQa(j.label, j.file, j.invulnerable, j.clock, j.watchdog);
                    if (p == null) { Fail(i, "probe did not start"); return; }
                    if (j.humanTargetWeight >= 0f) { d.config.humanTargetWeight = j.humanTargetWeight; Log($"  TNC-NPC-007 P0-A override: humanTargetWeight = {j.humanTargetWeight} (runtime copy)"); }
                    if (!string.IsNullOrEmpty(j.record) && j.recordSeconds > 0f) Npc006StageRecorder.Begin(j.record, j.label, j.recordSeconds);
                    if (!string.IsNullOrEmpty(j.record) && j.moments) Npc006MomentRecorder.Begin(j.record);
                    SessionState.SetInt(K + "phase", 2);
                    SessionState.SetFloat(K + "t1", (float)now);
                    return;
                case 2: // wait for the journey (its own watchdog) or the hard stop
                    var pr = EditorApplication.isPlaying ? UnityEngine.Object.FindFirstObjectByType<Npc003JourneyProbe>() : null;
                    bool hard = now - SessionState.GetFloat(K + "t1", (float)now) > j.watchdog + 25f;
                    if (pr != null && !pr.Done && !hard) return;
                    Log($"job {i + 1} finished: {(pr != null ? pr.Outcome : "no probe")}{(hard ? " (HARD STOP: not a pass)" : "")}; real {now - SessionState.GetFloat(K + "t1", (float)now):0}s");
                    SessionState.SetInt(K + "phase", 3);
                    EditorApplication.isPlaying = false;
                    return;
                case 3: // back in Edit Mode → next job
                    if (EditorApplication.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode) return;
                    SessionState.SetInt(K + "index", i + 1);
                    SessionState.SetInt(K + "phase", 0);
                    return;
            }
        }

        static void Fail(int i, string why)
        {
            Log($"job {i + 1} FAILED TO RUN: {why} (not a pass)");
            SessionState.SetInt(K + "phase", 3);
            if (EditorApplication.isPlaying) EditorApplication.isPlaying = false;
        }
    }
}
