using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using DeathDebt.Experimental.CourseKit.Hazards;

namespace DeathDebt.Experimental.CourseKit.Tests
{
    /// <summary>
    /// TNC-LEP-003 S03 H09 Piston Crusher — engine-free logic: deterministic phase machine (whole fixed steps), stroke
    /// profile, per-piston halt/cap invariants, hit keys, and the B-9 ceiling clearance arithmetic for the Movement_V2
    /// capsule (stand 2.0 / crouch 1.2 / slide 0.9, skin 0.02, step 0.30 / 0.05 sliding).
    /// </summary>
    public class H09PistonCrusherLogicTests
    {
        const double Dt = 0.02;

        static PistonTimings Defaults(double delay = 0, double jitter = 0)
        {
            return PistonTimings.FromSeconds(1.0, 0.36, 0.6, 0.8, 1.2, delay, jitter, Dt);
        }

        static string Trace(PistonCycleMachine m, int steps)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < steps; i++)
            {
                if (m.Step()) sb.Append(m.Phase).Append('@').Append(m.StepsSinceReset).Append(';');
            }
            return sb.ToString();
        }

        // ---- timings / phase machine ---------------------------------------------------------------------------------------

        [Test]
        public void Timings_AreWholeFixedSteps_DefaultCycleIs198Steps()
        {
            var t = Defaults();
            Assert.AreEqual(50, t.warningSteps);
            Assert.AreEqual(18, t.advanceSteps);
            Assert.AreEqual(30, t.dwellSteps);
            Assert.AreEqual(40, t.retractSteps);
            Assert.AreEqual(60, t.idleSteps);
            Assert.AreEqual(198, t.CycleSteps, "3.96 s per cycle at 0.02 s");
            Assert.AreEqual(18, PistonTimings.ToSteps(0.35, Dt, 1), "EXP-02's 0.35 s rounds half up to 18 steps (0.36 s)");
            Assert.AreEqual(1, PistonTimings.ToSteps(0.0, Dt, 1), "never below the minimum");
            Assert.AreEqual(0, PistonTimings.ToSteps(0.0, Dt, 0));
        }

        [Test]
        public void Cycle_IsWarningAdvanceDwellRetractIdle_WithExactLengths_AndRepeats()
        {
            var m = new PistonCycleMachine();
            m.Reset(Defaults(), 1, true);
            Assert.AreEqual(PistonPhase.Warning, m.Phase, "no initial delay: phase 0 is Warning");
            Assert.AreEqual(1, m.CyclesStarted);
            Assert.AreEqual(0, m.CycleIndex);
            string trace = Trace(m, 2 * 198);
            Assert.AreEqual("Advance@50;Dwell@68;Retract@98;Idle@138;Warning@198;Advance@248;Dwell@266;Retract@296;Idle@336;Warning@396;", trace);
            Assert.AreEqual(3, m.CyclesStarted);
            Assert.AreEqual(2, m.CycleIndex);
        }

        [Test]
        public void InitialDelay_IsIdleBeforeTheFirstWarning()
        {
            var m = new PistonCycleMachine();
            m.Reset(Defaults(delay: 0.2), 1, true);
            Assert.AreEqual(PistonPhase.Idle, m.Phase);
            Assert.AreEqual(0, m.CyclesStarted, "no cycle before the delay ends");
            Assert.AreEqual(10, m.RemainingSteps);
            for (int i = 0; i < 9; i++) Assert.IsFalse(m.Step());
            Assert.IsTrue(m.Step());
            Assert.AreEqual(PistonPhase.Warning, m.Phase);
            Assert.AreEqual(1, m.CyclesStarted);
        }

        [Test]
        public void SameSeed_SameSchedule_AndResetReplaysItExactly_EvenWithJitter()
        {
            var a = new PistonCycleMachine();
            var b = new PistonCycleMachine();
            a.Reset(Defaults(delay: 0.5, jitter: 0.5), 1234, true);
            b.Reset(Defaults(delay: 0.5, jitter: 0.5), 1234, true);
            string ta = Trace(a, 3000), tb = Trace(b, 3000);
            Assert.AreEqual(ta, tb, "two gates with the same seed");
            a.Reset(Defaults(delay: 0.5, jitter: 0.5), 1234, true);   // CourseReset: phase 0, cycle 0, same seed
            Assert.AreEqual(0, a.CycleIndex);
            Assert.AreEqual(0L, a.StepsSinceReset);
            Assert.AreEqual(ta, Trace(a, 3000), "reset replays the same schedule");
        }

        [Test]
        public void WithoutJitter_ThePeriodIsExact()
        {
            var m = new PistonCycleMachine();
            m.Reset(Defaults(), 99, true);
            var starts = new List<long>();
            for (int i = 0; i < 198 * 10; i++) if (m.Step() && m.Phase == PistonPhase.Warning) starts.Add(m.StepsSinceReset);
            Assert.AreEqual(10, starts.Count);
            for (int i = 0; i < starts.Count; i++) Assert.AreEqual(198L * (i + 1), starts[i]);
        }

        [Test]
        public void Trigger_OnlyFromIdle_AndManualModeWaitsForIt()
        {
            var m = new PistonCycleMachine();
            m.Reset(Defaults(), 1, false);
            Assert.IsFalse(m.Trigger(), "refused mid-cycle (Warning)");
            Trace(m, 50);
            Assert.AreEqual(PistonPhase.Advance, m.Phase);
            Assert.IsFalse(m.Trigger(), "refused in Advance");
            Trace(m, 18 + 30 + 40 + 60);
            Assert.AreEqual(PistonPhase.Idle, m.Phase);
            Assert.AreEqual(PistonCycleMachine.WaitForever, m.RemainingSteps, "no auto repeat: waits for TRIGGER");
            Trace(m, 500);
            Assert.AreEqual(PistonPhase.Idle, m.Phase);
            Assert.AreEqual(1, m.CyclesStarted);
            Assert.IsTrue(m.Trigger());
            Assert.AreEqual(PistonPhase.Warning, m.Phase);
            Assert.AreEqual(2, m.CyclesStarted);
        }

        [Test]
        public void Stop_FreezesTheClock()
        {
            var m = new PistonCycleMachine();
            m.Reset(Defaults(), 1, true);
            Trace(m, 60);
            m.Stop();
            Assert.AreEqual(PistonPhase.Off, m.Phase);
            long s = m.StepsSinceReset;
            for (int i = 0; i < 100; i++) Assert.IsFalse(m.Step());
            Assert.AreEqual(s, m.StepsSinceReset);
            Assert.AreEqual(0, m.RemainingSteps);
            Assert.IsFalse(m.Trigger(), "Off is left by Reset, not Trigger");
        }

        [Test]
        public void TimingEdits_ApplyFromTheNextPhaseEntry_NeverMidPhase()
        {
            var m = new PistonCycleMachine();
            m.Reset(Defaults(), 1, true);
            Trace(m, 10);                                                  // 10 steps into Warning
            m.SetTimings(PistonTimings.FromSeconds(2.0, 0.5, 1.0, 0.8, 1.2, 0, 0, Dt));
            Assert.AreEqual(40, m.RemainingSteps, "the running Warning keeps its 50 steps");
            Trace(m, 40);
            Assert.AreEqual(PistonPhase.Advance, m.Phase);
            Assert.AreEqual(25, m.PhaseSteps, "the next phase uses the edited value");
        }

        // ---- stroke profile --------------------------------------------------------------------------------------------------

        [Test]
        public void Stroke_WindUpAway_ThenAdvance_Dwell_Retract_IsContinuous()
        {
            const double S = 1.2, w = 0.05;
            Assert.AreEqual(0.0, PistonStroke.Scheduled(PistonPhase.Idle, 3, 60, S, w));
            Assert.AreEqual(0.0, PistonStroke.Scheduled(PistonPhase.Off, 0, 0, S, w));
            Assert.AreEqual(0.0, PistonStroke.Scheduled(PistonPhase.Warning, 0, 50, S, w), 1e-12);
            Assert.AreEqual(-w, PistonStroke.Scheduled(PistonPhase.Warning, 50, 50, S, w), 1e-12, "wind-up goes AWAY from the lane");
            Assert.AreEqual(-w, PistonStroke.Scheduled(PistonPhase.Advance, 0, 18, S, w), 1e-12);
            Assert.AreEqual(S, PistonStroke.Scheduled(PistonPhase.Advance, 18, 18, S, w), 1e-12);
            Assert.AreEqual(S, PistonStroke.Scheduled(PistonPhase.Dwell, 7, 30, S, w), 1e-12);
            Assert.AreEqual(S, PistonStroke.Scheduled(PistonPhase.Retract, 0, 40, S, w), 1e-12);
            Assert.AreEqual(0.0, PistonStroke.Scheduled(PistonPhase.Retract, 40, 40, S, w), 1e-12);
            Assert.AreEqual((S + w) / 18, PistonStroke.MaxAdvanceStep(S, w, 18), 1e-12);
            Assert.Less(PistonStroke.MaxAdvanceStep(S, w, 18), 0.07, "≤ 0.07 m per fixed step");
        }

        // ---- actuator (anti-entrapment invariants) ---------------------------------------------------------------------------

        [Test]
        public void Halt_LatchesTheCurrentPose_AndNeverReAdvancesInTheSameCycle()
        {
            var a = new PistonActuator();
            a.BeginCycle();
            a.Apply(0.5);
            a.Latch(PistonObstruction.Actor, 0.0);   // hold until retract
            Assert.IsTrue(a.Halted);
            Assert.AreEqual(PistonObstruction.Actor, a.HaltCause);
            for (int i = 0; i < 50; i++) a.TickCap();
            Assert.AreEqual(0.5, a.Desired(1.2), 1e-12, "cap holds the halted pose");
            Assert.IsFalse(a.NeedsProbe(a.Desired(1.2)), "no further advance this cycle");
            Assert.AreEqual(0.3, a.Desired(0.3), 1e-12, "the scheduled Retract passes below the cap");
            a.BeginCycle();
            Assert.IsFalse(a.Halted);
            Assert.AreEqual(1.2, a.Desired(1.2), 1e-12, "a new cycle may advance again (probe-checked)");
            Assert.IsTrue(a.NeedsProbe(1.2));
        }

        [Test]
        public void RetractEarly_ShrinksTheCapToRest_AndNotBelowAWindUpHalt()
        {
            var a = new PistonActuator();
            a.BeginCycle();
            a.Apply(0.5);
            a.Latch(PistonObstruction.Actor, 0.1);
            Assert.IsTrue(a.RetractingEarly);
            a.TickCap(); a.TickCap(); a.TickCap();
            Assert.AreEqual(0.2, a.Desired(1.2), 1e-9);
            for (int i = 0; i < 20; i++) a.TickCap();
            Assert.AreEqual(0.0, a.Desired(1.2), 1e-12, "parks at rest");

            var b = new PistonActuator();
            b.BeginCycle();
            b.Apply(-0.05);
            b.Latch(PistonObstruction.Body, 0.1);
            for (int i = 0; i < 20; i++) b.TickCap();
            Assert.AreEqual(-0.05, b.Desired(1.2), 1e-12, "a halt behind rest never moves the head toward the lane");
        }

        [Test]
        public void SnapRest_ClearsTheCycle()
        {
            var a = new PistonActuator();
            a.Apply(1.0);
            a.Latch(PistonObstruction.Actor, 0.1);
            a.HitIssued = true;
            a.SnapRest();
            Assert.AreEqual(0.0, a.Offset);
            Assert.IsFalse(a.Halted || a.HitIssued || a.RetractingEarly);
            Assert.IsTrue(double.IsPositiveInfinity(a.Cap));
        }

        /// <summary>
        /// N10 at logic level: a 1-D model of the runtime step loop with a body that stays in the path for 5 cycles. The head
        /// never reaches the body (gap ≥ probe skin), exactly one halt + one hit per cycle, and the period never drifts.
        /// </summary>
        [Test]
        public void BodyInThePathForFiveCycles_OneHaltAndOneHitPerCycle_NeverTouches_NoDrift()
        {
            const double S = 1.2, w = 0.05, skin = 0.05;
            const double body = 1.10;          // body surface at 1.10 m of stroke (a centred 0.70 m capsule in a 3.0 m lane: 1.5 − 0.35 − 0.05)
            var m = new PistonCycleMachine();
            var a = new PistonActuator();
            var t = Defaults();
            m.Reset(t, 1, true);
            a.BeginCycle();
            int halts = 0, hits = 0;
            double maxOffset = double.NegativeInfinity;
            var warningStarts = new List<long>();
            for (int step = 0; step < 198 * 5; step++)
            {
                if (m.Step() && m.Phase == PistonPhase.Warning) { a.BeginCycle(); warningStarts.Add(m.StepsSinceReset); }
                bool window = m.Phase == PistonPhase.Advance || m.Phase == PistonPhase.Dwell;
                a.TickCap();
                double want = a.Desired(PistonStroke.Scheduled(m, S, w));
                if (a.NeedsProbe(want) && want + skin >= body)          // the probe volume reaches the body
                {
                    if (window)
                    {
                        if (!a.Halted) halts++;
                        a.Latch(PistonObstruction.Actor, S / t.retractSteps);
                        if (!a.HitIssued) { a.HitIssued = true; hits++; }
                    }
                    continue;
                }
                a.Apply(want);
                maxOffset = System.Math.Max(maxOffset, a.Offset);
                Assert.Less(a.Offset, body, "the head never reaches the body");
            }
            Assert.AreEqual(5, halts, "one halt per cycle");
            Assert.AreEqual(5, hits, "one hit per cycle");
            Assert.LessOrEqual(maxOffset, body - skin + 1e-9, "the face stops at least the probe skin short");
            CollectionAssert.AreEqual(new long[] { 198, 396, 594, 792, 990 }, warningStarts, "halts never shift the schedule");
        }

        // ---- hit identity -----------------------------------------------------------------------------------------------------

        [Test]
        public void HitKeys_PerGateSharesOneLane_PerPistonUsesTheIndex_ActivationsNeverRepeat()
        {
            Assert.AreEqual(0, PistonHitKeys.Lane(false, 0));
            Assert.AreEqual(0, PistonHitKeys.Lane(false, 1), "both jaws of a gate share a key (no duplicate jaw deduction)");
            Assert.AreEqual(1, PistonHitKeys.Lane(true, 1));

            var ledger = new CourseHitLedger();
            var left = PistonHitKeys.For(777, false, 0, 5);
            var right = PistonHitKeys.For(777, false, 1, 5);
            Assert.IsTrue(ledger.Admit(left)); ledger.Record(left);
            Assert.IsFalse(ledger.Admit(right), "right jaw, same closing: duplicate");
            var next = PistonHitKeys.For(777, false, 0, 6);
            Assert.IsTrue(ledger.Admit(next), "next cycle: a new activation");
            ledger.Record(next);
            Assert.IsFalse(ledger.Admit(left), "an old activation (e.g. after a reset) is never accepted again");

            var perPiston = new CourseHitLedger();
            var p0 = PistonHitKeys.For(777, true, 0, 9);
            var p1 = PistonHitKeys.For(777, true, 1, 9);
            Assert.IsTrue(perPiston.Admit(p0)); perPiston.Record(p0);
            Assert.IsTrue(perPiston.Admit(p1), "PerPiston: each piston has its own lane");
        }

        // ---- B-9 clearance arithmetic -------------------------------------------------------------------------------------------

        static PistonClearance.CeilingReport V2Ceiling(double underside, double stroke = 1.2, double skin = 0.05)
        {
            return PistonClearance.Ceiling(underside, underside + stroke, skin, PistonStroke.MaxAdvanceStep(stroke, 0.05, 18),
                                           2.0, 1.2, 0.9, 0.30, 0.05, PistonClearance.CharacterSkin, 0.03);
        }

        [Test]
        public void Ceiling_Default160_CrouchAndSlidePass_StandIsBlocked_HaltNeverTouches()
        {
            var r = V2Ceiling(1.60);
            Assert.AreEqual(2.02, r.standTop, 1e-9);
            Assert.AreEqual(1.22, r.crouchTop, 1e-9);
            Assert.AreEqual(0.92, r.slideTop, 1e-9);
            Assert.AreEqual(1.52, r.crouchSweepTop, 1e-9, "crouch top + CharacterController step lift 0.30");
            Assert.AreEqual(0.97, r.slideSweepTop, 1e-9, "slide top + reduced step 0.05");
            Assert.AreEqual(0.08, r.crouchMargin, 1e-9);
            Assert.AreEqual(0.63, r.slideMargin, 1e-9);
            Assert.AreEqual(1.55, r.lowestProbe, 1e-9);
            Assert.IsTrue(r.crouchNeverProbed, "the halt probe never reaches a crouched capsule: no hit, no halt for crouch/slide");
            Assert.AreEqual(0.42, r.standBlockMargin, 1e-9);
            Assert.AreEqual(2.32, r.standSweepTop, 1e-9);
            Assert.AreEqual(0.48, r.standPassRetractedMargin, 1e-9, "rest 2.80 m vs standing sweep top 2.32 m");
            Assert.AreEqual(2.07, r.haltedUndersideMin, 1e-9, "a halt on a standing capsule leaves > 0.05 m above its 2.02 m top");
            Assert.AreEqual(2.07 + 1.25 / 18, r.haltedUndersideMax, 1e-9);
            Assert.IsTrue(r.Ok);
        }

        [Test]
        public void Ceiling_TooLow_OrTooHigh_FailsTheCheck()
        {
            Assert.IsFalse(V2Ceiling(1.50).crouchPasses, "1.50 < 1.52 effective crouch sweep: a crouching runner would snag");
            Assert.IsFalse(V2Ceiling(1.56).crouchNeverProbed, "1.56 − 0.05 = 1.51 ≤ 1.52: the probe could see a crouched capsule");
            Assert.IsFalse(V2Ceiling(2.00).standBlocked, "2.00 leaves only 0.02 m under the standing top");
            Assert.IsFalse(V2Ceiling(1.60, stroke: 0.5).standPassesRetracted, "rest 2.10 m < 2.32 m standing sweep top: a standing runner would snag a retracted ceiling");
            Assert.IsTrue(V2Ceiling(1.58).Ok, "lower Inspector bound with the default skin");
        }

        [Test]
        public void Jaws_DefaultGapsAndCrouchWindow()
        {
            Assert.AreEqual(0.6, PistonClearance.JawFullStrokeGap(3.0, 1.2), 1e-9);
            Assert.Less(PistonClearance.JawFullStrokeGap(3.0, 1.2), 0.70, "a closed gate cannot be passed by the 0.70 m capsule");
            Assert.AreEqual(0.80, PistonClearance.MinHaltedGap(0.35, 0.05), 1e-9, "two halted jaws leave ≥ capsule + 2 × skin");
            var t = Defaults();
            double open = (t.idleSteps + t.warningSteps) * Dt;
            Assert.AreEqual(2.2, open, 1e-9);
            Assert.AreEqual(1.40, PistonClearance.Exposure(2.0, 0.35, 0.05, 2.0), 1e-9, "crouch 2 m/s");
            Assert.AreEqual(2.8 / 6.5, PistonClearance.Exposure(2.0, 0.35, 0.05, 6.5), 1e-9, "walk 6.5 m/s");
            Assert.Less(PistonClearance.Exposure(2.0, 0.35, 0.05, 2.0), open, "every gate is passable from a pocket, even crouching");
        }
    }
}
