using System;
using System.Text;
using DeathDebt.Experimental.CourseKit.Hazards;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants.Editor
{
    /// <summary>
    /// TNC-NPC-006 — the isolated NPC-006 LAB course "N6" (root <see cref="N6RootName"/>, x 520). It is NOT a competition stage:
    /// no sequence preset references it, so it is only ever played by its single-module development launches (Death Debt ▸
    /// TNC-NPC-006 ▸ Launch ▸ …, in-memory profile). Three test modules built from existing pieces:
    /// <list type="bullet">
    /// <item><b>N6-M01 Edge &amp; Lethal Pit Lab</b> (GD-16): a walkway with ordinary open edges (damage + reset) and ONE clearly marked
    /// lethal pit (<see cref="L02LethalPit"/>: red/black chevron rim, red glow, LETHAL PIT signs).</item>
    /// <item><b>N6-M02 Piston Crusher Lane</b> (GD-20): three existing H09 gates on a 3.2 m lane (two Opposing Jaws, one Ceiling), each
    /// with a <see cref="L02NodeKind.HazardGate"/> node in front of it.</item>
    /// <item><b>N6-M03 Pulse Floor</b> (GD-21): the existing H10 6 × 5 tile floor (L1 stripes) with three lanes chosen at a HazardGate.</item>
    /// </list>
    /// Prefabs are generated once (kept afterwards; "Regenerate" overwrites). The course is built with <c>preserved = true</c> so the
    /// shared rebuild never runs the hazard-geometry or dressing passes over the other courses' prefabs (no fileID churn).
    /// All values TEMP.
    /// </summary>
    public static partial class Npc003Level02Builder
    {
        public const string N6ConfigPath = Root + "/NPC006_LabConfig.asset";
        public const string N6LevelAssetPath = Root + "/NPC006_N6_Lab.asset";
        public const string N6RootName = "NPC006_Lab";

        public static readonly CourseSpec N6Spec = new CourseSpec
        {
            courseId = "N6", configPath = N6ConfigPath, levelAssetPath = N6LevelAssetPath, rootName = N6RootName, hostName = "NPC006 Course N6 (lab, not a stage)",
            levelIdSeed = "NPC006-N6", levelDisplayName = "NPC-006 Lab", startPadFile = "N6_StartPad",
            generators = new (string, Func<GameObject>)[]
            {
                ("N6_StartPad", BuildN6StartPad),
                ("N6_M01_EdgePitLab", BuildN6M01),
                ("N6_M02_PistonLane", BuildN6M02),
                ("N6_M03_PulseFloor", BuildN6M03),
            },
            sequenceFiles = new[] { "N6_M01_EdgePitLab", "N6_M02_PistonLane", "N6_M03_PulseFloor" },
            sequenceSeconds = new[] { 40f, 40f, 40f },
            origin = new Vector3(520f, 0f, 0f),
            expectedHazardDistribution = "",
            preserved = true, // generated here, never re-geometried / re-dressed by the shared passes
        };

        [MenuItem("Death Debt/TNC-NPC-006/Lab ▸ Build NPC-006 Lab Course In Scene (creates missing prefabs)", priority = 40)]
        static void BuildN6Menu() => Debug.Log(BuildLab(false, true));
        [MenuItem("Death Debt/TNC-NPC-006/Lab ▸ Regenerate Lab Module Prefabs + Rebuild (overwrite)…", priority = 41)]
        static void RegenN6Menu()
        {
            if (!EditorUtility.DisplayDialog("Regenerate NPC-006 lab", "This OVERWRITES the four N6 lab prefabs with the generated defaults.", "Overwrite", "Cancel")) return;
            Debug.Log(BuildLab(true, true));
        }

        public static string BuildLab(bool overwrite, bool save)
        {
            var scene = EditorSceneManager.GetActiveScene();
            if (scene.path != Npc001SceneBuilder.ScenePath) return $"REFUSED: active scene is '{scene.path}', not the experiment scene.";
            if (EditorApplication.isPlaying) return "REFUSED: exit Play Mode first.";
            var sb = new StringBuilder("[NPC006] Lab course N6\n");
            EnsureFolder(ModulesDir);
            foreach (var (file, build) in N6Spec.generators)
            {
                string path = $"{ModulesDir}/{file}.prefab";
                if (!overwrite && AssetDatabase.LoadAssetAtPath<GameObject>(path) != null) { sb.AppendLine("kept   " + path); continue; }
                var go = build();
                PrefabUtility.SaveAsPrefabAsset(go, path);
                UnityEngine.Object.DestroyImmediate(go);
                sb.AppendLine((overwrite ? "WROTE  " : "created ") + path);
            }
            bool newCfg = AssetDatabase.LoadAssetAtPath<Level02Config>(N6ConfigPath) == null;
            sb.Append(RebuildCourse(N6Spec, false));
            var cfg = AssetDatabase.LoadAssetAtPath<Level02Config>(N6ConfigPath);
            if (cfg != null && newCfg)
            {
                // Lab defaults (TEMP): a timer-only test of one module, ordinary edges damage + reset, no cannons, no collapse.
                cfg.completionRule = L02CompletionRule.TimerOnly;
                cfg.singleModuleSeconds = 40f;
                cfg.cannonsEnabled = false;
                cfg.collapseEnabled = false;
                cfg.ordinaryEdgeRule = PerimeterRule.DamageAndReset;
                cfg.ordinaryEdgeDamage = 20;
                cfg.sweepersRunUntilCollapse = false;
                EditorUtility.SetDirty(cfg);
                AssetDatabase.SaveAssetIfDirty(cfg);
                sb.AppendLine("lab config: timer only, 40 s single-module, no cannons, no collapse, ordinary edges DamageAndReset 20 HP (TEMP)");
            }
            if (save) { EditorSceneManager.SaveScene(scene); sb.AppendLine("scene saved"); }
            return sb.ToString();
        }

        // ===================================================================================== GD-22 Door Gauntlet finish correction

        [MenuItem("Death Debt/TNC-NPC-006/Stage 1 ▸ Apply GD-22 Door Gauntlet finish correction (L02-M05 prefab)", priority = 50)]
        static void Gd22Menu() => Debug.Log(ApplyGd22FinishCorrection());

        /// <summary>
        /// TNC-NPC-006 GD-22: moves the L02-M05 FinalZone to z 28.95 with radius 1.45 (ring paint resized) and the M05-FINISH node to
        /// z 28.9 / radius 0.9, so no capsule standing in the finish area can be reached by the plaza sweeper (arm reach 5.4 m from z 21.5
        /// + body radius 0.4 → 27.3; near edge now 27.5). Only the Stage 1 prefab; the NPC-004 baseline copy is never touched. Idempotent.
        /// </summary>
        public static string ApplyGd22FinishCorrection()
        {
            string path = $"{ModulesDir}/L02_M05_DoorGauntlet.prefab";
            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var m = root.GetComponent<L02Module>();
                if (m == null || m.finalZone == null) return "GD-22: L02-M05 prefab has no module / final zone";
                var before = $"zone z {m.finalZone.localPosition.z:0.00} r {m.finalZoneRadius:0.00}";
                m.finalZone.localPosition = new Vector3(0f, 0f, 28.95f);
                m.finalZoneRadius = 1.45f;
                var ring = m.finalZone.Find("FinalZoneRing (paint)");
                if (ring != null) ring.localScale = new Vector3(2.9f, ring.localScale.y, 2.9f);
                string node = "FINISH node not found";
                foreach (var n in root.GetComponentsInChildren<L02RouteNode>(true))
                    if (n.nodeId == "M05-FINISH") { n.transform.localPosition = new Vector3(0f, 0f, 28.9f); n.radius = 0.9f; node = "FINISH node z 28.9 r 0.9"; }
                PrefabUtility.SaveAsPrefabAsset(root, path);
                return $"GD-22 applied to {path}: {before} → zone z 28.95 r 1.45 (ring resized); {node}";
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        static Material UnlitGlow()
        {
            string path = $"{MaterialsDir}/N6_LethalGlow.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m != null) return m;
            EnsureFolder(MaterialsDir);
            m = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            m.SetColor("_BaseColor", new Color(3.2f, 0.12f, 0.08f, 1f)); // HDR red (URP Unlit keeps it; emissive Lit loses _EMISSION when script-made)
            AssetDatabase.CreateAsset(m, path);
            return m;
        }

        static void Labelled(Transform t, string title, string sub, float z)
        {
            Text(t, title, new Vector3(0f, 7.2f, z), 0.2f, Color.white);
            if (!string.IsNullOrEmpty(sub)) Text(t, sub, new Vector3(0f, 6.2f, z), 0.12f, new Color(1f, 0.9f, 0.4f));
        }

        // ===================================================================================== start pad

        static GameObject BuildN6StartPad()
        {
            var go = NewModule("N6-START", "Lab Start Pad", 0, 9f, out var m);
            m.isStartPad = true;
            m.collapses = false;
            m.primaryChallenge = "Lab staging (no hazards). NPC-006 test course, not a competition stage.";
            var t = go.transform;
            Tiles(t, "Floor", -W * 0.5f, W * 0.5f, 0f, 9f, 0f, 3f, Blue, DeepPurple);
            SideWall(t, -1f, 0f, 9f); SideWall(t, 1f, 0f, 9f);
            Box(t, "BackWall", new Vector3(0f, 1.7f, -0.25f), new Vector3(W + 1f, 3.4f, 0.5f), Purple);
            Text(t, "NPC-006 LAB · NOT A STAGE", new Vector3(0f, 9.6f, 9f), 0.24f, new Color(1f, 0.9f, 0.3f));
            m.exitGate = Gate(t, 9f, 0f, "LAB", Magenta);
            SpawnGrid(m, t, 2.0f, 0f, 5, 4, 3f, 1.5f);
            m.holdNode = Node(t, "N6-START-HOLD", L02NodeKind.Hold, new Vector3(0f, 0f, 5.5f), 3f);
            var exit = Node(t, "N6-START-EXIT", L02NodeKind.Waypoint, new Vector3(0f, 0f, 8.3f), 1.5f);
            Link(m.holdNode, exit);
            m.entryNodes.Add(m.holdNode); m.exitNodes.Add(exit);
            Abyss(t, 0f, 9f, 0f);
            return go;
        }

        // ===================================================================================== N6-M01 Edge & Lethal Pit Lab

        public const float N6PitX = 1f, N6PitZ = 12f, N6PitW = 2f, N6PitL = 4f; // an interior hole (floor all round it)

        static GameObject BuildN6M01()
        {
            float L = 24f;
            var go = NewModule("N6-M01", "Edge & Lethal Pit Lab", 1, L, out var m);
            m.collapses = false;
            m.perimeterRule = PerimeterRule.InheritLevel; // ordinary edges follow the level's ordinary-edge rule (DamageAndReset)
            m.primaryChallenge = "GD-16 lab: an 8 m walkway with ORDINARY open edges (fall = damage + reset) and one CLEARLY MARKED LETHAL PIT (fall = elimination).";
            m.hazardGroups.Add(new L02Module.HazardGroup { label = "Ordinary open edges (damage + reset)", source = "walkway edges over the pit", skill = "edge awareness" });
            m.hazardGroups.Add(new L02Module.HazardGroup { label = "Marked lethal pit (elimination)", source = "L02LethalPit + red/black chevron rim, red glow, LETHAL PIT signs", skill = "route choice" });
            m.catalogStatus = "NEW (NPC-006 lab) - not a stage";
            m.difficultyNotes = "edges: level ordinary-edge rule (20 HP + reset) · lethal pit 2 × 4 m hole at x 0..2, z 10–14 (floor on every side)";
            var t = go.transform;
            Tiles(t, "NearLedge", -W * 0.5f, W * 0.5f, 0f, 4f, 0f, 2f, Pink, Purple);
            Tiles(t, "Walkway", -4f, 4f, 4f, 20f, 0f, 2f, Blue, Purple,
                (x, z) => Mathf.Abs(x - N6PitX) < N6PitW * 0.5f && Mathf.Abs(z - N6PitZ) < N6PitL * 0.5f); // the pit hole (tile centres x 1, z 11 / 13)
            Tiles(t, "FarLedge", -W * 0.5f, W * 0.5f, 20f, L, 0f, 2f, Pink, Purple);
            SideWall(t, -1f, 0f, 4f); SideWall(t, 1f, 0f, 4f); SideWall(t, -1f, 20f, L); SideWall(t, 1f, 20f, L);
            // ordinary edges: the usual yellow warning paint along both walkway sides (no lethal marking)
            foreach (float sx in new[] { -1f, 1f }) Box(t, "EdgeWarn (paint)", new Vector3(sx * 3.85f, 0.006f, 12f), new Vector3(0.3f, 0.01f, 16f), Yellow, false);
            var pitGo = Empty(t, "LETHAL PIT", new Vector3(N6PitX, 0f, N6PitZ));
            var pit = pitGo.AddComponent<L02LethalPit>();
            pit.displayName = "Lab Lethal Pit";
            pit.size = new Vector2(N6PitW, N6PitL);
            pit.margin = 0.4f; // < the 2 m of floor between the hole and the walkway edge
            pit.BuildMarking(Red, Hazard, UnlitGlow(), Mat("SignBoard", new Color(0.55f, 0.05f, 0.08f)), null);
            Labelled(t, "N6·01 · EDGE & LETHAL PIT LAB", "yellow edge = damage + reset · red chevrons = LETHAL PIT", 0.2f);
            var n0 = Node(t, "N6M01-IN", L02NodeKind.Waypoint, new Vector3(0f, 0f, 1.2f), 1.4f);
            var w1 = Node(t, "N6M01-W1", L02NodeKind.Waypoint, new Vector3(-1.8f, 0f, 7.5f), 1.0f);
            var w2 = Node(t, "N6M01-W2", L02NodeKind.Waypoint, new Vector3(-2.0f, 0f, 12f), 0.9f);
            var w3 = Node(t, "N6M01-W3", L02NodeKind.Waypoint, new Vector3(-1.8f, 0f, 16.5f), 1.0f);
            m.holdNode = Node(t, "N6M01-HOLD", L02NodeKind.Hold, new Vector3(0f, 0f, 21.8f), 1.4f);
            var ex = Node(t, "N6M01-EXIT", L02NodeKind.Waypoint, new Vector3(0f, 0f, L - 0.7f), 1.5f);
            Link(n0, w1); Link(w1, w2); Link(w2, w3); Link(w3, m.holdNode); Link(m.holdNode, ex);
            m.entryNodes.Add(n0); m.exitNodes.Add(ex);
            m.exitGate = Gate(t, L, 0f, "", Magenta);
            SpawnGrid(m, t, 0.9f, 0f, 8, 2, 1.7f, 1.2f);
            Abyss(t, 0f, L, 0f);
            return go;
        }

        // ===================================================================================== N6-M02 Piston Crusher Lane (H09)

        public static readonly float[] N6GateZ = { 8f, 13.5f, 19f };

        static GameObject BuildN6M02()
        {
            float L = 26f, lane = 3.2f;
            var go = NewModule("N6-M02", "Piston Crusher Lane", 2, L, out var m);
            m.collapses = false;
            m.primaryChallenge = "GD-20 lab: three existing H09 Piston Crusher gates on one 3.2 m lane (Opposing Jaws ×2, Ceiling ×1): watch the red warning, wait, cross in an open window; Ceiling = crouch / slide under.";
            m.hazardGroups.Add(new L02Module.HazardGroup { label = "H09 Piston Crusher ×3 (jaws, jaws, ceiling; staggered delays)", source = "CourseKit H09PistonCrusher (LEP-003), TEMP timings", skill = "timing, crouch" });
            m.catalogStatus = "NEW (NPC-006 lab) - not a stage";
            m.difficultyNotes = "warning 1.0 / advance 0.36 / dwell 0.6 / retract 0.8 / idle 1.2 s · delays 0 / 1.6 / 0.8 s · Medium tier (10 HP TEMP) · lane edges = ordinary (damage + reset)";
            var t = go.transform;
            Tiles(t, "NearLedge", -W * 0.5f, W * 0.5f, 0f, 4f, 0f, 2f, Pink, Purple);
            Tiles(t, "Lane", -lane * 0.5f, lane * 0.5f, 4f, 22f, 0f, 1.6f, Blue, Purple);
            Tiles(t, "FarLedge", -W * 0.5f, W * 0.5f, 22f, L, 0f, 2f, Pink, Purple);
            SideWall(t, -1f, 0f, 4f); SideWall(t, 1f, 0f, 4f); SideWall(t, -1f, 22f, L); SideWall(t, 1f, 22f, L);
            Labelled(t, "N6·02 · PISTON CRUSHER LANE (H09)", "red pulse = crush in 1 s · ceiling: crouch under", 0.2f);
            var kinds = new[] { H09PistonCrusher.Variant.OpposingJaws, H09PistonCrusher.Variant.OpposingJaws, H09PistonCrusher.Variant.Ceiling };
            var delays = new[] { 0f, 1.6f, 0.8f };
            var gates = new H09PistonCrusher[3];
            for (int i = 0; i < 3; i++)
            {
                var g = new GameObject($"N6M02-H09-{i + 1} ({kinds[i]})");
                g.transform.SetParent(t, false);
                g.transform.localPosition = new Vector3(0f, 0f, N6GateZ[i]);
                var p = g.AddComponent<H09PistonCrusher>();
                p.pieceId = $"N6M02-H09-{i + 1}";
                p.variant = kinds[i];
                p.initialDelaySeconds = delays[i];
                p.idleJitterMaxSeconds = 0f;
                p.autoCycle = true;
                p.laneWidth = 3.0f; p.gateLength = 2.0f;
                p.haltRelease = H09PistonCrusher.HaltRelease.RetractEarly;
                p.holdOpenWhileActorDown = true;
                p.severity = H09PistonCrusher.Severity.Medium;
                p.hitScope = H09PistonCrusher.HitScope.PerGate;
                p.logLevel = H09PistonCrusher.LogLevel.Off;
                p.BuildProxyGeometry();
                gates[i] = p;
            }
            var n0 = Node(t, "N6M02-IN", L02NodeKind.Waypoint, new Vector3(0f, 0f, 1.2f), 1.4f);
            var entry = Node(t, "N6M02-LANE", L02NodeKind.Waypoint, new Vector3(0f, 0f, 3.6f), 1.0f);
            Link(n0, entry);
            L02RouteNode prev = entry;
            for (int i = 0; i < 3; i++)
            {
                var hg = Node(t, $"N6M02-GATE-{i + 1}", L02NodeKind.HazardGate, new Vector3(0f, 0f, N6GateZ[i] - 2.2f), 0.7f, 0.5f);
                hg.hazard = gates[i];
                var after = Node(t, $"N6M02-AFTER-{i + 1}", L02NodeKind.Waypoint, new Vector3(0f, 0f, N6GateZ[i] + 2.0f), 0.8f);
                Link(prev, hg); Link(hg, after);
                prev = after;
            }
            m.holdNode = Node(t, "N6M02-HOLD", L02NodeKind.Hold, new Vector3(0f, 0f, 23.8f), 1.4f);
            var ex = Node(t, "N6M02-EXIT", L02NodeKind.Waypoint, new Vector3(0f, 0f, L - 0.7f), 1.5f);
            Link(prev, m.holdNode); Link(m.holdNode, ex);
            m.entryNodes.Add(n0); m.exitNodes.Add(ex);
            m.exitGate = Gate(t, L, 0f, "", Magenta);
            SpawnGrid(m, t, 0.9f, 0f, 8, 2, 1.7f, 1.2f);
            Abyss(t, 0f, L, 0f);
            return go;
        }

        // ===================================================================================== N6-M03 Pulse Floor (H10)

        public static readonly float[] N6LaneX = { -3f, 1f, 5f }; // columns 1, 3, 5 → stripe groups 1, 0, 2 (L1 stripes = column mod 3)

        static GameObject BuildN6M03()
        {
            // 6 m approach + 8 rows (16 m) + 6 m: contestants are on the floor while groups preview / warn / fire (first delay 1 s).
            // (A 4 m approach, 5 rows and the 2 s default delay let everybody cross before the first pulse: legitimate but uninformative.)
            float z0 = 6f, depth = 16f, L = z0 + depth + 6f;
            var go = NewModule("N6-M03", "Pulse Floor", 2, L, out var m);
            m.collapses = false;
            m.primaryChallenge = "GD-21 lab: the existing H10 Pulse Floor (6 × 8 tiles of 2 m, L1 stripes = one column group hot at a time): pick a lane, wait while its tiles telegraph, cross on safe tiles, step off a warning tile.";
            m.hazardGroups.Add(new L02Module.HazardGroup { label = "H10 Pulse Floor (3 stripe groups; preview 1 s, warning 1 s, active 0.8 s)", source = "CourseKit PulseFloorPiece (LEP-003), TEMP timings", skill = "observation, timing, lane choice" });
            m.catalogStatus = "NEW (NPC-006 lab) - not a stage";
            m.difficultyNotes = "L1 stripes, seed 1, stride 2.4 s, rest 3.6 s, first delay 1 s · Medium tier (10 HP TEMP) · walls keep contestants on the grid";
            var t = go.transform;
            Tiles(t, "NearLedge", -W * 0.5f, W * 0.5f, 0f, z0, 0f, 2f, Pink, Purple);
            Tiles(t, "FarLedge", -W * 0.5f, W * 0.5f, z0 + depth, L, 0f, 2f, Pink, Purple);
            SideWall(t, -1f, 0f, L); SideWall(t, 1f, 0f, L);
            foreach (float sx in new[] { -1f, 1f }) Box(t, "GridWall", new Vector3(sx * 6.25f, 1.0f, z0 + depth * 0.5f), new Vector3(0.5f, 2.0f, depth), Purple);
            Box(t, "GridSideFill L (floor)", new Vector3(-7.5f, -0.25f, z0 + depth * 0.5f), new Vector3(3f, 0.5f, depth), DeepPurple);
            Box(t, "GridSideFill R (floor)", new Vector3(7.5f, -0.25f, z0 + depth * 0.5f), new Vector3(3f, 0.5f, depth), DeepPurple);
            var fgo = new GameObject("N6M03-H10 Pulse Floor");
            fgo.transform.SetParent(t, false);
            fgo.transform.localPosition = new Vector3(0f, 0f, z0); // grid near edge (row A) at z0, columns centred on x
            var pf = fgo.AddComponent<PulseFloorPiece>();
            pf.pieceId = "N6M03-H10";
            pf.columns = 6; pf.rows = 8; pf.tileSize = 2f;
            pf.firstDelaySeconds = 1f;
            pf.severity = PulseFloorSeverity.Medium;
            pf.seed = 1;
            pf.order = PulseFloorOrder.SeededPermutationPerCycle;
            pf.autoRun = true;
            pf.singleFloorCollider = true;
            pf.buildLandings = false;
            pf.blockedCells = new string[0];
            pf.ApplyPatternPreset(PulseFloorPattern.L1_Stripes);
            pf.sideOverhang = 0f;
            pf.landingDepth = 2f;
            pf.BuildProxyGeometry();
            Labelled(t, "N6·03 · PULSE FLOOR (H10)", "outline = soon · hatch pulse = 1 s · lit = burns", 0.2f);
            var n0 = Node(t, "N6M03-IN", L02NodeKind.Waypoint, new Vector3(0f, 0f, 1.2f), 1.4f);
            var split = Node(t, "N6M03-GATE", L02NodeKind.HazardGate, new Vector3(0f, 0f, z0 - 1.6f), 1.2f, 0.5f);
            split.hazard = pf;
            Link(n0, split);
            m.holdNode = Node(t, "N6M03-HOLD", L02NodeKind.Hold, new Vector3(0f, 0f, z0 + depth + 3.5f), 1.4f);
            string[] ids = { "L", "C", "R" };
            float[] risk = { 0.3f, 0.5f, 0.7f };
            for (int i = 0; i < 3; i++)
            {
                var lin = Node(t, $"N6M03-{ids[i]}-IN", L02NodeKind.Waypoint, new Vector3(N6LaneX[i], 0f, z0 - 0.4f), 0.7f, risk[i]);
                var lout = Node(t, $"N6M03-{ids[i]}-OUT", L02NodeKind.Waypoint, new Vector3(N6LaneX[i], 0f, z0 + depth + 0.8f), 0.9f);
                Link(split, lin); Link(lin, lout); Link(lout, m.holdNode);
            }
            var ex = Node(t, "N6M03-EXIT", L02NodeKind.Waypoint, new Vector3(0f, 0f, L - 0.7f), 1.5f);
            Link(m.holdNode, ex);
            m.entryNodes.Add(n0); m.exitNodes.Add(ex);
            m.exitGate = Gate(t, L, 0f, "", Magenta);
            SpawnGrid(m, t, 0.9f, 0f, 8, 2, 1.7f, 1.2f);
            Abyss(t, 0f, L, 0f);
            return go;
        }
    }
}
