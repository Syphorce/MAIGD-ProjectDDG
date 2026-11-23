using System.Text;
using NUnit.Framework;
using DeathDebt.Experimental.CourseKit.Hazards;
using DeathDebt.Experimental.CourseKit.Lep003Editor;
using L = DeathDebt.Experimental.CourseKit.Lep003Editor.Exp03FractureBridgeLayout;

namespace DeathDebt.Experimental.CourseKit.Tests
{
    /// <summary>
    /// TNC-LEP-003 S04 EXP-03 — pure layout arithmetic for the M09 Movement_V2 relayout. No scene, no Unity objects:
    /// the layout table (the builder's single source of coordinates) is checked against H15 constraints K1–K9 (S03_H15 REPORT
    /// §2) and the "cannot skip" proof uses the H15 package's own <see cref="CrumbleReach.MinTileContacts"/> on the core.
    /// </summary>
    [Category("LEP003_S04_EXP03")]
    public class Exp03FractureBridgeLayoutTests
    {
        static readonly CrumbleMotorModel M = CrumbleMotorModel.MovementV2;

        [Test]
        public void EXP03_L01_AllConstraints_K1toK9_Frame_Backstop_Pass()
        {
            var report = new StringBuilder();
            var failures = L.CheckConstraints(report);
            TestContext.WriteLine(report.ToString());
            TestContext.WriteLine(L.ManifestTable());
            Assert.IsEmpty(failures, string.Join("\n", failures));
        }

        [Test]
        public void EXP03_L02_ReachNumbers_MatchTheH15Report()
        {
            var r = L.Reaches();
            Assert.AreEqual(4.86, r[0].reach, 0.01, "walk centre");
            Assert.AreEqual(6.73, r[1].reach, 0.01, "sprint centre");
            Assert.AreEqual(8.76, r[2].reach, 0.01, "slide-jump centre");
            Assert.AreEqual(8.21, r[3].reach, 0.01, "sprint worst case");
            Assert.AreEqual(10.72, r[4].reach, 0.01, "slide-jump worst case");
        }

        /// <summary>The core cannot be skipped: CrumbleReach.MinTileContacts on the core's 1-D route.</summary>
        [Test]
        public void EXP03_L03_Core_MinTileContacts_1D_4_4_4_4_2()
        {
            var route = L.CoreRoute1D();
            Assert.AreEqual(6, route.Length, "solid start + 4 tiles + solid end");
            var r = L.Reaches();
            int[] expected = { 4, 4, 4, 4, 2 };
            for (int i = 0; i < r.Length; i++)
                Assert.AreEqual(expected[i], CrumbleReach.MinTileContacts(route, r[i].reach), r[i].name);
            Assert.AreEqual(-1, CrumbleReach.MinTileContacts(route, 0.0, 0.6), "no route without jumping (gaps 3.0 m)");
            // the whole core can never be cleared in one jump: solid to solid = 27 m
            Assert.AreEqual(27.0, route[route.Length - 1].start - route[0].end, 1e-6);
        }

        /// <summary>Same proof in plan (2-D), including every other surface of the bay (entry pad, finale tiles, P2): no
        /// diagonal or cross-segment shortcut lowers the core count.</summary>
        [Test]
        public void EXP03_L04_Core_MinTileContacts_2D_NoCrossSegmentShortcut()
        {
            var r = L.Reaches();
            int[] expected = { 4, 4, 4, 4, 2 };
            for (int i = 0; i < r.Length; i++)
                Assert.AreEqual(expected[i], L.CoreMinContacts2D(r[i].reach), r[i].name);
        }

        [Test]
        public void EXP03_L05_Finale_And_WholeModule_Contacts()
        {
            var r = L.Reaches();
            int[] finale = { 2, 2, 2, 2, 1 };    // setup-grade 2-tile turn segment (K3 applies to cores only)
            int[] whole = { 6, 6, 6, 6, 3 };
            for (int i = 0; i < r.Length; i++)
            {
                Assert.AreEqual(finale[i], CrumbleReach.MinTileContacts(L.FinaleRoute1D(), r[i].reach), "finale " + r[i].name);
                Assert.AreEqual(whole[i], L.ModuleMinContacts2D(r[i].reach), "whole module " + r[i].name);
            }
        }

        [Test]
        public void EXP03_L06_TilesMatchTheCrumblewalkGeneratorFormula()
        {
            // CourseCrumblewalk.GenerateStraightLayout: tile i top centre at gap + L/2 + i·(L + gap) from the group origin
            var core = L.TilesOf(L.GroupCore);
            Assert.AreEqual(4, core.Length);
            for (int i = 0; i < core.Length; i++)
            {
                Assert.AreEqual(L.CoreAxisX, core[i].CX, 1e-9);
                Assert.AreEqual(L.CoreTakeoffZ + 3.0 + 1.5 + 6.0 * i, core[i].CZ, 1e-9, core[i].id);
                Assert.AreEqual(2.0, core[i].SX, 1e-9); Assert.AreEqual(3.0, core[i].SZ, 1e-9);
            }
            var fin = L.TilesOf(L.GroupFinale);
            Assert.AreEqual(2, fin.Length);
            for (int i = 0; i < fin.Length; i++)
            {
                Assert.AreEqual(L.FinaleTakeoffX + 4.5 + 6.0 * i, fin[i].CX, 1e-9, fin[i].id);
                Assert.AreEqual(L.FinaleAxisZ, fin[i].CZ, 1e-9);
                Assert.AreEqual(3.0, fin[i].SX, 1e-9); Assert.AreEqual(2.0, fin[i].SZ, 1e-9);
            }
            Assert.AreEqual(L.CrackLearning, core[0].crack, 1e-9, "C1 learning tile (TEMP)");
            for (int i = 1; i < core.Length; i++) Assert.AreEqual(L.CrackStandard, core[i].crack, 1e-9);
        }

        [Test]
        public void EXP03_L07_FitsTheBay_No46mVariant_ApronClosed()
        {
            var b = L.Bounds;
            Assert.LessOrEqual(b.z1 - b.z0, 40.0 + 1e-9, "module length ≤ 40 m (the S01 J140 variant was ~46 m)");
            Assert.LessOrEqual(b.x1 - b.x0, 30.0 + 1e-9, "module width ≤ 30 m");
            var north = L.Walls()[2];
            Assert.AreEqual("M09.W.North", north.id);
            Assert.AreEqual(-15.0, north.x0, 1e-9); Assert.AreEqual(15.0, north.x1, 1e-9);
            Assert.Greater(north.Top, M.jumpHeight + 0.3, "the backstop cannot be jumped: the 4 m exit apron is never reached");
            Assert.AreEqual(L.EntrySocket.x, 0.0, 1e-9); Assert.AreEqual(L.EntrySocket.z, 0.0, 1e-9);
        }

        [Test]
        public void EXP03_L08_WalkIsSufficient_SprintOvershootsTiles()
        {
            double near, far;
            CrumbleReach.WalkLandingWindow(L.Gap, M, out near, out far);
            Assert.AreEqual(1.06, near, 0.01); Assert.AreEqual(1.86, far, 0.01);
            Assert.GreaterOrEqual(near, 0.35); Assert.LessOrEqual(far, L.TileLength);
            Assert.Less(CrumbleReach.MaxWalkDwell(L.TileLength, L.Gap, M), L.CrackStandard - 0.1, "K9");
            double sprintLanding = CrumbleReach.CentreFlight(M.sprintSpeed, M.jumpHeight, M.gravity) - L.Gap;
            Assert.Greater(sprintLanding, L.TileLength, "sprint from the edge lands past a 3.0 m tile: a risk, not a shortcut");
        }

        /// <summary>QA S04/S05 minor 1: checkpoint gates ≥ 2.0 m deep along the arrival direction; span (depth + capsule
        /// diameter) longer than one walking frame step on a 3 fps Editor frame (6.5 × 1/3 = 2.17 m). Sprint coverage is reported.</summary>
        [Test]
        public void EXP03_L09_CheckpointGates_DeepEnough_SpanExceedsWalkingFrameStep()
        {
            double walkStep = M.walkSpeed * L.SlowFrameDt, sprintStep = M.sprintSpeed * L.SlowFrameDt;
            Assert.AreEqual(2.17, walkStep, 0.01);
            var gates = L.GateDepths();
            Assert.AreEqual(3, gates.Length);
            foreach (var g in gates)
            {
                double span = g.depth + 2 * L.CapsuleRadius;
                TestContext.WriteLine(g.id + ": depth " + g.depth + " m, span " + span + " m, walk step " + walkStep.ToString("0.00") +
                                      ", sprint step " + sprintStep.ToString("0.00") + (span > sprintStep ? " (sprint-safe)" : " (sprint can skip on a 3 fps frame)"));
                Assert.GreaterOrEqual(g.depth, L.MinGateDepth - 1e-9, g.id + " depth");
                Assert.Greater(span, walkStep, g.id + " span vs walking frame step");
            }
            // the CP.03 gate and the exit zone do not overlap, and RP.03 stays outside both (K7/F5)
            Assert.LessOrEqual(L.GateCP03.x1, L.ExitZone.x0 + 1e-9, "CP.03 gate ends where the exit zone begins");
            Assert.Greater(L.RP03.x - L.CapsuleRadius, L.GateCP03.x1, "RP.03 capsule outside the CP.03 gate");
            Assert.Less(L.RP03.z + L.CapsuleRadius, L.ExitZone.z0, "RP.03 capsule outside the exit zone");
        }
    }
}
