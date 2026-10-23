using System;
using System.Collections;
using System.IO;
using System.Linq;
using DeathDebt.Core.Economy;
using DeathDebt.Core.Objectives;
using DeathDebt.Core.Profile;
using DeathDebt.Core.Run;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace DeathDebt.Tests.QA
{
    /// <summary>In-memory profile shared across scene loads (reload = relaunch), seeded with debt / wallet / unlock.</summary>
    internal sealed class QA_G4_PlayStore : IProfileStore
    {
        readonly MemoryProfileStore inner = new MemoryProfileStore();
        public Func<ProfileData, bool> FailWhen;

        public ProfileLoadResult Load() { return inner.Load(); }

        public void Save(ProfileData d)
        {
            if (FailWhen != null && FailWhen(d)) throw new IOException("QA G4 injected save failure");
            inner.Save(d);
        }

        public ProfileData Saved { get { return inner.Load().Data; } }

        public static QA_G4_PlayStore Seeded(long debt, long wallet = 0, bool unlocked = false)
        {
            var s = new QA_G4_PlayStore();
            s.inner.Save(new ProfileData { debt = debt, wallet = wallet, finalUnlocked = unlocked });
            return s;
        }

        public static string Sig(ProfileData d)
        {
            return d.debt + "|" + d.wallet + "|" + d.finalUnlocked + "|" + d.finaleWon + "|" + d.movementSpeedTier + "|" + d.maxHealthTier + "|" + d.luckTier
                   + "|" + string.Join(",", d.ownedContracts) + "|" + string.Join(",", d.appliedTransactionIds);
        }
    }

    /// <summary>
    /// Independent QA (G4) in the real arena (Exp1B_Arena with NormalPath_G4): the complete greybox journey — normal path,
    /// finale offer, decline, failure, victory, ending, Title "Completed" mark, relaunch — against the HCD G4 QA list
    /// (1, 3–12, 14, 15), GDD Rev 2 §5.1/§5.6/§5.7/§10.6 and G4_Interface_Contract.md §2–§3. Minigames and the finale are
    /// short in-memory clones of the real authored assets (time limits only); the ending is the real asset. Outcomes are
    /// decided by the real objectives, invulnerability (hazards can't hit) and scripted penalty damage.
    /// </summary>
    public class QA_G4_JourneyTests
    {
        QA_G2_Arena a;
        QA_G4_PlayStore store;

        [TearDown]
        public void TearDown()
        {
            Time.timeScale = 1f;
            ProfileHost.StoreFactoryOverride = () => new MemoryProfileStore();
            MetaFlowView.SuppressFrontEnd = true;
            a = null;
        }

        IEnumerator Load(QA_G4_PlayStore s, bool frontEnd = false)
        {
            store = s;
            ProfileHost.StoreFactoryOverride = () => s;
            MetaFlowView.SuppressFrontEnd = !frontEnd;
            a = new QA_G2_Arena();
            yield return a.Load();
            Assert.AreEqual("NormalPath_G4", a.realPath.name, "Exp1B_Arena carries the G4 complete path");
            Assert.IsNotNull(a.realPath.finale, "real path has a finale");
            Assert.IsNotNull(a.realPath.ending, "real path has an ending");
        }

        RunStateMachine Run => a.run;
        RunSession S => a.run.Session;
        EconomyService Eco => a.run.EnsureEconomy();

        VisualElement Hud => UnityEngine.Object.FindFirstObjectByType<LoopHudView>().GetComponent<UIDocument>().rootVisualElement;
        VisualElement Meta => UnityEngine.Object.FindFirstObjectByType<MetaFlowView>().GetComponent<UIDocument>().rootVisualElement;

        static bool Shown(VisualElement e)
        {
            if (e == null) return false;
            for (var x = e; x != null; x = x.parent)
                if (x.style.display.value == DisplayStyle.None && x.style.display.keyword == StyleKeyword.Undefined || x.resolvedStyle.display == DisplayStyle.None)
                    return false;
            return true;
        }

        static IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }

        /// <summary>Confirms once the page accepts it (Advance has a side effect, so it is called until it first succeeds).</summary>
        static IEnumerator AdvanceWhenArmed(EndingView view, string what, float timeout = 3f)
        {
            float t = 0f;
            bool ok = false;
            while (!(ok = view.Advance()) && t < timeout) { t += Time.unscaledDeltaTime; yield return null; }
            Assert.IsTrue(ok, "Timed out (" + timeout + " s): " + what);
        }

        /// <summary>A short clone of the real finale (same hazards, arena and objective type; shorter time limit).</summary>
        void WithFinale(float limit, float intro = 0.2f)
        {
            var f = UnityEngine.Object.Instantiate(a.realPath.finale);
            f.objective.timeLimitSeconds = limit;
            Run.path.finale = f;
            Run.path.ending = a.realPath.ending;
            Run.path.finaleIntroSeconds = intro;
            Run.ApplySource();
            Assert.IsTrue(Run.FinaleConfigured, "finale configured on the test path");
        }

        /// <summary>The real G4 Combination (sequential) with its Survival component shortened so the rest can follow.</summary>
        DeathDebtLevelDefinition ShortCombination()
        {
            var l = UnityEngine.Object.Instantiate(a.real[ObjectiveType.Combination]);
            l.objective.timeLimitSeconds = 15f;
            foreach (var c in l.objective.components)
            {
                if (c.type == ObjectiveType.Survival) c.timeLimitSeconds = 0.5f;
                else { c.timeLimitSeconds = 0f; c.requiredSeconds = 0.3f; }
            }
            return l;
        }

        /// <summary>One short Survival minigame + a short finale; plays to the Run Result (victory) and waits for the hold.</summary>
        IEnumerator OneMinigameToVictory(float finaleLimit, float finaleIntro = 0.2f)
        {
            a.UsePath(null, a.Short(ObjectiveType.Survival, 0.4f));
            WithFinale(finaleLimit, finaleIntro);
            yield return a.BeginRun();
            yield return a.Idle();
            yield return QA_G2_Arena.Until(() => Run.State == RunState.Victory, 5f, "normal-path victory");
            yield return QA_G2_Arena.Until(() => Run.ResultDismissable, 3f, "result armed");
            yield return Frames(2);
        }

        // ============== QA list 1, 6: the four authored minigames; no offer without the unlock ==============

        [UnityTest]
        [Timeout(90000)]
        public IEnumerator G4P01_NormalRun_CompletesAllFourAuthoredMinigames_FreshProfile_NoFinaleOffer()
        {
            yield return Load(new QA_G4_PlayStore());
            Assert.AreEqual(1000000, Eco.Debt, "fresh normal profile");
            Assert.IsFalse(Eco.FinalUnlocked);
            CollectionAssert.AreEqual(new[] { ObjectiveType.Survival, ObjectiveType.Collection, ObjectiveType.AreaControl, ObjectiveType.Combination },
                a.realPath.minigames.Select(m => m.objective.type).ToArray(), "the authored path order");

            a.UsePath(null, a.Short(ObjectiveType.Survival, 0.4f), a.Short(ObjectiveType.Collection, 8f), a.Short(ObjectiveType.AreaControl, 6f), ShortCombination());
            WithFinale(2f);
            yield return a.BeginRun();
            string runId = S.RunId;
            yield return a.Idle();
            Assert.IsTrue(S.LastResolution.Success, "Survival");
            Assert.IsFalse(Run.FinaleOffered);
            yield return a.SaveAndContinue();
            yield return a.Win();
            yield return a.SaveAndContinue();
            yield return a.Win();
            yield return a.SaveAndContinue();
            yield return QA_G2_Arena.Realtime(1.0f); // the sequential Combination's Survival part
            yield return a.Win(12f);
            yield return QA_G2_Arena.Until(() => Run.State == RunState.Victory, 5f, "victory");
            Assert.AreEqual(4, S.Stats.MinigamesCleared, "all four minigames completed");
            Assert.AreEqual(RunOutcome.NormalPathVictory, S.Outcome);
            Assert.AreEqual(1, QA_G3_Play.CountId(store.Saved, "run:" + runId + ":victory"), "banked once");
            Assert.AreEqual(S.Stats.CashBanked, store.Saved.wallet);

            yield return QA_G2_Arena.Until(() => Run.ResultDismissable, 3f, "armed");
            yield return Frames(3);
            Assert.IsFalse(Run.FinaleOffered, "no offer without FinalUnlocked");
            Assert.AreEqual(FinaleStage.None, S.Finale);
            Assert.IsFalse(Run.EnterFinale(), "finale can't be entered");
            Assert.IsFalse(Shown(Hud.Q("finale-offer")), "no offer panel");
            Assert.IsTrue(Shown(Hud.Q<Button>("result-new-run")), "the normal Continue is shown");
        }

        // ============== QA list 5, 7, 9, 14 (focus): offer, NOT YET, next path ==============

        [UnityTest]
        [Timeout(60000)]
        public IEnumerator G4P02_Unlocked_OfferAfterBank_DefaultFocusNotYet_DeclineKeepsSaveAndPlayer_NextPathOffersAgain()
        {
            yield return Load(QA_G4_PlayStore.Seeded(0, 0, true));
            yield return OneMinigameToVictory(2f);
            Assert.IsTrue(Run.FinaleOffered, "offered after NormalPathVictoryCommitted");
            Assert.IsTrue(Shown(Hud.Q("finale-offer")), "offer panel shown");
            var enter = Hud.Q<Button>("finale-enter");
            var later = Hud.Q<Button>("finale-later");
            Assert.IsNotNull(enter);
            Assert.IsNotNull(later);
            Assert.AreEqual("ENTER NOW", enter.text);
            Assert.AreEqual("NOT YET", later.text);
            Assert.IsFalse(Shown(Hud.Q<Button>("result-new-run")), "Continue hidden while the offer is open");
            var focused = Hud.panel.focusController.focusedElement as VisualElement;
            Assert.IsNotNull(focused, "a button has focus");
            Assert.AreEqual("finale-later", focused.name, "the safe choice (NOT YET) is the default focus, never ENTER NOW");

            string before = QA_G4_PlayStore.Sig(store.Saved);
            int hp = a.health.Current;
            Assert.IsTrue(Run.DeclineFinale(), "NOT YET");
            yield return Frames(2);
            Assert.AreEqual(FinaleStage.Declined, S.Finale);
            Assert.IsFalse(Run.FinaleOffered);
            Assert.IsFalse(Run.EnterFinale(), "no entry after declining");
            Assert.AreEqual(RunState.Victory, Run.State, "back on the Run Result");
            Assert.AreEqual(before, QA_G4_PlayStore.Sig(store.Saved), "declining changes nothing in the save");
            Assert.AreEqual(hp, a.health.Current, "player Health unchanged");
            Assert.IsTrue(a.health.Sealed, "the settled run stays sealed");
            Assert.IsFalse(Shown(enter), "offer buttons gone");
            Assert.IsTrue(Shown(Hud.Q<Button>("result-new-run")), "Continue back");

            yield return QA_G2_Arena.Until(() => Run.ResultDismissable, 3f, "re-armed");
            Run.Retry();
            yield return QA_G2_Arena.Until(() => Run.State == RunState.Ready, 3f, "ready");
            Assert.AreEqual(before, QA_G4_PlayStore.Sig(store.Saved), "still unchanged after Continue");
            Assert.AreEqual(1f, Time.timeScale);
            Assert.AreEqual(0, a.registry.CountLive());

            Run.BeginTrial();
            yield return null;
            Assert.AreEqual(a.health.Max, a.health.Current, "next run starts at full Health");
            Assert.AreEqual(FinaleStage.None, S.Finale);
            Assert.AreEqual(0, S.CarriedCash);
            yield return QA_G2_Arena.Until(() => Run.State == RunState.Wave, 5f, "live");
            yield return a.Idle();
            yield return QA_G2_Arena.Until(() => Run.State == RunState.Victory, 5f, "victory 2");
            Assert.IsTrue(Run.FinaleOffered, "another completed path offers the finale again");
        }

        // ============== QA list 8, 3, 9: finale failure ==============

        [UnityTest]
        [Timeout(60000)]
        public IEnumerator G4P03_FinaleZeroHealth_FinaleResult_KeepsBankAndUnlock_NoRunDeath_RetryLeaksNothing_NextPathOffers()
        {
            yield return Load(QA_G4_PlayStore.Seeded(0, 1000, true));
            yield return OneMinigameToVictory(30f);
            long wallet = store.Saved.wallet;
            Assert.AreEqual(1000 + S.Stats.CashBanked, wallet);
            int entryHp = a.health.Current;
            Assert.IsTrue(Run.EnterFinale(), "ENTER NOW");
            Assert.AreEqual(RunState.Intro, Run.State);
            Assert.IsTrue(Run.InFinale);
            Assert.AreEqual(entryHp, Run.FinaleEntryHealth);
            Assert.AreSame(Run.path.finale, Run.CurrentMinigame, "the finale level is playing");
            yield return QA_G2_Arena.Until(() => Run.State == RunState.Wave, 5f, "finale live");
            Assert.AreEqual(FinaleStage.Live, S.Finale);

            yield return QA_G3_Play.Kill(a);
            yield return QA_G2_Arena.Until(() => Run.State == RunState.FinaleResult, 5f, "finale-failed result");
            Assert.AreEqual(FinaleStage.Failed, S.Finale);
            Assert.AreEqual(RunOutcome.NormalPathVictory, S.Outcome, "no RunDeath against the settled path");
            StringAssert.EndsWith(":victory", S.TerminalTransaction.TransactionId);
            Assert.AreEqual(0, S.Stats.CashForfeited);
            Assert.AreEqual(wallet, Eco.Wallet, "banked money stays");
            Assert.AreEqual(wallet, store.Saved.wallet);
            Assert.IsTrue(store.Saved.finalUnlocked, "unlock stays");
            Assert.IsFalse(store.Saved.finaleWon);
            Assert.IsFalse(store.Saved.appliedTransactionIds.Any(x => x.EndsWith(":death")), "no death transaction");
            Assert.AreEqual(0, a.registry.CountLive(), "hazards cleared");
            Assert.IsTrue(Run.IsShowingResults);
            yield return Frames(2);
            var ledger = string.Join("\n", Hud.Q("result-ledger").Query<Label>().ToList().Select(l => l.text));
            Assert.AreEqual(2, ledger.Split('\n').Count(x => x.Contains("[KEPT]")), "ledger: [KEPT] wallet and [KEPT] unlock\n" + ledger);
            StringAssert.Contains("[NEXT]", ledger);
            Assert.IsFalse(Shown(Hud.Q("finale-offer")), "no rematch offer");
            Assert.IsFalse(Run.EnterFinale(), "no immediate rematch");

            yield return QA_G2_Arena.Until(() => Run.ResultDismissable, 3f, "armed");
            Run.Retry();
            yield return QA_G2_Arena.Until(() => Run.State == RunState.Ready, 3f, "ready");
            yield return Frames(2);
            Assert.AreEqual(1f, Time.timeScale, "no frozen time");
            Assert.AreEqual(0, a.registry.CountLive(), "no hazards");
            Assert.IsFalse(Run.InFinale);
            Assert.IsFalse(Shown(Hud.Q("result-overlay")), "result screen closed");
            Assert.AreEqual(wallet, store.Saved.wallet);

            Run.BeginTrial();
            yield return null;
            Assert.AreEqual(RunState.Intro, Run.State);
            Assert.AreEqual(a.health.Max, a.health.Current, "full Health on the next run");
            Assert.IsFalse(a.health.IsDefeated);
            Assert.AreEqual(0, S.Index);
            Assert.AreSame(Run.path.minigames[0], Run.CurrentMinigame, "the normal path starts again, not the finale");
            Assert.AreEqual(FinaleStage.None, S.Finale);
            yield return QA_G2_Arena.Until(() => Run.State == RunState.Wave, 5f, "live");
            yield return a.Idle();
            yield return QA_G2_Arena.Until(() => Run.State == RunState.Victory, 5f, "victory 2");
            Assert.IsTrue(Run.FinaleOffered, "a new completed normal path enables another attempt");
        }

        // ============== QA list 10, 11, 12: finale victory, ending, Title mark, relaunch ==============

        [UnityTest]
        [Timeout(90000)]
        public IEnumerator G4P04_FinaleVictory_CommitsOnce_EndingDisplaysAndAdvances_TitleCompleted_SurvivesRelaunch()
        {
            var s0 = QA_G4_PlayStore.Seeded(0, 0, true);
            yield return Load(s0, frontEnd: true);
            var meta = UnityEngine.Object.FindFirstObjectByType<MetaFlowView>();
            yield return QA_G2_Arena.Until(() => meta.IsTitleOpen, 3f, "title");
            Assert.IsFalse(Shown(Meta.Q<Label>("title-complete")), "no Completed mark before the win");

            a.UsePath(null, a.Short(ObjectiveType.Survival, 0.4f));
            WithFinale(1.5f);
            meta.StartRun();
            Assert.AreEqual(RunState.Intro, Run.State);
            yield return QA_G2_Arena.Until(() => Run.State == RunState.Wave, 5f, "live");
            yield return a.Idle();
            yield return QA_G2_Arena.Until(() => Run.State == RunState.Victory, 5f, "victory");
            yield return QA_G2_Arena.Until(() => Run.ResultDismissable, 3f, "armed");
            yield return Frames(2);
            string runId = S.RunId;
            long wallet = store.Saved.wallet;
            Assert.IsTrue(Run.EnterFinale());
            yield return QA_G2_Arena.Until(() => Run.State == RunState.Ending, 10f, "finale won → ending");
            Assert.AreEqual(FinaleStage.Won, S.Finale);
            Assert.IsTrue(store.Saved.finaleWon, "FinaleWon saved before the ending shows");
            Assert.AreEqual(1, QA_G3_Play.CountId(store.Saved, "run:" + runId + ":finale"), "finale committed once");
            Assert.AreEqual(1, QA_G3_Play.CountId(store.Saved, "run:" + runId + ":victory"));
            Assert.AreEqual(wallet, store.Saved.wallet, "no money moves on the finale win");
            Assert.IsTrue(Eco.FinaleOutcomeCommitted("run:" + runId + ":finale", runId, FinaleOutcome.Won).IsDuplicate, "a repeat is a no-op");

            var ending = Run.path.ending;
            var view = UnityEngine.Object.FindFirstObjectByType<EndingView>();
            Assert.IsNotNull(view, "EndingView in the scene");
            yield return QA_G2_Arena.Until(() => view.IsOpen, 2f, "ending open");
            Assert.AreEqual(ending.cards.Count + 1, view.PageCount);
            Assert.AreEqual(0, view.Page);
            Assert.AreEqual(ending.cards[0].text, view.CurrentText);
            for (int p = 1; p <= ending.cards.Count; p++)
            {
                yield return AdvanceWhenArmed(view, "advance to page " + p);
                Assert.AreEqual(p, view.Page);
                Assert.IsFalse(view.Advance(), "a confirm right after a page appears is ignored (arm window)");
                Assert.AreEqual(p, view.Page, "no page skipped");
                if (p < ending.cards.Count) Assert.AreEqual(ending.cards[p].text, view.CurrentText);
            }
            Assert.IsTrue(view.OnCompletionPage);
            StringAssert.Contains(ending.completionSubtitle, view.CurrentText);
            Assert.AreEqual(RunState.Ending, Run.State, "the ending waits for the player");
            yield return AdvanceWhenArmed(view, "leave the completion page");
            yield return QA_G2_Arena.Until(() => Run.State == RunState.Ready, 3f, "ready");
            Assert.IsFalse(view.IsOpen);
            yield return QA_G2_Arena.Until(() => meta.IsTitleOpen, 3f, "Title after the ending");
            yield return Frames(2);
            var mark = Meta.Q<Label>("title-complete");
            Assert.IsTrue(Shown(mark), "Completed mark shown");
            Assert.AreEqual(ending.titleCompletedMark, mark.text);

            yield return Load(s0, frontEnd: true); // relaunch over the same save
            meta = UnityEngine.Object.FindFirstObjectByType<MetaFlowView>();
            yield return QA_G2_Arena.Until(() => meta.IsTitleOpen, 3f, "title after relaunch");
            yield return Frames(2);
            Assert.IsTrue(Eco.FinaleWon, "completed-game status survives relaunch");
            mark = Meta.Q<Label>("title-complete");
            Assert.IsTrue(Shown(mark), "Completed mark after relaunch");
            Assert.AreEqual(a.realPath.ending.titleCompletedMark, mark.text);
            Assert.IsTrue(Eco.FinalUnlocked);
            Assert.AreEqual(wallet, Eco.Wallet);
        }

        // ============== QA list 3: abandoning / dying in the finale intro ==============

        [UnityTest]
        [Timeout(60000)]
        public IEnumerator G4P05_RestartDuringFinaleIntro_CommitsFailed_NoRunDeath_NothingLeaks()
        {
            yield return Load(QA_G4_PlayStore.Seeded(0, 0, true));
            yield return OneMinigameToVictory(10f, 3f);
            long wallet = store.Saved.wallet;
            Assert.IsTrue(Run.EnterFinale());
            yield return Frames(3);
            Assert.AreEqual(RunState.Intro, Run.State);
            Run.Retry();
            yield return QA_G2_Arena.Until(() => Run.State == RunState.Ready, 3f, "ready");
            Assert.AreEqual(FinaleStage.Failed, S.Finale, "abandoning the finale is a failed attempt");
            StringAssert.Contains("abandon", S.FinaleCause.ToLowerInvariant());
            Assert.AreEqual(RunOutcome.NormalPathVictory, S.Outcome);
            Assert.AreEqual(wallet, store.Saved.wallet);
            Assert.IsTrue(store.Saved.finalUnlocked);
            Assert.IsFalse(store.Saved.finaleWon);
            Assert.AreEqual(1f, Time.timeScale);
            Assert.AreEqual(0, a.registry.CountLive());
            Assert.IsFalse(Run.InFinale);
            yield return QA_G2_Arena.Realtime(3.5f); // past the old intro: nothing may start by itself
            Assert.AreEqual(RunState.Ready, Run.State, "no stale finale intro timer fires");
            Assert.AreEqual(0, a.registry.CountLive());
        }

        [UnityTest]
        [Timeout(60000)]
        public IEnumerator G4P06_ZeroHealthDuringFinaleIntro_IsNeverAWin()
        {
            // GDD §5.7: zero Health in the finale commits FinaleOutcomeCommitted(Failed). Robustness probe for the intro.
            yield return Load(QA_G4_PlayStore.Seeded(0, 0, true));
            yield return OneMinigameToVictory(1f, 1.5f);
            Assert.IsTrue(Run.EnterFinale());
            yield return null;
            Assert.AreEqual(RunState.Intro, Run.State);
            for (int i = 0; i < 10 && !a.health.IsDefeated; i++) { a.health.ApplyPenaltyDamage(1000, "QA lethal (intro)"); yield return null; }
            if (!a.health.IsDefeated)
            {
                Debug.Log("[QA_G4] G4P06: damage is refused during the finale intro (safe; nothing further to check).");
                Assert.AreNotEqual(RunState.Ending, Run.State);
                yield break;
            }
            yield return QA_G2_Arena.Until(() => Run.State == RunState.FinaleResult || Run.State == RunState.Ending || Run.State == RunState.Ready, 8f, "finale resolves");
            Assert.AreNotEqual(RunState.Ending, Run.State, "a player at 0 Health must never win the finale");
            Assert.IsFalse(store.Saved.finaleWon, "no FinaleWon at 0 Health");
            Assert.AreEqual(FinaleStage.Failed, S.Finale);
        }

        // ============== contract §2 Keys: Retry while the offer is open commits nothing ==============

        [UnityTest]
        [Timeout(60000)]
        public IEnumerator G4P07_RetryWhileOfferOpen_CommitsNothing_NextRunHasNoStaleOffer()
        {
            yield return Load(QA_G4_PlayStore.Seeded(0, 0, true));
            yield return OneMinigameToVictory(2f);
            Assert.IsTrue(Run.FinaleOffered);
            string before = QA_G4_PlayStore.Sig(store.Saved);
            Run.Retry();
            yield return QA_G2_Arena.Until(() => Run.State == RunState.Ready, 3f, "ready");
            Assert.AreEqual(before, QA_G4_PlayStore.Sig(store.Saved), "nothing committed");
            Assert.IsFalse(Run.FinaleOffered);
            Run.BeginTrial();
            yield return null;
            Assert.AreEqual(FinaleStage.None, S.Finale, "a new session has no offer");
            Assert.IsFalse(Run.EnterFinale());
        }

        // ============== QA list 5 in the real sequencer: debt $0 on the final minigame; before a death ==============

        [UnityTest]
        [Timeout(60000)]
        public IEnumerator G4P08_DebtZeroOnFinalMinigamePayout_OfferedAfterThatBank()
        {
            yield return Load(QA_G4_PlayStore.Seeded(500));
            Assert.IsFalse(Eco.FinalUnlocked);
            yield return OneMinigameToVictory(2f); // 15,000 payout → deduction capped at 500
            Assert.AreEqual(0, Eco.Debt);
            Assert.IsTrue(store.Saved.finalUnlocked, "unlock saved");
            Assert.IsTrue(Run.FinaleOffered, "debt reached $0 on the last payout: offered after the bank");
        }

        [UnityTest]
        [Timeout(60000)]
        public IEnumerator G4P09_DebtZeroThenRunDeath_UnlockKept_NoOffer_NextPathOffers()
        {
            yield return Load(QA_G4_PlayStore.Seeded(500));
            a.UsePath(null, a.Short(ObjectiveType.Survival, 0.4f), a.Short(ObjectiveType.Survival, 30f));
            WithFinale(2f);
            yield return a.BeginRun();
            yield return a.Idle();
            yield return a.ToIntermission();
            Assert.AreEqual(0, Eco.Debt);
            Assert.IsTrue(store.Saved.finalUnlocked, "unlocked by the automatic deduction");
            Assert.IsFalse(Run.FinaleOffered, "never offered mid-path");
            Assert.IsTrue(Run.SaveCash().IsApplied);
            Assert.IsTrue(Run.ContinueRun());
            yield return QA_G2_Arena.Until(() => Run.State == RunState.Wave, 5f, "live 2");
            yield return QA_G3_Play.Kill(a);
            yield return QA_G2_Arena.Until(() => Run.State == RunState.Defeat, 3f, "defeat");
            yield return Frames(3);
            Assert.IsFalse(Run.FinaleOffered, "never offered on death");
            Assert.AreEqual(FinaleStage.None, S.Finale);
            Assert.IsFalse(Shown(Hud.Q("finale-offer")));
            Assert.IsTrue(store.Saved.finalUnlocked, "unlock survives the death");

            yield return QA_G2_Arena.Until(() => Run.ResultDismissable, 3f, "armed");
            Run.Retry();
            yield return QA_G2_Arena.Until(() => Run.State == RunState.Ready, 3f, "ready");
            a.UsePath(null, a.Short(ObjectiveType.Survival, 0.4f));
            WithFinale(2f);
            yield return a.BeginRun();
            yield return a.Idle();
            yield return QA_G2_Arena.Until(() => Run.State == RunState.Victory, 5f, "victory");
            Assert.IsTrue(Run.FinaleOffered, "the next completed path offers it");
        }

        // ============== QA list 15: the normal profile carries no playtest label or completion ==============

        [UnityTest]
        [Timeout(30000)]
        public IEnumerator G4P10_NormalProfile_TitleHasNoPlaytestLabel_NoCompletedMark()
        {
            yield return Load(new QA_G4_PlayStore(), frontEnd: true);
            var meta = UnityEngine.Object.FindFirstObjectByType<MetaFlowView>();
            yield return QA_G2_Arena.Until(() => meta.IsTitleOpen, 3f, "title");
            yield return Frames(2);
            Assert.IsFalse(Run.profileHost.IsPlaytestProfile);
            Assert.IsFalse(Shown(Meta.Q<Label>("title-playtest")), "no playtest label on a normal profile");
            Assert.IsFalse(Shown(Meta.Q<Label>("title-complete")), "no Completed mark on a fresh profile");
            Assert.AreEqual(1000000, Eco.Debt);
            Assert.IsFalse(Eco.FinalUnlocked);
            meta.ShowShop();
            yield return Frames(2);
            Assert.IsFalse(Shown(Meta.Q<Label>("shop-playtest")), "no playtest label in the shop");
        }

        // ============== QA list 14: device input (manual evidence) ==============

        [UnityTest]
        [Ignore("QA list 14 needs physical keyboard/mouse and gamepad evidence: automated UI Toolkit navigation/submit via InputTestFixture does not reach UI Toolkit in this project (known since G3). Default focus is covered by G4P02; record a manual run in the G4 evidence.")]
        public IEnumerator G4P11_KeyboardMouseAndGamepad_NavigateEssentialJourney()
        {
            yield break;
        }
    }
}
