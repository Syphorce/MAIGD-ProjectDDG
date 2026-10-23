using System;
using System.Collections.Generic;
using DeathDebt.Core.Objectives;
using NUnit.Framework;

namespace DeathDebt.Tests.QA
{
    /// <summary>Independent QA (G1): objective evaluators against GDD 5.2 and contract section 5 (deadline = elapsed >= limit).</summary>
    public class QA_G1_ObjectiveTests
    {
        static ObjectiveSpec Survival(double limit) { return new ObjectiveSpec { type = ObjectiveType.Survival, timeLimitSeconds = limit }; }

        static ObjectiveSpec Collection(double limit, int count, params string[] ids)
        {
            var s = new ObjectiveSpec { type = ObjectiveType.Collection, timeLimitSeconds = limit, requiredCount = count };
            s.itemIds.AddRange(ids);
            return s;
        }

        static ObjectiveSpec Area(double limit, double required, AreaControlMode mode = AreaControlMode.Cumulative, params string[] zones)
        {
            var s = new ObjectiveSpec { type = ObjectiveType.AreaControl, timeLimitSeconds = limit, requiredSeconds = required, areaMode = mode };
            s.zoneIds.AddRange(zones);
            return s;
        }

        static ObjectiveSpec Combo(double limit, CombinationOrder order, params ObjectiveSpec[] kids)
        {
            var s = new ObjectiveSpec { type = ObjectiveType.Combination, timeLimitSeconds = limit, order = order };
            s.children.AddRange(kids);
            return s;
        }

        static IObjectiveEvaluator Start(ObjectiveSpec spec)
        {
            var e = ObjectiveFactory.Create(spec);
            e.Begin();
            return e;
        }

        static readonly ObjectiveFrame Out = ObjectiveFrame.Empty;
        static ObjectiveFrame In(params string[] z) { return ObjectiveFrame.In(z); }

        // ---------- Survival ----------

        [Test]
        public void OB01_Survival_SucceedsExactlyAtLimit_NotBefore()
        {
            var e = Start(Survival(10));
            e.Tick(9.75, Out);
            Assert.AreEqual(ObjectiveStatus.Running, e.Status);
            e.Tick(0.25, Out);
            Assert.AreEqual(ObjectiveStatus.Succeeded, e.Status);
            Assert.AreEqual(10.0, e.Elapsed, 1e-9);
            Assert.AreEqual(1.0, e.Progress01, 1e-9);
        }

        [Test]
        public void OB02_Survival_DeathBeforeDeadline_Fails_DeathAfterSuccess_Ignored()
        {
            var e = Start(Survival(10));
            e.Tick(9.75, Out);
            e.ReportPlayerDied();
            Assert.AreEqual(ObjectiveStatus.Failed, e.Status);
            Assert.AreEqual(ObjectiveFailReason.PlayerDied, e.FailReason);
            e.Tick(5, Out);
            Assert.AreEqual(ObjectiveStatus.Failed, e.Status, "a failed objective stays failed");
            Assert.AreEqual(9.75, e.Elapsed, 1e-9, "clock stops at resolution");

            var s = Start(Survival(10));
            s.Tick(10, Out);
            s.ReportPlayerDied();
            Assert.AreEqual(ObjectiveStatus.Succeeded, s.Status, "death after the deadline does not flip a success");
            Assert.AreEqual(ObjectiveFailReason.None, s.FailReason);
        }

        [Test]
        public void OB03_Survival_Overshoot_ClampsElapsed_BadDtIgnored()
        {
            var e = Start(Survival(10));
            e.Tick(0, Out);
            e.Tick(-1, Out);
            e.Tick(double.NaN, Out);
            Assert.AreEqual(0.0, e.Elapsed, 1e-12);
            e.Tick(1000, Out);
            Assert.AreEqual(ObjectiveStatus.Succeeded, e.Status);
            Assert.AreEqual(10.0, e.Elapsed, 1e-12);
            e.Tick(5, Out);
            Assert.AreEqual(10.0, e.Elapsed, 1e-12);
        }

        [Test]
        public void OB04_NotStarted_IgnoresEverything_BeginIsIdempotent()
        {
            var e = ObjectiveFactory.Create(Collection(10, 1, "a"));
            e.Tick(5, Out);
            e.ReportItemCollected("a");
            e.ReportPlayerDied();
            Assert.AreEqual(ObjectiveStatus.NotStarted, e.Status);
            Assert.AreEqual(0.0, e.Elapsed, 1e-12);
            e.Begin();
            e.Tick(3, Out);
            e.Begin();
            Assert.AreEqual(3.0, e.Elapsed, 1e-12, "second Begin must not reset");
        }

        // ---------- Collection ----------

        [Test]
        public void OB05_Collection_DistinctOnly_UnknownIgnored_SucceedsOnLast()
        {
            var e = Start(Collection(10, 3, "a", "b", "c"));
            e.ReportItemCollected("a");
            e.ReportItemCollected("a");
            e.ReportItemCollected("zzz");
            e.ReportItemCollected(null);
            e.Tick(1, Out);
            e.ReportItemCollected("b");
            Assert.AreEqual(ObjectiveStatus.Running, e.Status);
            Assert.AreEqual(2, e.Progress.Collected);
            e.Tick(8.75, Out);
            e.ReportItemCollected("c");
            Assert.AreEqual(ObjectiveStatus.Succeeded, e.Status, "event at elapsed 9.75 < 10 counts");
            e.Tick(5, Out);
            Assert.AreEqual(ObjectiveStatus.Succeeded, e.Status, "later expiry cannot undo success");
        }

        [Test]
        public void OB06_Collection_ExpiresAtExactlyLimit_LateEventDoesNotCount()
        {
            var e = Start(Collection(10, 2, "a", "b"));
            e.ReportItemCollected("a");
            e.Tick(10, Out);
            Assert.AreEqual(ObjectiveStatus.Failed, e.Status);
            Assert.AreEqual(ObjectiveFailReason.TimeExpired, e.FailReason);
            e.ReportItemCollected("b");
            Assert.AreEqual(ObjectiveStatus.Failed, e.Status, "event at elapsed == limit does not count");
        }

        [Test]
        public void OB07_Collection_EmptyItemIds_AnyDistinctCounts()
        {
            var e = Start(Collection(10, 2));
            e.ReportItemCollected("x");
            e.ReportItemCollected("x");
            Assert.AreEqual(ObjectiveStatus.Running, e.Status);
            e.ReportItemCollected("y");
            Assert.AreEqual(ObjectiveStatus.Succeeded, e.Status);
        }

        [Test]
        public void OB08_Collection_DeathFails_PlayerDied()
        {
            var e = Start(Collection(10, 2));
            e.ReportItemCollected("x");
            e.ReportPlayerDied();
            Assert.AreEqual(ObjectiveStatus.Failed, e.Status);
            Assert.AreEqual(ObjectiveFailReason.PlayerDied, e.FailReason);
            e.ReportItemCollected("y");
            Assert.AreEqual(ObjectiveStatus.Failed, e.Status);
        }

        // ---------- Area Control ----------

        [Test]
        public void OB09_Area_Cumulative_PausesOutside_SucceedsAtCrossing()
        {
            var e = Start(Area(10, 5));
            e.Tick(3, In("z"));
            e.Tick(4, Out);
            Assert.AreEqual(3.0, e.Progress.ZoneSeconds, 1e-9, "meter pauses outside");
            e.Tick(2, In("z"));
            Assert.AreEqual(ObjectiveStatus.Succeeded, e.Status);
            Assert.AreEqual(9.0, e.Elapsed, 1e-9);
        }

        [Test]
        public void OB10_Area_Continuous_ResetsWhenLeaving()
        {
            var e = Start(Area(20, 5, AreaControlMode.Continuous));
            e.Tick(4, In("z"));
            e.Tick(1, Out);
            Assert.AreEqual(0.0, e.Progress.ZoneSeconds, 1e-9);
            e.Tick(4, In("z"));
            Assert.AreEqual(ObjectiveStatus.Running, e.Status);
            e.Tick(1, In("z"));
            Assert.AreEqual(ObjectiveStatus.Succeeded, e.Status);
            Assert.AreEqual(10.0, e.Elapsed, 1e-9);
        }

        [Test]
        public void OB11_Area_CrossingInsideTick_IsFrameRateIndependent()
        {
            var e = Start(Area(10, 5));
            e.Tick(10, In("z"));
            Assert.AreEqual(ObjectiveStatus.Succeeded, e.Status, "one big tick still succeeds");
            Assert.AreEqual(5.0, e.Elapsed, 1e-9, "resolution time is the exact crossing, not the tick end");
        }

        [Test]
        public void OB12_Area_CrossingExactlyAtLimit_Succeeds_JustAfter_Fails()
        {
            var a = Start(Area(10, 5));
            a.Tick(5, Out);
            a.Tick(5, In("z"));
            Assert.AreEqual(ObjectiveStatus.Succeeded, a.Status, "crossing time == limit counts");

            var b = Start(Area(10, 5));
            b.Tick(5.25, Out);
            b.Tick(4.75, In("z"));
            Assert.AreEqual(ObjectiveStatus.Failed, b.Status, "needs 5 s but only 4.75 s remained");
            Assert.AreEqual(ObjectiveFailReason.TimeExpired, b.FailReason);
            Assert.AreEqual(4.75, b.Progress.ZoneSeconds, 1e-9);

            var c = Start(Area(10, 5));
            c.Tick(5.25, Out);
            c.Tick(100, In("z"));
            Assert.AreEqual(ObjectiveStatus.Failed, c.Status, "one huge tick must not turn a late crossing into success");
        }

        [Test]
        public void OB13_Area_TickSizeIndependence()
        {
            // inside during [2,4) and [6,9); required 4 s; limit 12 -> crossing at 2 + 2 + 0 ... = 2s + 2s: inside 2 (2-4), then 2 more (6-8) => resolves at 8
            Func<double, IObjectiveEvaluator> run = dt =>
            {
                var e = Start(Area(12, 4));
                double t = 0;
                while (t < 12 - 1e-9 && e.Status == ObjectiveStatus.Running)
                {
                    bool inside = (t >= 2 && t < 4) || (t >= 6 && t < 9);
                    e.Tick(dt, inside ? In("z") : Out);
                    t += dt;
                }
                return e;
            };
            foreach (double dt in new[] { 0.25, 0.5, 1.0, 2.0 })
            {
                var e = run(dt);
                Assert.AreEqual(ObjectiveStatus.Succeeded, e.Status, "dt " + dt);
                Assert.AreEqual(8.0, e.Elapsed, 1e-9, "dt " + dt);
            }
        }

        [Test]
        public void OB14_Area_ZoneFilter()
        {
            var e = Start(Area(10, 2, AreaControlMode.Cumulative, "A"));
            e.Tick(5, In("B"));
            Assert.AreEqual(0.0, e.Progress.ZoneSeconds, 1e-9, "zone B is not a counted zone");
            e.Tick(1, In("B", "A"));
            e.Tick(1, In("A"));
            Assert.AreEqual(ObjectiveStatus.Succeeded, e.Status);

            var any = Start(Area(10, 2));
            any.Tick(2, In("whatever"));
            Assert.AreEqual(ObjectiveStatus.Succeeded, any.Status, "empty zoneIds = any zone");
        }

        [Test]
        public void OB15_Area_DeathFails()
        {
            var e = Start(Area(10, 5));
            e.Tick(2, In("z"));
            e.ReportPlayerDied();
            Assert.AreEqual(ObjectiveStatus.Failed, e.Status);
            Assert.AreEqual(ObjectiveFailReason.PlayerDied, e.FailReason);
            e.Tick(10, In("z"));
            Assert.AreEqual(ObjectiveStatus.Failed, e.Status);
        }

        // ---------- Combination ----------

        [Test]
        public void OB16_Combination_Simultaneous_AllChildrenMustSucceed()
        {
            var e = Start(Combo(10, CombinationOrder.Simultaneous, Survival(10), Collection(10, 2, "a", "b")));
            e.ReportItemCollected("a");
            e.ReportItemCollected("b");
            e.Tick(9.75, Out);
            Assert.AreEqual(ObjectiveStatus.Running, e.Status, "collection done, survival not yet");
            e.Tick(0.25, Out);
            Assert.AreEqual(ObjectiveStatus.Succeeded, e.Status);
        }

        [Test]
        public void OB17_Combination_PartialFailure_FailsParent_ChildFailed()
        {
            var e = Start(Combo(10, CombinationOrder.Simultaneous, Survival(10), Collection(10, 2, "a", "b")));
            e.ReportItemCollected("a");
            e.Tick(10, Out); // Survival succeeds at 10, Collection (1 of 2) expires at 10 in the same tick
            Assert.AreEqual(ObjectiveStatus.Failed, e.Status, "one failed child fails the parent even if the other succeeded");
            Assert.AreEqual(ObjectiveFailReason.ChildFailed, e.FailReason);
        }

        [Test]
        public void OB18_Combination_ChildFailsEarly_FailsImmediately()
        {
            var e = Start(Combo(20, CombinationOrder.Simultaneous, Survival(20), Collection(5, 2)));
            e.Tick(5, Out);
            Assert.AreEqual(ObjectiveStatus.Failed, e.Status);
            Assert.AreEqual(ObjectiveFailReason.ChildFailed, e.FailReason);
            Assert.AreEqual(5.0, e.Elapsed, 1e-9);
            e.Tick(15, Out);
            Assert.AreEqual(ObjectiveStatus.Failed, e.Status);
        }

        [Test]
        public void OB19_Combination_Sequential_SecondChildInactiveUntilFirstDone_TimeCarriesOver()
        {
            var e = Start(Combo(20, CombinationOrder.Sequential, Survival(5), Collection(5, 1, "a")));
            e.ReportItemCollected("a"); // second child not begun yet: must not count
            e.Tick(5, Out);
            Assert.AreEqual(ObjectiveStatus.Running, e.Status);
            Assert.AreEqual(0, e.Progress.Children[1].Collected, "item collected before its phase is lost");
            e.Tick(4.75, Out);
            Assert.AreEqual(ObjectiveStatus.Running, e.Status);
            e.ReportItemCollected("a");
            Assert.AreEqual(ObjectiveStatus.Succeeded, e.Status);
        }

        [Test]
        public void OB20_Combination_Sequential_SecondChildExpires_FailsParent()
        {
            var e = Start(Combo(30, CombinationOrder.Sequential, Survival(5), Collection(5, 1, "a")));
            e.Tick(5, Out);
            e.Tick(5, Out);
            Assert.AreEqual(ObjectiveStatus.Failed, e.Status);
            Assert.AreEqual(ObjectiveFailReason.ChildFailed, e.FailReason);
        }

        [Test]
        public void OB21_Combination_Sequential_LeftoverTickTimeFlowsIntoNextChild()
        {
            var e = Start(Combo(30, CombinationOrder.Sequential, Survival(5), Collection(2, 1, "a")));
            e.Tick(7.5, Out); // 5 for survival, 2.5 would exceed second child's limit of 2 -> second child expires
            Assert.AreEqual(ObjectiveStatus.Failed, e.Status);
        }

        [Test]
        public void OB22_Combination_Death_FailsParent_PlayerDied()
        {
            var e = Start(Combo(10, CombinationOrder.Simultaneous, Survival(10), Collection(10, 1)));
            e.Tick(3, Out);
            e.ReportPlayerDied();
            Assert.AreEqual(ObjectiveStatus.Failed, e.Status);
            Assert.AreEqual(ObjectiveFailReason.PlayerDied, e.FailReason);
            e.ReportItemCollected("a");
            e.Tick(10, Out);
            Assert.AreEqual(ObjectiveStatus.Failed, e.Status);
        }

        [Test]
        public void OB23_Combination_NoOverallLimit_ChildrenCarryOwn()
        {
            var e = Start(Combo(0, CombinationOrder.Simultaneous, Survival(5), Area(8, 2)));
            e.Tick(2, In("z"));
            Assert.AreEqual(ObjectiveStatus.Running, e.Status);
            e.Tick(3, Out);
            Assert.AreEqual(ObjectiveStatus.Succeeded, e.Status);
        }

        [Test]
        public void OB24_Combination_Area_Plus_Survival_AreaSucceedsMidway()
        {
            var e = Start(Combo(10, CombinationOrder.Simultaneous, Area(10, 3), Survival(10)));
            e.Tick(3, In("z"));
            Assert.AreEqual(ObjectiveStatus.Running, e.Status);
            Assert.AreEqual(ObjectiveStatus.Succeeded, e.Progress.Children[0].Status);
            e.Tick(7, Out);
            Assert.AreEqual(ObjectiveStatus.Succeeded, e.Status);
        }

        // ---------- Reset ----------

        static List<string> Trace(IObjectiveEvaluator e)
        {
            var t = new List<string>();
            e.Begin();
            e.Tick(2, In("z")); t.Add(e.Status + "|" + e.Elapsed + "|" + e.Progress01);
            e.ReportItemCollected("a"); t.Add(e.Status + "|" + e.Elapsed + "|" + e.Progress01);
            e.Tick(3, Out); t.Add(e.Status + "|" + e.Elapsed + "|" + e.Progress01);
            e.ReportItemCollected("b"); t.Add(e.Status + "|" + e.Elapsed + "|" + e.Progress01);
            e.Tick(10, In("z")); t.Add(e.Status + "|" + e.Elapsed + "|" + e.Progress01 + "|" + e.FailReason);
            return t;
        }

        [Test]
        public void OB25_Reset_IsDeterministic_ForEveryType_IncludingMidRunAndAfterResolution()
        {
            var specs = new List<ObjectiveSpec>
            {
                Survival(8),
                Collection(8, 2, "a", "b"),
                Area(8, 4),
                Combo(8, CombinationOrder.Simultaneous, Survival(8), Collection(8, 2, "a", "b")),
                Combo(12, CombinationOrder.Sequential, Area(6, 2), Collection(6, 2, "a", "b")),
            };
            foreach (var spec in specs)
            {
                var fresh = Trace(ObjectiveFactory.Create(spec));
                var e = ObjectiveFactory.Create(spec);
                var first = Trace(e);
                CollectionAssert.AreEqual(fresh, first, spec.type + " first run == fresh");
                e.Reset();
                Assert.AreEqual(ObjectiveStatus.NotStarted, e.Status);
                Assert.AreEqual(0.0, e.Elapsed, 1e-12);
                Assert.AreEqual(0.0, e.Progress01, 1e-12);
                Assert.AreEqual(ObjectiveFailReason.None, e.FailReason);
                CollectionAssert.AreEqual(fresh, Trace(e), spec.type + " after Reset");

                // mid-run reset
                var m = ObjectiveFactory.Create(spec);
                m.Begin();
                m.Tick(3, In("z"));
                m.ReportItemCollected("a");
                m.Reset();
                CollectionAssert.AreEqual(fresh, Trace(m), spec.type + " after mid-run Reset");
            }
        }

        [Test]
        public void OB26_Reset_Combination_ResetsEveryChild()
        {
            var e = Start(Combo(10, CombinationOrder.Simultaneous, Survival(10), Collection(10, 2, "a", "b")));
            e.ReportItemCollected("a");
            e.Tick(4, Out);
            e.Reset();
            var p = e.Progress;
            Assert.AreEqual(ObjectiveStatus.NotStarted, p.Children[0].Status);
            Assert.AreEqual(ObjectiveStatus.NotStarted, p.Children[1].Status);
            Assert.AreEqual(0, p.Children[1].Collected);
            Assert.AreEqual(0.0, p.Children[0].Progress01, 1e-12);
        }

        // ---------- Validation ----------

        [Test]
        public void OB27_Validate_RejectsInvalidSpecs_FactoryThrows()
        {
            var bad = new List<ObjectiveSpec>
            {
                Survival(0), Survival(-1), Survival(double.NaN), Survival(double.PositiveInfinity),
                Collection(10, 0), Collection(10, 3, "a", "b"), Collection(0, 1),
                Area(10, 0), Area(10, -2), Area(10, 11), Area(0, 1), Area(10, double.NaN),
                Combo(10, CombinationOrder.Simultaneous, Survival(10)),
                Combo(10, CombinationOrder.Simultaneous),
                Combo(10, CombinationOrder.Simultaneous, Survival(10), Combo(10, CombinationOrder.Simultaneous, Survival(5), Survival(5))),
                Combo(10, CombinationOrder.Simultaneous, Survival(10), Survival(11)),
                Combo(-1, CombinationOrder.Simultaneous, Survival(5), Survival(5)),
                Combo(0, CombinationOrder.Simultaneous, Survival(5), Combo(0, CombinationOrder.Simultaneous, Survival(5), Survival(5))),
                new ObjectiveSpec { type = (ObjectiveType)99, timeLimitSeconds = 5 },
            };
            var withNullKid = Combo(10, CombinationOrder.Simultaneous, Survival(5), Survival(5));
            withNullKid.children[1] = null;
            bad.Add(withNullKid);
            var nullList = Survival(5);
            nullList.itemIds = null;
            bad.Add(nullList);

            for (int i = 0; i < bad.Count; i++)
            {
                var errors = bad[i].Validate();
                Assert.Greater(errors.Count, 0, "spec #" + i + " should be rejected");
                Assert.Throws<ArgumentException>(() => ObjectiveFactory.Create(bad[i]), "factory #" + i);
            }
            Assert.Throws<ArgumentNullException>(() => ObjectiveFactory.Create(null));
        }

        [Test]
        public void OB28_Validate_AcceptsBoundaryValidSpecs()
        {
            var good = new List<ObjectiveSpec>
            {
                Survival(0.001), Collection(5, 1), Collection(5, 2, "a", "b"), Area(10, 10), Area(10, 0.001),
                Combo(10, CombinationOrder.Simultaneous, Survival(10), Survival(10)),
                Combo(0, CombinationOrder.Sequential, Survival(3), Area(4, 2)),
            };
            for (int i = 0; i < good.Count; i++)
                Assert.AreEqual(0, good[i].Validate().Count, "spec #" + i + ": " + string.Join(";", good[i].Validate().ToArray()));
        }

        // ---------- Progress snapshot ----------

        [Test]
        public void OB29_ProgressSnapshot_HudFields()
        {
            var s = Start(Survival(8));
            s.Tick(2, Out);
            Assert.AreEqual(0.25, s.Progress.Progress01, 1e-9);
            Assert.AreEqual(6.0, s.Progress.TimeRemaining, 1e-9);
            Assert.IsTrue(s.Progress.HasTimeLimit);
            var c = Start(Collection(8, 4));
            c.ReportItemCollected("x");
            Assert.AreEqual(1, c.Progress.Collected);
            Assert.AreEqual(4, c.Progress.RequiredCount);
            Assert.AreEqual(0.25, c.Progress01, 1e-9);
            var a = Start(Area(8, 4));
            a.Tick(1, In("z"));
            Assert.AreEqual(1.0, a.Progress.ZoneSeconds, 1e-9);
            Assert.AreEqual(4.0, a.Progress.RequiredZoneSeconds, 1e-9);
            Assert.AreEqual(0.25, a.Progress01, 1e-9);
        }

        // ---------- Fuzz ----------

        [Test]
        public void OB30_Fuzz_TerminalStatusIsFinal_ElapsedBounded_ProgressInRange()
        {
            var rnd = new Random(777);
            for (int n = 0; n < 400; n++)
            {
                ObjectiveSpec spec;
                switch (rnd.Next(5))
                {
                    case 0: spec = Survival(1 + rnd.Next(10)); break;
                    case 1: spec = Collection(1 + rnd.Next(10), 1 + rnd.Next(3)); break;
                    case 2: spec = Area(2 + rnd.Next(10), 1 + rnd.Next(2)); break;
                    case 3: spec = Combo(10 + rnd.Next(5), CombinationOrder.Simultaneous, Survival(5 + rnd.Next(5)), Collection(5 + rnd.Next(5), 1 + rnd.Next(2))); break;
                    default: spec = Combo(14, CombinationOrder.Sequential, Area(4 + rnd.Next(3), 1 + rnd.Next(2)), Survival(3 + rnd.Next(3))); break;
                }
                var e = Start(spec);
                ObjectiveStatus terminal = ObjectiveStatus.Running;
                double lastElapsed = 0;
                for (int i = 0; i < 80; i++)
                {
                    int op = rnd.Next(6);
                    if (op < 3) e.Tick(rnd.Next(0, 5) * 0.25, rnd.Next(2) == 0 ? In("z") : Out);
                    else if (op == 3) e.ReportItemCollected("i" + rnd.Next(4));
                    else if (op == 4 && rnd.Next(25) == 0) e.ReportPlayerDied();
                    if (terminal != ObjectiveStatus.Running) Assert.AreEqual(terminal, e.Status, "terminal status changed");
                    if (e.Status == ObjectiveStatus.Succeeded || e.Status == ObjectiveStatus.Failed) terminal = e.Status;
                    Assert.GreaterOrEqual(e.Elapsed, lastElapsed - 1e-12, "elapsed went backwards");
                    lastElapsed = e.Elapsed;
                    Assert.GreaterOrEqual(e.Progress01, 0.0);
                    Assert.LessOrEqual(e.Progress01, 1.0);
                    Assert.LessOrEqual(e.Elapsed, 15.0 + 1e-9);
                }
            }
        }
    }
}
