using System;

namespace DeathDebt.Core.Economy
{
    public enum PenaltyBasis { MaxHealth, CurrentHealth }
    public enum PenaltyRounding { Up, Down, Nearest }

    /// <summary>GDD §5.5. Percent is APPROVED (10%); every other field is TEMP (not HCD-approved).</summary>
    public sealed class PenaltyConfig
    {
        public decimal Percent = 0.10m;                       // APPROVED
        public PenaltyBasis Basis = PenaltyBasis.MaxHealth;   // TEMP (not HCD-approved)
        public PenaltyRounding Rounding = PenaltyRounding.Up; // TEMP (not HCD-approved)
        public int MinimumDamage = 1;                         // TEMP (not HCD-approved)
        public bool CanKill = true;                           // TEMP (not HCD-approved)
        public bool IgnoresInvulnerability = true;            // TEMP (not HCD-approved)
        public bool StartsInvulnerability = false;            // TEMP (not HCD-approved)
    }

    public static class PenaltyCalculator
    {
        /// <summary>
        /// Health damage substituted for a financial penalty. <paramref name="scale"/> (0..1) scales the percentage for
        /// proportional policies. Returns 0 when the basis Health is not positive.
        /// When CanKill is false the damage is capped so Health stays at 1 or more.
        /// </summary>
        public static int ComputeDamage(PenaltyConfig cfg, int maxHealth, int currentHealth, decimal scale = 1m)
        {
            int basis = cfg.Basis == PenaltyBasis.MaxHealth ? maxHealth : currentHealth;
            if (basis <= 0) return 0;
            decimal raw = basis * cfg.Percent * scale;
            decimal rounded;
            switch (cfg.Rounding)
            {
                case PenaltyRounding.Down: rounded = decimal.Floor(raw); break;
                case PenaltyRounding.Nearest: rounded = decimal.Round(raw, 0, MidpointRounding.AwayFromZero); break;
                default: rounded = decimal.Ceiling(raw); break;
            }
            int damage = (int)Math.Max(cfg.MinimumDamage, rounded);
            if (!cfg.CanKill) damage = Math.Min(damage, Math.Max(0, currentHealth - 1));
            return damage;
        }
    }
}
