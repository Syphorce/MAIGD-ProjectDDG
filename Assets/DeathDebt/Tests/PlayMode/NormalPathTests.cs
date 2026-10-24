using System;
using System.Collections;
using System.Collections.Generic;
using DeathDebt.Core.Economy;
using DeathDebt.Core.Objectives;
using DeathDebt.Core.Run;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace DeathDebt.Tests
{
    /// <summary>
    /// G2 first integrated loop in the real arena (Engineering tests): the scene's normal path with its four minigames,
    /// shortened in memory (time limits, zone seconds, intro/resolve pacing) so a whole run takes seconds. Objectives are
    /// completed by moving the player onto real objective items and zones; nothing in the run is forced.
    /// </summary>
    public class NormalPathTests
    {
        RunStateMachine run;
        PlayerHealth health;
        FirstPersonPlayerMotor player;
        CardSelectionController cards;
        HazardRegistry registry;
        Transform spawn;
        DeathDebtLevelDefinition[] sources;

        [TearDown]
        public void TearDown() => Time.timeScale = 1f;

        IEnumerator Load(Func<DeathDebtLevelDefinition[], IEnumerable<DeathDebtLevelDefinition>> pick = null, float limit = 1.5f)
        {
            yield return SceneManager.LoadSceneAsync("Exp1B_Arena", LoadSceneMode.Single);
            run = UnityEngine.Object.FindFirstObjectByType<RunStateMachine>();
            health = UnityEngine.Object.FindFirstObjectByType<PlayerHealth>();
            player = UnityEngine.Object.FindFirstObjectByType<FirstPersonPlayerMotor>();
            cards = UnityEngine.Object.FindFirstObjectByType<CardSelectionController>();
            registry = UnityEngine.Object.FindFirstObjectByType<HazardRegistry>();
            spawn = UnityEngine.Object.FindFirstObjectByType<RestartController>().spawnPoint;
            var comfort = UnityEngine.Object.FindFirstObjectByType<ComfortSettingsService>();
            comfort.persist = false;
            comfort.Load();
            UnityEngine.Object.FindFirstObjectByType<HazardQASpawner>().enabled = false;
            health.Invulnerable = true; // hazards fly but can't decide these tests; penalties still apply
            for (int i = 0; i < 3; i++) yield return null;

            Assert.IsNotNull(run.path, "Exp1B_Arena must carry the G2 normal path");
            sources = run.path.minigames.ToArray();
            var b = UnityEngine.Object.Instantiate(run.path.balance);
            b.introSeconds = 0.1f;
            b.resolveSeconds = 0.1f;
            b.modalInputArmSeconds = 0.05f;
            b.resultHoldSeconds = 0.05f;
            var p = ScriptableObject.CreateInstance<NormalPathDefinition>();
            p.balance = b;
            foreach (var m in pick != null ? pick(sources) : sources) p.minigames.Add(Short(m, limit));
            run.path = p;
            run.ApplySource();
            yield return null;
        }

        static DeathDebtLevelDefinition Short(DeathDebtLevelDefinition src, float limit)
        {
            var l = UnityEngine.Object.Instantiate(src);
            l.objective.timeLimitSeconds = limit;
            l.objective.requiredSeconds = 0.5f;
            // G4: a Survival part of a (sequential) Combination gets a short time of its own, not the whole limit.
            foreach (var c in l.objective.components)
            {
                c.timeLimitSeconds = c.type == DeathDebt.Core.Objectives.ObjectiveType.Survival ? 0.5f : 0f;
                c.requiredSeconds = 0.5f;
            }
            return l;
        }

        static IEnumerator Until(Func<bool> condition, float timeout, string what)
        {
            float t = 0f;
            while (!condition() && t < timeout) { t += Time.unscaledDeltaTime; yield return null; }
            Assert.IsTrue(condition(), "Timed out: " + what);
        }

        IEnumerator BeginRun()
        {
            Assert.AreEqual(RunState.Ready, run.State);
            Assert.IsTrue(run.IsPathMode);
            run.BeginTrial();
            Assert.AreEqual(RunState.Intro, run.State);
            yield return Until(() => run.State == RunState.Wave, 15f, "intro → live");
        }

        IEnumerator Visit(Vector2 xz)
        {
            player.Teleport(new Vector3(xz.x, spawn.position.y, xz.y), 0f);
            yield return null;
            yield return null;
        }

        /// <summary>Plays the current minigame to success by moving onto its items and zones.</summary>
        IEnumerator Win()
        {
            Assert.AreEqual(RunState.Wave, run.State);
            var lv = run.CurrentMinigame;
            var zone = lv.markers.Find(m => m.kind == ObjectiveMarkerKind.ControlZone);
            // Repeat the round: a sequential Combination (G4) only counts items once its Collection part is running.
            for (float t = 0f; run.State == RunState.Wave && t < 15f; t += Time.unscaledDeltaTime)
            {
                foreach (var m in lv.markers)
                    if (m.kind == ObjectiveMarkerKind.CollectItem && run.State == RunState.Wave) yield return Visit(m.position);
                if (zone != null && run.State == RunState.Wave) yield return Visit(zone.position);
                for (int i = 0; i < 20 && run.State == RunState.Wave; i++) yield return null;
            }
            yield return Until(() => run.State != RunState.Wave, 15f, "objective resolves");
            Assert.IsTrue(run.Session.LastResolution.Success, $"'{lv.displayName}' should succeed");
        }

        IEnumerator ToIntermission()
        {
            yield return Until(() => run.State == RunState.Intermission, 15f, "resolve → intermission");
            yield return new WaitForSecondsRealtime(0.1f); // past the input arm delay
        }

        [UnityTest]
        public IEnumerator FullPath_AllFourTypes_BanksOnce_AndSealsHealth()
        {
            yield return Load();
            var types = new List<ObjectiveType>();
            foreach (var m in run.path.minigames) types.Add(m.objective.type);
            CollectionAssert.AreEquivalent(new[] { ObjectiveType.Survival, ObjectiveType.Collection, ObjectiveType.AreaControl, ObjectiveType.Combination }, types);

            yield return BeginRun();
            long payouts = 0, deductions = 0;
            for (int i = 0; i < run.MinigameCount; i++)
            {
                yield return Win();
                var r = run.Session.LastResolution;
                Assert.AreEqual(Math.Min(r.Payout, (long)Math.Floor(r.Payout * 0.05m)), r.Deduction, "deduction = floor(5%)");
                Assert.AreEqual(r.Payout - r.Deduction, r.CashToCarried);
                payouts += r.Payout;
                deductions += r.Deduction;
                if (i < run.MinigameCount - 1)
                {
                    yield return ToIntermission();
                    Assert.AreEqual(0f, Time.timeScale, "intermission freezes the world");
                    Assert.AreEqual(0, registry.CountLive(), "hazards cleared");
                    Assert.IsTrue(run.SaveCash().IsApplied);
                    Assert.IsTrue(run.ContinueRun());
                    yield return Until(() => run.State == RunState.Wave, 15f, "next live");
                }
            }
            yield return Until(() => run.State == RunState.Victory, 15f, "victory result");
            var s = run.Session;
            Assert.AreEqual(RunOutcome.NormalPathVictory, s.Outcome);
            Assert.AreEqual(payouts - deductions, s.Stats.CashBanked);
            Assert.AreEqual(s.Stats.CashBanked, s.Wallet, "wallet = banked");
            Assert.AreEqual(0, s.CarriedCash);
            Assert.AreEqual(1000000 - deductions, s.Debt);
            Assert.Greater(health.Current, 0, "never 0 Health on the victory screen");

            int hp = health.Current;
            health.ApplyDamage(999, "late");
            health.ApplyPenaltyDamage(999, "late penalty");
            Assert.AreEqual(hp, health.Current, "nothing changes Health after the outcome");
            Assert.IsNull(s.PlayerDied("late"), "no second terminal commit");
            Assert.AreEqual(RunState.Victory, run.State);
        }

        [UnityTest]
        public IEnumerator CollectionFailure_ZeroCash_Costs10PercentMaxHealth_ThenCashCoversPenalty()
        {
            // Collection first: carried cash is $0 when it fails.
            yield return Load(src => new[] { src[1], src[0], src[1] });
            yield return BeginRun();
            yield return Until(() => run.State != RunState.Wave, 15f, "time runs out");
            var r = run.Session.LastResolution;
            Assert.IsFalse(r.Success);
            Assert.AreEqual(0, r.CashTaken);
            Assert.AreEqual(10, r.HealthPenalty.Damage, "ceil(10% of 100)");
            Assert.AreEqual(90, health.Current);
            Assert.AreEqual(1, run.Session.Stats.ObjectivesFailed);

            yield return ToIntermission();
            Assert.IsTrue(run.SaveCash().IsApplied);
            Assert.IsTrue(run.ContinueRun());
            yield return Until(() => run.State == RunState.Wave, 15f, "survival live");
            yield return Win(); // $15,000 → $14,250 carried
            yield return ToIntermission();
            Assert.IsTrue(run.SaveCash().IsApplied);
            Assert.IsTrue(run.ContinueRun());
            yield return Until(() => run.State == RunState.Wave, 15f, "collection live");
            yield return Until(() => run.State != RunState.Wave, 15f, "time runs out");

            // Penalty $10,000 with $14,250 → fully paid; no Health.
            r = run.Session.LastResolution;
            Assert.AreEqual(10000, r.CashTaken);
            Assert.IsNull(r.HealthPenalty);
            Assert.AreEqual(90, health.Current);
        }

        /// <summary>G5-D01: after the primary choice, an unaffordable Heal must not hold focus (Enter / South would submit the
        /// rejected Heal instead of CONTINUE); an affordable one still does (G3_UX_Spec §9.1 "if usable").</summary>
        [UnityTest]
        public IEnumerator IntermissionFocus_AfterChoice_SkipsUnaffordableHeal()
        {
            yield return Load(src => new[] { src[1], src[0], src[1] });
            yield return BeginRun();
            yield return Until(() => run.State != RunState.Wave, 15f, "time runs out");
            yield return ToIntermission();
            Assert.Less(health.Current, health.Max, "the $0 failure costs Health, so Heal is enabled");
            Assert.Less(run.Session.CarriedCash, run.Session.HealPrice, "but it is unaffordable");
            Assert.IsTrue(run.SaveCash().IsApplied);
            for (int i = 0; i < 3; i++) yield return null;
            var root = UnityEngine.Object.FindFirstObjectByType<LoopHudView>().GetComponent<UnityEngine.UIElements.UIDocument>().rootVisualElement;
            var focused = root.panel.focusController.focusedElement as UnityEngine.UIElements.VisualElement;
            Assert.AreEqual("continue-button", focused?.name, "focus after SAVE with an unaffordable Heal");
        }

        [UnityTest]
        public IEnumerator FatalPenalty_OnLastMinigame_IsDeath_NotVictory()
        {
            yield return Load(src => new[] { src[1] });
            yield return BeginRun();
            health.ApplyDamage(95, "setup"); // 5 HP left; the $0-cash penalty is 10 HP
            yield return Until(() => run.State != RunState.Wave, 15f, "time runs out");
            yield return null;
            Assert.AreEqual(RunState.Defeat, run.State);
            Assert.AreEqual(RunOutcome.Death, run.Session.Outcome);
            Assert.AreEqual(0, health.Current);
            Assert.AreEqual(0, run.Session.Wallet, "no bank");
            StringAssert.Contains("Objective penalty", run.Session.CauseOfDeath);
        }

        [UnityTest]
        public IEnumerator DeathInLive_ForfeitsCash_KeepsDebtPayments_RestartResets()
        {
            yield return Load();
            yield return BeginRun();
            yield return Win();
            yield return ToIntermission();
            long carried = run.Session.CarriedCash;
            long debtAfterPayout = run.Session.Debt;
            Assert.IsTrue(run.Repay(IntermissionAction.RepayHalf).IsApplied);
            long luck = run.Session.EffectiveLuck;
            long debtAfterRepay = run.Session.Debt;
            Assert.Less(debtAfterRepay, debtAfterPayout);
            Assert.IsTrue(run.ContinueRun());
            yield return Until(() => run.State == RunState.Wave, 15f, "live");

            health.ApplyDamage(1000, "Test hazard");
            Assert.AreEqual(RunState.Defeat, run.State);
            Assert.AreEqual(carried - (debtAfterPayout - debtAfterRepay), run.Session.Stats.CashForfeited);
            Assert.AreEqual(debtAfterRepay, run.Session.Debt, "debt payments survive death");
            Assert.AreEqual(0, run.Session.Wallet);
            Assert.GreaterOrEqual(luck, 0);

            yield return new WaitForSecondsRealtime(0.1f);
            run.Retry();
            Assert.AreEqual(RunState.Ready, run.State);
            Assert.AreEqual(health.Max, health.Current, "new run at full Health");
            yield return BeginRun();
            Assert.AreEqual(0, run.Session.CarriedCash);
            Assert.AreEqual(0, run.Session.EffectiveLuck, "run Luck reset");
            Assert.AreEqual(debtAfterRepay, run.Session.Debt, "committed debt kept across runs");
        }

        [UnityTest]
        public IEnumerator Intermission_OneChoice_HealOnce_BuyAppliesCard_ArmDelayBlocksBufferedInput()
        {
            yield return Load(src => new[] { src[0], src[0], src[0] });
            run.BalanceSettings.modalInputArmSeconds = 0.5f; // wide enough that a slow Editor frame can't skip it
            yield return BeginRun();
            health.Invulnerable = false;
            health.ApplyDamage(40, "setup");
            health.Invulnerable = true;
            yield return Win();
            yield return Until(() => run.State == RunState.Intermission, 15f, "intermission");
            Assert.IsNull(run.SaveCash(), "a request in the arm window is ignored");
            Assert.AreEqual(PrimaryChoice.None, run.Session.Choice);
            yield return new WaitForSecondsRealtime(0.6f);

            Assert.AreEqual(2, run.Offers.Count, "two offers");
            Assert.AreNotSame(run.Offers[0], run.Offers[1], "distinct offers");
            long cash = run.Session.CarriedCash;
            var card = run.Offers[0];
            int picksBefore = cards.PickCount(card);
            var buy = run.BuyOffer(0);
            Assert.IsTrue(buy.IsApplied, buy.Reason.ToString());
            Assert.AreEqual(cash - card.price, run.Session.CarriedCash);
            Assert.AreEqual(picksBefore + 1, cards.PickCount(card), "card applied once");
            Assert.AreEqual(RejectReason.ChoiceAlreadyMade, run.BuyOffer(1).Reason);
            Assert.AreEqual(RejectReason.ChoiceAlreadyMade, run.SaveCash().Reason);
            Assert.AreEqual(cash - card.price, run.Session.CarriedCash, "second choice moved no money");

            long healPrice = run.Session.HealPrice;
            int hp = health.Current;
            Assert.IsTrue(run.BuyHeal().IsApplied);
            Assert.AreEqual(Math.Min(health.Max, hp + run.Session.HealAmount), health.Current);
            Assert.IsTrue(run.BuyHeal().IsDuplicate, "one Heal per intermission");
            Assert.AreEqual(cash - card.price - healPrice, run.Session.CarriedCash);

            Assert.IsTrue(run.ContinueRun());
            yield return Until(() => run.State == RunState.Wave, 15f, "live");
            Assert.AreEqual(picksBefore + 1, cards.PickCount(card), "cards carry into the next minigame");
            yield return Win();
            yield return ToIntermission();
            Assert.AreEqual(healPrice, run.Session.HealPrice, "Heal price fixed for the run");
        }
    }
}
