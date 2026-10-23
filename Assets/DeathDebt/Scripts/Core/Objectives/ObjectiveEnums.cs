namespace DeathDebt.Core.Objectives
{
    /// <summary>The four minigame objective types (GDD Rev 2 §5.2, APPROVED D01). Serialized by value: never reorder.</summary>
    public enum ObjectiveType
    {
        Survival = 0,
        Collection = 1,
        AreaControl = 2,
        Combination = 3,
    }

    /// <summary>Area Control timing. Cumulative (with a visible meter) is the TEMP default pending HCD decision (§5.2).</summary>
    public enum AreaControlMode
    {
        /// <summary>TEMP default (not HCD-approved): time inside any zone adds up; leaving pauses the meter.</summary>
        Cumulative = 0,
        /// <summary>Alternative: leaving every zone resets the meter to zero.</summary>
        Continuous = 1,
    }

    /// <summary>How a Combination runs its components (§5.2: "simultaneously or in sequence as authored").</summary>
    public enum CombinationOrder
    {
        Simultaneous = 0,
        Sequential = 1,
    }
}
