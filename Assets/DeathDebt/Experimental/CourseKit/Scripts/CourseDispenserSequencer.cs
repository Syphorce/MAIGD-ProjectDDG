using UnityEngine;

namespace DeathDebt.Experimental.CourseKit
{
    /// <summary>
    /// GP-DISPENSER-SEQUENCER (TNC PT-04b, HCD decision 2026-11-18): makes two or more box dispensers in one lane take turns,
    /// A, B, A, B ..., with <see cref="gapSeconds"/> between one actual release and the next. It owns the cadence only; every
    /// dispenser still owns its own warning, descent, obstruction check, cube pool and impacts (<see cref="CourseTumblerSpawner"/>).
    ///
    /// Obstruction: if the dispenser holding the turn finds its release volume occupied, it retries at its own Postpone Seconds
    /// and the other dispenser waits. When the release finally happens the schedule continues Gap seconds after it, so the pair
    /// never fires together, never bursts to catch up, and never breaks the A/B order. The same applies while a dispenser still
    /// has Max Alive cubes rolling. See <see cref="CourseAlternatingCadence"/>.
    ///
    /// Works under a <see cref="CourseRun"/> (course clock, paused/reset with the course) and without one (standalone clock),
    /// like every <see cref="CoursePiece"/>. Disable this component to give each dispenser its own interval back.
    /// </summary>
    [DefaultExecutionOrder(-5)]   // before the dispensers (0), so a turn handed out this frame starts its warning this frame
    public sealed class CourseDispenserSequencer : CoursePiece
    {
        [Tooltip("Dispensers in turn order (A first). Each must be a CourseTumblerSpawner, normally a GP_BoxDispenser instance.")]
        public CourseTumblerSpawner[] dispensers;

        [Header("Cadence - TEMP")]
        [Tooltip("Seconds from one actual release to the next one (the other dispenser). HCD initial value 3. Must be at least the " +
                 "dispensers' Warning Seconds. Safe range 2-8.")]
        public float gapSeconds = 3f;
        [Tooltip("Seconds after the course clock (re)starts before dispenser A's first warning. Safe range 0-10.")]
        public float firstWarningDelay = 2f;

        CourseAlternatingCadence cadence;
        float lastClock;
        bool restartPending = true;
        bool attached;

        // ---- QA ------------------------------------------------------------------------------------
        /// <summary>Index into <see cref="dispensers"/> that has (or will next get) the turn.</summary>
        public int Turn { get { return cadence != null ? cadence.Turn : 0; } }
        public bool InTurn { get { return cadence != null && cadence.InTurn; } }
        public int TurnsStarted { get { return cadence != null ? cadence.TurnsStarted : 0; } }
        public int TurnsCompleted { get { return cadence != null ? cadence.TurnsCompleted : 0; } }
        /// <summary>Turns that ended without a cube (pool exhausted).</summary>
        public int TurnsWithoutRelease { get; private set; }
        public float NextWarningAt { get { return cadence != null ? cadence.NextWarningAt : float.PositiveInfinity; } }
        public float LastReleaseAt { get { return cadence != null ? cadence.LastReleaseAt : float.NegativeInfinity; } }
        /// <summary>Releases out of turn order (a dispenser that did not hold the turn). Must stay 0.</summary>
        public int OrderViolations { get; private set; }

        void OnEnable() { Attach(); }

        void OnDisable() { Detach(); }

        protected override void OnCourseInitialize() { Attach(); restartPending = true; }

        protected override void OnCourseReset(CourseResetScope scope)
        {
            CancelAll();
            restartPending = true;
            if (scope == CourseResetScope.FullRestart) { TurnsWithoutRelease = 0; OrderViolations = 0; }
        }

        protected override void OnCourseActiveChanged(bool active)
        {
            // The dispensers stop themselves when deactivated; the turn order starts over with A when the course runs again.
            if (!active) CancelAll();
            restartPending = true;
        }

        void Attach()
        {
            if (attached || !isActiveAndEnabled || dispensers == null) return;
            for (int i = 0; i < dispensers.Length; i++) if (dispensers[i] != null) dispensers[i].SetSequencer(this);
            attached = true;
            restartPending = true;
        }

        void Detach()
        {
            if (!attached) return;
            if (dispensers != null)
                for (int i = 0; i < dispensers.Length; i++)
                    if (dispensers[i] != null && dispensers[i].Sequenced) { dispensers[i].CancelTurn(); dispensers[i].SetSequencer(null); }
            attached = false;
        }

        void CancelAll()
        {
            if (dispensers == null) return;
            for (int i = 0; i < dispensers.Length; i++) if (dispensers[i] != null) dispensers[i].CancelTurn();
        }

        float WarningOf(int i)
        {
            var d = dispensers != null && i >= 0 && i < dispensers.Length ? dispensers[i] : null;
            return d != null ? Mathf.Max(0f, d.warningSeconds) : 0f;
        }

        void Update()
        {
            if (!PieceActive || dispensers == null || dispensers.Length == 0) return;
            if (!attached) Attach();
            float t = PieceTime;
            if (t < lastClock - 1e-4f) { CancelAll(); restartPending = true; }   // clock went backwards: a reset we did not see
            lastClock = t;

            if (cadence == null) cadence = new CourseAlternatingCadence(dispensers.Length, gapSeconds, WarningOf(0), firstWarningDelay);
            if (restartPending)
            {
                cadence.Configure(dispensers.Length, gapSeconds, WarningOf(0), firstWarningDelay);
                cadence.Restart(t);
                restartPending = false;
            }
            if (!cadence.ShouldStartTurn(t)) return;

            int i = cadence.Turn;
            var d = dispensers[i];
            if (d == null || !d.isActiveAndEnabled || !d.PieceActive)
            {
                // A missing or disabled dispenser forfeits its turn: the order continues with the next one.
                cadence.TurnStarted();
                TurnsWithoutRelease++;
                cadence.TurnAbandoned(t);
                return;
            }
            // Each dispenser may have its own warning length; the gap is always measured release to release.
            cadence.Configure(dispensers.Length, gapSeconds, WarningOf(i), firstWarningDelay);
            cadence.TurnStarted();
            d.RequestTurn();
        }

        /// <summary>Called by a dispenser when its turn ends: with a cube (released) or without (pool exhausted).</summary>
        internal void NotifyTurnEnded(CourseTumblerSpawner who, float time, bool released)
        {
            if (cadence == null || !cadence.InTurn || dispensers == null) { OrderViolations++; return; }
            if (dispensers[cadence.Turn] != who) { OrderViolations++; return; }
            if (released)
            {
                // The next dispenser's warning length decides when its warning starts.
                int next = (cadence.Turn + 1) % dispensers.Length;
                cadence.Configure(dispensers.Length, gapSeconds, WarningOf(next), firstWarningDelay);
                cadence.TurnReleased(time);
            }
            else
            {
                TurnsWithoutRelease++;
                cadence.TurnAbandoned(time);
            }
        }

        public override string ValidateConfiguration()
        {
            if (dispensers == null || dispensers.Length < 2) return "dispenser sequencer needs at least two dispensers";
            for (int i = 0; i < dispensers.Length; i++)
            {
                if (dispensers[i] == null) return "dispenser sequencer entry " + (i + 1) + " is empty";
                for (int j = 0; j < i; j++) if (dispensers[j] == dispensers[i]) return "dispenser sequencer lists " + dispensers[i].name + " twice";
                if (gapSeconds < dispensers[i].warningSeconds)
                    return "dispenser sequencer gapSeconds (" + gapSeconds + ") is shorter than " + dispensers[i].name + "'s warning";
            }
            if (firstWarningDelay < 0f) return "dispenser sequencer firstWarningDelay must be >= 0";
            return null;
        }
    }
}
