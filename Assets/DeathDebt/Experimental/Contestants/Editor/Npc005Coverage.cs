using System.Collections.Generic;
using System.Linq;
using System.Text;
using DeathDebt.Experimental.CourseKit;
using UnityEditor;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants.Editor
{
    /// <summary>
    /// TNC-NPC-005 P03: measures a sweeper module's ACTUAL collision coverage in the experiment scene (Edit Mode, read-only).
    /// On a 0.25 m grid it raycasts the real colliders for walkable ground, checks that a contestant capsule (the human's
    /// CharacterController size) fits standing there, and compares the distance to every sweeper pivot with that sweeper's measured
    /// arm reach (+ capsule radius − margin). A standable cell no arm can reach is a SAFE cell. Cells beyond the exit gate plane and
    /// before the module start are exempt (they belong to the exit bridge / previous module). Writes a top-down PNG map:
    /// red = safe standable cell, green = standable and swept, dark = no walkable ground, yellow = arm reach circle, magenta = hub.
    /// The course root is switched on for the measurement and restored afterwards; nothing is saved.
    /// </summary>
    public static class Npc005Coverage
    {
        public const float Cell = 0.25f;
        public const float CapsuleRadius = 0.35f, CapsuleHeight = 1.8f;
        public const float Margin = 0.05f;

        public struct Result
        {
            public string moduleId;
            public int standable, safe;
            public float safeArea, maxSafeDistance, reach, hubRadius, floorMaxRadius;
            public string pockets;
            public string pngPath;
        }

        public static Result Measure(Level02Controller ctl, string moduleId, string pngPath)
        {
            var r = new Result { moduleId = moduleId, pockets = "" };
            if (ctl == null || ctl.levelRoot == null) { r.pockets = "no course root"; return r; }
            var root = ctl.levelRoot;
            bool wasActive = root.activeSelf;
            if (!wasActive) root.SetActive(true);
            try
            {
                L02Module mod = root.GetComponentsInChildren<L02Module>(true).FirstOrDefault(m => m.moduleId == moduleId);
                if (mod == null) { r.pockets = "module not found"; return r; }
                Physics.SyncTransforms();
                var t = mod.transform;
                // Sweepers: pivot + outer reach from the solid arm colliders (box far corner, horizontal).
                var sweeps = new List<(Vector3 pivot, float reach)>();
                var ignore = new HashSet<Collider>();
                foreach (var rot in mod.GetComponentsInChildren<CourseRotator>(true))
                {
                    if (!rot.name.Contains("Sweeper")) continue;
                    var p = rot.transform.position;
                    float reach = 0f;
                    foreach (var c in rot.GetComponentsInChildren<Collider>(true))
                    {
                        ignore.Add(c);
                        if (c.isTrigger || !(c is BoxCollider bc)) continue;
                        for (int i = 0; i < 8; i++)
                        {
                            var lc = bc.center + Vector3.Scale(bc.size * 0.5f, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                            var w = c.transform.TransformPoint(lc);
                            reach = Mathf.Max(reach, new Vector2(w.x - p.x, w.z - p.z).magnitude);
                        }
                    }
                    if (reach > 0f) sweeps.Add((p, reach));
                }
                foreach (var tr in mod.GetComponentsInChildren<Transform>(true))
                    if (tr.name.EndsWith(" Hub")) { var hc = tr.GetComponent<Collider>(); if (hc != null) r.hubRadius = Mathf.Max(r.hubRadius, hc.bounds.extents.x); }
                if (sweeps.Count == 0) { r.pockets = "no sweeper"; return r; }
                r.reach = sweeps.Max(s => s.reach);
                float gateZ = mod.exitGate != null ? t.InverseTransformPoint(mod.exitGate.position).z - 0.3f : mod.length;
                float halfW = mod.width * 0.5f + 1.5f;
                int nx = Mathf.CeilToInt(halfW * 2f / Cell), nz = Mathf.CeilToInt((mod.length + 1f) / Cell);
                var tex = new Texture2D(nx, nz, TextureFormat.RGBA32, false);
                var safeCells = new List<Vector2>();
                float y0 = t.position.y;
                for (int iz = 0; iz < nz; iz++)
                    for (int ix = 0; ix < nx; ix++)
                    {
                        float lx = -halfW + (ix + 0.5f) * Cell, lz = -0.5f + (iz + 0.5f) * Cell;
                        var top = t.TransformPoint(new Vector3(lx, 4f, lz));
                        Color col = new Color(0.08f, 0.06f, 0.1f);
                        var hits = Physics.RaycastAll(top, Vector3.down, 6f, ~0, QueryTriggerInteraction.Ignore);
                        RaycastHit? ground = null;
                        foreach (var h in hits.OrderBy(h => h.distance))
                        {
                            if (ignore.Contains(h.collider)) continue;
                            ground = h; break;
                        }
                        bool exempt = lz > gateZ || lz < 0f;
                        if (ground.HasValue && ground.Value.normal.y > 0.7f && ground.Value.point.y < y0 + 1.0f && ground.Value.point.y > y0 - 0.6f)
                        {
                            var gp = ground.Value.point;
                            var a = gp + Vector3.up * (CapsuleRadius + 0.06f);
                            var b = gp + Vector3.up * (CapsuleHeight - CapsuleRadius);
                            bool blocked = false;
                            foreach (var c in Physics.OverlapCapsule(a, b, CapsuleRadius - 0.02f, ~0, QueryTriggerInteraction.Ignore))
                                if (!ignore.Contains(c) && c != ground.Value.collider) { blocked = true; break; }
                            if (!blocked)
                            {
                                bool swept = false;
                                float best = float.MaxValue;
                                foreach (var s in sweeps)
                                {
                                    float d = new Vector2(gp.x - s.pivot.x, gp.z - s.pivot.z).magnitude;
                                    best = Mathf.Min(best, d - s.reach);
                                    if (d <= s.reach + CapsuleRadius - Margin) swept = true;
                                }
                                if (exempt) col = new Color(0.35f, 0.35f, 0.45f);
                                else
                                {
                                    r.standable++;
                                    float fr = sweeps.Min(s => new Vector2(gp.x - s.pivot.x, gp.z - s.pivot.z).magnitude);
                                    r.floorMaxRadius = Mathf.Max(r.floorMaxRadius, fr);
                                    if (swept) col = new Color(0.25f, 0.7f, 0.35f);
                                    else { r.safe++; col = new Color(0.95f, 0.15f, 0.15f); safeCells.Add(new Vector2(lx, lz)); r.maxSafeDistance = Mathf.Max(r.maxSafeDistance, best + CapsuleRadius); }
                                }
                            }
                            else col = new Color(0.3f, 0.25f, 0.3f);
                        }
                        // reach circles and hub
                        foreach (var s in sweeps)
                        {
                            var lp = t.InverseTransformPoint(s.pivot);
                            float d = new Vector2(lx - lp.x, lz - lp.z).magnitude;
                            if (Mathf.Abs(d - s.reach) < Cell * 0.6f) col = Color.Lerp(col, new Color(1f, 0.9f, 0.1f), 0.85f);
                            if (d < r.hubRadius) col = Color.Lerp(col, new Color(0.9f, 0.2f, 0.8f), 0.8f);
                        }
                        if (Mathf.Abs(lz - gateZ) < Cell * 0.5f) col = Color.Lerp(col, Color.white, 0.6f);
                        tex.SetPixel(ix, iz, col);
                    }
                tex.Apply();
                r.safeArea = r.safe * Cell * Cell;
                // Pockets: coarse 1 m buckets of safe cells
                var groups = safeCells.GroupBy(c => (Mathf.FloorToInt(c.x / 2f), Mathf.FloorToInt(c.y / 2f))).OrderByDescending(g => g.Count()).ToList();
                var buckets = groups.Take(8).Select(g => $"x[{g.Key.Item1 * 2},{g.Key.Item1 * 2 + 2}] z[{g.Key.Item2 * 2},{g.Key.Item2 * 2 + 2}] {g.Count() * Cell * Cell:0.0} m²").ToList();
                r.pockets = buckets.Count == 0 ? "none" : string.Join("; ", buckets) + (groups.Count > 8 ? $"; … {groups.Count - 8} more 2 m cells" : "");
                if (!string.IsNullOrEmpty(pngPath))
                {
                    var big = Scale(tex, 4);
                    System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(pngPath));
                    System.IO.File.WriteAllBytes(pngPath, big.EncodeToPNG());
                    Object.DestroyImmediate(big);
                    r.pngPath = pngPath;
                }
                Object.DestroyImmediate(tex);
                return r;
            }
            finally
            {
                if (!wasActive) root.SetActive(false);
            }
        }

        static Texture2D Scale(Texture2D src, int k)
        {
            var dst = new Texture2D(src.width * k, src.height * k, TextureFormat.RGBA32, false);
            for (int y = 0; y < dst.height; y++) for (int x = 0; x < dst.width; x++) dst.SetPixel(x, y, src.GetPixel(x / k, y / k));
            dst.Apply();
            return dst;
        }

        public static string Report(Result r) =>
            $"{r.moduleId}: arm reach {r.reach:0.00} m (+ capsule {CapsuleRadius:0.00} − margin {Margin:0.00} = swept to {r.reach + CapsuleRadius - Margin:0.00} m), hub radius {r.hubRadius:0.00} m, " +
            $"farthest standable cell {r.floorMaxRadius:0.00} m from a pivot; standable cells {r.standable} ({r.standable * Cell * Cell:0.0} m²), " +
            $"SAFE (unswept) {r.safe} cells = {r.safeArea:0.0} m², worst {r.maxSafeDistance:0.00} m beyond reach; pockets: {r.pockets}" + (r.pngPath != null ? $"; map {r.pngPath}" : "");

        [MenuItem("Death Debt/TNC-NPC-005/Validate ▸ Sweeper Coverage (all courses, writes maps to the evidence folder)")]
        public static void CoverageMenu() => Debug.Log(CoverageAll(@"D:\3 - MAIGD\MAIGD-ProjectDDG-logs\TNC-NPC-005_2026-11-28\captures\coverage", "now"));

        /// <summary>Every sweeper module of every course in the scene. Returns the report text.</summary>
        public static string CoverageAll(string dir, string tag)
        {
            var sb = new StringBuilder($"[NPC005] Sweeper coverage ({tag})\n");
            var director = Object.FindFirstObjectByType<ContestantDirector>();
            if (director == null) return "no director";
            foreach (var c in director.AllCourses)
            {
                if (c.levelRoot == null) continue;
                foreach (var m in c.levelRoot.GetComponentsInChildren<L02Module>(true))
                {
                    if (m.GetComponentsInChildren<CourseRotator>(true).All(x => !x.name.Contains("Sweeper"))) continue;
                    var res = Measure(c, m.moduleId, dir == null ? null : System.IO.Path.Combine(dir, $"{c.courseId}_{m.moduleId}_{tag}.png"));
                    sb.AppendLine($"[{c.courseId}] " + Report(res));
                }
            }
            return sb.ToString();
        }

        /// <summary>The builder's validator line for a config (no scene measurement; that needs Rebuild + this tool).</summary>
        public static string ConfigNote() => "  (sweeper coverage: run Death Debt ▸ TNC-NPC-005 ▸ Validate ▸ Sweeper Coverage after a rebuild)\n";
    }
}
