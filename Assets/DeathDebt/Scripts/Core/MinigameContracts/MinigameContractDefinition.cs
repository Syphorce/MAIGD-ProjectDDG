namespace DeathDebt.Core.MinigameContracts
{
    public class MinigameContractDefinition
    {
        public string Id { get; set; }
        public ContractMetric Metric { get; set; }
        public int Target { get; set; }
        public decimal RewardMultiplier { get; set; }
        public string[] ExcludedObjectiveTypes { get; set; }

        public static MinigameContractDefinition CleanTake()
        {
            return new MinigameContractDefinition
            {
                Id = "CC-01",
                Metric = ContractMetric.HealthLossEvents,
                Target = 0,
                RewardMultiplier = 2m,
            };
        }

        public static MinigameContractDefinition FiveForTheCameras()
        {
            return new MinigameContractDefinition
            {
                Id = "CC-02",
                Metric = ContractMetric.HitInstances,
                Target = 5,
                RewardMultiplier = 2m,
            };
        }
    }
}
