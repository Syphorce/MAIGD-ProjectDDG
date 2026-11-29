using System.Collections.Generic;
using DeathDebt.Core.Economy;
using DeathDebt.Core.MinigameContracts;
using DeathDebt.Core.Objectives;
using DeathDebt.Core.Profile;
using DeathDebt.Core.Progression;
using DeathDebt.Core.Run;
using NUnit.Framework;

namespace DeathDebt.Experimental.Contestants.Tests
{
    /// <summary>TNC-NPC-004 Engineering L1 (EditMode, engine-free rules): individual objective ledger, the human's individual
    /// evaluator and the opt-in earnings multiplier. Category NPC004.</summary>
    [Category("NPC004")]
    public class Npc004CompetitionTests
    {
        const int H = ContestantObjectiveLedger.Human;

        // ---- ledger: individual state ----

        [Test] public void Ledger_ItemCreditsOnlyTheCollector()
        {
            var l = new ContestantObjectiveLedger();
            l.Begin(ObjectiveType.Collection, 5, 0);
            Assert.IsTrue(l.CreditItem(3, true));
            Assert.IsTrue(l.CreditItem(3, true));
            Assert.AreEqual(2, l.Items(3));
            Assert.AreEqual(0, l.Items(H), "an NPC pickup never moves the human");
            Assert.IsTrue(l.CreditItem(H, true));
            Assert.AreEqual(1, l.Items(H));
            Assert.AreEqual(2, l.Items(3), "a human pickup never moves an NPC");
            Assert.AreEqual(3, l.Transactions);
        }

        [Test] public void Ledger_FiveItemsQualifyExactlyThatContestant_Once()
        {
            var l = new ContestantObjectiveLedger();
            var fired = new List<int>();
            l.Qualified += fired.Add;
            l.Begin(ObjectiveType.Collection, 5, 0);
            for (int i = 0; i < 5; i++) l.CreditItem(7, true);
            Assert.IsTrue(l.IsQualified(7));
            Assert.IsFalse(l.IsQualified(H));
            Assert.IsFalse(l.CreditItem(7, true), "a qualified contestant cannot take more items");
            Assert.AreEqual(new[] { 7 }, fired.ToArray());
            Assert.AreEqual(1, l.QualifiedCount);
        }

        [Test] public void Ledger_AreaSecondsAreIndependent_AndCapped()
        {
            var l = new ContestantObjectiveLedger();
            l.Begin(ObjectiveType.AreaControl, 0, 20);
            l.AddSeconds(1, 6);
            l.AddSeconds(2, 6);
            l.AddSeconds(1, 6);
            Assert.AreEqual(12, l.Seconds(1), 1e-9);
            Assert.AreEqual(6, l.Seconds(2), 1e-9);
            Assert.AreEqual(0, l.Seconds(H), 1e-9);
            l.AddSeconds(1, 30);
            Assert.AreEqual(20, l.Seconds(1), 1e-9, "capped at the requirement");
            Assert.IsTrue(l.IsQualified(1));
            Assert.IsFalse(l.IsQualified(2));
        }

        [Test] public void Ledger_BeginResetsEveryone_AndWrongModeCreditsNothing()
        {
            var l = new ContestantObjectiveLedger();
            l.Begin(ObjectiveType.Collection, 5, 0);
            l.CreditItem(H, true);
            l.AddSeconds(H, 5);
            Assert.AreEqual(0, l.Seconds(H), 1e-9, "no seconds in a Collection minigame");
            l.Begin(ObjectiveType.AreaControl, 0, 20);
            Assert.AreEqual(0, l.Items(H));
            Assert.AreEqual(0, l.Transactions);
            Assert.IsFalse(l.CreditItem(H, true), "no items in an Area Control minigame");
        }

        // ---- the human's evaluator: never ends early ----

        static ObjectiveSpec Spec(ObjectiveType t, double limit) => new ObjectiveSpec { type = t, timeLimitSeconds = limit, requiredCount = 10, requiredSeconds = 20 };

        [Test] public void Evaluator_QualifiedHuman_StillRunsUntilTheLimit_ThenSucceeds()
        {
            var l = new ContestantObjectiveLedger();
            l.Begin(ObjectiveType.Collection, 5, 0);
            var e = new IndividualObjectiveEvaluator(Spec(ObjectiveType.Collection, 40), l, null, true);
            int limitEvents = 0;
            e.TimeLimitReached += _ => { limitEvents++; Assert.AreEqual(ObjectiveStatus.Running, e.Status, "raised before the status changes"); };
            e.Begin();
            for (int i = 0; i < 5; i++) e.ReportItemCollected("item" + i);
            Assert.IsTrue(e.HumanQualified);
            e.Tick(10, ObjectiveFrame.Empty);
            Assert.AreEqual(ObjectiveStatus.Running, e.Status, "qualification does not end the minigame");
            Assert.AreEqual(5, e.Progress.Collected);
            Assert.AreEqual(5, e.Progress.RequiredCount);
            e.Tick(31, ObjectiveFrame.Empty);
            Assert.AreEqual(ObjectiveStatus.Succeeded, e.Status);
            Assert.AreEqual(40, e.Elapsed, 1e-9);
            Assert.AreEqual(1, limitEvents);
        }

        [Test] public void Evaluator_NpcQualifying_DoesNotQualifyOrEndForTheHuman()
        {
            var l = new ContestantObjectiveLedger();
            l.Begin(ObjectiveType.Collection, 5, 0);
            var e = new IndividualObjectiveEvaluator(Spec(ObjectiveType.Collection, 40), l, null, true);
            e.Begin();
            for (int i = 0; i < 5; i++) l.CreditItem(4, true);
            e.Tick(39.9, ObjectiveFrame.Empty);
            Assert.AreEqual(ObjectiveStatus.Running, e.Status);
            Assert.AreEqual(0, e.Progress.Collected);
            e.Tick(1, ObjectiveFrame.Empty);
            Assert.AreEqual(ObjectiveStatus.Failed, e.Status);
            Assert.AreEqual(ObjectiveFailReason.TimeExpired, e.FailReason);
        }

        [Test] public void Evaluator_Area_CountsOnlyWhileTheHumanIsInTheActiveZone_NotPastTheLimit()
        {
            var l = new ContestantObjectiveLedger();
            l.Begin(ObjectiveType.AreaControl, 0, 20);
            bool inZone = false;
            var e = new IndividualObjectiveEvaluator(Spec(ObjectiveType.AreaControl, 45), l, () => inZone, true);
            e.Begin();
            e.Tick(5, ObjectiveFrame.In("anything")); // the shared frame is ignored: only the human's own presence counts
            Assert.AreEqual(0, e.Progress.ZoneSeconds, 1e-9);
            inZone = true;
            e.Tick(6, ObjectiveFrame.Empty);
            Assert.AreEqual(6, e.Progress.ZoneSeconds, 1e-9);
            e.Tick(30, ObjectiveFrame.Empty);           // 41 s
            Assert.AreEqual(20, e.Progress.ZoneSeconds, 1e-9);
            Assert.AreEqual(ObjectiveStatus.Running, e.Status);
            e.Tick(10, ObjectiveFrame.Empty);           // crosses 45: only 4 s of this tick existed
            Assert.AreEqual(ObjectiveStatus.Succeeded, e.Status);
            Assert.AreEqual(45, e.Elapsed, 1e-9);
        }

        [Test] public void Evaluator_HumanDeath_FailsAtOnce()
        {
            var l = new ContestantObjectiveLedger();
            l.Begin(ObjectiveType.Collection, 5, 0);
            var e = new IndividualObjectiveEvaluator(Spec(ObjectiveType.Collection, 40), l, null, true);
            e.Begin();
            e.ReportPlayerDied();
            Assert.AreEqual(ObjectiveStatus.Failed, e.Status);
            Assert.AreEqual(ObjectiveFailReason.PlayerDied, e.FailReason);
        }

        // ---- GD-08: earnings multiplier (applied once, to the base) ----

        static RunSession OnePath(long payout, decimal multiplier, out EconomyService eco)
        {
            var profile = new ProfileService(new MemoryProfileStore());
            profile.Load();
            var config = new EconomyConfig { DeductionRate = 0m };
            eco = new EconomyService(profile, UpgradeCatalog.CreateTemp(), ContractCatalog.CreateTemp(), config);
            var path = new List<MinigameTerms>
            {
                new MinigameTerms { Name = "MG1", Payout = payout, Penalty = PenaltyKind.Financial, FinancialPenalty = 10000 },
                new MinigameTerms { Name = "MG2", Payout = payout, Penalty = PenaltyKind.None },
            };
            var s = new RunSession(eco, config, new RunBalance(), path, "npc004-test") { EarningsMultiplier = multiplier };
            Assert.IsTrue(s.Start().IsApplied);
            return s;
        }

        [Test] public void Earnings_DefaultIsOne_ProductionUnchanged()
        {
            var s = OnePath(20000, 1m, out var eco);
            Assert.AreEqual(1m, new RunSession(eco, new EconomyConfig(), new RunBalance(), new List<MinigameTerms> { new MinigameTerms { Payout = 1 } }, "x").EarningsMultiplier);
            s.BeginLive();
            var r = s.ResolveObjective(true, 100, 100);
            Assert.AreEqual(20000, r.BasePayout);
            Assert.AreEqual(20000, r.Payout);
        }

        [Test] public void Earnings_TimesFive_OnTheBasePayout()
        {
            var s = OnePath(20000, 5m, out var eco);
            s.BeginLive();
            var r = s.ResolveObjective(true, 100, 100);
            Assert.AreEqual(100000, r.BasePayout);
            Assert.AreEqual(100000, r.Payout);
            Assert.AreEqual(100000, eco.CarriedCash);
        }

        [Test] public void Earnings_ContractMultiplier_AppliesToTheScaledBase_Once()
        {
            var s = OnePath(20000, 5m, out _);
            s.BeginLive();
            var r = s.ResolveObjective(true, 100, 100, ContractOutcome.Earned, 2m);
            Assert.AreEqual(100000, r.BasePayout, "x5 once");
            Assert.AreEqual(200000, r.Payout, "Contract x2 on the scaled base = x10, never x25 or x50");
            Assert.AreEqual(100000, r.ContractBonus);
        }

        [Test] public void Earnings_PenaltyAndCostsAreNeverMultiplied()
        {
            var s = OnePath(20000, 5m, out var eco);
            s.BeginLive();
            var r = s.ResolveObjective(false, 100, 100);
            Assert.AreEqual(10000, r.PenaltyAssessed, "the financial penalty keeps its authored value");
            Assert.AreEqual(0, r.Payout);
            Assert.AreEqual(0, s.ScaledEarning(0));
            Assert.AreEqual(-5, s.ScaledEarning(-5), "never applied to non-positive amounts");
        }

        [Test] public void Earnings_InvalidMultiplierFallsBackToOne()
        {
            var s = OnePath(100, 0m, out _);
            Assert.AreEqual(1m, s.EarningsMultiplier);
            s.EarningsMultiplier = -3m;
            Assert.AreEqual(1m, s.EarningsMultiplier);
        }
    }
}
