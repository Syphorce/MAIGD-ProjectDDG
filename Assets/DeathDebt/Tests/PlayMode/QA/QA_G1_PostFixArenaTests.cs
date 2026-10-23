using System;
using System.Collections;
using System.Diagnostics;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace DeathDebt.Tests.QA
{
    /// <summary>Independent QA (G1 post-fix): the Cards-state defeat path (D4) and what must be true afterwards.</summary>
    public class QA_G1_PostFixArenaTests
    {
        FirstPersonPlayerMotor player;
        HazardRegistry registry;
        HazardSpawner spawner;
        HazardQASpawner qa;
        PlayerHealth health;
        RunStateMachine run;
        CardSelectionController cards;
        InputRouter input;
        PauseController pause;

        IEnumerator LoadArena()
        {
            yield return SceneManager.LoadSceneAsync("Exp1B_Arena", LoadSceneMode.Single);
            UnityEngine.Object.FindFirstObjectByType<RunStateMachine>().UseLegacyWaveLoop(); // G2: the arena now runs the normal path; these tests cover the legacy wave loop
            player = UnityEngine.Object.FindFirstObjectByType<FirstPersonPlayerMotor>();
            registry = UnityEngine.Object.FindFirstObjectByType<HazardRegistry>();
            spawner = UnityEngine.Object.FindFirstObjectByType<HazardSpawner>();
            qa = UnityEngine.Object.FindFirstObjectByType<HazardQASpawner>();
            health = UnityEngine.Object.FindFirstObjectByType<PlayerHealth>();
            run = UnityEngine.Object.FindFirstObjectByType<RunStateMachine>();
            cards = UnityEngine.Object.FindFirstObjectByType<CardSelectionController>();
            input = UnityEngine.Object.FindFirstObjectByType<InputRouter>();
            pause = UnityEngine.Object.FindFirstObjectByType<PauseController>();
            var comfort = UnityEngine.Object.FindFirstObjectByType<ComfortSettingsService>();
            comfort.persist = false;
            comfort.Load();
            qa.enabled = false;
            for (int i = 0; i < 10; i++) yield return null;
        }

        IEnumerator ToCards(bool pickOneFirst)
        {
            run.waveDurationScale = 0.1f;
            run.BeginTrial();
            yield return null;
            run.CompleteWave();
            yield return null;
            Assert.AreEqual(RunState.Cards, run.State);
            if (pickOneFirst)
            {
                cards.Choose(0);
                yield return null;
                run.CompleteWave();
                yield return null;
                Assert.AreEqual(RunState.Cards, run.State);
            }
        }

        [UnityTest]
        public IEnumerator PX01_CardsStateDefeat_ClosesOffer_NoCardTakeable_ResultsLikeNormalDefeat()
        {
            yield return LoadArena();
            int defeats = 0;
            health.Defeated += d => defeats++;
            yield return ToCards(false);
            Assert.IsTrue(cards.IsOffering);
            int picksBefore = cards.Picked.Count;
            var r = health.ApplyPenaltyDamage(health.Current, "px01-penalty");
            yield return null;
            Assert.IsTrue(r.died);
            Assert.AreEqual(1, defeats);
            Assert.AreEqual(RunState.Defeat, run.State);
            Assert.AreEqual("px01-penalty", run.FinalCause);
            Assert.IsFalse(cards.IsOffering, "offer closed");
            Assert.IsNull(cards.CurrentOffer);
            Assert.IsFalse(cards.Choose(0), "no card can be chosen at 0 Health");
            yield return null;
            Assert.AreEqual(picksBefore, cards.Picked.Count);
            Assert.AreEqual(RunState.Defeat, run.State, "choosing must not resume the wave");
            Assert.AreEqual(0, health.Current);
            Assert.AreEqual(1f, Time.timeScale, "results run in normal time like any defeat");
            Assert.AreEqual(InputRouter.Mode.Menu, input.CurrentMode, "cursor free for results");
            Assert.IsFalse(player.InputEnabled);
            Assert.IsFalse(spawner.spawningEnabled);
            Assert.AreEqual(0, registry.ActiveHazards.Count);
            Assert.AreEqual(1, defeats);
        }

        [UnityTest]
        public IEnumerator PX02_Retry_AfterCardsStateDefeat_RestoresHealthTimeInputSpawningAndCards()
        {
            yield return LoadArena();
            yield return ToCards(true);
            Assert.IsTrue(cards.Picked.Count >= 1);
            health.MaxHealthBonus = 15;
            health.ApplyPenaltyDamage(health.Current, "px02");
            yield return null;
            Assert.AreEqual(RunState.Defeat, run.State);
            run.Retry();
            yield return null;
            Assert.AreEqual(RunState.Ready, run.State);
            Assert.AreEqual(health.baseMaxHealth + 15, health.Current, "full upgraded Health");
            Assert.IsFalse(health.IsDefeated);
            Assert.AreEqual(1f, Time.timeScale);
            Assert.AreEqual(InputRouter.Mode.Gameplay, input.CurrentMode);
            Assert.IsTrue(player.InputEnabled);
            Assert.IsTrue(spawner.spawningEnabled);
            Assert.IsFalse(cards.IsOffering);
            Assert.AreEqual(0, cards.Picked.Count, "run cards clear on a new run");
            Assert.AreEqual("", run.FinalCause);
            Assert.IsFalse(health.IsImmune);
            // and the next run plays: begin, wave runs, a hit lands
            run.BeginTrial();
            yield return null;
            Assert.AreEqual(RunState.Wave, run.State);
            Assert.AreEqual(5, health.ApplyDamage(5, "post-retry").damageApplied);
            health.MaxHealthBonus = 0;
        }

        [UnityTest]
        public IEnumerator PX03_CardsStateDefeat_WhilePaused_ThenResume_StaysDefeat_NoUnfreezeLeak()
        {
            yield return LoadArena();
            yield return ToCards(false);
            pause.SetPaused(true);
            yield return null;
            health.ApplyPenaltyDamage(health.Current, "px03");
            yield return null;
            Assert.AreEqual(RunState.Defeat, run.State);
            pause.SetPaused(false);
            yield return null;
            Assert.AreEqual(RunState.Defeat, run.State);
            Assert.IsFalse(player.InputEnabled, "results screen keeps gameplay input off after unpausing");
            Assert.AreEqual(InputRouter.Mode.Menu, input.CurrentMode);
            Assert.IsFalse(cards.IsOffering);
            run.Retry();
            yield return null;
            Assert.AreEqual(RunState.Ready, run.State);
            Assert.AreEqual(1f, Time.timeScale);
        }

        [UnityTest]
        public IEnumerator PX04_Defeat_InWave_StillBehavesAsBefore_AndVictoryStaysFinal()
        {
            yield return LoadArena();
            run.waveDurationScale = 0.1f;
            run.BeginTrial();
            yield return null;
            health.ApplyPenaltyDamage(health.Current, "wave-death");
            yield return null;
            Assert.AreEqual(RunState.Defeat, run.State);
            Assert.AreEqual("wave-death", run.FinalCause);
            run.Retry();
            yield return null;
            run.BeginTrial();
            yield return null;
            for (int g = 0; g < 8 && run.State != RunState.Victory; g++)
            {
                run.CompleteWave();
                yield return null;
                if (run.State == RunState.Cards) { cards.Choose(0); yield return null; }
            }
            Assert.AreEqual(RunState.Victory, run.State);
            health.ApplyPenaltyDamage(health.Current, "late");
            yield return null;
            Assert.AreEqual(RunState.Victory, run.State, "terminal states stay final (D5 unchanged)");
            Assert.AreEqual("", run.FinalCause, "a late penalty must not write a cause onto a victory");
        }
    }
}
