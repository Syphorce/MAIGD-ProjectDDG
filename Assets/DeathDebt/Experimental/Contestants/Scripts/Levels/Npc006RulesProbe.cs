using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-006 GD-16 — QA ONLY scripted rule checks in the lab module N6-M01 (Launch ▸ LAB Edge &amp; Lethal Pit). After the module
    /// goes live it places chosen contestants just beyond an ORDINARY edge or above the MARKED LETHAL PIT and lets them fall under the
    /// real pit rule (nothing else is bypassed), then checks the outcome:
    /// <list type="number">
    /// <item>NPC ordinary edge: alive, −ordinary-edge damage, reset to a valid re-entry point (floor, not on another contestant), no re-fall in 3 s.</item>
    /// <item>NPC lethal pit: eliminated at once, cause "LETHAL PIT".</item>
    /// <item>NPC ordinary edge at low health (set by the same penalty path to 15 HP): eliminated by the damage.</item>
    /// <item>Human ordinary edge: the same damage and reset as an NPC.</item>
    /// <item>Eliminated contestants stay out (still eliminated 4 s later, never transferred again).</item>
    /// </list>
    /// Writes a PASS/FAIL report. Watchdog 120 s real (QA-003).
    /// </summary>
    public class Npc006RulesProbe : MonoBehaviour
    {
        public ContestantDirector director;
        public string outputFile = "";
        public float watchdogSeconds = 120f;
        public bool Done { get; private set; }
        public int Passed { get; private set; }
        public int Failed { get; private set; }
        readonly StringBuilder log = new StringBuilder();
        readonly List<Level02Controller.FallEvent> falls = new List<Level02Controller.FallEvent>();
        float start;

        public static Npc006RulesProbe Begin(string file)
        {
            var d = FindFirstObjectByType<ContestantDirector>();
            if (d == null || !d.IsReady) return null;
            var journey = Npc003JourneyProbe.StartQa("NPC006 rules probe (journey part)", "", false, 1f, 150f);
            if (journey != null) journey.stopAtResult = false;
            var p = d.gameObject.AddComponent<Npc006RulesProbe>();
            p.director = d; p.outputFile = file;
            return p;
        }

        void OnEnable() => Level02Controller.Fell += OnFell;
        void OnDisable() => Level02Controller.Fell -= OnFell;
        void OnFell(Level02Controller lv, Level02Controller.FallEvent e) => falls.Add(e);

        void Start() { start = Time.realtimeSinceStartup; StartCoroutine(Run()); }

        void Check(string id, bool ok, string detail)
        {
            if (ok) Passed++; else Failed++;
            log.Append($"{(ok ? "PASS" : "FAIL")} {id}: {detail}\n");
        }

        L02Module Lab => director.Level02 != null ? FindModule("N6-M01") : null;
        L02Module FindModule(string id) { foreach (var m in director.Level02.Sequence) if (m != null && m.moduleId == id) return m; return null; }

        IEnumerator WaitFall(System.Func<Level02Controller.FallEvent, bool> match, float timeout, System.Action<Level02Controller.FallEvent?> done)
        {
            float t0 = Time.time;
            while (Time.time - t0 < timeout)
            {
                foreach (var f in falls) if (match(f)) { done(f); yield break; }
                yield return null;
            }
            done(null);
        }

        ContestantAgent PickNpc(HashSet<ContestantAgent> used)
        {
            foreach (var a in director.Roster) if (a.Alive && !a.IsDown && !used.Contains(a) && a.Health == a.MaxHealth) { used.Add(a); return a; }
            return null;
        }

        IEnumerator Run()
        {
            var lv = director.Level02;
            float guard = Time.realtimeSinceStartup;
            while ((lv == null || !lv.IsLive || lv.Phase < 0) && Time.realtimeSinceStartup - guard < 60f) { lv = director.Level02; yield return null; }
            var m = lv != null ? Lab : null;
            log.Append($"# TNC-NPC-006 rules probe — SCRIPTED, not a playtest\nlaunch: {director.CompetitionReport}\n");
            if (m == null) { Check("SETUP", false, "N6-M01 not live (use Launch ▸ LAB Edge & Lethal Pit)"); Finish(); yield break; }
            int edgeDmg = lv.EdgeDamage(m);
            log.Append($"module {m.moduleId}; ordinary-edge rule {lv.config.ordinaryEdgeRule} {edgeDmg} HP; lethal pits {L02LethalPit.Active.Count}\n");
            yield return new WaitForSeconds(2f);
            var used = new HashSet<ContestantAgent>();
            Vector3 edgePt = m.transform.TransformPoint(new Vector3(5.6f, 0.4f, 7f));
            Vector3 pitPt = m.transform.TransformPoint(new Vector3(1f, 0.4f, 12f));

            // 1 NPC ordinary edge
            var a = PickNpc(used);
            if (a != null)
            {
                int hp0 = a.Health;
                a.Motor.Teleport(edgePt, 0f); a.Input.Clear();
                Level02Controller.FallEvent? ev = null;
                yield return WaitFall(f => f.agent == a, 6f, r => ev = r);
                Check("QA-001 NPC ordinary edge", ev.HasValue && ev.Value.rule == PerimeterRule.DamageAndReset && a.Alive && a.Health == hp0 - edgeDmg,
                      ev.HasValue ? $"{a.DisplayName}: rule {ev.Value.rule}, HP {hp0}→{a.Health}, alive {a.Alive}, reset → {ev.Value.resetTo}" : "no fall event");
                if (ev.HasValue)
                {
                    var to = ev.Value.resetTo;
                    bool floor = director.GroundBelow(to + Vector3.up * 0.6f, 1.6f, out _);
                    bool inModule = lv.ModuleAt(to) == m;
                    yield return new WaitForSeconds(3f);
                    int refalls = 0; foreach (var f in falls) if (f.agent == a) refalls++;
                    Check("QA-004 recovery position", floor && inModule && refalls == 1, $"floor {floor}, in {m.moduleId} {inModule}, falls by {a.DisplayName} in 3 s after reset: {refalls - 1}");
                }
            }
            else Check("QA-001", false, "no healthy NPC");

            // 2 NPC lethal pit
            var b = PickNpc(used);
            if (b != null)
            {
                b.Motor.Teleport(pitPt, 0f); b.Input.Clear();
                Level02Controller.FallEvent? ev = null;
                yield return WaitFall(f => f.agent == b, 6f, r => ev = r);
                Check("QA-002 NPC lethal pit", ev.HasValue && ev.Value.rule == PerimeterRule.Lethal && !b.Alive && b.EliminationCause.Contains(L02LethalPit.CausePrefix),
                      ev.HasValue ? $"{b.DisplayName}: rule {ev.Value.rule}, alive {b.Alive}, cause '{b.EliminationCause}'" : "no fall event");
            }

            // 3 NPC recoverable fall at low health → eliminated by the damage
            var c = PickNpc(used);
            if (c != null)
            {
                c.ApplyPerimeterFall(c.Health - 15, "QA setup: health to 15", new DeathDebt.Core.Health.PenaltyApplication { canKill = false, ignoresInvulnerability = true, startsInvulnerability = false }, out _);
                int hp0 = c.Health;
                c.Motor.Teleport(edgePt + m.transform.forward * 3f, 0f); c.Input.Clear();
                Level02Controller.FallEvent? ev = null;
                yield return WaitFall(f => f.agent == c, 6f, r => ev = r);
                Check("QA-003 recoverable fall to zero", ev.HasValue && ev.Value.rule == PerimeterRule.DamageAndReset && ev.Value.died && !c.Alive && c.EliminationCause.StartsWith("Fell off the edge"),
                      ev.HasValue ? $"{c.DisplayName}: HP before {hp0}, rule {ev.Value.rule}, died {ev.Value.died}, cause '{c.EliminationCause}'" : "no fall event");
            }

            // 4 human ordinary edge (same rule, same damage)
            var h = director.humanHealth;
            int hh0 = h.Current;
            director.human.Teleport(edgePt + m.transform.forward * 6f, 0f);
            Level02Controller.FallEvent? he = null;
            yield return WaitFall(f => f.agent == null, 6f, r => he = r);
            Check("QA-005 human ordinary edge = NPC rule", he.HasValue && he.Value.rule == PerimeterRule.DamageAndReset && !h.IsDefeated && h.Current == hh0 - edgeDmg,
                  he.HasValue ? $"YOU: rule {he.Value.rule}, HP {hh0}→{h.Current} (NPC lost {edgeDmg}), reset → {he.Value.resetTo}" : "no fall event");

            // 5 eliminated stay out
            yield return new WaitForSeconds(4f);
            bool stayOut = (b == null || !b.Alive) && (c == null || !c.Alive);
            int transfersB = b != null ? b.Transfers : 0;
            director.TransferLivingTo(new List<Vector3> { m.transform.TransformPoint(new Vector3(0f, 0.05f, 1.5f)) }, 0f);
            bool notMoved = b == null || b.Transfers == transfersB;
            Check("QA-006 eliminated stay eliminated", stayOut && notMoved, $"lethal-pit / zero-HP contestants alive: {(b != null && b.Alive) || (c != null && c.Alive)}; transferred again: {!notMoved}");
            Finish();
        }

        void Update() { if (!Done && Time.realtimeSinceStartup - start > watchdogSeconds) { Check("WATCHDOG", false, "TIMEOUT"); Finish(); } }

        void Finish()
        {
            if (Done) return;
            Done = true;
            log.Append($"\nresult: {Passed} PASS / {Failed} FAIL; real {Time.realtimeSinceStartup - start:0.0}s\nfall events:\n");
            foreach (var f in falls) log.Append($"  {(f.agent != null ? f.agent.DisplayName : "YOU")} {f.module?.moduleId} {f.rule} dmg {f.damage} died {f.died} at {f.position} → {f.resetTo}\n");
            if (!string.IsNullOrEmpty(outputFile)) { Directory.CreateDirectory(Path.GetDirectoryName(outputFile)); File.WriteAllText(outputFile, log.ToString()); }
            Debug.Log($"[NPC006] rules probe {Passed} PASS / {Failed} FAIL");
        }
    }
}
