using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DeathDebt.Experimental.Editor
{
    /// <summary>
    /// MOVE-V1-P06 compact greybox route in the Movement Lab (TEMP layout). Idempotent: removes the previous route (root
    /// "RouteB" and stations named "B*") and rebuilds it; Station A, the player, the character rig and the profiles are kept.
    /// Sized from the V1 profile and the player capsule (measured 2026-11-10): stand 1.8 m / crouch 1.2 m / slide 0.9 m,
    /// radius 0.35 m, step offset 0.3 m (0.05 m while sliding low), jump 0.65 m at g -20 (0.51 s air time on flat: reach
    /// 3.3 m at run 6.5 m/s, 4.6 m at sprint 9 m/s), slide ≈5.6 m from a sprint.
    ///
    /// Leg 1 runs north (+Z) at x 3..9; leg 2 runs south (-Z) at x 13..23; a crossing joins them at the north end.
    /// START → accel / brake box → crouch gate (1.5 m) → slide lane + low bar (1.05 m) → 2.5 m gap → 3.5 m gap →
    /// land→slide lane → stairs → descending ramp → turn → N1 small-step lanes (0/4/5/6/10 cm) → FINISH.
    /// </summary>
    public static class MovementLabRouteBuilder
    {
        public const string RootName = "RouteB";

        // Leg 1 (x 3..9, centre 6), z values are the layout below.
        public const float Leg1MinX = 3f, Leg1MaxX = 9f, Leg1X = 6f;
        public const float Leg2MinX = 13f, Leg2MaxX = 23f, Leg2X = 18f;
        public const float StartZ = -16f;
        public const float BrakeBoxMinZ = 4f, BrakeBoxMaxZ = 8f;
        public const float CrouchGateMinZ = 10f, CrouchGateMaxZ = 13f, CrouchGateClearance = 1.5f;
        // SlideMarkZ: leading edge of the 1 m "SLIDE HERE" plate. HCD-authored 2026-11-10 (moved by hand from 24.0 to 25.72,
        // centre z 26.22); kept as the generator default so a fresh rebuild matches the HCD's layout.
        public const float SlideMarkZ = 25.72f, LowBarMinZ = 28f, LowBarMaxZ = 30f, LowBarClearance = 1.05f;
        public const float OpeningMinX = 4.5f, OpeningMaxX = 7.5f, BarrierTop = 2.5f;
        public const float Gap1MinZ = 40f, Gap1MaxZ = 42.5f, Gap2MinZ = 48f, Gap2MaxZ = 51.5f;
        public const float LandLaneMaxZ = 68f, StairRise = 0.25f, StairDepth = 1.5f;
        public const int StairCount = 6;
        public const float PlatformTop = StairRise * StairCount; // 1.5 m
        public const float PlatformMinZ = LandLaneMaxZ + StairDepth * StairCount, PlatformMaxZ = PlatformMinZ + 4f; // 77..81
        public const float RampLength = 8f; // horizontal; 1.5 m drop → 10.6°
        public const float RampEndZ = PlatformMaxZ + RampLength;              // 89
        public const float NorthEndZ = 98f, CrossMinZ = 92f;
        public const float StepEdgeZ = 80f, StepEndZ = 70f, StepSlideMarkZ = 84f;
        public static readonly float[] StepHeights = { 0f, 0.04f, 0.05f, 0.06f, 0.10f }; // lanes x 13..15, 15..17 … 21..23
        public const float LaneWidth = 2f;
        public const float FinishZ = 50f, Leg2MinZ = 40f;

        public static float StepLaneX(int lane) => Leg2MinX + LaneWidth * (lane + 0.5f);

        [MenuItem("Death Debt/Movement R&D/Add Compact Route To Movement Lab")]
        public static void AddToLab()
        {
            var active = EditorSceneManager.GetActiveScene();
            if (active.path != MovementLabBuilder.ScenePath)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                active = EditorSceneManager.OpenScene(MovementLabBuilder.ScenePath, OpenSceneMode.Single);
            }
            var lab = Object.FindFirstObjectByType<MovementLabController>();
            var stations = GameObject.Find("LabStations");
            if (lab == null || stations == null)
            {
                Debug.LogError("[MovementLabRouteBuilder] Build the Movement Lab scene first.");
                return;
            }
            BuildInto(lab, stations.transform);
            EditorSceneManager.MarkSceneDirty(active);
            EditorSceneManager.SaveScene(active);
            Debug.Log($"[MovementLabRouteBuilder] Route built into {active.path}: {lab.stations.Length} stations.");
        }

        public static void BuildInto(MovementLabController lab, Transform stationsRoot)
        {
            // Hand edits to the visual-only markings (no collider: plates such as SlideHere_*, BrakeBox, lane marks) are kept:
            // their transforms are read before the rebuild and written back after it. Geometry with colliders is regenerated
            // from the constants (it is what the sizing tests check); move it by changing the constants.
            var old = GameObject.Find(RootName);
            var authored = new Dictionary<string, (Vector3 p, Quaternion r, Vector3 s)>();
            if (old != null)
            {
                foreach (Transform c in old.transform)
                    if (c.GetComponent<Collider>() == null) authored[c.name] = (c.position, c.rotation, c.localScale);
                Object.DestroyImmediate(old);
            }
            var keep = new List<Transform>();
            for (int i = stationsRoot.childCount - 1; i >= 0; i--)
            {
                var c = stationsRoot.GetChild(i);
                if (c.name.StartsWith("B")) Object.DestroyImmediate(c.gameObject);
            }
            foreach (Transform c in stationsRoot) keep.Add(c); // A_Lane, A_Ledge (in hierarchy order)

            var root = new GameObject(RootName).transform;
            var floor = MovementLabBuilder.Mat("LabFloor", new Color(0.42f, 0.42f, 0.44f));
            var block = MovementLabBuilder.Mat("LabPlatform", new Color(0.30f, 0.38f, 0.52f));
            var marker = MovementLabBuilder.Mat("LabMarker", new Color(0.85f, 0.75f, 0.20f));
            var barrier = MovementLabBuilder.Mat("RouteBarrier", new Color(0.55f, 0.30f, 0.30f));
            var go = MovementLabBuilder.Mat("RouteStart", new Color(0.20f, 0.70f, 0.30f));
            var brake = MovementLabBuilder.Mat("RouteBrake", new Color(0.75f, 0.22f, 0.20f));
            var slide = MovementLabBuilder.Mat("RouteSlideMark", new Color(0.95f, 0.50f, 0.10f));
            var white = MovementLabBuilder.Mat("RouteFinish", new Color(0.92f, 0.92f, 0.92f));

            // ---- Leg 1 floors (pits at the two gaps fall to the lab's fall reset → current station) ----
            FloorZ(root, "L1_Floor_StartToGap1", Leg1MinX, Leg1MaxX, -20f, Gap1MinZ, floor);
            FloorZ(root, "L1_Floor_Target1", Leg1MinX, Leg1MaxX, Gap1MaxZ, Gap2MinZ, floor);
            FloorZ(root, "L1_Floor_LandSlideLane", Leg1MinX, Leg1MaxX, Gap2MaxZ, LandLaneMaxZ, floor);
            for (int i = 0; i < StairCount; i++)
            {
                float top = StairRise * (i + 1), z0 = LandLaneMaxZ + StairDepth * i;
                Solid(root, $"L1_Stair_{top:0.00}", Leg1MinX, Leg1MaxX, 0f, top, z0, z0 + StairDepth, block);
            }
            Solid(root, "L1_RampPlatform", Leg1MinX, Leg1MaxX, 0f, PlatformTop, PlatformMinZ, PlatformMaxZ, block);
            Ramp(root, "L1_DescendingRamp", block);
            FloorZ(root, "L1_Floor_North", Leg1MinX, Leg1MaxX, RampEndZ, NorthEndZ, floor);
            FloorZ(root, "Crossing_Floor", Leg1MaxX, Leg2MinX, CrossMinZ, NorthEndZ, floor);
            FloorZ(root, "L2_Floor", Leg2MinX, Leg2MaxX, Leg2MinZ, NorthEndZ, floor);
            Solid(root, "North_EndWall", Leg1MinX, Leg2MaxX, 0f, 2f, NorthEndZ, NorthEndZ + 0.5f, barrier);
            Solid(root, "L2_SouthEndWall", Leg2MinX, Leg2MaxX, 0f, 2f, Leg2MinZ - 0.5f, Leg2MinZ, barrier);

            // ---- Barriers with an opening: crouch gate (1.5 m) and low bar (1.05 m), full leg width so no way round ----
            Barrier(root, "CrouchGate", CrouchGateMinZ, CrouchGateMaxZ, CrouchGateClearance, barrier);
            Barrier(root, "LowBar", LowBarMinZ, LowBarMaxZ, LowBarClearance, barrier);

            // ---- Markings ----
            Plate(root, "START_Line", Leg1MinX, Leg1MaxX, StartZ - 0.15f, StartZ + 0.15f, go);
            for (float z = StartZ + 2f; z < BrakeBoxMinZ; z += 2f) Plate(root, $"Accel_{z - StartZ:0}m", 5f, 7f, z - 0.04f, z + 0.04f, marker);
            Plate(root, "BrakeBox", OpeningMinX, OpeningMaxX, BrakeBoxMinZ, BrakeBoxMaxZ, brake);
            Plate(root, "SlideHere_LowBar", OpeningMinX, OpeningMaxX, SlideMarkZ, SlideMarkZ + 1f, slide);
            Plate(root, "Gap1_Edge", Leg1MinX, Leg1MaxX, Gap1MinZ - 0.1f, Gap1MinZ, marker);
            Plate(root, "Gap2_Edge", Leg1MinX, Leg1MaxX, Gap2MinZ - 0.1f, Gap2MinZ, marker);
            for (float z = Gap2MaxZ + 2f; z < LandLaneMaxZ; z += 2f) Plate(root, $"LandLane_{z - Gap2MaxZ:0}m", 5f, 7f, z - 0.04f, z + 0.04f, marker);
            Plate(root, "SlideHere_Steps", Leg2MinX, Leg2MaxX, StepSlideMarkZ, StepSlideMarkZ + 1f, slide);
            for (int lane = 1; lane < StepHeights.Length; lane++)
            {
                float x = Leg2MinX + LaneWidth * lane;
                Plate(root, $"N1_LaneLine_{lane}", x - 0.03f, x + 0.03f, StepEndZ - 4f, StepSlideMarkZ + 6f, white);
            }
            for (int lane = 0; lane < StepHeights.Length; lane++)
            {
                float h = StepHeights[lane];
                if (h <= 0f) continue; // lane 0 = flat control
                float x0 = Leg2MinX + LaneWidth * lane;
                Solid(root, $"N1_Step_{h * 100f:0}cm", x0, x0 + LaneWidth, 0f, h, StepEndZ, StepEdgeZ, block);
            }
            Plate(root, "FINISH_Line", Leg2MinX, Leg2MaxX, FinishZ - 0.15f, FinishZ + 0.15f, white);
            foreach (Transform c in root)
                if (c.GetComponent<Collider>() == null && authored.TryGetValue(c.name, out var a))
                {
                    c.SetPositionAndRotation(a.p, a.r);
                    c.localScale = a.s;
                }

            // ---- Stations (appended after Station A; restart points face along the route) ----
            var list = new List<Transform>(keep);
            int start = list.Count;
            list.Add(Station(stationsRoot, "B0_RouteStart", new Vector3(Leg1X, 0f, -18f), 0f));
            list.Add(Station(stationsRoot, "B1_CrouchGate", new Vector3(Leg1X, 0f, 6f), 0f));
            list.Add(Station(stationsRoot, "B2_SlideLowBar", new Vector3(Leg1X, 0f, 16f), 0f));
            list.Add(Station(stationsRoot, "B3_Gaps", new Vector3(Leg1X, 0f, 33f), 0f));
            list.Add(Station(stationsRoot, "B4_LandSlide", new Vector3(Leg1X, 0f, 43.5f), 0f));
            list.Add(Station(stationsRoot, "B5_Ramp", new Vector3(Leg1X, PlatformTop, 78f), 0f));
            list.Add(Station(stationsRoot, "B6_StepCompare", new Vector3(Leg2X, 0f, 94f), 180f));
            lab.stations = list.ToArray();

            var route = lab.GetComponent<MovementLabRoute>();
            if (route == null) route = lab.gameObject.AddComponent<MovementLabRoute>();
            route.lab = lab;
            route.motor = lab.motor;
            route.restart = lab.restart;
            route.startStationIndex = start;
            route.startGate = Vol("START", new Vector3(Leg1X, 1.5f, StartZ), new Vector3(Leg1MaxX - Leg1MinX, 5f, 0.5f));
            route.finishGate = Vol("FINISH", new Vector3(Leg2X, 1.5f, FinishZ), new Vector3(Leg2MaxX - Leg2MinX, 5f, 0.5f));
            route.checkpoints = new[]
            {
                Cp("B0", new Vector3(Leg1X, 1f, -18.3f), new Vector3(6f, 4f, 3.4f), start),
                Cp("B1", new Vector3(Leg1X, 1f, 6.5f), new Vector3(6f, 4f, 5f), start + 1),
                Cp("B2", new Vector3(Leg1X, 1f, 15.5f), new Vector3(6f, 4f, 3f), start + 2),
                Cp("B3", new Vector3(Leg1X, 1f, 33f), new Vector3(6f, 4f, 4f), start + 3),
                Cp("B4", new Vector3(Leg1X, 1f, 44.25f), new Vector3(6f, 4f, 3.5f), start + 4),
                Cp("B5", new Vector3(Leg1X, 2.5f, 79f), new Vector3(6f, 3f, 4f), start + 5),
                Cp("B6", new Vector3(Leg2X, 1f, 93f), new Vector3(10f, 4f, 10f), start + 6),
            };
            route.labels = new[]
            {
                L("START  ->", Leg1X, 2f, StartZ),
                L("ACCEL  then stop in the red BRAKE BOX", Leg1X, 1.2f, BrakeBoxMinZ),
                L("CROUCH GATE  1.5 m", Leg1X, 2.8f, CrouchGateMinZ),
                L("SLIDE HERE", Leg1X, 0.8f, SlideMarkZ + 0.5f),
                L("LOW BAR  1.05 m  (slide only)", Leg1X, 2.8f, LowBarMinZ),
                L("GAP 2.5 m", Leg1X, 1.2f, (Gap1MinZ + Gap1MaxZ) * 0.5f),
                L("GAP 3.5 m  (sprint)", Leg1X, 1.2f, (Gap2MinZ + Gap2MaxZ) * 0.5f),
                L("LAND -> SLIDE lane", Leg1X, 1.2f, Gap2MaxZ + 2f),
                L("STAIRS / DESCENDING RAMP", Leg1X, PlatformTop + 2f, PlatformMinZ),
                L("TURN  ->", (Leg1MaxX + Leg2MinX) * 0.5f, 1.5f, (CrossMinZ + NorthEndZ) * 0.5f),
                L("N1 SMALL STEPS  (slide over one lane)", Leg2X, 2f, StepSlideMarkZ),
                L("flat", StepLaneX(0), 0.6f, StepEdgeZ + 0.5f),
                L("4 cm", StepLaneX(1), 0.6f, StepEdgeZ + 0.5f),
                L("5 cm", StepLaneX(2), 0.6f, StepEdgeZ + 0.5f),
                L("6 cm", StepLaneX(3), 0.6f, StepEdgeZ + 0.5f),
                L("10 cm", StepLaneX(4), 0.6f, StepEdgeZ + 0.5f),
                L("FINISH", Leg2X, 2f, FinishZ),
            };
            lab.route = route;
            EditorUtility.SetDirty(route);
            EditorUtility.SetDirty(lab);
        }

        static MovementLabRoute.Volume Vol(string n, Vector3 c, Vector3 s) => new MovementLabRoute.Volume { name = n, center = c, size = s };
        static MovementLabRoute.Checkpoint Cp(string n, Vector3 c, Vector3 s, int idx) => new MovementLabRoute.Checkpoint { volume = Vol(n, c, s), stationIndex = idx };
        static MovementLabRoute.Label L(string t, float x, float y, float z) => new MovementLabRoute.Label { text = t, position = new Vector3(x, y, z) };

        static Transform Station(Transform parent, string name, Vector3 p, float yaw)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.SetPositionAndRotation(p, Quaternion.Euler(0f, yaw, 0f));
            return t;
        }

        /// <summary>Floor slab with its top at y = 0.</summary>
        static void FloorZ(Transform r, string n, float x0, float x1, float z0, float z1, Material m) =>
            MovementLabBuilder.Box(r, n, new Vector3((x0 + x1) * 0.5f, -0.1f, (z0 + z1) * 0.5f), new Vector3(x1 - x0, 0.2f, z1 - z0), m);

        static void Solid(Transform r, string n, float x0, float x1, float y0, float y1, float z0, float z1, Material m) =>
            MovementLabBuilder.Box(r, n, new Vector3((x0 + x1) * 0.5f, (y0 + y1) * 0.5f, (z0 + z1) * 0.5f), new Vector3(x1 - x0, y1 - y0, z1 - z0), m);

        /// <summary>Visual-only marking 5 mm above the floor: no collider, so it can never trip a slide or the N1 comparison.</summary>
        static void Plate(Transform r, string n, float x0, float x1, float z0, float z1, Material m)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.DestroyImmediate(g.GetComponent<Collider>());
            g.name = n;
            g.isStatic = true;
            g.transform.SetParent(r, false);
            g.transform.position = new Vector3((x0 + x1) * 0.5f, 0.0025f, (z0 + z1) * 0.5f);
            g.transform.localScale = new Vector3(x1 - x0, 0.005f, z1 - z0);
            g.GetComponent<MeshRenderer>().sharedMaterial = m;
        }

        /// <summary>Full-width wall from the floor to <see cref="BarrierTop"/> with one opening (x 4.5..7.5) of the given clearance.</summary>
        static void Barrier(Transform r, string n, float z0, float z1, float clearance, Material m)
        {
            Solid(r, n + "_Left", Leg1MinX, OpeningMinX, 0f, BarrierTop, z0, z1, m);
            Solid(r, n + "_Right", OpeningMaxX, Leg1MaxX, 0f, BarrierTop, z0, z1, m);
            Solid(r, n + "_Top", OpeningMinX, OpeningMaxX, clearance, BarrierTop, z0, z1, m);
        }

        /// <summary>Descending ramp: top edge flush with the platform at z 81 (y 1.5), reaching y 0 at z 89 and continuing just below the floor.</summary>
        static void Ramp(Transform r, string n, Material m)
        {
            float slope = PlatformTop / RampLength;
            float zTop = PlatformMaxZ, zBot = RampEndZ + 0.4f;
            float yTop = PlatformTop, yBot = PlatformTop - slope * (zBot - zTop);
            const float thick = 0.3f;
            var top = new Vector3(Leg1X, (yTop + yBot) * 0.5f, (zTop + zBot) * 0.5f);
            float len = Mathf.Sqrt((zBot - zTop) * (zBot - zTop) + (yTop - yBot) * (yTop - yBot));
            float angle = Mathf.Atan(slope) * Mathf.Rad2Deg;
            var rot = Quaternion.Euler(angle, 0f, 0f);
            var normal = rot * Vector3.up;
            var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
            g.name = n;
            g.isStatic = true;
            g.transform.SetParent(r, false);
            g.transform.SetPositionAndRotation(top - normal * (thick * 0.5f), rot);
            g.transform.localScale = new Vector3(Leg1MaxX - Leg1MinX, thick, len);
            g.GetComponent<MeshRenderer>().sharedMaterial = m;
        }
    }
}
