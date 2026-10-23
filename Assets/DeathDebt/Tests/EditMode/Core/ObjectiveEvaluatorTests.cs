using System;
using System.Collections.Generic;
using DeathDebt.Core.Objectives;
using NUnit.Framework;

namespace DeathDebt.Tests.Core
{
    public class ObjectiveEvaluatorTests
    {
        private static readonly ObjectiveFrame In = ObjectiveFrame.In("z1");
        private static readonly ObjectiveFrame Out = ObjectiveFrame.Empty;

        // ---------- builders ----------
        private static ObjectiveSpec Survival(double limit)
        {
            return new ObjectiveSpec { type = ObjectiveType.Survival, timeLimitSeconds = limit };
        }

        private static ObjectiveSpec Collection(double limit, int count, params string[] ids)
        {
            return new ObjectiveSpec
            {
                type = ObjectiveType.Collection,
                timeLimitSeconds = limit,
                requiredCount = count,
                itemIds = new List<string>(ids),
            };
        }

        private static ObjectiveSpec Area(double limit, double required, AreaControlMode mode = AreaControlMode.Cumulative)
        {
            return new ObjectiveSpec
            {
                type = ObjectiveType.AreaControl,
                timeLimitSeconds = limit,
                requiredSeconds = required,
                areaMode = mode,
            };
        }

        private static ObjectiveSpec Combo(double limit, CombinationOrder order, params ObjectiveSpec[] kids)
        {
            return new ObjectiveSpec
            {
                type = ObjectiveType.Combination,
                timeLimitSeconds = limit,
                order = order,
                children = new List<ObjectiveSpec>(kids),
            };
        }

        private static IObjectiveEvaluator Start(ObjectiveSpec spec)
        {
            IObjectiveEvaluator e = ObjectiveFactory.Create(spec);
            e.Begin();
            return e;
        }

        private static void Run(IObjectiveEvaluator e, double total, double step, ObjectiveFrame frame)
        {
            double done = 0;
            while (done < total - 1e-9 && e.Status == ObjectiveStatus.Running)
            {
                e.Tick(step, frame);
                done += step;
            }
        }

        // ---------- Survival ----------
        [Test]
        public void Survival_SucceedsExactlyAtDeadline()
        {
            var e = Start(Survival(10));
            Assert.AreEqual(ObjectiveStatus.Running, e.Status);
            e.Tick(9.99, Out);
            Assert.AreEqual(ObjectiveStatus.Running, e.Status);
            e.Tick(0.01, Out);
            Assert.AreEqual(ObjectiveStatus.Succeeded, e.Status);
            Assert.AreEqual(ObjectiveFailReason.None, e.FailReason);
            Assert.AreEqual(10.0, e.Elapsed, 1e-9);
        }

        [Test]
        public void Survival_DeathFails()
        {
            var e = Start(Survival(10));
            e.Tick(3, Out);
            e.ReportPlayerDied();
            Assert.AreEqual(ObjectiveStatus.Failed, e.Status);
            Assert.AreEqual(ObjectiveFailReason.PlayerDied, e.FailReason);
        }

        [Test]
        public void Survival_DeathBeforeDeadlineTick_Fails()
        {
            var e = Start(Survival(10));
            e.Tick(9.5, Out);
            e.ReportPlayerDied();
            e.Tick(0.5, Out);
            Assert.AreEqual(ObjectiveStatus.Failed, e.Status);
            Assert.AreEqual(ObjectiveFailReason.PlayerDied, e.FailReason);
        }

        [Test]
        public void Survival_DeadlineTickBeforeDeath_SucceedsAndStaysSucceeded()
        {
            var e = Start(Survival(10));
            e.Tick(9.5, Out);
            e.Tick(0.5, Out);
            e.ReportPlayerDied();
            Assert.AreEqual(ObjectiveStatus.Succeeded, e.Status);
            Assert.AreEqual(ObjectiveFailReason.None, e.FailReason);
        }

        [Test]
        public void Survival_ResetThenReplayIsIdentical()
        {
            var e = Start(Survival(10));
            e.Tick(4, Out);
            e.Tick(6, Out);
            ObjectiveStatus s1 = e.Status;
            double el1 = e.Elapsed;
            e.Reset();
            Assert.AreEqual(ObjectiveStatus.NotStarted, e.Status);
            Assert.AreEqual(0.0, e.Elapsed);
            Assert.AreEqual(0.0, e.Progress01);
            e.Begin();
            e.Tick(4, Out);
            e.Tick(6, Out);
            Assert.AreEqual(s1, e.Status);
            Assert.AreEqual(el1, e.Elapsed);
        }

        [Test]
        public void Survival_ProgressReporting()
        {
            var e = Start(Survival(10));
            e.Tick(2.5, Out);
            Assert.AreEqual(0.25, e.Progress01, 1e-9);
            ObjectiveProgress p = e.Progress;
            Assert.IsTrue(p.HasTimeLimit);
            Assert.AreEqual(7.5, p.TimeRemaining, 1e-9);
            Assert.AreEqual(ObjectiveType.Survival, p.Type);
            e.Tick(7.5, Out);
            Assert.AreEqual(1.0, e.Progress01, 1e-9);
            Assert.AreEqual(0.0, e.Progress.TimeRemaining, 1e-9);
        }

        [Test]
        public void Survival_TickSizeIndependent()
        {
            var a = Start(Survival(10));
            a.Tick(10, Out);
            var b = Start(Survival(10));
            Run(b, 10, 0.25, Out);
            var c = Start(Survival(10));
            // 0.01 accumulates float error, so allow one extra tick to pass the deadline.
            for (int i = 0; i < 1001; i++) c.Tick(0.01, Out);
            Assert.AreEqual(ObjectiveStatus.Succeeded, a.Status);
            Assert.AreEqual(ObjectiveStatus.Succeeded, b.Status);
            Assert.AreEqual(ObjectiveStatus.Succeeded, c.Status);
            Assert.AreEqual(a.Elapsed, c.Elapsed, 1e-9);
        }

        [Test]
        public void NothingChangesAfterResolution()
        {
            var e = Start(Survival(5));
            e.ReportPlayerDied();
            e.Tick(100, Out);
            e.Begin();
            Assert.AreEqual(ObjectiveStatus.Failed, e.Status);
            Assert.AreEqual(0.0, e.Elapsed);
        }

        [Test]
        public void NotStarted_IgnoresInputs()
        {
            var e = ObjectiveFactory.Create(Collection(10, 1));
            e.Tick(5, Out);
            e.ReportItemCollected("a");
            e.ReportPlayerDied();
            Assert.AreEqual(ObjectiveStatus.NotStarted, e.Status);
            Assert.AreEqual(0.0, e.Elapsed);
        }

        // ---------- Collection ----------
        [Test]
        public void Collection_Succeeds()
        {
            var e = Start(Collection(10, 3, "a", "b", "c"));
            e.Tick(2, Out);
            e.ReportItemCollected("a");
            e.ReportItemCollected("b");
            Assert.AreEqual(ObjectiveStatus.Running, e.Status);
            e.ReportItemCollected("c");
            Assert.AreEqual(ObjectiveStatus.Succeeded, e.Status);
        }

        [Test]
        public void Collection_FailsOnTimeLimit()
        {
            var e = Start(Collection(10, 3, "a", "b", "c"));
            e.ReportItemCollected("a");
            e.Tick(10, Out);
            Assert.AreEqual(ObjectiveStatus.Failed, e.Status);
            Assert.AreEqual(ObjectiveFailReason.TimeExpired, e.FailReason);
        }

        [Test]
        public void Collection_DeathFails()
        {
            var e = Start(Collection(10, 2));
            e.ReportPlayerDied();
            Assert.AreEqual(ObjectiveStatus.Failed, e.Status);
            Assert.AreEqual(ObjectiveFailReason.PlayerDied, e.FailReason);
        }

        [Test]
        public void Collection_TimerBoundary()
        {
            var early = Start(Collection(10, 1, "a"));
            early.Tick(9.99, Out);
            early.ReportItemCollected("a");
            Assert.AreEqual(ObjectiveStatus.Succeeded, early.Status);

            var atDeadline = Start(Collection(10, 1, "a"));
            atDeadline.Tick(10, Out);
            atDeadline.ReportItemCollected("a");
            Assert.AreEqual(ObjectiveStatus.Failed, atDeadline.Status);
            Assert.AreEqual(0, atDeadline.Progress.Collected);

            var after = Start(Collection(10, 1, "a"));
            after.Tick(12, Out);
            after.ReportItemCollected("a");
            Assert.AreEqual(ObjectiveStatus.Failed, after.Status);
        }

        [Test]
        public void Collection_DuplicateIdsDoNotDoubleCount()
        {
            var e = Start(Collection(10, 2, "a", "b"));
            e.ReportItemCollected("a");
            e.ReportItemCollected("a");
            e.ReportItemCollected("a");
            Assert.AreEqual(1, e.Progress.Collected);
            Assert.AreEqual(ObjectiveStatus.Running, e.Status);
            e.ReportItemCollected("b");
            Assert.AreEqual(ObjectiveStatus.Succeeded, e.Status);
        }

        [Test]
        public void Collection_IgnoresIdsOutsideSet()
        {
            var e = Start(Collection(10, 1, "a", "b"));
            e.ReportItemCollected("zzz");
            e.ReportItemCollected(null);
            Assert.AreEqual(0, e.Progress.Collected);
            Assert.AreEqual(ObjectiveStatus.Running, e.Status);
        }

        [Test]
        public void Collection_EmptyItemSetCountsAnyDistinctId()
        {
            var e = Start(Collection(10, 2));
            e.ReportItemCollected("x");
            e.ReportItemCollected("x");
            Assert.AreEqual(ObjectiveStatus.Running, e.Status);
            e.ReportItemCollected("y");
            Assert.AreEqual(ObjectiveStatus.Succeeded, e.Status);
        }

        [Test]
        public void Collection_ResetThenReplayIsIdentical()
        {
            var e = Start(Collection(10, 2, "a", "b"));
            e.ReportItemCollected("a");
            e.Tick(3, Out);
            e.ReportItemCollected("b");
            Assert.AreEqual(ObjectiveStatus.Succeeded, e.Status);
            double el = e.Elapsed;
            e.Reset();
            Assert.AreEqual(ObjectiveStatus.NotStarted, e.Status);
            Assert.AreEqual(0, e.Progress.Collected);
            Assert.AreEqual(0.0, e.Progress01);
            e.Begin();
            e.ReportItemCollected("a");
            e.Tick(3, Out);
            e.ReportItemCollected("b");
            Assert.AreEqual(ObjectiveStatus.Succeeded, e.Status);
            Assert.AreEqual(el, e.Elapsed);
        }

        [Test]
        public void Collection_ProgressReporting()
        {
            var e = Start(Collection(10, 4, "a", "b", "c", "d"));
            e.ReportItemCollected("a");
            e.Tick(4, Out);
            ObjectiveProgress p = e.Progress;
            Assert.AreEqual(1, p.Collected);
            Assert.AreEqual(4, p.RequiredCount);
            Assert.AreEqual(0.25, p.Progress01, 1e-9);
            Assert.AreEqual(6.0, p.TimeRemaining, 1e-9);
        }

        [Test]
        public void Collection_TickSizeIndependentFailure()
        {
            var a = Start(Collection(10, 2));
            a.Tick(10, Out);
            var b = Start(Collection(10, 2));
            Run(b, 10, 0.25, Out);
            var c = Start(Collection(10, 2));
            for (int i = 0; i < 1001; i++) c.Tick(0.01, Out);
            Assert.AreEqual(ObjectiveStatus.Failed, a.Status);
            Assert.AreEqual(ObjectiveStatus.Failed, b.Status);
            Assert.AreEqual(ObjectiveStatus.Failed, c.Status);
            Assert.AreEqual(ObjectiveFailReason.TimeExpired, c.FailReason);
        }

        // ---------- Area Control ----------
        [Test]
        public void Area_Succeeds_AtExactCrossingMoment()
        {
            var e = Start(Area(10, 4));
            e.Tick(5, In);
            Assert.AreEqual(ObjectiveStatus.Succeeded, e.Status);
            Assert.AreEqual(4.0, e.Elapsed, 1e-9);
        }

        [Test]
        public void Area_FailsWhenRequiredTimeNotReached()
        {
            var e = Start(Area(10, 4));
            e.Tick(3, In);
            e.Tick(7, Out);
            Assert.AreEqual(ObjectiveStatus.Failed, e.Status);
            Assert.AreEqual(ObjectiveFailReason.TimeExpired, e.FailReason);
            Assert.AreEqual(3.0, e.Progress.ZoneSeconds, 1e-9);
        }

        [Test]
        public void Area_DeathFails()
        {
            var e = Start(Area(10, 4));
            e.Tick(1, In);
            e.ReportPlayerDied();
            Assert.AreEqual(ObjectiveFailReason.PlayerDied, e.FailReason);
        }

        [Test]
        public void Area_TimerBoundary()
        {
            // Crossing exactly at the limit counts.
            var atLimit = Start(Area(10, 10));
            atLimit.Tick(10, In);
            Assert.AreEqual(ObjectiveStatus.Succeeded, atLimit.Status);

            // One second short of the limit: crossing would be after it, so it fails.
            var late = Start(Area(10, 10));
            late.Tick(1, Out);
            late.Tick(9, In);
            Assert.AreEqual(ObjectiveStatus.Failed, late.Status);
            Assert.AreEqual(9.0, late.Progress.ZoneSeconds, 1e-9);

            // Crossing just before the limit counts.
            var before = Start(Area(10, 9.99));
            before.Tick(0.01, Out);
            before.Tick(9.99, In);
            Assert.AreEqual(ObjectiveStatus.Succeeded, before.Status);
        }

        [Test]
        public void Area_CrossingInsideLastTick()
        {
            var e = Start(Area(10, 10));
            e.Tick(9.5, In);
            Assert.AreEqual(ObjectiveStatus.Running, e.Status);
            e.Tick(1.0, In); // crossing at 10.0, tick would end at 10.5
            Assert.AreEqual(ObjectiveStatus.Succeeded, e.Status);
            Assert.AreEqual(10.0, e.Elapsed, 1e-9);

            var f = Start(Area(10, 6));
            f.Tick(3, Out);
            f.Tick(1.5, In);
            f.Tick(100, In); // crossing at 3 + 6 = 9... meter 1.5 then +4.5 at 4.5 -> t=9.0
            Assert.AreEqual(ObjectiveStatus.Succeeded, f.Status);
            Assert.AreEqual(9.0, f.Elapsed, 1e-9);
        }

        [Test]
        public void Area_CumulativeAcrossLeaveAndReenter()
        {
            var e = Start(Area(20, 6));
            e.Tick(2, In);
            e.Tick(5, Out);
            Assert.AreEqual(2.0, e.Progress.ZoneSeconds, 1e-9);
            e.Tick(2, In);
            e.Tick(3, Out);
            Assert.AreEqual(4.0, e.Progress.ZoneSeconds, 1e-9);
            Assert.AreEqual(ObjectiveStatus.Running, e.Status);
            e.Tick(2, In);
            Assert.AreEqual(ObjectiveStatus.Succeeded, e.Status);
            Assert.AreEqual(14.0, e.Elapsed, 1e-9);
        }

        [Test]
        public void Area_ContinuousResetsWhenOutside()
        {
            var e = Start(Area(30, 6, AreaControlMode.Continuous));
            e.Tick(5, In);
            Assert.AreEqual(5.0, e.Progress.ZoneSeconds, 1e-9);
            e.Tick(1, Out);
            Assert.AreEqual(0.0, e.Progress.ZoneSeconds, 1e-9);
            e.Tick(5, In);
            Assert.AreEqual(ObjectiveStatus.Running, e.Status);
            e.Tick(1, In);
            Assert.AreEqual(ObjectiveStatus.Succeeded, e.Status);
            Assert.AreEqual(12.0, e.Elapsed, 1e-9);
        }

        [Test]
        public void Area_OnlyListedZonesCount()
        {
            var spec = Area(10, 2);
            spec.zoneIds = new List<string> { "goal" };
            var e = Start(spec);
            e.Tick(5, ObjectiveFrame.In("other"));
            Assert.AreEqual(0.0, e.Progress.ZoneSeconds, 1e-9);
            e.Tick(1, ObjectiveFrame.In("other", "goal"));
            Assert.AreEqual(1.0, e.Progress.ZoneSeconds, 1e-9);
            e.Tick(1, ObjectiveFrame.In("goal"));
            Assert.AreEqual(ObjectiveStatus.Succeeded, e.Status);
        }

        [Test]
        public void Area_ResetThenReplayIsIdentical()
        {
            var e = Start(Area(10, 4));
            e.Tick(1, In);
            e.Tick(2, Out);
            e.Tick(5, In);
            Assert.AreEqual(ObjectiveStatus.Succeeded, e.Status);
            double el = e.Elapsed;
            e.Reset();
            Assert.AreEqual(ObjectiveStatus.NotStarted, e.Status);
            Assert.AreEqual(0.0, e.Progress.ZoneSeconds);
            e.Begin();
            e.Tick(1, In);
            e.Tick(2, Out);
            e.Tick(5, In);
            Assert.AreEqual(ObjectiveStatus.Succeeded, e.Status);
            Assert.AreEqual(el, e.Elapsed);
        }

        [Test]
        public void Area_ProgressReporting()
        {
            var e = Start(Area(10, 4));
            e.Tick(1, In);
            ObjectiveProgress p = e.Progress;
            Assert.AreEqual(1.0, p.ZoneSeconds, 1e-9);
            Assert.AreEqual(4.0, p.RequiredZoneSeconds, 1e-9);
            Assert.AreEqual(0.25, p.Progress01, 1e-9);
            Assert.AreEqual(9.0, p.TimeRemaining, 1e-9);
        }

        [Test]
        public void Area_TickSizeIndependent()
        {
            var a = Start(Area(10, 5));
            a.Tick(10, In);
            var b = Start(Area(10, 5));
            Run(b, 10, 0.25, In);
            var c = Start(Area(10, 5));
            for (int i = 0; i < 1000 && c.Status == ObjectiveStatus.Running; i++) c.Tick(0.01, In);
            Assert.AreEqual(ObjectiveStatus.Succeeded, a.Status);
            Assert.AreEqual(ObjectiveStatus.Succeeded, b.Status);
            Assert.AreEqual(ObjectiveStatus.Succeeded, c.Status);
            Assert.AreEqual(5.0, a.Elapsed, 1e-9);
            Assert.AreEqual(5.0, b.Elapsed, 1e-9);
            Assert.AreEqual(5.0, c.Elapsed, 1e-6);
        }

        // ---------- Combination ----------
        [Test]
        public void Combination_SimultaneousSuccess()
        {
            var e = Start(Combo(10, CombinationOrder.Simultaneous, Collection(10, 1, "a"), Survival(6)));
            e.ReportItemCollected("a");
            Assert.AreEqual(ObjectiveStatus.Running, e.Status);
            e.Tick(6, Out);
            Assert.AreEqual(ObjectiveStatus.Succeeded, e.Status);
            Assert.AreEqual(6.0, e.Elapsed, 1e-9);
            Assert.AreEqual(1.0, e.Progress01, 1e-9);
        }

        [Test]
        public void Combination_SimultaneousBeginsAllChildrenTogether()
        {
            var e = Start(Combo(10, CombinationOrder.Simultaneous, Collection(10, 1), Survival(6)));
            ObjectiveProgress p = e.Progress;
            Assert.AreEqual(ObjectiveStatus.Running, p.Children[0].Status);
            Assert.AreEqual(ObjectiveStatus.Running, p.Children[1].Status);
        }

        [Test]
        public void Combination_SequentialSuccess()
        {
            var e = Start(Combo(0, CombinationOrder.Sequential, Collection(5, 2), Area(5, 2)));
            ObjectiveProgress p = e.Progress;
            Assert.AreEqual(ObjectiveStatus.Running, p.Children[0].Status);
            Assert.AreEqual(ObjectiveStatus.NotStarted, p.Children[1].Status);
            e.Tick(1, In); // zone time before the area child has begun must not count
            e.ReportItemCollected("a");
            e.ReportItemCollected("b");
            p = e.Progress;
            Assert.AreEqual(ObjectiveStatus.Succeeded, p.Children[0].Status);
            Assert.AreEqual(ObjectiveStatus.Running, p.Children[1].Status);
            Assert.AreEqual(ObjectiveStatus.Running, e.Status);
            Assert.AreEqual(0.0, p.Children[1].ZoneSeconds, 1e-9);
            e.Tick(2, In);
            Assert.AreEqual(ObjectiveStatus.Succeeded, e.Status);
        }

        [Test]
        public void Combination_SequentialCarriesLeftoverTimeIntoNextChild()
        {
            var e = Start(Combo(0, CombinationOrder.Sequential, Area(5, 1), Area(5, 1)));
            e.Tick(2, In);
            Assert.AreEqual(ObjectiveStatus.Succeeded, e.Status);
            Assert.AreEqual(2.0, e.Elapsed, 1e-9);
        }

        [Test]
        public void Combination_SequentialItemsRouteOnlyToCurrentChild()
        {
            var e = Start(Combo(0, CombinationOrder.Sequential, Collection(5, 1, "a"), Collection(5, 1, "a")));
            e.ReportItemCollected("a");
            // First child done; the same id was not also credited to the second.
            Assert.AreEqual(0, e.Progress.Children[1].Collected);
            Assert.AreEqual(ObjectiveStatus.Running, e.Status);
            e.ReportItemCollected("a");
            Assert.AreEqual(ObjectiveStatus.Succeeded, e.Status);
        }

        [Test]
        public void Combination_PartialFailure_FailsParentAndStopsOthers()
        {
            var e = Start(Combo(0, CombinationOrder.Simultaneous, Collection(5, 2), Survival(10), Area(10, 3)));
            e.Tick(5, In);
            Assert.AreEqual(ObjectiveStatus.Failed, e.Status);
            Assert.AreEqual(ObjectiveFailReason.ChildFailed, e.FailReason);
            double survivalLeft = e.Progress.Children[1].TimeRemaining;
            e.Tick(3, In);
            e.ReportItemCollected("a");
            Assert.AreEqual(survivalLeft, e.Progress.Children[1].TimeRemaining, 1e-9);
            Assert.AreEqual(ObjectiveFailReason.ChildFailed, e.FailReason);
            Assert.AreEqual(5.0, e.Elapsed, 1e-9);
        }

        [Test]
        public void Combination_SequentialChildFailureFailsParent()
        {
            var e = Start(Combo(0, CombinationOrder.Sequential, Collection(5, 1), Survival(5)));
            e.Tick(5, Out);
            Assert.AreEqual(ObjectiveStatus.Failed, e.Status);
            Assert.AreEqual(ObjectiveFailReason.ChildFailed, e.FailReason);
            Assert.AreEqual(ObjectiveStatus.NotStarted, e.Progress.Children[1].Status);
        }

        [Test]
        public void Combination_OwnLimitExpiresBeforeSequentialChildrenFinish()
        {
            var e = Start(Combo(6, CombinationOrder.Sequential, Survival(5), Survival(5)));
            e.Tick(6, Out);
            Assert.AreEqual(ObjectiveStatus.Failed, e.Status);
            Assert.AreEqual(ObjectiveFailReason.TimeExpired, e.FailReason);
            Assert.AreEqual(6.0, e.Elapsed, 1e-9);
        }

        [Test]
        public void Combination_DeathFailsWithPlayerDied()
        {
            var e = Start(Combo(10, CombinationOrder.Simultaneous, Survival(5), Collection(5, 1)));
            e.ReportPlayerDied();
            Assert.AreEqual(ObjectiveStatus.Failed, e.Status);
            Assert.AreEqual(ObjectiveFailReason.PlayerDied, e.FailReason);
        }

        [Test]
        public void Combination_ContainingAllThreeLeafTypes()
        {
            var spec = Combo(20, CombinationOrder.Simultaneous, Survival(10), Collection(15, 2, "a", "b"), Area(15, 3));
            var e = Start(spec);
            e.Tick(2, In);
            e.ReportItemCollected("a");
            e.Tick(2, Out);
            e.ReportItemCollected("b");
            e.Tick(1, In); // area meter reaches 3
            Assert.AreEqual(ObjectiveStatus.Running, e.Status);
            e.Tick(5, In); // survival reaches 10 at elapsed 10
            Assert.AreEqual(ObjectiveStatus.Succeeded, e.Status);
            Assert.AreEqual(3, e.Progress.Children.Count);
            Assert.AreEqual(ObjectiveStatus.Succeeded, e.Progress.Children[0].Status);
            Assert.AreEqual(ObjectiveStatus.Succeeded, e.Progress.Children[1].Status);
            Assert.AreEqual(ObjectiveStatus.Succeeded, e.Progress.Children[2].Status);
        }

        [Test]
        public void Combination_ResetThenReplayIsIdentical()
        {
            var spec = Combo(10, CombinationOrder.Sequential, Collection(5, 1, "a"), Area(5, 2));
            var e = Start(spec);
            e.ReportItemCollected("a");
            e.Tick(3, In);
            Assert.AreEqual(ObjectiveStatus.Succeeded, e.Status);
            double el = e.Elapsed;
            e.Reset();
            Assert.AreEqual(ObjectiveStatus.NotStarted, e.Status);
            Assert.AreEqual(0.0, e.Progress01);
            Assert.AreEqual(ObjectiveStatus.NotStarted, e.Progress.Children[0].Status);
            e.Begin();
            e.ReportItemCollected("a");
            e.Tick(3, In);
            Assert.AreEqual(ObjectiveStatus.Succeeded, e.Status);
            Assert.AreEqual(el, e.Elapsed);
        }

        [Test]
        public void Combination_ProgressReporting()
        {
            var e = Start(Combo(10, CombinationOrder.Simultaneous, Collection(10, 2, "a", "b"), Survival(10)));
            e.ReportItemCollected("a");
            e.Tick(5, Out);
            ObjectiveProgress p = e.Progress;
            Assert.AreEqual(2, p.Children.Count);
            Assert.AreEqual(1, p.Children[0].Collected);
            Assert.AreEqual(0.5, p.Children[0].Progress01, 1e-9);
            Assert.AreEqual(0.5, p.Children[1].Progress01, 1e-9);
            Assert.AreEqual(0.5, p.Progress01, 1e-9);
            Assert.AreEqual(5.0, p.TimeRemaining, 1e-9);
        }

        [Test]
        public void Combination_TickSizeIndependent()
        {
            Func<IObjectiveEvaluator> make = () => Start(Combo(10, CombinationOrder.Simultaneous, Survival(8), Area(10, 4)));
            var a = make();
            a.Tick(10, In);
            var b = make();
            Run(b, 10, 0.25, In);
            Assert.AreEqual(ObjectiveStatus.Succeeded, a.Status);
            Assert.AreEqual(ObjectiveStatus.Succeeded, b.Status);
            Assert.AreEqual(a.Elapsed, b.Elapsed, 1e-9);
        }

        // ---------- Validation ----------
        private static void AssertInvalid(ObjectiveSpec spec)
        {
            Assert.IsTrue(spec.Validate().Count > 0);
            Assert.Throws<ArgumentException>(() => ObjectiveFactory.Create(spec));
        }

        [Test]
        public void Validate_AcceptsGoodSpecs()
        {
            Assert.AreEqual(0, Survival(5).Validate().Count);
            Assert.AreEqual(0, Collection(5, 2, "a", "b").Validate().Count);
            Assert.AreEqual(0, Area(5, 5).Validate().Count);
            Assert.AreEqual(0, Combo(0, CombinationOrder.Sequential, Survival(5), Area(5, 1)).Validate().Count);
            Assert.AreEqual(0, Combo(10, CombinationOrder.Simultaneous, Survival(5), Area(10, 1)).Validate().Count);
        }

        [TestCase(0.0)]
        [TestCase(-1.0)]
        public void Validate_RejectsNonPositiveLimit(double limit)
        {
            AssertInvalid(Survival(limit));
            AssertInvalid(Collection(limit, 1));
            AssertInvalid(Area(limit, 1));
        }

        [Test]
        public void Validate_RejectsBadRequiredCount()
        {
            AssertInvalid(Collection(5, 0));
            AssertInvalid(Collection(5, 3, "a", "b"));
        }

        [Test]
        public void Validate_RejectsBadRequiredSeconds()
        {
            AssertInvalid(Area(10, 0));
            AssertInvalid(Area(10, -2));
            AssertInvalid(Area(10, 10.5));
        }

        [Test]
        public void Validate_RejectsCombinationWithTooFewChildren()
        {
            AssertInvalid(Combo(10, CombinationOrder.Simultaneous));
            AssertInvalid(Combo(10, CombinationOrder.Simultaneous, Survival(5)));
        }

        [Test]
        public void Validate_RejectsNestedCombination()
        {
            var inner = Combo(5, CombinationOrder.Simultaneous, Survival(5), Survival(5));
            AssertInvalid(Combo(10, CombinationOrder.Simultaneous, inner, Survival(5)));
        }

        [Test]
        public void Validate_RejectsChildLimitAboveParentLimit()
        {
            AssertInvalid(Combo(10, CombinationOrder.Simultaneous, Survival(11), Survival(5)));
        }

        [Test]
        public void Validate_RejectsUnlimitedCombinationWithUnlimitedChild()
        {
            AssertInvalid(Combo(0, CombinationOrder.Simultaneous, Survival(0), Survival(5)));
        }

        [Test]
        public void Validate_RejectsNegativeCombinationLimit()
        {
            AssertInvalid(Combo(-1, CombinationOrder.Simultaneous, Survival(5), Survival(5)));
        }

        [Test]
        public void Validate_RejectsNaNAndInfinity()
        {
            AssertInvalid(Survival(double.NaN));
            AssertInvalid(Survival(double.PositiveInfinity));
            AssertInvalid(Area(double.PositiveInfinity, 1));
            AssertInvalid(Area(10, double.NaN));
            AssertInvalid(Area(10, double.PositiveInfinity));
            AssertInvalid(Combo(double.NaN, CombinationOrder.Simultaneous, Survival(5), Survival(5)));
            AssertInvalid(Combo(10, CombinationOrder.Simultaneous, Survival(double.NaN), Survival(5)));
        }

        [Test]
        public void Factory_ThrowsOnNull()
        {
            Assert.Throws<ArgumentNullException>(() => ObjectiveFactory.Create(null));
        }
    }
}
