using System.Collections.Generic;
using System.IO;
using DeathDebt.Core.Health;
using DeathDebt.Core.MinigameContracts;
using NUnit.Framework;
using UnityEngine;

namespace DeathDebt.Tests.Integ003
{
    /// <summary>
    /// TNC-INTEG-003 F04 (VS24-17, PP26-07, VS24-10, VS24-11, HCD H16) Engineering EditMode tests, derived from the order's
    /// acceptance text: the offer waits with no input (when opted in) and lapses as before when not; one offer yields one
    /// decision; the deciding press is consumed (arm delay + held key); the tracker wording ACTIVE / ON TARGET / FAILED /
    /// EARNED (never EARNED before resolution); no phantom progress after cancel / restart. Pure logic plus a bare
    /// MinigameContractHost component (no scene, no frames, no input devices). Not QA tests.
    /// </summary>
    public class ContractOfferWaitTests
    {
        const string Dir = "Assets/DeathDebt/Resources/MinigameContracts/";
        readonly List<GameObject> spawned = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (var go in spawned) if (go != null) Object.DestroyImmediate(go);
            spawned.Clear();
        }

        static KeyValuePair<string, byte[]> Record(string id) => new KeyValuePair<string, byte[]>(id, File.ReadAllBytes(Dir + id + ".json"));

        MinigameContractHost NewHost(bool wait, params string[] ids)
        {
            var go = new GameObject("ContractHost_Integ003_Test");
            spawned.Add(go);
            var host = go.AddComponent<MinigameContractHost>();
            host.SetCatalog(MinigameContractCatalog.Load(new[] { Record("CC-01"), Record("CC-02") }));
            host.offeredIdsByMinigame = ids;
            host.waitForDecision = wait;
            return host;
        }

        static double Now => Time.unscaledTimeAsDouble;
        static HitResult Applied(int dmg = 10) => new HitResult { outcome = HitOutcome.Applied, damageApplied = dmg };

        // ---------------- offer waits (ON) / lapses (OFF) ----------------

        [Test]
        public void WaitOn_UndecidedOffer_HoldsIntro_ForAnyLengthOfTime()
        {
            var host = NewHost(true, "CC-02");
            host.OnIntro(0, "Collection", false);
            Assert.AreEqual(ContractPhase.Offered, host.Phase);
            double t = Now;
            foreach (double later in new[] { 0.0, 1.0, 7.0, 60.0, 3600.0, 1e6 })
                Assert.IsTrue(host.HoldsIntro(t + later), $"offer must still hold the Intro {later} s later with no input");
            Assert.AreEqual(ContractPhase.Offered, host.Phase, "no timed dismissal: still undecided");
            Assert.AreEqual(ContractDecision.None, host.LastDecision);
        }

        [Test]
        public void WaitOn_NoExtraIntroSeconds_TheHoldReplacesTheReadingTime()
        {
            var on = NewHost(true, "CC-02");
            var off = NewHost(false, "CC-02");
            Assert.AreEqual(0f, on.ExtraIntroSecondsFor(0, false, "Collection"));
            Assert.AreEqual(off.extraIntroSeconds, off.ExtraIntroSecondsFor(0, false, "Collection"), "OFF keeps today's reading time");
        }

        [Test]
        public void WaitOff_DefaultBehaviour_NeverHolds_AndUndecidedOfferLapsesAsDeclinedAtLive()
        {
            var host = NewHost(false, "CC-02");
            var fresh = new GameObject("ContractHost_Integ003_Default");
            spawned.Add(fresh);
            Assert.IsFalse(fresh.AddComponent<MinigameContractHost>().waitForDecision, "default must be OFF (approved behaviour)");
            host.OnIntro(0, "Collection", false);
            Assert.IsFalse(host.HoldsIntro(Now), "OFF: the Intro countdown is never held");
            Assert.IsFalse(host.HoldsIntro(Now + 1e6));
            host.OnLive();
            Assert.AreEqual(ContractPhase.Declined, host.Phase);
            Assert.AreEqual(ContractOutcome.Declined, host.Freeze(true).Outcome, "lapsed offer = declined, normal payout");
        }

        [Test]
        public void WaitOn_ForcedLive_StillLapsesAsDeclined_NeverAsConsent()
        {
            var host = NewHost(true, "CC-02");
            host.OnIntro(0, "Collection", false);
            host.OnLive(); // tools/tests forcing Live: no consent is ever inferred
            Assert.AreEqual(ContractPhase.Declined, host.Phase);
            Assert.IsFalse(host.HoldsIntro(Now + 10));
        }

        [Test]
        public void Finale_IsNeverOffered_SoNothingHolds()
        {
            var host = NewHost(true, "CC-02");
            host.OnIntro(0, "Collection", true);
            Assert.AreEqual(ContractPhase.None, host.Phase);
            Assert.IsFalse(host.HoldsIntro(Now));
        }

        // ---------------- one decision, consumed press, arm delay ----------------

        [Test]
        public void DoubleConfirm_CountsOnce_AndADeclineAfterConfirmIsRefused()
        {
            var host = NewHost(true, "CC-02");
            host.OnIntro(0, "Collection", false);
            int changes = 0;
            host.Changed += () => changes++;
            Assert.IsTrue(host.Confirm());
            Assert.IsFalse(host.Confirm(), "second confirm must not count");
            Assert.IsFalse(host.Decline(), "decline after confirm must not count");
            Assert.AreEqual(1, changes, "exactly one decision event");
            Assert.AreEqual(ContractPhase.Confirmed, host.Phase);
            Assert.AreEqual(ContractDecision.Accepted, host.LastDecision);
        }

        [Test]
        public void WaitOn_AfterDecision_IntroHoldsForTheArmDelay_ThenResumes()
        {
            var host = NewHost(true, "CC-02");
            host.OnIntro(0, "Collection", false);
            host.Decline();
            double t = Now;
            Assert.IsTrue(host.HoldsIntro(t), "still armed: the deciding press must not reach crouch / the countdown");
            Assert.IsFalse(host.HoldsIntro(t + host.decisionArmSeconds + 0.05), "API decision has no held control: resumes after the arm delay");
        }

        [Test]
        public void Gate_ArmDelay_IsAtLeast035s_AndClamped()
        {
            Assert.AreEqual(0.35, new ContractOfferGate(0.1).ArmSeconds, 1e-9);
            Assert.AreEqual(0.35, new ContractOfferGate(double.NaN).ArmSeconds, 1e-9);
            Assert.AreEqual(0.5, new ContractOfferGate(0.5).ArmSeconds, 1e-9);
            var g = new ContractOfferGate(0.35);
            g.Open(100);
            Assert.IsTrue(g.Decide(ContractDecision.Accepted, 200));
            Assert.IsTrue(g.HoldsIntro(200.0, false));
            Assert.IsTrue(g.HoldsIntro(200.34, false));
            Assert.IsFalse(g.HoldsIntro(200.35, false));
        }

        [Test]
        public void Gate_PressesRightAfterOpen_OrAfterPause_DoNotDecide()
        {
            var g = new ContractOfferGate(0.35);
            g.Open(10);
            Assert.IsFalse(g.CanDecideFromInput(10.0), "a press carried over from the previous screen can't decide");
            Assert.IsFalse(g.CanDecideFromInput(10.3));
            Assert.IsTrue(g.CanDecideFromInput(10.35));
            g.InputUnavailable(20); // pause menu / narrative beat open
            Assert.IsFalse(g.CanDecideFromInput(20.2), "returning from pause re-arms");
            Assert.IsTrue(g.CanDecideFromInput(20.35));
            Assert.IsTrue(g.IsOpen, "still undecided: waiting is indefinite");
        }

        [Test]
        public void Gate_HeldDecidingKey_CannotDecideTwice_NorSkipAhead_UntilReleased()
        {
            var g = new ContractOfferGate(0.35);
            g.Open(0);
            Assert.IsTrue(g.Decide(ContractDecision.Declined, 1));
            Assert.IsFalse(g.CanDecideFromInput(5), "a closed offer takes no further presses");
            Assert.IsFalse(g.Decide(ContractDecision.Accepted, 2), "held key / second press is refused");
            Assert.AreEqual(ContractDecision.Declined, g.Decision);
            Assert.IsTrue(g.HoldsIntro(3, true), "key still held past the arm delay: hold (press consumed)");
            Assert.IsTrue(g.HoldsIntro(60, true));
            Assert.IsFalse(g.HoldsIntro(60.1, false), "released: Intro resumes");
            Assert.IsFalse(g.HoldsIntro(61, true), "a new deliberate press after release does not re-hold");
        }

        [Test]
        public void Gate_ClearedOnCancel_HoldsNothing()
        {
            var g = new ContractOfferGate();
            g.Open(0);
            g.Clear();
            Assert.IsFalse(g.IsOpen);
            Assert.IsFalse(g.HoldsIntro(0.1, true));
            Assert.IsFalse(g.CanDecideFromInput(10));
        }

        // ---------------- tracker wording ----------------

        [Test]
        public void Wording_MapsEachState()
        {
            Assert.AreEqual("ACTIVE", ContractTrackerRules.Wording(ContractTrackerState.Active));
            Assert.AreEqual("ON TARGET", ContractTrackerRules.Wording(ContractTrackerState.OnTarget));
            Assert.AreEqual("FAILED", ContractTrackerRules.Wording(ContractTrackerState.Failed));
            Assert.AreEqual("EARNED", ContractTrackerRules.Wording(ContractTrackerState.Earned));
            Assert.AreEqual("", ContractTrackerRules.Wording(ContractTrackerState.Hidden));
        }

        [Test]
        public void TrackerState_CountTargetMetBeforeResolution_IsOnTarget_NeverEarned()
        {
            var t = new MinigameContractTracker(MinigameContractDefinition.FiveForTheCameras());
            Assert.IsTrue(t.Offer("Collection", false));
            Assert.IsTrue(t.Confirm());
            t.BeginLive();
            Assert.AreEqual(ContractTrackerState.Active, State(t, ContractMetric.HitInstances, 5));
            for (int i = 0; i < 5; i++) t.OnHitResult(Applied(), HitSource.Hazard);
            Assert.AreEqual(ContractTrackerState.OnTarget, State(t, ContractMetric.HitInstances, 5));
            Assert.AreNotEqual("EARNED", ContractTrackerRules.Wording(State(t, ContractMetric.HitInstances, 5)));
            t.Freeze(true);
            Assert.AreEqual(ContractTrackerState.Earned, State(t, ContractMetric.HitInstances, 5), "EARNED only after resolution");
        }

        [Test]
        public void TrackerState_OverTarget_IsFailed_AndFailedBaseObjective_IsFailedNotEarned()
        {
            var t = new MinigameContractTracker(MinigameContractDefinition.FiveForTheCameras());
            t.Offer("Collection", false); t.Confirm(); t.BeginLive();
            for (int i = 0; i < 6; i++) t.OnHitResult(Applied(), HitSource.Hazard);
            Assert.AreEqual(ContractTrackerState.Failed, State(t, ContractMetric.HitInstances, 5));

            var u = new MinigameContractTracker(MinigameContractDefinition.FiveForTheCameras());
            u.Offer("Collection", false); u.Confirm(); u.BeginLive();
            for (int i = 0; i < 5; i++) u.OnHitResult(Applied(), HitSource.Hazard);
            u.Freeze(false); // base objective failed
            Assert.AreEqual(ContractTrackerState.Failed, State(u, ContractMetric.HitInstances, 5), "no bonus on a failed base objective");
        }

        [Test]
        public void TrackerState_CleanTake_OnTargetUntilDamage_ThenFailed()
        {
            var t = new MinigameContractTracker(MinigameContractDefinition.CleanTake());
            t.Offer("Survival", false); t.Confirm(); t.BeginLive();
            Assert.AreEqual(ContractTrackerState.OnTarget, State(t, ContractMetric.HealthLossEvents, 0));
            t.OnHitResult(Applied(), HitSource.Penalty); // penalty damage is not counted
            Assert.AreEqual(ContractTrackerState.OnTarget, State(t, ContractMetric.HealthLossEvents, 0));
            t.OnHitResult(Applied(), HitSource.Hazard);
            Assert.AreEqual(ContractTrackerState.Failed, State(t, ContractMetric.HealthLossEvents, 0));
        }

        [Test]
        public void TrackerState_NoMetricContract_IsActiveUntilResolved_AndOfferPhasesAreHidden()
        {
            Assert.AreEqual(ContractTrackerState.Active, ContractTrackerRules.StateOf(ContractPhase.Live, ContractOutcome.Pending, ContractMetric.None, 0, 0));
            foreach (var p in new[] { ContractPhase.None, ContractPhase.Offered, ContractPhase.Confirmed, ContractPhase.Declined })
                Assert.AreEqual(ContractTrackerState.Hidden, ContractTrackerRules.StateOf(p, ContractOutcome.Pending, ContractMetric.HitInstances, 5, 5), p.ToString());
            Assert.AreEqual(ContractTrackerState.Hidden, ContractTrackerRules.StateOf(ContractPhase.Frozen, ContractOutcome.Declined, ContractMetric.HitInstances, 0, 5));
        }

        static ContractTrackerState State(MinigameContractTracker t, ContractMetric m, int target)
            => ContractTrackerRules.StateOf(t.Phase, t.CurrentOutcome, m, t.Count, target);

        // ---------------- expansion events ----------------

        [Test]
        public void Model_ExpandsBrieflyOnAcceptedOnTargetFailedCompleted()
        {
            var m = new ContractTrackerModel(2.5);
            Assert.AreEqual(ContractTrackerEvent.Accepted, m.Observe(ContractTrackerState.Active, 10));
            Assert.IsTrue(m.IsExpanded(12.4));
            Assert.IsFalse(m.IsExpanded(12.6));
            Assert.AreEqual(ContractTrackerEvent.None, m.Observe(ContractTrackerState.Active, 13), "unchanged state raises nothing");
            Assert.AreEqual(ContractTrackerEvent.OnTarget, m.Observe(ContractTrackerState.OnTarget, 20));
            Assert.IsTrue(m.IsExpanded(21));
            Assert.AreEqual(ContractTrackerEvent.Completed, m.Observe(ContractTrackerState.Earned, 30));
            Assert.AreEqual(ContractTrackerEvent.Failed, new ContractTrackerModel().Observe(ContractTrackerState.Failed, 0));
            foreach (ContractTrackerEvent e in new[] { ContractTrackerEvent.Accepted, ContractTrackerEvent.OnTarget, ContractTrackerEvent.Failed, ContractTrackerEvent.Completed })
                Assert.IsNotEmpty(ContractTrackerRules.DetailFor(e), e.ToString());
        }

        // ---------------- no phantom progress ----------------

        [Test]
        public void Model_GoingHidden_ClearsEventAndExpansion()
        {
            var m = new ContractTrackerModel(2.5);
            m.Observe(ContractTrackerState.Failed, 0);
            m.Observe(ContractTrackerState.Hidden, 0.5);
            Assert.AreEqual(ContractTrackerEvent.None, m.LastEvent);
            Assert.IsFalse(m.IsExpanded(0.6));
            Assert.AreEqual(ContractTrackerEvent.Accepted, m.Observe(ContractTrackerState.Active, 1), "next minigame starts fresh");
        }

        [Test]
        public void Host_CancelOrRestart_LeavesNoPhantomProgress_AndNextOfferStartsClean()
        {
            var host = NewHost(true, "CC-02", "CC-02");
            host.OnIntro(0, "Collection", false);
            host.Confirm();
            host.OnLive();
            Assert.AreEqual(ContractTrackerState.Active, host.TrackerState);
            host.Cancel(ContractModifierExit.Restart);
            Assert.AreEqual(ContractPhase.None, host.Phase);
            Assert.AreEqual(0, host.Count);
            Assert.IsNull(host.Current);
            Assert.AreEqual(ContractTrackerState.Hidden, host.TrackerState);
            Assert.IsFalse(host.HoldsIntro(Now));
            Assert.AreEqual(ContractDecision.None, host.LastDecision);

            host.OnIntro(1, "Collection", false);
            Assert.AreEqual(ContractPhase.Offered, host.Phase, "a fresh, undecided offer");
            Assert.AreEqual(ContractDecision.None, host.LastDecision, "the previous decision does not carry over");
            Assert.IsTrue(host.HoldsIntro(Now));
            Assert.AreEqual(0, host.Count);
        }

        [Test]
        public void Tracker_ResetAfterHits_ReturnsToZero()
        {
            var t = new MinigameContractTracker(MinigameContractDefinition.FiveForTheCameras());
            t.Offer("Collection", false); t.Confirm(); t.BeginLive();
            for (int i = 0; i < 3; i++) t.OnHitResult(Applied(), HitSource.Hazard);
            t.Reset();
            Assert.AreEqual(0, t.Count);
            Assert.AreEqual(ContractPhase.None, t.Phase);
            Assert.AreEqual(ContractTrackerState.Hidden, State(t, ContractMetric.HitInstances, 5));
        }
    }
}
