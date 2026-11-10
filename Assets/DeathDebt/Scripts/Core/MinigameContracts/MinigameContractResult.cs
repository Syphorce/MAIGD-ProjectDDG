namespace DeathDebt.Core.MinigameContracts
{
    public class MinigameContractResult
    {
        public ContractOutcome Outcome { get; }
        public int Count { get; }
        public bool BaseSucceeded { get; }

        /// <summary>A Contract never fails a minigame or run; always false.</summary>
        public bool AffectsBaseObjective => false;

        public MinigameContractResult(ContractOutcome outcome, int count, bool baseSucceeded)
        {
            Outcome = outcome;
            Count = count;
            BaseSucceeded = baseSucceeded;
        }
    }
}
