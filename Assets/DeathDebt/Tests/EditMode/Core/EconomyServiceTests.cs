using System;
using System.Collections.Generic;
using DeathDebt.Core.Economy;
using DeathDebt.Core.Profile;
using DeathDebt.Core.Progression;
using NUnit.Framework;

namespace DeathDebt.Tests.Core
{
    public class EconomyServiceTests
    {
        EconomyTestEnv env;

        [SetUp]
        public void SetUp() { env = new EconomyTestEnv().StartRun(); }

        [TearDown]
        public void TearDown() { env.Cleanup(); }

        // ---- payout and automatic deduction ----

        [Test]
        public void NewProfile_StartsWithApprovedLedgers()
        {
            Assert.AreEqual(1000000L, env.Eco.Debt);
            Assert.AreEqual(0L, env.Eco.Wallet);
            Assert.AreEqual(0L, env.Eco.CarriedCash);
            Assert.IsFalse(env.Eco.FinalUnlocked);
        }

        [TestCase(1000L, 50L)]
        [TestCase(19L, 0L)]    // 0.95 floors to 0
        [TestCase(20L, 1L)]
        [TestCase(39L, 1L)]    // 1.95 floors to 1
        [TestCase(1L, 0L)]
        public void Payout_DeductionIsFlooredShare(long payout, long deduction)
        {
            var r = env.Eco.Payout(env.Id(), payout);
            Assert.IsTrue(r.IsApplied);
            Assert.AreEqual(deduction, r.DebtReduction);
            Assert.AreEqual(1000000L - deduction, env.Eco.Debt);
            Assert.AreEqual(payout - deduction, env.Eco.CarriedCash);
            Assert.AreEqual(payout - deduction, r.CarriedCashDelta);
        }

        [Test]
        public void Payout_DeductionIsCappedAtRemainingDebt_AndUnlocksFinal()
        {
            env.Arrange(d => d.debt = 10);
            var r = env.Eco.Payout(env.Id(), 1000); // floor(50) capped to 10
            Assert.AreEqual(10L, r.DebtReduction);
            Assert.AreEqual(0L, env.Eco.Debt);
            Assert.AreEqual(990L, env.Eco.CarriedCash);
            Assert.IsTrue(env.Eco.FinalUnlocked);
        }

        [Test]
        public void Payout_AtZeroDebt_GoesEntirelyToCarriedCash()
        {
            env.Arrange(d => { d.debt = 0; d.finalUnlocked = true; });
            var r = env.Eco.Payout(env.Id(), 1000);
            Assert.AreEqual(0L, r.DebtReduction);
            Assert.AreEqual(1000L, env.Eco.CarriedCash);
            Assert.AreEqual(0L, env.Eco.Debt);
        }

        [Test]
        public void Payout_RateIsConfigurable()
        {
            var e = new EconomyTestEnv(new EconomyConfig { DeductionRate = 0.5m }).StartRun();
            try
            {
                e.Eco.Payout(e.Id(), 101);
                Assert.AreEqual(1000000L - 50, e.Eco.Debt);
                Assert.AreEqual(51L, e.Eco.CarriedCash);
            }
            finally { e.Cleanup(); }
        }

        [Test]
        public void Payout_PersistsDebtImmediately()
        {
            env.Eco.Payout(env.Id(), 1000);
            var fresh = new ProfileService(new FileProfileStore(env.ProfilePath));
            fresh.Load();
            Assert.AreEqual(999950L, fresh.Debt);
        }

        [Test]
        public void Payout_InvalidAmount_Rejected()
        {
            Assert.AreEqual(RejectReason.InvalidAmount, env.Eco.Payout(env.Id(), 0).Reason);
            Assert.AreEqual(RejectReason.InvalidAmount, env.Eco.Payout(env.Id(), -5).Reason);
        }

        [Test]
        public void Operations_WithoutActiveRun_AreRejected()
        {
            var e = new EconomyTestEnv();
            try
            {
                Assert.AreEqual(RejectReason.NoActiveRun, e.Eco.Payout(e.Id(), 100).Reason);
                Assert.AreEqual(RejectReason.NoActiveRun, e.Eco.Spend(e.Id(), 1).Reason);
                Assert.AreEqual(RejectReason.NoActiveRun, e.Eco.Repay(e.Id(), 1).Reason);
            }
            finally { e.Cleanup(); }
        }

        [Test]
        public void Payout_AfterRunEnded_Rejected()
        {
            env.Eco.NormalPathVictoryCommitted(env.Id(), "run1");
            Assert.AreEqual(RejectReason.RunEnded, env.Eco.Payout(env.Id(), 100).Reason);
        }

        // ---- invariants ----

        [Test]
        public void RandomOperations_DebtNeverBelowZeroNorIncreased_NoNegativeCash()
        {
            env.Arrange(d => d.debt = 5000);
            var rng = new Random(12345);
            long lastDebt = env.Eco.Debt;
            for (int i = 0; i < 400; i++)
            {
                switch (rng.Next(4))
                {
                    case 0: env.Eco.Payout(env.Id(), rng.Next(-5, 3000)); break;
                    case 1: env.Eco.Repay(env.Id(), rng.Next(-5, 4000)); break;
                    case 2: env.Eco.Spend(env.Id(), rng.Next(-5, 500)); break;
                    default: env.Eco.ApplyFinancialPenalty(env.Id(), rng.Next(-5, 800), 100, 100); break;
                }
                Assert.IsTrue(env.Eco.Debt >= 0);
                Assert.IsTrue(env.Eco.Debt <= lastDebt);
                Assert.IsTrue(env.Eco.CarriedCash >= 0);
                Assert.IsTrue(env.Eco.Wallet >= 0);
                lastDebt = env.Eco.Debt;
            }
        }

        [Test]
        public void ResultDebtDelta_IsNeverPositive()
        {
            var results = new List<TransactionResult>
            {
                env.Eco.Payout(env.Id(), 500),
                env.Eco.Repay(env.Id(), 100),
                env.Eco.Spend(env.Id(), 10),
                env.Eco.ApplyFinancialPenalty(env.Id(), 10, 100, 100),
                env.Eco.NormalPathVictoryCommitted(env.Id(), "run1")
            };
            foreach (var r in results) Assert.IsTrue(r.DebtDelta <= 0);
        }

        [Test]
        public void Ledgers_AreKeptDistinct()
        {
            env.Eco.Payout(env.Id(), 1000);                 // debt -50, carried 950
            Assert.AreEqual(999950L, env.Eco.Debt);
            Assert.AreEqual(950L, env.Eco.CarriedCash);
            Assert.AreEqual(0L, env.Eco.Wallet);
            env.Eco.Spend(env.Id(), 50);                    // carried only
            Assert.AreEqual(900L, env.Eco.CarriedCash);
            Assert.AreEqual(999950L, env.Eco.Debt);
            env.Eco.Repay(env.Id(), 100);                   // debt and carried
            Assert.AreEqual(999850L, env.Eco.Debt);
            Assert.AreEqual(800L, env.Eco.CarriedCash);
            Assert.AreEqual(0L, env.Eco.Wallet);
            env.Eco.NormalPathVictoryCommitted(env.Id(), "run1");
            Assert.AreEqual(800L, env.Eco.Wallet);
            Assert.AreEqual(0L, env.Eco.CarriedCash);
            Assert.AreEqual(999850L, env.Eco.Debt);
        }

        // ---- REPAY ----

        [Test]
        public void Repay_CappedAtCarriedCash()
        {
            env.Eco.Payout(env.Id(), 1000); // carried 950
            var r = env.Eco.Repay(env.Id(), 5000);
            Assert.IsTrue(r.IsApplied);
            Assert.AreEqual(950L, r.DebtReduction);
            Assert.AreEqual(0L, env.Eco.CarriedCash);
            Assert.AreEqual(1000000L - 50 - 950, env.Eco.Debt);
        }

        [Test]
        public void Repay_CappedAtDebt_AndUnlocksFinal()
        {
            env.Arrange(d => d.debt = 300);
            env.Eco.Payout(env.Id(), 1000); // deduction floor(50) -> debt 250, carried 950
            var r = env.Eco.Repay(env.Id(), 10000);
            Assert.AreEqual(250L, r.DebtReduction);
            Assert.AreEqual(0L, env.Eco.Debt);
            Assert.AreEqual(700L, env.Eco.CarriedCash);
            Assert.IsTrue(env.Eco.FinalUnlocked);
        }

        [Test]
        public void Repay_NothingToRepay_Rejected()
        {
            Assert.AreEqual(RejectReason.NothingToRepay, env.Eco.Repay(env.Id(), 100).Reason); // no cash
            env.Arrange(d => { d.debt = 0; d.finalUnlocked = true; });
            env.Eco.Payout(env.Id(), 100);
            Assert.AreEqual(RejectReason.NothingToRepay, env.Eco.Repay(env.Id(), 100).Reason); // no debt
            Assert.AreEqual(100L, env.Eco.CarriedCash);
        }

        [Test]
        public void Repay_ReturnsRunLuckByConfiguredRate()
        {
            var e = new EconomyTestEnv(new EconomyConfig { LuckPerDollarRepaid = 0.01m }).StartRun();
            try
            {
                e.Eco.Payout(e.Id(), 1000);
                var r = e.Eco.Repay(e.Id(), 350);
                Assert.AreEqual(3L, r.LuckGained); // floor(3.5)
                Assert.AreEqual(3L, e.Eco.RunLuck);
            }
            finally { e.Cleanup(); }
        }

        [Test]
        public void RunLuck_ResetsOnNewRun()
        {
            var e = new EconomyTestEnv(new EconomyConfig { LuckPerDollarRepaid = 0.01m }).StartRun();
            try
            {
                e.Eco.Payout(e.Id(), 1000);
                e.Eco.Repay(e.Id(), 500);
                e.Eco.RunDeathForfeit(e.Id(), "run1");
                e.Eco.StartRun("run2");
                Assert.AreEqual(0L, e.Eco.RunLuck);
            }
            finally { e.Cleanup(); }
        }

        // ---- Spend ----

        [Test]
        public void Spend_DeductsFromCarriedCash()
        {
            env.Eco.Payout(env.Id(), 1000);
            var r = env.Eco.Spend(env.Id(), 200);
            Assert.IsTrue(r.IsApplied);
            Assert.AreEqual(-200L, r.CarriedCashDelta);
            Assert.AreEqual(750L, env.Eco.CarriedCash);
        }

        [Test]
        public void Spend_InsufficientFunds_RejectedWithNoChange()
        {
            env.Eco.Payout(env.Id(), 100); // carried 95
            var r = env.Eco.Spend(env.Id(), 96);
            Assert.IsTrue(r.IsRejected);
            Assert.AreEqual(RejectReason.InsufficientFunds, r.Reason);
            Assert.AreEqual(95L, env.Eco.CarriedCash);
        }

        [Test]
        public void Spend_NeverTouchesWalletEvenIfWalletHasMoney()
        {
            env.Arrange(d => d.wallet = 10000);
            Assert.AreEqual(RejectReason.InsufficientFunds, env.Eco.Spend(env.Id(), 5).Reason);
            Assert.AreEqual(10000L, env.Eco.Wallet);
        }

        // ---- victory and death ----

        [Test]
        public void Victory_BanksAllCarriedCash_Once()
        {
            env.Eco.Payout(env.Id(), 1000);
            string id = env.Id();
            var r = env.Eco.NormalPathVictoryCommitted(id, "run1");
            Assert.IsTrue(r.IsApplied);
            Assert.AreEqual(950L, r.WalletDelta);
            Assert.AreEqual(950L, env.Eco.Wallet);
            Assert.AreEqual(0L, env.Eco.CarriedCash);

            var again = env.Eco.NormalPathVictoryCommitted(id, "run1");           // same id
            Assert.IsTrue(again.IsDuplicate);
            var other = env.Eco.NormalPathVictoryCommitted(env.Id(), "run1");     // different id, same run
            Assert.IsTrue(other.IsRejected);
            Assert.AreEqual(RejectReason.VictoryAlreadyCommitted, other.Reason);
            Assert.AreEqual(950L, env.Eco.Wallet);
        }

        [Test]
        public void Victory_WithZeroCarriedCash_Applies()
        {
            var r = env.Eco.NormalPathVictoryCommitted(env.Id(), "run1");
            Assert.IsTrue(r.IsApplied);
            Assert.AreEqual(0L, env.Eco.Wallet);
        }

        [Test]
        public void Victory_ForUnknownRun_Rejected()
        {
            Assert.AreEqual(RejectReason.UnknownRun, env.Eco.NormalPathVictoryCommitted(env.Id(), "other").Reason);
        }

        [Test]
        public void Death_BeforeVictory_ForfeitsCarriedCash_KeepsCommittedProgress()
        {
            env.Eco.Payout(env.Id(), 1000);
            env.Eco.Repay(env.Id(), 100);
            var r = env.Eco.RunDeathForfeit(env.Id(), "run1");
            Assert.IsTrue(r.IsApplied);
            Assert.AreEqual(-850L, r.CarriedCashDelta);
            Assert.AreEqual(0L, env.Eco.CarriedCash);
            Assert.AreEqual(0L, env.Eco.Wallet);
            Assert.AreEqual(1000000L - 50 - 100, env.Eco.Debt);
        }

        [Test]
        public void Death_AfterVictory_Rejected_NoEffect()
        {
            env.Eco.Payout(env.Id(), 1000);
            env.Eco.NormalPathVictoryCommitted(env.Id(), "run1");
            var r = env.Eco.RunDeathForfeit(env.Id(), "run1");
            Assert.IsTrue(r.IsRejected);
            Assert.AreEqual(RejectReason.VictoryAlreadyCommitted, r.Reason);
            Assert.AreEqual(950L, env.Eco.Wallet);
        }

        [Test]
        public void Victory_AfterDeath_Rejected_NoEffect()
        {
            env.Eco.Payout(env.Id(), 1000);
            env.Eco.RunDeathForfeit(env.Id(), "run1");
            var r = env.Eco.NormalPathVictoryCommitted(env.Id(), "run1");
            Assert.IsTrue(r.IsRejected);
            Assert.AreEqual(RejectReason.DeathAlreadyCommitted, r.Reason);
            Assert.AreEqual(0L, env.Eco.Wallet);
        }

        [Test]
        public void Death_TwiceForSameRun_SecondRejected()
        {
            env.Eco.RunDeathForfeit(env.Id(), "run1");
            Assert.AreEqual(RejectReason.DeathAlreadyCommitted, env.Eco.RunDeathForfeit(env.Id(), "run1").Reason);
        }

        // ---- FinalUnlocked ----

        [Test]
        public void FinalUnlocked_SetAtZeroDebt_NeverCleared()
        {
            env.Arrange(d => d.debt = 100);
            env.Eco.Payout(env.Id(), 2000); // deduction min(100, 100) -> 0
            Assert.IsTrue(env.Eco.FinalUnlocked);
            env.Eco.RunDeathForfeit(env.Id(), "run1");
            Assert.IsTrue(env.Eco.FinalUnlocked);
            env.Eco.StartRun("run2");
            env.Eco.Payout(env.Id(), 500);
            env.Eco.NormalPathVictoryCommitted(env.Id(), "run2");
            env.Eco.FinaleOutcomeCommitted(env.Id(), "run2", FinaleOutcome.Failed);
            Assert.IsTrue(env.Eco.FinalUnlocked);
            env.Relaunch();
            Assert.IsTrue(env.Eco.FinalUnlocked);
            Assert.AreEqual(0L, env.Eco.Debt);
        }

        // ---- finale ----

        [Test]
        public void Finale_BeforeVictory_Rejected()
        {
            var r = env.Eco.FinaleOutcomeCommitted(env.Id(), "run1", FinaleOutcome.Won);
            Assert.AreEqual(RejectReason.VictoryRequired, r.Reason);
            Assert.IsFalse(env.Eco.FinaleWon);
        }

        [Test]
        public void Finale_AfterDeath_Rejected()
        {
            env.Eco.RunDeathForfeit(env.Id(), "run1");
            Assert.AreEqual(RejectReason.VictoryRequired, env.Eco.FinaleOutcomeCommitted(env.Id(), "run1", FinaleOutcome.Won).Reason);
        }

        [Test]
        public void Finale_UnknownRun_Rejected()
        {
            Assert.AreEqual(RejectReason.UnknownRun, env.Eco.FinaleOutcomeCommitted(env.Id(), "nope", FinaleOutcome.Won).Reason);
        }

        [Test]
        public void Finale_Failed_LeavesWalletDebtAndUnlockUntouched()
        {
            env.Arrange(d => { d.debt = 0; d.finalUnlocked = true; });
            env.Eco.Payout(env.Id(), 700);
            env.Eco.NormalPathVictoryCommitted(env.Id(), "run1");
            var r = env.Eco.FinaleOutcomeCommitted(env.Id(), "run1", FinaleOutcome.Failed);
            Assert.IsTrue(r.IsApplied);
            Assert.AreEqual(0L, r.WalletDelta);
            Assert.AreEqual(0L, r.DebtDelta);
            Assert.AreEqual(0L, r.CarriedCashDelta);
            Assert.AreEqual(700L, env.Eco.Wallet);
            Assert.AreEqual(0L, env.Eco.Debt);
            Assert.IsTrue(env.Eco.FinalUnlocked);
            Assert.IsFalse(env.Eco.FinaleWon);
            // no contradictory RunDeath after a settled normal path
            Assert.IsTrue(env.Eco.RunDeathForfeit(env.Id(), "run1").IsRejected);
        }

        [Test]
        public void Finale_Won_SetsFinaleWon_AndOnlyOncePerRun()
        {
            env.Eco.NormalPathVictoryCommitted(env.Id(), "run1");
            string id = env.Id();
            var r = env.Eco.FinaleOutcomeCommitted(id, "run1", FinaleOutcome.Won);
            Assert.IsTrue(r.IsApplied);
            Assert.IsTrue(env.Eco.FinaleWon);
            Assert.IsTrue(env.Eco.FinaleOutcomeCommitted(id, "run1", FinaleOutcome.Won).IsDuplicate);
            var second = env.Eco.FinaleOutcomeCommitted(env.Id(), "run1", FinaleOutcome.Failed);
            Assert.AreEqual(RejectReason.FinaleAlreadyCommitted, second.Reason);
            Assert.IsTrue(env.Eco.FinaleWon);
            env.Relaunch();
            Assert.IsTrue(env.Eco.FinaleWon);
        }

        [Test]
        public void Finale_FailedThenNextRunNeedsItsOwnVictory()
        {
            env.Eco.NormalPathVictoryCommitted(env.Id(), "run1");
            env.Eco.FinaleOutcomeCommitted(env.Id(), "run1", FinaleOutcome.Failed);
            env.Eco.StartRun("run2");
            Assert.AreEqual(RejectReason.VictoryRequired, env.Eco.FinaleOutcomeCommitted(env.Id(), "run2", FinaleOutcome.Won).Reason);
            env.Eco.NormalPathVictoryCommitted(env.Id(), "run2");
            Assert.IsTrue(env.Eco.FinaleOutcomeCommitted(env.Id(), "run2", FinaleOutcome.Won).IsApplied);
        }

        // ---- run start ----

        [Test]
        public void StartRun_DefaultCarriedCashIsZero()
        {
            Assert.AreEqual(0L, env.Eco.CarriedCash);
        }

        [Test]
        public void StartRun_WhilePreviousRunOpen_Rejected()
        {
            Assert.AreEqual(RejectReason.RunInProgress, env.Eco.StartRun("run2").Reason);
        }

        [Test]
        public void StartRun_SameRunIdTwice_Rejected()
        {
            env.Eco.RunDeathForfeit(env.Id(), "run1");
            Assert.AreEqual(RejectReason.AlreadyStarted, env.Eco.StartRun("run1").Reason);
        }

        [Test]
        public void StartRun_AppliesStarterCashFromOwnedContracts()
        {
            env.Arrange(d => { d.wallet = 100000; });
            Assert.IsTrue(env.Eco.PurchaseContract(env.Id(), "temp_contract_starter_cash").IsApplied);
            env.Eco.RunDeathForfeit(env.Id(), "run1");
            var r = env.Eco.StartRun("run2");
            Assert.AreEqual(500L, r.CarriedCashDelta);
            Assert.AreEqual(500L, env.Eco.CarriedCash);
        }

        // ---- penalty ----

        [Test]
        public void Penalty_WithEnoughCash_TakesCash_NoHealthDamage()
        {
            env.Eco.Payout(env.Id(), 1000); // 950
            var r = env.Eco.ApplyFinancialPenalty(env.Id(), 300, 100, 100);
            Assert.AreEqual(-300L, r.CarriedCashDelta);
            Assert.IsNull(r.HealthPenalty);
            Assert.AreEqual(650L, env.Eco.CarriedCash);
        }

        [Test]
        public void Penalty_ExactlyEqualToCash_TakesAllCash_NoHealthDamage()
        {
            env.Eco.Payout(env.Id(), 100); // 95
            var r = env.Eco.ApplyFinancialPenalty(env.Id(), 95, 100, 100);
            Assert.AreEqual(0L, env.Eco.CarriedCash);
            Assert.IsNull(r.HealthPenalty);
        }

        [Test]
        public void Penalty_ZeroCash_SubstitutesTenPercentMaxHealth_WithTempFlags()
        {
            var r = env.Eco.ApplyFinancialPenalty(env.Id(), 300, 100, 60);
            Assert.IsTrue(r.IsApplied);
            Assert.AreEqual(0L, r.CarriedCashDelta);
            Assert.IsNotNull(r.HealthPenalty);
            Assert.AreEqual(10, r.HealthPenalty.Damage);
            Assert.IsTrue(r.HealthPenalty.CanKill);
            Assert.IsTrue(r.HealthPenalty.IgnoresInvulnerability);
            Assert.IsFalse(r.HealthPenalty.StartsInvulnerability);
            Assert.AreEqual(0L, env.Eco.CarriedCash);
        }

        [Test]
        public void Penalty_ZeroCash_UsesConfiguredBasisAndRounding()
        {
            var cfg = new EconomyConfig();
            cfg.Penalty.Basis = PenaltyBasis.CurrentHealth;
            cfg.Penalty.Rounding = PenaltyRounding.Down;
            var e = new EconomyTestEnv(cfg).StartRun();
            try
            {
                var r = e.Eco.ApplyFinancialPenalty(e.Id(), 50, 105, 55);
                Assert.AreEqual(5, r.HealthPenalty.Damage); // floor(5.5)
            }
            finally { e.Cleanup(); }
        }

        EconomyTestEnv Shortfall(ShortfallPolicy policy)
        {
            var cfg = new EconomyConfig { Shortfall = policy };
            var e = new EconomyTestEnv(cfg).StartRun();
            e.Eco.Payout(e.Id(), 100); // carried 95
            return e;
        }

        [Test]
        public void Shortfall_DefaultPolicyIsApprovedProportionalHealth()
        {
            // G2: the HCD approved "all cash, then the unpaid share as Health" (Decision 2), replacing the G1 TEMP default.
            Assert.AreEqual(ShortfallPolicy.TakeCashThenProportionalHealth, new EconomyConfig().Shortfall);
        }

        [Test]
        public void Shortfall_TakeAvailableCashOnly_CashToZero_NoDamage()
        {
            var e = Shortfall(ShortfallPolicy.TakeAvailableCashOnly);
            try
            {
                var r = e.Eco.ApplyFinancialPenalty(e.Id(), 200, 100, 100);
                Assert.AreEqual(-95L, r.CarriedCashDelta);
                Assert.AreEqual(0L, e.Eco.CarriedCash);
                Assert.IsNull(r.HealthPenalty);
            }
            finally { e.Cleanup(); }
        }

        [Test]
        public void Shortfall_TakeCashThenProportionalHealth()
        {
            var e = Shortfall(ShortfallPolicy.TakeCashThenProportionalHealth);
            try
            {
                // penalty 190, cash 95: half is short -> half of 10% of 100 = 5
                var r = e.Eco.ApplyFinancialPenalty(e.Id(), 190, 100, 100);
                Assert.AreEqual(-95L, r.CarriedCashDelta);
                Assert.AreEqual(0L, e.Eco.CarriedCash);
                Assert.IsNotNull(r.HealthPenalty);
                Assert.AreEqual(5, r.HealthPenalty.Damage);
            }
            finally { e.Cleanup(); }
        }

        [Test]
        public void Shortfall_HealthPenaltyInstead_KeepsCash()
        {
            var e = Shortfall(ShortfallPolicy.HealthPenaltyInstead);
            try
            {
                var r = e.Eco.ApplyFinancialPenalty(e.Id(), 200, 100, 100);
                Assert.AreEqual(0L, r.CarriedCashDelta);
                Assert.AreEqual(95L, e.Eco.CarriedCash);
                Assert.AreEqual(10, r.HealthPenalty.Damage);
            }
            finally { e.Cleanup(); }
        }

        [Test]
        public void Penalty_NeverMakesCashNegative_AndNeverTouchesDebt()
        {
            env.Eco.Payout(env.Id(), 100);
            long debt = env.Eco.Debt;
            env.Eco.ApplyFinancialPenalty(env.Id(), 100000, 100, 100);
            Assert.AreEqual(0L, env.Eco.CarriedCash);
            Assert.AreEqual(debt, env.Eco.Debt);
        }

        [Test]
        public void Penalty_InvalidAmount_Rejected()
        {
            Assert.AreEqual(RejectReason.InvalidAmount, env.Eco.ApplyFinancialPenalty(env.Id(), 0, 100, 100).Reason);
        }

        // ---- idempotency ----

        [Test]
        public void EveryOperation_DuplicateIdHasNoEffect()
        {
            env.Arrange(d => d.wallet = 100000);
            var ops = new List<Func<string, TransactionResult>>
            {
                id => env.Eco.Payout(id, 1000),
                id => env.Eco.Repay(id, 100),
                id => env.Eco.Spend(id, 50),
                id => env.Eco.ApplyFinancialPenalty(id, 20, 100, 100),
                id => env.Eco.PurchaseUpgrade(id, UpgradeType.Luck),
                id => env.Eco.PurchaseContract(id, "temp_contract_protection"),
                id => env.Eco.NormalPathVictoryCommitted(id, "run1"),
                id => env.Eco.FinaleOutcomeCommitted(id, "run1", FinaleOutcome.Won)
            };
            foreach (var op in ops)
            {
                string id = env.Id();
                var first = op(id);
                Assert.IsTrue(first.IsApplied, "first application of " + id);
                long debt = env.Eco.Debt, wallet = env.Eco.Wallet, carried = env.Eco.CarriedCash;
                var snap = env.Profile.Snapshot();
                var second = op(id);
                Assert.IsTrue(second.IsDuplicate, "duplicate of " + id);
                Assert.AreEqual(0L, second.DebtDelta);
                Assert.AreEqual(0L, second.WalletDelta);
                Assert.AreEqual(0L, second.CarriedCashDelta);
                Assert.IsNull(second.HealthPenalty);
                Assert.AreEqual(debt, env.Eco.Debt);
                Assert.AreEqual(wallet, env.Eco.Wallet);
                Assert.AreEqual(carried, env.Eco.CarriedCash);
                Assert.AreEqual(ProfileJson.Serialize(snap), ProfileJson.Serialize(env.Profile.Snapshot()));
            }
        }

        [Test]
        public void Death_DuplicateIdHasNoEffect()
        {
            env.Eco.Payout(env.Id(), 1000);
            string id = env.Id();
            env.Eco.RunDeathForfeit(id, "run1");
            Assert.IsTrue(env.Eco.RunDeathForfeit(id, "run1").IsDuplicate);
            Assert.AreEqual(0L, env.Eco.CarriedCash);
        }

        [Test]
        public void EmptyTransactionId_Rejected()
        {
            Assert.AreEqual(RejectReason.InvalidTransactionId, env.Eco.Payout("", 100).Reason);
            Assert.AreEqual(RejectReason.InvalidTransactionId, env.Eco.Spend(null, 1).Reason);
        }

        [Test]
        public void RejectedOperation_DoesNotConsumeItsId()
        {
            string id = env.Id();
            Assert.IsTrue(env.Eco.Spend(id, 10).IsRejected);
            env.Eco.Payout(env.Id(), 1000);
            Assert.IsTrue(env.Eco.Spend(id, 10).IsApplied);
        }

        [Test]
        public void Replay_AfterRelaunch_IsNoOp()
        {
            env.Eco.Payout("p1", 1000);        // debt -50
            env.Eco.Repay("r1", 100);          // debt -100
            env.Eco.NormalPathVictoryCommitted("v1", "run1"); // wallet +850
            env.Arrange(d => d.wallet += 10000);
            env.Eco.PurchaseUpgrade("u1", UpgradeType.MaxHealth);
            env.Eco.FinaleOutcomeCommitted("f1", "run1", FinaleOutcome.Won);
            string before = ProfileJson.Serialize(env.Profile.Snapshot());

            env.Relaunch();
            env.Eco.StartRun("runX");
            Assert.IsTrue(env.Eco.Payout("p1", 1000).IsDuplicate);
            Assert.IsTrue(env.Eco.Repay("r1", 100).IsDuplicate);
            Assert.IsTrue(env.Eco.NormalPathVictoryCommitted("v1", "runX").IsDuplicate);
            Assert.IsTrue(env.Eco.PurchaseUpgrade("u1", UpgradeType.MaxHealth).IsDuplicate);
            Assert.IsTrue(env.Eco.FinaleOutcomeCommitted("f1", "run1", FinaleOutcome.Won).IsDuplicate);
            Assert.AreEqual(0L, env.Eco.CarriedCash);
            Assert.AreEqual(before, ProfileJson.Serialize(env.Profile.Snapshot()));
        }

        // ---- failed save ----

        sealed class FailingStore : IProfileStore
        {
            public bool Fail;
            public ProfileLoadResult Load()
            {
                return new ProfileLoadResult { Data = new ProfileData(), Outcome = ProfileLoadOutcome.NewProfile };
            }
            public void Save(ProfileData data)
            {
                if (Fail) throw new System.IO.IOException("disk full");
            }
        }

        [Test]
        public void SaveFailure_IsRejected_AndChangesNothing()
        {
            var store = new FailingStore();
            var profile = new ProfileService(store);
            profile.Load();
            var eco = new EconomyService(profile, UpgradeCatalog.CreateTemp(), ContractCatalog.CreateTemp());
            eco.StartRun("r");
            eco.Payout("p0", 1000);
            store.Fail = true;
            var r = eco.Payout("p1", 1000);
            Assert.AreEqual(RejectReason.SaveFailed, r.Reason);
            Assert.AreEqual(999950L, eco.Debt);
            Assert.AreEqual(950L, eco.CarriedCash);
            store.Fail = false;
            Assert.IsTrue(eco.Payout("p1", 1000).IsApplied); // id was not consumed
        }
    }
}
