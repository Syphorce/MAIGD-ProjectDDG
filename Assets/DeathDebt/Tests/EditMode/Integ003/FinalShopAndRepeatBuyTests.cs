using DeathDebt.Core.Economy;
using DeathDebt.Core.MinigameContracts;
using DeathDebt.Core.Profile;
using DeathDebt.Core.Progression;
using DeathDebt.Core.Run;
using NUnit.Framework;

namespace DeathDebt.Tests.Integ003
{
    /// <summary>
    /// TNC-FINAL-001 HCD D-F-05 / D-F-06 (L1, pure EditMode): an opt-in final shop after the last minigame (Continue banks the
    /// victory, once), and opt-in repeat buys of the same card in one visit (each purchase charged exactly once, cash is the only
    /// limit). Defaults off keep the existing rules (covered by IntermissionMultiPurchaseTests).
    /// </summary>
    public class FinalShopAndRepeatBuyTests
    {
        static RunSession NewSession(out EconomyService eco, bool finalShop, bool repeat, long payout = 30000, bool finale = false)
        {
            var profile = new ProfileService(new MemoryProfileStore()) { RetryDelay = null, SaveAttempts = 1 };
            profile.Load();
            profile.Save();
            var config = new EconomyConfig { DeductionRate = 0m };
            eco = new EconomyService(profile, UpgradeCatalog.CreateTemp(), ContractCatalog.CreateTemp(), config);
            var balance = new RunBalance { IntermissionMultiPurchase = true, HealPrice = 5000 };
            var path = new[]
            {
                new MinigameTerms { Name = "r1", Payout = payout, Penalty = PenaltyKind.None },
                new MinigameTerms { Name = "r2", Payout = payout, Penalty = PenaltyKind.None },
            };
            var s = new RunSession(eco, config, balance, path, "final-shop", 0, finale) { IntermissionBeforeVictory = finalShop, RepeatBuysPerVisit = repeat, OfferFinaleWithoutUnlock = finale };
            Assert.IsTrue(s.Start().IsApplied, "Start");
            return s;
        }

        static void PlayAndResolve(RunSession s)
        {
            Assert.IsTrue(s.BeginLive(), "BeginLive");
            Assert.IsNotNull(s.ResolveObjective(true, 100, 100), "Resolve");
            s.CompleteResolve(100);
        }

        [Test] public void FinalShop_AfterLastMinigame_ContinueBanksVictoryOnce()
        {
            var s = NewSession(out _, finalShop: true, repeat: false);
            PlayAndResolve(s);
            Assert.AreEqual(RunPhase.Intermission, s.Phase, "shop 1");
            Assert.IsTrue(s.ContinueToNext());
            PlayAndResolve(s);
            Assert.IsTrue(s.IsLastMinigame);
            Assert.AreEqual(RunPhase.Intermission, s.Phase, "final shop after the LAST minigame");
            Assert.AreNotEqual(RunOutcome.NormalPathVictory, s.Outcome, "no victory bank before the final shop's Continue");
            Assert.IsTrue(s.ContinueToNext(), "Continue from the final shop");
            Assert.IsTrue(s.FinalShopDone);
            Assert.AreEqual(RunOutcome.NormalPathVictory, s.Outcome, "Continue banks the victory");
            Assert.AreEqual(RunPhase.RunResult, s.Phase);
            Assert.IsFalse(s.ContinueToNext(), "a second Continue does nothing");
            Assert.IsNull(s.CompleteResolve(100), "no second victory commit");
        }

        [Test] public void ResolvePanel_HiddenForTheBankingResolveAfterTheFinalShop()
        {
            // A03 D-UI4-01: Race 3's own Resolve shows its result; the banking step after Shop 3 must not flash OBJECTIVE COMPLETE again.
            // QA-IT1 (RC6): the production path has a finale, and the bank sets Finale = Offered at once; that must not count as a result.
            foreach (bool finale in new[] { true, false }) BankingResolveHidden(finale);
        }

        static void BankingResolveHidden(bool finale)
        {
            var s = NewSession(out _, finalShop: true, repeat: false, finale: finale);
            PlayAndResolve(s);
            Assert.IsTrue(s.ContinueToNext());
            Assert.IsTrue(s.BeginLive());
            Assert.IsNotNull(s.ResolveObjective(true, 100, 100));
            Assert.IsTrue(LoopHudView.ResolvePanelShown(RunState.Resolve, s), "the last race's own result is shown");
            s.CompleteResolve(100);
            Assert.IsTrue(s.ContinueToNext(), "Continue from the final shop");
            Assert.IsTrue(s.FinalShopDone);
            Assert.AreEqual(finale ? FinaleStage.Offered : FinaleStage.None, s.Finale, "precondition: the bank offers the finale when the run has one");
            Assert.IsFalse(LoopHudView.ResolvePanelShown(RunState.Resolve, s), $"no result panel during the victory bank (finale {finale})");
            Assert.IsFalse(LoopHudView.ResolvePanelShown(RunState.Intermission, s));
            Assert.IsTrue(LoopHudView.ResolvePanelShown(RunState.Resolve, null), "no session: legacy behaviour");
            var legacy = NewSession(out _, finalShop: false, repeat: false);
            PlayAndResolve(legacy);
            Assert.IsTrue(LoopHudView.ResolvePanelShown(RunState.Resolve, legacy), "without the final shop nothing changes");
        }

        [Test] public void FinalShop_Off_LastMinigameBanksImmediately()
        {
            var s = NewSession(out _, finalShop: false, repeat: false);
            PlayAndResolve(s);
            Assert.IsTrue(s.ContinueToNext());
            PlayAndResolve(s);
            Assert.AreEqual(RunOutcome.NormalPathVictory, s.Outcome, "production: no shop after the last minigame");
        }

        [Test] public void FinalShop_PurchasesSpendCarriedCashBeforeTheBank()
        {
            var s = NewSession(out var eco, finalShop: true, repeat: true);
            PlayAndResolve(s);
            Assert.IsTrue(s.ContinueToNext());
            PlayAndResolve(s);
            long before = eco.CarriedCash;
            Assert.IsTrue(s.Buy("C11", 5000).IsApplied);
            Assert.AreEqual(before - 5000, eco.CarriedCash);
            Assert.IsTrue(s.ContinueToNext());
            Assert.AreEqual(RunOutcome.NormalPathVictory, s.Outcome);
        }

        [Test] public void RepeatBuys_SameCardTwiceInOneVisit_EachChargedOnce()
        {
            var s = NewSession(out var eco, finalShop: false, repeat: true);
            PlayAndResolve(s);
            long cash = eco.CarriedCash;
            var a = s.Buy("C09", 6000);
            var b = s.Buy("C09", 6000);
            Assert.IsTrue(a.IsApplied && b.IsApplied, "both buys applied");
            Assert.AreNotEqual(a.TransactionId, b.TransactionId, "distinct ids");
            Assert.AreEqual(cash - 12000, eco.CarriedCash);
            Assert.AreEqual(2, s.BuysThisIntermission("C09"));
            Assert.IsTrue(s.CanBuy("C09", 6000), "still buyable while affordable");
        }

        [Test] public void RepeatBuys_CashIsTheOnlyLimit()
        {
            var s = NewSession(out var eco, finalShop: false, repeat: true, payout: 10000);
            PlayAndResolve(s);
            int n = 0;
            while (s.CanBuy("C10", 3000)) { Assert.IsTrue(s.Buy("C10", 3000).IsApplied); n++; Assert.Less(n, 100); }
            Assert.AreEqual(eco.CarriedCash / 3000, 0, "stops only when unaffordable");
            Assert.IsFalse(s.Buy("C10", 3000).IsApplied, "an unaffordable buy is rejected");
            Assert.GreaterOrEqual(eco.CarriedCash, 0);
        }

        [Test] public void RepeatBuys_EveryRepeatIsEligibilityChecked_NeverChargedBlind()
        {
            var s = NewSession(out _, finalShop: false, repeat: true);
            PlayAndResolve(s);
            Assert.IsTrue(RunStateMachine.BuyRequiresEligibilityCheck(s, "C02"));
            Assert.IsTrue(s.Buy("C02", 9000).IsApplied);
            Assert.IsTrue(RunStateMachine.BuyRequiresEligibilityCheck(s, "C02"),
                "A02: with repeat buys a repeat is a real charge, so it is checked (e.g. Guard full) before paying");
        }

        [Test] public void RepeatBuys_TotalCountsEveryPurchase()
        {
            var s = NewSession(out _, finalShop: false, repeat: true, payout: 60000);
            PlayAndResolve(s);
            Assert.IsTrue(s.Buy("C09", 6000).IsApplied);
            Assert.IsTrue(s.Buy("C09", 6000).IsApplied);
            Assert.IsTrue(s.Buy("C11", 5000).IsApplied);
            Assert.AreEqual(3, s.BuysThisIntermissionTotal, "repeats count in the visit summary");
            Assert.AreEqual(2, s.CardsBoughtThisIntermission, "distinct cards (legacy count) unchanged");
            Assert.IsTrue(s.ContinueToNext());
            Assert.AreEqual(0, s.BuysThisIntermissionTotal, "a new visit starts at zero");
        }

        [Test] public void UnlimitedShopHint_NamesContinueAndRepeatBuys_NoOneChoiceText()
        {
            foreach (bool three in new[] { true, false })
                foreach (bool cleared in new[] { true, false })
                {
                    string h = LoopHudView.UnlimitedShopHint(three, cleared);
                    StringAssert.DoesNotContain("Choose ONE", h);
                    StringAssert.Contains("[C]", h);
                    StringAssert.Contains("same card again", h);
                    StringAssert.Contains("highlighted card", h, "Enter buys the focused card; it must say so");
                    StringAssert.Contains(three ? "[6] Save" : "[5] Save", h);
                    Assert.AreEqual(h, LoopHudView.UnlimitedShopHint(three, cleared), "pure and stable");
                    Assert.AreEqual(cleared, h.Contains("Debt is cleared"));
                }
        }

        [Test] public void RepeatBuys_Off_SameCardIsDuplicate()
        {
            var s = NewSession(out var eco, finalShop: false, repeat: false);
            PlayAndResolve(s);
            long cash = eco.CarriedCash;
            Assert.IsTrue(s.Buy("C09", 6000).IsApplied);
            Assert.IsTrue(s.Buy("C09", 6000).IsDuplicate, "production multi-purchase: one of each card per visit");
            Assert.AreEqual(cash - 6000, eco.CarriedCash);
        }
    }
}
