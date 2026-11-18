namespace DeathDebt.Experimental.CourseKit
{
    /// <summary>
    /// TNC PT-02 (HCD playtest 2026-11-18): what happens to a bonus sphere that leaves the playable area.
    ///
    /// Before the race (Waiting / Countdown) the bonus is not in play yet, so an out-of-bounds sphere is NOT a lost bonus:
    /// it is returned to its pedestal after a short visible delay. During the race the existing HCD rule stands (HCD Q4:
    /// the optional objective fails for this run only; the race is unaffected), and after a result nothing changes either.
    /// The HCD set no in-run recovery penalty, so none is introduced here. Pure logic (no UnityEngine) so EditMode tests cover it.
    /// </summary>
    public static class CourseSphereRecoveryRules
    {
        /// <summary>True when the bonus objective can be lost (only during an official race).</summary>
        public static bool BonusCanBeLost(CourseState state)
        {
            return state == CourseState.Running;
        }

        /// <summary>True in the states where an out-of-bounds sphere is returned instead of counting as a lost bonus.</summary>
        public static bool IsBeforeRace(CourseState state)
        {
            return state == CourseState.Waiting || state == CourseState.Countdown;
        }

        /// <summary>
        /// True when a sphere that went out of bounds before the race should now go back to its pedestal.
        /// <paramref name="outForSeconds"/> is the time since it went out of bounds; negative means "not out of bounds".
        /// </summary>
        public static bool ShouldReturnHome(bool enabled, CourseState state, bool isCarried, float outForSeconds, float delaySeconds)
        {
            if (!enabled || isCarried || outForSeconds < 0f) return false;
            if (!IsBeforeRace(state)) return false;
            return outForSeconds >= (delaySeconds < 0f ? 0f : delaySeconds);
        }
    }
}
