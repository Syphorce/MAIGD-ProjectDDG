using NUnit.Framework;

namespace DeathDebt.Experimental.CourseKit.Tests
{
    /// <summary>
    /// TNC-F06-006 requirement F06-REQ-A2 (HCD ruling L-16/L-17, 2026-11-16): with no dwell configured, entering the start zone
    /// begins the existing countdown at once; the countdown duration is unchanged; repeated in-zone ticks cannot start a second run;
    /// leaving and re-entering during the countdown neither cancels nor restarts it. The 3 s dwell path (dwell > 0) is unchanged.
    /// </summary>
    [TestFixture, Category("CourseKit"), Category("F06")]
    public class F06ImmediateCountdownTests
    {
        static CourseRaceMachine NoDwell() => new CourseRaceMachine(new CourseRaceRules { dwellSeconds = 0f, countdownSeconds = 5f, raceSeconds = 300f });

        [Test]
        public void F06_A2_01_entry_starts_countdown_on_the_same_tick()
        {
            var m = NoDwell();
            var t = m.Tick(0.016f, true);
            Assert.AreEqual(CourseState.Countdown, m.State);
            Assert.IsTrue(t.countdownStarted);
            Assert.IsFalse(t.dwellStarted, "no Dwell state with dwell 0");
            Assert.AreEqual(1, m.RunIndex);
            Assert.AreEqual(5f, m.CountdownRemaining, 1e-4f);
        }

        [Test]
        public void F06_A2_02_waiting_outside_the_zone_never_starts()
        {
            var m = NoDwell();
            for (int i = 0; i < 100; i++) m.Tick(0.05f, false);
            Assert.AreEqual(CourseState.Waiting, m.State);
            Assert.AreEqual(0, m.RunIndex);
        }

        [Test]
        public void F06_A2_03_repeated_in_zone_ticks_do_not_start_a_second_run()
        {
            var m = NoDwell();
            int starts = 0;
            for (int i = 0; i < 60; i++) if (m.Tick(0.016f, true).countdownStarted) starts++;
            Assert.AreEqual(1, starts);
            Assert.AreEqual(1, m.RunIndex);
        }

        [Test]
        public void F06_A2_04_leave_and_reenter_during_countdown_keeps_one_countdown()
        {
            var m = NoDwell();
            m.Tick(0.016f, true);
            m.Tick(1f, false);
            m.Tick(1f, true);
            Assert.AreEqual(CourseState.Countdown, m.State);
            Assert.AreEqual(1, m.RunIndex);
            Assert.AreEqual(3f, m.CountdownRemaining, 1e-3f);
        }

        [Test]
        public void F06_A2_05_countdown_duration_and_race_clock_unchanged()
        {
            var m = NoDwell();
            m.Tick(0.016f, true);
            var t = m.Tick(4.9f, true);
            Assert.IsFalse(t.raceStarted);
            t = m.Tick(0.2f, false);
            Assert.IsTrue(t.raceStarted);
            Assert.AreEqual(CourseState.Running, m.State);
            Assert.AreEqual(300f, m.ClockRemaining, 1e-4f);
        }

        [Test]
        public void F06_A2_06_after_reset_reentry_starts_the_next_run_at_once()
        {
            var m = NoDwell();
            m.Tick(0.016f, true);
            m.Tick(5.1f, false);
            Assert.IsTrue(m.NotifyFinish());
            m.ResetToWaiting();
            m.Tick(0.016f, true);
            Assert.AreEqual(CourseState.Countdown, m.State);
            Assert.AreEqual(2, m.RunIndex);
        }

        [Test]
        public void F06_A2_07_positive_dwell_path_unchanged()
        {
            var m = new CourseRaceMachine(CourseRaceRules.Default);
            var t = m.Tick(0.016f, true);
            Assert.AreEqual(CourseState.Dwell, m.State);
            Assert.IsTrue(t.dwellStarted);
            m.Tick(2.9f, true);
            Assert.AreEqual(CourseState.Dwell, m.State);
            m.Tick(0.2f, false);
            Assert.AreEqual(CourseState.Waiting, m.State, "leaving resets the dwell (HCD Q3)");
            Assert.AreEqual(0f, m.DwellElapsed, 1e-4f);
        }
    }
}
