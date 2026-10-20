using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace DeathDebt.Editor
{
    public enum DummyMode { Stationary, CircleStrafe }

    /// <summary>The assumed player for indicative previews (plan §6). Editor-only; never stored in the level.</summary>
    [System.Serializable]
    public class DummyPlayer
    {
        public DummyMode mode = DummyMode.Stationary;
        /// <summary>Stationary: the position. Circle-strafe: the start point; the orbit radius is its distance from center.</summary>
        public Vector2 position = new Vector2(0f, -4f);
        [Tooltip("Circle-strafe only: degrees per second, positive = clockwise seen from above.")]
        public float degreesPerSecond = 45f;

        public Vector3 At(float t)
        {
            if (mode == DummyMode.Stationary) return new Vector3(position.x, 0f, position.y);
            float r = position.magnitude;
            float b0 = Mathf.Atan2(position.x, position.y) * Mathf.Rad2Deg; // bearing, clockwise from +Z
            return HazardEntryPicker.DirectionFromBearing(b0 + degreesPerSecond * t) * r;
        }

        public string Describe() => mode == DummyMode.Stationary
            ? $"dummy player stationary @ ({position.x:0.#}, {position.y:0.#})"
            : $"dummy player circle-strafe r {position.magnitude:0.#} m, ω {degreesPerSecond:0.#}°/s";
    }

    /// <summary>One authored emission as the preview expects it to play out.</summary>
    public class PreviewEmission
    {
        public EmissionRecord record;
        /// <summary>Linear (Cube) path: independent of the player. Others assume the dummy.</summary>
        public bool exactPath;
        /// <summary>The activation was held because the dummy stood within the min distance of the entry.</summary>
        public bool held;
        public float? endTime;
        /// <summary>When the warning plate goes away (launch, abandonment or wave end).</summary>
        public float? warningEnd;
        /// <summary>Flight samples every <see cref="PreviewResult.step"/> seconds from activation (y = eye height).</summary>
        public readonly List<Vector3> path = new List<Vector3>();
        public HazardKind kind;
        public float size;
        public Color color;

        public Vector3 EntryPoint(float arenaRadius) => SpawnGeometry.EntryPoint(record.bearing, arenaRadius, PreviewSimulator.EntryInset);

        /// <summary>Hazard position at wave time <paramref name="t"/>, or null if it is not flying then.</summary>
        public bool TryPose(float t, float step, out Vector3 pos, out Vector3 dir)
        {
            pos = dir = default;
            if (!record.activationTime.HasValue || path.Count < 2) return false;
            float a = t - record.activationTime.Value;
            if (a < 0f || (endTime.HasValue && t > endTime.Value)) return false;
            float f = a / step;
            int i = Mathf.Min(Mathf.FloorToInt(f), path.Count - 2);
            if (f > path.Count - 1 + 1e-3f) return false;
            pos = Vector3.Lerp(path[i], path[i + 1], Mathf.Clamp01(f - i));
            dir = (path[i + 1] - path[i]).normalized;
            return true;
        }

        public bool InWarning(float t) =>
            record.warningTime.HasValue && t >= record.warningTime.Value && t < (warningEnd ?? float.MaxValue);
    }

    public class PreviewResult
    {
        public LevelWave wave;
        public float step;
        public float arenaRadius;
        public float eyeHeight;
        public readonly List<PreviewEmission> emissions = new List<PreviewEmission>();
        /// <summary>Random/Mixed part: nominal spawn times (first delay + k × interval), ignoring caps and pick failures.</summary>
        public readonly List<float> randomTicks = new List<float>();
        /// <summary>Peak live + warning count of the authored part.</summary>
        public int peakLive;
        public double computeMilliseconds;

        /// <summary>Timing is exact only for Authored waves of Cubes where nothing was delayed or held.</summary>
        public bool TimingExact
        {
            get
            {
                if (wave == null || wave.mode != WaveMode.Authored) return false;
                foreach (var e in emissions) if (!e.exactPath || e.held || e.record.delayed) return false;
                return true;
            }
        }

        public bool AllPathsExact
        {
            get { foreach (var e in emissions) if (!e.exactPath) return false; return wave != null && wave.mode == WaveMode.Authored; }
        }
    }

    /// <summary>
    /// Plays one wave forward in the editor (Gate G3) using the runtime rules: <see cref="LevelTimeline"/> for the plan,
    /// <see cref="AuthoredWaveRunner"/> for caps / max wait / release gap / wave-end expiry, <see cref="HazardFlight"/> for
    /// motion, and the <see cref="HazardSpawner"/> min-distance activation hold. No GameObjects, no randomness.
    /// Mirrors the HazardSpawner defaults; the Early Warning card bonus is assumed 0. Random hazards are not simulated.
    /// </summary>
    public static class PreviewSimulator
    {
        /// <summary>HazardSpawner defaults (kept in sync by a test).</summary>
        public const float EntryInset = 0.7f, PlateInset = 0.12f, MinPlayerDistance = 3.5f, ActivationRetrySeconds = 0.2f;
        public const float DefaultStep = 1f / 50f;

        public static ExperimentTuning ResolveArena(DeathDebtLevelDefinition level)
        {
            if (level != null && level.arena != null) return level.arena;
            var guids = AssetDatabase.FindAssets("t:" + nameof(ExperimentTuning));
            return guids.Length == 0 ? null : AssetDatabase.LoadAssetAtPath<ExperimentTuning>(AssetDatabase.GUIDToAssetPath(guids[0]));
        }

        public static PreviewResult Simulate(LevelWave wave, LevelRules rules, ExperimentTuning arena, DummyPlayer dummy, float step = DefaultStep)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var res = new PreviewResult
            {
                wave = wave, step = step,
                arenaRadius = arena != null ? arena.arenaRadius : 13f,
                eyeHeight = arena != null ? arena.eyeHeight : 1.65f,
            };
            if (wave == null) return res;
            dummy ??= new DummyPlayer();

            if (wave.mode != WaveMode.Authored && wave.spawnInterval > 0f)
                for (float t = wave.firstSpawnDelay; t < wave.activeSeconds && res.randomTicks.Count < 1000; t += wave.spawnInterval)
                    res.randomTicks.Add(t);

            if (wave.mode != WaveMode.Random)
                RunAuthored(res, wave, rules ?? new LevelRules(), dummy, step);

            res.computeMilliseconds = sw.Elapsed.TotalMilliseconds;
            return res;
        }

        class Host : IAuthoredHost
        {
            public int live;
            public readonly List<EmissionRecord> begun = new List<EmissionRecord>();
            public int LiveTotal => live;
            // RequestSpawnAt never refuses while spawning is enabled.
            public bool BeginWarning(EmissionRecord r) { live++; begun.Add(r); return true; }
        }

        class Active
        {
            public PreviewEmission e;
            public HazardFlight flight;
            public float warnEnd;
            public Vector3 entry;
        }

        static void RunAuthored(PreviewResult res, LevelWave wave, LevelRules rules, DummyPlayer dummy, float step)
        {
            var runner = new AuthoredWaveRunner(wave, rules);
            var map = new Dictionary<EmissionRecord, PreviewEmission>();
            foreach (var r in runner.Records)
            {
                var h = r.spawner.hazard;
                r.expectedWarningSeconds = r.overrides.warningDuration > 0f ? r.overrides.warningDuration : h.warningTime;
                var pe = new PreviewEmission
                {
                    record = r, exactPath = h.steering == HazardSteering.Linear,
                    kind = h.kind, size = h.size, color = h.color,
                };
                res.emissions.Add(pe);
                map[r] = pe;
            }

            var host = new Host();
            var warnings = new List<Active>();
            var flying = new List<Active>();
            int steps = Mathf.CeilToInt(wave.activeSeconds / step);
            for (int k = 1; k <= steps; k++)
            {
                float t = Mathf.Min(k * step, wave.activeSeconds);
                Vector3 p = dummy.At(t);

                // Flights first (the runtime registry updates hazards independently of the scheduler).
                for (int i = flying.Count - 1; i >= 0; i--)
                {
                    var a = flying[i];
                    a.flight.Step(step, p);
                    a.e.path.Add(a.flight.Position);
                    if (a.flight.IsExpired || ReachedWall(a.flight, res.arenaRadius, a.e.size))
                    {
                        a.e.endTime = t;
                        runner.MarkFinished(a.e.record);
                        host.live--;
                        flying.RemoveAt(i);
                    }
                }

                host.begun.Clear();
                runner.Tick(t, host);
                foreach (var r in host.begun)
                    warnings.Add(new Active { e = map[r], warnEnd = t + r.expectedWarningSeconds, entry = SpawnGeometry.EntryPoint(r.bearing, res.arenaRadius, EntryInset) });

                for (int i = warnings.Count - 1; i >= 0; i--)
                {
                    var a = warnings[i];
                    if (t + 1e-5f < a.warnEnd) continue;
                    if (Flat(p - a.entry).magnitude < MinPlayerDistance)
                    {
                        a.e.held = true;
                        if (AuthoredWaveRunner.IsExpired(a.e.record, t))
                        {
                            runner.MarkAbandoned(a.e.record);
                            a.e.warningEnd = t;
                            host.live--;
                            warnings.RemoveAt(i);
                        }
                        else a.warnEnd = t + ActivationRetrySeconds;
                        continue;
                    }
                    warnings.RemoveAt(i);
                    runner.MarkLaunched(a.e.record, t);
                    a.e.warningEnd = t;
                    var h = a.e.record.spawner.hazard;
                    var start = new Vector3(a.entry.x, res.eyeHeight, a.entry.z);
                    a.flight = h.Launch(start, a.e.record.HeadingVector, p, a.e.record.overrides);
                    a.e.path.Add(a.flight.Position);
                    flying.Add(a);
                }

                if (host.live > res.peakLive) res.peakLive = host.live;
            }

            // Wave end: registry.ClearAll removes warnings and hazards at once.
            runner.End();
            foreach (var a in flying) a.e.endTime = wave.activeSeconds;
            foreach (var a in warnings) a.e.warningEnd = wave.activeSeconds;
        }

        /// <summary>Same test as Hazard.ReachedWall.</summary>
        static bool ReachedWall(HazardFlight f, float arenaRadius, float size)
        {
            var flat = Flat(f.Position);
            return flat.magnitude > arenaRadius - size * 0.5f && Vector3.Dot(flat, f.Direction) > 0f;
        }

        static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        /// <summary>The wave a tree node belongs to (the first enabled wave for the level node).</summary>
        public static int WaveIndexFor(DeathDebtLevelDefinition l, NodeRef n)
        {
            if (l == null) return -1;
            if (n.kind != NodeKind.Level && n.w >= 0 && n.w < l.hazards.waves.Count) return n.w;
            for (int i = 0; i < l.hazards.waves.Count; i++) if (l.hazards.waves[i] != null && l.hazards.waves[i].enabled) return i;
            return l.hazards.waves.Count > 0 ? 0 : -1;
        }
    }
}
