namespace DeathDebt.Core.MinigameContracts
{
    public enum ContractMetric { None, HealthLossEvents, HitInstances }

    public enum ContractOutcome { NotOffered, Declined, Pending, Earned, Forfeited }

    public enum ContractPhase { None, Offered, Confirmed, Declined, Live, Frozen }

    public enum HitSource { Hazard, Impact, Other, Penalty }
}
