using System.Collections.Generic;
using DeathDebt.Core.Objectives;
using DeathDebt.Experimental.CourseKit;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace DeathDebt.Integration.Tests
{
    /// <summary>
    /// TNC-INTEG-003 E1: RaceStageDriver result mapping (02a: completed = success + bonus reported, timed out = TimeExpired,
    /// defeated = nothing; results ignored unless official and the stage is running), HUD/map copy never says SURVIVE for the
    /// race, StageSpawnRouter lookup, and CourseRun's externally-owned mode flags (dormant until armed, dev tools off).
    /// Pure EditMode: no scene, no Play Mode (MonoBehaviour Awake/Start do not run here).
    /// </summary>
    public class RaceStageDriverTests
    {
        static ExternalObjectiveEvaluator RunningRace()
        {
            var e = new ExternalObjectiveEvaluator(new ObjectiveSpec { type = ObjectiveType.Survival, timeLimitSeconds = 300 }, RaceStageDriver.RaceRulesetId);
            e.Begin();
            return e;
        }

        static CourseResult Result(bool completed, bool timedOut, bool defeated, bool bonusEarned, bool official = true) => new CourseResult
        {
            completed = completed, timedOut = timedOut, defeated = defeated, official = official, bonusEarned = bonusEarned,
            timeElapsed = 123.4f, timeRemaining = 176.6f,
        };

        // ---------- result mapping ----------

        [Test]
        public void Completed_WithSphere_SucceedsAndReportsBonus()
        {
            var e = RunningRace();
            Assert.IsTrue(RaceStageDriver.ApplyResult(e, Result(true, false, false, true), 2m));
            Assert.AreEqual(ObjectiveStatus.Succeeded, e.Status);
            Assert.IsTrue(e.BonusEarned);
            Assert.AreEqual(2m, e.BonusMultiplier);
            Assert.AreEqual(123.4, e.Elapsed, 1e-3, "elapsed is the race clock's, mirrored");
        }

        [Test]
        public void Completed_WithoutSphere_SucceedsWithoutBonus()
        {
            var e = RunningRace();
            Assert.IsTrue(RaceStageDriver.ApplyResult(e, Result(true, false, false, false), 2m));
            Assert.AreEqual(ObjectiveStatus.Succeeded, e.Status);
            Assert.IsFalse(e.BonusEarned);
        }

        [Test]
        public void TimedOut_FailsWithTimeExpired()
        {
            var e = RunningRace();
            Assert.IsTrue(RaceStageDriver.ApplyResult(e, Result(false, true, false, false), 2m));
            Assert.AreEqual(ObjectiveStatus.Failed, e.Status);
            Assert.AreEqual(ObjectiveFailReason.TimeExpired, e.FailReason);
        }

        [Test]
        public void Defeated_IsIgnored_RunDeathOwnsIt()
        {
            var e = RunningRace();
            Assert.IsFalse(RaceStageDriver.ApplyResult(e, Result(false, false, true, false), 2m));
            Assert.AreEqual(ObjectiveStatus.Running, e.Status, "no course DEFEATED result reaches the run");
        }

        [Test]
        public void NonOfficial_Ignored()
        {
            var e = RunningRace();
            Assert.IsFalse(RaceStageDriver.ApplyResult(e, Result(true, false, false, true, official: false), 2m));
            Assert.AreEqual(ObjectiveStatus.Running, e.Status);
        }

        [Test]
        public void NotRunning_Ignored_NoLateOrSecondResult()
        {
            var intro = new ExternalObjectiveEvaluator(new ObjectiveSpec(), RaceStageDriver.RaceRulesetId);
            Assert.IsFalse(RaceStageDriver.ApplyResult(intro, Result(true, false, false, true), 2m), "intro time can't resolve the stage");
            var e = RunningRace();
            Assert.IsTrue(RaceStageDriver.ApplyResult(e, Result(false, true, false, false), 2m));
            Assert.IsFalse(RaceStageDriver.ApplyResult(e, Result(true, false, false, true), 2m), "second result ignored");
            Assert.AreEqual(ObjectiveStatus.Failed, e.Status);
            Assert.IsFalse(e.BonusEarned);
            Assert.IsFalse(RaceStageDriver.ApplyResult(null, Result(true, false, false, true), 2m));
        }

        // ---------- copy ----------

        [Test]
        public void StatusText_EveryRaceState_IsRaceCopy_NeverSurvival()
        {
            foreach (CourseState s in System.Enum.GetValues(typeof(CourseState)))
            {
                string t = RaceStageDriver.StatusText(s, 61f, 3);
                Assert.IsFalse(string.IsNullOrEmpty(t), s.ToString());
                StringAssert.DoesNotContain("SURVIVE", t.ToUpperInvariant(), s.ToString());
            }
            StringAssert.Contains("1:01", RaceStageDriver.StatusText(CourseState.Running, 61f, 0));
            StringAssert.Contains("3", RaceStageDriver.StatusText(CourseState.Countdown, 0f, 3));
        }

        [Test]
        public void HudAndMapLines_ForExternalStage_ShowDriverStatus()
        {
            var e = new ExternalObjectiveEvaluator(new ObjectiveSpec { type = ObjectiveType.Survival, timeLimitSeconds = 300 }, RaceStageDriver.RaceRulesetId);
            e.SetProgress(0, "RACE: stand in the glowing start zone to begin");
            Assert.AreEqual("RACE: stand in the glowing start zone to begin", LoopHudView.ExternalObjectiveLine(e));
            Assert.AreEqual("NOW: RACE: stand in the glowing start zone to begin", ObjectiveMapState.ExternalTaskText(e), "intro preview");
            e.Begin();
            e.ReportSucceeded();
            Assert.AreEqual("", ObjectiveMapState.ExternalTaskText(e), "no task line once resolved");

            var missing = ExternalObjectiveEvaluator.CreateUnavailable(new ObjectiveSpec(), "course.race", "");
            StringAssert.Contains("UNAVAILABLE", LoopHudView.ExternalObjectiveLine(missing));
        }

        [Test]
        public void StageTypeName_RaceLevel_IsTimedRace_NormalLevelUnchanged()
        {
            var race = ScriptableObject.CreateInstance<DeathDebtLevelDefinition>();
            var normal = ScriptableObject.CreateInstance<DeathDebtLevelDefinition>();
            try
            {
                Assert.AreEqual("", normal.externalRulesetId, "default = a normal objective (existing assets unchanged)");
                Assert.IsFalse(normal.UsesExternalRuleset);
                race.externalRulesetId = "course.race";
                Assert.IsTrue(race.UsesExternalRuleset);
                Assert.AreEqual("TIMED RACE", LoopHudView.StageTypeName(race));
                Assert.AreEqual("SURVIVAL", LoopHudView.StageTypeName(normal), "the four families keep their names");
            }
            finally
            {
                Object.DestroyImmediate(race);
                Object.DestroyImmediate(normal);
            }
        }

        // ---------- StageSpawnRouter ----------

        [Test]
        public void SpawnRouter_FindsFirstEntryWithSpawn_ForTheLevel()
        {
            var a = ScriptableObject.CreateInstance<DeathDebtLevelDefinition>();
            var b = ScriptableObject.CreateInstance<DeathDebtLevelDefinition>();
            var go = new GameObject("RaceStageDriverTests_spawn");
            try
            {
                var list = new List<StageSpawnRouter.Entry>
                {
                    new StageSpawnRouter.Entry { level = a, spawn = null },
                    new StageSpawnRouter.Entry { level = a, spawn = go.transform },
                };
                Assert.AreSame(list[1], StageSpawnRouter.Find(list, a), "an entry without a spawn is skipped");
                Assert.IsNull(StageSpawnRouter.Find(list, b), "a level without an entry is left alone");
                Assert.IsNull(StageSpawnRouter.Find(list, null));
                Assert.IsNull(StageSpawnRouter.Find(null, a));
            }
            finally
            {
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(a);
                Object.DestroyImmediate(b);
            }
        }

        // ---------- CourseRun externally-owned mode ----------

        [Test]
        public void CourseRun_DefaultsToMgps002Mode()
        {
            var go = new GameObject("RaceStageDriverTests_run");
            try
            {
                var run = go.AddComponent<CourseRun>();
                Assert.IsFalse(run.ExternallyOwned, "default = MGPS-002 standalone behaviour");
                Assert.IsFalse(run.Armed);
                LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("not externally owned"));
                run.ArmOfficial();
                Assert.IsFalse(run.Armed, "arming needs an external owner");
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void CourseRun_ExternalOwner_ArmDisarm_AndDevToolsOff()
        {
            var go = new GameObject("RaceStageDriverTests_run");
            try
            {
                var run = go.AddComponent<CourseRun>();
                run.checkpoints = new[] { go.AddComponent<CourseCheckpoint>() };
                run.SetExternalOwner(true);
                Assert.IsTrue(run.ExternallyOwned);
                Assert.IsFalse(run.Armed, "owned = dormant until armed");
                Assert.IsFalse(run.GoToStation(0), "practice stations are off in production");
                run.ArmOfficial();
                Assert.IsTrue(run.Armed);
                run.Disarm();
                Assert.IsFalse(run.Armed);
                run.ArmOfficial();
                run.FullRestart();
                Assert.IsFalse(run.Armed, "a full restart is a disarm when externally owned");
                Assert.AreEqual(CourseState.Waiting, run.State);
                run.ArmOfficial();
                run.SetExternalOwner(false);
                Assert.IsFalse(run.Armed);
                Assert.IsFalse(run.ExternallyOwned);
            }
            finally { Object.DestroyImmediate(go); }
        }

        // ---------- HCD ruling R2: serialized Contract / race-bonus policy on the driver ----------

        [Test]
        public void R2_Driver_ContractPolicy_DefaultsToExclusive_AndReachesTheEvaluator()
        {
            var go = new GameObject("RaceStageDriverTests_policy");
            RaceStageDriver d = null;
            try
            {
                d = go.AddComponent<RaceStageDriver>();
                Assert.AreEqual(RaceBonusContractPolicy.Exclusive, d.contractPolicy, "R2 default = exclusive");
                var ev = d.CreateEvaluator(null, null, new ObjectiveSpec { type = ObjectiveType.Survival, timeLimitSeconds = 300 });
                Assert.AreEqual(RaceBonusContractPolicy.Exclusive, ev.ContractPolicy, "RSM reads the policy from the evaluator");
                Assert.AreSame(ev, d.Current);
            }
            finally
            {
                if (d != null) ExternalRulesetRegistry.Unregister(d);
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void R2_Driver_UnapprovedPolicy_Warns_AndIsCarriedForTheFallback()
        {
            var go = new GameObject("RaceStageDriverTests_policy_bad");
            RaceStageDriver d = null;
            try
            {
                d = go.AddComponent<RaceStageDriver>();
                d.contractPolicy = (RaceBonusContractPolicy)99;
                LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("not HCD-approved"));
                var ev = d.CreateEvaluator(null, null, new ObjectiveSpec());
                Assert.AreEqual((RaceBonusContractPolicy)99, ev.ContractPolicy, "carried raw; DecidePayout falls back to Exclusive and flags it");
            }
            finally
            {
                if (d != null) ExternalRulesetRegistry.Unregister(d);
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void R2_BuildEvaluator_CarriesThePolicy_AndIntroLine()
        {
            var ev = RaceStageDriver.BuildEvaluator(new ObjectiveSpec(), true, RaceBonusContractPolicy.Exclusive);
            Assert.AreEqual(RaceBonusContractPolicy.Exclusive, ev.ContractPolicy);
            Assert.AreEqual(RaceStageDriver.IntroStatus, ev.StatusText);
            Assert.AreEqual(ObjectiveStatus.NotStarted, ev.Status, "the stage has not begun: RSM begins it at Live");
            Assert.AreEqual(RaceStageDriver.MissingCourseStatus, RaceStageDriver.BuildEvaluator(new ObjectiveSpec(), false, RaceBonusContractPolicy.Exclusive).StatusText);
        }

        [Test]
        public void CourseActor_ReleaseMovementLock_DoesNotReenablePlayerInput()
        {
            var go = new GameObject("RaceStageDriverTests_actor");
            try
            {
                var motor = go.AddComponent<FirstPersonPlayerMotor>();
                var actor = go.AddComponent<CourseActor>();
                actor.motor = motor;
                actor.SetMovementLocked(true);
                Assert.IsTrue(actor.MovementLocked);
                Assert.IsFalse(motor.InputEnabled);
                actor.ReleaseMovementLock();
                Assert.IsFalse(actor.MovementLocked, "the course no longer re-asserts its lock");
                Assert.IsFalse(motor.InputEnabled, "input stays as the run machine left it (e.g. frozen for a menu)");
            }
            finally { Object.DestroyImmediate(go); }
        }
    }
}
