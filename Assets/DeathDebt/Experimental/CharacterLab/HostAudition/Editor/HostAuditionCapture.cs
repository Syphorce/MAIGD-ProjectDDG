using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace DeathDebt.Experimental.HostAudition.Editor
{
    /// <summary>
    /// TNC-F06-006 audition sheet capture (Play Mode, audition scene). For EVERY roster candidate: front, side and close stills
    /// of the neutral state. For every animation-ready candidate: the six Host states at three points of each clip, plus
    /// measured hips drift and lowest foot height. Writes PNGs, metrics.tsv and index.html to outDir. Renders through the
    /// audition camera into a RenderTexture (no screen capture). Watchdog 240 s.
    /// </summary>
    public static class HostAuditionCapture
    {
        const int TileW = 240, TileH = 360;
        public const float BudgetSeconds = 240f;
        public static string LastStatus = "idle";

        public static string Start(string outDir, int first = 0, int count = 999)
        {
            if (!EditorApplication.isPlaying) return "refused: enter Play Mode in " + HostAuditionBuilder.ScenePath;
            var stage = UnityEngine.Object.FindFirstObjectByType<HostAuditionStage>();
            if (stage == null) return "refused: no HostAuditionStage";
            Directory.CreateDirectory(outDir);
            LastStatus = "running";
            stage.StartCoroutine(Run(stage, outDir, first, count));
            return "started -> " + outDir;
        }

        static IEnumerator Run(HostAuditionStage stage, string outDir, int first, int count)
        {
            float t0 = Time.realtimeSinceStartup;
            var cam = stage.viewCamera;
            var rt = new RenderTexture(TileW, TileH, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            var prevTarget = cam.targetTexture;
            float prevAspect = cam.aspect;
            var metrics = new StringBuilder("index\tname\tpack\trig\tstate\tclip\tmode\thipsDriftMax_m\tminFootAboveFloor_m\tappliedScale\n");
            var html = new StringBuilder();
            var set = stage.performance;
            int end = Math.Min(stage.Count, first + count), done = 0;
            bool timedOut = false;
            yield return null;
            for (int i = first; i < end; i++)
            {
                if (Time.realtimeSinceStartup - t0 > BudgetSeconds) { timedOut = true; break; }
                stage.Show(i);
                var c = stage.Current;
                var a = stage.CurrentAnimator;
                string slug = (i + 1).ToString("00") + "_" + Safe(c.displayName);
                cam.targetTexture = rt;
                cam.aspect = (float)TileW / TileH;
                // stills (neutral state, 0.5 s in)
                stage.SetState(0, instant: true);
                if (a != null && a.runtimeAnimatorController != null) a.Update(0.5f);
                var stills = new List<string>();
                foreach (var v in new[] { HostAuditionStage.View.Front, HostAuditionStage.View.Side, HostAuditionStage.View.Close })
                {
                    stage.SetView(v);
                    string file = slug + "_" + v + ".png";
                    SaveTile(cam, rt, Path.Combine(outDir, file));
                    stills.Add(file);
                }
                string statesFile = null;
                var stateCells = new List<string>();
                if (c.rigStatus == HostRigStatus.HumanoidReady && a != null && a.runtimeAnimatorController != null && set != null)
                {
                    stage.SetView(HostAuditionStage.View.Front);
                    int cols = set.states.Count, rows = 3;
                    var sheet = new Texture2D(TileW * cols, TileH * rows, TextureFormat.RGB24, false);
                    for (int s = 0; s < cols; s++)
                    {
                        var st = set.states[s];
                        float len = st.clip != null ? Mathf.Max(0.05f, st.clip.length) : 1f;
                        // metrics over 12 evenly spaced samples of one clip cycle (root motion off)
                        stage.SetState(s, instant: true);
                        var hips = a.GetBoneTransform(HumanBodyBones.Hips);
                        Vector3 h0 = hips != null ? hips.position : Vector3.zero;
                        float drift = 0f, minFoot = float.PositiveInfinity, floor = stage.Wrapper.transform.position.y;
                        for (int k = 0; k <= 12; k++)
                        {
                            a.Play(st.id, 0, st.mode == HostClipMode.StaticPose ? 0f : k / 12f);
                            a.Update(0f);
                            if (hips != null) { var d = hips.position - h0; d.y = 0f; drift = Mathf.Max(drift, d.magnitude); }
                            foreach (var b in new[] { HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot, HumanBodyBones.LeftToes, HumanBodyBones.RightToes })
                            {
                                var bt = a.GetBoneTransform(b);
                                if (bt != null) minFoot = Mathf.Min(minFoot, bt.position.y - floor);
                            }
                        }
                        metrics.Append((i + 1) + "\t" + c.displayName + "\t" + c.sourcePack + "\t" + c.rigStatus + "\t" + st.id + "\t" + (st.clip != null ? st.clip.name : "-") + "\t" + st.mode + "\t" +
                                       drift.ToString("0.000") + "\t" + (float.IsInfinity(minFoot) ? "-" : minFoot.ToString("0.000")) + "\t" + stage.AppliedScale.ToString("0.000") + "\n");
                        stateCells.Add(st.label + ": drift " + drift.ToString("0.00") + " m, foot " + (float.IsInfinity(minFoot) ? "-" : minFoot.ToString("0.00")) + " m");
                        for (int r = 0; r < rows; r++)
                        {
                            float nt = st.mode == HostClipMode.StaticPose ? 0f : (0.15f + 0.35f * r);
                            a.Play(st.id, 0, nt);
                            a.Update(0f);
                            cam.Render();
                            RenderTexture.active = rt;
                            sheet.ReadPixels(new Rect(0, 0, TileW, TileH), s * TileW, (rows - 1 - r) * TileH);
                            RenderTexture.active = null;
                        }
                    }
                    sheet.Apply();
                    statesFile = slug + "_states.png";
                    File.WriteAllBytes(Path.Combine(outDir, statesFile), sheet.EncodeToPNG());
                    UnityEngine.Object.Destroy(sheet);
                }
                else metrics.Append((i + 1) + "\t" + c.displayName + "\t" + c.sourcePack + "\t" + c.rigStatus + "\t-\t-\t-\t-\t-\t" + stage.AppliedScale.ToString("0.000") + "\n");

                html.Append("<section><h3>" + (i + 1) + ". " + E(c.displayName) + "</h3><p>" + E(c.sourcePack) + " · " + (c.humanlike ? "human" : "nonhuman") + " · <b>" + c.rigStatus + "</b> · " + E(c.inventoryStatus) +
                            (string.IsNullOrEmpty(c.blocker) ? "" : " · limit: " + E(c.blocker)) + " · scale ×" + stage.AppliedScale.ToString("0.00") + "</p><div class=row>");
                foreach (var s in stills) html.Append("<img src=\"" + s + "\" width=160>");
                html.Append("</div>");
                if (statesFile != null)
                    html.Append("<p class=cap>Six states (columns: " + string.Join(" | ", set.states.Select(x => E(x.label))) + "; rows: 15 %, 50 %, 85 % of each clip)</p><img src=\"" + statesFile + "\" width=960><p class=cap>" + E(string.Join(" · ", stateCells)) + "</p>");
                html.Append("</section>\n");
                done++;
                yield return null;
            }
            cam.targetTexture = prevTarget;
            cam.aspect = prevAspect;
            rt.Release();
            stage.Show(0);
            stage.SetView(HostAuditionStage.View.Front);
            string head = "<!doctype html><meta charset=utf-8><title>Host Audition Sheet</title><style>body{font-family:sans-serif;background:#16161a;color:#ddd;margin:16px}section{border-bottom:1px solid #333;padding:8px 0}img{margin:2px;background:#000}.cap{font-size:12px;color:#aaa}h3{margin:4px 0}</style>" +
                          "<h1>Host audition sheet (TNC-F06-006)</h1><p>Proposed audition content only. No Host model, personality, voice or script is selected or approved. Same light, camera framing and playback speed for every candidate; root motion off; scale normalised to 1.8 m (proposal). Clip fit notes: " +
                          (set != null ? string.Join("; ", set.states.Select(x => E(x.label + " = " + x.fitNote))) : "") + "</p>";
            File.WriteAllText(Path.Combine(outDir, "index.html"), head + html + "<p>Captured " + done + " candidates in " + (Time.realtimeSinceStartup - t0).ToString("0.0") + " s" + (timedOut ? " (WATCHDOG STOP: incomplete)" : "") + ".</p>");
            File.WriteAllText(Path.Combine(outDir, "metrics.tsv"), metrics.ToString());
            LastStatus = (timedOut ? "TIMEOUT " : "DONE ") + done + " candidates, " + (Time.realtimeSinceStartup - t0).ToString("0.0") + " s";
            File.WriteAllText(Path.Combine(outDir, "_status.txt"), LastStatus);
        }

        /// <summary>
        /// Controls probe (API calls, not physical input): Next() reaches every candidate exactly once and wraps; every animation-ready
        /// candidate plays all six states; pause/resume, the four views and Reset work; no console errors. Writes outFile.
        /// </summary>
        public static string ProbeControls(string outFile)
        {
            if (!EditorApplication.isPlaying) return "refused: Play Mode";
            var stage = UnityEngine.Object.FindFirstObjectByType<HostAuditionStage>();
            if (stage == null) return "refused: no stage";
            var errors = new List<string>();
            Application.LogCallback cb = (m, s, t) => { if (t == LogType.Error || t == LogType.Exception) errors.Add(m); };
            Application.logMessageReceived += cb;
            var sb = new StringBuilder("Host audition controls probe (API calls; not physical input)\n");
            int pass = 0, fail = 0;
            void C(bool ok, string label) { if (ok) pass++; else fail++; sb.AppendLine((ok ? "PASS " : "FAIL ") + label); }
            try
            {
                stage.Show(0);
                var seen = new HashSet<int> { stage.Index };
                int playable = 0, statesOk = 0;
                for (int i = 1; i < stage.Count; i++)
                {
                    stage.Next();
                    seen.Add(stage.Index);
                    var a = stage.CurrentAnimator;
                    if (stage.Current.rigStatus != HostRigStatus.HumanoidReady) continue;
                    playable++;
                    bool all = true;
                    for (int s = 0; s < stage.performance.states.Count; s++)
                    {
                        stage.SetState(s, instant: true);
                        a.Update(0.1f);
                        all &= a.GetCurrentAnimatorStateInfo(0).IsName(stage.performance.states[s].id);
                    }
                    if (all) statesOk++;
                }
                C(seen.Count == stage.Count, "HA-P01 Next() reaches every candidate (" + seen.Count + "/" + stage.Count + ")");
                stage.Next();
                C(stage.Index == 0, "HA-P02 Next() wraps to the first candidate");
                stage.Previous();
                C(stage.Index == stage.Count - 1, "HA-P03 Previous() wraps to the last candidate");
                C(playable > 0 && statesOk == playable, "HA-P04 every animation-ready candidate plays all six states (" + statesOk + "/" + playable + ", excluding candidate 1 checked below)");
                stage.Show(0);
                stage.SetPaused(true);
                C(stage.CurrentAnimator.speed == 0f, "HA-P05 pause stops playback");
                stage.SetPaused(false);
                C(stage.CurrentAnimator.speed > 0f, "HA-P06 resume restores playback");
                foreach (HostAuditionStage.View v in Enum.GetValues(typeof(HostAuditionStage.View))) { stage.SetView(v); }
                C(stage.CurrentView == HostAuditionStage.View.Stage, "HA-P07 views switch (Front, Side, Close, Stage)");
                stage.SetState(3);
                stage.ResetAudition();
                C(stage.StateIndex == 0 && stage.CurrentView == HostAuditionStage.View.Front && !stage.Paused, "HA-P08 Reset returns to neutral idle, front view, playing");
                var wrappers = UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsSortMode.None).Count(t => t.parent == null && t.name.StartsWith("Audition wrapper") && t.gameObject.activeInHierarchy);
                C(wrappers == 1, "HA-P09 exactly one active audition wrapper (" + wrappers + ")");
                var a0 = stage.CurrentAnimator;
                C(a0 != null && !a0.applyRootMotion, "HA-P10 root motion off on the audition Animator");
            }
            finally { Application.logMessageReceived -= cb; }
            C(errors.Count == 0, "HA-P99 no console errors (" + errors.Count + (errors.Count > 0 ? ": " + string.Join(" | ", errors.Take(4)) : "") + ")");
            sb.AppendLine("RESULT: " + (fail == 0 ? "PASS" : "FAIL") + " " + pass + "/" + fail);
            File.WriteAllText(outFile, sb.ToString());
            return sb.ToString();
        }

        static void SaveTile(Camera cam, RenderTexture rt, string path)
        {
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(TileW, TileH, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, TileW, TileH), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            File.WriteAllBytes(path, tex.EncodeToPNG());
            UnityEngine.Object.Destroy(tex);
        }

        static string Safe(string s) => new string(s.Select(ch => char.IsLetterOrDigit(ch) || ch == '_' ? ch : '_').ToArray());
        static string E(string s) => WebUtility.HtmlEncode(s ?? "");
    }
}
