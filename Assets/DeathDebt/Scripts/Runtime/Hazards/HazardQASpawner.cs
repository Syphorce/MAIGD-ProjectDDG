using UnityEngine;
using UnityEngine.InputSystem;

namespace DeathDebt
{
    /// <summary>
    /// Development-only controls for comfort sessions (GDD v1.1 §10.1) and quick loop checks:
    /// F1 Cube, F2 Half-Moon, F3 Cone, F4 toggle a slow trickle of the last type, F5 toggle invulnerability,
    /// F6 end the current wave, F7 toggle 0.25× wave durations. Manual spawns only in READY or a wave.
    /// Disabled in non-development player builds.
    /// </summary>
    public class HazardQASpawner : MonoBehaviour
    {
        public HazardSpawner spawner;
        public HazardRegistry registry;
        public PauseController pause;
        public PlayerHealthAndShield health;
        public RunStateMachine run;
        [Min(0.01f)] public float shortWaveScale = 0.25f;
        public HazardDefinition cube, halfMoon, cone;
        [Min(0.25f)] public float trickleInterval = 2f;
        [Min(1)] public int trickleCap = 3;

        HazardDefinition last;
        float trickleTimer;

        public bool TrickleOn { get; private set; }
        public bool ShortWaves => run != null && run.waveDurationScale < 1f;

        void Awake()
        {
            if (!Debug.isDebugBuild) enabled = false;
            if (!Application.isEditor) Debug.Log($"[HazardQASpawner] QA keys {(enabled ? "ENABLED (development build)" : "disabled (release build)")}");
        }

        void Update()
        {
            var kb = Keyboard.current;
            if (kb == null || (pause != null && pause.IsPaused)) return;
            if (run != null)
            {
                if (kb.f6Key.wasPressedThisFrame) run.CompleteWave();
                if (kb.f7Key.wasPressedThisFrame) run.waveDurationScale = ShortWaves ? 1f : shortWaveScale;
                if (run.State != RunState.Ready && run.State != RunState.Wave) return;
            }
            if (kb.f1Key.wasPressedThisFrame) Spawn(cube);
            if (kb.f2Key.wasPressedThisFrame) Spawn(halfMoon);
            if (kb.f3Key.wasPressedThisFrame) Spawn(cone);
            if (kb.f4Key.wasPressedThisFrame) { TrickleOn = !TrickleOn; trickleTimer = 0f; }
            if (kb.f5Key.wasPressedThisFrame && health != null) health.Invulnerable = !health.Invulnerable;

            if (TrickleOn && last != null)
            {
                trickleTimer += Time.deltaTime;
                if (trickleTimer >= trickleInterval)
                {
                    trickleTimer = 0f;
                    if (registry.CountLiveOf(last) < trickleCap) spawner.RequestSpawn(last);
                }
            }
        }

        void Spawn(HazardDefinition def)
        {
            last = def;
            spawner.RequestSpawn(def);
        }
    }
}
