using System;
using System.Collections.Generic;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>TNC-A7 CAND2 card maths (pure C#). All per-pick values are TEMP (HCD tuning).</summary>
    public static class A7CardMath
    {
        /// <summary>1 + picks * perPick (negative picks count as 0).</summary>
        public static float Factor(int picks, float perPick) => 1f + Math.Max(0, picks) * perPick;

        /// <summary>baseValue * (1 + percent/100); a negative percent counts as 0 (movement cards run on a clone of the profile, from the ORIGINAL values).</summary>
        public static float Scale(float baseValue, float percent) => baseValue * (1f + Math.Max(0f, percent) / 100f);

        /// <summary>baseSeconds / (1 + mining%/100), never below 0.05 s.</summary>
        public static float DigSeconds(float baseSeconds, float miningPercent)
            => Math.Max(MinDigSeconds, baseSeconds / (1f + Math.Max(0f, miningPercent) / 100f));

        /// <summary>Extra blocks removed per mining action.</summary>
        public static int ExtraBlocks(int picks, int perPick) => Math.Max(0, picks) * Math.Max(0, perPick);

        /// <summary>The fastest dig the game supports (seconds per block); <see cref="DigSeconds"/> never goes below it.</summary>
        public const float MinDigSeconds = 0.05f;

        /// <summary>
        /// TNC-FINAL-001 A02 (HCD §4 capability limits): would one more pick of a mining card still change anything?
        /// Mining Speed: only while the next pick makes the dig faster (stops at <see cref="MinDigSeconds"/>).
        /// Multi-Block: only while extra blocks are below <see cref="A7MultiBlock.MaxExtra"/>.
        /// </summary>
        public static bool MiningSpeedHelps(float baseDigSeconds, float miningPercent, float perPickPercent)
            => DigSeconds(baseDigSeconds, miningPercent + Math.Max(0f, perPickPercent)) < DigSeconds(baseDigSeconds, miningPercent) - 1e-5f;

        public static bool MultiBlockHelps(int currentExtra) => currentExtra < A7MultiBlock.MaxExtra;
    }

    /// <summary>Multi-block mining: picks extra same-layer cells to remove together with a primary block.</summary>
    public static class A7MultiBlock
    {
        static readonly int[] DC = { 1, -1, 0, 0, 1, 1, -1, -1 };
        static readonly int[] DR = { 0, 0, 1, -1, 1, -1, 1, -1 };

        /// <summary>TNC-FINAL-001 A02: the technical capacity of one dig action: the 8 same-layer neighbours of the primary block.
        /// More extra blocks than this remove nothing more, so the Multi-Block card stops being offered for purchase at it.</summary>
        public const int MaxExtra = 8;

        /// <summary>Up to <paramref name="extra"/> other diggable cells on the primary's layer (orthogonals first, then diagonals). Call BEFORE removing the primary.</summary>
        public static List<int> SelectExtra(TreasureDigRules rules, int primaryIdx, int extra)
        {
            var res = new List<int>();
            if (rules == null || extra <= 0 || primaryIdx < 0 || primaryIdx >= rules.CellCount) return res;
            rules.Coords(primaryIdx, out var c, out var r, out var l);
            for (int i = 0; i < DC.Length && res.Count < extra; i++)
            {
                int nc = c + DC[i], nr = r + DR[i];
                if (!rules.InField(nc, nr, l)) continue;
                int idx = rules.Index(nc, nr, l);
                if (idx == primaryIdx || res.Contains(idx) || !rules.CanDig(idx)) continue;
                res.Add(idx);
            }
            return res;
        }
    }
}
