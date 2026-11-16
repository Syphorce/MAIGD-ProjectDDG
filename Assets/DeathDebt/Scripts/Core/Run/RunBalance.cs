using System;
using System.Collections.Generic;

namespace DeathDebt.Core.Run
{
    /// <summary>Card rarity (GDD §8.1). Serialized by value: never reorder.</summary>
    public enum CardRarity
    {
        Common = 0,
        Uncommon = 1,
        Rare = 2,
    }

    /// <summary>
    /// Rarity weights for card offers and how effective Luck shifts them (GDD §8.2). Provisional G2 balance (not final):
    /// weight = base × (1 + bonus × Luck); Common has no Luck bonus, so Luck moves odds toward rarer cards.
    /// </summary>
    public sealed class RarityTable
    {
        public double CommonWeight = 70;
        public double UncommonWeight = 25;
        public double RareWeight = 5;
        public double CommonLuckBonus = 0;
        public double UncommonLuckBonus = 0.15;
        public double RareLuckBonus = 0.25;

        public double Weight(CardRarity rarity, long luck)
        {
            double l = Math.Max(0, luck);
            switch (rarity)
            {
                case CardRarity.Rare: return Math.Max(0, RareWeight * (1 + RareLuckBonus * l));
                case CardRarity.Uncommon: return Math.Max(0, UncommonWeight * (1 + UncommonLuckBonus * l));
                default: return Math.Max(0, CommonWeight * (1 + CommonLuckBonus * l));
            }
        }
    }

    /// <summary>
    /// In-run balance that is not part of the economy ledger rules (GDD §5.4, §8.1–8.3). Provisional G2 values (not final
    /// balance); the Unity asset <c>RunBalanceSettings</c> supplies them.
    /// </summary>
    public sealed class RunBalance
    {
        /// <summary>Guaranteed Heal price, fixed at Run Start for the whole run (D16).</summary>
        public long HealPrice = 5000;
        /// <summary>Health restored by one Heal before Luck.</summary>
        public int HealBaseAmount = 25;
        /// <summary>Heal potency gained per point of effective Luck (fraction of the base amount).</summary>
        public double HealLuckBonusPerLuck = 0.05;
        /// <summary>Distinct card offers per intermission (GDD §5.4: two).</summary>
        public int OffersPerIntermission = 2;
        public RarityTable Rarity = new RarityTable();
        /// <summary>
        /// TEMP / provisional opt-in (TNC-INTEG-003 F05, not HCD-approved; default false = the approved one-primary-choice
        /// rule, GDD §5.4). When true, one intermission visit allows several purchases (each offer at most once), any number
        /// of repayments, Heal once, in any order, and Continue without a purchase. Read by <see cref="RunSession.Start"/>.
        /// </summary>
        public bool IntermissionMultiPurchase = false;

        /// <summary>Heal amount for <paramref name="effectiveLuck"/>: base × (1 + bonus × Luck), rounded, at least 1.</summary>
        public int HealAmount(long effectiveLuck)
        {
            double v = HealBaseAmount * (1 + HealLuckBonusPerLuck * Math.Max(0, effectiveLuck));
            return Math.Max(1, (int)Math.Round(v, MidpointRounding.AwayFromZero));
        }
    }

    public static class WeightedDraw
    {
        /// <summary>
        /// Up to <paramref name="count"/> distinct items, each draw weighted by <paramref name="weight"/> among those left.
        /// Items with weight &lt;= 0 (or NaN) are never drawn. Deterministic for a seeded <paramref name="rng"/>.
        /// </summary>
        public static List<T> Distinct<T>(IReadOnlyList<T> items, Func<T, double> weight, Random rng, int count) where T : class
        {
            var left = new List<T>();
            var weights = new List<double>();
            foreach (var item in items)
            {
                if (item == null || left.Contains(item)) continue;
                double w = weight(item);
                if (!(w > 0) || double.IsInfinity(w)) continue;
                left.Add(item);
                weights.Add(w);
            }

            var picked = new List<T>(Math.Max(0, count));
            while (picked.Count < count && left.Count > 0)
            {
                double total = 0;
                for (int i = 0; i < weights.Count; i++) total += weights[i];
                double r = rng.NextDouble() * total;
                int chosen = left.Count - 1;
                for (int i = 0; i < weights.Count; i++)
                {
                    if (r < weights[i]) { chosen = i; break; }
                    r -= weights[i];
                }
                picked.Add(left[chosen]);
                left.RemoveAt(chosen);
                weights.RemoveAt(chosen);
            }
            return picked;
        }
    }
}
