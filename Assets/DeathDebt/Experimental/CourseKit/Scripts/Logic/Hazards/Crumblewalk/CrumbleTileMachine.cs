using System;

namespace DeathDebt.Experimental.CourseKit.Hazards
{
    /// <summary>H15 Crumblewalk tile lifecycle (EXP-03 README §6, cue sheet 06 §2.3).</summary>
    public enum CrumbleTileState
    {
        /// <summary>Solid, triggers on contact.</summary>
        Intact = 0,
        /// <summary>Solid warning phase; always runs its full time (never shortened).</summary>
        Cracking = 1,
        /// <summary>Gone: collider OFF, solid visual OFF (ghost outline only).</summary>
        Absent = 2,
        /// <summary>Gone, restore due but the restore volume is occupied: waits and re-checks.</summary>
        Blocked = 3,
        /// <summary>Visible return, still NOT solid; becomes Intact only after a same-step unoccupied check.</summary>
        Restoring = 4
    }

    /// <summary>Why a transition happened (state / cause log, H15.P16).</summary>
    public enum CrumbleCause { None = 0, Contact, Manual, Sequence, Step, Timer, Occupied, Reset, Disarm, Respawn }

    /// <summary>One state change of one tile.</summary>
    public struct CrumbleTransition
    {
        public CrumbleTileState from;
        public CrumbleTileState to;
        public CrumbleCause cause;

        public override string ToString() { return from + "->" + to + " (" + cause + ")"; }
    }

    /// <summary>Phase lengths in whole fixed steps (the hazard-local clock never uses wall time).</summary>
    public struct CrumbleTimings
    {
        public int crackSteps;
        public int absentSteps;
        public int restoreSteps;
        public int recheckSteps;

        /// <summary>Seconds → whole fixed steps (at least 1).</summary>
        public static int Steps(double seconds, double fixedDt)
        {
            if (fixedDt <= 0.0) fixedDt = 0.02;
            if (double.IsNaN(seconds) || seconds <= 0.0) return 1;
            return Math.Max(1, (int)Math.Round(seconds / fixedDt));
        }

        /// <summary>Seconds → whole fixed steps, 0 allowed (contact delay).</summary>
        public static int StepsOrZero(double seconds, double fixedDt)
        {
            if (fixedDt <= 0.0) fixedDt = 0.02;
            if (double.IsNaN(seconds) || seconds <= 0.0) return 0;
            return Math.Max(0, (int)Math.Round(seconds / fixedDt));
        }

        public static CrumbleTimings From(double crack, double absent, double restore, double recheck, double fixedDt)
        {
            return new CrumbleTimings
            {
                crackSteps = Steps(crack, fixedDt),
                absentSteps = Steps(absent, fixedDt),
                restoreSteps = Steps(restore, fixedDt),
                recheckSteps = Steps(recheck, fixedDt)
            };
        }
    }

    /// <summary>
    /// TNC-LEP-003 S03 H15: the per-tile phase machine, engine-free. One <see cref="Tick"/> = one fixed step of the hazard clock.
    /// Invariants (EditMode-tested):
    /// <list type="bullet">
    /// <item><see cref="Solid"/> (collider ON and solid visual) only in Intact and Cracking.</item>
    /// <item>Cracking always lasts exactly crackSteps ticks; contacts, triggers and pauses never shorten it.</item>
    /// <item>Restoring → Intact only on a tick whose occupancy answer was "clear" (the caller queries occupancy in the SAME step
    ///   and turns the collider on right after); an occupied volume sends Absent/Blocked/Restoring to Blocked instead.</item>
    /// <item>A reset or disarm makes every solid tile Intact at once, every non-solid unoccupied tile Intact at once, and
    ///   DEFERS a non-solid occupied tile (Blocked with <see cref="ResetDeferred"/>) until its volume is clear.</item>
    /// </list>
    /// The caller passes occupancy only when <see cref="NeedsOccupancy"/> is true (it costs a physics query).
    /// </summary>
    public sealed class CrumbleTileMachine
    {
        public CrumbleTileState State { get; private set; }
        /// <summary>Ticks left in the current phase (0 in Intact and while reset-deferred).</summary>
        public int StepsRemaining { get; private set; }
        /// <summary>Length of the current phase in ticks (for progress / cues). 0 in Intact.</summary>
        public int PhaseSteps { get; private set; }
        /// <summary>A reset/disarm found the volume occupied: Blocked until clear, then straight to Intact (no hazard clock needed).</summary>
        public bool ResetDeferred { get; private set; }
        /// <summary>Consecutive contact ticks while Intact (ContactDelay mode).</summary>
        public int ContactSteps { get; private set; }
        /// <summary>The cause of the last transition.</summary>
        public CrumbleCause LastCause { get; private set; }

        // QA counters (since construction; the piece keeps its own session counters)
        public int Cracks { get; private set; }
        public int Absences { get; private set; }
        public int BlockedEntries { get; private set; }
        public int RestoreAborts { get; private set; }
        public int Restores { get; private set; }
        public int Deferrals { get; private set; }

        /// <summary>Collider ON / solid visual ON.</summary>
        public bool Solid { get { return State == CrumbleTileState.Intact || State == CrumbleTileState.Cracking; } }

        /// <summary>0..1 progress through the current phase (0 in Intact).</summary>
        public double Progress
        {
            get { return PhaseSteps <= 0 ? 0.0 : 1.0 - (double)StepsRemaining / PhaseSteps; }
        }

        /// <summary>True when the next <see cref="Tick"/> (or <see cref="TickDeferred"/>) will use the occupancy answer.</summary>
        public bool NeedsOccupancy
        {
            get
            {
                if (ResetDeferred) return true;
                if (State == CrumbleTileState.Restoring) return true;
                return (State == CrumbleTileState.Absent || State == CrumbleTileState.Blocked) && StepsRemaining <= 1;
            }
        }

        /// <summary>Ticks to the next phase boundary (Lab STEP). 0 when Intact or reset-deferred.</summary>
        public int StepsToBoundary { get { return State == CrumbleTileState.Intact || ResetDeferred ? 0 : StepsRemaining; } }

        /// <summary>Only an Intact (not deferred) tile can start cracking.</summary>
        public bool CanTrigger { get { return State == CrumbleTileState.Intact && !ResetDeferred; } }

        bool Go(CrumbleTileState to, int steps, CrumbleCause cause, out CrumbleTransition t)
        {
            t = new CrumbleTransition { from = State, to = to, cause = cause };
            State = to;
            PhaseSteps = to == CrumbleTileState.Intact ? 0 : Math.Max(0, steps);
            StepsRemaining = PhaseSteps;
            LastCause = cause;
            switch (to)
            {
                case CrumbleTileState.Cracking: Cracks++; break;
                case CrumbleTileState.Absent: Absences++; break;
                case CrumbleTileState.Blocked: if (t.from != CrumbleTileState.Blocked) BlockedEntries++; break;
                case CrumbleTileState.Intact: if (t.from != CrumbleTileState.Cracking) Restores++; ContactSteps = 0; break;
            }
            return true;
        }

        /// <summary>Manual / sequence / step trigger. Ignored (false) unless Intact and not deferred.</summary>
        public bool Trigger(int crackSteps, CrumbleCause cause, out CrumbleTransition t)
        {
            t = default(CrumbleTransition);
            if (!CanTrigger) return false;
            ContactSteps = 0;
            return Go(CrumbleTileState.Cracking, Math.Max(1, crackSteps), cause, out t);
        }

        /// <summary>
        /// Contact rule for one tick: an Intact tile cracks after max(1, <paramref name="delaySteps"/>) consecutive contact ticks
        /// (delay 0 = the first contact tick). Contact in any other state is ignored (no re-trigger, no shortening).
        /// </summary>
        public bool Contact(bool touching, int delaySteps, int crackSteps, out CrumbleTransition t)
        {
            t = default(CrumbleTransition);
            if (!CanTrigger) { ContactSteps = 0; return false; }
            if (!touching) { ContactSteps = 0; return false; }
            ContactSteps++;
            if (ContactSteps < Math.Max(1, delaySteps)) return false;
            ContactSteps = 0;
            return Go(CrumbleTileState.Cracking, Math.Max(1, crackSteps), CrumbleCause.Contact, out t);
        }

        /// <summary>
        /// One hazard-clock tick. <paramref name="occupied"/> is only read when <see cref="NeedsOccupancy"/> was true.
        /// Returns true when the state changed. Reset-deferred tiles are not advanced here (see <see cref="TickDeferred"/>).
        /// </summary>
        public bool Tick(bool occupied, CrumbleTimings timings, out CrumbleTransition t)
        {
            t = default(CrumbleTransition);
            if (ResetDeferred) return false;
            switch (State)
            {
                case CrumbleTileState.Intact:
                    return false;

                case CrumbleTileState.Cracking:
                    StepsRemaining--;
                    if (StepsRemaining > 0) return false;
                    return Go(CrumbleTileState.Absent, Math.Max(1, timings.absentSteps), CrumbleCause.Timer, out t);

                case CrumbleTileState.Absent:
                case CrumbleTileState.Blocked:
                    StepsRemaining--;
                    if (StepsRemaining > 0) return false;
                    if (occupied)
                    {
                        if (State == CrumbleTileState.Blocked)
                        {
                            // keep waiting: a new re-check window, no new transition
                            StepsRemaining = PhaseSteps = Math.Max(1, timings.recheckSteps);
                            return false;
                        }
                        return Go(CrumbleTileState.Blocked, Math.Max(1, timings.recheckSteps), CrumbleCause.Occupied, out t);
                    }
                    return Go(CrumbleTileState.Restoring, Math.Max(1, timings.restoreSteps), CrumbleCause.Timer, out t);

                case CrumbleTileState.Restoring:
                    if (occupied)
                    {
                        RestoreAborts++;
                        return Go(CrumbleTileState.Blocked, Math.Max(1, timings.recheckSteps), CrumbleCause.Occupied, out t);
                    }
                    StepsRemaining--;
                    if (StepsRemaining > 0) return false;
                    // the occupancy answer for THIS step was "clear": the caller turns the collider on in the same step
                    return Go(CrumbleTileState.Intact, 0, CrumbleCause.Timer, out t);
            }
            return false;
        }

        /// <summary>Reset-deferred restore: Intact on the first tick whose volume is clear. Runs even while disarmed or paused.</summary>
        public bool TickDeferred(bool occupied, out CrumbleTransition t)
        {
            t = default(CrumbleTransition);
            if (!ResetDeferred || occupied) return false;
            ResetDeferred = false;
            return Go(CrumbleTileState.Intact, 0, CrumbleCause.Reset, out t);
        }

        /// <summary>
        /// Reset / disarm: solid tiles → Intact at once (the collider is already on, nothing can be embedded);
        /// non-solid tiles → Intact at once when <paramref name="occupied"/> is false, else reset-deferred (Blocked).
        /// <paramref name="occupied"/> is only read for a non-solid tile. Returns true when the state changed.
        /// </summary>
        public bool Reset(bool occupied, CrumbleCause cause, out CrumbleTransition t)
        {
            t = default(CrumbleTransition);
            ContactSteps = 0;
            if (Solid)
            {
                ResetDeferred = false;
                if (State == CrumbleTileState.Intact) return false;
                return Go(CrumbleTileState.Intact, 0, cause, out t);
            }
            if (!occupied)
            {
                ResetDeferred = false;
                return Go(CrumbleTileState.Intact, 0, cause, out t);
            }
            if (ResetDeferred) return false;   // already waiting
            Deferrals++;
            ResetDeferred = true;
            bool changed = State != CrumbleTileState.Blocked;
            var from = State;
            State = CrumbleTileState.Blocked;
            PhaseSteps = 0;
            StepsRemaining = 0;
            LastCause = cause;
            if (changed) BlockedEntries++;
            t = new CrumbleTransition { from = from, to = CrumbleTileState.Blocked, cause = cause };
            return changed;
        }

        /// <summary>
        /// Safety net for geometry that (re)appears around an occupant (the hazard object was activated while something stood
        /// inside a solid tile's slab): any state → Blocked + reset-deferred, so the caller turns the collider OFF at once and the
        /// tile returns only when clear. Returns true when the state changed.
        /// </summary>
        public bool DeferEmbedded(out CrumbleTransition t)
        {
            t = new CrumbleTransition { from = State, to = CrumbleTileState.Blocked, cause = CrumbleCause.Occupied };
            if (ResetDeferred) return false;
            Deferrals++;
            bool changed = State != CrumbleTileState.Blocked;
            if (changed) BlockedEntries++;
            ResetDeferred = true;
            State = CrumbleTileState.Blocked;
            PhaseSteps = 0;
            StepsRemaining = 0;
            ContactSteps = 0;
            LastCause = CrumbleCause.Occupied;
            return true;
        }

        /// <summary>Optional H15.P18 (restore on player respawn): a non-solid, non-deferred tile becomes Intact now if clear.</summary>
        public bool RestoreNowIfClear(bool occupied, CrumbleCause cause, out CrumbleTransition t)
        {
            t = default(CrumbleTransition);
            if (Solid || ResetDeferred || occupied) return false;
            return Go(CrumbleTileState.Intact, 0, cause, out t);
        }
    }
}
