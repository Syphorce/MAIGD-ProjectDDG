using NUnit.Framework;

namespace DeathDebt.Experimental.CourseKit.Tests
{
    // Engineering (L1) tests for PT-02 (HCD playtest change log, 2026-11-18): a sphere kicked or carried off the map
    // before the race has a recovery path (back to its pedestal); during the race the existing HCD Q4 rule stands
    // (bonus lost for this run); no in-run penalty is introduced.

    [TestFixture, Category("CourseKit"), Category("SphereRecovery")]
    public class CourseSphereRecoveryRulesTests
    {
        const float Delay = 1.5f;

        [Test]
        public void BeforeRace_OutOfBoundsSphere_ReturnsAfterTheDelay()
        {
            Assert.IsFalse(CourseSphereRecoveryRules.ShouldReturnHome(true, CourseState.Waiting, false, 1.4f, Delay), "not before the delay");
            Assert.IsTrue(CourseSphereRecoveryRules.ShouldReturnHome(true, CourseState.Waiting, false, 1.5f, Delay), "at the delay");
            Assert.IsTrue(CourseSphereRecoveryRules.ShouldReturnHome(true, CourseState.Countdown, false, 3f, Delay), "countdown counts as before the race");
        }

        [Test]
        public void DuringAndAfterTheRace_NothingIsReturned()
        {
            foreach (var s in new[] { CourseState.Running, CourseState.Won, CourseState.TimedOut, CourseState.Defeated })
                Assert.IsFalse(CourseSphereRecoveryRules.ShouldReturnHome(true, s, false, 99f, Delay), s.ToString());
        }

        [Test]
        public void StandingInTheStartZone_CountsAsBeforeTheRace()
        {
            // PT0102 QA D1: rulesets with a dwell (e.g. 3 s) pass through Dwell before the countdown.
            Assert.IsTrue(CourseSphereRecoveryRules.IsBeforeRace(CourseState.Dwell));
            Assert.IsTrue(CourseSphereRecoveryRules.ShouldReturnHome(true, CourseState.Dwell, false, 2f, Delay));
            Assert.IsFalse(CourseSphereRecoveryRules.IsBeforeRace(CourseState.Running));
        }

        [Test]
        public void CarriedSphere_NotOutOfBounds_OrSwitchedOff_IsNeverReturned()
        {
            Assert.IsFalse(CourseSphereRecoveryRules.ShouldReturnHome(true, CourseState.Waiting, true, 5f, Delay), "carried");
            Assert.IsFalse(CourseSphereRecoveryRules.ShouldReturnHome(true, CourseState.Waiting, false, -1f, Delay), "in bounds");
            Assert.IsFalse(CourseSphereRecoveryRules.ShouldReturnHome(false, CourseState.Waiting, false, 5f, Delay), "rule off");
        }

        [Test]
        public void NegativeDelay_IsTreatedAsImmediate()
        {
            Assert.IsTrue(CourseSphereRecoveryRules.ShouldReturnHome(true, CourseState.Waiting, false, 0f, -2f));
        }
    }
}
