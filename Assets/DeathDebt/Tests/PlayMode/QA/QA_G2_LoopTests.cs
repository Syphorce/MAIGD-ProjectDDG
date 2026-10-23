using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using DeathDebt.Core.Economy;
using DeathDebt.Core.Objectives;
using DeathDebt.Core.Run;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace DeathDebt.Tests.QA
{
    /// <summary>
    /// Independent QA (G2) arena harness: loads Exp1B_Arena with its real normal path, optionally swaps in short in-memory
    /// clones of the real G2 minigames (time limits / zone seconds / pacing only). Objectives are only ever advanced by
    /// moving the player with <see cref="FirstPersonPlayerMotor.Teleport"/> onto real items and zones, or by waiting.
    /// </summary>
    internal sealed class QA_G2_Arena
    {
        public RunStateMachine run;
        public PlayerHealth health;
        public FirstPersonPlayerMotor player;
        public CardSelectionController cards;
        public HazardRegistry registry;
        public HazardSpawner spawner;
        public PauseController pause;
        public InputRouter input;
        public RestartController restart;
        public MapUpgradeState map;
        public Transform spawn;
        public readonly Dictionary<ObjectiveType, DeathDebtLevelDefinition> real = new Dictionary<ObjectiveType, DeathDebtLevelDefinition>();
        public NormalPathDefinition realPath;

        /// <summary>A point inside the arena that is in no zone and on no item of any G2 minigame.</summary>
        public static readonly Vector2 Neutral = new Vector2(6f, 0f);

        /// <summary>
        /// Loads the arena. <paramref name="useG2Path"/>: DISCLOSED QA CHANGE (G4, 2026-10-23, independent QA): the HCD G4
        /// authorization §5A ("the G2 minigame durations ... are substantially shorter than the target ... Extend or
        /// reconfigure the normal path") put NormalPath_G4 into Exp1B_Arena, superseding this harness's assumption that the
        /// scene carries the G2 path. The G2 QA suites therefore install the unchanged NormalPath_G2.asset (Editor only) while
        /// READY; every G2 assertion is kept exactly as written. G3/G4 suites keep the scene's real path (default false).
        /// </summary>
        public IEnumerator Load(bool useG2Path = false)
        {
            yield return SceneManager.LoadSceneAsync("Exp1B_Arena", LoadSceneMode.Single);
            run = UnityEngine.Object.FindFirstObjectByType<RunStateMachine>();
            health = UnityEngine.Object.FindFirstObjectByType<PlayerHealth>();
            player = UnityEngine.Object.FindFirstObjectByType<FirstPersonPlayerMotor>();
            cards = UnityEngine.Object.FindFirstObjectByType<CardSelectionController>();
            registry = UnityEngine.Object.FindFirstObjectByType<HazardRegistry>();
            spawner = UnityEngine.Object.FindFirstObjectByType<HazardSpawner>();
            pause = UnityEngine.Object.FindFirstObjectByType<PauseController>();
            input = UnityEngine.Object.FindFirstObjectByType<InputRouter>();
            restart = UnityEngine.Object.FindFirstObjectByType<RestartController>();
            map = UnityEngine.Object.FindFirstObjectByType<MapUpgradeState>();
            spawn = restart.spawnPoint;
            var comfort = UnityEngine.Object.FindFirstObjectByType<ComfortSettingsService>();
            comfort.persist = false;
            comfort.Load();
            UnityEngine.Object.FindFirstObjectByType<HazardQASpawner>().enabled = false;
            health.Invulnerable = true; // hazards fly but can't decide outcomes; penalties and scripted damage still apply
            for (int i = 0; i < 3; i++) yield return null;
            if (useG2Path)
            {
#if UNITY_EDITOR
                Assert.AreEqual(RunState.Ready, run.State, "G2 path is installed while READY");
                var g2 = UnityEditor.AssetDatabase.LoadAssetAtPath<NormalPathDefinition>("Assets/DeathDebt/Settings/NormalPath_G2.asset");
                Assert.IsNotNull(g2, "NormalPath_G2.asset (kept unchanged as the G2 regression path)");
                run.path = g2;
                run.ApplySource();
                yield return null;
#else
                Assert.Inconclusive("The G2 QA suite installs NormalPath_G2 through AssetDatabase and runs in the Editor only (HCD G4 §5A).");
#endif
            }
            Assert.IsNotNull(run.path, "Exp1B_Arena must carry the G2 normal path");
            realPath = run.path;
            foreach (var m in realPath.minigames) if (m != null && !real.ContainsKey(m.objective.type)) real[m.objective.type] = m;
        }

        /// <summary>In-memory clone of the real minigame of <paramref name="type"/> with a short time limit / zone time.</summary>
        public DeathDebtLevelDefinition Short(ObjectiveType type, float limit, float zoneSeconds = 0.3f)
        {
            Assert.IsTrue(real.ContainsKey(type), "real path has no " + type + " minigame");
            var l = UnityEngine.Object.Instantiate(real[type]);
            l.objective.timeLimitSeconds = limit;
            l.objective.requiredSeconds = zoneSeconds;
            foreach (var c in l.objective.components) { c.timeLimitSeconds = 0f; c.requiredSeconds = zoneSeconds; }
            return l;
        }

        /// <summary>Replaces the path (READY only) with <paramref name="levels"/> and a fast-paced clone of the real balance.</summary>
        public RunBalanceSettings UsePath(Action<RunBalanceSettings> tweak, params DeathDebtLevelDefinition[] levels)
        {
            Assert.AreEqual(RunState.Ready, run.State);
            var b = UnityEngine.Object.Instantiate(realPath.balance);
            b.introSeconds = 0.1f;
            b.resolveSeconds = 0.1f;
            b.modalInputArmSeconds = 0.05f;
            b.resultHoldSeconds = 0.05f;
            tweak?.Invoke(b);
            var p = ScriptableObject.CreateInstance<NormalPathDefinition>();
            p.balance = b;
            p.minigames.AddRange(levels);
            run.path = p;
            run.ApplySource();
            Assert.IsTrue(run.IsPathMode);
            Assert.AreEqual(levels.Length, run.MinigameCount);
            return b;
        }

        public static IEnumerator Until(Func<bool> condition, float timeout, string what)
        {
            float t = 0f;
            while (!condition() && t < timeout) { t += Time.unscaledDeltaTime; yield return null; }
            Assert.IsTrue(condition(), "Timed out (" + timeout + " s): " + what);
        }

        public static IEnumerator Realtime(float seconds)
        {
            float t = 0f;
            while (t < seconds) { t += Time.unscaledDeltaTime; yield return null; }
        }

        public IEnumerator BeginRun()
        {
            Assert.AreEqual(RunState.Ready, run.State);
            run.BeginTrial();
            Assert.AreEqual(RunState.Intro, run.State);
            yield return Until(() => run.State == RunState.Wave, 5f, "intro → live");
        }

        public IEnumerator Visit(Vector2 xz)
        {
            player.Teleport(new Vector3(xz.x, spawn.position.y, xz.y), 0f);
            yield return null;
            yield return null;
        }

        public IEnumerable<ObjectiveMarker> Markers(ObjectiveMarkerKind kind) => run.CurrentMinigame.markers.Where(m => m != null && m.kind == kind);

        /// <summary>Plays the current minigame to success: every item, then the first zone (stays there), else waits.</summary>
        public IEnumerator Win(float timeout = 10f)
        {
            Assert.AreEqual(RunState.Wave, run.State);
            foreach (var m in Markers(ObjectiveMarkerKind.CollectItem).ToList()) yield return Visit(m.position);
            var zone = Markers(ObjectiveMarkerKind.ControlZone).FirstOrDefault();
            yield return Visit(zone != null ? zone.position : Neutral);
            yield return Until(() => run.State != RunState.Wave, timeout, "objective resolves");
            Assert.IsTrue(run.Session.LastResolution.Success, "'" + run.CurrentMinigame.displayName + "' should succeed");
        }

        /// <summary>Stands on the neutral spot until the minigame resolves (fails, unless it is Survival).</summary>
        public IEnumerator Idle(float timeout = 10f)
        {
            yield return Visit(Neutral);
            yield return Until(() => run.State != RunState.Wave, timeout, "objective resolves");
        }

        public IEnumerator ToIntermission(float armWait = 0.15f)
        {
            yield return Until(() => run.State == RunState.Intermission, 5f, "resolve → intermission");
            yield return Realtime(armWait);
        }

        public IEnumerator SaveAndContinue()
        {
            yield return ToIntermission();
            Assert.IsTrue(run.SaveCash().IsApplied, "SAVE");
            Assert.IsTrue(run.ContinueRun(), "Continue");
            yield return Until(() => run.State == RunState.Wave, 5f, "next live");
        }

        public CardDefinition PoolCard(string id)
        {
            var c = cards.pool.FirstOrDefault(x => x != null && x.id == id);
            Assert.IsNotNull(c, "card " + id + " not in the scene's card pool");
            return c;
        }

        public int OfferIndex(string id)
        {
            for (int i = 0; i < run.Offers.Count; i++) if (run.Offers[i].id == id) return i;
            return -1;
        }

        public string Ledger() => run.Economy == null ? "-" : "debt=" + run.Economy.Debt + " wallet=" + run.Economy.Wallet + " carried=" + run.Economy.CarriedCash + " luck=" + run.Economy.RunLuck;
    }

    /// <summary>
    /// Independent QA (G2 phase 2): the integrated first loop in the real arena, against HCD G2 authorization §3 (D1–D4),
    /// §6 and the QA list §8 items 1–17, and GDD Rev 2 §5.1–5.6, §8.1–8.4.
    /// </summary>
    public class QA_G2_LoopTests
    {
        QA_G2_Arena a;

        [TearDown]
        public void TearDown() { Time.timeScale = 1f; a = null; }

        IEnumerator Load()
        {
            a = new QA_G2_Arena();
            yield return a.Load(useG2Path: true);
        }

        RunStateMachine Run => a.run;
        RunSession S => a.run.Session;

        // ===================== §8.1 objective types =====================

        [UnityTest]
        public IEnumerator L01_Survival_SucceedsWhenTimerEnds_Alive_PaysAndBanks()
        {
            yield return Load();
            var lv = a.Short(ObjectiveType.Survival, 0.4f);
            a.UsePath(null, lv);
            yield return a.BeginRun();
            Assert.AreEqual(ObjectiveType.Survival, Run.CurrentMinigame.objective.type);
            yield return a.Idle();
            var r = S.LastResolution;
            Assert.IsTrue(r.Success, "alive at the timer → success");
            Assert.AreEqual(lv.economy.payout, r.Payout);
            yield return QA_G2_Arena.Until(() => Run.State == RunState.Victory, 3f, "victory");
            long a5 = (long)Math.Floor(lv.economy.payout * 0.05m);
            Assert.AreEqual(lv.economy.payout - a5, S.Wallet, "banked = payout − floor(5%)");
            Assert.AreEqual(1000000 - a5, S.Debt);
        }

        [UnityTest]
        public IEnumerator L02_Survival_DeathInLive_IsRunDeath_NoObjectivePenalty_NoPayout()
        {
            yield return Load();
            a.UsePath(null, a.Short(ObjectiveType.Survival, 5f), a.Short(ObjectiveType.Survival, 5f));
            yield return a.BeginRun();
            var r = a.health.ApplyDamage(1000, "QA hazard");
            Assert.IsTrue(r.died);
            yield return null;
            Assert.AreEqual(RunState.Defeat, Run.State, "losing all Health in Survival is run death");
            Assert.AreEqual(RunOutcome.Death, S.Outcome);
            Assert.AreEqual(0, S.Stats.ObjectivesFailed, "Survival has no separate objective failure");
            Assert.AreEqual(0, S.Stats.PayoutsGross);
            Assert.AreEqual("QA hazard", S.CauseOfDeath);
            Assert.AreEqual(0, a.registry.CountLive(), "hazards cleared at death");
        }

        [UnityTest]
        public IEnumerator L03_Collection_SucceedsOnRealItems_ItemsVisibleAtTheirMarkers()
        {
            yield return Load();
            a.UsePath(null, a.Short(ObjectiveType.Collection, 6f));
            yield return a.BeginRun();
            var ow = Run.objectiveWorld;
            var markers = a.Markers(ObjectiveMarkerKind.CollectItem).ToList();
            Assert.AreEqual(markers.Count, ow.ItemCount, "one pickup per marker");
            Assert.AreEqual(5, Run.CurrentMinigame.objective.requiredCount);

            // The visible pickup must stand where the detection is (marker position, world XZ).
            var root = ow.transform.Find("ObjectiveWorld");
            Assert.IsNotNull(root, "objective root object");
            var visuals = new List<Vector2>();
            foreach (Transform c in root) if (c.name.StartsWith("Item")) visuals.Add(new Vector2(c.position.x, c.position.z));
            foreach (var m in markers)
                Assert.IsTrue(visuals.Any(v => (v - m.position).magnitude < 0.05f), "pickup for marker '" + m.label + "' is drawn at " + m.position + " (visual/detection mismatch)");

            int left = ow.ItemsLeft;
            yield return a.Visit(markers[0].position);
            Assert.AreEqual(left - 1, ow.ItemsLeft, "reaching an item collects it");
            Assert.AreEqual(1, Run.Objective.Progress.Collected);
            yield return a.Visit(markers[0].position);
            Assert.AreEqual(1, Run.Objective.Progress.Collected, "the same item counts once");
            foreach (var m in markers.Skip(1)) yield return a.Visit(m.position);
            yield return QA_G2_Arena.Until(() => Run.State != RunState.Wave, 3f, "resolve");
            Assert.IsTrue(S.LastResolution.Success);
            Assert.AreEqual(1, S.Stats.MinigamesCleared);
        }

        [UnityTest]
        public IEnumerator L04_Collection_FailsWithOneItemMissing_ZeroCashPenalty10Hp_Once_StillVictory()
        {
            yield return Load();
            var lv = a.Short(ObjectiveType.Collection, 1.2f);
            a.UsePath(null, lv);
            yield return a.BeginRun();
            var markers = a.Markers(ObjectiveMarkerKind.CollectItem).ToList();
            foreach (var m in markers.Take(markers.Count - 1)) yield return a.Visit(m.position);
            yield return a.Idle();
            var r = S.LastResolution;
            Assert.IsFalse(r.Success, "time limit reached with one item missing → failure");
            Assert.AreEqual(PenaltyKind.Financial, r.PenaltyKind);
            Assert.AreEqual(lv.economy.financialPenalty, r.PenaltyAssessed);
            Assert.AreEqual(0, r.CashTaken, "carried cash was $0");
            Assert.AreEqual(10, r.HealthPenalty.Damage, "D1: ceil(10% × 100)");
            yield return QA_G2_Arena.Until(() => Run.IsShowingResults, 3f, "result");
            for (int i = 0; i < 5; i++) yield return null;
            Assert.AreEqual(90, a.health.Current, "penalty applied exactly once");
            Assert.AreEqual(10, a.health.DamageTakenThisRun);
            Assert.AreEqual(RunState.Victory, Run.State, "D3: a non-lethal penalty on the final minigame still completes the path");
            Assert.AreEqual(RunOutcome.NormalPathVictory, S.Outcome);
            Assert.AreEqual(0, S.Wallet, "nothing to bank");
            Assert.AreEqual(1, S.Stats.ObjectivesFailed);
            Assert.AreEqual(0, S.Stats.PayoutsGross, "no payout on failure");
        }

        [UnityTest]
        public IEnumerator L05_AreaControl_IsCumulative_AndSucceeds()
        {
            yield return Load();
            a.UsePath(null, a.Short(ObjectiveType.AreaControl, 8f, 1.0f));
            yield return a.BeginRun();
            var zone = a.Markers(ObjectiveMarkerKind.ControlZone).First();
            yield return a.Visit(zone.position);
            yield return QA_G2_Arena.Realtime(0.4f);
            Assert.IsTrue(Run.objectiveWorld.InAnyZone, "standing in the zone is detected");
            yield return a.Visit(QA_G2_Arena.Neutral);
            yield return null;
            double banked = Run.Objective.Progress.ZoneSeconds;
            Assert.Greater(banked, 0.2, "time in the zone counted");
            Assert.IsFalse(Run.objectiveWorld.InAnyZone);
            yield return QA_G2_Arena.Realtime(0.4f);
            Assert.AreEqual(banked, Run.Objective.Progress.ZoneSeconds, 1e-6, "D4 cumulative: leaving pauses, never resets, the meter");
            Assert.AreEqual(RunState.Wave, Run.State);
            yield return a.Visit(zone.position);
            yield return QA_G2_Arena.Until(() => Run.State != RunState.Wave, 3f, "resolve");
            Assert.IsTrue(S.LastResolution.Success);
        }

        [UnityTest]
        public IEnumerator L06_AreaControl_FailsWhenRequiredTimeNotReached()
        {
            yield return Load();
            var lv = a.Short(ObjectiveType.AreaControl, 0.8f, 0.5f);
            a.UsePath(null, lv);
            yield return a.BeginRun();
            yield return a.Idle();
            Assert.IsFalse(S.LastResolution.Success);
            Assert.AreEqual(10, S.LastResolution.HealthPenalty.Damage);
        }

        [UnityTest]
        public IEnumerator L07_Combination_SucceedsWhenItemsAndZoneDone()
        {
            yield return Load();
            a.UsePath(null, a.Short(ObjectiveType.Combination, 6f, 0.3f));
            yield return a.BeginRun();
            Assert.AreEqual(2, Run.CurrentMinigame.objective.components.Count);
            yield return a.Win();
            Assert.IsTrue(S.LastResolution.Success);
        }

        [UnityTest]
        public IEnumerator L08_Combination_FailsWhenAComponentFails()
        {
            yield return Load();
            a.UsePath(null, a.Short(ObjectiveType.Combination, 1.0f, 0.2f));
            yield return a.BeginRun();
            var zone = a.Markers(ObjectiveMarkerKind.ControlZone).First();
            yield return a.Visit(zone.position); // the zone part succeeds; no item collected
            yield return QA_G2_Arena.Until(() => Run.State != RunState.Wave, 4f, "resolve");
            Assert.IsFalse(S.LastResolution.Success, "a missing component fails the Combination");
            Assert.IsNotNull(S.LastResolution.HealthPenalty);
        }

        // ===================== §8.2 / §8.3 / §8.14: the real path, unmodified =====================

        [UnityTest]
        [Timeout(240000)]
        public IEnumerator L09_RealNormalPath_Unmodified_CompletesByPlaying_ExactLedger_BanksOnce()
        {
            yield return Load();
            Assert.IsTrue(Run.IsPathMode);
            var types = a.realPath.minigames.Select(m => m.objective.type).ToList();
            CollectionAssert.AreEquivalent(new[] { ObjectiveType.Survival, ObjectiveType.Collection, ObjectiveType.AreaControl, ObjectiveType.Combination }, types, "all four types on the path");
            decimal rate = (decimal)a.realPath.balance.deductionRate;
            Assert.AreEqual(0.05m, rate, "provisional deduction share");
            var clock = Stopwatch.StartNew();
            yield return a.BeginRun();
            Assert.AreEqual(1000000, S.Stats.DebtAtStart);
            Assert.AreEqual(0, S.CarriedCash);

            long carried = 0, debt = 1000000, deductions = 0;
            for (int i = 0; i < Run.MinigameCount; i++)
            {
                var lv = Run.CurrentMinigame;
                yield return a.Win(lv.objective.timeLimitSeconds + 10f);
                var r = S.LastResolution;
                long ded = Math.Min(debt, (long)decimal.Floor(lv.economy.payout * rate));
                Assert.AreEqual(lv.economy.payout, r.Payout, lv.displayName + " payout");
                Assert.AreEqual(ded, r.Deduction, lv.displayName + " deduction");
                carried += lv.economy.payout - ded;
                debt -= ded;
                deductions += ded;
                Assert.AreEqual(debt, S.Debt, lv.displayName + " debt");
                if (i == Run.MinigameCount - 1) break; // the victory bank already moved the carried cash (checked below)
                Assert.AreEqual(carried, S.CarriedCash, lv.displayName + " carried");

                yield return a.ToIntermission(0.45f);
                Assert.AreEqual(2, Run.Offers.Count, "two offers");
                Assert.AreNotSame(Run.Offers[0], Run.Offers[1]);
                var heal = Run.BuyHeal();
                Assert.AreEqual(RejectReason.HealthFull, heal.Reason, "Heal refused at full Health");
                if (i == 0) Assert.IsTrue(Run.SaveCash().IsApplied);
                else if (i == 1)
                {
                    int idx = Run.Offers[0].price <= carried ? 0 : 1;
                    long price = Run.Offers[idx].price;
                    Assert.IsTrue(Run.BuyOffer(idx).IsApplied, "BUY");
                    carried -= price;
                }
                else
                {
                    long half = carried / 2;
                    var rep = Run.Repay(IntermissionAction.RepayHalf);
                    Assert.IsTrue(rep.IsApplied, "REPAY half");
                    Assert.AreEqual(half, rep.DebtReduction);
                    Assert.AreEqual(half / 10000, rep.LuckGained, "Luck per $10,000 repaid");
                    carried -= half;
                    debt -= half;
                }
                Assert.AreEqual(carried, S.CarriedCash);
                Assert.AreEqual(debt, S.Debt);
                Assert.IsTrue(Run.ContinueRun());
                yield return QA_G2_Arena.Until(() => Run.State == RunState.Wave, 6f, "next live");
            }
            yield return QA_G2_Arena.Until(() => Run.State == RunState.Victory, 5f, "victory result");
            clock.Stop();
            TestContext.WriteLine("METRIC G2 real path Run Start → Run Result: " + clock.Elapsed.TotalSeconds.ToString("F1") + " s");
            Assert.AreEqual(RunOutcome.NormalPathVictory, S.Outcome);
            Assert.AreEqual(carried, S.Stats.CashBanked);
            Assert.AreEqual(carried, S.Wallet, "wallet += carried cash, once");
            Assert.AreEqual(0, S.CarriedCash);
            Assert.AreEqual(debt, S.Debt);
            Assert.AreEqual(deductions, S.Stats.AutomaticDeductions);
            Assert.AreEqual(4, S.Stats.MinigamesCleared);
            Assert.Greater(a.health.Current, 0, "never 0 Health on the victory screen");
            Assert.IsFalse(Run.Economy.NormalPathVictoryCommitted("qa-again", S.RunId).IsApplied, "no second bank");
            Assert.AreEqual(carried, S.Wallet);
        }

        // ===================== §8.3 / §8.4 / §8.10 exact ledger =====================

        [UnityTest]
        public IEnumerator L10_Ledger_Repay_Heal_PartialCashPenalty_Bank_Exact()
        {
            yield return Load();
            var col = a.Short(ObjectiveType.Collection, 6f);
            var area = a.Short(ObjectiveType.AreaControl, 0.6f, 0.5f);
            var sur = a.Short(ObjectiveType.Survival, 0.3f);
            Assert.AreEqual(20000, col.economy.payout, "asset payout (provisional)");
            Assert.AreEqual(12500, area.economy.financialPenalty, "asset penalty (provisional)");
            Assert.AreEqual(15000, sur.economy.payout);
            a.UsePath(null, col, area, sur);
            yield return a.BeginRun();
            a.health.ApplyDamage(40, "setup");
            Assert.AreEqual(60, a.health.Current);
            yield return a.Win();
            Assert.AreEqual(19000, S.CarriedCash, "20,000 − floor(5%) = 19,000");
            Assert.AreEqual(999000, S.Debt);

            yield return a.ToIntermission();
            var rep = Run.Repay(IntermissionAction.RepayHalf);
            Assert.IsTrue(rep.IsApplied);
            Assert.AreEqual(9500, rep.DebtReduction);
            Assert.AreEqual(0, rep.LuckGained, "9,500 < 10,000 → 0 Luck");
            Assert.AreEqual(9500, S.CarriedCash);
            Assert.AreEqual(989500, S.Debt);
            var heal = Run.BuyHeal();
            Assert.IsTrue(heal.IsApplied);
            Assert.AreEqual(5000, S.HealPrice);
            Assert.AreEqual(4500, S.CarriedCash);
            Assert.AreEqual(85, a.health.Current, "60 + 25");
            Assert.AreEqual(25, Run.LastHealed);
            Assert.IsTrue(Run.ContinueRun());
            yield return QA_G2_Arena.Until(() => Run.State == RunState.Wave, 5f, "live 2");

            yield return a.Idle(); // Area Control fails: $12,500 penalty with $4,500 carried
            var r = S.LastResolution;
            Assert.IsFalse(r.Success);
            Assert.AreEqual(4500, r.CashTaken, "D2: all carried cash taken");
            Assert.AreEqual(8000, r.Shortfall);
            Assert.AreEqual(7, r.HealthPenalty.Damage, "D2: ceil(10 × 8,000 / 12,500) = 7");
            Assert.AreEqual(78, a.health.Current);
            Assert.AreEqual(0, S.CarriedCash);
            Assert.AreEqual(989500, S.Debt, "a penalty never touches debt");

            yield return a.ToIntermission();
            Assert.AreEqual(RejectReason.InsufficientFunds, Run.BuyHeal().Reason, "no cash for the Heal");
            Assert.IsTrue(Run.SaveCash().IsApplied);
            Assert.IsTrue(Run.ContinueRun());
            yield return QA_G2_Arena.Until(() => Run.State == RunState.Wave, 5f, "live 3");
            yield return a.Idle();
            yield return QA_G2_Arena.Until(() => Run.State == RunState.Victory, 3f, "victory");

            var st = S.Stats;
            Assert.AreEqual(14250, S.Wallet, "banked 15,000 − 750");
            Assert.AreEqual(988750, S.Debt);
            Assert.AreEqual(35000, st.PayoutsGross);
            Assert.AreEqual(1750, st.AutomaticDeductions);
            Assert.AreEqual(9500, st.Repaid);
            Assert.AreEqual(1, st.HealsBought);
            Assert.AreEqual(5000, st.HealSpend);
            Assert.AreEqual(4500, st.PenaltyCashTaken);
            Assert.AreEqual(7, st.PenaltyHealthDamage);
            Assert.AreEqual(14250, st.CashBanked);
            Assert.AreEqual(0, st.CashForfeited);
            Assert.AreEqual(2, st.MinigamesCleared);
            Assert.AreEqual(1, st.ObjectivesFailed);
        }

        // ===================== §8.7 / §8.8 D3 =====================

        [UnityTest]
        public IEnumerator L11_D3_FatalPenaltyOnFinalMinigame_IsDefeat_NoBank_BypassesInvulnerability()
        {
            yield return Load();
            a.UsePath(null, a.Short(ObjectiveType.Collection, 0.3f));
            yield return a.BeginRun();
            a.health.ApplyDamage(95, "setup"); // opens a 0.5 s post-hit window; the penalty lands inside it
            Assert.IsTrue(a.health.IsImmune);
            yield return QA_G2_Arena.Until(() => Run.State != RunState.Wave, 3f, "time runs out");
            yield return null;
            Assert.AreEqual(RunState.Defeat, Run.State, "fatal penalty → death, never victory");
            Assert.AreEqual(RunOutcome.Death, S.Outcome);
            Assert.AreEqual(0, a.health.Current);
            Assert.AreEqual(0, S.Wallet, "no bank");
            Assert.AreEqual(0, S.Stats.CashBanked);
            StringAssert.Contains("penalty", S.CauseOfDeath.ToLowerInvariant(), "cause of death names the penalty");
            Assert.IsNull(S.CompleteResolve(50), "a stale Health value can't create a victory");
            Assert.AreEqual(RunOutcome.Death, S.Outcome);
        }

        [UnityTest]
        public IEnumerator L12_FatalPenaltyMidPath_IsDefeat_NotIntermission()
        {
            yield return Load();
            a.UsePath(null, a.Short(ObjectiveType.Collection, 0.4f), a.Short(ObjectiveType.Survival, 0.3f));
            yield return a.BeginRun();
            a.health.ApplyDamage(92, "setup");
            yield return a.Idle();
            yield return null;
            Assert.AreEqual(RunState.Defeat, Run.State, "0 Health after a penalty must end the run, not open the intermission");
            Assert.AreEqual(0, a.health.Current);
            Assert.AreEqual(RunPhase.RunResult, S.Phase);
            Assert.IsNull(Run.SaveCash());
            Assert.IsFalse(Run.ContinueRun());
        }

        [UnityTest]
        public IEnumerator L13_D3_AfterVictoryCommit_NoDamagePenaltyOrTransactionMutatesResult()
        {
            yield return Load();
            a.UsePath(b => b.resolveSeconds = 0.6f, a.Short(ObjectiveType.Survival, 0.3f));
            yield return a.BeginRun();
            yield return QA_G2_Arena.Until(() => Run.State == RunState.Resolve, 3f, "resolve banner");
            Assert.AreEqual(RunOutcome.NormalPathVictory, S.Outcome, "victory committed at resolve");
            long wallet = S.Wallet;
            int hp = a.health.Current;
            var terminal = S.TerminalTransaction;
            a.health.Invulnerable = false;

            // late hits in the resolve banner
            Assert.IsFalse(a.health.TryHit(null), "late hazard contact");
            a.health.ApplyDamage(999, "late");
            a.health.ApplyPenaltyDamage(999, "late penalty");
            Assert.AreEqual(hp, a.health.Current);
            Assert.IsFalse(a.health.IsDefeated);
            yield return QA_G2_Arena.Until(() => Run.State == RunState.Victory, 3f, "result");

            // and on the result screen
            Assert.IsFalse(a.health.TryHit(null));
            a.health.ApplyDamage(999, "late");
            a.health.ApplyPenaltyDamage(999, "late penalty");
            Assert.IsNull(S.PlayerDied("late"));
            Assert.IsNull(S.ResolveObjective(false, 100, 100));
            Assert.IsNull(Run.BuyOffer(0));
            Assert.IsNull(Run.SaveCash());
            Assert.IsNull(Run.BuyHeal());
            Assert.IsFalse(Run.ContinueRun());
            for (int i = 0; i < 5; i++) yield return null;
            Assert.AreEqual(hp, a.health.Current);
            Assert.Greater(a.health.Current, 0);
            Assert.AreEqual(RunState.Victory, Run.State);
            Assert.AreEqual(RunOutcome.NormalPathVictory, S.Outcome);
            Assert.AreSame(terminal, S.TerminalTransaction, "one terminal transaction");
            Assert.AreEqual(wallet, S.Wallet);
            Assert.AreEqual(0, a.registry.CountLive());

            // restart from the result: the bank stays in the wallet, the new run starts clean
            var first = S;
            yield return QA_G2_Arena.Until(() => Run.ResultDismissable, 3f, "result hold");
            Run.Retry();
            yield return null;
            Assert.AreEqual(RunOutcome.NormalPathVictory, first.Outcome, "restarting after victory is not a forfeit");
            Assert.AreEqual(wallet, Run.Economy.Wallet, "banked money stays in the wallet");
            Assert.IsFalse(a.health.Sealed);
            Assert.AreEqual(a.health.Max, a.health.Current);
            yield return a.BeginRun();
            Assert.AreNotSame(first, S);
            Assert.AreEqual(0, S.CarriedCash);
            Assert.AreEqual(wallet, S.Wallet);
        }

        // ===================== §8.9 intermission freeze =====================

        [UnityTest]
        public IEnumerator L14_Intro_And_Intermission_AreMechanicallySafe_WorldFrozen()
        {
            yield return Load();
            a.UsePath(b => b.introSeconds = 0.6f, a.Short(ObjectiveType.Survival, 0.4f), a.Short(ObjectiveType.Survival, 0.4f));
            a.health.Invulnerable = false;
            Run.BeginTrial();
            Assert.AreEqual(RunState.Intro, Run.State);
            yield return QA_G2_Arena.Realtime(0.3f);
            Assert.AreEqual(RunState.Intro, Run.State);
            Assert.AreEqual(0.0, Run.Objective.Elapsed, "no objective time in the intro");
            Assert.AreEqual(0, a.registry.CountLive(), "nothing spawns in the intro");
            Assert.IsFalse(a.health.TryHit(null), "no hazard damage in the intro");
            Assert.AreEqual(100, a.health.Current);
            yield return QA_G2_Arena.Until(() => Run.State == RunState.Wave, 3f, "live");
            a.health.Invulnerable = true;
            yield return a.ToIntermission(0.1f);
            a.health.Invulnerable = false;

            Assert.AreEqual(0f, Time.timeScale, "intermission pauses the world");
            Assert.AreEqual(0, a.registry.CountLive(), "no live hazards or warnings");
            Assert.IsFalse(a.player.InputEnabled, "no movement");
            Assert.AreEqual(InputRouter.Mode.Menu, a.input.CurrentMode);
            double elapsed = Run.Objective.Elapsed;
            float attempt = Run.AttemptSeconds, wave = Run.WaveElapsed;
            int hp = a.health.Current;
            Assert.IsFalse(a.health.TryHit(null), "hazard contact rejected");
            Assert.IsFalse(a.registry.HitHandler != null && a.registry.HitHandler(null), "registry contact rejected");
            yield return QA_G2_Arena.Realtime(1.0f);
            Assert.AreEqual(RunState.Intermission, Run.State, "nothing advances while the player reads");
            Assert.AreEqual(elapsed, Run.Objective.Elapsed, "objective timer frozen");
            Assert.AreEqual(attempt, Run.AttemptSeconds);
            Assert.AreEqual(wave, Run.WaveElapsed);
            Assert.AreEqual(0, a.registry.CountLive());
            Assert.AreEqual(hp, a.health.Current);

            // pausing and resuming from the intermission keeps it frozen
            a.pause.SetPaused(true);
            yield return null;
            a.pause.SetPaused(false);
            yield return null;
            Assert.AreEqual(0f, Time.timeScale, "still frozen after closing the pause menu");
            Assert.AreEqual(RunState.Intermission, Run.State);

            Assert.IsTrue(Run.SaveCash().IsApplied);
            Assert.IsTrue(Run.ContinueRun());
            Assert.AreEqual(1f, Time.timeScale, "world resumes for the next minigame");
            Assert.AreEqual(RunState.Intro, Run.State);
        }

        // ===================== §8.12 cards =====================

        [UnityTest]
        public IEnumerator L15_FleetFeet_StacksPerConfig_ToItsCap_AndCarriesForward()
        {
            yield return Load();
            var fleet = a.PoolCard("C01");
            a.cards.pool = new List<CardDefinition> { fleet, a.PoolCard("C04") };
            a.UsePath(null, a.Short(ObjectiveType.Survival, 0.3f), a.Short(ObjectiveType.Survival, 0.3f), a.Short(ObjectiveType.Survival, 0.3f), a.Short(ObjectiveType.Survival, 0.3f));
            yield return a.BeginRun();
            float[] expected = { 1f + fleet.amount, 1f + 2 * fleet.amount };
            for (int k = 0; k < 2; k++)
            {
                yield return a.Idle();
                yield return a.ToIntermission();
                int idx = a.OfferIndex("C01");
                Assert.GreaterOrEqual(idx, 0, "Fleet Feet offered (pick " + (k + 1) + ")");
                long cash = S.CarriedCash;
                Assert.IsTrue(Run.BuyOffer(idx).IsApplied);
                Assert.AreEqual(cash - fleet.price, S.CarriedCash);
                Assert.AreEqual(k + 1, a.cards.PickCount(fleet));
                Assert.AreEqual(expected[k], a.player.speedMultiplier, 1e-4, "speed after pick " + (k + 1));
                Assert.IsTrue(Run.ContinueRun());
                yield return QA_G2_Arena.Until(() => Run.State == RunState.Wave, 3f, "live");
                Assert.AreEqual(expected[k], a.player.speedMultiplier, 1e-4, "carried into the next minigame");
            }
            Assert.AreEqual(1.30f, a.player.speedMultiplier, 1e-4, "GDD §8.1 C01 max +30%");
            yield return a.Idle();
            yield return a.ToIntermission();
            Assert.AreEqual(-1, a.OfferIndex("C01"), "a card at its cap is excluded from offers");
            Assert.AreEqual(2, a.cards.PickCount(fleet));
        }

        [UnityTest]
        public IEnumerator L16_Guard_ChargesCappedAt2_AbsorbsNextHit()
        {
            yield return Load();
            var guard = a.PoolCard("C02");
            a.cards.pool = new List<CardDefinition> { guard, a.PoolCard("C04") };
            a.UsePath(null, a.Short(ObjectiveType.Survival, 0.3f), a.Short(ObjectiveType.Survival, 0.3f), a.Short(ObjectiveType.Survival, 0.3f), a.Short(ObjectiveType.Survival, 3f));
            yield return a.BeginRun();
            Assert.AreEqual(0, a.health.GuardCharges, "no automatic Guard (D4)");
            for (int k = 0; k < 2; k++)
            {
                yield return a.Idle();
                yield return a.ToIntermission();
                int idx = a.OfferIndex("C02");
                Assert.GreaterOrEqual(idx, 0, "Guard offered (pick " + (k + 1) + ")");
                Assert.IsTrue(Run.BuyOffer(idx).IsApplied);
                Assert.AreEqual(k + 1, a.health.GuardCharges);
                Assert.IsTrue(Run.ContinueRun());
                yield return QA_G2_Arena.Until(() => Run.State == RunState.Wave, 3f, "live");
            }
            yield return a.Idle();
            yield return a.ToIntermission();
            Assert.AreEqual(-1, a.OfferIndex("C02"), "Guard at its 2-charge cap is not offered");
            Assert.AreEqual(2, a.health.GuardCharges, "D4: Guard charges 2");
            Assert.IsTrue(Run.SaveCash().IsApplied);
            Assert.IsTrue(Run.ContinueRun());
            yield return QA_G2_Arena.Until(() => Run.State == RunState.Wave, 3f, "live");
            a.health.Invulnerable = false;
            Assert.IsTrue(a.health.TryHit(null), "contact counted");
            Assert.AreEqual(100, a.health.Current, "Guard absorbed the hit");
            Assert.AreEqual(1, a.health.GuardCharges);
        }

        IEnumerator BuyCard(string id)
        {
            yield return a.ToIntermission();
            int idx = a.OfferIndex(id);
            Assert.GreaterOrEqual(idx, 0, id + " offered");
            var r = Run.BuyOffer(idx);
            Assert.IsTrue(r.IsApplied, id + ": " + r.Reason);
            Assert.IsTrue(Run.ContinueRun());
            yield return QA_G2_Arena.Until(() => Run.State == RunState.Wave, 3f, "live");
        }

        static void CheckRunEndCleared(QA_G2_Arena a, string when)
        {
            var problems = new List<string>();
            if (a.run.Economy.RunLuck != 0) problems.Add("run Luck " + a.run.Economy.RunLuck);
            if (a.run.Session.EffectiveLuck != a.run.Session.PermanentLuck) problems.Add("effective Luck " + a.run.Session.EffectiveLuck);
            if (a.cards.Picked.Count != 0) problems.Add("picked cards " + a.cards.Picked.Count);
            if (Math.Abs(a.player.speedMultiplier - 1f) > 1e-4f) problems.Add("speedMultiplier " + a.player.speedMultiplier);
            if (a.spawner.warningBonusSeconds != 0f) problems.Add("warningBonusSeconds " + a.spawner.warningBonusSeconds);
            if (a.health.GuardCharges != 0) problems.Add("Guard charges " + a.health.GuardCharges);
            if (a.map.HeadingTriangle) problems.Add("Heading Triangle still unlocked");
            Assert.IsEmpty(problems, "GDD §8.1/§5.5: run cards and run Luck clear at " + when + ": " + string.Join(", ", problems));
        }

        [UnityTest]
        public IEnumerator L17_RunVictory_ClearsCardsAndRunLuck()
        {
            yield return Load();
            a.cards.pool = new List<CardDefinition> { a.PoolCard("C02"), a.PoolCard("C01") };
            var levels = Enumerable.Range(0, 4).Select(_ => a.Short(ObjectiveType.Survival, 0.3f)).ToArray();
            a.UsePath(null, levels);
            yield return a.BeginRun();
            yield return a.Idle();
            yield return BuyCard("C02");          // 14,250 → 5,250
            yield return a.Idle();
            yield return BuyCard("C01");          // 19,500 → 13,500
            yield return a.Idle();
            yield return a.ToIntermission();      // 27,750
            Assert.IsTrue(Run.Repay(IntermissionAction.RepayAll).IsApplied);
            Assert.AreEqual(2, Run.Economy.RunLuck, "REPAY 27,750 → 2 run Luck");
            Assert.AreEqual(2, S.EffectiveLuck);
            Assert.AreEqual(1, a.health.GuardCharges);
            Assert.Greater(a.player.speedMultiplier, 1f);
            Assert.IsTrue(Run.ContinueRun());
            yield return QA_G2_Arena.Until(() => Run.State == RunState.Wave, 3f, "live");
            yield return a.Idle();
            yield return QA_G2_Arena.Until(() => Run.State == RunState.Victory, 3f, "victory");
            CheckRunEndCleared(a, "RunVictory");
        }

        [UnityTest]
        public IEnumerator L18_RunDeath_ClearsCardsAndRunLuck()
        {
            yield return Load();
            a.cards.pool = new List<CardDefinition> { a.PoolCard("C02"), a.PoolCard("C04") };
            a.UsePath(null, a.Short(ObjectiveType.Survival, 0.3f), a.Short(ObjectiveType.Survival, 0.3f), a.Short(ObjectiveType.Survival, 5f));
            yield return a.BeginRun();
            yield return a.Idle();
            yield return BuyCard("C02");
            yield return a.Idle();
            yield return a.ToIntermission();
            Assert.IsTrue(Run.Repay(IntermissionAction.RepayAll).IsApplied);
            Assert.AreEqual(1, Run.Economy.RunLuck);
            Assert.IsTrue(Run.ContinueRun());
            yield return QA_G2_Arena.Until(() => Run.State == RunState.Wave, 3f, "live");
            a.health.ApplyPenaltyDamage(1000, "QA lethal");
            yield return null;
            Assert.AreEqual(RunState.Defeat, Run.State);
            CheckRunEndCleared(a, "RunDeath");
        }

        // ===================== §8.11 Heal =====================

        [UnityTest]
        public IEnumerator L19_Heal_FixedPriceForRun_ClampedToMax_OncePerIntermission_LuckBoostsAmountNotPrice()
        {
            yield return Load();
            var b = a.UsePath(null, a.Short(ObjectiveType.Survival, 0.3f), a.Short(ObjectiveType.Survival, 0.3f), a.Short(ObjectiveType.Survival, 0.3f));
            yield return a.BeginRun();
            Assert.AreEqual(5000, S.HealPrice);
            a.health.ApplyDamage(10, "setup");
            yield return a.Idle();
            yield return a.ToIntermission();
            b.healPrice = 1; // a tuning change mid-run must not change this run's price
            Assert.AreEqual(25, S.HealAmount);
            var h = Run.BuyHeal();
            Assert.IsTrue(h.IsApplied);
            Assert.AreEqual(14250 - 5000, S.CarriedCash, "fixed Run Start price");
            Assert.AreEqual(100, a.health.Current, "90 + 25 clamped to max 100");
            Assert.AreEqual(10, Run.LastHealed);
            Assert.IsTrue(Run.BuyHeal().IsDuplicate, "one Heal per intermission");
            Assert.AreEqual(9250, S.CarriedCash);
            Assert.IsTrue(Run.SaveCash().IsApplied);
            Assert.IsTrue(Run.ContinueRun());
            yield return QA_G2_Arena.Until(() => Run.State == RunState.Wave, 3f, "live");
            yield return a.Idle();
            yield return a.ToIntermission();
            var full = Run.BuyHeal();
            Assert.AreEqual(RejectReason.HealthFull, full.Reason, "refused at full Health");
            Assert.AreEqual(23500, S.CarriedCash, "no charge");
            Assert.IsTrue(Run.Repay(IntermissionAction.RepayAll).IsApplied); // 23,500 → 2 Luck
            Assert.AreEqual(2, S.EffectiveLuck);
            Assert.Greater(S.HealAmount, 25, "Luck improves Heal potency");
            Assert.AreEqual(5000, S.HealPrice, "Luck never changes the price");
        }

        // ===================== §8.13 / §8.15 restart and death =====================

        [UnityTest]
        public IEnumerator L20_RestartMidRun_ForfeitsCarried_KeepsDebt_NextRunIsClean()
        {
            yield return Load();
            a.cards.pool = new List<CardDefinition> { a.PoolCard("C01"), a.PoolCard("C04") };
            a.UsePath(null, a.Short(ObjectiveType.Survival, 0.3f), a.Short(ObjectiveType.Survival, 0.3f), a.Short(ObjectiveType.Survival, 0.3f));
            Assert.IsFalse(a.restart.GameplayKeyEnabled, "the gameplay R key can't abandon a normal-path run");
            yield return a.BeginRun();
            yield return a.Idle();
            yield return BuyCard("C01");               // 14,250 → 8,250
            yield return a.Idle();
            yield return a.ToIntermission();           // 22,500
            var rep = Run.Repay(IntermissionAction.RepayHalf);
            Assert.IsTrue(rep.IsApplied);
            long carried = S.CarriedCash;
            long debt = S.Debt;
            Assert.AreEqual(11250, carried);
            Assert.AreEqual(1000000 - 750 - 750 - 11250, debt);
            var first = S;

            Run.Retry(); // pause-menu restart in the middle of the run
            yield return null;
            Assert.AreEqual(RunState.Ready, Run.State);
            Assert.AreEqual(RunOutcome.Death, first.Outcome, "abandoning a run is a death forfeit");
            Assert.AreEqual(carried, first.Stats.CashForfeited);
            Assert.AreEqual(0, Run.Economy.CarriedCash);
            Assert.AreEqual(0, Run.Economy.Wallet, "nothing banked");
            Assert.AreEqual(debt, Run.Economy.Debt, "committed deductions and repayment kept");
            Assert.AreEqual(1f, Time.timeScale);
            Assert.AreEqual(a.health.Max, a.health.Current);
            Assert.AreEqual(0, a.cards.Picked.Count);
            Assert.AreEqual(1f, a.player.speedMultiplier, 1e-4);

            yield return a.BeginRun();
            Assert.AreNotSame(first, S, "a new run");
            Assert.AreEqual(0, S.CarriedCash);
            Assert.AreEqual(0, S.EffectiveLuck);
            Assert.AreEqual(debt, S.Stats.DebtAtStart, "debt carried into the next run");
            Assert.AreEqual(5000, S.HealPrice);

            Run.Retry(); // restart while Live
            yield return null;
            Assert.AreEqual(RunState.Ready, Run.State);
            Assert.AreEqual(0, a.registry.CountLive(), "restart clears the world");
            Assert.AreEqual(debt, Run.Economy.Debt);
        }

        [UnityTest]
        public IEnumerator L21_DeathInLive_ForfeitsCarried_WalletUnchanged_DeductionsKept()
        {
            yield return Load();
            a.UsePath(null, a.Short(ObjectiveType.Survival, 0.3f), a.Short(ObjectiveType.Survival, 5f));
            yield return a.BeginRun();
            yield return a.Idle();
            yield return a.ToIntermission();
            Assert.IsTrue(Run.SaveCash().IsApplied);
            Assert.IsTrue(Run.ContinueRun());
            yield return QA_G2_Arena.Until(() => Run.State == RunState.Wave, 3f, "live");
            a.health.ApplyDamage(1000, "QA hazard");
            yield return null;
            Assert.AreEqual(RunState.Defeat, Run.State);
            Assert.AreEqual(14250, S.Stats.CashForfeited);
            Assert.AreEqual(0, S.CarriedCash);
            Assert.AreEqual(0, S.Wallet);
            Assert.AreEqual(1000000 - 750, S.Debt);
            Assert.IsFalse(a.health.TryHit(null));
            Assert.AreEqual(0, a.registry.CountLive());
        }

        // ===================== §8.4 / §8.10 one choice, exactly once =====================

        [UnityTest]
        public IEnumerator L22_OnePrimaryChoice_RepeatsMoveNoMoney_ContinueOnce()
        {
            yield return Load();
            a.UsePath(null, a.Short(ObjectiveType.Survival, 0.3f), a.Short(ObjectiveType.Survival, 0.3f), a.Short(ObjectiveType.Survival, 0.3f));
            yield return a.BeginRun();
            yield return a.Idle();
            yield return a.ToIntermission();
            Assert.AreEqual(2, Run.Offers.Count);
            Assert.AreNotSame(Run.Offers[0], Run.Offers[1], "two distinct offers");
            Assert.IsFalse(Run.ContinueRun(), "Continue needs a choice");
            Assert.AreEqual("choose first", Run.LastFeedback.note);
            var card = Run.Offers[0];
            long cash = S.CarriedCash;
            int picks = a.cards.PickCount(card);
            var b1 = Run.BuyOffer(0);
            var b2 = Run.BuyOffer(0);
            var b3 = Run.BuyOffer(1);
            var rp = Run.Repay(IntermissionAction.RepayAll);
            var sv = Run.SaveCash();
            Assert.IsTrue(b1.IsApplied, b1.Reason.ToString());
            Assert.IsFalse(b2.IsApplied, "double confirm");
            Assert.IsFalse(b3.IsApplied);
            Assert.IsFalse(rp.IsApplied);
            Assert.IsFalse(sv.IsApplied);
            Assert.AreEqual(cash - card.price, S.CarriedCash, "exactly one payment");
            Assert.AreEqual(picks + 1, a.cards.PickCount(card), "card applied exactly once");
            Assert.AreEqual(1000000 - 750, S.Debt);
            Assert.IsTrue(Run.ContinueRun());
            Assert.IsFalse(Run.ContinueRun(), "second Continue ignored");
            Assert.AreEqual(1, S.Index, "advanced by exactly one minigame");
            yield return QA_G2_Arena.Until(() => Run.State == RunState.Wave, 3f, "live");
            yield return a.Idle();
            Assert.IsNull(S.ResolveObjective(true, 100, 100), "no second resolution of the same minigame");
            Assert.AreEqual(2 * 15000, S.Stats.PayoutsGross, "one payout per minigame");
        }

        // ===================== §8.17 Level Editor preview / existing systems =====================

        [UnityTest]
        public IEnumerator L23_LevelPreview_PlaysDraftAsOneMinigamePath()
        {
            yield return Load();
            var draft = a.Short(ObjectiveType.Collection, 6f);
            // fast pacing on an in-memory path (never the asset); the preview override then replaces its minigames
            a.UsePath(null, a.Short(ObjectiveType.Survival, 1f), a.Short(ObjectiveType.Survival, 1f));
            try
            {
                Run.levelOverride = draft;
                Run.ApplySource();
                Assert.IsTrue(Run.IsPathMode);
                Assert.AreEqual(1, Run.MinigameCount, "a preview is a one-minigame path");
                Assert.AreSame(draft, Run.ActiveLevel);
                yield return a.BeginRun();
                yield return a.Win();
                yield return QA_G2_Arena.Until(() => Run.State == RunState.Victory, 3f, "preview result");
                Assert.AreEqual(19000, S.Wallet);
            }
            finally
            {
                Run.levelOverride = null;
            }
        }

        [UnityTest]
        public IEnumerator L24_ExistingSystems_InLive_HazardsSpawnAndHit_PlayerMoves_MapPresent()
        {
            yield return Load();
            a.UsePath(null, a.Short(ObjectiveType.Survival, 12f));
            yield return a.BeginRun();
            Assert.IsTrue(a.player.InputEnabled);
            Assert.AreEqual(InputRouter.Mode.Gameplay, a.input.CurrentMode);
            var map = UnityEngine.Object.FindFirstObjectByType<TacticalMapPresenter>();
            Assert.IsNotNull(map);
            Assert.IsTrue(map.isActiveAndEnabled, "minimap active in Live");
            yield return QA_G2_Arena.Until(() => a.registry.CountLive() > 0, 10f, "the minigame's hazard schedule spawns hazards");
            var target = new Vector3(3f, a.spawn.position.y, -2f);
            a.player.Teleport(target, 90f);
            yield return null;
            Assert.Less(Vector2.Distance(new Vector2(a.player.transform.position.x, a.player.transform.position.z), new Vector2(3f, -2f)), 0.1f);
            a.health.Invulnerable = false;
            Assert.IsTrue(a.health.TryHit(null), "hazard contact counts in Live");
            Assert.Less(a.health.Current, 100);
        }
    }

    /// <summary>Independent QA (G2 phase 2): real keyboard input against the intermission arm window and buffered confirms (§8.16).</summary>
    public class QA_G2_LoopInputTests : InputTestFixture
    {
        Keyboard kb;
        QA_G2_Arena a;

        public override void Setup()
        {
            base.Setup();
            kb = InputSystem.AddDevice<Keyboard>();
            InputSystem.AddDevice<Mouse>();
        }

        public override void TearDown()
        {
            Time.timeScale = 1f;
            base.TearDown();
        }

        IEnumerator Tap(KeyControl key)
        {
            Press(key);
            yield return null;
            yield return null;
            Release(key);
            yield return null;
        }

        [UnityTest]
        public IEnumerator I01_ArmWindow_HeldAndEarlyKeys_DoNotConfirm_OnePressOneEffect()
        {
            a = new QA_G2_Arena();
            yield return a.Load(useG2Path: true);
            var run = a.run;
            a.UsePath(b => { b.modalInputArmSeconds = 1.0f; b.resultHoldSeconds = 0.6f; b.resolveSeconds = 0.3f; },
                a.Short(ObjectiveType.Survival, 1.5f), a.Short(ObjectiveType.Survival, 0.3f), a.Short(ObjectiveType.Survival, 0.3f));

            yield return Tap(kb.spaceKey);
            Assert.AreNotEqual(RunState.Ready, run.State, "Begin key starts the run");
            yield return QA_G2_Arena.Until(() => run.State == RunState.Wave, 3f, "live");
            a.health.ApplyDamage(30, "setup");
            Assert.IsFalse(a.restart.GameplayKeyEnabled);
            yield return Tap(kb.rKey);
            Assert.AreEqual(RunState.Wave, run.State, "gameplay R does not abandon a normal-path run");
            Assert.IsFalse(run.Session.IsTerminal);

            // hold Continue + SAVE through the resolve banner into the intermission
            yield return QA_G2_Arena.Until(() => run.State == RunState.Resolve, 3f, "resolve");
            Press(kb.enterKey);
            Press(kb.digit5Key);
            yield return QA_G2_Arena.Until(() => run.State == RunState.Intermission, 3f, "intermission");
            yield return QA_G2_Arena.Realtime(1.2f); // past the arm window, keys still held
            Assert.AreEqual(PrimaryChoice.None, run.Session.Choice, "a held key is not a confirm");
            Assert.AreEqual(RunState.Intermission, run.State, "held Enter did not continue");
            Release(kb.enterKey);
            Release(kb.digit5Key);
            yield return null;

            Assert.IsTrue(run.SaveCash().IsApplied);
            Assert.IsTrue(run.ContinueRun());
            yield return QA_G2_Arena.Until(() => run.State == RunState.Wave, 3f, "live 2");
            yield return QA_G2_Arena.Until(() => run.State == RunState.Intermission, 3f, "intermission 2");

            // presses inside the arm window are ignored
            yield return Tap(kb.digit1Key);
            yield return Tap(kb.hKey);
            yield return Tap(kb.enterKey);
            Assert.AreEqual(PrimaryChoice.None, run.Session.Choice, "early BUY ignored");
            Assert.IsFalse(run.Session.HealBoughtThisIntermission, "early Heal ignored");
            Assert.AreEqual(RunState.Intermission, run.State, "early Continue ignored");
            yield return QA_G2_Arena.Realtime(1.1f);

            // one press, one effect
            var card = run.Offers[0];
            long cash = run.Session.CarriedCash;
            int picks = a.cards.PickCount(card);
            yield return Tap(kb.digit1Key);
            Assert.AreEqual(PrimaryChoice.Buy, run.Session.Choice);
            Assert.AreEqual(picks + 1, a.cards.PickCount(card), "key 1 applied the card once (no double apply by the card menu)");
            Assert.AreEqual(cash - card.price, run.Session.CarriedCash);
            yield return Tap(kb.digit1Key);
            yield return Tap(kb.digit5Key);
            Assert.AreEqual(picks + 1, a.cards.PickCount(card));
            Assert.AreEqual(cash - card.price, run.Session.CarriedCash, "repeat keys moved no money");
            int hp = a.health.Current;
            yield return Tap(kb.hKey);
            yield return Tap(kb.hKey);
            Assert.AreEqual(Math.Min(a.health.Max, hp + run.Session.HealAmount), a.health.Current, "one Heal");
            Assert.AreEqual(1, run.Session.Stats.HealsBought);
            Assert.AreEqual(cash - card.price - run.Session.HealPrice, run.Session.CarriedCash);
            Press(kb.enterKey);
            yield return null;
            yield return null;
            Assert.AreEqual(2, run.Session.Index, "Enter continued exactly once");
            Release(kb.enterKey);

            // result screen: R is ignored until the hold elapses
            yield return QA_G2_Arena.Until(() => run.State == RunState.Victory, 5f, "victory");
            yield return Tap(kb.rKey);
            Assert.AreEqual(RunState.Victory, run.State, "result can't be skipped by an immediate/buffered R");
            yield return QA_G2_Arena.Realtime(0.7f);
            yield return Tap(kb.rKey);
            Assert.AreEqual(RunState.Ready, run.State, "R restarts after the hold");
        }
    }
}
