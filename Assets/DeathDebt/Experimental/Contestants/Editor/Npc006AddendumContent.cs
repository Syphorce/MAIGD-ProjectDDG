using System.Collections.Generic;
using System.Text;
using DeathDebt.Experimental.CourseKit;
using UnityEditor;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants.Editor
{
    /// <summary>
    /// TNC-NPC-006 HCD Addendum 01 content, applied IN PLACE to the Stage 1 (L02) and Stage 2 (S2) module prefabs (same pattern as the GD-22
    /// correction; the NPC-004 baseline copies and the lab are never touched; idempotent: re-running replaces what it made):
    /// <list type="bullet">
    /// <item><b>GD-26 qualified pen</b> behind the finish of L02-M05 Door Gauntlet and S2-M05 Final Plaza: the back wall gets a 6 m opening,
    /// a railed 10 × 7 m floor beyond it (no hazard reaches it: sweepers end ≥ 2.7 m before the module end, cannons never target the
    /// qualified), a green "QUALIFIED" sign, the qualification box and a Finish node. Timed Gates (EXP-A) keeps the original final zone.</item>
    /// <item><b>GD-25 cash pickups</b> in the five L02 modules: safe / moderate / high-risk spots with TEMP values 2 500 / 7 500 / 15 000,
    /// each validated on a real floor collider (edit-time physics query in the prefab's own preview scene) and reported.</item>
    /// </list>
    /// </summary>
    public static partial class Npc003Level02Builder
    {
        const string PenTag = "QUALIFIED PEN (Addendum 01)";
        const string CashTag = "CASH PICKUPS (Addendum 01)";

        [MenuItem("Death Debt/TNC-NPC-006/Addendum 01 ▸ Apply Qualified Pens + Stage 1 Cash Pickups", priority = 60)]
        static void AddendumMenu() => Debug.Log(ApplyAddendumContent());

        public static string ApplyAddendumContent()
        {
            var sb = new StringBuilder();
            sb.AppendLine(ApplyPen($"{ModulesDir}/L02_M05_DoorGauntlet.prefab", "L02"));
            sb.AppendLine(ApplyPen($"{ModulesDir}/S2_M05_FinalPlaza.prefab", "S2"));
            foreach (var kv in CashSpots())
                sb.AppendLine(ApplyCash($"{ModulesDir}/{kv.Key}", kv.Value));
            return sb.ToString();
        }

        // ---------------------------------------------------------------------------------------------------------- GD-26 pen

        static string ApplyPen(string path, string course)
        {
            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var m = root.GetComponent<L02Module>();
                if (m == null) return $"{path}: no L02Module";
                var t = root.transform;
                float L = m.length;
                var old = t.Find(PenTag);
                if (old != null) Object.DestroyImmediate(old.gameObject);
                // back wall → two stubs with a 6 m opening (the original wall object is kept, disabled, for the record)
                var back = t.Find("BackWall");
                if (back != null) back.gameObject.SetActive(false);
                var pen = Empty(t, PenTag, Vector3.zero).transform;
                float half = W * 0.5f + 0.5f, open = 3f, depth = 7f, pw = 10f;
                Box(pen, "BackWallStub L", new Vector3(-(half + open) * 0.5f, 1.7f, L + 0.25f), new Vector3(half - open, 3.4f, 0.5f), Purple);
                Box(pen, "BackWallStub R", new Vector3((half + open) * 0.5f, 1.7f, L + 0.25f), new Vector3(half - open, 3.4f, 0.5f), Purple);
                var green = Mat("QualifiedGreen", new Color(0.24f, 0.78f, 0.42f));
                Box(pen, "PenFloor", new Vector3(0f, -0.25f, L + depth * 0.5f), new Vector3(pw, 0.5f, depth), DeepPurple);
                Box(pen, "PenFloorPaint", new Vector3(0f, 0.015f, L + depth * 0.5f + 0.4f), new Vector3(pw - 1f, 0.02f, depth - 1.6f), green, false);
                Box(pen, "PenRail L", new Vector3(-pw * 0.5f - 0.15f, 0.6f, L + depth * 0.5f), new Vector3(0.3f, 1.2f, depth), White);
                Box(pen, "PenRail R", new Vector3(pw * 0.5f + 0.15f, 0.6f, L + depth * 0.5f), new Vector3(0.3f, 1.2f, depth), White);
                Box(pen, "PenEndWall", new Vector3(0f, 1.2f, L + depth + 0.15f), new Vector3(pw + 0.6f, 2.4f, 0.3f), White);
                Box(pen, "PenThreshold (paint)", new Vector3(0f, 0.02f, L + 0.55f), new Vector3(2f * open, 0.02f, 0.3f), Yellow, false);
                // Walkway from the module floor to the pen (S2: the plaza disc ends ≈ 1.2 m before the module end — A-run finding: NPCs fell
                // off the disc edge walking to the pen). Railed only where no module floor exists beside it.
                Box(pen, "PenWalkway", new Vector3(0f, -0.26f, L - 1.2f), new Vector3(2f * open, 0.5f, 2.4f), DeepPurple);
                // TNC-NPC-007 F4: the walkway rails are only needed where no module floor exists beside the walkway (S2's plaza disc).
                // On L02 the module floor runs to the back wall, so the rails only formed a body-sized pocket against BackWallStub L/R
                // in which a finisher could wedge (QA F4, seed 6401).
                if (course == "S2")
                {
                    Box(pen, "PenWalkwayRail L", new Vector3(-open - 0.15f, 0.6f, L - 0.55f), new Vector3(0.3f, 1.2f, 1.1f), White);
                    Box(pen, "PenWalkwayRail R", new Vector3(open + 0.15f, 0.6f, L - 0.55f), new Vector3(0.3f, 1.2f, 1.1f), White);
                }
                Text(pen, "QUALIFIED", new Vector3(0f, 4.2f, L + depth + 0.05f), 0.32f, new Color(0.45f, 1f, 0.6f));
                Text(pen, "SAFE ZONE · WAIT HERE", new Vector3(0f, 3.1f, L + depth + 0.05f), 0.14f, Color.white);
                m.qualifyZone = Empty(pen, "QualifyZone", new Vector3(0f, 0f, L + 3.9f)).transform;
                m.qualifyZoneHalfSize = new Vector2(pw * 0.5f - 0.3f, 2.9f);   // entering ≥ 1 m past the module end
                // remove a previous pen node (idempotent), then the new one
                foreach (var n in root.GetComponentsInChildren<L02RouteNode>(true)) if (n.nodeId == course + "-QUAL-PEN") Object.DestroyImmediate(n.gameObject);
                m.qualifyNode = Node(pen, course + "-QUAL-PEN", L02NodeKind.Finish, new Vector3(0f, 0f, L + 4.2f), 2.6f, 0f);
                if (m.holdNode != null) Link(m.holdNode, m.qualifyNode); // route graph: finish → pen (reachable; a Finish node never auto-advances)
                PrefabUtility.SaveAsPrefabAsset(root, path);
                return $"GD-26 pen: {path}: opening 6 m in the back wall (z {L:0.0}), pen floor {pw}×{depth} m (z {L:0.0}–{L + depth:0.0}), qualify box z {L + 1.0f:0.0}–{L + 6.8f:0.0}, node {course}-QUAL-PEN";
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        // ---------------------------------------------------------------------------------------------------------- GD-25 cash

        struct CashSpot { public string id; public float x, z; public L02CashPickup.RiskTier tier; public long value; public string note; public bool interact; public float maxFloorY; }

        static Dictionary<string, List<CashSpot>> CashSpots()
        {
            CashSpot S(string id, float x, float z, L02CashPickup.RiskTier tier, string note)
                => new CashSpot { id = id, x = x, z = z, tier = tier, value = tier == L02CashPickup.RiskTier.High ? 15000 : tier == L02CashPickup.RiskTier.Moderate ? 7500 : 2500, note = note };
            var safe = L02CashPickup.RiskTier.Safe; var mod = L02CashPickup.RiskTier.Moderate; var high = L02CashPickup.RiskTier.High;
            return new Dictionary<string, List<CashSpot>>
            {
                ["L02_M01_CannonLane.prefab"] = new List<CashSpot>
                {
                    S("L02-M01-C1", -1.5f, 4.5f, safe, "next to the main lane at the entry: small detour, little exposure"),
                    S("L02-M01-C2", -3.4f, 10.6f, mod, "between cover pillars on the left: off the line, in the cannons' field of fire"),
                    S("L02-M01-C3", 7.2f, 19f, high, "along the right wall beside a cannon tower: long detour, full crossfire"),
                },
                ["L02_M02_SweeperHub.prefab"] = new List<CashSpot>
                {
                    S("L02-M02-C1", 1.4f, 16.6f, safe, "exit funnel, beyond the sweep (≈ 9 m from the hub, reach 7.6 m)"),
                    S("L02-M02-C2", 6.6f, 7.6f, mod, "edge of the sweep circle: time it with the arms"),
                    S("L02-M02-C3", -2.4f, 8.6f, high, "inside the sweeper's active coverage, close to the hub"),
                },
                ["L02_M03_PlatformGap.prefab"] = new List<CashSpot>
                {
                    S("L02-M03-C1", 0.8f, 2.2f, safe, "start ledge before the gap"),
                    S("L02-M03-C2", -6.5f, 24.3f, mod, "far side of the gap, off to the left of the exit"),
                    S("L02-M03-C3", 6.5f, 24.3f, high, "far right landing, reached by the optional moving-platform route"),
                },
                ["L02_M04_TumbleRamp.prefab"] = new List<CashSpot>
                {
                    S("L02-M04-C1", -6.8f, 2.0f, safe, "foot of the ramp, side"),
                    S("L02-M04-C2", 5.6f, 9.5f, mod, "exposed side lane of the ramp"),
                    S("L02-M04-C3", 1.4f, 14.2f, high, "middle of the ramp, in the tumbling cubes' path"),
                },
                ["L02_M05_DoorGauntlet.prefab"] = new List<CashSpot>
                {
                    S("L02-M05-C1", -7.4f, 3.8f, safe, "entry corner, before the first door row"),
                    S("L02-M05-C2", 6.8f, 13.6f, mod, "far right after the second door row: optional route"),
                    S("L02-M05-C3", 3.6f, 20.4f, high, "on the plaza disc inside the sweeper's reach, under the Half-Moon barrage"),
                },
            };
        }

        static string ApplyCash(string path, List<CashSpot> spots)
        {
            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var m = root.GetComponent<L02Module>();
                if (m == null) return $"{path}: no L02Module";
                var t = root.transform;
                var old = t.Find(CashTag);
                if (old != null) Object.DestroyImmediate(old.gameObject);
                var group = Empty(t, CashTag, Vector3.zero).transform;
                var ps = root.scene.GetPhysicsScene();
                Physics.SyncTransforms();
                var sb = new StringBuilder($"GD-25 cash {m.moduleId}:");
                foreach (var s in spots)
                {
                    // floor under the spot: highest non-moving, non-hazard surface (prefab preview scene physics)
                    var from = t.TransformPoint(new Vector3(s.x, m.exitFloorHeight > 6f ? m.exitFloorHeight + 8f : 8f, s.z)); // TNC-A7: raised modules (45° ramp)
                    var hits = new RaycastHit[16];
                    bool raised = m.exitFloorHeight > 6f; // TNC-A7: a raised module (45° ramp) probes down to y −6 and accepts its 45° walkable surface
                    int n = ps.Raycast(from, Vector3.down, hits, raised ? m.exitFloorHeight + 14f : 14f, ~0, QueryTriggerInteraction.Ignore);
                    float bestY = float.NegativeInfinity; string floor = null;
                    for (int i = 0; i < n; i++)
                    {
                        var c = hits[i].collider;
                        if (c == null || hits[i].normal.y < (raised ? 0.6f : 0.85f)) continue;
                        if (c.GetComponentInParent<CoursePiece>() != null) continue; // sweepers, movers, dispensers, doors: not a floor
                        float y = t.InverseTransformPoint(hits[i].point).y;
                        if (y > Mathf.Max(m.exitFloorHeight, s.maxFloorY) + 0.6f) continue; // TNC-A7: maxFloorY admits a raised walkway (bridge crest)                   // a pillar / wall top / tower roof is not a walkable spot
                        if (y > bestY) { bestY = y; floor = c.name; }
                    }
                    if (floor == null) { sb.Append($" {s.id} SKIPPED (no floor at {s.x},{s.z});"); continue; }
                    var go = Empty(group, $"CASH {s.id} ({s.tier} {s.value})", new Vector3(s.x, bestY + 0.02f, s.z));
                    var p = go.AddComponent<L02CashPickup>();
                    p.pickupId = s.id; p.value = s.value; p.tier = s.tier; p.placementNote = s.note; p.requiresInteract = s.interact;
                    p.visual = BuildCashVisual(go.transform, s.tier, s.value);
                    sb.Append($" {s.id} {s.tier} {s.value} on '{floor}' y {bestY:0.00};");
                }
                m.Collect();
                PrefabUtility.SaveAsPrefabAsset(root, path);
                return sb.ToString();
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        /// <summary>Readable cash token from existing primitives (no new assets): a dark plinth, a stack of green cash bricks with gold bands,
        /// a gold ring (Unlit HDR so it reads in fog) and the amount. No colliders (it never blocks movement).</summary>
        static GameObject BuildCashVisual(Transform parent, L02CashPickup.RiskTier tier, long value)
        {
            var v = Empty(parent, "Visual", Vector3.zero);
            var cash = Mat("CashGreen", new Color(0.22f, 0.62f, 0.28f), 0.35f);
            var band = Mat("CashGold", new Color(1f, 0.78f, 0.2f), 0.6f);
            Cyl(v.transform, "Plinth", new Vector3(0f, 0.05f, 0f), 0.42f, 0.1f, Mat("Abyss", new Color(0.16f, 0.06f, 0.26f), 0f), false);
            int bricks = tier == L02CashPickup.RiskTier.High ? 4 : tier == L02CashPickup.RiskTier.Moderate ? 3 : 2;
            for (int i = 0; i < bricks; i++)
            {
                float y = 0.18f + i * 0.13f;
                Box(v.transform, $"Cash brick {i + 1}", new Vector3(0f, y, 0f), new Vector3(0.5f, 0.11f, 0.26f), cash, false, Quaternion.Euler(0f, i * 17f, 0f));
                Box(v.transform, $"Band {i + 1}", new Vector3(0f, y, 0f), new Vector3(0.08f, 0.12f, 0.27f), band, false, Quaternion.Euler(0f, i * 17f, 0f));
            }
            var ring = Cyl(v.transform, "Glow ring", new Vector3(0f, 0.12f, 0f), 0.55f, 0.02f, CashGlow(), false);
            Text(v.transform, "$" + value.ToString("N0"), new Vector3(0f, 0.95f + bricks * 0.1f, 0f), 0.06f, new Color(0.55f, 1f, 0.55f));
            return v;
        }

        static Material CashGlow()
        {
            string path = $"{MaterialsDir}/L02_CashGlow.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m != null) return m;
            EnsureFolder(MaterialsDir);
            m = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            m.SetColor("_BaseColor", new Color(2.4f, 1.9f, 0.4f, 1f)); // HDR gold (URP Unlit; script-made emissive Lit loses _EMISSION)
            AssetDatabase.CreateAsset(m, path);
            return m;
        }
    }
}
