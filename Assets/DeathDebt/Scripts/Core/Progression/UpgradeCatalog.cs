using System.Collections.Generic;

namespace DeathDebt.Core.Progression
{
    public enum UpgradeType { MovementSpeed, MaxHealth, Luck }

    public sealed class UpgradeTier
    {
        public long Price;
        /// <summary>Cumulative value at this tier (not a per-tier increment).</summary>
        public double Value;
        public UpgradeTier(long price, double value) { Price = price; Value = value; }
    }

    /// <summary>GDD 8.5. All prices and values are TEMP (not HCD-approved). Tier 0 = not purchased.</summary>
    public sealed class UpgradeCatalog
    {
        readonly Dictionary<UpgradeType, List<UpgradeTier>> tiers = new Dictionary<UpgradeType, List<UpgradeTier>>();

        public void SetTiers(UpgradeType type, params UpgradeTier[] list) { tiers[type] = new List<UpgradeTier>(list); }

        public int MaxTier(UpgradeType type)
        {
            List<UpgradeTier> l;
            return tiers.TryGetValue(type, out l) ? l.Count : 0;
        }

        /// <summary>Tier is 1-based; null when out of range.</summary>
        public UpgradeTier GetTier(UpgradeType type, int tier)
        {
            List<UpgradeTier> l;
            return tiers.TryGetValue(type, out l) && tier >= 1 && tier <= l.Count ? l[tier - 1] : null;
        }

        /// <summary>Cumulative value at the tier; 0 for tier 0.</summary>
        public double ValueAt(UpgradeType type, int tier)
        {
            var t = GetTier(type, tier);
            return t == null ? 0.0 : t.Value;
        }

        public static UpgradeCatalog CreateTemp()
        {
            var c = new UpgradeCatalog();
            // TEMP (not HCD-approved): MovementSpeed value = +fraction of base speed.
            c.SetTiers(UpgradeType.MovementSpeed, new UpgradeTier(1000, 0.05), new UpgradeTier(2500, 0.10), new UpgradeTier(5000, 0.15));
            // TEMP (not HCD-approved): MaxHealth value = +Health points.
            c.SetTiers(UpgradeType.MaxHealth, new UpgradeTier(1000, 10), new UpgradeTier(2500, 20), new UpgradeTier(5000, 30));
            // TEMP (not HCD-approved): Luck value = permanent Luck points.
            c.SetTiers(UpgradeType.Luck, new UpgradeTier(1000, 1), new UpgradeTier(2500, 2), new UpgradeTier(5000, 3));
            return c;
        }
    }
}
