using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DeathDebt.Core.Health;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-005 — QA ONLY (scripted lifecycle evidence; added at runtime by QA tooling; never part of a playtest). One session of the
    /// full competition (≤ 280 s watchdog, accelerated clock) with explicit PASS/FAIL lines:
    /// <b>K1</b> defeat in Stage 1 + retry · <b>K2</b> Stage 1 → Stage 2 hand-off (a contestant eliminated at the resolve stays out,
    /// one course root at a time, HUD numbering from the sequence) · <b>K3</b> defeat in Stage 2 (course frozen) + retry ·
    /// <b>K4</b> Stage 2 → ART03 (course off, everyone in the arena, carried cash = sum of the stage payouts, nothing banked) ·
    /// <b>K5</b> defeat in Stage 3 + full reset (roster restored, every course root off, world rules restored, no leaks).
    /// The human is the QA autopilot with QA invulnerability to hazard hits; edge falls still cost health (real rules); defeats are
    /// forced through the real penalty path.
    /// </summary>
    public class Npc005LifecycleProbe : MonoBehaviour
    {
        public string outputFile = "";
        public float watchdogSeconds = 280f;
        public bool Done { get; private set; }
        public int Passes { get; private set; }
        public int Fails { get; private set; }
        readonly StringBuilder log = new StringBuilder();
        ContestantDirector d;
        float start;

        public static Npc005LifecycleProbe Begin(string outputFile, float timeScale = 3f)
        {
            var d = FindFirstObjectByType<ContestantDirector>();
            if (d == null || !d.IsReady || !d.CompetitionActive) return null;
            ProfileHost.StoreFactoryOverride = () => new DeathDebt.Core.Profile.MemoryProfileStore();
            var host = FindFirstObjectByType<ProfileHost>();
            if (host != null) host.Load();
            ProfileHost.StoreFactoryOverride = null;
            var cfg = d.UseRuntimeConfigCopy();
            cfg.qaHumanInvulnerable = true;
            cfg.hazardScheduleSeed = 5005;
            d.QaTimeScale = timeScale;
            var p = d.gameObject.AddComponent<Npc005LifecycleProbe>();
            p.outputFile = outputFile;
            d.EnableQaAutopilot();
            return p;
        }

        void Start() { d = GetComponent<ContestantDirector>(); start = Time.realtimeSinceStartup; StartCoroutine(Run()); }
        void Line(string s) { log.Append($"[{Time.realtimeSinceStartup - start,6:0.0}s] {s}\n"); }
        void Check(bool ok, string what) { if (ok) Passes++; else Fails++; Line((ok ? "PASS " : "FAIL ") + what); }

        void Update()
        {
            if (!Done && Time.realtimeSinceStartup - start > watchdogSeconds) { Line("TIMEOUT (watchdog) — not a PASS"); Fails++; Finish(); }
        }

        IEnumerator WaitFor(System.Func<bool> cond, float maxReal, string what)
        {
            float t0 = Time.realtimeSinceStartup;
            while (!cond())
            {
                if (Time.realtimeSinceStartup - t0 > maxReal) { Line("wait timed out: " + what); Fails++; yield break; }
                yield return null;
            }
        }
        IEnumerator WaitReal(float s) { float t0 = Time.realtimeSinceStartup; while (Time.realtimeSinceStartup - t0 < s) yield return null; }

        void KillHuman(string why) =>
            d.humanHealth.ApplyPenaltyDamage(Mathf.Max(1, d.humanHealth.Current), "QA forced: " + why,
                new PenaltyApplication { canKill = true, ignoresInvulnerability = true, startsInvulnerability = false });

        int LiveCubes() { int n = 0; foreach (var c in FindObjectsByType<CourseKit.CourseTumbleCube>(FindObjectsSortMode.None)) if (c.gameObject.activeInHierarchy) n++; return n; }
        int ActiveRoots() { int n = 0; foreach (var c in d.AllCourses) if (c.RootActive) n++; return n; }
        bool AnyCourseHazard() { foreach (var c in d.AllCourses) foreach (var m in c.Sequence) if (m != null && m.HazardsActive) return true; return false; }
        string Header() => LoopHudView.HeaderOverride != null ? LoopHudView.HeaderOverride(d.run) ?? "" : "";
        string Snap() => $"state {d.run.State} mg {d.run.MinigameIndex + 1}/{d.run.MinigameCount} stage {(d.CurrentStage != null ? d.CurrentStage.number.ToString() : "-")} living {d.LivingContestants}/{d.AttemptPopulation} roots {ActiveRoots()} live {d.registry.CountLive()} cubes {LiveCubes()} carried {d.run.Session?.CarriedCash} wallet {d.run.Economy?.Wallet} | HUD '{Header()}' | line '{d.LevelLine}'";

        void CheckArenaWorld(string when, bool cull0, bool blocks0, bool fog0)
        {
            Check(ActiveRoots() == 0, $"{when}: every course root inactive ({ActiveRoots()})");
            Check(d.registry.cullAtArenaRadius == cull0 && d.registry.geometryBlocksHazards == blocks0, $"{when}: ART03 hazard world rules restored");
            Check(RenderSettings.fog == fog0, $"{when}: ART03 fog restored");
            Check(d.registry.CountLive() == 0 && LiveCubes() == 0, $"{when}: no live hazards / cubes ({d.registry.CountLive()} / {LiveCubes()})");
            Check(d.human.transform.position.x < 100f, $"{when}: human in the ART03 arena (x {d.human.transform.position.x:0.0})");
            bool home = true; foreach (var a in d.Roster) if (a.Alive && a.transform.position.x > 100f) home = false;
            Check(home, $"{when}: living NPCs in the ART03 arena");
        }

        IEnumerator Retry(string when, int npcAliveAtDefeat, bool cull0, bool blocks0, bool fog0)
        {
            var run = d.run;
            yield return WaitFor(() => run.ResultDismissable, 8f, when + " dismissable");
            run.Retry();
            yield return WaitFor(() => run.State == RunState.Ready || run.State == RunState.Intro, 8f, when + " ready");
            Check(d.Roster.Count == npcAliveAtDefeat, $"{when} retry: roster = NPCs alive at the defeat ({d.Roster.Count} vs {npcAliveAtDefeat})");
            CheckArenaWorld(when + " retry", cull0, blocks0, fog0);
            Line(when + " after retry: " + Snap());
        }

        IEnumerator Run()
        {
            var run = d.run;
            var s1 = d.Stages.Count > 0 ? d.Stages[0].course : null;
            var s2 = d.Stages.Count > 1 ? d.Stages[1].course : null;
            Line("sequence: " + d.CompetitionReport);
            Check(d.Stages.Count == 3 && s1 != null && s2 != null && d.Stages[2].course == null, $"sequence = course, course, ART03 ({d.Stages.Count} stages)");
            yield return WaitFor(() => run.State != RunState.Ready, 10f, "begin");
            bool cull0 = d.registry.cullAtArenaRadius, blocks0 = d.registry.geometryBlocksHazards, fog0 = RenderSettings.fog;

            // K1 ---------------- defeat in Stage 1 ----------------
            yield return WaitFor(() => run.State == RunState.Wave && s1.IsLive, 30f, "S1 live");
            Line("K1 S1 live: " + Snap());
            Check(Header().StartsWith($"STAGE 1 / {d.StageTotal}") && d.StageTotal == 3, $"K1: HUD header from the sequence ('{Header()}')");
            Check(d.LevelLine.Contains("STAGE 1 · MODULE") && d.LevelLine.Contains("alive"), $"K1: HUD line shows stage, module, time, alive ('{d.LevelLine}')");
            Check(s1.RootActive && !s2.RootActive, "K1: only the Stage 1 course is active");
            yield return WaitReal(1.0f);
            int npcAt = d.LivingNpcCount;
            KillHuman("K1 defeat in Stage 1");
            yield return WaitFor(() => run.State == RunState.Defeat, 5f, "K1 defeat");
            Check(run.State == RunState.Defeat, "K1: forced death in Stage 1 → Defeat");
            yield return WaitReal(1.5f);
            Check(!AnyCourseHazard(), "K1: Stage 1 hazards stopped after the outcome");
            yield return Retry("K1", npcAt, cull0, blocks0, fog0);

            // K2 ---------------- Stage 1 → Stage 2 ----------------
            yield return WaitFor(() => run.MinigameIndex == 0 && run.State == RunState.Resolve, 75f, "S1 resolve");
            ContestantAgent killed = null;
            foreach (var a in d.Roster) if (a.Alive) { killed = a; break; }
            if (killed != null) killed.Eliminate("QA forced at the Stage 1 resolve", killed.transform.position, false);
            long carriedS1 = 0;
            yield return WaitFor(() => run.MinigameIndex == 1 && run.State == RunState.Intro, 20f, "S2 intro");
            carriedS1 = run.Session.CarriedCash;
            Line($"K2 S1 resolution: success {run.Session.LastResolution?.Success} payout {run.Session.LastResolution?.Payout} to carried {run.Session.LastResolution?.CashToCarried}; carried {carriedS1}");
            yield return WaitFor(() => s2.RootActive && !s2.InTransition, 15f, "S2 active");
            Line("K2 S2 intro: " + Snap() + $" card '{d.TransitionCard}'");
            Check(s2.RootActive && !s1.RootActive, "K2: hand-off — Stage 2 course active, Stage 1 course off (one root at a time)");
            Check(d.TransitionCard.StartsWith("STAGE 1 COMPLETE") && d.TransitionCard.Contains("advance to STAGE 2"), $"K2: stage card ('{d.TransitionCard}')");
            Check(killed != null && !killed.Alive && killed.transform.position.x < 300f, "K2: the contestant eliminated at the resolve did not advance");
            Check(s2.TransitionedNpcs == d.LivingNpcCount, $"K2: living NPCs transferred = living ({s2.TransitionedNpcs} / {d.LivingNpcCount})");
            Check(run.Economy.Wallet == 0, $"K2: nothing banked between stages (wallet {run.Economy.Wallet})");
            yield return WaitFor(() => run.State == RunState.Wave && s2.IsLive, 20f, "S2 live");
            Check(Header().StartsWith($"STAGE 2 / {d.StageTotal}"), $"K2: HUD header Stage 2 ('{Header()}')");

            // K3 ---------------- defeat in Stage 2 ----------------
            yield return WaitReal(2.0f);
            npcAt = d.LivingNpcCount;
            KillHuman("K3 defeat in Stage 2");
            yield return WaitFor(() => run.State == RunState.Defeat, 5f, "K3 defeat");
            Check(run.State == RunState.Defeat, "K3: forced death in Stage 2 → Defeat");
            int livingAt = d.LivingNpcCount;
            yield return WaitReal(3f);
            Check(d.LivingNpcCount == livingAt && !AnyCourseHazard(), $"K3: Stage 2 frozen after the outcome (no eliminations {livingAt}→{d.LivingNpcCount}, hazards stopped)");
            Line($"K3 economy at defeat: carried {run.Session.CarriedCash}, wallet {run.Economy.Wallet}, debt {run.Economy.Debt}");
            yield return Retry("K3", npcAt, cull0, blocks0, fog0);

            // K4 ---------------- Stage 1 → 2 → ART03 ----------------
            var payouts = new List<long>();
            yield return WaitFor(() => run.MinigameIndex == 1 && run.State == RunState.Intro, 80f, "S2 intro (2nd)");
            if (run.Session.LastResolution != null) payouts.Add(run.Session.LastResolution.CashToCarried);
            yield return WaitFor(() => run.MinigameIndex == 2 && run.State == RunState.Intro, 90f, "ART03 intro");
            if (run.Session.LastResolution != null) payouts.Add(run.Session.LastResolution.CashToCarried);
            yield return WaitFor(() => !s2.RootActive, 10f, "S2 off");
            yield return WaitReal(1.0f);
            Line("K4 ART03 intro: " + Snap() + $" card '{d.TransitionCard}'");
            CheckArenaWorld("K4 Stage 3", cull0, blocks0, fog0);
            Check(d.TransitionCard.StartsWith("STAGE 2 COMPLETE") && d.TransitionCard.Contains("STAGE 3"), $"K4: stage card ('{d.TransitionCard}')");
            long sum = 0; foreach (var p in payouts) sum += p;
            Check(run.Session.CarriedCash == sum, $"K4: carried = sum of the stage payouts to carried ({run.Session.CarriedCash} vs {string.Join("+", payouts)})");
            Check(run.Economy.Wallet == 0, $"K4: still nothing banked before the end of the run (wallet {run.Economy.Wallet})");
            yield return WaitFor(() => run.State == RunState.Wave, 20f, "ART03 live");
            Check(Header().StartsWith($"STAGE 3 / {d.StageTotal}") && Header().Contains("MINIGAME 1 / 4"), $"K4: HUD header Stage 3 ('{Header()}')");

            // K5 ---------------- defeat in Stage 3 + full reset ----------------
            yield return WaitReal(1.0f);
            KillHuman("K5 defeat in Stage 3");
            yield return WaitFor(() => run.State == RunState.Defeat, 5f, "K5 defeat");
            Check(run.State == RunState.Defeat, "K5: forced death in Stage 3 → Defeat");
            Line($"K5 economy at defeat: carried {run.Session.CarriedCash}, wallet {run.Economy.Wallet}, debt {run.Economy.Debt}");
            yield return WaitFor(() => run.ResultDismissable, 8f, "K5 dismissable");
            d.RequestFullReset();
            yield return WaitReal(1.0f);
            run.Retry();
            yield return WaitFor(() => run.State == RunState.Ready || run.State == RunState.Intro, 8f, "ready after full reset");
            Check(d.Roster.Count == d.ConfiguredPopulation, $"K5 full reset: full roster restored ({d.Roster.Count} / {d.ConfiguredPopulation})");
            CheckArenaWorld("K5 full reset", cull0, blocks0, fog0);
            Line("end: " + Snap());
            if (d.Stats != null) Line("stats:\n" + d.Stats.Report());
            Finish();
        }

        void Finish()
        {
            if (Done) return;
            Done = true;
            var sb = new StringBuilder();
            sb.Append("# TNC-NPC-005 lifecycle probe (K1–K5) — SCRIPTED, QA autopilot (hazard-invulnerable), forced defeats; not a playtest\n");
            sb.Append($"result: {Passes} PASS / {Fails} FAIL; real {Time.realtimeSinceStartup - start:0.0}s\n\n");
            sb.Append(log);
            if (!string.IsNullOrEmpty(outputFile)) { Directory.CreateDirectory(Path.GetDirectoryName(outputFile)); File.WriteAllText(outputFile, sb.ToString()); }
            Debug.Log($"[NPC005] lifecycle probe: {Passes} PASS / {Fails} FAIL");
        }
    }
}
