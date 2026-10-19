using System;
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace DeathDebt.Tests
{
    /// <summary>Runtime proxies for GDD v1.1 U09–U11 (hearts, immunity, defeat, shield) and the camera-stability rule.</summary>
    public class HealthTests
    {
        FirstPersonPlayerMotor player;
        CameraComfortController eye;
        HazardRegistry registry;
        HazardSpawner spawner;
        HazardQASpawner qa;
        PlayerHealthAndShield health;
        DefeatController defeat;
        InputRouter input;

        IEnumerator LoadArena()
        {
            yield return SceneManager.LoadSceneAsync("Exp1B_Arena", LoadSceneMode.Single);
            player = UnityEngine.Object.FindFirstObjectByType<FirstPersonPlayerMotor>();
            eye = UnityEngine.Object.FindFirstObjectByType<CameraComfortController>();
            registry = UnityEngine.Object.FindFirstObjectByType<HazardRegistry>();
            spawner = UnityEngine.Object.FindFirstObjectByType<HazardSpawner>();
            qa = UnityEngine.Object.FindFirstObjectByType<HazardQASpawner>();
            health = UnityEngine.Object.FindFirstObjectByType<PlayerHealthAndShield>();
            defeat = UnityEngine.Object.FindFirstObjectByType<DefeatController>();
            input = UnityEngine.Object.FindFirstObjectByType<InputRouter>();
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

        /// <summary>Fires a Cube straight at the standing player from <paramref name="distance"/> m on the given side.</summary>
        Hazard FireCube(float distance, float side = 1f)
        {
            float y = eye.transform.position.y;
            var start = player.transform.position + new Vector3(0f, 0f, distance * side);
            start.y = y;
            return registry.Launch(qa.cube, qa.cube.Launch(start, new Vector3(0f, 0f, -side), player.transform.position), player.transform, 13f);
        }

        [UnityTest]
        public IEnumerator U09_OneHit_RemovesExactlyOneHeart_ThenOneSecondImmunity_CameraUnmoved()
        {
            yield return LoadArena();
            Assert.AreEqual(3, health.Hearts);
            var camPos = eye.transform.position;
            var camRot = eye.transform.rotation;
            float fov = eye.Camera.fieldOfView;

            // Two cubes arriving together from opposite sides: only one may count.
            var a = FireCube(3f, 1f);
            var b = FireCube(3f, -1f);
            yield return WaitUntil(() => health.Hearts < 3, 2f);
            for (int i = 0; i < 20; i++) yield return null;
            Assert.AreEqual(2, health.Hearts, "Simultaneous contacts must cost exactly one heart");
            Assert.IsTrue(health.IsImmune, "Immunity after a hit");
            Assert.AreNotEqual(a.IsActive, b.IsActive, "Exactly one cube consumed; the other passes through during immunity");

            Assert.Less(Vector3.Distance(camPos, eye.transform.position), 0.001f, "Camera moved on hit");
            Assert.Less(Quaternion.Angle(camRot, eye.transform.rotation), 0.01f, "Camera rotated on hit");
            Assert.AreEqual(fov, eye.Camera.fieldOfView, 1e-4f, "FOV changed on hit");

            registry.ClearAll();
            yield return WaitUntil(() => !health.IsImmune, 1.5f);
            FireCube(3f);
            yield return WaitUntil(() => health.Hearts < 2, 2f);
            Assert.AreEqual(1, health.Hearts, "Hit after immunity counts");
        }

        [UnityTest]
        public IEnumerator U10_ThirdHit_DefeatsOnce_ClearsHazards_ThenRetryRestoresAttempt()
        {
            yield return LoadArena();
            int defeats = 0;
            health.Defeated += _ => defeats++;
            spawner.SetSeed(4);
            for (int hit = 0; hit < 3; hit++)
            {
                int before = health.Hearts;
                FireCube(3f);
                yield return WaitUntil(() => health.Hearts < before, 2f);
                yield return WaitUntil(() => !health.IsImmune, 1.5f);
                if (hit == 1) { spawner.RequestSpawn(qa.cone); spawner.RequestSpawn(qa.halfMoon); }
            }
            yield return null;
            Assert.AreEqual(0, health.Hearts);
            Assert.AreEqual(1, defeats, "Defeat must fire exactly once");
            Assert.IsTrue(defeat.IsShowingResults);
            Assert.AreEqual(qa.cube, defeat.FinalHazard, "Results name the final hazard");
            Assert.AreEqual(0, registry.ActiveHazards.Count, "Hazards cleared on defeat");
            Assert.AreEqual(0, registry.ActiveWarnings.Count, "Warnings cleared on defeat");
            Assert.IsFalse(spawner.spawningEnabled, "Spawning stopped");
            Assert.IsFalse(spawner.RequestSpawn(qa.cube), "No spawns while defeated");
            Assert.AreEqual(InputRouter.Mode.Menu, input.CurrentMode, "Cursor freed for results");

            // Further contacts after defeat are ignored.
            Assert.IsFalse(health.TryHit(null));
            Assert.AreEqual(1, defeats);

            defeat.Retry();
            yield return null;
            Assert.AreEqual(3, health.Hearts, "Retry restores three hearts");
            Assert.IsFalse(health.IsDefeated);
            Assert.IsFalse(defeat.IsShowingResults);
            Assert.IsTrue(spawner.spawningEnabled);
            Assert.AreEqual(InputRouter.Mode.Gameplay, input.CurrentMode);
            Assert.AreEqual(0f, defeat.AttemptSeconds, 0.05f, "Attempt timer reset");
            Assert.IsTrue(spawner.RequestSpawn(qa.cube), "Spawning works again");
        }

        [UnityTest]
        public IEnumerator U11_ShieldAbsorbsFirstHit_BeforeHearts_WithImmunity()
        {
            yield return LoadArena();
            Assert.IsTrue(health.AddShieldCharge());
            Assert.IsTrue(health.AddShieldCharge());
            Assert.IsFalse(health.AddShieldCharge(), "Shield capped at two");
            Assert.AreEqual(2, health.ShieldCharges);

            FireCube(3f);
            yield return WaitUntil(() => health.ShieldCharges < 2, 2f);
            Assert.AreEqual(1, health.ShieldCharges, "Shield consumed first");
            Assert.AreEqual(3, health.Hearts, "Hearts untouched while shielded");
            Assert.IsTrue(health.IsImmune, "Immunity after shield hit");
        }

        [UnityTest]
        public IEnumerator Restart_ResetsHeartsAndShield()
        {
            yield return LoadArena();
            health.AddShieldCharge();
            FireCube(3f);
            yield return WaitUntil(() => health.ShieldCharges == 0, 2f);
            yield return WaitUntil(() => !health.IsImmune, 1.5f);
            FireCube(3f);
            yield return WaitUntil(() => health.Hearts < 3, 2f);
            UnityEngine.Object.FindFirstObjectByType<RestartController>().Restart();
            yield return null;
            Assert.AreEqual(3, health.Hearts);
            Assert.AreEqual(0, health.ShieldCharges, "Temporary shield resets on restart");
            Assert.IsFalse(health.IsImmune);
        }

        [UnityTest]
        public IEnumerator Immunity_PausesWithGame()
        {
            yield return LoadArena();
            var pause = UnityEngine.Object.FindFirstObjectByType<PauseController>();
            FireCube(3f);
            yield return WaitUntil(() => health.Hearts < 3, 2f);
            pause.SetPaused(true);
            yield return new WaitForSecondsRealtime(1.5f);
            Assert.IsTrue(health.IsImmune, "Immunity must not run out while paused");
            pause.SetPaused(false);
        }
    }
}
