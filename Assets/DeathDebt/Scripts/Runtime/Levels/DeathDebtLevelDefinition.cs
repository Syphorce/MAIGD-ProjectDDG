using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// One playable level (a minigame, GDD Rev 2 §5.2): rules, objective, objective markers, damage overrides, hazard waves
    /// and card events in a single asset (Gate G, plan §2). Sections are embedded serializable classes, so duplicating the
    /// asset is a deep copy. Hazard and card definitions are shared by reference.
    /// Format 2 (G1) adds <see cref="objective"/>, <see cref="markers"/> and <see cref="damageOverrides"/>; older data is
    /// brought up to date by <see cref="UpgradeFormat"/>.
    /// </summary>
    [CreateAssetMenu(fileName = "Level", menuName = "Death Debt/Level Definition")]
    public partial class DeathDebtLevelDefinition : ScriptableObject
    {
        public const int CurrentFormatVersion = 2;

        public string levelId = "";
        public string displayName = "Level";
        public int formatVersion = CurrentFormatVersion;
        [Tooltip("Read-only reference; arena editing is out of scope for Gate G.")]
        public ExperimentTuning arena;
        public LevelRules rules = new LevelRules();
        public LevelObjective objective = new LevelObjective();
        [Tooltip("Collection items and Area Control zones, referenced by label from the objective.")]
        public List<ObjectiveMarker> markers = new List<ObjectiveMarker>();
        [Tooltip("This minigame's damage per hazard family; families not listed use their definition's damage.")]
        public List<HazardDamageOverride> damageOverrides = new List<HazardDamageOverride>();
        [Tooltip("Payout and failure penalty when this level is played as a normal-path minigame (G2).")]
        public MinigameEconomy economy = new MinigameEconomy();
        public HazardSequence hazards = new HazardSequence();
        public PowerUpSequence powerUps = new PowerUpSequence();

        public static string NewId() => Guid.NewGuid().ToString("N");

        void OnEnable() => UpgradeFormat();

        /// <summary>
        /// Brings older data to <see cref="CurrentFormatVersion"/> in memory. 1 → 2: the objective comes from the old
        /// <c>rules.gameMode</c> (only Survival ever ran) with time limit 0 = the enabled waves' total, which keeps the
        /// old behaviour; waves, cards and IDs are untouched. Newer formats are left alone (validation reports them).
        /// Returns true if anything changed.
        /// </summary>
        public bool UpgradeFormat()
        {
            if (formatVersion >= CurrentFormatVersion) return false;
            if (formatVersion < 2)
            {
                objective = new LevelObjective { type = ObjectiveTypeFor(rules.gameMode) };
                markers ??= new List<ObjectiveMarker>();
                damageOverrides ??= new List<HazardDamageOverride>();
                rules.gameMode = GameMode.Survival;
            }
            formatVersion = CurrentFormatVersion;
            return true;
        }

        static Core.Objectives.ObjectiveType ObjectiveTypeFor(GameMode m) =>
            m == GameMode.Collect ? Core.Objectives.ObjectiveType.Collection
            : m == GameMode.Area ? Core.Objectives.ObjectiveType.AreaControl
            : Core.Objectives.ObjectiveType.Survival;

        /// <summary>Damage of one hit by <paramref name="hazard"/> in this level: its override, else the definition's.</summary>
        public int DamageFor(HazardDefinition hazard)
        {
            if (hazard == null) return 0;
            foreach (var o in damageOverrides) if (o != null && o.hazard == hazard) return o.damage;
            return hazard.damage;
        }

        /// <summary>Seconds of all enabled waves: the Survival time limit when the objective's is 0.</summary>
        public float TotalWaveSeconds()
        {
            float t = 0f;
            foreach (var w in EnabledWaves()) t += w.activeSeconds;
            return t;
        }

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
            foreach (var m in markers)
                if (m != null && string.IsNullOrEmpty(m.markerId)) m.markerId = NewId();
            foreach (var c in cannons)
                if (c != null && string.IsNullOrEmpty(c.cannonId)) c.cannonId = NewId();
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
            foreach (var m in markers) if (m != null) m.markerId = "";
            // Cannon IDs change with the copy; spawners bound to the old IDs are remapped so the copy stays self-consistent.
            var remap = new Dictionary<string, string>();
            foreach (var c in cannons) if (c != null) { string old = c.cannonId; c.cannonId = NewId(); if (!string.IsNullOrEmpty(old)) remap[old] = c.cannonId; }
            foreach (var w in hazards.waves)
                if (w != null) foreach (var g in w.groups)
                    if (g != null) foreach (var s in g.spawners)
                        if (s != null && s.cannonId != null && remap.TryGetValue(s.cannonId, out var nid)) s.cannonId = nid;
            EnsureIds();
        }

        /// <summary>Human-readable errors, or an empty string when the level can run.</summary>
        public string Validate()
        {
            var sb = new StringBuilder();
            ValidateObjective(sb);
            var waves = EnabledWaves();
            if (waves.Count == 0 && !UsesExternalRuleset) sb.AppendLine("No enabled waves."); // TNC-INTEG-003: a race stage's hazards are its course pieces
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
                        else if (f.hazard.IsCannon && !HasCannonFor(f.hazard))
                            sb.AppendLine($"{wn}: family '{f.hazard.name}' is a cannon hazard but no enabled placed cannon has that Hazard, so it can never fire.");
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
                            if (!string.IsNullOrEmpty(s.cannonId) && FindCannon(s.cannonId) == null) sb.AppendLine($"{wn}: spawner '{s.spawnerId}' is bound to cannon '{s.cannonId}', which does not exist.");
                            else if (string.IsNullOrEmpty(s.cannonId) && s.hazard != null && s.hazard.IsCannon && !HasCannonFor(s.hazard))
                                sb.AppendLine($"{wn}: spawner '{s.spawnerId}' uses cannon hazard '{s.hazard.name}' but no enabled placed cannon has that Hazard, so it can never fire.");
                            if (s.interval < 0.05f && LevelTimeline.EmissionCount(s) > 1) sb.AppendLine($"{wn}: spawner '{s.spawnerId}' interval below 0.05 s.");
                            if (float.IsNaN(s.bearingDegrees) || float.IsInfinity(s.bearingDegrees)) sb.AppendLine($"{wn}: spawner '{s.spawnerId}' has an invalid bearing.");
                        }
                    }
                    if (w.mode == WaveMode.Authored && spawners == 0) sb.AppendLine($"{wn}: Authored wave has no enabled spawners.");
                }
            }

            foreach (var c in cannons)
            {
                if (c == null) continue;
                CheckId(c.cannonId, "cannon");
                if (!Finite(c.position.x) || !Finite(c.position.y) || !Finite(c.position.z) || !Finite(c.mountEuler.x) || !Finite(c.mountEuler.y) || !Finite(c.mountEuler.z))
                    sb.AppendLine($"Cannon '{c.label}': position and orientation must be numbers.");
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

        /// <summary>Markers that <paramref name="labels"/> select (empty = every marker of that kind).</summary>
        public List<ObjectiveMarker> MarkersFor(ObjectiveMarkerKind kind, List<string> labels)
        {
            var list = new List<ObjectiveMarker>();
            foreach (var m in markers)
                if (m != null && m.kind == kind && (labels == null || labels.Count == 0 || labels.Contains(m.label))) list.Add(m);
            return list;
        }

        void ValidateObjective(StringBuilder sb)
        {
            if (objective == null) { sb.AppendLine("Objective block is missing."); return; }
            var labels = new HashSet<string>();
            float arenaRadius = arena != null ? arena.arenaRadius : float.PositiveInfinity;
            foreach (var m in markers)
            {
                if (m == null) continue;
                string mn = $"Marker '{m.label}'";
                if (string.IsNullOrWhiteSpace(m.label)) sb.AppendLine("A marker has no label.");
                else if (!labels.Add(m.label)) sb.AppendLine($"{mn}: label is used by another marker.");
                if (!Finite(m.position.x) || !Finite(m.position.y) || !Finite(m.radius) || m.radius <= 0f)
                    sb.AppendLine($"{mn}: position and radius must be numbers, radius above 0.");
                else if (m.position.magnitude + m.radius > arenaRadius)
                    sb.AppendLine($"{mn}: lies outside the arena (radius {arenaRadius:0.#} m).");
            }

            var o = objective;
            ValidateMarkerUse(sb, "Objective", o.type, o.requiredCount, o.markerLabels);
            if (o.type == Core.Objectives.ObjectiveType.Combination)
            {
                if (o.components.Count < 2) sb.AppendLine("Combination: needs at least 2 components.");
                for (int i = 0; i < o.components.Count; i++)
                {
                    var c = o.components[i];
                    if (c == null) continue;
                    if (c.type == Core.Objectives.ObjectiveType.Combination) sb.AppendLine($"Combination component {i + 1}: can't be a Combination.");
                    else ValidateMarkerUse(sb, $"Combination component {i + 1}", c.type, c.requiredCount, c.markerLabels);
                }
            }
            foreach (var line in ObjectiveSpecErrors()) sb.AppendLine(line);

            foreach (var d in damageOverrides)
                if (d != null && d.hazard == null) sb.AppendLine("A damage override has no hazard.");
        }

        void ValidateMarkerUse(StringBuilder sb, string what, Core.Objectives.ObjectiveType type, int requiredCount, List<string> labels)
        {
            var kind = type == Core.Objectives.ObjectiveType.AreaControl ? ObjectiveMarkerKind.ControlZone : ObjectiveMarkerKind.CollectItem;
            bool usesMarkers = type == Core.Objectives.ObjectiveType.Collection || type == Core.Objectives.ObjectiveType.AreaControl;
            foreach (var label in labels)
            {
                var m = markers.Find(x => x != null && x.label == label);
                if (m == null) sb.AppendLine($"{what}: marker '{label}' doesn't exist.");
                else if (!usesMarkers) sb.AppendLine($"{what}: a {type} objective doesn't use markers ('{label}').");
                else if (m.kind != kind) sb.AppendLine($"{what}: marker '{label}' is a {m.kind}, expected {kind}.");
            }
            if (!usesMarkers) return;
            int count = MarkersFor(kind, labels).Count;
            if (type == Core.Objectives.ObjectiveType.Collection && count < Mathf.Max(1, requiredCount))
                sb.AppendLine($"{what}: needs {Mathf.Max(1, requiredCount)} item marker(s), has {count}.");
            if (type == Core.Objectives.ObjectiveType.AreaControl && count == 0)
                sb.AppendLine($"{what}: needs at least one zone marker.");
        }

        static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
    }
}
