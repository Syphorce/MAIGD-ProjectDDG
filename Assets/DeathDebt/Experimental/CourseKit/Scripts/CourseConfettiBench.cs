using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Networking;

namespace DeathDebt.Experimental.CourseKit
{
    /// <summary>
    /// EXPERIMENTAL TEST TOOL (TNC F08 confetti, F10 browser evidence). Dormant in normal play: it does nothing unless requested
    /// (Web: URL query <c>?confettiBench=1</c>; Windows player: command-line <c>-confettiBench</c>).
    ///
    /// Bench run (about 40 s): warm-up -> Enter (the same key a player presses at the Host's hand-off) -> gameplay_idle ->
    /// impacts_confetti_on (real hits through CourseActor.ApplyImpact: Heavy, then a hit every 0.4 s - re-hits while the body is down,
    /// Light pushes when it is up) -> recover -> impacts_confetti_off (same schedule, confetti master switch off) -> results.
    /// It records frame intervals per section and POSTs JSON to /perf on the serving origin (Web) or writes <c>-perfOut path</c> (Windows).
    /// The hits are real course decisions (Health, ragdoll, immunity all apply); it never edits rules or assets.
    /// </summary>
    public sealed class CourseConfettiBench : MonoBehaviour
    {
        public float warmupSeconds = 4f;
        public float sectionSeconds = 8f;
        public float hitInterval = 0.4f;

        class Section { public string name; public List<float> ms = new List<float>(); public float start, end; }
        readonly List<Section> sections = new List<Section>();
        Section cur;
        bool bench, done, posted;
        float t0, nextHit, stepT;
        int step, hitIndex;
        string status = "", summary = "";
        CourseActor actor;
        CourseImpactConfetti confetti;
        readonly StringBuilder hitLog = new StringBuilder();

        void Awake()
        {
            bench = Requested();
            if (!bench) { enabled = false; return; }
            t0 = Time.realtimeSinceStartup;
        }

        static bool Requested()
        {
            if (Application.platform == RuntimePlatform.WebGLPlayer)
            {
                string url = Application.absoluteURL ?? "";
                int q = url.IndexOf('?'); if (q < 0) return false;
                foreach (var kv in url.Substring(q + 1).Split('&')) if (kv == "confettiBench=1") return true;
                return false;
            }
            foreach (var a in System.Environment.GetCommandLineArgs()) if (a == "-confettiBench") return true;
            return false;
        }

        static string Arg(string name)
        {
            var args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++) if (args[i] == name) return args[i + 1];
            return null;
        }

        void Begin(string name) { End(); cur = new Section { name = name, start = Time.realtimeSinceStartup - t0 }; sections.Add(cur); stepT = Time.realtimeSinceStartup - t0; }
        void End() { if (cur != null) { cur.end = Time.realtimeSinceStartup - t0; cur = null; } }

        static void Keys(params Key[] k) { var kb = Keyboard.current; if (kb != null) InputSystem.QueueStateEvent(kb, new KeyboardState(k)); }

        void Hit(CourseImpactTier tier)
        {
            var p = actor.Position; var r = actor.transform.right;
            var imp = new CourseImpact { tier = tier, source = "BENCH-" + tier + "-" + (hitIndex++), sourcePosition = p - r * 1.5f + Vector3.up,
                contactPoint = p - r * 0.4f + Vector3.up, direction = r, speed = 6f };
            var d = actor.ApplyImpact(imp);
            hitLog.Append(cur != null ? cur.name : "-").Append(' ').Append(tier).Append(':').Append(d.ignored ? "ignored" : (d.rehit ? "rehit" : "accepted")).Append(' ');
        }

        void Update()
        {
            if (done) return;
            float t = Time.realtimeSinceStartup - t0;
            if (cur != null) cur.ms.Add(Time.unscaledDeltaTime * 1000f);
            if (actor == null) actor = FindFirstObjectByType<CourseActor>();
            if (confetti == null) confetti = FindFirstObjectByType<CourseImpactConfetti>();
            if (actor == null) { status = "no CourseActor"; if (t > 30f) Finish(); return; }
            float st = t - stepT;
            switch (step)
            {
                case 0: status = "warm-up"; if (t >= warmupSeconds) { Keys(Key.Enter); step = 1; stepT = t; } break;
                case 1: Keys(); if (st >= 4f) { Begin("gameplay_idle"); step = 2; } break;
                case 2: if (st >= 6f) { Begin("impacts_confetti_on"); if (confetti != null) confetti.confettiOn = true; Hit(CourseImpactTier.Heavy); nextHit = t + hitInterval; step = 3; } break;
                case 3:
                    if (t >= nextHit) { Hit(actor.IsDown || hitIndex % 6 == 0 ? CourseImpactTier.Heavy : CourseImpactTier.Light); nextHit = t + hitInterval; }
                    if (st >= sectionSeconds) { Begin("recover"); step = 4; }
                    break;
                case 4: if (st >= 2f && !actor.IsDown && !actor.IsImmune) { Begin("impacts_confetti_off"); if (confetti != null) confetti.confettiOn = false; Hit(CourseImpactTier.Heavy); nextHit = t + hitInterval; step = 5; }
                        else if (st >= 12f) { Begin("impacts_confetti_off"); if (confetti != null) confetti.confettiOn = false; nextHit = t; step = 5; } break;
                case 5:
                    if (t >= nextHit) { Hit(actor.IsDown || hitIndex % 6 == 0 ? CourseImpactTier.Heavy : CourseImpactTier.Light); nextHit = t + hitInterval; }
                    if (st >= sectionSeconds) { End(); if (confetti != null) confetti.confettiOn = true; Finish(); }
                    break;
            }
            if (!done && t > 120f) { End(); status = "TIMEOUT"; Finish(); }
            if (!done) status = (cur != null ? cur.name : "-") + " t=" + t.ToString("0.0");
        }

        static float Pct(List<float> s, float q) { if (s.Count == 0) return 0f; int i = Mathf.Clamp(Mathf.CeilToInt(q * s.Count) - 1, 0, s.Count - 1); return s[i]; }

        void Finish()
        {
            done = true;
            string I(float v) { return v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture); }
            var sb = new StringBuilder();
            sb.Append("{\"tool\":\"CourseConfettiBench\",\"build\":\"").Append(Application.platform + " " + Application.unityVersion + " " + Application.version).Append("\",");
            sb.Append("\"audienceOn\":false,\"activeSpectators\":-1,");
            sb.Append("\"screen\":\"").Append(Screen.width).Append("x").Append(Screen.height).Append("\",");
            sb.Append("\"gpu\":\"").Append(SystemInfo.graphicsDeviceName.Replace("\"", "'")).Append("\",");
            sb.Append("\"gfxApi\":\"").Append(SystemInfo.graphicsDeviceVersion.Replace("\"", "'")).Append("\",");
            sb.Append("\"cpu\":\"").Append(SystemInfo.processorType.Replace("\"", "'")).Append("\",");
            sb.Append("\"memMB\":").Append(SystemInfo.systemMemorySize).Append(",");
            sb.Append("\"status\":\"").Append(status.Replace("\"", "'")).Append("\",");
            sb.Append("\"result\":\"health=").Append(actor != null && actor.health != null ? actor.health.Current.ToString() : "?").Append("\",");
            sb.Append("\"audienceCounters\":\"").Append(confetti == null ? "no confetti" :
                "confetti bursts L/M/H=" + confetti.Bursts(CourseImpactTier.Light) + "/" + confetti.Bursts(CourseImpactTier.Medium) + "/" + confetti.Bursts(CourseImpactTier.Heavy)
                + " rehit=" + confetti.RehitBursts + " ignored=" + confetti.NoBurstIgnored + " off=" + confetti.NoBurstOff + " cap=" + confetti.maxActiveParticles).Append("\",");
            sb.Append("\"hits\":\"").Append(hitLog.ToString().Trim()).Append("\",");
            sb.Append("\"sections\":[");
            var sum = new StringBuilder("CONFETTI BENCH " + Screen.width + "x" + Screen.height + "\n");
            for (int i = 0; i < sections.Count; i++)
            {
                var s = sections[i]; var sorted = new List<float>(s.ms); sorted.Sort();
                float total = 0f; int over33 = 0, over50 = 0; foreach (var m in s.ms) { total += m; if (m > 33.4f) over33++; if (m > 50f) over50++; }
                float meanFps = total > 0f ? s.ms.Count * 1000f / total : 0f;
                float p50 = Pct(sorted, 0.5f), p95 = Pct(sorted, 0.95f), p99 = Pct(sorted, 0.99f), max = sorted.Count > 0 ? sorted[sorted.Count - 1] : 0f;
                int k = Mathf.Max(1, sorted.Count / 100); float slow = 0f; for (int j = sorted.Count - k; j < sorted.Count; j++) if (j >= 0) slow += sorted[j];
                float low1 = slow > 0f ? 1000f * k / slow : 0f;
                if (i > 0) sb.Append(",");
                sb.Append("{\"name\":\"").Append(s.name).Append("\",\"start\":").Append(I(s.start)).Append(",\"end\":").Append(I(s.end))
                  .Append(",\"frames\":").Append(s.ms.Count).Append(",\"meanFps\":").Append(I(meanFps)).Append(",\"p50ms\":").Append(I(p50))
                  .Append(",\"p95ms\":").Append(I(p95)).Append(",\"p99ms\":").Append(I(p99)).Append(",\"maxms\":").Append(I(max))
                  .Append(",\"onePctLowFps\":").Append(I(low1)).Append(",\"framesOver33ms\":").Append(over33).Append(",\"framesOver50ms\":").Append(over50).Append("}");
                sum.Append(s.name).Append(": ").Append(I(meanFps)).Append(" fps mean, p95 ").Append(I(p95)).Append(" ms, >33ms ").Append(over33).Append("\n");
            }
            sb.Append("]}");
            summary = sum.ToString();
            Debug.Log("[CourseConfettiBench] " + summary);
            string json = sb.ToString();
            if (Application.platform == RuntimePlatform.WebGLPlayer) StartCoroutine(Post(json));
            else { string path = Arg("-perfOut"); if (!string.IsNullOrEmpty(path)) { System.IO.File.WriteAllText(path, json); posted = true; } if (Arg("-quitAfterBench") != null) Application.Quit(); }
        }

        System.Collections.IEnumerator Post(string json)
        {
            string url = Application.absoluteURL; int q = url.IndexOf('?'); if (q >= 0) url = url.Substring(0, q);
            int slash = url.LastIndexOf('/'); url = url.Substring(0, slash + 1) + "perf";
            using (var req = new UnityWebRequest(url, "POST"))
            {
                req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json));
                req.downloadHandler = new DownloadHandlerBuffer();
                req.SetRequestHeader("Content-Type", "application/json");
                yield return req.SendWebRequest();
                posted = req.result == UnityWebRequest.Result.Success;
            }
        }

        void OnGUI()
        {
            if (!bench) return;
            GUI.Label(new Rect(10, 30, 900, 22), "CONFETTI BENCH (test tool) " + status + (posted ? "  results saved" : ""));
            if (done) GUI.Label(new Rect(10, 52, 900, 200), summary);
        }
    }
}
