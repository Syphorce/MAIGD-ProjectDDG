namespace DeathDebt.Core.Economy
{
    /// <summary>Rule for 0 &lt; carried cash &lt; penalty. The default is APPROVED (HCD G2 Decision 2).</summary>
    public enum ShortfallPolicy
    {
        TakeAvailableCashOnly,
        /// <summary>APPROVED: take all cash, convert the unpaid share to Health (<see cref="PenaltyCalculator.ConvertShortfall"/>).</summary>
        TakeCashThenProportionalHealth,
        HealthPenaltyInstead
    }

    public sealed class EconomyConfig
    {
        /// <summary>Provisional G2 balance (not final): share of each payout applied to debt (GDD §8.4 BALANCE PROPOSAL).</summary>
        public decimal DeductionRate = 0.05m;
        /// <summary>Provisional G2 balance (not final): run-Luck gained per whole dollar repaid (1 Luck per $10,000, floored).</summary>
        public decimal LuckPerDollarRepaid = 0.0001m;
        /// <summary>APPROVED (HCD G2 Decision 2).</summary>
        public ShortfallPolicy Shortfall = ShortfallPolicy.TakeCashThenProportionalHealth;
        public PenaltyConfig Penalty = new PenaltyConfig();
    }
}
