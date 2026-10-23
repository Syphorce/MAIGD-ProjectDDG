using System;
using DeathDebt.Core.Economy;
using DeathDebt.Core.Health;
using DeathDebt.Core.Run;
using NUnit.Framework;

namespace DeathDebt.Tests.QA
{
    /// <summary>
    /// Independent QA (G2): HCD Decisions D1 (zero-cash) and D2 (partial-cash) penalty conversion, derived from the HCD
    /// G2 authorization §3 and GDD §5.5/§8.4. Oracle formula: Z = max(1, ceil(Max × 10%)); damage = 0 when the assessed
    /// penalty is 0 or covered, else min(Z, max(1, ceil(Z × Shortfall / Assessed))).
    /// </summary>
    public class QA_G2_CorePenaltyTests
    {
        static int Oracle(int maxHealth, long assessed, long cash, decimal percent = 0.10m)
        {
            if (assessed <= 0) return 0;
            long shortfall = Math.Max(0, assessed - Math.Max(0, cash));
            if (shortfall == 0) return 0;
            int z = (int)Math.Max(1m, decimal.Ceiling(maxHealth * percent));
            int d = (int)decimal.Ceiling(z * (decimal)shortfall / assessed);
            return Math.Min(z, Math.Max(1, d));
        }

        // ---------- ConvertShortfall: HCD examples at 100 max Health ----------

        [TestCase(100L, 100L, 0, TestName = "PC01_HCD_100of100_Covered_0HP")]
        [TestCase(100L, 50L, 5, TestName = "PC01_HCD_100with50_5HP")]
        [TestCase(100L, 1L, 10, TestName = "PC01_HCD_100with1_10HP")]
        [TestCase(100L, 0L, 10, TestName = "PC01_HCD_100with0_10HP")]
        public void PC01_ConvertShortfall_HcdExamples(long assessed, long cash, int expected)
        {
            Assert.AreEqual(expected, PenaltyCalculator.ConvertShortfall(new PenaltyConfig(), 100, 100, assessed, cash));
        }

        // ---------- the spec rounds the zero-cash penalty first, then the fraction (not ceil(max × 10% × fraction)) ----------

        [TestCase(91, 100L, 5L, 10, 9, TestName = "PC02_Max91_95pctShortfall_10HP_not9")]
        [TestCase(91, 100L, 25L, 8, 7, TestName = "PC02_Max91_75pctShortfall_8HP_not7")]
        [TestCase(11, 100L, 40L, 2, 1, TestName = "PC02_Max11_60pctShortfall_2HP_not1")]
        [TestCase(37, 1000L, 500L, 2, 2, TestName = "PC02_Max37_50pctShortfall_2HP")]
        public void PC02_ConvertShortfall_RoundsZeroCashPenaltyFirst(int max, long assessed, long cash, int expected, int naive)
        {
            Assert.AreEqual(expected, Oracle(max, assessed, cash), "oracle self-check");
            int actual = PenaltyCalculator.ConvertShortfall(new PenaltyConfig(), max, max, assessed, cash);
            Assert.AreEqual(expected, actual, "ceil(ceil(max×10%)×fraction) expected; naive formula would give " + naive);
        }

        [Test]
        public void PC03_ConvertShortfall_MatchesOracle_AcrossGrid()
        {
            int checkedCases = 0;
            foreach (int max in new[] { 1, 5, 9, 10, 11, 19, 25, 37, 50, 91, 95, 99, 100, 101, 150, 250 })
                foreach (long assessed in new[] { 1L, 3L, 7L, 100L, 333L, 1000L, 25000L })
                    for (int k = 0; k <= 20; k++)
                    {
                        long cash = assessed * k / 20 + (k % 3 == 0 ? 0 : 1);
                        int expected = Oracle(max, assessed, cash);
                        int actual = PenaltyCalculator.ConvertShortfall(new PenaltyConfig(), max, max, assessed, cash);
                        Assert.AreEqual(expected, actual, "max=" + max + " assessed=" + assessed + " cash=" + cash);
                        checkedCases++;
                    }
            Assert.Greater(checkedCases, 1000);
        }

        [Test]
        public void PC04_ConvertShortfall_MinimumOneHp_WhenShortfallPositive()
        {
            // shortfall $1 of $1,000,000 at 100 max: ceil(10 × 1e-6) = 1
            Assert.AreEqual(1, PenaltyCalculator.ConvertShortfall(new PenaltyConfig(), 100, 100, 1000000, 999999));
            // tiny max Health: zero-cash penalty itself is at least 1
            Assert.AreEqual(1, PenaltyCalculator.ConvertShortfall(new PenaltyConfig(), 1, 1, 100, 0));
            Assert.AreEqual(1, PenaltyCalculator.ConvertShortfall(new PenaltyConfig(), 4, 4, 100, 99));
        }

        [Test]
        public void PC05_ConvertShortfall_CappedAtZeroCashPenalty()
        {
            foreach (int max in new[] { 1, 10, 55, 100, 999 })
            {
                int z = Oracle(max, 1, 0);
                foreach (long cash in new long[] { 0, -1, -1000 })
                    Assert.AreEqual(z, PenaltyCalculator.ConvertShortfall(new PenaltyConfig(), max, max, 100, cash), "max=" + max + " cash=" + cash);
            }
        }

        [Test]
        public void PC06_ConvertShortfall_NoConversion_WhenAssessedZeroOrCovered()
        {
            var c = new PenaltyConfig();
            Assert.AreEqual(0, PenaltyCalculator.ConvertShortfall(c, 100, 100, 0, 0), "assessed 0, cash 0");
            Assert.AreEqual(0, PenaltyCalculator.ConvertShortfall(c, 100, 100, 0, 50), "assessed 0, cash 50");
            Assert.AreEqual(0, PenaltyCalculator.ConvertShortfall(c, 100, 100, -10, 0), "negative assessed");
            Assert.AreEqual(0, PenaltyCalculator.ConvertShortfall(c, 100, 100, 100, 100), "exactly covered");
            Assert.AreEqual(0, PenaltyCalculator.ConvertShortfall(c, 100, 100, 100, 5000), "over-covered");
        }

        [Test]
        public void PC07_ZeroCashPenalty_PercentIsConfigurable_AndBasisIsMaxHealth()
        {
            var c = new PenaltyConfig { Percent = 0.20m };
            Assert.AreEqual(20, PenaltyCalculator.ConvertShortfall(c, 100, 100, 100, 0));
            Assert.AreEqual(10, PenaltyCalculator.ConvertShortfall(c, 100, 100, 100, 50));
            // D1 base is MAX Health: current Health must not change the amount.
            var d = new PenaltyConfig();
            Assert.AreEqual(10, PenaltyCalculator.ConvertShortfall(d, 100, 7, 100, 0), "current 7 of max 100");
            Assert.AreEqual(10, PenaltyCalculator.ComputeDamage(d, 100, 7), "ComputeDamage current 7 of max 100");
        }

        [Test]
        public void PC08_DefaultPenaltyFlags_MatchD1()
        {
            var c = new PenaltyConfig();
            Assert.IsTrue(c.CanKill, "D1: can kill");
            Assert.IsTrue(c.IgnoresInvulnerability, "D1: bypasses post-hit invulnerability");
            Assert.IsFalse(c.StartsInvulnerability, "D1: does not start a new window");
            Assert.AreEqual(0.10m, c.Percent);
            Assert.AreEqual(ShortfallPolicy.TakeCashThenProportionalHealth, new EconomyConfig().Shortfall, "D2 is the default policy");
        }

        // ---------- EconomyService.ApplyFinancialPenalty: cash side ----------

        [TestCase(100L, 100L, 100L, 0, TestName = "PE01_100of100_Takes100_0HP")]
        [TestCase(100L, 50L, 50L, 5, TestName = "PE01_100with50_Takes50_5HP")]
        [TestCase(100L, 1L, 1L, 10, TestName = "PE01_100with1_Takes1_10HP")]
        [TestCase(100L, 0L, 0L, 10, TestName = "PE01_100with0_Takes0_10HP")]
        [TestCase(100L, 250L, 100L, 0, TestName = "PE01_100with250_Takes100_0HP")]
        public void PE01_FinancialPenalty_HcdExamples_CashAndHealth(long penalty, long cash, long expectedTaken, int expectedHp)
        {
            var env = new QA_G2_CoreEnv(QA_G2_CoreEnv.NoDeduction());
            Assert.IsTrue(env.Eco.StartRun("r").IsApplied);
            if (cash > 0) Assert.IsTrue(env.Eco.Payout("seed", cash).IsApplied);
            long debt = env.Eco.Debt;
            long wallet = env.Eco.Wallet;

            var r = env.Eco.ApplyFinancialPenalty("pen", penalty, 100, 100);

            Assert.IsTrue(r.IsApplied, r.Reason.ToString());
            Assert.AreEqual(-expectedTaken, r.CarriedCashDelta, "cash taken");
            Assert.AreEqual(cash - expectedTaken, env.Eco.CarriedCash, "carried after");
            Assert.GreaterOrEqual(env.Eco.CarriedCash, 0, "never negative cash");
            Assert.AreEqual(debt, env.Eco.Debt, "a penalty never changes debt");
            Assert.AreEqual(wallet, env.Eco.Wallet, "a penalty never changes the wallet");
            Assert.AreEqual(0, r.DebtDelta);
            if (expectedHp == 0) Assert.IsNull(r.HealthPenalty, "no Health conversion");
            else
            {
                Assert.IsNotNull(r.HealthPenalty, "Health conversion expected");
                Assert.AreEqual(expectedHp, r.HealthPenalty.Damage);
                Assert.IsTrue(r.HealthPenalty.CanKill);
                Assert.IsTrue(r.HealthPenalty.IgnoresInvulnerability);
                Assert.IsFalse(r.HealthPenalty.StartsInvulnerability);
            }
        }

        [Test]
        public void PE02_FinancialPenalty_NonHundredMax_ThroughEconomy()
        {
            var env = new QA_G2_CoreEnv(QA_G2_CoreEnv.NoDeduction());
            env.Eco.StartRun("r");
            env.Eco.Payout("seed", 5);
            var r = env.Eco.ApplyFinancialPenalty("pen", 100, 91, 91);
            Assert.AreEqual(0, env.Eco.CarriedCash);
            Assert.IsNotNull(r.HealthPenalty);
            Assert.AreEqual(10, r.HealthPenalty.Damage, "max 91, 95% shortfall: ceil(10 × 0.95) = 10");
        }

        [Test]
        public void PE03_FinancialPenalty_IsAppliedOnce_PerTransactionId()
        {
            var env = new QA_G2_CoreEnv(QA_G2_CoreEnv.NoDeduction());
            env.Eco.StartRun("r");
            env.Eco.Payout("seed", 150);
            Assert.IsTrue(env.Eco.ApplyFinancialPenalty("pen", 100, 100, 100).IsApplied);
            var again = env.Eco.ApplyFinancialPenalty("pen", 100, 100, 100);
            Assert.IsTrue(again.IsDuplicate);
            Assert.IsNull(again.HealthPenalty, "a duplicate must not hand out Health damage again");
            Assert.AreEqual(50, env.Eco.CarriedCash);
        }

        [Test]
        public void PE04_FinancialPenalty_DebtNeverIncreased_EvenWhenDebtIsZero()
        {
            var env = new QA_G2_CoreEnv(QA_G2_CoreEnv.NoDeduction());
            env.SetDebt(0);
            env.Eco.StartRun("r");
            var r = env.Eco.ApplyFinancialPenalty("pen", 1000000, 100, 100);
            Assert.IsTrue(r.IsApplied);
            Assert.AreEqual(0, env.Eco.Debt);
            Assert.AreEqual(0, env.Eco.CarriedCash);
            Assert.AreEqual(10, r.HealthPenalty.Damage);
        }

        // ---------- D1 lethality / invulnerability with the Health model ----------

        static PenaltyApplication Rules(HealthPenalty p)
        {
            return new PenaltyApplication { canKill = p.CanKill, ignoresInvulnerability = p.IgnoresInvulnerability, startsInvulnerability = p.StartsInvulnerability };
        }

        [Test]
        public void PH01_ConversionDamage_BypassesInvulnerability_AndStartsNoNewWindow()
        {
            var env = new QA_G2_CoreEnv(QA_G2_CoreEnv.NoDeduction());
            env.Eco.StartRun("r");
            var hm = new HealthModel(100);
            hm.ApplyHit(20, 0.0, 1);
            Assert.IsTrue(hm.IsInvulnerable(0.1), "precondition: in post-hit window");
            double until = hm.InvulnerableUntil;

            var p = env.Eco.ApplyFinancialPenalty("pen", 100, hm.MaxHealth, hm.Current).HealthPenalty;
            var hr = hm.ApplyPenalty(p.Damage, 0.1, Rules(p));

            Assert.AreEqual(10, hr.damageApplied, "bypasses invulnerability");
            Assert.AreEqual(70, hm.Current);
            Assert.AreEqual(until, hm.InvulnerableUntil, "no new invulnerability window");

            // after the window: still no new window from a penalty
            var p2 = env.Eco.ApplyFinancialPenalty("pen2", 100, hm.MaxHealth, hm.Current).HealthPenalty;
            hm.ApplyPenalty(p2.Damage, 5.0, Rules(p2));
            Assert.AreEqual(60, hm.Current);
            Assert.IsFalse(hm.IsInvulnerable(5.01), "penalty must not start invulnerability");
        }

        [Test]
        public void PH02_ConversionDamage_CanKill()
        {
            var env = new QA_G2_CoreEnv(QA_G2_CoreEnv.NoDeduction());
            env.Eco.StartRun("r");
            var hm = new HealthModel(100);
            hm.ApplyHit(95, 0.0, 1);
            Assert.AreEqual(5, hm.Current);
            var p = env.Eco.ApplyFinancialPenalty("pen", 100, hm.MaxHealth, hm.Current).HealthPenalty;
            Assert.AreEqual(10, p.Damage, "damage is from max Health, not capped to current-1");
            var hr = hm.ApplyPenalty(p.Damage, 0.1, Rules(p));
            Assert.IsTrue(hr.died, "the conversion can kill");
            Assert.AreEqual(0, hm.Current);
        }

        // ---------- through RunSession ----------

        [Test]
        public void PR01_RunSession_PartialCashPenalty_TakesAllCash_Converts5Hp()
        {
            var env = new QA_G2_CoreEnv(QA_G2_CoreEnv.NoDeduction());
            var drv = new QA_G2_Driver(env.NewRun("r", QA_G2_Terms.Ok(50), QA_G2_Terms.Fin(0, 100), QA_G2_Terms.Ok(10)), 100).Start();
            drv.PlayAndComplete(true);
            drv.SaveAndContinue();
            long debt = env.Eco.Debt;
            var res = drv.Play(false);
            Assert.AreEqual(PenaltyKind.Financial, res.PenaltyKind);
            Assert.AreEqual(100, res.PenaltyAssessed);
            Assert.AreEqual(50, res.CashTaken);
            Assert.AreEqual(50, res.Shortfall);
            Assert.IsNotNull(res.HealthPenalty);
            Assert.AreEqual(5, res.HealthPenalty.Damage);
            Assert.AreEqual(0, env.Eco.CarriedCash);
            Assert.AreEqual(debt, env.Eco.Debt, "debt unchanged by the penalty");
            Assert.AreEqual(95, drv.Health);
        }

        [Test]
        public void PR02_RunSession_ZeroCashPenalty_10Hp_AndHealthKindPenaltyUsesD1Flags()
        {
            var env = new QA_G2_CoreEnv();
            var drv = new QA_G2_Driver(env.NewRun("r", QA_G2_Terms.Fin(0, 500), QA_G2_Terms.Hp(0, 25), QA_G2_Terms.Ok(1)), 100).Start();
            var a = drv.Play(false);
            Assert.AreEqual(0, a.CashTaken);
            Assert.AreEqual(10, a.HealthPenalty.Damage);
            drv.S.CompleteResolve(drv.Health);
            drv.SaveAndContinue();
            var b = drv.Play(false);
            Assert.AreEqual(PenaltyKind.Health, b.PenaltyKind);
            Assert.AreEqual(25, b.HealthPenalty.Damage);
            Assert.IsTrue(b.HealthPenalty.CanKill);
            Assert.IsTrue(b.HealthPenalty.IgnoresInvulnerability);
            Assert.IsFalse(b.HealthPenalty.StartsInvulnerability);
            Assert.AreEqual(65, drv.Health);
            Assert.AreEqual(35, drv.S.Stats.PenaltyHealthDamage);
            Assert.AreEqual(2, drv.S.Stats.ObjectivesFailed);
        }

        [Test]
        public void PR03_RunSession_FinancialPenaltyAssessedZero_NoConversion()
        {
            var env = new QA_G2_CoreEnv();
            var drv = new QA_G2_Driver(env.NewRun("r", QA_G2_Terms.Fin(0, 0), QA_G2_Terms.Ok(1)), 100).Start();
            var res = drv.Play(false);
            Assert.IsNull(res.HealthPenalty, "AssessedPenalty 0 → no conversion");
            Assert.AreEqual(100, drv.Health);
            Assert.AreEqual(0, env.Eco.CarriedCash);
        }
    }
}
