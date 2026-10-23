using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace DeathDebt.Tests
{
    /// <summary>Runtime proxies for GDD v1.1 U14–U20 (tactical map, base dot, Heading Triangle) and map–world agreement.</summary>
    public class MapTests : InputTestFixture
    {
        Keyboard keyboard;
        TacticalMapPresenter map;
        MapUpgradeState upgrades;
        FirstPersonPlayerMotor player;
        CameraComfortController eye;
        HazardRegistry registry;
        HazardSpawner spawner;
        HazardQASpawner qa;
        RunStateMachine run;
        CardSelectionController cards;
        ComfortSettingsService comfort;

        public override void Setup()
        {
            base.Setup();
            keyboard = InputSystem.AddDevice<Keyboard>();
            InputSystem.AddDevice<Mouse>();
        }

        IEnumerator LoadArena()
        {
            yield return SceneManager.LoadSceneAsync("Exp1B_Arena", LoadSceneMode.Single);
            UnityEngine.Object.FindFirstObjectByType<RunStateMachine>().UseLegacyWaveLoop(); // G2: the arena now runs the normal path; these tests cover the legacy wave loop
            map = Object.FindFirstObjectByType<TacticalMapPresenter>();
            upgrades = Object.FindFirstObjectByType<MapUpgradeState>();
            player = Object.FindFirstObjectByType<FirstPersonPlayerMotor>();
            eye = Object.FindFirstObjectByType<CameraComfortController>();
            registry = Object.FindFirstObjectByType<HazardRegistry>();
            spawner = Object.FindFirstObjectByType<HazardSpawner>();
            qa = Object.FindFirstObjectByType<HazardQASpawner>();
            run = Object.FindFirstObjectByType<RunStateMachine>();
            cards = Object.FindFirstObjectByType<CardSelectionController>();
            comfort = Object.FindFirstObjectByType<ComfortSettingsService>();
            comfort.persist = false;
            comfort.Load();
            qa.enabled = false;
            Object.FindFirstObjectByType<PlayerHealth>().Invulnerable = true;
            for (int i = 0; i < 10; i++) yield return null;
        }

        [TearDown]
        public void RestoreTime() => Time.timeScale = 1f;

        IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }

        [UnityTest]
        public IEnumerator Map_IsShownNorthUp_AtExpectedSize()
        {
            yield return LoadArena();
            Assert.IsTrue(map.IsVisible, "Map shown at attempt start (creator decision E2)");
            Assert.AreEqual(map.baseDiameter * comfort.MinimapScale, map.Diameter, 1e-3f);
            comfort.SetMinimapScale(2f);
            yield return null;
            Assert.AreEqual(map.baseDiameter * 2f, map.Diameter, 1e-3f, "Map scale setting applies");

            // North-up and fixed: turning the player never moves the map's world-to-map mapping.
            var north = map.Project(new Vector3(0f, 0f, 13f));
            player.Teleport(player.transform.position, 137f);
            yield return null;
            Assert.Less(Vector2.Distance(north, map.Project(new Vector3(0f, 0f, 13f))), 1e-3f, "Map must not rotate with yaw");
            Assert.Less(north.y, map.MapCenter.y, "World +Z draws toward the top");
        }

        [UnityTest]
        public IEnumerator U14_BeforeC05_PlayerIsDotOnly()
        {
            yield return LoadArena();
            Assert.IsFalse(map.PlayerIconIsTriangle, "Base icon is a dot");
            player.Teleport(new Vector3(3f, 0f, -5f), 0f);
            yield return null;
            Assert.Less(Vector2.Distance(map.Project(new Vector3(3f, 0f, -5f)), map.PlayerIconPosition), 0.5f, "Dot at player XZ");
            for (int yaw = 0; yaw < 360; yaw += 45)
            {
                player.Teleport(player.transform.position, yaw);
                yield return null;
                Assert.IsFalse(map.PlayerIconIsTriangle, "No facing cue before C05, at any yaw");
            }
        }

        [UnityTest]
        public IEnumerator U15_U16_AfterC05_TrianglePointsAlongYaw_AtCardinals()
        {
            yield return LoadArena();
            upgrades.UnlockHeadingTriangle();
            yield return null;
            Assert.IsTrue(map.PlayerIconIsTriangle, "C05 replaces the dot with the triangle");
            var expected = new Dictionary<float, Vector2>
            {
                { 0f, new Vector2(0f, -1f) },   // +Z → up
                { 90f, new Vector2(1f, 0f) },   // +X → right
                { 180f, new Vector2(0f, 1f) },  // −Z → down
                { 270f, new Vector2(-1f, 0f) }, // −X → left
            };
            foreach (var kv in expected)
            {
                player.Teleport(Vector3.zero, kv.Key);
                yield return null;
                var dir = WorldToMapProjector.HeadingToMapDirection(map.PlayerIconHeading);
                Assert.Less(Vector2.Distance(kv.Value, dir), 1e-3f, $"Yaw {kv.Key}: tip {dir}");
                Assert.IsTrue(map.PlayerIconIsTriangle, "Triangle stays for the rest of the attempt");
            }
        }

        [UnityTest]
        public IEnumerator U17_StrafeWithFixedYaw_TriangleDoesNotRotate()
        {
            yield return LoadArena();
            upgrades.UnlockHeadingTriangle();
            player.Teleport(Vector3.zero, 30f);
            yield return Frames(3);
            float heading = map.PlayerIconHeading;
            var start = map.PlayerIconPosition;
            Press(keyboard.dKey);
            float t = 0f;
            while (t < 0.6f)
            {
                yield return null;
                t += Time.deltaTime;
                Assert.AreEqual(0f, Mathf.DeltaAngle(heading, map.PlayerIconHeading), 1e-3f, "Strafing rotated the triangle");
            }
            Release(keyboard.dKey);
            Assert.Greater(Vector2.Distance(start, map.PlayerIconPosition), 10f, "Icon moved with the strafe");
        }

        [UnityTest]
        public IEnumerator U18_PitchWithoutYaw_TriangleDoesNotRotate()
        {
            yield return LoadArena();
            upgrades.UnlockHeadingTriangle();
            player.Teleport(Vector3.zero, 210f);
            yield return Frames(2);
            float heading = map.PlayerIconHeading;
            foreach (float pitch in new[] { 60f, -120f, 30f })
            {
                eye.AddPitch(pitch);
                yield return Frames(2);
                Assert.AreEqual(0f, Mathf.DeltaAngle(heading, map.PlayerIconHeading), 1e-3f, $"Pitch {eye.Pitch} rotated the triangle");
            }
        }

        [UnityTest]
        public IEnumerator U19_HideShowWithM_KeepsTriangle_AndChangesNothingInTheWorld()
        {
            yield return LoadArena();
            upgrades.UnlockHeadingTriangle();
            spawner.SetSeed(11);
            spawner.RequestSpawn(qa.cone);
            yield return new WaitForSeconds(1.2f);
            Assert.AreEqual(1, registry.ActiveHazards.Count, "Cone launched");
            var cone = registry.ActiveHazards[0];

            Press(keyboard.mKey); yield return null; Release(keyboard.mKey); yield return null;
            Assert.IsFalse(map.IsVisible, "M hides the map");
            Assert.IsTrue(upgrades.HeadingTriangle, "Hiding keeps the upgrade");
            float age = cone.Flight.Age;
            yield return new WaitForSeconds(0.5f);
            Assert.IsTrue(cone.IsActive, "Hazards keep flying while the map is hidden");
            Assert.Greater(cone.Flight.Age, age + 0.3f, "Hazard lifetime advances while hidden");

            Press(keyboard.mKey); yield return null; Release(keyboard.mKey); yield return null;
            Assert.IsTrue(map.IsVisible, "M shows the map again");
            Assert.IsTrue(map.PlayerIconIsTriangle, "The earned triangle reappears");
        }

        [UnityTest]
        public IEnumerator Map_HidesBehindMenus_AndKeepsMChoiceAcrossRetry()
        {
            yield return LoadArena();
            run.waveDurationScale = 0.05f;
            run.BeginTrial();
            yield return new WaitUntil(() => run.State == RunState.Cards);
            yield return null;
            Assert.IsFalse(map.IsVisible, "Map hidden behind the card menu");
            cards.Choose(0);
            yield return null;
            Assert.IsTrue(map.IsVisible, "Map back after the card menu");

            map.MapShown = false;
            run.Retry();
            yield return null;
            Assert.IsFalse(map.MapShown, "M choice is a view preference kept across retry");
            map.MapShown = true;
        }

        [UnityTest]
        public IEnumerator U20_Retry_TurnsTriangleBackIntoDot()
        {
            yield return LoadArena();
            upgrades.UnlockHeadingTriangle();
            yield return null;
            Assert.IsTrue(map.PlayerIconIsTriangle);
            run.Retry();
            yield return null;
            Assert.IsFalse(map.PlayerIconIsTriangle, "Temporary C05 resets on retry");
        }

        [UnityTest]
        public IEnumerator Glyphs_AgreeWithWorld_ForWarningsAndHazards()
        {
            yield return LoadArena();
            spawner.SetSeed(5);
            spawner.RequestSpawn(qa.cube);
            spawner.RequestSpawn(qa.halfMoon);
            spawner.RequestSpawn(qa.cone);
            yield return new WaitForEndOfFrame();
            AssertAgreement("warnings");
            Assert.AreEqual(3, map.Glyphs.Count);
            foreach (var g in map.Glyphs) Assert.IsFalse(g.live, "Pending warnings draw as outlines");
            yield return new WaitForSeconds(1.5f);
            yield return new WaitForEndOfFrame();
            AssertAgreement("hazards");
            int live = 0;
            foreach (var g in map.Glyphs) if (g.live) live++;
            Assert.AreEqual(registry.ActiveHazards.Count, live, "Every live hazard has a filled glyph");
            foreach (var g in map.Glyphs)
                Assert.LessOrEqual(Vector2.Distance(map.MapCenter, g.position), map.MapRadius + 0.5f, "Glyph inside the map ring");
        }

        void AssertAgreement(string what)
        {
            // Presenter and world must agree in the same frame (both sampled after movement).
            var expected = new List<Vector2>();
            foreach (var w in registry.ActiveWarnings) expected.Add(map.Project(w.transform.position));
            foreach (var h in registry.ActiveHazards) expected.Add(map.Project(h.transform.position));
            Assert.AreEqual(expected.Count, map.Glyphs.Count, $"{what}: one glyph per world object");
            for (int i = 0; i < expected.Count; i++)
                Assert.Less(Vector2.Distance(expected[i], map.Glyphs[i].position), 1f, $"{what}: glyph {i} off its world position");
        }
    }
}
