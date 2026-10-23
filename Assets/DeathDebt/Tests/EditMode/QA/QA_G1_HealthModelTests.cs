using System;
using DeathDebt.Core.Health;
using NUnit.Framework;

namespace DeathDebt.Tests.QA
{
    /// <summary>Independent QA (G1): pure HealthModel rules from GDD Rev 2 4.3.1, written from the GDD/contract, not from engineering tests.</summary>
    public class QA_G1_HealthModelTests
    {
        const double T0 = 100.0; // exactly representable offsets (0.5, 0.25) keep boundary arithmetic exact

        [Test]
        public void HM01_Boundary_JustBeforeHalfSecondIgnored_ExactlyHalfSecondAccepted()
        {
            var h = new HealthModel(100);
            Assert.AreEqual(HitOutcome.Applied, h.ApplyHit(10, T0, 1).outcome);
            Assert.IsTrue(h.IsInvulnerable(T0 + 0.4999));
            Assert.AreEqual(HitOutcome.IgnoredInvulnerable, h.ApplyHit(10, T0 + 0.4999, 2).outcome);
            Assert.AreEqual(90, h.Current, "no damage inside window");
            Assert.IsFalse(h.IsInvulnerable(T0 + 0.5), "window is [t, t+0.5)");
            var r = h.ApplyHit(10, T0 + 0.5, 3);
            Assert.AreEqual(HitOutcome.Applied, r.outcome, "exactly 0.5 s later the hit counts");
            Assert.AreEqual(80, h.Current);
        }

        [Test]
        public void HM02_IgnoredHitDoesNotExtendWindow()
        {
            var h = new HealthModel(100);
            h.ApplyHit(10, T0, 1);
            h.ApplyHit(10, T0 + 0.4, 2); // ignored
            Assert.AreEqual(HitOutcome.Applied, h.ApplyHit(10, T0 + 0.5, 3).outcome, "ignored contact must not restart the window");
        }

        [Test]
        public void HM03_SameStep_LowThenHigh_AppliesHighestOnlyOnce()
        {
            var h = new HealthModel(100);
            h.ApplyHit(10, T0, 7);
            var r = h.ApplyHit(30, T0, 7);
            Assert.AreEqual(HitOutcome.UpgradedSameStep, r.outcome);
            Assert.AreEqual(70, h.Current, "total loss = 30, not 40");
            Assert.AreEqual(20, r.damageApplied, "only the difference");
        }

        [Test]
        public void HM04_SameStep_HighThenLow_IgnoresLow()
        {
            var h = new HealthModel(100);
            h.ApplyHit(30, T0, 7);
            var r = h.ApplyHit(10, T0, 7);
            Assert.AreEqual(HitOutcome.IgnoredSameStep, r.outcome);
            Assert.IsFalse(r.Accepted);
            Assert.AreEqual(70, h.Current);
        }

        [Test]
        public void HM05_SameStep_EqualDamage_IgnoredAndMiddleOfThreeResolves()
        {
            var h = new HealthModel(100);
            h.ApplyHit(20, T0, 7);
            Assert.AreEqual(HitOutcome.IgnoredSameStep, h.ApplyHit(20, T0, 7).outcome);
            Assert.AreEqual(HitOutcome.UpgradedSameStep, h.ApplyHit(35, T0, 7).outcome);
            Assert.AreEqual(HitOutcome.IgnoredSameStep, h.ApplyHit(25, T0, 7).outcome);
            Assert.AreEqual(65, h.Current);
        }

        [Test]
        public void HM06_SameStep_UpgradeDoesNotRestartOrExtendWindow()
        {
            var h = new HealthModel(100);
            h.ApplyHit(10, T0, 7);
            h.ApplyHit(30, T0 + 0.01, 7);
            Assert.AreEqual(HitOutcome.Applied, h.ApplyHit(5, T0 + 0.5, 8).outcome, "window still measured from the first contact of the step");
        }

        [Test]
        public void HM07_SameStep_UpgradeKills_ExactlyOneDeath_ThenIgnoredDead()
        {
            var h = new HealthModel(50);
            h.ApplyHit(10, T0, 3);
            var r = h.ApplyHit(100, T0, 3);
            Assert.IsTrue(r.died);
            Assert.AreEqual(0, h.Current);
            Assert.IsTrue(h.IsDead);
            Assert.AreEqual(HitOutcome.IgnoredDead, h.ApplyHit(100, T0, 3).outcome);
            var r2 = h.ApplyHit(100, T0 + 5, 9);
            Assert.AreEqual(HitOutcome.IgnoredDead, r2.outcome);
            Assert.IsFalse(r2.died, "died must be reported once");
            Assert.AreEqual(0, h.Heal(10), "dead cannot be healed");
        }

        [Test]
        public void HM08_ExactLethal_DiesAtZero_NoNegative()
        {
            var h = new HealthModel(30);
            var r = h.ApplyHit(30, T0, 1);
            Assert.IsTrue(r.died);
            Assert.AreEqual(0, r.healthAfter);
            var h2 = new HealthModel(30);
            var r2 = h2.ApplyHit(500, T0, 1);
            Assert.AreEqual(0, h2.Current);
            Assert.AreEqual(30, r2.damageApplied, "applied damage is clamped to remaining health");
        }

        [Test]
        public void HM09_ZeroOrNegativeDamage_NoWindow()
        {
            var h = new HealthModel(100);
            Assert.AreEqual(HitOutcome.IgnoredNoDamage, h.ApplyHit(0, T0, 1).outcome);
            Assert.AreEqual(HitOutcome.IgnoredNoDamage, h.ApplyHit(-5, T0, 1).outcome);
            Assert.IsFalse(h.IsInvulnerable(T0 + 0.01));
            Assert.AreEqual(100, h.Current, "negative damage must not heal");
            Assert.AreEqual(HitOutcome.Applied, h.ApplyHit(5, T0 + 0.01, 2).outcome);
        }

        [Test]
        public void HM10_Guard_AbsorbsWholeHit_StartsWindow_SameStepBiggerHitIgnored()
        {
            var h = new HealthModel(100);
            Assert.IsTrue(h.AddGuardCharge());
            var r = h.ApplyHit(10, T0, 1);
            Assert.AreEqual(HitOutcome.AbsorbedByGuard, r.outcome);
            Assert.AreEqual(100, h.Current);
            Assert.AreEqual(0, h.GuardCharges);
            Assert.IsTrue(r.Accepted);
            Assert.AreEqual(HitOutcome.IgnoredSameStep, h.ApplyHit(60, T0, 1).outcome, "observed rule: guard consumed the step's hit");
            Assert.AreEqual(100, h.Current);
            Assert.AreEqual(HitOutcome.IgnoredInvulnerable, h.ApplyHit(60, T0 + 0.25, 2).outcome);
            Assert.AreEqual(HitOutcome.Applied, h.ApplyHit(60, T0 + 0.5, 3).outcome);
        }

        [Test]
        public void HM11_Guard_CapAndOneChargePerHit()
        {
            var h = new HealthModel(100);
            Assert.IsTrue(h.AddGuardCharge());
            Assert.IsTrue(h.AddGuardCharge());
            Assert.IsFalse(h.AddGuardCharge(), "cap 2");
            h.ApplyHit(10, T0, 1);
            Assert.AreEqual(1, h.GuardCharges);
            h.ApplyHit(10, T0 + 1, 2);
            Assert.AreEqual(0, h.GuardCharges);
            Assert.AreEqual(100, h.Current);
            Assert.AreEqual(HitOutcome.Applied, h.ApplyHit(10, T0 + 2, 3).outcome);
            Assert.AreEqual(90, h.Current);
        }

        [Test]
        public void HM12_Heal_ClampsAndIgnoresNonPositive()
        {
            var h = new HealthModel(100);
            h.ApplyHit(30, T0, 1);
            Assert.AreEqual(0, h.Heal(0));
            Assert.AreEqual(0, h.Heal(-10));
            Assert.AreEqual(70, h.Current);
            Assert.AreEqual(30, h.Heal(1000));
            Assert.AreEqual(100, h.Current);
            Assert.AreEqual(0, h.Heal(1));
        }

        [Test]
        public void HM13_SecondLife_RevivesOnce_NoDeathReported_ThenDies()
        {
            var h = new HealthModel(100);
            h.GrantSecondLife();
            var r = h.ApplyHit(500, T0, 1);
            Assert.IsTrue(r.revived);
            Assert.IsFalse(r.died);
            Assert.IsFalse(h.IsDead);
            Assert.AreEqual(25, h.Current, "TEMP 25% of max");
            Assert.AreEqual(0, h.SecondLifeCharges);
            Assert.AreEqual(HitOutcome.IgnoredSameStep, h.ApplyHit(500, T0, 1).outcome, "nothing else lands in the revive step");
            Assert.AreEqual(HitOutcome.IgnoredInvulnerable, h.ApplyHit(500, T0 + 0.25, 2).outcome, "TEMP revive invulnerability");
            var r2 = h.ApplyHit(500, T0 + 0.5, 3);
            Assert.IsTrue(r2.died);
            Assert.IsTrue(h.IsDead);
        }

        [Test]
        public void HM14_SecondLife_TempFractionConfigurable_MinimumOne()
        {
            var h = new HealthModel(100) { ReviveHealthFraction = 0.0, ReviveStartsInvulnerability = false };
            h.GrantSecondLife();
            h.ApplyHit(500, T0, 1);
            Assert.AreEqual(1, h.Current);
            Assert.AreEqual(HitOutcome.Applied, h.ApplyHit(1, T0 + 0.5, 2).outcome);
        }

        [Test]
        public void HM15_SecondLife_TwoCharges_TwoRevives()
        {
            var h = new HealthModel(40);
            h.GrantSecondLife();
            h.GrantSecondLife();
            Assert.IsTrue(h.ApplyHit(999, T0, 1).revived);
            Assert.IsTrue(h.ApplyHit(999, T0 + 1, 2).revived);
            Assert.IsTrue(h.ApplyHit(999, T0 + 2, 3).died);
        }

        [Test]
        public void HM16_Penalty_TempDefaults_IgnoresWindow_NoNewWindow_GuardDoesNotAbsorb()
        {
            var h = new HealthModel(100);
            h.AddGuardCharge();
            var rules = PenaltyApplication.TempDefault;
            Assert.IsTrue(rules.canKill);
            Assert.IsTrue(rules.ignoresInvulnerability);
            Assert.IsFalse(rules.startsInvulnerability);
            h.ApplyPenalty(10, T0, rules);
            Assert.AreEqual(90, h.Current);
            Assert.AreEqual(1, h.GuardCharges, "guard is not consumed by a penalty");
            Assert.IsFalse(h.IsInvulnerable(T0 + 0.1), "TEMP: penalty does not start a window");
            h.ApplyHit(5, T0 + 1, 2); // absorbed by guard, starts window
            Assert.IsTrue(h.IsInvulnerable(T0 + 1.1));
            h.ApplyPenalty(10, T0 + 1.1, rules);
            Assert.AreEqual(80, h.Current);
        }

        [Test]
        public void HM17_Penalty_CanKill_EndsRun_Once()
        {
            var h = new HealthModel(20);
            var r = h.ApplyPenalty(50, T0, PenaltyApplication.TempDefault);
            Assert.IsTrue(r.died);
            Assert.AreEqual(HitOutcome.IgnoredDead, h.ApplyPenalty(5, T0 + 1, PenaltyApplication.TempDefault).outcome);
        }

        [Test]
        public void HM18_Penalty_ConfiguredCannotKill_LeavesOneHealth()
        {
            var h = new HealthModel(20);
            var rules = new PenaltyApplication { canKill = false, ignoresInvulnerability = true, startsInvulnerability = false };
            h.ApplyPenalty(500, T0, rules);
            Assert.AreEqual(1, h.Current);
            Assert.IsFalse(h.IsDead);
            var r = h.ApplyPenalty(500, T0 + 1, rules);
            Assert.AreEqual(1, h.Current);
            Assert.AreEqual(HitOutcome.IgnoredNoDamage, r.outcome);
        }

        [Test]
        public void HM19_Penalty_ConfiguredRespectsWindow_AndStartsWindow()
        {
            var h = new HealthModel(100);
            var rules = new PenaltyApplication { canKill = true, ignoresInvulnerability = false, startsInvulnerability = true };
            Assert.AreEqual(HitOutcome.Applied, h.ApplyPenalty(10, T0, rules).outcome);
            Assert.IsTrue(h.IsInvulnerable(T0 + 0.25));
            Assert.AreEqual(HitOutcome.IgnoredInvulnerable, h.ApplyPenalty(10, T0 + 0.25, rules).outcome);
            Assert.AreEqual(90, h.Current);
        }

        [Test]
        public void HM20_Penalty_ThenHazardInSameStep_HazardStillCounts()
        {
            var h = new HealthModel(100);
            h.ApplyPenalty(10, T0, PenaltyApplication.TempDefault);
            Assert.AreEqual(HitOutcome.Applied, h.ApplyHit(20, T0, 1).outcome);
            Assert.AreEqual(70, h.Current);
        }

        [Test]
        public void HM21_Penalty_NoDamageDealt_MustNotStartWindow()
        {
            // Probe: a non-lethal penalty at 1 HP deals no damage; it should not leave a hit window behind.
            var h = new HealthModel(10);
            h.ApplyPenalty(9, T0, PenaltyApplication.TempDefault);
            Assert.AreEqual(1, h.Current);
            var rules = new PenaltyApplication { canKill = false, ignoresInvulnerability = true, startsInvulnerability = true };
            var r = h.ApplyPenalty(5, T0 + 1, rules);
            Assert.AreEqual(HitOutcome.IgnoredNoDamage, r.outcome);
            Assert.IsFalse(h.IsInvulnerable(T0 + 1.1), "no damage dealt, so no invulnerability should start");
        }

        [Test]
        public void HM22_BeginRun_ResetsEverything_AtUpgradedMax()
        {
            var h = new HealthModel(100);
            h.AddGuardCharge();
            h.GrantSecondLife();
            h.ApplyHit(500, T0, 5); // guard absorbs
            h.ApplyHit(500, T0 + 1, 6); // second life revives
            h.ApplyHit(500, T0 + 2, 7); // dies
            Assert.IsTrue(h.IsDead);
            h.BeginRun(120);
            Assert.AreEqual(120, h.MaxHealth);
            Assert.AreEqual(120, h.Current);
            Assert.IsFalse(h.IsDead);
            Assert.AreEqual(0, h.GuardCharges);
            Assert.AreEqual(0, h.SecondLifeCharges);
            Assert.IsFalse(h.IsInvulnerable(T0 + 2.0), "window cleared by new run");
            Assert.AreEqual(HitOutcome.Applied, h.ApplyHit(10, T0 + 2.0, 7).outcome, "step key reuse after reset must count");
        }

        [Test]
        public void HM23_BeginRun_InvalidMax_Throws_AndKeepsState()
        {
            var h = new HealthModel(10);
            Assert.Throws<ArgumentOutOfRangeException>(() => h.BeginRun(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new HealthModel(-3));
            Assert.AreEqual(10, h.Current);
        }

        [Test]
        public void HM24_ConfigurableWindow_Applies()
        {
            var h = new HealthModel(100) { InvulnerabilitySeconds = 1.0 };
            h.ApplyHit(1, T0, 1);
            Assert.AreEqual(HitOutcome.IgnoredInvulnerable, h.ApplyHit(1, T0 + 0.75, 2).outcome);
            Assert.AreEqual(HitOutcome.Applied, h.ApplyHit(1, T0 + 1.0, 3).outcome);
        }

        [Test]
        public void HM25_Fuzz_InvariantsHold()
        {
            var rnd = new Random(12345);
            for (int run = 0; run < 200; run++)
            {
                var h = new HealthModel(rnd.Next(1, 200));
                double now = 0; long step = 0; int deaths = 0;
                for (int i = 0; i < 300; i++)
                {
                    now += rnd.Next(0, 4) * 0.25;
                    if (rnd.Next(3) == 0) step++;
                    int op = rnd.Next(10);
                    HitResult r = default(HitResult);
                    if (op < 6) r = h.ApplyHit(rnd.Next(-2, 60), now, step);
                    else if (op == 6) h.Heal(rnd.Next(-5, 50));
                    else if (op == 7) h.AddGuardCharge();
                    else if (op == 8) r = h.ApplyPenalty(rnd.Next(-2, 30), now, PenaltyApplication.TempDefault);
                    else if (rnd.Next(8) == 0) h.GrantSecondLife();
                    if (r.died) deaths++;
                    Assert.GreaterOrEqual(h.Current, 0);
                    Assert.LessOrEqual(h.Current, h.MaxHealth);
                    if (h.IsDead) Assert.AreEqual(0, h.Current);
                }
                Assert.LessOrEqual(deaths, 1, "died reported at most once per run");
            }
        }
    }
}
