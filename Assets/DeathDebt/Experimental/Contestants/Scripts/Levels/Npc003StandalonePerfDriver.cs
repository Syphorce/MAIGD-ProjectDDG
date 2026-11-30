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
            // TNC-NPC-007 P0-D: a WebGL page has no command line, so the dev-build driver also starts from the page URL
            // (?npc003Perf&npc003Clock=1&npc003Label=x). Still development builds only.
            bool web = Application.platform == RuntimePlatform.WebGLPlayer && (Application.absoluteURL ?? "").Contains("npc003Perf");
            if (!web && Array.IndexOf(Environment.GetCommandLineArgs(), Flag) < 0) return;
            if (FindFirstObjectByType<ContestantDirector>() == null) return;
            new GameObject("NPC003_StandalonePerfDriver (dev build, -npc003Perf)").AddComponent<Npc003StandalonePerfDriver>();
        }

        static string Arg(string name, string fallback)
        {
            if (Application.platform == RuntimePlatform.WebGLPlayer)
            {
                string url = Application.absoluteURL ?? ""; int q = url.IndexOf('?');
                if (q >= 0)
                    foreach (var kv in url.Substring(q + 1).Split('&'))
                    {
                        int e = kv.IndexOf('=');
                        if (e > 0 && "-" + kv.Substring(0, e) == name) return Uri.UnescapeDataString(kv.Substring(e + 1));
                    }
                return fallback;
            }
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
            // TNC-FINAL-001 (HCD D-F-02): long journeys are authorized; -npc003Watchdog <s> (web: npc003Watchdog=<s>) lifts the old
            // QA-003 285 s stop so a full R1 -> R2 -> R3 -> Final Gauntlet journey can run in one session (dev builds only, as before).
            float watchdog = float.TryParse(Arg("-npc003Watchdog", "285"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var w) ? Mathf.Clamp(w, 60f, 1800f) : 285f;
            // TNC-FINAL-001 A02 QA (dev builds only): npc003Invuln=0 plays with ordinary damage (the qualifying journey); npc003Buy=1 lets
            // the autopilot spend its legitimately earned cash on cards in the shops. Defaults keep the previous behaviour.
            bool invuln = Arg("-npc003Invuln", "1") != "0";
            ContestantDirector.QaShopBuyCards = Arg("-npc003Buy", "0") == "1";
            if (Arg("-npc003Probe", "0") == "1") { var pp = TncPresentationProbe.Begin(""); if (pp != null) pp.maxSeconds = watchdog + 30f; } // A04 QA: "[A04-PROBE]" console inventory
            var p = Npc003JourneyProbe.StartQa("STANDALONE " + label + $" (dev build, vsync off, clock {clock}x, watchdog {watchdog:0}s, invuln {invuln}, buy {ContestantDirector.QaShopBuyCards})", file, invuln, clock, watchdog);
            if (p == null) { Debug.LogError("[NPC003] standalone driver: director not ready"); Application.Quit(2); yield break; }
            while (!p.Done) yield return null;
            File.AppendAllText(file, $"\n## Standalone environment\n{SystemInfo.operatingSystem}\nCPU {SystemInfo.processorType} ({SystemInfo.processorCount} threads)\nGPU {SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsMemorySize} MB, {SystemInfo.graphicsDeviceType})\nRAM {SystemInfo.systemMemorySize} MB\nscreen {Screen.width}x{Screen.height} fullscreen {Screen.fullScreen}\nquality {QualitySettings.names[QualitySettings.GetQualityLevel()]}\n");
            if (Application.platform == RuntimePlatform.WebGLPlayer)
            {
                // the browser harness collects the report from the console (IDBFS files are not reachable from outside the page)
                var text = File.ReadAllText(file);
                for (int k = 0; k < text.Length; k += 900) Debug.Log("[NPC003-REPORT] " + text.Substring(k, Math.Min(900, text.Length - k)));
                Debug.Log("[NPC003-REPORT-END]");
                yield break;
            }
            yield return new WaitForSecondsRealtime(1f);
            Application.Quit(0);
        }
    }
}
