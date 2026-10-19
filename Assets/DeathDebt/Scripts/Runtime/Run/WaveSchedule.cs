using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// The four-wave trial (GDD v1.1 §6.2). Durations, families and total caps come from the GDD; spawn intervals,
    /// family weights and per-family caps are creator-approved Gate D proposals (plan D1). Tune here, not in C#.
    /// </summary>
    [CreateAssetMenu(fileName = "WaveSchedule", menuName = "Death Debt/Wave Schedule")]
    public class WaveSchedule : ScriptableObject
    {
        [Serializable]
        public class Family
        {
            public HazardDefinition hazard;
            [Min(0f)] public float weight = 1f;
            [Tooltip("Live + warning cap for this family within the wave. 0 = only the wave's total cap applies.")]
            [Min(0)] public int maxActive;
        }

        [Serializable]
        public class Wave
        {
            public string label = "The Sweep";
            [Tooltip("Active seconds; the clock stops during pause and card choice.")]
            [Min(1f)] public float activeSeconds = 20f;
            [Tooltip("Live hazards + pending warnings, all families.")]
            [Min(1)] public int maxActive = 3;
            [Min(0.1f)] public float spawnInterval = 2f;
            [Tooltip("Quiet time before the wave's first spawn.")]
            [Min(0f)] public float firstSpawnDelay = 1f;
            public List<Family> families = new List<Family>();
        }

        public List<Wave> waves = new List<Wave>();

        [Tooltip("Pending warnings are kept at least this many degrees apart around the wall, so a dodge route stays open (GDD §5).")]
        [Range(0f, 90f)] public float entrySeparationDegrees = 30f;

        public int Count => waves.Count;

        /// <summary>Human-readable problems, or an empty string when the schedule is usable.</summary>
        public string Validate()
        {
            var sb = new StringBuilder();
            if (waves.Count == 0) sb.AppendLine("No waves.");
            for (int i = 0; i < waves.Count; i++)
            {
                var w = waves[i];
                float total = 0f;
                if (w.families.Count == 0) sb.AppendLine($"Wave {i + 1}: no families.");
                foreach (var f in w.families)
                {
                    if (f.hazard == null) sb.AppendLine($"Wave {i + 1}: family without a hazard definition.");
                    total += f.weight;
                }
                if (w.families.Count > 0 && total <= 0f) sb.AppendLine($"Wave {i + 1}: family weights sum to zero.");
            }
            return sb.ToString();
        }
    }
}
