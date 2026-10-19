using System;

namespace DeathDebt
{
    /// <summary>Pure spawn decisions for one wave: whether there is room, and which family to send. Seedable for tests.</summary>
    public static class WaveSpawnPlanner
    {
        /// <summary>
        /// Picks a family by weight, skipping families at their own cap. Returns null when the wave's total cap is
        /// reached or every family with weight is capped.
        /// </summary>
        /// <param name="countLive">Live hazards + pending warnings of one definition.</param>
        public static HazardDefinition PickFamily(WaveSchedule.Wave wave, int totalLive, Func<HazardDefinition, int> countLive, Random rng)
        {
            if (wave == null || totalLive >= wave.maxActive) return null;

            float total = 0f;
            foreach (var f in wave.families)
                if (IsOpen(f, countLive)) total += f.weight;
            if (total <= 0f) return null;

            double roll = rng.NextDouble() * total;
            WaveSchedule.Family last = null;
            foreach (var f in wave.families)
            {
                if (!IsOpen(f, countLive)) continue;
                last = f;
                roll -= f.weight;
                if (roll < 0.0) return f.hazard;
            }
            return last?.hazard; // floating-point edge: roll landed exactly on the total
        }

        static bool IsOpen(WaveSchedule.Family f, Func<HazardDefinition, int> countLive) =>
            f.hazard != null && f.weight > 0f && (f.maxActive <= 0 || countLive(f.hazard) < f.maxActive);
    }
}
