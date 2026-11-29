using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using DeathDebt.Experimental.CourseKit;
using UnityEditor;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants.Editor
{
    /// <summary>
    /// TNC-NPC-005 P04: the Stage 02 obstacle track ("THE OBSTACLE TRACK"), five new compositions built ONLY from existing pieces
    /// (CourseKit rotators / linear movers / box dispensers, production cannons, L02 collapse floors, dock gates, route nodes) with the
    /// same helpers, prefab folder, config type, level-asset generation and validation as Level 02 (it is the same partial builder class).
    /// Every module: stable id S2-Mxx, hazard groups for the catalog, route-node annotations, entry/exit, spawn points, difficulty notes,
    /// catalog status "NEW (NPC-005) - HCD review pending". Menu Death Debt ▸ TNC-NPC-005 ▸ Stage 02 ▸ …
    /// Rebuild REPLACES the scene root NPC005_Stage02 and regenerates its level asset's generated sections (like Level 02); prefabs
    /// that exist are kept (HCD edits survive) unless "Regenerate" is used on one.
    /// </summary>
    public static partial class Npc003Level02Builder
    {
        public const string S2ConfigPath = Root + "/NPC005_Stage02Config.asset";
        public const string S2LevelAssetPath = Root + "/NPC005_S2_ObstacleTrack.asset";
        public const string S2RootName = "NPC005_Stage02";

        public static readonly CourseSpec S2Spec = new CourseSpec
        {
            courseId = "S2", configPath = S2ConfigPath, levelAssetPath = S2LevelAssetPath, rootName = S2RootName, hostName = "NPC005 Course S2",
            levelIdSeed = "NPC005-S2", levelDisplayName = "Stage 2: The Obstacle Track", startPadFile = "S2_StartPad",
            generators = new (string, Func<GameObject>)[]
            {
                ("S2_StartPad", BuildS2StartPad),
                ("S2_M01_SteppingStones", BuildS2M01),
                ("S2_M02_SlideGateRun", BuildS2M02),
                ("S2_M03_TwinSweepers", BuildS2M03),
                ("S2_M04_ThreeBridges", BuildS2M04),
                ("S2_M05_FinalPlaza", BuildS2M05),
            },
            sequenceFiles = new[] { "S2_M01_SteppingStones", "S2_M02_SlideGateRun", "S2_M03_TwinSweepers", "S2_M04_ThreeBridges", "S2_M05_FinalPlaza" },
            sequenceSeconds = new[] { 24f, 24f, 24f, 24f, 24f },
            origin = new Vector3(340f, 0f, 0f),
            expectedHazardDistribution = "2/3/2/3/3",
            sweeperFiles = new[] { "S2_M02_SlideGateRun", "S2_M03_TwinSweepers", "S2_M05_FinalPlaza" },
            dispenserFiles = new[] { "S2_M04_ThreeBridges" },
            postProcess = S2PostProcess,
        };

        [MenuItem("Death Debt/TNC-NPC-005/Stage 02 ▸ Rebuild Stage 02 In Scene")]
        static void RebuildS2Menu() => Debug.Log(RebuildCourse(S2Spec, true));
        [MenuItem("Death Debt/TNC-NPC-005/Stage 02 ▸ Validate Stage 02")]
        static void ValidateS2Menu() => Debug.Log(Validate(S2Spec));
        [MenuItem("Death Debt/TNC-NPC-005/Stage 02 ▸ Regenerate ALL Stage 02 Module Prefabs (overwrite)…")]
        static void RegenerateS2Menu()
        {
            if (!EditorUtility.DisplayDialog("Regenerate Stage 02 prefabs", "This OVERWRITES all Stage 02 module prefabs with the generated defaults. Prefab edits are lost.", "Overwrite", "Cancel")) return;
            Debug.Log(CreateMissingPrefabs(S2Spec, true));
        }
        [MenuItem("Death Debt/TNC-NPC-005/Level 02 ▸ Regenerate L02-M02 Sweeper Hub Prefab (overwrite)…")]
        static void RegenerateM02Menu()
        {
            if (!EditorUtility.DisplayDialog("Regenerate L02-M02", "This OVERWRITES the Sweeper Hub prefab with the NPC-005 circular arena. Prefab edits are lost.", "Overwrite", "Cancel")) return;
            Debug.Log(RegenerateModule(L02Spec, "L02_M02_SweeperHub"));
        }

        /// <summary>S2-M04: the tumble assist covers the hump bridge (uphill climb toward +Z, cubes roll back along −Z).</summary>
        static string S2PostProcess()
        {
            string path = $"{ModulesDir}/S2_M04_ThreeBridges.prefab";
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null) return "";
            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var a = root.GetComponent<L02RampTumbleAssist>();
                if (a == null) return "";
                a.localDownhill = Vector3.back; a.rampStartZ = 4f; a.rampEndZ = 18.5f;
                PrefabUtility.SaveAsPrefabAsset(root, path);
                return $"  S2-M04 tumble assist range z {a.rampStartZ}–{a.rampEndZ}\n";
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        static void Mark(L02Module m, string notes)
        {
            m.catalogStatus = "NEW (NPC-005) - HCD review pending";
            m.difficultyNotes = notes;
        }

        static void InvisiblePanel(Transform t, string name, Vector3 c, Vector3 size)
        {
            var p = Box(t, name, c, size, Purple);
            UnityEngine.Object.DestroyImmediate(p.GetComponent<MeshRenderer>()); UnityEngine.Object.DestroyImmediate(p.GetComponent<MeshFilter>());
        }

        static GameObject DiscFloor(Transform t, string name, Vector3 centre, float radius)
        {
            var disc = Cyl(t, name, new Vector3(centre.x, -0.25f, centre.z), radius, 0.5f, Orange);
            var cap = disc.GetComponent<CapsuleCollider>(); if (cap != null) UnityEngine.Object.DestroyImmediate(cap);
            disc.AddComponent<MeshCollider>().sharedMesh = disc.GetComponent<MeshFilter>().sharedMesh;
            disc.AddComponent<L02CollapseFloor>();
            Cyl(t, name + " EdgeBand (paint)", new Vector3(centre.x, 0.008f, centre.z), radius, 0.01f, Mat("EdgeWarn", new Color(1f, 0.82f, 0.18f)), false);
            Cyl(t, name + " Inner (paint)", new Vector3(centre.x, 0.012f, centre.z), radius - 0.4f, 0.01f, Mat("Disc", new Color(1f, 0.66f, 0.3f)), false);
            return disc;
        }

        static void Funnel(Transform t, float door)
        {
            var land = Box(t, "EntryLanding", new Vector3(0f, -0.25f, 0.2f), new Vector3(W, 0.5f, 0.4f), Yellow); land.AddComponent<L02CollapseFloor>();
            foreach (float sx in new[] { -1f, 1f })
            {
                float x0 = door, x1 = W * 0.5f;
                Box(t, "FunnelWall", new Vector3(sx * (x0 + x1) * 0.5f, 1.7f, 0.35f), new Vector3(x1 - x0, 3.4f, 0.2f), Purple);
                InvisiblePanel(t, "FunnelPanel (invisible)", new Vector3(sx * (x0 + x1) * 0.5f, 4.7f, 0.35f), new Vector3(x1 - x0, 2.6f, 0.2f));
                Box(t, "FunnelStripe", new Vector3(sx * (x0 + x1) * 0.5f, 3.45f, 0.35f), new Vector3(x1 - x0, 0.1f, 0.24f), Hazard, false);
            }
        }

        static void RingSpawns(L02Module m, Transform t, Vector3 centre, float r0, float r1, int n = 20)
        {
            var sg = Empty(t, "SpawnRing", Vector3.zero).transform;
            for (int i = 0; i < n; i++)
            {
                float a = (i + 0.5f) * Mathf.PI * 2f / n, rr = i % 2 == 0 ? r0 : r1;
                m.spawnPoints.Add(Empty(sg, $"Spawn_{i}", new Vector3(centre.x + Mathf.Sin(a) * rr, 0.05f, centre.z + Mathf.Cos(a) * rr)).transform);
            }
        }

        // ===================================================================================== start pad

        static GameObject BuildS2StartPad()
        {
            var go = NewModule("S2-START", "Start Pad", 0, 9f, out var m);
            m.isStartPad = true;
            m.primaryChallenge = "Line-up and first gate (no hazards). Staging only: not a challenge module.";
            var t = go.transform;
            Tiles(t, "Floor", -W * 0.5f, W * 0.5f, 0f, 9f, 0f, 3f, Blue, DeepPurple);
            SideWall(t, -1f, 0f, 9f); SideWall(t, 1f, 0f, 9f);
            Box(t, "BackWall", new Vector3(0f, 1.7f, -0.25f), new Vector3(W + 1f, 3.4f, 0.5f), Purple);
            Text(t, "STAGE 2 · THE OBSTACLE TRACK", new Vector3(0f, 9.6f, 9f), 0.24f, new Color(1f, 0.9f, 0.3f));
            m.exitGate = Gate(t, 9f, 0f, "GET READY!", Magenta);
            SpawnGrid(m, t, 2.0f, 0f, 5, 4, 3f, 1.5f);
            m.holdNode = Node(t, "S2-START-HOLD", L02NodeKind.Hold, new Vector3(0f, 0f, 5.5f), 3f);
            var exit = Node(t, "S2-START-EXIT", L02NodeKind.Waypoint, new Vector3(0f, 0f, 8.3f), 1.5f);
            Link(m.holdNode, exit);
            m.entryNodes.Add(m.holdNode);
            m.exitNodes.Add(exit);
            Abyss(t, 0f, 9f, 0f);
            return go;
        }

        // ===================================================================================== S2-M01 Stepping Stones

        /// <summary>Precision jumping + route choice: three lanes of stones over the pit (many small gaps / medium / few long sprint
        /// gaps), Linear (Cube) crossfire over the easy lane. Falls: DamageAndReset to the near ledge (HCD 06-08: damage + recovery).</summary>
        static GameObject BuildS2M01()
        {
            float L = 24f, near = 4f, far = 19f;
            var go = NewModule("S2-M01", "Stepping Stones", 1, L, out var m);
            m.primaryChallenge = "Precision jumping and route selection: hop the stones over the pit - the left lane has many short hops under Linear crossfire, the centre medium hops, the right lane only two long sprint jumps.";
            m.hazardGroups.Add(new L02Module.HazardGroup { label = "Stepping stones over a pit (3 lanes: big stones / small stones on run hops, or two 3.9 m sprint jumps)", source = "L02 collapse floors + pit (perimeter DamageAndReset)", skill = "precision jumping, sprinting, route selection" });
            m.hazardGroups.Add(new L02Module.HazardGroup { label = "Linear crossfire over the stones (2 Cube cannons)", source = "Production cannons: CannonCubeHazard", skill = "timing" });
            m.perimeterRule = PerimeterRule.DamageAndReset; m.perimeterDamage = 10; // a missed hop costs time + a little health (HCD 06-08), TEMP
            Mark(m, "L 4.0 m stones / C 2.6 m stones on 4.9 m run hops / R 3.9 m sprint gaps · cannons every 4 s (config cannonIntervalScale) · fall 10 HP + reset");
            var t = go.transform;
            Tiles(t, "NearLedge", -W * 0.5f, W * 0.5f, 0f, near, 0f, 2f, Pink, Purple);
            Tiles(t, "FarLedge", -W * 0.5f, W * 0.5f, far, L, 0f, 2.5f, Pink, Purple);
            SideWall(t, -1f, 0f, near); SideWall(t, -1f, far, L); SideWall(t, 1f, 0f, near); SideWall(t, 1f, far, L);
            foreach (float side in new[] { -1f, 1f }) InvisiblePanel(t, "PitPanel (invisible)", new Vector3(side * (W * 0.5f + 0.25f), 1.0f, (near + far) * 0.5f), new Vector3(0.3f, 7f, far - near));
            // Sized for the shared V2 jump (gravity −20, 1.4 m → 0.75 s airtime): a run-speed hop carries ≈ 4.9 m, a sprint jump ≈ 6.7 m.
            // Take-off nodes sit at stone centres (NPCs take off ~0.9 m before them), so a hop lands ≈ 0.9 m before the next centre.
            // L: big stones, run hops, under Linear crossfire · C: small stones, run hops (precision) · R: two sprint jumps over 3.9 m gaps.
            var lanes = new (string id, float x, float[] nodes, float len, float wid, bool hop, float risk)[]
            {
                ("L", -5.5f, new[] { 3.0f, 7.9f, 12.8f, 17.7f }, 4.0f, 4.0f, true, 0.3f),
                ("C", 0f, new[] { 3.0f, 7.9f, 12.8f, 17.7f }, 2.6f, 3.0f, true, 0.5f),
                ("R", 5.5f, new[] { 2.6f, 9.3f, 16.0f }, 2.8f, 3.0f, false, 0.75f),
            };
            var n0 = Node(t, "S2M01-IN", L02NodeKind.Waypoint, new Vector3(0f, 0f, 1.2f), 1.4f);
            m.holdNode = Node(t, "S2M01-HOLD", L02NodeKind.Hold, new Vector3(0f, 0f, 22.3f), 1.4f); // spread ≤ 1.8 m: stays clear of the 19 m edge
            foreach (var ln in lanes)
            {
                L02RouteNode prev = null;
                for (int i = 0; i < ln.nodes.Length; i++)
                {
                    float z = ln.nodes[i];
                    if (i > 0)
                    {
                        var st = Box(t, $"Stone {ln.id}", new Vector3(ln.x, -0.25f, z), new Vector3(ln.wid, 0.5f, ln.len), ln.id == "R" ? Red : ln.id == "C" ? Yellow : Blue);
                        st.AddComponent<L02CollapseFloor>();
                        Box(t, "StoneRim (paint)", new Vector3(ln.x, 0.006f, z - ln.len * 0.5f + 0.09f), new Vector3(ln.wid + 0.02f, 0.01f, 0.18f), Hazard, false);
                        Box(t, "StonePillar", new Vector3(ln.x, -6f, z), new Vector3(0.8f, 11f, 0.8f), DeepPurple, false);
                    }
                    var j = Node(t, $"S2M01-{ln.id}-{i}", L02NodeKind.JumpGap, new Vector3(ln.x, 0f, z), 0.7f, ln.risk);
                    j.hop = ln.hop;
                    if (prev == null) Link(n0, j); else Link(prev, j);
                    prev = j;
                }
                var land = Node(t, $"S2M01-{ln.id}-LAND", L02NodeKind.Waypoint, new Vector3(ln.x, 0f, far + 2.6f), 1.4f);
                Link(prev, land); Link(land, m.holdNode);
            }
            Tower(t, "S2M01-L", -1f, 10.5f, 0f, CubeHazard, m.hazardGroups[1].label, 1.0f, 4.0f, 2);
            Tower(t, "S2M01-R", 1f, 14.5f, 0f, CubeHazard, m.hazardGroups[1].label, 3.0f, 4.0f, 2);
            Text(t, "S2·01 · STEPPING STONES", new Vector3(0f, 7.2f, 0.2f), 0.2f, Color.white);
            m.exitGate = Gate(t, L, 0f, "", Magenta);
            SpawnGrid(m, t, 0.9f, 0f, 10, 2, 1.7f, 1.2f);
            var ex = Node(t, "S2M01-EXIT", L02NodeKind.Waypoint, new Vector3(0f, 0f, L - 0.7f), 1.5f);
            Link(m.holdNode, ex);
            m.entryNodes.Add(n0); m.exitNodes.Add(ex);
            Abyss(t, 0f, L, 0f);
            return go;
        }

        // ===================================================================================== S2-M02 Slide Gate Run

        /// <summary>Movement chaining: hurdle (jump) → limbo bar (crouch / slide) → two slide-only spinners ([HIGH] arms) → hurdle,
        /// under a Half-Moon cannon. Nothing here can be passed standing up; everything can be passed with jump / crouch / slide.</summary>
        static GameObject BuildS2M02()
        {
            float L = 26f;
            var go = NewModule("S2-M02", "Slide Gate Run", 2, L, out var m);
            m.primaryChallenge = "Movement chaining: jump the hurdle, crouch or slide under the limbo bar, slide or crouch under two spinning high bars, jump the last hurdle - while a Half-Moon cannon punishes anyone who stops.";
            m.hazardGroups.Add(new L02Module.HazardGroup { label = "Hurdles + limbo bar (jump 0.55 m, crouch/slide under 1.30 m)", source = "Static obstacles (L02 builder boxes)", skill = "jumping, crouching, sliding" });
            m.hazardGroups.Add(new L02Module.HazardGroup { label = "Slide-only spinners (2 × high arms, counter-rotating)", source = "CourseKit GP_Rotator [HIGH] + CourseImpactSource (Medium)", skill = "slide timing, sprinting" });
            m.hazardGroups.Add(new L02Module.HazardGroup { label = "Half-Moon cannon (1)", source = "Production cannons: CannonHalfMoonHazard", skill = "spatial awareness" });
            Mark(m, "hurdle 0.55 m · limbo bottom 1.30 m · spinners reach 4.3 m at 70°/s (sweeperSpeedScale)");
            var t = go.transform;
            Tiles(t, "Floor", -W * 0.5f, W * 0.5f, 0f, L, 0f, 3f, Blue, Purple);
            SideWall(t, -1f, 0f, 10.7f); SideWall(t, -1f, 13.3f, L); SideWall(t, 1f, 0f, L);
            void Hurdle(float z)
            {
                Box(t, "Hurdle", new Vector3(0f, 0.275f, z), new Vector3(W, 0.55f, 0.3f), Hazard);
                Box(t, "HurdleTop", new Vector3(0f, 0.56f, z), new Vector3(W, 0.04f, 0.34f), Yellow, false);
            }
            Hurdle(4.5f);
            // Limbo bar: solid 1.30–1.60 m, a wall above it up to 4.5 m and an invisible panel to 7 m (no jumping over).
            float lz = 9f;
            Box(t, "LimboBar", new Vector3(0f, 1.45f, lz), new Vector3(W, 0.3f, 0.3f), Red);
            Box(t, "LimboWall", new Vector3(0f, 3.05f, lz), new Vector3(W, 2.9f, 0.3f), Purple);
            InvisiblePanel(t, "LimboPanel (invisible)", new Vector3(0f, 5.75f, lz), new Vector3(W, 2.5f, 0.3f));
            for (int i = -4; i <= 4; i++) Box(t, "LimboChevron", new Vector3(i * 2f, 1.45f, lz - 0.17f), new Vector3(0.9f, 0.18f, 0.04f), Yellow, false);
            Text(t, "CROUCH / SLIDE", new Vector3(0f, 2.3f, lz - 0.2f), 0.12f, new Color(1f, 0.9f, 0.3f));
            // Two counter-rotating slide-only spinners (the [HIGH] tag makes both arms high in Apply Hazard Geometry).
            var spL = Sweeper(t, "S2M02-L [HIGH]", new Vector3(-4.45f, 0f, 16.5f), 4.3f, 2, 70f, 0f);
            var spR = Sweeper(t, "S2M02-R [HIGH]", new Vector3(4.45f, 0f, 16.5f), 4.3f, 2, 70f, 90f);
            spR.clockwise = false;
            Hurdle(22.3f);
            Tower(t, "S2M02-L", -1f, 12f, 0f, HalfMoonHazard, m.hazardGroups[2].label, 2.0f, 4.6f, 2);
            Text(t, "S2·02 · SLIDE GATE RUN", new Vector3(0f, 7.2f, 0.2f), 0.2f, Color.white);
            m.exitGate = Gate(t, L, 0f, "", Magenta);
            SpawnGrid(m, t, 0.8f, 0f);
            var n0 = Node(t, "S2M02-IN", L02NodeKind.Waypoint, new Vector3(0f, 0f, 1.4f), 1.4f);
            m.holdNode = Node(t, "S2M02-HOLD", L02NodeKind.Hold, new Vector3(0f, 0f, 24.3f), 1.8f);
            foreach (var (id, x, sp) in new[] { ("L", -2.4f, spL), ("R", 2.4f, spR) })
            {
                var h1 = Node(t, $"S2M02-{id}-HURDLE1", L02NodeKind.JumpGap, new Vector3(x, 0f, 3.6f), 0.7f, 0.4f);
                var a1 = Node(t, $"S2M02-{id}-AFTER1", L02NodeKind.Waypoint, new Vector3(x, 0f, 6.3f), 1.0f);
                var cb = Node(t, $"S2M02-{id}-LIMBO", L02NodeKind.Crouch, new Vector3(x, 0f, lz), 0.8f, 0.5f);
                var a2 = Node(t, $"S2M02-{id}-AFTER-LIMBO", L02NodeKind.Waypoint, new Vector3(x, 0f, 11.0f), 1.0f);
                var cx = Node(t, $"S2M02-{id}-SPIN", L02NodeKind.SweeperCross, new Vector3(x, 0f, 11.9f), 0.9f, 0.6f);
                cx.rotator = sp; cx.sweeperReach = 4.3f;
                var a3 = Node(t, $"S2M02-{id}-AFTER-SPIN", L02NodeKind.Waypoint, new Vector3(x, 0f, 21.0f), 1.0f);
                var h2 = Node(t, $"S2M02-{id}-HURDLE2", L02NodeKind.JumpGap, new Vector3(x, 0f, 21.4f), 0.7f, 0.4f);
                Link(n0, h1); Link(h1, a1); Link(a1, cb); Link(cb, a2); Link(a2, cx); Link(cx, a3); Link(a3, h2); Link(h2, m.holdNode);
            }
            var ex = Node(t, "S2M02-EXIT", L02NodeKind.Waypoint, new Vector3(0f, 0f, L - 0.7f), 1.5f);
            Link(m.holdNode, ex);
            m.entryNodes.Add(n0); m.exitNodes.Add(ex);
            Abyss(t, 0f, L, 0f);
            return go;
        }

        // ===================================================================================== S2-M03 Twin Sweepers

        /// <summary>Two overlapping sweeper discs (counter-rotating, 90° out of phase so their arms never meet at the waist): enter
        /// disc A through the funnel, pick a side round each hub, cross the waist, hold on disc B. No unswept floor anywhere.</summary>
        static GameObject BuildS2M03()
        {
            const float reach = 5.6f, R = 5.5f, door = 2.0f;
            float czA = 0.1f + R, czB = czA + 9.6f; // waist ≈ 5.4 m wide (J8: a 2.9 m waist threw evasive jumpers off); arms still never meet (±31° overlap window vs 90° phase)
            float gateZ = czB + reach + 0.1f + 0.2f, L = gateZ + 0.2f + 2.3f;
            var go = NewModule("S2-M03", "Twin Sweepers", 3, L, out var m);
            m.primaryChallenge = "Jump timing and route choice on two linked sweeper discs: both sweepers have low arms only (jump them); they turn against each other, so the safe moment to cross the waist keeps moving. No corner is out of reach.";
            m.hazardGroups.Add(new L02Module.HazardGroup { label = "Twin counter-rotating jump-only sweepers on linked discs (5.6 m reach)", source = "CourseKit GP_Rotator ×2 + CourseImpactSource (Medium)", skill = "timing, route choice" });
            m.hazardGroups.Add(new L02Module.HazardGroup { label = "Cone homing cannon (1)", source = "Production cannons: CannonConeHazard", skill = "awareness under pressure" });
            m.perimeterRule = PerimeterRule.DamageAndReset; m.perimeterDamage = 10; // J6/J7: arm pushes off small discs are frequent (TEMP)
            Mark(m, "two discs R 5.5 m 9.6 m apart, reach 5.6 m, 50°/s counter-rotating, 90° phase · edge DamageAndReset 10 HP");
            var t = go.transform;
            Funnel(t, door);
            DiscFloor(t, "S2M03 Disc A Floor", new Vector3(0f, 0f, czA), R);
            DiscFloor(t, "S2M03 Disc B Floor", new Vector3(0f, 0f, czB), R);
            SideWall(t, -1f, 0f, L); SideWall(t, 1f, 0f, L);
            var swA = Sweeper(t, "S2M03-A [LOW]", new Vector3(0f, 0f, czA), reach, 2, 50f, 0f); // J9: jump-only twins (S2-M02 = slide-only, S2-M05 = mixed)
            var swB = Sweeper(t, "S2M03-B [LOW]", new Vector3(0f, 0f, czB), reach, 2, 50f, 90f);
            swB.clockwise = false;
            Tower(t, "S2M03-C", 1f, czB, 0f, ConeHazard, m.hazardGroups[1].label, 2.5f, 6.5f, 1);
            Text(t, "S2·03 · TWIN SWEEPERS", new Vector3(0f, 7.2f, 0.2f), 0.2f, Color.white);
            m.exitGate = NarrowGate(t, gateZ, door, Magenta);
            var bridge = Box(t, "ExitBridge", new Vector3(0f, -0.25f, (czB + R - 0.3f + L) * 0.5f), new Vector3(door * 2f, 0.5f, L - (czB + R - 0.3f)), Yellow);
            bridge.AddComponent<L02CollapseFloor>();
            RingSpawns(m, t, new Vector3(0f, 0f, czA), 2.6f, 4.0f);
            var n0 = Node(t, "S2M03-IN", L02NodeKind.Waypoint, new Vector3(0f, 0f, 0.9f), 1.0f);
            var aL = Node(t, "S2M03-A-CROSS-L", L02NodeKind.SweeperCross, new Vector3(-1.8f, 0f, 1.9f), 0.9f, 0.4f);
            var aR = Node(t, "S2M03-A-CROSS-R", L02NodeKind.SweeperCross, new Vector3(1.8f, 0f, 1.9f), 0.9f, 0.6f);
            aL.rotator = aR.rotator = swA; aL.sweeperReach = aR.sweeperReach = reach;
            var sL = Node(t, "S2M03-A-SIDE-L", L02NodeKind.Waypoint, new Vector3(-3.6f, 0f, czA), 1.0f);
            var sR = Node(t, "S2M03-A-SIDE-R", L02NodeKind.Waypoint, new Vector3(3.6f, 0f, czA), 1.0f);
            var waist = Node(t, "S2M03-WAIST", L02NodeKind.SweeperCross, new Vector3(0f, 0f, (czA + czB) * 0.5f - 1.2f), 0.9f, 0.5f);
            waist.rotator = swB; waist.sweeperReach = reach;
            var bL = Node(t, "S2M03-B-SIDE-L", L02NodeKind.Waypoint, new Vector3(-3.6f, 0f, czB), 1.0f);
            var bR = Node(t, "S2M03-B-SIDE-R", L02NodeKind.Waypoint, new Vector3(3.6f, 0f, czB), 1.0f);
            m.holdNode = Node(t, "S2M03-HOLD", L02NodeKind.Hold, new Vector3(0f, 0f, czB + 3.0f), 1.4f);
            var ex = Node(t, "S2M03-EXIT", L02NodeKind.Waypoint, new Vector3(0f, 0f, L - 0.7f), 1.2f);
            Link(n0, aL, aR); Link(aL, sL); Link(aR, sR); Link(sL, waist); Link(sR, waist); Link(waist, bL, bR); Link(bL, m.holdNode); Link(bR, m.holdNode); Link(m.holdNode, ex);
            m.entryNodes.Add(n0); m.exitNodes.Add(ex);
            Abyss(t, 0f, L, 0f);
            return go;
        }

        // ===================================================================================== S2-M04 Three Bridges

        /// <summary>Route selection with three genuinely different risks over one pit: a narrow beam (precision, slow), a hump bridge
        /// raked by tumble cubes from the crest (fast footing, knock-off risk), a ferry platform (patience: wait, board, ride).</summary>
        static GameObject BuildS2M04()
        {
            float L = 27f, near = 4f, far = 22f, crestY = 1.5f, crest0 = 15f, crest1 = 18.5f;
            var go = NewModule("S2-M04", "Three Bridges", 3, L, out var m);
            m.primaryChallenge = "Route selection: the narrow beam (careful, exposed), the hump bridge (wide but tumble cubes roll down it from the crest dispensers), or the ferry (wait for the platform, ride it across).";
            m.hazardGroups.Add(new L02Module.HazardGroup { label = "Narrow beam (0.7 m) over the pit", source = "L02 collapse floor + Narrow route node", skill = "precision, patience" });
            m.hazardGroups.Add(new L02Module.HazardGroup { label = "Hump bridge raked by tumble cubes (2 crest dispensers)", source = "CourseKit GP_BoxDispenser + GP_TumbleCube_3m + L02 tumble assist", skill = "route selection, recovery" });
            m.hazardGroups.Add(new L02Module.HazardGroup { label = "Ferry platform across the pit (dock gate)", source = "CourseKit GP_MoverLinear + L02 dock gate", skill = "timing, patience" });
            m.perimeterRule = PerimeterRule.DamageAndReset; m.perimeterDamage = 15;
            Mark(m, "beam 0.7 m · hump crest 1.5 m, cubes every 5.5 s (dispenserIntervalScale) · ferry 18 m, period 10 s (platformPeriodScale) · fall 15 HP + reset");
            var t = go.transform;
            Tiles(t, "NearLedge", -W * 0.5f, W * 0.5f, 0f, near, 0f, 2f, Pink, Purple);
            Tiles(t, "FarLedge", -W * 0.5f, W * 0.5f, far, L, 0f, 2.5f, Pink, Purple);
            SideWall(t, -1f, 0f, near); SideWall(t, -1f, far, L); SideWall(t, 1f, 0f, near); SideWall(t, 1f, far, L);
            foreach (float side in new[] { -1f, 1f }) InvisiblePanel(t, "PitPanel (invisible)", new Vector3(side * (W * 0.5f + 0.25f), 1.0f, (near + far) * 0.5f), new Vector3(0.3f, 7f, far - near));
            // Left: narrow beam
            var beam = Box(t, "Beam (narrow route)", new Vector3(-6f, -0.2f, (near + far) * 0.5f), new Vector3(0.7f, 0.4f, far - near), Yellow);
            beam.AddComponent<L02CollapseFloor>();
            for (float z = near + 1f; z < far; z += 2f) Box(t, "BeamStripe", new Vector3(-6f, 0.005f, z), new Vector3(0.72f, 0.01f, 0.25f), Hazard, false);
            // Centre: hump bridge (up z near→crest0, crest, down crest1→far), 4.5 m wide, low curbs only (cubes can push you off)
            float bw = 4.5f;
            void Ramp(string name, float z0, float z1, float y0, float y1)
            {
                float len = z1 - z0, rise = y1 - y0, ang = Mathf.Atan2(rise, len);
                var normal = new Vector3(0f, Mathf.Cos(ang), -Mathf.Sin(ang));
                var r = Box(t, name, new Vector3(0f, (y0 + y1) * 0.5f, (z0 + z1) * 0.5f) - normal * 0.25f, new Vector3(bw, 0.5f, Mathf.Sqrt(len * len + rise * rise)), Pink, true, Quaternion.Euler(-ang * Mathf.Rad2Deg, 0f, 0f));
                r.AddComponent<L02CollapseFloor>();
            }
            Ramp("HumpUp", near, crest0, 0f, crestY);
            var crest = Box(t, "HumpCrest", new Vector3(0f, crestY - 0.25f, (crest0 + crest1) * 0.5f), new Vector3(bw, 0.5f, crest1 - crest0), Magenta); crest.AddComponent<L02CollapseFloor>();
            Ramp("HumpDown", crest1, far, crestY, 0f);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Kit + "GP_BoxDispenser.prefab");
            var cube = AssetDatabase.LoadAssetAtPath<GameObject>(Kit + "GP_TumbleCube_3m.prefab");
            var keep = Empty(t, "CubeKeepInside (trigger)", new Vector3(0f, 3f, L * 0.5f));
            var kb = keep.AddComponent<BoxCollider>(); kb.isTrigger = true; kb.size = new Vector3(W, 9f, L);
            var spawners = new List<CourseTumblerSpawner>();
            for (int i = 0; i < 2; i++)
            {
                var d = (GameObject)PrefabUtility.InstantiatePrefab(prefab, t);
                d.name = $"S2M04 Dispenser {i + 1} (GP_BoxDispenser)";
                d.transform.localPosition = new Vector3(i == 0 ? -1.1f : 1.1f, crestY + 3.4f, crest1 - 0.6f); // overhead gantry: walk under it
                d.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
                d.transform.localScale = new Vector3(0.7f, 1f, 1f);
                var sp = d.GetComponent<CourseTumblerSpawner>();
                sp.pieceId = $"S2M04-DISP-{i + 1}";
                if (sp.cubePrefab == null && cube != null) sp.cubePrefab = cube.GetComponent<CourseTumbleCube>();
                sp.firstSpawnDelay = 1.5f + i * 2.7f; sp.interval = 5.5f; sp.warningSeconds = 1.5f; sp.maxAlive = 2; sp.poolSize = 3;
                sp.keepInside = kb; sp.seedOffset = 23 * (i + 1); sp.maxCubeSpeed = 8f;
                spawners.Add(sp);
            }
            spawners[0].partner = spawners[1]; spawners[1].partner = spawners[0];
            foreach (float gx in new[] { -2.45f, 2.45f }) Box(t, "GantryLeg", new Vector3(gx, crestY + 1.7f, crest1 - 0.6f), new Vector3(0.25f, 3.4f, 0.25f), DeepPurple, false);
            // Right: ferry. The deck (3.5 m long) docks at the near ledge edge (z 4) and the far ledge edge (z 22).
            float amp = (far - near - 3.5f) * 0.5f, home = (near + far) * 0.5f;
            var ferry = Platform(t, "S2M04-FERRY", new Vector3(6f, 0f, home), amp, 10f, 0f, out var deck);
            var g = Empty(t, "DockGate NEAR", new Vector3(6f, 0f, near - 0.15f));
            var dock = g.AddComponent<L02DockGate>();
            dock.mover = ferry; dock.deckHalfLength = 1.75f; dock.side = 1f; dock.dockTolerance = 0.45f;
            var bar = Box(g.transform, "Barrier", new Vector3(0f, 0.6f, 0f), new Vector3(4.5f, 1.2f, 0.3f), Magenta);
            Box(bar.transform, "Stripe", new Vector3(0f, 0.52f, 0f), new Vector3(1.01f, 0.08f, 1.05f), Yellow, false);
            dock.barrier = bar.transform;
            // Lips along the near-ledge pit edge, open only at the beam, the hump and (gated) the ferry.
            void Lip(float x0, float x1, float z) { if (x1 - x0 > 0.05f) { var lip = Box(t, "EdgeWall", new Vector3((x0 + x1) * 0.5f, 0.6f, z), new Vector3(x1 - x0, 1.2f, 0.3f), Hazard); lip.AddComponent<L02CollapseFloor>(); } }
            Lip(-W * 0.5f, -6.4f, near - 0.15f); Lip(-5.6f, -bw * 0.5f, near - 0.15f); Lip(bw * 0.5f, 3.75f, near - 0.15f); Lip(8.25f, W * 0.5f, near - 0.15f);
            Tower(t, "S2M04-L", -1f, 12f, 0f, HalfMoonHazard, "Narrow beam (0.7 m) over the pit", 2.0f, 5.0f, 1);
            m.hazardGroups[0].label = "Narrow beam (0.7 m) over the pit"; // the beam's Half-Moon pressure belongs to the beam route
            Text(t, "S2·04 · THREE BRIDGES", new Vector3(0f, 7.2f, 0.2f), 0.2f, Color.white);
            m.exitGate = Gate(t, L, 0f, "", Magenta);
            SpawnGrid(m, t, 0.9f, 0f, 10, 2, 1.7f, 1.2f);
            var n0 = Node(t, "S2M04-IN", L02NodeKind.Waypoint, new Vector3(0f, 0f, 1.4f), 1.4f);
            m.holdNode = Node(t, "S2M04-HOLD", L02NodeKind.Hold, new Vector3(0f, 0f, 24.7f), 1.4f); // clear of the 22 m edge
            // beam
            var b0 = Node(t, "S2M04-BEAM-START", L02NodeKind.Narrow, new Vector3(-6f, 0f, near - 0.3f), 0.5f, 0.7f);
            var b1 = Node(t, "S2M04-BEAM-MID", L02NodeKind.Narrow, new Vector3(-6f, 0f, (near + far) * 0.5f), 0.45f, 0.7f);
            var b2 = Node(t, "S2M04-BEAM-END", L02NodeKind.Narrow, new Vector3(-6f, 0f, far + 0.4f), 0.5f, 0.7f);
            // hump (cubes): straight up the middle
            var h0 = Node(t, "S2M04-HUMP-START", L02NodeKind.Waypoint, new Vector3(0f, 0f, near + 0.6f), 1.2f, 0.55f);
            var h1 = Node(t, "S2M04-HUMP-CREST", L02NodeKind.Waypoint, new Vector3(0f, crestY, (crest0 + crest1) * 0.5f), 1.3f, 0.55f);
            var h2 = Node(t, "S2M04-HUMP-END", L02NodeKind.Waypoint, new Vector3(0f, 0f, far + 0.8f), 1.2f, 0.55f);
            // ferry
            var f0 = Node(t, "S2M04-FERRY-BOARD", L02NodeKind.PlatformBoard, new Vector3(6f, 0f, near - 0.8f), 0.55f, 0.35f);
            var f1 = Node(deck, "S2M04-FERRY-RIDE", L02NodeKind.PlatformRide, Vector3.zero, 2.25f);
            f0.mover = f1.mover = ferry;
            var f2 = Node(t, "S2M04-FERRY-ALIGHT", L02NodeKind.Waypoint, new Vector3(6f, 0f, far + 0.6f), 0.8f);
            Link(n0, b0, h0, f0);
            Link(b0, b1); Link(b1, b2); Link(b2, m.holdNode);
            Link(h0, h1); Link(h1, h2); Link(h2, m.holdNode);
            Link(f0, f1); Link(f1, f2); Link(f2, m.holdNode);
            var ex = Node(t, "S2M04-EXIT", L02NodeKind.Waypoint, new Vector3(0f, 0f, L - 0.7f), 1.5f);
            Link(m.holdNode, ex);
            m.entryNodes.Add(n0); m.exitNodes.Add(ex);
            Abyss(t, 0f, L, 0f);
            return go;
        }

        // ===================================================================================== S2-M05 Final Plaza

        /// <summary>The finish: a sweeper disc whose FINAL AREA lies inside the sweep (unlike Level 02's safe finish), under Half-Moon
        /// and Cone fire. Spend the required seconds in the area while jumping the low arm and sliding/crouching under the high one.</summary>
        static GameObject BuildS2M05()
        {
            const float reach = 6.6f, R = 6.5f, door = 2.0f;
            float cz = 0.1f + R, L = cz + R + 1.2f;
            var go = NewModule("S2-M05", "Final Plaza", 3, L, out var m);
            m.collapses = false;
            m.primaryChallenge = "Hold the final area INSIDE the sweeper's reach: dodge the low arm (jump) and the high arm (slide/crouch) while Half-Moon and Cone cannons fire. Recover after every knock-down and get back in.";
            m.hazardGroups.Add(new L02Module.HazardGroup { label = "Plaza sweeper over the final area (6.6 m reach)", source = "CourseKit GP_Rotator + CourseImpactSource (Medium)", skill = "jump / slide timing, recovery" });
            m.hazardGroups.Add(new L02Module.HazardGroup { label = "Half-Moon barrage (2 cannons)", source = "Production cannons: CannonHalfMoonHazard", skill = "spatial awareness" });
            m.hazardGroups.Add(new L02Module.HazardGroup { label = "Cone homing cannon (1)", source = "Production cannons: CannonConeHazard", skill = "awareness under pressure" });
            m.perimeterRule = PerimeterRule.DamageAndReset; m.perimeterDamage = 15;
            Mark(m, "disc R 6.5 m, reach 6.6 m, 45°/s · final area r 2.6 m at 3.2 m from the hub · edge DamageAndReset 15 HP");
            var t = go.transform;
            Funnel(t, door);
            DiscFloor(t, "S2M05 Plaza Disc Floor", new Vector3(0f, 0f, cz), R);
            SideWall(t, -1f, 0f, L); SideWall(t, 1f, 0f, L);
            Box(t, "BackWall", new Vector3(0f, 1.7f, L + 0.25f), new Vector3(W + 1f, 3.4f, 0.5f), Purple);
            var sw = Sweeper(t, "S2M05", new Vector3(0f, 0f, cz), reach, 2, 45f, 45f);
            Tower(t, "S2M05-L", -1f, cz - 2f, 0f, HalfMoonHazard, m.hazardGroups[1].label, 1.5f, 5.0f, 2);
            Tower(t, "S2M05-R", 1f, cz + 2f, 0f, HalfMoonHazard, m.hazardGroups[1].label, 3.5f, 5.0f, 2);
            Tower(t, "S2M05-C", -1f, cz + 5f, 0f, ConeHazard, m.hazardGroups[2].label, 4.0f, 7f, 1);
            Text(t, "S2·05 · FINAL PLAZA", new Vector3(0f, 7.2f, 0.2f), 0.2f, Color.white);
            var arch = Empty(t, "FinishArch", new Vector3(0f, 0f, L - 0.3f)).transform;
            Box(arch, "PillarL", new Vector3(-4f, 3f, 0f), new Vector3(1.4f, 6f, 1.4f), White, false);
            Box(arch, "PillarR", new Vector3(4f, 3f, 0f), new Vector3(1.4f, 6f, 1.4f), White, false);
            Box(arch, "Beam", new Vector3(0f, 6.5f, 0f), new Vector3(10f, 1.2f, 1.4f), Magenta, false);
            Text(arch, "FINAL AREA", new Vector3(0f, 6.5f, -0.75f), 0.2f, new Color(1f, 0.9f, 0.3f));
            m.finalZone = Empty(t, "FinalZone", new Vector3(0f, 0f, cz + 3.2f)).transform;
            m.finalZoneRadius = 2.6f;
            Cyl(m.finalZone, "FinalZoneRing (paint)", new Vector3(0f, 0.02f, 0f), 2.6f, 0.02f, Mat("FinalZone", new Color(1f, 0.95f, 0.5f)), false);
            RingSpawns(m, t, new Vector3(0f, 0f, cz), 3.2f, 4.8f);
            var n0 = Node(t, "S2M05-IN", L02NodeKind.Waypoint, new Vector3(0f, 0f, 0.9f), 1.0f);
            var cl = Node(t, "S2M05-CROSS-L", L02NodeKind.SweeperCross, new Vector3(-2f, 0f, 2.0f), 0.9f, 0.4f);
            var cr = Node(t, "S2M05-CROSS-R", L02NodeKind.SweeperCross, new Vector3(2f, 0f, 2.0f), 0.9f, 0.6f);
            cl.rotator = cr.rotator = sw; cl.sweeperReach = cr.sweeperReach = reach;
            var wl = Node(t, "S2M05-SIDE-L", L02NodeKind.Waypoint, new Vector3(-4.2f, 0f, cz), 1.0f);
            var wr = Node(t, "S2M05-SIDE-R", L02NodeKind.Waypoint, new Vector3(4.2f, 0f, cz), 1.0f);
            m.holdNode = Node(t, "S2M05-FINISH", L02NodeKind.Finish, new Vector3(0f, 0f, cz + 3.2f), 1.6f);
            Link(n0, cl, cr); Link(cl, wl); Link(cr, wr); Link(wl, m.holdNode); Link(wr, m.holdNode);
            m.entryNodes.Add(n0);
            Abyss(t, 0f, L, 0f);
            return go;
        }
    }
}
