using NUnit.Framework;
using DeathDebt.Experimental.CourseKit.Hazards;

namespace DeathDebt.Experimental.CourseKit.Tests
{
    /// <summary>
    /// TNC-FINAL-001 H09 opt-in fullClosure (HCD D-A7-06 + A3), engine-free: with the flag OFF the effective stroke is the configured one
    /// (defaults unchanged); with it ON the jaws reach gap 0 and the ceiling underside 0 with nothing latched or halted, and the
    /// relocation point is always on the entry (negative-Z) side. The runtime ejection itself needs Play Mode (see the manifest).
    /// </summary>
    public class H09FullClosureLogicTests
    {
        const double Dt = 0.02, Lane = 3.0, GateLen = 2.0;

        static PistonTimings Timings() { return PistonTimings.FromSeconds(1.0, 0.36, 0.6, 0.8, 1.2, 0, 0, Dt); }

        /// <summary>Runs one whole cycle with the same actuator loop the runtime uses (no obstruction); returns the max applied offset.</summary>
        static double MaxOffset(double stroke, out bool anyHalt)
        {
            var m = new PistonCycleMachine();
            m.Reset(Timings(), 1, true);
            var a = new PistonActuator();
            a.BeginCycle();
            double max = 0;
            for (int s = 0; s < 198; s++)
            {
                m.Step();
                double sched = PistonStroke.Scheduled(m, stroke, 0.05);
                a.TickCap();
                a.Apply(a.Desired(sched));
                if (a.Offset > max) max = a.Offset;
            }
            anyHalt = a.Halted;
            return max;
        }

        [Test]
        public void FullClosureOff_StrokeIsTheConfiguredOne_ForJawsAndCeiling()
        {
            Assert.AreEqual(1.2, PistonFullClosure.Stroke(false, false, 1.2, Lane, 2.8), 1e-12);
            Assert.AreEqual(1.2, PistonFullClosure.Stroke(false, true, 1.2, Lane, 2.8), 1e-12);
            bool halt;
            double max = MaxOffset(PistonFullClosure.Stroke(false, false, 1.2, Lane, 2.8), out halt);
            Assert.AreEqual(1.2, max, 1e-9, "default jaws stroke");
            Assert.AreEqual(0.6, PistonFullClosure.JawGap(Lane, max, max), 1e-9, "default closed gap 0.6 m (unchanged)");
            Assert.AreEqual(1.6, PistonFullClosure.CeilingUnderside(1.6 + 1.2, 1.2), 1e-9, "default ceiling dwell underside 1.60 m (unchanged)");
            Assert.IsFalse(halt);
        }

        [Test]
        public void FullClosureOn_JawsMeet_GapZero_NothingHalts()
        {
            bool halt;
            double stroke = PistonFullClosure.Stroke(true, false, 1.2, Lane, 2.8);
            Assert.AreEqual(1.5, stroke, 1e-12, "stroke = laneWidth / 2 regardless of the configured jawStroke");
            double max = MaxOffset(stroke, out halt);
            Assert.AreEqual(0.0, PistonFullClosure.JawGap(Lane, max, max), 1e-9, "faces meet");
            Assert.IsFalse(halt);
        }

        [Test]
        public void FullClosureOn_CeilingFlushToFloor_UndersideZero_AlsoWhenRestIsConfiguredDifferently()
        {
            foreach (double rest in new[] { 2.8, 2.5, 3.1 })
            {
                bool halt;
                double stroke = PistonFullClosure.Stroke(true, true, 1.2, Lane, rest);
                Assert.AreEqual(rest, stroke, 1e-12);
                double max = MaxOffset(stroke, out halt);
                Assert.AreEqual(0.0, PistonFullClosure.CeilingUnderside(rest, max), 1e-9, "underside 0 at rest " + rest);
                Assert.IsFalse(halt);
            }
        }

        [Test]
        public void FullClosureOn_PeakIsHeldThroughWholeDwell_AndOpensAgainAfterRetract()
        {
            var m = new PistonCycleMachine();
            m.Reset(Timings(), 1, true);
            double stroke = 1.5;
            int dwellAtFull = 0;
            double last = 0;
            for (int s = 0; s < 198; s++)
            {
                m.Step();
                last = PistonStroke.Scheduled(m, stroke, 0.05);
                if (m.Phase == PistonPhase.Dwell && System.Math.Abs(last - stroke) < 1e-9) dwellAtFull++;
            }
            Assert.AreEqual(30, dwellAtFull, "the whole 0.6 s Dwell is fully closed");
            Assert.AreEqual(0.0, last, 1e-9, "Idle: fully open again (a timing gate)");
        }

        [Test]
        public void EntrySidePoint_IsAlwaysNegativeZ_ClearOfTheGate_AndInsideTheLane()
        {
            foreach (double x in new[] { -5.0, -1.4, 0.0, 0.3, 1.49, 9.0 })
            {
                double px, pz;
                PistonFullClosure.EntrySidePoint(x, Lane, GateLen, out px, out pz);
                Assert.Less(pz, -GateLen * 0.5, "behind the entry face, never forward");
                Assert.LessOrEqual(System.Math.Abs(px), Lane * 0.5 - PistonFullClosure.LaneInset + 1e-9);
            }
            double kx, kz;
            PistonFullClosure.EntrySidePoint(0.3, Lane, GateLen, out kx, out kz);
            Assert.AreEqual(0.3, kx, 1e-12, "x kept when inside the lane");
        }
    }
}
