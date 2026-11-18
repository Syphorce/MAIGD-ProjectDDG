using NUnit.Framework;

namespace DeathDebt.Experimental.CourseKit.Tests
{
    // Engineering (L1) tests for the impact-confetti presentation rules (TNC F08 order, 2026-11-18).
    // Expected values come from the order: Light < Medium < Heavy particle amounts; ignored/blocked hits show nothing;
    // the burst follows the course's own accepted-hit decision (CourseImpactRules.Decide), never a new threshold.

    [TestFixture, Category("CourseKit"), Category("Confetti")]
    public class CourseConfettiRulesTests
    {
        static ImpactDecision Decide(CourseImpactTier tier, bool down = false, bool immune = false)
        {
            return CourseImpactRules.Decide(tier, ImpactTierRules.Default, down, immune, true);
        }

        static int Count(ImpactDecision d, ConfettiRehitMode mode = ConfettiRehitMode.LightAmount)
        {
            return CourseConfettiRules.BurstCount(d, ConfettiAmounts.Default, mode);
        }

        [Test]
        public void AcceptedTiers_StrictlyIncrease_LightMediumHeavy()
        {
            int l = Count(Decide(CourseImpactTier.Light));
            int m = Count(Decide(CourseImpactTier.Medium));
            int h = Count(Decide(CourseImpactTier.Heavy));
            Assert.That(l, Is.GreaterThan(0));
            Assert.That(m, Is.GreaterThan(l));
            Assert.That(h, Is.GreaterThan(m));
        }

        [Test]
        public void IgnoredHits_ShowNothing()
        {
            Assert.That(Count(Decide(CourseImpactTier.Weak)), Is.EqualTo(0), "weak");
            Assert.That(Count(Decide(CourseImpactTier.Light, down: true)), Is.EqualTo(0), "light while down");
            Assert.That(Count(Decide(CourseImpactTier.Medium, immune: true)), Is.EqualTo(0), "medium during post-recovery immunity");
            Assert.That(Count(Decide(CourseImpactTier.Heavy, immune: true)), Is.EqualTo(0), "heavy during post-recovery immunity");
        }

        [Test]
        public void Rehit_FollowsMode()
        {
            var d = Decide(CourseImpactTier.Heavy, down: true);
            Assume.That(d.rehit && !d.ignored && d.damage == 0, "precondition: a heavy hit on a downed body is a re-hit shove without damage");
            Assert.That(Count(d, ConfettiRehitMode.None), Is.EqualTo(0));
            Assert.That(Count(d, ConfettiRehitMode.LightAmount), Is.EqualTo(ConfettiAmounts.Default.light));
            Assert.That(Count(d, ConfettiRehitMode.SameTier), Is.EqualTo(ConfettiAmounts.Default.heavy));
        }

        [Test]
        public void Sanitized_KeepsStrictOrder_ForBadInspectorValues()
        {
            var bad = new ConfettiAmounts { light = 0, medium = 0, heavy = -5 }.Sanitized();
            Assert.That(bad.light, Is.GreaterThanOrEqualTo(1));
            Assert.That(bad.medium, Is.GreaterThan(bad.light));
            Assert.That(bad.heavy, Is.GreaterThan(bad.medium));

            var equal = new ConfettiAmounts { light = 20, medium = 20, heavy = 20 }.Sanitized();
            Assert.That(equal.medium, Is.GreaterThan(equal.light));
            Assert.That(equal.heavy, Is.GreaterThan(equal.medium));

            var good = new ConfettiAmounts { light = 5, medium = 30, heavy = 90 }.Sanitized();
            Assert.That(good.light, Is.EqualTo(5));
            Assert.That(good.medium, Is.EqualTo(30));
            Assert.That(good.heavy, Is.EqualTo(90));
        }

        [Test]
        public void Duplicate_SameSourceSameOrLowerTier_WithinWindow()
        {
            Assert.That(CourseConfettiRules.IsDuplicate("door", 10.0, CourseImpactTier.Medium, "door", 10.05, CourseImpactTier.Medium, 0.1f), Is.True);
            Assert.That(CourseConfettiRules.IsDuplicate("door", 10.0, CourseImpactTier.Medium, "door", 10.05, CourseImpactTier.Light, 0.1f), Is.True);
            Assert.That(CourseConfettiRules.IsDuplicate("door", 10.0, CourseImpactTier.Medium, "door", 10.05, CourseImpactTier.Heavy, 0.1f), Is.False, "escalation is shown");
            Assert.That(CourseConfettiRules.IsDuplicate("door", 10.0, CourseImpactTier.Medium, "door", 10.25, CourseImpactTier.Medium, 0.1f), Is.False, "outside the window");
            Assert.That(CourseConfettiRules.IsDuplicate("door", 10.0, CourseImpactTier.Medium, "sweeper", 10.05, CourseImpactTier.Medium, 0.1f), Is.False, "other source");
            Assert.That(CourseConfettiRules.IsDuplicate(null, 10.0, CourseImpactTier.Medium, "door", 10.05, CourseImpactTier.Medium, 0.1f), Is.False, "nothing shown yet");
            Assert.That(CourseConfettiRules.IsDuplicate("door", 10.0, CourseImpactTier.Medium, "door", 10.05, CourseImpactTier.Medium, 0f), Is.False, "window off");
        }
    }
}
