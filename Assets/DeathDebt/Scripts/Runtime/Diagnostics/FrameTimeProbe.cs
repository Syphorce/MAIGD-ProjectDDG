using System;
using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// Records unscaled frame times while playing so frame-pacing claims (GDD v1.1 §4.2, U21/U22)
    /// come from measurements. Read <see cref="Summarize"/> from the Editor or a test.
    /// </summary>
    public class FrameTimeProbe : MonoBehaviour
    {
        [Tooltip("Frames longer than this count as spikes (25 ms ≈ a missed frame at 60 FPS with headroom).")]
        public float spikeThresholdMs = 25f;
        [Min(60)] public int capacity = 36000;
        [Tooltip("Ignore the first frames after load (scene load and shader warm-up are not gameplay pacing).")]
        [Min(0)] public int warmupFrames = 60;

        float[] samples;
        int count, next, framesSeen;

        void Awake() => samples = new float[capacity];

        public int SampleCount => count;

        // Standalone players have no Editor hook: write the session summary to the player log on quit.
        void OnApplicationQuit()
        {
            if (Application.isEditor) return;
            var cam = Camera.main;
            string size = cam != null ? $"{cam.pixelWidth}x{cam.pixelHeight}" : $"{Screen.width}x{Screen.height}";
            Debug.Log($"[FrameTimeProbe] {Summarize()} | {SystemInfo.graphicsDeviceName}, {size} @ {Screen.currentResolution.refreshRateRatio.value:F0} Hz, " +
                      $"vSyncCount={QualitySettings.vSyncCount}, debugBuild={Debug.isDebugBuild}");
        }

        public void ResetSamples() { count = 0; next = 0; }

        void Update()
        {
            if (++framesSeen <= warmupFrames) return;
            // Skip frames while paused; menu frames are not gameplay pacing.
            if (Time.timeScale == 0f) return;
            samples[next] = Time.unscaledDeltaTime * 1000f;
            next = (next + 1) % samples.Length;
            count = Mathf.Min(count + 1, samples.Length);
        }

        public string Summarize()
        {
            if (count < 2) return "FrameTimeProbe: not enough samples";
            var sorted = new float[count];
            Array.Copy(samples, sorted, count);
            Array.Sort(sorted);
            double sum = 0; int spikes = 0;
            foreach (var s in sorted) { sum += s; if (s > spikeThresholdMs) spikes++; }
            float Pct(float p) => sorted[Mathf.Clamp(Mathf.CeilToInt(p * count) - 1, 0, count - 1)];
            double avg = sum / count;
            return $"frames={count} avg={avg:F2}ms ({1000.0 / avg:F1} FPS) min={sorted[0]:F2} p50={Pct(0.5f):F2} p95={Pct(0.95f):F2} p99={Pct(0.99f):F2} max={sorted[count - 1]:F2}ms spikes>{spikeThresholdMs:0}ms={spikes}";
        }
    }
}
