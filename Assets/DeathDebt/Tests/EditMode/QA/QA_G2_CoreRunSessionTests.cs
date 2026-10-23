using System;
using System.Collections.Generic;
using DeathDebt.Core.Economy;
using DeathDebt.Core.Run;
using NUnit.Framework;
using T = DeathDebt.Tests.QA.QA_G2_Terms;

namespace DeathDebt.Tests.QA
{
    /// <summary>
    /// Independent QA (G2): RunSession normal-path sequencing, payout split, intermission BUY/REPAY/SAVE + Heal,
    /// D3 terminal sequencing, death/victory ledgers, cross-run persistence and anti-farming.
    /// Oracle: HCD G2 authorization §3 (D1–D3), §6, §8; GDD §5.1, §5.4–5.6, §8.1–8.4, §10.6.
    /// </summary>
    public class QA_G2_CoreRunSessionTests
    {
        // ======================= phase order =======================

        [Test]
        public void RS01_PhaseOrder_FullNormalPath()
        {
            var env = new QA_G2_CoreEnv();
            var s = env.NewRun("r", T.Ok(1000), T.Ok(1000), T.Ok(1000));
            Assert.AreEqual(RunPhase.NotStarted, s.Phase);
            Assert.IsTrue(s.Start().IsApplied);
            for (int i = 0; i < 3; i++)
            {
                Assert.AreEqual(i, s.Index);
                Assert.AreEqual(RunPhase.MinigameIntro, s.Phase, "intro " + i);
                Assert.IsTrue(s.BeginLive());
                Assert.AreEqual(RunPhase.Live, s.Phase);
                Assert.IsNotNull(s.ResolveObjective(true, 100, 100));
                Assert.AreEqual(RunPhase.Resolve, s.Phase);
                s.CompleteResolve(100);
                if (i < 2)
                {
                    Assert.AreEqual(RunPhase.Intermission, s.Phase, "intermission after " + i);
                    Assert.AreEqual(RunOutcome.None, s.Outcome);
                    Assert.IsTrue(s.Save().IsApplied);
                    Assert.IsTrue(s.ContinueToNext());
                }
            }
            Assert.AreEqual(RunPhase.RunResult, s.Phase, "no intermission after the last minigame; straight to the result");
            Assert.AreEqual(RunOutcome.NormalPathVictory, s.Outcome);
            Assert.AreEqual(3, s.Stats.MinigamesCleared);
        }

        [Test]
        public void RS02_OutOfOrderCalls_AreRefused_WithoutSideEffects()
        {
            var env = new QA_G2_CoreEnv();
            var s = env.NewRun("r", T.Ok(1000), T.Ok(1000));
            // before Start
            Assert.IsFalse(s.BeginLive());
            Assert.IsNull(s.ResolveObjective(true, 100, 100));
            Assert.IsNull(s.CompleteResolve(100));
            Assert.IsNull(s.PlayerDied("x"), "no death before the run starts");
            Assert.IsTrue(s.Buy("c", 1).IsRejected);
            Assert.IsFalse(s.ContinueToNext());
            Assert.AreEqual(RunPhase.NotStarted, s.Phase);

            Assert.IsTrue(s.Start().IsApplied);
            Assert.IsTrue(s.Start().IsRejected, "second Start");
            Assert.IsNull(s.ResolveObjective(true, 100, 100), "Resolve in intro");
            Assert.IsNull(s.CompleteResolve(100), "CompleteResolve in intro");
            Assert.IsTrue(s.Save().IsRejected, "Save in intro");
            Assert.IsTrue(s.BuyHeal(50, 100).IsRejected, "Heal in intro");
            Assert.IsTrue(s.BeginLive());
            Assert.IsFalse(s.BeginLive(), "second BeginLive");
            Assert.IsNull(s.CompleteResolve(100), "CompleteResolve in Live");
            Assert.IsTrue(s.Repay(10).IsRejected, "Repay in Live");
            Assert.IsFalse(s.ContinueToNext(), "Continue in Live");
            Assert.AreEqual(RunPhase.Live, s.Phase);
            Assert.AreEqual(0, env.Eco.CarriedCash);
            Assert.AreEqual(1000000, env.Eco.Debt);
        }

        [Test]
        public void RS03_RunStart_State()
        {
            var env = new QA_G2_CoreEnv();
            var s = env.NewRunWithLuck("r", 3, T.Ok(1));
            s.Start();
            Assert.AreEqual(0, s.CarriedCash, "carried cash $0 at Run Start");
            Assert.AreEqual(0, env.Eco.RunLuck, "run Luck 0");
            Assert.AreEqual(3, s.EffectiveLuck, "effective Luck = permanent Luck");
            Assert.AreEqual(env.Balance.HealPrice, s.HealPrice, "Heal price fixed at Run Start");
            Assert.AreEqual(1000000, s.Stats.DebtAtStart);
        }

        // ======================= payout split =======================

        [TestCase(1000L, 0.05, 50L, TestName = "PS01_P1000_rate5pct_A50")]
        [TestCase(999L, 0.05, 49L, TestName = "PS01_P999_rate5pct_A49_floor")]
        [TestCase(19L, 0.05, 0L, TestName = "PS01_P19_rate5pct_A0_floor")]
        [TestCase(1234L, 0.07, 86L, TestName = "PS01_P1234_rate7pct_A86_floor")]
        [TestCase(100001L, 0.10, 10000L, TestName = "PS01_P100001_rate10pct_A10000")]
        public void PS01_PayoutSplit_FloorDeduction_RemainderToCarried(long payout, double rate, long expectedDeduction)
        {
            var env = new QA_G2_CoreEnv(new EconomyConfig { DeductionRate = (decimal)rate });
            var drv = new QA_G2_Driver(env.NewRun("r", T.Ok(payout), T.Ok(1)), 100).Start();
            var res = drv.Play(true);
            Assert.AreEqual(payout, res.Payout);
            Assert.AreEqual(expectedDeduction, res.Deduction);
            Assert.AreEqual(payout - expectedDeduction, res.CashToCarried);
            Assert.AreEqual(payout - expectedDeduction, env.Eco.CarriedCash);
            Assert.AreEqual(1000000 - expectedDeduction, env.Eco.Debt);
            Assert.AreEqual(1000000 - expectedDeduction, env.Reread().Debt, "deduction committed to the profile immediately");
        }

        [Test]
        public void PS02_Deduction_CappedAtDebt_AndZeroOnceDebtIsZero()
        {
            var env = new QA_G2_CoreEnv();
            env.SetDebt(30);
            var drv = new QA_G2_Driver(env.NewRun("r", T.Ok(1000), T.Ok(1000), T.Ok(1)), 100).Start();
            var a = drv.PlayAndComplete(true);
            Assert.AreEqual(30, a.Deduction, "A capped at the remaining debt");
            Assert.AreEqual(970, a.CashToCarried);
            Assert.AreEqual(0, env.Eco.Debt);
            Assert.IsTrue(env.Eco.FinalUnlocked);
            drv.SaveAndContinue();
            var b = drv.Play(true);
            Assert.AreEqual(0, b.Deduction, "A = 0 once debt is $0");
            Assert.AreEqual(1000, b.CashToCarried);
            Assert.AreEqual(1970, env.Eco.CarriedCash);
            Assert.AreEqual(0, env.Eco.Debt, "debt never below $0");
        }

        [Test]
        public void PS03_OnePayoutPerMinigame_RepeatResolveIgnored()
        {
            var env = new QA_G2_CoreEnv();
            var s = env.NewRun("r", T.Ok(1000), T.Ok(1));
            s.Start();
            s.BeginLive();
            Assert.IsNotNull(s.ResolveObjective(true, 100, 100));
            string ledger = env.Ledger();
            Assert.IsNull(s.ResolveObjective(true, 100, 100), "repeat success");
            Assert.IsNull(s.ResolveObjective(false, 100, 100), "contradictory failure after success");
            Assert.AreEqual(ledger, env.Ledger());
            s.CompleteResolve(100);
            Assert.IsNull(s.ResolveObjective(true, 100, 100), "Resolve in intermission");
            Assert.IsFalse(s.BeginLive(), "cannot re-enter Live for the same minigame");
            Assert.AreEqual(ledger, env.Ledger());
            Assert.AreEqual(1000, s.Stats.PayoutsGross);
            Assert.AreEqual(1, s.Stats.MinigamesCleared);
        }

        [Test]
        public void PS04_OnePenaltyPerFailure_RepeatResolveIgnored()
        {
            var env = new QA_G2_CoreEnv(QA_G2_CoreEnv.NoDeduction());
            var drv = new QA_G2_Driver(env.NewRun("r", T.Ok(500), T.Fin(0, 100), T.Hp(0, 10), T.Ok(1)), 100).Start();
            drv.PlayAndComplete(true);
            drv.SaveAndContinue();
            drv.Play(false);
            Assert.AreEqual(400, env.Eco.CarriedCash);
            Assert.IsNull(drv.S.ResolveObjective(false, 100, 100), "repeat failure");
            Assert.IsNull(drv.S.ResolveObjective(true, 100, 100), "late success after failure");
            Assert.AreEqual(400, env.Eco.CarriedCash, "financial penalty taken once");
            drv.S.CompleteResolve(drv.Health);
            drv.SaveAndContinue();
            var h = drv.Play(false);
            Assert.AreEqual(10, h.HealthPenalty.Damage);
            Assert.IsNull(drv.S.ResolveObjective(false, 100, drv.Health), "repeat Health-penalty failure");
            Assert.AreEqual(1, drv.S.Stats.MinigamesCleared);
            Assert.AreEqual(2, drv.S.Stats.ObjectivesFailed);
            Assert.AreEqual(100, drv.S.Stats.PenaltyCashTaken);
            Assert.AreEqual(10, drv.S.Stats.PenaltyHealthDamage);
        }

        [Test]
        public void PS05_FailedObjective_PaysNothing()
        {
            var env = new QA_G2_CoreEnv();
            var drv = new QA_G2_Driver(env.NewRun("r", T.Fin(5000, 100), T.Ok(1)), 100).Start();
            var res = drv.Play(false);
            Assert.AreEqual(0, res.Payout);
            Assert.AreEqual(0, res.Deduction);
            Assert.AreEqual(1000000, env.Eco.Debt, "no deduction on failure");
        }

        // ======================= intermission: primary choice =======================

        QA_G2_Driver ToIntermission(QA_G2_CoreEnv env, long payout, int health = 100)
        {
            var drv = new QA_G2_Driver(env.NewRun("r", T.Ok(payout), T.Ok(1000), T.Ok(1000)), 100).Start();
            drv.Play(true);
            drv.Health = health;
            drv.S.CompleteResolve(drv.Health);
            Assert.AreEqual(RunPhase.Intermission, drv.S.Phase);
            return drv;
        }

        [Test]
        public void IM01_Buy_IsTheOnlyPrimaryChoice_SecondChoicesChangeNothing()
        {
            var env = new QA_G2_CoreEnv(QA_G2_CoreEnv.NoDeduction());
            var s = ToIntermission(env, 10000).S;
            Assert.IsTrue(s.Buy("C01", 3000).IsApplied);
            Assert.AreEqual(PrimaryChoice.Buy, s.Choice);
            Assert.AreEqual(7000, env.Eco.CarriedCash);
            string ledger = env.Ledger();
            var buy2 = s.Buy("C01", 3000);
            var buy3 = s.Buy("C02", 1000);
            var rep = s.Repay(1000);
            var sav = s.Save();
            Assert.IsFalse(buy2.IsApplied, "repeat Buy");
            Assert.IsFalse(buy3.IsApplied, "second card");
            Assert.IsFalse(rep.IsApplied, "Repay after Buy");
            Assert.IsFalse(sav.IsApplied, "Save after Buy");
            Assert.AreEqual(ledger, env.Ledger());
            Assert.AreEqual(PrimaryChoice.Buy, s.Choice);
            Assert.AreEqual(1, s.Stats.CardsBought);
            Assert.AreEqual(3000, s.Stats.CardSpend);
        }

        [Test]
        public void IM02_Repay_IsTheOnlyPrimaryChoice()
        {
            var env = new QA_G2_CoreEnv(QA_G2_CoreEnv.NoDeduction());
            var s = ToIntermission(env, 10000).S;
            var r = s.Repay(4000);
            Assert.IsTrue(r.IsApplied);
            Assert.AreEqual(4000, r.DebtReduction);
            Assert.AreEqual(6000, env.Eco.CarriedCash);
            Assert.AreEqual(996000, env.Eco.Debt);
            Assert.AreEqual(996000, env.Reread().Debt, "REPAY permanent immediately");
            string ledger = env.Ledger();
            Assert.IsFalse(s.Repay(4000).IsApplied, "repeat Repay (buffered confirm)");
            Assert.IsFalse(s.Buy("C01", 100).IsApplied);
            Assert.IsFalse(s.Save().IsApplied);
            Assert.AreEqual(ledger, env.Ledger());
            Assert.AreEqual(4000, s.Stats.Repaid);
        }

        [Test]
        public void IM03_Save_IsTheOnlyPrimaryChoice()
        {
            var env = new QA_G2_CoreEnv(QA_G2_CoreEnv.NoDeduction());
            var s = ToIntermission(env, 10000).S;
            Assert.IsTrue(s.Save().IsApplied);
            Assert.AreEqual(10000, env.Eco.CarriedCash);
            string ledger = env.Ledger();
            Assert.IsFalse(s.Save().IsApplied, "repeat Save");
            Assert.IsFalse(s.Buy("C01", 100).IsApplied);
            Assert.IsFalse(s.Repay(100).IsApplied);
            Assert.AreEqual(ledger, env.Ledger());
            Assert.AreEqual(PrimaryChoice.Save, s.Choice);
        }

        [Test]
        public void IM04_RejectedBuy_InsufficientCash_DoesNotConsumeChoice()
        {
            var env = new QA_G2_CoreEnv(QA_G2_CoreEnv.NoDeduction());
            var s = ToIntermission(env, 1000).S;
            var r = s.Buy("C01", 1001);
            Assert.IsTrue(r.IsRejected);
            Assert.AreEqual(RejectReason.InsufficientFunds, r.Reason);
            Assert.AreEqual(1000, env.Eco.CarriedCash, "rejected Buy changes nothing");
            Assert.AreEqual(PrimaryChoice.None, s.Choice);
            Assert.AreEqual(0, s.Stats.CardsBought);
            Assert.IsTrue(s.Buy("C02", 1000).IsApplied, "a different, affordable card may still be bought");
            Assert.AreEqual(0, env.Eco.CarriedCash);
            Assert.AreEqual(PrimaryChoice.Buy, s.Choice);
        }

        [Test]
        public void IM05_RejectedRepay_DoesNotConsumeChoice_AndRepayCappedAtCashAndDebt()
        {
            var env = new QA_G2_CoreEnv(QA_G2_CoreEnv.NoDeduction());
            var s = ToIntermission(env, 1000).S;
            Assert.IsTrue(s.Repay(0).IsRejected, "Repay $0");
            Assert.IsTrue(s.Repay(-5).IsRejected, "Repay negative");
            Assert.AreEqual(PrimaryChoice.None, s.Choice);
            var r = s.Repay(5000);
            Assert.IsTrue(r.IsApplied);
            Assert.AreEqual(1000, r.DebtReduction, "capped at carried cash");
            Assert.AreEqual(0, env.Eco.CarriedCash);

            var env2 = new QA_G2_CoreEnv(QA_G2_CoreEnv.NoDeduction());
            var s2 = ToIntermission(env2, 1000).S;
            env2.SetDebt(300);
            var r2 = s2.Repay(1000);
            Assert.IsTrue(r2.IsApplied);
            Assert.AreEqual(300, r2.DebtReduction, "capped at remaining debt");
            Assert.AreEqual(700, env2.Eco.CarriedCash);
            Assert.AreEqual(0, env2.Eco.Debt);
        }

        [Test]
        public void IM06_Continue_RequiresPrimaryChoice_HealAloneIsNotEnough()
        {
            var env = new QA_G2_CoreEnv(QA_G2_CoreEnv.NoDeduction());
            var drv = ToIntermission(env, 20000, 50);
            var s = drv.S;
            Assert.IsFalse(s.ContinueToNext(), "no choice yet");
            Assert.IsTrue(s.BuyHeal(drv.Health, drv.Max).IsApplied);
            Assert.IsFalse(s.ContinueToNext(), "Heal is not the primary choice");
            Assert.IsTrue(s.Buy("C01", 100).IsApplied);
            Assert.IsTrue(s.ContinueToNext());
            Assert.AreEqual(RunPhase.MinigameIntro, s.Phase);
            Assert.AreEqual(1, s.Index);
            Assert.AreEqual(PrimaryChoice.None, s.Choice);
            Assert.IsFalse(s.ContinueToNext(), "second Continue");
            Assert.AreEqual(1, s.Index);
        }

        [Test]
        public void IM07_NextIntermission_OffersAFreshChoiceAndHeal()
        {
            var env = new QA_G2_CoreEnv(QA_G2_CoreEnv.NoDeduction());
            var drv = new QA_G2_Driver(env.NewRun("r", T.Ok(20000), T.Ok(20000), T.Ok(1)), 100).Start();
            drv.Play(true);
            drv.Health = 40;
            drv.S.CompleteResolve(drv.Health);
            Assert.IsTrue(drv.S.Buy("C01", 1000).IsApplied);
            Assert.IsTrue(drv.S.BuyHeal(drv.Health, drv.Max).IsApplied);
            drv.Health = Math.Min(drv.Max, drv.Health + drv.S.HealAmount);
            Assert.IsTrue(drv.S.ContinueToNext());
            drv.PlayAndComplete(true);
            Assert.AreEqual(RunPhase.Intermission, drv.S.Phase);
            Assert.AreEqual(PrimaryChoice.None, drv.S.Choice);
            Assert.IsFalse(drv.S.HealBoughtThisIntermission);
            Assert.IsTrue(drv.S.Buy("C01", 1000).IsApplied, "a new intermission allows a new choice");
            Assert.IsTrue(drv.S.BuyHeal(drv.Health, drv.Max).IsApplied, "and a new Heal");
            Assert.AreEqual(2, drv.S.Stats.CardsBought);
            Assert.AreEqual(2, drv.S.Stats.HealsBought);
        }

        // ======================= Heal =======================

        [Test]
        public void HL01_Heal_AtMostOncePerIntermission_SeparateFromChoice()
        {
            var env = new QA_G2_CoreEnv(QA_G2_CoreEnv.NoDeduction());
            var drv = ToIntermission(env, 20000, 30);
            var s = drv.S;
            long price = s.HealPrice;
            Assert.Greater(price, 0);
            Assert.IsTrue(s.BuyHeal(30, 100).IsApplied);
            Assert.AreEqual(20000 - price, env.Eco.CarriedCash);
            var again = s.BuyHeal(55, 100);
            Assert.IsFalse(again.IsApplied, "second Heal in the same intermission");
            Assert.AreEqual(20000 - price, env.Eco.CarriedCash);
            Assert.AreEqual(PrimaryChoice.None, s.Choice, "Heal does not consume the primary choice");
            Assert.IsTrue(s.Repay(1000).IsApplied, "primary choice still available after Heal");
            Assert.AreEqual(1, s.Stats.HealsBought);
            Assert.AreEqual(price, s.Stats.HealSpend);
        }

        [Test]
        public void HL02_Heal_AvailableAfterPrimaryChoice()
        {
            var env = new QA_G2_CoreEnv(QA_G2_CoreEnv.NoDeduction());
            var drv = ToIntermission(env, 20000, 30);
            Assert.IsTrue(drv.S.Save().IsApplied);
            Assert.IsTrue(drv.S.BuyHeal(30, 100).IsApplied, "Heal is separate from SAVE");
        }

        [Test]
        public void HL03_Heal_RefusedAtFullHealth_NoCharge_NotConsumed()
        {
            var env = new QA_G2_CoreEnv(QA_G2_CoreEnv.NoDeduction());
            var drv = ToIntermission(env, 20000, 100);
            var r = drv.S.BuyHeal(100, 100);
            Assert.IsTrue(r.IsRejected);
            Assert.AreEqual(RejectReason.HealthFull, r.Reason);
            Assert.AreEqual(20000, env.Eco.CarriedCash);
            Assert.IsFalse(drv.S.HealBoughtThisIntermission);
            Assert.IsTrue(drv.S.BuyHeal(99, 100).IsApplied, "refusal did not consume the Heal");
        }

        [Test]
        public void HL04_Heal_InsufficientCash_Rejected_NotConsumed()
        {
            var env = new QA_G2_CoreEnv(QA_G2_CoreEnv.NoDeduction());
            env.Balance.HealPrice = 5000;
            var drv = ToIntermission(env, 4999, 50);
            var r = drv.S.BuyHeal(50, 100);
            Assert.IsTrue(r.IsRejected);
            Assert.AreEqual(RejectReason.InsufficientFunds, r.Reason);
            Assert.AreEqual(4999, env.Eco.CarriedCash);
            Assert.IsFalse(drv.S.HealBoughtThisIntermission);
            Assert.AreEqual(0, drv.S.Stats.HealsBought);
        }

        [Test]
        public void HL05_HealPrice_FixedForTheRun_EvenIfBalanceChangesAfterStart()
        {
            var env = new QA_G2_CoreEnv(QA_G2_CoreEnv.NoDeduction());
            env.Balance.HealPrice = 5000;
            var drv = new QA_G2_Driver(env.NewRun("r", T.Ok(50000), T.Ok(1), T.Ok(1)), 100).Start();
            env.Balance.HealPrice = 9000; // a tuning change after Run Start
            drv.Play(true);
            drv.Health = 50;
            drv.S.CompleteResolve(50);
            Assert.AreEqual(5000, drv.S.HealPrice);
            Assert.IsTrue(drv.S.BuyHeal(50, 100).IsApplied);
            Assert.AreEqual(45000, env.Eco.CarriedCash, "charged the Run Start price");
            Assert.IsTrue(drv.S.Save().IsApplied);
            Assert.IsTrue(drv.S.ContinueToNext());
            env.Balance.HealPrice = 1;
            drv.PlayAndComplete(true);
            Assert.IsTrue(drv.S.BuyHeal(60, 100).IsApplied);
            Assert.AreEqual(40001, env.Eco.CarriedCash, "still the Run Start price in a later intermission (45,000 + $1 payout - 5,000)");
            Assert.AreEqual(10000, drv.S.Stats.HealSpend);
        }

        [Test]
        public void HL06_HealPrice_NotChangedByLuck_AmountIs()
        {
            var env = new QA_G2_CoreEnv(QA_G2_CoreEnv.NoDeduction());
            var drv = ToIntermission(env, 200000, 10);
            long price = drv.S.HealPrice;
            int amount0 = drv.S.HealAmount;
            var r = drv.S.Repay(100000);
            Assert.IsTrue(r.IsApplied);
            Assert.Greater(r.LuckGained, 0, "precondition: REPAY granted Luck");
            Assert.AreEqual(price, drv.S.HealPrice, "Luck never changes the Heal price");
            Assert.Greater(drv.S.HealAmount, amount0, "Luck improves Heal potency");
            Assert.IsTrue(drv.S.BuyHeal(10, 100).IsApplied);
            Assert.AreEqual(100000 - price, env.Eco.CarriedCash);
        }

        // ======================= D3 terminal sequencing =======================

        [Test]
        public void D3_01_LethalPenaltyOnFinalMinigame_IsDeath_NeverVictory_NoBank()
        {
            var env = new QA_G2_CoreEnv();
            var drv = new QA_G2_Driver(env.NewRun("r", T.Ok(10000), T.Fin(0, 1000000)), 100).Start();
            drv.PlayAndComplete(true); // carried 9,500
            drv.SaveAndContinue();
            drv.Health = 5;
            long debt = env.Eco.Debt;
            var res = drv.Play(false); // takes all 9,500, shortfall → ceil(10 × 990500/1e6) = 10 HP
            Assert.AreEqual(9500, res.CashTaken);
            Assert.AreEqual(10, res.HealthPenalty.Damage);
            Assert.AreEqual(0, drv.Health);
            var terminal = drv.S.CompleteResolve(drv.Health);
            Assert.IsNotNull(terminal);
            Assert.IsTrue(terminal.IsApplied);
            Assert.AreEqual(RunOutcome.Death, drv.S.Outcome);
            Assert.AreEqual(RunPhase.RunResult, drv.S.Phase);
            Assert.AreEqual(0, env.Eco.Wallet, "no bank on death");
            Assert.AreEqual(0, drv.S.Stats.CashBanked);
            Assert.AreEqual(debt, env.Eco.Debt, "earlier deduction kept, penalty did not touch debt");
            Assert.IsFalse(string.IsNullOrEmpty(drv.S.CauseOfDeath), "cause of death recorded");
        }

        [Test]
        public void D3_02_LethalHealthPenaltyOnSingleMinigamePath_IsDeath()
        {
            var env = new QA_G2_CoreEnv();
            var drv = new QA_G2_Driver(env.NewRun("r", T.Hp(5000, 30)), 100).Start();
            drv.Health = 30;
            drv.Play(false);
            Assert.AreEqual(0, drv.Health);
            drv.S.CompleteResolve(0);
            Assert.AreEqual(RunOutcome.Death, drv.S.Outcome);
            Assert.AreEqual(0, env.Eco.Wallet);
        }

        [Test]
        public void D3_03_NonLethalPenaltyOnFinalMinigame_VictoryBanksOnce()
        {
            var env = new QA_G2_CoreEnv();
            var drv = new QA_G2_Driver(env.NewRun("r", T.Ok(10000), T.Fin(0, 1000)), 100).Start();
            drv.PlayAndComplete(true); // carried 9,500
            drv.SaveAndContinue();
            var res = drv.Play(false);
            Assert.AreEqual(1000, res.CashTaken, "penalty committed before victory");
            Assert.AreEqual(8500, env.Eco.CarriedCash);
            var v = drv.S.CompleteResolve(drv.Health);
            Assert.IsTrue(v.IsApplied);
            Assert.AreEqual(RunOutcome.NormalPathVictory, drv.S.Outcome);
            Assert.AreEqual(8500, env.Eco.Wallet, "wallet += carried cash after the penalty");
            Assert.AreEqual(8500, v.WalletDelta);
            Assert.AreEqual(0, env.Eco.CarriedCash);
            Assert.AreEqual(8500, drv.S.Stats.CashBanked);
            Assert.AreEqual(8500, env.Reread().Wallet, "bank committed to the profile");
        }

        [Test]
        public void D3_04_NonLethalZeroCashConversionOnFinalMinigame_Victory_WithPositiveHealth()
        {
            var env = new QA_G2_CoreEnv();
            var drv = new QA_G2_Driver(env.NewRun("r", T.Fin(0, 100)), 100).Start();
            drv.Health = 11;
            drv.Play(false);
            Assert.AreEqual(1, drv.Health);
            drv.S.CompleteResolve(drv.Health);
            Assert.AreEqual(RunOutcome.NormalPathVictory, drv.S.Outcome);
            Assert.AreEqual(0, env.Eco.Wallet);
        }

        [Test]
        public void D3_05_AfterVictory_NothingChangesTheResult()
        {
            var env = new QA_G2_CoreEnv();
            var drv = new QA_G2_Driver(env.NewRun("r", T.Ok(10000), T.Ok(10000)), 100).Start();
            drv.PlayAndComplete(true);
            drv.SaveAndContinue();
            drv.PlayAndComplete(true);
            var s = drv.S;
            Assert.AreEqual(RunOutcome.NormalPathVictory, s.Outcome);
            var terminal = s.TerminalTransaction;
            string ledger = env.Ledger();
            var stats = s.Stats.CashBanked + "/" + s.Stats.CashForfeited + "/" + s.Stats.ObjectivesFailed + "/" + s.Stats.PenaltyHealthDamage;

            Assert.IsNull(s.PlayerDied("late hazard hit"), "late death ignored");
            Assert.IsNull(s.CompleteResolve(0), "late CompleteResolve with 0 Health ignored");
            Assert.IsNull(s.CompleteResolve(100), "repeat CompleteResolve ignored");
            Assert.IsNull(s.ResolveObjective(false, 100, 100), "late objective failure ignored");
            Assert.IsNull(s.ResolveObjective(true, 100, 100), "late objective success ignored");
            Assert.IsFalse(s.BeginLive());
            Assert.IsFalse(s.Buy("C01", 1).IsApplied);
            Assert.IsFalse(s.Repay(1).IsApplied);
            Assert.IsFalse(s.Save().IsApplied);
            Assert.IsFalse(s.BuyHeal(10, 100).IsApplied);
            Assert.IsFalse(s.ContinueToNext());
            Assert.IsTrue(s.Start().IsRejected);

            // direct economy attempts against the settled run
            Assert.IsFalse(env.Eco.RunDeathForfeit("late-death", "r").IsApplied, "no death after victory");
            Assert.IsFalse(env.Eco.NormalPathVictoryCommitted("late-victory", "r").IsApplied, "no second bank");
            Assert.IsFalse(env.Eco.ApplyFinancialPenalty("late-pen", 100, 100, 100).IsApplied, "no late penalty");
            Assert.IsFalse(env.Eco.Payout("late-pay", 100).IsApplied, "no late payout");

            Assert.AreEqual(RunOutcome.NormalPathVictory, s.Outcome);
            Assert.AreEqual(RunPhase.RunResult, s.Phase);
            Assert.AreSame(terminal, s.TerminalTransaction, "exactly one terminal transaction");
            Assert.AreEqual(ledger, env.Ledger());
            Assert.AreEqual(stats, s.Stats.CashBanked + "/" + s.Stats.CashForfeited + "/" + s.Stats.ObjectivesFailed + "/" + s.Stats.PenaltyHealthDamage);
            Assert.AreEqual("", s.CauseOfDeath);
        }

        [Test]
        public void D3_06_AfterDeath_NothingChangesTheResult()
        {
            var env = new QA_G2_CoreEnv();
            var drv = new QA_G2_Driver(env.NewRun("r", T.Ok(10000), T.Ok(10000), T.Ok(10000)), 100).Start();
            drv.PlayAndComplete(true);
            drv.SaveAndContinue();
            drv.S.BeginLive();
            var death = drv.S.PlayerDied("Hazard: turret");
            Assert.IsTrue(death.IsApplied);
            var s = drv.S;
            string ledger = env.Ledger();
            Assert.IsNull(s.PlayerDied("again"));
            Assert.IsNull(s.ResolveObjective(true, 100, 100));
            Assert.IsNull(s.CompleteResolve(100));
            Assert.IsFalse(s.BeginLive());
            Assert.IsFalse(s.Buy("C01", 1).IsApplied);
            Assert.IsFalse(s.BuyHeal(10, 100).IsApplied);
            Assert.IsFalse(s.ContinueToNext());
            Assert.IsFalse(env.Eco.NormalPathVictoryCommitted("late-victory", "r").IsApplied, "no victory after death");
            Assert.AreEqual(RunOutcome.Death, s.Outcome);
            Assert.AreSame(death, s.TerminalTransaction);
            Assert.AreEqual("Hazard: turret", s.CauseOfDeath);
            Assert.AreEqual(ledger, env.Ledger());
        }

        [Test]
        public void D3_07_CompleteResolveWithZeroOrNegativeHealth_IsDeath_EvenAfterSuccess()
        {
            foreach (int hp in new[] { 0, -7 })
            {
                var env = new QA_G2_CoreEnv();
                var drv = new QA_G2_Driver(env.NewRun("r", T.Ok(10000)), 100).Start();
                drv.Play(true); // e.g. a hazard hit landed in the same frame as the success
                var t = drv.S.CompleteResolve(hp);
                Assert.IsNotNull(t);
                Assert.AreEqual(RunOutcome.Death, drv.S.Outcome, "hp=" + hp + ": never a victory at 0 Health");
                Assert.AreEqual(0, env.Eco.Wallet, "hp=" + hp);
                Assert.AreEqual(0, env.Eco.CarriedCash, "hp=" + hp + ": carried forfeited");
                Assert.AreEqual(1000000 - 500, env.Eco.Debt, "hp=" + hp + ": deduction kept");
            }
        }

        [Test]
        public void D3_08_DeathReportedTwice_ViaPlayerDiedThenCompleteResolve_CommitsOnce()
        {
            var env = new QA_G2_CoreEnv();
            var drv = new QA_G2_Driver(env.NewRun("r", T.Hp(1000, 50)), 100).Start();
            drv.Health = 50;
            drv.Play(false);
            var d1 = drv.S.PlayerDied("Objective penalty");
            Assert.IsTrue(d1.IsApplied);
            Assert.IsNull(drv.S.CompleteResolve(0));
            Assert.IsNull(drv.S.CompleteResolve(50), "a stale positive Health must not create a victory");
            Assert.AreEqual(RunOutcome.Death, drv.S.Outcome);
            Assert.AreSame(d1, drv.S.TerminalTransaction);
        }

        // ======================= death / victory ledgers =======================

        [Test]
        public void DV01_Death_ForfeitsCarried_KeepsDeductionsAndRepayments_WalletUnchanged()
        {
            var env = new QA_G2_CoreEnv();
            env.Profile.Commit(null, d => d.wallet = 777);
            var drv = new QA_G2_Driver(env.NewRun("r", T.Ok(100000), T.Ok(100000), T.Ok(100000)), 100).Start();
            drv.PlayAndComplete(true);                 // A=5,000; carried 95,000
            Assert.IsTrue(drv.S.Repay(20000).IsApplied); // carried 75,000
            Assert.IsTrue(drv.S.ContinueToNext());
            drv.PlayAndComplete(true);                 // A=5,000; carried 170,000
            Assert.IsTrue(drv.S.Save().IsApplied);
            Assert.IsTrue(drv.S.ContinueToNext());
            drv.S.BeginLive();
            long carried = env.Eco.CarriedCash;
            Assert.AreEqual(170000, carried);
            var d = drv.S.PlayerDied("Hazard");
            Assert.IsTrue(d.IsApplied);
            Assert.AreEqual(0, env.Eco.CarriedCash, "carried cash forfeited");
            Assert.AreEqual(carried, drv.S.Stats.CashForfeited);
            Assert.AreEqual(777, env.Eco.Wallet, "wallet unchanged on death");
            Assert.AreEqual(1000000 - 5000 - 20000 - 5000, env.Eco.Debt, "committed deductions and repayments kept");
            var reread = env.Reread();
            Assert.AreEqual(1000000 - 30000, reread.Debt);
            Assert.AreEqual(777, reread.Wallet);
            Assert.AreEqual(10000, drv.S.Stats.AutomaticDeductions);
            Assert.AreEqual(20000, drv.S.Stats.Repaid);
            Assert.AreEqual(200000, drv.S.Stats.PayoutsGross);
            Assert.AreEqual(0, drv.S.Stats.CashBanked);
        }

        [Test]
        public void DV02_Victory_WalletIncreasesExactlyByCarried()
        {
            var env = new QA_G2_CoreEnv();
            env.Profile.Commit(null, d => d.wallet = 1234);
            var drv = new QA_G2_Driver(env.NewRun("r", T.Ok(10000), T.Ok(20000)), 100).Start();
            drv.PlayAndComplete(true);                // carried 9,500
            Assert.IsTrue(drv.S.Buy("C01", 2500).IsApplied); // 7,000
            Assert.IsTrue(drv.S.ContinueToNext());
            drv.Play(true);                           // +19,000 = 26,000
            long carried = env.Eco.CarriedCash;
            Assert.AreEqual(26000, carried);
            drv.S.CompleteResolve(drv.Health);
            Assert.AreEqual(1234 + carried, env.Eco.Wallet);
            Assert.AreEqual(0, env.Eco.CarriedCash);
            Assert.AreEqual(carried, drv.S.Stats.CashBanked);
            Assert.AreEqual(1000000 - 1500, env.Eco.Debt);
        }

        [Test]
        public void DV03_RunLuck_ClearsAtRunDeath()
        {
            // GDD §5.5 "Run death: ... Run cards and run Luck clear." §8.2 "run Luck ... resets at run end".
            var env = new QA_G2_CoreEnv(QA_G2_CoreEnv.NoDeduction());
            var drv = ToIntermission(env, 50000, 100);
            Assert.IsTrue(drv.S.Repay(30000).IsApplied);
            Assert.AreEqual(3, env.Eco.RunLuck, "precondition");
            Assert.IsTrue(drv.S.PlayerDied("quit").IsApplied);
            Assert.AreEqual(0, env.Eco.RunLuck, "run Luck must clear at RunDeath");
            Assert.AreEqual(drv.S.PermanentLuck, drv.S.EffectiveLuck, "effective Luck back to permanent Luck at run end");
        }

        [Test]
        public void DV04_RunLuck_ClearsAtRunVictory()
        {
            var env = new QA_G2_CoreEnv(QA_G2_CoreEnv.NoDeduction());
            var drv = new QA_G2_Driver(env.NewRun("r", T.Ok(50000), T.Ok(1)), 100).Start();
            drv.PlayAndComplete(true);
            Assert.IsTrue(drv.S.Repay(30000).IsApplied);
            Assert.AreEqual(3, env.Eco.RunLuck, "precondition");
            Assert.IsTrue(drv.S.ContinueToNext());
            drv.PlayAndComplete(true);
            Assert.AreEqual(RunOutcome.NormalPathVictory, drv.S.Outcome);
            Assert.AreEqual(0, env.Eco.RunLuck, "run Luck must clear at RunVictory (§8.2 resets at run end)");
        }

        [Test]
        public void DV05_RunResultStats_AreConsistent()
        {
            var env = new QA_G2_CoreEnv();
            var drv = new QA_G2_Driver(env.NewRun("r", T.Ok(40000), T.Fin(30000, 2000), T.Ok(60000)), 100).Start();
            drv.Play(true);
            drv.Health = 60;
            drv.S.CompleteResolve(60);                                // A=2,000; carried 38,000
            Assert.IsTrue(drv.S.BuyHeal(60, 100).IsApplied);          // -5,000 → 33,000
            Assert.IsTrue(drv.S.Buy("C04", 3000).IsApplied);          // 30,000
            Assert.IsTrue(drv.S.ContinueToNext());
            drv.PlayAndComplete(false);                               // -2,000 → 28,000
            Assert.IsTrue(drv.S.Repay(10000).IsApplied);              // 18,000; luck 1
            Assert.IsTrue(drv.S.ContinueToNext());
            drv.PlayAndComplete(true);                                // A=3,000; +57,000 → 75,000; banked
            var st = drv.S.Stats;
            Assert.AreEqual(RunOutcome.NormalPathVictory, drv.S.Outcome);
            Assert.AreEqual(1000000, st.DebtAtStart);
            Assert.AreEqual(2, st.MinigamesCleared);
            Assert.AreEqual(1, st.ObjectivesFailed);
            Assert.AreEqual(100000, st.PayoutsGross);
            Assert.AreEqual(5000, st.AutomaticDeductions);
            Assert.AreEqual(10000, st.Repaid);
            Assert.AreEqual(1, st.LuckGained);
            Assert.AreEqual(1, st.CardsBought);
            Assert.AreEqual(3000, st.CardSpend);
            CollectionAssert.AreEqual(new[] { "C04" }, st.CardIdsBought);
            Assert.AreEqual(1, st.HealsBought);
            Assert.AreEqual(5000, st.HealSpend);
            Assert.AreEqual(2000, st.PenaltyCashTaken);
            Assert.AreEqual(0, st.PenaltyHealthDamage);
            Assert.AreEqual(75000, st.CashBanked);
            Assert.AreEqual(0, st.CashForfeited);
            Assert.AreEqual(1000000 - 15000, env.Eco.Debt);
            Assert.AreEqual(75000, env.Eco.Wallet);
        }

        // ======================= across runs in one session =======================

        [Test]
        public void XR01_TwoRuns_DebtReductionsPersist_RunLuckResets_HealPriceFixedPerRun()
        {
            var env = new QA_G2_CoreEnv();
            env.Balance.HealPrice = 5000;
            var r1 = new QA_G2_Driver(env.NewRunWithLuck("run-1", 2, T.Ok(100000), T.Ok(1000), T.Ok(1000)), 100).Start();
            r1.PlayAndComplete(true);                            // A 5,000; carried 95,000
            var rep = r1.S.Repay(30000);                         // luck 3
            Assert.IsTrue(rep.IsApplied);
            Assert.AreEqual(3, env.Eco.RunLuck);
            Assert.AreEqual(5, r1.S.EffectiveLuck);
            env.Balance.HealPrice = 8000;                        // tuning change mid-run
            Assert.AreEqual(5000, r1.S.HealPrice);
            Assert.IsTrue(r1.S.ContinueToNext());
            r1.S.BeginLive();
            Assert.IsTrue(r1.S.PlayerDied("Hazard").IsApplied);
            long debtAfterRun1 = 1000000 - 5000 - 30000;
            Assert.AreEqual(debtAfterRun1, env.Eco.Debt);

            var r2 = new QA_G2_Driver(env.NewRunWithLuck("run-2", 2, T.Ok(10000), T.Ok(1)), 100).Start();
            Assert.AreEqual(0, env.Eco.RunLuck, "run Luck resets at the next Run Start");
            Assert.AreEqual(2, r2.S.EffectiveLuck, "effective Luck = permanent only");
            Assert.AreEqual(0, env.Eco.CarriedCash, "carried cash $0 at Run Start");
            Assert.AreEqual(debtAfterRun1, r2.S.Stats.DebtAtStart, "debt reductions persist into run 2");
            Assert.AreEqual(8000, r2.S.HealPrice, "run 2 fixes its own Heal price at its Run Start");
            r2.Play(true);
            r2.Health = 50;
            r2.S.CompleteResolve(50);
            Assert.AreEqual(debtAfterRun1 - 500, env.Eco.Debt);
            Assert.IsTrue(r2.S.BuyHeal(50, 100).IsApplied);
            Assert.AreEqual(9500 - 8000, env.Eco.CarriedCash);
            Assert.AreEqual(debtAfterRun1 - 500, env.Reread().Debt, "profile store holds the committed debt");
        }

        [Test]
        public void XR02_NewServicesOverSameStore_SeeCommittedDebtAndWallet()
        {
            var env = new QA_G2_CoreEnv();
            var r1 = new QA_G2_Driver(env.NewRun("run-1", T.Ok(10000)), 100).Start();
            r1.PlayAndComplete(true);
            Assert.AreEqual(RunOutcome.NormalPathVictory, r1.S.Outcome);

            // "later in the session": a fresh ProfileService/EconomyService over the same in-memory store
            var profile2 = env.Reread();
            var eco2 = new DeathDebt.Core.Economy.EconomyService(profile2, env.Up, env.Con, env.Config);
            Assert.AreEqual(999500, eco2.Debt);
            Assert.AreEqual(9500, eco2.Wallet);
            var s2 = new RunSession(eco2, env.Config, env.Balance, new List<MinigameTerms> { T.Ok(1000) }, "run-2");
            Assert.IsTrue(s2.Start().IsApplied);
            Assert.AreEqual(0, eco2.CarriedCash);
            Assert.AreEqual(0, eco2.RunLuck);
        }

        // ======================= anti-farming =======================

        [Test]
        public void AF01_SameRunIdCannotBeRestarted_SecondConcurrentRunRefused()
        {
            var env = new QA_G2_CoreEnv();
            var a = new QA_G2_Driver(env.NewRun("r", T.Ok(10000), T.Ok(1)), 100).Start();
            a.PlayAndComplete(true);
            string ledger = env.Ledger();

            var replay = env.NewRun("r", T.Ok(10000), T.Ok(1));
            Assert.IsFalse(replay.Start().IsApplied, "same run id replay");
            Assert.IsNull(replay.ResolveObjective(true, 100, 100));
            Assert.IsFalse(replay.BeginLive());

            var other = env.NewRun("r-other", T.Ok(10000));
            var st = other.Start();
            Assert.IsFalse(st.IsApplied, "second run while one is in progress");
            Assert.AreEqual(RejectReason.RunInProgress, st.Reason);
            Assert.AreEqual(ledger, env.Ledger());

            a.S.PlayerDied("x");
            var replayAfterEnd = env.NewRun("r", T.Ok(10000));
            Assert.IsFalse(replayAfterEnd.Start().IsApplied, "a finished run id cannot start again");
            Assert.AreEqual(0, env.Eco.CarriedCash);
        }

        [Test]
        public void AF02_RandomOperationSequences_KeepLedgerInvariants()
        {
            var rng = new Random(20261022);
            QA_G2_CoreEnv env = null;
            for (int run = 0; run < 400; run++)
            {
                if (run % 40 == 0) env = new QA_G2_CoreEnv(new EconomyConfig { DeductionRate = (decimal)(rng.Next(0, 21) / 100.0) });
                int n = rng.Next(1, 5);
                var path = new List<MinigameTerms>();
                for (int i = 0; i < n; i++)
                {
                    var kind = (PenaltyKind)rng.Next(0, 3);
                    path.Add(new MinigameTerms
                    {
                        Name = "m" + i,
                        Payout = rng.Next(0, 4) == 0 ? 0 : rng.Next(1, 200001),
                        Penalty = kind,
                        FinancialPenalty = rng.Next(0, 5) == 0 ? 0 : rng.Next(1, 50001),
                        HealthPenalty = rng.Next(0, 41)
                    });
                }
                int max = rng.Next(1, 151);
                int hp = max;
                string id = "fz" + run;
                var s = new RunSession(env.Eco, env.Config, env.Balance, path, id, rng.Next(0, 5));
                long debt0 = env.Eco.Debt, wallet0 = env.Eco.Wallet;
                Assert.IsTrue(s.Start().IsApplied, id);
                long expectedGross = 0;
                var paid = new HashSet<int>();
                long prevDebt = debt0;
                RunOutcome settled = RunOutcome.None;
                TransactionResult settledTx = null;
                string frozen = null;

                for (int step = 0; step < 160; step++)
                {
                    string where = id + " step " + step;
                    long carriedBefore = env.Eco.CarriedCash;
                    int op = rng.Next(0, 13);
                    switch (op)
                    {
                        case 0: case 10: s.BeginLive(); break;
                        case 1: case 11:
                            {
                                var res = s.ResolveObjective(rng.Next(0, 3) != 0, max, hp);
                                if (res != null)
                                {
                                    if (res.Success && res.Payout > 0)
                                    {
                                        Assert.IsTrue(paid.Add(res.MinigameIndex), where + ": second payout for minigame " + res.MinigameIndex);
                                        expectedGross += res.Payout;
                                    }
                                    if (res.HealthPenalty != null) hp = Math.Max(0, hp - res.HealthPenalty.Damage);
                                }
                                break;
                            }
                        case 2: case 12: s.CompleteResolve(hp); break;
                        case 3: s.Buy("c", rng.Next(0, 60001)); break;
                        case 4: s.Repay(rng.Next(-10, 100001)); break;
                        case 5: s.Save(); break;
                        case 6:
                            {
                                var h = s.BuyHeal(hp, max);
                                if (h.IsApplied) hp = Math.Min(max, hp + s.HealAmount);
                                break;
                            }
                        case 7: s.ContinueToNext(); break;
                        case 8: if (rng.Next(0, 15) == 0) s.PlayerDied("fuzz"); break;
                        case 9: s.Start(); break;
                    }

                    Assert.GreaterOrEqual(env.Eco.CarriedCash, 0, where + " carried");
                    Assert.GreaterOrEqual(env.Eco.Debt, 0, where + " debt");
                    Assert.GreaterOrEqual(env.Eco.Wallet, 0, where + " wallet");
                    Assert.LessOrEqual(env.Eco.Debt, prevDebt, where + ": debt increased");
                    prevDebt = env.Eco.Debt;
                    Assert.AreEqual(s.Phase == RunPhase.RunResult, s.IsTerminal, where + ": RunResult iff terminal");

                    if (settled == RunOutcome.None && s.Outcome != RunOutcome.None)
                    {
                        settled = s.Outcome;
                        settledTx = s.TerminalTransaction;
                        if (settled == RunOutcome.NormalPathVictory)
                        {
                            Assert.Greater(hp, 0, where + ": victory with 0 Health");
                            Assert.AreEqual(wallet0 + carriedBefore, env.Eco.Wallet, where + ": bank = carried cash");
                        }
                        else Assert.AreEqual(wallet0, env.Eco.Wallet, where + ": wallet changed on death");
                        Assert.AreEqual(0, env.Eco.CarriedCash, where + ": carried after terminal");
                        frozen = env.Ledger() + "|" + s.Phase + "|" + s.Index;
                    }
                    else if (settled != RunOutcome.None)
                    {
                        Assert.AreEqual(settled, s.Outcome, where + ": outcome changed after terminal");
                        Assert.AreSame(settledTx, s.TerminalTransaction, where + ": second terminal transaction");
                        Assert.AreEqual(frozen, env.Ledger() + "|" + s.Phase + "|" + s.Index, where + ": state changed after terminal");
                    }
                    else Assert.AreEqual(wallet0, env.Eco.Wallet, where + ": wallet moved before terminal");
                }
                if (!s.IsTerminal) Assert.IsTrue(s.PlayerDied("end").IsApplied, id + " end");

                var st = s.Stats;
                Assert.AreEqual(expectedGross, st.PayoutsGross, id + " gross payouts");
                long accounted = (debt0 - env.Eco.Debt) + env.Eco.CarriedCash + (env.Eco.Wallet - wallet0)
                    + st.CardSpend + st.HealSpend + st.PenaltyCashTaken + st.CashForfeited;
                Assert.AreEqual(expectedGross, accounted, id + ": money not conserved (debt cut + carried + banked + spends + penalties + forfeited)");
                Assert.AreEqual(st.AutomaticDeductions + st.Repaid, debt0 - env.Eco.Debt, id + ": debt change = deductions + repayments");
                Assert.AreEqual(env.Eco.Wallet - wallet0, st.CashBanked, id + " banked");
            }
        }
    }
}
