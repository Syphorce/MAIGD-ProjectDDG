using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace DeathDebt.Experimental.CourseKit.Hazards
{
    /// <summary>H10 consequence (HCD B-6). Medium = CourseKit Medium tier (TEMP 10 HP via the ruleset, ragdoll). Light = push only, 0 HP.</summary>
    public enum PulseFloorSeverity { Medium = 0, Light = 1 }

    /// <summary>Phase cue for presenters (cue sheet 06 §4.1). Raised on every phase change and on reset (group −1, phase Idle).</summary>
    public struct PulseFloorCue
    {
        public int group;
        public long activation;
        public int cycle;
        public PulseFloorPhase phase;
        /// <summary>Seconds until this group's Active starts (Preview/Warning), else 0.</summary>
        public float secondsToActive;
        public int seed;
        /// <summary>Non-null only for a reset cue (e.g. "reset", "disarm", "seed").</summary>
        public string reason;
    }

    /// <summary>One impact decision (accepted or ignored) for the cause-of-hit log (design 04 §5.5).</summary>
    public struct PulseFloorHitRecord
    {
        public float time;
        public int frame;
        public CourseHitKey key;
        public int group;
        public long activation;
        public int cycle;
        public string cell;
        /// <summary>What touched the slab: "capsule" (analytic CharacterController test), "controller-query", or a ragdoll part's collider name.</summary>
        public string by;
        public CourseImpactTier tier;
        public ImpactDecision decision;
        public float pushSpeed;
        public Vector3 direction;
        public float secondsIntoActive;
        public string line;
    }

    /// <summary>
    /// TNC-LEP-003 S03 — <b>H10 Pulse Floor</b> (EXP-01 Crossfire Atrium). A grid of floor tiles in groups; each group in turn runs
    /// Idle → Preview → Warning → Active → Cooldown on a hazard-local deterministic clock (whole fixed steps, only while active and
    /// not lab-paused). While a group is Active, a player whose capsule (or ragdoll) overlaps any of its tiles' hit slabs receives
    /// ONE impact for that activation, keyed <c>CourseHitKey.For(piece, group, activation)</c>; tile seams and corners therefore
    /// never double-hit (ADR 05 N9).
    /// <para>Safety by construction (see <see cref="PulseFloorRules"/>): at most one group is hot at a time, every hot tile has a
    /// safe neighbour, a safe entry→exit corridor exists for every group, the Warning covers reaction + a full-tile walk, and an
    /// Active outlasts a jump. A configuration that breaks a rule is refused (the floor stays Idle and <see cref="LabPhase"/> says why).</para>
    /// <para>The hit volume is not a collider: it is a Physics.OverlapBox per hot tile each fixed step (no trigger is added to the
    /// scene, so no other raycast can hit it, and "trigger enabled while the player is inside" cannot be missed).</para>
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PulseFloorPiece : CoursePiece, IHazardLabSteppable, IHazardLabTunable
    {
        // ---------------------------------------------------------------------------------------------------------------
        [Header("H10 grid — pattern and grid changes apply at the next Reset")]
        [Tooltip("H10.P13 Group pattern. L1_Stripes: group = column mod 3 (learnable). E1_Diagonal: group = (column − row) mod 3 " +
                 "(escalation). Custom: the Custom Rows map. Any pattern must pass the safe-route rules (SR-1) or the floor stays Idle. TEMP.")]
        public PulseFloorPattern pattern = PulseFloorPattern.L1_Stripes;
        [Tooltip("H10.P12 Columns across the travel direction (count). EXP-01 v0.1: 6. Safe range 3–8. TEMP.")]
        [Range(3, 8)] public int columns = 6;
        [Tooltip("H10.P12 Rows along the travel direction (count, row A = entry side). EXP-01 v0.1: 5. Safe range 3–8. TEMP.")]
        [Range(3, 8)] public int rows = 5;
        [Tooltip("H10.P11 Tile edge (m). EXP-01 v0.1: 2.0. Safe range 1.5–2.5 (escape and push rules are re-checked). TEMP.")]
        [Range(1.5f, 2.5f)] public float tileSize = 2f;
        [Tooltip("Cells without a tile (cover pylons), e.g. D1, E3 in the M07 module. Empty in Hazard Solo.")]
        public string[] blockedCells = new string[0];
        [Tooltip("Pattern Custom only: one string per row, row A first; '1'–'9' = group, '#' or '.' = no tile.")]
        public string[] customRows = new string[0];

        [Header("H10 phase timing — TEMP (s). Changes apply from the next group start")]
        [Tooltip("H10.P04 Preview (s): the next group's rim is outlined (dashed red, steady). No impact. Safe range 0.5–2.0. TEMP.")]
        [Range(0.5f, 2f)] public float previewSeconds = 1.0f;
        [Tooltip("H10.P05 Warning (s): hatch + pulsing rim; no impact; the escape window. Rule SR-3: ≥ reaction 0.25 + 2.25 m / 6.5 m/s + " +
                 "0.2 margin = 0.80 s. Default raised 0.8 → 1.0 (bounded Rev 3.1 adjustment, see REPORT). Safe range 0.8–1.5. TEMP.")]
        [Range(0.8f, 1.5f)] public float warningSeconds = 1.0f;
        [Tooltip("H10.P06 Active (s): the only phase that impacts. Rule SR-4: > feet-above-slab time of a Movement_V2 jump (0.66 s) + one " +
                 "fixed step. Safe range 0.7–1.0. TEMP.")]
        [Range(0.7f, 1.0f)] public float activeSeconds = 0.8f;
        [Tooltip("H10.P07 Cooldown (s): red fades to neutral; the group cannot be chosen again. Safe range 1.2–3.0. TEMP.")]
        [Range(1.2f, 3f)] public float cooldownSeconds = 1.2f;
        [Tooltip("H10.P08 Stride (s) between group starts. Rule SR-2: ≥ Warning + Active (one hot group at a time). L1 2.4, E1 2.0. " +
                 "Safe range 1.6–3.0. TEMP.")]
        [Range(1.6f, 3f)] public float strideSeconds = 2.4f;
        [Tooltip("H10.P09 Rest beat (s) after each cycle: the quiet window (cannon beat in EXP-01). L1 3.6, E1 4.0. Safe range 0–6. TEMP.")]
        [Range(0f, 6f)] public float restSeconds = 3.6f;
        [Tooltip("H10.P10 First-cycle delay (s) after arm / reset before the first Preview. Safe range 1–5. TEMP.")]
        [Range(1f, 5f)] public float firstDelaySeconds = 2f;

        [Header("H10 sequence")]
        [Tooltip("H10.P15 Order per cycle. SeededPermutationPerCycle: System.Random(seed) built at reset, no back-to-back repeat.")]
        public PulseFloorOrder order = PulseFloorOrder.SeededPermutationPerCycle;
        [Tooltip("H10.P14 Seed (int). Same seed ⇒ same group order after every reset. A change takes effect at the next Reset. Lab: LabSeed.")]
        public int seed = 1;
        [Tooltip("On: groups start automatically. Off (manual calibration): a group starts only on the lab TRIGGER.")]
        public bool autoRun = true;

        [Header("H10 hit volume — TEMP (m)")]
        [Tooltip("H10.P16 Hit slab height above the tile (m). A capsule whose feet are higher is not hit. Safe range 0.2–0.5. TEMP.")]
        [Range(0.2f, 0.5f)] public float hitSlabHeight = 0.3f;
        [Tooltip("H10.P17 Hit slab inset from every tile edge (m). A player is hit when the capsule (radius 0.35 m) touches the slab, " +
                 "so a body overhanging the seam is hit: the capsule centre can stand up to radius − inset = 0.25 m on the SAFE side of a " +
                 "hot edge and still be hit. Safe range 0.05–0.2. TEMP.")]
        [Range(0.05f, 0.2f)] public float seamInset = 0.1f;

        [Header("H10 consequence (HCD B-6)")]
        [Tooltip("H10.P19 Medium (default): CourseKit Medium tier — TEMP 10 HP via the ruleset + ragdoll. Light (operator option): push only, 0 HP.")]
        public PulseFloorSeverity severity = PulseFloorSeverity.Medium;
        [Tooltip("H10.P22 Light push fade (1/s). The push speed is computed per hit so the push ends just clear of the hot group. " +
                 "Default 3.0 so the worst case (2.51 m, edge column) fits under the 8 m/s cap. Safe range 3–12. TEMP.")]
        [Range(3f, 12f)] public float lightPushDamping = 3f;
        [Tooltip("H10.P20 Light push: lowest initial speed (m/s). Safe range 2–6. TEMP.")]
        [Range(2f, 6f)] public float lightPushMinSpeed = 2f;
        [Tooltip("H10.P20 Light push: highest initial speed (m/s). Safe range 4–8 (above 8 the push could carry a player across a safe column). TEMP.")]
        [Range(4f, 8f)] public float lightPushMaxSpeed = 8f;
        [Tooltip("Clearance (m) the push target keeps beyond capsule radius from any hot slab. 0.2 = 0.1 design margin + 0.1 for " +
                 "motion lost to collision/frame stepping (S03 H10_02). Worst case then 2.62 m ≤ reach 2.65 m. Safe range 0–0.3. TEMP.")]
        [Range(0f, 0.3f)] public float pushClearanceMargin = 0.2f;

        [Header("Fairness assumptions checked by the rules (Movement_V2) — TEMP")]
        [Tooltip("Reaction time from the Warning onset (s). 0.25 = simple reaction to an announced cue (Preview came first). Range 0.15–0.6.")]
        [Range(0.15f, 0.6f)] public float reactionSeconds = 0.25f;
        [Tooltip("Extra escape margin (s). Range 0.05–0.5.")]
        [Range(0.05f, 0.5f)] public float escapeMarginSeconds = 0.2f;
        [Tooltip("Walk speed (m/s), Movement_V2 6.5.")]
        [Range(3f, 10f)] public float walkSpeed = 6.5f;
        [Tooltip("Jump apex (m), Movement_V2 1.4 (Gate 0 measured feet rise 1.34).")]
        [Range(0.5f, 2.5f)] public float jumpApex = 1.4f;
        [Tooltip("Gravity magnitude (m/s²), Movement_V2 20.")]
        [Range(5f, 40f)] public float gravity = 20f;
        [Tooltip("Player capsule radius (m), CharacterLab 0.35. Used by the hit and push geometry rules.")]
        [Range(0.2f, 0.6f)] public float capsuleRadius = 0.35f;
        [Tooltip("How far the capsule centre can stand beyond the grid's side edge (m). M07: wall 0.5 m out − radius 0.35 = 0.15.")]
        [Range(0f, 1f)] public float sideOverhang = 0.15f;

        [Header("Proxy geometry (PBX-05) and presentation")]
        [Tooltip("Build safe entry/exit landings (Hazard Solo fixture). Off when a module (M07) provides its own floor.")]
        public bool buildLandings = false;
        [Tooltip("M07.P01/P02 Landing depth (m). Safe range 2–4.")]
        [Range(2f, 4f)] public float landingDepth = 3f;
        [Tooltip("Tile slab thickness (m); the walkable top is flush at local y = 0.")]
        [Range(0.05f, 0.3f)] public float tileThickness = 0.1f;
        [Tooltip("On (default): ONE seamless floor collider under the grid (and landings); tiles are visual only, so the player never " +
                 "catches on a tile seam. Off: H10 adds no floor collision — the module (M07) must provide one continuous floor.")]
        public bool singleFloorCollider = true;
        [Tooltip("Reduce flashing: the Warning rim is steady instead of the 2 Hz pulse (hatch and Active look unchanged).")]
        public bool reduceFlashing = false;
        [Tooltip("H10.P26 Write every impact decision to the Console (the lab trace can also subscribe to HitDecided).")]
        public bool logHits = false;

        [Header("QA")]
        [Tooltip("QA only: send the impact every fixed step while the player overlaps (instead of once per activation) to prove the " +
                 "CourseActor ledger dedupes. Default off.")]
        public bool resendEveryFixedStep = false;

        // ---------------------------------------------------------------------------------------------------------------
        const int RetryTicks = 5;   // 0.1 s: re-offer an impact the actor ignored for a transient reason (immune, down)

        /// <summary>by = "capsule" (analytic controller test), "controller-query" or the ragdoll body part's collider name.</summary>
        struct Contact { public int row, col; public Collider collider; public string by; }

        PulseFloorGrid grid;
        PulseFloorSchedule schedule;
        PulseFloorProxy proxy;
        bool modelBuilt;
        string invalidReason = "";
        PulseFloorTimings timingsApplied, timingsRejected;
        bool hasRejected;
        float dt = 0.02f;
        bool labPaused;
        readonly List<string> errors = new List<string>(), notes = new List<string>();
        readonly List<PulseFloorEvent> events = new List<PulseFloorEvent>(16);
        readonly Collider[] overlap = new Collider[64];
        readonly Dictionary<CourseActor, Contact> contacts = new Dictionary<CourseActor, Contact>();
        readonly List<CourseActor> contactOrder = new List<CourseActor>();
        readonly Dictionary<int, long> nextTry = new Dictionary<int, long>();
        long memorySerial = -1;
        readonly List<int> cellBuffer = new List<int>(32);

        /// <summary>Phase cues for presenters / HUD / audio (cue sheet 06).</summary>
        public event Action<PulseFloorCue> CueRaised;
        /// <summary>Every impact decision (accepted or ignored), for the lab trace (design 04 §5.5).</summary>
        public event Action<PulseFloorHitRecord> HitDecided;

        // ---- QA readouts --------------------------------------------------------------------------------------------
        public int ImpactsSent { get; private set; }
        public int ImpactsWithEffect { get; private set; }
        public int ImpactsIgnored { get; private set; }
        public int DuplicatesReported { get; private set; }
        public int Triggers { get; private set; }
        public int TriggersRefused { get; private set; }
        public int Resets { get; private set; }
        /// <summary>Fixed steps in which more than one group was hot. Must stay 0 (SR-2).</summary>
        public int Sr2Violations { get; private set; }
        public string LastLabAction { get; private set; } = "";
        public string LastHitLine { get; private set; } = "";
        public CourseHitKey LastHitKey { get; private set; }
        public string InvalidReason { get { return invalidReason; } }
        public bool IsValid { get { return invalidReason.Length == 0 && schedule != null; } }
        public PulseFloorGrid Grid { get { return grid; } }
        public PulseFloorSchedule Schedule { get { return schedule; } }
        /// <summary>Activation serial of the most recent group start (never reset).</summary>
        public long ActivationSerial { get { return schedule != null ? schedule.Serial : 0; } }
        public int SourceId { get { return GetInstanceID(); } }
        public string SourceName { get { return string.IsNullOrEmpty(pieceId) ? name : pieceId; } }
        /// <summary>Errors and notes of the last validation, one per line.</summary>
        public string ValidationReport
        {
            get
            {
                var sb = new StringBuilder();
                foreach (var e in errors) sb.Append("ERROR ").AppendLine(e);
                foreach (var n in notes) sb.Append("note ").AppendLine(n);
                return sb.ToString();
            }
        }

        // ---- lifecycle ----------------------------------------------------------------------------------------------

        void Awake() { EnsureModel(false); }

        void OnDestroy()
        {
            if (proxy != null) proxy.Dispose();
        }

        /// <summary>
        /// PBX-05 proxy: creates the tile (and optional landing) primitives from the current parameters if they are missing;
        /// existing children are reused. Safe to call in Edit Mode (no runtime materials are assigned there). Idempotent.
        /// Returns the number of objects created.
        /// </summary>
        public int BuildProxyGeometry()
        {
            string err;
            var g = PulseFloorGrid.Create(pattern, columns, rows, tileSize, blockedCells, customRows, out err);
            if (g == null) { Debug.LogWarning("[H10] " + name + ": cannot build proxy geometry: " + err, this); return 0; }
            return PulseFloorProxy.Build(transform, g, tileThickness, buildLandings, landingDepth, singleFloorCollider);
        }

        protected override void OnCourseReset(CourseResetScope scope)
        {
            Resets++;
            knownActors.Clear(); knownControllers.Clear();   // re-found at the next Active (actors may have been added/replaced)
            EnsureModel(true);   // pattern / grid / seed changes apply here
            ClearHitMemory();
            if (proxy != null) proxy.AllIdle();
            RaiseReset("reset " + scope);
        }

        protected override void OnCourseActiveChanged(bool active)
        {
            // Disarm: safe state now (every tile Idle, nothing can impact). Arm: restart from phase 0 (first-cycle delay).
            if (EnsureModel(false)) schedule.Reset(seed, timingsApplied);
            ClearHitMemory();
            if (proxy != null) proxy.AllIdle();
            RaiseReset(active ? "arm" : "disarm");
        }

        PulseFloorTimings CurrentTimings()
        {
            return PulseFloorTimings.FromSeconds(previewSeconds, warningSeconds, activeSeconds, cooldownSeconds,
                                                 strideSeconds, restSeconds, firstDelaySeconds, dt);
        }

        PulseFloorAssumptions Assumptions()
        {
            return new PulseFloorAssumptions
            {
                reactionSeconds = reactionSeconds, escapeMarginSeconds = escapeMarginSeconds, walkSpeed = walkSpeed, jumpApex = jumpApex,
                gravity = gravity, capsuleRadius = capsuleRadius, sideOverhang = sideOverhang, fixedStep = dt
            };
        }

        PulseFloorHitGeometry HitGeometry()
        {
            return new PulseFloorHitGeometry
            {
                slabHeight = hitSlabHeight, seamInset = seamInset, landingDepth = landingDepth,
                lightSeverity = severity == PulseFloorSeverity.Light, pushDamping = lightPushDamping,
                pushMaxSpeed = lightPushMaxSpeed, pushMargin = pushClearanceMargin
            };
        }

        /// <summary>Builds grid, proxy and schedule (once, or again when <paramref name="rebuild"/>). False = invalid configuration.</summary>
        bool EnsureModel(bool rebuild)
        {
            if (modelBuilt && !rebuild) return IsValid;
            modelBuilt = true;
            dt = Time.fixedDeltaTime > 0f ? Time.fixedDeltaTime : 0.02f;
            string err;
            var g = PulseFloorGrid.Create(pattern, columns, rows, tileSize, blockedCells, customRows, out err);
            if (g == null) { Invalidate("grid: " + err); return false; }
            grid = g;
            PulseFloorProxy.Build(transform, grid, tileThickness, buildLandings, landingDepth, singleFloorCollider);
            if (proxy == null) proxy = new PulseFloorProxy(transform);
            proxy.Bind(grid);

            var t = CurrentTimings();
            errors.Clear(); notes.Clear();
            if (!PulseFloorRules.Validate(grid, t, HitGeometry(), Assumptions(), errors, notes))
            {
                Invalidate(string.Join("; ", errors.ToArray()));
                return false;
            }
            if (schedule == null || schedule.GroupCount != grid.GroupCount || schedule.Order != order)
                schedule = new PulseFloorSchedule(grid.GroupCount, order, schedule != null ? schedule.Serial : 0);
            schedule.AutoRun = autoRun;
            schedule.Reset(seed, t);
            timingsApplied = t;
            hasRejected = false;
            invalidReason = "";
            return true;
        }

        void Invalidate(string why)
        {
            if (invalidReason != why)
                Debug.LogWarning("[H10] " + name + ": configuration refused, the floor stays Idle: " + why, this);
            invalidReason = why;
            if (proxy != null) proxy.AllIdle();
            ClearHitMemory();
        }

        /// <summary>Timing edits made while running apply from the next group start, only if every rule still holds.</summary>
        void ApplyLiveTimingEdits()
        {
            schedule.AutoRun = autoRun;
            var t = CurrentTimings();
            if (t.SameAs(timingsApplied) || (hasRejected && t.SameAs(timingsRejected))) return;
            var e = new List<string>();
            if (PulseFloorRules.Validate(grid, t, HitGeometry(), Assumptions(), e, null))
            {
                schedule.SetTimings(t);
                timingsApplied = t;
                hasRejected = false;
                LastLabAction = "TUNE timings applied from the next group start";
            }
            else
            {
                timingsRejected = t; hasRejected = true;
                LastLabAction = "TUNE REFUSED: " + string.Join("; ", e.ToArray());
                Debug.LogWarning("[H10] " + name + ": " + LastLabAction, this);
            }
        }

        // ---- clock and impacts --------------------------------------------------------------------------------------

        void FixedUpdate()
        {
            if (!enabled || !PieceActive || labPaused || !EnsureModel(false)) return;
            ApplyLiveTimingEdits();
            events.Clear();
            schedule.Advance(events);
            if (schedule.HotGroupCount() > 1) Sr2Violations++;
            Dispatch(events);
            EvaluateHits();
        }

        void Update()
        {
            if (proxy == null || !IsValid) return;
            for (int g = 0; g < grid.GroupCount; g++)
            {
                var ph = PieceActive ? schedule.GroupPhase(g) : PulseFloorPhase.Idle;
                proxy.SetGroup(g, ph, schedule.TicksInPhase(g) * dt, reduceFlashing);
            }
        }

        void EvaluateHits()
        {
            PulseFloorActivation act;
            int g = schedule.ActiveGroup(out act);
            if (g < 0) return;
            if (act.serial != memorySerial) { nextTry.Clear(); memorySerial = act.serial; }

            contacts.Clear(); contactOrder.Clear();
            cellBuffer.Clear();
            grid.CellsOfGroup(g, cellBuffer);
            Vector3 s = transform.lossyScale;
            float T = (float)grid.TileSize;
            const float floorGap = 0.01f;   // the box starts 1 cm above the tile so it never reports the tile's own collider
            var localHalf = new Vector3(T * 0.5f - seamInset, (hitSlabHeight - floorGap) * 0.5f, T * 0.5f - seamInset);
            float localCentreY = floorGap + (hitSlabHeight - floorGap) * 0.5f;
            var half = Vector3.Scale(localHalf, new Vector3(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z)));

            // 1) Analytic capsule test (ISSUE-LEP003-03): physics box queries can miss the CharacterController at runtime (e.g. after
            //    a teleport), so every known actor that is in control is tested against the slabs from its controller's transform,
            //    centre, height and radius. Same rule as H09 (ControlledCapsuleIn / CapsuleOf / SegmentBoxDistance).
            RefreshActorsIfNeeded();
            for (int k = 0; k < knownActors.Count; k++)
            {
                var a = knownActors[k];
                var cc = knownControllers[k];
                if (a == null || cc == null || !a.isActiveAndEnabled || !cc.enabled || !cc.gameObject.activeInHierarchy || a.IsDown) continue;
                Vector3 p0, p1;
                float rad;
                LocalCapsuleOf(cc, out p0, out p1, out rad);
                foreach (int idx in cellBuffer)
                {
                    int r = grid.RowOf(idx), c = grid.ColOf(idx);
                    double x, z;
                    grid.CellCenter(r, c, out x, out z);
                    if (SegmentBoxDistance(p0, p1, new Vector3((float)x, localCentreY, (float)z), localHalf) > rad) continue;
                    contacts[a] = new Contact { row = r, col = c, collider = cc, by = "capsule" };
                    contactOrder.Add(a);
                    break;
                }
            }

            // 2) Physics query: ragdoll body parts (a downed body) and any actor the analytic pass does not cover.
            reportedControllers.Clear();
            foreach (int idx in cellBuffer)
            {
                int r = grid.RowOf(idx), c = grid.ColOf(idx);
                double x, z;
                grid.CellCenter(r, c, out x, out z);
                Vector3 centre = transform.TransformPoint(new Vector3((float)x, localCentreY, (float)z));
                int n = Physics.OverlapBoxNonAlloc(centre, half, overlap, transform.rotation, ~0, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < n; i++)
                {
                    if (overlap[i] is CharacterController) reportedControllers.Add(overlap[i]);
                    var actor = CourseActor.Find(overlap[i]);
                    if (actor == null || contacts.ContainsKey(actor)) continue;
                    string by = overlap[i] is CharacterController ? "controller-query" : overlap[i].name;
                    contacts[actor] = new Contact { row = r, col = c, collider = overlap[i], by = by };
                    contactOrder.Add(actor);
                }
            }
            // QA evidence for ISSUE-LEP003-03: the capsule touched a slab but the physics query did not report the controller.
            foreach (var a in contactOrder)
            {
                var ct = contacts[a];
                if (ct.by == "capsule" && !reportedControllers.Contains(ct.collider)) QueryMissedController++;
            }

            foreach (var actor in contactOrder)
            {
                int id = actor.GetInstanceID();
                long next;
                if (!resendEveryFixedStep && nextTry.TryGetValue(id, out next) && schedule.Tick < next) continue;
                var contact = contacts[actor];
                var impact = BuildImpact(actor, g, act, contact);
                var decision = actor.ApplyImpact(impact);
                ImpactsSent++;
                bool duplicate = decision.ignored && decision.reason != null && decision.reason.StartsWith("duplicate", StringComparison.Ordinal);
                if (!decision.ignored) ImpactsWithEffect++;
                else { ImpactsIgnored++; if (duplicate) DuplicatesReported++; }
                // Effect (or the ledger already has this key): done for this activation. Transient ignore: offer again shortly.
                nextTry[id] = (!decision.ignored || duplicate) ? long.MaxValue : schedule.Tick + RetryTicks;
                Record(impact, decision, g, act, contact);
            }
        }

        // ---- analytic capsule test (ISSUE-LEP003-03) --------------------------------------------------------------------

        readonly List<CourseActor> knownActors = new List<CourseActor>();
        readonly List<CharacterController> knownControllers = new List<CharacterController>();
        readonly HashSet<Collider> reportedControllers = new HashSet<Collider>();

        /// <summary>Fixed steps in which the analytic capsule test found the controller on a hot slab but the physics query did not report it (QA).</summary>
        public int QueryMissedController { get; private set; }

        void RefreshActorsIfNeeded()
        {
            bool stale = knownActors.Count == 0;
            for (int k = 0; k < knownActors.Count && !stale; k++) stale = knownActors[k] == null;
            if (!stale) return;
            knownActors.Clear(); knownControllers.Clear();
            foreach (var a in FindObjectsByType<CourseActor>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                CharacterController cc = a.motor != null ? a.motor.GetComponent<CharacterController>() : null;
                if (cc == null) cc = a.GetComponent<CharacterController>();
                knownActors.Add(a);
                knownControllers.Add(cc);
            }
        }

        /// <summary>
        /// The controller's capsule in this piece's LOCAL space, built from the TRANSFORM (which CharacterController.Move and the
        /// motor's Teleport both write) plus the controller's current centre / height / radius — correct in every posture and
        /// independent of the physics scene's state. Endpoints are the centres of the two end spheres.
        /// </summary>
        void LocalCapsuleOf(CharacterController cc, out Vector3 p0, out Vector3 p1, out float r)
        {
            Transform t = cc.transform;
            Vector3 s = t.lossyScale;
            float rw = cc.radius * Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.z));
            float half = Mathf.Max(0f, cc.height * Mathf.Abs(s.y) * 0.5f - rw);
            Vector3 c = t.TransformPoint(cc.center);
            Vector3 up = t.up;
            p0 = transform.InverseTransformPoint(c - up * half);
            p1 = transform.InverseTransformPoint(c + up * half);
            Vector3 ps = transform.lossyScale;
            float k = Mathf.Max(Mathf.Abs(ps.x), Mathf.Abs(ps.z));
            r = k > 1e-6f ? rw / k : rw;
        }

        /// <summary>Distance from segment ab to an axis-aligned box (centre, half extents); convex along the segment → ternary search.</summary>
        static float SegmentBoxDistance(Vector3 a, Vector3 b, Vector3 centre, Vector3 half)
        {
            Vector3 la = a - centre, lb = b - centre;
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

        CourseImpact BuildImpact(CourseActor actor, int group, PulseFloorActivation act, Contact contact)
        {
            Vector3 local = transform.InverseTransformPoint(actor.Position);
            var geo = new PulseFloorPushSolver.Geometry { inset = seamInset, radius = capsuleRadius, margin = pushClearanceMargin, landingDepth = landingDepth };
            var push = PulseFloorPushSolver.Solve(grid, group, local.x, local.z, geo);
            double cx, cz;
            grid.CellCenter(contact.row, contact.col, out cx, out cz);
            Vector3 dirLocal;
            if (push.found && push.distance > 1e-4) dirLocal = new Vector3((float)push.dx, 0f, (float)push.dz);
            else dirLocal = new Vector3(local.x - (float)cx, 0f, local.z - (float)cz);
            if (dirLocal.sqrMagnitude < 1e-8f) dirLocal = Vector3.back;   // toward the entry
            Vector3 dir = transform.TransformDirection(dirLocal.normalized);
            dir.y = 0f;

            bool light = severity == PulseFloorSeverity.Light;
            float pushSpeed = 0f;
            if (light)
            {
                float need = push.found ? (float)PulseFloorRules.PushSpeedFor(push.distance, lightPushDamping) : lightPushMaxSpeed;
                pushSpeed = Mathf.Clamp(need, lightPushMinSpeed, lightPushMaxSpeed);
            }
            Vector3 tileCentre = transform.TransformPoint(new Vector3((float)cx, 0f, (float)cz));
            return new CourseImpact
            {
                tier = light ? CourseImpactTier.Light : CourseImpactTier.Medium,
                source = SourceName,
                sourcePosition = tileCentre,
                // capsule contacts use the feet (the controller's bounds can be stale at runtime, ISSUE-LEP003-03)
                contactPoint = contact.by == "capsule" || contact.collider == null ? actor.Position + Vector3.up * 0.05f
                             : contact.collider.ClosestPointOnBounds(tileCentre + Vector3.up * 0.15f),
                direction = dir.sqrMagnitude > 1e-8f ? dir.normalized : -transform.forward,
                speed = 0f,
                pushSpeed = pushSpeed,
                pushUpSpeed = 0f,
                pushDamping = light ? lightPushDamping : 0f,
                hitKey = CourseHitKey.For(SourceId, group, act.serial)
            };
        }

        void Record(CourseImpact impact, ImpactDecision d, int group, PulseFloorActivation act, Contact contact)
        {
            LastHitKey = impact.hitKey;
            float into = (schedule.Tick - act.ActiveStart) * dt;
            string cell = PulseFloorGrid.CellName(contact.row, contact.col);
            var inv = CultureInfo.InvariantCulture;
            var line = new StringBuilder(220)
                .Append("H10 HIT src=").Append(SourceName)
                .Append(" hitId=").Append(SourceName).Append(":g").Append(group + 1).Append(":a").Append(act.serial)
                .Append(" phase=Active+").Append(into.ToString("0.00", inv)).Append('s')
                .Append(" cell=").Append(cell)
                .Append(" by=").Append(contact.by)
                .Append(" tier=").Append(impact.tier)
                .Append(" decision=").Append(d.ignored ? "ignored" : d.rehit ? "rehit" : d.ragdoll ? "ragdoll" : d.push ? "push" : "none")
                .Append(" dmg=").Append(d.damage)
                .Append(" push=").Append(impact.tier == CourseImpactTier.Light ? impact.pushSpeed.ToString("0.0", inv) + "m/s" : "—")
                .Append(" dir=(").Append(impact.direction.x.ToString("0.00", inv)).Append(',').Append(impact.direction.z.ToString("0.00", inv)).Append(')')
                .Append(" seed=").Append(schedule.Seed).Append(" cycle=").Append(act.cycle)
                .Append(" result=").Append(d.ignored ? "IGNORED reason=" + d.reason : "ACCEPTED");
            LastHitLine = line.ToString();
            if (logHits) Debug.Log("[H10] " + LastHitLine, this);
            var h = HitDecided;
            if (h != null)
                h(new PulseFloorHitRecord
                {
                    time = Time.time, frame = Time.frameCount, key = impact.hitKey, group = group, activation = act.serial, cycle = act.cycle,
                    cell = cell, by = contact.by, tier = impact.tier, decision = d, pushSpeed = impact.pushSpeed, direction = impact.direction,
                    secondsIntoActive = into, line = LastHitLine
                });
        }

        void ClearHitMemory()
        {
            nextTry.Clear();
            memorySerial = -1;
            contacts.Clear(); contactOrder.Clear();
        }

        void Dispatch(List<PulseFloorEvent> evs)
        {
            var h = CueRaised;
            if (h == null || schedule == null) return;
            foreach (var e in evs)
            {
                float toActive = 0f;
                PulseFloorActivation a;
                if ((e.phase == PulseFloorPhase.Preview || e.phase == PulseFloorPhase.Warning) && schedule.TryGetActivation(e.group, out a))
                    toActive = (a.ActiveStart - schedule.Tick) * dt;
                h(new PulseFloorCue { group = e.group, activation = e.serial, cycle = e.cycle, phase = e.phase, secondsToActive = toActive, seed = schedule.Seed });
            }
        }

        void RaiseReset(string why)
        {
            var h = CueRaised;
            if (h != null) h(new PulseFloorCue { group = -1, activation = ActivationSerial, phase = PulseFloorPhase.Idle, seed = seed, reason = why });
        }

        // ---- IHazardLabSteppable (design 04 §2.2) --------------------------------------------------------------------

        public string LabHazardName { get { return "H10 Pulse Floor " + SourceName; } }

        /// <summary>TRIGGER: the next group in the seeded order starts NOW at Preview. Refused while it would make two groups hot.</summary>
        public void LabTrigger()
        {
            if (!PieceActive) { TriggersRefused++; LastLabAction = "TRIGGER refused: hazard disarmed"; return; }
            if (!EnsureModel(false)) { TriggersRefused++; LastLabAction = "TRIGGER refused: " + invalidReason; return; }
            events.Clear();
            string why;
            if (schedule.TryTrigger(events, out why))
            {
                Triggers++;
                LastLabAction = "TRIGGER: G" + (events.Count > 0 ? events[events.Count - 1].group + 1 : 0) + " Preview now (activation " + schedule.Serial + ")";
                Dispatch(events);
            }
            else { TriggersRefused++; LastLabAction = "TRIGGER refused: " + why; }
        }

        /// <summary>PAUSE: freezes the hazard clock (no phase advance, no impacts). The player keeps moving.</summary>
        public bool LabPaused
        {
            get { return labPaused; }
            set { if (labPaused != value) { labPaused = value; LastLabAction = value ? "PAUSE" : "RESUME"; } }
        }

        /// <summary>STEP: (pauses the clock if running, then) advances to the next phase boundary in whole fixed steps. No impacts are evaluated for the skipped steps.</summary>
        public void LabStep()
        {
            if (!PieceActive) { LastLabAction = "STEP refused: hazard disarmed"; return; }
            if (!EnsureModel(false)) { LastLabAction = "STEP refused: " + invalidReason; return; }
            labPaused = true;
            events.Clear();
            int n = schedule.AdvanceToNextBoundary(events, 60000);
            Dispatch(events);
            LastLabAction = n == 0 ? "STEP: nothing scheduled (manual mode: use TRIGGER)" :
                "STEP +" + (n * dt).ToString("0.00", CultureInfo.InvariantCulture) + " s → " + LabPhase;
        }

        /// <summary>
        /// Seed (QA-H10-22, same contract as H09 / H15): setting it only stores the value and leaves the running cycle alone.
        /// It takes effect at the next full reset (lab R, selection switch, arm), when the order is rebuilt from
        /// System.Random(seed). <see cref="ActiveSeed"/> is the seed the running schedule was built from.
        /// </summary>
        public int LabSeed
        {
            get { return seed; }
            set
            {
                seed = value;
                LastLabAction = "SEED " + seed.ToString(CultureInfo.InvariantCulture) +
                                (schedule != null && schedule.Seed != seed ? " (applies at next Reset)" : "");
            }
        }

        /// <summary>The seed the running schedule uses (differs from <see cref="LabSeed"/> until the next Reset).</summary>
        public int ActiveSeed { get { return schedule != null ? schedule.Seed : seed; } }

        // ---- IHazardLabTunable (QA S03 major 4; design 04 §5) ----------------------------------------------------------

        List<LabTuningRow> tuningRows;

        /// <summary>
        /// Operator tuning rows. Bounds = the fields' [Range]. A set clamps, then re-runs every H10 rule
        /// (<see cref="ValidateConfiguration"/>); a value that breaks a rule is refused and the old value is kept
        /// (<see cref="LastLabAction"/> = "TUNE REFUSED …"). Timings apply from the next group start, pattern at the next Reset,
        /// severity and push values from the next impact.
        /// </summary>
        public IReadOnlyList<LabTuningRow> LabTuningRows
        {
            get
            {
                if (tuningRows != null) return tuningRows;
                const string nextGroup = "next group start", nextReset = "next Reset (R)", nextHit = "next impact";
                tuningRows = new List<LabTuningRow>
                {
                    EnumRow("H10.P19.severity", "Severity", new[] { "Medium", "Light" }, nextHit,
                            () => (float)severity, v => severity = (PulseFloorSeverity)v),
                    Row("H10.P04.preview", "Preview", "s", 0.5f, 2f, 0.05f, nextGroup, () => previewSeconds, v => previewSeconds = v),
                    Row("H10.P05.warning", "Warning", "s", 0.8f, 1.5f, 0.05f, nextGroup, () => warningSeconds, v => warningSeconds = v),
                    Row("H10.P06.active", "Active", "s", 0.7f, 1.0f, 0.05f, nextGroup, () => activeSeconds, v => activeSeconds = v),
                    Row("H10.P07.cooldown", "Cooldown", "s", 1.2f, 3f, 0.1f, nextGroup, () => cooldownSeconds, v => cooldownSeconds = v),
                    Row("H10.P08.stride", "Stride", "s", 1.6f, 3f, 0.1f, nextGroup, () => strideSeconds, v => strideSeconds = v),
                    Row("H10.P09.rest", "Rest beat", "s", 0f, 6f, 0.1f, nextGroup, () => restSeconds, v => restSeconds = v),
                    Row("H10.P10.firstDelay", "First-cycle delay", "s", 1f, 5f, 0.1f, "next Reset (R); before the first group: now",
                        () => firstDelaySeconds, v => firstDelaySeconds = v),
                    EnumRow("H10.P13.pattern", "Pattern", new[] { "L1 Stripes", "E1 Diagonal", "Custom" }, nextReset,
                            () => (float)pattern, v => pattern = (PulseFloorPattern)v),
                    Row("H10.P20.pushMax", "Light push max speed", "m/s", 4f, 8f, 0.25f, nextHit, () => lightPushMaxSpeed, v => lightPushMaxSpeed = v),
                    Row("H10.P20.pushMin", "Light push min speed", "m/s", 2f, 6f, 0.25f, nextHit, () => lightPushMinSpeed, v => lightPushMinSpeed = v),
                    Row("H10.P22.pushDamping", "Light push fade", "1/s", 3f, 12f, 0.25f, nextHit, () => lightPushDamping, v => lightPushDamping = v),
                };
                return tuningRows;
            }
        }

        LabTuningRow Row(string id, string label, string unit, float min, float max, float step, string applies, Func<float> get, Action<float> raw)
        {
            var row = new LabTuningRow { id = id, label = label, unit = unit, min = min, max = max, step = step, get = get, applies = applies };
            row.set = v => TuneSet(id, Mathf.Clamp(v, min, max), get, raw, applies);
            return row;
        }

        LabTuningRow EnumRow(string id, string label, string[] options, string applies, Func<float> get, Action<float> raw)
        {
            var row = new LabTuningRow { id = id, label = label, unit = "", min = 0f, max = options.Length - 1, step = 1f, get = get, options = options, applies = applies };
            row.set = v => TuneSet(id, Mathf.Clamp(Mathf.Round(v), 0f, options.Length - 1), get, raw, applies);
            return row;
        }

        /// <summary>Writes a candidate value, re-validates the whole configuration, and restores the old value if any rule breaks.</summary>
        void TuneSet(string id, float value, Func<float> get, Action<float> raw, string applies)
        {
            float old = get();
            if (Mathf.Approximately(old, value)) return;
            raw(value);
            string problem = ValidateConfiguration();
            if (problem == null && lightPushMinSpeed > lightPushMaxSpeed) problem = "Light push min speed above max speed";
            var inv = CultureInfo.InvariantCulture;
            if (problem != null)
            {
                raw(old);
                LastLabAction = "TUNE REFUSED " + id + " " + value.ToString("0.###", inv) + " (kept " + old.ToString("0.###", inv) + "): " + problem;
                return;
            }
            LastLabAction = "TUNE " + id + " " + old.ToString("0.###", inv) + "→" + value.ToString("0.###", inv) + " (applies: " + applies + ")";
        }

        public int LabCycleIndex { get { return schedule != null ? schedule.CycleIndex : 0; } }

        public string LabPhase
        {
            get
            {
                if (!IsValid) return "INVALID: " + invalidReason;
                if (!PieceActive) return "Off";
                PulseFloorActivation best = default(PulseFloorActivation);
                int rank = -1;
                foreach (var a in schedule.Live)
                {
                    var p = a.PhaseAt(schedule.Tick);
                    int k = p == PulseFloorPhase.Active ? 4 : p == PulseFloorPhase.Warning ? 3 : p == PulseFloorPhase.Preview ? 2 : 1;
                    if (k > rank) { rank = k; best = a; }
                }
                if (rank < 0) return schedule.StepsStarted == 0 ? (autoRun ? "Idle (first delay)" : "Idle (manual)") : "Idle (rest)";
                return "G" + (best.group + 1) + " " + best.PhaseAt(schedule.Tick) + " (activation " + best.serial + ")";
            }
        }

        public float LabPhaseRemaining { get { return schedule != null && IsValid ? schedule.TicksToNextBoundary() * dt : 0f; } }

        /// <summary>One-line status for the lab panel.</summary>
        public string LabStatusLine
        {
            get
            {
                return LabPhase + " · " + LabPhaseRemaining.ToString("0.00", CultureInfo.InvariantCulture) + " s · cycle " + LabCycleIndex +
                       " · seed " + ActiveSeed + (ActiveSeed != seed ? " (next Reset: " + seed + ")" : "") + (labPaused ? " · PAUSED" : "") + " · " + severity + " · hits " + ImpactsWithEffect +
                       (DuplicatesReported > 0 ? " · duplicates " + DuplicatesReported : "");
            }
        }

        // ---- composition / cannon-lane API --------------------------------------------------------------------------

        /// <summary>Group index (0-based) of a cell, −1 = no tile (blocked or outside).</summary>
        public int GroupAt(int row, int col) { return grid != null ? grid.GroupOf(row, col) : -1; }

        public PulseFloorPhase GroupPhase(int group) { return IsValid && PieceActive ? schedule.GroupPhase(group) : PulseFloorPhase.Idle; }

        /// <summary>The group in Warning or Active now, or −1.</summary>
        public int HotGroup { get { return IsValid && PieceActive ? schedule.HotGroup() : -1; } }

        public Vector3 CellCenterWorld(int row, int col)
        {
            double x, z;
            grid.CellCenter(row, col, out x, out z);
            return transform.TransformPoint(new Vector3((float)x, 0f, (float)z));
        }

        public bool TryCellAtWorld(Vector3 world, out int row, out int col)
        {
            row = col = -1;
            if (grid == null) return false;
            var l = transform.InverseTransformPoint(world);
            return grid.TryCellAt(l.x, l.z, out row, out col);
        }

        /// <summary>
        /// True when the cell is a tile that will NOT be dangerous (Warning or Active; plus Preview if asked) at any moment in the next
        /// <paramref name="seconds"/>. Prediction = the deterministic schedule with no operator pause / trigger / step / tuning change.
        /// A disarmed floor is safe everywhere. Blocked cells are never "safe tiles".
        /// </summary>
        public bool IsCellSafeFor(int row, int col, float seconds, bool includePreview = false)
        {
            if (grid == null || !grid.IsTile(row, col)) return false;
            if (!IsValid || !PieceActive) return true;
            var danger = new bool[grid.GroupCount];
            schedule.Forecast(Mathf.Max(0, Mathf.CeilToInt(seconds / dt)), includePreview, danger);
            return !danger[grid.GroupOf(row, col)];
        }

        /// <summary>Fills <paramref name="into"/> with every tile safe for the next <paramref name="seconds"/> (x = column, y = row). Returns the count.</summary>
        public int GetCellsSafeFor(float seconds, List<Vector2Int> into, bool includePreview = false)
        {
            if (grid == null) return 0;
            var danger = new bool[grid.GroupCount];
            if (IsValid && PieceActive) schedule.Forecast(Mathf.Max(0, Mathf.CeilToInt(seconds / dt)), includePreview, danger);
            int n = 0;
            for (int r = 0; r < grid.Rows; r++)
                for (int c = 0; c < grid.Columns; c++)
                {
                    int g = grid.GroupOf(r, c);
                    if (g >= 0 && !danger[g]) { into.Add(new Vector2Int(c, r)); n++; }
                }
            return n;
        }

        /// <summary>
        /// The next window (within the horizon) in which no group is hot and that lasts at least <paramref name="minSeconds"/>
        /// (e.g. a cannon telegraph + flight): when it starts and how long it lasts (s). Same prediction caveat as <see cref="IsCellSafeFor"/>.
        /// </summary>
        public bool TryGetNextQuietWindow(float horizonSeconds, out float startsIn, out float length, float minSeconds = 0f)
        {
            startsIn = 0f; length = horizonSeconds;
            if (!IsValid || !PieceActive) return true;
            int s, l;
            bool ok = schedule.NextQuietWindow(Mathf.Max(1, Mathf.CeilToInt(horizonSeconds / dt)), out s, out l,
                                               Mathf.Max(1, Mathf.CeilToInt(minSeconds / dt)));
            startsIn = ok ? s * dt : 0f;
            length = ok ? l * dt : 0f;
            return ok;
        }

        /// <summary>Guaranteed number of the named cells (e.g. the cannon's shadow tiles) that are non-hot at every instant.</summary>
        public int MinSafeAmong(IList<string> cellNames) { return grid != null ? PulseFloorRoutes.MinSafeAmong(grid, cellNames) : 0; }

        /// <summary>Configured quiet window per cycle (s) = stride + rest − Warning − Active. EXP-01 cannon beat budget.</summary>
        public float CycleQuietSeconds { get { return (float)PulseFloorRules.CycleQuietSeconds(timingsApplied, dt); } }

        /// <summary>Applies the EXP-01 package preset timing for a pattern (L1: stride 2.4 / rest 3.6; E1: 2.0 / 4.0). Takes effect at the next Reset.</summary>
        public void ApplyPatternPreset(PulseFloorPattern p)
        {
            pattern = p;
            if (p == PulseFloorPattern.E1_Diagonal) { strideSeconds = 2.0f; restSeconds = 4.0f; }
            else { strideSeconds = 2.4f; restSeconds = 3.6f; }
        }

        public override string ValidateConfiguration()
        {
            string err;
            var g = PulseFloorGrid.Create(pattern, columns, rows, tileSize, blockedCells, customRows, out err);
            if (g == null) return "H10 grid: " + err;
            float step = Time.fixedDeltaTime > 0f ? Time.fixedDeltaTime : 0.02f;
            var t = PulseFloorTimings.FromSeconds(previewSeconds, warningSeconds, activeSeconds, cooldownSeconds, strideSeconds, restSeconds, firstDelaySeconds, step);
            var e = new List<string>();
            var a = Assumptions(); a.fixedStep = step;
            return PulseFloorRules.Validate(g, t, HitGeometry(), a, e, null) ? null : "H10: " + string.Join("; ", e.ToArray());
        }

        void OnDrawGizmosSelected()
        {
            string err;
            var g = grid ?? PulseFloorGrid.Create(pattern, columns, rows, tileSize, blockedCells, customRows, out err);
            if (g == null) return;
            Gizmos.matrix = transform.localToWorldMatrix;
            int hot = Application.isPlaying ? HotGroup : -1;
            float T = (float)g.TileSize;
            for (int r = 0; r < g.Rows; r++)
                for (int c = 0; c < g.Columns; c++)
                {
                    double x, z;
                    g.CellCenter(r, c, out x, out z);
                    int grp = g.GroupOf(r, c);
                    var centre = new Vector3((float)x, hitSlabHeight * 0.5f, (float)z);
                    if (grp < 0) { Gizmos.color = Color.gray; Gizmos.DrawWireCube(new Vector3((float)x, 1f, (float)z), new Vector3(T, 2f, T)); continue; }
                    Gizmos.color = grp == hot ? new Color(1f, 0.2f, 0.2f, 0.9f) : Color.HSVToRGB(0.55f + 0.12f * grp, 0.5f, 0.9f);
                    Gizmos.DrawWireCube(centre, new Vector3(T - 2f * seamInset, hitSlabHeight, T - 2f * seamInset));
                }
        }
    }
}
