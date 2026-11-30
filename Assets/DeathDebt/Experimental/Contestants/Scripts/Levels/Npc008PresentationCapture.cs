using System.IO;
using System.Text;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-A7 QA ONLY: Game-view stills of the A7 presentation (the HUD overlays included) captured by Unity's own renderer
    /// (ScreenCapture.CaptureScreenshot: the game's frame, never desktop pixels). A still is taken ~1 s after every run-state or
    /// show-beat change, and every <see cref="every"/> s; captions (time, state, beat, minigame) go to index.txt, and the show's own
    /// event log is written at the end. Observes only; removes itself after <see cref="seconds"/> (real time).
    /// </summary>
    public class Npc008PresentationCapture : MonoBehaviour
    {
        public string outDir = "";
        public float seconds = 280f, every = 6f;
        ContestantDirector d;
        string lastKey = "";
        float changeAt = -1f, nextPeriodic, startedAt;
        int shots;
        readonly StringBuilder index = new StringBuilder();

        public static Npc008PresentationCapture Begin(string outDir, float seconds, float every = 6f)
        {
            var d = FindFirstObjectByType<ContestantDirector>();
            if (d == null) return null;
            var c = d.gameObject.AddComponent<Npc008PresentationCapture>();
            c.outDir = outDir; c.seconds = seconds; c.every = every;
            return c;
        }

        void Start()
        {
            d = GetComponent<ContestantDirector>();
            Directory.CreateDirectory(outDir);
            startedAt = Time.realtimeSinceStartup;
            nextPeriodic = startedAt + 2f;
        }

        string Key()
        {
            var run = d != null ? d.run : null;
            string st = run != null ? run.State.ToString() + (run.InFinale ? "/finale" : "") : "-";
            string beat = TncA7Show.Instance != null ? TncA7Show.Instance.BeatName : "-";
            return st + " | beat " + beat;
        }

        void Update()
        {
            float now = Time.realtimeSinceStartup;
            string k = Key();
            if (k != lastKey) { lastKey = k; changeAt = now + 1.0f; }
            if (changeAt > 0f && now >= changeAt) { changeAt = -1f; Shot("change " + k); }
            else if (now >= nextPeriodic) { nextPeriodic = now + every; Shot("periodic " + k); }
            if (now - startedAt > seconds) Finish();
        }

        void Shot(string why)
        {
            string name = $"a7_{shots:000}.png";
            ScreenCapture.CaptureScreenshot(Path.Combine(outDir, name));
            string mg = d != null && d.run != null && d.run.CurrentMinigame != null ? d.run.CurrentMinigame.name : "-";
            index.AppendLine($"{name}\t{Time.realtimeSinceStartup - startedAt:0.0}s real\tmg {mg}\t{why}");
            shots++;
            File.WriteAllText(Path.Combine(outDir, "index.txt"), index.ToString());
        }

        void OnDestroy() => WriteLog();

        void Finish() { WriteLog(); Destroy(this); }

        void WriteLog()
        {
            if (string.IsNullOrEmpty(outDir)) return;
            var s = TncA7Show.Instance;
            var sb = new StringBuilder();
            if (s != null)
            {
                sb.AppendLine($"standings {s.StandingsShown} | video plays {s.VideoPlays} | video failures {s.VideoFailures} | shops {s.ShopsOpened}");
                sb.AppendLine($"last standings human line: {s.LastStandingsHumanLine}");
                sb.AppendLine(s.Log);
            }
            else sb.AppendLine("TncA7Show not active");
            try { File.WriteAllText(Path.Combine(outDir, "a7_show_log.txt"), sb.ToString()); } catch { }
        }
    }
}
