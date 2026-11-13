using System;
using System.Collections;
using System.Collections.Generic;
using DeathDebt.Core.Objectives;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using UnityEditor.SceneManagement;
#endif

namespace DeathDebt.Experimental.Tests
{
    /// <summary>
    /// TNC-ENV-02 Engineering L1 (not the independent QA suite): the three-mission slice in TNC_ENV01_StagingSlice.
    /// Real keyboard input through InputTestFixture (1/2/3/4, E, Backspace, R, W, Shift), the real motor for traversal and
    /// top speed, the real run stack for objectives, hazards, results and retry. Every Unity error during a test fails it.
    /// Bounded: [Timeout] per test, Time.captureDeltaTime = 1/30 s so game time runs fast (QA-003).
    /// </summary>
    [Category(Category)]
    public class Env02MissionTests : InputTestFixture
    {
        public const string Category = "Env02";
        const string ScenePath = EnvStagingSmokeTests.ScenePath;
        const float Dt = 1f / 30f;

        Keyboard kb;
        MissionHub hub;
        RunStateMachine run;
        HazardRegistry registry;
        HazardSpawner spawner;
        PlayerHealth health;
        FirstPersonPlayerMotor motor;
        ObjectiveWorld world;
        ObjectiveBeaconDriver beacons;
        readonly List<string> errors = new List<string>();

        public override void Setup()
        {
            base.Setup();
            kb = InputSystem.AddDevice<Keyboard>();
            InputSystem.AddDevice<Mouse>();
            errors.Clear();
            Application.logMessageReceived += OnLog;
        }

        public override void TearDown()
        {
            Application.logMessageReceived -= OnLog;
            Time.captureDeltaTime = 0f;
            base.TearDown();
        }

        void OnLog(string m, string s, LogType t) { if (t == LogType.Error || t == LogType.Exception || t == LogType.Assert) errors.Add($"{t}: {m}"); }
        void AssertNoErrors(string tag) => Assert.IsEmpty(errors, $"[{tag}] unexpected errors:\n{string.Join("\n", errors)}");

        IEnumerator Load()
        {
#if UNITY_EDITOR
            LogAssert.ignoreFailingMessages = true; // OnLog still fails the test on any error
            Time.captureDeltaTime = Dt;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            hub = UnityEngine.Object.FindFirstObjectByType<MissionHub>();
            Assert.IsNotNull(hub, "ENV02_MissionHub");
            var root = GameObject.Find("TNC_SandboxObjectives");
            run = root.GetComponentInChildren<RunStateMachine>(true);
            registry = root.GetComponentInChildren<HazardRegistry>();
            spawner = root.GetComponentInChildren<HazardSpawner>();
            health = root.GetComponent<PlayerHealth>();
            motor = UnityEngine.Object.FindFirstObjectByType<FirstPersonPlayerMotor>();
            world = root.GetComponentInChildren<ObjectiveWorld>();
            beacons = UnityEngine.Object.FindFirstObjectByType<ObjectiveBeaconDriver>();
            yield return Frames(4);
            Assert.IsTrue(hub.Initialized);
#else
            Assert.Ignore("Editor only");
            yield break;
#endif
        }

        static IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }

        static IEnumerator Until(Func<bool> cond, float realSeconds, string what)
        {
            float end = Time.realtimeSinceStartup + realSeconds;
            while (!cond())
            {
                if (Time.realtimeSinceStartup > end) Assert.Fail("timed out waiting for " + what);
                yield return null;
            }
        }

        IEnumerator Tap(KeyControl key) { Press(key); yield return null; Release(key); yield return Frames(2); }

        float Flat(Vector3 a, Vector3 b) { a.y = b.y = 0; return Vector3.Distance(a, b); }

        Vector3 MarkerPos(string label, float y = float.NaN)
        {
            foreach (var m in run.ActiveLevel.markers)
                if (m.label == label)
                {
                    if (float.IsNaN(y))
                    {
                        y = 0f;
                        if (Physics.Raycast(new Vector3(m.position.x, 30f, m.position.y), Vector3.down, out var h, 60f, 1, QueryTriggerInteraction.Ignore)) y = h.point.y;
                    }
                    return new Vector3(m.position.x, y + 0.05f, m.position.y);
                }
            Assert.Fail("marker " + label);
            return default;
        }

        IEnumerator BeginLive()
        {
            Assert.AreEqual(RunState.Ready, run.State);
            yield return Tap(kb.spaceKey);
            yield return Until(() => run.State == RunState.Wave, 20f, "Live");
        }

        int ActiveCannons() { int n = 0; foreach (var m in spawner.cannons.Mounts) if (m != null && m.gameObject.activeSelf) n++; return n; }

        IEnumerator Walk(Vector3 from, float yaw, float seconds, bool sprint = false)
        {
            motor.Teleport(from, yaw);
            yield return Frames(3);
            if (sprint) Press(kb.leftShiftKey);
            Press(kb.wKey);
            yield return Frames(Mathf.CeilToInt(seconds / Dt));
            Release(kb.wKey);
            if (sprint) Release(kb.leftShiftKey);
            yield return Frames(2);
        }

        // ------------------------------------------------------------------

        [UnityTest, Timeout(60000)]
        public IEnumerator E1_StartsInHub_RunOff_NoCannons_StationsShown()
        {
            yield return Load();
            Assert.IsTrue(hub.InHub);
            Assert.IsFalse(run.enabled, "run is off in the hub (Space can't start a mission)");
            Assert.AreEqual(0, spawner.cannons.Mounts.Count, "no cannons in the hub");
            Assert.Less(Flat(motor.transform.position, hub.hubSpawn.position), 0.6f, "player starts at the hub");
            Assert.AreEqual(100, health.Current);
            Assert.IsTrue(hub.showInHub[0].activeInHierarchy, "station beacons shown in the hub");
            foreach (var m in hub.missions) foreach (var g in m.showWhileActive) Assert.IsFalse(g.activeSelf, "no mission guidance in the hub");
            Assert.AreEqual(world.player, hub.detectionProxy, "objective detection goes through the height-gated proxy");
            yield return Tap(kb.spaceKey);
            Assert.AreEqual(RunState.Ready, run.State, "Space in the hub does not start a run");
            Assert.AreEqual(0, beacons.VisibleCount);
            StringAssert.Contains("MISSION HUB", hub.BannerTitle());
            AssertNoErrors("E1");
        }

        [UnityTest, Timeout(90000)]
        public IEnumerator E2_SelectEachMission_ByKeyAndStation_ResetsAndBuilds()
        {
            yield return Load();
            var keys = new[] { kb.digit1Key, kb.digit2Key, kb.digit3Key };
            for (int i = 0; i < 3; i++)
            {
                yield return Tap(keys[i]);
                var m = hub.missions[i];
                Assert.AreEqual(i, hub.Current, $"key {i + 1}");
                Assert.IsTrue(run.enabled);
                Assert.AreEqual(RunState.Ready, run.State);
                Assert.AreSame(m.path, run.path);
                Assert.Less(Flat(motor.transform.position, m.start.position), 0.6f, $"at mission {i + 1} start");
                int enabledCannons = 0; foreach (var c in m.path.minigames[0].cannons) if (c.enabled) enabledCannons++;
                Assert.AreEqual(enabledCannons, ActiveCannons(), $"mission {i + 1} cannons built from its level");
                for (int j = 0; j < 3; j++) foreach (var g in hub.missions[j].showWhileActive) Assert.AreEqual(i == j, g.activeSelf, $"guidance {j + 1} while {i + 1}");
                Assert.IsFalse(hub.showInHub[0].activeSelf, "stations hidden in a mission");
                StringAssert.Contains(m.missionName.ToUpperInvariant(), hub.BannerTitle());
            }
            // Backspace -> hub, then the station pad + E
            yield return Tap(kb.backspaceKey);
            Assert.IsTrue(hub.InHub);
            Assert.IsFalse(run.enabled);
            Assert.AreEqual(0, spawner.cannons.Mounts.Count);
            var pad = hub.missions[1].stationPad.position;
            motor.Teleport(pad + Vector3.up * 0.05f, 0f);
            yield return Frames(3);
            Assert.AreEqual(1, hub.StationUnderPlayer, "standing on station 2");
            yield return Tap(kb.eKey);
            Assert.AreEqual(1, hub.Current, "E on station 2 enters The Long Run");
            AssertNoErrors("E2");
        }

        [UnityTest, Timeout(90000)]
        public IEnumerator E3_SwitchMidMission_ClearsHazardsWarningsObjective_RestoresHealth()
        {
            yield return Load();
            yield return Tap(kb.digit2Key);
            yield return BeginLive();
            motor.Teleport(new Vector3(24f, 0.05f, 27.5f), 270f); // avenue, exposed to both Half-Moons
            yield return Until(() => registry.CountLive() > 0, 15f, "a Half-Moon warning or shot");
            health.ApplyDamage(30, "test");
            Assert.Less(health.Current, 100);
            Assert.Greater(world.ItemCount, 0);
            yield return Tap(kb.digit3Key);
            Assert.AreEqual(2, hub.Current);
            Assert.AreEqual(0, registry.CountLive(), "stale warnings and projectiles cleared on switch");
            Assert.AreEqual(100, health.Current, "health restored");
            Assert.AreEqual(RunState.Ready, run.State);
            Assert.AreEqual(0, world.ItemCount + world.ZoneCount, "previous objective objects removed");
            Assert.IsNull(world.Spec);
            Assert.AreEqual(3, ActiveCannons(), "only High Stakes cannons exist");
            Assert.Less(Flat(motor.transform.position, hub.missions[2].start.position), 0.6f);
            AssertNoErrors("E3");
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator E4_M1_CashThenPodium_Completes_Beacons_Retry()
        {
            yield return Load();
            health.Invulnerable = true;
            yield return Tap(kb.digit1Key);
            yield return BeginLive();
            Assert.GreaterOrEqual(beacons.VisibleCount, 6 + 1, "6 cash beacons + the upcoming podium beacon");
            foreach (var label in new[] { "Cash S1", "Cash S2", "Cash S3" })
            {
                motor.Teleport(MarkerPos(label), 0f);
                yield return Frames(4);
            }
            yield return Until(() => run.Objective.Progress.Children[0].Status == ObjectiveStatus.Succeeded, 5f, "cash step done");
            yield return Frames(2);
            var podium = MarkerPos("Prize Podium");
            string zoneId = null;
            foreach (var m in run.ActiveLevel.markers) if (m.label == "Prize Podium") zoneId = m.markerId;
            Assert.IsTrue(beacons.TryGetBeacon(zoneId, out var bpos), "podium beacon shown once its step starts");
            Assert.Less(Flat(bpos, podium), 0.1f);
            motor.Teleport(podium, 90f);
            yield return Until(() => run.State == RunState.Victory, 15f, "M1 result");
            Assert.AreEqual(ObjectiveStatus.Succeeded, run.Objective.Status);
            StringAssert.Contains("MISSION COMPLETE", hub.BannerTitle());
            yield return Until(() => run.ResultDismissable, 5f, "result hold");
            yield return Tap(kb.rKey);
            Assert.AreEqual(RunState.Ready, run.State, "R retries");
            Assert.AreEqual(0, hub.Current);
            Assert.Less(Flat(motor.transform.position, hub.missions[0].start.position), 0.6f);
            AssertNoErrors("E4");
        }

        [UnityTest, Timeout(150000)]
        public IEnumerator E5_M2_SprintReachesTopSpeed_HalfMoonHits_Collect6_Completes()
        {
            yield return Load();
            yield return Tap(kb.digit2Key);
            var half = new List<Hazard>();
            Action<Hazard> onLaunch = h => { if (h.definition != null && h.definition.name.Contains("HalfMoon")) half.Add(h); };
            registry.HazardLaunched += onLaunch;
            yield return BeginLive();
            // Top speed on the gate-lane straight: start of the leg, sprint east for 1.2 s.
            Vector3 p0 = new Vector3(21f, 0.05f, 13.3f);
            float peak = 0f;
            motor.Teleport(p0, 90f);
            yield return Frames(3);
            Press(kb.leftShiftKey); Press(kb.wKey);
            var trace = new System.Text.StringBuilder();
            int atTop = 0, bestRun = 0;
            for (int f = 0; f < 36; f++)
            {
                yield return null;
                float v = motor.Motion.planarSpeed;
                peak = Mathf.Max(peak, v);
                atTop = v >= 8.8f ? atTop + 1 : 0;
                bestRun = Mathf.Max(bestRun, atTop);
                trace.Append($"{v:0.0} ");
            }
            Release(kb.wKey); Release(kb.leftShiftKey);
            float run1 = motor.transform.position.x - p0.x;
            TestContext.WriteLine($"M2 gate-lane sprint: peak {peak:0.00} m/s, {run1:0.0} m in 1.2 s, {bestRun} consecutive frames >= 8.8 m/s; speed per frame: {trace}");
            Assert.GreaterOrEqual(peak, 8.8f, "sprint reaches the controller's top running speed (9 m/s) on the Long Run straight");
            Assert.GreaterOrEqual(bestRun, 15, "top speed is held (>= 0.5 s) without the straight blocking it");
            // Stand on the bridge: a Half-Moon must warn, fire and hit a stationary player. (TNC-ENV-03 moved H1 to the
            // bridge head; the old avenue spot (22, 26) is now covered by the avenue crates, by design.)
            motor.Teleport(new Vector3(19.7f, -0.3f, 20f), 0f);
            int hp = health.Current;
            yield return Until(() => health.Current < hp, 20f, "a Half-Moon hit on the avenue");
            Assert.Greater(half.Count, 0, "Half-Moon shots launched");
            health.Invulnerable = true;
            int got = 0;
            foreach (var label in new[] { "Cash B1 Bridge (risky)", "Cash A3 Avenue West", "Cash A2 Avenue Mid", "Cash A1 Avenue East", "Cash E2 East Corner", "Cash E1 East Lane" })
            {
                motor.Teleport(MarkerPos(label), 0f);
                yield return Frames(4);
                got++;
            }
            yield return Until(() => run.State == RunState.Victory, 15f, "M2 result");
            Assert.AreEqual(ObjectiveStatus.Succeeded, run.Objective.Status, $"collected {got}");
            StringAssert.Contains("MISSION COMPLETE", hub.BannerTitle());
            registry.HazardLaunched -= onLaunch;
            yield return Tap(kb.backspaceKey);
            Assert.IsTrue(hub.InHub);
            Assert.AreEqual(0, registry.CountLive());
            AssertNoErrors("E5");
        }

        [UnityTest, Timeout(150000)]
        public IEnumerator E6_M3_Routes_Traversable_HeightGate_ConeAndCube_ZoneCompletes()
        {
            yield return Load();
            yield return Tap(kb.digit3Key);
            // Traversal with the real motor (before the run starts: no hazards yet).
            yield return Walk(new Vector3(13f, 0.05f, 21.8f), 180f, 2.0f);
            TestContext.WriteLine($"gantry: end {motor.transform.position}");
            Assert.Greater(motor.transform.position.y, 4.7f, "the gantry ramp reaches the balcony (y5)");
            Assert.Less(motor.transform.position.z, 16.6f);
            yield return Walk(new Vector3(6.4f, 2.05f, 9f), 90f, 1.6f);
            TestContext.WriteLine($"west ramp: end {motor.transform.position}");
            Assert.Greater(motor.transform.position.y, 4.7f, "the west ramp (safe route) reaches the deck");
            yield return Walk(new Vector3(19.7f, 0.05f, 12f), 270f, 1.2f);
            TestContext.WriteLine($"east ramp: end {motor.transform.position}");
            Assert.Greater(motor.transform.position.y, 1.8f, "ramp 18 reaches the y2 interior (safe route)");
            yield return Walk(new Vector3(14.2f, 2.05f, 11.6f), 214f, 0.9f);
            TestContext.WriteLine($"interior: end {motor.transform.position}");
            Assert.Less(motor.transform.position.x, 12.4f, "the interior is walkable toward the west door");
            Assert.AreEqual(2f, motor.transform.position.y, 0.15f);
            yield return Walk(new Vector3(11.0f, 2.05f, 7.0f), 270f, 0.7f);
            TestContext.WriteLine($"west door: end {motor.transform.position}");
            Assert.Less(motor.transform.position.x, 9.6f, "the west door leads out onto the plinth (safe route)");
            Assert.AreEqual(2f, motor.transform.position.y, 0.15f);
            yield return Walk(hub.missions[2].start.position + Vector3.up * 0.05f, 141f, 0.5f); // start -> gantry foot (2.3 m, SE)
            TestContext.WriteLine($"start->gantry: end {motor.transform.position}");
            Assert.Greater(motor.transform.position.x, 12.0f, "the gantry foot is reachable straight from the M3 start");

            health.Invulnerable = true;
            yield return Tap(kb.digit3Key); // fresh start after the traversal probes
            var kinds = new HashSet<string>();
            Action<Hazard> onLaunch = h => { if (h.definition != null) kinds.Add(h.definition.name); };
            registry.HazardLaunched += onLaunch;
            yield return BeginLive();
            // Under the deck (interior, y2): XZ matches the zone but the height gate keeps it from counting.
            motor.Teleport(new Vector3(12.5f, 2.05f, 10f), 0f);
            yield return Frames(30);
            Assert.IsFalse(world.InAnyZone, "standing under the rooftop zone does not count");
            Assert.AreEqual(0.0, run.Objective.Progress.ZoneSeconds, 1e-6);
            yield return Until(() => kinds.Contains("CannonCubeHazard") && kinds.Contains("CannonConeHazard"), 30f, "the deck Cube and the wall Cone to fire");
            Assert.IsFalse(world.InAnyZone, "still not counting under the deck");
            motor.Teleport(new Vector3(12.5f, 5.05f, 10f), 0f);
            yield return Frames(3);
            Assert.IsTrue(world.InAnyZone, "on the deck the zone counts");
            yield return Until(() => run.State == RunState.Victory, 30f, "M3 result");
            Assert.AreEqual(ObjectiveStatus.Succeeded, run.Objective.Status);
            registry.HazardLaunched -= onLaunch;
            TestContext.WriteLine("M3 launched families: " + string.Join(", ", kinds));
            Assert.IsTrue(kinds.Contains("CannonConeHazard"), "the elevated Cone fired");
            Assert.IsTrue(kinds.Contains("CannonCubeHazard"), "the deck Cube fired");
            AssertNoErrors("E6");
        }

        [UnityTest, Timeout(150000)]
        public IEnumerator E7_Failure_TimeOut_And_Defeat_ThenRetry()
        {
            yield return Load();
            health.Invulnerable = true;
            yield return Tap(kb.digit2Key);
            yield return BeginLive();
            motor.Teleport(hub.missions[1].start.position + Vector3.up * 0.05f, 90f); // idle: no cash
            yield return Until(() => run.State == RunState.Victory, 60f, "M2 time-out result");
            Assert.AreEqual(ObjectiveStatus.Failed, run.Objective.Status);
            StringAssert.Contains("MISSION FAILED", hub.BannerTitle());
            yield return Until(() => run.ResultDismissable, 5f, "result hold");
            yield return Tap(kb.rKey);
            Assert.AreEqual(RunState.Ready, run.State);
            Assert.AreEqual(100, health.Current);
            Assert.AreEqual(1, hub.Current);
            Assert.Less(Flat(motor.transform.position, hub.missions[1].start.position), 0.6f);
            // Defeat in Cannon Alley.
            health.Invulnerable = false;
            yield return Tap(kb.digit1Key);
            yield return BeginLive();
            health.ApplyDamage(1000, "test");
            yield return Until(() => run.State == RunState.Defeat, 5f, "defeat");
            StringAssert.Contains("ELIMINATED", hub.BannerTitle());
            yield return Until(() => run.ResultDismissable, 5f, "result hold");
            yield return Tap(kb.rKey);
            Assert.AreEqual(RunState.Ready, run.State);
            Assert.AreEqual(100, health.Current);
            Assert.AreEqual(0, hub.Current);
            AssertNoErrors("E7");
        }

        [UnityTest, Timeout(90000)]
        public IEnumerator E8_M2_FallIntoPool_ResetsMission()
        {
            yield return Load();
            yield return Tap(kb.digit2Key);
            yield return BeginLive();
            motor.Teleport(new Vector3(33f, -4.55f, 20f), 0f); // deep pool floor
            yield return Frames(4);
            Assert.AreEqual(1, hub.FallResets);
            Assert.AreEqual(RunState.Ready, run.State);
            Assert.Less(Flat(motor.transform.position, hub.missions[1].start.position), 0.6f);
            AssertNoErrors("E8");
        }

        [UnityTest, Timeout(150000)]
        public IEnumerator E9_AllThreeInOrder_TeleportsToEachLeg()
        {
            yield return Load();
            health.Invulnerable = true;
            yield return Tap(kb.digit4Key);
            Assert.IsTrue(hub.AllMissionsActive);
            Assert.AreEqual(3, run.MinigameCount);
            yield return BeginLive();
            Assert.Less(Flat(motor.transform.position, hub.missions[0].start.position), 0.6f, "leg 1 at Cannon Alley");
            foreach (var label in new[] { "Cash S1", "Cash S2", "Cash S3" }) { motor.Teleport(MarkerPos(label), 0f); yield return Frames(4); }
            yield return Frames(4);
            motor.Teleport(MarkerPos("Prize Podium"), 0f);
            yield return Until(() => run.State == RunState.Intermission, 20f, "intermission after leg 1");
            yield return Until(() => run.ModalInputArmed, 5f, "intermission armed");
            Assert.IsNotNull(run.SaveCash(), "SAVE");
            Assert.IsTrue(run.ContinueRun(), "continue to leg 2");
            yield return Frames(3);
            Assert.AreEqual(RunState.Intro, run.State);
            Assert.AreEqual(1, hub.ActiveMissionIndex);
            Assert.Less(Flat(motor.transform.position, hub.missions[1].start.position), 0.6f, "leg 2 starts at The Long Run");
            StringAssert.Contains("THE LONG RUN", hub.BannerTitle());
            yield return Tap(kb.backspaceKey);
            Assert.IsTrue(hub.InHub);
            AssertNoErrors("E9");
        }
    }
}
