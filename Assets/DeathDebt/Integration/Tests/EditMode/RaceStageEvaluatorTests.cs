using DeathDebt.Core.Objectives;
using NUnit.Framework;

namespace DeathDebt.Integration.Tests
{
    /// <summary>
    /// TNC-INTEG-003 E1: ExternalObjectiveEvaluator requirements (02a interface lock, ADR "Race clock" / "Race bonus").
    /// Derived from the order: one official timekeeper (the evaluator has NO clock), idempotent once-only resolution,
    /// the bonus is only reported (never resolves anything), a missing provider fails the stage.
    /// </summary>
    public class RaceStageEvaluatorTests
    {
        static ObjectiveSpec RaceSpec() => new ObjectiveSpec { type = ObjectiveType.Survival, timeLimitSeconds = 300 };

        static ExternalObjectiveEvaluator Running()
        {
            var e = new ExternalObjectiveEvaluator(RaceSpec(), "course.race");
            e.Begin();
            Assert.AreEqual(ObjectiveStatus.Running, e.Status);
            return e;
        }

        [Test]
        public void HasNoClock_TickNeverAdvancesTimeOrResolves()
        {
            var e = Running();
            for (int i = 0; i < 1000; i++) e.Tick(1.0, ObjectiveFrame.Empty); // far past the spec's 300 s
            Assert.AreEqual(ObjectiveStatus.Running, e.Status, "no own clock: it never times out by itself");
            Assert.AreEqual(0, e.Elapsed, 1e-9, "Tick must not advance elapsed time");
            Assert.IsFalse(e.Progress.HasTimeLimit, "an external stage never presents a time limit of its own");
            Assert.AreEqual(0, e.Progress.TimeRemaining, 1e-9);
        }

        [Test]
        public void SetElapsed_MirrorsExternalClock_OnlyWhileRunning()
        {
            var e = new ExternalObjectiveEvaluator(RaceSpec(), "course.race");
            e.SetElapsed(5);
            Assert.AreEqual(0, e.Elapsed, 1e-9, "ignored before Begin");
            e.Begin();
            e.SetElapsed(12.5);
            Assert.AreEqual(12.5, e.Elapsed, 1e-9);
            e.SetElapsed(double.NaN);
            e.SetElapsed(-3);
            Assert.AreEqual(12.5, e.Elapsed, 1e-9, "invalid values ignored");
            e.ReportSucceeded();
            e.SetElapsed(99);
            Assert.AreEqual(12.5, e.Elapsed, 1e-9, "elapsed stops at resolution");
        }

        [Test]
        public void ReportSucceeded_IsIdempotent_AndFinal()
        {
            var e = Running();
            e.ReportSucceeded();
            e.ReportSucceeded();
            e.ReportFailed(ObjectiveFailReason.TimeExpired);
            Assert.AreEqual(ObjectiveStatus.Succeeded, e.Status, "a later failure can't overturn a success");
            Assert.AreEqual(ObjectiveFailReason.None, e.FailReason);
            Assert.AreEqual(1, e.Progress01, 1e-9);
        }

        [Test]
        public void ReportFailed_IsIdempotent_KeepsFirstReason()
        {
            var e = Running();
            e.ReportFailed(ObjectiveFailReason.TimeExpired);
            e.ReportFailed(ObjectiveFailReason.PlayerDied);
            e.ReportSucceeded();
            Assert.AreEqual(ObjectiveStatus.Failed, e.Status, "a later success can't overturn a failure");
            Assert.AreEqual(ObjectiveFailReason.TimeExpired, e.FailReason);
        }

        [Test]
        public void Reports_BeforeBegin_AreIgnored()
        {
            var e = new ExternalObjectiveEvaluator(RaceSpec(), "course.race");
            e.ReportSucceeded();
            e.ReportFailed(ObjectiveFailReason.TimeExpired);
            Assert.AreEqual(ObjectiveStatus.NotStarted, e.Status, "intro / offer time can't resolve the stage");
        }

        [Test]
        public void Bonus_IsOnlyReported_NeverResolves()
        {
            var e = Running();
            e.SetBonus(true, 2m);
            Assert.AreEqual(ObjectiveStatus.Running, e.Status, "a bonus never resolves the objective");
            Assert.IsTrue(e.BonusEarned);
            Assert.AreEqual(2m, e.BonusMultiplier);
        }

        [Test]
        public void Bonus_AfterResolution_IsIgnored_AndMultiplierAtLeastOne()
        {
            var e = Running();
            e.SetBonus(true, 0.5m);
            Assert.AreEqual(1m, e.BonusMultiplier, "a multiplier below 1 counts as 1 (never reduces pay)");
            e.ReportFailed(ObjectiveFailReason.TimeExpired);
            e.SetBonus(true, 5m);
            Assert.AreEqual(1m, e.BonusMultiplier, "no bonus can be added after the result");
        }

        [Test]
        public void StatusText_SettableDuringIntroAndLive_FrozenAfterResult()
        {
            var e = new ExternalObjectiveEvaluator(RaceSpec(), "course.race");
            e.SetProgress(0, "intro line");
            Assert.AreEqual("intro line", e.StatusText);
            e.Begin();
            e.SetProgress(2, "live line");
            Assert.AreEqual("live line", e.StatusText);
            Assert.AreEqual(1, e.Progress01, 1e-9, "progress is clamped to 0..1");
            e.ReportFailed(ObjectiveFailReason.TimeExpired);
            e.SetProgress(0.1, "late");
            Assert.AreEqual("live line", e.StatusText);
        }

        [Test]
        public void ItemsAreIgnored_AndAuthoredSpecTypeUnchanged()
        {
            var e = Running();
            e.ReportItemCollected("x");
            Assert.AreEqual(ObjectiveStatus.Running, e.Status);
            Assert.AreEqual(ObjectiveType.Survival, e.Progress.Type, "the D01 enum is unchanged: the authored spec type is reported");
            Assert.AreEqual("course.race", e.RulesetId);
        }

        [Test]
        public void Unavailable_FailsWithReasonNone_AtBegin()
        {
            var e = ExternalObjectiveEvaluator.CreateUnavailable(RaceSpec(), "course.race", "missing");
            Assert.AreEqual(ObjectiveStatus.NotStarted, e.Status, "intro still shows; nothing fails before Live");
            Assert.IsTrue(e.ProviderMissing);
            e.Begin();
            Assert.AreEqual(ObjectiveStatus.Failed, e.Status, "missing provider: the stage fails at once (never a free Survival)");
            Assert.AreEqual(ObjectiveFailReason.None, e.FailReason);
            e.ReportSucceeded();
            Assert.AreEqual(ObjectiveStatus.Failed, e.Status);
        }

        [Test]
        public void NullSpec_DoesNotThrow()
        {
            var e = new ExternalObjectiveEvaluator(null, null);
            e.Begin();
            Assert.AreEqual("", e.RulesetId);
            Assert.DoesNotThrow(() => { var p = e.Progress; });
        }
    }
}
