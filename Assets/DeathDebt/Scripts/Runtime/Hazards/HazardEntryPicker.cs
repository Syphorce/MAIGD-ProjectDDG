using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// Chooses where a hazard enters the arena (GDD v1.1 §5 "Spawning"): on the inner perimeter, never within
    /// the minimum distance of the player, and (creator review, Gate C2) never over a compass wall marker.
    /// Pure and seedable so it can be tested deterministically.
    /// </summary>
    public static class HazardEntryPicker
    {
        /// <summary>Bearing in degrees clockwise from north (+Z), matching the wall markers at 0/90/180/270.</summary>
        public static Vector3 DirectionFromBearing(float bearingDegrees)
        {
            float a = bearingDegrees * Mathf.Deg2Rad;
            return new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
        }

        public static bool IsNearMarker(float bearingDegrees, float avoidDegrees)
        {
            float b = Mathf.Repeat(bearingDegrees, 90f);
            return Mathf.Min(b, 90f - b) < avoidDegrees;
        }

        public static bool TryPick(System.Random rng, float entryRadius, Vector3 playerPosition, float minPlayerDistance,
                                   float markerAvoidDegrees, int attempts, out float bearingDegrees, out Vector3 entry) =>
            TryPick(rng, entryRadius, playerPosition, minPlayerDistance, markerAvoidDegrees, attempts, null, 0f,
                    out bearingDegrees, out entry);

        /// <param name="blockedBearings">Bearings of entries already pending; the pick stays <paramref name="separationDegrees"/> away from each.</param>
        public static bool TryPick(System.Random rng, float entryRadius, Vector3 playerPosition, float minPlayerDistance,
                                   float markerAvoidDegrees, int attempts, IReadOnlyList<float> blockedBearings,
                                   float separationDegrees, out float bearingDegrees, out Vector3 entry)
        {
            var player = new Vector2(playerPosition.x, playerPosition.z);
            for (int i = 0; i < attempts; i++)
            {
                float bearing = (float)(rng.NextDouble() * 360.0);
                if (IsNearMarker(bearing, markerAvoidDegrees)) continue;
                if (IsNearAny(bearing, blockedBearings, separationDegrees)) continue;
                var p = DirectionFromBearing(bearing) * entryRadius;
                if (Vector2.Distance(new Vector2(p.x, p.z), player) < minPlayerDistance) continue;
                bearingDegrees = bearing;
                entry = p;
                return true;
            }
            bearingDegrees = 0f;
            entry = Vector3.zero;
            return false;
        }

        public static bool IsNearAny(float bearingDegrees, IReadOnlyList<float> others, float separationDegrees)
        {
            if (others == null || separationDegrees <= 0f) return false;
            foreach (float o in others)
                if (Mathf.Abs(Mathf.DeltaAngle(bearingDegrees, o)) < separationDegrees) return true;
            return false;
        }
    }
}
