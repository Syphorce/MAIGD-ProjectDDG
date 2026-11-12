using System.Collections;
using DeathDebt.Core.Health;
using DeathDebt.Core.MinigameContracts;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace DeathDebt.Tests
{
    /// <summary>
    /// Engineering self-checks (PlayMode, real frames so the same-step rule behaves as in play): the Contract host driven
    /// through the lifecycle the RunStateMachine uses, with the real PlayerHealth and the real motor modifier slot.
    /// Components are built in code; no scene is loaded.
    /// </summary>
    public class ContractPlayModeTests
    {
        GameObject go;
        PlayerHealth health;
        FirstPersonPlayerMotor motor;
        MinigameContractHost host;
        ExperimentTuning tuning;

        [SetUp]
        public void SetUp()
        {
            go = new GameObject("ContractTest");
            go.SetActive(false);
            health = go.AddComponent<PlayerHealth>();
            health.baseMaxHealth = 1000;
            health.invulnerabilitySeconds = 0f;
            tuning = ScriptableObject.CreateInstance<ExperimentTuning>();
            motor = go.AddComponent<FirstPersonPlayerMotor>();
            motor.tuning = tuning;
            motor.enabled = false; // no InputRouter in this fixture; the properties under test don't need Update
            host = go.AddComponent<MinigameContractHost>();
            host.health = health;
            host.player = motor;
            go.SetActive(true);
        }

        [TearDown]
        public void TearDown()
        {
            Object.Destroy(go);
            Object.Destroy(tuning);
        }

        void Offer(string id, bool confirm = true, string objective = "Survival", bool finale = false)
        {
            host.offeredIdsByMinigame = new[] { id };
            host.OnIntro(0, objective, finale);
            if (confirm) host.Confirm();
        }

        void Live(string id) { Offer(id); host.OnLive(); }

        IEnumerator Hit(int damage = 10)
        {
            yield return null; // a new frame, so the same-step rule does not merge consecutive hits
            health.ApplyDamage(damage, "test");
        }

        // ---------------- offer flow ----------------

        [Test]
        public void Offer_Confirm_Decline_NoRecord_Finale()
        {
            Offer("CC-01", confirm: false);
            Assert.AreEqual(ContractPhase.Offered, host.Phase);
            Assert.IsTrue(host.Confirm());
            Assert.AreEqual(ContractPhase.Confirmed, host.Phase);

            Offer("CC-02", confirm: false);
            Assert.IsTrue(host.Decline());
            host.OnLive();
            Assert.AreEqual(ContractOutcome.Declined, host.Freeze(true).Outcome);

            Offer("CC-01", confirm: false); // undecided at Live lapses as declined
            host.OnLive();
            Assert.AreEqual(ContractOutcome.Declined, host.Freeze(true).Outcome);

            Offer("CC-99");
            Assert.AreEqual(ContractPhase.None, host.Phase, "no such record: ordinary play");
            Assert.IsNull(host.Freeze(true));

            Offer("CC-04", finale: true);
            Assert.AreEqual(ContractPhase.None, host.Phase, "no Contract in the Finale");
            Assert.IsFalse(host.ModifierActive);
            Assert.AreEqual(0f, host.ExtraIntroSecondsFor(0, true, "Survival"));
        }

        [Test]
        public void OfferText_UsesTheSamePayoutFormula_AndStatesGoal()
        {
            Offer("CC-01", confirm: false);
            string t = host.OfferText(m => "$" + m, 15000);
            StringAssert.Contains("$30000", t, "2x TOTAL of the base payout");
            StringAssert.Contains("ACCEPT", t);
        }

        [Test]
        public void ModifierContract_WithoutPlayerReference_IsNotOffered()
        {
            host.player = null;
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("needs the player motor reference"));
            Offer("CC-04");
            Assert.AreEqual(ContractPhase.None, host.Phase);
            Assert.IsFalse(host.Confirm());
        }

        [Test]
        public void ExtraIntro_OnlyWhenAnOfferWillAppear_ExcludedObjectiveType()
        {
            host.offeredIdsByMinigame = new[] { "CC-01" };
            Assert.AreEqual(host.extraIntroSeconds, host.ExtraIntroSecondsFor(0, false, "Survival"));
            Assert.AreEqual(0f, host.ExtraIntroSecondsFor(0, true, "Survival"), "Finale");
            Assert.AreEqual(0f, host.ExtraIntroSecondsFor(5, false, "Survival"), "index beyond the list");

            string json = System.Text.Encoding.UTF8.GetString(Resources.Load<TextAsset>("MinigameContracts/CC-01").bytes)
                .Replace("\"excludedObjectiveTypes\": []", "\"excludedObjectiveTypes\": [\"Survival\"]");
            StringAssert.Contains("Survival", json);
            var rep = MinigameContractCatalog.Load(new[] { new System.Collections.Generic.KeyValuePair<string, byte[]>("CC-01x", System.Text.Encoding.UTF8.GetBytes(json)) });
            Assert.AreEqual(1, rep.Loaded.Count, string.Join("; ", rep.Rejected));
            host.SetCatalog(rep);
            Assert.AreEqual(0f, host.ExtraIntroSecondsFor(0, false, "Survival"), "excluded type: no extra time, no offer");
            Assert.AreEqual(host.extraIntroSeconds, host.ExtraIntroSecondsFor(0, false, "Collection"));
            host.OnIntro(0, "Survival", false);
            Assert.AreEqual(ContractPhase.None, host.Phase);
        }

        [Test]
        public void DisabledHost_OffersNothing()
        {
            host.offersEnabled = false;
            Offer("CC-01");
            Assert.AreEqual(ContractPhase.None, host.Phase);
        }

        // ---------------- CC-01 ----------------

        [UnityTest]
        public IEnumerator CC01_CleanSuccess_Earned()
        {
            Live("CC-01");
            yield return null;
            Assert.AreEqual(ContractOutcome.Earned, host.Freeze(true).Outcome);
        }

        [UnityTest]
        public IEnumerator CC01_DamagingHit_Forfeits_AndBaseFailureNeverEarns()
        {
            Live("CC-01");
            yield return Hit();
            Assert.AreEqual(1, host.Count);
            Assert.AreEqual(ContractOutcome.Forfeited, host.Freeze(true).Outcome);
            host.OnIntro(0, "Survival", false);
            Live("CC-01");
            Assert.AreEqual(ContractOutcome.Forfeited, host.Freeze(false).Outcome, "clean but base failed = no bonus");
        }

        [UnityTest]
        public IEnumerator CC01_GuardAbsorb_DoesNotCount()
        {
            health.AddGuardCharge();
            Live("CC-01");
            yield return null;
            var r = health.ApplyDamage(10, "t");
            Assert.AreEqual(HitOutcome.AbsorbedByGuard, r.outcome);
            Assert.AreEqual(0, host.Count);
            Assert.AreEqual(ContractOutcome.Earned, host.Freeze(true).Outcome);
        }

        [UnityTest]
        public IEnumerator CC01_PenaltyAndPostFreezeDamage_DoNotCount_AndResetOnNextIntro()
        {
            Live("CC-01");
            yield return null;
            health.ApplyPenaltyDamage(10, "penalty");
            Assert.AreEqual(0, host.Count, "Penalty source is excluded");
            var res = host.Freeze(true);
            Assert.AreEqual(ContractOutcome.Earned, res.Outcome);
            yield return Hit(20); // post-resolution damage
            Assert.AreEqual(ContractOutcome.Earned, host.Freeze(true).Outcome, "frozen: later damage cannot change it");
            Assert.AreEqual(ContractOutcome.Earned, host.LastResult.Outcome);
            host.OnIntro(0, "Survival", false);
            Assert.AreEqual(ContractPhase.Offered, host.Phase);
            Assert.AreEqual(0, host.Count);
            Assert.IsNull(host.LastResult, "reset: nothing stale from the previous minigame");
        }

        [UnityTest]
        public IEnumerator HitsBeforeLive_AreNotCounted()
        {
            Offer("CC-02");
            yield return Hit();
            Assert.AreEqual(0, host.Count);
            host.OnLive();
            Assert.AreEqual(0, host.Count);
        }

        // ---------------- CC-02 ----------------

        [UnityTest]
        public IEnumerator CC02_FourFiveSix_ExactlyFiveEarns_NotEarlyAndSixthForfeits()
        {
            Live("CC-02");
            for (int i = 0; i < 4; i++) yield return Hit();
            Assert.AreEqual(4, host.Count);
            Assert.AreEqual(ContractOutcome.Forfeited, host.Freeze(true).Outcome, "four hits is not five");

            Live("CC-02"); // new minigame (OnIntro resets inside Offer)
            for (int i = 0; i < 5; i++) yield return Hit();
            Assert.AreEqual(ContractOutcome.Pending, host.CurrentOutcome, "no award on the fifth hit before the outcome");
            Assert.IsFalse(health.IsDefeated, "Contract state never harms the player or the minigame");
            Assert.AreEqual(ContractOutcome.Earned, host.Freeze(true).Outcome);

            Live("CC-02");
            for (int i = 0; i < 6; i++) yield return Hit();
            Assert.AreEqual(ContractOutcome.Forfeited, host.Freeze(true).Outcome, "a sixth hit forfeits");
        }

        [UnityTest]
        public IEnumerator CC02_GuardAbsorbsCount_SameStepUpgradeIsOneContact()
        {
            health.AddGuardCharge(); health.AddGuardCharge();
            Live("CC-02");
            yield return Hit(); yield return Hit(); // two Guard absorbs
            Assert.AreEqual(2, host.Count);
            yield return Hit(); yield return Hit(); yield return Hit();
            Assert.AreEqual(5, host.Count, "Guard absorbs plus damaging hits");

            yield return null;
            health.ApplyDamage(10, "a");
            var up = health.ApplyDamage(40, "b"); // same frame: a stronger contact upgrades the first
            Assert.AreEqual(HitOutcome.UpgradedSameStep, up.outcome);
            Assert.AreEqual(6, host.Count, "the upgrade is the same contact, not a new hit instance");
            Assert.AreEqual(ContractOutcome.Forfeited, host.Freeze(true).Outcome);
        }

        [UnityTest]
        public IEnumerator CC02_IgnoredContactsDoNotCount()
        {
            health.invulnerabilitySeconds = 100f;
            health.ResetForAttempt();
            Live("CC-02");
            yield return Hit();
            Assert.AreEqual(1, host.Count);
            yield return Hit();
            yield return Hit();
            Assert.AreEqual(1, host.Count, "IgnoredInvulnerable contacts are not hit instances");
        }

        [UnityTest]
        public IEnumerator CC02_OrdinaryDeath_Cancels_ModifierRemoved_NoResult()
        {
            health.baseMaxHealth = 30; health.ResetForAttempt();
            Live("CC-02");
            yield return null;
            var died = health.ApplyDamage(500, "lethal");
            Assert.IsTrue(died.died);
            Assert.IsTrue(health.IsDefeated);
            host.Cancel(ContractModifierExit.Defeat); // what RunStateMachine.OnDefeated does
            Assert.AreEqual(ContractPhase.None, host.Phase);
            Assert.IsNull(host.Freeze(false), "a cancelled Contract produces no result and no payout");
        }

        // ---------------- CC-04 ----------------

        [Test]
        public void CC04_Confirm_ReducesSpeedAndJumpHeight_ThroughAllExits()
        {
            float speed = motor.EffectiveMoveSpeed, height = motor.EffectiveJumpHeight;
            motor.speedMultiplier = 1.2f; motor.permanentSpeedMultiplier = 1.1f;
            float buffed = motor.EffectiveMoveSpeed;

            Offer("CC-04");
            Assert.IsTrue(host.ModifierActive);
            Assert.AreEqual(buffed * 0.9f, motor.EffectiveMoveSpeed, 1e-4f);
            Assert.AreEqual(height * 0.9f, motor.EffectiveJumpHeight, 1e-3f);
            Assert.IsFalse(host.Confirm(), "already confirmed: no second activation, no stacking");
            Assert.AreEqual(buffed * 0.9f, motor.EffectiveMoveSpeed, 1e-4f);
            host.OnLive();
            Assert.AreEqual(buffed * 0.9f, motor.EffectiveMoveSpeed, 1e-4f, "still one penalty after Live starts");

            var res = host.Freeze(true);
            Assert.AreEqual(ContractOutcome.Earned, res.Outcome, "modifier-only Contract: earned by base success");
            Assert.AreEqual(buffed, motor.EffectiveMoveSpeed, 1e-4f, "removed at resolve; the positive buffs remain");
            Assert.AreEqual(height, motor.EffectiveJumpHeight, 1e-3f);

            foreach (var exit in new[] { ContractModifierExit.Defeat, ContractModifierExit.Restart, ContractModifierExit.PathExit, ContractModifierExit.Cancellation })
            {
                Offer("CC-04");
                Assert.IsTrue(host.ModifierActive, exit.ToString());
                host.Cancel(exit);
                Assert.IsFalse(host.ModifierActive, exit.ToString());
                Assert.AreEqual(buffed, motor.EffectiveMoveSpeed, 1e-4f, exit.ToString());
            }

            Offer("CC-04");
            Offer("CC-01"); // the next minigame's Intro clears a leftover Contract
            Assert.IsFalse(host.ModifierActive);

            Offer("CC-04", confirm: false);
            host.Decline();
            Assert.IsFalse(host.ModifierActive, "declined: no modifier");
            Assert.AreEqual(speed * 1.2f * 1.1f, motor.EffectiveMoveSpeed, 1e-4f);
        }

        [Test]
        public void CC04_FailedBase_StillRemovesModifier_ForfeitsBonusOnly()
        {
            Live("CC-04");
            var res = host.Freeze(false);
            Assert.AreEqual(ContractOutcome.Forfeited, res.Outcome);
            Assert.IsFalse(res.AffectsBaseObjective);
            Assert.IsFalse(host.ModifierActive);
        }
    }
}
