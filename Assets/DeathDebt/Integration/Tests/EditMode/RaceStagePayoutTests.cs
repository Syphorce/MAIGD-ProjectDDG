using DeathDebt.Core.Economy;
using DeathDebt.Core.MinigameContracts;
using DeathDebt.Core.Objectives;
using DeathDebt.Core.Profile;
using DeathDebt.Core.Progression;
using DeathDebt.Core.Run;
using NUnit.Framework;

namespace DeathDebt.Integration.Tests
{
    /// <summary>
    /// TNC-INTEG-003 E1: race bonus vs Contract exclusivity and exactly-once payout (order §3.2 "Rewards": exactly-once post,
    /// Contract multiplier and sphere bonus not accidentally stacked; ADR fact 6: never base + bonusCash = 3x).
    /// The decision rule is <see cref="ExternalObjectiveEvaluator.DecidePayout"/>; the money path is the real Core
    /// <see cref="RunSession.ResolveObjective(bool,int,int,ContractOutcome,decimal)"/> over an in-memory profile.
    /// </summary>
    public class RaceStagePayoutTests
    {
        const RaceBonusContractPolicy Exclusive = RaceBonusContractPolicy.Exclusive;
        const RaceBonusContractPolicy Unapproved = (RaceBonusContractPolicy)99; // stands in for any value the HCD has not approved

        // ---------- HCD ruling R2: configurable policy, default Exclusive ----------

        [Test]
        public void R2_Policy_DefaultIsExclusive()
        {
            Assert.AreEqual(Exclusive, default(RaceBonusContractPolicy), "unset serialized data must mean Exclusive");
            Assert.AreEqual(Exclusive, RaceBonusContractPolicies.Default);
            var ev = new ExternalObjectiveEvaluator(new ObjectiveSpec(), "course.race");
            Assert.AreEqual(Exclusive, ev.ContractPolicy, "a fresh external evaluator carries the default policy");
        }

        [Test]
        public void R2_Policy_OnlyHcdApprovedValuesExist()
        {
            CollectionAssert.AreEqual(new[] { Exclusive }, System.Enum.GetValues(typeof(RaceBonusContractPolicy)),
                "a stacking ('Both') value may be added only with an HCD-approved formula (R2); change this test only for that HCD decision");
            Assert.IsTrue(RaceBonusContractPolicies.IsApproved(Exclusive));
            Assert.IsFalse(RaceBonusContractPolicies.IsApproved(Unapproved));
        }

        [Test]
        public void R2_Policy_IsAnInputOfTheDecisionHelper()
        {
            var m = typeof(ExternalObjectiveEvaluator).GetMethod(nameof(ExternalObjectiveEvaluator.DecidePayout));
            Assert.IsNotNull(m);
            var ps = m.GetParameters();
            Assert.AreEqual(typeof(RaceBonusContractPolicy), ps[0].ParameterType, "R2: the policy is passed in, not hard-coded");
            var t = ExternalObjectiveEvaluator.DecidePayout(Exclusive, true, ContractOutcome.Earned, 2m, true, 2m);
            Assert.AreEqual(Exclusive, t.PolicyApplied);
            Assert.IsFalse(t.PolicyFellBack);
        }

        [Test]
        public void R2_UnapprovedPolicy_FallsBackToExclusive_AndIsFlagged()
        {
            var withContract = ExternalObjectiveEvaluator.DecidePayout(Unapproved, true, ContractOutcome.Earned, 3m, true, 2m);
            Assert.IsTrue(withContract.PolicyFellBack, "the caller must be told so it can warn");
            Assert.AreEqual(Exclusive, withContract.PolicyApplied);
            Assert.IsFalse(withContract.RaceBonusApplied, "fallback is Exclusive: never stacked");
            Assert.AreEqual(ContractOutcome.Earned, withContract.Outcome);
            Assert.AreEqual(3m, withContract.Multiplier, "the Contract's own terms, not 3m x 2m");

            var noContract = ExternalObjectiveEvaluator.DecidePayout(Unapproved, true, ContractOutcome.NotOffered, 1m, true, 2m);
            Assert.IsTrue(noContract.PolicyFellBack);
            Assert.IsTrue(noContract.RaceBonusApplied, "Exclusive still pays the race bonus when no Contract is confirmed");
            Assert.AreEqual(2m, noContract.Multiplier);
        }

        [Test]
        public void R2_EvaluatorPolicy_IsFixedOnceTheStageBegins_AndSurvivesReset()
        {
            var ev = new ExternalObjectiveEvaluator(new ObjectiveSpec(), "course.race");
            ev.SetContractPolicy(Unapproved);
            Assert.AreEqual(Unapproved, ev.ContractPolicy, "set before Begin: kept raw; DecidePayout falls back and flags it");
            ev.Begin();
            ev.SetContractPolicy(Exclusive);
            Assert.AreEqual(Unapproved, ev.ContractPolicy, "the rule can't change mid-race");
            ev.Reset();
            Assert.AreEqual(Unapproved, ev.ContractPolicy, "configuration, not stage state");
        }

        [Test]
        public void R2_PolicyFallback_ThroughRunSession_PaysContractOnce()
        {
            var s = NewLiveSession(out var eco);
            var t = ExternalObjectiveEvaluator.DecidePayout(Unapproved, true, ContractOutcome.Earned, 2m, true, 2m);
            var r = s.ResolveObjective(true, 100, 100, t.Outcome, t.Multiplier);
            Assert.AreEqual(200, r.Payout, "an unapproved policy never stacks: 2x once, not 4x");
            Assert.AreEqual(200, eco.CarriedCash);
        }

        // ---------- pure decision (Exclusive) ----------

        [Test]
        public void NoContract_BonusEarned_Success_PaysEarnedTimesRulesetMultiplier()
        {
            var t = ExternalObjectiveEvaluator.DecidePayout(Exclusive, true,ContractOutcome.NotOffered, 1m, true, 2m);
            Assert.AreEqual(ContractOutcome.Earned, t.Outcome);
            Assert.AreEqual(2m, t.Multiplier);
            Assert.IsTrue(t.RaceBonusApplied);
        }

        [Test]
        public void DeclinedContract_BonusEarned_StillPaysRaceBonus()
        {
            var t = ExternalObjectiveEvaluator.DecidePayout(Exclusive, true,ContractOutcome.Declined, 2m, true, 2m);
            Assert.IsTrue(t.RaceBonusApplied, "a declined offer is not an active Contract");
            Assert.AreEqual(ContractOutcome.Earned, t.Outcome);
        }

        [TestCase(ContractOutcome.Earned)]
        [TestCase(ContractOutcome.Forfeited)]
        [TestCase(ContractOutcome.Pending)]
        public void ConfirmedContract_KeepsItsOwnTerms_RaceBonusNeverAdded(ContractOutcome contract)
        {
            var t = ExternalObjectiveEvaluator.DecidePayout(Exclusive, true,contract, 3m, true, 2m);
            Assert.IsFalse(t.RaceBonusApplied, "Contract and race bonus never both apply");
            Assert.AreEqual(contract, t.Outcome);
            Assert.AreEqual(3m, t.Multiplier, "the Contract's own multiplier is passed through unchanged");
        }

        [Test]
        public void Failure_NeverGetsTheBonus()
        {
            var t = ExternalObjectiveEvaluator.DecidePayout(Exclusive, false,ContractOutcome.NotOffered, 1m, true, 2m);
            Assert.IsFalse(t.RaceBonusApplied);
            Assert.AreNotEqual(ContractOutcome.Earned, t.Outcome);
        }

        [Test]
        public void NoBonus_PassesTheNonContractTermsThrough()
        {
            var t = ExternalObjectiveEvaluator.DecidePayout(Exclusive, true,ContractOutcome.NotOffered, 1m, false, 2m);
            Assert.IsFalse(t.RaceBonusApplied);
            Assert.AreEqual(ContractOutcome.NotOffered, t.Outcome);
            Assert.AreEqual(1m, t.Multiplier);
        }

        // ---------- through the real RunSession money path ----------

        const long Payout = 100; // TEMP figure for the test only

        static RunSession NewLiveSession(out EconomyService eco)
        {
            var profile = new ProfileService(new MemoryProfileStore());
            profile.Load();
            var config = new EconomyConfig { DeductionRate = 0m }; // carried cash == payout exactly
            eco = new EconomyService(profile, UpgradeCatalog.CreateTemp(), ContractCatalog.CreateTemp(), config);
            var path = new[]
            {
                new MinigameTerms { Name = "race", Payout = Payout, Penalty = PenaltyKind.None },
                new MinigameTerms { Name = "next", Payout = Payout, Penalty = PenaltyKind.None },
            };
            var s = new RunSession(eco, config, new RunBalance(), path, "race-test");
            Assert.IsTrue(s.Start().IsApplied, "Start");
            Assert.IsTrue(s.BeginLive(), "BeginLive");
            return s;
        }

        static ObjectiveResolution Resolve(RunSession s, bool success, ContractOutcome contract, decimal contractMult, bool bonus, decimal bonusMult)
        {
            var t = ExternalObjectiveEvaluator.DecidePayout(Exclusive, success,contract, contractMult, bonus, bonusMult);
            return s.ResolveObjective(success, 100, 100, t.Outcome, t.Multiplier);
        }

        [Test]
        public void RaceWithSphere_PaysFloorBaseTimesTwo_NotThreeTimes()
        {
            var s = NewLiveSession(out var eco);
            var r = Resolve(s, true, ContractOutcome.NotOffered, 1m, true, 2m);
            Assert.AreEqual(200, r.Payout, "floor(100 x 2) total; never 100 + bonusCash(200)");
            Assert.AreEqual(100, r.ContractBonus);
            Assert.AreEqual(200, eco.CarriedCash);
        }

        [Test]
        public void RaceWithoutSphere_PaysBase()
        {
            var s = NewLiveSession(out var eco);
            var r = Resolve(s, true, ContractOutcome.NotOffered, 1m, false, 2m);
            Assert.AreEqual(100, r.Payout);
            Assert.AreEqual(100, eco.CarriedCash);
        }

        [Test]
        public void RaceWithSphereAndEarnedContract_PaysTheContractOnly()
        {
            var s = NewLiveSession(out var eco);
            var r = Resolve(s, true, ContractOutcome.Earned, 2m, true, 2m);
            Assert.AreEqual(200, r.Payout, "2x once, not 4x");
            Assert.AreEqual(200, eco.CarriedCash);
        }

        [Test]
        public void TimedOutRace_PaysNothing_EvenWithSphere()
        {
            var s = NewLiveSession(out var eco);
            var r = Resolve(s, false, ContractOutcome.NotOffered, 1m, true, 2m);
            Assert.AreEqual(0, r.Payout);
            Assert.AreEqual(0, eco.CarriedCash);
        }

        [Test]
        public void SecondResolve_IsRefused_NoDoubleBanking()
        {
            var s = NewLiveSession(out var eco);
            Assert.IsNotNull(Resolve(s, true, ContractOutcome.NotOffered, 1m, true, 2m));
            Assert.IsNull(Resolve(s, true, ContractOutcome.NotOffered, 1m, true, 2m), "one resolution per stage");
            Assert.AreEqual(200, eco.CarriedCash);
        }
    }
}
