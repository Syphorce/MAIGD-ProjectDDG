using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-FINAL-001 A04 — QA ONLY (added at runtime by QA tooling; never part of normal play). Records what the player can actually SEE:
    /// <list type="bullet">
    /// <item>a text inventory of every rendered presentation element: uGUI Text (enabled canvas chain, CanvasGroup alpha, colour alpha),
    /// UI Toolkit labels (displayed, visible, opacity chain, non-empty on-screen rect), and world TextMesh (renderer on, inside the
    /// player camera's frustum and not occluded by the near plane; mirrored = seen from behind);</item>
    /// <item>full-screen captures (HUD included: ScreenCapture of the game view, never desktop pixels) at every human context change,
    /// every <see cref="digEvery"/> s while the human digs, every <see cref="otherEvery"/> s otherwise;</item>
    /// <item>once per Treasure Dig, a 360° sweep from the human's eye (a temporary camera over the player camera; HUD stays on top).</item>
    /// </list>
    /// Output (Editor / desktop): JPGs + probe.tsv + inventory.txt in <see cref="outDir"/>. In WebGL the inventory is logged as
    /// "[A04-PROBE]" console lines (captures are taken by the browser harness). Watchdog <see cref="maxSeconds"/> real seconds.
    /// </summary>
    public class TncPresentationProbe : MonoBehaviour
    {
        public string outDir = "";
        public float maxSeconds = 1500f, digEvery = 2f, otherEvery = 6f, sweepSeconds = 6f, sweepAfterDigSeconds = 4f;
        public bool captureFrames = true;
        public bool Done { get; private set; }
        public int Captures { get; private set; }
        /// <summary>QA: every inventory sample that showed a race-scoped text (collapse / module title / "MODULE n OF") while digging.</summary>
        public readonly List<string> DigViolations = new List<string>();

        ContestantDirector director;
        float start, nextShot;
        PlayerContext lastCtx = (PlayerContext)(-1);
        int lastStage = -2, sweptStage = -1;
        float digSince = -1f;
        readonly StringBuilder tsv = new StringBuilder();
        readonly StringBuilder inv = new StringBuilder();
        bool busy;
        Camera sweepCam;

        public static TncPresentationProbe Begin(string outDir)
        {
            var d = FindFirstObjectByType<ContestantDirector>();
            if (d == null) return null;
            var p = d.gameObject.AddComponent<TncPresentationProbe>();
            p.director = d; p.outDir = outDir;
            return p;
        }

        void Start()
        {
            if (director == null) director = FindFirstObjectByType<ContestantDirector>();
            start = Time.realtimeSinceStartup;
            if (!string.IsNullOrEmpty(outDir) && Application.platform != RuntimePlatform.WebGLPlayer) Directory.CreateDirectory(outDir);
            tsv.Append("frame\treal_s\tcontext\tstage\tstate\tfile\tvisible_texts\n");
            TncPlayerContext.Changed += OnCtx;
        }

        void OnDestroy() { TncPlayerContext.Changed -= OnCtx; Flush(); }

        void OnCtx(PlayerContext from, PlayerContext to) { nextShot = 0f; } // capture at once, then on the context's cadence

        void Update()
        {
            if (Done || director == null || director.run == null) return;
            float real = Time.realtimeSinceStartup - start;
            if (real > maxSeconds) { Done = true; Flush(); return; }
            var ctx = TncPlayerContext.Current;
            int stage = director.run.MinigameIndex;
            if (ctx != lastCtx || stage != lastStage) { lastCtx = ctx; lastStage = stage; nextShot = 0f; digSince = ctx == PlayerContext.TreasureDig ? Time.realtimeSinceStartup : -1f; }
            if (ctx == PlayerContext.TreasureDig && sweptStage != stage && digSince > 0f && Time.realtimeSinceStartup - digSince > sweepAfterDigSeconds && !busy)
            { sweptStage = stage; StartCoroutine(Sweep(stage)); return; }
            if (busy || Time.realtimeSinceStartup < nextShot) return;
            nextShot = Time.realtimeSinceStartup + (ctx == PlayerContext.TreasureDig ? digEvery : otherEvery);
            StartCoroutine(Shot("auto"));
        }

        IEnumerator Shot(string tag)
        {
            busy = true;
            yield return new WaitForEndOfFrame();
            Record(tag);
            busy = false;
        }

        IEnumerator Sweep(int stage)
        {
            busy = true;
            var eye = PlayerCamera();
            if (eye == null) { busy = false; yield break; }
            if (sweepCam == null) { var go = new GameObject("A04 probe sweep camera (QA)"); sweepCam = go.AddComponent<Camera>(); }
            sweepCam.CopyFrom(eye);
            sweepCam.depth = eye.depth + 5f;
            sweepCam.enabled = true;
            float t0 = Time.realtimeSinceStartup;
            float yaw0 = eye.transform.eulerAngles.y;
            int shots = 0;
            while (Time.realtimeSinceStartup - t0 < sweepSeconds && TncPlayerContext.Current == PlayerContext.TreasureDig)
            {
                float k = (Time.realtimeSinceStartup - t0) / sweepSeconds;
                sweepCam.transform.position = eye.transform.position;
                sweepCam.transform.rotation = Quaternion.Euler(8f, yaw0 + 360f * k, 0f);
                yield return new WaitForEndOfFrame();
                if (shots < Mathf.FloorToInt(k * 12f) + 1) { shots++; Record($"sweep{stage + 1}_{Mathf.RoundToInt(360f * k):000}deg", sweepCam); }
            }
            sweepCam.enabled = false;
            busy = false;
        }

        Camera PlayerCamera()
        {
            var h = director.human;
            var cam = h != null && h.cameraRig != null ? h.cameraRig.GetComponentInChildren<Camera>() : null;
            return cam != null && cam.isActiveAndEnabled ? cam : Camera.main;
        }

        void Record(string tag, Camera viewOverride = null)
        {
            var ctx = TncPlayerContext.Current;
            var run = director.run;
            var texts = Inventory(viewOverride != null ? viewOverride : PlayerCamera());
            string file = "";
            if (captureFrames && Application.platform != RuntimePlatform.WebGLPlayer && !string.IsNullOrEmpty(outDir))
            {
                var tex = ScreenCapture.CaptureScreenshotAsTexture();
                if (tex != null)
                {
                    file = $"p_{Captures:00000}_{ctx}_{run.MinigameIndex + 1}_{tag}.jpg";
                    File.WriteAllBytes(Path.Combine(outDir, file), tex.EncodeToJPG(70));
                    Destroy(tex);
                }
            }
            Captures++;
            float real = Time.realtimeSinceStartup - start;
            string joined = string.Join(" | ", texts).Replace("\t", " ").Replace("\n", " / ");
            tsv.Append($"{Captures}\t{real:0.0}\t{ctx}\t{run.MinigameIndex + 1}\t{run.State}\t{file}\t{joined}\n");
            inv.Append($"== #{Captures} {real:0.0}s ctx {ctx} race {run.MinigameIndex + 1} state {run.State} {tag} {file}\n");
            foreach (var t in texts) inv.Append("   ").Append(t).Append('\n');
            if (ctx == PlayerContext.TreasureDig)
                foreach (var t in texts)
                {
                    string u = t.ToUpperInvariant();
                    if (u.Contains("COLLAPSE") || u.Contains("MODULE ") && u.Contains(" OF ") || u.Contains("MOVE ON") || u.Contains("TITLE-SIGN"))
                        DigViolations.Add($"#{Captures} {real:0.0}s race {run.MinigameIndex + 1}: {t}");
                }
            if (Application.platform == RuntimePlatform.WebGLPlayer)
                Debug.Log($"[A04-PROBE] #{Captures} {real:0.0}s ctx {ctx} race {run.MinigameIndex + 1} state {run.State} {tag} :: {joined}");
            if (Captures % 20 == 0) Flush();
        }

        /// <summary>Every presentation text the player can see now (tagged by renderer kind).</summary>
        public static List<string> Inventory(Camera view)
        {
            var list = new List<string>();
            // uGUI
            foreach (var t in FindObjectsByType<UnityEngine.UI.Text>(FindObjectsSortMode.None))
            {
                if (t == null || !t.isActiveAndEnabled || string.IsNullOrWhiteSpace(t.text) || t.color.a < 0.02f) continue;
                if (!CanvasVisible(t.transform)) continue;
                list.Add($"UGUI[{RootName(t.transform)}] {Clip(t.text)}");
            }
            // UI Toolkit
            foreach (var doc in FindObjectsByType<UIDocument>(FindObjectsSortMode.None))
            {
                if (doc == null || !doc.isActiveAndEnabled || doc.rootVisualElement == null) continue;
                doc.rootVisualElement.Query<Label>().ForEach(l =>
                {
                    if (string.IsNullOrWhiteSpace(l.text) || !ElementVisible(l)) return;
                    list.Add($"UITK[{doc.name}/{l.name}] {Clip(l.text)}");
                });
            }
            // world TextMesh
            if (view != null)
            {
                var planes = GeometryUtility.CalculateFrustumPlanes(view);
                foreach (var tm in FindObjectsByType<TextMesh>(FindObjectsSortMode.None))
                {
                    if (tm == null || string.IsNullOrWhiteSpace(tm.text) || tm.color.a < 0.02f) continue;
                    var r = tm.GetComponent<MeshRenderer>();
                    if (r == null || !r.enabled || !tm.gameObject.activeInHierarchy) continue;
                    if (!GeometryUtility.TestPlanesAABB(planes, r.bounds)) continue;
                    float dist = Vector3.Distance(view.transform.position, r.bounds.center);
                    if (dist > 120f) continue;
                    bool mirrored = Vector3.Dot(tm.transform.forward, view.transform.position - tm.transform.position) > 0f;
                    var title = tm.GetComponentInParent<TncModuleTitle>();
                    string kind = title != null && System.Array.IndexOf(title.titles, tm) >= 0 ? "TITLE-SIGN" : "WORLD";
                    list.Add($"{kind}[{tm.transform.parent?.name}] {Clip(tm.text)} ({dist:0} m{(mirrored ? ", mirrored" : "")})");
                }
            }
            return list;
        }

        static bool CanvasVisible(Transform t)
        {
            for (var p = t; p != null; p = p.parent)
            {
                var c = p.GetComponent<Canvas>(); if (c != null && !c.enabled) return false;
                var g = p.GetComponent<CanvasGroup>(); if (g != null && g.alpha < 0.02f) return false;
            }
            return true;
        }

        static bool ElementVisible(VisualElement e)
        {
            if (e.worldBound.width < 1f || e.worldBound.height < 1f) return false;
            for (var p = e; p != null; p = p.parent)
            {
                var s = p.resolvedStyle;
                if (s.display == DisplayStyle.None || s.visibility == Visibility.Hidden || s.opacity < 0.02f) return false;
            }
            return true;
        }

        static string RootName(Transform t) { while (t.parent != null) t = t.parent; return t.name; }
        static string Clip(string s) { s = s.Replace('\n', ' ').Trim(); return s.Length > 140 ? s.Substring(0, 140) + "…" : s; }

        void Flush()
        {
            if (string.IsNullOrEmpty(outDir) || Application.platform == RuntimePlatform.WebGLPlayer) return;
            try
            {
                File.WriteAllText(Path.Combine(outDir, "probe.tsv"), tsv.ToString());
                File.WriteAllText(Path.Combine(outDir, "inventory.txt"), inv.ToString() + "\n## Dig violations\n" + string.Join("\n", DigViolations) + "\n");
            }
            catch (IOException) { }
        }
    }
}
