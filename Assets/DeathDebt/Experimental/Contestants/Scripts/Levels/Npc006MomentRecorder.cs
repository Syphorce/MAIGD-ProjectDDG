using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-006 — QA ONLY (scripted evidence; added at runtime). During a full competition it renders the HUMAN's camera (render
    /// to texture; never screen pixels, so HUD overlays are not in the frames) for a few seconds after each stage hand-off (transition
    /// card) and at each Intermission, and writes the HUD feed / card text of that moment beside the frames (heal purchases appear there
    /// as "#nn bought a Heal"). Output: JPG frames + index.html + moments.txt. Observes only. Watchdog = <see cref="maxSeconds"/> real.
    /// </summary>
    public class Npc006MomentRecorder : MonoBehaviour
    {
        public ContestantDirector director;
        public string outDir = "";
        public float maxSeconds = 280f, every = 0.4f, burstSeconds = 5f;
        public bool Done { get; private set; }
        RenderTexture rt; Texture2D tex;
        readonly StringBuilder log = new StringBuilder();
        readonly List<string> frames = new List<string>();
        float start, burstUntil = -1f, next;
        string lastCard = "";
        RunState lastState;
        int burst;

        public static Npc006MomentRecorder Begin(string outDir)
        {
            var d = FindFirstObjectByType<ContestantDirector>();
            if (d == null || !d.IsReady) return null;
            var r = d.gameObject.AddComponent<Npc006MomentRecorder>();
            r.director = d; r.outDir = outDir;
            return r;
        }

        void Start()
        {
            start = Time.realtimeSinceStartup;
            Directory.CreateDirectory(outDir);
            rt = new RenderTexture(640, 360, 24); tex = new Texture2D(640, 360, TextureFormat.RGB24, false);
            lastState = director.run.State;
        }

        void Update()
        {
            if (Done) return;
            var run = director.run;
            string card = Time.unscaledTime < director.TransitionCardUntil ? director.TransitionCard : "";
            if (!string.IsNullOrEmpty(card) && card != lastCard) StartMoment($"CARD: {card}");
            lastCard = card;
            if (run.State != lastState && run.State == RunState.Intermission) StartMoment($"INTERMISSION after minigame {run.MinigameIndex + 1}");
            lastState = run.State;
            if (Time.realtimeSinceStartup < burstUntil && Time.realtimeSinceStartup >= next)
            {
                next = Time.realtimeSinceStartup + every;
                var cam = director.human != null && director.human.cameraRig != null ? director.human.cameraRig.GetComponentInChildren<Camera>() : Camera.main;
                if (cam != null)
                {
                    var prevT = cam.targetTexture;
                    cam.targetTexture = rt; cam.Render(); cam.targetTexture = prevT;
                    var prev = RenderTexture.active; RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, 640, 360), 0, 0); tex.Apply(false); RenderTexture.active = prev;
                    string f = $"m{burst:00}_{frames.Count:000}.jpg";
                    File.WriteAllBytes(Path.Combine(outDir, f), tex.EncodeToJPG(70));
                    frames.Add(f);
                }
            }
            bool result = run.State == RunState.Victory || run.State == RunState.Defeat || run.State == RunState.FinaleResult || run.State == RunState.Ending;
            if (result && !run.PresentationHeld && Time.realtimeSinceStartup > burstUntil) Finish("result " + run.State);
            else if (Time.realtimeSinceStartup - start > maxSeconds) Finish("watchdog");
        }

        void StartMoment(string what)
        {
            burst++;
            burstUntil = Time.realtimeSinceStartup + burstSeconds;
            next = 0f;
            log.Append($"\n## moment {burst} at real {Time.realtimeSinceStartup - start:0.0}s, game t {Time.time:0.0}: {what}\n");
            log.Append($"living {director.LivingContestants}/{director.AttemptPopulation}; state {director.run.State}\nHUD feed:\n");
            foreach (var f in director.Feed) log.Append("  ").Append(f.text).Append('\n');
            foreach (var h in director.HealLedger) if (h.minigame == director.run.MinigameIndex && h.outcome == NpcHealParity.Outcome.Applied) log.Append("  heal: ").Append(h.ToString()).Append('\n');
        }

        void Finish(string why)
        {
            if (Done) return;
            Done = true;
            File.WriteAllText(Path.Combine(outDir, "moments.txt"), $"# TNC-NPC-006 moment recording (human camera, scripted QA run, not a playtest) — {why}\n" + log);
            var html = new StringBuilder("<!doctype html><meta charset=utf-8><title>NPC-006 moments</title><body style='background:#111;color:#eee;font-family:sans-serif'><h3>Stage hand-offs and intermissions — the human's camera (HUD not in frames; see moments.txt)</h3><img id=i width=960><p id=n></p><script>const F=[");
            foreach (var f in frames) html.Append('"').Append(f).Append("\",");
            html.Append("];let k=0;function s(){if(!F.length)return;document.getElementById('i').src=F[k];document.getElementById('n').textContent=F[k];k=(k+1)%F.length;}setInterval(s,400);s();</script>");
            File.WriteAllText(Path.Combine(outDir, "index.html"), html.ToString());
            if (rt != null) rt.Release();
            Debug.Log($"[NPC006] moment recorder: {frames.Count} frames, {burst} moments ({why})");
        }
    }
}
