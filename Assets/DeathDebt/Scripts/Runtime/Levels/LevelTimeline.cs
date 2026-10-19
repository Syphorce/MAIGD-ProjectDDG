using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt
{
    /// <summary>Pure authored-emission math: when, from which bearing, which way. No Unity objects, no randomness.</summary>
    public static class LevelTimeline
    {
        public static int EmissionCount(LevelSpawner s)
        {
            int byDuration = s.duration > 0f && s.interval > 0f ? Mathf.FloorToInt(s.duration / s.interval + 1e-4f) + 1 : int.MaxValue;
            if (s.count > 0) return Mathf.Min(s.count, byDuration);
            return byDuration == int.MaxValue ? 1 : byDuration;
        }

        public static float EmissionTime(LevelSpawner s, int index, float groupStart) =>
            groupStart + s.delay + index * s.interval;

        public static float EmissionBearing(LevelSpawner s, int index) =>
            Mathf.Repeat(s.bearingDegrees + index * s.angularSweepPerShot, 360f);

        /// <summary>Travel bearing (degrees clockwise from north) for an emission entering at <paramref name="bearing"/>.</summary>
        public static float HeadingBearing(LevelSpawner s, float bearing)
        {
            switch (s.aim)
            {
                case AimMode.HeadingAngle: return Mathf.Repeat(s.aimDegrees, 360f);
                case AimMode.AimOffsetDegrees: return Mathf.Repeat(bearing + 180f + s.aimDegrees, 360f);
                default: return Mathf.Repeat(bearing + 180f, 360f);
            }
        }

        /// <summary>Every enabled emission of the wave's groups, sorted by planned time (stable).</summary>
        public static List<EmissionRecord> Emissions(LevelWave wave, LevelRules rules)
        {
            var list = new List<EmissionRecord>();
            if (wave == null || wave.mode == WaveMode.Random) return list;
            foreach (var g in wave.groups)
            {
                if (g == null || !g.enabled) continue;
                foreach (var s in g.spawners)
                {
                    if (s == null || !s.enabled || s.hazard == null) continue;
                    int n = EmissionCount(s);
                    for (int i = 0; i < n; i++)
                    {
                        float t = EmissionTime(s, i, g.startTime);
                        float b = EmissionBearing(s, i);
                        list.Add(new EmissionRecord
                        {
                            spawner = s, group = g, index = i, plannedTime = t, bearing = b,
                            headingBearing = HeadingBearing(s, b),
                            overrides = new SpawnOverrides(s.speed, s.warningDuration, s.lifetime),
                            deadline = t + rules.authoredMaxWaitSeconds,
                        });
                    }
                }
            }
            // List.Sort is unstable; order by time, then by creation order.
            var keyed = new List<(EmissionRecord r, int i)>();
            for (int i = 0; i < list.Count; i++) keyed.Add((list[i], i));
            keyed.Sort((a, b) => a.r.plannedTime != b.r.plannedTime ? a.r.plannedTime.CompareTo(b.r.plannedTime) : a.i.CompareTo(b.i));
            for (int i = 0; i < keyed.Count; i++) list[i] = keyed[i].r;
            return list;
        }
    }
}
