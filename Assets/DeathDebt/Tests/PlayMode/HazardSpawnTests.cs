using System;
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace DeathDebt.Tests
{
    /// <summary>Runtime proxies for GDD v1.1 U05–U08 plus pause, restart/leak and hit-consumption rules.</summary>
    public class HazardSpawnTests
    {
        FirstPersonPlayerMotor player;
        CameraComfortController eye;
        HazardRegistry registry;
        HazardSpawner spawner;
        HazardQASpawner qa;
        PauseController pause;
        RestartController restart;

        IEnumerator LoadArena()
        {
            yield return SceneManager.LoadSceneAsync("Exp1B_Arena", LoadSceneMode.Single);
            UnityEngine.Object.FindFirstObjectByType<RunStateMachine>().UseLegacyWaveLoop(); // G2: the arena now runs the normal path; these tests cover the legacy wave loop
            player = UnityEngine.Object.FindFirstObjectByType<FirstPersonPlayerMotor>();
            eye = UnityEngine.Object.FindFirstObjectByType<CameraComfortController>();
            registry = UnityEngine.Object.FindFirstObjectByType<HazardRegistry>();
            spawner = UnityEngine.Object.FindFirstObjectByType<HazardSpawner>();
            qa = UnityEngine.Object.FindFirstObjectByType<HazardQASpawner>();
            pause = UnityEngine.Object.FindFirstObjectByType<PauseController>();
            restart = UnityEngine.Object.FindFirstObjectByType<RestartController>();
            var comfort = UnityEngine.Object.FindFirstObjectByType<ComfortSettingsService>();
            comfort.persist = false;
            comfort.Load();
            qa.enabled = false; // tests drive spawns directly
            // These tests cover hazard behavior, not health: keep contacts from causing defeat mid-test.
            UnityEngine.Object.FindFirstObjectByType<PlayerHealth>().Invulnerable = true;
            for (int i = 0; i < 10; i++) yield return null;
        }

        static IEnumerator WaitUntil(Func<bool> condition, float timeout)
        {
            float t = 0f;
            while (!condition() && t < timeout) { t += Time.unscaledDeltaTime; yield return null; }
        }

        static Vector2 Flat(Vector3 v) => new Vector2(v.x, v.z);

        HazardDefinition[] Definitions => new[] { qa.cube, qa.halfMoon, qa.cone };

        [UnityTest]
        public IEnumerator U08_EachHazard_LaunchesAtEyeHeight_AwayFromPlayer()
        {
            yield return LoadArena();
            foreach (var def in Definitions)
            {
                Hazard launched = null;
                float eyeYAtLaunch = 0f;
                Vector3 playerAtLaunch = default;
                void OnLaunch(Hazard h) { launched = h; eyeYAtLaunch = eye.transform.position.y; playerAtLaunch = player.transform.position; }
                registry.HazardLaunched += OnLaunch;
                spawner.SetSeed(7);
                Assert.IsTrue(spawner.RequestSpawn(def), $"{def.name}: no entry found");
                Assert.AreEqual(1, registry.ActiveWarnings.Count, "Warning shown first");
                yield return WaitUntil(() => launched != null, def.warningTime + 1f);
                registry.HazardLaunched -= OnLaunch;

                Assert.IsNotNull(launched, $"{def.name} never launched");
                Assert.AreEqual(eyeYAtLaunch, launched.transform.position.y, 0.01f, $"{def.name} not at eye level");
                Assert.AreEqual(1.65f, launched.transform.position.y, 0.03f, "Standing eye height");
                Assert.GreaterOrEqual(Vector2.Distance(Flat(launched.Flight.Position), Flat(playerAtLaunch)), 3.4f, "Spawned too close");
                Assert.AreEqual(0, registry.ActiveWarnings.Count, "Warning released at launch");
                registry.ClearAll();
            }
        }

        [UnityTest]
        public IEnumerator Activation_IsHeld_WhilePlayerStandsAtEntry()
        {
            yield return LoadArena();
            Hazard launched = null;
            registry.HazardLaunched += h => launched = h;
            spawner.SetSeed(3);
            Assert.IsTrue(spawner.RequestSpawn(qa.cube));
            var plate = registry.ActiveWarnings[0].transform.position;
            var entryFlat = new Vector3(plate.x, 0f, plate.z).normalized * (spawner.tuning.arenaRadius - spawner.entryInset);
            player.Teleport(entryFlat * 0.98f, 0f);
            float t = 0f;
            while (t < qa.cube.warningTime + 0.6f) { t += Time.deltaTime; yield return null; }
            Assert.IsNull(launched, "Hazard launched through the player");
            Assert.AreEqual(1, registry.ActiveWarnings.Count, "Warning should be held");

            player.Teleport(Vector3.zero, 0f);
            yield return WaitUntil(() => launched != null, 1f);
            Assert.IsNotNull(launched, "Hazard should launch once the player moves away");
        }

        [UnityTest]
        public IEnumerator U05_Cube_FliesStraight_WithoutRotating()
        {
            yield return LoadArena();
            Hazard cube = null;
            registry.HazardLaunched += h => cube = h;
            spawner.SetSeed(11);
            spawner.RequestSpawn(qa.cube);
            yield return WaitUntil(() => cube != null, 2f);
            var rot = cube.transform.rotation;
            var p0 = cube.transform.position;
            var dir = cube.Flight.Direction;
            for (float t = 0f; t < 1.5f; t += Time.deltaTime)
            {
                player.Teleport(new Vector3(Mathf.Sin(t * 5f) * 3f, 0f, Mathf.Cos(t * 5f) * 3f), t * 200f); // player darts around
                yield return null;
                if (!cube.IsActive) break;
                Assert.Less(Quaternion.Angle(rot, cube.transform.rotation), 0.01f, "Cube rotated in flight");
                var off = cube.transform.position - p0;
                if (off.sqrMagnitude > 1e-4f) Assert.Less(Vector3.Angle(dir, new Vector3(off.x, 0f, off.z)), 0.1f, "Cube left its line");
            }
        }

        [UnityTest]
        public IEnumerator U06_HalfMoon_IgnoresMovementAfterLaunch()
        {
            yield return LoadArena();
            Hazard moon = null;
            registry.HazardLaunched += h => moon = h;
            spawner.SetSeed(5);
            spawner.RequestSpawn(qa.halfMoon);
            yield return WaitUntil(() => moon != null, 2f);
            var dir = moon.Flight.Direction;
            var rot = moon.transform.rotation;
            player.Teleport(new Vector3(-5f, 0f, -5f), 90f); // bait, then dodge
            for (int i = 0; i < 30; i++) yield return null;
            Assert.Less(Vector3.Angle(dir, moon.Flight.Direction), 0.001f, "Half-Moon retargeted");
            Assert.Less(Quaternion.Angle(rot, moon.transform.rotation), 0.01f, "Half-Moon rotated in flight");
        }

        [UnityTest]
        public IEnumerator U07_Cone_TurnsAtMost120PerSecond_AndExpires()
        {
            yield return LoadArena();
            Hazard cone = null;
            registry.HazardLaunched += h => cone = h;
            spawner.SetSeed(9);
            spawner.RequestSpawn(qa.cone);
            yield return WaitUntil(() => cone != null, 2f);
            var prev = cone.transform.forward;
            float maxRate = 0f, t = 0f;
            while (cone.IsActive && t < qa.cone.lifetime + 1f)
            {
                player.Teleport(new Vector3(Mathf.Sin(t * 3f) * 5f, 0f, Mathf.Cos(t * 3f) * 5f), 0f); // circle-strafe
                yield return null;
                t += Time.deltaTime;
                if (Time.deltaTime > 0f && cone.IsActive)
                    maxRate = Mathf.Max(maxRate, Vector3.Angle(prev, cone.transform.forward) / Time.deltaTime);
                prev = cone.transform.forward;
            }
            Assert.LessOrEqual(maxRate, 120f + 1f, "Cone exceeded its turn cap");
            Assert.IsFalse(cone.IsActive, "Cone never expired");
            Assert.LessOrEqual(t, qa.cone.lifetime + 0.1f, "Cone outlived its lifetime");
        }

        [UnityTest]
        public IEnumerator Pause_FreezesWarningsAndHazards()
        {
            yield return LoadArena();
            spawner.SetSeed(2);
            spawner.RequestSpawn(qa.halfMoon);
            yield return null;
            var warning = registry.ActiveWarnings[0];
            pause.SetPaused(true);
            float elapsed = warning.Elapsed;
            yield return new WaitForSecondsRealtime(1.5f);
            Assert.AreEqual(elapsed, warning.Elapsed, 1e-4f, "Warning advanced while paused");
            Assert.AreEqual(0, registry.ActiveHazards.Count, "Launched while paused");

            pause.SetPaused(false);
            yield return WaitUntil(() => registry.ActiveHazards.Count > 0, 2f);
            var h = registry.ActiveHazards[0];
            pause.SetPaused(true);
            var pos = h.transform.position;
            yield return new WaitForSecondsRealtime(0.5f);
            Assert.AreEqual(pos, h.transform.position, "Hazard moved while paused");
            pause.SetPaused(false);
        }

        [UnityTest]
        public IEnumerator Restart_ClearsAll_FiveTimes_WithoutLeaks()
        {
            yield return LoadArena();
            int instancesAfterFirst = -1;
            for (int cycle = 0; cycle < 5; cycle++)
            {
                spawner.SetSeed(100 + cycle);
                foreach (var def in Definitions) spawner.RequestSpawn(def);
                yield return WaitUntil(() => registry.ActiveHazards.Count >= 1, 2f);
                restart.Restart();
                yield return null;
                Assert.AreEqual(0, registry.ActiveHazards.Count, $"Cycle {cycle}: hazards survived restart");
                Assert.AreEqual(0, registry.ActiveWarnings.Count, $"Cycle {cycle}: warnings survived restart");
                if (cycle == 0) instancesAfterFirst = registry.InstantiatedCount;
            }
            Assert.AreEqual(instancesAfterFirst, registry.InstantiatedCount, "Pool kept instantiating (leak)");
        }

        [UnityTest]
        public IEnumerator Contact_ConsumesHazard_OnlyWhenHitAccepted()
        {
            yield return LoadArena();
            int contacts = 0;
            bool accept = false;
            registry.HitHandler = h => { contacts++; return accept; };
            float y = eye.transform.position.y;

            // Rejected (e.g. immune): the cube passes through and keeps flying; it reports contact once.
            var through = registry.Launch(qa.cube, qa.cube.Launch(new Vector3(0f, y, 3f), Vector3.back, Vector3.zero), player.transform, 13f);
            yield return WaitUntil(() => through.transform.position.z < -1.5f, 3f);
            Assert.AreEqual(1, contacts, "Contact should be reported once");
            Assert.IsTrue(through.IsActive, "Rejected hit must not consume the hazard");
            registry.ClearAll();

            // Accepted: consumed immediately.
            accept = true;
            contacts = 0;
            var hit = registry.Launch(qa.cube, qa.cube.Launch(new Vector3(0f, y, 3f), Vector3.back, Vector3.zero), player.transform, 13f);
            yield return WaitUntil(() => !hit.IsActive, 3f);
            Assert.AreEqual(1, contacts);
            Assert.IsFalse(hit.IsActive, "Accepted hit must consume the hazard");
            Assert.Greater(hit.transform.position.z, -0.5f, "Consumed at contact, not after passing through");
        }

        [UnityTest]
        public IEnumerator Cube_DespawnsAtFarWall()
        {
            yield return LoadArena();
            player.Teleport(new Vector3(6f, 0f, 0f), 0f); // out of the way
            float y = eye.transform.position.y;
            var cube = registry.Launch(qa.cube, qa.cube.Launch(new Vector3(0f, y, -12.3f), Vector3.forward, player.transform.position), player.transform, 13f);
            float t = 0f;
            while (cube.IsActive && t < 8f) { t += Time.deltaTime; yield return null; }
            Assert.IsFalse(cube.IsActive, "Cube never despawned");
            Assert.Less(t, qa.cube.lifetime, "Should end at the wall before its lifetime");
            Assert.Greater(cube.transform.position.z, 12f, "Ended near the far wall");
        }

        [UnityTest]
        public IEnumerator PassThroughCamera_HidesHazard_NoFullScreenBlackout()
        {
            yield return LoadArena(); // player invulnerable: hazards pass through, as during immunity
            foreach (var def in Definitions)
            {
                var e = eye.transform.position;
                // Fly sideways through the eye, starting 1.5 m to the left.
                var h = registry.Launch(def, def.Launch(e - eye.transform.right * 1.5f, eye.transform.right, player.transform.position), player.transform, 13f);
                yield return null;
                Assert.IsFalse(h.IsHiddenFromViewer, $"{def.displayName}: visible while approaching");
                bool wasHidden = false;
                float t = 0f;
                while (t < 1.5f && h.IsActive)
                {
                    float d = Vector3.Distance(h.transform.position, eye.transform.position);
                    if (d < 0.05f) Assert.IsTrue(h.IsHiddenFromViewer, $"{def.displayName}: camera inside a visible hazard");
                    if (d > 1.2f && wasHidden) Assert.IsFalse(h.IsHiddenFromViewer, $"{def.displayName}: still hidden after passing");
                    wasHidden |= h.IsHiddenFromViewer;
                    t += Time.deltaTime;
                    yield return null;
                }
                Assert.IsTrue(wasHidden, $"{def.displayName}: never hidden while passing through the camera");
                registry.ClearAll();
            }
        }

        [UnityTest]
        public IEnumerator HazardAtCamera_IsHidden_EvenWhilePaused()
        {
            yield return LoadArena();
            var e = eye.transform.position;
            var h = registry.Launch(qa.cube, qa.cube.Launch(e + eye.transform.forward * 0.05f, eye.transform.right, player.transform.position), player.transform, 13f);
            pause.SetPaused(true);
            yield return null;
            yield return null;
            Assert.IsTrue(h.IsHiddenFromViewer, "Paused with the camera inside a hazard must not show a black screen");
            pause.SetPaused(false);
        }
    }
}
