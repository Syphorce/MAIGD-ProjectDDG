using System.IO;
using UnityEditor;
using UnityEngine;

namespace DeathDebt.Editor
{
    [InitializeOnLoad]
    public static class FrameTimeMenu
    {
        static FrameTimeMenu()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        }

        [MenuItem("Death Debt/Log Frame-Time Summary")]
        static void LogSummary()
        {
            var probe = Object.FindFirstObjectByType<FrameTimeProbe>();
            if (!EditorApplication.isPlaying || probe == null)
            {
                Debug.LogWarning("[FrameTimeProbe] Enter Play Mode in Exp1B_Arena first.");
                return;
            }
            Debug.Log(BuildSummary(probe));
        }

        static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            // Test Runner sessions are not human play sessions; keep them out of the log.
            if (state != PlayModeStateChange.ExitingPlayMode || TestReportWriter.IsRunning)
                return;

            var probe = Object.FindFirstObjectByType<FrameTimeProbe>();
            if (probe == null || probe.SampleCount < 2)
                return;

            var line = BuildSummary(probe);
            Debug.Log(line);
            AppendSummary($"{System.DateTime.Now:s} {line}");
        }

        static string BuildSummary(FrameTimeProbe probe)
        {
            // Screen.* inside Editor callbacks reports the calling Editor view, not the Game view; use the camera.
            var cam = Camera.main;
            string size = cam != null ? $"{cam.pixelWidth}x{cam.pixelHeight}" : $"{Screen.width}x{Screen.height}";
            return $"[FrameTimeProbe] {probe.Summarize()} | {SystemInfo.graphicsDeviceName}, game view {size} @ {Screen.currentResolution.refreshRateRatio.value:F0} Hz, vSyncCount={QualitySettings.vSyncCount}";
        }

        static void AppendSummary(string line)
        {
            var testReportDir = EditorPrefs.GetString(TestReportWriter.DirPrefKey, "");
            if (string.IsNullOrEmpty(testReportDir))
                return;
            var logsDir = Directory.GetParent(Path.GetFullPath(testReportDir))?.FullName;
            if (string.IsNullOrEmpty(logsDir))
                return;

            var frameTimeDir = Path.Combine(logsDir, "frame-time");
            Directory.CreateDirectory(frameTimeDir);
            File.AppendAllText(Path.Combine(frameTimeDir, "frame-time.log"), line + System.Environment.NewLine);
        }

        [MenuItem("Death Debt/Log Frame-Time Summary", true)]
        static bool CanLog() => EditorApplication.isPlaying;
    }
}
