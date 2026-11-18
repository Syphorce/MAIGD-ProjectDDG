using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace DeathDebt.Experimental.CourseKit.Tests
{
    // Engineering (L1) tests for PT-04b (HCD decision 2026-11-18): two dispensers side by side per lane alternate,
    // A releases, 3 s later B, 3 s later A again; the warning stays before every release; no simultaneous firing,
    // no queued bursts and no broken alternation after an obstruction clears.
    // The dispenser is modelled the way CourseTumblerSpawner behaves: warning W seconds, then release if the release
    // volume is clear, otherwise retry every Postpone seconds.

    [TestFixture, Category("CourseKit"), Category("Dispenser")]
    public class CourseAlternatingCadenceTests
    {
        const float Gap = 3f, Warn = 1.5f, First = 2f, Postpone = 0.5f, Dt = 1f / 60f;

        struct Release { public int who; public float t; }

        /// <summary>Runs the cadence plus two modelled dispensers from t=0 to <paramref name="until"/>.</summary>
        static List<Release> Simulate(float until, Func<int, float, bool> blocked, out CourseAlternatingCadence c)
        {
            c = new CourseAlternatingCadence(2, Gap, Warn, First);
            c.Restart(0f);
            var rel = new List<Release>();
            int holder = -1; float releaseAt = 0f;
            for (float t = 0f; t <= until; t += Dt)
            {
                if (c.ShouldStartTurn(t)) { c.TurnStarted(); holder = c.Turn; releaseAt = t + Warn; }
                if (holder >= 0 && t >= releaseAt)
                {
                    if (blocked(holder, t)) releaseAt = t + Postpone;
                    else { rel.Add(new Release { who = holder, t = t }); c.TurnReleased(t); holder = -1; }
                }
            }
            return rel;
        }

        [Test]
        public void Clear_AReleasesThenBThreeSecondsLaterThenAAgain()
        {
            CourseAlternatingCadence c;
            var r = Simulate(20f, (i, t) => false, out c);
            Assert.That(r.Count, Is.GreaterThanOrEqualTo(5));
            Assert.That(r[0].who, Is.EqualTo(0), "A first");
            Assert.That(r[0].t, Is.EqualTo(First + Warn).Within(2 * Dt), "first release after the first delay and one warning");
            for (int i = 1; i < r.Count; i++)
            {
                Assert.That(r[i].who, Is.EqualTo(i % 2), "strict A, B, A, B order");
                Assert.That(r[i].t - r[i - 1].t, Is.EqualTo(Gap).Within(2 * Dt), "3 s release to release");
            }
        }

        [Test]
        public void ObstructedA_BWaitsAndReleasesExactlyOneGapAfterAsLateRelease()
        {
            CourseAlternatingCadence c;
            // A's first release volume is occupied from 3 s to 4.7 s (A is due at 3.5 s).
            var r = Simulate(20f, (i, t) => i == 0 && t >= 3f && t < 4.7f, out c);
            Assert.That(r[0].who, Is.EqualTo(0));
            Assert.That(r[0].t, Is.GreaterThanOrEqualTo(4.7f), "A held while blocked");
            Assert.That(r[0].t, Is.LessThan(4.7f + Postpone + 2 * Dt), "A released at the first retry after the volume cleared");
            Assert.That(r[1].who, Is.EqualTo(1), "then B, never A twice");
            Assert.That(r[1].t - r[0].t, Is.EqualTo(Gap).Within(2 * Dt), "B one full gap after A's actual release");
            Assert.That(r[2].who, Is.EqualTo(0));
            Assert.That(r[2].t - r[1].t, Is.EqualTo(Gap).Within(2 * Dt));
        }

        [Test]
        public void LongObstruction_NoBurstNoSimultaneousNoCatchUp()
        {
            CourseAlternatingCadence c;
            // B blocked for 10 s once it holds the turn.
            var r = Simulate(40f, (i, t) => i == 1 && t >= 6f && t < 16f, out c);
            for (int i = 1; i < r.Count; i++)
            {
                Assert.That(r[i].t - r[i - 1].t, Is.GreaterThanOrEqualTo(Gap - 2 * Dt), "never closer than one gap (no burst, never together)");
                Assert.That(r[i].who, Is.Not.EqualTo(r[i - 1].who), "alternation never broken");
            }
            int afterClear = r.FindIndex(x => x.t >= 16f);
            Assert.That(afterClear, Is.GreaterThan(0));
            Assert.That(r[afterClear].who, Is.EqualTo(1), "the blocked dispenser releases first when it clears");
            Assert.That(r[afterClear + 1].t - r[afterClear].t, Is.EqualTo(Gap).Within(2 * Dt), "then the normal 3 s cadence, no catch-up");
        }

        [Test]
        public void EveryReleaseHasAFullWarningAndWarningsNeverOverlap()
        {
            var c = new CourseAlternatingCadence(2, Gap, Warn, First);
            c.Restart(0f);
            float lastRelease = float.NegativeInfinity;
            int holder = -1; float warnStart = 0f, releaseAt = 0f; int releases = 0;
            for (float t = 0f; t <= 30f; t += Dt)
            {
                if (c.ShouldStartTurn(t))
                {
                    Assert.That(holder, Is.EqualTo(-1), "a new warning never starts while another dispenser holds the turn");
                    Assert.That(t, Is.GreaterThanOrEqualTo(lastRelease), "the next warning starts after the previous release");
                    c.TurnStarted(); holder = c.Turn; warnStart = t; releaseAt = t + Warn;
                }
                if (holder >= 0 && t >= releaseAt)
                {
                    Assert.That(t - warnStart, Is.GreaterThanOrEqualTo(Warn - 1e-4f), "full warning before the release");
                    c.TurnReleased(t); lastRelease = t; holder = -1; releases++;
                }
            }
            Assert.That(releases, Is.GreaterThan(5));
        }

        [Test]
        public void TurnWithoutRelease_PassesTheTurnOnAndKeepsTheGap()
        {
            var c = new CourseAlternatingCadence(2, Gap, Warn, First);
            c.Restart(0f);
            Assert.IsTrue(c.ShouldStartTurn(First));
            c.TurnStarted();
            c.TurnAbandoned(First + Warn);     // e.g. no cube available at release time
            Assert.That(c.Turn, Is.EqualTo(1));
            Assert.IsFalse(c.InTurn);
            Assert.That(c.NextWarningAt + Warn - (First + Warn), Is.EqualTo(Gap).Within(1e-4f), "B still releases one gap after A's slot");
        }

        [Test]
        public void Restart_GivesTheTurnBackToAAfterTheFirstDelay()
        {
            var c = new CourseAlternatingCadence(2, Gap, Warn, First);
            c.Restart(0f);
            c.TurnStarted(); c.TurnReleased(3.5f);
            Assert.That(c.Turn, Is.EqualTo(1));
            c.Restart(10f);
            Assert.That(c.Turn, Is.EqualTo(0));
            Assert.IsFalse(c.InTurn);
            Assert.That(c.NextWarningAt, Is.EqualTo(10f + First).Within(1e-5f));
            Assert.That(c.TurnsStarted, Is.EqualTo(0));
        }

        [Test]
        public void GapShorterThanWarning_IsRaisedSoWarningsCannotOverlap()
        {
            var c = new CourseAlternatingCadence(2, 1f, Warn, First);
            Assert.That(c.Gap, Is.EqualTo(Warn));
        }
    }
}
