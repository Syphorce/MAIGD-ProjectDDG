using System;
using System.Collections.Generic;
using System.Text;
using DeathDebt.Experimental.CourseKit;
using DeathDebt.Experimental.CourseKit.Hazards;
using UnityEditor;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants.Editor
{
    /// <summary>
    /// TNC-A7 WP5: <b>Race 3 "The Final Race"</b> (course R3, x 790) built from the four Assignment 6 R02 production candidates:
    /// (1) Fractured Bridge → (2) Sweeping Arm with Homing Turrets → (3) Cross Fire Atrium → (4) Compression Run → (5) Treasure Finish
    /// (the Treasure Dig itself is added behind the finish by <see cref="A7FinishArena"/>). Every module is a NEW generator in this file
    /// (no LEP-003 editor code is called: that assembly is not referenced here); the source values are restated with file:line
    /// citations in each generator's comment. The course is <c>preserved</c>: the shared NPC-003 rebuild never regenerates or re-dresses
    /// it. Menu: Death Debt ▸ TNC-A7 ▸ Build R3 Module Prefabs / Rebuild R3 In Scene. Every value is TEMP (HCD review pending).
    /// Source → candidate map: D:\3 - MAIGD\MAIGD-ProjectDDG-logs\TNC-A7_2026-11-29\analysis\R3_Source_To_Candidate_Map.md.
    /// </summary>
    public static partial class Npc003Level02Builder
    {
        public const string R3ConfigPath = Root + "/NPC008_R3Config.asset";
        /// <summary>Data-only copy of the production Cube hazard at the atrium cannon's authored speed (9 m/s, flight cap 22 m).</summary>
        const string R3AtriumHazardPath = "Assets/DeathDebt/Settings/CannonHazards/A7_R3_CannonCubeAtriumHazard.asset";
        /// <summary>A6 R02 sweeper arm band: underside 1.10 m (HCD Q6 raise, CourseCandidateBuilder.Pieces.cs:282-285), 1.0 m thick
        /// (ProBuilder arm cube, scene YAML :13598 size 1.0 on the axis that the arm rotation turns vertical) → top 2.10 m.</summary>
        // TNC-A7 integrator: the A6 source band is 1.10–2.10 m, but the shared crouch capsule is 1.2 m (a crouching contestant would be hit);
        // raised to the game's standard high-arm bottom 1.30 m (substitution, see the R3 map). Thickness kept at the source 1.0 m.
        const float R3ArmBottom = 1.30f, R3ArmThickness = 1.0f;

        public static readonly CourseSpec R3Spec = new CourseSpec
        {
            courseId = "R3", configPath = R3ConfigPath, levelAssetPath = Root + "/NPC008_R3_FinalRace.asset", rootName = "NPC008_Race3", hostName = "NPC008 Course R3",
            levelIdSeed = "NPC008-R3", levelDisplayName = "Race 3: The Final Race", startPadFile = "R3_StartPad",
            generators = new (string, Func<GameObject>)[]
            {
                ("R3_StartPad", BuildR3StartPad), ("R3_M01_FracturedBridge", BuildR3M01), ("R3_M02_SweepingArm", BuildR3M02),
                ("R3_M03_CrossfireAtrium", BuildR3M03), ("R3_M04_CompressionRun", BuildR3M04), ("R3_M05_TreasureFinish", BuildR3M05),
            },
            sequenceFiles = new[] { "R3_M01_FracturedBridge", "R3_M02_SweepingArm", "R3_M03_CrossfireAtrium", "R3_M04_CompressionRun", "R3_M05_TreasureFinish" },
            sequenceSeconds = new[] { 24f, 24f, 24f, 24f, 24f },
            origin = new Vector3(790f, 0f, 0f), expectedHazardDistribution = "", preserved = true,
            sweeperFiles = new[] { "R3_M02_SweepingArm" }, dispenserFiles = new string[0],
        };

        // ===================================================================================== menus

        [MenuItem("Death Debt/TNC-A7/Build R3 Module Prefabs (A7, idempotent)", priority = 2)]
        static void BuildR3PrefabsMenu() => Debug.Log(BuildR3Prefabs(false));
        [MenuItem("Death Debt/TNC-A7/Rebuild R3 In Scene", priority = 12)]
        static void RebuildR3Menu() => Debug.Log(RebuildCourse(R3Spec, true));

        // ===================================================================================== the R3 build

        /// <summary>Generates the missing R3 prefabs (<paramref name="regenerate"/> overwrites them), writes the R3 config (120 s,
        /// deadlines 24/48/72/96/120, warning 7 s, Free Race, cash), applies the sweeper geometry with the A6 R02 arm band, the R3 cash
        /// table and the finish pen + Treasure Dig. Idempotent.</summary>
        public static string BuildR3Prefabs(bool regenerate)
        {
            var sb = new StringBuilder("[A7] Build R3 prefabs\n");
            EnsureFolder(ModulesDir);
            EnsureR3AtriumHazard(sb);
            foreach (var (file, build) in R3Spec.generators)
            {
                if (build == null) continue;
                string path = $"{ModulesDir}/{file}.prefab";
                if (!regenerate && AssetDatabase.LoadAssetAtPath<GameObject>(path) != null) { sb.AppendLine($"  kept   {path}"); continue; }
                var go = build();
                PrefabUtility.SaveAsPrefabAsset(go, path);
                UnityEngine.Object.DestroyImmediate(go);
                sb.AppendLine($"  generated {path}");
            }
            A7Config(R3Spec, sb, total: 120f, deadlines: new List<float> { 24f, 48f, 72f, 96f, 120f }, warn: 7f, progression: L02Progression.FreeRace, cash: true);
            // The R3 config is R3-only: its HIGH arm band is the A6 R02 sweeper's (slide under 1.10 m; a 1.2 m crouch does not fit).
            var cfg = AssetDatabase.LoadAssetAtPath<Level02Config>(R3ConfigPath);
            if (cfg != null)
            {
                cfg.highArmBottom = R3ArmBottom; cfg.highArmThickness = R3ArmThickness;
                EditorUtility.SetDirty(cfg);
                sb.AppendLine($"  config {R3ConfigPath}: high arm {R3ArmBottom:0.00}–{R3ArmBottom + R3ArmThickness:0.00} m (A6 R02 sweeper band)");
            }
            sb.Append(Npc004Builder.ApplyHazardGeometry(R3ConfigPath, R3Spec.sweeperPrefabs, R3Spec.dispenserPrefabs));
            foreach (var kv in R3CashSpots()) sb.AppendLine(ApplyCash($"{ModulesDir}/{kv.Key}", kv.Value));
            sb.AppendLine(A7FinishArena("R3_M05_TreasureFinish", "R3"));
            sb.AppendLine(TncModuleTitleInstaller.InstallOnCoursePrefabs("R3_")); // TNC-FINAL-001 A01: R3 module titles (if any) are human-only, one-time
            if (cfg != null) AssetDatabase.SaveAssetIfDirty(cfg);
            return sb.ToString();
        }

        /// <summary>Data-only opt-in (as D-A7-05's ceiling hazard): a copy of the production Cube hazard with the EXP-01 cannon's
        /// projectile speed 9 m/s (Lep003LinearCannon.cs:57) and a lifetime equal to its flight cap 22 m / 9 m/s
        /// (Lep003LinearCannon.cs:62, :161). Damage, size, warning 0.9 s (CannonCubeHazard.asset:20) and Linear steering are kept.</summary>
        static void EnsureR3AtriumHazard(StringBuilder sb)
        {
            if (AssetDatabase.LoadAssetAtPath<HazardDefinition>(R3AtriumHazardPath) != null) { sb.AppendLine("  kept   " + R3AtriumHazardPath); return; }
            var cube = AssetDatabase.LoadAssetAtPath<HazardDefinition>(CubeHazard);
            if (cube == null) { sb.AppendLine("  MISSING " + CubeHazard + " (atrium sockets fall back to the production Cube)"); return; }
            var h = UnityEngine.Object.Instantiate(cube);
            h.name = "A7_R3_CannonCubeAtriumHazard";
            h.displayName = "Cube (R3 atrium, 9 m/s)";
            h.speed = 9f;
            h.lifetime = 22f / 9f;
            AssetDatabase.CreateAsset(h, R3AtriumHazardPath);
            sb.AppendLine("  created " + R3AtriumHazardPath + " (Cube copy: speed 9 m/s, lifetime 2.44 s = 22 m flight cap; EXP-01 cannon values)");
        }

        static void PassThroughPanel(Transform t, string name, Vector3 c, Vector3 size)
        {
            // Keeps bodies in, lets every cannon shot through (DeathDebt.HazardPassThrough, TNC-ENV-01).
            var p = Box(t, name, c, size, Purple);
            UnityEngine.Object.DestroyImmediate(p.GetComponent<MeshRenderer>()); UnityEngine.Object.DestroyImmediate(p.GetComponent<MeshFilter>());
            p.AddComponent<HazardPassThrough>();
        }

        // ===================================================================================== start pad

        /// <summary>R3 start pad: the line-up (no hazards, no title sign). Same layout as the other A7 start pads (9 m, 20 spawns,
        /// hold → exit gate). Not from an A6 R02 source.</summary>
        static GameObject BuildR3StartPad()
        {
            var go = NewModule("R3-START", "Start Pad", 0, 9f, out var m);
            m.isStartPad = true;
            m.primaryChallenge = "Line-up for the final race (no hazards).";
            m.catalogStatus = "NEW (TNC-A7) - HCD review pending";
            var t = go.transform;
            Tiles(t, "Floor", -W * 0.5f, W * 0.5f, 0f, 9f, 0f, 3f, Blue, DeepPurple);
            SideWall(t, -1f, 0f, 9f); SideWall(t, 1f, 0f, 9f);
            Box(t, "BackWall", new Vector3(0f, 1.7f, -0.25f), new Vector3(W + 1f, 3.4f, 0.5f), Purple);
            for (int i = -3; i <= 3; i++) Box(t, "RunChevron", new Vector3(i * 2.4f, 0.012f, 4.5f), new Vector3(1.1f, 0.02f, 1.1f), Yellow, false, Quaternion.Euler(0f, 45f, 0f));
            m.exitGate = Gate(t, 9f, 0f, "", Magenta);
            SpawnGrid(m, t, 2.0f, 0f, 5, 4, 3f, 1.5f);
            m.holdNode = Node(t, "R3-START-HOLD", L02NodeKind.Hold, new Vector3(0f, 0f, 5.5f), 3f);
            var exit = Node(t, "R3-START-EXIT", L02NodeKind.Waypoint, new Vector3(0f, 0f, 8.3f), 1.5f);
            Link(m.holdNode, exit); m.entryNodes.Add(m.holdNode); m.exitNodes.Add(exit);
            Abyss(t, 0f, 9f, 0f);
            return go;
        }

        // ===================================================================================== R3-M01 Fractured Bridge (A6 R02 EXP-03)

        // H15 tile + timing values, restated from Exp03FractureBridgeLayout.cs (TEMP there, TEMP here).
        // TNC-A7 integrator substitution (R3 journey 2026-11-29: 201 falls, 2/20 qualified, human never left the bridge): tile width
        // 2.0 → 3.0 m and crack 0.6 → 1.2 s (learning tile 0.9 → 1.5 s); gaps, absent and restore keep the A6 source values. TEMP.
        const float R3TileW = 3.0f, R3TileL = 3.0f, R3TileT = 0.4f, R3Gap = 3.0f;          // source :83 W 2.0 :84 :85 :86
        const float R3CrackStd = 1.2f, R3CrackLearn = 1.5f, R3Absent = 3.0f, R3Restore = 0.5f; // source :87 0.6 :88 0.9 :89
        const float R3P0End = 5f;        // P0 z[0,5] = CoreTakeoffZ (:111, :128)
        const float R3P1Start = 32f;     // P1 z0 = 32 (:129) = 5 + 4 × 3 + 5 × 3
        const float R3P1End = 38f;       // A7: 6 m (source 8 m, :129) — the 90° turn became a dog-leg (see the generator comment)
        static readonly float[] R3CoreX = { -6f, 0f, 6f };   // -6 = source CoreAxisX (:110); 0 / +6 = A7 parallel lanes
        static readonly float[] R3FinaleX = { -3f, 3f };     // A7 dog-leg lanes (source: one finale lane travelling +X, :112-:113)

        /// <summary>
        /// <b>Source:</b> A6 R02 EXP-03 Fracture Bridge (M09 + H15 Crumblewalk), Exp03FractureBridgeLayout.cs rev 0.2.0 + the
        /// Composition in Exp03FractureBridgeBuilder.cs:277-321.
        /// <para><b>Kept:</b> the H15 tile pattern and timing — tiles 2.0 × 3.0 × 0.4 m (:83-:85), every gap 3.0 m (:86), core = 4 tiles
        /// with the C1 learning tile cracking in 0.9 s (:88, :153) and the rest in 0.6 s (:87), finale = 2 tiles (:114), absent 3.0 s and
        /// restore 0.5 s (:89); the core take-off edge at z 5 (:111) so C1–C4 sit exactly at z 8–11 / 14–17 / 20–23 / 26–29 and P1 starts
        /// at z 32 (:129, :159); group settings Contact trigger, rise filter 0, inset 0, no sequence mode, no restore on respawn
        /// (Exp03FractureBridgeBuilder.cs:293-297) and the per-tile Cracking override (:305); tiles laid by the package's own generator
        /// (CourseCrumblewalk.Proxy.cs:41, same formula as the layout's Along(), :159). The defining decision is kept: you can never stand
        /// on a tile (0.6 s), a run-speed jump clears every 3 m gap, sprinting overshoots a 3 m tile (design note, builder :166).</para>
        /// <para><b>Substituted (why):</b> (1) one core lane → THREE parallel core lanes (x −6 = the source axis, 0, +6) and one finale
        /// lane → TWO (x ±3): 20 contestants on one 2 m lane would each land on a tile the leader already cracked; (2) the 90° turn on P1
        /// (finale travelling +X, :112-:113) does not fit an 18 m bay (P1 + 15 m of tiles and gaps + a 3 m P2 needs ≥ 21 m of X), so the
        /// finale also travels +Z after a lateral dog-leg on P1 (x −6/0/+6 → ±3: re-aim and line up again, the turn's function); P1 is
        /// 6 m deep instead of 8 m; (3) the lab's checkpoints CP.01–03 and fall zone (CourseRun respawn, nonlethal) → the L02 perimeter
        /// rule ResetOnly over WATER (no damage, as the source; the reset point is the module spawn on P0, not the turn pad);
        /// (4) the 30 × 40 m frame walls → the course side walls + invisible pit panels. NPCs: no H15 perception exists, so every tile
        /// is a run-speed hop (JumpGap, hop) from its far edge — never a Hold on a tile — landing ≈ 1.0 m into the next tile and taking
        /// off ≈ 0.2 s later (crack 0.6 s).</para>
        /// </summary>
        static GameObject BuildR3M01()
        {
            float L = R3P1End + R3Gap * 3f + R3TileL * 2f + 5f; // 38 + 15 + 5 = 58
            float p2Start = R3P1End + R3Gap * 3f + R3TileL * 2f; // 53
            var go = NewModule("R3-M01", "Fractured Bridge", 2, L, out var m);
            m.primaryChallenge = "Keep moving: crumbling 2 × 3 m tiles over water, 3 m gaps, a tile drops 0.6 s after you land on it (the first one 0.9 s). Pick a lane, hop tile to tile, re-aim on the turn pad, then two more tiles.";
            m.hazardGroups.Add(new L02Module.HazardGroup { label = "Crumbling tiles (H15): 3 core lanes × 4 + 2 finale lanes × 2", source = "CourseKit CourseCrumblewalk (H15, A6 R02 EXP-03 Fracture Bridge)", skill = "jump timing, keep moving, lane choice" });
            m.perimeterRule = PerimeterRule.ResetOnly;
            m.catalogStatus = "NEW (TNC-A7, from A6 R02 EXP-03 Fracture Bridge) - HCD review pending";
            m.difficultyNotes = "tiles 3.0 × 3.0 m (A6 2.0), gaps 3.0 m, crack 1.2 s (C1 1.5 s; A6 0.6 / 0.9), absent 3.0 s, restore 0.5 s · core lanes x −6/0/+6 (z 8–29), finale lanes x ±3 (z 41–50) · water = reset only (no damage)";
            var t = go.transform;
            Tiles(t, "P0 (start pad)", -W * 0.5f, W * 0.5f, 0f, R3P0End, 0f, 2.5f, Pink, Purple);
            Tiles(t, "P1 (turn pad)", -W * 0.5f, W * 0.5f, R3P1Start, R3P1End, 0f, 3f, Pink, Purple);
            Tiles(t, "P2 (exit pad)", -W * 0.5f, W * 0.5f, p2Start, L, 0f, 2.5f, Pink, Purple);
            foreach (var (z, dir) in new[] { (R3P0End, -1f), (R3P1Start, 1f), (R3P1End, -1f), (p2Start, 1f) })
                Box(t, "EdgeWarn (paint)", new Vector3(0f, 0.006f, z + dir * 0.12f), new Vector3(W, 0.01f, 0.24f), Yellow, false);
            foreach (float side in new[] { -1f, 1f })
            {
                SideWall(t, side, 0f, R3P0End); SideWall(t, side, R3P1Start, R3P1End); SideWall(t, side, p2Start, L);
                InvisiblePanel(t, "PitPanel (invisible)", new Vector3(side * (W * 0.5f + 0.25f), 1.0f, (R3P0End + R3P1Start) * 0.5f), new Vector3(0.3f, 7f, R3P1Start - R3P0End));
                InvisiblePanel(t, "PitPanel (invisible)", new Vector3(side * (W * 0.5f + 0.25f), 1.0f, (R3P1End + p2Start) * 0.5f), new Vector3(0.3f, 7f, p2Start - R3P1End));
            }

            // ---- H15 groups (one CourseCrumblewalk per lane, origin = the take-off pad edge, as the source's Group())
            string[] coreId = { "L", "C", "R" };
            string[] finId = { "FL", "FR" };
            for (int i = 0; i < R3CoreX.Length; i++) R3CrumbleGroup(t, $"R3M01-H15-CORE-{coreId[i]}", new Vector3(R3CoreX[i], 0f, R3P0End), new[] { "C1", "C2", "C3", "C4" }, true);
            for (int i = 0; i < R3FinaleX.Length; i++) R3CrumbleGroup(t, $"R3M01-H15-FINALE-{finId[i].Substring(1)}", new Vector3(R3FinaleX[i], 0f, R3P1End), new[] { "F1", "F2" }, false);

            // ---- route: P0 → lane run-up → take-off at each surface's far edge (run-speed hop) → P1 → dog-leg → finale → P2
            var n0 = Node(t, "R3M01-IN", L02NodeKind.Waypoint, new Vector3(0f, 0f, 1.2f), 1.4f);
            m.holdNode = Node(t, "R3M01-HOLD", L02NodeKind.Hold, new Vector3(0f, 0f, L - 2.4f), 1.4f);
            var ex = Node(t, "R3M01-EXIT", L02NodeKind.Waypoint, new Vector3(0f, 0f, L - 0.7f), 1.5f);
            var finRun = new L02RouteNode[R3FinaleX.Length];
            float[] finRisk = { 0.45f, 0.55f };
            for (int f = 0; f < R3FinaleX.Length; f++)
            {
                float fx = R3FinaleX[f];
                finRun[f] = Node(t, $"R3M01-{finId[f]}-RUN", L02NodeKind.Waypoint, new Vector3(fx, 0f, R3P1End - 2.8f), 0.8f, finRisk[f]);
                var take = Node(t, $"R3M01-{finId[f]}-T0", L02NodeKind.JumpGap, new Vector3(fx, 0f, R3P1End), 0.6f, finRisk[f]); take.hop = true;
                Link(finRun[f], take);
                L02RouteNode prev = take;
                for (int k = 0; k < 2; k++)
                {
                    float far = R3P1End + R3Gap + R3TileL + k * (R3TileL + R3Gap); // 44, 50
                    var j = Node(t, $"R3M01-{finId[f]}-F{k + 1}", L02NodeKind.JumpGap, new Vector3(fx, 0f, far), 0.6f, finRisk[f]); j.hop = true;
                    Link(prev, j); prev = j;
                }
                var land = Node(t, $"R3M01-{finId[f]}-LAND", L02NodeKind.Waypoint, new Vector3(fx, 0f, p2Start + 1.6f), 1.0f);
                Link(prev, land); Link(land, m.holdNode);
            }
            float[] coreRisk = { 0.35f, 0.5f, 0.65f };
            for (int i = 0; i < R3CoreX.Length; i++)
            {
                float x = R3CoreX[i];
                var run = Node(t, $"R3M01-{coreId[i]}-RUN", L02NodeKind.Waypoint, new Vector3(x, 0f, 2.2f), 0.8f, coreRisk[i]);
                Link(n0, run);
                var take = Node(t, $"R3M01-{coreId[i]}-T0", L02NodeKind.JumpGap, new Vector3(x, 0f, R3P0End), 0.6f, coreRisk[i]); take.hop = true;
                Link(run, take);
                L02RouteNode prev = take;
                for (int k = 0; k < 4; k++)
                {
                    float far = R3P0End + R3Gap + R3TileL + k * (R3TileL + R3Gap); // 11, 17, 23, 29
                    var j = Node(t, $"R3M01-{coreId[i]}-C{k + 1}", L02NodeKind.JumpGap, new Vector3(x, 0f, far), 0.6f, coreRisk[i]); j.hop = true;
                    Link(prev, j); prev = j;
                }
                var land = Node(t, $"R3M01-{coreId[i]}-LAND", L02NodeKind.Waypoint, new Vector3(x, 0f, R3P1Start + 1.6f), 1.0f);
                Link(prev, land);
                // dog-leg: each core lane feeds the nearest finale lane(s)
                if (x < 0f) Link(land, finRun[0]); else if (x > 0f) Link(land, finRun[1]); else Link(land, finRun[0], finRun[1]);
            }
            Link(m.holdNode, ex);
            m.entryNodes.Add(n0); m.exitNodes.Add(ex);
            m.exitGate = Gate(t, L, 0f, "", Magenta);
            SpawnGrid(m, t, 0.9f, 0f, 10, 2, 1.7f, 1.2f);
            Water(t, new Vector3(0f, -1.6f, (R3P0End + p2Start) * 0.5f), new Vector2(W + 6f, p2Start - R3P0End + 2f));
            Abyss(t, 0f, L, 0f);
            return go;
        }

        /// <summary>One H15 group laid along +Z from <paramref name="origin"/> (the take-off edge), exactly as the source Composition's
        /// Group() (Exp03FractureBridgeBuilder.cs:277-307); the first tile of a core group is the 0.9 s learning tile.</summary>
        static CourseCrumblewalk R3CrumbleGroup(Transform t, string pieceId, Vector3 origin, string[] ids, bool learningFirst)
        {
            var go = Empty(t, pieceId + " (H15 Crumblewalk)", origin);
            var c = go.AddComponent<CourseCrumblewalk>();
            c.pieceId = pieceId;
            c.tiles = new CrumbleTileSpec[0];
            c.tileThickness = R3TileT;
            c.layoutCount = ids.Length;
            c.layoutTileSize = new Vector2(R3TileW, R3TileL);
            c.layoutGap = R3Gap;
            c.crackTime = R3CrackStd;
            c.absentTime = R3Absent;
            c.restoreTime = R3Restore;
            c.triggerMode = CourseCrumblewalk.TriggerMode.Contact;
            c.contactRiseFilter = 0f;
            c.contactInset = 0f;
            c.sequenceMode = false;
            c.restoreOnPlayerRespawn = false;
            c.logTransitions = false; // 20 contestants: no per-transition console lines (A7)
            c.GenerateStraightLayout();
            for (int i = 0; i < c.tiles.Length && i < ids.Length; i++)
            {
                c.tiles[i].id = ids[i];
                c.tiles[i].crackTimeOverride = learningFirst && i == 0 ? R3CrackLearn : 0f;
            }
            c.BuildProxyGeometry();
            return c;
        }

        // ===================================================================================== R3-M02 Sweeping Arm with Homing Turrets (A6 R02 sweeper)

        /// <summary>
        /// <b>Source:</b> A6 R02 sweeper production candidate, scene TNC_A6R02_Sweeper_ProductionCandidate.unity, section
        /// "Sweeping Lane #1" ▸ "Rectangular Sweeper" (CourseRotator pieceId 04-ROTATOR, YAML :116329-:116331), wired by
        /// CourseCandidateBuilder.Pieces.cs WireSweeper (:251-:292).
        /// <para><b>Kept:</b> speed 60°/s clockwise (YAML :116330-:116331, Pieces.cs:263-:264); FOUR arms at 90° (TNC_Shell_Sweeper Arm0–Arm3);
        /// arm reach 3.0 m (Arm tip plate at 2.962 m, YAML object Arm0_TipPlate :89606) from a 1.0 m hub (hub ProBuilder size 2 × 2 × 2,
        /// :106342); the arm band underside 1.10 m (raised 0.25 m so a 0.9 m slide fits, Pieces.cs:282-:285) and 1.0 m thick (arm cube
        /// :13598) — a HIGH, slide-only arm (crouch 1.2 m and a 1.4 m jump do not clear it); the lane: a 10 × 10 m floor (Plane
        /// size 10 × 10, :5425) with 1 m × 1 m border walls along both sides (PolyShape 10 × 1, extrude 1) → 8 m walkable, hub 4.0 m
        /// from the entry edge and 6.0 m from the exit edge (entry socket x 1.55, hub x −2.45, exit socket x −8.45).</para>
        /// <para><b>Substituted (why):</b> the HCD sweeper object → the course's GP_Rotator sweeper (<see cref="Sweeper"/>) with the
        /// same reach / speed / arm count, named "[HIGH]" so the shared hazard-geometry pass builds slide-only arms, with the R3 config's
        /// high band set to the source 1.10–2.10 m; the source has NO turrets: "Homing Turrets" are TWO production Cone (homing) cannons
        /// on raised pylons standing in water strips outside the lane (A6 R02 docs do not confirm homing on that candidate — implemented
        /// as Cone sockets, values from R2-M03's Cone tower: interval 6.5 s, max 1, staggered half an interval); bodies are kept in the
        /// lane by pass-through panels (shots fly through). NPCs cross through the sweep (SweeperCross, reach 3.0); the border-wall tops
        /// are a player-only escape, as in the source.</para>
        /// </summary>
        static GameObject BuildR3M02()
        {
            const float laneZ0 = 3f, laneLen = 10f, hubFromEntry = 4f, reach = 3.0f, laneHalf = 5f, border = 1f;
            float laneZ1 = laneZ0 + laneLen, hubZ = laneZ0 + hubFromEntry, L = laneZ1 + 4f;
            var go = NewModule("R3-M02", "Sweeping Arm", 2, L, out var m);
            m.primaryChallenge = "Slide under the sweeping arm: four HIGH arms (1.10 m underside) at 60°/s fill an 8 m lane — standing or crouching gets you hit — while two homing turrets track you.";
            m.hazardGroups.Add(new L02Module.HazardGroup { label = "Four-arm HIGH sweeper (reach 3.0 m, 60°/s, slide under)", source = "CourseKit GP_Rotator + CourseImpactSource (Medium) — A6 R02 Sweeping Lane #1 values", skill = "slide timing" });
            m.hazardGroups.Add(new L02Module.HazardGroup { label = "Homing turrets (2 Cone cannons on pylons)", source = "Production cannons: CannonConeHazard (A7 addition: the A6 R02 lane had no turrets)", skill = "awareness under pressure" });
            m.perimeterRule = PerimeterRule.ResetOnly;
            m.catalogStatus = "NEW (TNC-A7, from A6 R02 Sweeper Production Candidate) - HCD review pending";
            m.difficultyNotes = "lane 10 × 10 m (8 m walkable between 1 m border walls) · hub 4 m in · 4 arms, reach 3.0 m, 60°/s cw, arm 1.10–2.10 m (slide only) · Cone pylons z 9 / 11, interval 6.5 s, first 1.5 / 4.75 s";
            var t = go.transform;
            Tiles(t, "EntryFloor", -W * 0.5f, W * 0.5f, 0f, laneZ0, 0f, 3f, Pink, Magenta);
            Tiles(t, "LaneFloor", -laneHalf, laneHalf, laneZ0, laneZ1, 0f, 2.5f, Orange, Yellow);
            Tiles(t, "ExitFloor", -W * 0.5f, W * 0.5f, laneZ1, L, 0f, 3f, Pink, Magenta);
            foreach (float side in new[] { -1f, 1f })
            {
                SideWall(t, side, 0f, laneZ0); SideWall(t, side, laneZ1, L);
                float bx = side * (laneHalf - border * 0.5f);
                Box(t, "LaneBorder", new Vector3(bx, border * 0.5f, (laneZ0 + laneZ1) * 0.5f), new Vector3(border, border, laneLen), Purple).AddComponent<L02CollapseFloor>();
                Box(t, "LaneBorderCap (paint)", new Vector3(bx, border + 0.006f, (laneZ0 + laneZ1) * 0.5f), new Vector3(border, 0.01f, laneLen), Hazard, false);
                // the lane ends: walls from the lane edge to the bay edge (the water strips beside the lane are closed)
                foreach (float z in new[] { laneZ0, laneZ1 })
                    Box(t, "LaneEndWall", new Vector3(side * (laneHalf + W * 0.5f) * 0.5f, 1.7f, z), new Vector3(W * 0.5f - laneHalf, 3.4f, 0.4f), Purple);
                PassThroughPanel(t, "LanePanel (invisible, shots pass)", new Vector3(side * (laneHalf + 0.1f), 2.25f, (laneZ0 + laneZ1) * 0.5f), new Vector3(0.2f, 4.5f, laneLen));
                InvisiblePanel(t, "BayPanel (invisible)", new Vector3(side * (W * 0.5f + 0.25f), 1.8f, (laneZ0 + laneZ1) * 0.5f), new Vector3(0.3f, 3.6f, laneLen));
            }
            var sweep = Sweeper(t, "R3M02", new Vector3(0f, 0f, hubZ), reach, 4, 60f, 0f);
            sweep.clockwise = true;
            sweep.gameObject.name = "R3M02 [HIGH] Sweeper (GP_Rotator)"; // [HIGH]: slide-only arms whatever the config pattern
            string grp = m.hazardGroups[1].label;
            Pylon(t, "R3M02-HL", -1f, hubZ + 2f, 1.6f, ConeHazard, grp, 1.5f, 6.5f, 1, 8.0f);
            Pylon(t, "R3M02-HR", 1f, hubZ + 4f, 1.6f, ConeHazard, grp, 4.75f, 6.5f, 1, 8.0f);
            m.exitGate = Gate(t, L, 0f, "", Magenta);
            SpawnGrid(m, t, 0.8f, 0f);
            var n0 = Node(t, "R3M02-IN", L02NodeKind.Waypoint, new Vector3(0f, 0f, 1.2f), 1.4f);
            var xl = Node(t, "R3M02-CROSS-L", L02NodeKind.SweeperCross, new Vector3(-2.0f, 0f, laneZ0 + 0.4f), 0.8f, 0.45f);
            var xr = Node(t, "R3M02-CROSS-R", L02NodeKind.SweeperCross, new Vector3(2.0f, 0f, laneZ0 + 0.4f), 0.8f, 0.55f);
            xl.rotator = xr.rotator = sweep; xl.sweeperReach = xr.sweeperReach = reach;
            var outL = Node(t, "R3M02-OUT-L", L02NodeKind.Waypoint, new Vector3(-2.0f, 0f, laneZ1 - 2.4f), 0.9f);
            var outR = Node(t, "R3M02-OUT-R", L02NodeKind.Waypoint, new Vector3(2.0f, 0f, laneZ1 - 2.4f), 0.9f);
            m.holdNode = Node(t, "R3M02-HOLD", L02NodeKind.Hold, new Vector3(0f, 0f, laneZ1 + 2.0f), 1.6f);
            var ex = Node(t, "R3M02-EXIT", L02NodeKind.Waypoint, new Vector3(0f, 0f, L - 0.7f), 1.5f);
            Link(n0, xl, xr); Link(xl, outL); Link(xr, outR); Link(outL, m.holdNode); Link(outR, m.holdNode); Link(m.holdNode, ex);
            m.entryNodes.Add(n0); m.exitNodes.Add(ex);
            Water(t, new Vector3(0f, -1.6f, (laneZ0 + laneZ1) * 0.5f), new Vector2(W + 6f, laneLen + 1f));
            Abyss(t, 0f, L, 0f);
            return go;
        }

        // ===================================================================================== R3-M03 Cross Fire Atrium (A6 R02 EXP-01)

        /// <summary>
        /// <b>Source:</b> A6 R02 EXP-01 Crossfire Atrium (M07 + H10 Pulse Floor + Linear Cannon lane), Exp01CrossfireAtriumLayout.cs
        /// (module-local, used 1:1 as R3-M03 module-local x / z) and Exp01CrossfireAtriumBuilder.cs MakePulseFloor (:335-:364).
        /// <para><b>Kept:</b> the H10 grid 6 × 5 tiles of 2.0 m at z 3–13, x ±6 (Layout :63; Builder :341), pattern E1 Diagonal
        /// (:351) = stride 2.0 s / rest 4.0 s (PulseFloorPiece.cs:866), preview 1.0 / warning 1.0 / active 0.8 / cooldown 1.2 s and first
        /// delay 2.0 s (PulseFloorPiece.cs defaults :79 :82 :85 :87 :94), Medium severity (:342), seed 1 (:343), seeded permutation (:344),
        /// blocked cells C1 + E3 = the two cover pylons (Layout :80), side overhang 0.15 (:352), landing depth 3 (:353), no floor collider
        /// of its own (:346, the module provides one continuous floor, Layout :122); room walls 3.5 m at x ±6.5–6.75 (Layout :60, :134-:137);
        /// the entry baffle x ±3, z 1.65–1.95, 1.5 m (:144), cover pylon P1 x −6.5…−4, z 7–9 and P2 x −2…0, z 11–13, both 3.5 m (:146-:147);
        /// the cannon bay window z 6–13 as a pass-through grille (:64, :154) with solid stubs either side; the cannon at the far corner
        /// z 14 (Mount :68), muzzle 0.775 m (:75), 9 m/s (Lep003LinearCannon.cs:57, via the R3 Cube copy), the H10 phase lock as a fixed
        /// beat — one launch 0.2 s (beat offset, Lep003LinearCannon.cs:81, :321) after the first quiet window opens: H10 steps start at 2 /
        /// 4 / 6 s, the last Active ends at 8.8 s, so the quiet window is 8.8–13.0 s each 10 s cycle → launch 9.0 s, warning 0.9 s before
        /// (CannonCubeHazard.asset:20) = socket first shot 8.1 s, interval 10 s (= one shot per H10 cycle).</para>
        /// <para><b>Substituted (why):</b> Lep003LinearCannon (not perceived by NPCs, phase-locked in code) → production Cube sockets
        /// (L02CannonSocket) on raised pylons, timed to the computed quiet window; ONE west cannon → a west + a mirrored EAST cannon
        /// (x ±8, z 14, launches 9.0 s / 9.6 s) firing through mirrored windows so the lines of fire CROSS over the floor (brief); the
        /// east side has no source cover (the protected-cell guarantee, Layout :84, holds for the west cannon only); the lab back wall
        /// with its 3 m doorway (:132-:133), the front wall, the 3 m exit corridor (:138-:141) and the zone gate (Lep003CannonBuilder.cs:63-:69)
        /// are dropped (20 contestants; a 3 m doorway would jam the race): the room opens onto the full-width entry and an exit plaza.
        /// NPCs pick a lane at a HazardGate per lane (node.hazard = the PulseFloorPiece), as the NPC-006 lab does.</para>
        /// </summary>
        static GameObject BuildR3M03()
        {
            const float grid0 = 3f, grid1 = 13f, room = 6.5f, wallT = 0.25f, wallH = 3.5f, win0 = 6f, win1 = 13f, roomEnd = 16.25f;
            float L = 19f;
            var go = NewModule("R3-M03", "Cross Fire Atrium", 3, L, out var m);
            m.primaryChallenge = "Read the floor and the guns: the pulse floor burns one diagonal group at a time; in its quiet beat the two corner cannons fire across the room. Use the baffle and the two pillars as cover.";
            m.hazardGroups.Add(new L02Module.HazardGroup { label = "H10 Pulse Floor 6 × 5 (E1 diagonal; preview 1 s, warning 1 s, active 0.8 s)", source = "CourseKit PulseFloorPiece (H10, A6 R02 EXP-01 Crossfire Atrium)", skill = "observation, timing, lane choice" });
            m.hazardGroups.Add(new L02Module.HazardGroup { label = "Crossing Linear cannons (2, west + east, fire in the floor's quiet beat)", source = "Production cannons: Cube copy at 9 m/s (A7_R3_CannonCubeAtriumHazard) on raised pylons", skill = "cover use, timing" });
            m.perimeterRule = PerimeterRule.ResetOnly;
            m.catalogStatus = "NEW (TNC-A7, from A6 R02 EXP-01 Crossfire Atrium) - HCD review pending";
            m.difficultyNotes = "grid 6 × 5 × 2 m, E1 stride 2.0 s rest 4.0 s, blocked C1/E3 · cannons x ±8 z 14, muzzle 0.775 m, 9 m/s, launches 9.0 / 9.6 s then every 10 s · cover: baffle 1.5 m, pillars 3.5 m";
            var t = go.transform;
            // floors: entry landing, one continuous collider under the grid (H10 tiles are visual), exit landing, exit plaza, cannon bays
            Tiles(t, "EntryLanding", -room - wallT, room + wallT, 0f, grid0, 0f, 3f, Yellow, Orange);
            var gf = Box(t, "GridFloor (collision)", new Vector3(0f, -0.1f, (grid0 + grid1) * 0.5f), new Vector3((room + wallT) * 2f, 0.2f, grid1 - grid0), DeepPurple);
            UnityEngine.Object.DestroyImmediate(gf.GetComponent<MeshRenderer>()); UnityEngine.Object.DestroyImmediate(gf.GetComponent<MeshFilter>());
            gf.AddComponent<L02CollapseFloor>();
            Box(t, "GridBase (visual)", new Vector3(0f, -0.12f, (grid0 + grid1) * 0.5f), new Vector3((room + wallT) * 2f, 0.2f, grid1 - grid0), DeepPurple, false);
            Tiles(t, "ExitLanding", -room - wallT, room + wallT, grid1, roomEnd, 0f, 3.25f, Yellow, Orange);
            Tiles(t, "ExitPlaza", -W * 0.5f, W * 0.5f, roomEnd, L, 0f, 3f, Pink, Magenta);
            SideWall(t, -1f, roomEnd, L); SideWall(t, 1f, roomEnd, L);
            var steel = Mat("GS_Steel", new Color(0.208f, 0.231f, 0.298f), 0.5f);
            foreach (float side in new[] { -1f, 1f })
            {
                float wx = side * (room + wallT * 0.5f);
                // room wall: solid below the window, pass-through grille in the window, solid stub above it (source :134-:137, :154)
                Box(t, "RoomWall S", new Vector3(wx, wallH * 0.5f, win0 * 0.5f), new Vector3(wallT, wallH, win0), Purple);
                Box(t, "RoomWall N (stub)", new Vector3(wx, wallH * 0.5f, (win1 + roomEnd) * 0.5f), new Vector3(wallT, wallH, roomEnd - win1), Purple);
                PassThroughPanel(t, "Grille (blocks bodies, never a shot)", new Vector3(wx, wallH * 0.5f, (win0 + win1) * 0.5f), new Vector3(wallT, wallH, win1 - win0));
                for (float z = win0 + 0.25f; z < win1; z += 0.5f) Box(t, "GrilleBar", new Vector3(wx, wallH * 0.5f, z), new Vector3(0.06f, wallH, 0.06f), Yellow, false);
                Box(t, "GrilleRail", new Vector3(wx, wallH - 0.05f, (win0 + win1) * 0.5f), new Vector3(0.1f, 0.1f, win1 - win0), Yellow, false);
                Box(t, "WallCap", new Vector3(wx, wallH + 0.06f, roomEnd * 0.5f), new Vector3(wallT + 0.1f, 0.12f, roomEnd), Yellow, false);
                // cannon bay (unreachable): floor, back wall, south + north walls (source :150-:153, widened to the bay edge)
                float bx0 = room + wallT, bx1 = W * 0.5f;
                Box(t, "CannonBay Floor", new Vector3(side * (bx0 + bx1) * 0.5f, -0.1f, roomEnd * 0.5f), new Vector3(bx1 - bx0, 0.2f, roomEnd), DeepPurple);
                Box(t, "CannonBay BackWall", new Vector3(side * (bx1 + 0.125f), wallH * 0.5f, roomEnd * 0.5f), new Vector3(0.25f, wallH, roomEnd), Purple);
                Box(t, "CannonBay SouthWall", new Vector3(side * (bx0 + bx1) * 0.5f, wallH * 0.5f, 0.125f), new Vector3(bx1 - bx0, wallH, 0.25f), Purple);
                Box(t, "CannonBay NorthWall", new Vector3(side * (bx0 + bx1) * 0.5f, wallH * 0.5f, roomEnd - 0.125f), new Vector3(bx1 - bx0, wallH, 0.25f), Purple);
                Box(t, "Window header", new Vector3(wx, wallH + 0.5f, (win0 + win1) * 0.5f), new Vector3(0.3f, 0.6f, win1 - win0 + 0.4f), steel, false);
            }
            // cover (source :144-:147)
            Box(t, "Cover Baffle", new Vector3(0f, 0.75f, 1.8f), new Vector3(6f, 1.5f, 0.3f), Pink);
            Box(t, "Cover Baffle cap", new Vector3(0f, 1.53f, 1.8f), new Vector3(6.05f, 0.06f, 0.35f), Hazard, false);
            Box(t, "Cover P1 (cell C1)", new Vector3(-5.25f, 1.75f, 8f), new Vector3(2.5f, 3.5f, 2f), Pink);
            Box(t, "Cover P2 (cell E3)", new Vector3(-1f, 1.75f, 12f), new Vector3(2f, 3.5f, 2f), Pink);
            Box(t, "Cover P1 stripe", new Vector3(-5.25f, 3.53f, 8f), new Vector3(2.55f, 0.06f, 2.05f), Hazard, false);
            Box(t, "Cover P2 stripe", new Vector3(-1f, 3.53f, 12f), new Vector3(2.05f, 0.06f, 2.05f), Hazard, false);
            // H10 pulse floor (source MakePulseFloor, module branch)
            var fgo = Empty(t, "R3M03-H10 Pulse Floor", new Vector3(0f, 0f, grid0));
            var pf = fgo.AddComponent<PulseFloorPiece>();
            pf.pieceId = "R3M03-H10";
            pf.columns = 6; pf.rows = 5; pf.tileSize = 2f;
            pf.severity = PulseFloorSeverity.Medium;
            pf.seed = 1;
            pf.order = PulseFloorOrder.SeededPermutationPerCycle;
            pf.autoRun = true;
            pf.singleFloorCollider = false;
            pf.buildLandings = false;
            pf.firstDelaySeconds = 2f;
            pf.blockedCells = new[] { "C1", "E3" };
            pf.ApplyPatternPreset(PulseFloorPattern.E1_Diagonal);
            pf.sideOverhang = 0.15f;
            pf.landingDepth = 3f;
            pf.BuildProxyGeometry();
            // the crossing cannons: same corner (z 14) on both sides, staggered 0.6 s, both inside the 8.8–13.0 s quiet window
            var hz = AssetDatabase.LoadAssetAtPath<HazardDefinition>(R3AtriumHazardPath) != null ? R3AtriumHazardPath : CubeHazard;
            string grp = m.hazardGroups[1].label;
            Pylon(t, "R3M03-W", -1f, 14f, 0.775f, hz, grp, 8.1f, 10f, 1, 8.0f);
            Pylon(t, "R3M03-E", 1f, 14f, 0.775f, hz, grp, 8.7f, 10f, 1, 8.0f);
            // route: round the baffle (west or east end), a HazardGate per floor lane (one onward lane node = the lane is the check)
            // round the baffle end (x ±4.2, in front of it), then behind it (z 2.5 > baffle back 1.95 + capsule 0.35): every leg
            // clears the baffle (x ±3, z 1.65–1.95) by ≥ 0.39 m
            var n0 = Node(t, "R3M03-IN", L02NodeKind.Waypoint, new Vector3(0f, 0f, 0.6f), 1.4f);
            var aroundW = Node(t, "R3M03-BAFFLE-W", L02NodeKind.Waypoint, new Vector3(-4.2f, 0f, 1.0f), 0.8f, 0.4f);
            var aroundE = Node(t, "R3M03-BAFFLE-E", L02NodeKind.Waypoint, new Vector3(4.2f, 0f, 1.0f), 0.8f, 0.6f);
            var endW = Node(t, "R3M03-BEHIND-W", L02NodeKind.Waypoint, new Vector3(-3.8f, 0f, 2.5f), 0.6f);
            var endE = Node(t, "R3M03-BEHIND-E", L02NodeKind.Waypoint, new Vector3(3.8f, 0f, 2.5f), 0.6f);
            Link(n0, aroundW, aroundE); Link(aroundW, endW); Link(aroundE, endE);
            m.holdNode = Node(t, "R3M03-HOLD", L02NodeKind.Hold, new Vector3(0f, 0f, roomEnd + 0.6f), 1.6f);
            var lanes = new (string id, float x, float risk, L02RouteNode from)[]
            {
                ("C2", -3f, 0.3f, endW), ("C4", 1f, 0.45f, endW), ("C5", 3f, 0.55f, endE), ("C6", 5f, 0.7f, endE),
            };
            foreach (var ln in lanes)
            {
                var hg = Node(t, $"R3M03-GATE-{ln.id}", L02NodeKind.HazardGate, new Vector3(ln.x, 0f, grid0 - 0.6f), 0.6f, ln.risk);
                hg.hazard = pf;
                var lin = Node(t, $"R3M03-{ln.id}-IN", L02NodeKind.Waypoint, new Vector3(ln.x, 0f, grid0 - 0.1f), 0.5f, ln.risk);
                var lout = Node(t, $"R3M03-{ln.id}-OUT", L02NodeKind.Waypoint, new Vector3(ln.x, 0f, grid1 + 1.0f), 0.9f);
                Link(ln.from, hg); Link(hg, lin); Link(lin, lout); Link(lout, m.holdNode);
            }
            var ex = Node(t, "R3M03-EXIT", L02NodeKind.Waypoint, new Vector3(0f, 0f, L - 0.7f), 1.5f);
            Link(m.holdNode, ex);
            m.entryNodes.Add(n0); m.exitNodes.Add(ex);
            m.exitGate = Gate(t, L, 0f, "", Magenta);
            SpawnGrid(m, t, 0.5f, 0f, 7, 2, 1.7f, 0.5f);
            Abyss(t, 0f, L, 0f);
            return go;
        }

        // ===================================================================================== R3-M04 Compression Run (A6 R02 EXP-02)

        // Exp02Layout.cs (Logic assembly, TEMP values) restated: lane geometry :138-:147, H09 geometry :150-:161, timings :162,
        // gates :201-:209 (green wave L, the composition preset: Exp02CompressionRunBuilder.cs:26), alcoves :230-:235.
        const float R3LaneHalf = 1.5f, R3LaneOuter = 3.5f, R3LaneWallH = 3.2f, R3AlcoveDepth = 1.0f, R3AlcoveLintel = 2.4f, R3BayClear = 0.05f;
        const float R3H09Stroke = 1.5f /* TNC-FINAL-001: lane/2, the jaws meet (was 1.2) */, R3H09WindUp = 0.05f, R3H09GateLen = 2.0f, R3H09Lane = 3.0f;
        static readonly float[] R3LaneX = { -4.5f, 4.5f };   // A7: two parallel corridors (source: one)
        const float R3RunOffset = 2f;                         // source z 0 → module z 2 (entry plaza)
        const float R3RunEnd = 32f;                           // source corridor kept to z 32 (source exit run to 40)
        static readonly (string id, int kind, float z, float delay)[] R3Gates = // kind 0 = jaws, 1 = slot, 2 = ceiling
        {
            ("G1", 0, 4f, 0.000f), ("G2", 0, 9f, 0.769f), ("G3", 0, 14f, 1.538f), ("G4", 1, 19f, 2.308f), ("C1", 2, 24f, 3.077f), ("C2", 2, 29f, 3.846f),
        };
        static readonly (int side, float z0, float z1)[] R3Alcoves = { (1, 5.5f, 7.5f), (-1, 10.5f, 12.5f), (1, 15.5f, 17.5f) };

        static float R3GateHalfX(int kind) => kind == 2 ? R3H09Lane * 0.5f + 0.5f : R3H09Lane * 0.5f + (R3H09Stroke + 0.2f + R3H09WindUp + 0.05f) + 0.2f; // Exp02Layout.cs:254-:257
        static float R3GateHalfZ(int kind) => kind == 2 ? R3H09GateLen * 0.5f + 0.1f : R3H09GateLen * 0.5f + 0.2f;                                        // :260-:263

        /// <summary>
        /// <b>Source:</b> A6 R02 EXP-02 Compression Run (M08 + H09 Piston Crusher), Exp02Layout.cs (shared layout table) and
        /// Exp02CompressionRunBuilder.cs MakeGate (:286-:326).
        /// <para><b>Kept:</b> a 3.0 m corridor (half 1.5, :138) between 3.2 m walls (:141) built to 3.5 m (:139); six H09 gates at source
        /// z 4 / 9 / 14 / 19 / 24 / 29 (pitch 5 m = 2 m gate + 3 m pocket, :201-:209): G1–G3 full Opposing Jaws (bottom 0.05, top 2.65,
        /// :154, :156), G4 the slide SLOT (jaw bottom 1.15 m, :155), C1–C2 Ceiling pistons (rest 2.80 m, dwell 1.60 m, :159-:160);
        /// stroke 1.2, wind-up 0.05, housing top 3.2, gantry 3.6, probe skin 0.05 (:152-:161); timings warning 1.0 / advance 0.36 /
        /// dwell 0.6 / retract 0.8 / idle 1.2 s (:162, cycle 3.96 s); the GREEN WAVE L delays 0 / 0.769 / 1.538 / 2.308 / 3.077 / 3.846 s
        /// (:203-:208; the composition preset, Exp02CompressionRunBuilder.cs:26) — walking at 6.5 m/s meets every gate open; severity Medium,
        /// per-gate hit scope, retract early, hold open while a body is down (Builder :317-:320); the three refuge alcoves 1.0 × 2.0 m with
        /// a 2.4 m lintel (:143-:145, :230-:235); bay recesses leaving 0.05 m round every H09 body (:147, :254-:271); floor marks for the
        /// latest slide start (z 15.4, :238) and "be low" before the ceiling lane (z 21.7, :240).</para>
        /// <para><b>Substituted (why):</b> ONE corridor → TWO identical corridors (x ±4.5) side by side in the 18 m bay (20 contestants
        /// would queue single file in 3 m pockets), median and outer strips filled with 3.2 m blocks; the lab checkpoints (:211-:216),
        /// fall catch and exit apron run (z 32–40) → an entry plaza (2 m) and an exit plaza (4 m); H09 log level Off (source Hits:
        /// console spam with 20 contestants). NPCs: a HazardGate node 2.2 m before each jaw/slot gate and 1.6 m before each ceiling
        /// gate (node.hazard = that H09), exactly as the NPC-006 lab's N6-M02; NPC perception treats the slot as a jaw (they wait for it
        /// open; only the human can slide the closed slot).</para>
        /// </summary>
        static GameObject BuildR3M04()
        {
            float runEnd = R3RunOffset + R3RunEnd, L = runEnd + 4f; // 34, 38
            var go = NewModule("R3-M04", "Compression Run", 3, L, out var m);
            m.primaryChallenge = "Ride the green wave: six piston gates in a 3 m corridor (three jaws, a slide slot, two ceiling crushers) close in sequence — keep walking pace and every gate is open; stop and you are out of phase. Refuge alcoves on the sides.";
            m.hazardGroups.Add(new L02Module.HazardGroup { label = "H09 Piston Crusher ×6 per corridor (jaws ×3, slot ×1, ceiling ×2; green wave)", source = "CourseKit H09PistonCrusher (A6 R02 EXP-02 Compression Run), 2 parallel corridors", skill = "timing, slide, crouch" });
            m.perimeterRule = PerimeterRule.ResetOnly;
            m.catalogStatus = "NEW (TNC-A7, from A6 R02 EXP-02 Compression Run) - HCD review pending";
            m.difficultyNotes = "2 corridors 3.0 m (x ±4.5) · gates every 5 m · warning 1.0 / advance 0.36 / dwell 0.6 / retract 0.8 / idle 1.2 s (3.96 s) · green wave delays k × 0.769 s · slot bottom 1.15 m · FULL CLOSURE (jaws meet, ceilings flush to the floor = timing gates; hit ejects to the entry side) · Medium hits";
            var t = go.transform;
            Tiles(t, "Floor", -W * 0.5f, W * 0.5f, 0f, L, 0f, 2f, Pink, Purple);
            SideWall(t, -1f, 0f, R3RunOffset); SideWall(t, 1f, 0f, R3RunOffset); SideWall(t, -1f, runEnd, L); SideWall(t, 1f, runEnd, L);
            float runMid = (R3RunOffset + runEnd) * 0.5f, runLen = runEnd - R3RunOffset;
            float medianHalf = R3LaneX[1] - R3LaneOuter;           // 1.0
            float outer0 = R3LaneX[1] + R3LaneOuter;               // 8.0
            Box(t, "CorridorMedian", new Vector3(0f, R3LaneWallH * 0.5f, runMid), new Vector3(medianHalf * 2f, R3LaneWallH, runLen), Purple);
            foreach (float s in new[] { -1f, 1f })
                Box(t, "CorridorOuterFill", new Vector3(s * (outer0 + W * 0.5f) * 0.5f, R3LaneWallH * 0.5f, runMid), new Vector3(W * 0.5f - outer0, R3LaneWallH, runLen), Purple);
            Box(t, "CorridorTopCap", new Vector3(0f, R3LaneWallH + 0.05f, runMid), new Vector3(medianHalf * 2f + 0.05f, 0.1f, runLen), Yellow, false);
            var gates = new Dictionary<string, H09PistonCrusher>();
            foreach (float lx in R3LaneX)
            {
                string lane = lx < 0f ? "L" : "R";
                R3CorridorWalls(t, lx);
                // floor marks (paint): latest slide start for the slot, "be low" before the ceiling lane
                Box(t, "Mark: slide by here (paint)", new Vector3(lx, 0.008f, R3RunOffset + 15.4f), new Vector3(R3H09Lane, 0.01f, 0.2f), Yellow, false);
                Box(t, "Mark: be low by here (paint)", new Vector3(lx, 0.008f, R3RunOffset + 21.7f), new Vector3(R3H09Lane, 0.01f, 0.2f), Mat("EdgeWarn", new Color(1f, 0.82f, 0.18f)), false);
                foreach (var g in R3Gates)
                {
                    var go2 = Empty(t, $"R3M04-{lane}-H09-{g.id} ({(g.kind == 2 ? "Ceiling" : g.kind == 1 ? "Slot" : "Jaws")})", new Vector3(lx, 0f, R3RunOffset + g.z));
                    var p = go2.AddComponent<H09PistonCrusher>();
                    p.pieceId = $"R3M04-{lane}-H09-{g.id}";
                    p.variant = g.kind == 2 ? H09PistonCrusher.Variant.Ceiling : H09PistonCrusher.Variant.OpposingJaws;
                    p.warningSeconds = 1.0f; p.advanceSeconds = 0.36f; p.dwellSeconds = 0.6f; p.retractSeconds = 0.8f; p.idleSeconds = 1.2f;
                    p.initialDelaySeconds = g.delay;
                    p.idleJitterMaxSeconds = 0f;
                    p.autoCycle = true;
                    p.laneWidth = R3H09Lane; p.gateLength = R3H09GateLen;
                    p.windUp = R3H09WindUp; p.jawStroke = R3H09Stroke;
                    p.jawBottom = g.kind == 1 ? 1.15f : 0.05f;
                    p.jawTop = 2.65f; p.jawHousingTop = 3.2f; p.gantryUnderside = 3.6f;
                    // TNC-FINAL-001 (HCD D-A7-06 + A3): the stamps press flush to the floor (underside 0), the jaws meet, nothing halts halfway.
                    // The G4 slot keeps jawBottom 1.15 (its slide passage). Ceilings are timing gates (no crouch passage).
                    p.fullClosure = true;
                    p.ceilingDwellUnderside = 0f; p.ceilingStroke = 2.8f;
                    p.probeSkin = 0.05f;
                    p.haltRelease = H09PistonCrusher.HaltRelease.RetractEarly;
                    p.holdOpenWhileActorDown = false;   // fullClosure ignores it anyway
                    p.severity = H09PistonCrusher.Severity.Medium;
                    p.hitScope = H09PistonCrusher.HitScope.PerGate;
                    p.logLevel = H09PistonCrusher.LogLevel.Off;
                    p.BuildProxyGeometry();
                    gates[lane + g.id] = p;
                }
            }
            // route: entry → corridor choice → (HazardGate → after) × 6 → corridor end → hold → exit
            var n0 = Node(t, "R3M04-IN", L02NodeKind.Waypoint, new Vector3(0f, 0f, 0.9f), 1.4f);
            m.holdNode = Node(t, "R3M04-HOLD", L02NodeKind.Hold, new Vector3(0f, 0f, runEnd + 2.2f), 1.6f);
            float[] laneRisk = { 0.4f, 0.6f };
            for (int li = 0; li < R3LaneX.Length; li++)
            {
                float lx = R3LaneX[li];
                string lane = lx < 0f ? "L" : "R";
                // line up in the entry plaza first (a diagonal from the centre would clip the corridor wall corner at z 2)
                var app = Node(t, $"R3M04-{lane}-APPROACH", L02NodeKind.Waypoint, new Vector3(lx, 0f, 1.0f), 0.9f, laneRisk[li]);
                var lin = Node(t, $"R3M04-{lane}-IN", L02NodeKind.Waypoint, new Vector3(lx, 0f, R3RunOffset + 0.6f), 0.8f, laneRisk[li]);
                Link(n0, app); Link(app, lin);
                L02RouteNode prev = lin;
                foreach (var g in R3Gates)
                {
                    float gz = R3RunOffset + g.z;
                    var hg = Node(t, $"R3M04-{lane}-GATE-{g.id}", L02NodeKind.HazardGate, new Vector3(lx, 0f, gz - (g.kind == 2 ? 1.6f : 2.2f)), 0.7f, 0.5f);
                    hg.hazard = gates[lane + g.id];
                    var after = Node(t, $"R3M04-{lane}-AFTER-{g.id}", L02NodeKind.Waypoint, new Vector3(lx, 0f, gz + 2.0f), 0.8f);
                    Link(prev, hg); Link(hg, after);
                    prev = after;
                }
                var lout = Node(t, $"R3M04-{lane}-OUT", L02NodeKind.Waypoint, new Vector3(lx, 0f, runEnd + 0.8f), 1.0f);
                Link(prev, lout); Link(lout, m.holdNode);
            }
            var ex = Node(t, "R3M04-EXIT", L02NodeKind.Waypoint, new Vector3(0f, 0f, L - 0.7f), 1.5f);
            Link(m.holdNode, ex);
            m.entryNodes.Add(n0); m.exitNodes.Add(ex);
            m.exitGate = Gate(t, L, 0f, "", Magenta);
            SpawnGrid(m, t, 0.5f, 0f, 10, 2, 1.7f, 0.9f);
            Abyss(t, 0f, L, 0f);
            return go;
        }

        /// <summary>One corridor's static boxes (Exp02Layout.StaticBoxes, :313-:339): wall segments between the gate bays, the three
        /// alcoves (back + lintel), and the bay back walls behind every H09 body; module x = <paramref name="lx"/> + source x.</summary>
        static void R3CorridorWalls(Transform t, float lx)
        {
            // wall segments between bays (source WallSegments :298-:310), source z → module z + R3RunOffset
            var segs = new List<(float z0, float z1)>();
            float prev = 0f;
            foreach (var g in R3Gates)
            {
                float half = R3GateHalfZ(g.kind) + R3BayClear;
                segs.Add((prev, g.z - half));
                prev = g.z + half;
            }
            segs.Add((prev, R3RunEnd));
            foreach (int side in new[] { -1, 1 })
            {
                void SideBox(string name, float x0, float x1, float y0, float y1, float z0, float z1, Material mat)
                {
                    if (z1 - z0 < 0.01f) return;
                    float cx = lx + side * (x0 + x1) * 0.5f;
                    Box(t, name, new Vector3(cx, (y0 + y1) * 0.5f, R3RunOffset + (z0 + z1) * 0.5f), new Vector3(x1 - x0, y1 - y0, z1 - z0), mat);
                }
                foreach (var s in segs)
                {
                    bool cut = false;
                    foreach (var a in R3Alcoves)
                    {
                        if (a.side != side || a.z0 < s.z0 || a.z1 > s.z1) continue;
                        cut = true;
                        SideBox("CorridorWall", R3LaneHalf, R3LaneOuter, 0f, R3LaneWallH, s.z0, a.z0, Purple);
                        SideBox("Alcove Back", R3LaneHalf + R3AlcoveDepth, R3LaneOuter, 0f, R3LaneWallH, a.z0, a.z1, Purple);
                        SideBox("Alcove Lintel", R3LaneHalf, R3LaneHalf + R3AlcoveDepth, R3AlcoveLintel, R3LaneWallH, a.z0, a.z1, Yellow);
                        SideBox("CorridorWall", R3LaneHalf, R3LaneOuter, 0f, R3LaneWallH, a.z1, s.z1, Purple);
                    }
                    if (!cut) SideBox("CorridorWall", R3LaneHalf, R3LaneOuter, 0f, R3LaneWallH, s.z0, s.z1, Purple);
                }
                foreach (var g in R3Gates)
                {
                    float half = R3GateHalfZ(g.kind) + R3BayClear;
                    SideBox("Bay BackWall", R3GateHalfX(g.kind) + R3BayClear, R3LaneOuter, 0f, R3LaneWallH, g.z - half, g.z + half, DeepPurple);
                }
            }
        }

        // ===================================================================================== R3-M05 Treasure Finish

        /// <summary>
        /// <b>Treasure Finish (finish module):</b> a short plaza after the Compression Run with the FINISH arch, the final zone and the
        /// Finish node; no collapse. The BackWall at z = L is opened by <see cref="ApplyPen"/> (qualified pen behind the finish) and
        /// <see cref="A7FinishArena"/> adds the A7 Treasure Dig behind the pen (17 × 14 m, 6 layers, 10 chests). Not from an A6 R02
        /// source: the "Treasure Dig" of the HCD's order is the existing NPC-007 / A7 dig content.
        /// </summary>
        static GameObject BuildR3M05()
        {
            const float L = 14f, archZ = 6f, finishZ = 10.5f;
            var go = NewModule("R3-M05", "Treasure Finish", 1, L, out var m);
            m.collapses = false;
            m.primaryChallenge = "Sprint under the FINISH arch into the qualified pen, then dig for treasure.";
            m.perimeterRule = PerimeterRule.ResetOnly;
            m.catalogStatus = "NEW (TNC-A7, finish plaza for the Treasure Dig) - HCD review pending";
            m.difficultyNotes = "no hazards · FINISH arch z 6 · final zone z 10.5 r 2.2 · qualified pen + Treasure Dig behind z 14 (A7FinishArena)";
            var t = go.transform;
            Tiles(t, "Plaza", -W * 0.5f, W * 0.5f, 0f, L, 0f, 3f, Pink, Purple);
            SideWall(t, -1f, 0f, L); SideWall(t, 1f, 0f, L);
            Box(t, "BackWall", new Vector3(0f, 1.7f, L + 0.25f), new Vector3(W + 1f, 3.4f, 0.5f), Purple);
            for (int i = -3; i <= 3; i++) Box(t, "RunChevron", new Vector3(i * 2.4f, 0.012f, 3.0f), new Vector3(1.1f, 0.02f, 1.1f), Yellow, false, Quaternion.Euler(0f, 45f, 0f));
            Box(t, "FinishLine (paint)", new Vector3(0f, 0.01f, archZ), new Vector3(W, 0.01f, 0.5f), White, false);
            // FINISH arch (collider-free dressing; the R1 marquee style at ground level)
            var arch = Empty(t, "FINISH ARCH (R3)", new Vector3(0f, 0f, archZ)).transform;
            var red = Mat("A7_MarqueeRed", new Color(0.86f, 0.12f, 0.3f));
            var gold = Mat("A7_MarqueeGold", new Color(1f, 0.78f, 0.2f), 0.7f);
            foreach (float sx in new[] { -1f, 1f })
            {
                Box(arch, "Tower", new Vector3(sx * 9.6f, 4.5f, 0f), new Vector3(1.2f, 9f, 1.2f), gold, false);
                Box(arch, "TowerStripe", new Vector3(sx * 9.6f, 2.5f, 0f), new Vector3(1.3f, 0.6f, 1.3f), red, false);
                Box(arch, "Flag pole", new Vector3(sx * 9.6f, 10.5f, 0f), new Vector3(0.12f, 3f, 0.12f), White, false);
                Box(arch, "Flag", new Vector3(sx * 9.6f + 0.6f, 11.4f, 0f), new Vector3(1.2f, 0.8f, 0.05f), Yellow, false);
            }
            Box(arch, "Sign board", new Vector3(0f, 7.6f, 0f), new Vector3(14f, 3.2f, 0.8f), red, false);
            Box(arch, "Sign frame top", new Vector3(0f, 9.3f, 0f), new Vector3(14.6f, 0.3f, 1.0f), gold, false);
            Box(arch, "Sign frame bottom", new Vector3(0f, 5.9f, 0f), new Vector3(14.6f, 0.3f, 1.0f), gold, false);
            var marquee = arch.gameObject.AddComponent<TncFinishMarquee>();
            var bulbMat = UnlitMat("A7_Bulb", new Color(3.2f, 2.6f, 1.2f));
            for (int i = 0; i < 22; i++)
            {
                float u = i / 21f;
                var bTop = Cyl(arch, "Bulb", new Vector3(-6.6f + u * 13.2f, 8.95f, -0.45f), 0.18f, 0.1f, bulbMat, false, Quaternion.Euler(90f, 0f, 0f));
                var bBot = Cyl(arch, "Bulb", new Vector3(-6.6f + u * 13.2f, 6.25f, -0.45f), 0.18f, 0.1f, bulbMat, false, Quaternion.Euler(90f, 0f, 0f));
                marquee.bulbs.Add(bTop.GetComponent<Renderer>()); marquee.bulbs.Add(bBot.GetComponent<Renderer>());
            }
            foreach (var face in new[] { -0.46f, 0.46f })
            {
                var tx = Empty(arch, "Sign: FINISH", new Vector3(0f, 7.6f, face));
                if (face > 0f) tx.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
                var tm = tx.AddComponent<TextMesh>(); tm.text = "FINISH"; tm.fontSize = 120; tm.characterSize = 0.18f; tm.anchor = TextAnchor.MiddleCenter; tm.alignment = TextAlignment.Center; tm.color = new Color(1f, 0.95f, 0.7f); tm.fontStyle = FontStyle.Bold;
                var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); tm.font = font; tx.GetComponent<MeshRenderer>().sharedMaterial = font.material;
            }
            m.finalZone = Empty(t, "FinalZone", new Vector3(0f, 0f, finishZ)).transform;
            m.finalZoneRadius = 2.2f;
            Cyl(m.finalZone, "FinalZoneRing (paint)", new Vector3(0f, 0.02f, 0f), 2.2f, 0.02f, Mat("FinalZone", new Color(1f, 0.95f, 0.5f)), false);
            SpawnGrid(m, t, 0.9f, 0f);
            var n0 = Node(t, "R3M05-IN", L02NodeKind.Waypoint, new Vector3(0f, 0f, 1.5f), 1.4f);
            var mid = Node(t, "R3M05-ARCH", L02NodeKind.Waypoint, new Vector3(0f, 0f, archZ + 1.0f), 2.0f);
            m.holdNode = Node(t, "R3M05-FINISH", L02NodeKind.Finish, new Vector3(0f, 0f, finishZ), 1.2f);
            Link(n0, mid); Link(mid, m.holdNode);
            m.entryNodes.Add(n0);
            Abyss(t, 0f, L, 0f);
            return go;
        }

        // ===================================================================================== cash

        /// <summary>R3 cash (A7 slide 5 rule: reward the leader — spots on the race line near module entries — and risk — exposed
        /// spots). Values 2,500–15,000 (TEMP). Spots are never on a CoursePiece (ApplyCash skips crumble tiles and H09 bodies).</summary>
        static Dictionary<string, List<CashSpot>> R3CashSpots()
        {
            CashSpot S(string id, float x, float z, L02CashPickup.RiskTier tier, long value, string note) => new CashSpot { id = id, x = x, z = z, tier = tier, value = value, note = note };
            var safe = L02CashPickup.RiskTier.Safe; var mod = L02CashPickup.RiskTier.Moderate; var high = L02CashPickup.RiskTier.High;
            return new Dictionary<string, List<CashSpot>>
            {
                ["R3_M01_FracturedBridge.prefab"] = new List<CashSpot>
                {
                    S("R3-M01-C1", 0f, 2.6f, safe, 2500, "start pad on the race line: the leader takes it"),
                    S("R3-M01-C2", -7.6f, 36.6f, mod, 7500, "far corner of the turn pad: off the dog-leg line"),
                    S("R3-M01-C3", 0.6f, 37.3f, high, 12500, "on the lip of the turn pad between the two finale lanes"),
                    S("R3-M01-C4", 0f, 55.2f, safe, 2500, "exit pad: first one across"),
                },
                ["R3_M02_SweepingArm.prefab"] = new List<CashSpot>
                {
                    S("R3-M02-C1", 0.6f, 1.6f, safe, 2500, "entry, on the race line"),
                    S("R3-M02-C2", 2.2f, 7.0f, high, 15000, "inside the sweep beside the hub: slide under an arm to take it"),
                    new CashSpot { id = "R3-M02-C3", x = -4.5f, z = 9.0f, tier = mod, value = 7500, note = "on the left border wall (1 m): out of the arm's reach, in the homing turrets' view", maxFloorY = 1.0f },
                },
                ["R3_M03_CrossfireAtrium.prefab"] = new List<CashSpot>
                {
                    S("R3-M03-C1", 4.75f, 2.6f, safe, 2500, "behind the baffle's east end: the source staging point"),
                    S("R3-M03-C2", 1.0f, 8.0f, high, 15000, "cell C4 in the middle of the floor: both cannons reach it"),
                    S("R3-M03-C3", 3.0f, 12.0f, mod, 7500, "cell E5 near the exit: shadowed from the west cannon only"),
                },
                ["R3_M04_CompressionRun.prefab"] = new List<CashSpot>
                {
                    S("R3-M04-C1", 0f, 1.0f, safe, 2500, "entry plaza, on the race line"),
                    S("R3-M04-C2", R3LaneX[1] + R3LaneHalf + R3AlcoveDepth * 0.5f, R3RunOffset + 6.5f, mod, 7500, "right corridor, refuge alcove A1: step out of the wave to take it"),
                    S("R3-M04-C3", R3LaneX[0], R3RunOffset + 26.5f, high, 12500, "left corridor, the pocket between the two ceiling crushers"),
                },
                ["R3_M05_TreasureFinish.prefab"] = new List<CashSpot>
                {
                    S("R3-M05-C1", -6.5f, 3.5f, mod, 5000, "left of the finish run: a detour for the leader"),
                    S("R3-M05-C2", 6.5f, 3.5f, mod, 5000, "right of the finish run: a detour for the leader"),
                },
            };
        }
    }
}
