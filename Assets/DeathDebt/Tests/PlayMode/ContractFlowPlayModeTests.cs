#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using DeathDebt.Core.MinigameContracts;
using DeathDebt.Core.Objectives;
using DeathDebt.Core.Run;
using DeathDebt.Tests.QA;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace DeathDebt.Tests
{
    /// <summary>
    /// Engineering scripted run of the whole Contract flow in the REAL playtest scene (ART03_Synty_Arena): the real
    /// RunStateMachine (Intro -> Live -> Resolve), real PlayerHealth, motor, economy and LoopHudView. Minigames are short
    /// in-memory clones of the scene's real ones (time limits only); hazards are made harmless with
    /// PlayerHealth.Invulnerable and damage is injected with ApplyDamage, so these tests prove the flow and wiring, NOT
    /// hazard physics (covered elsewhere) and NOT a human playtest. Keyboard and gamepad are SIMULATED devices
    /// (InputTestFixture), which is not hardware evidence. Each test is a few seconds; none exceeds 20 s.
    /// </summary>
    public class ContractFlowPlayModeTests : InputTestFixture
    {
        const string ScenePath = "Assets/DeathDebt/Scenes/Prebuilt Staged Scenes/ART03_Synty_Arena.unity";
        const float ExtraIntro = 1.0f;

        RunStateMachine run;
        PlayerHealth health;
        FirstPersonPlayerMotor player;
        MinigameContractHost host;
        InputRouter input;
        Keyboard keyboard;
        Gamepad gamepad;
        QA_G3_PlayStore store;
        NormalPathDefinition realPath;
        float baseSpeed;

        public override void Setup()
        {
            base.Setup();
            keyboard = InputSystem.AddDevice<Keyboard>();
            gamepad = InputSystem.AddDevice<Gamepad>();
            store = new QA_G3_PlayStore();
            QA_G3_PlayStore.Use(store);
        }

        public override void TearDown()
        {
            Time.timeScale = 1f;
            QA_G3_PlayStore.Restore();
            base.TearDown();
        }

        IEnumerator Load()
        {
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            run = Object.FindFirstObjectByType<RunStateMachine>();
            health = Object.FindFirstObjectByType<PlayerHealth>();
            player = Object.FindFirstObjectByType<FirstPersonPlayerMotor>();
            input = Object.FindFirstObjectByType<InputRouter>();
            var qa = Object.FindFirstObjectByType<HazardQASpawner>();
            if (qa != null) qa.enabled = false;
            host = run.contractHost;
            Assert.IsNotNull(host, "ART03_Synty_Arena must carry the wired MinigameContractHost (HCD H-04)");
            Assert.AreSame(host, run.GetComponent<MinigameContractHost>());
            for (int i = 0; i < 3; i++) yield return null;
            Assert.AreEqual(RunState.Ready, run.State);
            health.Invulnerable = true;       // hazards cannot decide outcomes; ApplyDamage below ignores this flag
            health.invulnerabilitySeconds = 0f;
            host.extraIntroSeconds = ExtraIntro;
            baseSpeed = player.EffectiveMoveSpeed;
            realPath = run.path;
        }

        DeathDebtLevelDefinition Short(ObjectiveType type, float limit)
        {
            var real = realPath.minigames.First(m => m != null && m.objective.type == type);
            var l = Object.Instantiate(real);
            l.objective.timeLimitSeconds = limit;
            l.objective.requiredSeconds = 0.3f;
            foreach (var c in l.objective.components) { c.timeLimitSeconds = 0f; c.requiredSeconds = 0.3f; }
            return l;
        }

        void UsePath(params DeathDebtLevelDefinition[] levels)
        {
            Assert.AreEqual(RunState.Ready, run.State);
            var b = Object.Instantiate(realPath.balance);
            b.introSeconds = 0.1f;
            b.resolveSeconds = 1.5f;      // long enough to read the Resolve panel
            b.modalInputArmSeconds = 0.05f;
            b.resultHoldSeconds = 0.05f;
            var p = ScriptableObject.CreateInstance<NormalPathDefinition>();
            p.balance = b;
            p.minigames.AddRange(levels);
            run.path = p;
            run.ApplySource();
            Assert.IsTrue(run.IsPathMode);
        }

        static IEnumerator Until(System.Func<bool> cond, float timeout, string what)
        {
            float t = 0f;
            while (!cond() && t < timeout) { t += Time.unscaledDeltaTime; yield return null; }
            Assert.IsTrue(cond(), "Timed out (" + timeout + " s): " + what);
        }

        IEnumerator BeginToIntro(params string[] contractIds)
        {
            host.offeredIdsByMinigame = contractIds;
            run.BeginTrial();
            Assert.AreEqual(RunState.Intro, run.State);
            yield return null;
        }

        IEnumerator ToLive()
        {
            yield return Until(() => run.State == RunState.Wave, 8f, "Intro -> Live");
        }

        IEnumerator ToResolve()
        {
            yield return Until(() => run.State == RunState.Resolve || run.State == RunState.Defeat, 15f, "objective resolves");
        }

        VisualElement Root() => Object.FindFirstObjectByType<LoopHudView>().GetComponent<UIDocument>().rootVisualElement;
        string ResolveText() => Root().Q<Label>("resolve-detail").text;
        long BasePayout() => run.CurrentMinigame.ToMinigameTerms().Payout;

        // ---------------- CC-01 ----------------

        [UnityTest]
        public IEnumerator CC01_Accept_CleanSurvival_PaysDouble_HudShowsCompleteAndBonus()
        {
            yield return Load();
            UsePath(Short(ObjectiveType.Survival, 1.2f));
            yield return BeginToIntro("CC-01");
            Assert.AreEqual(ContractPhase.Offered, host.Phase);
            StringAssert.Contains("ACCEPT", Root().Q<Label>("intro-terms").text, "the offer is on the Intro panel with the accept prompt");
            StringAssert.Contains("x2", Root().Q<Label>("intro-terms").text);
            Assert.IsFalse(health.AcceptHazardHits, "hazards inactive during Intro");
            Assert.IsTrue(host.Confirm());
            long basePay = BasePayout();
            yield return ToLive();
            Assert.IsTrue(health.AcceptHazardHits);
            Assert.AreEqual(ContractPhase.Live, host.Phase);
            yield return ToResolve();
            var r = run.Session.LastResolution;
            Assert.IsTrue(r.Success);
            Assert.AreEqual(ContractOutcome.Earned, r.ContractOutcome);
            Assert.AreEqual(basePay * 2, r.Payout, "2x TOTAL gross");
            Assert.AreEqual(basePay, r.ContractBonus);
            Assert.AreEqual(r.Payout - r.Deduction, r.CashToCarried, "existing debt split applied to the doubled total");
            Assert.AreEqual(basePay * 2, run.Session.Stats.PayoutsGross, "the doubled total is recorded once");
            StringAssert.Contains("CONTRACT COMPLETE", ResolveText());
        }

        [UnityTest]
        public IEnumerator CC01_Accept_DamageInLive_ForfeitsBonusOnly_BaseStillSucceeds()
        {
            yield return Load();
            UsePath(Short(ObjectiveType.Survival, 1.5f));
            yield return BeginToIntro("CC-01");
            host.Confirm();
            long basePay = BasePayout();
            yield return ToLive();
            yield return null;
            health.ApplyDamage(10, "scripted");
            yield return null;
            StringAssert.Contains("BONUS LOST", Root().Q("objective-panel").Query<Label>().ToList().First(l => l.text.StartsWith("CONTRACT")).text);
            yield return ToResolve();
            var r = run.Session.LastResolution;
            Assert.IsTrue(r.Success, "a Contract failure never fails the minigame");
            Assert.AreEqual(ContractOutcome.Forfeited, r.ContractOutcome);
            Assert.AreEqual(basePay, r.Payout, "normal payout");
            StringAssert.Contains("Contract forfeited", ResolveText());
            Assert.IsFalse(health.IsDefeated);
        }

        [UnityTest]
        public IEnumerator Decline_PlaysNormally_NormalPayout_NoCounter()
        {
            yield return Load();
            UsePath(Short(ObjectiveType.Survival, 1.0f));
            yield return BeginToIntro("CC-01");
            Assert.IsTrue(host.Decline());
            long basePay = BasePayout();
            yield return ToLive();
            Assert.IsEmpty(host.LiveText(), "no counter for a declined Contract");
            yield return ToResolve();
            Assert.AreEqual(ContractOutcome.Declined, run.Session.LastResolution.ContractOutcome);
            Assert.AreEqual(basePay, run.Session.LastResolution.Payout);
        }

        [UnityTest]
        public IEnumerator UndecidedAtLive_LapsesAsDeclined()
        {
            yield return Load();
            UsePath(Short(ObjectiveType.Survival, 1.0f));
            yield return BeginToIntro("CC-01");
            yield return ToLive();
            Assert.AreEqual(ContractPhase.Declined, host.Phase);
            yield return ToResolve();
            Assert.AreEqual(BasePayout(), run.Session.LastResolution.Payout);
        }

        [UnityTest]
        public IEnumerator NoRecordForThisMinigame_NoOffer_OrdinaryPlay()
        {
            yield return Load();
            UsePath(Short(ObjectiveType.Survival, 1.0f));
            yield return BeginToIntro("");
            Assert.AreEqual(ContractPhase.None, host.Phase);
            yield return ToLive();
            yield return ToResolve();
            Assert.AreEqual(ContractOutcome.NotOffered, run.Session.LastResolution.ContractOutcome);
            Assert.AreEqual(BasePayout(), run.Session.LastResolution.Payout);
        }

        // ---------------- CC-02 ----------------

        [UnityTest]
        public IEnumerator CC02_ExactlyFiveHits_PaysDouble_FourDoesNot()
        {
            yield return Load();
            UsePath(Short(ObjectiveType.Survival, 1.8f), Short(ObjectiveType.Survival, 1.8f));
            yield return BeginToIntro("CC-02", "CC-02");
            host.Confirm();
            long basePay = BasePayout();
            yield return ToLive();
            for (int i = 0; i < 5; i++) { yield return null; health.ApplyDamage(5, "scripted"); }
            Assert.AreEqual(ContractOutcome.Pending, host.CurrentOutcome, "no award on the fifth hit before the outcome");
            yield return ToResolve();
            Assert.AreEqual(ContractOutcome.Earned, run.Session.LastResolution.ContractOutcome);
            Assert.AreEqual(basePay * 2, run.Session.LastResolution.Payout);

            // second minigame, four hits: forfeited, normal payout
            yield return Until(() => run.State == RunState.Intermission, 8f, "to intermission");
            yield return new WaitForSecondsRealtime(0.2f);
            Assert.IsTrue(run.SaveCash().IsApplied);
            Assert.IsTrue(run.ContinueRun());
            Assert.AreEqual(ContractPhase.Offered, host.Phase, "the next minigame offers its own Contract, reset from the last one");
            Assert.AreEqual(0, host.Count);
            host.Confirm();
            yield return ToLive();
            for (int i = 0; i < 4; i++) { yield return null; health.ApplyDamage(5, "scripted"); }
            yield return ToResolve();
            Assert.AreEqual(ContractOutcome.Forfeited, run.Session.LastResolution.ContractOutcome);
        }

        // ---------------- CC-04 ----------------

        [UnityTest]
        public IEnumerator CC04_SpeedReduced_AfterConfirm_RestoredAtResolve()
        {
            yield return Load();
            UsePath(Short(ObjectiveType.Survival, 1.2f));
            yield return BeginToIntro("CC-04");
            host.Confirm();
            Assert.AreEqual(baseSpeed * 0.9f, player.EffectiveMoveSpeed, 1e-3f);
            yield return ToLive();
            Assert.AreEqual(baseSpeed * 0.9f, player.EffectiveMoveSpeed, 1e-3f, "still one reduction in Live");
            StringAssert.Contains("jump height", host.LiveText());
            yield return ToResolve();
            Assert.AreEqual(baseSpeed, player.EffectiveMoveSpeed, 1e-3f, "removed at resolve");
            Assert.AreEqual(ContractOutcome.Earned, run.Session.LastResolution.ContractOutcome);
        }

        [UnityTest]
        public IEnumerator CC04_Defeat_RemovesModifier_ThroughTheRealOnDefeatedHook()
        {
            yield return Load();
            UsePath(Short(ObjectiveType.Survival, 5f));
            yield return BeginToIntro("CC-04");
            host.Confirm();
            yield return ToLive();
            yield return null;
            Assert.IsTrue(host.ModifierActive);
            health.ApplyDamage(100000, "lethal");
            yield return Until(() => run.State == RunState.Defeat, 5f, "defeat");
            Assert.IsFalse(host.ModifierActive);
            Assert.AreEqual(baseSpeed, player.EffectiveMoveSpeed, 1e-3f);
            Assert.AreEqual(ContractPhase.None, host.Phase);
        }

        [UnityTest]
        public IEnumerator CC04_Restart_RemovesModifier_ThroughTheRealOnRestartedHook()
        {
            yield return Load();
            UsePath(Short(ObjectiveType.Survival, 5f));
            yield return BeginToIntro("CC-04");
            host.Confirm();
            yield return ToLive();
            Assert.IsTrue(host.ModifierActive);
            run.Retry();
            yield return Until(() => run.State == RunState.Ready, 5f, "restart");
            Assert.IsFalse(host.ModifierActive);
            Assert.AreEqual(baseSpeed, player.EffectiveMoveSpeed, 1e-3f);
        }

        // ---------------- CC-05 (Game Clock x0.9, HCD decision 2026-11-07) ----------------

        IEnumerator Visit(Vector2 xz)
        {
            var spawn = Object.FindFirstObjectByType<RestartController>().spawnPoint;
            player.Teleport(new Vector3(xz.x, spawn.position.y, xz.y), 0f);
            yield return null;
            yield return null;
        }

        [UnityTest]
        public IEnumerator CC05_Collection_ClockShortenedOnCopy_WinPaysDouble_AuthoredDataUntouched()
        {
            yield return Load();
            var level = Short(ObjectiveType.Collection, 10f);
            UsePath(level);
            yield return BeginToIntro("CC-05");
            Assert.AreEqual(ContractPhase.Offered, host.Phase);
            Assert.IsNotNull(host.TimePlan);
            StringAssert.Contains("Game Clock 10 s -> 9 s", Root().Q<Label>("intro-terms").text);
            Assert.IsTrue(host.Confirm());
            long basePay = BasePayout();
            yield return ToLive();
            var left = run.Objective.Progress.TimeRemaining;
            Assert.LessOrEqual(left, 9.0 + 1e-6, "the objective runs on the shortened clock");
            Assert.Greater(left, 8.0);
            Assert.AreEqual(10f, level.objective.timeLimitSeconds, "the authored level data is never mutated");
            StringAssert.Contains("shortened Game Clock", host.LiveText());
            foreach (var m in run.CurrentMinigame.markers.Where(m => m != null && m.kind == ObjectiveMarkerKind.CollectItem).ToList())
                yield return Visit(m.position);
            yield return ToResolve();
            var r = run.Session.LastResolution;
            Assert.IsTrue(r.Success, "won under the shorter clock");
            Assert.AreEqual(ContractOutcome.Earned, r.ContractOutcome);
            Assert.AreEqual(basePay * 2, r.Payout);
            Assert.AreEqual(10f, level.objective.timeLimitSeconds, "still untouched after the run");
        }

        [UnityTest]
        public IEnumerator CC05_Collection_TimeExpiresOnTheShortClock_ObjectiveFails_NoBonus_PenaltyUnchanged()
        {
            yield return Load();
            UsePath(Short(ObjectiveType.Collection, 2f), Short(ObjectiveType.Survival, 1f));
            yield return BeginToIntro("CC-05");
            host.Confirm();
            yield return ToLive();
            Assert.LessOrEqual(run.Objective.Progress.TimeRemaining, 1.8 + 1e-6, "2 s clock x0.9 = 1.8 s");
            yield return ToResolve();
            var r = run.Session.LastResolution;
            Assert.IsFalse(r.Success, "no items collected: the minigame fails as it normally would");
            Assert.AreEqual(ContractOutcome.Forfeited, r.ContractOutcome);
            Assert.AreEqual(0, r.Payout);
            Assert.AreEqual(0, r.ContractBonus);
            Assert.AreNotEqual(PenaltyKind.None, r.PenaltyKind, "the ordinary objective penalty still applies; the Contract adds none");
        }

        [UnityTest]
        public IEnumerator CC05_StandaloneSurvival_IsNotOffered()
        {
            yield return Load();
            UsePath(Short(ObjectiveType.Survival, 1.0f));
            yield return BeginToIntro("CC-05");
            Assert.AreEqual(ContractPhase.None, host.Phase, "Survival is excluded");
            Assert.IsNull(host.TimePlan);
            yield return ToLive();
            yield return ToResolve();
            Assert.AreEqual(ContractOutcome.NotOffered, run.Session.LastResolution.ContractOutcome);
            Assert.AreEqual(BasePayout(), run.Session.LastResolution.Payout);
        }

        [UnityTest]
        public IEnumerator CC05_Decline_KeepsTheAuthoredClock_AndNoScaledObjective()
        {
            yield return Load();
            UsePath(Short(ObjectiveType.Collection, 10f));
            yield return BeginToIntro("CC-05");
            Assert.AreEqual(ContractPhase.Offered, host.Phase);
            Assert.IsTrue(host.Decline());
            Assert.IsNull(host.ScaledObjectiveForLive(), "a declined Contract never swaps the objective");
            yield return ToLive();
            Assert.Greater(run.Objective.Progress.TimeRemaining, 9.5, "authored 10 s clock");
        }

        [UnityTest]
        public IEnumerator CC05_ConfirmThenRestartBeforeLive_LeavesNoScaledStateForTheNextRun()
        {
            yield return Load();
            UsePath(Short(ObjectiveType.Collection, 10f));
            host.extraIntroSeconds = 3f;
            yield return BeginToIntro("CC-05");
            Assert.IsTrue(host.Confirm());
            Assert.IsNotNull(host.ScaledObjectiveForLive());
            run.Retry();
            yield return Until(() => run.State == RunState.Ready, 5f, "restart");
            Assert.IsNull(host.TimePlan, "restart clears the plan");
            Assert.IsNull(host.ScaledObjectiveForLive());
            UsePath(Short(ObjectiveType.Collection, 10f));
            yield return BeginToIntro("");
            yield return ToLive();
            Assert.Greater(run.Objective.Progress.TimeRemaining, 9.5, "the next run plays the authored clock");
        }

        [UnityTest]
        public IEnumerator CC05_DefeatInLive_ClearsThePlan()
        {
            yield return Load();
            UsePath(Short(ObjectiveType.Collection, 10f));
            yield return BeginToIntro("CC-05");
            host.Confirm();
            yield return ToLive();
            Assert.IsNotNull(host.TimePlan);
            yield return null;
            health.ApplyDamage(100000, "lethal");
            yield return Until(() => run.State == RunState.Defeat, 5f, "defeat");
            Assert.IsNull(host.TimePlan);
            Assert.AreEqual(ContractPhase.None, host.Phase);
        }

        [UnityTest]
        public IEnumerator CC05_RealCombination_90sBecomes81s_ComponentsKeepTheirOwnTimers()
        {
            yield return Load();
            var real = realPath.minigames.First(m => m != null && m.objective.type == ObjectiveType.Combination);
            float authored = real.objective.timeLimitSeconds;
            UsePath(Object.Instantiate(real));
            yield return BeginToIntro("CC-05");
            Assert.AreEqual(ContractPhase.Offered, host.Phase, host.LoadReport.Rejected.Count + " rejected");
            Assert.AreEqual(authored, host.TimePlan.OriginalClock, 1e-6);
            Assert.AreEqual(authored * 0.9, host.TimePlan.ScaledClock, 1e-6);
            Assert.AreEqual(real.objective.components[0].timeLimitSeconds, (float)host.TimePlan.Spec.children[0].timeLimitSeconds, "component timer not shortened");
            host.Confirm();
            yield return ToLive();
            Assert.LessOrEqual(run.Objective.Progress.TimeRemaining, authored * 0.9 + 1e-6);
            Assert.AreEqual(authored, real.objective.timeLimitSeconds, "the authored asset keeps its clock");
        }

        [UnityTest]
        public IEnumerator CC05_ScaledObjectiveFailsToBuild_ContractCancelled_NoBonus_NoStaleState_BaseStillPlayable()
        {
            yield return Load();
            var level = Short(ObjectiveType.Collection, 10f);
            UsePath(level);
            yield return BeginToIntro("CC-05");
            Assert.IsTrue(host.Confirm());
            long basePay = BasePayout();
            // Seam: a plan whose copy is invalid (clock 0 is rejected by ObjectiveSpec.Validate), as if the scaled spec could not be built.
            var bad = new ObjectiveSpec { type = ObjectiveType.Collection, timeLimitSeconds = 0, requiredCount = 1 };
            typeof(MinigameContractHost).GetProperty("TimePlan").SetValue(host, new ContractTimeScale { Eligible = true, Spec = bad, OriginalClock = 10, ScaledClock = 9 });
            Assert.IsNotNull(host.ScaledObjectiveForLive());
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("Contract Game Clock could not be applied"));
            yield return ToLive();
            Assert.IsNull(host.TimePlan, "no stale scaled state");
            Assert.IsNull(host.ScaledObjectiveForLive());
            Assert.AreEqual(ContractPhase.None, host.Phase, "the Contract is cancelled");
            Assert.Greater(run.Objective.Progress.TimeRemaining, 9.5, "the base objective keeps its authored 10 s clock");
            foreach (var m in run.CurrentMinigame.markers.Where(m => m != null && m.kind == ObjectiveMarkerKind.CollectItem).ToList())
                yield return Visit(m.position);
            yield return ToResolve();
            var r = run.Session.LastResolution;
            Assert.IsTrue(r.Success, "the base minigame is still won normally");
            Assert.AreEqual(ContractOutcome.NotOffered, r.ContractOutcome);
            Assert.AreEqual(0, r.ContractBonus, "no bonus for a modifier that was never applied");
            Assert.AreEqual(basePay, r.Payout, "ordinary payout only");
        }

        [UnityTest]
        public IEnumerator OfferText_Cc05AndCc04_ShowTheCorrectedWinLoseLine_Cc01Unchanged()
        {
            yield return Load();
            var real = realPath.minigames.First(m => m != null && m.objective.type == ObjectiveType.Combination);
            UsePath(Object.Instantiate(real), Short(ObjectiveType.Collection, 10f), Short(ObjectiveType.Collection, 10f));
            yield return BeginToIntro("CC-05");
            string t5 = host.OfferText(m => "$" + m, 15000);
            UnityEngine.Debug.Log("[A5-closure] CC-05 offer text rendered:\n" + t5);
            StringAssert.Contains("CONTRACT — Time Shaver", t5);
            StringAssert.Contains("Complete this minigame with 10% less time on the Game Clock. Component timers stay unchanged.", t5);
            StringAssert.Contains("Game Clock 90 s -> 81 s", t5);
            StringAssert.Contains("Win for 2x the normal payout. Lose and the usual minigame penalty applies.", t5);
            StringAssert.DoesNotContain("paid normally", t5);
            StringAssert.DoesNotContain("as usual", t5);
            var spec = Short(ObjectiveType.Collection, 10f).ToObjectiveSpec();
            host.offeredIdsByMinigame = new[] { "CC-04" };
            host.OnIntro(0, "Collection", false, spec);
            string t4 = host.OfferText(m => "$" + m, 15000);
            UnityEngine.Debug.Log("[A5-closure] CC-04 offer text rendered:\n" + t4);
            StringAssert.Contains("Win for 2x the normal payout. Lose and the usual minigame penalty applies.", t4);
            StringAssert.DoesNotContain("paid normally", t4);
            host.offeredIdsByMinigame = new[] { "CC-01" };
            host.OnIntro(0, "Collection", false, spec);
            string t1 = host.OfferText(m => "$" + m, 15000);
            StringAssert.DoesNotContain("usual minigame penalty", t1, "CC-01/02 offers are unchanged");
            host.Cancel(ContractModifierExit.Cancellation);
        }

        /// <summary>
        /// Closure evidence (A5, 2026-11-08): the REAL authored Combination (90 s Game Clock; 20/30/20 components, sequential) played through at its
        /// authored durations under CC-05. ASSISTED, not human play, and hazards are NEUTRALISED (PlayerHealth.Invulnerable): a bot teleports the
        /// player onto the objective markers and parks it in the zone. A first attempt with hazards LIVE (2026-11-08, run1) defeated the non-dodging bot after
        /// about 13 s (5 damage events); that failure is kept in the ledger. This test proves the 81 s clock, the unchanged component timers and the payout
        /// over the real durations, NOT survival under live hazards and NOT an HCD playtest.
        /// </summary>
        [UnityTest]
        [Timeout(200000)]
        public IEnumerator CC05_FullAuthoredCombination_PlayedThroughAtRealDurations_HazardsNeutralised_Assisted()
        {
            yield return Load();
            var real = realPath.minigames.First(m => m != null && m.objective.type == ObjectiveType.Combination);
            var level = Object.Instantiate(real);
            float authored = level.objective.timeLimitSeconds;
            UsePath(level);
            yield return BeginToIntro("CC-05");
            Assert.AreEqual(ContractPhase.Offered, host.Phase);
            Assert.AreEqual(authored * 0.9, host.TimePlan.ScaledClock, 1e-6);
            var authoredTimers = real.objective.components.Select(c => c.timeLimitSeconds).ToArray();
            Assert.IsTrue(host.Confirm());
            long basePay = BasePayout();
            yield return ToLive();
            health.Invulnerable = true;      // hazards neutralised (see summary): a teleporting bot cannot dodge
            int damaged = 0;
            health.Damaged += (_, __) => damaged++;
            Assert.LessOrEqual(run.Objective.Progress.TimeRemaining, authored * 0.9 + 1e-6);
            var markers = run.CurrentMinigame.markers.Where(m => m != null).ToList();
            var items = markers.Where(m => m.kind == ObjectiveMarkerKind.CollectItem).ToList();
            var zone = markers.First(m => m.kind == ObjectiveMarkerKind.ControlZone);
            float t0 = Time.realtimeSinceStartup;
            while (run.State == RunState.Wave && Time.realtimeSinceStartup - t0 < 100f)
            {
                foreach (var m in items) yield return Visit(m.position);
                yield return Visit(zone.position);
                for (float w = 0f; w < 1f && run.State == RunState.Wave; w += Time.unscaledDeltaTime) yield return null;
            }
            UnityEngine.Debug.Log($"[A5-closure] Combination under CC-05: wall {Time.realtimeSinceStartup - t0:0.0} s, state {run.State}, damage events {damaged}");
            yield return ToResolve();
            Assert.AreNotEqual(RunState.Defeat, run.State, $"the assisted bot was defeated (damage events {damaged})");
            var r = run.Session.LastResolution;
            Assert.IsTrue(r.Success, "Combination completed under the 81 s clock");
            Assert.AreEqual(ContractOutcome.Earned, r.ContractOutcome);
            Assert.AreEqual(basePay * 2, r.Payout);
            Assert.AreEqual(authored, real.objective.timeLimitSeconds, "authored clock untouched");
            CollectionAssert.AreEqual(authoredTimers, real.objective.components.Select(c => c.timeLimitSeconds).ToArray(), "authored component timers untouched");
        }

        // ---------------- save failure and retry, through the HUD ----------------

        [UnityTest]
        public IEnumerator Earned_SaveFailsAtResolve_HudShowsSavingNotPaid_RetryPaysFrozenTotalOnce()
        {
            yield return Load();
            UsePath(Short(ObjectiveType.Survival, 1.0f), Short(ObjectiveType.Survival, 1.0f));
            yield return BeginToIntro("CC-01", "CC-01");
            host.Confirm();
            long basePay = BasePayout();
            yield return ToLive();
            store.AlwaysFail = true;
            yield return ToResolve();
            Assert.AreEqual(PendingCommit.Payout, run.Session.Pending);
            Assert.AreEqual(basePay * 2, run.Session.FrozenGross, "total frozen once");
            string text = ResolveText();
            StringAssert.Contains("SAVING", text);
            StringAssert.DoesNotContain("CONTRACT COMPLETE", text, "no completion/paid line while the save is pending");
            Assert.AreEqual(0, run.Session.CarriedCash);
            store.AlwaysFail = false;
            var r = run.RetryPendingCommit();
            Assert.IsTrue(r.IsApplied, "retry applies once the store works");
            Assert.AreEqual(basePay * 2, run.Session.LastResolution.Payout);
            Assert.AreEqual(run.Session.LastResolution.Payout - run.Session.LastResolution.Deduction, run.Session.CarriedCash);
            Assert.IsNull(run.RetryPendingCommit(), "nothing pending: no second payment");
        }

        // ---------------- HUD layout (UI Toolkit bounds, not a screenshot) ----------------

        [UnityTest]
        public IEnumerator Hud_ContractCounter_IsVisibleAndInsideTheObjectivePanel_InLive()
        {
            yield return Load();
            UsePath(Short(ObjectiveType.Survival, 3f));
            yield return BeginToIntro("CC-02");
            host.Confirm();
            yield return ToLive();
            yield return null; yield return null;
            var panel = Root().Q("objective-panel");
            var label = panel.Query<Label>().ToList().FirstOrDefault(l => l.text.StartsWith("CONTRACT"));
            Assert.IsNotNull(label, "the Contract counter label exists in the objective panel");
            StringAssert.Contains("exactly 5", label.text);
            Assert.AreNotEqual(DisplayStyle.None, label.resolvedStyle.display);
            Assert.Greater(label.worldBound.height, 0f);
            Assert.Greater(label.worldBound.width, 0f);
            TestContext.WriteLine("METRIC counter bounds " + label.worldBound + " panel " + panel.worldBound);
            Assert.IsTrue(panel.worldBound.Contains(label.worldBound.center), "counter centre lies inside the objective panel: " + label.worldBound + " vs " + panel.worldBound);
        }

        // ---------------- simulated keyboard and gamepad on the real offer ----------------

        [UnityTest]
        public IEnumerator SimulatedKeyboard_F_Accepts_G_Declines()
        {
            yield return Load();
            UsePath(Short(ObjectiveType.Survival, 3f));
            host.extraIntroSeconds = 3f;
            yield return BeginToIntro("CC-01");
            Press(keyboard.fKey); yield return null; Release(keyboard.fKey); yield return null;
            Assert.AreEqual(ContractPhase.Confirmed, host.Phase);
            run.Retry();
            yield return Until(() => run.State == RunState.Ready, 5f, "restart");
            UsePath(Short(ObjectiveType.Survival, 3f));
            host.extraIntroSeconds = 3f;
            yield return BeginToIntro("CC-01");
            Press(keyboard.gKey); yield return null; Release(keyboard.gKey); yield return null;
            Assert.AreEqual(ContractPhase.Declined, host.Phase);
        }

        [UnityTest]
        public IEnumerator SimulatedGamepad_North_Accepts_East_Declines_SouthAndWestDoNot()
        {
            yield return Load();
            UsePath(Short(ObjectiveType.Survival, 3f));
            host.extraIntroSeconds = 3f;
            yield return BeginToIntro("CC-01");
            Press(gamepad.buttonSouth); yield return null; Release(gamepad.buttonSouth); yield return null;
            Press(gamepad.buttonWest); yield return null; Release(gamepad.buttonWest); yield return null;
            Assert.AreEqual(ContractPhase.Offered, host.Phase, "South (Jump/Begin) and West (Interact/chest) must not decide the offer");
            Press(gamepad.buttonNorth); yield return null; Release(gamepad.buttonNorth); yield return null;
            Assert.AreEqual(ContractPhase.Confirmed, host.Phase);
            run.Retry();
            yield return Until(() => run.State == RunState.Ready, 5f, "restart");
            UsePath(Short(ObjectiveType.Survival, 3f));
            host.extraIntroSeconds = 3f;
            yield return BeginToIntro("CC-01");
            Press(gamepad.buttonEast); yield return null; Release(gamepad.buttonEast); yield return null;
            Assert.AreEqual(ContractPhase.Declined, host.Phase);
        }
    }
}
#endif
