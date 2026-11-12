// FROZEN acceptance criteria for feature F3 (Contract reward total: 2x TOTAL working interpretation). Do not edit.
using System;
using DeathDebt.Core.MinigameContracts;

public static class Acc_F3_Reward
{
    public static void T_Earned_pays_two_times_base_total()
    {
        A.Eq(2000L, MinigameContractReward.Total(1000, ContractOutcome.Earned, 2m), "total");
        A.Eq(1000L, MinigameContractReward.Bonus(1000, ContractOutcome.Earned, 2m), "bonus equals B (total is 2B, not 3B)");
    }

    public static void T_Every_non_earned_outcome_pays_base_only()
    {
        foreach (var o in new[] { ContractOutcome.Forfeited, ContractOutcome.Declined, ContractOutcome.NotOffered, ContractOutcome.Pending })
        {
            A.Eq(1000L, MinigameContractReward.Total(1000, o, 2m), "total for " + o);
            A.Eq(0L, MinigameContractReward.Bonus(1000, o, 2m), "bonus for " + o);
        }
    }

    public static void T_Multiplier_is_configurable_and_floors()
    {
        A.Eq(2500L, MinigameContractReward.Total(1000, ContractOutcome.Earned, 2.5m), "2.5x");
        A.Eq(2L, MinigameContractReward.Total(1, ContractOutcome.Earned, 2.5m), "floor(2.5)");
    }

    public static void T_Default_multiplier_is_two()
    {
        A.Eq(2000L, MinigameContractReward.Total(1000, ContractOutcome.Earned), "default overload");
    }

    public static void T_Invalid_inputs()
    {
        A.Throws<ArgumentOutOfRangeException>(() => MinigameContractReward.Total(1000, ContractOutcome.Earned, 0.5m));
        A.Eq(0L, MinigameContractReward.Total(0, ContractOutcome.Earned, 2m), "nothing to multiply");
        A.Eq(-5L, MinigameContractReward.Total(-5, ContractOutcome.Earned, 2m), "non-positive base is returned unchanged");
    }

    public static void T_Overflow_is_reported_not_wrapped()
    {
        A.Throws<OverflowException>(() => MinigameContractReward.Total(long.MaxValue / 2 + 1, ContractOutcome.Earned, 2m));
    }
}
