using DeathDebt.Core.Health;
using NUnit.Framework;

namespace DeathDebt.Tests.Core
{
    /// <summary>
    /// TNC-F06-006 requirement F06-REQ-E1 (HCD L-03/L-04, 2026-11-16): the opt-in distinct-projectile path skips ONLY the post-hit
    /// window. The default 3-argument path is unchanged; death, no-damage, the same-step rule, Guard and the start of a fresh
    /// window still apply on the opt-in path.
    /// </summary>
    [Category("F06")]
    public class F06DistinctProjectileHealthTests
    {
        [Test]
        public void F06_E1_01_default_path_still_rejects_inside_the_window()
        {
            var h = new HealthModel(100);
            h.ApplyHit(20, 1.0, 1);
            Assert.AreEqual(HitOutcome.IgnoredInvulnerable, h.ApplyHit(20, 1.2, 2).outcome);
            Assert.AreEqual(HitOutcome.IgnoredInvulnerable, h.ApplyHit(20, 1.2, 3, false).outcome);
            Assert.AreEqual(80, h.Current);
        }

        [Test]
        public void F06_E1_02_distinct_projectile_damages_inside_the_window_and_restarts_it()
        {
            var h = new HealthModel(100);
            h.ApplyHit(20, 1.0, 1);
            var r = h.ApplyHit(25, 1.1, 2, true);
            Assert.AreEqual(HitOutcome.Applied, r.outcome);
            Assert.AreEqual(25, r.damageApplied);
            Assert.AreEqual(55, h.Current);
            Assert.AreEqual(1.6, h.InvulnerableUntil, 1e-9, "a fresh window starts at the distinct hit");
            Assert.AreEqual(HitOutcome.IgnoredInvulnerable, h.ApplyHit(10, 1.3, 3).outcome, "the normal path still respects that window");
        }

        [Test]
        public void F06_E1_03_same_step_rule_still_applies_on_the_distinct_path()
        {
            var h = new HealthModel(100);
            h.ApplyHit(20, 1.0, 7);
            Assert.AreEqual(HitOutcome.IgnoredSameStep, h.ApplyHit(20, 1.0, 7, true).outcome);
            Assert.AreEqual(80, h.Current);
        }

        [Test]
        public void F06_E1_04_guard_still_absorbs_on_the_distinct_path()
        {
            var h = new HealthModel(100);
            h.ApplyHit(20, 1.0, 1);
            Assert.IsTrue(h.AddGuardCharge());
            Assert.AreEqual(HitOutcome.AbsorbedByGuard, h.ApplyHit(30, 1.1, 2, true).outcome);
            Assert.AreEqual(80, h.Current);
        }

        [Test]
        public void F06_E1_05_dead_and_zero_damage_still_ignored()
        {
            var h = new HealthModel(30);
            h.ApplyHit(30, 1.0, 1);
            Assert.IsTrue(h.IsDead);
            Assert.AreEqual(HitOutcome.IgnoredDead, h.ApplyHit(30, 1.1, 2, true).outcome);
            var h2 = new HealthModel(100);
            Assert.AreEqual(HitOutcome.IgnoredNoDamage, h2.ApplyHit(0, 0, 1, true).outcome);
        }

        [Test]
        public void F06_E1_06_fatal_distinct_hit_kills()
        {
            var h = new HealthModel(40);
            h.ApplyHit(25, 1.0, 1);
            var r = h.ApplyHit(25, 1.2, 2, true);
            Assert.IsTrue(h.IsDead);
            Assert.AreEqual(0, h.Current);
            Assert.IsTrue(r.Accepted);
        }
    }
}
