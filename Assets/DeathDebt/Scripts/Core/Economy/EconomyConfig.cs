namespace DeathDebt.Core.Economy
{
    /// <summary>Contract §2: OPEN rule for 0 &lt; carried cash &lt; penalty. Default is TEMP.</summary>
    public enum ShortfallPolicy
    {
        TakeAvailableCashOnly,
        TakeCashThenProportionalHealth,
        HealthPenaltyInstead
    }

    public sealed class EconomyConfig
    {
        /// <summary>TEMP (not HCD-approved): share of each payout applied to debt (GDD §8.4 BALANCE PROPOSAL).</summary>
        public decimal DeductionRate = 0.05m;
        /// <summary>TEMP (not HCD-approved): run-Luck gained per whole dollar repaid (default 1 Luck per $10,000, floored).</summary>
        public decimal LuckPerDollarRepaid = 0.0001m;
        /// <summary>TEMP/OPEN (not HCD-approved): partial-shortfall policy.</summary>
        public ShortfallPolicy Shortfall = ShortfallPolicy.TakeAvailableCashOnly;
        public PenaltyConfig Penalty = new PenaltyConfig();
    }
}
