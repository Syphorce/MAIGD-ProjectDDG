using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace DeathDebt.Tests
{
    /// <summary>Gate G1 runtime proof: the migrated level plays like the legacy schedule, and authored spawns follow the D2 rules.</summary>
    public class LevelRuntimeTests
    {
        RunStateMachine run;
        WaveScheduler scheduler;
        HazardRegistry registry;
        HazardDefinition cube;
        readonly List<UnityEngine.Object> made = new List<UnityEngine.Object>();

        IEnumerator LoadArena(float waveScale)
        {
            yield return SceneManager.LoadSceneAsync("Exp1B_Arena", LoadSceneMode.Single);
            UnityEngine.Object.FindFirstObjectByType<RunStateMachine>().UseLegacyWaveLoop(); // G2: the arena now runs the normal path; these tests cover the legacy wave loop
            run = UnityEngine.Object.FindFirstObjectByType<RunStateMachine>();
            scheduler = UnityEngine.Object.FindFirstObjectByType<WaveScheduler>();
            registry = UnityEngine.Object.FindFirstObjectByType<HazardRegistry>();
            var comfort = UnityEngine.Object.FindFirstObjectByType<ComfortSettingsService>();
            comfort.persist = false;
            comfort.Load();
            UnityEngine.Object.FindFirstObjectByType<HazardQASpawner>().enabled = false;
            UnityEngine.Object.FindFirstObjectByType<PlayerHealth>().Invulnerable = true;
            run.waveDurationScale = waveScale;
            cube = run.schedule.waves[0].families[0].hazard;
            for (int i = 0; i < 5; i++) yield return null;
        }

        [TearDown]
        public void TearDown()
        {
            Time.timeScale = 1f;
            foreach (var o in made) if (o != null) UnityEngine.Object.Destroy(o);
            made.Clear();
        }

        static IEnumerator WaitUntil(Func<bool> condition, float timeoutRealtime, string what)
        {
            float t = 0f;
            while (!condition() && t < timeoutRealtime) { t += Time.unscaledDeltaTime; yield return null; }
            Assert.IsTrue(condition(), "Timed out waiting for " + what);
        }

        /// <summary>Plays the trial to Victory, taking the first card each time. Returns the wave labels seen and the menu count.</summary>
        IEnumerator PlayThrough(List<string> labels, int[] menus)
        {
            run.BeginTrial();
            int startFrame = Time.frameCount;
            while (run.State != RunState.Victory)
            {
                if (Time.frameCount - startFrame > 20000) Assert.Fail("Trial did not finish");
                if (run.State == RunState.Wave && (labels.Count == 0 || labels[labels.Count - 1] != run.CurrentWave.label))
                    labels.Add(run.CurrentWave.label);
                if (run.State == RunState.Cards)
                {
                    Assert.AreEqual(3, run.cards.CurrentOffer.Count);
                    menus[0]++;
                    run.cards.Choose(0);
                }
                yield return null;
            }
        }

        DeathDebtLevelDefinition NewLevel(params LevelWave[] waves)
        {
            var level = ScriptableObject.CreateInstance<DeathDebtLevelDefinition>();
            made.Add(level);
            level.hazards.waves.AddRange(waves);
            level.EnsureIds();
            Assert.AreEqual("", level.Validate(), "test level must be valid");
            return level;
        }

        LevelWave AuthoredWave(float seconds, int maxActive, params LevelSpawner[] spawners) =>
            new LevelWave
            {
                label = "Authored", activeSeconds = seconds, maxActive = maxActive, mode = WaveMode.Authored,
                groups = new List<SpawnGroup> { new SpawnGroup { name = "G", spawners = new List<LevelSpawner>(spawners) } },
            };

        LevelSpawner CubeSpawner(float bearing, float delay, float warning = 0.5f) =>
            new LevelSpawner { hazard = cube, bearingDegrees = bearing, delay = delay, count = 1, warningDuration = warning };

        // ---- equivalence and rollback ----

        [UnityTest]
        public IEnumerator LevelPath_IsActive_AndPlaysLikeTheLegacySchedule()
        {
            yield return LoadArena(0.1f);
            Assert.IsNotNull(run.level, "Rig builder wires run.level");
            Assert.AreSame(run.level, run.ActiveLevel);
            Assert.AreEqual(run.schedule.Count, run.WaveCount);

            var labels = new List<string>();
            var menus = new int[1];
            yield return PlayThrough(labels, menus);

            Assert.AreEqual(RunState.Victory, run.State);
            Assert.AreEqual(3, menus[0], "three card menus");
            Assert.AreEqual(run.schedule.Count, labels.Count);
            for (int i = 0; i < labels.Count; i++) Assert.AreEqual(run.schedule.waves[i].label, labels[i]);
            Assert.AreEqual(0, scheduler.Emissions.Count, "Random waves log no authored emissions");
        }

        [UnityTest]
        public IEnumerator Rollback_ClearingLevel_UsesWaveScheduleAgain()
        {
            yield return LoadArena(0.1f);
            run.level = null;
            run.ApplySource();
            Assert.IsNull(run.ActiveLevel);
            Assert.AreEqual(run.schedule.Count, run.WaveCount);

            var labels = new List<string>();
            var menus = new int[1];
            yield return PlayThrough(labels, menus);

            Assert.AreEqual(RunState.Victory, run.State);
            Assert.AreEqual(3, menus[0]);
            Assert.AreEqual(run.schedule.Count, labels.Count);
            for (int i = 0; i < labels.Count; i++) Assert.AreEqual(run.schedule.waves[i].label, labels[i]);
        }

        [UnityTest]
        public IEnumerator PreviewOverride_TakesPrecedenceOverLevel()
        {
            yield return LoadArena(1f);
            var level = NewLevel(AuthoredWave(3f, 3, CubeSpawner(90f, 0.5f)));
            run.levelOverride = level;
            run.ApplySource();
            Assert.AreSame(level, run.ActiveLevel);
            Assert.AreEqual(1, run.WaveCount);
            run.levelOverride = null;
            run.ApplySource();
            Assert.AreSame(run.level, run.ActiveLevel);
        }

        // ---- authored emissions ----

        [UnityTest]
        public IEnumerator AuthoredSpawner_SpawnsAtItsBearingAndTime()
        {
            yield return LoadArena(1f);
            run.levelOverride = NewLevel(AuthoredWave(6f, 3, CubeSpawner(90f, 0.5f, warning: 0.5f)));
            run.ApplySource();
            run.BeginTrial();

            yield return WaitUntil(() => scheduler.Emissions.Count == 1 && scheduler.Emissions[0].status != EmissionStatus.Pending, 3f, "warning");
            var rec = scheduler.Emissions[0];
            Assert.AreEqual(90f, rec.bearing, 1e-3f);
            Assert.AreEqual(0.5f, rec.warningTime.Value, 0.2f, "warning starts at the planned time");
            Assert.AreEqual(1, registry.ActiveWarnings.Count);
            Assert.AreEqual(90f, registry.ActiveWarnings[0].EntryBearing, 1e-3f);

            yield return WaitUntil(() => rec.status == EmissionStatus.Launched, 3f, "launch");
            Assert.AreEqual(1.0f, rec.activationTime.Value, 0.3f, "launch after the 0.5 s warning");
            Assert.IsFalse(rec.delayed);
            Assert.AreEqual(1, registry.ActiveHazards.Count);
            Assert.AreSame(cube, registry.ActiveHazards[0].definition);
            var sp = UnityEngine.Object.FindFirstObjectByType<HazardSpawner>();
            float entryX = SpawnGeometry.EntryRadius(sp.tuning.arenaRadius, sp.entryInset);
            Assert.AreEqual(entryX, registry.ActiveHazards[0].transform.position.x, 0.6f, "enters at the bearing-90 wall");
        }

        [UnityTest]
        public IEnumerator BlockedAuthoredEvent_ExpiresAfterMaxWait()
        {
            yield return LoadArena(1f);
            // Wave cap 1: the first cube lives 7 s, so the second event can only wait, then expire (2 s default).
            run.levelOverride = NewLevel(AuthoredWave(8f, 1, CubeSpawner(90f, 0.2f), CubeSpawner(270f, 0.3f)));
            run.ApplySource();
            run.BeginTrial();

            yield return WaitUntil(() => scheduler.Emissions.Count == 2 && scheduler.Emissions[1].status == EmissionStatus.ExpiredBlocked, 5f, "second event to expire");
            Assert.AreNotEqual(EmissionStatus.Pending, scheduler.Emissions[0].status);
            Assert.IsFalse(scheduler.Emissions[1].activationTime.HasValue);
            Assert.IsFalse(scheduler.Emissions[1].warningTime.HasValue, "never warned: blocked before its warning");
            Assert.AreEqual(1, registry.CountLive(), "only the first event is on the field");
        }

        [UnityTest]
        public IEnumerator AuthoredEvents_NeverSpillPastWaveEnd()
        {
            yield return LoadArena(1f);
            var wave1 = AuthoredWave(2f, 3, CubeSpawner(90f, 1.9f, warning: 0.9f), CubeSpawner(180f, 10f));
            var wave2 = AuthoredWave(2f, 3, CubeSpawner(0f, 5f));
            run.levelOverride = NewLevel(wave1, wave2);
            run.ApplySource();
            run.BeginTrial();

            yield return WaitUntil(() => run.State == RunState.Cards, 6f, "wave 1 end");
            var records = scheduler.Emissions;
            Assert.AreEqual(2, records.Count);
            Assert.AreEqual(EmissionStatus.ExpiredWaveEnd, records[0].status, "warning still showing at wave end is cancelled");
            Assert.AreEqual(EmissionStatus.ExpiredWaveEnd, records[1].status);
            Assert.AreEqual(0, registry.CountLive(), "nothing survives the wave");

            run.cards.Choose(0);
            yield return new WaitForSeconds(1f);
            Assert.AreEqual(RunState.Wave, run.State);
            Assert.AreEqual(1, scheduler.Emissions.Count, "wave 2 has only its own emission");
            Assert.AreSame(wave2.groups[0], scheduler.Emissions[0].group);
            Assert.AreEqual(0, registry.CountLive(), "wave 1's late events did not carry over");
        }
    }
}
