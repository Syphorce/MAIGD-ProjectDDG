using System.Collections.Generic;
using System.Text;
using DeathDebt.Core.Health;
using DeathDebt.Core.Objectives;
using DeathDebt.Experimental.CourseKit;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-006 HCD Addendum 01 — continuous competition on a course stage (GD-23 Pursuit, GD-24 Free Race, GD-25 cash pickups,
    /// GD-26 individual qualification). Active only when this course's (runtime) config says <see cref="Level02Config.progression"/>
    /// is not <see cref="L02Progression.TimedGates"/>; Timed Gates (EXP-A / NPC-005 baseline) keeps the original phase code untouched.
    /// <para><b>One stage owner.</b> This controller owns the stage clock (<see cref="LevelSeconds"/>), the module lifecycle, the collapse
    /// schedule, qualification and the stage result. It reports the result to the run state machine through the existing
    /// external-ruleset seam (<see cref="StageObjective"/>, an <c>ExternalObjectiveEvaluator</c> handed out by the director) — the run
    /// state machine stays the only owner of the run (intro, live, resolve, payout, defeat, intermission). Contestants keep their own
    /// progress (module, qualification) in <see cref="Progress"/> and the <see cref="QualificationBook"/>; nothing here uses a global
    /// "active module" for anyone's navigation.</para>
    /// <para><b>Lifecycle (alternative A, all modules active):</b> at GO every gate opens and every challenge module's hazards start
    /// (each with its own telegraphs), so nobody meets an inactive or freshly started hazard. A module is cleaned up only when it
    /// collapses on the schedule (Pursuit) or the stage ends. Cannons fire only at contestants inside their own module
    /// (<see cref="CannonMayFire"/>, <see cref="CannonMayTarget"/>).</para>
    /// </summary>
    public partial class Level02Controller
    {
        public const string HumanId = "YOU";

        /// <summary>Addendum 01: this course runs continuously (Free Race or Pursuit).</summary>
        public bool Free => config != null && config.progression != L02Progression.TimedGates;
        public bool Pursuit => config != null && config.progression == L02Progression.Pursuit;
        public bool CashEnabled => Free && config.cashPickups;
        /// <summary>Stage deadline in stage seconds (the sum of the phase seconds; 120 in Standard).</summary>
        public float StageDeadline => TotalPhaseSeconds;
        public float StageRemaining => Mathf.Max(0f, StageDeadline - LevelSeconds);

        /// <summary>The run's objective for this stage (set by the director when RSM enters this stage's intro). Null in Timed Gates.</summary>
        public ExternalObjectiveEvaluator StageObjective { get; set; }

        readonly ContinuousCompetition.QualificationBook book = new ContinuousCompetition.QualificationBook();
        readonly ContinuousCompetition.PickupLedger ledger = new ContinuousCompetition.PickupLedger();
        public ContinuousCompetition.QualificationBook Qualification => book;
        public ContinuousCompetition.PickupLedger PickupLedger => ledger;

        /// <summary>TNC-NPC-007 Workstream A: the Treasure Dig arena behind this course's qualified pen (null if the finish module has none).</summary>
        public TreasureDig Dig { get; private set; }
        /// <summary>TNC-NPC-007 REF-02: environmental collapse countdown boards (presentation).</summary>
        readonly TncCollapseBoards collapseBoards = new TncCollapseBoards();
        /// <summary>TNC-NPC-007 REF-04: the qualification spectacle at the pen (runtime, collider-free).</summary>
        public QualificationShow Show { get; private set; }
        int digSeed;

        struct SlotState { public ContinuousCompetition.CollapseSlot slot; public bool warned, dropped, done, barrier; }
        readonly List<SlotState> schedule = new List<SlotState>();
        public string ScheduleReport { get; private set; } = "";

        bool freeStarted, freeResolved;
        bool humanProtectSaved, humanInvulnBefore;
        public bool HumanQualified => book.IsQualified(HumanId);
        public bool IsQualified(string who) => book.IsQualified(who);
        public int QualifiedCount => book.Count;
        public string ResolutionReport { get; private set; } = "";
        public int TimedOutNpcs { get; private set; }
        public int MissedEscapes { get; private set; }
        public float FirstQualifyTime { get; private set; } = -1f;
        public float HumanQualifyTime { get; private set; } = -1f;
        public float StageEndTime { get; private set; } = -1f;
        public readonly List<string> EventLog = new List<string>();

        // ---- flow metrics (both modes, for EXP-A vs target comparisons) ----
        public class FlowStats
        {
            public string who;
            public float active, legitWait, forcedWait, down, postQual;
            public float detour, detourDamage;
            public int pickupAttempts, pickupsTaken, pickupsAbandoned;
            public long pickupCash;
            public int qualPosition; public float qualTime = -1f;
            public string end = "";
        }
        readonly Dictionary<string, FlowStats> flow = new Dictionary<string, FlowStats>();
        readonly Dictionary<string, Vector3> lastPos = new Dictionary<string, Vector3>();
        public IEnumerable<FlowStats> Flow => flow.Values;
        public float OccupiedModuleSum { get; private set; }
        public int OccupiedFrames { get; private set; }
        public int MaxOccupiedModules { get; private set; }
        public int MaxExitCluster { get; private set; }
        public float ExitClusterSeconds { get; private set; }
        public int Pickups { get; private set; }

        FlowStats Stats(string who) { if (!flow.TryGetValue(who, out var f)) { f = new FlowStats { who = who }; flow[who] = f; } return f; }

        /// <summary>Navigator → controller: a contestant started / ended a cash detour (metrics only).</summary>
        public void ReportDetour(string who, bool started, bool abandoned, float seconds, int damage, string reason)
        {
            var f = Stats(who);
            if (started) { f.pickupAttempts++; return; }
            f.detour += seconds; f.detourDamage += damage;
            if (abandoned) { f.pickupsAbandoned++; Log($"{who} abandoned a cash detour ({reason}) after {seconds:0.0}s"); }
        }

        void Log(string s) { if (EventLog.Count < 400) EventLog.Add($"[{LevelSeconds,6:0.0}s] {s}"); }

        // =====================================================================================================
        // Attempt start / end

        void ResetContinuous()
        {
            book.Clear();
            ledger.NewActivation();
            schedule.Clear();
            freeStarted = freeResolved = false;
            TimedOutNpcs = MissedEscapes = Pickups = 0;
            FirstQualifyTime = HumanQualifyTime = StageEndTime = -1f;
            FirstPlaceWho = ""; FirstPlaceCredited = 0;
            ResolutionReport = ""; ScheduleReport = "";
            EventLog.Clear();
            flow.Clear(); lastPos.Clear();
            OccupiedModuleSum = 0f; OccupiedFrames = 0; MaxOccupiedModules = 0; MaxExitCluster = 0; ExitClusterSeconds = 0f;
            CollectDoors();
            RestoreHumanProtection();
            if (director != null) foreach (var a in director.Roster) a.SetQualified(false);
            bool cash = CashEnabled;
            foreach (var m in sequence) if (m != null) foreach (var p in m.Pickups) if (p != null) p.SetEnabledForRun(cash);
            // TNC-NPC-007: a fresh, seeded Treasure Dig field per attempt (closed until the first qualification)
            Dig = Free && config.useQualifiedPen && FinishModule != null ? FinishModule.GetComponentInChildren<TreasureDig>(true) : null;
            if (Dig != null && director != null)
            {
                unchecked { digSeed = 17; foreach (char ch in courseId ?? "") digSeed = digSeed * 31 + ch; digSeed = digSeed * 31 + director.config.hazardScheduleSeed; digSeed = digSeed * 31 + ledger.Activation; }
                Dig.ResetForAttempt(this, director, digSeed);
            }
            if (Free && config.useQualifiedPen && FinishModule != null && FinishModule.qualifyZone != null)
            {
                Show = FinishModule.GetComponent<QualificationShow>();
                if (Show == null) Show = FinishModule.gameObject.AddComponent<QualificationShow>();
                Show.ResetShow(this, FinishModule);
            }
            else Show = null;
        }

        void RestoreHumanProtection()
        {
            if (!humanProtectSaved || director == null || director.humanHealth == null) return;
            director.humanHealth.Invulnerable = humanInvulnBefore;
            humanProtectSaved = false;
        }

        /// <summary>The stage left live play (resolve, defeat, victory, ready): pickups invalid, protection restored, nothing pending.</summary>
        void EndContinuous(string why)
        {
            if (!Free) return;
            if (StageEndTime < 0f) StageEndTime = LevelSeconds;
            foreach (var m in sequence) if (m != null) foreach (var p in m.Pickups) if (p != null && p.Available) { p.Invalidate("stage over"); ledger.Invalidate(p.pickupId); }
            foreach (var f in flow.Values) if (f.qualTime >= 0f) f.postQual = Mathf.Max(f.postQual, StageEndTime - f.qualTime);
            if (Show != null) Show.StageEnded();
            collapseBoards.Clear();
            Dig?.Close(why); // TNC-NPC-007: the dig ends with the race (pending digs / claims cancelled, unclaimed chests invalid)
            RestoreHumanProtection();
            if (director != null) foreach (var a in director.Roster) a.SetQualified(false);
            Log($"stage ended ({why}); {book.Count} qualified");
        }

        // =====================================================================================================
        // GO

        void EnterFreeStart()
        {
            freeStarted = true;
            Phase = 0;
            TncCompetitionAudio.Play(TncCompetitionAudio.Cue.GoHorn); // TNC-NPC-007 presentation (no-op unless GameShow audio is on)
            foreach (var m in sequence) if (m != null) m.OpenGate();                       // GD-23/24: no synchronized gate anywhere
            for (int i = firstPhaseIndex; i < sequence.Count; i++) sequence[i].SetHazardsActive(true); // alternative A: every module live
            schedule.Clear();
            if (Pursuit)
            {
                var collapsible = new List<bool>();
                for (int i = 0; i < PhaseCount; i++) collapsible.Add(PhaseModule(i) != null && PhaseModule(i).collapses);
                float wave = 2f;
                foreach (var m in sequence) if (m != null) wave = Mathf.Max(wave, m.collapseWaveSeconds);
                // TNC-NPC-007 Workstream B: a named collapse-pressure profile (Custom = the typed deadlines)
                var prof = ContinuousCompetition.ProfileDeadlines(config.collapsePressure, out var profWarn);
                IList<float> deadlines = prof != null ? (IList<float>)prof : config.collapseDeadlines;
                float warnSec = prof != null ? profWarn : config.collapseWarningSeconds;
                ActiveWarningSeconds = warnSec;
                var slots = ContinuousCompetition.BuildCollapseSchedule(deadlines, collapsible, PhaseCount, StageDeadline, warnSec, wave);
                var sb = new StringBuilder();
                collapseBoards.Clear();
                foreach (var s in slots)
                {
                    schedule.Add(new SlotState { slot = s });
                    collapseBoards.Add(PhaseModule(s.phase), s.warnAt, s.deadline);
                    sb.Append($"{PhaseModule(s.phase).displayName}: warn {s.warnAt:0.0}s, drop {s.dropStart:0.0}s, gone {s.deadline:0.0}s; ");
                }
                ScheduleReport = $"profile {config.collapsePressure} (warn {warnSec:0}s): " + (sb.Length > 0 ? sb.ToString() : "no module collapses");
                // The start pad is behind everyone at GO: it collapses with the first module's slot so nobody can hide there.
            }
            string obj = Pursuit ? "THE FLOOR COLLAPSES BEHIND YOU — KEEP MOVING TO THE FINISH!" : "RACE TO THE FINISH BEFORE TIME EXPIRES!";
            padWarned = false;
            humanFurthestSeq = -1;
            director.Announce($"GO! {obj}", 3.5f, PresentationScope.Race);
            Log($"GO ({config.progression}, cash {(CashEnabled ? "on" : "off")}); {ScheduleReport}");
            Debug.Log($"[NPC006] {courseId} continuous start: {config.progression}, deadline {StageDeadline:0}s, cash {CashEnabled}; {ScheduleReport}");
        }

        // =====================================================================================================
        // Per frame (live)

        void TickContinuous(float dt)
        {
            if (!freeStarted) EnterFreeStart();
            if (freeResolved) return;
            if (Pursuit) { TickSchedule(); collapseBoards.Tick(LevelSeconds); }
            TickQualification();
            if (Dig != null) { if (book.Count > 0) Dig.Open(); Dig.Tick(LevelSeconds, dt); }
            if (CashEnabled) TickPickups();
            TickFlow(dt);
            // presentation: Phase follows the leader (cheers, journey snapshots); nobody's navigation reads it in this mode
            int lead = 0;
            foreach (var p in progress.Values) if (p.endState == "alive" || p.qualified) lead = Mathf.Max(lead, p.furthestModule - firstPhaseIndex);
            Phase = Mathf.Clamp(lead, 0, Mathf.Max(0, PhaseCount - 1));
            PhaseRemaining = StageRemaining;
            TickResolution();
            if (StageObjective != null)
            {
                StageObjective.SetElapsed(LevelSeconds);
                StageObjective.SetProgress(StageDeadline > 0f ? LevelSeconds / StageDeadline : 0f, HudObjectiveText());
            }
        }

        public string HudObjectiveText()
        {
            if (HumanQualified && book.TryGet(HumanId, out var e))
                return $"QUALIFIED #{e.position} ({e.time:0.0} s) · {book.Count} qualified · {RacingCount} racing · {StageRemaining:0} s left";
            return (Pursuit ? "Reach the finish before the course collapses" : "Race to the finish before time expires") + $" · {StageRemaining:0} s left";
        }

        /// <summary>NPCs (and the human) still racing: alive, not qualified.</summary>
        public int RacingCount
        {
            get
            {
                int n = 0;
                if (director == null) return 0;
                if (!director.humanHealth.IsDefeated && !HumanQualified) n++;
                foreach (var a in director.Roster) if (a.InRoster && a.Alive && !a.Qualified) n++;
                return n;
            }
        }

        bool padWarned;
        int humanFurthestSeq = -1;

        /// <summary>
        /// TNC-FINAL-001 A04: is the HUMAN already past sequence index <paramref name="seqIndex"/> (or qualified)? Monotonic within an
        /// attempt. Collapse warnings and "has collapsed" lines name a module; once the human is past it (or digging) they are stale for
        /// the human, so they are not shown to them (the collapse itself, NPCs and the world boards are unchanged).
        /// </summary>
        bool HumanPastSequence(int seqIndex)
        {
            if (HumanQualified) return true;
            var h = director != null ? director.human : null;
            if (h == null) return false;
            var at = ModuleAlong(h.transform.position);
            int i = at != null ? sequence.IndexOf(at) : -1;
            if (i > humanFurthestSeq) humanFurthestSeq = i;
            return humanFurthestSeq > seqIndex;
        }

        /// <summary>A04 QA: collapse announcements not shown to the human because they were already past that module.</summary>
        public int PassedModuleAnnouncementsSuppressed { get; private set; }
        /// <summary>The warning seconds actually used by this attempt's schedule (profile or custom).</summary>
        public float ActiveWarningSeconds { get; private set; } = 6f;

        void TickSchedule()
        {
            // TNC-NPC-007 F2: the start pad gets its OWN earlier, named warning (it still collapses with the first module's slot).
            if (!padWarned && firstPhaseIndex > 0 && schedule.Count > 0 && schedule[0].slot.phase == 0 && LevelSeconds >= schedule[0].slot.warnAt - config.startPadWarnLeadSeconds)
            {
                padWarned = true;
                var s0 = schedule[0].slot;
                sequence[0].BeginCollapseWarning(Mathf.Max(0.1f, s0.dropStart - LevelSeconds));
                if (!HumanPastSequence(0))
                {
                    director.Announce($"START PAD COLLAPSES IN {s0.deadline - LevelSeconds:0} s — GET MOVING!", 4f, PresentationScope.Race);
                    director.AddFeed($"⚠ Start Pad collapse warning ({s0.deadline - LevelSeconds:0} s)", PresentationScope.Race);
                }
                else PassedModuleAnnouncementsSuppressed++;
                Log($"start pad warning (deadline {s0.deadline:0.0}s, lead {config.startPadWarnLeadSeconds:0}s)");
            }
            for (int i = 0; i < schedule.Count; i++)
            {
                var s = schedule[i];
                var m = PhaseModule(s.slot.phase);
                if (m == null || s.done && s.barrier) continue;
                if (!s.warned && LevelSeconds >= s.slot.warnAt)
                {
                    s.warned = true;
                    // Floors flash now and drop entry-end first from dropStart to the deadline (the module's own crumble wave).
                    m.BeginCollapseWarning(Mathf.Max(0.1f, s.slot.dropStart - LevelSeconds));
                    if (s.slot.phase == 0 && firstPhaseIndex > 0 && !padWarned) sequence[0].BeginCollapseWarning(Mathf.Max(0.1f, s.slot.dropStart - LevelSeconds));
                    var next = PhaseModule(s.slot.phase + 1);
                    if (!HumanPastSequence(firstPhaseIndex + s.slot.phase))
                    {
                        director.Announce($"{m.displayName.ToUpperInvariant()}{(s.slot.phase == 0 && firstPhaseIndex > 0 ? " + START PAD" : "")} COLLAPSES IN {s.slot.deadline - LevelSeconds:0} s — MOVE ON{(next != null ? " TO " + next.displayName.ToUpperInvariant() : "")}!", ActiveWarningSeconds, PresentationScope.Race);
                        director.AddFeed($"⚠ {m.displayName} collapse warning ({s.slot.deadline - LevelSeconds:0} s)", PresentationScope.Race);
                    }
                    else PassedModuleAnnouncementsSuppressed++;
                    TncCompetitionAudio.Play(TncCompetitionAudio.Cue.CollapseWarning);
                    Log($"{m.moduleId} warning (deadline {s.slot.deadline:0.0}s)");
                }
                if (s.warned && !s.dropped && LevelSeconds >= s.slot.dropStart) { s.dropped = true; Log($"{m.moduleId} floor drop starts"); }
                if (s.warned && !s.done && LevelSeconds >= s.slot.deadline + 0.05f)
                {
                    s.done = true;
                    m.Collapse();
                    TncCompetitionAudio.Play(TncCompetitionAudio.Cue.CollapseDrop, m.Center);
                    if (s.slot.phase == 0 && firstPhaseIndex > 0) sequence[0].Collapse();
                    CleanupModule(m, "collapsed");
                    if (!HumanPastSequence(firstPhaseIndex + s.slot.phase)) director.AddFeed($"{m.displayName} has collapsed", PresentationScope.Race);
                    else PassedModuleAnnouncementsSuppressed++;
                    Log($"{m.moduleId} collapsed (cleanup done)");
                }
                if (s.done && !s.barrier && LevelSeconds >= s.slot.deadline + 0.6f)
                {
                    s.barrier = true;
                    m.RaiseBarrierBehind(); // DR-03: nothing can be knocked back into the void; nobody walks back into a gone module
                }
                schedule[i] = s;
            }
        }

        /// <summary>Module cleanup (collapse / stage end): hazards and movers off, live cubes removed, pickups invalid.</summary>
        void CleanupModule(L02Module m, string why)
        {
            m.SetHazardsActive(false, includeMovers: true);
            foreach (var p in m.Pieces)
                if (p is CourseTumblerSpawner sp)
                    foreach (var cube in sp.GetComponentsInChildren<CourseTumbleCube>()) if (cube != null) cube.gameObject.SetActive(false);
            foreach (var p in m.Pickups) if (p != null && p.Available) { p.Invalidate(why); ledger.Invalidate(p.pickupId); }
        }

        /// <summary>The module escape deadline of the module at <paramref name="p"/> (stage seconds), or the stage deadline.</summary>
        public float DeadlineAt(Vector3 p)
        {
            var m = ModuleAlong(p);
            if (m != null && Pursuit)
                foreach (var s in schedule) if (PhaseModule(s.slot.phase) == m || s.slot.phase == 0 && m.isStartPad) return s.slot.deadline;
            return StageDeadline;
        }

        public bool CollapseUrgentAt(Vector3 p)
        {
            var m = ModuleAlong(p);
            return m != null && (m.CollapseWarning || m.Collapsed || Pursuit && DeadlineAt(p) - LevelSeconds < ActiveWarningSeconds + 2f);
        }

        // ---- qualification ----

        L02Module FinishModule => LastModule;

        public bool InFinish(Vector3 p)
        {
            var m = FinishModule;
            if (m == null) return false;
            if (config.useQualifiedPen && m.qualifyZone != null) return m.InQualifyZone(p);
            return m.InFinalZone(p);
        }

        void TickQualification()
        {
            if (director.human != null && !director.humanHealth.IsDefeated && !HumanQualified && InFinish(director.human.transform.position))
                Qualify(HumanId, null);
            foreach (var a in director.Roster)
                if (a.InRoster && a.Alive && !a.Qualified && !a.IsDown && InFinish(a.transform.position)) Qualify(a.DisplayName, a);
        }

        void Qualify(string who, ContestantAgent a)
        {
            int pos = book.Qualify(who, LevelSeconds);
            if (pos <= 0) return;
            if (FirstQualifyTime < 0f) FirstQualifyTime = LevelSeconds;
            var f = Stats(who); f.qualPosition = pos; f.qualTime = LevelSeconds;
            if (progress.TryGetValue(who, out var pr)) { pr.qualified = true; pr.qualifiedAt = LevelSeconds; pr.position = pos; }
            if (a != null)
            {
                a.SetQualified(true);
                director.AddFeed($"{a.DisplayName} QUALIFIED #{pos} ({LevelSeconds:0.0} s)", PresentationScope.Race);
            }
            else
            {
                HumanQualifyTime = LevelSeconds;
                if (!humanProtectSaved) { humanInvulnBefore = director.humanHealth.Invulnerable; humanProtectSaved = true; }
                director.humanHealth.Invulnerable = true; // GD-26: no further active-course damage after qualifying (restored at stage end)
                string ord = pos == 1 ? "1ST" : pos == 2 ? "2ND" : pos == 3 ? "3RD" : pos + "TH";
                director.Announce($"QUALIFIED {ord}!{(pos == 1 && config.firstPlaceBonus > 0 ? $" +${config.firstPlaceBonus:N0} FIRST-PLACE BONUS" : "")} · {LevelSeconds:0.0} s — you are safe. TREASURE DIG is open behind the pen ({StageRemaining:0} s left)", 5f);
                director.AddFeed($"YOU QUALIFIED #{pos} ({LevelSeconds:0.0} s)");
            }
            if (pos == 1) AwardFirstPlace(who, a);
            if (Show != null) Show.Qualified(who, pos, a != null ? a.transform : director.human != null ? director.human.transform : null, book.Count);
            Log($"{who} qualified #{pos}");
            OnQualified?.Invoke(this, who, pos);
        }

        /// <summary>Presentation hook (confetti, crown, board, fanfare) — raised only by the authoritative qualification above.</summary>
        public static event System.Action<Level02Controller, string, int> OnQualified;

        /// <summary>TNC-NPC-007 Workstream D: an additive first-place bonus (once per attempt; nobody else loses anything).</summary>
        void AwardFirstPlace(string who, ContestantAgent a)
        {
            long v = config.firstPlaceBonus;
            if (v <= 0 || director == null) return;
            string runId = director.run != null && director.run.Session != null ? director.run.Session.RunId : "run";
            long credited = a == null
                ? director.CreditHumanCash($"first:{runId}:{courseId}:{ledger.Activation}", v, "FIRST-PLACE BONUS")
                : director.CreditNpcCash(a, $"first:{courseId}:{ledger.Activation}", v, "FIRST-PLACE BONUS");
            FirstPlaceWho = who; FirstPlaceCredited = credited;
            director.AddFeed($"{(a == null ? "YOU" : who)} FINISHED 1ST: +${v:N0} FIRST-PLACE BONUS");
            Log($"first-place bonus {who}: value {v}, credited {credited}");
        }
        public string FirstPlaceWho { get; private set; } = "";
        public long FirstPlaceCredited { get; private set; }

        // ---- resolution ----

        void TickResolution()
        {
            int racingNpcs = 0;
            foreach (var a in director.Roster) if (a.InRoster && a.Alive && !a.Qualified) racingNpcs++;
            bool humanAlive = !director.humanHealth.IsDefeated;
            var r = ContinuousCompetition.Resolve(humanAlive, HumanQualified, racingNpcs, LevelSeconds, StageDeadline);
            if (r == ContinuousCompetition.Resolution.Continue) return;
            freeResolved = true;
            StageEndTime = LevelSeconds;
            if (r != ContinuousCompetition.Resolution.AllTerminal) TimeOutNpcs();
            ResolutionReport = $"{r} at {LevelSeconds:0.0}s: {book.Count} qualified, {TimedOutNpcs} timed out";
            Log(ResolutionReport);
            if (r == ContinuousCompetition.Resolution.DeadlineHumanTimedOut)
            {
                // The human did not reach the finish in time: the existing defeat flow (a lethal penalty → RSM.OnDefeated → Defeat / retry).
                director.AddFeed("TIME! You did not reach the finish");
                director.humanHealth.ApplyPenaltyDamage(director.humanHealth.Current, "Timed out — did not reach the finish (" + courseId + ")",
                    new PenaltyApplication { canKill = true, ignoresInvulnerability = true, startsInvulnerability = false });
                if (!director.humanHealth.IsDefeated) StageObjective?.ReportFailed(ObjectiveFailReason.TimeExpired);
                return;
            }
            // A04: race news; a qualified human sees the OBJECTIVE COMPLETE result instead (before-evidence f_00363: it stacked on it)
            if (r == ContinuousCompetition.Resolution.AllTerminal) director.Announce($"EVERYONE IS IN — STAGE COMPLETE ({book.Count} qualified)", 3f, PresentationScope.Race);
            StageObjective?.ReportSucceeded();
        }

        void TimeOutNpcs()
        {
            foreach (var a in director.Roster)
            {
                if (!a.InRoster || !a.Alive || a.Qualified) continue;
                a.Eliminate("Timed out — did not reach the finish (" + courseId + ")", a.transform.position, false);
                TimedOutNpcs++;
            }
            if (TimedOutNpcs > 0) director.AddFeed($"TIME! {TimedOutNpcs} contestant{(TimedOutNpcs == 1 ? "" : "s")} did not finish", PresentationScope.Race);
        }

        // ---- GD-25 pickups ----

        void TickPickups()
        {
            foreach (var m in sequence)
            {
                if (m == null || m.Pickups.Count == 0) continue;
                foreach (var p in m.Pickups)
                {
                    if (p == null || !p.Available) continue;
                    var c = p.Position;
                    string best = null; ContestantAgent bestAgent = null; float bestD = p.radius * p.radius;
                    if (p.requiresInteract)
                    {
                        // TNC-A7 interact cash box: the human must HOLD Interact in range (the taught button); an NPC stands at it for the
                        // same hold time (its "press"). The first to complete the hold takes it (same ledger, exactly once).
                        if (TickInteractPickup(p, c, out best, out bestAgent)) goto claim;
                        continue;
                    }
                    if (director.human != null && !director.humanHealth.IsDefeated && !HumanQualified)
                    {
                        var d = director.human.transform.position - c;
                        if (Mathf.Abs(d.y) < 1.8f) { d.y = 0f; if (d.sqrMagnitude <= bestD) { bestD = d.sqrMagnitude; best = HumanId; } }
                    }
                    foreach (var a in director.Roster)
                    {
                        if (!a.InRoster || !a.Alive || a.IsDown || a.Qualified) continue;
                        var d = a.transform.position - c;
                        if (Mathf.Abs(d.y) >= 1.8f) continue;
                        d.y = 0f;
                        if (d.sqrMagnitude <= bestD) { bestD = d.sqrMagnitude; best = a.DisplayName; bestAgent = a; }
                    }
                    if (best == null) continue;
                    claim:
                    if (!ledger.TryClaim(p.pickupId, best, true)) continue;
                    p.MarkClaimed(best);
                    long credited = bestAgent != null ? director.CreditNpcPickup(bestAgent, p, ledger) : director.CreditHumanPickup(p, ledger);
                    Pickups++;
                    var f = Stats(best); f.pickupsTaken++; f.pickupCash += credited;
                    Log($"{best} took {p.pickupId} ({p.tier}, value {p.value}, credited {credited})");
                }
            }
        }

        /// <summary>TNC-A7: the hold-to-claim cash box. Returns true (with the winner) when someone completed the hold this frame.</summary>
        bool TickInteractPickup(L02CashPickup p, Vector3 c, out string who, out ContestantAgent agent)
        {
            who = null; agent = null;
            float dt = Time.deltaTime, r2 = p.radius * p.radius * 2.25f;
            var h = director.human;
            bool humanIn = h != null && !director.humanHealth.IsDefeated && !HumanQualified && InRange(h.transform.position, c, r2);
            bool humanHolds = humanIn && (h.input != null && h.input.Interact != null && h.input.Interact.IsPressed() || director.HumanAutopilotActive);
            p.humanHold = humanHolds ? p.humanHold + dt : 0f;
            p.HumanInRange = humanIn;
            if (p.humanHold >= p.interactHoldSeconds) { who = HumanId; return true; }
            ContestantAgent holder = null;
            foreach (var a in director.Roster)
                if (a.InRoster && a.Alive && !a.IsDown && !a.Qualified && InRange(a.transform.position, c, r2)) { holder = a; break; }
            if (holder == null || holder != p.npcHolder) { p.npcHolder = holder; p.npcHold = 0f; }
            if (holder != null) { p.npcHold += dt; if (p.npcHold >= p.interactHoldSeconds) { who = holder.DisplayName; agent = holder; return true; } }
            return false;
        }

        static bool InRange(Vector3 a, Vector3 c, float r2) { var d = a - c; if (Mathf.Abs(d.y) >= 1.8f) return false; d.y = 0f; return d.sqrMagnitude <= r2; }

        // ---- flow metrics ----

        void TickFlow(float dt) => SampleFlow(dt);

        /// <summary>Per-frame comparison metrics (both modes): active traversal vs waiting (forced = in front of a closed progression gate),
        /// exit clustering, simultaneous occupied modules, post-qualification wait.</summary>
        void SampleFlow(float dt)
        {
            if (dt <= 0f) return;
            occupied.Clear();
            int cluster = 0;
            if (director.human != null && !director.humanHealth.IsDefeated) Sample(HumanId, director.human.transform.position, false, HumanQualified, dt, ref cluster);
            foreach (var a in director.Roster) if (a.InRoster && a.Alive) Sample(a.DisplayName, a.transform.position, a.IsDown, a.Qualified, dt, ref cluster);
            OccupiedModuleSum += occupied.Count; OccupiedFrames++;
            MaxOccupiedModules = Mathf.Max(MaxOccupiedModules, occupied.Count);
            MaxExitCluster = Mathf.Max(MaxExitCluster, cluster);
            ExitClusterSeconds += cluster * dt;
        }
        readonly HashSet<L02Module> occupied = new HashSet<L02Module>();

        void Sample(string who, Vector3 pos, bool down, bool qualified, float dt, ref int cluster)
        {
            var f = Stats(who);
            float speed = lastPos.TryGetValue(who, out var lp) ? new Vector2(pos.x - lp.x, pos.z - lp.z).magnitude / dt : 0f;
            lastPos[who] = pos;
            if (qualified) { f.postQual += dt; return; }
            var m = ModuleAt(pos);
            if (m != null && !m.isStartPad) occupied.Add(m);
            if (down) { f.down += dt; return; }
            bool slow = speed < 0.4f;
            if (!slow) { f.active += dt; return; }
            bool nearExit = m != null && m.exitGate != null && m.transform.InverseTransformPoint(pos).z > m.length - 5f;
            if (nearExit) cluster++;
            if (nearExit && !m.GateOpen) f.forcedWait += dt; // held by a closed progression gate (Timed Gates only)
            else f.legitWait += dt;
        }

        // =====================================================================================================
        // Cannons and recovery (free modes)

        /// <summary>The module whose z-range contains <paramref name="p"/> (cannon towers stand outside the bay width).</summary>
        public L02Module ModuleAlong(Vector3 p)
        {
            for (int i = sequence.Count - 1; i >= 0; i--)
            {
                var m = sequence[i];
                if (m == null) continue;
                var l = m.transform.InverseTransformPoint(p);
                if (l.z >= -0.25f && l.z <= m.length + 0.25f) return m;
            }
            return null;
        }

        /// <summary>Free modes: a cannon in module M only fires while a racing contestant is inside M (and M has not collapsed).</summary>
        public bool CannonMayFire(Vector3 cannonPos)
        {
            if (!Free || !IsLive) return true;
            var m = ModuleAlong(cannonPos);
            if (m == null || m.Collapsed || !m.HazardsActive) return false;
            if (director.human != null && !director.humanHealth.IsDefeated && !HumanQualified && m.Contains(director.human.transform.position)) return true;
            foreach (var a in director.Roster) if (a.InRoster && a.Alive && !a.Qualified && m.Contains(a.transform.position)) return true;
            return false;
        }

        public bool CannonMayTarget(Vector3 cannonPos, Vector3 targetPos, bool targetQualified)
        {
            if (targetQualified) return false;
            var m = ModuleAlong(cannonPos);
            return m != null && !m.Collapsed && m.Contains(targetPos);
        }

        /// <summary>Free modes: a re-entry module when the fall module has no re-entry points (never ahead of the fall, never collapsed).</summary>
        L02Module FreeFallbackModule(Vector3 fallPos)
        {
            L02Module best = null;
            foreach (var m in sequence)
            {
                if (m == null || m.Collapsed || m.spawnPoints.Count == 0) continue;
                if (m.transform.InverseTransformPoint(fallPos).z < -0.5f) continue; // that module is ahead of the fall
                best = m;                                                          // the furthest one at or behind the fall
            }
            return best ?? (sequence.Count > 0 ? sequence[0] : null);
        }

        // ---- door contact (all modes; config.doorContactAssist) ----
        readonly List<CourseBumperDoor> doors = new List<CourseBumperDoor>();
        readonly List<Collider> doorTriggers = new List<Collider>();
        public int DoorContactsReported { get; private set; }

        void CollectDoors()
        {
            doors.Clear(); doorTriggers.Clear(); DoorContactsReported = 0;
            foreach (var m in sequence)
            {
                if (m == null) continue;
                foreach (var d in m.GetComponentsInChildren<CourseBumperDoor>(true))
                {
                    Collider trig = null;
                    foreach (var c in d.GetComponents<Collider>()) if (c.isTrigger) { trig = c; break; }
                    if (trig == null) continue;
                    doors.Add(d); doorTriggers.Add(trig);
                }
            }
        }

        /// <summary>
        /// Reports to each door every controlled contestant whose capsule (from its CharacterController, analytically: the physics
        /// trigger contact was never delivered for NPC controllers) overlaps the door's trigger box. The door's own
        /// OnTriggerStay handler decides (real → open, fake → bump, cooldown) — no door rule is changed or bypassed.
        /// </summary>
        void TickDoorContacts()
        {
            if (doors.Count == 0 || !config.doorContactAssist) return;
            if (director.human != null && !director.humanHealth.IsDefeated) ReportDoorContact(director.human.GetComponent<CharacterController>());
            foreach (var a in director.Roster) if (a.InRoster && a.Alive && !a.IsDown) ReportDoorContact(a.Motor.GetComponent<CharacterController>());
        }

        void ReportDoorContact(CharacterController cc)
        {
            if (cc == null || !cc.enabled) return;
            var t = cc.transform;
            float r = cc.radius * Mathf.Max(Mathf.Abs(t.lossyScale.x), Mathf.Abs(t.lossyScale.z)) + 0.04f;
            float h = Mathf.Max(cc.height * Mathf.Abs(t.lossyScale.y), 2f * r);
            var b = new Bounds(t.TransformPoint(cc.center), new Vector3(2f * r, h, 2f * r));
            for (int i = 0; i < doors.Count; i++)
            {
                var d = doors[i]; var trig = doorTriggers[i];
                if (d == null || trig == null || !trig.enabled || !d.isActiveAndEnabled || d.IsOpen) continue;
                if (!trig.bounds.Intersects(b)) continue;
                d.SendMessage("OnTriggerStay", cc, SendMessageOptions.DontRequireReceiver);
                DoorContactsReported++;
            }
        }

        /// <summary>Per-stage metric lines (journey report).</summary>
        public string FlowReport()
        {
            var sb = new StringBuilder();
            sb.Append($"{courseId} {config.progression} cash {(CashEnabled ? "on" : "off")} | deadline {StageDeadline:0}s | {ResolutionReport}\n");
            if (Pursuit) sb.Append($"  collapse schedule: {ScheduleReport}\n");
            float avgOcc = OccupiedFrames > 0 ? OccupiedModuleSum / OccupiedFrames : 0f;
            float act = 0f, legit = 0f, forced = 0f, down = 0f, post = 0f, det = 0f, detDmg = 0f; int att = 0, took = 0, ab = 0; long cash = 0; int n = 0;
            var times = new List<float>();
            foreach (var f in flow.Values)
            {
                n++; act += f.active; legit += f.legitWait; forced += f.forcedWait; down += f.down; post += f.postQual;
                det += f.detour; detDmg += f.detourDamage; att += f.pickupAttempts; took += f.pickupsTaken; ab += f.pickupsAbandoned; cash += f.pickupCash;
                if (f.qualTime >= 0f) times.Add(f.qualTime);
            }
            times.Sort();
            sb.Append($"  contestants {n} | active traversal {act:0}s | legit/other waiting {legit:0}s | FORCED gate waiting {forced:0}s | down {down:0}s | post-qualification waiting {post:0}s\n");
            sb.Append($"  simultaneous occupied modules avg {avgOcc:0.00} max {MaxOccupiedModules} | exit clustering max {MaxExitCluster} contestants, {ExitClusterSeconds:0} contestant-s\n");
            sb.Append($"  door contacts reported (analytic, human + NPC) {DoorContactsReported}\n");
            sb.Append($"  qualified {book.Count} (first {FirstQualifyTime:0.0}s, human {(HumanQualifyTime >= 0f ? HumanQualifyTime.ToString("0.0") + "s" : "-")}) | timed out {TimedOutNpcs} | missed escapes {MissedEscapes}\n");
            if (times.Count > 0) sb.Append($"  finish times: min {times[0]:0.0} median {times[times.Count / 2]:0.0} max {times[times.Count - 1]:0.0} s\n");
            if (Dig != null) sb.Append("  ").Append(Dig.Report().Replace("\n", "\n  ").TrimEnd(' '));
            if (CashEnabled) sb.Append($"  cash: {Pickups} pickups taken (ledger claims {ledger.Claims}, refused {ledger.Refused}), NPC detours started {att}, taken by anyone {took}, abandoned {ab}, detour time {det:0.0}s, damage during detours {detDmg:0} HP, cash credited {cash}\n");
            return sb.ToString();
        }

        public string FlowTable()
        {
            var sb = new StringBuilder();
            sb.Append("who | active s | legit wait s | forced wait s | down s | qualified (#, s) | post-qual wait s | pickups (taken/detours/abandoned, cash)\n");
            foreach (var f in flow.Values)
                sb.Append($"{f.who} | {f.active:0.0} | {f.legitWait:0.0} | {f.forcedWait:0.0} | {f.down:0.0} | {(f.qualTime >= 0f ? $"#{f.qualPosition} {f.qualTime:0.0}" : "-")} | {f.postQual:0.0} | {f.pickupsTaken}/{f.pickupAttempts}/{f.pickupsAbandoned}, {f.pickupCash}\n");
            return sb.ToString();
        }
    }
}
