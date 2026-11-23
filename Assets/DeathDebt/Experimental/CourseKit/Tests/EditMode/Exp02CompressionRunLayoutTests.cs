using System;
using System.Collections.Generic;
using NUnit.Framework;
using DeathDebt.Experimental.CourseKit.Hazards;
using DeathDebt.Experimental.CourseKit.Lep003;
using L = DeathDebt.Experimental.CourseKit.Lep003.Exp02Layout;

namespace DeathDebt.Experimental.CourseKit.Tests
{
    /// <summary>
    /// TNC-LEP-003 S04 EXP-02 — pure layout and route arithmetic for M08 + H09 (no Unity scene). Every expected number is
    /// derived in the S04 EXP-02 report; these tests keep the shared Exp02Layout table honest. Designed values, TEMP.
    /// </summary>
    [Category("LEP003_S04_EXP02")]
    public class Exp02CompressionRunLayoutTests
    {
        const double Eps = 1e-6;

        [Test]
        public void L01_EverythingFitsTheModuleFrame()
        {
            var all = new List<Exp02Box>(L.StaticBoxes());
            foreach (var g in L.Gates) all.Add(L.GateEnvelope(g));
            all.Add(L.FallCatch);
            foreach (var b in all)
            {
                Assert.GreaterOrEqual(b.MinX, -L.FrameHalfX - Eps, b.id);
                Assert.LessOrEqual(b.MaxX, L.FrameHalfX + Eps, b.id);
                Assert.GreaterOrEqual(b.MinZ, L.FrameMinZ - Eps, b.id);
                Assert.LessOrEqual(b.MaxZ, L.FrameMaxZ + Eps, b.id);
                Assert.GreaterOrEqual(b.MinY, L.FrameMinY - Eps, b.id);
                Assert.LessOrEqual(b.MaxY, L.FrameMaxY + Eps, b.id);
            }
            Assert.AreEqual(40.0, L.ModuleLength, Eps, "exit socket lands on the bay exit apron (module z 40 = world z 58)");
        }

        [Test]
        public void L02_NoModuleSolidIntersectsAnyH09Body_AndEveryBayLeavesTheClearance()
        {
            var statics = L.StaticBoxes();
            foreach (var g in L.Gates)
            {
                var env = L.GateEnvelope(g);
                foreach (var b in statics)
                {
                    if (b.id == "M08.Floor") continue;   // the gates stand on the floor (touching faces only)
                    Assert.IsFalse(b.Overlaps(env, 1e-4), b.id + " intersects " + env.id);
                }
                Assert.AreEqual(L.GateHalfX(g.kind) + 0.05, L.BayBackX(g.kind), Eps);
                Assert.AreEqual(L.GateHalfZ(g.kind) + 0.05, L.BayHalfLength(g.kind), Eps);
            }
            // H09 bodies (S03 formulas): jaws ±3.20 x ±1.20 top 3.75; ceiling ±2.00 x ±1.10 top 4.50
            Assert.AreEqual(3.20, L.GateHalfX(Exp02GateKind.Jaws), Eps);
            Assert.AreEqual(1.20, L.GateHalfZ(Exp02GateKind.Jaws), Eps);
            Assert.AreEqual(3.75, L.GateTop(Exp02GateKind.Jaws), Eps);
            Assert.AreEqual(2.00, L.GateHalfX(Exp02GateKind.Ceiling), Eps);
            Assert.AreEqual(1.10, L.GateHalfZ(Exp02GateKind.Ceiling), Eps);
            Assert.AreEqual(4.50, L.GateTop(Exp02GateKind.Ceiling), Eps);
            // gate envelopes never overlap each other
            for (int i = 0; i < L.Gates.Length; i++)
                for (int j = i + 1; j < L.Gates.Length; j++)
                    Assert.IsFalse(L.GateEnvelope(L.Gates[i]).Overlaps(L.GateEnvelope(L.Gates[j]), 0.0), L.Gates[i].id + " / " + L.Gates[j].id);
        }

        [Test]
        public void L03_CorridorPocketsAndAlcoves_MeetTheClearanceRules()
        {
            double twoRplus = 2 * L.Radius + 0.30;                                    // 1.00
            Assert.AreEqual(L.LaneWidth, 2 * L.CorridorHalfWidth, Eps, "corridor = H09 lane");
            Assert.GreaterOrEqual(L.LaneWidth, twoRplus);
            Assert.Less(PistonClearance.JawFullStrokeGap(L.LaneWidth, L.JawStroke), 2 * L.Radius, "closed jaws (0.60) block a 0.70 capsule");
            foreach (var p in L.Pockets())
            {
                Assert.AreEqual(3.0, p[1] - p[0], Eps, "pocket length");
                Assert.AreEqual(2.2, L.PocketSafeFeetLength(p), Eps, "3.0 − 2·(0.35 + 0.05) feet positions never swept");
            }
            Assert.GreaterOrEqual(L.AlcoveDepth, twoRplus - Eps);
            Assert.GreaterOrEqual(L.AlcoveLength, twoRplus);
            Assert.GreaterOrEqual(L.AlcoveLintel, L.StandHeight + 0.15);
            foreach (var a in L.Alcoves)
            {
                bool inPocketWall = false;
                foreach (var s in L.WallSegments()) if (a.z0 >= s[0] && a.z1 <= s[1]) inPocketWall = true;
                Assert.IsTrue(inPocketWall, a.id + " lies inside one pocket wall segment");
                foreach (var g in L.Gates) Assert.IsFalse(a.z1 > g.z - 1.0 && a.z0 < g.z + 1.0, a.id + " is never beside a gate head");
            }
        }

        [Test]
        public void L04_NoCheckpointRespawnOrAnchorInsideAnyCeilingFootprint()
        {
            foreach (var c in L.Checkpoints)
            {
                foreach (var g in L.Gates)
                {
                    // respawn capsule (feet disc r 0.35) clear of every gate footprint, and of the ceiling hold-open zone
                    Assert.IsFalse(L.GateFootprint(g).DiscTouchesXZ(0, c.z, L.Radius), c.id + " respawn touches " + g.id);
                    if (g.IsCeiling) Assert.IsFalse(L.DownWatchZone(g).DiscTouchesXZ(0, c.z, L.Radius), c.id + " respawn inside the hold-open zone of " + g.id);
                    // trigger volume
                    double t0 = c.z - L.CheckpointDepth / 2, t1 = c.z + L.CheckpointDepth / 2;
                    Assert.IsFalse(t1 > g.z - 1.0 && t0 < g.z + 1.0, c.id + " trigger inside " + g.id);
                }
            }
            // start anchor = Lep003Bay.EntryAnchor = module z −1 (world 17); exit socket z 40
            foreach (var g in L.Gates)
            {
                Assert.IsFalse(L.GateFootprint(g).DiscTouchesXZ(0, -1.0, L.Radius), "start anchor vs " + g.id);
                Assert.IsFalse(L.GateFootprint(g).DiscTouchesXZ(0, 40.0, L.Radius), "exit socket vs " + g.id);
            }
            Assert.AreEqual(new[] { 1, 2, 3 }, Array.ConvertAll(L.Checkpoints, c => c.order), "orders strictly increase along +Z");
            // S05c: a walking player cannot cross a checkpoint trigger inside one frame (CharacterController triggers come from the simulation)
            double span = L.CheckpointDepth + 2 * L.Radius;                                       // 2.70 m
            Assert.Greater(span, L.WalkSpeed * L.MaxFrameDeltaTime, "2.70 m > 6.5 m/s · 0.3333 s = 2.17 m");
            foreach (var c in L.Checkpoints)
                foreach (var g in L.Gates)
                    Assert.GreaterOrEqual(Math.Abs(c.z - g.z) - 1.0 - L.CheckpointDepth / 2, 0.5 - Eps, c.id + " trigger ≥ 0.5 m outside the head span of " + g.id);
        }

        [Test]
        public void L05_CeilingAndSlotClearances_Movement_V2()
        {
            int adv = (int)Math.Round(L.AdvanceSeconds / L.FixedDt);
            var r = PistonClearance.Ceiling(L.CeilingDwellUnderside, L.CeilingRestUnderside, L.ProbeSkin,
                PistonStroke.MaxAdvanceStep(L.CeilingStroke, L.WindUp, adv), L.StandHeight, L.CrouchHeight, L.SlideHeight,
                L.StepOffset, L.SlideStepOffset, L.Skin, 0.03);
            Assert.IsTrue(r.Ok, "S03 B-9 report");
            Assert.AreEqual(0.08, r.crouchMargin, 1e-9, "1.60 − (1.20 + 0.02 + 0.30)");
            Assert.AreEqual(0.63, r.slideMargin, 1e-9, "1.60 − (0.90 + 0.02 + 0.05)");
            Assert.AreEqual(0.42, r.standBlockMargin, 1e-9, "2.02 − 1.60");
            Assert.AreEqual(0.48, r.standPassRetractedMargin, 1e-9, "2.80 − 2.32");
            // slot G4: slide sweep 0.97 + 0.10 ≤ 1.15 < crouch top 1.22
            double slideSweep = PistonClearance.SweepTop(L.SlideHeight, L.Skin, L.SlideStepOffset);
            Assert.LessOrEqual(slideSweep + 0.10, L.SlotBottom + Eps);
            Assert.Less(L.SlotBottom, PistonClearance.CapsuleTop(L.CrouchHeight, L.Skin), "crouch apex 1.22 is above the slot bottom 1.15 ...");
            // ... but the apex is on the capsule axis, inside the 0.60 m gap (S04a correction): a centred crouch fits, an off-centre one does not
            Assert.AreEqual(0.30, L.ClosedSlotHalfGap, 1e-9);
            Assert.AreEqual(0.09, L.SlotFitBand(L.CrouchHeight), 1e-9, "crouch fits under the closed slot only within ±0.09 m of the centre");
            Assert.AreEqual(1.15, L.SlotFitBand(L.SlideHeight), 1e-9, "slide fits anywhere in the lane");
            Assert.AreEqual(-0.05, L.SlotFitBand(L.StandHeight), 1e-9, "standing never fits");
            // jump (1.4 m) never reaches a top or the gantry
            Assert.Less(L.JumpHeight + L.StepOffset, L.JawTop);
            Assert.Less(L.JumpHeight + L.StepOffset, L.AlcoveLintel);
            Assert.Less(L.StandHeight + L.Skin + L.JumpHeight, L.GantryUnderside, "3.42 < 3.60");
        }

        [Test]
        public void L06_RequiredAbilitiesWalk_EveryGateHasAStandingWindowLongerThanTheWalkExposure()
        {
            Assert.AreEqual(3.96, L.CycleSeconds, 1e-9, "198 steps");
            Assert.AreEqual(1.00, L.JawUnsafeStart, 1e-9);
            Assert.AreEqual(2.76, L.JawUnsafeEnd, 1e-9);
            Assert.AreEqual(1.2246, L.CeilingStandUnsafeStart, 1e-3);
            Assert.AreEqual(2.44, L.CeilingStandUnsafeEnd, 1e-9);
            Assert.AreEqual(2.20, L.OpenWindowStanding(Exp02GateKind.Jaws), 1e-9);
            Assert.AreEqual(2.7446, L.OpenWindowStanding(Exp02GateKind.Ceiling), 1e-3);
            double walk = L.Exposure(L.WalkSpeed), crouch = L.Exposure(L.CrouchSpeed);
            Assert.AreEqual(0.4308, walk, 1e-3, "2.8 / 6.5");
            Assert.AreEqual(1.40, crouch, 1e-9, "2.8 / 2.0");
            foreach (var g in L.Gates)
            {
                Assert.Greater(L.OpenWindowStanding(g.kind), walk, g.id + ": Walk alone passes (requiredAbilities = Walk)");
                if (!g.IsCeiling) Assert.Greater(L.OpenWindowStanding(g.kind), crouch, g.id + ": a crouch-walker also fits the window");
            }
        }

        [Test]
        public void L07_Presets_GreenWaveIsPitchOverWalk_ReverseWaveIsMinusPitch_AllWithinOneCycle()
        {
            double T = L.CycleSeconds, beat = 5.0 / L.WalkSpeed;                     // 0.769 s
            for (int k = 0; k < L.Gates.Length; k++)
            {
                var g = L.Gates[k];
                Assert.AreEqual(4.0 + 5.0 * k, g.z, Eps, "pitch 5.0 m");
                Assert.AreEqual(k * beat, g.delayGreenWave, 0.002, g.id + " L");
                Assert.That(g.delayGreenWave, Is.InRange(0.0, T));
                Assert.That(g.delayReverseWave, Is.InRange(0.0, T));
                if (k > 0)
                {
                    double d = g.delayReverseWave - L.Gates[k - 1].delayReverseWave;
                    double m = ((d % 3.95) + 3.95) % 3.95;                              // the S01 package used T = 3.95
                    Assert.AreEqual(3.95 - beat, m, 0.003, g.id + " E1 = previous − 0.769 (mod T)");
                }
            }
        }

        [Test]
        public void L08_GreenWave_NonStopWalkWindow_ReverseWave_NeedsPocketStops()
        {
            // conservative occupancy model: the capsule + skin spans the gate for 2.8 m; jaws/slot unsafe [1.00, 2.76], ceiling (standing) [1.2246, 2.44]
            double l = NonStopFraction(true, L.WalkSpeed), e = NonStopFraction(false, L.WalkSpeed);
            Assert.AreEqual(0.444, l, 0.01, "L: 44 % of start times (1.76 s per 3.96 s) clear all six gates non-stop at 6.5 m/s");
            Assert.AreEqual(0.0, e, Eps, "E1: no constant-speed run clears all six gates");
            Assert.Less(NonStopFraction(true, L.SprintSpeed), l, "a sprinter outruns the green wave");
        }

        static double NonStopFraction(bool green, double v)
        {
            double T = L.CycleSeconds;
            int ok = 0, n = 1980;
            for (int i = 0; i < n; i++)
            {
                double t0 = 20.0 + i * T / n;
                bool pass = true;
                foreach (var g in L.Gates)
                {
                    double d = L.StepSeconds(green ? g.delayGreenWave : g.delayReverseWave);
                    double a = t0 + (g.z - 1.4) / v, b = t0 + (g.z + 1.4) / v;
                    double lo = g.IsCeiling ? L.CeilingStandUnsafeStart : L.JawUnsafeStart;
                    double hi = g.IsCeiling ? L.CeilingStandUnsafeEnd : L.JawUnsafeEnd;
                    for (int c = 0; c < 40 && pass; c++)
                        if (d + c * T + lo < b && d + c * T + hi > a) pass = false;
                    if (!pass) break;
                }
                if (pass) ok++;
            }
            return (double)ok / n;
        }

        [Test]
        public void L09_SlideArithmetic_MarkersAndRunOut()
        {
            double walkSlide = L.SlideEntrySpeed(L.WalkSpeed), sprintSlide = L.SlideEntrySpeed(L.SprintSpeed);
            Assert.AreEqual(8.45, walkSlide, 1e-9);
            Assert.AreEqual(11.7, sprintSlide, 1e-9);
            Assert.AreEqual(5.692, L.SlideDistance(walkSlide), 0.005);
            Assert.AreEqual(7.882, L.SlideDistance(sprintSlide), 0.005);
            Assert.Greater(L.SlideExitSpeed(walkSlide), 3.0, "slideExitSpeed 3: the slide ends by its 1.0 s timeout");
            Assert.AreEqual(0.165, L.PostureEaseSeconds(2.0, 0.9), 1e-3);
            // G4 slot: front face 18.0, underside 1.15 → latest sprint-slide start 16.03; marker 15.4 is earlier
            double g4 = L.LatestSlideStartZ(18.0, L.SlotBottom, sprintSlide);
            Assert.AreEqual(16.035, g4, 0.005);
            Assert.LessOrEqual(L.SlotSlideMarkerZ, g4);
            // C1: front face 23.0, underside 1.60 → latest 21.825; the "be low" line ends at 21.8
            double c1 = L.LatestSlideStartZ(23.0, L.CeilingDwellUnderside, sprintSlide);
            Assert.AreEqual(21.825, c1, 0.005);
            Assert.LessOrEqual(L.CeilingLowMarkerZ + 0.1, c1 + Eps);
            // the longest slide from either marker ends before the module exit
            Assert.Less(L.CeilingLowMarkerZ + L.SlideDistance(sprintSlide), L.ModuleLength);
        }

        [Test]
        public void L10_HazardSoloFixture_GatesOnTheDeck_StartOutsideEveryFootprint()
        {
            var jaws = L.SoloEnvelope(L.SoloJaws, L.SoloJawX);
            var ceil = L.SoloEnvelope(L.SoloCeiling, L.SoloCeilingX);
            Assert.IsFalse(jaws.Overlaps(ceil, 0.0), "solo gates apart");
            foreach (var e in new[] { jaws, ceil })
            {
                Assert.GreaterOrEqual(e.MinX, -L.SoloDeckHalf);
                Assert.LessOrEqual(e.MaxX, L.SoloDeckHalf);
                foreach (var b in L.SoloStaticBoxes())
                    if (b.id != "H09.SOLO.Deck") Assert.IsFalse(b.Overlaps(e, 0.0), b.id + " vs " + e.id);
            }
            // SoloStand world (0,0,18.5) = solo-local z −5.5
            Assert.IsFalse(L.GateFootprint(L.SoloJaws).DiscTouchesXZ(0 - L.SoloJawX, -5.5, L.Radius));
            Assert.IsFalse(L.GateFootprint(L.SoloCeiling).DiscTouchesXZ(0 - L.SoloCeilingX, -5.5, L.Radius));
            Assert.AreEqual(12.0, 2 * L.SoloDeckHalf, Eps, "design 04: 12 × 12 m deck");
            Assert.AreEqual(3.0, L.SoloBackstopHeight, Eps, "design 04: 3 m backstop");
            Assert.Greater(L.SoloRailHeight, L.JumpHeight + L.StepOffset + 0.25, "solo rails (2.0 m) are not jumpable: V2 reach 1.7 m");
            foreach (var b in L.SoloStaticBoxes())
                if (b.id.StartsWith("H09.SOLO.Rail")) Assert.AreEqual(L.SoloRailHeight, b.MaxY, Eps, b.id + " top");
        }
    }
}
