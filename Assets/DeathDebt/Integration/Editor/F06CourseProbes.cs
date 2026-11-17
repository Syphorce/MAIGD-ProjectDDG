using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DeathDebt.Experimental.CourseKit;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace DeathDebt.Integration.Editor
{
    /// <summary>
    /// TNC-F06-006 Increment A Play Mode probe (Engineering evidence, not a playtest). Run in Play Mode on the isolated course
    /// scene: <c>F06CourseProbes.Start(outFile, captureDir)</c>. Player placement is SIMULATED (teleports through CourseActor.Respawn);
    /// V and R are a VIRTUAL keyboard (InputSystem state events), not physical input. Internal watchdog 90 s.
    /// </summary>
    public static class F06CourseProbes
    {
        public const float BudgetSeconds = 90f;

        sealed class Ctx
        {
            public string outFile, captureDir;
            public StringBuilder sb = new StringBuilder();
            public int pass, fail;
            public float t0;
            public List<string> errors = new List<string>();
            public CourseRun run;
            public ThirdPersonCameraRig rig;
            public Keyboard kb;
            public int viewPerformed, restartPerformed;
        }

        static Ctx current;

        public static string Start(string outFile, string captureDir)
        {
            if (!EditorApplication.isPlaying) return "refused: enter Play Mode on " + F06IsolatedCourseScene.IsolatedScene + " first";
            if (!string.Equals(UnityEngine.SceneManagement.SceneManager.GetActiveScene().path, F06IsolatedCourseScene.IsolatedScene, StringComparison.OrdinalIgnoreCase))
                return "refused: active scene is not the isolated course";
            var run = UnityEngine.Object.FindFirstObjectByType<CourseRun>();
            if (run == null) return "refused: no CourseRun";
            var x = new Ctx { outFile = outFile, captureDir = captureDir, run = run, t0 = Time.realtimeSinceStartup };
            x.rig = UnityEngine.Object.FindFirstObjectByType<ThirdPersonCameraRig>();
            Directory.CreateDirectory(captureDir);
            current = x;
            Application.logMessageReceived += OnLog;
            run.StartCoroutine(Guard(x, Probe(x)));
            return "started; results -> " + outFile;
        }

        static void OnLog(string msg, string stack, LogType type)
        {
            if (current == null) return;
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) current.errors.Add(type + ": " + msg);
        }

        static IEnumerator Guard(Ctx x, IEnumerator body)
        {
            bool timedOut = false;
            while (true)
            {
                object cur;
                try
                {
                    if (!body.MoveNext()) break;
                    cur = body.Current;
                }
                catch (Exception e) { Check(x, false, "probe threw", e.GetType().Name + ": " + e.Message); break; }
                if (Time.realtimeSinceStartup - x.t0 > BudgetSeconds) { timedOut = true; break; }
                yield return cur;
            }
            Application.logMessageReceived -= OnLog;
            ReleaseKeys(x);
            if (x.kb != null) InputSystem.RemoveDevice(x.kb);
            Check(x, x.errors.Count == 0, "F06A-P99 no console errors/exceptions during the probe", x.errors.Count + (x.errors.Count > 0 ? ": " + string.Join(" | ", x.errors.Take(6)) : ""));
            x.sb.AppendLine("wall " + (Time.realtimeSinceStartup - x.t0).ToString("F1") + " s (budget " + BudgetSeconds + " s)");
            x.sb.AppendLine("RESULT: " + (timedOut ? "TIMEOUT (not a pass)" : x.fail == 0 ? "PASS" : "FAIL") + " " + x.pass + "/" + x.fail);
            File.WriteAllText(x.outFile, x.sb.ToString());
            current = null;
        }

        static void L(Ctx x, string s) { x.sb.AppendLine("[" + (Time.realtimeSinceStartup - x.t0).ToString("F2") + "] " + s); }

        static bool Check(Ctx x, bool ok, string label, string detail)
        {
            if (ok) x.pass++; else x.fail++;
            L(x, (ok ? "PASS " : "FAIL ") + label + (string.IsNullOrEmpty(detail) ? "" : " | " + detail));
            return ok;
        }

        static void Capture(Ctx x, string name)
        {
            string p = Path.Combine(x.captureDir, name + ".png");
            ScreenCapture.CaptureScreenshot(p);
            L(x, "capture " + p);
        }

        static IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }

        static IEnumerator Seconds(float s) { float end = Time.time + s; while (Time.time < end) yield return null; }

        static IEnumerator Press(Ctx x, Key key)
        {
            InputSystem.QueueStateEvent(x.kb, new KeyboardState(key));
            yield return null;
            yield return null;
            InputSystem.QueueStateEvent(x.kb, new KeyboardState());
            yield return null;
            yield return null;
        }

        static void ReleaseKeys(Ctx x) { if (x.kb != null && x.kb.added) InputSystem.QueueStateEvent(x.kb, new KeyboardState()); }

        static string Snap(Ctx x)
        {
            var a = x.run.actor;
            return "state=" + x.run.State + " run#" + x.run.RunIndex + " clock=" + x.run.ClockRemaining.ToString("F1") + " countdown=" + x.run.CountdownNumber +
                   " pos=" + (a != null ? a.Position.ToString("F1") : "-") + " thirdPerson=" + (x.rig != null && x.rig.IsThirdPerson) +
                   " blend=" + (x.rig != null ? x.rig.Blend.ToString("F2") : "-") + " falls=" + x.run.FallCount;
        }

        static IEnumerator Probe(Ctx x)
        {
            var run = x.run;
            L(x, "TNC-F06-006 Increment A probe. Input: SIMULATED placement (CourseActor.Respawn teleports) + VIRTUAL keyboard (V, R). Not physical input.");
            L(x, "scene " + UnityEngine.SceneManagement.SceneManager.GetActiveScene().path);
            yield return Seconds(1.5f);

            // ---- P01..P04: entry state ----
            L(x, "after 1.5 s: " + Snap(x));
            Check(x, run.State == CourseState.Waiting && run.RunIndex == 0, "F06A-P01 Play begins in course free roam (Waiting, no run started)", Snap(x));
            var cp0 = run.checkpoints[0];
            Check(x, run.actor != null && Vector3.Distance(run.actor.Position, cp0.RespawnPosition) < 1.5f, "F06A-P02 player starts at course spawn (checkpoint 0)", "spawn " + cp0.RespawnPosition.ToString("F1"));
            Check(x, x.rig != null && x.rig.IsThirdPerson && x.rig.Blend >= 0.99f, "F06A-P03 camera starts in third person", Snap(x));
            var forbidden = UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .Where(m => m != null && F06IsolatedCourseScene.ForbiddenComponents.Contains(m.GetType().Name)).Select(m => m.GetType().Name + "@" + m.name).ToList();
            Check(x, forbidden.Count == 0, "F06A-P04 no old-route / hazard / narrative component exists at runtime", forbidden.Count == 0 ? "0" : string.Join(", ", forbidden.Take(8)));
            Capture(x, "A01_spawn_third_person");
            yield return Frames(2);

            // ---- virtual keyboard ----
            x.kb = InputSystem.AddDevice<Keyboard>("F06VirtualKeyboard");
            if (run.input != null && run.input.View != null) run.input.View.performed += _ => x.viewPerformed++;
            if (run.input != null && run.input.Restart != null) run.input.Restart.performed += _ => x.restartPerformed++;
            yield return Frames(2);

            // ---- P05: view toggle refused ----
            int refused0 = x.rig.FirstPersonRequestsRefused;
            yield return Press(x, Key.V);
            yield return Seconds(0.5f);
            L(x, "after V: viewActionPerformed=" + x.viewPerformed + " refused=" + (x.rig.FirstPersonRequestsRefused - refused0) + " " + Snap(x));
            if (x.viewPerformed > 0)
                Check(x, x.rig.IsThirdPerson && x.rig.Blend >= 0.99f, "F06A-P05 view-toggle input (virtual V) keeps third person", "refused +" + (x.rig.FirstPersonRequestsRefused - refused0));
            else
            {
                L(x, "NOT EXERCISED: the virtual V did not reach the View action (Game view focus?). Falling back to the API path.");
                x.rig.SetThirdPerson(false);
                yield return Seconds(0.4f);
                Check(x, x.rig.IsThirdPerson && x.rig.Blend >= 0.99f, "F06A-P05b SetThirdPerson(false) API refused while locked (API, not input)", "refused +" + (x.rig.FirstPersonRequestsRefused - refused0));
            }

            // ---- P06..P08: immediate countdown on entry ----
            var zone = run.startZone;
            Vector3 inZone = zone.transform.position + Vector3.up * 0.1f;
            Check(x, zone.Contains(inZone), "F06A-P06 start-zone entry point is inside the zone", inZone.ToString("F1"));
            int frameEnter = Time.frameCount;
            run.actor.Respawn(inZone, 270f);
            int framesToCountdown = -1;
            bool sawDwell = false;
            for (int i = 0; i < 30; i++)
            {
                yield return null;
                if (run.State == CourseState.Dwell) sawDwell = true;
                if (run.State == CourseState.Countdown) { framesToCountdown = Time.frameCount - frameEnter; break; }
            }
            L(x, "entered start zone at frame " + frameEnter + "; countdown after " + framesToCountdown + " frame(s); Dwell observed=" + sawDwell + " " + Snap(x));
            Check(x, framesToCountdown >= 0 && framesToCountdown <= 2 && !sawDwell, "F06A-P07 countdown begins on entry (<= 2 frames, no Dwell state)", "frames=" + framesToCountdown);
            Check(x, Mathf.Abs(run.CountdownRemaining - run.ruleset.race.countdownSeconds) < 0.2f && run.ruleset.race.countdownSeconds == 5f, "F06A-P08 countdown duration preserved (5 s)", "remaining " + run.CountdownRemaining.ToString("F2"));
            Capture(x, "A02_countdown_on_entry");
            int runIdx = run.RunIndex;
            yield return Seconds(1.0f);
            run.actor.Respawn(inZone + Vector3.right * 6f, 270f);   // out of the zone during the countdown
            yield return Seconds(0.4f);
            run.actor.Respawn(inZone, 270f);                         // and back in
            yield return Seconds(0.4f);
            Check(x, run.State == CourseState.Countdown && run.RunIndex == runIdx, "F06A-P09 no duplicate start while the countdown runs (leave/re-enter ignored)", Snap(x));

            // ---- P10: race starts ----
            float waitEnd = Time.time + 6f;
            while (run.State == CourseState.Countdown && Time.time < waitEnd) yield return null;
            Check(x, run.State == CourseState.Running && run.ClockRemaining > 295f, "F06A-P10 race clock starts after the countdown (300 s)", Snap(x));
            yield return Seconds(0.5f);
            Capture(x, "A03_running");

            // ---- P11: one pad (drop-on, simulated placement) ----
            var pads = UnityEngine.Object.FindObjectsByType<CourseBouncePad>(FindObjectsSortMode.None).OrderBy(p => p.transform.position.x).ToList();
            if (pads.Count > 0)
            {
                var bp = pads[pads.Count - 1];
                var col = bp.GetComponentInChildren<Collider>();
                float top = col != null ? col.bounds.max.y : bp.transform.position.y;
                int l0 = bp.PlayerLaunches;
                run.actor.Respawn(new Vector3(bp.transform.position.x, top + 1.0f, bp.transform.position.z), 270f);
                float peak = float.NegativeInfinity, end = Time.time + 2.5f;
                while (Time.time < end) { peak = Mathf.Max(peak, run.actor.Position.y); yield return null; }
                Check(x, bp.PlayerLaunches > l0, "F06A-P11 bounce pad launches the player (drop-on 1 m, simulated placement)", bp.name + " launches +" + (bp.PlayerLaunches - l0) + " peak " + (peak - top).ToString("F2") + " m above pad top; " + Snap(x));
            }
            else Check(x, false, "F06A-P11 bounce pad present", "none found");

            // ---- P12: fall and reset ----
            int falls0 = run.FallCount;
            var active = run.ActiveCheckpoint;
            run.actor.Respawn(new Vector3(0f, -8f, 52f), 270f);
            yield return Seconds(1.0f);
            Check(x, run.FallCount > falls0 && active != null && Vector3.Distance(run.actor.Position, active.RespawnPosition) < 2.5f && run.State == CourseState.Running,
                "F06A-P12 fall returns the player to the active checkpoint; race continues", "checkpoint " + (active != null ? active.DisplayName : "-") + " " + Snap(x));
            Check(x, x.rig.IsThirdPerson && x.rig.Blend >= 0.99f, "F06A-P13 third person after fall/respawn", Snap(x));

            // ---- P14: finish -> result -> R retry ----
            run.actor.Respawn(run.finishZone.transform.position + Vector3.up * 0.2f, 270f);
            float fEnd = Time.time + 2f;
            while (!run.HasResult && Time.time < fEnd) yield return null;
            Check(x, run.HasResult && run.State == CourseState.Won, "F06A-P14 finish zone posts one result (simulated placement)", Snap(x) + " results=" + run.ResultsPosted);
            yield return Seconds(0.8f);
            Capture(x, "A04_result");
            int rp0 = x.restartPerformed;
            yield return Press(x, Key.R);
            yield return Seconds(0.8f);
            if (x.restartPerformed == rp0)
            {
                L(x, "NOT EXERCISED: the virtual R did not reach the Restart action. Using CourseRun.ResetSection() (same handler, API path).");
                run.ResetSection();
                yield return Seconds(0.8f);
            }
            Check(x, run.State == CourseState.Waiting && Vector3.Distance(run.actor.Position, cp0.RespawnPosition) < 1.5f, "F06A-P15 retry from the result returns to the spawn in Waiting", "R via " + (x.restartPerformed > rp0 ? "virtual keyboard" : "API") + "; " + Snap(x));
            Check(x, x.rig.IsThirdPerson && x.rig.Blend >= 0.99f, "F06A-P16 third person after result and retry", Snap(x));
            Capture(x, "A05_after_retry");

            // ---- P17: second official run starts immediately on re-entry ----
            int idx = run.RunIndex;
            run.actor.Respawn(inZone, 270f);
            int f0 = Time.frameCount, n = -1;
            for (int i = 0; i < 30; i++) { yield return null; if (run.State == CourseState.Countdown) { n = Time.frameCount - f0; break; } }
            Check(x, n >= 0 && n <= 2 && run.RunIndex == idx + 1, "F06A-P17 re-entry after retry starts the next countdown at once", "frames=" + n + " " + Snap(x));
            run.FullRestart();
            yield return Seconds(0.5f);
            L(x, "final: " + Snap(x) + " viewRefusedTotal=" + x.rig.FirstPersonRequestsRefused);
        }
    }
}
