using System;
using System.Collections.Generic;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>TNC-NPC-001: result of splitting the shared carried cash between the surviving contestants.</summary>
    public struct SurvivorSplit
    {
        /// <summary>Distributable carried cash at victory.</summary>
        public long pot;
        /// <summary>Surviving contestants, the human included.</summary>
        public int survivors;
        /// <summary>Gross share per survivor, rounded down to whole dollars.</summary>
        public long sharePerSurvivor;
        /// <summary>pot − share × survivors, kept by the house (0 ≤ remainder &lt; survivors, or the whole pot with no survivor).</summary>
        public long houseRemainder;

        public override string ToString() => $"pot {pot} / {survivors} = {sharePerSurvivor} each, house {houseRemainder}";
    }

    /// <summary>
    /// Engine-free rules of the TNC-NPC-001 experiment (unit-tested in EditMode). Nothing here reads Unity state.
    /// </summary>
    public static class ContestantLogic
    {
        /// <summary>
        /// HCD rule (TNC-NPC-001 §10 "Survivor payout"): equal split, each share rounded DOWN to whole dollars, the rounding
        /// remainder retained by the house. Zero (or negative) survivors: nobody is paid and the whole pot is retained.
        /// A negative pot is treated as 0.
        /// </summary>
        public static SurvivorSplit SplitPot(long pot, int survivors)
        {
            pot = Math.Max(0, pot);
            if (survivors <= 0) return new SurvivorSplit { pot = pot, survivors = 0, sharePerSurvivor = 0, houseRemainder = pot };
            long share = pot / survivors; // integer division = floor for non-negative values
            return new SurvivorSplit { pot = pot, survivors = survivors, sharePerSurvivor = share, houseRemainder = pot - share * survivors };
        }

        /// <summary>
        /// Weighted random index (weights ≤ 0 are never picked). Returns -1 when nothing is eligible.
        /// HCD TEMP defaults: human weight 3, each NPC weight 1 (§6).
        /// </summary>
        public static int PickWeighted(IReadOnlyList<double> weights, Random rng)
        {
            double total = 0;
            for (int i = 0; i < weights.Count; i++) if (weights[i] > 0) total += weights[i];
            if (total <= 0) return -1;
            double r = rng.NextDouble() * total;
            for (int i = 0; i < weights.Count; i++)
            {
                if (weights[i] <= 0) continue;
                if (r < weights[i]) return i;
                r -= weights[i];
            }
            for (int i = weights.Count - 1; i >= 0; i--) if (weights[i] > 0) return i; // floating-point edge
            return -1;
        }

        /// <summary>Probability that one shot is aimed at the human, given the weights and the living NPC count.</summary>
        public static double HumanTargetShare(double humanWeight, double npcWeight, int livingNpcs)
        {
            double h = Math.Max(0, humanWeight), n = Math.Max(0, npcWeight) * Math.Max(0, livingNpcs);
            return h + n <= 0 ? 0 : h / (h + n);
        }

        /// <summary>
        /// Population hazard multiplier (TEMP, §6): 1 + perNpc × living NPCs, capped at <paramref name="max"/> (never below 1).
        /// It scales the number of shots, not the number of cannons or any shot's damage.
        /// </summary>
        public static double PopulationMultiplier(int livingNpcs, double perNpc, double max) =>
            Math.Max(1.0, Math.Min(Math.Max(1.0, max), 1.0 + Math.Max(0, perNpc) * Math.Max(0, livingNpcs)));

        /// <summary>
        /// Distributes <paramref name="population"/> over the archetypes in proportion to <paramref name="weights"/> (largest
        /// remainder, ties to the earlier entry), so any population 0–19 keeps the configured mix. Sum of the result = population.
        /// </summary>
        public static int[] Distribute(int population, IReadOnlyList<int> weights)
        {
            var result = new int[weights.Count];
            population = Math.Max(0, population);
            long total = 0;
            foreach (var w in weights) total += Math.Max(0, w);
            if (population == 0 || weights.Count == 0) return result;
            if (total == 0)
            {
                for (int i = 0; i < population; i++) result[i % result.Length]++;
                return result;
            }
            var rem = new double[weights.Count];
            int given = 0;
            for (int i = 0; i < weights.Count; i++)
            {
                double exact = (double)population * Math.Max(0, weights[i]) / total;
                result[i] = (int)Math.Floor(exact);
                rem[i] = exact - result[i];
                given += result[i];
            }
            while (given < population)
            {
                int best = 0;
                for (int i = 1; i < rem.Length; i++) if (rem[i] > rem[best] + 1e-12) best = i;
                result[best]++;
                rem[best] = -1;
                given++;
            }
            return result;
        }

        /// <summary>
        /// TNC-NPC-002 twin turret slot: the first of <paramref name="offsets"/> (degrees, tried in order) whose bearing is at least
        /// <paramref name="minGap"/> from every bearing in <paramref name="taken"/> and at least <paramref name="markerGap"/> from the
        /// compass markers (0/90/180/270). NaN when none fits. Bearings are degrees clockwise from +Z, in [0, 360).
        /// </summary>
        public static float PickTwinBearing(float original, IReadOnlyList<float> taken, IReadOnlyList<float> offsets, float minGap, float markerGap)
        {
            foreach (var off in offsets)
            {
                float b = Repeat360(original + off);
                bool ok = true;
                foreach (var o in taken) if (Math.Abs(DeltaAngle(b, o)) < minGap) { ok = false; break; }
                for (int m = 0; m < 4 && ok; m++) if (Math.Abs(DeltaAngle(b, m * 90f)) < markerGap) ok = false;
                if (ok) return b;
            }
            return float.NaN;
        }

        static float Repeat360(float a) { a %= 360f; return a < 0f ? a + 360f : a; }
        static float DeltaAngle(float a, float b) { float d = Repeat360(b - a); return d > 180f ? d - 360f : d; }

        /// <summary>Uniform sample in [min, max] (order-insensitive).</summary>
        public static float Sample(Random rng, float min, float max)
        {
            if (max < min) { var t = min; min = max; max = t; }
            return min + (float)rng.NextDouble() * (max - min);
        }

        /// <summary>
        /// Returns the contestants who come back for the next attempt (HCD §10 "Subsequent attempts"): those alive when the
        /// previous attempt ended. When none are left and <paramref name="autoReset"/> is on, the full original roster returns
        /// and <paramref name="didAutoReset"/> is set (the HUD must say so).
        /// </summary>
        public static List<int> NextRoster(IReadOnlyList<int> fullRoster, IReadOnlyList<int> aliveAtEnd, bool autoReset, out bool didAutoReset)
        {
            didAutoReset = false;
            if (aliveAtEnd.Count == 0 && autoReset && fullRoster.Count > 0)
            {
                didAutoReset = true;
                return new List<int>(fullRoster);
            }
            return new List<int>(aliveAtEnd);
        }
    }
}
