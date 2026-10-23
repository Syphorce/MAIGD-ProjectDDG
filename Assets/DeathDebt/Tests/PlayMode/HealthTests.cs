using System;
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace DeathDebt.Tests
{
    /// <summary>
    /// Arena proofs of the G1 Health pool (GDD Rev 2 §4.3.1; M2-T04, M2-T05): variable damage, 0.5 s invulnerability,
    /// simultaneous contacts, death, persistence across waves, reset to upgraded max, Heal clamp, Guard, penalty damage,
    /// and the HUD. Replaces the M1 hearts/shield tests (U09–U11), which encoded the retired model.
    /// </summary>
    public class HealthTests
    {
        FirstPersonPlayerMotor player;
        CameraComfortController eye;
        HazardRegistry registry;
        HazardSpawner spawner;
        HazardQASpawner qa;
        PlayerHealth health;
        RunStateMachine run;
        InputRouter input;
        CardSelectionController cards;
        CombatHudView hud;

        IEnumerator LoadArena()
        {
            yield return SceneManager.LoadSceneAsync("Exp1B_Arena", LoadSceneMode.Single);
            UnityEngine.Object.FindFirstObjectByType<RunStateMachine>().UseLegacyWaveLoop(); // G2: the arena now runs the normal path; these tests cover the legacy wave loop
            player = UnityEngine.Object.FindFirstObjectByType<FirstPersonPlayerMotor>();
            eye = UnityEngine.Object.FindFirstObjectByType<CameraComfortController>();
            registry = UnityEngine.Object.FindFirstObjectByType<HazardRegistry>();
            spawner = UnityEngine.Object.FindFirstObjectByType<HazardSpawner>();
            qa = UnityEngine.Object.FindFirstObjectByType<HazardQASpawner>();
            health = UnityEngine.Object.FindFirstObjectByType<PlayerHealth>();
            run = UnityEngine.Object.FindFirstObjectByType<RunStateMachine>();
            input = UnityEngine.Object.FindFirstObjectByType<InputRouter>();
            cards = UnityEngine.Object.FindFirstObjectByType<CardSelectionController>();
            hud = UnityEngine.Object.FindFirstObjectByType<CombatHudView>();
            var comfort = UnityEngine.Object.FindFirstObjectByType<ComfortSettingsService>();
            comfort.persist = false;
            comfort.Load();
            qa.enabled = false;
            for (int i = 0; i < 10; i++) yield return null;
        }

        static IEnumerator WaitUntil(Func<bool> condition, float timeout)
        {
            float t = 0f;
            while (!condition() && t < timeout) { t += Time.deltaTime; yield return null; }
        }

        /// <summary>Fires <paramref name="def"/> straight at the standing player from <paramref name="distance"/> m on the given side.</summary>
        Hazard Fire(HazardDefinition def, float distance, float side = 1f)
        {
            float y = eye.transform.position.y;
            var start = player.transform.position + new Vector3(0f, 0f, distance * side);
            start.y = y;
            return registry.Launch(def, def.Launch(start, new Vector3(0f, 0f, -side), player.transform.position), player.transform, 13f);
        }

        Hazard FireCube(float distance, float side = 1f) => Fire(qa.cube, distance, side);

        [UnityTest]
        public IEnumerator H01_Hit_RemovesHazardDamage_SimultaneousContactsCountOnce_CameraUnmoved()
        {
            yield return LoadArena();
            int max = health.Max;
            Assert.AreEqual(health.UpgradedMaxHealth, health.Current, "Starts full");
            int dmg = health.DamageFor(qa.cube);
            Assert.Greater(dmg, 0);
            var camPos = eye.transform.position;
            var camRot = eye.transform.rotation;
            float fov = eye.Camera.fieldOfView;

            // Two cubes arriving together from opposite sides: one hit's worth of damage only.
            var a = FireCube(3f, 1f);
            var b = FireCube(3f, -1f);
            yield return WaitUntil(() => health.Current < max, 2f);
            for (int i = 0; i < 20; i++) yield return null;
            Assert.AreEqual(max - dmg, health.Current, "Simultaneous contacts must cost exactly one hit");
            Assert.AreNotEqual(a.IsActive, b.IsActive, "Exactly one cube consumed; the other passes through");

            Assert.Less(Vector3.Distance(camPos, eye.transform.position), 0.001f, "Camera moved on hit");
            Assert.Less(Quaternion.Angle(camRot, eye.transform.rotation), 0.01f, "Camera rotated on hit");
            Assert.AreEqual(fov, eye.Camera.fieldOfView, 1e-4f, "FOV changed on hit");
        }

        [UnityTest]
        public IEnumerator H02_Invulnerability_LastsHalfSecond()
        {
            yield return LoadArena();
            Assert.AreEqual(0.5f, health.invulnerabilitySeconds, 1e-6f, "Approved base window");
            double hitAt = -1;
            health.Damaged += (_, __) => { if (hitAt < 0) hitAt = Time.timeAsDouble; };
            FireCube(3f);
            yield return WaitUntil(() => hitAt >= 0, 2f);
            Assert.GreaterOrEqual(hitAt, 0, "The cube hit");
            Assert.IsTrue(health.IsImmune);
            int afterFirst = health.Current;

            // Inside the window a direct hit is ignored...
            yield return WaitUntil(() => Time.timeAsDouble - hitAt >= 0.3, 1f);
            health.ApplyDamage(10, "probe");
            Assert.AreEqual(afterFirst, health.Current, "Ignored at +0.3 s");
            Assert.IsTrue(health.IsImmune);

            // ...and the window closes 0.5 s after the hit (within one frame).
            yield return WaitUntil(() => !health.IsImmune, 1f);
            double window = Time.timeAsDouble - hitAt;
            Assert.AreEqual(0.5, window, Time.maximumDeltaTime + 0.05, $"Measured window {window:0.000} s");
            health.ApplyDamage(10, "probe");
            Assert.AreEqual(afterFirst - 10, health.Current, "Counts once the window has closed");
        }

        [UnityTest]
        public IEnumerator H03_VariableDamage_PerHazard_AndLevelOverride()
        {
            yield return LoadArena();
            Assert.AreNotEqual(qa.cube.damage, qa.cone.damage, "Hazard families differ in damage (TEMP balance)");
            int before = health.Current;
            Fire(qa.cone, 3f);
            yield return WaitUntil(() => health.Current < before, 3f);
            Assert.AreEqual(before - qa.cone.damage, health.Current, "Cone removes the Cone's damage");

            yield return WaitUntil(() => !health.IsImmune, 1f);
            registry.ClearAll();
            health.DamageResolver = d => d == qa.cube ? 37 : d.damage; // what a level override supplies
            before = health.Current;
            FireCube(3f);
            yield return WaitUntil(() => health.Current < before, 2f);
            Assert.AreEqual(before - 37, health.Current, "Level override replaces the definition's damage");
        }

        [UnityTest]
        public IEnumerator H04_ZeroHealth_DefeatsOnce_EndsRun_NamesCause_ThenRetryRestoresFull()
        {
            yield return LoadArena();
            int defeats = 0;
            health.Defeated += _ => defeats++;
            run.BeginTrial();
            health.ApplyDamage(health.Current - 1, "setup");
            yield return WaitUntil(() => !health.IsImmune, 1f);
            registry.ClearAll();
            FireCube(3f);
            yield return WaitUntil(() => health.IsDefeated, 2f);
            yield return null;
            Assert.AreEqual(0, health.Current);
            Assert.AreEqual(1, defeats, "Defeat must fire exactly once");
            Assert.AreEqual(RunState.Defeat, run.State);
            Assert.AreEqual(qa.cube.displayName, run.FinalCause, "Results name the final hazard");
            Assert.AreEqual(0, registry.ActiveHazards.Count, "Hazards cleared on defeat");
            Assert.IsFalse(spawner.spawningEnabled, "Spawning stopped");
            Assert.AreEqual(InputRouter.Mode.Menu, input.CurrentMode, "Cursor freed for results");

            Assert.IsFalse(health.TryHit(null), "Contacts after defeat are ignored");
            health.ApplyPenaltyDamage(10, "after");
            Assert.AreEqual(1, defeats);
            Assert.AreEqual(0, health.Heal(50), "No healing after death");

            run.Retry();
            yield return null;
            Assert.AreEqual(health.UpgradedMaxHealth, health.Current, "Retry (new run) restores full Health");
            Assert.IsFalse(health.IsDefeated);
            Assert.IsFalse(health.IsImmune);
            Assert.AreEqual("", run.FinalCause);
            Assert.AreEqual(RunState.Ready, run.State);
        }

        [UnityTest]
        public IEnumerator H05_Health_CarriesAcrossWaves_ResetsToUpgradedMaxOnNewRun()
        {
            yield return LoadArena();
            run.waveDurationScale = 0.1f;
            run.BeginTrial();
            health.ApplyDamage(30, "setup");
            int carried = health.Current;
            run.CompleteWave();
            yield return WaitUntil(() => run.State == RunState.Cards, 2f);
            Assert.AreEqual(carried, health.Current, "No free reset at the wave/minigame boundary");
            cards.Choose(0);
            yield return null;
            Assert.AreEqual(RunState.Wave, run.State);
            Assert.AreEqual(1, run.WaveIndex);
            Assert.AreEqual(carried, health.Current, "Health carries into the next wave");

            health.MaxHealthBonus = 20; // permanent Max Health upgrade bought between runs (G3 wiring)
            run.Retry();
            yield return null;
            Assert.AreEqual(health.baseMaxHealth + 20, health.Max);
            Assert.AreEqual(health.Max, health.Current, "A new run starts at the upgraded maximum");
            health.MaxHealthBonus = 0;
        }

        [UnityTest]
        public IEnumerator H06_Heal_ClampsToMax()
        {
            yield return LoadArena();
            health.ApplyDamage(30, "setup");
            Assert.AreEqual(20, health.Heal(20));
            Assert.AreEqual(health.Max - 10, health.Current);
            Assert.AreEqual(10, health.Heal(500), "Only up to max");
            Assert.AreEqual(health.Max, health.Current);
        }

        [UnityTest]
        public IEnumerator H07_GuardCard_AbsorbsNextHit_ThenInvulnerability()
        {
            yield return LoadArena();
            Assert.IsTrue(health.AddGuardCharge());
            Assert.IsTrue(health.AddGuardCharge());
            Assert.IsFalse(health.AddGuardCharge(), "Guard capped (TEMP cap 2)");
            int full = health.Current;
            FireCube(3f);
            yield return WaitUntil(() => health.GuardCharges < 2, 2f);
            Assert.AreEqual(1, health.GuardCharges, "Guard consumed first");
            Assert.AreEqual(full, health.Current, "No Health lost while guarded");
            Assert.IsTrue(health.IsImmune, "Normal invulnerability after a guarded hit");

            UnityEngine.Object.FindFirstObjectByType<RestartController>().Restart();
            yield return null;
            Assert.AreEqual(0, health.GuardCharges, "Guard is run-only");
        }

        [UnityTest]
        public IEnumerator H08_PenaltyDamage_TempRules_IgnoresWindow_CanEndRun()
        {
            yield return LoadArena();
            run.BeginTrial();
            health.ApplyDamage(10, "setup");
            Assert.IsTrue(health.IsImmune);
            int before = health.Current;
            health.ApplyPenaltyDamage(5, "Objective penalty");
            Assert.AreEqual(before - 5, health.Current, "TEMP: penalty not blocked by hit invulnerability");

            health.ApplyPenaltyDamage(health.Current, "Objective penalty");
            yield return null;
            Assert.IsTrue(health.IsDefeated, "TEMP: penalty can end the run");
            Assert.AreEqual(RunState.Defeat, run.State);
            Assert.AreEqual("Objective penalty", run.FinalCause, "Cause of death names the penalty");
        }

        [UnityTest]
        public IEnumerator H09_Invulnerability_PausesWithGame()
        {
            yield return LoadArena();
            var pause = UnityEngine.Object.FindFirstObjectByType<PauseController>();
            int max = health.Current;
            FireCube(3f);
            yield return WaitUntil(() => health.Current < max, 2f);
            pause.SetPaused(true);
            yield return new WaitForSecondsRealtime(1.0f);
            Assert.IsTrue(health.IsImmune, "Invulnerability must not run out while paused");
            pause.SetPaused(false);
        }

        [UnityTest]
        public IEnumerator H10_Hud_ShowsValue_Critical_Invulnerable()
        {
            yield return LoadArena();
            yield return null;
            Assert.AreEqual($"HP {health.Max} / {health.Max}", hud.HealthText);
            Assert.IsFalse(hud.ShowsCritical);
            health.ApplyDamage(health.Max - Mathf.FloorToInt(health.Max * health.lowHealthFraction), "setup");
            yield return null;
            Assert.AreEqual($"HP {health.Current} / {health.Max}", hud.HealthText);
            Assert.IsTrue(hud.ShowsCritical, "Critical state shown as text, not colour only");
            Assert.IsTrue(hud.ShowsInvulnerable, "INVULN shown during the window");
            yield return WaitUntil(() => !health.IsImmune, 1f);
            yield return null;
            Assert.IsFalse(hud.ShowsInvulnerable);
            health.Heal(health.Max);
            yield return null;
            Assert.IsFalse(hud.ShowsCritical);
        }
    }
}
