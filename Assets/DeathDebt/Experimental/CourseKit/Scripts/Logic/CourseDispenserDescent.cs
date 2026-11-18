namespace DeathDebt.Experimental.CourseKit
{
    /// <summary>
    /// TNC PT-04 (HCD playtest change log, 2026-11-18): boxes descend from an overhead dispenser instead of appearing on the slope.
    ///
    /// The descent is presentation only. It plays during the spawner's existing warning, and the physics cube is still released
    /// from the unchanged slot pose with the unchanged speed and spin, so the cadence, damage, route and safe gaps stay as before.
    /// Progress runs from 0 (inside the dispenser, Drop From Height above the slot) to 1 (at the slot, the release pose).
    /// While the release volume is occupied the box stops at the hold height (or rises back to it) instead of coming down on
    /// the player or a passing cube. Once the volume is clear the box comes down to reach the slot by the next scheduled release
    /// check, faster if it must. The spawner never waits for the box: if the volume clears on the release frame itself the box
    /// jumps to the slot as the real cube appears, so release times are exactly the pre-PT-04 ones (PT04 QA D1).
    /// Pure logic (no UnityEngine) so EditMode tests cover it.
    /// </summary>
    public static class CourseDispenserDescent
    {
        /// <summary>Progress at which the box waits while the release volume is occupied (Hold Height above the slot).</summary>
        public static float HoldProgress(float dropHeight, float holdHeight)
        {
            if (dropHeight <= 0f) return 1f;
            return Clamp01(1f - (holdHeight < 0f ? 0f : holdHeight) / dropHeight);
        }

        /// <summary>
        /// Next progress value. On schedule the box arrives at the slot exactly when the warning ends. After a hold it comes
        /// down at <paramref name="catchUpSpeed"/> (m/s), or faster when that is needed to arrive by the release
        /// (<paramref name="secondsToRelease"/> = scheduled release time minus now; zero or less once the release is due).
        /// </summary>
        public static float Step(float current, float warningElapsed, float warningSeconds, float secondsToRelease,
            bool releaseVolumeOccupied, float dropHeight, float holdHeight, float catchUpSpeed, float dt)
        {
            if (dropHeight <= 0f) return 1f;                       // dispenser off: the box is at the slot, as before PT-04
            float scheduled = warningSeconds > 0f ? Clamp01(warningElapsed / warningSeconds) : 1f;
            float target = releaseVolumeOccupied ? Min(scheduled, HoldProgress(dropHeight, holdHeight)) : scheduled;
            if (warningSeconds <= 0f) return target;              // no warning: no visible descent, nothing to wait for
            if (dt <= 0f) return current;                         // paused course clock
            float rate = catchUpSpeed > 0f ? catchUpSpeed / dropHeight : 0f;
            if (1f / warningSeconds > rate) rate = 1f / warningSeconds;
            if (!releaseVolumeOccupied && current < target && secondsToRelease > 0f)
            {
                // Aim to arrive by the next scheduled release check, so a jump at release is rare.
                float needed = (1f - current) / (secondsToRelease > dt ? secondsToRelease : dt);
                if (needed > rate) rate = needed;
            }
            float step = rate * dt;
            if (current < target) return current + step >= target ? target : current + step;
            return current - step <= target ? target : current - step;
        }

        /// <summary>True once the box is at the release pose.</summary>
        public static bool Arrived(float progress) { return progress >= 0.999f; }

        static float Clamp01(float v) { return v < 0f ? 0f : v > 1f ? 1f : v; }
        static float Min(float a, float b) { return a < b ? a : b; }
    }
}
