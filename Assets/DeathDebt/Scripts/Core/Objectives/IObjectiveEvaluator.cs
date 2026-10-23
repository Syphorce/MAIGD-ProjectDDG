namespace DeathDebt.Core.Objectives
{
    public interface IObjectiveEvaluator
    {
        ObjectiveStatus Status { get; }
        ObjectiveFailReason FailReason { get; }
        /// <summary>Seconds simulated since Begin (stops at the moment of resolution).</summary>
        double Elapsed { get; }
        double Progress01 { get; }
        ObjectiveProgress Progress { get; }

        void Begin();
        void Tick(double dt, ObjectiveFrame frame);
        void ReportItemCollected(string itemId);
        void ReportPlayerDied();
        void Reset();
    }
}
