// TNC-LEP-003 S04 — EXP-03 Fracture Bridge (M09 + H15) Movement_V2 relayout.
// The single source of truth for every surface, wall, trigger, respawn point, socket and route waypoint of M09, in
// module-local metres (Lep003Bay frame: +X right, +Y up, +Z travel; origin = entry socket centre at floor level).
// Engine-free (System only), so the H15 layout constraints K1–K10 (S03_H15 REPORT §2) and the CrumbleReach "cannot skip"
// proofs run as plain EditMode tests. The builder converts these numbers to GameObjects; nothing else holds coordinates.
// Every value is TEMP (not HCD-approved) unless an HCD decision says otherwise.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using DeathDebt.Experimental.CourseKit.Hazards;   // CrumbleReach / CrumbleMotorModel / CrumbleRouteSurface (assembly CourseKit.Logic)

namespace DeathDebt.Experimental.CourseKit.Lep003Editor
{
    public enum Exp03Kind { Shell = 0, Pad = 1, Tile = 2, Wall = 3, Trigger = 4 }

    /// <summary>An axis-aligned box in module-local metres. Tiles with yaw 90 are still axis-aligned (3 m along X, 2 m along Z).</summary>
    public struct Exp03Box
    {
        public string id;
        public Exp03Kind kind;
        public string group;          // tiles: "core" / "finale"
        public double x0, x1, y0, y1, z0, z1;
        public double yaw;            // tiles: travel direction (0 = +Z, 90 = +X)
        public double crack;          // tiles: Cracking time (s), TEMP

        public double CX { get { return 0.5 * (x0 + x1); } }
        public double CY { get { return 0.5 * (y0 + y1); } }
        public double CZ { get { return 0.5 * (z0 + z1); } }
        public double SX { get { return x1 - x0; } }
        public double SY { get { return y1 - y0; } }
        public double SZ { get { return z1 - z0; } }
        public double Top { get { return y1; } }
        public bool IsSurface { get { return kind == Exp03Kind.Shell || kind == Exp03Kind.Pad || kind == Exp03Kind.Tile; } }

        public override string ToString()
        {
            return id + " x[" + F(x0) + "," + F(x1) + "] y[" + F(y0) + "," + F(y1) + "] z[" + F(z0) + "," + F(z1) + "]";
        }
        internal static string F(double v) { return v.ToString("0.###", CultureInfo.InvariantCulture); }
    }

    /// <summary>A feet position + yaw (respawn points, sockets, anchors, waypoints).</summary>
    public struct Exp03Point
    {
        public string id;
        public double x, y, z, yaw;
        public override string ToString()
        {
            return id + " (" + Exp03Box.F(x) + ", " + Exp03Box.F(y) + ", " + Exp03Box.F(z) + ") yaw " + Exp03Box.F(yaw);
        }
    }

    public struct Exp03Reach
    {
        public string name;
        public double reach;
    }

    /// <summary>
    /// M09 Fracture Bridge, Movement_V2 layout (TNC-LEP-003 Gate 4). Plan (module-local, metres):
    /// <code>
    ///  z 40 ┌───────────── W.North backstop 2.5 m (closes the 4 m exit apron) ─────────────┐
    ///       │  P1 x[-11,-4] z[32,40]  F1 x[-1,2]  F2 x[5,8]  P2 x[11,15] z[32,40] (EXIT)     │
    ///       │  CP.02 / RP.02      ── finale band z[35,37], travel +X ──     CP.03 / RP.03      │
    ///       │   C4 x[-7,-5] z[26,29]                                                            │
    ///       │   C3            z[20,23]       core: 4 tiles, travel +Z, 3.0 m gaps               │
    ///       │   C2            z[14,17]                                                          │
    ///       │   C1            z[ 8,11]  (learning tile: Cracking 0.9 s, TEMP)                   │
    ///  z  0 │ P0 x[-9,4] z[0,5]  CP.01 / RP.01           FZ.01 trigger y[-4.4,-3.0] everywhere │
    ///       └──── W.SouthWest ──── entry pad (shell) x[-4,4] z[-4,0] ──── W.SouthEast ─────────┘
    ///      x -15                                                                          x +15
    /// </code>
    /// Route: entry pad → P0 → core C1–C4 (north) → P1 → finale F1–F2 (east) → P2 / exit zone.
    /// </summary>
    public static class Exp03FractureBridgeLayout
    {
        // ---- identity ----
        public const string ModuleName = "M09_FractureBridge";
        public const string Revision = "0.2.0-draft";            // 0.1.0-draft = the S01 (Movement_V1 0.65 m) layout

        // ---- H15 standard tile (S03 H15 bounded proposal) — TEMP ----
        public const double TileWidth = 2.0;                      // across travel
        public const double TileLength = 3.0;                     // along travel
        public const double TileThickness = 0.4;
        public const double Gap = 3.0;                            // every gap of the route (K1 ≤ 3.0)
        public const double CrackStandard = 0.6;                  // H15 P03 default
        public const double CrackLearning = 0.9;                  // C1 only: README §4 setup deviation (HCD open decision 3)
        public const double AbsentTime = 3.0, RestoreTime = 0.5;  // H15 P04 / P05 defaults

        // ---- module structure — TEMP ----
        public const double PadThickness = 0.5;
        public const double WallTop = 2.5;                        // ≥ 1.4 m jump + 0.3 m step + 0.8 m margin; K5 rails ≥ 1.8 m
        public const double WallBottom = -4.4;                    // = fall-zone bottom: nothing can pass under the enclosure
        public const double WallThickness = 0.3;
        public const double FallZoneTop = -3.0, FallZoneBottom = -4.4;   // design README §5.6 FZ.01
        public const double TriggerHeight = 4.0;
        public const double ExitTriggerHeight = 3.0;
        /// <summary>QA S04/S05 minor 1 (as EXP-02): every checkpoint gate ≥ 2.0 m deep along its arrival direction, so its span
        /// (depth + capsule diameter) exceeds one walking frame step on a slow Editor frame (6.5 m/s × 1/3 s = 2.17 m).</summary>
        public const double MinGateDepth = 2.0;
        public const double SlowFrameDt = 1.0 / 3.0;
        /// <summary>CP.03 gate / exit-zone boundary on P2 (gate x[11,13] = 2.0 m deep; exit zone x[13,14.7]).</summary>
        public const double ExitZoneX0 = 13.0;

        // ---- frame (Lep003Bay.ModuleFrameLocal) ----
        public const double FrameHalfX = 15.0, FrameZ = 40.0, FrameYMin = -6.0, FrameYMax = 10.0;

        // ---- route geometry ----
        public const double CoreAxisX = -6.0;                     // core tiles centred on x = -6
        public const double CoreTakeoffZ = 5.0;                   // P0 north edge = core group origin
        public const double FinaleAxisZ = 36.0;                   // finale tiles centred on z = 36
        public const double FinaleTakeoffX = -4.0;                // P1 east edge = finale group origin (yaw 90)
        public const int CoreTileCount = 4, FinaleTileCount = 2;

        public const string GroupCore = "core", GroupFinale = "finale";
        public static readonly string[] CoreIds = { "C1", "C2", "C3", "C4" };
        public static readonly string[] FinaleIds = { "F1", "F2" };

        // ---- Movement_V2 capsule (brief) ----
        public const double CapsuleRadius = 0.35, CapsuleHeight = 2.0;

        // ================================================================== surfaces
        public static Exp03Box EntryPadShell { get { return B("SHELL.EntryPad", Exp03Kind.Shell, -4, 4, -0.5, 0, -4, 0); } }
        /// <summary>Framework exit apron (world z 58–62). Unreachable: W.North spans the full frame width and is 2.5 m high.</summary>
        public static Exp03Box ExitApronShell { get { return B("SHELL.ExitApron", Exp03Kind.Shell, -15, 15, -0.5, 0, 40, 44); } }

        public static Exp03Box P0 { get { return B("M09.P0", Exp03Kind.Pad, -9, 4, -PadThickness, 0, 0, CoreTakeoffZ); } }
        public static Exp03Box P1 { get { return B("M09.P1", Exp03Kind.Pad, -11, FinaleTakeoffX, -PadThickness, 0, 32, 40); } }
        public static Exp03Box P2 { get { return B("M09.P2", Exp03Kind.Pad, 11, 15, -PadThickness, 0, 32, 40); } }

        /// <summary>Walkable part of each pad (pad minus the boundary walls standing on it). Conservative for P0.</summary>
        public static Exp03Box UsableOf(Exp03Box pad)
        {
            var u = pad;
            if (pad.id == "M09.P0") u.z0 = WallThickness;
            if (pad.id == "M09.P1") u.z1 = FrameZ - WallThickness;
            if (pad.id == "M09.P2") { u.z1 = FrameZ - WallThickness; u.x1 = FrameHalfX - WallThickness; }
            u.id = pad.id + ".usable";
            return u;
        }

        public static Exp03Box[] Pads() { return new[] { P0, P1, P2 }; }

        /// <summary>
        /// Tiles, generated with the SAME formula as <c>CourseCrumblewalk.GenerateStraightLayout</c> (tile i top centre at
        /// along = gap + L/2 + i·(L + gap) from the group origin = take-off pad edge), so the composition can call the generator.
        /// </summary>
        public static Exp03Box[] Tiles()
        {
            var list = new List<Exp03Box>();
            for (int i = 0; i < CoreTileCount; i++)
                list.Add(Tile(CoreIds[i], GroupCore, CoreAxisX, CoreTakeoffZ + Along(i), 0.0, i == 0 ? CrackLearning : CrackStandard));
            for (int i = 0; i < FinaleTileCount; i++)
                list.Add(Tile(FinaleIds[i], GroupFinale, FinaleTakeoffX + Along(i), FinaleAxisZ, 90.0, CrackStandard));
            return list.ToArray();
        }

        public static double Along(int i) { return Gap + 0.5 * TileLength + i * (TileLength + Gap); }

        public static Exp03Box[] TilesOf(string group)
        {
            var list = new List<Exp03Box>();
            foreach (var t in Tiles()) if (t.group == group) list.Add(t);
            return list.ToArray();
        }

        public static Exp03Box[] Walls()
        {
            double h0 = WallBottom, h1 = WallTop, t = WallThickness, X = FrameHalfX, Z = FrameZ;
            return new[]
            {
                B("M09.W.West", Exp03Kind.Wall, -X, -X + t, h0, h1, 0, Z),
                B("M09.W.East", Exp03Kind.Wall, X - t, X, h0, h1, 0, Z),
                B("M09.W.North", Exp03Kind.Wall, -X, X, h0, h1, Z - t, Z),                 // backstop: closes the exit apron
                B("M09.W.SouthWest", Exp03Kind.Wall, -X, EntryPadShell.x0, h0, h1, 0, t),  // beside the entry pad opening
                B("M09.W.SouthEast", Exp03Kind.Wall, EntryPadShell.x1, X, h0, h1, 0, t),
            };
        }

        // ================================================================== triggers, points
        public static Exp03Box GateCP01 { get { return B("M09.CP.01", Exp03Kind.Trigger, -4, 4, 0, TriggerHeight, WallThickness, CoreTakeoffZ); } }
        public static Exp03Box GateCP02 { get { return B("M09.CP.02", Exp03Kind.Trigger, P1.x0, P1.x1, 0, TriggerHeight, P1.z0, 35); } }
        public static Exp03Box GateCP03 { get { return B("M09.CP.03", Exp03Kind.Trigger, P2.x0, ExitZoneX0, 0, TriggerHeight, P2.z0, FrameZ - WallThickness); } }
        public static Exp03Box ExitZone { get { return B("M09.EXIT", Exp03Kind.Trigger, ExitZoneX0, FrameHalfX - WallThickness, 0, ExitTriggerHeight, 35.5, FrameZ - WallThickness); } }
        public static Exp03Box FallZone { get { return B("M09.FZ.01", Exp03Kind.Trigger, -FrameHalfX, FrameHalfX, FallZoneBottom, FallZoneTop, 0, FrameZ); } }

        public static Exp03Box[] Triggers() { return new[] { GateCP01, GateCP02, GateCP03, ExitZone, FallZone }; }

        public static Exp03Point RP01 { get { return P("M09.RP.01", CoreAxisX, 0, 1.6, 0); } }
        public static Exp03Point RP02 { get { return P("M09.RP.02", -9, 0, FinaleAxisZ, 90); } }
        public static Exp03Point RP03 { get { return P("M09.RP.03", 13.55, 0, 34.0, 0); } }
        public static Exp03Point[] RespawnPoints() { return new[] { RP01, RP02, RP03 }; }

        public static Exp03Point EntrySocket { get { return P("M09.S.Entry", 0, 0, 0, 0); } }
        /// <summary>Terminal exit in the lab: inside the exit zone on P2, facing travel (+X). The apron is closed by W.North.</summary>
        public static Exp03Point ExitSocket { get { return P("M09.S.Exit", 13.85, 0, 38.5, 90); } }
        /// <summary>= Lep003Bay.EntryAnchor (world (0,0,17)) in module-local coordinates.</summary>
        public static Exp03Point StartLocal { get { return P("LAB.ANCHOR.BayEntry", 0, 0, -1, 0); } }
        /// <summary>Design 04 §4.4 LAB.CAM.BaySideEast (world (19, 4.5, 38)) — side elevation for jump arcs. Looks toward -X.</summary>
        public static Exp03Point ObserverLocal { get { return P("LAB.CAM.BaySideEast", 19, 4.5, 20, -90); } }

        /// <summary>Authored route polyline (feet), used for the capsule clearance sweep.</summary>
        public static Exp03Point[] RouteWaypoints()
        {
            return new[]
            {
                P("WP_00", 0, 0, -1, 0),
                P("WP_01", 0, 0, RP01.z, 0),
                P("WP_02", CoreAxisX, 0, RP01.z, 0),
                P("WP_03", CoreAxisX, 0, FinaleAxisZ, 0),
                P("WP_04", ExitSocket.x, 0, FinaleAxisZ, 90),
                P("WP_05", ExitSocket.x, 0, ExitSocket.z, 90),
            };
        }

        /// <summary>Group origins = take-off pad edges (CourseCrumblewalk generator contract).</summary>
        public static Exp03Point CoreGroupOrigin { get { return P("H15_Core", CoreAxisX, 0, CoreTakeoffZ, 0); } }
        public static Exp03Point FinaleGroupOrigin { get { return P("H15_Finale", FinaleTakeoffX, 0, FinaleAxisZ, 90); } }

        /// <summary>Module bounds (non-trigger geometry), module-local: x[-15,15] y[-4.4,2.5] z[0,40].</summary>
        public static Exp03Box Bounds { get { return B("M09.Bounds", Exp03Kind.Shell, -FrameHalfX, FrameHalfX, WallBottom, WallTop, 0, FrameZ); } }

        // ================================================================== Movement_V2 reach (CrumbleReach)
        public static Exp03Reach[] Reaches()
        {
            var m = CrumbleMotorModel.MovementV2;
            return new[]
            {
                new Exp03Reach { name = "walk 6.5 (centre)", reach = CrumbleReach.CentreFlight(m.walkSpeed, m.jumpHeight, m.gravity) },
                new Exp03Reach { name = "sprint 9 (centre)", reach = CrumbleReach.CentreFlight(m.sprintSpeed, m.jumpHeight, m.gravity) },
                new Exp03Reach { name = "slide-jump 11.7 (centre)", reach = CrumbleReach.CentreFlight(m.slideJumpSpeed, m.jumpHeight, m.gravity) },
                new Exp03Reach { name = "sprint worst case", reach = CrumbleReach.WorstCaseGap(m.sprintSpeed, m) },
                new Exp03Reach { name = "slide-jump worst case (cap 12)", reach = CrumbleReach.WorstCaseGap(m.slideMaxSpeed, m) },
            };
        }

        /// <summary>The core as a 1-D route along +Z (entry pad + P0 are contiguous: one solid start).</summary>
        public static CrumbleRouteSurface[] CoreRoute1D()
        {
            var list = new List<CrumbleRouteSurface> { CrumbleRouteSurface.Solid(EntryPadShell.z0, P0.z1) };
            foreach (var t in TilesOf(GroupCore)) list.Add(CrumbleRouteSurface.Tile(t.z0, t.z1));
            list.Add(CrumbleRouteSurface.Solid(P1.z0, UsableOf(P1).z1));
            return list.ToArray();
        }

        /// <summary>The finale as a 1-D route along +X.</summary>
        public static CrumbleRouteSurface[] FinaleRoute1D()
        {
            var list = new List<CrumbleRouteSurface> { CrumbleRouteSurface.Solid(P1.x0, P1.x1) };
            foreach (var t in TilesOf(GroupFinale)) list.Add(CrumbleRouteSurface.Tile(t.x0, t.x1));
            list.Add(CrumbleRouteSurface.Solid(P2.x0, UsableOf(P2).x1));
            return list.ToArray();
        }

        /// <summary>Every standable surface of the bay route in plan (K5: all collidable tops ≤ 1.4 m above the tiles).</summary>
        public static Exp03Box[] RouteSurfaces()
        {
            var list = new List<Exp03Box> { EntryPadShell, P0 };
            list.AddRange(TilesOf(GroupCore));
            list.Add(P1);
            list.AddRange(TilesOf(GroupFinale));
            list.Add(P2);
            return list.ToArray();
        }

        /// <summary>Nearest-edge distance in plan (XZ) between two boxes; 0 when they touch or overlap.</summary>
        public static double PlanGap(Exp03Box a, Exp03Box b)
        {
            double dx = Math.Max(0.0, Math.Max(a.x0 - b.x1, b.x0 - a.x1));
            double dz = Math.Max(0.0, Math.Max(a.z0 - b.z1, b.z0 - a.z1));
            return Math.Sqrt(dx * dx + dz * dz);
        }

        /// <summary>
        /// 2-D version of CrumbleReach.MinTileContacts: minimum number of counted tiles touched from any surface in
        /// <paramref name="from"/> to any in <paramref name="to"/>, when any plan gap ≤ <paramref name="reach"/> can be jumped
        /// (all tops are level, K4). Walls are ignored (conservative: they can only remove links). −1 = impossible.
        /// </summary>
        public static int MinContacts2D(Exp03Box[] s, Func<Exp03Box, bool> counts, double reach, ICollection<string> from, ICollection<string> to)
        {
            int n = s.Length;
            var dist = new int[n];
            var done = new bool[n];
            for (int i = 0; i < n; i++) dist[i] = from.Contains(s[i].id) ? 0 : int.MaxValue;
            for (int iter = 0; iter < n; iter++)
            {
                int u = -1;
                for (int i = 0; i < n; i++) if (!done[i] && dist[i] != int.MaxValue && (u < 0 || dist[i] < dist[u])) u = i;
                if (u < 0) break;
                done[u] = true;
                for (int v = 0; v < n; v++)
                {
                    if (v == u || done[v] || PlanGap(s[u], s[v]) > reach + 1e-9) continue;
                    int nd = dist[u] + (s[v].kind == Exp03Kind.Tile && counts(s[v]) ? 1 : 0);
                    if (nd < dist[v]) dist[v] = nd;
                }
            }
            int best = int.MaxValue;
            for (int i = 0; i < n; i++) if (to.Contains(s[i].id) && dist[i] < best) best = dist[i];
            return best == int.MaxValue ? -1 : best;
        }

        public static readonly string[] BeforeCore = { "SHELL.EntryPad", "M09.P0" };
        public static readonly string[] AfterCore = { "M09.P1", "F1", "F2", "M09.P2" };

        public static int CoreMinContacts2D(double reach)
        {
            return MinContacts2D(RouteSurfaces(), b => b.group == GroupCore, reach, BeforeCore, AfterCore);
        }

        public static int ModuleMinContacts2D(double reach)
        {
            return MinContacts2D(RouteSurfaces(), b => true, reach, BeforeCore, new[] { "M09.P2" });
        }

        // ================================================================== K1–K10 (S03 H15 REPORT §2)
        const double Eps = 1e-6;

        /// <summary>Checks K1–K9 + frame + backstop on the layout data. Returns failures (empty = pass); appends a readable table.</summary>
        public static List<string> CheckConstraints(StringBuilder report = null)
        {
            var fail = new List<string>();
            var rep = report ?? new StringBuilder();
            var m = CrumbleMotorModel.MovementV2;
            var tiles = Tiles();
            var core = TilesOf(GroupCore);
            var fin = TilesOf(GroupFinale);

            // K1: consecutive gaps ≤ 3.0 (never > 3.8), landing length ≥ 3.0 along the approach, tile width ≥ 1.0
            var coreChain = new List<Exp03Box> { P0 }; coreChain.AddRange(core); coreChain.Add(P1);
            var finChain = new List<Exp03Box> { P1 }; finChain.AddRange(fin); finChain.Add(P2);
            foreach (var chain in new[] { coreChain, finChain })
                for (int i = 0; i + 1 < chain.Count; i++)
                {
                    double g = PlanGap(chain[i], chain[i + 1]);
                    rep.AppendLine("K1 gap " + chain[i].id + " -> " + chain[i + 1].id + " = " + Exp03Box.F(g) + " m");
                    if (g > 3.0 + Eps) fail.Add("K1 gap " + chain[i].id + "->" + chain[i + 1].id + " = " + Exp03Box.F(g) + " > 3.0");
                    if (g < 2 * CapsuleRadius) fail.Add("K1 gap " + chain[i].id + "->" + chain[i + 1].id + " narrower than the capsule (walkable)");
                }
            foreach (var t in tiles)
            {
                double along = t.yaw == 0 ? t.SZ : t.SX, across = t.yaw == 0 ? t.SX : t.SZ;
                if (along < 3.0 - Eps) fail.Add("K1 " + t.id + " landing length " + Exp03Box.F(along) + " < 3.0");
                if (across < 1.0 - Eps) fail.Add("K1 " + t.id + " width " + Exp03Box.F(across) + " < 1.0");
            }
            if (UsableOf(P1).SZ < 3.0 - Eps) fail.Add("K1 P1 landing length (along +Z) < 3.0");
            if (UsableOf(P2).SX < 3.0 - Eps) fail.Add("K1 P2 landing length (along +X) < 3.0");

            // K2: non-consecutive surfaces of the core ≥ 9.0 m apart (start set = entry pad + P0, end set = everything after)
            var chainSets = new List<List<Exp03Box>>();
            chainSets.Add(new List<Exp03Box> { EntryPadShell, P0 });
            foreach (var t in core) chainSets.Add(new List<Exp03Box> { t });
            chainSets.Add(new List<Exp03Box> { P1, fin[0], fin[1], P2 });
            for (int i = 0; i < chainSets.Count; i++)
                for (int j = i + 2; j < chainSets.Count; j++)
                    foreach (var a in chainSets[i])
                        foreach (var b in chainSets[j])
                        {
                            double d = PlanGap(a, b);
                            if (d < 9.0 - Eps) fail.Add("K2 " + a.id + " / " + b.id + " = " + Exp03Box.F(d) + " < 9.0 (non-consecutive)");
                        }

            // K3: ≥ 4 tiles; solid ends ≥ 11 m in every direction; MinTileContacts worst case ≥ 2 (1-D and 2-D)
            if (core.Length < 4) fail.Add("K3 core has " + core.Length + " tiles < 4");
            foreach (var a in new[] { EntryPadShell, P0 })
            {
                double d = PlanGap(a, P1);
                if (d < 11.0 - Eps) fail.Add("K3 solid ends " + a.id + " / P1 = " + Exp03Box.F(d) + " < 11.0");
            }
            var reaches = Reaches();
            rep.AppendLine("K3 minimum tile contacts (1-D CrumbleReach.MinTileContacts | 2-D plan graph):");
            for (int r = 0; r < reaches.Length; r++)
            {
                int c1 = CrumbleReach.MinTileContacts(CoreRoute1D(), reaches[r].reach);
                int c2 = CoreMinContacts2D(reaches[r].reach);
                int f1 = CrumbleReach.MinTileContacts(FinaleRoute1D(), reaches[r].reach);
                int all = ModuleMinContacts2D(reaches[r].reach);
                rep.AppendLine("  " + reaches[r].name + " reach " + Exp03Box.F(reaches[r].reach) + " m: core " + c1 + " | " + c2 +
                               ", finale " + f1 + ", whole module " + all);
                bool worst = r >= 4;
                int need = worst ? 2 : 4;
                if (c1 < need || c2 < need) fail.Add("K3 core min contacts at " + reaches[r].name + " = " + c1 + "/" + c2 + " < " + need);
            }

            // K4: every surface top level with the take-off surfaces (no drop correction needed)
            foreach (var s in RouteSurfaces())
                if (Math.Abs(s.Top) > Eps) fail.Add("K4 " + s.id + " top " + Exp03Box.F(s.Top) + " != 0");

            // K5: every collidable top ≤ 1.4 m above the tiles is a listed route surface; everything else (walls) ≥ 1.8 m;
            //     all faces vertical (axis-aligned boxes) → no face ≤ 72°.
            foreach (var w in Walls())
                if (w.Top - 0.0 < 1.8 - Eps) fail.Add("K5 " + w.id + " top " + Exp03Box.F(w.Top) + " < 1.8 above the tiles");

            // K6: fall zone under the armed external CourseRun, top ≥ 1.0 m below every tile underside; covers the frame;
            //     the enclosure reaches down to the fall-zone bottom so no fall can leave the zone's plan area.
            double minUnderside = double.MaxValue;
            foreach (var t in tiles) minUnderside = Math.Min(minUnderside, t.y0);
            if (FallZone.y1 > minUnderside - 1.0 + Eps) fail.Add("K6 fall-zone top " + Exp03Box.F(FallZone.y1) + " not ≥ 1.0 m below the tile undersides (" + Exp03Box.F(minUnderside) + ")");
            if (FallZone.x0 > -FrameHalfX + Eps || FallZone.x1 < FrameHalfX - Eps || FallZone.z0 > Eps || FallZone.z1 < FrameZ - Eps)
                fail.Add("K6 fall zone does not cover the whole module frame");
            if (FallZone.y0 < FrameYMin) fail.Add("K6 fall zone below the frame / catch deck (-6)");
            foreach (var w in Walls()) if (w.y0 > FallZone.y0 + Eps) fail.Add("K6 " + w.id + " bottom above the fall-zone bottom (gap under the enclosure)");

            // K7: respawn points on solid pads, ≥ 1.0 m from pad edges, ≥ 1.5 m from any tile, capsule outside every trigger
            foreach (var rp in RespawnPoints())
            {
                bool onPad = false;
                foreach (var pad in Pads())
                {
                    var u = UsableOf(pad);
                    if (rp.x < u.x0 || rp.x > u.x1 || rp.z < u.z0 || rp.z > u.z1) continue;
                    onPad = true;
                    double edge = Math.Min(Math.Min(rp.x - u.x0, u.x1 - rp.x), Math.Min(rp.z - u.z0, u.z1 - rp.z));
                    rep.AppendLine("K7 " + rp.id + " on " + pad.id + ", edge distance " + Exp03Box.F(edge) + " m");
                    if (edge < 1.0 - Eps) fail.Add("K7 " + rp.id + " only " + Exp03Box.F(edge) + " m from the " + pad.id + " edge");
                }
                if (!onPad) fail.Add("K7 " + rp.id + " is not on a solid pad");
                var cap = B(rp.id + ".capsule", Exp03Kind.Shell, rp.x - CapsuleRadius, rp.x + CapsuleRadius, rp.y, rp.y + CapsuleHeight, rp.z - CapsuleRadius, rp.z + CapsuleRadius);
                foreach (var t in tiles)
                {
                    double d = PlanGap(cap, t) + CapsuleRadius;   // from the point
                    if (d < 1.5 - Eps) fail.Add("K7 " + rp.id + " only " + Exp03Box.F(d) + " m from tile " + t.id);
                }
                foreach (var tr in Triggers())
                    if (Overlap3D(cap, tr)) fail.Add("K7/F5 " + rp.id + " capsule inside trigger " + tr.id);
            }

            // K8: nothing inside a tile's restore volume (footprint + 0.1 m; 1.0 m below the underside to 2.2 m above the top)
            foreach (var t in tiles)
            {
                var vol = B(t.id + ".restore", Exp03Kind.Shell, t.x0 - 0.1, t.x1 + 0.1, t.y0 - 1.0, t.y1 + 2.2, t.z0 - 0.1, t.z1 + 0.1);
                var others = new List<Exp03Box>(); others.AddRange(Pads()); others.AddRange(Walls()); others.AddRange(Triggers()); others.Add(EntryPadShell);
                foreach (var t2 in tiles) if (t2.id != t.id) others.Add(t2);
                foreach (var o in others) if (Overlap3D(vol, o)) fail.Add("K8 " + o.id + " intersects the restore volume of " + t.id);
            }

            // K9: longest walking dwell ≤ Cracking − 0.1 s
            foreach (var t in tiles)
            {
                double dwell = CrumbleReach.MaxWalkDwell(TileLength, Gap, m);
                if (dwell > t.crack - 0.1 + Eps) fail.Add("K9 " + t.id + " dwell " + Exp03Box.F(dwell) + " s > crack " + Exp03Box.F(t.crack) + " - 0.1");
            }
            double near, far;
            CrumbleReach.WalkLandingWindow(Gap, m, out near, out far);
            rep.AppendLine("K9 walk landing window " + Exp03Box.F(near) + "–" + Exp03Box.F(far) + " m into a 3.0 m tile; max dwell " +
                           Exp03Box.F(CrumbleReach.MaxWalkDwell(TileLength, Gap, m)) + " s");
            if (near < CapsuleRadius) fail.Add("K1 walk near landing " + Exp03Box.F(near) + " < capsule radius");
            if (far > TileLength) fail.Add("K1 walk far landing " + Exp03Box.F(far) + " beyond the 3.0 m tile");

            // frame: everything module-owned inside x[-15,15] z[0,40] y[-6,10]
            var owned = new List<Exp03Box>(); owned.AddRange(Pads()); owned.AddRange(tiles); owned.AddRange(Walls()); owned.AddRange(Triggers());
            foreach (var o in owned)
                if (o.x0 < -FrameHalfX - Eps || o.x1 > FrameHalfX + Eps || o.z0 < -Eps || o.z1 > FrameZ + Eps || o.y0 < FrameYMin - Eps || o.y1 > FrameYMax + Eps)
                    fail.Add("FRAME " + o.ToString() + " outside the module frame");

            // backstop: W.North spans the full width and cannot be jumped (top − route top > 1.4 m jump + 0.3 m step)
            var north = Walls()[2];
            if (north.x0 > -FrameHalfX + Eps || north.x1 < FrameHalfX - Eps) fail.Add("APRON backstop does not span the full frame width");
            if (north.Top < m.jumpHeight + 0.3 + 0.5) fail.Add("APRON backstop top " + Exp03Box.F(north.Top) + " can be cleared");

            // checkpoint gates cover every entry onto their pad from the previous segment
            if (GateCP02.x0 > P1.x0 + Eps || GateCP02.x1 < P1.x1 - Eps || Math.Abs(GateCP02.z0 - P1.z0) > Eps) fail.Add("CP.02 gate does not span the P1 arrival edge");
            if (Math.Abs(GateCP03.x0 - P2.x0) > Eps || GateCP03.z0 > P2.z0 + Eps || GateCP03.z1 < UsableOf(P2).z1 - Eps) fail.Add("CP.03 gate does not span the P2 arrival edge");

            // gate depth / frame step (QA minor 1): depth along the arrival axis ≥ 2.0 m and span > one walking frame step at 3 fps
            foreach (var g in GateDepths())
            {
                double span = g.depth + 2 * CapsuleRadius, walkStep = M_Walk * SlowFrameDt, sprintStep = M_Sprint * SlowFrameDt;
                rep.AppendLine("GATE " + g.id + " depth " + Exp03Box.F(g.depth) + " m, span " + Exp03Box.F(span) + " m vs walk frame step " +
                               Exp03Box.F(walkStep) + " / sprint " + Exp03Box.F(sprintStep) + " at " + Exp03Box.F(1.0 / SlowFrameDt) + " fps" +
                               (span > sprintStep ? " (sprint-safe)" : " (a sprinting slow frame can skip it: costs a later respawn at the previous checkpoint, not a trap)"));
                if (g.depth < MinGateDepth - Eps) fail.Add("GATE " + g.id + " depth " + Exp03Box.F(g.depth) + " < " + Exp03Box.F(MinGateDepth));
                if (span <= walkStep) fail.Add("GATE " + g.id + " span " + Exp03Box.F(span) + " ≤ walking frame step " + Exp03Box.F(walkStep));
            }

            // route waypoints: start on the entry pad, end in the exit zone
            var wp = RouteWaypoints();
            if (!Inside(ExitZone, wp[wp.Length - 1])) fail.Add("ROUTE last waypoint not in the exit zone");
            if (!Inside(ExitZone, ExitSocket)) fail.Add("ROUTE exit socket not in the exit zone");

            return fail;
        }

        const double M_Walk = 6.5, M_Sprint = 9.0;   // Movement_V2 (CrumbleMotorModel.MovementV2)

        public struct Exp03GateDepth { public string id; public double depth; }

        /// <summary>Each checkpoint gate's depth along the direction the player arrives (CP.01/CP.02 +Z, CP.03 +X).</summary>
        public static Exp03GateDepth[] GateDepths()
        {
            return new[]
            {
                new Exp03GateDepth { id = GateCP01.id, depth = GateCP01.SZ },
                new Exp03GateDepth { id = GateCP02.id, depth = GateCP02.SZ },
                new Exp03GateDepth { id = GateCP03.id, depth = GateCP03.SX },
            };
        }

        public static bool Overlap3D(Exp03Box a, Exp03Box b)
        {
            return a.x0 < b.x1 - Eps && b.x0 < a.x1 - Eps && a.y0 < b.y1 - Eps && b.y0 < a.y1 - Eps && a.z0 < b.z1 - Eps && b.z0 < a.z1 - Eps;
        }

        static bool Inside(Exp03Box b, Exp03Point p)
        {
            return p.x >= b.x0 && p.x <= b.x1 && p.z >= b.z0 && p.z <= b.z1;
        }

        /// <summary>Placement manifest (module-local), one line per item, for the build log and the report.</summary>
        public static string ManifestTable()
        {
            var sb = new StringBuilder();
            sb.AppendLine("id | kind | x | y | z | notes");
            foreach (var b in new[] { EntryPadShell, ExitApronShell }) sb.AppendLine(b + " | shell (framework-owned)");
            foreach (var b in Pads()) sb.AppendLine(b + " | pad, usable " + UsableOf(b));
            foreach (var b in Tiles()) sb.AppendLine(b + " | H15 tile " + b.group + " yaw " + Exp03Box.F(b.yaw) + " crack " + Exp03Box.F(b.crack) + " s");
            foreach (var b in Walls()) sb.AppendLine(b + " | wall");
            foreach (var b in Triggers()) sb.AppendLine(b + " | trigger");
            foreach (var p in RespawnPoints()) sb.AppendLine(p + " | respawn");
            sb.AppendLine(EntrySocket + " | socket");
            sb.AppendLine(ExitSocket + " | socket");
            sb.AppendLine(StartLocal + " | lab start anchor");
            sb.AppendLine(ObserverLocal + " | observer anchor");
            foreach (var p in RouteWaypoints()) sb.AppendLine(p + " | route waypoint");
            return sb.ToString();
        }

        // ================================================================== helpers
        static Exp03Box B(string id, Exp03Kind kind, double x0, double x1, double y0, double y1, double z0, double z1)
        {
            return new Exp03Box { id = id, kind = kind, group = "", x0 = x0, x1 = x1, y0 = y0, y1 = y1, z0 = z0, z1 = z1 };
        }

        static Exp03Box Tile(string id, string group, double cx, double cz, double yaw, double crack)
        {
            double hx = yaw == 0 ? 0.5 * TileWidth : 0.5 * TileLength;
            double hz = yaw == 0 ? 0.5 * TileLength : 0.5 * TileWidth;
            return new Exp03Box
            {
                id = id, kind = Exp03Kind.Tile, group = group, yaw = yaw, crack = crack,
                x0 = cx - hx, x1 = cx + hx, y0 = -TileThickness, y1 = 0, z0 = cz - hz, z1 = cz + hz
            };
        }

        static Exp03Point P(string id, double x, double y, double z, double yaw)
        {
            return new Exp03Point { id = id, x = x, y = y, z = z, yaw = yaw };
        }
    }
}
