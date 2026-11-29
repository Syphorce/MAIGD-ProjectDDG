using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-006 HCD Addendum 01 — QA ONLY adversarial lifecycle checks on a live continuous Stage 1 (Launch ▸ Stage 01 only with the
    /// Target / EXP-C / EXP-D experiment). It manipulates contestants on purpose (teleports, paused input) to exercise the edges a
    /// natural run rarely reaches, then checks the rules; the race results of a probed run are NOT balance evidence.
    /// <list type="bullet">
    /// <item>QA-067 two NPCs touch one pickup in the same frame → exactly one credit.</item>
    /// <item>QA-069 the claimant leaves and re-enters the spot → no second credit; the ledger refuses a direct re-claim.</item>
    /// <item>QA-066 / QA-068 the human takes a pickup → the human's carried cash +value − deduction; every NPC purse unchanged.</item>
    /// <item>QA-050 / QA-051 an ordinary edge fall in a live (non-collapsing) module → damage + reset in that module, never ahead.</item>
    /// <item>QA-049 / QA-051 a fall into a collapsed module → MISSED ESCAPE elimination (no recovery into it).</item>
    /// <item>QA-061 a qualified contestant takes no course damage; no cannon shot is aimed at a qualified contestant.</item>
    /// <item>QA-046 / QA-047 / QA-082 collapse follows the schedule, warning first; a collapsed module is cleaned up.</item>
    /// <item>QA-044 / QA-056 / QA-060 / QA-064 simultaneous occupancy, first finisher does not end the stage, no duplicate
    /// qualification, stage resolution.</item>
    /// <item><see cref="humanIdle"/>: the human never moves → QA-058 / QA-063 the human times out at the deadline (existing defeat flow)
    /// although NPCs qualified.</item>
    /// </list>
    /// Watchdog: <see cref="watchdogSeconds"/> real (QA-003).
    /// </summary>
    public class Npc006ContinuousProbe : MonoBehaviour
    {
        public ContestantDirector director;
        public string outputFile = "";
        public float watchdogSeconds = 150f;
        public bool humanIdle;
        public bool Done { get; private set; }
        public int Passed { get; private set; }
        public int Failed { get; private set; }
        readonly StringBuilder log = new StringBuilder();
        float realStart;
        int shotsAtQualified, shotsAfterFirstQualify;

        public static Npc006ContinuousProbe Begin(string file, bool humanIdle, float timeScale)
        {
            var d = FindFirstObjectByType<ContestantDirector>();
            if (d == null || !d.IsReady) return null;
            var j = Npc003JourneyProbe.StartQa(humanIdle ? "NPC006 continuous probe (human idle)" : "NPC006 continuous probe", "", false, timeScale, 280f);
            if (j != null) j.stopAtResult = false;
            var p = d.gameObject.AddComponent<Npc006ContinuousProbe>();
            p.director = d; p.outputFile = file; p.humanIdle = humanIdle;
            return p;
        }

        void Start()
        {
            realStart = Time.realtimeSinceStartup;
            if (director.spawner != null) director.spawner.ShotTargeted += OnShot;
            StartCoroutine(Run());
        }

        void OnDestroy() { if (director != null && director.spawner != null) director.spawner.ShotTargeted -= OnShot; }

        void OnShot(DeathDebt.HazardDefinition def, Transform target, bool cannon)
        {
            var lv = director.Level02;
            if (lv == null || !lv.Free || lv.QualifiedCount == 0) return;
            shotsAfterFirstQualify++;
            var a = director.AgentFor(target);
            bool q = a != null ? a.Qualified : target == director.human.transform && lv.HumanQualified;
            if (q) shotsAtQualified++;
        }

        void Check(string id, bool ok, string detail) { if (ok) Passed++; else Failed++; log.Append($"{(ok ? "PASS" : "FAIL")} {id}: {detail}\n"); }

        void Update()
        {
            if (!Done && Time.realtimeSinceStartup - realStart > watchdogSeconds) { Check("WATCHDOG", false, $"probe exceeded {watchdogSeconds:0} s real (QA-003): not a pass"); Finish(); }
        }

        ContestantAgent PickHealthy(HashSet<ContestantAgent> used)
        {
            foreach (var a in director.Roster) if (a.InRoster && a.Alive && !a.IsDown && !a.Qualified && a.Health == a.MaxHealth && !used.Contains(a)) { used.Add(a); return a; }
            foreach (var a in director.Roster) if (a.InRoster && a.Alive && !a.IsDown && !a.Qualified && !used.Contains(a)) { used.Add(a); return a; }
            return null;
        }

        static L02Module Mod(Level02Controller lv, string id) { foreach (var m in lv.Sequence) if (m != null && m.moduleId == id) return m; return null; }

        L02CashPickup FreePickup(Level02Controller lv, params string[] modules)
        {
            foreach (var id in modules) { var m = Mod(lv, id); if (m == null) continue; foreach (var p in m.Pickups) if (p != null && p.Available) return p; }
            return null;
        }

        IEnumerator WaitStage(Level02Controller lv, float t) { while (lv.IsLive && lv.LevelSeconds < t) yield return null; }
        IEnumerator WaitReal(float s) { float e = Time.realtimeSinceStartup + s; while (Time.realtimeSinceStartup < e) yield return null; }

        IEnumerator Run()
        {
            float g0 = Time.realtimeSinceStartup;
            Level02Controller lv = null;
            while ((lv == null || !lv.IsLive) && Time.realtimeSinceStartup - g0 < 40f) { lv = director.Level02; yield return null; }
            log.Append($"# TNC-NPC-006 Addendum 01 continuous-competition probe — SCRIPTED adversarial checks, not a playtest{(humanIdle ? " (HUMAN IDLE)" : "")}\nlaunch: {director.CompetitionReport}\n");
            if (lv == null || !lv.IsLive || !lv.Free) { Check("SETUP", false, $"no live continuous stage (free {(lv != null && lv.Free)})"); Finish(); yield break; }
            log.Append($"course {lv.courseId} {lv.config.progression}, cash {lv.CashEnabled}, deadline {lv.StageDeadline:0}s; schedule: {lv.ScheduleReport}\n");
            var econ = director.run.BalanceSettings != null ? director.run.BalanceSettings.ToEconomyConfig() : new Core.Economy.EconomyConfig();
            var used = new HashSet<ContestantAgent>();
            if (humanIdle) director.human.InputEnabled = false;

            if (!humanIdle && lv.CashEnabled)
            {
                yield return WaitStage(lv, 1.5f);
                // ---- QA-067 simultaneous contact ----
                var p = FreePickup(lv, "L02-M04", "L02-M05", "L02-M03");
                var a = PickHealthy(used); var b = PickHealthy(used);
                if (p != null && a != null && b != null)
                {
                    long pa = a.Purse.carriedCash, pb = b.Purse.carriedCash; int claims0 = lv.PickupLedger.Claims;
                    a.Motor.InputEnabled = false; a.Input.Clear(); b.Motor.InputEnabled = false; b.Input.Clear();
                    a.Motor.Teleport(p.Position + new Vector3(0.12f, 0.05f, 0f), 0f);
                    b.Motor.Teleport(p.Position + new Vector3(-0.12f, 0.05f, 0f), 0f);
                    yield return WaitReal(0.6f);
                    long da = a.Purse.carriedCash - pa, db = b.Purse.carriedCash - pb, credit = ContinuousCompetition.NpcPickupCredit(p.value, econ.DeductionRate);
                    int pl = CreditLines(p.pickupId, out string pw);
                    // Oracle per pickup (C1b lesson: other NPCs' claims elsewhere move the global claim counter legitimately).
                    Check("QA-067 simultaneous contact pays once", !p.Available && pl == 1 && (da == credit && db == 0 || db == credit && da == 0),
                          $"{p.pickupId} value {p.value}: {a.DisplayName} +{da}, {b.DisplayName} +{db} (expected exactly one +{credit}); credit lines for it {pl} (to {pw}); claimed by {p.ClaimedBy}; ledger claims (all pickups) {claims0}→{lv.PickupLedger.Claims}");
                    // ---- QA-069 re-entry farming ----
                    // Oracle per pickup (C1a lesson: stepping back put the claimant on ANOTHER pickup, a legitimate credit): this pickup
                    // must have exactly one credit line and the claimant's purse must hold this pickup's key once.
                    var claimant = da > 0 ? a : b; int pickups0 = claimant.Purse.pickups;
                    claimant.Motor.Teleport(p.Position + new Vector3(0f, 0.05f, 2.2f), 0f);
                    yield return WaitReal(0.3f);
                    claimant.Motor.Teleport(p.Position + new Vector3(0f, 0.05f, 0f), 0f);
                    yield return WaitReal(0.5f);
                    bool direct = lv.PickupLedger.TryClaim(p.pickupId, claimant.DisplayName, true);
                    int lines = CreditLines(p.pickupId, out string who);
                    Check("QA-069 no farming through re-entry", lines == 1 && who == claimant.DisplayName && !direct,
                          $"{claimant.DisplayName} left and re-entered {p.pickupId}: credit lines for it {lines} (to {who}); direct ledger re-claim accepted {direct}; claimant's other pickups meanwhile {claimant.Purse.pickups - pickups0}");
                    a.Motor.InputEnabled = true; b.Motor.InputEnabled = true;
                }
                else Check("QA-067/069", false, $"setup: pickup {(p != null ? p.pickupId : "none")} / NPCs {(a != null)} {(b != null)}");

                // ---- QA-066 / QA-068 human credit only to the human ----
                var hp = FreePickup(lv, "L02-M05", "L02-M04", "L02-M03");
                if (hp != null)
                {
                    var eco = director.run.EnsureEconomy();
                    long carried0 = eco.CarriedCash, debt0 = eco.Debt, npcSum0 = 0; foreach (var n in director.Roster) npcSum0 += n.Purse.carriedCash;
                    int npcLines0 = director.PickupLedgerLines.Count;
                    var homePos = director.human.transform.position;
                    director.human.InputEnabled = false;
                    director.human.Teleport(hp.Position + new Vector3(0f, 0.05f, 0f), 0f);
                    yield return WaitReal(0.6f);
                    long npcSum1 = 0; foreach (var n in director.Roster) npcSum1 += n.Purse.carriedCash;
                    long expect = hp.value - (debt0 > 0 ? (long)decimal.Floor(hp.value * econ.DeductionRate) : 0);
                    int lines = CreditLines(hp.pickupId, out string who);
                    // Oracle per pickup (C1a lesson: an unrelated NPC claim in the same window changed the NPC total legitimately).
                    long otherNpcCredits = NpcCreditsSince(npcLines0);
                    Check("QA-066/068 the human's pickup credits only the human", eco.CarriedCash - carried0 == expect && lines == 1 && who == "YOU" && npcSum1 - npcSum0 == otherNpcCredits,
                          $"{hp.pickupId} value {hp.value}: human carried {carried0}→{eco.CarriedCash} (expected +{expect}); credit lines for it {lines} (to {who}); NPC purses total {npcSum0}→{npcSum1} = exactly their own other pickups (+{otherNpcCredits})");
                    director.human.Teleport(homePos, 0f);
                    director.human.InputEnabled = true;
                }
                else Check("QA-066/068", false, "setup: no free pickup in M03-M05");
            }

            // ---- QA-050 / QA-051 ordinary edge fall in a live module ----
            yield return WaitStage(lv, 6f);
            var m3 = Mod(lv, "L02-M03");
            var c = PickHealthy(used);
            if (m3 != null && c != null && !m3.CollapseWarning && !m3.Collapsed)
            {
                int hp0 = c.Health;
                var fall = m3.transform.TransformPoint(new Vector3(m3.width * 0.5f + 2.5f, 1f, m3.length * 0.5f));
                c.Motor.InputEnabled = false; c.Input.Clear();
                c.Motor.Teleport(fall, 0f);
                float t0 = Time.realtimeSinceStartup;
                while (Time.realtimeSinceStartup - t0 < 6f && c.transform.position.y > lv.FloorY - lv.config.pitDepth - 0.5f && Vector3.Distance(c.transform.position, fall) < 6f) yield return null;
                yield return WaitReal(0.3f);
                var at = m3.transform.InverseTransformPoint(c.transform.position);
                bool inM3 = m3.Contains(c.transform.position);
                Check("QA-050/051 ordinary edge fall: damage + reset in the same module, never ahead", c.Alive && c.Health == hp0 - lv.EdgeDamage(m3) && inM3 && at.z <= m3.length * 0.5f + 1.0f,
                      $"{c.DisplayName}: HP {hp0}→{c.Health} (edge damage {lv.EdgeDamage(m3)}), alive {c.Alive}, now in {(inM3 ? m3.moduleId : "-")} at local z {at.z:0.0} (fell at z {m3.length * 0.5f:0.0})");
                c.Motor.InputEnabled = true;
            }
            else Check("QA-050/051", false, $"setup: M03 {(m3 != null)} live {(m3 != null && !m3.CollapseWarning)} NPC {(c != null)}");

            // ---- QA-049 / QA-051 missed escape (fall into a collapsed module) — Pursuit only ----
            var m1 = Mod(lv, "L02-M01");
            if (!lv.Pursuit) log.Append("N/A QA-049/051/082 (collapse): this stage is not Pursuit\n");
            else {
            float dl1 = m1 != null ? lv.DeadlineAt(m1.Center) : 999f;
            yield return WaitStage(lv, dl1 + 1.0f);
            var e = PickHealthy(used);
            if (m1 != null && e != null && m1.Collapsed)
            {
                e.Motor.InputEnabled = false; e.Input.Clear();
                var over = m1.transform.TransformPoint(new Vector3(-1.5f, 0.5f, m1.length * 0.5f));
                e.Motor.Teleport(over, 0f);
                float t0 = Time.realtimeSinceStartup;
                while (e.Alive && Time.realtimeSinceStartup - t0 < 6f) yield return null;
                Check("QA-049/051 a collapsed module is never a recovery point: missed escape", !e.Alive && e.EliminationCause.Contains("MISSED ESCAPE"),
                      $"{e.DisplayName}: alive {e.Alive}, cause '{e.EliminationCause}'");
                // QA-082 cleanup of the collapsed module
                bool pickupsOff = true; foreach (var p in m1.Pickups) if (p != null && p.Available) pickupsOff = false;
                Check("QA-082 collapsed module cleaned up", !m1.HazardsActive && pickupsOff && !lv.CannonMayFire(m1.Center),
                      $"{m1.moduleId}: hazards active {m1.HazardsActive}, pickups still available {!pickupsOff}, a cannon there may fire {lv.CannonMayFire(m1.Center)}");
            }
            else Check("QA-049/051", false, $"setup: M01 collapsed {(m1 != null && m1.Collapsed)} at stage {lv.LevelSeconds:0.0}s, NPC {(e != null)}");
            }

            // ---- QA-061 qualified immunity ----
            float g1 = Time.realtimeSinceStartup;
            ContestantAgent q = null;
            while (lv.IsLive && q == null && Time.realtimeSinceStartup - g1 < 80f) { foreach (var a in director.Roster) if (a.Alive && a.Qualified) { q = a; break; } if (q == null) yield return null; }
            if (q != null)
            {
                int hp0 = q.Health;
                q.ApplyCourseDamage(25, "probe", q.transform.position + Vector3.forward, out int applied, out bool died);
                Check("QA-061 a qualified NPC takes no course damage", applied == 0 && q.Health == hp0 && !died, $"{q.DisplayName} (qualified): course damage 25 → applied {applied}, HP {hp0}→{q.Health}");
            }
            else Check("QA-061 NPC", false, "no NPC qualified while the stage was live");
            if (!humanIdle)
            {
                float g2 = Time.realtimeSinceStartup;
                while (lv.IsLive && !lv.HumanQualified && Time.realtimeSinceStartup - g2 < 60f) yield return null;
                if (lv.HumanQualified && lv.IsLive)
                {
                    int hp0 = director.humanHealth.Current;
                    var r = director.humanHealth.ApplyImpactDamage(25, "probe after qualifying", director.human.transform.position + Vector3.forward);
                    Check("QA-061 the qualified human takes no course damage", director.humanHealth.Current == hp0, $"HP {hp0}→{director.humanHealth.Current} (applied {r.damageApplied}); protected {director.humanHealth.Invulnerable}");
                }
                else if (lv.HumanQualified)
                    // QA CP2 F1: the human qualified last, so the stage resolved (AllTerminal) on the same frame and no
                    // live window existed to apply damage in. Not testable in this run — reported N/A, never as a PASS.
                    log.Append($"N/A QA-061 human: the human qualified at the stage's resolution moment (last to qualify, {lv.ResolutionReport}); no live window to test protection in this run\n");
                else Check("QA-061 human", false, $"the human did not qualify (qualified {lv.HumanQualified})");
            }

            // ---- end of stage ----
            float g3 = Time.realtimeSinceStartup;
            while (lv.IsLive && Time.realtimeSinceStartup - g3 < 90f) yield return null;
            var eventsSnapshot = new List<string>(lv.EventLog); // the next attempt's activation clears the course log
            yield return WaitReal(0.5f);
            Check("QA-061 no shot aimed at a qualified contestant", shotsAtQualified == 0, $"{shotsAtQualified} of {shotsAfterFirstQualify} shots after the first qualification were aimed at a qualified contestant");
            Check("QA-060 no duplicate qualification", lv.Qualification.Duplicates == 0, $"{lv.Qualification.Count} qualified, {lv.Qualification.Duplicates} duplicate registrations refused");
            Check("QA-044 simultaneous occupancy", lv.MaxOccupiedModules >= 2, $"max {lv.MaxOccupiedModules} modules occupied at once, avg {(lv.OccupiedFrames > 0 ? lv.OccupiedModuleSum / lv.OccupiedFrames : 0f):0.00}");
            Check("QA-056 the first finisher did not end the stage", lv.FirstQualifyTime < 0f || lv.StageEndTime < 0f || lv.StageEndTime > lv.FirstQualifyTime + 0.5f || lv.QualifiedCount + lv.TimedOutNpcs >= director.AttemptPopulation,
                  $"first qualification {lv.FirstQualifyTime:0.0}s, stage end {lv.StageEndTime:0.0}s, {lv.ResolutionReport}");
            // schedule (QA-046 / QA-047)
            var sched = new StringBuilder(); bool order = true;
            foreach (var s in ScheduleLines(lv)) sched.Append(s).Append("; ");
            foreach (var ln in lv.EventLog) if (ln.Contains("collapsed (cleanup")) { /* collapse logged */ }
            order = CheckOrder(lv, out string why);
            if (lv.Pursuit) Check("QA-046/047 collapse follows the stage schedule, warning first", order, why);
            else log.Append("N/A QA-046/047: no collapse in this mode\n");
            if (humanIdle)
            {
                yield return WaitReal(1.5f);
                Check("QA-058/063 the human who did not finish times out (no advance through NPC qualification)", director.humanHealth.IsDefeated && director.run.FinalCause.StartsWith("Timed out"),
                      $"human defeated {director.humanHealth.IsDefeated}, final cause '{director.run.FinalCause}', run state {director.run.State}; NPCs qualified {lv.QualifiedCount}, NPCs timed out {lv.TimedOutNpcs}; {lv.ResolutionReport}");
            }
            else Check("QA-064 stage resolution", lv.ResolutionReport.Length > 0, lv.ResolutionReport);
            log.Append("\nevents:\n"); foreach (var ln in eventsSnapshot) log.Append("  ").Append(ln).Append('\n');
            Finish();
        }

        /// <summary>Number of credit lines for one pickup id in the director's ledger, and who got the last one.</summary>
        int CreditLines(string id, out string who)
        {
            int n = 0; who = "";
            foreach (var l in director.PickupLedgerLines)
            {
                var parts = l.Split('|');
                if (parts.Length < 3 || !parts[2].Trim().StartsWith(id + " ")) continue;
                n++; who = parts[1].Trim().Split(' ')[0];
            }
            return n;
        }

        /// <summary>Sum of NPC purse credits recorded in the ledger since line <paramref name="from"/>.</summary>
        long NpcCreditsSince(int from)
        {
            long sum = 0;
            for (int i = from; i < director.PickupLedgerLines.Count; i++)
            {
                var l = director.PickupLedgerLines[i];
                int k = l.IndexOf("purse +", System.StringComparison.Ordinal);
                if (k < 0) continue;
                var num = l.Substring(k + 7).Split(' ')[0];
                if (long.TryParse(num, out long v)) sum += v;
            }
            return sum;
        }

        static IEnumerable<string> ScheduleLines(Level02Controller lv) { yield return lv.ScheduleReport; }

        /// <summary>From the event log: every module warns at its scheduled time (± 0.3 s) and collapses at its deadline, warning first.</summary>
        static bool CheckOrder(Level02Controller lv, out string why)
        {
            var warn = new Dictionary<string, float>(); var gone = new Dictionary<string, float>();
            foreach (var ln in lv.EventLog)
            {
                int b = ln.IndexOf(']'); if (b < 0) continue;
                if (!float.TryParse(ln.Substring(1, b - 1).Replace("s", "").Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float t)) continue;
                var rest = ln.Substring(b + 2);
                var id = rest.Split(' ')[0];
                if (rest.Contains(" warning (deadline")) warn[id] = t;
                if (rest.Contains(" collapsed (cleanup")) gone[id] = t;
            }
            var sb = new StringBuilder(); bool ok = gone.Count > 0;
            foreach (var kv in gone)
            {
                bool w = warn.TryGetValue(kv.Key, out float wt);
                float dl = lv.DeadlineAt(Mod(lv, kv.Key) != null ? Mod(lv, kv.Key).Center : Vector3.zero);
                bool good = w && wt < kv.Value && Mathf.Abs(kv.Value - dl) < 0.35f;
                ok &= good;
                sb.Append($"{kv.Key}: warned {(w ? wt.ToString("0.0") : "-")}s, gone {kv.Value:0.0}s (deadline {dl:0.0}s){(good ? "" : " ✗")}; ");
            }
            why = gone.Count == 0 ? "no module collapsed while the stage was live" : sb.ToString();
            return ok;
        }

        void Finish()
        {
            if (Done) return;
            Done = true;
            if (humanIdle && director != null && director.human != null) director.human.InputEnabled = true;
            log.Append($"\nresult: {Passed} PASS / {Failed} FAIL; real {Time.realtimeSinceStartup - realStart:0.0}s\n");
            if (!string.IsNullOrEmpty(outputFile)) { Directory.CreateDirectory(Path.GetDirectoryName(outputFile)); File.WriteAllText(outputFile, log.ToString()); }
            Debug.Log($"[NPC006] continuous probe {Passed} PASS / {Failed} FAIL");
        }
    }
}
