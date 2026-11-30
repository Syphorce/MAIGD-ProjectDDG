using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-003 — QA ONLY (scripted evidence, never part of a playtest; added at runtime by QA tooling, inactive otherwise).
    /// Records one journey: run states, Level 02 phases, transitions, eliminations (who / cause / module / time), course and
    /// projectile knockdowns, per-archetype traversal metrics, frame times while live, and the payout record; writes a text report
    /// when the run reaches a result or the watchdog (QA-003: ≤ 300 s) fires.
    /// </summary>
    public class Npc003JourneyProbe : MonoBehaviour
    {
        public ContestantDirector director;
        public string label = "journey";
        public string outputFile = "";
        [Tooltip("QA-003 watchdog: the probe stops and reports TIMEOUT (never PASS) after this many real seconds.")]
        public float watchdogSeconds = 280f;
        [Tooltip("Stop at the first result screen (Victory/Defeat/FinaleResult/Ending).")]
        public bool stopAtResult = true;

        /// <summary>
        /// QA setup in one call (Play Mode, scene in READY): in-memory profile (no save file is touched), runtime config copy,
        /// optional QA invulnerability, the scripted human autopilot, optional accelerated clock, and this probe. Returns the probe.
        /// </summary>
        public static Npc003JourneyProbe StartQa(string label, string outputFile, bool humanInvulnerable, float timeScale = 1f, float watchdog = 280f)
        {
            var d = FindFirstObjectByType<ContestantDirector>();
            if (d == null || !d.IsReady) return null;
            ProfileHost.StoreFactoryOverride = () => new DeathDebt.Core.Profile.MemoryProfileStore();
            var host = FindFirstObjectByType<ProfileHost>();
            if (host != null) host.Load();
            ProfileHost.StoreFactoryOverride = null;
            var cfg = d.UseRuntimeConfigCopy();
            cfg.qaHumanInvulnerable = humanInvulnerable;
            d.QaTimeScale = timeScale;
#if UNITY_EDITOR
            // TNC-FINAL-001 A02 QA: Editor journeys opt in to the autopilot's legitimate card purchases with EditorPref TNC.QaBuyCards.
            if (UnityEditor.EditorPrefs.GetBool("TNC.QaBuyCards", false)) ContestantDirector.QaShopBuyCards = true;
            // TNC-FINAL-001 A02 stacking STRESS (labelled, never a qualifying run): EditorPref TNC.QaStressGrants = "C11:40,C09:20".
            ContestantDirector.QaStressGrants = UnityEditor.EditorPrefs.GetString("TNC.QaStressGrants", "");
            // TNC-FINAL-001 A04 QA: EditorPref TNC.PresentationProbeDir = a folder -> the visible-presentation probe records this journey.
            var probeDir = UnityEditor.EditorPrefs.GetString("TNC.PresentationProbeDir", "");
            if (!string.IsNullOrEmpty(probeDir)) { var pp = TncPresentationProbe.Begin(System.IO.Path.Combine(probeDir, label.Replace(' ', '_').Replace('(', '_').Replace(')', '_'))); if (pp != null) pp.maxSeconds = watchdog + 30f; }
#endif
            var p = d.gameObject.AddComponent<Npc003JourneyProbe>();
            p.director = d;
            p.label = label;
            p.outputFile = outputFile;
            p.watchdogSeconds = watchdog;
            p.falls = d.gameObject.GetComponent<Npc006FallDiagnostics>();
            if (p.falls == null) p.falls = d.gameObject.AddComponent<Npc006FallDiagnostics>(); // TNC-NPC-006 GD-19
            p.falls.director = d;
            d.EnableQaAutopilot();
            return p;
        }

        public Npc006FallDiagnostics falls;
        string lastSnapCourse = "";
        public bool Done { get; private set; }
        public string Outcome { get; private set; } = "";
        public string Report { get; private set; } = "";

        readonly StringBuilder events = new StringBuilder();
        readonly List<float> frames = new List<float>();
        readonly List<float> l02Frames = new List<float>();
        float start;
        RunState lastState;
        int lastPhase = -2;
        int maxDown, maxAirborne, ragdollStarts;
        readonly Dictionary<ContestantAgent, bool> wasDown = new Dictionary<ContestantAgent, bool>();
        readonly Dictionary<ContestantAgent, bool> wasAlive = new Dictionary<ContestantAgent, bool>();
        bool humanWasDown;
        // Fall diagnosis: what each contestant was doing in the last second before it left play.
        readonly Dictionary<ContestantAgent, Queue<string>> recent = new Dictionary<ContestantAgent, Queue<string>>();
        float nextSample;
        int humanRagdolls;
        long walletStart, debtStart;

        // TNC-FINAL-001: every journey report counts the errors/exceptions logged while it ran (a run with an error flood is not clean).
        int logErrors, logExceptions;
        readonly Dictionary<string, int> errorKinds = new Dictionary<string, int>();
        void OnEnable() { Application.logMessageReceived += CountLog; }
        void OnDisable() { Application.logMessageReceived -= CountLog; }
        void CountLog(string msg, string stack, LogType t)
        {
            if (t != LogType.Error && t != LogType.Exception && t != LogType.Assert) return;
            if (t == LogType.Exception) logExceptions++; else logErrors++;
            string k = msg == null ? "" : msg.Length > 120 ? msg.Substring(0, 120) : msg;
            k = k.Replace('\n', ' ');
            if (errorKinds.Count < 12 || errorKinds.ContainsKey(k)) errorKinds[k] = errorKinds.TryGetValue(k, out var c) ? c + 1 : 1;
        }
        string ErrorSummary()
        {
            var e = new StringBuilder($"log errors {logErrors}, exceptions {logExceptions}; ragdoll orphan rebuilds {DeathDebt.Experimental.RuntimeRagdollRig.OrphanRebuilds}\n");
            foreach (var kv in errorKinds) e.Append($"  {kv.Value}x {kv.Key}\n");
            return e.ToString();
        }

        void Start()
        {
            start = Time.realtimeSinceStartup;
            if (director == null) director = FindFirstObjectByType<ContestantDirector>();
            lastState = director.run.State;
            walletStart = director.run.Economy != null ? director.run.Economy.Wallet : 0;
            debtStart = director.run.Economy != null ? director.run.Economy.Debt : 0;
            Log($"probe start '{label}' state {lastState}; {director.Level02Report}; wallet {walletStart} debt {debtStart}");
        }

        void Log(string s) => events.Append($"[{Time.realtimeSinceStartup - start,6:0.0}s real | t {Time.time,6:0.0}] {s}\n");

        void Update()
        {
            if (Done || director == null || !director.IsReady) return;
            var run = director.run;
            var lv = director.Level02;
            if (run.State != lastState)
            {
                Log($"state {lastState} → {run.State} (minigame {run.MinigameIndex + 1}/{run.MinigameCount}{(run.InFinale ? ", finale" : "")}) living {director.LivingContestants}");
                lastState = run.State;
            }
            if (lv != null && lv.Phase != lastPhase)
            {
                if (lv.Phase >= 0) Log($"L02 phase {lv.Phase + 1}/{lv.PhaseCount} {lv.ActiveModule?.moduleId} at level {lv.LevelSeconds:0.0}s; living {director.LivingContestants}");
                lastPhase = lv.Phase;
            }
            // TNC-NPC-006: one snapshot per course, 10 s before its last module ends (where is everybody, and why).
            if (lv != null && lv.IsLive && lv.PhaseCount > 0 && lv.Phase == lv.PhaseCount - 1 && lv.PhaseRemaining < 10f && lastSnapCourse != lv.courseId + lv.Transitions)
            {
                lastSnapCourse = lv.courseId + lv.Transitions;
                var lm = lv.ActiveModule;
                Log($"SNAPSHOT {lv.courseId} last module {lm?.moduleId}, {lv.PhaseRemaining:0.0}s left (module-local x,z | nav | target | brain):");
                var hl = lm != null ? lm.transform.InverseTransformPoint(director.human.transform.position) : Vector3.zero;
                Log($"      YOU ({hl.x:0.0},{hl.z:0.0}) final zone {(lm != null && lm.InFinalZone(director.human.transform.position) ? "IN" : "out")}");
                if (lm != null)
                    foreach (var p in lm.Pieces)
                        if (p is DeathDebt.Experimental.CourseKit.CourseBumperDoor bd)
                            Log($"      door {bd.pieceId}: fake {bd.IsFake}, open {bd.IsOpen}, bumps {bd.Bumps}, active {bd.PieceActive}");
                foreach (var a in director.Roster)
                {
                    if (!a.Alive) continue;
                    var l = lm != null ? lm.transform.InverseTransformPoint(a.transform.position) : Vector3.zero;
                    var nv = a.Brain.Navigator;
                    Log($"      {a.DisplayName} ({l.x:0.0},{l.z:0.0}) {(lm != null && lm.InFinalZone(a.transform.position) ? "IN" : "out")} | {nv.State} | {(nv.Target != null ? nv.Target.nodeId : "-")} | {a.Brain.Reason} | brakes {a.Brain.EdgeGuardBrakes}");
                }
            }
            bool sample = Time.time >= nextSample;
            if (sample) nextSample = Time.time + 0.25f;
            int down = 0, air = 0;
            foreach (var a in director.Roster)
            {
                if (!a.InRoster) continue;
                bool d = a.IsDown;
                if (d) down++;
                if (d && a.Reaction != null && a.Reaction.Ragdoll != null && a.Reaction.Ragdoll.IsPhysical && a.Reaction.Ragdoll.Hips != null && a.Reaction.Ragdoll.Hips.transform.position.y - a.transform.position.y > 1.2f) air++;
                if (sample && a.Alive)
                {
                    if (!recent.TryGetValue(a, out var q)) recent[a] = q = new Queue<string>();
                    var n = a.Brain.Navigator;
                    var p = a.transform.position;
                    q.Enqueue($"t{Time.time:0.0} ({p.x - 250f:0.0},{p.y:0.0},{p.z:0.0}) {(a.IsDown ? "DOWN " + a.Reaction.Current : (a.Motor.IsGrounded ? "gnd" : "AIR"))} nav[{n.State}] tgt {(n.Target != null ? n.Target.nodeId : "-")} v{a.Motor.Velocity.magnitude:0.0}");
                    while (q.Count > 5) q.Dequeue();
                }
                wasDown.TryGetValue(a, out var wd);
                if (d && !wd && a.Alive) ragdollStarts++;
                wasDown[a] = d;
                if (wasAlive.TryGetValue(a, out var wa) && wa && !a.Alive)
                {
                    var m = lv != null && lv.RootActive ? lv.ModuleAt(a.transform.position) : null;
                    Log($"ELIMINATED {a.DisplayName} {a.Archetype}: {a.EliminationCause}{(lv != null && lv.RootActive ? $" | L02 t {lv.LevelSeconds:0.0}s module {(m != null ? m.moduleId : "-")}" : $" | ART03 minigame {run.MinigameIndex + 1}")}");
                    if (recent.TryGetValue(a, out var hist)) foreach (var h in hist) Log("      before: " + h);
                }
                wasAlive[a] = a.Alive;
            }
            var hr = director.HumanReaction;
            bool hd = hr != null && hr.Current != HazardLabReactionController.State.Controlled;
            if (hd && !humanWasDown) { humanRagdolls++; down++; }
            humanWasDown = hd;
            maxDown = Mathf.Max(maxDown, down);
            maxAirborne = Mathf.Max(maxAirborne, air);
            if (run.State == RunState.Wave)
            {
                frames.Add(Time.unscaledDeltaTime * 1000f);
                if (lv != null && lv.IsLive) l02Frames.Add(Time.unscaledDeltaTime * 1000f);
            }
            bool result = run.State == RunState.Victory || run.State == RunState.Defeat || run.State == RunState.FinaleResult || run.State == RunState.Ending;
            // TNC-A7: the Final Gauntlet follows the Race 3 victory (entered automatically): keep recording through the finale result.
            bool a7FinaleNext = run.State == RunState.Victory && TncA7Show.Active && run.FinaleOffered;
            if (stopAtResult && result && !run.PresentationHeld && !a7FinaleNext) Finish(run.State.ToString());
            else if (Time.realtimeSinceStartup - start > watchdogSeconds) Finish("TIMEOUT (watchdog)");
        }

        static string Pct(List<float> v)
        {
            if (v.Count == 0) return "n/a";
            var s = new List<float>(v); s.Sort();
            float P(float q) => s[Mathf.Clamp(Mathf.RoundToInt(q * (s.Count - 1)), 0, s.Count - 1)];
            int over = 0; foreach (var x in s) if (x > 33.3f) over++;
            return $"n {s.Count} p50 {P(0.5f):0.0} / p95 {P(0.95f):0.0} / p99 {P(0.99f):0.0} / max {s[s.Count - 1]:0.0} ms; >33.3 ms {100f * over / s.Count:0.00}%";
        }

        public void Finish(string outcome)
        {
            if (Done) return;
            Done = true;
            Outcome = outcome;
            var run = director.run;
            var lv = director.Level02;
            var sb = new StringBuilder();
            sb.Append($"# TNC-NPC-003 journey '{label}' — SCRIPTED (QA autopilot), not a playtest\n");
            sb.Append($"outcome: {outcome}; real {Time.realtimeSinceStartup - start:0.0}s; final cause '{run.FinalCause}'; living at end {director.LivingContestants}/{director.AttemptPopulation}\n");
            sb.Append(ErrorSummary());
            sb.Append($"config: {director.Level02Report}\n");
            sb.Append($"frames (Wave, all levels): {Pct(frames)}\nframes (Level 02 live): {Pct(l02Frames)}\n");
            sb.Append($"ragdoll starts (NPC) {ragdollStarts}; human ragdolls {humanRagdolls}; max down at once {maxDown}; max airborne at once {maxAirborne}\n");
            if (lv != null)
            {
                sb.Append($"L02: transitions {lv.Transitions} ({lv.LastTransitionReport}); pit eliminations {lv.PitEliminations} (collapsed floor {lv.CollapseEliminations}); pit resets {lv.PitResets}; human final-area {lv.HumanFinalZoneSeconds:0.0}s\n");
                sb.Append("\n## Level 02 progress (DR-08)\n").Append(lv.ProgressReport());
            }
            sb.Append("\n## Traversal by contestant (navigator + brain)\nwho | archetype | alive | route choices | boards/alights | sweeper waits/crossings | door tries/fakes learned | jumps(nav/evasive) | relocalize | wait s | ledge avoids | course hits | ragdolls\n");
            var byArch = new Dictionary<ContestantArchetype, int[]>();
            foreach (var a in director.Roster)
            {
                var n = a.Brain.Navigator;
                sb.Append($"{a.DisplayName} | {a.Archetype} | {(a.Alive ? "yes" : "OUT: " + a.EliminationCause)} | {string.Join(",", n.ChoiceLog)} | {n.PlatformBoards}/{n.PlatformAlights} | {n.SweeperWaits}/{n.SweeperCrossings} | {n.DoorTries}/{n.DoorFakesLearned} | {n.Jumps}/{a.Brain.EvasiveJumps} | {n.Relocalizations} | {n.WaitSeconds:0} | {a.Brain.LedgeAvoids} | {a.CourseHits} | {a.RagdollHits}\n");
                if (!byArch.TryGetValue(a.Archetype, out var agg)) byArch[a.Archetype] = agg = new int[6];
                agg[0]++; if (a.Alive) agg[1]++;
                foreach (var c in n.ChoiceLog) { if (c.Contains("BEAM")) agg[2]++; if (c.Contains("BOARD")) agg[3]++; }
                agg[4] += Mathf.RoundToInt(n.WaitSeconds); agg[5] += a.Brain.EvasiveJumps;
            }
            sb.Append("\n## By archetype\narchetype | n | alive | beam choices | platform choices | total wait s | evasive jumps\n");
            foreach (var kv in byArch) sb.Append($"{kv.Key} | {kv.Value[0]} | {kv.Value[1]} | {kv.Value[2]} | {kv.Value[3]} | {kv.Value[4]} | {kv.Value[5]}\n");
            var v = director.LastVictory;
            sb.Append("\n## Economy\n");
            sb.Append($"wallet {walletStart} → {(run.Economy != null ? run.Economy.Wallet : 0)}; debt {debtStart} → {(run.Economy != null ? run.Economy.Debt : 0)}\n");
            var s = run.Session;
            if (s != null) sb.Append($"run {s.RunId}: outcome {s.Outcome}; terminal tx {(s.TerminalTransaction != null ? s.TerminalTransaction.TransactionId + " " + s.TerminalTransaction.Status : "-")}; carried {s.CarriedCash}; victory pot {s.VictoryPot}\n");
            if (v != null) sb.Append($"victory split: pot {v.pot} / {v.survivors} survivors = {v.sharePerSurvivor} (house {v.houseRemainder}); human banked {v.humanBanked}; NPC shares {v.npcSurvivors.Length}\n");
            if (director.Stats != null) sb.Append("\n## NPC-005 stage statistics (observer)\n").Append(director.Stats.Report());
            if (falls != null) sb.Append("\n## NPC-006 fall diagnostics (GD-19)\n").Append(falls.Report());
            sb.Append("\n## NPC-006 traversal safety (GD-19) and timed hazards (GD-20/21)\nwho | edge-guard brakes | air corrections | slide run-out refusals | escape redirects | take-off aborts | realigns | hazard waits/crossings/forced | last abort\n");
            foreach (var a in director.Roster)
            {
                var n = a.Brain.Navigator; var br = a.Brain;
                sb.Append($"{a.DisplayName} | {br.EdgeGuardBrakes} | {br.AirCorrections} | {br.SlideRunoutRefusals} | {br.EscapeRedirects} | {n.TakeoffAborts} | {n.Realigns} | {n.HazardWaits}/{n.HazardCrossings}/{n.HazardForced} | {n.LastAbort}\n");
            }
            if (lv != null) sb.Append($"recovery placements: safe {lv.SafePlacements}, after a repeated fall {lv.RepeatFallPlacements}; lethal-pit eliminations {lv.LethalPitEliminations}\n");
            if (lv != null && lv.levelRoot != null)
            {
                foreach (var h9 in lv.levelRoot.GetComponentsInChildren<DeathDebt.Experimental.CourseKit.Hazards.H09PistonCrusher>(true))
                    sb.Append($"H09 {h9.pieceId} ({h9.variant}): cycles {h9.CyclesStarted}, hits issued {h9.HitsIssued} / accepted {h9.HitsAccepted}, halts {h9.Halts}, down-holds {h9.DownHolds}\n");
                foreach (var h10 in lv.levelRoot.GetComponentsInChildren<DeathDebt.Experimental.CourseKit.Hazards.PulseFloorPiece>(true))
                    sb.Append($"H10 {h10.pieceId}: valid {h10.IsValid}, cycles {h10.LabCycleIndex}, impacts sent {h10.ImpactsSent} / with effect {h10.ImpactsWithEffect} / ignored {h10.ImpactsIgnored}, missed controllers {h10.QueryMissedController}, SR-2 violations {h10.Sr2Violations}\n");
            }
            sb.Append("\n## NPC-006 healing parity (GD-17): earnings\n");
            foreach (var e in director.EarningLedger) sb.Append(e).Append('\n');
            sb.Append("\n## NPC-006 healing parity (GD-17): heal opportunities\n");
            foreach (var h in director.HealLedger) sb.Append(h.ToString()).Append('\n');
            sb.Append("\n## Addendum 01: continuous competition (per course stage; flow metrics in every mode for comparison)\n");
            sb.Append($"competition: {director.CompetitionReport}\n");
            foreach (var c in director.AllCourses)
            {
                if (c == null || c.OccupiedFrames == 0) continue;
                sb.Append("\n### ").Append(c.courseId).Append('\n').Append(c.FlowReport()).Append(c.FlowTable());
                if (c.EventLog.Count > 0) { sb.Append("events:\n"); foreach (var e in c.EventLog) sb.Append("  ").Append(e).Append('\n'); }
            }
            sb.Append("\n## Addendum 01: cash pickups credited (GD-25)\n");
            foreach (var e in director.PickupLedgerLines) sb.Append(e).Append('\n');
            sb.Append("\n## Addendum 01: NPC cash decisions (last state per contestant)\n");
            foreach (var a2 in director.Roster) { var n2 = a2.Brain.Navigator; if (n2.CashDetoursStarted > 0) sb.Append($"{a2.DisplayName} {a2.Archetype}: detours {n2.CashDetoursStarted}, abandoned {n2.CashDetoursAbandoned}, last '{n2.CashState}', purse pickups {a2.Purse.pickups} (+{a2.Purse.pickupCash})\n"); }
            sb.Append("\n## Timeline\n").Append(events);
            Report = sb.ToString();
            if (!string.IsNullOrEmpty(outputFile))
            {
                try { Directory.CreateDirectory(Path.GetDirectoryName(outputFile)); File.WriteAllText(outputFile, Report); }
                catch (System.Exception e) { Debug.LogWarning("[NPC003] probe write failed: " + e.Message); }
            }
            Debug.Log($"[NPC003] journey '{label}' finished: {outcome}");
        }
    }
}
