using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// Feeds one wave's hazards into the shared <see cref="HazardSpawner"/> on the wave's interval, respecting the
    /// total and per-family caps (GDD v1.1 §6.2). Runs on scaled time, so pause and card choice freeze it.
    /// A spawn that finds no valid entry is retried next frame — never forced.
    /// Level waves in Authored/Mixed mode also fire their authored emissions (Gate G, D2 rules in <see cref="AuthoredWaveRunner"/>).
    /// </summary>
    public class WaveScheduler : MonoBehaviour, IAuthoredHost
    {
        public HazardSpawner spawner;
        public HazardRegistry registry;
        /// <summary>Authored-spawn rules of the active level; defaults apply on the legacy path.</summary>
        public LevelRules rules = new LevelRules();

        WaveSchedule.Wave wave;
        float elapsed, nextSpawnAt;
        bool randomActive;
        AuthoredWaveRunner authored;
        readonly Dictionary<Hazard, EmissionRecord> launched = new Dictionary<Hazard, EmissionRecord>();
        System.Random rng = new System.Random();

        public bool IsRunning => wave != null;
        public int SpawnedThisWave { get; private set; }
        /// <summary>Emission log of the current (or last) authored wave; empty for Random waves.</summary>
        public IReadOnlyList<EmissionRecord> Emissions =>
            authored != null ? authored.Records : (IReadOnlyList<EmissionRecord>)System.Array.Empty<EmissionRecord>();

        public void SetSeed(int seed) => rng = new System.Random(seed);

        void OnEnable() { if (registry != null) registry.HazardFinished += OnHazardFinished; }
        void OnDisable() { if (registry != null) registry.HazardFinished -= OnHazardFinished; }

        public void Begin(WaveSchedule.Wave w)
        {
            wave = w;
            elapsed = 0f;
            nextSpawnAt = w.firstSpawnDelay;
            SpawnedThisWave = 0;
            launched.Clear();
            var lw = w as LevelWave;
            randomActive = lw == null || lw.mode != WaveMode.Authored;
            authored = lw != null && lw.mode != WaveMode.Random ? new AuthoredWaveRunner(lw, rules ?? new LevelRules()) : null;
        }

        public void Stop()
        {
            authored?.End();
            launched.Clear();
            wave = null;
            // Wave end, defeat, intermission: cannons retract along their deploy path (no impact while retracting).
            if (spawner != null && spawner.cannons != null) spawner.cannons.RetractAll();
        }

        void Update()
        {
            if (wave == null) return;
            elapsed += Time.deltaTime;
            authored?.Tick(elapsed, this);
            if (randomActive) TickRandom();
        }

        void TickRandom()
        {
            if (elapsed < nextSpawnAt) return;
            var def = WaveSpawnPlanner.PickFamily(wave, registry.CountLive(), registry.CountLiveOf, rng);
            if (def == null || !spawner.RequestSpawn(def)) return; // at cap or no valid entry: try again next frame
            SpawnedThisWave++;
            nextSpawnAt = elapsed + wave.spawnInterval;
        }

        // ---- IAuthoredHost ----
        public int LiveTotal => registry.CountLive();

        public bool BeginWarning(EmissionRecord r)
        {
            r.expectedWarningSeconds = spawner.WarningSecondsFor(r.spawner.hazard, r.overrides);
            bool started = spawner.RequestSpawnAt(new HazardSpawner.AuthoredSpawn
            {
                def = r.spawner.hazard,
                cannonId = r.spawner.cannonId,
                bearing = r.bearing,
                headingBearing = r.headingBearing,
                overrides = r.overrides,
                expired = () => elapsed >= r.deadline,
                onLaunched = h => { authored?.MarkLaunched(r, elapsed); launched[h] = r; },
                onAbandoned = () => authored?.MarkAbandoned(r),
            });
            if (started) SpawnedThisWave++;
            return started;
        }

        void OnHazardFinished(Hazard h)
        {
            if (launched.TryGetValue(h, out var r)) { launched.Remove(h); authored?.MarkFinished(r); }
        }
    }
}
