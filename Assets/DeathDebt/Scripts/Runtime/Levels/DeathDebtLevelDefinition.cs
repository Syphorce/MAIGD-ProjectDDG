using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// One playable level: rules, hazard waves and card events in a single asset (Gate G, plan §2). Sections are embedded
    /// serializable classes, so duplicating the asset is a deep copy. Hazard and card definitions are shared by reference.
    /// </summary>
    [CreateAssetMenu(fileName = "Level", menuName = "Death Debt/Level Definition")]
    public class DeathDebtLevelDefinition : ScriptableObject
    {
        public const int CurrentFormatVersion = 1;

        public string levelId = "";
        public string displayName = "Level";
        public int formatVersion = CurrentFormatVersion;
        [Tooltip("Read-only reference; arena editing is out of scope for Gate G.")]
        public ExperimentTuning arena;
        public LevelRules rules = new LevelRules();
        public HazardSequence hazards = new HazardSequence();
        public PowerUpSequence powerUps = new PowerUpSequence();

        public static string NewId() => Guid.NewGuid().ToString("N");

        /// <summary>Waves that take part in a run, in order.</summary>
        public List<LevelWave> EnabledWaves()
        {
            var list = new List<LevelWave>();
            foreach (var w in hazards.waves) if (w != null && w.enabled) list.Add(w);
            return list;
        }

        /// <summary>Fills any empty ID. Existing IDs are never changed.</summary>
        public void EnsureIds()
        {
            if (string.IsNullOrEmpty(levelId)) levelId = NewId();
            foreach (var w in hazards.waves)
            {
                if (w == null) continue;
                if (string.IsNullOrEmpty(w.waveId)) w.waveId = NewId();
                foreach (var g in w.groups)
                {
                    if (g == null) continue;
                    if (string.IsNullOrEmpty(g.groupId)) g.groupId = NewId();
                    foreach (var s in g.spawners)
                        if (s != null && string.IsNullOrEmpty(s.spawnerId)) s.spawnerId = NewId();
                }
            }
            foreach (var e in powerUps.events)
                if (e != null && string.IsNullOrEmpty(e.eventId)) e.eventId = NewId();
        }

        /// <summary>Gives every level/wave/group/spawner/event a new ID (Duplicate / Save As).</summary>
        public void RegenerateIds()
        {
            levelId = "";
            foreach (var w in hazards.waves)
            {
                if (w == null) continue;
                w.waveId = "";
                foreach (var g in w.groups)
                {
                    if (g == null) continue;
                    g.groupId = "";
                    foreach (var s in g.spawners) if (s != null) s.spawnerId = "";
                }
            }
            foreach (var e in powerUps.events) if (e != null) e.eventId = "";
            EnsureIds();
        }

        /// <summary>Human-readable errors, or an empty string when the level can run.</summary>
        public string Validate()
        {
            var sb = new StringBuilder();
            if (rules.gameMode != GameMode.Survival) sb.AppendLine($"Game mode {rules.gameMode} is not supported yet; only Survival runs.");
            var waves = EnabledWaves();
            if (waves.Count == 0) sb.AppendLine("No enabled waves.");
            var ids = new HashSet<string>();
            void CheckId(string id, string what) { if (!string.IsNullOrEmpty(id) && !ids.Add(id)) sb.AppendLine($"Duplicate ID on {what}."); }
            CheckId(levelId, "level");

            for (int i = 0; i < waves.Count; i++)
            {
                var w = waves[i];
                string wn = $"Wave {i + 1}";
                CheckId(w.waveId, wn);
                if (w.activeSeconds < 1f) sb.AppendLine($"{wn}: activeSeconds must be at least 1.");
                if (w.maxActive < 1) sb.AppendLine($"{wn}: maxActive must be at least 1.");
                if (w.mode != WaveMode.Authored)
                {
                    float total = 0f;
                    if (w.families.Count == 0) sb.AppendLine($"{wn}: Random/Mixed wave has no families.");
                    foreach (var f in w.families)
                    {
                        if (f.hazard == null) sb.AppendLine($"{wn}: family without a hazard definition.");
                        total += f.weight;
                    }
                    if (w.families.Count > 0 && total <= 0f) sb.AppendLine($"{wn}: family weights sum to zero.");
                }
                if (w.mode != WaveMode.Random)
                {
                    int spawners = 0;
                    foreach (var g in w.groups)
                    {
                        if (g == null) continue;
                        CheckId(g.groupId, $"{wn} group");
                        foreach (var s in g.spawners)
                        {
                            if (s == null) continue;
                            CheckId(s.spawnerId, $"{wn} spawner");
                            if (!s.enabled) continue;
                            spawners++;
                            if (s.hazard == null) sb.AppendLine($"{wn}: spawner '{s.spawnerId}' has no hazard.");
                            if (s.interval < 0.05f && LevelTimeline.EmissionCount(s) > 1) sb.AppendLine($"{wn}: spawner '{s.spawnerId}' interval below 0.05 s.");
                            if (float.IsNaN(s.bearingDegrees) || float.IsInfinity(s.bearingDegrees)) sb.AppendLine($"{wn}: spawner '{s.spawnerId}' has an invalid bearing.");
                        }
                    }
                    if (w.mode == WaveMode.Authored && spawners == 0) sb.AppendLine($"{wn}: Authored wave has no enabled spawners.");
                }
            }

            if (powerUps.events.Count > Mathf.Max(0, waves.Count - 1))
                sb.AppendLine("More card events than gaps between waves.");
            foreach (var e in powerUps.events)
            {
                if (e == null) continue;
                CheckId(e.eventId, "card event");
                if (e.cardsPerMenu < 1) sb.AppendLine("A card event offers fewer than 1 card.");
            }
            return sb.ToString();
        }
    }
}
