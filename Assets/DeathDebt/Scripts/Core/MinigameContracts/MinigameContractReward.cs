using System;

namespace DeathDebt.Core.MinigameContracts
{
    public static class MinigameContractReward
    {
        public static long Total(long baseGross, ContractOutcome outcome, decimal multiplier = 2m)
        {
            if (multiplier < 1m)
                throw new ArgumentOutOfRangeException(nameof(multiplier), "Multiplier must be at least 1.");
            if (baseGross <= 0) return baseGross;
            if (outcome != ContractOutcome.Earned) return baseGross;
            decimal scaled = decimal.Floor((decimal)baseGross * multiplier);
            return checked((long)scaled);
        }

        public static long Bonus(long baseGross, ContractOutcome outcome, decimal multiplier = 2m)
        {
            if (multiplier < 1m)
                throw new ArgumentOutOfRangeException(nameof(multiplier), "Multiplier must be at least 1.");
            if (baseGross <= 0) return 0;
            if (outcome != ContractOutcome.Earned) return 0;
            return checked(Total(baseGross, outcome, multiplier) - baseGross);
        }
    }
}
