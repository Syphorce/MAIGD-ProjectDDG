using UnityEditor;
using UnityEngine;

namespace DeathDebt.Editor
{
    public static class FrameTimeMenu
    {
        [MenuItem("Death Debt/Log Frame-Time Summary")]
        static void LogSummary()
        {
            var probe = Object.FindFirstObjectByType<FrameTimeProbe>();
            if (!EditorApplication.isPlaying || probe == null)
            {
                Debug.LogWarning("[FrameTimeProbe] Enter Play Mode in Exp1B_Arena first.");
                return;
            }
            Debug.Log($"[FrameTimeProbe] {probe.Summarize()} | {SystemInfo.graphicsDeviceName}, {Screen.width}x{Screen.height} @ {Screen.currentResolution.refreshRateRatio.value:F0} Hz, vSyncCount={QualitySettings.vSyncCount}");
        }

        [MenuItem("Death Debt/Log Frame-Time Summary", true)]
        static bool CanLog() => EditorApplication.isPlaying;
    }
}
