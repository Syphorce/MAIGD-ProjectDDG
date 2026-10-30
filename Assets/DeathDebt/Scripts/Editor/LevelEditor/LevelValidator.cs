using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt.Editor
{
    public enum Severity { Error, Warning }

    public readonly struct Issue
    {
        public readonly Severity severity;
        public readonly string message;
        public readonly NodeRef node;
        public Issue(Severity severity, string message, NodeRef node) { this.severity = severity; this.message = message; this.node = node; }
        public override string ToString() => $"{severity}: {message}";
    }

    /// <summary>
    /// Editor-side validation with severities (Gate G D2). Errors block launching; warnings (marker avoidance, entry
    /// separation, cap-induced delay, events after wave end) do not, because designers place bearings deliberately.
    /// Wraps <see cref="DeathDebtLevelDefinition.Validate"/> and adds range, reference and schedule checks.
    /// </summary>
    public static class LevelValidator
    {
        /// <summary>Matches the HazardSpawner.markerAvoidDegrees default.</summary>
        public const float MarkerAvoidDegrees = 5f;
        /// <summary>Entries closer in time than this count as simultaneous for the separation warning.</summary>
        public const float SeparationWindowSeconds = 1f;
        public const int MaxEmissionsPerSpawner = 1000;

        public static List<Issue> Validate(DeathDebtLevelDefinition l)
        {
            var issues = new List<Issue>();
            if (l == null) { issues.Add(new Issue(Severity.Error, "No level loaded.", NodeRef.Level)); return issues; }

            if (l.formatVersion > DeathDebtLevelDefinition.CurrentFormatVersion)
                Error(issues, $"This level uses format {l.formatVersion}, newer than this editor ({DeathDebtLevelDefinition.CurrentFormatVersion}). Update the project before editing or launching it.", NodeRef.Level);

            foreach (var line in l.Validate().Split('\n'))
            {
                var t = line.Trim();
                if (t.Length > 0) issues.Add(new Issue(Severity.Error, t, NodeRef.Level));
            }

            if (l.rules.entrySeparationDegrees < 0f || l.rules.entrySeparationDegrees > 90f)
                Error(issues, "Rules: entry separation must be between 0 and 90 degrees.", NodeRef.Level);
            if (l.rules.authoredMaxWaitSeconds < 0f) Error(issues, "Rules: authored max wait cannot be negative.", NodeRef.Level);
            if (l.rules.authoredReleaseGapSeconds < 0f) Error(issues, "Rules: authored release gap cannot be negative.", NodeRef.Level);

            var waves = l.hazards.waves;
            for (int wi = 0; wi < waves.Count; wi++)
            {
                var w = waves[wi];
                if (w == null || !w.enabled) continue;
                var wref = new NodeRef(NodeKind.Wave, wi);
                string wn = $"Wave '{w.label}'";
                if (!Finite(w.activeSeconds, w.spawnInterval, w.firstSpawnDelay))
                {
                    Error(issues, $"{wn}: a timing value is not a number (NaN or infinity); re-enter it.", wref);
                    continue;
                }
                if (w.mode != WaveMode.Authored && w.spawnInterval < 0.1f) Error(issues, $"{wn}: spawn interval must be at least 0.1 s.", wref);
                if (w.firstSpawnDelay < 0f) Error(issues, $"{wn}: first spawn delay cannot be negative.", wref);
                if (w.mode == WaveMode.Random && HasEnabledSpawners(w))
                    Warn(issues, $"{wn}: is Random, so its authored spawners are ignored.", wref);

                bool tooMany = false;
                for (int gi = 0; gi < w.groups.Count; gi++)
                {
                    var g = w.groups[gi];
                    if (g == null) continue;
                    var gref = new NodeRef(NodeKind.Group, wi, gi);
                    if (!Finite(g.startTime)) { Error(issues, $"{wn} / '{g.name}': start time is not a number; re-enter it.", gref); tooMany = true; }
                    if (g.startTime < 0f) Error(issues, $"{wn} / '{g.name}': start time cannot be negative.", gref);
                    if (g.maxActive < 0) Error(issues, $"{wn} / '{g.name}': max active cannot be negative.", gref);
                    for (int si = 0; si < g.spawners.Count; si++)
                    {
                        var s = g.spawners[si];
                        if (s == null) continue;
                        var sref = new NodeRef(NodeKind.Spawner, wi, gi, si);
                        string sn = $"{wn} / '{g.name}' / spawner {si + 1}";
                        if (!Finite(s.bearingDegrees, s.angularSweepPerShot, s.aimDegrees, s.delay, s.interval, s.duration) ||
                            !Finite(s.speed, s.warningDuration, s.lifetime))
                        {
                            Error(issues, $"{sn}: a value is not a number (NaN or infinity); re-enter it.", sref);
                            tooMany = true; // skip the schedule checks, which would iterate on it
                            continue;
                        }
                        if (s.delay < 0f) Error(issues, $"{sn}: delay cannot be negative.", sref);
                        if (s.interval <= 0f) Error(issues, $"{sn}: interval must be above 0.", sref);
                        if (s.count < 0) Error(issues, $"{sn}: count cannot be negative.", sref);
                        if (s.duration < 0f) Error(issues, $"{sn}: duration cannot be negative.", sref);
                        if (s.speed < 0f || s.warningDuration < 0f || s.lifetime < 0f) Error(issues, $"{sn}: overrides cannot be negative.", sref);
                        if (s.enabled && w.mode != WaveMode.Random && string.IsNullOrEmpty(s.cannonId) && s.hazard != null && !s.hazard.IsCannon)
                            Warn(issues, $"{sn}: fires from a wall bearing (legacy compatibility only). Use a cannon hazard (e.g. CannonCubeHazard) for production levels.", sref);
                        if (s.enabled && !string.IsNullOrEmpty(s.cannonId) && s.hazard != null)
                        {
                            var bound = l.FindCannon(s.cannonId);
                            if (bound != null && bound.Kind != s.hazard.kind)
                                Warn(issues, $"{sn}: its hazard is a {s.hazard.kind} but the bound cannon is a {bound.Kind}; the cannon will fire the spawner's hazard.", sref);
                        }
                        if (s.enabled && w.mode != WaveMode.Random && s.interval > 0f && LevelTimeline.EmissionCount(s) > MaxEmissionsPerSpawner)
                        {
                            Error(issues, $"{sn}: emits more than {MaxEmissionsPerSpawner} times; lower the count or duration.", sref);
                            tooMany = true;
                        }
                    }
                }
                if (w.mode != WaveMode.Random && !tooMany) ScheduleChecks(issues, l, w, wi, wn);
            }

            foreach (var e in l.powerUps.events)
            {
                if (e == null) continue;
                if (e.pool.Contains(null)) Error(issues, "A card event pool has an empty (missing) card reference.", NodeRef.Level);
                if (e.guaranteed.Contains(null)) Error(issues, "A card event guaranteed list has an empty (missing) card reference.", NodeRef.Level);
            }
            return issues;
        }

        public static bool HasErrors(IReadOnlyList<Issue> issues)
        {
            foreach (var i in issues) if (i.severity == Severity.Error) return true;
            return false;
        }

        /// <summary>Invalid levels must not launch (G16).</summary>
        public static bool CanLaunch(DeathDebtLevelDefinition l) => !HasErrors(Validate(l));

        static void ScheduleChecks(List<Issue> issues, DeathDebtLevelDefinition l, LevelWave w, int wi, string wn)
        {
            var wref = new NodeRef(NodeKind.Wave, wi);
            var emissions = LevelTimeline.Emissions(w, l.rules);
            if (emissions.Count == 0) return;

            // Marker avoidance: once per spawner.
            var flagged = new HashSet<LevelSpawner>();
            foreach (var e in emissions)
                if (HazardEntryPicker.IsNearMarker(e.bearing, MarkerAvoidDegrees) && flagged.Add(e.spawner))
                    Warn(issues, $"{wn}: a spawner enters within {MarkerAvoidDegrees:0}° of a compass marker (bearing {e.bearing:0.#}°).", wref);

            // Emissions that can never fire, and wave-end expiry.
            int late = 0;
            foreach (var e in emissions) if (e.plannedTime >= w.activeSeconds) late++;
            if (late == emissions.Count) Warn(issues, $"{wn}: every authored emission is planned after the wave ends ({w.activeSeconds:0.#} s); nothing will fire.", wref);
            else if (late > 0) Warn(issues, $"{wn}: {late} authored emission(s) are planned after the wave ends and will expire.", wref);

            // Entry separation between near-simultaneous emissions.
            int close = 0;
            for (int i = 0; i < emissions.Count; i++)
                for (int j = i + 1; j < emissions.Count; j++)
                {
                    if (emissions[j].plannedTime - emissions[i].plannedTime >= SeparationWindowSeconds) break;
                    float d = Mathf.Abs(Mathf.DeltaAngle(emissions[i].bearing, emissions[j].bearing));
                    if (d < l.rules.entrySeparationDegrees) close++;
                }
            if (close > 0) Warn(issues, $"{wn}: {close} pair(s) of near-simultaneous entries are closer than {l.rules.entrySeparationDegrees:0}°.", wref);

            // Cap-induced delay: more concurrent hazards than the wave allows.
            int peak = 0;
            for (int i = 0; i < emissions.Count; i++)
            {
                int live = 0;
                for (int j = 0; j <= i; j++)
                    if (emissions[j].plannedTime + ActiveSeconds(emissions[j]) > emissions[i].plannedTime) live++;
                if (live > peak) peak = live;
            }
            if (peak > w.maxActive)
                Warn(issues, $"{wn}: up to {peak} hazards could be live at once but the wave cap is {w.maxActive}. Warning only, the level still launches: extra emissions wait up to {l.rules.authoredMaxWaitSeconds:0.#} s for room, then are skipped. Raise Max Active or space the spawners out to avoid it.", wref);
        }

        /// <summary>
        /// Why the wave can't be simulated for the live preview (non-finite values or a runaway emission count), or null.
        /// Keeps a typo like Duration 100000 from freezing the Editor; the issue list reports the same problem as an error.
        /// </summary>
        public static string PreviewBlocker(LevelWave w)
        {
            if (w == null || w.mode == WaveMode.Random) return null;
            if (!Finite(w.activeSeconds, w.spawnInterval, w.firstSpawnDelay)) return "a wave timing value is not a number";
            foreach (var g in w.groups)
            {
                if (g == null || !g.enabled) continue;
                if (!Finite(g.startTime)) return $"group '{g.name}' start time is not a number";
                foreach (var s in g.spawners)
                {
                    if (s == null || !s.enabled) continue;
                    if (!Finite(s.bearingDegrees, s.angularSweepPerShot, s.aimDegrees, s.delay, s.interval, s.duration) || !Finite(s.speed, s.warningDuration, s.lifetime))
                        return $"a spawner in '{g.name}' has a value that is not a number";
                    if (s.interval > 0f && LevelTimeline.EmissionCount(s) > MaxEmissionsPerSpawner)
                        return $"a spawner in '{g.name}' emits more than {MaxEmissionsPerSpawner} times";
                }
            }
            return null;
        }

        static bool Finite(params float[] values)
        {
            foreach (var v in values) if (float.IsNaN(v) || float.IsInfinity(v)) return false;
            return true;
        }

        static float ActiveSeconds(EmissionRecord e)
        {
            var h = e.spawner.hazard;
            float warn = e.overrides.warningDuration > 0f ? e.overrides.warningDuration : h.warningTime;
            float life = e.overrides.lifetime > 0f ? e.overrides.lifetime : h.lifetime;
            return warn + life;
        }

        static bool HasEnabledSpawners(LevelWave w)
        {
            foreach (var g in w.groups)
                if (g != null && g.enabled)
                    foreach (var s in g.spawners) if (s != null && s.enabled) return true;
            return false;
        }

        static void Error(List<Issue> list, string m, NodeRef n) => list.Add(new Issue(Severity.Error, m, n));
        static void Warn(List<Issue> list, string m, NodeRef n) => list.Add(new Issue(Severity.Warning, m, n));
    }
}
