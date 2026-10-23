using System.Collections.Generic;

namespace DeathDebt.Core.Objectives
{
    /// <summary>Read-only snapshot for the HUD. Fields that do not apply to a type stay 0.</summary>
    public sealed class ObjectiveProgress
    {
        public ObjectiveType Type;
        public ObjectiveStatus Status;
        public double Progress01;
        public bool HasTimeLimit;
        /// <summary>Seconds left before the limit; 0 when there is no limit.</summary>
        public double TimeRemaining;
        public int Collected;
        public int RequiredCount;
        public double ZoneSeconds;
        public double RequiredZoneSeconds;
        public List<ObjectiveProgress> Children = new List<ObjectiveProgress>();
    }
}
