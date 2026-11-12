using DeathDebt.Core.MinigameContracts;
using DeathDebt.Core.Objectives;
using NUnit.Framework;

namespace DeathDebt.Tests
{
    /// <summary>
    /// CC-05 Game Clock reduction (HCD decision 2026-11-07): the overall clock is cut by 10% once, on a COPY; components with
    /// their own timers are not shortened; excluded and infeasible configurations are refused. Pure Core, no Unity.
    /// </summary>
    public class ContractTimeScalerTests
    {
        const double F = 0.9;

        static ObjectiveSpec Leaf(ObjectiveType t, double limit, double requiredSeconds = 0, int count = 1)
        {
            return new ObjectiveSpec { type = t, timeLimitSeconds = limit, requiredSeconds = requiredSeconds, requiredCount = count };
        }

        static ObjectiveSpec Combo(double limit, CombinationOrder order, params ObjectiveSpec[] kids)
        {
            var s = new ObjectiveSpec { type = ObjectiveType.Combination, timeLimitSeconds = limit, order = order };
            s.children.AddRange(kids);
            return s;
        }

        [Test]
        public void Collection_ClockScaledOnce_InputSpecNeverMutated()
        {
            var spec = Leaf(ObjectiveType.Collection, 40, count: 3);
            var p = ContractTimeScaler.Plan(spec, F);
            Assert.IsTrue(p.Eligible, p.Reason);
            Assert.AreEqual(36.0, p.Spec.timeLimitSeconds, 1e-9);
            Assert.AreEqual(40.0, p.OriginalClock);
            Assert.AreEqual(40.0, spec.timeLimitSeconds, "authored spec is never mutated");
            Assert.AreNotSame(spec, p.Spec);
            var again = ContractTimeScaler.Plan(spec, F);
            Assert.AreEqual(36.0, again.Spec.timeLimitSeconds, 1e-9, "planning again from the authored spec never compounds");
            Assert.AreEqual(3, p.Spec.requiredCount);
        }

        [Test]
        public void HcdExample_GameClock40_Survival20_BecomesClock36_SurvivalComponentUnchanged()
        {
            var survival = Leaf(ObjectiveType.Survival, 20);
            var collect = Leaf(ObjectiveType.Collection, 30, count: 2); // its own 30 s limit, below the shortened clock
            var spec = Combo(40, CombinationOrder.Simultaneous, survival, collect);
            var p = ContractTimeScaler.Plan(spec, F);
            Assert.IsTrue(p.Eligible, p.Reason);
            Assert.AreEqual(36.0, p.Spec.timeLimitSeconds, 1e-9, "overall Game Clock x0.9");
            Assert.AreEqual(20.0, p.Spec.children[0].timeLimitSeconds, "the 20 s Survival component is not shortened");
            Assert.AreEqual(30.0, p.Spec.children[1].timeLimitSeconds, "every component timer is unchanged (H-05)");
            Assert.AreEqual(40.0, spec.timeLimitSeconds);
            Assert.AreEqual(0, p.Spec.Validate().Count, "the scaled copy is a valid objective");
        }

        [Test]
        public void HcdExample_WithAComponentThatInheritedTheClock_IsDeclined_BecauseItCannotStayUnchanged()
        {
            // Level data turns "no limit of its own" into the parent's limit before the spec exists, so this 40 s component looks like an own 40 s limit.
            var spec = Combo(40, CombinationOrder.Simultaneous, Leaf(ObjectiveType.Survival, 20), Leaf(ObjectiveType.Collection, 40, count: 2));
            var p = ContractTimeScaler.Plan(spec, F);
            Assert.IsFalse(p.Eligible);
            StringAssert.Contains("component timer", p.Reason);
        }

        [Test]
        public void RealG4Combination_90s_Sequential_20_30_20_BecomesClock81_ComponentsUnchanged()
        {
            var spec = Combo(90, CombinationOrder.Sequential,
                Leaf(ObjectiveType.Survival, 20), Leaf(ObjectiveType.Collection, 30, count: 5), Leaf(ObjectiveType.AreaControl, 20, requiredSeconds: 7));
            var p = ContractTimeScaler.Plan(spec, F);
            Assert.IsTrue(p.Eligible, p.Reason);
            Assert.AreEqual(81.0, p.Spec.timeLimitSeconds, 1e-9);
            Assert.AreEqual(20.0, p.Spec.children[0].timeLimitSeconds);
            Assert.AreEqual(30.0, p.Spec.children[1].timeLimitSeconds);
            Assert.AreEqual(20.0, p.Spec.children[2].timeLimitSeconds);
        }

        [Test]
        public void AreaControl_Standalone_Scaled_ButRefusedWhenZoneTimeNoLongerFits()
        {
            var ok = ContractTimeScaler.Plan(Leaf(ObjectiveType.AreaControl, 45, requiredSeconds: 20), F);
            Assert.IsTrue(ok.Eligible, ok.Reason);
            Assert.AreEqual(40.5, ok.Spec.timeLimitSeconds, 1e-9);
            var no = ContractTimeScaler.Plan(Leaf(ObjectiveType.AreaControl, 22, requiredSeconds: 21), F); // 19.8 s < 21 s needed
            Assert.IsFalse(no.Eligible);
            StringAssert.Contains("zone", no.Reason);
            Assert.IsNull(no.Spec);
        }

        [Test]
        public void StandaloneSurvival_UntimedAndInvalid_AreExcluded()
        {
            var surv = ContractTimeScaler.Plan(Leaf(ObjectiveType.Survival, 20), F);
            Assert.IsFalse(surv.Eligible);
            StringAssert.Contains("Survival", surv.Reason);

            var untimed = ContractTimeScaler.Plan(Combo(0, CombinationOrder.Simultaneous, Leaf(ObjectiveType.Survival, 10), Leaf(ObjectiveType.Collection, 12, count: 1)), F);
            Assert.IsFalse(untimed.Eligible);
            StringAssert.Contains("no overall", untimed.Reason);

            var invalid = ContractTimeScaler.Plan(Leaf(ObjectiveType.Collection, -5, count: 1), F);
            Assert.IsFalse(invalid.Eligible);
            Assert.IsFalse(ContractTimeScaler.Plan(null, F).Eligible);
        }

        [Test]
        public void Combination_Infeasible_WhenShortenedClockCannotFitFixedTime()
        {
            // Sequential: Survival 20 + zone 20 = 40 fixed seconds, clock 40 -> 36.
            var seq = Combo(40, CombinationOrder.Sequential, Leaf(ObjectiveType.Survival, 20), Leaf(ObjectiveType.AreaControl, 25, requiredSeconds: 20));
            var p = ContractTimeScaler.Plan(seq, F);
            Assert.IsFalse(p.Eligible);
            StringAssert.Contains("cannot fit", p.Reason);

            // Same components running Simultaneously need only max(20, 20) = 20 s: eligible.
            var sim = Combo(40, CombinationOrder.Simultaneous, Leaf(ObjectiveType.Survival, 20), Leaf(ObjectiveType.AreaControl, 25, requiredSeconds: 20));
            Assert.IsTrue(ContractTimeScaler.Plan(sim, F).Eligible);

            // A Survival component that uses the whole Game Clock cannot share it Sequentially.
            var whole = Combo(40, CombinationOrder.Sequential, Leaf(ObjectiveType.Survival, 40), Leaf(ObjectiveType.Collection, 40, count: 1));
            Assert.IsFalse(ContractTimeScaler.Plan(whole, F).Eligible);
        }

        [Test]
        public void Combination_ComponentTimerAboveScaledClock_DeclinesInsteadOfClamping()
        {
            // 90 s -> 81 s. A component limit of 85 s (own limit, between 81 and 90) would have to be shortened: refuse.
            var above = Combo(90, CombinationOrder.Simultaneous, Leaf(ObjectiveType.Collection, 85, count: 1), Leaf(ObjectiveType.Survival, 20));
            var p = ContractTimeScaler.Plan(above, F);
            Assert.IsFalse(p.Eligible);
            StringAssert.Contains("component timer", p.Reason);
            Assert.IsNull(p.Spec);
            Assert.AreEqual(85.0, above.children[0].timeLimitSeconds, "authored data untouched");
            Assert.AreEqual(90.0, above.timeLimitSeconds, "authored clock untouched");
        }

        [Test]
        public void Combination_ComponentTimerEqualToAuthoredClock_DeclinesBecauseProvenanceIsAmbiguous()
        {
            var equal = Combo(90, CombinationOrder.Simultaneous, Leaf(ObjectiveType.Collection, 90, count: 1), Leaf(ObjectiveType.Survival, 20));
            var p = ContractTimeScaler.Plan(equal, F);
            Assert.IsFalse(p.Eligible);
            StringAssert.Contains("component timer", p.Reason);
        }

        [Test]
        public void Combination_ComponentTimerAtScaledClockExactly_IsUnchangedAndEligible()
        {
            // 100 s -> 90 s: a 90 s component fits exactly and is not touched.
            var edge = Combo(100, CombinationOrder.Simultaneous, Leaf(ObjectiveType.Collection, 90, count: 1), Leaf(ObjectiveType.Survival, 20));
            var p = ContractTimeScaler.Plan(edge, F);
            Assert.IsTrue(p.Eligible, p.Reason);
            Assert.AreEqual(90.0, p.Spec.timeLimitSeconds, 1e-9);
            Assert.AreEqual(90.0, p.Spec.children[0].timeLimitSeconds);
            Assert.AreEqual(20.0, p.Spec.children[1].timeLimitSeconds);
        }

        [TestCase(0.0)]
        [TestCase(-1.0)]
        [TestCase(1.5)]
        [TestCase(double.NaN)]
        [TestCase(double.PositiveInfinity)]
        public void InvalidFactor_IsRefused(double factor)
        {
            Assert.IsFalse(ContractTimeScaler.Plan(Leaf(ObjectiveType.Collection, 40, count: 1), factor).Eligible);
        }

        [Test]
        public void ScaledSpec_BuildsAnEvaluator_WhoseClockIsTheShortenedOne()
        {
            var spec = Leaf(ObjectiveType.Collection, 10, count: 1);
            var p = ContractTimeScaler.Plan(spec, F);
            var ev = ObjectiveFactory.Create(p.Spec);
            ev.Begin();
            Assert.AreEqual(9.0, ev.Progress.TimeRemaining, 1e-9);
            var original = ObjectiveFactory.Create(spec);
            original.Begin();
            Assert.AreEqual(10.0, original.Progress.TimeRemaining, 1e-9, "the authored spec still builds the full-length objective");
        }
    }
}
