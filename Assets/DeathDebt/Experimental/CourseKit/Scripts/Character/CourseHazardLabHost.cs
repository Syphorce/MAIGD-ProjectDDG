using System.Text;
using UnityEngine;

namespace DeathDebt.Experimental.CourseKit
{
    /// <summary>
    /// TNC PT-04b: runs course pieces (normally one GP_BoxDispenser) inside the Hazard Lab, where there is no CourseRun.
    /// Put it on a parent of the pieces. It stands in for the CourseRun's lifecycle and uses the lab's existing controls:
    /// - <b>Activation:</b> the lab panel (Cannons tab, PLACED HAZARDS: On / Off). <see cref="armedOnStart"/> sets the first state.
    /// - <b>Reset / cleanup:</b> every lab Reset (R, panel RESET, Replay, station change, external restart) resets the pieces:
    ///   rolling boxes are removed, warnings hidden, the schedule restarts from its first delay. Off also removes everything.
    /// - <b>Pause:</b> the scene's PauseController stops time; the pieces' standalone clock and the boxes' physics stop with it.
    /// Required scene connections (no hidden course dependencies): the boxes hit only a collider whose parents have a
    /// <see cref="CourseActor"/>. In the lab that is the player, with a CourseActor (motor, Health, ruleset) and a
    /// <see cref="CourseRagdollBridge"/> with Use Reaction Profile ON, so the lab panel keeps owning the knockdown settings.
    /// <para><b>TNC-LEP-003 Gate 2 (design 04 §2.4 X4):</b> with a non-empty <see cref="selectionId"/> the host is also an exclusive
    /// experiment selection (<see cref="IHazardLabSelectable"/>): the lab's EXPERIMENTS tab selects it, its
    /// <see cref="packageRoots"/> (module / solo fixture geometry) exist only while selected, its hazard pieces arm per mode, and
    /// its optional <see cref="run"/> is an EXTERNALLY OWNED CourseRun (checkpoints, nonlethal falls; HCD B-4) that never takes
    /// the lab's R key, spawn point, Health or input. While selected, lethal course hits end in the lab's Dead state (B-5) and the
    /// lab's Immune preset also ignores this package's course impacts (B-2 target, lab-only). An empty selection id = the
    /// PT-04b behaviour above, unchanged.</para>
    /// </summary>
    [DefaultExecutionOrder(-60)]
    public sealed class CourseHazardLabHost : MonoBehaviour, IHazardLabSelectable
    {
        [Tooltip("Name in the lab panel.")]
        public string label = "Box dispenser";
        [Tooltip("On: the pieces run as soon as the scene starts. Off: they wait for the panel's On button.")]
        public bool armedOnStart = false;
        [Tooltip("Optional: the player's CourseActor, for the panel status line (hits taken, damage). Found in the scene if empty.")]
        public CourseActor target;
        [Tooltip("Lab-only props that exist only while the hazard is armed (e.g. the 45 deg test ramp). Off = removed, so the lab's " +
                 "physics scene is exactly as before PT-04b while the dispenser is off.")]
        public GameObject[] armedOnlyObjects = new GameObject[0];

        [Header("TNC-LEP-003 experiment selection (empty Selection Id = PT-04b behaviour, unchanged)")]
        [Tooltip("e.g. EXP-02_CompressionRun_Config. Empty: this host is a plain external hazard, never an experiment selection.")]
        public string selectionId = "";
        public string selectionVersion = "0.1.0-draft";
        public LabMode mode = LabMode.HazardSolo;
        [Tooltip("Module / solo-fixture geometry, saved INACTIVE: active only while this package is selected.")]
        public GameObject[] packageRoots = new GameObject[0];
        [Tooltip("Hazard pieces of this package (searched for CoursePieces). Empty: every CoursePiece under this host that the run does not own.")]
        public Transform[] hazardRoots = new Transform[0];
        [Tooltip("Optional externally owned CourseRun (checkpoints, nonlethal fall). Its GameObject must be saved INACTIVE.")]
        public CourseRun run;
        [Tooltip("Transit anchor on PERMANENT lab geometry (used while packages swap).")]
        public Transform safeAnchor;
        [Tooltip("Where the player starts in this package (also R and the Composition auto-reset).")]
        public Transform startAnchor;
        public Transform observerAnchor;
        [Tooltip("HCD B-1: Movement_V2 for every experiment configuration.")]
        public MovementFeelProfile movementProfile;
        [Tooltip("Composition: seconds the defeat is shown before the automatic reset (HCD B-5). TEMP.")]
        [Min(0.5f)] public float defeatAutoResetSeconds = 3f;

        CoursePiece[] pieces = new CoursePiece[0];
        bool armed;
        bool initialised;
        bool selected;
        int resets;
        CourseRagdollBridge bridge;

        public string LabLabel { get { return IsSelection ? selectionId : label; } }
        public bool LabArmed { get { return armed; } }
        /// <summary>Lab resets received (QA).</summary>
        public int Resets { get { return resets; } }
        public int Selections { get; private set; }
        public int Deselections { get; private set; }

        bool IsSelection { get { return !string.IsNullOrEmpty(selectionId); } }

        // ---- IHazardLabSelectable ----
        public string SelectionId { get { return selectionId; } }
        public string SelectionVersion { get { return selectionVersion; } }
        public LabMode Mode { get { return mode; } }
        public Transform SafeAnchor { get { return safeAnchor; } }
        public Transform StartAnchor { get { return startAnchor; } }
        public Transform ObserverAnchor { get { return observerAnchor; } }
        public MovementFeelProfile MovementProfile { get { return movementProfile; } }
        public float DefeatAutoResetSeconds { get { return defeatAutoResetSeconds; } }
        public bool IsSelected { get { return selected; } }

        void Awake()
        {
            // A-PF-10: the run is handed to the lab BEFORE its first Start, so it never takes R, the map, the spawn point or Health.
            if (IsSelection && run != null) run.SetExternalOwner(true);
        }

        void OnEnable()
        {
            HazardLabExternalHazards.Register(this);
            if (initialised) SetLabArmed(armed);
        }

        void Start() { EnsureInitialised(); }

        // TNC-LEP-003 (QA G2 D8): a selection may be requested before this host's Start; initialise on demand so the
        // bridge (B-5) and the pieces are known before OnSelected runs.
        void EnsureInitialised()
        {
            if (initialised) return;
            pieces = CollectHazardPieces();
            if (target == null) target = FindAnyObjectByType<CourseActor>();
            if (target == null)
                Debug.LogWarning("[CourseKit] " + name + ": no CourseActor in the scene. The dispenser's boxes will fall and roll but hit nobody. " +
                                 "Add a CourseActor (+ CourseRagdollBridge with Use Reaction Profile) to the lab player.", this);
            if (target != null) bridge = target.GetComponent<CourseRagdollBridge>();
            for (int i = 0; i < pieces.Length; i++) if (pieces[i] != null) pieces[i].CourseInitialize(null);
            initialised = true;
            armed = IsSelection ? false : armedOnStart;   // a selection never runs before it is selected
            if (IsSelection) SetRoots(false);
            ResetPieces();
            SetActive(armed);
        }

        CoursePiece[] CollectHazardPieces()
        {
            if (!IsSelection) return GetComponentsInChildren<CoursePiece>(true);
            var list = new System.Collections.Generic.List<CoursePiece>();
            if (hazardRoots != null && hazardRoots.Length > 0)
            {
                foreach (var r in hazardRoots) if (r != null) list.AddRange(r.GetComponentsInChildren<CoursePiece>(true));
            }
            else
            {
                foreach (var p in GetComponentsInChildren<CoursePiece>(true)) if (!OwnedByRun(p)) list.Add(p);
            }
            return list.ToArray();
        }

        bool OwnedByRun(CoursePiece p)
        {
            if (run == null || run.pieceRoots == null) return false;
            foreach (var r in run.pieceRoots) if (r != null && p.transform.IsChildOf(r)) return true;
            return false;
        }

        void OnDisable()
        {
            HazardLabExternalHazards.Unregister(this);
            // Cleanup: leaving the lab (or disabling this object) removes every box; the pieces stop.
            if (initialised) SetActive(false);
            if (selected) Deselect("host disabled");
        }

        public void SetLabArmed(bool on)
        {
            if (on && IsSelection && !selected) on = false;   // a package that is not selected cannot run
            armed = on;
            if (!initialised) return;
            ResetPieces();      // a fresh schedule from the first delay each time it is switched on; Off clears the boxes
            SetActive(on);
        }

        public void OnLabReset(string why)
        {
            resets++;
            if (!initialised) return;
            ResetPieces();
            SetActive(armed);
            // TNC-LEP-003: R inside a selection restarts its course quietly (checkpoint 1, results cleared; no teleport, no Health).
            if (selected && run != null)
            {
                if (target != null) target.SetMovementLocked(false);   // leak L1: unlock BEFORE the disarm
                run.Disarm();
                run.ArmOfficial();
            }
        }

        // ---- selection ----

        public void OnSelected(string why)
        {
            if (!IsSelection) return;
            EnsureInitialised();
            selected = true;
            Selections++;
            SetRoots(true);
            if (run != null)
            {
                if (target != null) target.SetMovementLocked(false);
                if (!run.gameObject.activeSelf) run.gameObject.SetActive(true);
                run.ArmOfficial();
            }
            if (bridge != null) bridge.LethalHitEndsInDead = true;    // B-5: a lethal course hit ends in the lab's Dead state
            if (target != null) target.ResetCounters();
            // Hazards stay off here: the lab arms a Composition only after the player is at the start and the isolation
            // checks passed (QA G2 D8: no hit during the S9 settle). Solo waits for the panel.
            SetLabArmed(false);
        }

        public void OnDeselected(string why) { Deselect(why); }

        void Deselect(string why)
        {
            if (!selected) return;
            // QA G2 D2: the lab-only flags are cleared FIRST, so a failure in the teardown below can never leave them set.
            if (bridge != null) bridge.LethalHitEndsInDead = false;
            if (target != null) target.LabImmune = false;
            selected = false;
            Deselections++;
            try
            {
                SetLabArmed(false);
                if (run != null)
                {
                    if (target != null) target.SetMovementLocked(false);   // leak L1
                    run.Disarm();
                    if (run.gameObject.activeSelf) run.gameObject.SetActive(false);
                }
                if (target != null) target.ResetCounters();
            }
            finally { SetRoots(false); }
        }

        public void ApplyLabPolicy(bool labImmune)
        {
            if (target != null) target.LabImmune = selected && labImmune;
        }

        public bool VerifyIsolation(StringBuilder report)
        {
            if (!IsSelection) return true;
            bool ok = true;
            int rootsWrong = 0;
            if (packageRoots != null) foreach (var r in packageRoots) if (r != null && r.activeInHierarchy != selected) rootsWrong++;
            ok &= rootsWrong == 0;
            report.AppendLine((rootsWrong == 0 ? "PASS " : "FAIL ") + $"I1 {selectionId}: package roots {(selected ? "active" : "inactive")} (wrong: {rootsWrong})");
            if (!selected)
            {
                ok &= !armed;
                report.AppendLine((!armed ? "PASS " : "FAIL ") + $"I2 {selectionId}: not selected, hazards armed={armed}");
            }
            if (run != null)
            {
                bool runOk = selected ? run.isActiveAndEnabled && run.ExternallyOwned && run.Armed && !run.HasResult && run.FallCount == 0
                                      : !run.Armed && !run.isActiveAndEnabled;
                ok &= runOk;
                report.AppendLine((runOk ? "PASS " : "FAIL ") + $"I5/I6 {selectionId}: run active={run.isActiveAndEnabled} external={run.ExternallyOwned} armed={run.Armed} result={run.HasResult} falls={run.FallCount}");
            }
            return ok;
        }

        void SetRoots(bool on)
        {
            if (packageRoots == null) return;
            for (int i = 0; i < packageRoots.Length; i++)
                if (packageRoots[i] != null && packageRoots[i].activeSelf != on) packageRoots[i].SetActive(on);
        }

        void ResetPieces()
        {
            for (int i = 0; i < pieces.Length; i++) if (pieces[i] != null) pieces[i].CourseReset(CourseResetScope.FullRestart);
        }

        void SetActive(bool on)
        {
            if (armedOnlyObjects != null)
                for (int i = 0; i < armedOnlyObjects.Length; i++)
                    if (armedOnlyObjects[i] != null && armedOnlyObjects[i].activeSelf != on) armedOnlyObjects[i].SetActive(on);
            for (int i = 0; i < pieces.Length; i++) if (pieces[i] != null) pieces[i].CourseSetActive(on);
        }

        public string LabStatus
        {
            get
            {
                var sb = new StringBuilder();
                if (IsSelection) sb.Append(selected ? "SELECTED · " : "not selected · ");
                sb.Append(armed ? "ON" : "off");
                for (int i = 0; i < pieces.Length; i++)
                {
                    var s = pieces[i] as CourseTumblerSpawner;
                    if (s == null) continue;
                    sb.Append(" · released ").Append(s.Spawned).Append(", rolling ").Append(s.Alive);
                    if (s.WarningActive) sb.Append(", WARNING");
                    if (s.Postponed > 0) sb.Append(", postponed ").Append(s.Postponed);
                }
                for (int i = 0; i < pieces.Length; i++)
                {
                    var st = pieces[i] as IHazardLabSteppable;      // S03 hazards (H09/H10/H15, cannon): one phase line each
                    if (st != null) sb.Append(" · ").Append(st.LabHazardName).Append(' ').Append(st.LabPhase);
                }
                if (IsSelection && run != null && selected)
                    sb.Append(" · course ").Append(run.State).Append(", falls ").Append(run.FallCount);
                if (target != null)
                {
                    sb.Append(" · player: ").Append(target.RagdollsStarted).Append(" knockdowns, ").Append(target.DamageDealt).Append(" HP");
                    if (IsSelection && selected && (target.DuplicateHitsIgnored > 0 || target.LabImmuneIgnored > 0))
                        sb.Append(" · duplicates ignored ").Append(target.DuplicateHitsIgnored).Append(", immune ignored ").Append(target.LabImmuneIgnored);
                }
                return sb.ToString();
            }
        }
    }
}
