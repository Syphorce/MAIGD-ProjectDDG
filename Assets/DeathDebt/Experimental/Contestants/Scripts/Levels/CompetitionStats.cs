using System.Collections.Generic;
using System.Text;
using DeathDebt.Core.Run;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-005 §7 / Stretch C: survival statistics of the current attempt, per stage and per module (observer only: it never
    /// changes health, survival or advancement). Started by the Director when the NPC-005 sequence is active. Per stage: contestants
    /// at the start, every elimination (who, archetype, cause, category, module, time) and contestants at the end; the stage's payout
    /// as the run resolved it. Categories: <see cref="EliminationCategory"/>.
    /// </summary>
    public class CompetitionStats : MonoBehaviour
    {
        public class Elim
        {
            public string who, archetype, cause, category, module;
            public int stage; public float stageSeconds; public bool human;
        }
        public class StageStat
        {
            public int number; public string title;
            public int start = -1, end = -1;
            public long payout = -1;
            public readonly List<Elim> elims = new List<Elim>();
        }

        ContestantDirector d;
        public readonly List<StageStat> stages = new List<StageStat>();
        public string RunId { get; private set; } = "";
        public string Outcome { get; private set; } = "";
        public int StartPopulation { get; private set; }
        readonly Dictionary<ContestantAgent, bool> alive = new Dictionary<ContestantAgent, bool>();
        readonly Dictionary<ContestantAgent, float> lastDown = new Dictionary<ContestantAgent, float>();
        readonly Dictionary<ContestantAgent, string> lastModule = new Dictionary<ContestantAgent, string>();
        readonly Dictionary<ContestantAgent, L02NodeKind?> lastTarget = new Dictionary<ContestantAgent, L02NodeKind?>();
        bool humanAlive;
        string humanModule = "";
        StageStat current;
        RunState lastState;
        float stageStartTime;
        readonly HashSet<int> counted = new HashSet<int>();

        public void Bind(ContestantDirector director) { d = director; }

        void Update()
        {
            if (d == null || !d.IsReady || d.run == null || d.run.Session == null) return;
            var run = d.run;
            if (run.Session.RunId != RunId)
            {
                RunId = run.Session.RunId;
                stages.Clear(); alive.Clear(); lastDown.Clear(); lastModule.Clear(); lastTarget.Clear();
                current = null; Outcome = ""; humanAlive = true; StartPopulation = d.LivingContestants; counted.Clear();
            }
            var st = d.CurrentStage;
            if (st != null && (current == null || current.number != st.number))
            {
                if (current != null) current.end = d.LivingContestants;
                current = new StageStat { number = st.number, title = st.Title, start = d.LivingContestants };
                stages.Add(current);
                stageStartTime = Time.time;
            }
            if (run.State != lastState)
            {
                // A stage's payout = the sum of its minigames' resolutions (read as each one resolves).
                // Each minigame's resolution is counted once, in the stage that holds that minigame (a Defeat re-reads no stale result).
                var res = run.Session.LastResolution;
                if (res != null && current != null && !counted.Contains(res.MinigameIndex))
                {
                    var owner = d.StageAt(res.MinigameIndex);
                    if (owner != null && owner.number == current.number) { counted.Add(res.MinigameIndex); current.payout = (current.payout < 0 ? 0 : current.payout) + res.CashToCarried; }
                }
                if (run.State == RunState.Victory || run.State == RunState.Defeat) { Outcome = run.State.ToString(); if (current != null) current.end = d.LivingContestants; }
                lastState = run.State;
            }
            var lv = d.Level02Active ? d.Level02 : null;
            foreach (var a in d.Roster)
            {
                if (!a.InRoster) continue;
                if (a.IsDown) lastDown[a] = Time.time;
                if (a.Alive)
                {
                    var m = lv != null ? lv.ModuleAt(a.transform.position) : null;
                    if (m != null) lastModule[a] = m.moduleId;
                    else if (lv == null) lastModule[a] = run.CurrentMinigame != null ? run.CurrentMinigame.displayName : "ART03";
                    var t = a.Brain != null && a.Brain.Navigator != null ? a.Brain.Navigator.Target : null;
                    lastTarget[a] = t != null ? t.kind : (L02NodeKind?)null;
                }
                bool was = !alive.TryGetValue(a, out var w) || w;
                if (was && !a.Alive && current != null)
                {
                    lastDown.TryGetValue(a, out var ld);
                    lastTarget.TryGetValue(a, out var tk);
                    bool risky = tk == L02NodeKind.JumpGap || tk == L02NodeKind.Narrow || tk == L02NodeKind.PlatformBoard || tk == L02NodeKind.PlatformRide;
                    current.elims.Add(new Elim
                    {
                        who = a.DisplayName, archetype = a.Archetype.ToString(), cause = a.EliminationCause, stage = current.number,
                        category = EliminationCategory.Classify(a.EliminationCause, Time.time - ld < 2.0f, risky),
                        module = lastModule.TryGetValue(a, out var mm) ? mm : "-", stageSeconds = Time.time - stageStartTime,
                    });
                }
                alive[a] = a.Alive;
            }
            if (d.humanHealth != null)
            {
                if (!d.humanHealth.IsDefeated)
                {
                    var hm = lv != null ? lv.ModuleAt(d.human.transform.position) : null;
                    humanModule = hm != null ? hm.moduleId : lv == null && run.CurrentMinigame != null ? run.CurrentMinigame.displayName : humanModule;
                }
                if (humanAlive && d.humanHealth.IsDefeated && current != null)
                {
                    string cause = run.FinalCause ?? "";
                    current.elims.Add(new Elim { who = "YOU", archetype = "Human", cause = cause, category = EliminationCategory.Classify(cause, true, true), module = humanModule, stage = current.number, stageSeconds = Time.time - stageStartTime, human = true });
                }
                humanAlive = !d.humanHealth.IsDefeated;
            }
        }

        /// <summary>Plain-text report (evidence / results panel).</summary>
        public string Report()
        {
            var sb = new StringBuilder();
            sb.Append($"run {RunId}: start population {StartPopulation}; outcome {(Outcome.Length > 0 ? Outcome : "in progress")}\n");
            sb.Append("stage | title | start | eliminated | end | payout (carried)\n");
            foreach (var s in stages) sb.Append($"{s.number} | {s.title} | {s.start} | {s.elims.Count} | {(s.end >= 0 ? s.end.ToString() : "-")} | {(s.payout >= 0 ? s.payout.ToString() : "-")}\n");
            var byCat = new Dictionary<string, int>();
            var byModule = new Dictionary<string, int>();
            sb.Append("\nstage | who | archetype | module | t (s) | category | cause\n");
            foreach (var s in stages)
                foreach (var e in s.elims)
                {
                    sb.Append($"{e.stage} | {e.who} | {e.archetype} | {e.module} | {e.stageSeconds:0.0} | {e.category} | {e.cause}\n");
                    byCat[e.category] = byCat.TryGetValue(e.category, out var n) ? n + 1 : 1;
                    var k = $"S{e.stage} {e.module}";
                    byModule[k] = byModule.TryGetValue(k, out var q) ? q + 1 : 1;
                }
            sb.Append("\ncategory | eliminations\n");
            foreach (var kv in byCat) sb.Append($"{kv.Key} | {kv.Value}\n");
            sb.Append("\nstage/module | eliminations\n");
            foreach (var kv in byModule) sb.Append($"{kv.Key} | {kv.Value}\n");
            return sb.ToString();
        }

        /// <summary>Short lines for the on-screen results panel (Stretch C).</summary>
        public List<string> ResultLines()
        {
            var list = new List<string> { $"STARTED: {StartPopulation} CONTESTANTS" };
            foreach (var s in stages)
            {
                var cats = new Dictionary<string, int>();
                foreach (var e in s.elims) cats[e.category] = cats.TryGetValue(e.category, out var n) ? n + 1 : 1;
                var parts = new List<string>();
                foreach (var kv in cats) parts.Add($"{kv.Value} {kv.Key.ToLowerInvariant()}");
                list.Add($"STAGE {s.number} {s.title}: {s.start} → {(s.end >= 0 ? s.end : s.start - s.elims.Count)}  ({s.elims.Count} out{(parts.Count > 0 ? ": " + string.Join(", ", parts) : "")}){(s.payout > 0 ? $"  · ${s.payout:N0}" : "")}");
            }
            return list;
        }
    }
}
