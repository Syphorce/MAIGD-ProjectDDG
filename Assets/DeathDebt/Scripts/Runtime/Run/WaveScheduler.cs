using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// Feeds one wave's hazards into the shared <see cref="HazardSpawner"/> on the wave's interval, respecting the
    /// total and per-family caps (GDD v1.1 §6.2). Runs on scaled time, so pause and card choice freeze it.
    /// A spawn that finds no valid entry is retried next frame — never forced.
    /// </summary>
    public class WaveScheduler : MonoBehaviour
    {
        public HazardSpawner spawner;
        public HazardRegistry registry;

        WaveSchedule.Wave wave;
        float elapsed, nextSpawnAt;
        System.Random rng = new System.Random();

        public bool IsRunning => wave != null;
        public int SpawnedThisWave { get; private set; }

        public void SetSeed(int seed) => rng = new System.Random(seed);

        public void Begin(WaveSchedule.Wave w)
        {
            wave = w;
            elapsed = 0f;
            nextSpawnAt = w.firstSpawnDelay;
            SpawnedThisWave = 0;
        }

        public void Stop() => wave = null;

        void Update()
        {
            if (wave == null) return;
            elapsed += Time.deltaTime;
            if (elapsed < nextSpawnAt) return;

            var def = WaveSpawnPlanner.PickFamily(wave, registry.CountLive(), registry.CountLiveOf, rng);
            if (def == null || !spawner.RequestSpawn(def)) return; // at cap or no valid entry: try again next frame
            SpawnedThisWave++;
            nextSpawnAt = elapsed + wave.spawnInterval;
        }
    }
}
