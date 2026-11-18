using NUnit.Framework;

namespace DeathDebt.Experimental.CourseKit.Tests
{
    // Engineering (L1) tests for PT-04 (HCD playtest change log, 2026-11-18): boxes descend from an overhead dispenser.
    // The descent is presentation only: on schedule it ends exactly when the existing warning ends (cadence unchanged),
    // it never comes down onto an occupied release volume, and switched off it is the pre-PT-04 behaviour.

    [TestFixture, Category("CourseKit"), Category("Dispenser")]
    public class CourseDispenserDescentTests
    {
        const float Drop = 6f, Hold = 3.5f, CatchUp = 8f, Warn = 1.5f, Dt = 1f / 60f;

        static float Run(float from, float t0, float t1, bool occupied, out float t)
        {
            float s = from; t = t0;
            while (t < t1 - 1e-6f) { t += Dt; s = CourseDispenserDescent.Step(s, t, Warn, Warn - t, occupied, Drop, Hold, CatchUp, Dt); }
            return s;
        }

        [Test]
        public void OnSchedule_TheBoxArrivesExactlyWhenTheWarningEnds()
        {
            float t;
            float before = Run(0f, 0f, Warn - 0.1f, false, out t);
            Assert.IsFalse(CourseDispenserDescent.Arrived(before), "still coming down before the warning ends (" + before + ")");
            Assert.That(before, Is.EqualTo((Warn - 0.1f) / Warn).Within(0.02f), "follows the warning clock");
            float end = Run(before, t, Warn, false, out t);
            Assert.IsTrue(CourseDispenserDescent.Arrived(end), "at the slot when the warning ends");
        }

        [Test]
        public void OccupiedReleaseVolume_TheBoxWaitsAtTheHoldHeight()
        {
            float t;
            float s = Run(0f, 0f, 3f, true, out t);
            float hold = CourseDispenserDescent.HoldProgress(Drop, Hold);
            Assert.That(s, Is.EqualTo(hold).Within(1e-4f));
            Assert.That(Drop * (1f - s), Is.EqualTo(Hold).Within(1e-3f), "waits Hold Height above the slot");
            Assert.IsFalse(CourseDispenserDescent.Arrived(s));
        }

        [Test]
        public void PlayerStepsUnderTheBoxLate_ItRisesBackToTheHoldHeight()
        {
            float t;
            float low = Run(0f, 0f, 1.4f, false, out t);
            Assert.Greater(low, CourseDispenserDescent.HoldProgress(Drop, Hold));
            float s = Run(low, t, t + 1f, true, out t);
            Assert.That(s, Is.EqualTo(CourseDispenserDescent.HoldProgress(Drop, Hold)).Within(1e-4f));
        }

        [Test]
        public void AfterAWait_TheBoxComesDownAtCatchUpSpeed()
        {
            float t;
            float s = Run(0f, 0f, 4f, true, out t);
            float t0 = t;
            s = Run(s, t, t + 2f, false, out t);
            Assert.IsTrue(CourseDispenserDescent.Arrived(s));
            // Hold Height (3.5 m) at 8 m/s is about 0.44 s.
            float s2 = CourseDispenserDescent.HoldProgress(Drop, Hold); float tt = t0; int frames = 0;
            while (!CourseDispenserDescent.Arrived(s2) && frames < 1000) { tt += Dt; frames++; s2 = CourseDispenserDescent.Step(s2, tt, Warn, Warn - tt, false, Drop, Hold, CatchUp, Dt); }
            Assert.That(frames * Dt, Is.EqualTo(Hold / CatchUp).Within(0.05f));
        }

        [Test]
        public void SwitchedOff_OrNoWarning_TheBoxIsAtTheSlotAtOnce()
        {
            Assert.AreEqual(1f, CourseDispenserDescent.Step(0f, 0f, Warn, Warn, false, 0f, Hold, CatchUp, Dt), "drop height 0 = pre-PT-04");
            Assert.AreEqual(1f, CourseDispenserDescent.Step(0f, 0f, 0f, 0f, false, Drop, Hold, CatchUp, Dt), "no warning");
            Assert.AreEqual(1f, CourseDispenserDescent.HoldProgress(0f, Hold));
        }

        [Test]
        public void CubePassesThroughDuringTheWarning_TheBoxStillArrivesByTheScheduledRelease()
        {
            // PT-04 Play finding (DP run 1): the upper lane's cube rolled through the lower lane's release volume mid-warning;
            // the box held, then came down at catch-up speed and the release was 0.19 s late. Pre-PT-04 there was no delay.
            float s = 0f, t = 0f;
            while (t < Warn - 1e-6f)
            {
                t += Dt;
                bool occupied = t > 0.9f && t < 1.4f;            // clear again 0.1 s before the release
                s = CourseDispenserDescent.Step(s, t, Warn, Warn - t, occupied, Drop, Hold, CatchUp, Dt);
            }
            Assert.IsTrue(CourseDispenserDescent.Arrived(s), "at the slot at the scheduled release (" + s + ")");
        }

        [Test]
        public void PausedClock_TheBoxDoesNotMove()
        {
            float s = 0.4f;
            // The warning clock says 2/3 of the way down, but no time passed this frame: no movement.
            Assert.AreEqual(s, CourseDispenserDescent.Step(s, 1.0f, Warn, 0.5f, false, Drop, Hold, CatchUp, 0f));
        }
    }
}
