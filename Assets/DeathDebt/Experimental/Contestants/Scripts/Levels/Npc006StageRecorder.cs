using System.Collections;
using System.IO;
using System.Text;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-006 Addendum 01 — QA ONLY recorder of a whole course stage (actual gameplay, render-to-texture, never screen pixels).
    /// Alternates two cameras: an OVERVIEW that frames the living field (or the module whose floor is warning / collapsing) from high
    /// to the side, and a THIRD-PERSON camera behind the human. Each frame gets a caption with the stage HUD line (the same text the HUD
    /// shows: mode, clock, the human's module / collapse countdown or QUALIFIED #k, qualified / racing counts) and the newest feed
    /// lines (cash taken, qualifications, collapses). Writes JPG frames + index.html with captions. It observes only.
    /// Watchdog: <see cref="seconds"/> + 60 s real (QA-003).
    /// </summary>
    public class Npc006StageRecorder : MonoBehaviour
    {
        public string outDir = "";
        public string title = "";
        public float seconds = 70f, every = 0.5f;
        public bool Done { get; private set; }
        ContestantDirector d;
        RenderTexture rt; Texture2D tex;
        readonly StringBuilder captions = new StringBuilder();
        int frames;

        public static Npc006StageRecorder Begin(string outDir, string title, float seconds, float every = 0.5f)
        {
            var d = FindFirstObjectByType<ContestantDirector>();
            if (d == null || !d.IsReady) return null;
            var r = d.gameObject.AddComponent<Npc006StageRecorder>();
            r.outDir = outDir; r.title = title; r.seconds = seconds; r.every = every;
            return r;
        }

        void Start() { d = GetComponent<ContestantDirector>(); StartCoroutine(Run()); }

        IEnumerator Run()
        {
            Directory.CreateDirectory(outDir);
            float t0 = Time.unscaledTime;
            Level02Controller lv = null; bool arena = false;
            while (Time.unscaledTime - t0 < 90f)
            {
                lv = d.Level02;
                if (lv != null && lv.IsLive) break;
                if (d.run.State == RunState.Wave && (lv == null || !lv.IsCurrentLevel)) { arena = true; lv = null; break; } // Stage 3 (ART03 arena)
                yield return null;
            }
            if (!arena && (lv == null || !lv.IsLive)) { Finish("nothing live"); yield break; }
            var go = new GameObject("NPC006 stage recorder camera");
            var cam = go.AddComponent<Camera>(); cam.enabled = false; cam.fieldOfView = 55f; cam.farClipPlane = 600f;
            var main = Camera.main; if (main != null) { cam.clearFlags = main.clearFlags; cam.backgroundColor = main.backgroundColor; }
            rt = new RenderTexture(640, 360, 24); tex = new Texture2D(640, 360, TextureFormat.RGB24, false);
            float start = Time.unscaledTime, next = 0f; int k = 0;
            while (Time.unscaledTime - start < seconds && (arena ? d.run.State == RunState.Wave : lv.IsLive || Time.unscaledTime - start < 2f))
            {
                float t = Time.unscaledTime - start;
                if (t >= next)
                {
                    next = t + every;
                    bool overview = k % 2 == 0;
                    string view = overview ? Overview(cam, lv) : Behind(cam);
                    cam.targetTexture = rt; cam.Render(); cam.targetTexture = null;
                    var prev = RenderTexture.active; RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, 640, 360), 0, 0); tex.Apply(false); RenderTexture.active = prev;
                    File.WriteAllBytes(Path.Combine(outDir, $"f{frames:000}.jpg"), tex.EncodeToJPG(72));
                    string cap = lv != null ? $"[{view}] stage {lv.LevelSeconds:0.0} s · {d.HudLineForRecording()} · {lv.HudObjectiveText()} | {d.RecentFeed(3)}"
                                            : $"[{view}] {d.HudLineForRecording()} | {d.RecentFeed(3)}";
                    captions.Append(frames == 0 ? "" : ",").Append('"').Append(Esc(cap)).Append('"');
                    frames++; k++;
                }
                yield return null;
            }
            Destroy(go);
            var html = new StringBuilder("<!doctype html><meta charset=utf-8><title>" + Esc(title) + "</title><body style='background:#111;color:#eee;font-family:sans-serif;max-width:980px'>");
            html.Append($"<h3>{Esc(title)}</h3><p>Actual gameplay (Editor Play Mode, scripted QA autopilot, not a playtest). Even frames: overview camera; odd frames: third person behind the human. Captions = the HUD line + newest feed. Frame <span id=n></span></p><img id=i width=960><p id=c style='font-size:14px'></p>");
            html.Append($"<script>const C=[{captions}];let k=0,N={frames};function s(){{document.getElementById('i').src='f'+String(k).padStart(3,'0')+'.jpg';document.getElementById('n').textContent=k+' / '+N;document.getElementById('c').textContent=C[k]||'';k=(k+1)%N;}}setInterval(s,{(int)(every * 1000)});s();</script>");
            File.WriteAllText(Path.Combine(outDir, "index.html"), html.ToString());
            Finish($"recorded {frames} frames");
        }

        /// <summary>Frames the module whose floor is warning / collapsing if any, else the bounding box of the living racers.</summary>
        string Overview(Camera cam, Level02Controller lv)
        {
            if (lv != null) foreach (var m in lv.Sequence)
                if (m != null && m.CollapseWarning && !m.Collapsed)
                {
                    var c = m.Center;
                    cam.transform.position = c + new Vector3(-16f, 17f, -9f);
                    cam.transform.LookAt(c);
                    return "overview: " + m.displayName + " WARNING";
                }
            Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity; int n = 0;
            if (!d.humanHealth.IsDefeated) { Grow(d.human.transform.position, ref min, ref max); n++; }
            foreach (var a in d.Roster) if (a.InRoster && a.Alive && !a.Qualified && (lv == null || lv.ModuleAlong(a.transform.position) != null)) { Grow(a.transform.position, ref min, ref max); n++; }
            if (n == 0) { var p = lv != null && lv.LastModule != null ? lv.LastModule.Center : d.human.transform.position; min = max = p; }
            var centre = (min + max) * 0.5f; float span = Mathf.Clamp((max - min).magnitude, 12f, 70f);
            cam.transform.position = centre + new Vector3(-0.55f, 0.75f, -0.45f) * span;
            cam.transform.LookAt(centre);
            return $"overview: field ({n} racing)";
        }

        string Behind(Camera cam)
        {
            var h = d.human.transform;
            cam.transform.position = h.position - h.forward * 5.5f + Vector3.up * 3.2f;
            cam.transform.LookAt(h.position + h.forward * 6f + Vector3.up * 1.2f);
            return "behind YOU";
        }

        static void Grow(Vector3 p, ref Vector3 min, ref Vector3 max) { min = Vector3.Min(min, p); max = Vector3.Max(max, p); }
        static string Esc(string s) => (s ?? "").Replace("\\", "/").Replace("\"", "'").Replace("<", "‹").Replace(">", "›").Replace("\n", " ");

        void Update() { }

        void Finish(string what)
        {
            if (Done) return;
            Done = true;
            File.WriteAllText(Path.Combine(outDir, "recording_log.txt"), $"# NPC-006 stage recorder: {what}\n{title}\n");
            if (rt != null) rt.Release();
            Debug.Log("[NPC006] stage recorder " + what);
        }
    }
}
