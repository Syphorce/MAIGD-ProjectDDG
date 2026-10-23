namespace DeathDebt.Core.Objectives
{
    public enum ObjectiveStatus
    {
        NotStarted,
        Running,
        Succeeded,
        Failed,
    }

    public enum ObjectiveFailReason
    {
        None,
        TimeExpired,
        PlayerDied,
        ChildFailed,
    }
}
