using System;
using System.Collections.Generic;
using NUnit.Framework;
using DeathDebt.Experimental.CourseKit.Hazards;

namespace DeathDebt.Experimental.CourseKit.Tests
{
    /// <summary>
    /// TNC-LEP-003 S03 H10 Pulse Floor — engine-free logic (grid, safe-route rules, deterministic schedule, push solver).
    /// Expected values come from the requirements (EXP-01 README §6, tuning table, Rev 3.1 work order Gate 3, design 04 §2.2,
    /// brief Movement_V2 facts) and hand arithmetic noted next to each assert, not from reading the implementation.
    /// All timings use dt = 0.02 s (project fixed step) so every boundary is a whole tick.
    /// </summary>
    [TestFixture, Category("LEP003_H10")]
    public class PulseFloorLogicTests
    {
        const double Dt = 0.02;
        static readonly string[] Cover = { "D1", "E3" };   // EXP-01 M07 pylons
        static readonly string[] Shadow = { "A4", "A5", "A6", "B3", "B4", "B5", "C2", "C3", "D6", "E4" };   // EXP-01 README §3

        static PulseFloorGrid Grid(PulseFloorPattern p, params string[] blocked)
        {
            string err;
            var g = PulseFloorGrid.Create(p, 6, 5, 2.0, blocked, null, out err);
            Assert.IsNotNull(g, err);
            return g;
        }

        static PulseFloorGrid Rows(params string[] rows)
        {
            string err;
            var g = PulseFloorGrid.FromRows(rows, 2.0, out err);
            Assert.IsNotNull(g, err);
            return g;
        }

        // L1 package defaults with Warning raised to 1.0 s (REPORT): P 1.0, W 1.0, A 0.8, C 1.2, S 2.4, R 3.6, first 2.0
        static PulseFloorTimings L1T() { return PulseFloorTimings.FromSeconds(1.0, 1.0, 0.8, 1.2, 2.4, 3.6, 2.0, Dt); }
        static PulseFloorTimings E1T() { return PulseFloorTimings.FromSeconds(1.0, 1.0, 0.8, 1.2, 2.0, 4.0, 2.0, Dt); }

        static PulseFloorHitGeometry Hit(bool light = false, double margin = 0.1)
        {
            return new PulseFloorHitGeometry { slabHeight = 0.3, seamInset = 0.1, landingDepth = 3.0, lightSeverity = light, pushDamping = 3.0, pushMaxSpeed = 8.0, pushMargin = margin };
        }

        [Test]
        public void PieceDefaultPushMargin_0_2_StillFitsTheLightPushReach()
        {
            // Piece default pushClearanceMargin 0.2 (S03 H10_02 fix). Hand worst case: edge column, capsule at x = −6.15; the G1 slab
            // ends at −4.1 (inset), so the clear point is −4.1 + 0.35 + 0.2 = −3.55 ⇒ 2.60 m (offline sampling: 2.616 m).
            // Reach at 8 m/s fading 3 /s with the motor's 0.05 m/s cut-off: (8 − 0.05) / 3 = 2.65 m.
            double reach = PulseFloorRules.PushDistance(8.0, 3.0);
            foreach (var p in new[] { PulseFloorPattern.L1_Stripes, PulseFloorPattern.E1_Diagonal })
                foreach (var blocked in new[] { new string[0], Cover })
                {
                    double worst = PulseFloorRules.WorstPushDistance(Grid(p, blocked), Hit(true, 0.2), PulseFloorAssumptions.MovementV2);
                    Assert.That(worst, Is.InRange(0.0, reach), p + " cover=" + blocked.Length);
                    var e = new List<string>();
                    Assert.IsTrue(PulseFloorRules.Validate(Grid(p, blocked), p == PulseFloorPattern.L1_Stripes ? L1T() : E1T(), Hit(true, 0.2),
                                                           PulseFloorAssumptions.MovementV2, e, null), string.Join("; ", e.ToArray()));
                }
            var geo = new PulseFloorPushSolver.Geometry { inset = 0.1, radius = 0.35, margin = 0.2, landingDepth = 3.0 };
            Assert.AreEqual(2.6, PulseFloorPushSolver.Solve(Grid(PulseFloorPattern.L1_Stripes), 0, -6.15, 5.0, geo).distance, 1e-3);
            // H10_02 start (1, 2): the clear point is at x ≥ 1.9 + 0.55 = 2.45 (1.45 m sideways; the old margin gave 2.35)
            Assert.GreaterOrEqual(1.0 + PulseFloorPushSolver.Solve(Grid(PulseFloorPattern.L1_Stripes), 0, 1.0, 2.0, geo).dx, 2.45 - 1e-3);
        }

        static PulseFloorSchedule Sched(int seed, PulseFloorTimings t, PulseFloorOrder o = PulseFloorOrder.SeededPermutationPerCycle)
        {
            var s = new PulseFloorSchedule(3, o);
            s.Reset(seed, t);
            return s;
        }

        // ---------------- grid and patterns ----------------

        [Test]
        public void Patterns_MatchThePackageManifestGroups()
        {
            var l1 = Grid(PulseFloorPattern.L1_Stripes);
            var e1 = Grid(PulseFloorPattern.E1_Diagonal);
            // Placement_Manifest_DRAFT.csv rows (G1 = index 0)
            Assert.AreEqual(0, G(l1, "A1")); Assert.AreEqual(1, G(l1, "A2")); Assert.AreEqual(2, G(l1, "A3")); Assert.AreEqual(0, G(l1, "C4"));
            Assert.AreEqual(2, G(e1, "B1")); Assert.AreEqual(0, G(e1, "B2")); Assert.AreEqual(1, G(e1, "C1"));
            Assert.AreEqual(1, G(e1, "D2")); Assert.AreEqual(2, G(e1, "E1")); Assert.AreEqual(1, G(e1, "E6"));
            var cov = Grid(PulseFloorPattern.L1_Stripes, Cover);
            Assert.AreEqual(PulseFloorGrid.Blocked, G(cov, "D1"));
            Assert.AreEqual(PulseFloorGrid.Blocked, G(cov, "E3"));
        }

        static int G(PulseFloorGrid g, string cell) { int r, c; Assert.IsTrue(PulseFloorGrid.TryParseCell(cell, out r, out c)); return g.GroupOf(r, c); }

        [Test]
        public void CellNames_RoundTrip_AndCentres()
        {
            int r, c;
            Assert.IsTrue(PulseFloorGrid.TryParseCell("c4", out r, out c));
            Assert.AreEqual(2, r); Assert.AreEqual(3, c);
            Assert.AreEqual("C4", PulseFloorGrid.CellName(2, 3));
            Assert.IsFalse(PulseFloorGrid.TryParseCell("4C", out r, out c));
            var g = Grid(PulseFloorPattern.L1_Stripes);
            double x, z;
            g.CellCenter(0, 0, out x, out z);   // A1 = manifest (-5, 4) with grid origin at module z = 3
            Assert.AreEqual(-5.0, x, 1e-9); Assert.AreEqual(1.0, z, 1e-9);
            Assert.IsTrue(g.TryCellAt(1.0, 5.0, out r, out c)); Assert.AreEqual("C4", PulseFloorGrid.CellName(r, c));
            Assert.IsFalse(g.TryCellAt(0.0, -0.5, out r, out c), "entry landing is not a cell");
        }

        [Test]
        public void InvalidInput_IsRefusedWithAReason()
        {
            string err;
            Assert.IsNull(PulseFloorGrid.Create(PulseFloorPattern.L1_Stripes, 6, 5, 2.0, new[] { "Z9" }, null, out err)); StringAssert.Contains("Z9", err);
            Assert.IsNull(PulseFloorGrid.FromRows(new[] { "121", "12" }, 2.0, out err)); StringAssert.Contains("columns", err);
            Assert.IsNull(PulseFloorGrid.FromRows(new[] { "111", "111" }, 2.0, out err)); StringAssert.Contains("2 groups", err);
            Assert.IsNull(PulseFloorGrid.FromRows(new[] { "131", "131" }, 2.0, out err)); StringAssert.Contains("G2", err);
        }

        // ---------------- SR-1 safe routes ----------------

        [Test]
        public void L1_AndE1_PassSafeRouteRules_WithAndWithoutCover()
        {
            foreach (var p in new[] { PulseFloorPattern.L1_Stripes, PulseFloorPattern.E1_Diagonal })
                foreach (var blocked in new[] { new string[0], Cover })
                {
                    var g = Grid(p, blocked);
                    for (int grp = 0; grp < 3; grp++)
                    {
                        var rep = PulseFloorRoutes.Analyse(g, grp);
                        Assert.IsTrue(rep.corridor, p + " cover=" + blocked.Length + " G" + (grp + 1) + ": corridor");
                        Assert.IsEmpty(rep.cellsWithoutEscape, p + " G" + (grp + 1) + ": escape");
                    }
                }
        }

        [Test]
        public void L1_HasNoPockets_E1WithCover_HasPockets_AndNeedsTheQuietWindow()
        {
            for (int grp = 0; grp < 3; grp++) Assert.IsEmpty(PulseFloorRoutes.Analyse(Grid(PulseFloorPattern.L1_Stripes, Cover), grp).strandedCells);
            // E1 + pylons D1/E3: while G1 is hot, B1 C1 C2 D2 D3 are enclosed by G1 tiles, the pylons and the side (hand-traced plan)
            var e1 = Grid(PulseFloorPattern.E1_Diagonal, Cover);
            CollectionAssert.AreEquivalent(new[] { "B1", "C1", "C2", "D2", "D3" }, PulseFloorRoutes.Analyse(e1, 0).strandedCells);

            var errors = new List<string>(); var notes = new List<string>();
            Assert.IsTrue(PulseFloorRules.Validate(e1, E1T(), Hit(), PulseFloorAssumptions.MovementV2, errors, notes), string.Join("\n", errors.ToArray()));
            Assert.IsTrue(notes.Exists(n => n.StartsWith("SR-1c")), "pockets reported as a note");
            // rest 0: quiet window per cycle = 2.0 − 1.0 − 0.8 = 0.2 s < 0.25 + 10 / 6.5 = 1.79 s ⇒ SR-5 error
            var t = PulseFloorTimings.FromSeconds(1.0, 1.0, 0.8, 1.2, 2.0, 0.0, 2.0, Dt);
            errors.Clear();
            Assert.IsFalse(PulseFloorRules.Validate(e1, t, Hit(), PulseFloorAssumptions.MovementV2, errors, null));
            Assert.IsTrue(errors.Exists(e => e.StartsWith("SR-5")), string.Join("\n", errors.ToArray()));
        }

        [Test]
        public void BrokenPatterns_FailLoudly()
        {
            // a full hot row cuts the floor in two (AC-H10-05 negative test)
            var row = Rows("232", "111", "232");
            Assert.IsFalse(PulseFloorRoutes.Analyse(row, 0).corridor);
            var errors = new List<string>();
            Assert.IsFalse(PulseFloorRules.Validate(row, L1T(), Hit(), PulseFloorAssumptions.MovementV2, errors, null));
            Assert.IsTrue(errors.Exists(e => e.StartsWith("SR-1a")));
            // B3 enclosed by its own group: no escape neighbour
            var trap = Rows("23132", "31113", "23132");
            var rep = PulseFloorRoutes.Analyse(trap, 0);
            Assert.IsTrue(rep.corridor);
            CollectionAssert.AreEqual(new[] { "B3" }, rep.cellsWithoutEscape);
            errors.Clear();
            Assert.IsFalse(PulseFloorRules.Validate(trap, L1T(), Hit(), PulseFloorAssumptions.MovementV2, errors, null));
            Assert.IsTrue(errors.Exists(e => e.StartsWith("SR-1b")));
        }

        [Test]
        public void ShadowTiles_AtLeastTwoStaySafe_WhicheverGroupIsHot()
        {
            // EXP-01 README §7.3: "for every group in both patterns, at least 2 shadow tiles are non-hot"
            Assert.GreaterOrEqual(PulseFloorRoutes.MinSafeAmong(Grid(PulseFloorPattern.L1_Stripes, Cover), Shadow), 2);
            Assert.GreaterOrEqual(PulseFloorRoutes.MinSafeAmong(Grid(PulseFloorPattern.E1_Diagonal, Cover), Shadow), 2);
            Assert.AreEqual(0, PulseFloorRoutes.MinSafeAmong(Grid(PulseFloorPattern.L1_Stripes), new[] { "A1", "B1" }), "one column of G1 only");
        }

        // ---------------- timing rules ----------------

        [Test]
        public void FairnessArithmetic_MatchesTheHandNumbers()
        {
            // V2 jump: apex 1.4 m, g 20 ⇒ feet above 0.3 m for 2·sqrt(2·1.1/20) = 0.6633 s
            Assert.AreEqual(0.6633, PulseFloorRules.TimeAboveHeight(1.4, 0.3, 20), 1e-4);
            // SR-3: 0.25 + (2.0 + 0.35 − 0.1) / 6.5 + 0.2 = 0.7962 s
            Assert.AreEqual(0.7962, PulseFloorRules.MinWarningSeconds(2.0, PulseFloorAssumptions.MovementV2, 0.1), 1e-4);
            // push: 8 m/s fading at 3 /s with the motor's 0.05 m/s cut-off ⇒ (8 − 0.05) / 3 = 2.65 m
            Assert.AreEqual(2.65, PulseFloorRules.PushDistance(8, 3), 1e-9);
            Assert.AreEqual(1.35 * 3 + 0.05, PulseFloorRules.PushSpeedFor(1.35, 3), 1e-9);
            // quiet window per cycle, L1: 2.4 + 3.6 − 1.0 − 0.8 = 4.2 s
            Assert.AreEqual(4.2, PulseFloorRules.CycleQuietSeconds(L1T(), Dt), 1e-9);
        }

        [Test]
        public void DefaultConfigurations_Validate_BothSeverities()
        {
            foreach (bool light in new[] { false, true })
            {
                var e = new List<string>();
                Assert.IsTrue(PulseFloorRules.Validate(Grid(PulseFloorPattern.L1_Stripes), L1T(), Hit(light), PulseFloorAssumptions.MovementV2, e, null), "L1 " + string.Join("; ", e.ToArray()));
                Assert.IsTrue(PulseFloorRules.Validate(Grid(PulseFloorPattern.L1_Stripes, Cover), L1T(), Hit(light), PulseFloorAssumptions.MovementV2, e, null), "L1+cover " + string.Join("; ", e.ToArray()));
                Assert.IsTrue(PulseFloorRules.Validate(Grid(PulseFloorPattern.E1_Diagonal), E1T(), Hit(light), PulseFloorAssumptions.MovementV2, e, null), "E1 " + string.Join("; ", e.ToArray()));
                Assert.IsTrue(PulseFloorRules.Validate(Grid(PulseFloorPattern.E1_Diagonal, Cover), E1T(), Hit(light), PulseFloorAssumptions.MovementV2, e, null), "E1+cover " + string.Join("; ", e.ToArray()));
            }
        }

        [Test]
        public void TimingRuleViolations_AreErrors()
        {
            var g = Grid(PulseFloorPattern.L1_Stripes);
            Assert.That(Errors(g, PulseFloorTimings.FromSeconds(1.0, 1.0, 0.8, 1.2, 1.6, 3.6, 2.0, Dt)), Has.Some.StartsWith("SR-2"), "stride 1.6 < W + A 1.8");
            Assert.That(Errors(g, PulseFloorTimings.FromSeconds(1.0, 0.6, 0.8, 1.2, 2.4, 3.6, 2.0, Dt)), Has.Some.StartsWith("SR-3"), "warning 0.6 < 0.796");
            Assert.That(Errors(g, PulseFloorTimings.FromSeconds(1.0, 1.0, 0.6, 1.2, 2.4, 3.6, 2.0, Dt)), Has.Some.StartsWith("SR-4"), "active 0.6 < 0.683");
            Assert.That(Errors(g, PulseFloorTimings.FromSeconds(2.0, 1.0, 0.8, 3.0, 1.8, 0.0, 2.0, Dt)), Has.Some.StartsWith("Reuse"), "2·1.8 + 0 < 6.8");
        }

        static List<string> Errors(PulseFloorGrid g, PulseFloorTimings t)
        {
            var e = new List<string>();
            PulseFloorRules.Validate(g, t, Hit(), PulseFloorAssumptions.MovementV2, e, null);
            return e;
        }

        // ---------------- deterministic schedule ----------------

        [Test]
        public void SameSeed_SameOrder_EveryCycleIsAPermutation_NoBackToBack()
        {
            for (int seed = 1; seed <= 500; seed++)
            {
                var a = Sched(seed, L1T());
                var b = Sched(seed, L1T());
                int[] prev = null;
                for (int cyc = 0; cyc < 50; cyc++)
                {
                    var o = a.OrderForCycle(cyc);
                    CollectionAssert.AreEqual(o, b.OrderForCycle(cyc), "seed " + seed + " cycle " + cyc);
                    CollectionAssert.AreEquivalent(new[] { 0, 1, 2 }, o, "permutation");
                    if (prev != null) Assert.AreNotEqual(prev[2], o[0], "back-to-back repeat seed " + seed + " cycle " + cyc);
                    prev = o;
                }
            }
            bool differs = false;
            var s1 = Sched(1, L1T()); var s2 = Sched(2, L1T());
            for (int c = 0; c < 20 && !differs; c++) differs = string.Join(",", s1.OrderForCycle(c)) != string.Join(",", s2.OrderForCycle(c));
            Assert.IsTrue(differs, "seed 1 and seed 2 differ somewhere in 20 cycles");
        }

        [Test]
        public void Phases_FollowTheTimings_InWholeTicks()
        {
            var t = L1T();   // P 50, W 50, A 40, C 60, S 120, R 180, first 100 ticks
            var s = Sched(7, t);
            var ev = new List<PulseFloorEvent>();
            for (int i = 0; i < 400; i++) s.Advance(ev);
            int g0 = s.OrderForCycle(0)[0];
            var first = ev.FindAll(e => e.serial == ev[0].serial);
            Assert.AreEqual(5, first.Count, "Preview, Warning, Active, Cooldown, Idle");
            Assert.AreEqual(g0, first[0].group);
            Assert.AreEqual(PulseFloorPhase.Preview, first[0].phase); Assert.AreEqual(100, first[0].tick);
            Assert.AreEqual(PulseFloorPhase.Warning, first[1].phase); Assert.AreEqual(150, first[1].tick);
            Assert.AreEqual(PulseFloorPhase.Active, first[2].phase); Assert.AreEqual(200, first[2].tick);
            Assert.AreEqual(PulseFloorPhase.Cooldown, first[3].phase); Assert.AreEqual(240, first[3].tick);
            Assert.AreEqual(PulseFloorPhase.Idle, first[4].phase); Assert.AreEqual(300, first[4].tick);
            var second = ev.Find(e => e.phase == PulseFloorPhase.Preview && e.serial != ev[0].serial);
            Assert.AreEqual(220, second.tick, "next step one stride later");
            Assert.AreEqual(s.OrderForCycle(0)[1], second.group);
        }

        [Test]
        public void NeverTwoHotGroups_NoGroupTwiceLive_NoDeferral_ThirtyCycles()
        {
            foreach (var t in new[] { L1T(), E1T(), PulseFloorTimings.FromSeconds(0.5, 0.8, 0.7, 1.2, 1.6, 0.4, 1.0, Dt) })
                for (int seed = 1; seed <= 8; seed++)
                {
                    var s = Sched(seed, t);
                    int cycleTicks = 3 * t.stride + t.rest;
                    for (int i = 0; i < 30 * cycleTicks; i++)
                    {
                        s.Advance(null);
                        Assert.LessOrEqual(s.HotGroupCount(), 1, "SR-2 at tick " + s.Tick);
                        var seen = new HashSet<int>();
                        foreach (var a in s.Live) Assert.IsTrue(seen.Add(a.group), "group live twice at tick " + s.Tick);
                    }
                    Assert.AreEqual(0, s.DeferredTicks, "validated timings never wait for the guard");
                    Assert.GreaterOrEqual(s.CycleIndex, 29);
                }
        }

        [Test]
        public void Reset_ReturnsToPhaseZero_SameOrder_SerialKeepsIncreasing()
        {
            var s = Sched(42, L1T());
            var order0 = s.OrderForCycle(0);
            for (int i = 0; i < 1000; i++) s.Advance(null);
            long serial = s.Serial;
            Assert.Greater(serial, 0);
            s.Reset(42, L1T());
            Assert.AreEqual(0, s.Tick); Assert.AreEqual(0, s.CycleIndex); Assert.AreEqual(0, s.Live.Count);
            CollectionAssert.AreEqual(order0, s.OrderForCycle(0));
            for (int i = 0; i < 100; i++) s.Advance(null);
            Assert.AreEqual(serial + 1, s.Serial, "first activation after reset gets the next serial, never an old one");
        }

        [Test]
        public void Trigger_StartsTheNextGroupNow_RefusedWhileItWouldOverlapAHotGroup()
        {
            var t = L1T();
            var s = Sched(3, t);
            var ev = new List<PulseFloorEvent>();
            for (int i = 0; i < 10; i++) s.Advance(null);
            int expected = s.PeekNextGroup();
            string why;
            Assert.IsTrue(s.TryTrigger(ev, out why), why);
            Assert.AreEqual(1, ev.Count);
            Assert.AreEqual(PulseFloorPhase.Preview, ev[0].phase);
            Assert.AreEqual(10, ev[0].tick, "starts at the current tick");
            Assert.AreEqual(expected, ev[0].group);
            // the next group would reach Warning at 10 + 50 but this one is hot until 10 + 140 ⇒ refused
            Assert.IsFalse(s.TryTrigger(ev, out why));
            StringAssert.Contains("SR-2", why);
            // legal again once now + Preview ≥ ActiveEnd: tick ≥ 150 − 50 = 100
            while (s.Tick < 99) s.Advance(null);
            Assert.IsFalse(s.TryTrigger(ev, out why), "tick 99: one tick short");
            s.Advance(null);
            if (s.Live.Count < 2) Assert.IsTrue(s.TryTrigger(ev, out why), why);   // (the auto schedule may have started it at its stride)
            Assert.LessOrEqual(s.HotGroupCount(), 1);
        }

        [Test]
        public void ManualMode_NothingStartsUntilTriggered_StepReportsNothing()
        {
            var s = Sched(5, L1T());
            s.AutoRun = false;
            for (int i = 0; i < 2000; i++) s.Advance(null);
            Assert.AreEqual(0, s.StepsStarted);
            Assert.AreEqual(0, s.AdvanceToNextBoundary(null, 1000));
            string why;
            Assert.IsTrue(s.TryTrigger(null, out why));
            for (int i = 0; i < 2000; i++) s.Advance(null);
            Assert.AreEqual(1, s.StepsStarted, "one trigger = one group");
        }

        [Test]
        public void Step_AdvancesExactlyToTheNextBoundary()
        {
            var s = Sched(9, L1T());
            var ev = new List<PulseFloorEvent>();
            Assert.AreEqual(100, s.AdvanceToNextBoundary(ev, 10000), "first-cycle delay 2.0 s");
            int g = ev[0].group;
            Assert.AreEqual(PulseFloorPhase.Preview, s.GroupPhase(g));
            Assert.AreEqual(50, s.AdvanceToNextBoundary(ev, 10000)); Assert.AreEqual(PulseFloorPhase.Warning, s.GroupPhase(g));
            Assert.AreEqual(50, s.AdvanceToNextBoundary(ev, 10000)); Assert.AreEqual(PulseFloorPhase.Active, s.GroupPhase(g));
            Assert.AreEqual(20, s.AdvanceToNextBoundary(ev, 10000), "next group's Preview at stride 120 comes before this Active ends");
            Assert.AreEqual(20, s.AdvanceToNextBoundary(ev, 10000)); Assert.AreEqual(PulseFloorPhase.Cooldown, s.GroupPhase(g));
            // tick 240: the second group (started 220) reaches Warning at 270 ⇒ 30 ticks; this Cooldown ends at 300
            Assert.AreEqual(30, s.TicksToNextBoundary(), "remaining reported in ticks");
        }

        [Test]
        public void SetTimings_AppliesFromTheNextStart_RunningActivationUnchanged()
        {
            var s = Sched(11, L1T());
            for (int i = 0; i < 101; i++) s.Advance(null);
            var a0 = s.Live[0];
            s.SetTimings(PulseFloorTimings.FromSeconds(1.5, 1.2, 0.9, 1.5, 2.6, 3.0, 2.0, Dt));
            Assert.AreEqual(a0.End, s.Live[0].End, "the running activation keeps its snapshot");
            Assert.AreEqual(a0.start + 130, s.NextStepTick, "re-timed from the last start with the new stride");
        }

        // ---------------- prediction for the cannon composition ----------------

        [Test]
        public void Forecast_MatchesBruteForceSimulation()
        {
            var s = Sched(17, E1T());
            var rnd = new Random(1234);
            for (int k = 0; k < 40; k++)
            {
                int adv = rnd.Next(0, 300);
                for (int i = 0; i < adv; i++) s.Advance(null);
                int horizon = rnd.Next(1, 400);
                var predicted = new bool[3];
                s.Forecast(horizon, false, predicted);
                var actual = new bool[3];
                var sim = s.Clone();
                for (int i = 0; i <= horizon; i++)
                {
                    int h = sim.HotGroup();
                    if (h >= 0) actual[h] = true;
                    if (i < horizon) sim.Advance(null);
                }
                CollectionAssert.AreEqual(actual, predicted, "k " + k + " tick " + s.Tick + " horizon " + horizon);
            }
        }

        [Test]
        public void QuietWindow_AfterTheCycle_IsStridePlusRestMinusWarningMinusActive()
        {
            var t = L1T();
            var s = Sched(21, t);
            int st0, len0;
            // from reset: quiet 0..149 (first Warning at 150) is too short for 151 ticks; in-cycle gaps are 120 − 90 = 30 ticks;
            // the first window ≥ 151 ticks is the rest window from 480
            Assert.IsTrue(s.NextQuietWindow(2000, out st0, out len0, 151));
            Assert.AreEqual(480, st0); Assert.AreEqual(210, len0);
            // last Active of cycle 0 ends at first 100 + 2·120 + 50 + 50 + 40 = 480; next Warning at 100 + 3·120 + 180 + 50 = 690
            while (s.Tick < 480) s.Advance(null);
            int start, len;
            Assert.IsTrue(s.NextQuietWindow(1000, out start, out len));
            Assert.AreEqual(0, start);
            Assert.AreEqual(210, len, "4.2 s = 2.4 + 3.6 − 1.0 − 0.8");
        }

        // ---------------- push solver (Light must push OFF the group) ----------------

        [Test]
        public void Push_HandComputedCases()
        {
            var g = Grid(PulseFloorPattern.L1_Stripes);
            var geo = new PulseFloorPushSolver.Geometry { inset = 0.1, radius = 0.35, margin = 0.1, landingDepth = 3.0 };
            // centre of C4 (x 1, z 5), G1 hot: nearest clear point is 1.0 − 0.1 + 0.45 = 1.35 m sideways into C3 or C5
            var p = PulseFloorPushSolver.Solve(g, 0, 1.0, 5.0, geo);
            Assert.IsTrue(p.found); Assert.AreEqual(1.35, p.distance, 1e-3); Assert.AreEqual(0.0, p.dz, 1e-6);
            // edge column, capsule at the side limit x = −6.15: into C2 past x = −4 + 0.1 + 0.45 = −3.65 ⇒ 2.5 m
            p = PulseFloorPushSolver.Solve(g, 0, -6.15, 5.0, geo);
            Assert.AreEqual(2.5, p.distance, 1e-3); Assert.AreEqual(1, p.targetCol);
        }

        [Test]
        public void Push_EveryHotPosition_ReachesAClearPoint_WithinTheLightPushReach()
        {
            double reach = PulseFloorRules.PushDistance(8.0, 3.0);
            foreach (var p in new[] { PulseFloorPattern.L1_Stripes, PulseFloorPattern.E1_Diagonal })
                foreach (var blocked in new[] { new string[0], Cover })
                {
                    var g = Grid(p, blocked);
                    double worst = PulseFloorRules.WorstPushDistance(g, Hit(true), PulseFloorAssumptions.MovementV2);
                    Assert.GreaterOrEqual(worst, 0, p + " every sample has a clear target");
                    Assert.LessOrEqual(worst, reach, p + " cover=" + blocked.Length);
                    var geo = new PulseFloorPushSolver.Geometry { inset = 0.1, radius = 0.35, margin = 0.1, landingDepth = 3.0 };
                    for (int grp = 0; grp < 3; grp++)
                        for (double x = -6.15; x <= 6.15; x += 0.41)
                            for (double z = 0.0; z <= 10.0; z += 0.37)
                            {
                                if (!PulseFloorPushSolver.Overlaps(g, grp, x, z, 0.1, 0.35)) continue;
                                var r = PulseFloorPushSolver.Solve(g, grp, x, z, geo);
                                Assert.IsTrue(r.found);
                                Assert.IsFalse(PulseFloorPushSolver.Overlaps(g, grp, x + r.dx, z + r.dz, 0.1, 0.35 + 0.1 - 1e-3),
                                               p + " G" + (grp + 1) + " from (" + x + "," + z + ") lands clear");
                            }
                }
        }
    }
}
