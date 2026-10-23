using System;

namespace DeathDebt.Core.Economy
{
    public enum PenaltyBasis { MaxHealth, CurrentHealth }
    public enum PenaltyRounding { Up, Down, Nearest }

    /// <summary>
    /// GDD §5.5 zero-cash Health substitution. The defaults are APPROVED by the HCD (G2 authorization, 2026-10-22,
    /// Decision 1): 10% of max Health, rounded up, minimum 1, can kill, bypasses post-hit invulnerability, starts no new
    /// window. They stay configurable.
    /// </summary>
    public sealed class PenaltyConfig
    {
        public decimal Percent = 0.10m;                       // APPROVED (configurable)
        public PenaltyBasis Basis = PenaltyBasis.MaxHealth;   // APPROVED
        public PenaltyRounding Rounding = PenaltyRounding.Up; // APPROVED
        public int MinimumDamage = 1;                         // APPROVED
        public bool CanKill = true;                           // APPROVED
        public bool IgnoresInvulnerability = true;            // APPROVED
        public bool StartsInvulnerability = false;            // APPROVED
    }

    public static class PenaltyCalculator
    {
        /// <summary>
        /// Health damage substituted for a financial penalty. <paramref name="scale"/> (0..1) scales the percentage.
        /// Returns 0 when the basis Health is not positive.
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

        /// <summary>
        /// APPROVED partial-cash conversion (HCD G2 Decision 2):
        /// Shortfall = max(0, assessed − cash); damage = ceil(ZeroCashDamage × Shortfall / assessed), at least 1 when the
        /// shortfall is positive and never more than ZeroCashDamage. At $0 cash this is exactly the zero-cash damage.
        /// No conversion when the assessed penalty is 0 or fully covered.
        /// </summary>
        public static int ConvertShortfall(PenaltyConfig cfg, int maxHealth, int currentHealth, long assessedPenalty, long availableCash)
        {
            if (assessedPenalty <= 0) return 0;
            long shortfall = Math.Max(0, assessedPenalty - Math.Max(0, availableCash));
            if (shortfall == 0) return 0;
            int full = ComputeDamage(cfg, maxHealth, currentHealth);
            if (full <= 0) return 0;
            decimal raw = decimal.Ceiling((decimal)full * shortfall / assessedPenalty);
            return (int)Math.Min(full, Math.Max(1m, raw));
        }
    }
}
