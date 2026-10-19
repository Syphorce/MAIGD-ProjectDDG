using UnityEngine;

namespace DeathDebt
{
    /// <summary>Pure arena placement math shared by <see cref="HazardSpawner"/> and (later) the editor preview.</summary>
    public static class SpawnGeometry
    {
        public static float EntryRadius(float arenaRadius, float entryInset) => arenaRadius - entryInset;

        /// <summary>Hazard entry point on the floor plane (y = 0) for a wall bearing.</summary>
        public static Vector3 EntryPoint(float bearingDegrees, float arenaRadius, float entryInset) =>
            HazardEntryPicker.DirectionFromBearing(bearingDegrees) * EntryRadius(arenaRadius, entryInset);

        public static Vector3 PlatePosition(float bearingDegrees, float arenaRadius, float plateInset, float eyeHeight) =>
            HazardEntryPicker.DirectionFromBearing(bearingDegrees) * (arenaRadius - plateInset) + Vector3.up * eyeHeight;

        public static Quaternion PlateRotation(float bearingDegrees) =>
            Quaternion.LookRotation(-HazardEntryPicker.DirectionFromBearing(bearingDegrees), Vector3.up);
    }
}
