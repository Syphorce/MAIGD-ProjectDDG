using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt.Experimental.CourseKit.Hazards
{
    /// <summary>
    /// TNC-LEP-003 S03 — H09 Piston Crusher (EXP-02 Compression Run). One component = one GATE, in one of two variants:
    /// <list type="bullet">
    /// <item><see cref="Variant.OpposingJaws"/>: two side pistons (left/right) close across the lane in lock-step.</item>
    /// <item><see cref="Variant.Ceiling"/>: one overhead piston descends to a crouch/slide clearance (B-9).</item>
    /// </list>
    /// Cycle (deterministic, whole fixed steps, hazard-local clock): Warning → Advance → Dwell → Retract → Idle.
    /// <para><b>Safety (HaltOnObstruction):</b> before EVERY fixed step that would extend a piston, the volume it is about to
    /// sweep (+ <see cref="probeSkin"/>) is queried. If a player capsule, a ragdoll part or any other movable body is there,
    /// the piston does not move; in Advance/Dwell it latches a halt for the rest of the cycle and (for a CourseActor) sends ONE
    /// keyed impact. The head therefore never overlaps the capsule, so it can never squeeze, pin or eject anyone. While an
    /// actor is down near the gate (capsule OFF during ragdoll / get-up, invisible to the probe) the piston holds open.
    /// During Dwell an entrapment guard checks the head's own volume every step and retracts early if anything is inside.</para>
    /// <para>The FirstPersonPlayerMotor is NOT modified: the ceiling's lowest underside is above the crouch/slide capsule
    /// (incl. the CharacterController step lift) and below the standing capsule; the motor's own headroom rule keeps a
    /// crouched player crouched under it. See <see cref="PistonClearance"/>.</para>
    /// <para>NOT a <c>Hazard</c> component (RecoveryPlacement ignores <c>Hazard</c> colliders, which could stand a player up
    /// inside a head). Course impacts go only through <see cref="CourseActor.ApplyImpact"/> with a
    /// <see cref="CourseHitKey"/> (Gate 2 ledger).</para>
    /// </summary>
    [DefaultExecutionOrder(-55)]
    [DisallowMultipleComponent]
    public sealed partial class H09PistonCrusher : CoursePiece, IHazardLabSteppable, IHazardLabTunable
    {
        // Safe (TEMP) bounds shared by the [Range] attributes and the lab tuning rows, so the two can never drift apart.
        public const float WarningMin = 0.6f, WarningMax = 2f, AdvanceMin = 0.25f, AdvanceMax = 0.8f, DwellMin = 0.3f, DwellMax = 1.5f;
        public const float RetractMin = 0.4f, RetractMax = 1.5f, IdleMin = 1.2f, IdleMax = 4f, DelayMin = 0f, DelayMax = 8f;
        public const float CeilingUndersideMin = 1.58f, CeilingUndersideMax = 1.9f, LightPushMin = 2f, LightPushMax = 8f;

        public enum Variant { OpposingJaws = 0, Ceiling = 1 }
        public enum Severity { Medium = 0, Light = 1 }
        public enum HitScope { PerGate = 0, PerPiston = 1 }
        public enum HaltRelease { RetractEarly = 0, HoldUntilRetract = 1 }
        public enum LogLevel { Off = 0, Hits = 1, Phases = 2 }

        [Header("Variant")]
        [Tooltip("Opposing Jaws: two side pistons close across the lane. Ceiling: one overhead piston lowers to a crouch/slide gate (HCD B-9). " +
                 "Rebuild the proxy geometry after changing it (Edit Mode command) — the runtime builds missing parts itself.")]
        public Variant variant = Variant.OpposingJaws;

        [Header("Cycle timing (s, rounded to whole 0.02 s physics steps) - TEMP")]
        [Tooltip("H09.P03 Warning (s): red pulsing face/lamp + small wind-up before any motion. TEMP 1.0. Safe 0.6–2.0 (≥ 0.6 s so a runner ~4 m away can react).")]
        [Range(WarningMin, WarningMax)] public float warningSeconds = 1.0f;
        [Tooltip("H09.P04 Advance (s): heads travel the full stroke; the only phase where a contact becomes a hit. TEMP 0.36 (EXP-02 0.35 rounded to 18 whole steps). " +
                 "Safe 0.25–0.8 (hard minimum 0.25: readable, and ≤ 0.07 m per step for the halt probe).")]
        [Range(AdvanceMin, AdvanceMax)] public float advanceSeconds = 0.36f;
        [Tooltip("H09.P05 Dwell (s): heads hold extended — a solid wall, no damage. TEMP 0.6. Safe 0.3–1.5.")]
        [Range(DwellMin, DwellMax)] public float dwellSeconds = 0.6f;
        [Tooltip("H09.P06 Retract (s): heads return to rest; never hits. Also sets the early-retract speed (stroke / Retract). TEMP 0.8. Safe 0.4–1.5.")]
        [Range(RetractMin, RetractMax)] public float retractSeconds = 0.8f;
        [Tooltip("H09.P07 Idle (s): fully retracted rest at the end of each cycle. TEMP 1.2. Safe 1.2–4.0 (Idle + Warning ≥ 2.2 s open window ≥ crouch exposure 1.40 s).")]
        [Range(IdleMin, IdleMax)] public float idleSeconds = 1.2f;
        [Tooltip("H09.P09 Initial delay (s) from every reset/arm to the FIRST Warning (gate offset in a module, e.g. green wave 0 / 0.769 / 1.538 / 2.308). " +
                 "Heads are always retracted during it. TEMP 0. Safe 0–8.")]
        [Range(DelayMin, DelayMax)] public float initialDelaySeconds = 0f;
        [Tooltip("H09.P11 Seeded extra Idle per cycle (s), 0..this value, from System.Random(seed) rebuilt at every reset. 0 = strictly periodic (v0.1 default). Safe 0–1.")]
        [Range(0f, 1f)] public float idleJitterMaxSeconds = 0f;
        [Tooltip("H09.P11 Seed for the optional idle jitter (int). The same seed replays the same schedule after a reset.")]
        public int seed = 20261118;
        [Tooltip("On: cycles repeat while armed. Off: after one cycle the gate waits in Idle for the lab TRIGGER.")]
        public bool autoCycle = true;

        [Header("Lane geometry (m, piece-local: +Z = travel, origin = gate centre on the floor) - TEMP")]
        [Tooltip("M08.P01 Lane clear width between the jaw faces / ceiling side walls (m). TEMP 3.0. Safe 2.0–4.0 (jaws: width − 2×stroke must stay ≥ 0.3).")]
        [Range(2f, 4f)] public float laneWidth = 3.0f;
        [Tooltip("M08.P02 Gate length along the lane (m). TEMP 2.0. Safe 1.5–2.5 (crouch exposure (length + 0.8)/2 m/s must stay < Idle + Warning).")]
        [Range(1.5f, 2.5f)] public float gateLength = 2.0f;
        [Tooltip("H09.P15b Wind-up (m): the head draws back this far during Warning (motion tell, always AWAY from the lane). TEMP 0.05. Safe 0–0.1.")]
        [Range(0f, 0.1f)] public float windUp = 0.05f;

        [Header("Opposing jaws (m) - TEMP")]
        [Tooltip("H09.P08 Stroke per jaw (m) from the lane wall toward the centre. TEMP 1.2 → closed gap 0.6 m (< 0.70 m capsule: a closed gate cannot be passed). Safe 0.6–1.4.")]
        [Range(0.6f, 1.4f)] public float jawStroke = 1.2f;
        [Tooltip("M08.P10 / M08.P11 Jaw head bottom (m). TEMP 0.05 = full-height jaws (nothing slides under). EXP-02 G4 'slide slot' = 1.15 " +
                 "(slide sweep top 0.97 + 0.18; a crouched 1.22 m capsule is in the heads' path → blocked/hit). Allowed: ≤ 0.05 or 1.07–1.17; " +
                 "anything in between is refused by the validation (a low runner could snag).")]
        [Range(0f, 1.17f)] public float jawBottom = 0.05f;
        [Tooltip("M08.P10 Jaw head top (m). TEMP 2.65 (> 1.4 m jump + 0.3 m step: no landing on a head). Safe 2.4–3.0.")]
        [Range(2.4f, 3f)] public float jawTop = 2.65f;
        [Tooltip("Jaw housing top (m), sealed, no reachable ledge. TEMP 3.2. Safe 3.0–4.0.")]
        [Range(3f, 4f)] public float jawHousingTop = 3.2f;
        [Tooltip("M08.P08 Gantry / lamp bar underside (m). TEMP 3.6 (≥ 2.02 + 1.4 jump + 0.15). Safe 3.55–4.2.")]
        [Range(3.55f, 4.2f)] public float gantryUnderside = 3.6f;

        [Header("Ceiling piston (m) - TEMP, see PistonClearance")]
        [Tooltip("B-9 Lowest underside of the ceiling (Dwell) above the floor (m). TEMP 1.60: crouch capsule 1.22 + CharacterController step lift 0.30 = 1.52 " +
                 "+ 0.08 margin (crouch and slide pass); 0.42 below the 2.02 standing top (standing is blocked). Range 1.58–1.90; the validation " +
                 "additionally requires underside − probe skin > 1.52 (the halt probe must never reach a crouched capsule).")]
        [Range(CeilingUndersideMin, CeilingUndersideMax)] public float ceilingDwellUnderside = 1.60f;
        [Tooltip("Ceiling stroke (m). Rest underside = dwell underside + stroke. TEMP 1.2 → rest 2.80 m (a standing runner passes a retracted ceiling: " +
                 "standing top 2.02 + step lift 0.30 = 2.32). Safe 0.8–1.6 (validation: rest underside ≥ 2.35).")]
        [Range(0.8f, 1.6f)] public float ceilingStroke = 1.2f;

        [Header("Safety (anti-entrapment) - TEMP")]
        [Tooltip("H09.P18 Halt probe skin (m): the swept volume of the next step is extended this far ahead of the face. A halted face stays > this far from the capsule. TEMP 0.05. Safe 0.02–0.10.")]
        [Range(0.02f, 0.1f)] public float probeSkin = 0.05f;
        [Tooltip("H09.P21 After a halt: Retract Early (default — moves away at the Retract speed, nothing stays in contact with a downed body) or Hold Until Retract " +
                 "(holds the halted pose until the scheduled Retract passes below it). Both keep the cycle period exact.")]
        public HaltRelease haltRelease = HaltRelease.RetractEarly;
        [Tooltip("Hold open while a player is down (ragdoll or get-up: the capsule is OFF and invisible to the probe) within this margin (m) of the gate footprint. " +
                 "Prevents a head moving into a get-up spot. TEMP 1.0. Safe 0.4–3.0.")]
        [Range(0.4f, 3f)] public float downWatchMargin = 1.0f;
        public bool holdOpenWhileActorDown = true;

        [Header("Full closure (TNC-FINAL-001, HCD D-A7-06 + A3) - opt-in, default OFF = behaviour unchanged")]
        [Tooltip("Off (default): every behaviour of this piece is exactly as before (halt on obstruction, hold open, early retract). " +
                 "On: the heads press the whole way - jaws meet (stroke = lane width / 2, gap 0), a ceiling goes flush to the floor (underside 0) - " +
                 "and there is NO halfway halt. A contestant in the swept volume takes the normal keyed hit, is moved to the gate's ENTRY side " +
                 "(never forward: no shortcut) before the head arrives, and any capsule still inside during Dwell is relocated there too. " +
                 "The clearance/slot validation is skipped and hold-open-while-down is ignored. The ceiling's crouch passage no longer exists, " +
                 "so contestant perception treats it as a timing gate (CourseHazardPerception).")]
        public bool fullClosure = false;

        [Header("Consequence (HCD B-6)")]
        [Tooltip("H09.P12 Medium (default): CourseRuleset Medium = TEMP 10 HP + ragdoll. Light: push only, 0 HP (operator option).")]
        public Severity severity = Severity.Medium;
        [Tooltip("H09.P16 Per Gate (default): both jaws of one closing share one hit key → at most one effect per gate per cycle (no duplicate jaw deduction). " +
                 "Per Piston: lane = piston index → at most one effect per piston per cycle.")]
        public HitScope hitScope = HitScope.PerGate;
        [Tooltip("H09.P14 Light push speed (m/s) along the lane toward the nearer gate exit. TEMP 4. Safe 2–8 (the push goes through the motor's collision-checked Move).")]
        [Range(LightPushMin, LightPushMax)] public float lightPushSpeed = 4f;
        [Tooltip("Light push fade rate (1/s). 0 = CourseRuleset default. Safe 0–20.")]
        [Range(0f, 20f)] public float lightPushDamping = 0f;

        [Header("Telegraph / debug")]
        [Tooltip("Steady colours instead of the 2 Hz warning pulse (photosensitivity / reduced effects). The colour change itself always stays.")]
        public bool reducedFlashing = false;
        [Tooltip("H09.P24 Draw rest/extended volumes, last probe and the down-watch zone (Scene view / Game view gizmos).")]
        public bool drawGizmos = true;
        [Tooltip("H09.P26 Console log: Off / Hits (impacts + safety events) / Phases (also every phase change).")]
        public LogLevel logLevel = LogLevel.Hits;

        [Header("Design capsule (validation only; live motor values are used when found)")]
        [Tooltip("Standing capsule height (m), CharacterLab_Tuning. Top = height + 0.02 skin.")]
        public float designStandHeight = 2.0f;
        [Tooltip("Crouch capsule height (m), Movement_V2.")]
        public float designCrouchHeight = 1.2f;
        [Tooltip("Slide capsule height (m), Movement_V2.")]
        public float designSlideHeight = 0.9f;
        [Tooltip("CharacterController step offset (m) while walking/crouching (motor default 0.3).")]
        public float designStepOffset = 0.3f;
        [Tooltip("Step offset while sliding (m) (motor SlideStepOffset 0.05).")]
        public float designSlideStepOffset = 0.05f;

        // ---- runtime state ------------------------------------------------------------------------------------------------
        readonly PistonCycleMachine machine = new PistonCycleMachine();
        PistonActuator[] act = new PistonActuator[0];
        readonly Collider[] overlap = new Collider[32];
        readonly List<CourseActor> knownActors = new List<CourseActor>();
        /// <summary>Parallel to <see cref="knownActors"/>: each actor's CharacterController (may be null).</summary>
        readonly List<CharacterController> knownControllers = new List<CharacterController>();
        bool overlapMissWarned;
        string lastBlocker = "";
        string[] haltBy = new string[0];
        float nextActorRefresh;
        bool built;
        bool manualActive;
        bool labPaused;
        long activation;          // session-monotonic: incremented at every Warning, NEVER reset
        float[] haltRimUntil = new float[0];
        static float lastSyncFixedTime = -1f;

        // last probe (gizmos / QA)
        Vector3 lastProbeCenter, lastProbeHalf;
        bool lastProbeBlocked;

        // ---- events (cue hooks, 06 §4.1) ----------------------------------------------------------------------------------
        /// <summary>(piece, cycleIndex, phase) on every phase entry, including Off.</summary>
        public event Action<H09PistonCrusher, int, PistonPhase> PhaseChanged;
        /// <summary>(piece, piston, cycleIndex, cause) when a halt latches or the entrapment guard fires (CUE-H09-07).</summary>
        public event Action<H09PistonCrusher, int, int, PistonObstruction> SafetyResolved;
        /// <summary>(piece, piston, key, decision) for every impact sent to a CourseActor.</summary>
        public event Action<H09PistonCrusher, int, CourseHitKey, ImpactDecision> HitApplied;

        // ---- QA ------------------------------------------------------------------------------------------------------------
        public int PistonCount { get { return variant == Variant.Ceiling ? 1 : 2; } }
        public PistonPhase Phase { get { return machine.Phase; } }
        public int CycleIndex { get { return machine.CycleIndex; } }
        public int CyclesStarted { get { return machine.CyclesStarted; } }
        public long Activation { get { return activation; } }
        public bool ManualOneShotActive { get { return manualActive; } }
        /// <summary>Halts latched (Advance/Dwell refused because a body was in the way) since the last FullRestart.</summary>
        public int Halts { get; private set; }
        /// <summary>Halts caused by an actor down near the gate (hold open).</summary>
        public int DownHolds { get; private set; }
        /// <summary>Extension steps refused outside the hit window (just waited, no latch).</summary>
        public int WaitedSteps { get; private set; }
        public int HitsIssued { get; private set; }
        public int HitsAccepted { get; private set; }
        /// <summary>Entrapment guard trips (a body inside a head's own volume during Dwell). Expected 0 in normal play.</summary>
        public int EntrapmentGuardTrips { get; private set; }
        /// <summary>
        /// What stopped the most recent latched halt: "<collider> (capsule)" = the analytic movement-capsule test, a plain collider
        /// name = the physics query (ragdoll part, rigidbody), "actor down nearby" = the hold-open. Cleared by FullRestart.
        /// </summary>
        public string LastHaltBy { get; private set; } = "";
        /// <summary>Per-piston version of <see cref="LastHaltBy"/> (the latest latch of that piston).</summary>
        public string PistonHaltBy(int i) { return i >= 0 && i < haltBy.Length ? (haltBy[i] ?? "") : ""; }
        public CourseHitKey LastKey { get; private set; }
        public ImpactDecision LastDecision { get; private set; }
        public float PistonOffset(int i) { return i >= 0 && i < act.Length ? (float)act[i].Offset : 0f; }
        public bool PistonHalted(int i) { return i >= 0 && i < act.Length && act[i].Halted; }
        public PistonObstruction PistonHaltCause(int i) { return i >= 0 && i < act.Length ? act[i].HaltCause : PistonObstruction.None; }
        public BoxCollider HeadCollider(int i) { return i >= 0 && i < heads.Length ? heads[i] : null; }
        public float Stroke
        {
            get
            {
                return (float)PistonFullClosure.Stroke(fullClosure, variant == Variant.Ceiling,
                    variant == Variant.Ceiling ? ceilingStroke : jawStroke, laneWidth, RestUnderside);
            }
        }
        /// <summary>fullClosure only: contestants moved to the entry side (hit ejections + entrapment relocations) since the last FullRestart.</summary>
        public int FullClosureEjections { get; private set; }
        public float RestUnderside { get { return ceilingDwellUnderside + ceilingStroke; } }
        /// <summary>Ceiling: current underside height above the piece origin (m). Jaws: NaN.</summary>
        public float CeilingUnderside { get { return variant == Variant.Ceiling ? RestUnderside - PistonOffset(0) : float.NaN; } }
        /// <summary>Jaws: current gap between the two faces (m). Ceiling: NaN.</summary>
        public float JawGap { get { return variant == Variant.OpposingJaws ? laneWidth - PistonOffset(0) - PistonOffset(1) : float.NaN; } }
        float FixedDt { get { return Time.fixedDeltaTime > 0f ? Time.fixedDeltaTime : 0.02f; } }

        // =====================================================================================================================
        // Lifecycle
        // =====================================================================================================================

        void Awake()
        {
            EnsureBuilt();
        }

        void Start()
        {
            EnsureBuilt();
            // Standalone use (no CourseRun, no lab host): pieces are active by default, so start the clock once.
            // Under CourseHazardLabHost (order -60) the host has already disarmed or reset us before this runs.
            if (PieceActive && machine.Phase == PistonPhase.Off && !manualActive) RestartClock();
        }

        void OnDestroy()
        {
            DestroyRuntimeMaterials();
        }

        protected override void OnCourseInitialize()
        {
            EnsureBuilt();
            RefreshActors();
        }

        protected override void OnCourseReset(CourseResetScope scope)
        {
            EnsureBuilt();
            manualActive = false;
            ParkAll();
            ApplyPendingGeometry();
            if (scope == CourseResetScope.FullRestart)
            {
                Halts = DownHolds = WaitedSteps = HitsIssued = HitsAccepted = EntrapmentGuardTrips = FullClosureEjections = 0;
                LastKey = default(CourseHitKey);
                LastDecision = default(ImpactDecision);
                LastHaltBy = "";
                for (int i = 0; i < haltBy.Length; i++) haltBy[i] = "";
            }
            RefreshActors();
            if (PieceActive) RestartClock();
            else StopClock("reset while disarmed");
            ApplyTelegraph(true);
        }

        protected override void OnCourseActiveChanged(bool active)
        {
            EnsureBuilt();
            manualActive = false;
            ParkAll();
            ApplyPendingGeometry();
            if (active) RestartClock();
            else StopClock("disarmed");
            ApplyTelegraph(true);
        }

        /// <summary>Phase 0 / cycle 0 / same seed. Never touches <see cref="activation"/> except to count a new Warning.</summary>
        void RestartClock()
        {
            machine.Reset(CurrentTimings(), seed, autoCycle);
            RaisePhase();
            if (machine.Phase == PistonPhase.Warning) OnCycleStart();
            ValidateClearanceOnce();
        }

        void StopClock(string why)
        {
            bool was = machine.Phase != PistonPhase.Off;
            machine.Stop();
            if (was) RaisePhase();
            if (was && logLevel >= LogLevel.Phases) Debug.Log("[H09] " + SourceName(-1) + " Off (" + why + ")", this);
        }

        PistonTimings CurrentTimings()
        {
            return PistonTimings.FromSeconds(warningSeconds, advanceSeconds, dwellSeconds, retractSeconds, idleSeconds,
                                             initialDelaySeconds, idleJitterMaxSeconds, FixedDt);
        }

        /// <summary>Park every head at or behind its rest pose (a reset/disarm only ever moves heads AWAY from the lane).</summary>
        void ParkAll()
        {
            for (int i = 0; i < act.Length; i++)
            {
                double parked = Math.Min(act[i].Offset, 0.0);
                act[i].SnapRest();
                act[i].Apply(parked);
                SetPose(i, act[i].Offset);
            }
            CourseMotionSync.MarkDirty();
        }

        void RefreshActors()
        {
            knownActors.Clear();
            knownControllers.Clear();
            foreach (var a in FindObjectsByType<CourseActor>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                AddActor(a);
        }

        /// <summary>QA S03 minor 5 (as H10): re-find actors when the list is empty or holds a destroyed one, at most every 0.5 s.</summary>
        void RefreshActorsIfNeeded()
        {
            bool stale = knownActors.Count == 0;
            for (int k = 0; k < knownActors.Count && !stale; k++) stale = knownActors[k] == null || knownControllers[k] == null;
            if (!stale || Time.time < nextActorRefresh) return;
            nextActorRefresh = Time.time + 0.5f;
            RefreshActors();
        }

        // ---- ceiling dwell underside: applied only at a reset/arm, with the heads parked (geometry never jumps mid-cycle) ----
        float pendingDwellUnderside = float.NaN;

        void ApplyPendingGeometry()
        {
            if (float.IsNaN(pendingDwellUnderside)) return;
            if (variant != Variant.Ceiling) { pendingDwellUnderside = float.NaN; return; }
            float oldRest = RestUnderside, newRest = pendingDwellUnderside + ceilingStroke;
            if (newRest < oldRest - 1e-5f)
            {
                // The parked head would move DOWN by (old − new): only into a band that is free of players and bodies.
                Vector3 wc, wh;
                ToWorld(new Vector3(0f, (newRest - probeSkin + oldRest) * 0.5f, 0f),
                        new Vector3(CeilingHeadX * 0.5f, (oldRest - newRest + probeSkin) * 0.5f, HeadZ * 0.5f), out wc, out wh);
                RefreshActorsIfNeeded();
                SyncPhysicsOncePerStep();
                bool occupied = ControlledCapsuleIn(wc, wh) >= 0;
                int n = occupied ? 0 : Physics.OverlapBoxNonAlloc(wc, wh, overlap, transform.rotation, ~0, QueryTriggerInteraction.Ignore);
                for (int k = 0; k < n && !occupied; k++) { CourseActor a; occupied = Classify(overlap[k], out a) != PistonObstruction.None; }
                if (occupied)
                {
                    if (logLevel >= LogLevel.Hits)
                        Debug.Log("[H09] " + SourceName(-1) + " dwell underside change to " + pendingDwellUnderside.ToString("F2") +
                                  " m deferred: the lowered rest band is occupied (applies at the next reset)", this);
                    return;
                }
            }
            ceilingDwellUnderside = pendingDwellUnderside;
            pendingDwellUnderside = float.NaN;
            clearanceValidated = false;
            BuildProxyGeometry();
            for (int i = 0; i < act.Length; i++) SetPose(i, act[i].Offset);
            CourseMotionSync.MarkDirty();
        }

        void AddActor(CourseActor a)
        {
            if (a == null || knownActors.Contains(a)) return;
            knownActors.Add(a);
            CharacterController c = a.motor != null ? a.motor.GetComponent<CharacterController>() : null;
            if (c == null) c = a.GetComponentInChildren<CharacterController>(true);
            knownControllers.Add(c);
        }

        // =====================================================================================================================
        // Fixed-step simulation (hazard-local deterministic clock)
        // =====================================================================================================================

        void FixedUpdate()
        {
            if (!EnsureBuilt()) return;
            if (machine.Phase == PistonPhase.Off || labPaused) return;
            if (!PieceActive && !manualActive)
            {
                // Should not happen (disarm stops the clock), but never let a disarmed piece move.
                StopClock("inactive");
                ParkAll();
                return;
            }
            // Timing edits apply from the next phase boundary (design 04 §5.3).
            machine.SetTimings(CurrentTimings());
            SimStep();
        }

        /// <summary>Exactly one fixed step: clock, then each piston (cap → desired → probe → apply).</summary>
        void SimStep()
        {
            if (machine.Step())
            {
                RaisePhase();
                if (machine.Phase == PistonPhase.Warning) OnCycleStart();
                else if (machine.Phase == PistonPhase.Idle && machine.CyclesStarted > 0 && manualActive && !PieceActive)
                {
                    // Manual one-shot finished while the gate is not armed: back to Off (heads are at rest after Retract).
                    manualActive = false;
                    StopClock("manual cycle done");
                    ParkAll();
                    ApplyTelegraph(true);
                    return;
                }
            }

            bool hitWindow = machine.Phase == PistonPhase.Advance || machine.Phase == PistonPhase.Dwell;
            double stroke = Stroke;
            double scheduled = PistonStroke.Scheduled(machine, stroke, windUp);
            double earlyPerStep = haltRelease == HaltRelease.RetractEarly ? stroke / Math.Max(0.05, retractSeconds) * FixedDt : 0.0;
            bool moved = false;

            for (int i = 0; i < act.Length; i++)
            {
                var a = act[i];
                a.TickCap();
                double want = a.Desired(scheduled);
                if (a.NeedsProbe(want))
                {
                    CourseActor who;
                    Collider col;
                    var cause = ProbeExtension(i, a.Offset, want, out who, out col);
                    if (cause != PistonObstruction.None && fullClosure && hitWindow)
                    {
                        // TNC-FINAL-001: no latch, no halt - the hit/ejection is issued and the head keeps its scheduled pose.
                        FullClosureObstruction(i, a, cause, who, col);
                    }
                    else if (cause != PistonObstruction.None)
                    {
                        if (hitWindow)
                        {
                            bool first = !a.Halted;
                            a.Latch(cause, earlyPerStep);
                            if (first)
                            {
                                if (cause == PistonObstruction.ActorDownNearby) DownHolds++;
                                else Halts++;
                                haltRimUntil[i] = Time.time + 0.5f;
                                LastHaltBy = lastBlocker;
                                if (i < haltBy.Length) haltBy[i] = lastBlocker;
                                RaiseSafety(i, cause);
                            }
                            // One impact per piston per cycle; with PerGate also one per GATE per cycle (the second jaw of
                            // the same closing halts but sends nothing, so HitsIssued counts real attempts, not ledger duplicates).
                            if (cause == PistonObstruction.Actor && who != null && !a.HitIssued &&
                                !(hitScope == HitScope.PerGate && GateHitIssued()))
                            {
                                a.HitIssued = true;
                                ApplyHit(i, who, col);
                            }
                        }
                        else WaitedSteps++;   // outside the hit window: just do not move this step
                        continue;             // the refused step is never applied
                    }
                }
                if (Math.Abs(want - a.Offset) > PistonActuator.Epsilon) moved = true;
                a.Apply(want);
                SetPose(i, a.Offset);
            }

            if (machine.Phase == PistonPhase.Dwell) EntrapmentGuard(earlyPerStep > 0 ? earlyPerStep : stroke / Math.Max(0.05, retractSeconds) * FixedDt);
            if (moved) CourseMotionSync.MarkDirty();
        }

        /// <summary>
        /// fullClosure obstruction during Advance/Dwell: one keyed hit per gate (the normal PerGate/PerPiston rules), with the
        /// capsule moved to the entry side first (see <see cref="ApplyHit"/>); a second jaw that still finds a controlled
        /// capsule relocates it without a second hit. Bodies without an actor are not halted for (the Dwell guard retracts early).
        /// </summary>
        void FullClosureObstruction(int i, PistonActuator a, PistonObstruction cause, CourseActor who, Collider col)
        {
            if (cause != PistonObstruction.Actor || who == null) return;
            if (!a.HitIssued && !(hitScope == HitScope.PerGate && GateHitIssued()))
            {
                a.HitIssued = true;
                ApplyHit(i, who, col);
            }
            else if (!who.IsDown) RelocateToEntry(who, "second piston");
        }

        /// <summary>
        /// fullClosure: put an actor on the gate's ENTRY side (piece-local -Z, clamped to the lane), never forward. A controlled
        /// capsule is teleported with the motor only (so the hit that follows is not blocked by the post-respawn immunity); a
        /// downed body is respawned (ends the ragdoll: a safe recovery, used only by the Dwell guard). Yaw is kept.
        /// </summary>
        void RelocateToEntry(CourseActor actor, string why)
        {
            if (actor == null) return;
            Vector3 lp = transform.InverseTransformPoint(actor.Position);
            double x, z;
            PistonFullClosure.EntrySidePoint(lp.x, laneWidth, gateLength, out x, out z);
            Vector3 world = transform.TransformPoint(new Vector3((float)x, 0f, (float)z));
            float yaw = actor.transform.eulerAngles.y;
            if (actor.IsDown) actor.Respawn(world, yaw);
            else if (actor.motor != null) actor.motor.Teleport(world, yaw);
            else return;
            FullClosureEjections++;
            if (logLevel >= LogLevel.Hits)
                Debug.Log("[H09] FULL-CLOSURE relocate " + actor.name + " to the entry side (" + why + ") at " + world.ToString("F2") + " cycle=" + machine.CycleIndex, this);
        }

        bool GateHitIssued()
        {
            for (int k = 0; k < act.Length; k++) if (act[k].HitIssued) return true;
            return false;
        }

        void OnCycleStart()
        {
            activation++;
            for (int i = 0; i < act.Length; i++) act[i].BeginCycle();
        }

        // =====================================================================================================================
        // Probe, hold-open, entrapment guard
        // =====================================================================================================================

        /// <summary>Classifies one overlapping collider. Static world geometry never blocks (it is outside the swept volume by layout).</summary>
        PistonObstruction Classify(Collider c, out CourseActor actor)
        {
            actor = null;
            if (c == null || !c.enabled || c.isTrigger) return PistonObstruction.None;
            if (c.transform.IsChildOf(transform)) return PistonObstruction.None;     // our own heads, housings, strips
            actor = CourseActor.Find(c);
            if (actor != null) return PistonObstruction.Actor;
            if (c is CharacterController) return PistonObstruction.Body;
            if (c.attachedRigidbody != null) return PistonObstruction.Body;            // ragdoll without actor, dummy, carryable
            return PistonObstruction.None;
        }

        PistonObstruction ProbeExtension(int i, double from, double to, out CourseActor who, out Collider col)
        {
            who = null;
            col = null;
            RefreshActorsIfNeeded();
            if (holdOpenWhileActorDown && !fullClosure && ActorDownNearby())
            {
                lastProbeBlocked = true;
                lastBlocker = "actor down nearby";
                return PistonObstruction.ActorDownNearby;
            }
            SyncPhysicsOncePerStep();
            Vector3 c, h;
            SweptBoxLocal(i, from, to, probeSkin, out c, out h);
            ToWorld(c, h, out lastProbeCenter, out lastProbeHalf);
            int n = Physics.OverlapBoxNonAlloc(lastProbeCenter, lastProbeHalf, overlap, transform.rotation, ~0, QueryTriggerInteraction.Ignore);

            // 1) S03-fix: every CONTROLLED actor's movement capsule, tested analytically from its transform + CharacterController
            //    dimensions. The CharacterLab run showed the physics query never reporting the player's CharacterController
            //    (only ragdoll bone colliders, ~0.14 m inside the capsule), so the capsule must not depend on the query.
            int ka = ControlledCapsuleIn(lastProbeCenter, lastProbeHalf);
            if (ka >= 0)
            {
                who = knownActors[ka];
                col = knownControllers[ka];
                WarnIfQueryMissed(col, n);
                lastBlocker = col.name + " (capsule)";
                lastProbeBlocked = true;
                return PistonObstruction.Actor;
            }

            // 2) everything else the physics query reports (ragdoll parts, rigidbodies, test dummies)
            var result = PistonObstruction.None;
            for (int k = 0; k < n; k++)
            {
                CourseActor a;
                var cls = Classify(overlap[k], out a);
                if (cls == PistonObstruction.Actor)
                {
                    who = a;
                    col = overlap[k];
                    AddActor(a);
                    result = PistonObstruction.Actor;
                    break;                                   // an actor wins: it gets the (one) impact
                }
                if (cls == PistonObstruction.Body && result == PistonObstruction.None) { result = PistonObstruction.Body; col = overlap[k]; }
            }
            lastProbeBlocked = result != PistonObstruction.None;
            if (col != null) lastBlocker = col.name;
            return result;
        }

        /// <summary>
        /// Index of the first known actor that is in control (not down) whose CharacterController capsule intersects the given
        /// world box (oriented like this gate), or −1. The capsule comes from the TRANSFORM (which CharacterController.Move and
        /// FirstPersonPlayerMotor.Teleport both write) and the controller's current centre/height/radius, so it is correct in
        /// every posture (crouch 1.2, slide 0.9) and independent of the physics scene's state. An actor that is down is excluded
        /// here: its capsule is off and the down-hold covers it. QA S03 minor 3 (as H10/H15): a controller that is disabled or
        /// inactive in the hierarchy is not a physical body and is skipped (the down-hold and the physics query cover the body).
        /// </summary>
        int ControlledCapsuleIn(Vector3 boxCentre, Vector3 boxHalf)
        {
            for (int k = 0; k < knownActors.Count; k++)
            {
                var a = knownActors[k];
                var cc = knownControllers[k];
                if (a == null || cc == null || !a.isActiveAndEnabled || a.IsDown) continue;
                if (!cc.enabled || !cc.gameObject.activeInHierarchy) continue;
                if (cc.transform.IsChildOf(transform)) continue;
                Vector3 p0, p1;
                float r;
                CapsuleOf(cc, out p0, out p1, out r);
                if (SegmentBoxDistance(p0, p1, boxCentre, boxHalf, transform.rotation) <= r) return k;
            }
            return -1;
        }

        static void CapsuleOf(CharacterController cc, out Vector3 p0, out Vector3 p1, out float r)
        {
            Transform t = cc.transform;
            Vector3 s = t.lossyScale;
            r = cc.radius * Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.z));
            float half = Mathf.Max(0f, cc.height * Mathf.Abs(s.y) * 0.5f - r);
            Vector3 c = t.TransformPoint(cc.center);
            Vector3 up = t.up;
            p0 = c - up * half;
            p1 = c + up * half;
        }

        /// <summary>Exact-enough distance from segment ab to an oriented box (convex in t → ternary search, 40 iterations).</summary>
        static float SegmentBoxDistance(Vector3 a, Vector3 b, Vector3 centre, Vector3 half, Quaternion rot)
        {
            Quaternion inv = Quaternion.Inverse(rot);
            Vector3 la = inv * (a - centre), lb = inv * (b - centre);
            float lo = 0f, hi = 1f;
            for (int it = 0; it < 40; it++)
            {
                float m1 = lo + (hi - lo) / 3f, m2 = hi - (hi - lo) / 3f;
                if (PointBoxDistance(Vector3.Lerp(la, lb, m1), half) <= PointBoxDistance(Vector3.Lerp(la, lb, m2), half)) hi = m2;
                else lo = m1;
            }
            float best = PointBoxDistance(Vector3.Lerp(la, lb, (lo + hi) * 0.5f), half);
            return Mathf.Min(best, Mathf.Min(PointBoxDistance(la, half), PointBoxDistance(lb, half)));
        }

        static float PointBoxDistance(Vector3 p, Vector3 h)
        {
            var d = new Vector3(Mathf.Max(0f, Mathf.Abs(p.x) - h.x), Mathf.Max(0f, Mathf.Abs(p.y) - h.y), Mathf.Max(0f, Mathf.Abs(p.z) - h.z));
            return d.magnitude;
        }

        /// <summary>Diagnostic (once per piece): the analytic capsule test hit, but the physics query did not report the controller.</summary>
        void WarnIfQueryMissed(Collider cc, int n)
        {
            if (overlapMissWarned || cc == null) return;
            for (int k = 0; k < n; k++) if (overlap[k] == cc) return;
            overlapMissWarned = true;
            var ch = cc as CharacterController;
            Debug.LogWarning("[H09] " + SourceName(-1) + " DIAG: OverlapBox did not report " + cc.name + " (CharacterController enabled=" + cc.enabled +
                             ", activeInHierarchy=" + cc.gameObject.activeInHierarchy + ", layer=" + LayerMask.LayerToName(cc.gameObject.layer) +
                             ", transform=" + cc.transform.position.ToString("F3") + ", bounds.center=" + cc.bounds.center.ToString("F3") +
                             (ch != null ? ", height=" + ch.height.ToString("F2") + " radius=" + ch.radius.ToString("F2") : "") +
                             ", query results=" + n + "). Halting on the analytic capsule.", this);
        }

        /// <summary>True while any known actor is ragdolled or getting up with its body within the gate footprint + margin.</summary>
        bool ActorDownNearby()
        {
            float hx = laneWidth * 0.5f + downWatchMargin, hz = gateLength * 0.5f + downWatchMargin;
            for (int k = 0; k < knownActors.Count; k++)
            {
                var a = knownActors[k];
                if (a == null || !a.isActiveAndEnabled || !a.IsDown) continue;
                Vector3 p = transform.InverseTransformPoint(a.Position);
                if (Mathf.Abs(p.x) <= hx && Mathf.Abs(p.z) <= hz && p.y > -2f && p.y < TopOfGate + 2f) return true;
            }
            return false;
        }

        float TopOfGate { get { return variant == Variant.Ceiling ? RestUnderside + ceilingStroke + 0.6f : jawHousingTop; } }

        /// <summary>
        /// Dwell guard (anti-entrapment, explicit): if anything movable overlaps the part of a head that is inside the lane
        /// (operator teleport, physics anomaly), that piston retracts early now instead of holding it.
        /// </summary>
        void EntrapmentGuard(double perStep)
        {
            for (int i = 0; i < act.Length; i++)
            {
                if (act[i].Offset <= 0.01 || act[i].RetractingEarly) continue;
                Vector3 c, h;
                IntrudedBoxLocal(i, act[i].Offset, out c, out h);
                Vector3 wc, wh;
                ToWorld(c, h, out wc, out wh);
                SyncPhysicsOncePerStep();
                int ka = ControlledCapsuleIn(wc, wh);
                if (ka >= 0)
                {
                    if (fullClosure)
                    {
                        // TNC-FINAL-001: the head must stay closed; the capsule goes to the entry side instead.
                        RelocateToEntry(knownActors[ka], "entrapment guard");
                        EntrapmentGuardTrips++;
                        lastBlocker = knownControllers[ka].name + " (capsule)";
                        RaiseSafety(i, PistonObstruction.Actor);
                        continue;
                    }
                    act[i].ForceRetract(perStep);
                    EntrapmentGuardTrips++;
                    haltRimUntil[i] = Time.time + 0.5f;
                    lastBlocker = knownControllers[ka].name + " (capsule)";
                    RaiseSafety(i, PistonObstruction.Actor);
                    if (logLevel >= LogLevel.Hits)
                        Debug.LogWarning("[H09] " + SourceName(i) + " ENTRAPMENT GUARD: player capsule inside the head during Dwell (cycle " +
                                         machine.CycleIndex + ") → early retract", this);
                    continue;
                }
                int n = Physics.OverlapBoxNonAlloc(wc, wh, overlap, transform.rotation, ~0, QueryTriggerInteraction.Ignore);
                for (int k = 0; k < n; k++)
                {
                    CourseActor a;
                    var cls = Classify(overlap[k], out a);
                    if (cls == PistonObstruction.None) continue;
                    lastBlocker = overlap[k].name;
                    if (fullClosure && cls == PistonObstruction.Actor && a != null)
                    {
                        RelocateToEntry(a, "entrapment guard (" + overlap[k].name + ")");
                        EntrapmentGuardTrips++;
                        RaiseSafety(i, cls);
                        break;
                    }
                    act[i].ForceRetract(perStep);
                    EntrapmentGuardTrips++;
                    haltRimUntil[i] = Time.time + 0.5f;
                    RaiseSafety(i, cls);
                    if (logLevel >= LogLevel.Hits)
                        Debug.LogWarning("[H09] " + SourceName(i) + " ENTRAPMENT GUARD: " + overlap[k].name + " inside the head during Dwell (cycle " +
                                         machine.CycleIndex + ") → early retract", this);
                    break;
                }
            }
        }

        static void SyncPhysicsOncePerStep()
        {
            // autoSyncTransforms is OFF in this project: transforms moved since the last simulation (teleports, test dummies)
            // are invisible to queries until synced. One sync per fixed step for all H09 pieces.
            if (Mathf.Approximately(lastSyncFixedTime, Time.fixedTime)) return;
            lastSyncFixedTime = Time.fixedTime;
            Physics.SyncTransforms();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { lastSyncFixedTime = -1f; }

        // =====================================================================================================================
        // Impact
        // =====================================================================================================================

        void ApplyHit(int i, CourseActor actor, Collider col)
        {
            Vector3 local = transform.InverseTransformPoint(actor.Position);
            float side = Mathf.Abs(local.z) > 0.01f ? Mathf.Sign(local.z) : 1f;
            Vector3 dir = transform.forward * side;                       // SafeAxis: along the lane, toward the nearer exit
            if (fullClosure) dir = -transform.forward;                    // TNC-FINAL-001 (A3): always the ENTRY side - ejection can never be a forward shortcut
            Vector3 headCentre = HeadWorldCentre(i);
            var key = PistonHitKeys.For(GetInstanceID(), hitScope == HitScope.PerPiston, i, activation);
            var impact = new CourseImpact
            {
                tier = severity == Severity.Light ? CourseImpactTier.Light : CourseImpactTier.Medium,
                source = SourceName(i),
                sourcePosition = headCentre,
                contactPoint = col != null && col.enabled ? col.bounds.ClosestPoint(headCentre) : actor.Position + Vector3.up,
                direction = dir,
                speed = (float)(Stroke / Math.Max(0.05, advanceSeconds)),
                pushSpeed = severity == Severity.Light ? lightPushSpeed : 0f,
                pushUpSpeed = 0f,
                pushDamping = lightPushDamping,
                hitKey = key
            };
            // fullClosure: move a controlled capsule out of the swept volume BEFORE the hit (the head is about to close on this spot);
            // the knockdown then starts at the entry side, heading away from the gate.
            int respawnsBefore = actor.Respawns;
            if (fullClosure && !actor.IsDown) RelocateToEntry(actor, "hit");
            var d = actor.ApplyImpact(impact);
            if (fullClosure && actor.IsDown && actor.Respawns == respawnsBefore && actor.Ragdoll != null)
                actor.Ragdoll.AddVelocity(dir.normalized * (float)PistonFullClosure.EjectSpeed + Vector3.up * (float)PistonFullClosure.EjectUp);   // extra clear-away velocity, no extra damage
            HitsIssued++;
            if (!d.ignored) HitsAccepted++;
            LastKey = key;
            LastDecision = d;
            if (logLevel >= LogLevel.Hits)
                Debug.Log("[H09] HIT src=" + SourceName(i) + " key=" + key + " cycle=" + machine.CycleIndex + " phase=" + machine.Phase +
                          " tier=" + impact.tier + " result=" + (d.ignored ? "IGNORED reason=" + d.reason : "ACCEPTED dmg=" + d.damage) +
                          " dir=" + dir.ToString("F2"), this);
            HitApplied?.Invoke(this, i, key, d);
        }

        string SourceName(int i)
        {
            string id = string.IsNullOrEmpty(pieceId) ? name : pieceId;
            return i < 0 ? id : id + ":P" + i;
        }

        void RaisePhase()
        {
            if (logLevel >= LogLevel.Phases)
                Debug.Log("[H09] " + SourceName(-1) + " cycle " + machine.CycleIndex + " → " + machine.Phase + " (" + machine.PhaseSteps + " steps)", this);
            PhaseChanged?.Invoke(this, machine.CycleIndex, machine.Phase);
        }

        void RaiseSafety(int i, PistonObstruction cause)
        {
            if (logLevel >= LogLevel.Hits)
                Debug.Log("[H09] SAFETY src=" + SourceName(i) + " cycle=" + machine.CycleIndex + " phase=" + machine.Phase + " cause=" + cause +
                          " offset=" + act[i].Offset.ToString("F3") + " m by=" + lastBlocker + " release=" + haltRelease, this);
            SafetyResolved?.Invoke(this, i, machine.CycleIndex, cause);
        }

        // =====================================================================================================================
        // IHazardLabSteppable (design 04 §2.2)
        // =====================================================================================================================

        public string LabHazardName
        {
            get { return "H09 " + (variant == Variant.Ceiling ? "Ceiling piston" : "Opposing jaws") + (string.IsNullOrEmpty(pieceId) ? "" : " " + pieceId); }
        }

        /// <summary>
        /// TRIGGER: from Off (Hazard Solo, disarmed) runs exactly one Warning→Advance→Dwell→Retract cycle and returns to Off;
        /// from Idle starts the next Warning now; refused mid-cycle (never re-triggers a stroke).
        /// </summary>
        public void LabTrigger()
        {
            if (!EnsureBuilt()) return;
            if (machine.Phase == PistonPhase.Off)
            {
                manualActive = true;
                ParkAll();
                machine.Reset(CurrentTimings(), seed, false);
                if (machine.Phase != PistonPhase.Warning) machine.Trigger();   // skip the initial delay for a manual cycle
                RaisePhase();
                OnCycleStart();
                return;
            }
            if (machine.Phase == PistonPhase.Idle && machine.Trigger())
            {
                RaisePhase();
                OnCycleStart();
                return;
            }
            if (logLevel >= LogLevel.Hits) Debug.Log("[H09] " + SourceName(-1) + " TRIGGER refused: mid-cycle (" + machine.Phase + ")", this);
        }

        public bool LabPaused
        {
            get { return labPaused; }
            set { labPaused = value; }
        }

        /// <summary>
        /// STEP (panel contract, as H10/H15): PAUSES FIRST, then simulates whole fixed steps (probe included) up to the next phase
        /// boundary. Refused while Off (disarmed: nothing is scheduled; use TRIGGER) and while waiting in Idle for TRIGGER
        /// (it still pauses).
        /// </summary>
        public void LabStep()
        {
            if (!EnsureBuilt() || machine.Phase == PistonPhase.Off)
            {
                if (logLevel >= LogLevel.Phases) Debug.Log("[H09] " + SourceName(-1) + " STEP refused: disarmed (use TRIGGER)", this);
                return;
            }
            labPaused = true;
            if (machine.RemainingSteps == PistonCycleMachine.WaitForever) return;
            machine.SetTimings(CurrentTimings());   // same rule as FixedUpdate: edits apply from the next phase boundary
            var p = machine.Phase;
            int started = machine.CyclesStarted;
            int guard = 0;
            do { SimStep(); }
            while (machine.Phase == p && machine.CyclesStarted == started && ++guard < 100000);
        }

        public int LabSeed
        {
            get { return seed; }
            set { seed = value; }   // applies at the next reset / arm (the schedule never changes mid-cycle)
        }

        // =====================================================================================================================
        // IHazardLabTunable (QA S03 major 4; design 04 §5): operator rows with label, unit, safe bounds and when a change applies
        // =====================================================================================================================

        List<LabTuningRow> tuningRows;

        public IReadOnlyList<LabTuningRow> LabTuningRows
        {
            get
            {
                if (tuningRows == null) tuningRows = BuildTuningRows();
                return tuningRows;
            }
        }

        List<LabTuningRow> BuildTuningRows()
        {
            const string nextPhase = "next phase boundary";
            var rows = new List<LabTuningRow>
            {
                new LabTuningRow
                {
                    id = "H09.P12.severity", label = "Severity", unit = "", min = 0f, max = 1f, step = 1f,
                    options = new[] { "Medium (TEMP 10 HP, ragdoll)", "Light (push only, 0 HP)" },
                    get = () => (float)(int)severity,
                    set = v => { if (!float.IsNaN(v)) severity = Mathf.RoundToInt(Mathf.Clamp(v, 0f, 1f)) == 1 ? Severity.Light : Severity.Medium; },
                    applies = "next impact",
                },
                TimeRow("H09.P03.warning", "Warning", WarningMin, WarningMax, () => warningSeconds, v => warningSeconds = v, nextPhase),
                TimeRow("H09.P04.advance", "Advance", AdvanceMin, AdvanceMax, () => advanceSeconds, v => advanceSeconds = v, nextPhase),
                TimeRow("H09.P05.dwell", "Dwell", DwellMin, DwellMax, () => dwellSeconds, v => dwellSeconds = v, nextPhase),
                TimeRow("H09.P06.retract", "Retract", RetractMin, RetractMax, () => retractSeconds, v => retractSeconds = v, nextPhase),
                TimeRow("H09.P07.idle", "Idle", IdleMin, IdleMax, () => idleSeconds, v => idleSeconds = v, nextPhase),
                TimeRow("H09.P09.delay", "Initial delay", DelayMin, DelayMax, () => initialDelaySeconds, v => initialDelaySeconds = v, "next Reset (R) / arm"),
            };
            if (variant == Variant.Ceiling)
                rows.Add(new LabTuningRow
                {
                    id = "H09.B9.ceilingDwellUnderside", label = "Ceiling lowest underside", unit = "m",
                    min = CeilingUndersideMin, max = CeilingUndersideMax, step = 0.01f,
                    get = () => float.IsNaN(pendingDwellUnderside) ? ceilingDwellUnderside : pendingDwellUnderside,
                    set = SetCeilingDwellUnderside,
                    applies = "next Reset (R) / arm, heads parked; refused if the crouch/slide/stand clearance check fails",
                });
            rows.Add(new LabTuningRow
            {
                id = "H09.P14.lightPush", label = "Light push speed", unit = "m/s", min = LightPushMin, max = LightPushMax, step = 0.5f,
                get = () => lightPushSpeed,
                set = v => { if (!float.IsNaN(v) && !float.IsInfinity(v)) lightPushSpeed = Mathf.Clamp(v, LightPushMin, LightPushMax); },
                applies = "next impact (Light only)",
            });
            return rows;
        }

        static LabTuningRow TimeRow(string id, string label, float min, float max, Func<float> get, Action<float> write, string applies)
        {
            return new LabTuningRow
            {
                id = id, label = label, unit = "s", min = min, max = max, step = 0.02f, get = get,
                // clamp to the safe bounds; refuse NaN/∞ (keeps the old value). Rounded to whole 0.02 s steps when scheduled.
                set = v => { if (!float.IsNaN(v) && !float.IsInfinity(v)) write(Mathf.Clamp(v, min, max)); },
                applies = applies,
            };
        }

        /// <summary>Validated: clamped to the Inspector range, then the B-9 clearance check must pass for the live capsule.</summary>
        void SetCeilingDwellUnderside(float v)
        {
            if (variant != Variant.Ceiling || float.IsNaN(v) || float.IsInfinity(v)) return;
            v = Mathf.Clamp(v, CeilingUndersideMin, CeilingUndersideMax);
            float keep = ceilingDwellUnderside;
            ceilingDwellUnderside = v;                 // evaluate the check with the candidate, then restore
            var r = CeilingClearance();
            ceilingDwellUnderside = keep;
            if (!r.Ok)
            {
                Debug.LogWarning("[H09] " + SourceName(-1) + " TUNE REFUSED ceiling underside " + v.ToString("F2") + " m: clearance check fails (crouch " +
                                 r.crouchMargin.ToString("F3") + ", slide " + r.slideMargin.ToString("F3") + ", stand-block " + r.standBlockMargin.ToString("F3") +
                                 ", stand-pass " + r.standPassRetractedMargin.ToString("F3") + " m)", this);
                return;
            }
            pendingDwellUnderside = Mathf.Abs(v - ceilingDwellUnderside) < 1e-5f ? float.NaN : v;
        }

        public int LabCycleIndex { get { return machine.CycleIndex; } }
        public string LabPhase { get { return machine.Phase.ToString(); } }

        /// <summary>Seconds left in the current phase; −1 while waiting in Idle for TRIGGER; 0 while Off.</summary>
        public float LabPhaseRemaining
        {
            get
            {
                int r = machine.RemainingSteps;
                return r == PistonCycleMachine.WaitForever ? -1f : r * FixedDt;
            }
        }

        /// <summary>One-line readout for the lab panel / host status.</summary>
        public string StatusLine
        {
            get
            {
                var sb = new System.Text.StringBuilder();
                sb.Append(SourceName(-1)).Append(' ').Append(machine.Phase);
                if (machine.Phase != PistonPhase.Off)
                {
                    float rem = LabPhaseRemaining;
                    sb.Append(rem < 0f ? " (waiting)" : " " + rem.ToString("F2") + " s");
                }
                sb.Append(" · cycle ").Append(machine.CycleIndex).Append(" · act ").Append(activation).Append(" · seed ").Append(seed);
                if (labPaused) sb.Append(" [paused]");
                for (int i = 0; i < act.Length; i++) if (act[i].Halted) sb.Append(" · P").Append(i).Append(" HALT ").Append(act[i].HaltCause);
                sb.Append(" · halts ").Append(Halts).Append(", holds ").Append(DownHolds).Append(", hits ").Append(HitsAccepted).Append('/').Append(HitsIssued);
                if (EntrapmentGuardTrips > 0) sb.Append(" · GUARD ").Append(EntrapmentGuardTrips);
                return sb.ToString();
            }
        }

        // =====================================================================================================================
        // Validation
        // =====================================================================================================================

        bool clearanceValidated;

        /// <summary>Ceiling clearance with the LIVE motor capsule when a CourseActor with a motor is found, else the design capsule.</summary>
        public PistonClearance.CeilingReport CeilingClearance()
        {
            double stand = designStandHeight, crouch = designCrouchHeight, slide = designSlideHeight;
            for (int k = 0; k < knownActors.Count; k++)
            {
                var m = knownActors[k] != null ? knownActors[k].motor : null;
                if (m == null) continue;
                if (m.tuning != null) stand = m.tuning.playerHeight;
                if (m.feel != null && m.feel.locomotionV1)
                {
                    crouch = Math.Min(m.feel.crouchHeight, (float)stand);
                    slide = Math.Min(m.feel.slideHeight, (float)crouch);
                }
                break;
            }
            int adv = PistonTimings.ToSteps(advanceSeconds, FixedDt, 1);
            return PistonClearance.Ceiling(ceilingDwellUnderside, RestUnderside, probeSkin,
                PistonStroke.MaxAdvanceStep(ceilingStroke, windUp, adv), stand, crouch, slide,
                designStepOffset, designSlideStepOffset, PistonClearance.CharacterSkin, 0.03);
        }

        void ValidateClearanceOnce()
        {
            if (clearanceValidated || variant != Variant.Ceiling || fullClosure) return;
            clearanceValidated = true;
            var r = CeilingClearance();
            if (!r.Ok)
                Debug.LogWarning("[H09] " + SourceName(-1) + " ceiling clearance check FAILED for the live capsule: crouch margin " + r.crouchMargin.ToString("F3") +
                                 " slide " + r.slideMargin.ToString("F3") + " stand-block " + r.standBlockMargin.ToString("F3") + " stand-pass " +
                                 r.standPassRetractedMargin.ToString("F3") + " (need ≥ 0.03 each). Tune Ceiling Dwell Underside.", this);
        }

        public override string ValidateConfiguration()
        {
            if (Mathf.Abs(transform.lossyScale.x - 1f) > 1e-3f || Mathf.Abs(transform.lossyScale.y - 1f) > 1e-3f || Mathf.Abs(transform.lossyScale.z - 1f) > 1e-3f)
                return "H09 gate must have world scale 1 (geometry is set by the parameters)";
            if (variant == Variant.OpposingJaws)
            {
                double gap = PistonClearance.JawFullStrokeGap(laneWidth, jawStroke);
                if (!fullClosure && gap < 0.3) return "H09 jaws: lane width − 2 × stroke = " + gap.ToString("F2") + " m < 0.3 m (heads would meet)";
                if (jawTop <= jawBottom + 1f) return "H09 jaws: head top must be well above the bottom";
                double slideSweep = PistonClearance.SweepTop(designSlideHeight, PistonClearance.CharacterSkin, designSlideStepOffset);
                if (jawBottom > 0.05f && jawBottom < slideSweep + 0.10)
                    return "H09 jaws: bottom " + jawBottom.ToString("F2") + " m is neither a full jaw (≤ 0.05) nor a slide slot (≥ " + (slideSweep + 0.10).ToString("F2") + ")";
            }
            else if (!fullClosure)   // fullClosure ceilings are timing gates: no crouch/slide clearance exists to validate
            {
                var r = CeilingClearance();
                if (!r.Ok) return "H09 ceiling clearance fails (crouch " + r.crouchMargin.ToString("F2") + ", slide " + r.slideMargin.ToString("F2") +
                                  ", stand-block " + r.standBlockMargin.ToString("F2") + ", stand-pass " + r.standPassRetractedMargin.ToString("F2") + " m)";
            }
            int idleW = PistonTimings.ToSteps(idleSeconds, FixedDt, 1) + PistonTimings.ToSteps(warningSeconds, FixedDt, 1);
            if (idleW * FixedDt < PistonClearance.Exposure(gateLength, 0.35, 0.05, 2.0))
                return "H09: Idle + Warning is shorter than the crouch exposure of the gate (no safe crouch window)";
            return null;
        }
    }
}
