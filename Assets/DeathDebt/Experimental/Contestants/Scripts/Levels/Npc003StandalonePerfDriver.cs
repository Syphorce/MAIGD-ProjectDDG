using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-003 DR-07 — DEVELOPMENT-BUILD-ONLY standalone performance driver. It does nothing unless ALL of these hold:
    /// a development player (<see cref="Debug.isDebugBuild"/>, never the Editor), the command-line flag <c>-npc003Perf</c>, and an
    /// experiment scene with a <see cref="ContestantDirector"/>. Then it starts a SCRIPTED journey (QA autopilot, QA-invulnerable,
    /// in-memory profile, optional clock <c>-npc003Clock 1</c>), writes the journey report to persistentDataPath/NPC003/ and quits.
    /// A normal launch (no flag) or a release build never activates autopilot, invulnerability, an accelerated clock or a direct launch.
    /// </summary>
    public class Npc003StandalonePerfDriver : MonoBehaviour
    {
        public const string Flag = "-npc003Perf";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (Application.isEditor || !Debug.isDebugBuild) return;
            if (Array.IndexOf(Environment.GetCommandLineArgs(), Flag) < 0) return;
            if (FindFirstObjectByType<ContestantDirector>() == null) return;
            new GameObject("NPC003_StandalonePerfDriver (dev build, -npc003Perf)").AddComponent<Npc003StandalonePerfDriver>();
        }

        static string Arg(string name, string fallback)
        {
            var a = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(a, name);
            return i >= 0 && i + 1 < a.Length ? a[i + 1] : fallback;
        }

        IEnumerator Start()
        {
            var d = FindFirstObjectByType<ContestantDirector>();
            float t0 = Time.realtimeSinceStartup;
            while (!d.IsReady && Time.realtimeSinceStartup - t0 < 20f) yield return null;
            float clock = float.TryParse(Arg("-npc003Clock", "1"), out var c) ? Mathf.Clamp(c, 1f, 3f) : 1f;
            string dir = Path.Combine(Application.persistentDataPath, "NPC003");
            Directory.CreateDirectory(dir);
            string label = Arg("-npc003Label", "standalone");
            string file = Path.Combine(dir, $"STANDALONE_{label}_{DateTime.Now:HHmmss}.txt");
            QualitySettings.vSyncCount = 0;           // measure headroom, not the monitor's refresh
            Application.targetFrameRate = -1;
            var p = Npc003JourneyProbe.StartQa("STANDALONE " + label + $" (dev build, vsync off, clock {clock}x)", file, true, clock, 285f);
            if (p == null) { Debug.LogError("[NPC003] standalone driver: director not ready"); Application.Quit(2); yield break; }
            while (!p.Done) yield return null;
            File.AppendAllText(file, $"\n## Standalone environment\n{SystemInfo.operatingSystem}\nCPU {SystemInfo.processorType} ({SystemInfo.processorCount} threads)\nGPU {SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsMemorySize} MB, {SystemInfo.graphicsDeviceType})\nRAM {SystemInfo.systemMemorySize} MB\nscreen {Screen.width}x{Screen.height} fullscreen {Screen.fullScreen}\nquality {QualitySettings.names[QualitySettings.GetQualityLevel()]}\n");
            yield return new WaitForSecondsRealtime(1f);
            Application.Quit(0);
        }
    }
}
