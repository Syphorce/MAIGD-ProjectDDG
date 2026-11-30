using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using DeathDebt.Experimental.Contestants;

namespace DeathDebt.Experimental.Contestants.Editor
{
    /// <summary>
    /// TNC-NPC-007 P06C evidence: fixed-pose captures comparable to the 11 HCD reference images. Render-to-texture from a temporary
    /// camera (never screen pixels), usable in Play Mode while a stage runs (course roots are only active in Play). Output PNGs go to
    /// the external evidence folder. Poses are documented in <see cref="Poses"/>; "1×" gameplay frames, not cinematics, unless noted.
    /// </summary>
    [InitializeOnLoad]
    public static class Npc007RefCaptures
    {
        // ---- automatic capture session: for each stage, launch → Play → autopilot (QA-invulnerable, 1×) → wait → capture → exit ----
        const string K = "npc007.cap.";
        public const string StatusFile = @"D:\3 - MAIGD\MAIGD-ProjectDDG-logs\TNC-NPC-007_2026-11-29\captures\CAPTURE_status.txt";
        static Npc007RefCaptures()
        {
            EditorApplication.update -= Tick; EditorApplication.update += Tick;
            // CP1r1 (visual eval D-01..D-05, E-01/E-02/E-06): event-triggered "moment" stills, armed only while a session is in Play
            TreasureDig.OnDiscovered -= OnDisc; TreasureDig.OnDiscovered += OnDisc;
            TreasureDig.OnClaimed -= OnClaim; TreasureDig.OnClaimed += OnClaim;
            TreasureDig.OnStrike -= OnStrikeEv; TreasureDig.OnStrike += OnStrikeEv;
        }
        public const int W = 1920, H = 1080;

        struct Moment { public string id; public double at; public Vector3 focus; public Vector3 fwd; public bool human; }
        static readonly System.Collections.Generic.List<Moment> pending = new System.Collections.Generic.List<Moment>();
        static int nDisc, nClaim, nStrike;
        static bool Armed => SessionState.GetBool(K + "active", false) && SessionState.GetInt(K + "phase", 0) == 2 && EditorApplication.isPlaying;
        static void OnDisc(TreasureDig d, TreasureDigRules.Chest k, string who)
        { if (Armed && nDisc < 2) { nDisc++; pending.Add(new Moment { id = $"P07_discovery_{nDisc}", at = EditorApplication.timeSinceStartup + 0.35, focus = d.ChestTop(k), fwd = d.transform.forward }); } }
        static void OnClaim(TreasureDig d, TreasureDigRules.Chest k, string who)
        {
            if (!Armed || nClaim >= 2) return;
            nClaim++;
            pending.Add(new Moment { id = $"P07_claim_{nClaim}_open", at = EditorApplication.timeSinceStartup + 0.45, focus = d.ChestTop(k), fwd = d.transform.forward });
            pending.Add(new Moment { id = $"P07_claim_{nClaim}_reward", at = EditorApplication.timeSinceStartup + 1.1, focus = d.ChestTop(k), fwd = d.transform.forward });
        }
        static void OnStrikeEv(TreasureDig d, Vector3 at, bool removal)
        {
            if (!Armed || nStrike >= 3) return;
            var h = Object.FindFirstObjectByType<ContestantDirector>()?.human;
            if (h == null || Vector3.Distance(h.transform.position, at) > 3.2f) return;
            nStrike++;
            pending.Add(new Moment { id = $"P06_human_dig_{nStrike}", at = EditorApplication.timeSinceStartup + 0.04, focus = at, human = true });
        }

        /// <summary>stages e.g. "S1,S2,S3"; waitSeconds after the stage is live (S1 18 s shows the first collapse warning).</summary>
        public static string StartSession(string stages, string outDir, string prefix, float waitSeconds = 18f)
        {
            if (SessionState.GetBool(K + "active", false)) return "REFUSED: a capture session is active";
            if (EditorApplication.isPlaying) return "REFUSED: exit Play first";
            SessionState.SetString(K + "stages", stages); SessionState.SetString(K + "out", outDir); SessionState.SetString(K + "prefix", prefix);
            pending.Clear(); nDisc = nClaim = nStrike = 0;
            SessionState.SetFloat(K + "wait", waitSeconds); SessionState.SetInt(K + "i", 0); SessionState.SetInt(K + "phase", 0); SessionState.SetBool(K + "active", true);
            Log($"STARTED {stages} → {outDir} ({prefix})");
            return "started; status " + StatusFile;
        }

        static void Log(string s) { try { Directory.CreateDirectory(Path.GetDirectoryName(StatusFile)); File.AppendAllText(StatusFile, $"[{System.DateTime.Now:HH:mm:ss}] {s}\n"); } catch { } }

        static void Tick()
        {
            if (!SessionState.GetBool(K + "active", false)) return;
            var stages = SessionState.GetString(K + "stages", "").Split(',');
            int i = SessionState.GetInt(K + "i", 0), phase = SessionState.GetInt(K + "phase", 0);
            double now = EditorApplication.timeSinceStartup;
            if (i >= stages.Length) { SessionState.SetBool(K + "active", false); if (EditorApplication.isPlaying) EditorApplication.isPlaying = false; Npc006Launch.Set(CompetitionLaunch.FullCompetition, 1, null, Npc006Preset.Standard, Npc006Experiment.Target); Log("DONE; launch restored"); return; }
            string st = stages[i].Trim();
            switch (phase)
            {
                case 0:
                    if (EditorApplication.isPlaying || EditorApplication.isCompiling || EditorApplication.isPlayingOrWillChangePlaymode) return;
                    Npc006Launch.Set(CompetitionLaunch.SingleStage, st == "S1" ? 1 : st == "S2" ? 2 : 3, null, Npc006Preset.Standard, Npc006Experiment.Target);
                    EditorApplication.isPlaying = true;
                    SessionState.SetFloat(K + "t0", (float)now); SessionState.SetInt(K + "phase", 1); Log($"{st}: entering Play");
                    return;
                case 1:
                    if (!EditorApplication.isPlaying) { if (now - SessionState.GetFloat(K + "t0", (float)now) > 60f) { Log($"{st}: Play never started — skipped"); Next(i); } return; }
                    var d = Object.FindFirstObjectByType<ContestantDirector>();
                    if (d == null || !d.IsReady) { if (now - SessionState.GetFloat(K + "t0", (float)now) > 90f) { Log($"{st}: director never ready — skipped"); EditorApplication.isPlaying = false; Next(i); } return; }
                    var p = Npc003JourneyProbe.StartQa("NPC007 capture " + st, "", true, 1f, 150f);
                    SessionState.SetFloat(K + "t1", (float)now); SessionState.SetInt(K + "phase", 2); Log($"{st}: autopilot started ({(p != null ? "ok" : "no probe")})");
                    return;
                case 2:
                    if (!EditorApplication.isPlaying) { Log($"{st}: Play ended early"); Next(i); return; }
                    for (int m = pending.Count - 1; m >= 0; m--)
                        if (now >= pending[m].at)
                        {
                            var mo = pending[m]; pending.RemoveAt(m);
                            try { Log(CaptureMoment(mo, SessionState.GetString(K + "out", ""), SessionState.GetString(K + "prefix", "cap"))); }
                            catch (System.Exception e) { Log($"moment {mo.id} failed {e.Message}"); }
                        }
                    if (now - SessionState.GetFloat(K + "t1", (float)now) < SessionState.GetFloat(K + "wait", 18f)) return;
                    try { Log(CaptureStage(st, SessionState.GetString(K + "out", ""), SessionState.GetString(K + "prefix", "cap")).Replace("\n", " ; ")); }
                    catch (System.Exception e) { Log($"{st}: capture failed {e.Message}"); }
                    SessionState.SetFloat(K + "t2", (float)now); SessionState.SetInt(K + "phase", 3);
                    return;
                case 3:
                    // the Game-view screenshot (all UI incl. UI Toolkit) is written at the end of a rendered frame: give it 1.5 s
                    if (EditorApplication.isPlaying && now - SessionState.GetFloat(K + "t2", (float)now) < 1.5f) return;
                    pending.Clear();
                    if (EditorApplication.isPlaying) EditorApplication.isPlaying = false;
                    Next(i);
                    return;
            }
        }
        static void Next(int i) { SessionState.SetInt(K + "i", i + 1); SessionState.SetInt(K + "phase", 0); }
        public struct Pose { public string id, stage, note; public Vector3 pos, look; public float fov; }

        /// <summary>Stage: S1 = Stage 1 course (L02, x≈250), S2 = Stage 2 (S2, x≈340), S3 = ART03 arena (origin).</summary>
        public static readonly Pose[] Poses =
        {
            new Pose { id = "P01A_overview_start", stage = "S1", pos = new Vector3(250f, 12f, -14f), look = new Vector3(250f, 1f, 40f), fov = 62f, note = "REF-01A start line + course + studio" },
            new Pose { id = "P01B_overhead", stage = "S1", pos = new Vector3(250f, 70f, 55f), look = new Vector3(250f, 0f, 56f), fov = 60f, note = "REF-01B overhead lanes" },
            new Pose { id = "P02_collapse_cannonlane", stage = "S1", pos = new Vector3(236f, 7f, 4f), look = new Vector3(251f, 0f, 16f), fov = 60f, note = "REF-02 collapse pursuit (Cannon Lane, warned at ≈9 s)" },
            new Pose { id = "P03_cash_route", stage = "S1", pos = new Vector3(241f, 6f, 12f), look = new Vector3(253f, 0.5f, 24f), fov = 58f, note = "REF-03 cash pickups near hazards" },
            new Pose { id = "P04_finish_qualify", stage = "S1", pos = new Vector3(250f, 9.5f, 119f), look = new Vector3(250f, 1.6f, 136f), fov = 60f, note = "REF-04 finish arch / ribbon / board" },
            new Pose { id = "P05_dig_arena", stage = "S1", pos = new Vector3(236f, 10f, 143f), look = new Vector3(250f, 1.2f, 151f), fov = 60f, note = "REF-05 Treasure Dig arena" },
            new Pose { id = "P06_dig_close", stage = "S1", pos = new Vector3(243.6f, 5.2f, 147.5f), look = new Vector3(250f, 1.0f, 150.5f), fov = 58f, note = "REF-06/07 digging, chest" },
            new Pose { id = "P08_stage2_overview", stage = "S2", pos = new Vector3(326f, 9f, 30f), look = new Vector3(340f, 0.5f, 62f), fov = 60f, note = "REF-08 Stage 2 obstacles" },
            new Pose { id = "P09_stage3_arena", stage = "S3", pos = new Vector3(0f, 6.5f, -9.5f), look = new Vector3(0f, 0.5f, 4f), fov = 62f, note = "REF-09 Stage 3 objectives" },
        };

        /// <summary>Renders the poses of one stage to PNG (1920×1080; the HUD frame P10 also at 1280×720 and 2560×1440, one file set per
        /// stage). Returns a log line per image.</summary>
        public static string CaptureStage(string stage, string outDir, string prefix)
        {
            Directory.CreateDirectory(outDir);
            var sb = new StringBuilder();
            var poses = new System.Collections.Generic.List<Pose>(Poses);
            var human = Object.FindFirstObjectByType<ContestantDirector>()?.human;
            if (human != null)
            {
                // REF-10: a third-person frame behind the human with the HUD (cinematic camera NOT used; gameplay-like 3P pose)
                var f = human.transform.forward; f.y = 0f; f = f.sqrMagnitude > 1e-4f ? f.normalized : Vector3.forward;
                var head = human.transform.position + Vector3.up * 1.6f;
                var want = human.transform.position - f * 3.4f + Vector3.up * 2.1f;
                poses.Add(new Pose { id = "P10_hud_" + stage, stage = stage, pos = Unoccluded(head, want, human.transform), look = human.transform.position + f * 6f + Vector3.up * 1.2f, fov = 62f, note = "REF-10 HUD, 3P behind the human" });
            }
            foreach (var p in poses)
            {
                if (p.stage != stage) continue;
                bool hud = p.id.StartsWith("P10_hud");
                if (!hud) { sb.AppendLine(Render(p.pos, p.look, p.fov, W, H, false, Path.Combine(outDir, $"{prefix}_{p.id}.png")) + " | " + p.note); continue; }
                foreach (var res in new[] { new Vector2Int(1280, 720), new Vector2Int(1920, 1080), new Vector2Int(2560, 1440) })
                    sb.AppendLine(Render(p.pos, p.look, p.fov, res.x, res.y, true, Path.Combine(outDir, $"{prefix}_{p.id}_{res.y}p.png")) + " | " + p.note);
                // the representative frame: Unity's own Game-view back buffer, every UI layer (uGUI + UI Toolkit) as the player sees it
                // (never desktop pixels). Written at the end of a rendered frame, in the Game view's current size and camera.
                var gv = Path.Combine(outDir, $"{prefix}_P10_gameview_{stage}.png");
                ScreenCapture.CaptureScreenshot(gv);
                sb.AppendLine(gv + " | Game view (player camera, all UI) — written at end of frame");
            }
            return sb.ToString();
        }

        /// <summary>A moment still (chest discovery / claim, or the human digging) from a pose around the focus point.</summary>
        static string CaptureMoment(Moment m, string outDir, string prefix)
        {
            Directory.CreateDirectory(outDir);
            Vector3 pos, look;
            if (m.human)
            {
                // over the human's shoulder (3P gameplay-like), looking at the struck block
                var h = Object.FindFirstObjectByType<ContestantDirector>()?.human;
                if (h == null) return $"{m.id}: no human";
                var to = m.focus - h.transform.position; to.y = 0f; to = to.sqrMagnitude > 1e-3f ? to.normalized : h.transform.forward;
                var right = Vector3.Cross(Vector3.up, to);
                pos = Unoccluded(h.transform.position + Vector3.up * 1.6f, h.transform.position - to * 2.6f + right * 0.9f + Vector3.up * 2.0f, h.transform);
                look = m.focus + Vector3.up * 0.2f;
            }
            else
            {
                var back = -m.fwd; back.y = 0f; back = back.sqrMagnitude > 1e-3f ? back.normalized : Vector3.back;
                var side = Vector3.Cross(Vector3.up, back);
                pos = m.focus + back * 3.6f + side * 1.6f + Vector3.up * 2.6f;
                look = m.focus + Vector3.up * 0.3f;
            }
            return Render(pos, look, 58f, W, H, true, Path.Combine(outDir, $"{prefix}_{m.id}.png"));
        }

        /// <summary>Pulls a camera position in front of geometry between it and the subject's head (visual eval H-06).</summary>
        static Vector3 Unoccluded(Vector3 head, Vector3 want, Transform ignore)
        {
            var d = want - head; float len = d.magnitude; if (len < 0.01f) return want;
            foreach (var hit in Physics.RaycastAll(head, d / len, len, ~0, QueryTriggerInteraction.Ignore))
            {
                if (ignore != null && hit.collider.transform.IsChildOf(ignore)) continue;
                if (hit.distance < len) { len = hit.distance; }
            }
            return head + d.normalized * Mathf.Max(0.8f, len - 0.3f);
        }

        /// <summary>Render-to-texture from a temporary camera; with <paramref name="ui"/> every root overlay canvas is composited.</summary>
        static string Render(Vector3 pos, Vector3 look, float fov, int w, int h, bool ui, string file)
        {
            var main = Camera.main;
            var go = new GameObject("NPC007 capture cam");
            var cam = go.AddComponent<Camera>();
            if (main != null) cam.CopyFrom(main);
            cam.enabled = false;
            cam.transform.position = pos;
            cam.transform.rotation = Quaternion.LookRotation(look - pos);
            cam.fieldOfView = fov; cam.farClipPlane = 260f; cam.nearClipPlane = 0.1f;
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            cam.targetTexture = rt;
            var switched = new System.Collections.Generic.List<Canvas>();
            if (ui)
            {
                // overlay canvases are not drawn by cameras: switch every enabled root overlay canvas (the game-show HUD AND the older
                // contestant HUD, so duplicates would show — QA P07 F02) to this camera for one render, then restore. UI Toolkit panels
                // are not included here; the Game-view screenshot covers them.
                foreach (var cv in Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None))
                    if (cv.isRootCanvas && cv.enabled && cv.gameObject.activeInHierarchy && cv.renderMode == RenderMode.ScreenSpaceOverlay)
                    { cv.renderMode = RenderMode.ScreenSpaceCamera; cv.worldCamera = cam; cv.planeDistance = 0.5f; switched.Add(cv); }
                Canvas.ForceUpdateCanvases();
            }
            try { cam.Render(); }
            finally { foreach (var cv in switched) { cv.renderMode = RenderMode.ScreenSpaceOverlay; cv.worldCamera = null; } }
            var prev = RenderTexture.active; RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0); tex.Apply();
            RenderTexture.active = prev;
            File.WriteAllBytes(file, tex.EncodeToPNG());
            Object.DestroyImmediate(tex); cam.targetTexture = null; rt.Release(); Object.DestroyImmediate(rt); Object.DestroyImmediate(go);
            return $"{file} ({w}x{h}{(ui ? ", " + switched.Count + " canvases" : "")})";
        }
    }
}
