using System;
using System.Collections.Generic;

namespace DeathDebt.Experimental.CourseKit.Lep003
{
    /// <summary>TNC-LEP-003 S04 EXP-02: the three H09 gate kinds used by M08 (all are one H09PistonCrusher piece each).</summary>
    public enum Exp02GateKind
    {
        /// <summary>H09 OpposingJaws, full height (head 0.05 → 2.65 m): nothing passes a closed jaw.</summary>
        Jaws = 0,
        /// <summary>H09 OpposingJaws with the head raised to 1.15 m: a slide passes under a closed slot anywhere in the lane. A crouch
        /// is blocked unless its axis is within ±0.09 m of the lane centre (rounded capsule top, see <see cref="Exp02Layout.SlotFitBand"/>;
        /// S04a correction of the S01 claim "crouch cannot pass").</summary>
        Slot = 1,
        /// <summary>H09 Ceiling (B-9): underside 2.80 m at rest, 1.60 m at Dwell. Crouch and slide pass at any phase.</summary>
        Ceiling = 2
    }

    /// <summary>Axis-aligned box in M08 module-local metres (origin = entry socket on the floor, +Z = travel, +X = the runner's right).</summary>
    public struct Exp02Box
    {
        public string id;
        public double cx, cy, cz, sx, sy, sz;

        public static Exp02Box FromMinMax(string id, double x0, double x1, double y0, double y1, double z0, double z1)
        {
            return new Exp02Box
            {
                id = id,
                cx = (x0 + x1) * 0.5, cy = (y0 + y1) * 0.5, cz = (z0 + z1) * 0.5,
                sx = Math.Abs(x1 - x0), sy = Math.Abs(y1 - y0), sz = Math.Abs(z1 - z0)
            };
        }

        public double MinX { get { return cx - sx * 0.5; } }
        public double MaxX { get { return cx + sx * 0.5; } }
        public double MinY { get { return cy - sy * 0.5; } }
        public double MaxY { get { return cy + sy * 0.5; } }
        public double MinZ { get { return cz - sz * 0.5; } }
        public double MaxZ { get { return cz + sz * 0.5; } }

        /// <summary>True when the two boxes share volume deeper than <paramref name="eps"/> on every axis (touching faces do not count).</summary>
        public bool Overlaps(Exp02Box o, double eps)
        {
            return MinX < o.MaxX - eps && o.MinX < MaxX - eps &&
                   MinY < o.MaxY - eps && o.MinY < MaxY - eps &&
                   MinZ < o.MaxZ - eps && o.MinZ < MaxZ - eps;
        }

        /// <summary>Plan-view (XZ) test of a disc of radius <paramref name="r"/> against this box.</summary>
        public bool DiscTouchesXZ(double x, double z, double r)
        {
            double dx = Math.Max(MinX - x, Math.Max(0.0, x - MaxX));
            double dz = Math.Max(MinZ - z, Math.Max(0.0, z - MaxZ));
            return dx * dx + dz * dz < r * r;
        }

        public override string ToString()
        {
            return id + " c(" + cx.ToString("0.###") + "," + cy.ToString("0.###") + "," + cz.ToString("0.###") + ") s(" +
                   sx.ToString("0.###") + "," + sy.ToString("0.###") + "," + sz.ToString("0.###") + ")";
        }
    }

    public struct Exp02Gate
    {
        public string id;
        public Exp02GateKind kind;
        /// <summary>Gate centre along the lane (module-local Z).</summary>
        public double z;
        /// <summary>Preset L "green wave" initial delay (s), H09.P09. TEMP.</summary>
        public double delayGreenWave;
        /// <summary>Preset E1 "reverse wave" initial delay (s), H09.P09. TEMP.</summary>
        public double delayReverseWave;
        public bool IsCeiling { get { return kind == Exp02GateKind.Ceiling; } }
    }

    public struct Exp02Checkpoint
    {
        public string id;
        public string label;
        public int order;
        public double z;
    }

    public struct Exp02Alcove
    {
        public string id;
        /// <summary>+1 = right wall (+X), −1 = left wall (−X).</summary>
        public int side;
        public double z0, z1;
    }

    /// <summary>
    /// TNC-LEP-003 S04 — EXP-02 Compression Run (M08 + H09): the ONE layout table shared by the Editor builder, the EditMode
    /// arithmetic tests and the LabPlayMode tests, so the three can never drift apart. Engine-free (Logic assembly, like the
    /// S03 H09 cycle/clearance logic). Every number is TEMP / PROPOSED (not HCD approved) unless stated otherwise.
    /// <para>Rev 3.1 rework of the S01 EXP-02 package for Movement_V2 and the Gate 4 work order: three full jaw gates (G1–G3),
    /// the package's slide slot (G4) and a two-gate ceiling-piston lane (C1, C2, HCD B-9), checkpoints every 10 m, an exit
    /// run that reaches the bay's exit apron, and bay recesses that leave a 0.05 m gap around every H09 body.</para>
    /// </summary>
    public static class Exp02Layout
    {
        // ---- identity ------------------------------------------------------------------------------------------------------
        public const string ExperimentId = "EXP-02";
        public const string ModuleId = "M08";
        public const string DisplayName = "Compression Run";
        public const string CourseModuleId = "M08-COMPRESSION-RUN";
        public const string PrefabName = "M08_CompressionRun";
        public const string Revision = "0.1.0-draft";

        /// <summary>Same rule as the integrator's bay builder: ExperimentId + "_" + DisplayName without spaces + "_" + kind.</summary>
        public static string SelectionId(string kind) { return ExperimentId + "_CompressionRun_" + kind; }

        // ---- player capsule and Movement_V2 (S04 brief "facts", Movement_V2.asset) ------------------------------------------
        public const double StandHeight = 2.0;
        public const double CrouchHeight = 1.2;
        public const double SlideHeight = 0.9;
        public const double Radius = 0.35;
        public const double Skin = 0.02;
        public const double StepOffset = 0.30;
        public const double SlideStepOffset = 0.05;
        public const double WalkSpeed = 6.5;
        public const double SprintSpeed = 9.0;
        public const double CrouchSpeed = 2.0;
        public const double SlideBoost = 1.3;
        public const double SlideMaxSpeed = 12.0;
        public const double SlideFriction = 0.85;
        public const double SlideMaxDuration = 1.0;
        public const double SlideEntryMinSpeed = 5.0;
        public const double PostureEaseTime = 0.12;
        public const double JumpHeight = 1.4;

        // ---- module frame and M08 envelope (module-local) --------------------------------------------------------------------
        public const double FrameHalfX = 15.0, FrameMinZ = 0.0, FrameMaxZ = 40.0, FrameMinY = -6.0, FrameMaxY = 10.0;
        /// <summary>Entry socket at Z 0, exit socket at Z 40 (the exit apron of the bay starts there).</summary>
        public const double ModuleLength = 40.0;
        public const double CorridorHalfWidth = 1.5;          // M08.P01 corridor 3.0 m = H09 laneWidth
        public const double OuterHalfWidth = 3.5;             // floor slab and wall blocks end here
        public const double FloorThickness = 0.3;
        public const double WallHeight = 3.2;                 // M08.P09
        public const double EntryPadLength = 3.0;             // M08.P13
        public const double AlcoveDepth = 1.0;                // M08.P06 (≥ 2r + 0.30 = 1.0)
        public const double AlcoveLength = 2.0;
        public const double AlcoveLintel = 2.4;               // M08.P07 (≥ 2.0 + 0.15)
        /// <summary>Gap left between every H09 body and the module's recess walls.</summary>
        public const double BayClearance = 0.05;

        // ---- H09 parameters the layout depends on (S03 defaults; set explicitly by the builder) ----------------------------
        public const double LaneWidth = 3.0;
        public const double GateLength = 2.0;
        public const double JawStroke = 1.2;
        public const double WindUp = 0.05;
        public const double JawBottom = 0.05;
        public const double SlotBottom = 1.15;                // M08.P11
        public const double JawTop = 2.65;
        public const double JawHousingTop = 3.2;
        public const double GantryUnderside = 3.6;            // M08.P08
        public const double CeilingDwellUnderside = 1.60;     // B-9 (S03 H09)
        public const double CeilingStroke = 1.2;
        public const double ProbeSkin = 0.05;
        public const double WarningSeconds = 1.0, AdvanceSeconds = 0.36, DwellSeconds = 0.6, RetractSeconds = 0.8, IdleSeconds = 1.2;
        public const double FixedDt = 0.02;

        /// <summary>Half of the gap between the two closed jaw faces: (3.0 − 2·1.2)/2 = 0.30 m.</summary>
        public static double ClosedSlotHalfGap { get { return (LaneWidth - 2.0 * JawStroke) * 0.5; } }

        /// <summary>
        /// S04a: largest offset of the capsule axis from the lane centre at which a motor capsule of <paramref name="height"/> fits
        /// under the CLOSED slot heads (bottom 1.15 m, faces at ±0.30 m) without touching them. The capsule top is a hemisphere, so
        /// near its axis it is taller than at the head faces:
        /// top-sphere centre c = skin + h − r; dy = 1.15 − c.
        /// dy ≥ r → the whole capsule is below the heads: fits anywhere in the lane (lane half width − r = 1.15).
        /// dy ≤ 0 → the full-radius cylinder reaches 1.15: fits only if r ≤ half gap: band = 0.30 − 0.35 = −0.05 (never).
        /// otherwise band = 0.30 − √(r² − dy²). Crouch: c = 0.87, dy = 0.28, √(0.1225 − 0.0784) = 0.21 → band = +0.09 m.
        /// Negative = never fits. Static geometry at Dwell; an ADVANCING head also probes 0.05 m ahead (band shrinks to 0.04 m).
        /// </summary>
        public static double SlotFitBand(double height)
        {
            double c = Skin + height - Radius;
            double dy = SlotBottom - c;
            if (dy >= Radius) return LaneWidth * 0.5 - Radius;
            if (dy <= 0.0) return ClosedSlotHalfGap - Radius;
            return ClosedSlotHalfGap - Math.Sqrt(Radius * Radius - dy * dy);
        }

        public static double CeilingRestUnderside { get { return CeilingDwellUnderside + CeilingStroke; } }

        /// <summary>One H09 cycle (s) in whole fixed steps: 50 + 18 + 30 + 40 + 60 = 198 steps = 3.96 s.</summary>
        public static double CycleSeconds
        {
            get { return StepSeconds(WarningSeconds) + StepSeconds(AdvanceSeconds) + StepSeconds(DwellSeconds) + StepSeconds(RetractSeconds) + StepSeconds(IdleSeconds); }
        }

        /// <summary>H09 rounds every time to whole fixed steps (half up), like PistonTimings.ToSteps.</summary>
        public static double StepSeconds(double s) { return Math.Floor(s / FixedDt + 0.5) * FixedDt; }

        // ---- gates (M08.P05 count 6; pitch 5.0 m = 2.0 m gate + 3.0 m pocket) ------------------------------------------------
        // L = k · 5.0 / 6.5 s (S01 package values for G1–G4, same rule for C1–C2).
        // E1 = S01 package values for G1–G4, then −0.769 s per gate (mod T) for C1–C2.
        public static readonly Exp02Gate[] Gates =
        {
            new Exp02Gate { id = "H09-G1", kind = Exp02GateKind.Jaws,    z = 4.0,  delayGreenWave = 0.000, delayReverseWave = 0.000 },
            new Exp02Gate { id = "H09-G2", kind = Exp02GateKind.Jaws,    z = 9.0,  delayGreenWave = 0.769, delayReverseWave = 3.181 },
            new Exp02Gate { id = "H09-G3", kind = Exp02GateKind.Jaws,    z = 14.0, delayGreenWave = 1.538, delayReverseWave = 2.412 },
            new Exp02Gate { id = "H09-G4", kind = Exp02GateKind.Slot,    z = 19.0, delayGreenWave = 2.308, delayReverseWave = 1.642 },
            new Exp02Gate { id = "H09-C1", kind = Exp02GateKind.Ceiling, z = 24.0, delayGreenWave = 3.077, delayReverseWave = 0.873 },
            new Exp02Gate { id = "H09-C2", kind = Exp02GateKind.Ceiling, z = 29.0, delayGreenWave = 3.846, delayReverseWave = 0.104 },
        };

        public static readonly Exp02Checkpoint[] Checkpoints =
        {
            new Exp02Checkpoint { id = "M08.CP.01", label = "M08 Entry",          order = 1, z = 1.5 },
            new Exp02Checkpoint { id = "M08.CP.02", label = "M08 Pocket P2",      order = 2, z = 11.5 },
            new Exp02Checkpoint { id = "M08.CP.03", label = "M08 Ceiling lane",   order = 3, z = 21.5 },
        };
        /// <summary>
        /// Checkpoint trigger depth along +Z (S05c, was 0.6). A CharacterController reports triggers only from the physics simulation,
        /// not during its own Move, so a capsule that crosses a thin trigger inside ONE rendered frame is never seen (E02_10 failure
        /// at Editor frame hitches: CP.03 missed at walking speed). The trigger is crossed for (depth + 2r) of travel = 2.0 + 0.70 =
        /// 2.70 m; at walk 6.5 m/s that is 0.415 s, longer than Unity's Maximum Allowed Timestep 0.3333 s (ProjectSettings/TimeManager),
        /// so a walking player can never skip it (largest frame step 6.5 · 0.3333 = 2.17 m &lt; 2.70 m). Sprint (9 m/s) and slide
        /// (11.7 m/s) need a frame &lt; 0.30 / 0.23 s. Every trigger still stays ≥ 0.5 m outside the gate head spans.
        /// </summary>
        public const double CheckpointDepth = 2.0;
        /// <summary>Unity Maximum Allowed Timestep (s), ProjectSettings/TimeManager.asset.</summary>
        public const double MaxFrameDeltaTime = 1.0 / 3.0;
        public const double CheckpointHeight = 3.0;

        public static readonly Exp02Alcove[] Alcoves =
        {
            new Exp02Alcove { id = "M08.A1", side = +1, z0 = 5.5,  z1 = 7.5 },
            new Exp02Alcove { id = "M08.A2", side = -1, z0 = 10.5, z1 = 12.5 },
            new Exp02Alcove { id = "M08.A3", side = +1, z0 = 15.5, z1 = 17.5 },
        };

        /// <summary>Latest-slide-start floor line for the G4 slot (S01 M08.P12).</summary>
        public const double SlotSlideMarkerZ = 15.4;
        /// <summary>"Be low by here" floor line for the ceiling lane (C1 front face 23.0).</summary>
        public const double CeilingLowMarkerZ = 21.7;
        public const double ExitMarkerZ = 39.8;

        /// <summary>Safety catch (nonlethal fall, B-4): the whole module frame at y −5.5 … −4.5 (catch deck top is −6).</summary>
        public static Exp02Box FallCatch
        {
            get { return Exp02Box.FromMinMax("M08.FALL.Catch", -FrameHalfX, FrameHalfX, -5.5, -4.5, FrameMinZ, FrameMaxZ); }
        }

        /// <summary>Authored route polyline (feet, x = 0): entry socket → every gate and pocket centre → exit socket.</summary>
        public static readonly double[] RouteZ = { 0.0, 1.5, 4.0, 6.5, 9.0, 11.5, 14.0, 16.5, 19.0, 21.5, 24.0, 26.5, 29.0, 34.5, 40.0 };

        // ---- H09 bodies (derived from the S03 H09 geometry formulas; see H09PistonCrusher.Geometry.cs) ----------------------
        /// <summary>Half width (X) of everything an H09 gate builds: jaws = W/2 + cavity (stroke + 0.2 + windUp + 0.05) + 0.2 back plate; ceiling = W/2 + 0.5 wall.</summary>
        public static double GateHalfX(Exp02GateKind k)
        {
            return k == Exp02GateKind.Ceiling ? LaneWidth * 0.5 + 0.5 : LaneWidth * 0.5 + (JawStroke + 0.2 + WindUp + 0.05) + 0.2;
        }

        /// <summary>Half length (Z): jaws = housing L + 0.4; ceiling = walls/lintels L + 0.2.</summary>
        public static double GateHalfZ(Exp02GateKind k)
        {
            return k == Exp02GateKind.Ceiling ? GateLength * 0.5 + 0.1 : GateLength * 0.5 + 0.2;
        }

        /// <summary>Top (Y): jaws = gantry underside + 0.15; ceiling = rest underside + head (stroke + 0.2) + windUp + 0.05 + 0.2 wall/roof.</summary>
        public static double GateTop(Exp02GateKind k)
        {
            return k == Exp02GateKind.Ceiling ? CeilingRestUnderside + (CeilingStroke + 0.2) + WindUp + 0.05 + 0.2 : GantryUnderside + 0.15;
        }

        public static double BayHalfLength(Exp02GateKind k) { return GateHalfZ(k) + BayClearance; }
        public static double BayBackX(Exp02GateKind k) { return GateHalfX(k) + BayClearance; }

        public static Exp02Box GateEnvelope(Exp02Gate g)
        {
            double hx = GateHalfX(g.kind), hz = GateHalfZ(g.kind);
            return Exp02Box.FromMinMax(g.id + ".Envelope", -hx, hx, 0.0, GateTop(g.kind), g.z - hz, g.z + hz);
        }

        /// <summary>Swept lane volume of the gate (where a head can ever be): lane width × gate length, plus the probe skin.</summary>
        public static Exp02Box GateFootprint(Exp02Gate g)
        {
            double hz = GateLength * 0.5;
            return Exp02Box.FromMinMax(g.id + ".Footprint", -CorridorHalfWidth, CorridorHalfWidth, 0.0, GateTop(g.kind), g.z - hz, g.z + hz);
        }

        /// <summary>H09 hold-open zone (footprint + downWatchMargin 1.0 m): a respawn point must not be inside it either (stricter than the S03 rule).</summary>
        public static Exp02Box DownWatchZone(Exp02Gate g)
        {
            const double margin = 1.0;
            double hz = GateLength * 0.5 + margin, hx = LaneWidth * 0.5 + margin;
            return Exp02Box.FromMinMax(g.id + ".DownWatch", -hx, hx, 0.0, GateTop(g.kind), g.z - hz, g.z + hz);
        }

        // ---- static module geometry -----------------------------------------------------------------------------------------

        /// <summary>Wall-segment Z intervals between the gate bays (and the entry/exit pads).</summary>
        public static List<double[]> WallSegments()
        {
            var list = new List<double[]>();
            double prev = 0.0;
            foreach (var g in Gates)
            {
                double half = BayHalfLength(g.kind);
                list.Add(new[] { prev, g.z - half });
                prev = g.z + half;
            }
            list.Add(new[] { prev, ModuleLength });
            return list;
        }

        /// <summary>Every solid box of the hazard-free M08 module (floor, pocket walls with alcoves, bay back walls).</summary>
        public static List<Exp02Box> StaticBoxes()
        {
            var boxes = new List<Exp02Box>();
            boxes.Add(Exp02Box.FromMinMax("M08.Floor", -OuterHalfWidth, OuterHalfWidth, -FloorThickness, 0.0, 0.0, ModuleLength));
            var segs = WallSegments();
            for (int side = -1; side <= 1; side += 2)
            {
                string s = side < 0 ? "L" : "R";
                for (int k = 0; k < segs.Count; k++)
                {
                    double z0 = segs[k][0], z1 = segs[k][1];
                    bool cut = false;
                    foreach (var a in Alcoves)
                    {
                        if (a.side != side || a.z0 < z0 || a.z1 > z1) continue;
                        cut = true;
                        boxes.Add(SideBox("M08.Wall" + s + k + "a", side, CorridorHalfWidth, OuterHalfWidth, 0.0, WallHeight, z0, a.z0));
                        boxes.Add(SideBox(a.id + ".Back", side, CorridorHalfWidth + AlcoveDepth, OuterHalfWidth, 0.0, WallHeight, a.z0, a.z1));
                        boxes.Add(SideBox(a.id + ".Lintel", side, CorridorHalfWidth, CorridorHalfWidth + AlcoveDepth, AlcoveLintel, WallHeight, a.z0, a.z1));
                        boxes.Add(SideBox("M08.Wall" + s + k + "b", side, CorridorHalfWidth, OuterHalfWidth, 0.0, WallHeight, a.z1, z1));
                    }
                    if (!cut) boxes.Add(SideBox("M08.Wall" + s + k, side, CorridorHalfWidth, OuterHalfWidth, 0.0, WallHeight, z0, z1));
                }
                foreach (var g in Gates)
                {
                    double half = BayHalfLength(g.kind);
                    boxes.Add(SideBox("M08.Bay" + g.id.Substring(4) + s, side, BayBackX(g.kind), OuterHalfWidth, 0.0, WallHeight, g.z - half, g.z + half));
                }
            }
            return boxes;
        }

        static Exp02Box SideBox(string id, int side, double inner, double outer, double y0, double y1, double z0, double z1)
        {
            return side > 0 ? Exp02Box.FromMinMax(id, inner, outer, y0, y1, z0, z1) : Exp02Box.FromMinMax(id, -outer, -inner, y0, y1, z0, z1);
        }

        /// <summary>Pockets between consecutive gates (feet positions never swept): [gate exit face, next gate entry face].</summary>
        public static List<double[]> Pockets()
        {
            var list = new List<double[]>();
            for (int i = 0; i + 1 < Gates.Length; i++)
                list.Add(new[] { Gates[i].z + GateLength * 0.5, Gates[i + 1].z - GateLength * 0.5 });
            return list;
        }

        /// <summary>Feet positions in a pocket that keep the whole capsule + probe skin out of both gates' footprints.</summary>
        public static double PocketSafeFeetLength(double[] pocket)
        {
            return (pocket[1] - pocket[0]) - 2.0 * (Radius + ProbeSkin);
        }

        // ---- timing and route arithmetic (TEMP, designed — not measured in Unity) ------------------------------------------

        /// <summary>Jaw/slot unsafe interval in cycle time (conservative): Advance start → Retract end = [1.00, 2.76] s.</summary>
        public static double JawUnsafeStart { get { return StepSeconds(WarningSeconds); } }
        public static double JawUnsafeEnd { get { return StepSeconds(WarningSeconds) + StepSeconds(AdvanceSeconds) + StepSeconds(DwellSeconds) + StepSeconds(RetractSeconds); } }

        /// <summary>
        /// Ceiling, STANDING player: unsafe from the Advance step where the probe (next underside − skin) reaches the 2.02 m capsule
        /// top until Retract lifts the underside above the 2.32 m standing sweep top (2.02 + step 0.30).
        /// </summary>
        public static double CeilingStandUnsafeStart
        {
            get
            {
                double standTop = StandHeight + Skin;
                double offsetAtProbe = CeilingRestUnderside - standTop - ProbeSkin;               // 2.80 − 2.02 − 0.05 = 0.73
                double t = StepSeconds(AdvanceSeconds) * (offsetAtProbe + WindUp) / (CeilingStroke + WindUp);
                return StepSeconds(WarningSeconds) + t;                                            // 1.00 + 0.2246 = 1.2246
            }
        }

        public static double CeilingStandUnsafeEnd
        {
            get
            {
                double sweepTop = StandHeight + Skin + StepOffset;                                  // 2.32
                double offsetOk = CeilingRestUnderside - sweepTop;                                 // 0.48
                double t = StepSeconds(RetractSeconds) * (1.0 - offsetOk / CeilingStroke);         // 0.8 · 0.6 = 0.48
                return StepSeconds(WarningSeconds) + StepSeconds(AdvanceSeconds) + StepSeconds(DwellSeconds) + t;   // 2.44
            }
        }

        public static double OpenWindowStanding(Exp02GateKind k)
        {
            return k == Exp02GateKind.Ceiling ? CycleSeconds - (CeilingStandUnsafeEnd - CeilingStandUnsafeStart) : CycleSeconds - (JawUnsafeEnd - JawUnsafeStart);
        }

        /// <summary>Seconds any part of the capsule (+ probe skin) is inside a gate at speed v: (L + 2r + 2·skin)/v = 2.8/v.</summary>
        public static double Exposure(double speed)
        {
            return speed <= 0 ? double.PositiveInfinity : (GateLength + 2.0 * Radius + 2.0 * ProbeSkin) / speed;
        }

        /// <summary>Motor slide entry: max(planar speed, move speed) · boost, capped at slideMaxSpeed.</summary>
        public static double SlideEntrySpeed(double approachSpeed)
        {
            return Math.Min(Math.Max(approachSpeed, WalkSpeed) * SlideBoost, SlideMaxSpeed);
        }

        /// <summary>Slide distance for the full slideMaxDuration with v(t) = v0·e^(−friction·t).</summary>
        public static double SlideDistance(double entrySpeed)
        {
            return entrySpeed / SlideFriction * (1.0 - Math.Exp(-SlideFriction * SlideMaxDuration));
        }

        public static double SlideExitSpeed(double entrySpeed)
        {
            return entrySpeed * Math.Exp(-SlideFriction * SlideMaxDuration);
        }

        /// <summary>Posture ease: (stand − crouch)/postureEaseTime = 6.667 m/s of capsule height change.</summary>
        public static double PostureEaseSeconds(double fromHeight, double toHeight)
        {
            double rate = (StandHeight - CrouchHeight) / PostureEaseTime;
            return Math.Abs(fromHeight - toHeight) / rate;
        }

        /// <summary>
        /// Latest Z to start a slide from standing so the capsule is low enough (top + slide step below <paramref name="underside"/>)
        /// when its front reaches the overhead face at <paramref name="faceZ"/>. Uses the entry speed as a constant (conservative).
        /// </summary>
        public static double LatestSlideStartZ(double faceZ, double underside, double entrySpeed)
        {
            double needHeight = underside - Skin - SlideStepOffset;
            return faceZ - Radius - entrySpeed * PostureEaseSeconds(StandHeight, needHeight);
        }

        // ---- Hazard Solo fixture (solo-local: origin = Lep003Bay.SoloOrigin (0,0,24) world) --------------------------------
        public const double SoloDeckHalf = 6.0;               // design 04 §2.2: 12 × 12 m deck
        public const double SoloBackstopHeight = 3.0;         // design 04 §2.2: 3 m backstop
        /// <summary>QA S04/S05 minor: 2.0 m (was 1.2). V2 reach = jump 1.4 + step 0.3 = 1.7 m, so a 1.2 m rail was jumpable; 2.0 leaves
        /// 0.3 m and matches the EXP-01 solo rails (shell rails are 1.8 m).</summary>
        public const double SoloRailHeight = 2.0;
        public const double SoloJawX = -2.6;
        public const double SoloCeilingX = 3.4;

        public static List<Exp02Box> SoloStaticBoxes()
        {
            var b = new List<Exp02Box>();
            b.Add(Exp02Box.FromMinMax("H09.SOLO.Deck", -SoloDeckHalf, SoloDeckHalf, -FloorThickness, 0.0, -SoloDeckHalf, SoloDeckHalf));
            b.Add(Exp02Box.FromMinMax("H09.SOLO.Backstop", -SoloDeckHalf - 0.2, SoloDeckHalf + 0.2, -FloorThickness, SoloBackstopHeight, SoloDeckHalf, SoloDeckHalf + 0.3));
            b.Add(Exp02Box.FromMinMax("H09.SOLO.RailW", -SoloDeckHalf - 0.2, -SoloDeckHalf, -FloorThickness, SoloRailHeight, -SoloDeckHalf, SoloDeckHalf));
            b.Add(Exp02Box.FromMinMax("H09.SOLO.RailE", SoloDeckHalf, SoloDeckHalf + 0.2, -FloorThickness, SoloRailHeight, -SoloDeckHalf, SoloDeckHalf));
            // south edge beside the 8 m entry pad (x[-4,4] is the pad; its own rails stand at |x| 4.0–4.2 up to z 18.1 world)
            b.Add(Exp02Box.FromMinMax("H09.SOLO.RailSW", -SoloDeckHalf - 0.2, -4.2, 0.0, SoloRailHeight, -SoloDeckHalf, -SoloDeckHalf + 0.2));
            b.Add(Exp02Box.FromMinMax("H09.SOLO.RailSE", 4.2, SoloDeckHalf + 0.2, 0.0, SoloRailHeight, -SoloDeckHalf, -SoloDeckHalf + 0.2));
            return b;
        }

        public static Exp02Gate SoloJaws { get { return new Exp02Gate { id = "H09-SOLO-JAWS", kind = Exp02GateKind.Jaws, z = 0.0 }; } }
        public static Exp02Gate SoloCeiling { get { return new Exp02Gate { id = "H09-SOLO-CEIL", kind = Exp02GateKind.Ceiling, z = 0.0 }; } }

        /// <summary>Envelope of a solo gate shifted to its X position (solo-local).</summary>
        public static Exp02Box SoloEnvelope(Exp02Gate g, double x)
        {
            var e = GateEnvelope(g);
            e.cx += x;
            return e;
        }
    }
}
