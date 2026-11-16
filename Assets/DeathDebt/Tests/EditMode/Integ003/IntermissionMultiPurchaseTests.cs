using System;
using DeathDebt.Core.Economy;
using DeathDebt.Core.MinigameContracts;
using DeathDebt.Core.Profile;
using DeathDebt.Core.Progression;
using DeathDebt.Core.Run;
using NUnit.Framework;
using UnityEngine;

namespace DeathDebt.Tests.Integ003
{
    /// <summary>
    /// TNC-INTEG-003 F05 (PP26-08/12/13/14/15) — intermission financial choices. Derived from the order's acceptance criteria:
    /// exact ledger math before/after each operation; two sequential eligible purchases; repay after purchase; purchase after
    /// repay subject to affordability; cannot spend more than carried cash; results and debt change once (duplicate / retry /
    /// relaunch replay); explicit Continue incl. a no-purchase exit; debt-zero unlock unchanged; flag OFF keeps the approved
    /// one-primary-choice rule. Pure EditMode, in-memory profile store, no scene.
    /// </summary>
    public class IntermissionMultiPurchaseTests
    {
        const long StartDebt = 1000000; // ProfileData.StartingDebt (APPROVED GDD 8.4)

        // ---------- fixture ----------

        sealed class FlakyStore : IProfileStore
        {
            readonly MemoryProfileStore inner = new MemoryProfileStore();
            public bool Fail;
            public ProfileLoadResult Load() { return inner.Load(); }
            public void Save(ProfileData data)
            {
                if (Fail) throw new System.IO.IOException("TEST: disk full");
                inner.Save(data);
            }
        }

        sealed class Env
        {
            public readonly FlakyStore Store = new FlakyStore();
            public ProfileService Profile;
            public EconomyService Eco;
            public RunSession S;

            public Env(bool multi, long payout = 10000, long debt = StartDebt, string runId = "r1")
            {
                Profile = new ProfileService(Store) { RetryDelay = null, SaveAttempts = 1 };
                Profile.Load();
                Profile.Save();
                if (debt != StartDebt) Profile.Commit(null, d => d.debt = debt);
                var config = new EconomyConfig { DeductionRate = 0m }; // no automatic deduction: carried cash == payout exactly
                Eco = new EconomyService(Profile, UpgradeCatalog.CreateTemp(), ContractCatalog.CreateTemp(), config);
                var balance = new RunBalance { IntermissionMultiPurchase = multi, HealPrice = 5000 };
                var path = new[]
                {
                    new MinigameTerms { Name = "a", Payout = payout, Penalty = PenaltyKind.None },
                    new MinigameTerms { Name = "b", Payout = payout, Penalty = PenaltyKind.None },
                    new MinigameTerms { Name = "c", Payout = payout, Penalty = PenaltyKind.None },
                };
                S = new RunSession(Eco, config, balance, path, runId);
                Assert.IsTrue(S.Start().IsApplied, "Start");
                PlayToIntermission();
            }

            public void PlayToIntermission()
            {
                Assert.IsTrue(S.BeginLive(), "BeginLive");
                Assert.IsNotNull(S.ResolveObjective(true, 100, 100), "Resolve");
                S.CompleteResolve(100);
                Assert.AreEqual(RunPhase.Intermission, S.Phase, "expected an intermission");
            }

            public string Ledger() { return $"debt={Eco.Debt} wallet={Eco.Wallet} carried={Eco.CarriedCash} luck={Eco.RunLuck}"; }

            public ProfileService Reread()
            {
                var p = new ProfileService(Store);
                p.Load();
                return p;
            }
        }

        static void AssertLedger(Env e, long debt, long carried, string because)
        {
            Assert.AreEqual(debt, e.Eco.Debt, because + " (debt)");
            Assert.AreEqual(carried, e.Eco.CarriedCash, because + " (carried cash)");
            Assert.AreEqual(0, e.Eco.Wallet, because + " (wallet untouched in an intermission)");
        }

        // ---------- defaults / configuration ----------

        [Test]
        public void Flag_DefaultsOff_InCoreAndInTheUnityAsset_AndIsCopiedToTheRun()
        {
            Assert.IsFalse(new RunBalance().IntermissionMultiPurchase, "Core default must keep the approved rule");
            var so = ScriptableObject.CreateInstance<RunBalanceSettings>();
            try
            {
                Assert.IsFalse(so.intermissionMultiPurchase, "asset default must keep the approved rule");
                Assert.IsFalse(so.ToRunBalance().IntermissionMultiPurchase);
                so.intermissionMultiPurchase = true;
                Assert.IsTrue(so.ToRunBalance().IntermissionMultiPurchase, "asset flag reaches the Core balance");
            }
            finally { UnityEngine.Object.DestroyImmediate(so); }
            Assert.IsTrue(new Env(true).S.MultiPurchase, "RunSession reads the flag at Start");
            Assert.IsFalse(new Env(false).S.MultiPurchase);
        }

        // ---------- flag OFF: reproduction of the one-purchase rule (legacy, documented, unchanged) ----------

        [Test]
        public void FlagOff_Repro_SecondBuyAfterBuy_IsChoiceAlreadyMade_NoMoneyMoves()
        {
            var e = new Env(false);
            AssertLedger(e, StartDebt, 10000, "after payout");
            var first = e.S.Buy("C01", 3000);
            Assert.IsTrue(first.IsApplied);
            Assert.AreEqual("run:r1:i0:primary", first.TransactionId);
            AssertLedger(e, StartDebt, 7000, "after first buy");
            string before = e.Ledger();
            var second = e.S.Buy("C02", 1000);
            Assert.IsTrue(second.IsRejected, "the reported one-purchase problem: a second eligible, affordable purchase is refused");
            Assert.AreEqual(RejectReason.ChoiceAlreadyMade, second.Reason);
            Assert.AreEqual(RejectReason.ChoiceAlreadyMade, e.S.Repay(1000).Reason, "repay after purchase also refused (legacy)");
            Assert.AreEqual(before, e.Ledger(), "refusals move no money");
            Assert.AreEqual(1, e.S.Stats.CardsBought);
        }

        [Test]
        public void FlagOff_ContinueWithoutChoice_IsRefused_SaveThenContinueWorks()
        {
            var e = new Env(false);
            Assert.IsFalse(e.S.CanContinue);
            Assert.IsFalse(e.S.ContinueToNext(), "legacy: Continue needs the primary choice");
            Assert.AreEqual(RunPhase.Intermission, e.S.Phase);
            Assert.IsTrue(e.S.Save().IsApplied);
            Assert.IsTrue(e.S.ContinueToNext());
            AssertLedger(e, StartDebt, 10000, "SAVE keeps the cash");
        }

        // ---------- flag ON: purchases ----------

        [Test]
        public void On_TwoSequentialPurchases_BothApply_ExactLedger_DistinctTxIds()
        {
            var e = new Env(true);
            AssertLedger(e, StartDebt, 10000, "before");
            var a = e.S.Buy("C01", 3000);
            Assert.IsTrue(a.IsApplied, "first purchase");
            Assert.AreEqual("run:r1:i0:primary", a.TransactionId, "first action keeps the primary id");
            AssertLedger(e, StartDebt, 7000, "after purchase 1");
            Assert.IsTrue(e.S.CanBuy("C02", 2500), "affordability re-evaluated: second offer still buyable");
            var b = e.S.Buy("C02", 2500);
            Assert.IsTrue(b.IsApplied, "second purchase");
            Assert.AreEqual("run:r1:i0:buy:C02", b.TransactionId);
            AssertLedger(e, StartDebt, 4500, "after purchase 2");
            Assert.AreEqual(PrimaryChoice.Buy, e.S.Choice, "Choice = first applied action");
            Assert.AreEqual(2, e.S.Stats.CardsBought);
            Assert.AreEqual(5500, e.S.Stats.CardSpend);
            Assert.AreEqual(2, e.S.CardsBoughtThisIntermission);
            Assert.AreEqual(5500, e.S.CardSpendThisIntermission);
            CollectionAssert.AreEqual(new[] { "C01", "C02" }, e.S.Stats.CardIdsBought);
        }

        [Test]
        public void On_RepayAfterPurchase_ExactLedger_DebtPersistedOnce()
        {
            var e = new Env(true);
            Assert.IsTrue(e.S.Buy("C01", 3000).IsApplied);
            AssertLedger(e, StartDebt, 7000, "after purchase");
            Assert.IsTrue(e.S.CanRepay);
            var r = e.S.Repay(3500);
            Assert.IsTrue(r.IsApplied, "repay after purchase");
            Assert.AreEqual("run:r1:i0:repay:0", r.TransactionId);
            Assert.AreEqual(3500, r.DebtReduction);
            AssertLedger(e, StartDebt - 3500, 3500, "after repay");
            Assert.AreEqual(StartDebt - 3500, e.Reread().Debt, "repayment saved to the profile immediately");
            Assert.AreEqual(3500, e.S.Stats.Repaid);
            Assert.AreEqual(3500, e.S.RepaidThisIntermission);
        }

        [Test]
        public void On_PurchaseAfterRepay_SubjectToAffordability()
        {
            var e = new Env(true);
            var rep = e.S.Repay(8000);
            Assert.IsTrue(rep.IsApplied);
            Assert.AreEqual("run:r1:i0:primary", rep.TransactionId, "repay first keeps the primary id");
            AssertLedger(e, StartDebt - 8000, 2000, "after repay");

            Assert.IsFalse(e.S.CanBuy("C01", 3000), "3000 > 2000 carried: not affordable");
            string before = e.Ledger();
            var tooMuch = e.S.Buy("C01", 3000);
            Assert.IsTrue(tooMuch.IsRejected);
            Assert.AreEqual(RejectReason.InsufficientFunds, tooMuch.Reason);
            Assert.AreEqual(before, e.Ledger(), "rejected purchase changes nothing");
            Assert.IsFalse(e.S.IsBoughtThisIntermission("C01"));
            Assert.AreEqual(0, e.S.Stats.CardsBought);

            var ok = e.S.Buy("C02", 2000);
            Assert.IsTrue(ok.IsApplied, "affordable purchase after repay");
            AssertLedger(e, StartDebt - 8000, 0, "after purchase");
        }

        [Test]
        public void On_InsufficientFunds_Rejected_NoStateChange_AndCannotSpendMoreThanCarried()
        {
            var e = new Env(true, payout: 4000);
            Assert.IsTrue(e.S.Buy("C01", 3000).IsApplied);
            AssertLedger(e, StartDebt, 1000, "after purchase");
            string before = e.Ledger();
            var stats = $"{e.S.Stats.CardsBought}/{e.S.Stats.CardSpend}/{e.S.CardsBoughtThisIntermission}/{e.S.Choice}";
            var r = e.S.Buy("C02", 1001);
            Assert.IsTrue(r.IsRejected);
            Assert.AreEqual(RejectReason.InsufficientFunds, r.Reason);
            Assert.AreEqual(before, e.Ledger());
            Assert.AreEqual(stats, $"{e.S.Stats.CardsBought}/{e.S.Stats.CardSpend}/{e.S.CardsBoughtThisIntermission}/{e.S.Choice}");
            Assert.IsFalse(e.S.IsBoughtThisIntermission("C02"));
            // The rejected id was not consumed: once affordable (exact cash) the same card buys under that id.
            var exact = e.S.Buy("C02", 1000);
            Assert.IsTrue(exact.IsApplied);
            Assert.AreEqual("run:r1:i0:buy:C02", exact.TransactionId);
            AssertLedger(e, StartDebt, 0, "spent exactly the carried cash, never more");
            Assert.IsTrue(e.S.Buy("C03", 1).IsRejected, "nothing left to spend");
            Assert.IsTrue(e.S.BuyHeal(50, 100).IsRejected, "Heal is not affordable either");
            Assert.IsFalse(e.S.CanRepay, "no cash: nothing to repay");
            Assert.AreEqual(RejectReason.NothingToRepay, e.S.Repay(1).Reason);
            AssertLedger(e, StartDebt, 0, "cash never negative");
        }

        // ---------- flag ON: idempotency ----------

        [Test]
        public void On_SameActionReplayed_DuplicateTx_AppliesOnce()
        {
            var e = new Env(true, payout: 20000);
            var buy = e.S.Buy("C01", 3000);
            var again = e.S.Buy("C01", 3000);
            Assert.IsTrue(again.IsDuplicate, "same offer twice in one visit: duplicate, no second charge");
            Assert.AreEqual(buy.TransactionId, again.TransactionId);
            AssertLedger(e, StartDebt, 17000, "one charge");

            var rep = e.S.Repay(2000);
            Assert.IsTrue(rep.IsApplied);
            string before = e.Ledger();
            var replay = e.Eco.Repay(rep.TransactionId, 2000);
            Assert.IsTrue(replay.IsDuplicate, "replaying the repay transaction id is a no-op");
            Assert.AreEqual(before, e.Ledger());

            Assert.IsTrue(e.S.BuyHeal(50, 100).IsApplied);
            Assert.IsTrue(e.S.BuyHeal(55, 100).IsDuplicate, "Heal stays once per intermission");
            AssertLedger(e, StartDebt - 2000, 10000, "20000 - 3000 card - 2000 repay - 5000 heal");

            Assert.IsTrue(e.S.Save().IsApplied);
            Assert.IsTrue(e.S.Save().IsDuplicate, "SAVE once");
            AssertLedger(e, StartDebt - 2000, 10000, "SAVE moves no money");
            Assert.AreEqual(1, e.S.Stats.CardsBought);
            Assert.AreEqual(1, e.S.Stats.HealsBought);
        }

        [Test]
        public void On_RepeatedRepays_EachOwnDeterministicId_ExactMath()
        {
            var e = new Env(true);
            var r1 = e.S.Repay(1000);
            var r2 = e.S.Repay(1000);
            var r3 = e.S.Repay(1000);
            Assert.AreEqual("run:r1:i0:primary", r1.TransactionId);
            Assert.AreEqual("run:r1:i0:repay:1", r2.TransactionId);
            Assert.AreEqual("run:r1:i0:repay:2", r3.TransactionId);
            Assert.IsTrue(r1.IsApplied && r2.IsApplied && r3.IsApplied);
            AssertLedger(e, StartDebt - 3000, 7000, "three repays of 1000");
            Assert.AreEqual(3, e.S.RepaysThisIntermission);
            Assert.AreEqual(3000, e.S.Stats.Repaid);
        }

        [Test]
        public void On_RepaySaveFails_NoChange_RetryUsesSameId_AppliesOnce_ReplayAfterRelaunchIsDuplicate()
        {
            var e = new Env(true);
            Assert.IsTrue(e.S.Buy("C01", 1000).IsApplied);
            e.Store.Fail = true;
            var failed = e.S.Repay(2000);
            Assert.IsTrue(failed.IsRejected);
            Assert.AreEqual(RejectReason.SaveFailed, failed.Reason);
            AssertLedger(e, StartDebt, 9000, "failed save changes nothing");
            Assert.AreEqual(0, e.S.RepaysThisIntermission);
            e.Store.Fail = false;
            var retry = e.S.Repay(2000);
            Assert.IsTrue(retry.IsApplied);
            Assert.AreEqual(failed.TransactionId, retry.TransactionId, "retry re-uses the id of the attempt that did not commit");
            AssertLedger(e, StartDebt - 2000, 7000, "applied once");

            // Relaunch: a new economy over the saved profile sees the id as already applied.
            var relaunched = e.Reread();
            var eco2 = new EconomyService(relaunched, UpgradeCatalog.CreateTemp(), ContractCatalog.CreateTemp(), new EconomyConfig { DeductionRate = 0m });
            Assert.IsTrue(eco2.Repay(retry.TransactionId, 2000).IsDuplicate, "persisted repay id replays as a no-op after relaunch");
            Assert.AreEqual(StartDebt - 2000, relaunched.Debt);
        }

        // ---------- flag ON: Continue ----------

        [Test]
        public void On_ContinueWithNoPurchase_Allowed_KeepsCash_NextVisitIsFresh()
        {
            var e = new Env(true);
            Assert.IsTrue(e.S.CanContinue, "Continue is always available");
            Assert.IsTrue(e.S.ContinueToNext(), "no-purchase exit");
            Assert.AreEqual(RunPhase.MinigameIntro, e.S.Phase);
            Assert.AreEqual(1, e.S.Index);
            AssertLedger(e, StartDebt, 10000, "nothing spent");

            e.PlayToIntermission();
            AssertLedger(e, StartDebt, 20000, "second payout");
            Assert.AreEqual(0, e.S.CardsBoughtThisIntermission, "visit counters reset");
            var buy = e.S.Buy("C01", 3000);
            Assert.IsTrue(buy.IsApplied, "the next visit offers fresh purchases");
            Assert.AreEqual("run:r1:i1:primary", buy.TransactionId);
            Assert.IsTrue(e.S.Buy("C01", 3000).IsDuplicate, "same card twice in this visit is still a duplicate");
            Assert.IsTrue(e.S.ContinueToNext(), "Continue after purchases");
        }

        [Test]
        public void On_ActionsInAnyOrder_HealRepayBuySave_ThenContinue()
        {
            var e = new Env(true, payout: 30000);
            Assert.IsTrue(e.S.BuyHeal(40, 100).IsApplied, "Heal first (separate; does not take the primary id)");
            AssertLedger(e, StartDebt, 25000, "after heal");
            Assert.AreEqual(PrimaryChoice.None, e.S.Choice);
            var rep = e.S.Repay(5000);
            Assert.AreEqual("run:r1:i0:primary", rep.TransactionId);
            AssertLedger(e, StartDebt - 5000, 20000, "after repay");
            Assert.IsTrue(e.S.Buy("C01", 7000).IsApplied);
            AssertLedger(e, StartDebt - 5000, 13000, "after buy");
            var save = e.S.Save();
            Assert.IsTrue(save.IsApplied);
            Assert.AreEqual("run:r1:i0:save", save.TransactionId);
            Assert.IsTrue(e.S.Buy("C02", 3000).IsApplied, "SAVE does not close the shop");
            AssertLedger(e, StartDebt - 5000, 10000, "after second buy");
            Assert.IsTrue(e.S.ContinueToNext());
        }

        // ---------- debt zero ----------

        [Test]
        public void On_DebtReachesZero_FinalUnlockedSemanticsUnchanged()
        {
            var e = new Env(true, payout: 10000, debt: 6000);
            Assert.IsFalse(e.Eco.FinalUnlocked);
            Assert.IsTrue(e.S.Buy("C01", 1000).IsApplied);
            var r = e.S.Repay(9000); // REPAY ALL of 9000 carried: capped at the 6000 debt
            Assert.IsTrue(r.IsApplied);
            Assert.AreEqual(6000, r.DebtReduction);
            AssertLedger(e, 0, 3000, "debt to exactly 0, rest stays carried");
            Assert.IsTrue(e.Eco.FinalUnlocked, "debt 0 unlocks the finale (unchanged rule)");
            Assert.IsTrue(e.Reread().FinalUnlocked, "unlock persisted");
            Assert.IsFalse(e.S.CanRepay);
            string before = e.Ledger();
            var more = e.S.Repay(1000);
            Assert.IsTrue(more.IsRejected);
            Assert.AreEqual(RejectReason.NothingToRepay, more.Reason);
            Assert.AreEqual(before, e.Ledger());
            Assert.IsTrue(e.S.Buy("C02", 3000).IsApplied, "purchases still allowed at debt 0");
            AssertLedger(e, 0, 0, "final");
            Assert.IsTrue(e.Eco.FinalUnlocked, "never cleared");
        }

        // ---------- Unity driver rule: eligibility before every paid purchase ----------

        [Test]
        public void EligibilityCheck_RunsForEveryPurchase_WhenOn_OnlyBeforeChoice_WhenOff()
        {
            var off = new Env(false);
            Assert.IsTrue(RunStateMachine.BuyRequiresEligibilityCheck(off.S, "C01"));
            Assert.IsTrue(off.S.Buy("C01", 1000).IsApplied);
            Assert.IsFalse(RunStateMachine.BuyRequiresEligibilityCheck(off.S, "C02"), "legacy: the session refuses later buys anyway");

            var on = new Env(true);
            Assert.IsTrue(RunStateMachine.BuyRequiresEligibilityCheck(on.S, "C01"));
            Assert.IsTrue(on.S.Buy("C01", 1000).IsApplied);
            Assert.IsTrue(RunStateMachine.BuyRequiresEligibilityCheck(on.S, "C02"), "second purchase must be checked before paying");
            Assert.IsFalse(RunStateMachine.BuyRequiresEligibilityCheck(on.S, "C01"), "a repeat is a free Duplicate; no check needed");
            Assert.IsFalse(RunStateMachine.BuyRequiresEligibilityCheck(null, "C01"));
        }

        // ---------- receipt ----------

        [Test]
        public void Receipt_DistinguishesBaseFromBonus_Truthfully()
        {
            Assert.AreEqual("Payout +$15,000", LoopHudView.ReceiptPayoutLine(15000, 15000, 0, ContractOutcome.NotOffered, false),
                "no bonus: unchanged single line");
            string contract = LoopHudView.ReceiptPayoutLine(30000, 15000, 15000, ContractOutcome.Earned, false);
            StringAssert.StartsWith("Payout +$30,000", contract);
            StringAssert.Contains("Base $15,000", contract);
            StringAssert.Contains("Contract bonus +$15,000", contract);
            string race = LoopHudView.ReceiptPayoutLine(30000, 15000, 15000, ContractOutcome.Earned, true);
            StringAssert.Contains("race bonus +$15,000", race);
            StringAssert.DoesNotContain("Contract", race);
            string forfeited = LoopHudView.ReceiptPayoutLine(15000, 15000, 0, ContractOutcome.Forfeited, false);
            StringAssert.Contains("forfeited", forfeited);
            StringAssert.DoesNotContain("+$15,000 bonus", forfeited);
        }

        [Test]
        public void ShopVisitSummary_ReportsWhatHappenedThisVisit()
        {
            Assert.AreEqual("", LoopHudView.ShopVisitSummary(0, 0, 0, 0, false));
            Assert.AreEqual("2 cards ($9,000) · repaid $4,000 · healed", LoopHudView.ShopVisitSummary(2, 9000, 4000, 2, true));
            Assert.AreEqual("1 card ($3,000)", LoopHudView.ShopVisitSummary(1, 3000, 0, 0, false));
        }
    }
}
