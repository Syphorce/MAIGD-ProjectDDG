using System.Collections.Generic;

namespace DeathDebt.Core.Objectives
{
    /// <summary>Input for one Tick: the zone ids the player occupies for the whole tick interval.</summary>
    public sealed class ObjectiveFrame
    {
        public static readonly ObjectiveFrame Empty = new ObjectiveFrame(new string[0]);

        public IReadOnlyList<string> OccupiedZoneIds { get; }

        public ObjectiveFrame(IReadOnlyList<string> occupiedZoneIds)
        {
            OccupiedZoneIds = occupiedZoneIds ?? new string[0];
        }

        public static ObjectiveFrame In(params string[] zoneIds)
        {
            return new ObjectiveFrame(zoneIds);
        }

        /// <summary>True when the player is in any of the wanted zones (empty wanted = any zone counts).</summary>
        public bool Occupies(List<string> wantedZoneIds)
        {
            if (OccupiedZoneIds.Count == 0) return false;
            if (wantedZoneIds == null || wantedZoneIds.Count == 0) return true;
            for (int i = 0; i < OccupiedZoneIds.Count; i++)
            {
                if (wantedZoneIds.Contains(OccupiedZoneIds[i])) return true;
            }
            return false;
        }
    }
}
