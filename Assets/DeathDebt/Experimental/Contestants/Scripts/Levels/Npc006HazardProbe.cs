using System.Collections;
using System.IO;
using System.Text;
using DeathDebt.Experimental.CourseKit;
using DeathDebt.Experimental.CourseKit.Hazards;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-006 GD-20/21 — QA ONLY positive controls in the lab (a timed hazard must really hit a contestant who does NOT react,
    /// so a run with zero hits means avoidance, not a blind hazard). One NPC's input is switched off (it stands still, its brain idles),
    /// it is placed on the hazard while the visible telegraph says the hit is coming, then the probe checks the health / ragdoll /
    /// course-hit result and gives the input back:
    /// <list type="bullet"><item>H10: onto a tile of the group currently in Warning (Active follows in ≤ 1 s).</item>
    /// <item>H09: into a gate footprint whose phase is Warning (Advance follows).</item></list>
    /// Also samples every lab hazard's counters while live (they reset when the module is disarmed). Watchdog 90 s real (QA-003).
    /// </summary>
    public class Npc006HazardProbe : MonoBehaviour
    {
        public ContestantDirector director;
        public string outputFile = "";
        public bool Done { get; private set; }
        public int Passed, Failed;
        readonly StringBuilder log = new StringBuilder();
        float start;
        int maxH10Effect, maxH10Sent, maxH09Accepted, maxH10Cycle;

        public static Npc006HazardProbe Begin(string file)
        {
            var d = FindFirstObjectByType<ContestantDirector>();
            if (d == null || !d.IsReady) return null;
            var j = Npc003JourneyProbe.StartQa("NPC006 hazard probe (journey part)", "", false, 1f, 120f);
            if (j != null) j.stopAtResult = false;
            var p = d.gameObject.AddComponent<Npc006HazardProbe>();
            p.director = d; p.outputFile = file;
            return p;
        }

        void Start() { start = Time.realtimeSinceStartup; StartCoroutine(Run()); }

        void Check(string id, bool ok, string detail) { if (ok) Passed++; else Failed++; log.Append($"{(ok ? "PASS" : "FAIL")} {id}: {detail}\n"); }

        void Update()
        {
            var lv = director != null ? director.Level02 : null;
            if (lv != null && lv.IsLive && lv.levelRoot != null)
            {
                foreach (var f in lv.levelRoot.GetComponentsInChildren<PulseFloorPiece>()) { maxH10Effect = Mathf.Max(maxH10Effect, f.ImpactsWithEffect); maxH10Sent = Mathf.Max(maxH10Sent, f.ImpactsSent); maxH10Cycle = Mathf.Max(maxH10Cycle, f.LabCycleIndex); }
                foreach (var h in lv.levelRoot.GetComponentsInChildren<H09PistonCrusher>()) maxH09Accepted = Mathf.Max(maxH09Accepted, h.HitsAccepted);
            }
            if (!Done && Time.realtimeSinceStartup - start > 90f) { Check("WATCHDOG", false, "TIMEOUT"); Finish(); }
        }

        ContestantAgent Pick()
        {
            foreach (var a in director.Roster) if (a.Alive && !a.IsDown && a.Health == a.MaxHealth) return a;
            return null;
        }

        IEnumerator Hold(ContestantAgent a, Vector3 at, float seconds)
        {
            a.Motor.InputEnabled = false; a.Input.Clear();
            a.Motor.Teleport(at, 0f);
            float t = 0f;
            while (t < seconds) { t += Time.deltaTime; yield return null; }
            if (a.Alive) a.Motor.InputEnabled = true;
        }

        IEnumerator Run()
        {
            var lv = director.Level02;
            float g0 = Time.realtimeSinceStartup;
            while ((lv == null || !lv.IsLive) && Time.realtimeSinceStartup - g0 < 40f) { lv = director.Level02; yield return null; }
            log.Append($"# TNC-NPC-006 hazard probe — SCRIPTED positive controls, not a playtest\nlaunch: {director.CompetitionReport}\n");
            if (lv == null || !lv.IsLive) { Check("SETUP", false, "no live lab module"); Finish(); yield break; }
            var floor = lv.levelRoot.GetComponentInChildren<PulseFloorPiece>();
            var gates = lv.levelRoot.GetComponentsInChildren<H09PistonCrusher>();
            H09PistonCrusher gate = gates.Length > 0 ? gates[0] : null;
            if (floor != null && floor.isActiveAndEnabled)
            {
                // wait for a group in Warning, then stand an unreacting NPC on one of its tiles
                int grp = -1; float t0 = Time.time;
                while (Time.time - t0 < 20f) { for (int g = 0; g < floor.Grid.GroupCount; g++) if (floor.GroupPhase(g) == DeathDebt.Experimental.CourseKit.Hazards.PulseFloorPhase.Warning) grp = g; if (grp >= 0) break; yield return null; }
                var a = Pick();
                if (grp >= 0 && a != null)
                {
                    var cells = new System.Collections.Generic.List<int>(); floor.Grid.CellsOfGroup(grp, cells);
                    int idx = cells[cells.Count / 2];
                    floor.Grid.CellCenter(floor.Grid.RowOf(idx), floor.Grid.ColOf(idx), out double x, out double z);
                    var at = floor.transform.TransformPoint(new Vector3((float)x, 0.05f, (float)z));
                    int hp0 = a.Health, hits0 = a.CourseHits;
                    yield return Hold(a, at, 2.5f);
                    Check("QA-024c H10 hits a contestant that does not react", a.CourseHits > hits0 && a.Health < hp0,
                          $"{a.DisplayName} on {PulseFloorGrid.CellName(floor.Grid.RowOf(idx), floor.Grid.ColOf(idx))} (group {grp + 1} in Warning): HP {hp0}→{a.Health}, course hits {hits0}→{a.CourseHits}, down {a.IsDown}");
                    float tr = Time.time; while (a.IsDown && Time.time - tr < 8f) yield return null;
                    Check("QA-025 H10 recovery after a non-lethal hit", a.Alive && !a.IsDown, $"{a.DisplayName}: alive {a.Alive}, standing {!a.IsDown} {Time.time - tr:0.0}s after the hit window, nav '{a.Brain.Navigator.State}'");
                }
                else Check("QA-024c", false, $"no Warning group seen in 20 s (group {grp}) or no healthy NPC");
            }
            if (gate != null && gate.isActiveAndEnabled)
            {
                // QA F1 (independent QA): one control PER VARIANT (Opposing Jaws and Ceiling), each on a gate in Warning with NO
                // other contestant within 4 m (H09 holds open while an actor is down nearby: a crowd would confound the control).
                // The NPC is held still until the gate leaves Dwell, and every halt / impact decision of that gate is logged.
                foreach (var variant in new[] { H09PistonCrusher.Variant.OpposingJaws, H09PistonCrusher.Variant.Ceiling })
                {
                    float t0 = Time.time; H09PistonCrusher g = null;
                    while (g == null && Time.time - t0 < 25f)
                    {
                        foreach (var gg in gates)
                        {
                            if (gg.variant != variant || gg.Phase != PistonPhase.Warning) continue;
                            bool clear = true;
                            foreach (var lp in director.LivingPositions) if ((lp - gg.transform.position).sqrMagnitude < 16f) { clear = false; break; }
                            if (clear) { g = gg; break; }
                        }
                        if (g == null) yield return null;
                    }
                    var a = Pick();
                    if (g == null || a == null) { Check($"QA-022c H09 {variant}", false, "no uncrowded gate in Warning within 25 s or no healthy NPC"); continue; }
                    int hp0 = a.Health, hits0 = a.CourseHits, halts0 = g.Halts, holds0 = g.DownHolds;
                    var events = new StringBuilder();
                    System.Action<H09PistonCrusher, int, int, PistonObstruction> onSafety = (p, i, c, cause) =>
                        events.Append($"\n    safety P{i} cycle {c}: {cause} by '{p.PistonHaltBy(i)}' at offset {p.PistonOffset(i):0.000}");
                    System.Action<H09PistonCrusher, int, CourseHitKey, ImpactDecision> onHit = (p, i, k, d) =>
                        events.Append($"\n    impact P{i}: {(d.ignored ? "IGNORED (" + d.reason + ")" : "ACCEPTED dmg " + d.damage + (d.ragdoll ? " ragdoll" : ""))}");
                    g.SafetyResolved += onSafety; g.HitApplied += onHit;
                    var at = g.transform.TransformPoint(new Vector3(0f, 0.05f, 0f));
                    // Isolation (HP4 finding): a gate sends ONE impact per closing to the first body its jaws meet and then holds
                    // open while that body is down, so another contestant walking into the lane during the window takes the hit
                    // instead of the test NPC. Every other contestant's input is paused for the window and restored afterwards.
                    var frozen = new System.Collections.Generic.List<ContestantAgent>();
                    foreach (var o in director.Roster)
                        if (o != a && o.Alive && o.Motor.InputEnabled) { o.Motor.InputEnabled = false; o.Input.Clear(); frozen.Add(o); }
                    events.Append($"\n    isolation: {frozen.Count} other contestants paused for the window");
                    a.Motor.InputEnabled = false; a.Input.Clear();
                    a.Motor.Teleport(at, 0f);
                    float th = Time.time; bool sawHitWindow = false;
                    while (Time.time - th < 4f)
                    {
                        bool inWindow = g.Phase == PistonPhase.Advance || g.Phase == PistonPhase.Dwell;
                        if (inWindow) sawHitWindow = true;
                        else if (sawHitWindow) break;                          // the closing is over
                        yield return null;
                    }
                    var local = g.transform.InverseTransformPoint(a.Motor.transform.position);
                    if (a.Alive) a.Motor.InputEnabled = true;
                    foreach (var o in frozen) if (o.Alive) o.Motor.InputEnabled = true;
                    g.SafetyResolved -= onSafety; g.HitApplied -= onHit;
                    Check($"QA-022c H09 {variant} hits a contestant that does not react", a.CourseHits > hits0 && a.Health < hp0,
                          $"{a.DisplayName} in {g.pieceId} ({g.variant}) from Warning through the closing: HP {hp0}→{a.Health}, course hits {hits0}→{a.CourseHits}, " +
                          $"halts {halts0}→{g.Halts}, down-holds {holds0}→{g.DownHolds}, down {a.IsDown}; NPC at gate-local {local.ToString("F2")}{events}");
                    float tr = Time.time; while (a.IsDown && Time.time - tr < 8f) yield return null;
                    Check($"QA-025 H09 {variant} recovery after a non-lethal hit", a.Alive && !a.IsDown, $"{a.DisplayName}: alive {a.Alive}, standing {!a.IsDown}");
                }
            }
            float end = Time.realtimeSinceStartup + 15f;
            while (lv.IsLive && Time.realtimeSinceStartup < end) yield return null;
            Finish();
        }

        void Finish()
        {
            if (Done) return;
            Done = true;
            log.Append($"\nlive hazard counters (max while live): H10 impacts sent {maxH10Sent}, with effect {maxH10Effect}, cycles {maxH10Cycle}; H09 hits accepted {maxH09Accepted}\n");
            log.Append($"result: {Passed} PASS / {Failed} FAIL; real {Time.realtimeSinceStartup - start:0.0}s\n");
            if (!string.IsNullOrEmpty(outputFile)) { Directory.CreateDirectory(Path.GetDirectoryName(outputFile)); File.WriteAllText(outputFile, log.ToString()); }
            Debug.Log($"[NPC006] hazard probe {Passed} PASS / {Failed} FAIL");
        }
    }
}
