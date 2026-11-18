namespace DeathDebt.Experimental.CourseKit
{
    /// <summary>
    /// TNC PT-04b (HCD decision 2026-11-18): two box dispensers side by side in a lane take turns, A, B, A, B ... with a fixed gap
    /// between one ACTUAL release and the next (initial gap 3 s, TEMP). Pure logic (no UnityEngine) so EditMode tests cover it.
    ///
    /// Rules:
    /// - Exactly one dispenser has the turn at a time. Its warning starts at <see cref="NextWarningAt"/>; the release follows after
    ///   the dispenser's own warning (and only when its release volume is clear).
    /// - The next turn is scheduled from the time the previous release really happened: next warning = release + Gap - Warning,
    ///   so the next release is Gap seconds after the previous one.
    /// - Obstruction: while the dispenser holding the turn is blocked, it retries at its own postpone interval and nothing else is
    ///   scheduled. When it finally releases, the whole schedule continues from that moment. The pair never fires together, never
    ///   catches up with a burst, and never skips or repeats a dispenser (alternation is preserved; the schedule slides later).
    /// - A turn that ends without a release (pool empty, piece deactivated) still passes the turn on, scheduled from that moment.
    /// </summary>
    public sealed class CourseAlternatingCadence
    {
        public int Count { get; private set; }
        public float Gap { get; private set; }
        public float Warning { get; private set; }
        public float FirstWarningDelay { get; private set; }

        /// <summary>Index of the dispenser that has (or will next get) the turn.</summary>
        public int Turn { get; private set; }
        /// <summary>A turn has been handed out and has not ended yet.</summary>
        public bool InTurn { get; private set; }
        /// <summary>Course-clock time at which the next turn's warning starts.</summary>
        public float NextWarningAt { get; private set; }
        public int TurnsStarted { get; private set; }
        public int TurnsCompleted { get; private set; }
        /// <summary>Course-clock time of the most recent release; negative infinity before the first one.</summary>
        public float LastReleaseAt { get; private set; } = float.NegativeInfinity;

        public CourseAlternatingCadence(int count, float gap, float warning, float firstWarningDelay)
        {
            Configure(count, gap, warning, firstWarningDelay);
        }

        public void Configure(int count, float gap, float warning, float firstWarningDelay)
        {
            Count = count < 1 ? 1 : count;
            Warning = warning < 0f ? 0f : warning;
            Gap = gap < Warning ? Warning : gap;           // a gap shorter than the warning would overlap two warnings
            FirstWarningDelay = firstWarningDelay < 0f ? 0f : firstWarningDelay;
        }

        /// <summary>Start over (course clock restarted, piece reset): dispenser 0 first, after the first delay.</summary>
        public void Restart(float now)
        {
            Turn = 0;
            InTurn = false;
            NextWarningAt = now + FirstWarningDelay;
            LastReleaseAt = float.NegativeInfinity;
            TurnsStarted = 0;
            TurnsCompleted = 0;
        }

        /// <summary>True when the current dispenser should start its warning now.</summary>
        public bool ShouldStartTurn(float now)
        {
            return !InTurn && now >= NextWarningAt;
        }

        public void TurnStarted()
        {
            InTurn = true;
            TurnsStarted++;
        }

        /// <summary>The dispenser holding the turn released at <paramref name="releaseTime"/>; the next one releases Gap later.</summary>
        public void TurnReleased(float releaseTime)
        {
            LastReleaseAt = releaseTime;
            EndTurn(releaseTime + Gap - Warning);
        }

        /// <summary>The turn ended at <paramref name="now"/> without a release (no cube was available); the slot still counts,
        /// so the next dispenser releases Gap after it, never sooner.</summary>
        public void TurnAbandoned(float now)
        {
            EndTurn(now + Gap - Warning);
        }

        void EndTurn(float nextWarningAt)
        {
            InTurn = false;
            TurnsCompleted++;
            Turn = (Turn + 1) % Count;
            NextWarningAt = nextWarningAt;
        }
    }
}
