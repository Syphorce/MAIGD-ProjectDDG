using DeathDebt.Core.Health;
using NUnit.Framework;

namespace DeathDebt.Tests.Core
{
    /// <summary>GDD Rev 2 §4.3.1 Health pool rules, without Unity (M2-T04, M2-T05 logic level).</summary>
    public class HealthModelTests
    {
        [Test]
        public void NewRun_StartsFull_AtUpgradedMax()
        {
            var h = new HealthModel(100);
            Assert.AreEqual(100, h.Current);
            h.ApplyHit(30, 0, 1);
            h.BeginRun(120);
            Assert.AreEqual(120, h.MaxHealth);
            Assert.AreEqual(120, h.Current, "A new run starts at the upgraded maximum");
            Assert.IsFalse(h.IsInvulnerable(0.1));
        }

        [TestCase(10)]
        [TestCase(35)]
        [TestCase(99)]
        public void VariableDamage_RemovesExactlyThatMuch(int damage)
        {
            var h = new HealthModel(100);
            var r = h.ApplyHit(damage, 0, 1);
            Assert.AreEqual(HitOutcome.Applied, r.outcome);
            Assert.AreEqual(damage, r.damageApplied);
            Assert.AreEqual(100 - damage, h.Current);
        }

        [Test]
        public void Invulnerability_IsHalfSecond_Boundaries()
        {
            var h = new HealthModel(100);
            h.ApplyHit(10, 1.0, 1);
            Assert.AreEqual(0.5, h.InvulnerabilitySeconds, 1e-9);
            Assert.AreEqual(HitOutcome.IgnoredInvulnerable, h.ApplyHit(10, 1.0001, 2).outcome);
            Assert.AreEqual(HitOutcome.IgnoredInvulnerable, h.ApplyHit(10, 1.4999, 3).outcome);
            Assert.AreEqual(90, h.Current);
            Assert.AreEqual(HitOutcome.Applied, h.ApplyHit(10, 1.5, 4).outcome, "The window ends exactly 0.5 s after the hit");
            Assert.AreEqual(80, h.Current);
        }

        [Test]
        public void SameStepContacts_HighestDamageWins_OrderIndependent()
        {
            var a = new HealthModel(100);
            a.ApplyHit(10, 0, 7);
            Assert.AreEqual(HitOutcome.UpgradedSameStep, a.ApplyHit(30, 0, 7).outcome);
            Assert.AreEqual(HitOutcome.IgnoredSameStep, a.ApplyHit(20, 0, 7).outcome);

            var b = new HealthModel(100);
            b.ApplyHit(30, 0, 7);
            Assert.AreEqual(HitOutcome.IgnoredSameStep, b.ApplyHit(10, 0, 7).outcome);
            Assert.AreEqual(HitOutcome.IgnoredSameStep, b.ApplyHit(30, 0, 7).outcome);

            Assert.AreEqual(70, a.Current);
            Assert.AreEqual(a.Current, b.Current, "Same result whatever order the contacts arrive in");
            Assert.IsTrue(a.IsInvulnerable(0.2));
        }

        [Test]
        public void NextStep_InsideWindow_IsIgnored()
        {
            var h = new HealthModel(100);
            h.ApplyHit(10, 0, 1);
            Assert.AreEqual(HitOutcome.IgnoredInvulnerable, h.ApplyHit(50, 0.02, 2).outcome);
            Assert.AreEqual(90, h.Current);
        }

        [Test]
        public void ZeroHealth_DiesOnce_FurtherHitsIgnored()
        {
            var h = new HealthModel(30);
            var r1 = h.ApplyHit(20, 0, 1);
            Assert.IsFalse(r1.died);
            var r2 = h.ApplyHit(25, 1, 2);
            Assert.IsTrue(r2.died);
            Assert.AreEqual(10, r2.damageApplied, "Health floors at 0");
            Assert.AreEqual(0, h.Current);
            Assert.IsTrue(h.IsDead);
            var r3 = h.ApplyHit(25, 2, 3);
            Assert.AreEqual(HitOutcome.IgnoredDead, r3.outcome);
            Assert.IsFalse(r3.died, "Death is reported once");
            Assert.AreEqual(0, h.Heal(50), "No healing after death");
        }

        [Test]
        public void SameStepUpgrade_CanKill()
        {
            var h = new HealthModel(25);
            Assert.IsFalse(h.ApplyHit(10, 0, 1).died);
            var r = h.ApplyHit(40, 0, 1);
            Assert.IsTrue(r.died);
            Assert.AreEqual(0, h.Current);
        }

        [Test]
        public void Heal_ClampsToMax()
        {
            var h = new HealthModel(100);
            h.ApplyHit(30, 0, 1);
            Assert.AreEqual(20, h.Heal(20));
            Assert.AreEqual(90, h.Current);
            Assert.AreEqual(10, h.Heal(50), "Only up to max");
            Assert.AreEqual(100, h.Current);
            Assert.AreEqual(0, h.Heal(5));
            Assert.AreEqual(0, h.Heal(-5));
        }

        [Test]
        public void Guard_AbsorbsWholeHit_ThenWindow_AndBlocksSameStep()
        {
            var h = new HealthModel(100);
            Assert.IsTrue(h.AddGuardCharge());
            Assert.IsTrue(h.AddGuardCharge());
            Assert.IsFalse(h.AddGuardCharge(), "Capped at MaxGuardCharges");
            var r = h.ApplyHit(40, 0, 1);
            Assert.AreEqual(HitOutcome.AbsorbedByGuard, r.outcome);
            Assert.IsTrue(r.Accepted);
            Assert.AreEqual(HitOutcome.IgnoredSameStep, h.ApplyHit(90, 0, 1).outcome, "Guarded step absorbs every contact in it");
            Assert.AreEqual(100, h.Current);
            Assert.AreEqual(1, h.GuardCharges);
            Assert.IsTrue(h.IsInvulnerable(0.4));
        }

        [Test]
        public void SecondLife_RevivesOnce_ThenDeath()
        {
            var h = new HealthModel(100);
            h.GrantSecondLife();
            var r = h.ApplyHit(150, 0, 1);
            Assert.IsTrue(r.revived);
            Assert.IsFalse(r.died);
            Assert.IsFalse(h.IsDead);
            Assert.AreEqual(25, h.Current, "TEMP revive Health: 25% of max");
            Assert.AreEqual(0, h.SecondLifeCharges);
            var r2 = h.ApplyHit(150, 5, 2);
            Assert.IsTrue(r2.died);
        }

        [Test]
        public void SecondLife_ClearsOnNewRun()
        {
            var h = new HealthModel(100);
            h.GrantSecondLife();
            h.AddGuardCharge();
            h.BeginRun(100);
            Assert.AreEqual(0, h.SecondLifeCharges);
            Assert.AreEqual(0, h.GuardCharges);
        }

        [Test]
        public void Penalty_TempDefault_IgnoresWindow_DoesNotStartWindow_CanKill()
        {
            var h = new HealthModel(100);
            h.ApplyHit(10, 0, 1);
            var r = h.ApplyPenalty(10, 0.1, PenaltyApplication.TempDefault);
            Assert.AreEqual(HitOutcome.Applied, r.outcome, "TEMP: penalty is not blocked by hazard invulnerability");
            Assert.AreEqual(80, h.Current);

            var fresh = new HealthModel(100);
            fresh.ApplyPenalty(10, 0, PenaltyApplication.TempDefault);
            Assert.IsFalse(fresh.IsInvulnerable(0.1), "TEMP: penalty does not start a window");

            var low = new HealthModel(100);
            low.ApplyHit(95, 0, 1);
            Assert.IsTrue(low.ApplyPenalty(10, 5, PenaltyApplication.TempDefault).died, "TEMP: penalty can end the run");
        }

        [Test]
        public void Penalty_ConfiguredNonLethal_LeavesOneHealth()
        {
            var h = new HealthModel(100);
            h.ApplyHit(95, 0, 1);
            var rules = PenaltyApplication.TempDefault;
            rules.canKill = false;
            var r = h.ApplyPenalty(10, 5, rules);
            Assert.AreEqual(1, h.Current);
            Assert.IsFalse(r.died);
        }

        [Test]
        public void Penalty_NotAbsorbedByGuard()
        {
            var h = new HealthModel(100);
            h.AddGuardCharge();
            h.ApplyPenalty(10, 0, PenaltyApplication.TempDefault);
            Assert.AreEqual(90, h.Current);
            Assert.AreEqual(1, h.GuardCharges);
        }

        [Test]
        public void ZeroOrNegativeDamage_DoesNothing()
        {
            var h = new HealthModel(100);
            Assert.AreEqual(HitOutcome.IgnoredNoDamage, h.ApplyHit(0, 0, 1).outcome);
            Assert.IsFalse(h.IsInvulnerable(0.1), "A zero-damage contact doesn't start a window");
            Assert.AreEqual(100, h.Current);
        }
    }
}
