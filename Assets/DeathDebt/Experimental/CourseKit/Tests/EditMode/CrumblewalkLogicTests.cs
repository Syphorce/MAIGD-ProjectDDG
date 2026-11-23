using System.Collections.Generic;
using NUnit.Framework;
using DeathDebt.Experimental.CourseKit.Hazards;

namespace DeathDebt.Experimental.CourseKit.Tests
{
    /// <summary>
    /// TNC-LEP-003 S03 H15 Crumblewalk — engine-free logic: tile lifecycle (no ghost collider, never restore into an occupant,
    /// never shortened warning, reset/disarm deferral), deterministic sequence, and the Movement_V2 reach / no-skip arithmetic
    /// that the default tile parameters are justified by (EXP-03 Rev 3.1: the core Crumblewalk cannot be skipped by jumping).
    /// </summary>
    [TestFixture, Category("CourseKit"), Category("H15")]
    public class CrumblewalkLogicTests
    {
        const double Dt = 0.02;
        static readonly CrumbleTimings Std = CrumbleTimings.From(0.6, 3.0, 0.5, 0.1, Dt);   // 30 / 150 / 25 / 5 steps

        static CrumbleTileMachine Cracked()
        {
            var m = new CrumbleTileMachine();
            CrumbleTransition t;
            Assert.IsTrue(m.Contact(true, 0, Std.crackSteps, out t));
            return m;
        }

        /// <summary>Ticks until the state changes (max n). Occupancy answered by <paramref name="occ"/> only when the machine asks.</summary>
        static int TicksUntilChange(CrumbleTileMachine m, System.Func<bool> occ, int max, CrumbleTimings tm)
        {
            var s0 = m.State;
            for (int i = 1; i <= max; i++)
            {
                CrumbleTransition t;
                bool o = m.NeedsOccupancy && occ();
                m.Tick(o, tm, out t);
                Assert.AreEqual(m.Solid, m.State == CrumbleTileState.Intact || m.State == CrumbleTileState.Cracking, "Solid only in Intact/Cracking");
                if (m.State != s0) return i;
            }
            return -1;
        }

        [Test]
        public void Timings_AreWholeFixedSteps()
        {
            Assert.AreEqual(30, Std.crackSteps);
            Assert.AreEqual(150, Std.absentSteps);
            Assert.AreEqual(25, Std.restoreSteps);
            Assert.AreEqual(5, Std.recheckSteps);
            Assert.AreEqual(1, CrumbleTimings.Steps(0.001, Dt), "at least one step");
            Assert.AreEqual(0, CrumbleTimings.StepsOrZero(0.0, Dt), "contact delay may be 0");
        }

        [Test]
        public void FullLifecycle_ExactStepCounts_SolidOnlyWhileIntactOrCracking()
        {
            var m = Cracked();
            Assert.AreEqual(CrumbleTileState.Cracking, m.State);
            Assert.IsTrue(m.Solid);
            Assert.AreEqual(30, TicksUntilChange(m, () => false, 1000, Std), "Cracking lasts exactly 30 steps");
            Assert.AreEqual(CrumbleTileState.Absent, m.State);
            Assert.IsFalse(m.Solid, "Absent: no collider");
            Assert.AreEqual(150, TicksUntilChange(m, () => false, 1000, Std));
            Assert.AreEqual(CrumbleTileState.Restoring, m.State);
            Assert.IsFalse(m.Solid, "Restoring is not solid");
            Assert.AreEqual(25, TicksUntilChange(m, () => false, 1000, Std));
            Assert.AreEqual(CrumbleTileState.Intact, m.State);
            Assert.IsTrue(m.Solid);
            Assert.AreEqual(1, m.Cracks); Assert.AreEqual(1, m.Absences); Assert.AreEqual(1, m.Restores); Assert.AreEqual(0, m.BlockedEntries);
        }

        [Test]
        public void Cracking_IsNeverShortened_ByContactOrTrigger()
        {
            var m = Cracked();
            CrumbleTransition t;
            for (int i = 0; i < 29; i++)
            {
                Assert.IsFalse(m.Contact(true, 0, Std.crackSteps, out t), "re-contact ignored");
                Assert.IsFalse(m.Trigger(1, CrumbleCause.Manual, out t), "re-trigger ignored");
                m.Tick(false, Std, out t);
                Assert.AreEqual(CrumbleTileState.Cracking, m.State, "still cracking after " + (i + 1) + " steps");
            }
            m.Tick(false, Std, out t);
            Assert.AreEqual(CrumbleTileState.Absent, m.State);
            Assert.AreEqual(1, m.Cracks);
        }

        [Test]
        public void Contact_OnlyCracksIntact_AndDelayNeedsContinuousContact()
        {
            var m = new CrumbleTileMachine();
            CrumbleTransition t;
            int delay = CrumbleTimings.StepsOrZero(0.3, Dt);   // 15
            for (int i = 0; i < 14; i++) Assert.IsFalse(m.Contact(true, delay, 30, out t));
            Assert.IsFalse(m.Contact(false, delay, 30, out t), "contact broken: counter resets");
            for (int i = 0; i < 14; i++) Assert.IsFalse(m.Contact(true, delay, 30, out t));
            Assert.IsTrue(m.Contact(true, delay, 30, out t), "15th continuous contact step cracks");
            Assert.AreEqual(CrumbleCause.Contact, t.cause);
        }

        [Test]
        public void RestoreDue_WhileOccupied_GoesBlocked_ThenRestoresOnlyWhenClear()
        {
            var m = Cracked();
            bool occupied = true;
            Assert.AreEqual(30, TicksUntilChange(m, () => occupied, 1000, Std));
            Assert.AreEqual(150, TicksUntilChange(m, () => occupied, 1000, Std));
            Assert.AreEqual(CrumbleTileState.Blocked, m.State, "restore due while occupied → Blocked");
            Assert.IsFalse(m.Solid);
            Assert.AreEqual(-1, TicksUntilChange(m, () => occupied, 500, Std), "stays Blocked while occupied (10 s)");
            occupied = false;
            int n = TicksUntilChange(m, () => occupied, 100, Std);
            Assert.That(n, Is.InRange(1, 5), "leaves Blocked within one re-check interval");
            Assert.AreEqual(CrumbleTileState.Restoring, m.State);
            Assert.AreEqual(25, TicksUntilChange(m, () => occupied, 100, Std));
            Assert.AreEqual(CrumbleTileState.Intact, m.State);
            Assert.AreEqual(1, m.BlockedEntries, "one Blocked entry, re-checks are not new entries");
        }

        [Test]
        public void SomethingEntersDuringRestoring_AbortsToBlocked_NeverSolidWhileOccupied()
        {
            var m = Cracked();
            TicksUntilChange(m, () => false, 1000, Std);   // Absent
            TicksUntilChange(m, () => false, 1000, Std);   // Restoring
            CrumbleTransition t;
            for (int i = 0; i < 24; i++) { Assert.IsTrue(m.NeedsOccupancy, "Restoring checks every step"); m.Tick(false, Std, out t); }
            Assert.AreEqual(CrumbleTileState.Restoring, m.State, "one step before solid");
            Assert.IsTrue(m.NeedsOccupancy);
            m.Tick(true, Std, out t);                      // the final step's same-step check finds an occupant
            Assert.AreEqual(CrumbleTileState.Blocked, m.State, "final check occupied → Blocked, not Intact");
            Assert.IsFalse(m.Solid);
            Assert.AreEqual(1, m.RestoreAborts);
        }

        [Test]
        public void Reset_SolidTilesIntactAtOnce_NonSolidOccupiedDeferred_ThenIntactWhenClear()
        {
            CrumbleTransition t;
            var cracking = Cracked();
            Assert.IsTrue(cracking.Reset(true, CrumbleCause.Reset, out t), "Cracking + player on top → Intact (collider already on)");
            Assert.AreEqual(CrumbleTileState.Intact, cracking.State);
            Assert.IsFalse(cracking.ResetDeferred);

            var absentClear = Cracked();
            TicksUntilChange(absentClear, () => false, 1000, Std);
            Assert.IsTrue(absentClear.Reset(false, CrumbleCause.Reset, out t));
            Assert.AreEqual(CrumbleTileState.Intact, absentClear.State);

            var absentOcc = Cracked();
            TicksUntilChange(absentOcc, () => false, 1000, Std);
            Assert.IsTrue(absentOcc.Reset(true, CrumbleCause.Reset, out t), "Absent + occupied → deferred (Blocked)");
            Assert.AreEqual(CrumbleTileState.Blocked, absentOcc.State);
            Assert.IsTrue(absentOcc.ResetDeferred);
            Assert.IsFalse(absentOcc.Solid);
            Assert.AreEqual(1, absentOcc.Deferrals);
            Assert.IsFalse(absentOcc.Reset(true, CrumbleCause.Disarm, out t), "a second reset while still occupied: no new deferral");
            Assert.AreEqual(1, absentOcc.Deferrals);
            Assert.IsFalse(absentOcc.Tick(false, Std, out t), "the hazard clock never advances a deferred tile");
            Assert.IsFalse(absentOcc.CanTrigger, "a deferred tile cannot be triggered");
            Assert.IsFalse(absentOcc.TickDeferred(true, out t), "still occupied");
            Assert.IsTrue(absentOcc.TickDeferred(false, out t), "clear → Intact at once");
            Assert.AreEqual(CrumbleTileState.Intact, absentOcc.State);
            Assert.IsFalse(absentOcc.ResetDeferred);
            Assert.AreEqual(0, absentOcc.StepsToBoundary, "timers 0");
        }

        [Test]
        public void DeferEmbedded_FromIntact_TurnsTheTileOffUntilClear()
        {
            var m = new CrumbleTileMachine();
            CrumbleTransition t;
            Assert.IsTrue(m.DeferEmbedded(out t));
            Assert.IsFalse(m.Solid, "collider must go off");
            Assert.IsTrue(m.ResetDeferred);
            Assert.IsTrue(m.TickDeferred(false, out t));
            Assert.IsTrue(m.Solid);
        }

        [Test]
        public void RestoreOnRespawn_OnlyNonSolidAndClear()
        {
            CrumbleTransition t;
            var m = Cracked();
            Assert.IsFalse(m.RestoreNowIfClear(false, CrumbleCause.Respawn, out t), "Cracking untouched");
            TicksUntilChange(m, () => false, 1000, Std);
            Assert.IsFalse(m.RestoreNowIfClear(true, CrumbleCause.Respawn, out t), "occupied: no");
            Assert.IsTrue(m.RestoreNowIfClear(false, CrumbleCause.Respawn, out t));
            Assert.AreEqual(CrumbleTileState.Intact, m.State);
        }

        [Test]
        public void TimingChange_AppliesAtTheNextPhaseBoundary()
        {
            var m = Cracked();
            var longAbsent = CrumbleTimings.From(0.6, 6.0, 0.5, 0.1, Dt);
            CrumbleTransition t;
            for (int i = 0; i < 10; i++) m.Tick(false, Std, out t);
            Assert.AreEqual(20, TicksUntilChange(m, () => false, 100, longAbsent), "the running Cracking keeps its length");
            Assert.AreEqual(300, m.PhaseSteps, "the new Absent length applies from this boundary");
        }

        [Test]
        public void Sequence_SameSeedSameOrder_IsAPermutation_SkipsIneligible()
        {
            var a = new CrumbleSequence(9, 1234, true);
            var b = new CrumbleSequence(9, 1234, true);
            CollectionAssert.AreEqual(a.Order, b.Order, "deterministic per seed");
            var sorted = new List<int>(a.Order); sorted.Sort();
            CollectionAssert.AreEqual(new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8 }, sorted, "permutation");
            var authored = new CrumbleSequence(4, 99, false);
            CollectionAssert.AreEqual(new[] { 0, 1, 2, 3 }, authored.Order, "authored order = route order");
            Assert.AreEqual(0, authored.Next(i => true));
            Assert.AreEqual(2, authored.Next(i => i != 1), "skips an ineligible tile");
            Assert.AreEqual(3, authored.Next(i => true));
            Assert.AreEqual(0, authored.Next(i => true), "wraps");
            Assert.AreEqual(-1, authored.Next(i => false), "none eligible");
        }

        // ---------------------------------------------------------------- Movement_V2 reach and the no-skip constraints

        static readonly CrumbleMotorModel V2 = CrumbleMotorModel.MovementV2;

        [Test]
        public void V2_Reach_MatchesTheBriefNumbers()
        {
            Assert.AreEqual(7.483, CrumbleReach.JumpSpeed(V2.jumpHeight, V2.gravity), 0.001);
            Assert.AreEqual(0.748, CrumbleReach.AirTime(V2.jumpHeight, V2.gravity), 0.001);
            Assert.AreEqual(4.86, CrumbleReach.CentreFlight(V2.walkSpeed, V2.jumpHeight, V2.gravity), 0.01, "walk ≈ 4.9 m");
            Assert.AreEqual(6.73, CrumbleReach.CentreFlight(V2.sprintSpeed, V2.jumpHeight, V2.gravity), 0.01, "sprint ≈ 6.7 m");
            Assert.AreEqual(8.76, CrumbleReach.CentreFlight(V2.slideJumpSpeed, V2.jumpHeight, V2.gravity), 0.01, "slide-jump");
            Assert.AreEqual(6.13, CrumbleReach.WorstCaseGap(V2.walkSpeed, V2), 0.01);
            Assert.AreEqual(8.21, CrumbleReach.WorstCaseGap(V2.sprintSpeed, V2), 0.01);
            Assert.AreEqual(10.72, CrumbleReach.WorstCaseGap(V2.slideMaxSpeed, V2), 0.01);
            Assert.Greater(CrumbleReach.CentreFlight(V2.sprintSpeed, V2.jumpHeight, V2.gravity, 1.0), 7.7, "a 1 m lower landing adds > 1 m of reach");
        }

        [Test]
        public void StandardTiles_WalkLandingWindowFitsTheTile_AndCrackOutlastsTheDwell()
        {
            double near, far;
            CrumbleReach.WalkLandingWindow(3.0, V2, out near, out far);
            Assert.AreEqual(1.06, near, 0.01);
            Assert.AreEqual(1.86, far, 0.01);
            Assert.Greater(near, V2.capsuleRadius, "lands clear of the near edge");
            Assert.Less(far, 3.0 - V2.capsuleRadius, "and short of the far edge of a 3.0 m tile");
            double dwell = CrumbleReach.MaxWalkDwell(3.0, 3.0, V2);
            Assert.AreEqual(0.30, dwell, 0.01);
            Assert.Less(dwell, 0.4, "the minimum Cracking time (0.4 s) outlasts the longest walk dwell");
            Assert.GreaterOrEqual(CrumbleReach.CentreFlight(V2.walkSpeed, V2.jumpHeight, V2.gravity) - 3.0, 1.0, "walk margin ≥ 1.0 m");
        }

        [Test]
        public void StandardCore_FourTiles_CannotBeSkipped()
        {
            var route = CrumbleReach.StraightRoute(4, 3.0, 3.0);
            double walk = CrumbleReach.CentreFlight(V2.walkSpeed, V2.jumpHeight, V2.gravity);
            double sprint = CrumbleReach.CentreFlight(V2.sprintSpeed, V2.jumpHeight, V2.gravity);
            double slide = CrumbleReach.CentreFlight(V2.slideJumpSpeed, V2.jumpHeight, V2.gravity);
            Assert.AreEqual(4, CrumbleReach.MinTileContacts(route, walk), "walk touches every tile");
            Assert.AreEqual(4, CrumbleReach.MinTileContacts(route, sprint), "sprint touches every tile");
            Assert.AreEqual(4, CrumbleReach.MinTileContacts(route, slide), "nominal slide-jump touches every tile");
            Assert.AreEqual(4, CrumbleReach.MinTileContacts(route, CrumbleReach.WorstCaseGap(V2.sprintSpeed, V2)), "worst-case sprint too");
            Assert.AreEqual(2, CrumbleReach.MinTileContacts(route, CrumbleReach.WorstCaseGap(V2.slideMaxSpeed, V2)),
                "theoretical worst case (12 m/s slide-jump + coyote + both edge catches) still needs 2 of 4 tiles");
        }

        [Test]
        public void ThreeTileCore_IsNotEnough_UnderTheTheoreticalWorstCase()
        {
            var route = CrumbleReach.StraightRoute(3, 3.0, 3.0);
            Assert.AreEqual(1, CrumbleReach.MinTileContacts(route, CrumbleReach.WorstCaseGap(V2.slideMaxSpeed, V2)),
                "documents why the module needs ≥ 4 tiles per core segment");
        }

        [Test]
        public void OldS01Layout_IsSkippableUnderV2()
        {
            // S01 setup group: 3.0 m tiles, 1.5 m gaps (designed for the 0.65 m jump)
            var route = CrumbleReach.StraightRoute(2, 3.0, 1.5);
            double sprint = CrumbleReach.CentreFlight(V2.sprintSpeed, V2.jumpHeight, V2.gravity);
            Assert.Less(CrumbleReach.MinTileContacts(route, sprint), 2, "a V2 sprint skips a tile of the old layout");
        }
    }
}
