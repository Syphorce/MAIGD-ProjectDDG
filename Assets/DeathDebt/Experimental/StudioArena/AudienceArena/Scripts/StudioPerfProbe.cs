using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Networking;
using DeathDebt.Experimental.CourseKit;

namespace DeathDebt.Experimental.StudioArena.Audience
{
    /// <summary>
    /// EXPERIMENTAL TEST TOOL (TNC-F06F07 performance comparison). Dormant in normal play: it does nothing unless a bench run is requested
    /// (Web: URL query <c>?bench=1</c>; Windows player: command-line <c>-bench</c>; Editor: <see cref="benchInEditor"/>).
    ///
    /// Bench run (about 75 s): warm-up, then it records frame intervals for named sections while the real show runs:
    ///   studio_intro (establishing + Host welcome + crowd intro cheer) -> HandOff() -> handoff (crowd welcome cheer)
    ///   -> gameplay (player camera; W held to walk into the start zone, countdown, race) -> the course's own time-up result
    ///   with a TEST-ONLY in-memory race clock (<see cref="benchRaceSeconds"/>; the saved ruleset asset is never written)
    ///   -> result_hold -> result_studio (Host + crowd result reaction) -> done.
    /// Audience on/off for the run: <c>audience=0|1</c> (Web query) or <c>-audience 0|1</c> (Windows). Results: POST to
    /// <c>/perf</c> on the serving origin (Web) or a JSON file given by <c>-perfOut path</c> (Windows), plus an on-screen summary.
    /// It never changes rules, Health, positions or results; its only input is keyboard state events (W) like a player.
    /// </summary>
    public sealed class StudioPerfProbe : MonoBehaviour
    {
        public StudioShowDirector director;
        public StudioAudience audience;
        public CourseRun course;
        public bool benchInEditor = false;
        [Tooltip("TEST CONFIG: in-memory race clock for the bench run only (s).")]
        public float benchRaceSeconds = 8f;
        public float warmupSeconds = 4f;

        class Section { public string name; public List<float> ms = new List<float>(); public float start, end; }
        readonly List<Section> _sections = new List<Section>();
        Section _cur;
        bool _bench, _done, _posted, _wHeld;
        float _t0;
        string _status = "", _summary = "", _build = "";
        int _audienceParam = -1;

        void Start()
        {
            _bench = Requested(out _audienceParam);
            if (!_bench) { enabled = false; return; }
            Application.targetFrameRate = -1;   // platform default (Web: browser requestAnimationFrame)
            if (audience != null && _audienceParam >= 0) audience.audienceOn = _audienceParam == 1;
            if (course != null && course.ruleset != null)
            {
                var clone = Instantiate(course.ruleset);   // in memory only
                clone.name = course.ruleset.name + " (BENCH in-memory clock)";
                clone.race.raceSeconds = benchRaceSeconds;
                course.ruleset = clone;
            }
            _t0 = Time.realtimeSinceStartup;
            _build = Application.platform + " " + Application.unityVersion + " " + Application.version;
        }

        bool Requested(out int aud)
        {
            aud = -1;
#if UNITY_EDITOR
            if (benchInEditor) return true;
#endif
            if (Application.platform == RuntimePlatform.WebGLPlayer)
            {
                string url = Application.absoluteURL ?? "";
                int q = url.IndexOf('?'); if (q < 0) return false;
                bool b = false;
                foreach (var kv in url.Substring(q + 1).Split('&'))
                {
                    if (kv == "bench=1") b = true;
                    if (kv == "audience=0") aud = 0;
                    if (kv == "audience=1") aud = 1;
                }
                return b;
            }
            var args = System.Environment.GetCommandLineArgs();
            bool r = false;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "-bench") r = true;
                if (args[i] == "-audience" && i + 1 < args.Length) aud = args[i + 1] == "0" ? 0 : 1;
            }
            return r;
        }

        static string Arg(string name)
        {
            var args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++) if (args[i] == name) return args[i + 1];
            return null;
        }

        void Begin(string name) { End(); _cur = new Section { name = name, start = Time.realtimeSinceStartup - _t0 }; _sections.Add(_cur); }
        void End() { if (_cur != null) { _cur.end = Time.realtimeSinceStartup - _t0; _cur = null; } }

        void HoldW(bool down)
        {
            var kb = Keyboard.current; if (kb == null || _wHeld == down) return;
            _wHeld = down;
            InputSystem.QueueStateEvent(kb, down ? new KeyboardState(Key.W) : new KeyboardState());
        }

        void Update()
        {
            if (_done) return;
            float t = Time.realtimeSinceStartup - _t0;
            if (_cur != null) _cur.ms.Add(Time.unscaledDeltaTime * 1000f);
            if (director == null) { _status = "no director"; return; }
            var p = director.CurrentPhase;

            if (t < warmupSeconds) { _status = "warm-up"; return; }
            if (_sections.Count == 0) Begin("studio_intro");
            if (_cur != null && _cur.name == "studio_intro" && t >= warmupSeconds + 10f && p == StudioShowDirector.Phase.Presentation) { director.HandOff(); Begin("handoff"); }
            if (_cur != null && _cur.name == "handoff" && p == StudioShowDirector.Phase.Gameplay) Begin("gameplay");
            if (_cur != null && _cur.name == "gameplay")
            {
                // Walk forward (yaw faces the course) until the course leaves Waiting (start zone entered), then stand still.
                bool waiting = course != null && course.State == CourseState.Waiting;
                HoldW(waiting);
                if (p == StudioShowDirector.Phase.ResultHold) { HoldW(false); Begin("result_hold"); }
            }
            if (_cur != null && _cur.name == "result_hold" && p == StudioShowDirector.Phase.ResultPresentation) Begin("result_studio");
            if (_cur != null && _cur.name == "result_studio" && t - _cur.start >= 8f) { End(); Finish(); }
            if (t > 150f) { HoldW(false); End(); _status = "TIMEOUT (bench did not reach the result)"; Finish(); }
            _status = (_cur != null ? _cur.name : "-") + " phase=" + p + " t=" + t.ToString("0.0");
        }

        static float Pct(List<float> s, float q) { if (s.Count == 0) return 0f; int i = Mathf.Clamp(Mathf.CeilToInt(q * s.Count) - 1, 0, s.Count - 1); return s[i]; }

        void Finish()
        {
            _done = true;
            var sb = new StringBuilder();
            string I(float v) { return v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture); }
            sb.Append("{\"build\":\"").Append(_build).Append("\",");
            sb.Append("\"audienceOn\":").Append(audience != null && audience.audienceOn ? "true" : "false").Append(",");
            sb.Append("\"activeSpectators\":").Append(audience != null ? audience.ActiveCount : -1).Append(",");
            sb.Append("\"screen\":\"").Append(Screen.width).Append("x").Append(Screen.height).Append("\",");
            sb.Append("\"gpu\":\"").Append(SystemInfo.graphicsDeviceName.Replace("\"", "'")).Append("\",");
            sb.Append("\"gfxApi\":\"").Append(SystemInfo.graphicsDeviceVersion.Replace("\"", "'")).Append("\",");
            sb.Append("\"cpu\":\"").Append(SystemInfo.processorType.Replace("\"", "'")).Append("\",");
            sb.Append("\"memMB\":").Append(SystemInfo.systemMemorySize).Append(",");
            sb.Append("\"warmupSeconds\":").Append(I(warmupSeconds)).Append(",");
            sb.Append("\"status\":\"").Append(_status.Replace("\"", "'")).Append("\",");
            sb.Append("\"result\":\"").Append(director != null ? director.LastResultText : "").Append("\",");
            sb.Append("\"audienceCounters\":\"").Append(audience == null ? "" : "intros=" + audience.Intros + " welcomes=" + audience.Welcomes + " wins=" + audience.Wins + " losses=" + audience.Losses + " injuries=" + audience.Injuries).Append("\",");
            sb.Append("\"sections\":[");
            var sum = new StringBuilder("BENCH " + (audience != null && audience.audienceOn ? "audience ON" : "audience OFF") + "  " + Screen.width + "x" + Screen.height + "\n");
            for (int i = 0; i < _sections.Count; i++)
            {
                var s = _sections[i]; var sorted = new List<float>(s.ms); sorted.Sort();
                float total = 0f; int over33 = 0, over50 = 0; foreach (var m in s.ms) { total += m; if (m > 33.4f) over33++; if (m > 50f) over50++; }
                float meanFps = total > 0f ? s.ms.Count * 1000f / total : 0f;
                float p50 = Pct(sorted, 0.5f), p95 = Pct(sorted, 0.95f), p99 = Pct(sorted, 0.99f), max = sorted.Count > 0 ? sorted[sorted.Count - 1] : 0f;
                // "1% low" FPS = frames per second implied by the average of the slowest 1% of frame intervals
                int k = Mathf.Max(1, sorted.Count / 100); float slow = 0f; for (int j = sorted.Count - k; j < sorted.Count; j++) if (j >= 0) slow += sorted[j];
                float low1 = slow > 0f ? 1000f * k / slow : 0f;
                if (i > 0) sb.Append(",");
                sb.Append("{\"name\":\"").Append(s.name).Append("\",\"start\":").Append(I(s.start)).Append(",\"end\":").Append(I(s.end))
                  .Append(",\"frames\":").Append(s.ms.Count).Append(",\"meanFps\":").Append(I(meanFps)).Append(",\"p50ms\":").Append(I(p50))
                  .Append(",\"p95ms\":").Append(I(p95)).Append(",\"p99ms\":").Append(I(p99)).Append(",\"maxms\":").Append(I(max))
                  .Append(",\"onePctLowFps\":").Append(I(low1)).Append(",\"framesOver33ms\":").Append(over33).Append(",\"framesOver50ms\":").Append(over50);
                sb.Append(",\"ms\":[");
                for (int j = 0; j < s.ms.Count; j++) { if (j > 0) sb.Append(","); sb.Append(I(s.ms[j])); }
                sb.Append("]}");
                sum.Append(s.name).Append(": ").Append(I(meanFps)).Append(" fps mean, p95 ").Append(I(p95)).Append(" ms, 1% low ").Append(I(low1)).Append(" fps, >33ms ").Append(over33).Append("\n");
            }
            sb.Append("]}");
            _summary = sum.ToString();
            Debug.Log("[StudioPerfProbe] " + _summary);
            string json = sb.ToString();
            if (Application.platform == RuntimePlatform.WebGLPlayer) StartCoroutine(Post(json));
            else
            {
                string path = Arg("-perfOut");
                if (!string.IsNullOrEmpty(path)) { System.IO.File.WriteAllText(path, json); _posted = true; }
                if (Arg("-quitAfterBench") != null) Application.Quit();
            }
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
                _posted = req.result == UnityWebRequest.Result.Success;
            }
        }

        void OnGUI()
        {
            if (!_bench) return;
            GUI.Label(new Rect(10, 10, 900, 22), "BENCH (test tool) " + _status + (_posted ? "  results saved" : ""));
            if (_done) GUI.Label(new Rect(10, 34, 900, 200), _summary);
        }
    }
}
