using System;

namespace DeathDebt.Experimental.CourseKit.Hazards
{
    /// <summary>
    /// TNC-LEP-003 S03 H09 Piston Crusher: the phases of one piston gate. <see cref="Off"/> = disarmed (heads parked
    /// retracted, clock stopped). <see cref="Idle"/> is used both for the initial delay after a reset (before the first
    /// Warning) and for the rest at the end of every cycle. One cycle = Warning → Advance → Dwell → Retract → Idle.
    /// </summary>
    public enum PistonPhase { Off = 0, Idle = 1, Warning = 2, Advance = 3, Dwell = 4, Retract = 5 }

    /// <summary>
    /// Phase lengths in WHOLE fixed physics steps (design 04 §2.2: "schedule in whole fixed steps"). Engine-free: the
    /// runtime converts its seconds with <see cref="FromSeconds"/> using Time.fixedDeltaTime.
    /// </summary>
    public struct PistonTimings
    {
        public int warningSteps;
        public int advanceSteps;
        public int dwellSteps;
        public int retractSteps;
        public int idleSteps;
        /// <summary>Idle before the FIRST Warning after a reset (gate offset in a module). 0 = Warning starts at once.</summary>
        public int initialDelaySteps;
        /// <summary>Optional seeded extra Idle per cycle, 0..this value (inclusive). 0 = fully periodic (default).</summary>
        public int idleJitterMaxSteps;

        /// <summary>Steps of one cycle without jitter.</summary>
        public int CycleSteps { get { return warningSteps + advanceSteps + dwellSteps + retractSteps + idleSteps; } }

        /// <summary>Seconds → whole steps, rounded half up, never below <paramref name="min"/>.</summary>
        public static int ToSteps(double seconds, double fixedDt, int min)
        {
            if (!(fixedDt > 0) || double.IsNaN(seconds) || double.IsInfinity(seconds)) return min;
            int n = (int)Math.Floor(seconds / fixedDt + 0.5);
            return n < min ? min : n;
        }

        public static PistonTimings FromSeconds(double warning, double advance, double dwell, double retract, double idle,
                                                double initialDelay, double idleJitterMax, double fixedDt)
        {
            return new PistonTimings
            {
                warningSteps = ToSteps(warning, fixedDt, 1),
                advanceSteps = ToSteps(advance, fixedDt, 1),
                dwellSteps = ToSteps(dwell, fixedDt, 1),
                retractSteps = ToSteps(retract, fixedDt, 1),
                idleSteps = ToSteps(idle, fixedDt, 1),
                initialDelaySteps = ToSteps(initialDelay, fixedDt, 0),
                idleJitterMaxSteps = ToSteps(idleJitterMax, fixedDt, 0),
            };
        }

        /// <summary>Every phase at least one step; delay and jitter not negative.</summary>
        public PistonTimings Sanitized()
        {
            var t = this;
            if (t.warningSteps < 1) t.warningSteps = 1;
            if (t.advanceSteps < 1) t.advanceSteps = 1;
            if (t.dwellSteps < 1) t.dwellSteps = 1;
            if (t.retractSteps < 1) t.retractSteps = 1;
            if (t.idleSteps < 1) t.idleSteps = 1;
            if (t.initialDelaySteps < 0) t.initialDelaySteps = 0;
            if (t.idleJitterMaxSteps < 0) t.idleJitterMaxSteps = 0;
            return t;
        }
    }

    /// <summary>
    /// Deterministic phase machine for one H09 gate (all pistons of a gate share it, so a jaw pair always closes in
    /// lock-step). Advanced ONLY by <see cref="Step"/> (one call = one fixed physics step), so the same timings + seed always
    /// give the same phase sequence, independent of frame rate. A reset returns to phase 0 / cycle 0 with the same seed.
    /// Timing edits (<see cref="SetTimings"/>) take effect at the next phase entry, so a cycle never mixes two lengths of
    /// the same phase (design 04 §5.3).
    /// </summary>
    public sealed class PistonCycleMachine
    {
        /// <summary>Idle length used while waiting for a manual trigger (no auto repeat).</summary>
        public const int WaitForever = int.MaxValue;

        PistonTimings timings;
        PistonTimings pending;
        bool hasPending;
        Random rng;
        int seed;

        public PistonPhase Phase { get; private set; } = PistonPhase.Off;
        /// <summary>Steps already spent in the current phase (0 on entry).</summary>
        public int StepInPhase { get; private set; }
        /// <summary>Length of the current phase in steps (<see cref="WaitForever"/> = Idle waiting for a trigger).</summary>
        public int PhaseSteps { get; private set; }
        /// <summary>Warnings started since the last reset (0 before the first one).</summary>
        public int CyclesStarted { get; private set; }
        /// <summary>0-based index of the current (or last) cycle since the last reset.</summary>
        public int CycleIndex { get { return CyclesStarted > 0 ? CyclesStarted - 1 : 0; } }
        /// <summary>Fixed steps simulated since the last reset.</summary>
        public long StepsSinceReset { get; private set; }
        /// <summary>True: Idle at the end of a cycle starts the next Warning. False: wait in Idle for <see cref="Trigger"/>.</summary>
        public bool AutoRepeat { get; set; } = true;
        public int Seed { get { return seed; } }
        public PistonTimings Timings { get { return timings; } }

        /// <summary>Steps until the current phase ends (<see cref="WaitForever"/> while waiting; 0 while Off).</summary>
        public int RemainingSteps
        {
            get
            {
                if (Phase == PistonPhase.Off) return 0;
                if (PhaseSteps == WaitForever) return WaitForever;
                return PhaseSteps - StepInPhase;
            }
        }

        /// <summary>Phase 0 of cycle 0. Builds the seeded generator again, so the jitter table repeats exactly.</summary>
        public void Reset(PistonTimings t, int seedValue, bool autoRepeat)
        {
            timings = t.Sanitized();
            hasPending = false;
            seed = seedValue;
            rng = new Random(seedValue);
            AutoRepeat = autoRepeat;
            CyclesStarted = 0;
            StepsSinceReset = 0;
            if (timings.initialDelaySteps > 0) Enter(PistonPhase.Idle, timings.initialDelaySteps);
            else EnterWarning();
        }

        /// <summary>Disarm: clock stopped, nothing scheduled.</summary>
        public void Stop()
        {
            Phase = PistonPhase.Off;
            StepInPhase = 0;
            PhaseSteps = 0;
        }

        public void SetTimings(PistonTimings t)
        {
            pending = t.Sanitized();
            hasPending = true;
        }

        /// <summary>
        /// Starts a Warning now, from Idle (initial delay, end-of-cycle rest, or waiting). Refused (false) mid-cycle or Off:
        /// the caller decides how to leave Off (see the runtime's manual one-shot).
        /// </summary>
        public bool Trigger()
        {
            if (Phase != PistonPhase.Idle) return false;
            EnterWarning();
            return true;
        }

        /// <summary>
        /// One fixed step. Returns true when a NEW phase was entered by this step (the new phase is <see cref="Phase"/>).
        /// Off never advances.
        /// </summary>
        public bool Step()
        {
            if (Phase == PistonPhase.Off) return false;
            StepsSinceReset++;
            if (PhaseSteps == WaitForever) return false;
            StepInPhase++;
            if (StepInPhase < PhaseSteps) return false;
            switch (Phase)
            {
                case PistonPhase.Idle:
                    if (CyclesStarted == 0 || AutoRepeat) EnterWarning();
                    else Enter(PistonPhase.Idle, WaitForever);
                    return true;
                case PistonPhase.Warning: Enter(PistonPhase.Advance, timings.advanceSteps); return true;
                case PistonPhase.Advance: Enter(PistonPhase.Dwell, timings.dwellSteps); return true;
                case PistonPhase.Dwell: Enter(PistonPhase.Retract, timings.retractSteps); return true;
                case PistonPhase.Retract:
                {
                    int extra = timings.idleJitterMaxSteps > 0 ? rng.Next(0, timings.idleJitterMaxSteps + 1) : 0;
                    Enter(PistonPhase.Idle, timings.idleSteps + extra);
                    return true;
                }
            }
            return false;
        }

        void EnterWarning()
        {
            CyclesStarted++;
            Enter(PistonPhase.Warning, timings.warningSteps);
        }

        void Enter(PistonPhase p, int steps)
        {
            if (hasPending && p != PistonPhase.Off)
            {
                timings = pending;
                hasPending = false;
                if (p == PistonPhase.Warning) steps = timings.warningSteps;
                else if (p == PistonPhase.Advance) steps = timings.advanceSteps;
                else if (p == PistonPhase.Dwell) steps = timings.dwellSteps;
                else if (p == PistonPhase.Retract) steps = timings.retractSteps;
            }
            Phase = p;
            StepInPhase = 0;
            PhaseSteps = steps < 1 ? 1 : steps;
        }
    }
}
