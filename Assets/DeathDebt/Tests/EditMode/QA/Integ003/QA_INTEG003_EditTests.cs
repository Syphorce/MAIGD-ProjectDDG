using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using DeathDebt.Core.Economy;
using DeathDebt.Core.MinigameContracts;
using DeathDebt.Core.Objectives;
using DeathDebt.Core.Profile;
using DeathDebt.Core.Progression;
using DeathDebt.Core.Run;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace DeathDebt.Tests.QA.Integ003
{
    /// <summary>
    /// TNC-INTEG-003 — INDEPENDENT QA (agent QA1) EditMode tests. Derived from REQUIREMENTS, not from the implementation:
    /// order TNC-INTEG-003 §1 rulings 6–7, §3.2 invariants, §4 F01–F05 acceptance, HCD rulings R1–R3 (2026-11-15) and the
    /// design records 01_Architecture_Decision_Record.md / 02a_Interface_Lock_and_File_Ownership.md (public API names only).
    /// Traceability: Gate evidence qa\QA1_test_design.md. Failing expectations are kept failing (CLAUDE.md, independent QA).
    /// Every test is synchronous and fast (no Play Mode); the two scene tests open one scene additively and close it.
    /// </summary>
    [Category("QA_INTEG003")]
    public class QA_INTEG003_EditTests
    {
        // ------------------------------------------------------------------------------------------------------------
        // Asset paths and protected hashes
        // ------------------------------------------------------------------------------------------------------------
        const string RoutePath = "Assets/DeathDebt/Integration/Data/INTEG003_Path_FullRoute_TEMP.asset";
        const string Integ003BalancePath = "Assets/DeathDebt/Integration/Data/INTEG003_RunBalance_TEMP.asset";
        const string G4PathAsset = "Assets/DeathDebt/Settings/NormalPath_G4.asset";
        const string IntegScenePath = "Assets/DeathDebt/Scenes/Experimental Scenes/TNC_INTEG003_FullPath_Candidate.unity";
        const string Env01ScenePath = "Assets/DeathDebt/Scenes/Experimental Scenes/TNC_ENV01_StagingSlice.unity";
        const string HcdLevelScenePath = "Assets/DeathDebt/Scenes/Experimental Scenes/TNC_HCDLevel01_Integrated_Candidate.unity";
        const string Exp1BScenePath = "Assets/DeathDebt/Scenes/Experimental Scenes/Exp1B_Arena.unity";
        const string ContractJsonFolder = "Assets/DeathDebt/Resources/MinigameContracts";
        const string CannonProfilePath = "Assets/DeathDebt/Settings/CannonProfile_Default.asset";

        // Order §3.1 (protected original scene, MGPS-002 baseline begins 541352...) — value given by the QA order.
        const string Env01SceneSha = "541352933317e00f5d63be780987b0680f4618d004ec07f89fa7eaee79c473a2";
        // Order §3.1 (protected MGPS-002 candidate) — value given by the QA order.
        const string HcdLevelSceneSha = "c44c3cee16c741d6c486d189aef694eccf957dd3658a2b2b17618859629d3380";
        // protected_snapshot\baseline_tracked_sha256.txt (HEAD d962887, 2026-11-15T15:45:12-05:00).
        const string Exp1BSceneSha = "1fa0c8aff2c605528673df06dfd41841aa4faa424d83ab20411f99b844977057";
        const string G4PathSha = "5a732838bf546b3350c90baf6f0eb29bff19a3fd6fa4bcaffc0b06b8c89a6d60";

        // Contract records are NOT listed in baseline_tracked_sha256.txt, so QA1 computed them on 2026-11-15 with sha256sum:
        //  CRLF = the working-tree bytes (core.autocrlf=true); LF = `git show HEAD:<path>` (blob at d962887).
        //  QA1 verified CRLF == HEAD blob with LF->CRLF conversion, i.e. both hashes describe the HEAD content.
        static readonly Dictionary<string, string[]> ContractJsonSha = new Dictionary<string, string[]>
        {
            { "CC-01.json", new[] { "b052793bc84dd0e74b1939230e3315433f2623306669b3106fc84a4251242d3e", "4268cfb0ddabdd3d2402c81e3078f6bb6105bbed9a779e1c830795f97d24fbf7" } },
            { "CC-02.json", new[] { "08be0f0cdd787f1e31ff6ea694bce1fafad499af8044850c5e9cd4e0376a3ee1", "9fdb4aed8a6ef1068949d2b1d069f1ca7cd91af1713023fa08a09880b0243a1b" } },
            { "CC-04.json", new[] { "833114735b10d874b9e64966ca471b31681c8ced97cb0c59f93ef3ce2d751f74", "70b04ba66c5cecd787672a799d48f0afa386dc0b5e01256b8253cc90ddeb07c5" } },
            { "CC-05.json", new[] { "4416130f3d85c11a7fed6dac9c5b72bdaa27e43d0ff04203905f106c85155c41", "effa402994a6c6b869c224b09630950114b59bd783c1bd0b7b2e3d1eb156938d" } },
        };

        // ------------------------------------------------------------------------------------------------------------
        // Helpers
        // ------------------------------------------------------------------------------------------------------------
        const long StartDebt = 1000000; // ProfileData.StartingDebt (APPROVED GDD 8.4)

        struct Ledger
        {
            public long Debt, Wallet, Carried;
            public override string ToString() => $"debt={Debt} wallet={Wallet} carried={Carried}";
        }

        static Ledger Snap(EconomyService e) => new Ledger { Debt = e.Debt, Wallet = e.Wallet, Carried = e.CarriedCash };

        static EconomyService NewEconomy(IProfileStore store = null)
        {
            var profile = new ProfileService(store ?? new MemoryProfileStore());
            profile.RetryDelay = null;
            profile.Load();
            return new EconomyService(profile, UpgradeCatalog.CreateTemp(), ContractCatalog.CreateTemp(), new EconomyConfig());
        }

        static RunSession NewSession(EconomyService eco, long[] payouts, bool multiPurchase, bool hasFinale = false, string runId = null)
        {
            var terms = payouts.Select((p, i) => new MinigameTerms { Name = "qa" + i, Payout = p, Penalty = PenaltyKind.None }).ToList();
            var s = new RunSession(eco, new EconomyConfig(), new RunBalance { IntermissionMultiPurchase = multiPurchase }, terms,
                                   runId ?? Guid.NewGuid().ToString("N"), 0, hasFinale);
            Assert.IsTrue(s.Start().IsApplied, "run start");
            return s;
        }

        /// <summary>Plays minigame 0 of a fresh session to success and lands in the intermission (no Contract).</summary>
        static RunSession SessionInIntermission(EconomyService eco, bool multiPurchase, long firstPayout = 100000)
        {
            var s = NewSession(eco, new[] { firstPayout, 10000L, 10000L }, multiPurchase);
            Assert.IsTrue(s.BeginLive());
            Assert.IsNotNull(s.ResolveObjective(true, 100, 100));
            Assert.IsNull(s.CompleteResolve(100));
            Assert.AreEqual(RunPhase.Intermission, s.Phase);
            return s;
        }

        static string Sha256OfFile(string assetPath)
        {
            using (var sha = SHA256.Create())
            using (var fs = File.OpenRead(Path.GetFullPath(assetPath)))
            {
                var b = sha.ComputeHash(fs);
                var sb = new StringBuilder(b.Length * 2);
                foreach (var x in b) sb.Append(x.ToString("x2"));
                return sb.ToString();
            }
        }

        static T Load<T>(string path) where T : UnityEngine.Object
        {
            var a = AssetDatabase.LoadAssetAtPath<T>(path);
            Assert.IsNotNull(a, "asset missing: " + path);
            return a;
        }

        static ObjectiveSpec SurvivalSpec(double s = 20) => new ObjectiveSpec { type = ObjectiveType.Survival, timeLimitSeconds = s };
        static ObjectiveSpec CollectionSpec(double s = 30) => new ObjectiveSpec { type = ObjectiveType.Collection, timeLimitSeconds = s, requiredCount = 1 };

        /// <summary>
        /// Runs <paramref name="body"/> in a scratch scene and leaves nothing behind.
        /// QA1 Revision 1 (harness defect, no assertion changed): Unity refuses
        /// <c>EditorSceneManager.NewScene(..., NewSceneMode.Additive)</c> while an untitled, unsaved scene is loaded, which is
        /// exactly the Test Runner's own EditMode scratch scene (run QA1_01: 8 tests threw InvalidOperationException before
        /// any assertion). When such an untitled scene is loaded, the body now runs in it (made active for the call) and
        /// every root GameObject the body added is destroyed afterwards; the previously active scene is restored. A Single
        /// NewScene was rejected because it would close the user's open scenes and discard unsaved edits. Only when no
        /// untitled scene is loaded is a temporary additive scene created, as before, and closed without saving.
        /// </summary>
        static void InTempScene(Action body)
        {
            var prev = SceneManager.GetActiveScene();
            Scene scratch = default;
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var s = SceneManager.GetSceneAt(i);
                if (s.IsValid() && s.isLoaded && string.IsNullOrEmpty(s.path)) { scratch = s; break; }
            }
            if (scratch.IsValid())
            {
                var rootsBefore = new HashSet<GameObject>(scratch.GetRootGameObjects());
                try
                {
                    SceneManager.SetActiveScene(scratch);
                    body();
                }
                finally
                {
                    foreach (var go in scratch.GetRootGameObjects())
                        if (!rootsBefore.Contains(go)) UnityEngine.Object.DestroyImmediate(go);
                    if (prev.IsValid() && prev.isLoaded) SceneManager.SetActiveScene(prev);
                }
                return;
            }

            var temp = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            try
            {
                SceneManager.SetActiveScene(temp);
                body();
            }
            finally
            {
                if (prev.IsValid() && prev.isLoaded) SceneManager.SetActiveScene(prev);
                EditorSceneManager.CloseScene(temp, true);
            }
        }

        static MinigameContractHost NewHost(GameObject go, bool waitForDecision, params string[] ids)
        {
            var host = go.AddComponent<MinigameContractHost>();
            host.waitForDecision = waitForDecision;
            host.offeredIdsByMinigame = ids;
            host.offersEnabled = true;
            host.EnsureCatalog();
            return host;
        }

        // ============================================================================================================
        // R2 + §3.2 Rewards: exactly-once payout per stage; race bonus XOR Contract; never 3x; never 4x
        // ============================================================================================================

        const long RaceBase = 30000; // route race payout (TEMP), used as the base for the money arithmetic

        /// <summary>
        /// One race stage resolved through the authoritative path (DecidePayout policy helper -> the ONE RunSession.ResolveObjective).
        /// Expected multiple of the base payout per R2 (mutually exclusive, configurable, default Exclusive) and the ADR row
        /// "Race bonus": the sphere bonus is folded in only when no standard Contract is confirmed for the stage.
        /// </summary>
        [TestCase(ContractOutcome.NotOffered, false, 1, TestName = "R2_Race_NoContract_NoBonus_PaysBase")]
        [TestCase(ContractOutcome.NotOffered, true, 2, TestName = "R2_Race_NoContract_Bonus_Pays2x_Not3x")]
        [TestCase(ContractOutcome.Declined, true, 2, TestName = "R2_Race_DeclinedContract_Bonus_Pays2x")]
        [TestCase(ContractOutcome.Earned, true, 2, TestName = "R2_Race_EarnedContract_PlusBonus_Pays2x_Never4x")]
        [TestCase(ContractOutcome.Earned, false, 2, TestName = "R2_Race_EarnedContract_NoBonus_Pays2x")]
        [TestCase(ContractOutcome.Forfeited, true, 1, TestName = "R2_Race_ForfeitedContract_Bonus_NoStack_PaysBase")]
        [TestCase(ContractOutcome.Forfeited, false, 1, TestName = "R2_Race_ForfeitedContract_PaysBase")]
        public void R2_RaceStage_PaysExactlyOnce_BonusAndContractNeverStack(ContractOutcome contract, bool bonusEarned, int expectedMultiple)
        {
            var eco = NewEconomy();
            var s = NewSession(eco, new[] { RaceBase }, multiPurchase: false);
            Assert.IsTrue(s.BeginLive());
            var before = Snap(eco);

            var terms = ExternalObjectiveEvaluator.DecidePayout(RaceBonusContractPolicies.Default, true, contract, 2m, bonusEarned, 2m);
            var res = s.ResolveObjective(true, 100, 100, terms.Outcome, terms.Multiplier);
            Assert.IsNotNull(res, "first resolution");
            var after = Snap(eco);

            long gross = (before.Debt - after.Debt) + (after.Carried - before.Carried);
            Assert.AreEqual(RaceBase * expectedMultiple, gross, $"gross paid into the ledger ({contract}, bonus={bonusEarned}) {before} -> {after}");
            Assert.AreEqual(RaceBase * expectedMultiple, res.Payout, "resolution payout");
            Assert.AreNotEqual(RaceBase * 3, gross, "never 3x (base + 2x bonusCash)");
            Assert.AreNotEqual(RaceBase * 4, gross, "never 4x (Contract 2x stacked with sphere 2x)");
            Assert.LessOrEqual(gross, RaceBase * 2, "never more than 2x");
            Assert.AreEqual(before.Wallet, after.Wallet, "wallet moves only at the victory bank");

            // Exactly once: a second report, a retry and a duplicate resolve change nothing.
            Assert.IsNull(s.ResolveObjective(true, 100, 100, ContractOutcome.Earned, 2m), "second resolve refused");
            Assert.IsNull(s.RetryPendingCommit(), "nothing pending");
            var afterRepeat = Snap(eco);
            Assert.AreEqual(after.Debt, afterRepeat.Debt);
            Assert.AreEqual(after.Carried, afterRepeat.Carried);
            Assert.AreEqual(1, s.Stats.MinigamesCleared);
            Assert.AreEqual(RaceBase * expectedMultiple, s.Stats.PayoutsGross, "stats count the payout once");

            // Last stage: the bank moves exactly the carried cash to the wallet, once.
            var bank = s.CompleteResolve(100);
            Assert.IsNotNull(bank);
            Assert.IsTrue(bank.IsApplied);
            Assert.AreEqual(after.Carried, eco.Wallet - before.Wallet, "banked = carried");
            Assert.IsNull(s.CompleteResolve(100), "bank once");
            Assert.AreEqual(after.Carried, eco.Wallet - before.Wallet, "no second bank");
        }

        [Test]
        public void R2_DecidePayout_Exhaustive_NeverStacks_AndFailureNeverPaysBonus()
        {
            var outcomes = (ContractOutcome[])Enum.GetValues(typeof(ContractOutcome));
            decimal[] mults = { 1m, 2m, 3m };
            foreach (var policy in new[] { RaceBonusContractPolicy.Exclusive, (RaceBonusContractPolicy)99 })
                foreach (bool success in new[] { true, false })
                    foreach (var c in outcomes)
                        foreach (var cm in mults)
                            foreach (bool bonus in new[] { true, false })
                                foreach (var bm in mults)
                                {
                                    var t = ExternalObjectiveEvaluator.DecidePayout(policy, success, c, cm, bonus, bm);
                                    string ctx = $"policy={policy} success={success} contract={c} x{cm} bonus={bonus} x{bm}";
                                    long total = MinigameContractReward.Total(RaceBase, t.Outcome, t.Multiplier);
                                    long allowed = RaceBase * (long)Math.Max(c == ContractOutcome.Earned ? cm : 1m, bonus ? bm : 1m);
                                    Assert.LessOrEqual(total, allowed, "no stacking: " + ctx);
                                    if (!success) Assert.IsFalse(t.RaceBonusApplied, "failed stage never gets the race bonus: " + ctx);
                                    bool contractConfirmed = c == ContractOutcome.Earned || c == ContractOutcome.Forfeited;
                                    if (contractConfirmed) Assert.IsFalse(t.RaceBonusApplied, "Exclusive: a confirmed Contract excludes the race bonus: " + ctx);
                                    if (policy != RaceBonusContractPolicy.Exclusive) Assert.IsTrue(t.PolicyFellBack, "unapproved policy falls back (R2): " + ctx);
                                }
        }

        [Test]
        public void R2_Policy_IsConfigurable_DefaultExclusive()
        {
            Assert.AreEqual(RaceBonusContractPolicy.Exclusive, RaceBonusContractPolicies.Default, "R2 default = mutually exclusive");
            Assert.AreEqual(0, (int)RaceBonusContractPolicy.Exclusive, "unset serialized data must read as Exclusive");
            var ev = new ExternalObjectiveEvaluator(SurvivalSpec(1), "course.race");
            Assert.AreEqual(RaceBonusContractPolicy.Exclusive, ev.ContractPolicy);
            ev.SetContractPolicy(RaceBonusContractPolicy.Exclusive); // a setting (data), not a hard-coded constant
            ev.Begin();
            ev.SetContractPolicy((RaceBonusContractPolicy)99);
            Assert.AreEqual(RaceBonusContractPolicy.Exclusive, ev.ContractPolicy, "policy cannot change once the stage has begun");
        }

        [TestCase(ContractOutcome.NotOffered, TestName = "F04_FailedBase_NoContract_NoBonus_NoPayout")]
        [TestCase(ContractOutcome.Earned, TestName = "F04_FailedBase_ContractEarnedFlag_StillNoBonus")]
        [TestCase(ContractOutcome.Forfeited, TestName = "F04_FailedBase_ContractForfeited_NoBonus")]
        public void F04_FailedBaseObjective_NeverPaysABonus(ContractOutcome contract)
        {
            var eco = NewEconomy();
            var s = NewSession(eco, new[] { RaceBase, 10000L }, multiPurchase: false);
            Assert.IsTrue(s.BeginLive());
            var before = Snap(eco);
            var terms = ExternalObjectiveEvaluator.DecidePayout(RaceBonusContractPolicies.Default, false, contract, 2m, true, 2m);
            var res = s.ResolveObjective(false, 100, 100, terms.Outcome, terms.Multiplier);
            Assert.IsNotNull(res);
            Assert.AreEqual(0, res.Payout, "no payout on failure");
            Assert.AreEqual(0, res.ContractBonus, "no Contract bonus on failure");
            Assert.IsFalse(terms.RaceBonusApplied, "no race bonus on failure");
            var after = Snap(eco);
            Assert.LessOrEqual(after.Carried, before.Carried, "failure never adds cash");
            Assert.AreEqual(before.Debt, after.Debt, "failure never reduces debt");
            Assert.AreEqual(before.Wallet, after.Wallet);
        }

        [Test]
        public void F04_CoreTracker_BaseFailure_ForfeitsEvenWhenCountMet()
        {
            var def = MinigameContractDefinition.CleanTake(); // CC-01 semantics: zero health-loss events
            var t = new MinigameContractTracker(def);
            Assert.IsTrue(t.Offer("Survival", false));
            Assert.IsTrue(t.Confirm());
            t.BeginLive();
            var r = t.Freeze(false);
            Assert.AreEqual(ContractOutcome.Forfeited, r.Outcome, "a failed base objective forfeits the Contract bonus");
            Assert.AreSame(r, t.Freeze(true), "freeze is idempotent: a later success cannot turn it into Earned");
        }

        // ============================================================================================================
        // §3.2 Time + ADR: ExternalObjectiveEvaluator has no clock and resolves once; missing provider => fail, no payout
        // ============================================================================================================

        [Test]
        public void T32_ExternalEvaluator_HasNoClock()
        {
            // The race level authors a 1 s Survival spec; a Survival evaluator would succeed after 1 s. The external one must not.
            var ev = new ExternalObjectiveEvaluator(SurvivalSpec(1), "course.race");
            ev.Begin();
            Assert.AreEqual(ObjectiveStatus.Running, ev.Status);
            for (int i = 0; i < 10; i++) ev.Tick(1000, ObjectiveFrame.Empty);
            Assert.AreEqual(ObjectiveStatus.Running, ev.Status, "time never resolves an external objective");
            Assert.AreEqual(0d, ev.Elapsed, "Tick never advances a clock");
            Assert.IsFalse(ev.Progress.HasTimeLimit, "no time limit of its own on the HUD");
            ev.SetElapsed(42.5);
            Assert.AreEqual(42.5, ev.Elapsed, 1e-9, "elapsed is only a mirror of the external clock");
            Assert.AreEqual(ObjectiveStatus.Running, ev.Status);
        }

        [Test]
        public void T32_ExternalEvaluator_ResolvesOnce_Success()
        {
            var ev = new ExternalObjectiveEvaluator(SurvivalSpec(1), "course.race");
            ev.ReportSucceeded();
            Assert.AreEqual(ObjectiveStatus.NotStarted, ev.Status, "cannot resolve before the stage begins");
            ev.Begin();
            ev.SetBonus(true, 2m);
            ev.ReportSucceeded();
            Assert.AreEqual(ObjectiveStatus.Succeeded, ev.Status);
            ev.ReportFailed(ObjectiveFailReason.TimeExpired);
            ev.ReportSucceeded();
            Assert.AreEqual(ObjectiveStatus.Succeeded, ev.Status, "first resolution is final");
            ev.SetBonus(false, 1m);
            Assert.IsTrue(ev.BonusEarned, "bonus cannot change after resolution");
            Assert.AreEqual(2m, ev.BonusMultiplier);
        }

        [Test]
        public void T32_ExternalEvaluator_ResolvesOnce_Failure()
        {
            var ev = new ExternalObjectiveEvaluator(SurvivalSpec(1), "course.race");
            ev.Begin();
            ev.ReportFailed(ObjectiveFailReason.TimeExpired);
            ev.ReportSucceeded();
            ev.SetBonus(true, 2m);
            Assert.AreEqual(ObjectiveStatus.Failed, ev.Status);
            Assert.AreEqual(ObjectiveFailReason.TimeExpired, ev.FailReason);
            Assert.IsFalse(ev.BonusEarned, "a failed stage cannot gain a bonus afterwards");
        }

        [Test]
        public void ADR_MissingProvider_StageFails_NoPayout_NeverSurvival()
        {
            const string missingId = "qa1.integ003.missing.ruleset";
            Assert.IsFalse(ExternalRulesetRegistry.TryGet(missingId, out _), "precondition: nothing registered for the QA id");

            // (a) The real RSM call site (private; reflection by the documented name). Inconclusive only if it was renamed.
            var method = typeof(RunStateMachine).GetMethod("CreateExternalObjective", BindingFlags.NonPublic | BindingFlags.Instance);
            IObjectiveEvaluator ev = null;
            if (method != null)
            {
                InTempScene(() =>
                {
                    var go = new GameObject("QA1_RSM");
                    var rsm = go.AddComponent<RunStateMachine>();
                    var lv = ScriptableObject.CreateInstance<DeathDebtLevelDefinition>();
                    try
                    {
                        lv.displayName = "QA1 missing ruleset level";
                        lv.externalRulesetId = missingId;
                        LogAssert.Expect(LogType.Error, new Regex(Regex.Escape(missingId)));
                        ev = (IObjectiveEvaluator)method.Invoke(rsm, new object[] { lv, SurvivalSpec(1) });
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(lv);
                        UnityEngine.Object.DestroyImmediate(go);
                    }
                });
            }
            else
            {
                ev = ExternalObjectiveEvaluator.CreateUnavailable(SurvivalSpec(1), missingId, "UNAVAILABLE");
                TestContext.WriteLine("NOTE: RunStateMachine.CreateExternalObjective not found by reflection; tested the Core fallback only.");
            }

            Assert.IsNotNull(ev, "the run must get an evaluator, never an exception");
            Assert.IsInstanceOf<ExternalObjectiveEvaluator>(ev, "never silently replaced by a Survival evaluator");
            ev.Begin();
            Assert.AreEqual(ObjectiveStatus.Failed, ev.Status, "missing provider => the stage fails as soon as it begins");
            for (int i = 0; i < 5; i++) ev.Tick(100, ObjectiveFrame.Empty);
            Assert.AreEqual(ObjectiveStatus.Failed, ev.Status);

            var eco = NewEconomy();
            var s = NewSession(eco, new[] { RaceBase, 10000L }, multiPurchase: false);
            s.BeginLive();
            var before = Snap(eco);
            var res = s.ResolveObjective(ev.Status == ObjectiveStatus.Succeeded, 100, 100);
            Assert.IsFalse(res.Success);
            Assert.AreEqual(0, res.Payout, "no payout");
            Assert.AreEqual(before.Debt, eco.Debt);
            Assert.LessOrEqual(eco.CarriedCash, before.Carried);
            if (method == null) Assert.Inconclusive("RSM call site not reachable by reflection; Core fallback PASSED.");
        }

        // ============================================================================================================
        // F05 — multi-purchase intermission (flag ON) and one primary choice (flag OFF)
        // ============================================================================================================

        [Test]
        public void F05_On_TwoPurchases_RepayAfterBuy_BuyAfterRepay_ExactLedger()
        {
            var eco = NewEconomy();
            var s = SessionInIntermission(eco, multiPurchase: true);
            Assert.IsTrue(s.MultiPurchase, "RunBalance flag reaches the session");
            var l0 = Snap(eco);
            Assert.AreEqual(95000, l0.Carried, "100000 payout - 5% deduction");
            Assert.AreEqual(StartDebt - 5000, l0.Debt);

            var b1 = s.Buy("QA-A", 20000);
            Assert.IsTrue(b1.IsApplied, "first purchase " + b1.Reason);
            var l1 = Snap(eco);
            Assert.AreEqual(l0.Carried - 20000, l1.Carried); Assert.AreEqual(l0.Debt, l1.Debt); Assert.AreEqual(l0.Wallet, l1.Wallet);

            var r1 = s.Repay(10000);
            Assert.IsTrue(r1.IsApplied, "repay after buy " + r1.Reason);
            var l2 = Snap(eco);
            Assert.AreEqual(l1.Carried - 10000, l2.Carried); Assert.AreEqual(l1.Debt - 10000, l2.Debt); Assert.AreEqual(l1.Wallet, l2.Wallet);

            var b2 = s.Buy("QA-B", 30000);
            Assert.IsTrue(b2.IsApplied, "second purchase, after repay " + b2.Reason);
            var l3 = Snap(eco);
            Assert.AreEqual(l2.Carried - 30000, l3.Carried); Assert.AreEqual(l2.Debt, l3.Debt);

            var r2 = s.Repay(5000);
            Assert.IsTrue(r2.IsApplied, "a second repayment in the same visit");
            var l4 = Snap(eco);
            Assert.AreEqual(l3.Carried - 5000, l4.Carried); Assert.AreEqual(l3.Debt - 5000, l4.Debt);

            Assert.AreEqual(2, s.Stats.CardsBought);
            Assert.AreEqual(50000, s.Stats.CardSpend);
            Assert.AreEqual(15000, s.Stats.Repaid);
            Assert.AreEqual(30000, eco.CarriedCash);
            Assert.AreEqual(StartDebt - 5000 - 15000, eco.Debt);
            Assert.AreEqual(0, eco.Wallet, "nothing banked mid-run");
            Assert.IsTrue(s.ContinueToNext(), "explicit Continue after purchases");
            Assert.AreEqual(l4.Carried, eco.CarriedCash, "Continue moves no money");
        }

        [Test]
        public void F05_On_CannotOverspend_EveryRequestCheckedAgainstCurrentCash()
        {
            var eco = NewEconomy();
            var s = SessionInIntermission(eco, multiPurchase: true);
            var l0 = Snap(eco);
            var over = s.Buy("QA-A", l0.Carried + 1);
            Assert.IsTrue(over.IsRejected); Assert.AreEqual(RejectReason.InsufficientFunds, over.Reason);
            Assert.AreEqual(l0.Carried, eco.CarriedCash, "rejected purchase changes nothing");
            Assert.IsFalse(s.CanBuy("QA-A", l0.Carried + 1));

            Assert.IsTrue(s.Buy("QA-A", 60000).IsApplied);
            Assert.IsFalse(s.CanBuy("QA-B", 40000), "affordability refreshed after the purchase");
            var b = s.Buy("QA-B", 40000);
            Assert.IsTrue(b.IsRejected, "35000 left: a 40000 purchase must fail"); Assert.AreEqual(RejectReason.InsufficientFunds, b.Reason);
            Assert.AreEqual(l0.Carried - 60000, eco.CarriedCash);

            var r = s.Repay(1000000); // more than carried: capped at the carried cash, never below zero
            Assert.IsTrue(r.IsApplied);
            Assert.AreEqual(0, eco.CarriedCash, "repay is capped by carried cash");
            Assert.AreEqual(l0.Debt - (l0.Carried - 60000), eco.Debt);
            var after = Snap(eco);
            Assert.IsTrue(s.Buy("QA-C", 1).IsRejected, "nothing left to spend");
            Assert.IsTrue(s.Repay(1).IsRejected, "nothing left to repay with");
            Assert.IsTrue(s.BuyHeal(50, 100).IsRejected, "heal not affordable");
            Assert.AreEqual(after.Carried, eco.CarriedCash); Assert.AreEqual(after.Debt, eco.Debt);
            Assert.GreaterOrEqual(eco.CarriedCash, 0);
        }

        [Test]
        public void F05_On_DuplicateTransaction_AppliesOnce()
        {
            var eco = NewEconomy();
            var s = SessionInIntermission(eco, multiPurchase: true);
            var l0 = Snap(eco);
            var first = s.Buy("QA-A", 20000);
            Assert.IsTrue(first.IsApplied);
            var again = s.Buy("QA-A", 20000);
            Assert.IsFalse(again.IsApplied, "the same offer twice in one visit is not charged twice");
            Assert.AreEqual(l0.Carried - 20000, eco.CarriedCash);
            Assert.AreEqual(1, s.Stats.CardsBought);
            // Replaying the exact transaction id at the economy (e.g. a double-submitted click) never applies twice.
            var replay = eco.Spend(first.TransactionId, 20000);
            Assert.IsTrue(replay.IsDuplicate, "same tx id => Duplicate, got " + replay.Status + " " + replay.Reason);
            Assert.AreEqual(l0.Carried - 20000, eco.CarriedCash);

            var rep = s.Repay(10000);
            Assert.IsTrue(rep.IsApplied);
            var replayRepay = eco.Repay(rep.TransactionId, 10000);
            Assert.IsTrue(replayRepay.IsDuplicate, "repay tx replay => Duplicate");
            Assert.AreEqual(l0.Debt - 10000, eco.Debt, "debt changed once");
        }

        [Test]
        public void F05_On_ContinueWithoutPurchase()
        {
            var eco = NewEconomy();
            var s = SessionInIntermission(eco, multiPurchase: true);
            var l0 = Snap(eco);
            Assert.IsTrue(s.CanContinue, "no-purchase exit allowed");
            Assert.IsTrue(s.ContinueToNext());
            Assert.AreEqual(RunPhase.MinigameIntro, s.Phase);
            Assert.AreEqual(1, s.Index);
            Assert.AreEqual(l0.Carried, eco.CarriedCash); Assert.AreEqual(l0.Debt, eco.Debt);
            Assert.IsFalse(s.ContinueToNext(), "Continue only once");
        }

        [Test]
        public void F05_On_PersistsDebtOnce_AcrossRelaunch()
        {
            string dir = Path.Combine(Path.GetTempPath(), "qa1_integ003_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "profile.json");
            try
            {
                var eco = NewEconomy(new FileProfileStore(path));
                var s = SessionInIntermission(eco, multiPurchase: true);
                Assert.IsTrue(s.Buy("QA-A", 20000).IsApplied);
                Assert.IsTrue(s.Repay(30000).IsApplied);
                Assert.IsTrue(s.Repay(5000).IsApplied);
                long debt = eco.Debt;
                Assert.AreEqual(StartDebt - 5000 - 35000, debt);

                var relaunched = new ProfileService(new FileProfileStore(path));
                relaunched.Load();
                Assert.AreEqual(debt, relaunched.Debt, "debt on disk equals the in-run ledger after relaunch");
                Assert.AreEqual(0, relaunched.Wallet, "nothing banked");
            }
            finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
        }

        [Test]
        public void F05_Off_KeepsOnePrimaryChoice()
        {
            var eco = NewEconomy();
            var s = SessionInIntermission(eco, multiPurchase: false);
            Assert.IsFalse(s.MultiPurchase);
            Assert.IsFalse(s.ContinueToNext(), "flag OFF: Continue needs the primary choice (approved GDD §5.4)");
            Assert.IsTrue(s.Buy("QA-A", 20000).IsApplied);
            var l1 = Snap(eco);
            var b2 = s.Buy("QA-B", 1000);
            Assert.IsTrue(b2.IsRejected); Assert.AreEqual(RejectReason.ChoiceAlreadyMade, b2.Reason);
            var r = s.Repay(1000);
            Assert.IsTrue(r.IsRejected); Assert.AreEqual(RejectReason.ChoiceAlreadyMade, r.Reason);
            Assert.AreEqual(l1.Carried, eco.CarriedCash); Assert.AreEqual(l1.Debt, eco.Debt);
            Assert.IsTrue(s.ContinueToNext());
        }

        // ============================================================================================================
        // F04 — Contract offer gate, one decision per offer, arm delay, tracker wording, Finale / CC-05 eligibility
        // ============================================================================================================

        [Test]
        public void F04_OfferGate_WaitsIndefinitely_ArmDelayAtLeast035()
        {
            Assert.GreaterOrEqual(ContractOfferGate.MinArmSeconds, 0.35);
            Assert.GreaterOrEqual(new ContractOfferGate(0.0).ArmSeconds, 0.35, "arm delay can never be configured below 0.35 s");
            Assert.GreaterOrEqual(new ContractOfferGate(double.NaN).ArmSeconds, 0.35);
            var g = new ContractOfferGate();
            g.Open(100);
            Assert.IsTrue(g.HoldsIntro(100 + 24 * 3600, false), "no input for a day: still waiting (no timed dismissal)");
            Assert.IsTrue(g.IsOpen);
            Assert.AreEqual(ContractDecision.None, g.Decision, "waiting is never a decision");
            Assert.IsFalse(g.CanDecideFromInput(100.30), "a press inside the arm delay cannot decide");
            Assert.IsTrue(g.CanDecideFromInput(100.40));
        }

        [Test]
        public void F04_OfferGate_OneDecisionPerOffer_HeldKeyConsumed()
        {
            var g = new ContractOfferGate();
            g.Open(10);
            Assert.IsTrue(g.Decide(ContractDecision.Accepted, 11));
            Assert.IsFalse(g.Decide(ContractDecision.Accepted, 11.02), "held confirm cannot accept twice");
            Assert.IsFalse(g.Decide(ContractDecision.Declined, 11.05), "no decline after accept");
            Assert.AreEqual(ContractDecision.Accepted, g.Decision);
            Assert.IsTrue(g.HoldsIntro(11.1, true), "inside the arm delay");
            Assert.IsTrue(g.HoldsIntro(12.5, true), "key still held: the press is consumed, the next panel cannot advance");
            Assert.IsFalse(g.HoldsIntro(12.6, false), "released after the arm delay: intro resumes");
            Assert.IsFalse(g.HoldsIntro(13.0, true), "a NEW press later does not re-hold");
        }

        [Test]
        public void F04_Host_WaitForDecisionOn_HoldsWithNoInput_OneDecision()
        {
            InTempScene(() =>
            {
                var go = new GameObject("QA1_ContractHost");
                try
                {
                    var host = NewHost(go, true, "CC-01");
                    Assert.GreaterOrEqual(host.decisionArmSeconds, 0.35f);
                    var minAttr = typeof(MinigameContractHost).GetField("decisionArmSeconds").GetCustomAttribute<MinAttribute>();
                    Assert.IsNotNull(minAttr, "decisionArmSeconds must be clamped by [Min]");
                    Assert.GreaterOrEqual(minAttr.min, 0.35f);

                    host.OnIntro(0, ObjectiveType.Survival.ToString(), false, SurvivalSpec());
                    Assert.AreEqual(ContractPhase.Offered, host.Phase, "CC-01 offered on stage 1");
                    double now = Time.unscaledTimeAsDouble;
                    Assert.IsTrue(host.HoldsIntro(now + 3600), "no input for an hour: the Intro is still held");
                    Assert.AreEqual(0f, host.ExtraIntroSecondsFor(0, false, "Survival", SurvivalSpec()), "the hold replaces a reading countdown");
                    Assert.IsTrue(host.Confirm(), "explicit Accept");
                    Assert.IsFalse(host.Confirm(), "second Accept refused");
                    Assert.IsFalse(host.Decline(), "Decline after Accept refused");
                    Assert.AreEqual(ContractPhase.Confirmed, host.Phase);
                    Assert.AreEqual(ContractDecision.Accepted, host.LastDecision);
                    double t = Time.unscaledTimeAsDouble;
                    Assert.IsTrue(host.HoldsIntro(t + 0.1), "arm delay after the decision");
                    Assert.IsFalse(host.HoldsIntro(t + 0.6), "intro resumes after the arm delay (no key held)");
                }
                finally { UnityEngine.Object.DestroyImmediate(go); }
            });
        }

        [Test]
        public void F04_Host_WaitForDecisionOff_ApprovedBehaviour_NeverHolds()
        {
            InTempScene(() =>
            {
                var go = new GameObject("QA1_ContractHost_Off");
                try
                {
                    var plain = go.AddComponent<MinigameContractHost>();
                    Assert.IsFalse(plain.waitForDecision, "default is the approved behaviour (OFF)");
                    UnityEngine.Object.DestroyImmediate(plain);
                    var host = NewHost(go, false, "CC-01");
                    host.OnIntro(0, "Survival", false, SurvivalSpec());
                    Assert.AreEqual(ContractPhase.Offered, host.Phase);
                    Assert.IsFalse(host.HoldsIntro(Time.unscaledTimeAsDouble + 3600));
                }
                finally { UnityEngine.Object.DestroyImmediate(go); }
            });
        }

        [Test]
        public void F04_Host_LapsedOffer_IsNeverConsent()
        {
            InTempScene(() =>
            {
                var go = new GameObject("QA1_ContractHost_Lapse");
                try
                {
                    var host = NewHost(go, true, "CC-01");
                    host.OnIntro(0, "Survival", false, SurvivalSpec());
                    host.OnLive(); // forced Live with the offer still undecided (tools)
                    Assert.AreNotEqual(ContractPhase.Live, host.Phase, "undecided offer never becomes an accepted Contract");
                    var r = host.Freeze(true);
                    Assert.IsTrue(r == null || r.Outcome != ContractOutcome.Earned, "no bonus without explicit Accept");
                }
                finally { UnityEngine.Object.DestroyImmediate(go); }
            });
        }

        [Test]
        public void F04_Finale_NeverOffersAContract()
        {
            var report = MinigameContractCatalog.LoadFromResources();
            Assert.Greater(report.Loaded.Count, 0, "catalog loads");
            foreach (var c in report.Loaded)
                foreach (ObjectiveType type in Enum.GetValues(typeof(ObjectiveType)))
                    Assert.IsFalse(new MinigameContractTracker(c.Definition).Offer(type.ToString(), true),
                        $"{c.Definition.Id} offered on a Finale ({type})");

            InTempScene(() =>
            {
                var go = new GameObject("QA1_ContractHost_Finale");
                try
                {
                    foreach (var id in new[] { "CC-01", "CC-02", "CC-05" })
                    {
                        var host = NewHost(go, true, id);
                        host.OnIntro(0, "Collection", true, CollectionSpec());
                        Assert.AreEqual(ContractPhase.None, host.Phase, id + " offered on the Finale");
                        Assert.IsNull(host.Current);
                        Assert.AreEqual(0f, host.ExtraIntroSecondsFor(0, true, "Collection", CollectionSpec()));
                        UnityEngine.Object.DestroyImmediate(host);
                    }
                }
                finally { UnityEngine.Object.DestroyImmediate(go); }
            });
        }

        [Test]
        public void F04_CC05_NeverOnSurvival()
        {
            var cc05 = MinigameContractCatalog.LoadFromResources().Loaded.FirstOrDefault(c => c.Definition.Id == "CC-05");
            Assert.IsNotNull(cc05, "CC-05 record loads");
            Assert.IsFalse(new MinigameContractTracker(cc05.Definition).Offer("Survival", false), "core rule");

            InTempScene(() =>
            {
                var go = new GameObject("QA1_ContractHost_CC05");
                try
                {
                    var host = NewHost(go, true, "CC-05");
                    host.OnIntro(0, "Survival", false, SurvivalSpec());
                    Assert.AreEqual(ContractPhase.None, host.Phase, "CC-05 must not be offered on Survival");
                    Assert.AreEqual(0f, host.ExtraIntroSecondsFor(0, false, "Survival", SurvivalSpec()));
                    host.OnIntro(0, "Collection", false, CollectionSpec());
                    Assert.AreEqual(ContractPhase.Offered, host.Phase, "control: CC-05 is offered on a timed non-Survival objective");
                }
                finally { UnityEngine.Object.DestroyImmediate(go); }
            });
        }

        [Test]
        public void F04_TrackerWording_NeverEarnedBeforeResolution()
        {
            var notEarned = new Regex(@"(?<!not )\bearned\b", RegexOptions.IgnoreCase);
            foreach (ContractPhase phase in Enum.GetValues(typeof(ContractPhase)))
            {
                if (phase == ContractPhase.Frozen) continue; // the resolution boundary
                foreach (ContractOutcome outcome in Enum.GetValues(typeof(ContractOutcome)))
                    foreach (ContractMetric metric in Enum.GetValues(typeof(ContractMetric)))
                        for (int target = 0; target <= 5; target += 5)
                            for (int count = 0; count <= 7; count++)
                            {
                                var st = ContractTrackerRules.StateOf(phase, outcome, metric, count, target);
                                string ctx = $"{phase}/{outcome}/{metric} {count}/{target}";
                                Assert.AreNotEqual(ContractTrackerState.Earned, st, "EARNED before resolution: " + ctx);
                                Assert.IsFalse(ContractTrackerRules.Wording(st).ToUpperInvariant().Contains("EARNED"), "wording: " + ctx);
                                Assert.IsFalse(notEarned.IsMatch(ContractTrackerRules.ProgressText(st, metric, count, target)), "progress text: " + ctx);
                            }
            }
            Assert.AreEqual(ContractTrackerState.OnTarget,
                ContractTrackerRules.StateOf(ContractPhase.Live, ContractOutcome.Pending, ContractMetric.HitInstances, 5, 5),
                "count target met before the base objective resolves = ON TARGET");
            foreach (var e in new[] { ContractTrackerEvent.Accepted, ContractTrackerEvent.OnTarget, ContractTrackerEvent.Failed })
                Assert.IsFalse(notEarned.IsMatch(ContractTrackerRules.DetailFor(e)), "expansion line for " + e + " claims earned");
            Assert.AreEqual(ContractTrackerState.Earned,
                ContractTrackerRules.StateOf(ContractPhase.Frozen, ContractOutcome.Earned, ContractMetric.HitInstances, 5, 5),
                "EARNED is allowed after resolution");
            Assert.AreNotEqual(ContractTrackerState.Earned,
                ContractTrackerRules.StateOf(ContractPhase.Frozen, ContractOutcome.Forfeited, ContractMetric.HitInstances, 5, 5));

            var model = new ContractTrackerModel();
            model.Observe(ContractTrackerState.Active, 0);
            Assert.AreNotEqual(ContractTrackerEvent.Completed, model.Observe(ContractTrackerState.OnTarget, 1), "on-target is not completion");
        }

        // ============================================================================================================
        // F03 — truthful cannon cues: Warn -> Fire -> (Lock|Homing) -> End, exactly one End; D1 / D2 regressions
        // ============================================================================================================

        static List<CannonCue> Record(out CannonCueTracker tracker)
        {
            var list = new List<CannonCue>();
            tracker = new CannonCueTracker(c => list.Add(c));
            return list;
        }

        static string Phases(IEnumerable<CannonCue> cues) => string.Join(">", cues.Select(c => c.Phase.ToString()));

        [TestCase(HazardSteering.Linear, "Warn>Fire>End", TestName = "F03_Cue_Linear_WarnFireEnd")]
        [TestCase(HazardSteering.TargetSnapshot, "Warn>Fire>Lock>End", TestName = "F03_Cue_HalfMoon_WarnFireLockEnd")]
        [TestCase(HazardSteering.BoundedHoming, "Warn>Fire>Homing>End", TestName = "F03_Cue_Cone_WarnFireHomingEnd")]
        public void F03_CueOrder_PerFamily_ExactlyOneEnd(HazardSteering family, string expected)
        {
            var cues = Record(out var t);
            var projectile = new object();
            int id = t.BeginShot(family, HazardKind.Cube, "qa-cannon", null, Vector3.zero, 0.9f, 0.9f);
            Assert.Greater(id, 0);
            Assert.IsTrue(t.Launched(id, projectile, Vector3.one, family == HazardSteering.TargetSnapshot ? (Vector3?)new Vector3(1, 0, 1) : null, 3f, false));
            Assert.IsFalse(t.Launched(id, projectile, Vector3.one, null, 3f, false), "one Fire per launch");
            t.ProjectileFinished(projectile, Vector3.zero, false);
            t.ProjectileFinished(projectile, Vector3.zero, true);
            t.WarningReleased(id);
            t.EndAll(CannonCueEndReason.Reset);
            Assert.AreEqual(expected, Phases(cues));
            Assert.AreEqual(1, cues.Count(c => c.Phase == CannonCuePhase.End), "exactly one End");
            Assert.IsTrue(cues.All(c => c.ShotId == id), "all phases belong to one shot");
            Assert.IsTrue(cues.All(c => c.Family == family));
            Assert.AreEqual(0, t.OpenShots);
        }

        [Test]
        public void F03_Cue_CancelledBeforeLaunch_WarnEnd_NoLateFire()
        {
            var cues = Record(out var t);
            int id = t.BeginShot(HazardSteering.Linear, HazardKind.Cube, "qa", null, Vector3.zero, 1f, 1f);
            t.WarningReleased(id);
            Assert.IsFalse(t.Launched(id, new object(), Vector3.zero, null, 0f, false), "no Fire after the warning was cancelled");
            t.EndAll(CannonCueEndReason.Reset);
            Assert.AreEqual("Warn>End", Phases(cues));
            Assert.AreEqual(CannonCueEndReason.Cancelled, cues.Last().EndReason);
        }

        [Test]
        public void F03_Cue_TimedHoming_EndsOnce_WhenSteeringStops()
        {
            var cues = Record(out var t);
            var p = new object();
            int id = t.BeginShot(HazardSteering.BoundedHoming, HazardKind.Cone, "qa", null, Vector3.zero, 1f, 1f);
            t.Launched(id, p, Vector3.zero, null, 1.5f, true);
            t.TickHoming(_ => 1.0f);
            Assert.AreEqual("Warn>Fire>Homing", Phases(cues), "still steering at 1.0 s");
            t.TickHoming(_ => 1.6f);
            t.ProjectileFinished(p, Vector3.zero, false);
            Assert.AreEqual("Warn>Fire>Homing>End", Phases(cues));
            Assert.AreEqual(CannonCueEndReason.HomingStopped, cues.Last().EndReason);
        }

        [Test]
        public void F03_Cue_Reset_ClosesEveryOpenShot_Once()
        {
            var cues = Record(out var t);
            int a = t.BeginShot(HazardSteering.Linear, HazardKind.Cube, "a", null, Vector3.zero, 1f, 1f);
            int b = t.BeginShot(HazardSteering.TargetSnapshot, HazardKind.HalfMoon, "b", null, Vector3.zero, 1f, 1f);
            var pb = new object();
            t.Launched(b, pb, Vector3.zero, Vector3.one, 0f, false);
            t.EndAll(CannonCueEndReason.Reset);
            t.EndAll(CannonCueEndReason.Reset);
            t.ProjectileFinished(pb, Vector3.zero, false);
            Assert.AreEqual(1, cues.Count(c => c.ShotId == a && c.Phase == CannonCuePhase.End));
            Assert.AreEqual(1, cues.Count(c => c.ShotId == b && c.Phase == CannonCuePhase.End));
            Assert.AreEqual(0, t.OpenShots, "no stale marker after a reset");
        }

        [Test]
        public void F03_D1_RetractWhileHidden_CancelsScheduledDeploy()
        {
            InTempScene(() =>
            {
                var go = new GameObject("QA1_D1_Cannon");
                try
                {
                    var m = go.AddComponent<CannonMount>();
                    Assert.AreEqual(CannonMount.MountState.Hidden, m.State);
                    m.ScheduleDeploy(0.6f);
                    Assert.IsTrue(m.IsDeployScheduled, "precondition: deploy scheduled during the cue lead");
                    m.BeginRetract(); // wave end / defeat inside the cue lead
                    Assert.IsFalse(m.IsDeployScheduled, "D1: the pending deploy must be cancelled");
                    Assert.AreEqual(CannonMount.MountState.Hidden, m.State);
                }
                finally { UnityEngine.Object.DestroyImmediate(go); }
            });
        }

        [Test]
        public void F03_D2_DisabledCannon_IsNotBound_AndCannotFire()
        {
            var profile = Load<CannonProfile>(CannonProfilePath);
            InTempScene(() =>
            {
                var root = new GameObject("QA1_D2_Registry");
                var level = ScriptableObject.CreateInstance<DeathDebtLevelDefinition>();
                try
                {
                    var reg = root.AddComponent<CannonRegistry>();
                    reg.profile = profile;
                    level.cannons = new List<PlacedCannon>
                    {
                        new PlacedCannon { cannonId = "qa-on", enabled = true, label = "QA On", family = HazardKind.Cube, position = new Vector3(0, -50, 0) },
                        new PlacedCannon { cannonId = "qa-off", enabled = false, label = "QA Off", family = HazardKind.Cube, position = new Vector3(5, -50, 0) },
                    };
                    reg.Build(level);
                    Assert.AreEqual(2, reg.Mounts.Count);
                    Assert.IsNotNull(reg.Find("qa-on"), "enabled cannon is found");
                    Assert.IsNull(reg.Find("qa-off"), "D2: a disabled cannon must not be bound (its warning would never end)");
                    Assert.IsTrue(reg.IsDisabled("qa-off"));
                    var off = reg.Mounts.First(mm => mm.Record.cannonId == "qa-off");
                    Assert.IsFalse(HazardSpawner.CanEverFire(off), "an inactive cannon can never fire");
                    Assert.IsTrue(HazardSpawner.CanEverFire(reg.Find("qa-on")));
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(root);
                    UnityEngine.Object.DestroyImmediate(level);
                }
            });
        }

        // ============================================================================================================
        // F05 — Combination briefing lists every component and its limit; compact counters keep the limit
        // ============================================================================================================

        [Test]
        public void F05_Briefing_ListsEveryCombinationComponent_AndItsLimit()
        {
            var spec = new ObjectiveSpec
            {
                type = ObjectiveType.Combination, timeLimitSeconds = 40, order = CombinationOrder.Simultaneous,
                children = new List<ObjectiveSpec>
                {
                    new ObjectiveSpec { type = ObjectiveType.Survival, timeLimitSeconds = 20 },
                    new ObjectiveSpec { type = ObjectiveType.Collection, timeLimitSeconds = 30, requiredCount = 5 },
                    new ObjectiveSpec { type = ObjectiveType.AreaControl, timeLimitSeconds = 25, requiredSeconds = 8 },
                },
            };
            string text = ObjectiveBriefing.FullInstruction(spec);
            StringAssert.Contains("20 s", text, "Survival limit");
            StringAssert.Contains("5 items", text, "Collection target");
            StringAssert.Contains("30 s", text, "Collection limit");
            StringAssert.Contains("8 s", text, "Area Control target");
            StringAssert.Contains("25 s", text, "Area Control limit");
            StringAssert.Contains("40 s", text, "overall clock");
            for (int i = 1; i <= 3; i++) StringAssert.Contains(i + ". ", text, "numbered component " + i);
        }

        [Test]
        public void F05_Briefing_LiveCannonAlley_EveryComponentAndLimit_InFullAndCompactText()
        {
            var lv = Load<DeathDebtLevelDefinition>("Assets/DeathDebt/Experimental/EnvStaging/ENV01_CannonAlley.asset");
            var spec = lv.ToObjectiveSpec();
            Assert.AreEqual(ObjectiveType.Combination, spec.type);
            string overall = ObjectiveBriefing.Seconds(spec.timeLimitSeconds);
            string text = ObjectiveBriefing.FullInstruction(spec);
            StringAssert.Contains(overall, text, "overall clock in the brief");
            string[] lines = text.Split('\n');
            for (int i = 0; i < spec.children.Count; i++)
            {
                var c = spec.children[i];
                string line = lines.FirstOrDefault(l => l.StartsWith((i + 1) + ". ")) ?? "";
                Assert.IsNotEmpty(line, $"component {i + 1} listed:\n{text}");
                if (c.type == ObjectiveType.Collection) StringAssert.Contains(c.requiredCount.ToString(), line);
                if (c.type == ObjectiveType.AreaControl) StringAssert.Contains(ObjectiveBriefing.Seconds(c.requiredSeconds), line);
                bool inherits = c.timeLimitSeconds >= spec.timeLimitSeconds && spec.timeLimitSeconds > 0;
                if (inherits) StringAssert.Contains("overall clock", line, "an inherited limit names the overall clock");
                else StringAssert.Contains(ObjectiveBriefing.Seconds(c.timeLimitSeconds), line, "own limit");
            }

            var ev = ObjectiveFactory.Create(spec);
            ev.Begin();
            ev.Tick(0.5, ObjectiveFrame.Empty);
            var p = ev.Progress;
            Assert.AreEqual(spec.children.Count, p.Children.Count);
            for (int i = 0; i < p.Children.Count; i++)
            {
                double lim = ObjectiveBriefing.ComponentLimit(spec, i);
                Assert.Greater(lim, 0);
                StringAssert.Contains(ObjectiveBriefing.Seconds(lim), ObjectiveBriefing.CompactLine(p.Children[i], lim), "compact counter keeps the limit (component " + (i + 1) + ")");
            }
        }

        // ============================================================================================================
        // F01 / §1.2 — route asset integrity, protected assets and scenes
        // ============================================================================================================

        [Test]
        public void F01_Route_FiveMinigames_InStatedOrder_RaceIsExternal_FinaleAndEnding()
        {
            var route = Load<NormalPathDefinition>(RoutePath);
            string[] expected =
            {
                "Assets/DeathDebt/Integration/Data/INTEG003_MG1_Survival_TEMP.asset",
                "Assets/DeathDebt/Experimental/EnvStaging/ENV02/ENV02_M02_LongRun.asset",
                "Assets/DeathDebt/Experimental/EnvStaging/ENV02/ENV02_M03_HighStakes.asset",
                "Assets/DeathDebt/Experimental/EnvStaging/ENV01_CannonAlley.asset",
                "Assets/DeathDebt/Integration/Data/INTEG003_MG5_Race_TEMP.asset",
            };
            ObjectiveType[] types = { ObjectiveType.Survival, ObjectiveType.Collection, ObjectiveType.AreaControl, ObjectiveType.Combination };
            double[] seconds = { 20, 11, 40, 16 };
            Assert.AreEqual(5, route.minigames.Count, "5 minigames");
            for (int i = 0; i < 5; i++)
            {
                Assert.IsNotNull(route.minigames[i], "minigame " + (i + 1));
                Assert.AreEqual(expected[i], AssetDatabase.GetAssetPath(route.minigames[i]), "order, minigame " + (i + 1));
            }
            for (int i = 0; i < 4; i++)
            {
                Assert.AreEqual(types[i], route.minigames[i].objective.type, "four families kept, minigame " + (i + 1));
                Assert.IsTrue(string.IsNullOrEmpty(route.minigames[i].externalRulesetId), "families stay normal objectives");
                Assert.AreEqual(seconds[i], route.minigames[i].ToObjectiveSpec().timeLimitSeconds, 1e-6, "approved duration unchanged, minigame " + (i + 1));
            }
            Assert.AreEqual("course.race", route.minigames[4].externalRulesetId, "race = fifth ruleset");
            Assert.AreEqual(30000, route.minigames[4].economy.payout, "race payout TEMP 30000");
            Assert.IsNotNull(route.finale);
            Assert.AreEqual("Assets/DeathDebt/Integration/Data/INTEG003_Finale_Gauntlet_TEMP.asset", AssetDatabase.GetAssetPath(route.finale));
            Assert.AreEqual(100, route.finale.ToObjectiveSpec().timeLimitSeconds, 1e-6);
            Assert.IsTrue(string.IsNullOrEmpty(route.finale.externalRulesetId));
            Assert.IsNotNull(route.ending);
            Assert.AreEqual("Assets/DeathDebt/Settings/Ending_G4.asset", AssetDatabase.GetAssetPath(route.ending));
            Assert.IsEmpty(route.Validate(), "route validates");
            Assert.AreEqual(Integ003BalancePath, AssetDatabase.GetAssetPath(route.balance));
        }

        [Test]
        public void F05_MultiPurchaseFlag_OnlyInIntegrationBalance_G4Unchanged()
        {
            var on = new List<string>();
            foreach (var guid in AssetDatabase.FindAssets("t:RunBalanceSettings"))
            {
                string p = AssetDatabase.GUIDToAssetPath(guid);
                var b = AssetDatabase.LoadAssetAtPath<RunBalanceSettings>(p);
                if (b != null && b.intermissionMultiPurchase) on.Add(p);
            }
            CollectionAssert.AreEqual(new[] { Integ003BalancePath }, on, "multi-purchase is ON only in the INTEG003 balance");
            Assert.IsTrue(Load<RunBalanceSettings>(Integ003BalancePath).ToRunBalance().IntermissionMultiPurchase);

            var g4 = Load<NormalPathDefinition>(G4PathAsset);
            Assert.AreEqual(4, g4.minigames.Count, "NormalPath_G4 keeps exactly 4 minigames");
            Assert.IsNotNull(g4.balance);
            Assert.IsFalse(g4.balance.intermissionMultiPurchase, "G4 balance flag OFF");
            foreach (var m in g4.minigames) Assert.IsTrue(m == null || string.IsNullOrEmpty(m.externalRulesetId), "no race in G4");
            Assert.AreEqual(G4PathSha, Sha256OfFile(G4PathAsset), "NormalPath_G4.asset bytes unchanged vs baseline");
        }

        [Test]
        public void R3_IntegrationBalance_EconomyIdenticalToG4()
        {
            var a = Load<RunBalanceSettings>(Integ003BalancePath);
            var g = Load<NormalPathDefinition>(G4PathAsset).balance;
            Assert.AreEqual(g.deductionRate, a.deductionRate, "deduction rate");
            Assert.AreEqual(g.luckPerDollarRepaid, a.luckPerDollarRepaid, "luck per dollar");
            Assert.AreEqual(g.zeroCashPenaltyPercent, a.zeroCashPenaltyPercent, "zero-cash penalty");
            Assert.AreEqual(g.healPrice, a.healPrice, "heal price");
            Assert.AreEqual(g.healBaseAmount, a.healBaseAmount);
            Assert.AreEqual(g.healLuckBonusPerLuck, a.healLuckBonusPerLuck);
            Assert.AreEqual(g.offersPerIntermission, a.offersPerIntermission);
            Assert.AreEqual(g.commonWeight, a.commonWeight); Assert.AreEqual(g.uncommonWeight, a.uncommonWeight); Assert.AreEqual(g.rareWeight, a.rareWeight);
            Assert.AreEqual(g.uncommonLuckBonus, a.uncommonLuckBonus); Assert.AreEqual(g.rareLuckBonus, a.rareLuckBonus);
        }

        [Test]
        public void F04_ContractJson_Unchanged()
        {
            var files = Directory.GetFiles(Path.GetFullPath(ContractJsonFolder), "*.json").Select(Path.GetFileName).OrderBy(n => n).ToArray();
            CollectionAssert.AreEqual(ContractJsonSha.Keys.OrderBy(n => n).ToArray(), files, "Contract record set unchanged");
            foreach (var kv in ContractJsonSha)
            {
                string h = Sha256OfFile(ContractJsonFolder + "/" + kv.Key);
                CollectionAssert.Contains(kv.Value, h, kv.Key + " bytes changed (sha256 " + h + ")");
            }
        }

        [Test]
        public void S31_ProtectedScenes_FileHashesUnchanged()
        {
            Assert.AreEqual(Env01SceneSha, Sha256OfFile(Env01ScenePath), "original TNC_ENV01_StagingSlice.unity");
            Assert.AreEqual(HcdLevelSceneSha, Sha256OfFile(HcdLevelScenePath), "MGPS-002 TNC_HCDLevel01_Integrated_Candidate.unity");
            Assert.AreEqual(Exp1BSceneSha, Sha256OfFile(Exp1BScenePath), "Exp1B_Arena.unity (baseline_tracked_sha256.txt)");
        }

        // ---- integration scene (opened additively, read-only, closed without saving) ----

        static List<Component> OfType(Scene s, string typeName)
        {
            var list = new List<Component>();
            foreach (var root in s.GetRootGameObjects())
                foreach (var c in root.GetComponentsInChildren<Component>(true))
                    if (c != null && c.GetType().Name == typeName) list.Add(c);
            return list;
        }

        static MinigameContractHost HostOf(RunStateMachine rsm) =>
            rsm.contractHost != null ? rsm.contractHost : rsm.GetComponent<MinigameContractHost>();

        static bool LiveEnabled(Component c) => c.gameObject.activeInHierarchy && (!(c is Behaviour b) || b.enabled);

        static object Field(object o, string name)
        {
            var f = o.GetType().GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.IsNotNull(f, o.GetType().Name + "." + name + " missing");
            return f.GetValue(o);
        }

        static void WithIntegrationScene(Action<Scene> body)
        {
            var existing = SceneManager.GetSceneByPath(IntegScenePath);
            bool openedHere = !(existing.IsValid() && existing.isLoaded);
            if (openedHere && EditorApplication.isPlayingOrWillChangePlaymode) Assert.Inconclusive("Play Mode active");
            var scene = openedHere ? EditorSceneManager.OpenScene(IntegScenePath, OpenSceneMode.Additive) : existing;
            try
            {
                Assert.IsTrue(scene.IsValid() && scene.isLoaded, "integration scene loads");
                body(scene);
            }
            finally
            {
                if (openedHere && scene.IsValid()) EditorSceneManager.CloseScene(scene, true);
            }
        }

        [Test, Category("QA_INTEG003_Scene")]
        public void F01_IntegrationScene_SingleOwners_AndWiring()
        {
            var route = Load<NormalPathDefinition>(RoutePath);
            WithIntegrationScene(scene =>
            {
                var rsms = OfType(scene, nameof(RunStateMachine));
                Assert.AreEqual(1, rsms.Count(LiveEnabled), "exactly one enabled RunStateMachine (single global run owner)");
                var rsm = (RunStateMachine)rsms.First(LiveEnabled);
                Assert.AreSame(route, rsm.path, "RSM plays the INTEG003 route");

                var courses = OfType(scene, "CourseRun");
                Assert.AreEqual(1, courses.Count, "exactly one CourseRun");
                var drivers = OfType(scene, "RaceStageDriver");
                Assert.AreEqual(1, drivers.Count, "exactly one RaceStageDriver");
                var d = drivers[0];
                Assert.IsTrue(LiveEnabled(d), "race driver enabled");
                Assert.AreSame(rsm, Field(d, "run") as UnityEngine.Object, "driver.run = the RSM");
                Assert.AreSame(courses[0], Field(d, "course") as UnityEngine.Object, "driver.course = the CourseRun");
                Assert.IsNotNull(Field(d, "courseSpawn") as Transform, "race spawn set");
                Assert.AreEqual(RaceBonusContractPolicy.Exclusive, (RaceBonusContractPolicy)Field(d, "contractPolicy"), "R2: candidate setting = Exclusive (serialized)");

                var routers = OfType(scene, "StageSpawnRouter");
                Assert.AreEqual(1, routers.Count, "exactly one StageSpawnRouter");
                var entries = (IList)Field(routers[0], "entries");
                var covered = new HashSet<DeathDebtLevelDefinition>();
                foreach (var e in entries)
                {
                    var lv = Field(e, "level") as DeathDebtLevelDefinition;
                    var sp = Field(e, "spawn") as Transform;
                    if (lv != null && sp != null) covered.Add(lv);
                }
                foreach (var m in route.minigames) Assert.IsTrue(covered.Contains(m), "spawn for stage " + (m != null ? m.name : "null"));
                Assert.IsTrue(covered.Contains(route.finale), "spawn for the finale");

                foreach (var t in new[] { nameof(ProfileHost), nameof(MetaFlowView), nameof(EndingView), nameof(NarrativeDirector) })
                    Assert.AreEqual(1, OfType(scene, t).Count(LiveEnabled), "exactly one enabled " + t);
                Assert.AreSame(OfType(scene, nameof(ProfileHost)).First(LiveEnabled), rsm.profileHost, "RSM saves through the scene ProfileHost");

                var host = HostOf(rsm);
                Assert.IsNotNull(host, "RSM has a Contract host (field or same GameObject, as RSM.Start resolves it)");
                Assert.IsTrue(host.waitForDecision, "waitForDecision ON in the candidate");
                Assert.GreaterOrEqual(host.decisionArmSeconds, 0.35f);
                Assert.AreEqual(1, OfType(scene, nameof(MinigameContractHost)).Count(LiveEnabled), "one Contract truth");
            });
        }

        [Test, Category("QA_INTEG003_Scene")]
        public void F04_IntegrationScene_ContractRotation_NoRaceOffer_NoCC05OnSurvival()
        {
            var route = Load<NormalPathDefinition>(RoutePath);
            WithIntegrationScene(scene =>
            {
                var rsm = (RunStateMachine)OfType(scene, nameof(RunStateMachine)).First(LiveEnabled);
                var host = HostOf(rsm);
                Assert.IsNotNull(host, "Contract host");
                var ids = host.offeredIdsByMinigame ?? new string[0];
                CollectionAssert.AreEqual(new[] { "CC-01", "CC-02", "CC-04", "CC-05" }, ids.Take(4).ToArray(), "rotation by stage index 0-3");
                int race = route.minigames.FindIndex(m => m != null && m.UsesExternalRuleset);
                Assert.AreEqual(4, race);
                Assert.IsTrue(race >= ids.Length || string.IsNullOrEmpty(ids[race]), "no Contract offer on the race stage");
                for (int i = 0; i < ids.Length && i < route.minigames.Count; i++)
                    if (ids[i] == "CC-05")
                        Assert.AreNotEqual(ObjectiveType.Survival, route.minigames[i].objective.type, "CC-05 placed on a Survival stage " + (i + 1));
            });
        }

        // ============================================================================================================
        // R3 — finale eligibility: fixture AND multi-run legitimate progression with the real economy
        // ============================================================================================================

        [Test]
        public void R3_Fixture_EligibleProfile_OffersFinaleAfterVictory()
        {
            var store = new MemoryProfileStore();
            var profile = new ProfileService(store) { RetryDelay = null };
            profile.Load();
            profile.Commit("qa1:fixture", d => { d.debt = 0; d.finalUnlocked = true; }); // CONTROLLED ELIGIBILITY FIXTURE (supplement only)
            var eco = new EconomyService(profile, UpgradeCatalog.CreateTemp(), ContractCatalog.CreateTemp(), new EconomyConfig());
            var s = NewSession(eco, new[] { 1000L }, false, hasFinale: true);
            s.BeginLive(); s.ResolveObjective(true, 100, 100); s.CompleteResolve(100);
            Assert.AreEqual(RunOutcome.NormalPathVictory, s.Outcome);
            Assert.IsTrue(s.FinaleOffered, "eligible profile is offered the finale after the bank");
            Assert.IsTrue(s.EnterFinale());
            Assert.IsTrue(s.BeginFinaleLive());
            var r = s.ResolveFinale(true);
            Assert.IsTrue(r.IsApplied);
            Assert.IsTrue(eco.FinaleWon);
            Assert.IsNull(s.ResolveFinale(true), "finale outcome once");
        }

        [TestCase(true, TestName = "R3_MultiRun_RepayAllEachIntermission_EventuallyEligible")]
        [TestCase(false, TestName = "R3_MultiRun_NeverRepay_DeductionOnly_EventuallyEligible")]
        public void R3_MultiRun_LegitimateProgression_EventuallyUnlocksFinale(bool repayEachIntermission)
        {
            var route = Load<NormalPathDefinition>(RoutePath);
            var bal = route.balance;
            var terms = route.minigames.Select(m => m.ToMinigameTerms()).ToList();
            var profile = new ProfileService(new MemoryProfileStore()) { RetryDelay = null };
            profile.Load();
            var cfg = bal.ToEconomyConfig();
            var eco = new EconomyService(profile, UpgradeCatalog.CreateTemp(), ContractCatalog.CreateTemp(), cfg);
            Assert.AreEqual(StartDebt, eco.Debt, "new profile starts at the approved debt");
            Assert.IsFalse(eco.FinalUnlocked);

            const int cap = 5000;
            int runs = 0;
            bool offeredOnUnlockRun = false;
            while (!eco.FinalUnlocked && runs < cap)
            {
                runs++;
                var s = new RunSession(eco, cfg, bal.ToRunBalance(), terms, "qa1-r3-" + runs, 0, true);
                Assert.IsTrue(s.Start().IsApplied);
                for (int i = 0; i < terms.Count; i++)
                {
                    Assert.IsTrue(s.BeginLive());
                    Assert.IsNotNull(s.ResolveObjective(true, 100, 100)); // strategy: every stage won, no Contract
                    s.CompleteResolve(100);
                    if (s.Phase == RunPhase.Intermission)
                    {
                        if (repayEachIntermission && s.CarriedCash > 0 && eco.Debt > 0) Assert.IsTrue(s.Repay(s.CarriedCash).IsApplied);
                        else s.Save();
                        Assert.IsTrue(s.ContinueToNext());
                    }
                }
                Assert.AreEqual(RunOutcome.NormalPathVictory, s.Outcome);
                if (eco.FinalUnlocked) offeredOnUnlockRun = s.FinaleOffered;
            }
            TestContext.WriteLine($"R3 strategy repay={repayEachIntermission}: runs to eligibility = {runs} (route payouts {string.Join(",", terms.Select(t => t.Payout))}); wallet={eco.Wallet}");
            Assert.IsTrue(eco.FinalUnlocked, $"finale eligibility not reached in {cap} ordinary runs");
            Assert.AreEqual(0, eco.Debt);
            Assert.IsTrue(offeredOnUnlockRun, "the run that clears the debt is offered the finale after its bank");
        }
    }
}
