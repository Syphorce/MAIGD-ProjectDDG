using System.Collections.Generic;
using DeathDebt.Core.Objectives;
using NUnit.Framework;

namespace DeathDebt.Tests.Integ003
{
    /// <summary>
    /// TNC-INTEG-003 F05 (PP26-12/13/14), derived from the order's F05 text: "For Combination objectives, provide brief full
    /// instruction followed by compact counters and an intentional detail review action ... never change clock semantics just to
    /// fit UI" and "dedicated noninteractive narrative scenes hide gameplay HUD and restore it when control returns".
    /// Pure logic only (no scene, no Unity objects); each test runs in well under 1 s. Values mirror the live G4 / G2 assets
    /// (The Triple: 90 s Sequential, Survival 20 s, Collection 5 in 30 s, Hold 7 s in 20 s; The Double: 60 s Simultaneous).
    /// </summary>
    public class ObjectiveBriefingTests
    {
        static ObjectiveSpec Leaf(ObjectiveType t, double limit, int count = 1, double seconds = 0, AreaControlMode mode = AreaControlMode.Cumulative)
        {
            return new ObjectiveSpec { type = t, timeLimitSeconds = limit, requiredCount = count, requiredSeconds = seconds, areaMode = mode };
        }

        static ObjectiveSpec Combo(double limit, CombinationOrder order, params ObjectiveSpec[] kids)
        {
            return new ObjectiveSpec { type = ObjectiveType.Combination, timeLimitSeconds = limit, order = order, children = new List<ObjectiveSpec>(kids) };
        }

        static ObjectiveSpec Triple() => Combo(90, CombinationOrder.Sequential,
            Leaf(ObjectiveType.Survival, 20),
            Leaf(ObjectiveType.Collection, 30, count: 5),
            Leaf(ObjectiveType.AreaControl, 20, seconds: 7));

        static ObjectiveSpec Double() => Combo(60, CombinationOrder.Simultaneous,
            Leaf(ObjectiveType.Collection, 60, count: 3),
            Leaf(ObjectiveType.AreaControl, 60, seconds: 10));

        static void InOrder(string text, params string[] parts)
        {
            int at = -1;
            foreach (var p in parts)
            {
                int i = text.IndexOf(p, System.StringComparison.Ordinal);
                Assert.Greater(i, at, $"'{p}' must appear after the previous part in:\n{text}");
                at = i;
            }
        }

        // ---------------- full instruction: single families ----------------

        [Test]
        public void Survival_FullInstruction_StatesTheTimeLimit()
        {
            string t = ObjectiveBriefing.FullInstruction(Leaf(ObjectiveType.Survival, 20));
            StringAssert.Contains("20 s", t);
            StringAssert.Contains("alive", t);
        }

        [Test]
        public void Collection_FullInstruction_StatesCountAndLimit()
        {
            string t = ObjectiveBriefing.FullInstruction(Leaf(ObjectiveType.Collection, 40, count: 10));
            StringAssert.Contains("10 items", t);
            StringAssert.Contains("40 s", t);
        }

        [Test]
        public void AreaControl_FullInstruction_StatesHoldTimeLimitAndTheActualAreaRule()
        {
            string cum = ObjectiveBriefing.FullInstruction(Leaf(ObjectiveType.AreaControl, 45, seconds: 20));
            StringAssert.Contains("20 s", cum);
            StringAssert.Contains("45 s", cum);
            StringAssert.Contains("keeps your progress", cum, "Cumulative: stepping out keeps progress");

            string cont = ObjectiveBriefing.FullInstruction(Leaf(ObjectiveType.AreaControl, 45, seconds: 20, mode: AreaControlMode.Continuous));
            StringAssert.Contains("resets", cont, "Continuous: the text must not claim progress is kept");
            StringAssert.DoesNotContain("keeps your progress", cont);
        }

        [Test]
        public void NullSpec_GivesEmptyText()
        {
            Assert.AreEqual("", ObjectiveBriefing.FullInstruction(null));
        }

        // ---------------- full instruction: Combination ----------------

        [Test]
        public void Combination_Sequential_ListsEveryComponentInOrder_WithOwnLimits_AndTheOverallClock()
        {
            string t = ObjectiveBriefing.FullInstruction(Triple());
            StringAssert.Contains("3 tasks", t);
            StringAssert.Contains("in order", t);
            InOrder(t, "1. Survive 20 s", "2. Collect 5 items within 30 s", "3. Hold a marked zone for 7 s", "within 20 s", "Overall clock: 90 s");
            StringAssert.Contains("fails", t, "states that one failed task fails the minigame");
            StringAssert.DoesNotContain("all at once", t);
        }

        [Test]
        public void Combination_Simultaneous_SaysAllAtOnce_AndNamesEachComponentAndClock()
        {
            string t = ObjectiveBriefing.FullInstruction(Double());
            StringAssert.Contains("2 tasks", t);
            StringAssert.Contains("all at once", t);
            StringAssert.DoesNotContain("in order", t);
            InOrder(t, "1. Collect 3 items", "2. Hold a marked zone for 10 s", "Overall clock: 60 s");
            // components inherit the 60 s clock: they are bounded by the overall clock, not by a separate timer
            StringAssert.Contains("before the overall clock runs out", t);
        }

        [Test]
        public void Combination_WithoutOverallClock_SaysEachTaskHasItsOwnLimit()
        {
            var spec = Combo(0, CombinationOrder.Sequential, Leaf(ObjectiveType.Survival, 10), Leaf(ObjectiveType.Collection, 15, count: 2));
            string t = ObjectiveBriefing.FullInstruction(spec);
            StringAssert.Contains("No overall clock", t);
            StringAssert.Contains("Survive 10 s", t);
            StringAssert.Contains("2 items within 15 s", t);
        }

        [Test]
        public void Combination_ContinuousComponent_DescribesTheResetRule()
        {
            var spec = Combo(60, CombinationOrder.Sequential, Leaf(ObjectiveType.Survival, 10), Leaf(ObjectiveType.AreaControl, 30, seconds: 5, mode: AreaControlMode.Continuous));
            StringAssert.Contains("resets", ObjectiveBriefing.FullInstruction(spec));
        }

        [Test]
        public void WithOverallLimit_DescribesTheRunningClock_WithoutTouchingTheAuthoredSpec()
        {
            var authored = Triple();
            var running = ObjectiveBriefing.WithOverallLimit(authored, 81); // e.g. a Contract-shortened Game Clock
            Assert.AreEqual(90, authored.timeLimitSeconds, "authored spec unchanged");
            Assert.AreEqual(81, running.timeLimitSeconds);
            Assert.AreSame(authored.children, running.children, "component limits are not altered");
            StringAssert.Contains("Overall clock: 81 s", ObjectiveBriefing.FullInstruction(running));
            StringAssert.Contains("within 30 s", ObjectiveBriefing.FullInstruction(running));
        }

        [Test]
        public void Seconds_FormatsWholeAndFractionalValuesInvariantly()
        {
            Assert.AreEqual("20 s", ObjectiveBriefing.Seconds(20));
            Assert.AreEqual("7.5 s", ObjectiveBriefing.Seconds(7.5));
            Assert.AreEqual("0 s", ObjectiveBriefing.Seconds(double.NaN));
        }

        // ---------------- compact counters ----------------

        [Test]
        public void CompactHeadline_DistinguishesSequentialFromSimultaneous()
        {
            StringAssert.Contains("IN ORDER", ObjectiveBriefing.CompactHeadline(CombinationOrder.Sequential));
            StringAssert.Contains("ALL AT ONCE", ObjectiveBriefing.CompactHeadline(CombinationOrder.Simultaneous));
        }

        [Test]
        public void CompactLines_FromALiveTriple_ShowEachComponentsOwnLimit()
        {
            var spec = Triple();
            var o = ObjectiveFactory.Create(spec);
            o.Begin();
            o.Tick(5, ObjectiveFrame.Empty);
            var kids = o.Progress.Children;
            Assert.AreEqual(3, kids.Count);

            string survive = ObjectiveBriefing.CompactLine(kids[0], ObjectiveBriefing.ComponentLimit(spec, 0));
            string collect = ObjectiveBriefing.CompactLine(kids[1], ObjectiveBriefing.ComponentLimit(spec, 1));
            string hold = ObjectiveBriefing.CompactLine(kids[2], ObjectiveBriefing.ComponentLimit(spec, 2));

            StringAssert.StartsWith("[  ]", survive, "running component keeps the [  ] shape");
            StringAssert.Contains("15.0 s left of 20 s", survive);
            StringAssert.Contains("LOCKED", collect, "Sequential: later components are locked");
            StringAssert.Contains("0 / 5", collect);
            StringAssert.Contains("30 s", collect, "the locked Collection still shows its own 30 s limit");
            StringAssert.Contains("LOCKED", hold);
            StringAssert.Contains("7.0 s", hold);
            StringAssert.Contains("20 s", hold, "the locked Hold shows its own 20 s limit");
        }

        [Test]
        public void CompactLine_RunningCollection_ShowsCountAndTimeLeftOfItsLimit()
        {
            var spec = Combo(60, CombinationOrder.Simultaneous, Leaf(ObjectiveType.Collection, 30, count: 5), Leaf(ObjectiveType.Survival, 60));
            var o = ObjectiveFactory.Create(spec);
            o.Begin();
            o.ReportItemCollected("a");
            o.ReportItemCollected("b");
            o.Tick(10, ObjectiveFrame.Empty);
            string line = ObjectiveBriefing.CompactLine(o.Progress.Children[0], ObjectiveBriefing.ComponentLimit(spec, 0));
            StringAssert.Contains("2 / 5", line);
            StringAssert.Contains("20.0 s left of 30 s", line);
        }

        [Test]
        public void CompactLine_KeepsOkAndFailedShapes()
        {
            var ok = new ObjectiveProgress { Type = ObjectiveType.Collection, Status = ObjectiveStatus.Succeeded, Collected = 5, RequiredCount = 5 };
            var bad = new ObjectiveProgress { Type = ObjectiveType.AreaControl, Status = ObjectiveStatus.Failed, HasTimeLimit = true };
            StringAssert.StartsWith("[OK]", ObjectiveBriefing.CompactLine(ok, 30));
            string failed = ObjectiveBriefing.CompactLine(bad, 20);
            StringAssert.StartsWith("[X]", failed);
            StringAssert.Contains("20 s", failed);
        }

        [Test]
        public void ComponentLimit_OutOfRange_IsZero()
        {
            Assert.AreEqual(30, ObjectiveBriefing.ComponentLimit(Triple(), 1));
            Assert.AreEqual(0, ObjectiveBriefing.ComponentLimit(Triple(), 3));
            Assert.AreEqual(0, ObjectiveBriefing.ComponentLimit(Triple(), -1));
            Assert.AreEqual(0, ObjectiveBriefing.ComponentLimit(null, 0));
        }

        [Test]
        public void Briefing_NeverChangesClockSemantics()
        {
            // Generating every text for a live objective must not touch its clock or its spec.
            var spec = Triple();
            var o = ObjectiveFactory.Create(spec);
            o.Begin();
            o.Tick(3, ObjectiveFrame.Empty);
            double elapsed = o.Elapsed, left = o.Progress.TimeRemaining;
            ObjectiveBriefing.FullInstruction(spec);
            foreach (var c in o.Progress.Children) ObjectiveBriefing.CompactLine(c, 20);
            Assert.AreEqual(elapsed, o.Elapsed);
            Assert.AreEqual(left, o.Progress.TimeRemaining);
            Assert.AreEqual(90, spec.timeLimitSeconds);
        }

        // ---------------- detail review toggle ----------------

        [Test]
        public void ReviewToggle_OpensOnPress_ClosesOnTheSameKey()
        {
            var r = new ObjectiveReviewToggle();
            Assert.IsFalse(r.IsOpen);
            Assert.IsTrue(r.Step(true, true));
            Assert.IsTrue(r.IsOpen);
            Assert.IsFalse(r.Step(false, true), "no press: no change");
            Assert.IsTrue(r.IsOpen, "stays open while the clock runs (no auto timeout)");
            Assert.IsTrue(r.Step(true, true));
            Assert.IsFalse(r.IsOpen);
        }

        [Test]
        public void ReviewToggle_HeldKey_TogglesOnlyOnce()
        {
            // The caller feeds an edge (pressed THIS frame); a held key is pressed on one frame only.
            var r = new ObjectiveReviewToggle();
            r.Step(true, true);
            for (int frame = 0; frame < 30; frame++) r.Step(false, true);
            Assert.IsTrue(r.IsOpen);
        }

        [Test]
        public void ReviewToggle_IgnoresPressesWhenNotAllowed_AndDoesNotRememberThem()
        {
            var r = new ObjectiveReviewToggle();
            Assert.IsFalse(r.Step(true, false), "press during Intro / intermission / results / pause / narrative is dropped");
            Assert.IsFalse(r.IsOpen);
            Assert.IsFalse(r.Step(false, true), "becoming allowed later does not replay the dropped press");
            Assert.IsFalse(r.IsOpen);
        }

        [Test]
        public void ReviewToggle_ClosesItselfWhenLivePlayEnds_SoItNeverStacksWithOtherOverlays()
        {
            var r = new ObjectiveReviewToggle();
            r.Step(true, true);
            Assert.IsTrue(r.Step(false, false), "leaving live play closes it");
            Assert.IsFalse(r.IsOpen);
            Assert.IsFalse(r.Step(false, true), "it does not reopen by itself when live play resumes");
            Assert.IsFalse(r.IsOpen);
            r.Step(true, true);
            Assert.IsTrue(r.ForceClose());
            Assert.IsFalse(r.ForceClose());
        }

        // ---------------- narrative HUD hide / restore bookkeeping ----------------

        [Test]
        public void NarrativeLatch_HidesThenRestoresExactlyThePreviousValues()
        {
            var state = new Dictionary<string, string> { { "objective-panel", "visible" }, { "money-panel", "inherit" }, { "map-root", "unset" } };
            var latch = new NarrativeDirector.VisibilityLatch<string, string>();
            latch.Hide(new[] { "objective-panel", "money-panel", "map-root" }, k => state[k], (k, v) => state[k] = v, "hidden");
            Assert.IsTrue(latch.IsHidden);
            Assert.AreEqual(3, latch.Count);
            foreach (var v in state.Values) Assert.AreEqual("hidden", v);
            latch.Restore((k, v) => state[k] = v);
            Assert.IsFalse(latch.IsHidden);
            Assert.AreEqual("visible", state["objective-panel"]);
            Assert.AreEqual("inherit", state["money-panel"]);
            Assert.AreEqual("unset", state["map-root"]);
        }

        [Test]
        public void NarrativeLatch_SecondHideWhileHidden_DoesNotOverwriteSavedValues()
        {
            var state = new Dictionary<string, string> { { "a", "shown" } };
            var latch = new NarrativeDirector.VisibilityLatch<string, string>();
            latch.Hide(new[] { "a" }, k => state[k], (k, v) => state[k] = v, "hidden");
            latch.Hide(new[] { "a" }, k => state[k], (k, v) => state[k] = v, "hidden");
            latch.Restore((k, v) => state[k] = v);
            Assert.AreEqual("shown", state["a"], "restored to the value before the FIRST hide");
        }

        [Test]
        public void NarrativeLatch_RestoreWithoutHide_IsANoOp_AndDuplicateTargetsEndAtTheirOriginalValue()
        {
            var state = new Dictionary<string, string> { { "a", "shown" } };
            var latch = new NarrativeDirector.VisibilityLatch<string, string>();
            int writes = 0;
            latch.Restore((k, v) => writes++);
            Assert.AreEqual(0, writes);
            latch.Hide(new[] { "a", "a" }, k => state[k], (k, v) => state[k] = v, "hidden");
            latch.Restore((k, v) => state[k] = v);
            Assert.AreEqual("shown", state["a"]);
        }
    }
}
