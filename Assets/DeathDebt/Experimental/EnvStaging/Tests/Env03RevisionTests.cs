using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DeathDebt.Core.MinigameContracts;
using DeathDebt.Core.Objectives;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
#endif

namespace DeathDebt.Experimental.Tests
{
    /// <summary>
    /// TNC-ENV-03 Engineering L1 (not the independent QA suite): the HCD playtest revisions of the three-mission slice.
    /// Real keyboard input (InputTestFixture), the real motor walking each designed route (re-facing in place at each
    /// waypoint: a skilled player's instant turns), real cannons with damage on, the real run / shop / Contract stack.
    /// Every Unity error fails the test. Bounded per QA-003: [Timeout] per test, Time.captureDeltaTime = 1/30 s.
    /// Measurements (route time, hits taken) are printed for the evidence ledger.
    /// </summary>
    [Category(Category)]
    public class Env03RevisionTests : InputTestFixture
    {
        public const string Category = "Env03";
        const float Dt = 1f / 30f;

        Keyboard kb;
        MissionHub hub;
        RunStateMachine run;
        HazardRegistry registry;
        PlayerHealth health;
        FirstPersonPlayerMotor motor;
        ObjectiveWorld world;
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
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(EnvStagingSmokeTests.ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            hub = UnityEngine.Object.FindFirstObjectByType<MissionHub>();
            var root = GameObject.Find("TNC_SandboxObjectives");
            run = root.GetComponentInChildren<RunStateMachine>(true);
            registry = root.GetComponentInChildren<HazardRegistry>();
            health = root.GetComponent<PlayerHealth>();
            motor = UnityEngine.Object.FindFirstObjectByType<FirstPersonPlayerMotor>();
            world = root.GetComponentInChildren<ObjectiveWorld>();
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
        static float Flat(Vector3 a, Vector3 b) { a.y = b.y = 0; return Vector3.Distance(a, b); }
        static float YawTo(Vector3 from, Vector3 to) => Mathf.Atan2(to.x - from.x, to.z - from.z) * Mathf.Rad2Deg;

        Vector3 MarkerPos(string label)
        {
            foreach (var m in run.ActiveLevel.markers)
                if (m.label == label)
                {
                    float y = 0f;
                    if (Physics.Raycast(new Vector3(m.position.x, 30f, m.position.y), Vector3.down, out var h, 60f, 1, QueryTriggerInteraction.Ignore)) y = h.point.y;
                    return new Vector3(m.position.x, y + 0.05f, m.position.y);
                }
            Assert.Fail("marker " + label);
            return default;
        }

        bool Ended() => run.State == RunState.Victory || run.State == RunState.Defeat;

        IEnumerator BeginLive()
        {
            Assert.AreEqual(RunState.Ready, run.State);
            yield return Tap(kb.spaceKey);
            yield return Until(() => run.State == RunState.Wave, 30f, "Live");
        }

        // Route walker -----------------------------------------------------------------------------------------
        public float RouteSeconds; public string RouteLog;
        int hits; int damage;
        void OnDamaged(int amount, string cause) { hits++; damage += amount; }

        /// <summary>Walks XZ waypoints with the real motor (W, optional Shift). The player re-faces in place on reaching
        /// each waypoint (horizontal momentum is kept). Stops at <paramref name="stop"/> or when stuck.</summary>
        IEnumerator Route(Vector2[] pts, bool sprint, float maxGameSeconds, Func<bool> stop = null)
        {
            var log = new System.Text.StringBuilder();
            int i = 1;
            motor.Teleport(motor.transform.position, YawTo(motor.transform.position, new Vector3(pts[1].x, 0, pts[1].y)));
            if (sprint) Press(kb.leftShiftKey);
            Press(kb.wKey);
            float t = 0f, stuckT = 0f, slowT = 0f;
            int jumps = 0; bool pendingFace = false; bool spaceDown = false;
            var cc = motor.GetComponent<CharacterController>();
            Vector3 last = motor.transform.position;
            while (i < pts.Length && t < maxGameSeconds && (stop == null || !stop()))
            {
                yield return null;
                t += Time.deltaTime;
                if (spaceDown) { Release(kb.spaceKey); spaceDown = false; }
                var p = motor.transform.position;
                var target = new Vector3(pts[i].x, p.y, pts[i].y);
                float d = Flat(p, target);
                // Arrived, or the waypoint is now behind the player (overshoot at speed).
                bool behind = Vector3.Dot(motor.transform.forward, target - p) < 0f && d < 1.5f;
                if (d < 0.6f || behind)
                {
                    log.Append($"wp{i}({pts[i].x},{pts[i].y})@{t:0.00}s y{p.y:0.0}; ");
                    i++;
                    pendingFace = i < pts.Length;
                    stuckT = 0f; jumps = 0;
                }
                // Re-face only on the ground (a teleport clears vertical motion and would cut a jump short).
                if (pendingFace && cc.isGrounded) { motor.Teleport(p, YawTo(p, new Vector3(pts[i].x, 0, pts[i].y))); pendingFace = false; }
                float moved = Flat(p, last);
                // Blocked by a low ledge: jump, like a player would (at most 3 tries per waypoint).
                slowT = moved < 0.05f && cc.isGrounded ? slowT + Time.deltaTime : 0f;
                if (slowT > 0.15f && jumps < 3) { Press(kb.spaceKey); spaceDown = true; jumps++; slowT = 0f; log.Append($"jump@{t:0.00}s; "); }
                stuckT = moved < 0.02f ? stuckT + Time.deltaTime : 0f;
                last = p;
                if (stuckT > 1.2f) { log.Append($"STUCK at {p} heading to wp{i}; "); break; }
            }
            if (spaceDown) Release(kb.spaceKey);
            Release(kb.wKey);
            if (sprint) Release(kb.leftShiftKey);
            yield return Frames(2);
            RouteSeconds = t;
            RouteLog = log.ToString();
            bool stopped = stop != null && stop();
            TestContext.WriteLine($"METRIC route: {t:0.00} s, reached {i - 1}/{pts.Length - 1} waypoints{(stopped ? " (stopped: run left Live)" : "")}. {RouteLog}");
            if (!stopped) Assert.AreEqual(pts.Length, i, "route walked to its last waypoint: " + RouteLog);
            else Assert.IsFalse(RouteLog.Contains("STUCK"), "route not stuck: " + RouteLog);
        }

        // ------------------------------------------------------------------------------------------------------

        [UnityTest, Timeout(90000)]
        public IEnumerator R1_Hub_FirstPerson_Legend_PlayAll_DigitsLockedInMainRun()
        {
            yield return Load();
            var tp = UnityEngine.Object.FindFirstObjectByType<ThirdPersonCameraRig>();
            Assert.IsFalse(tp.IsThirdPerson, "normal play starts in first person (HCD-approved view)");
            var rig = UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None).FirstOrDefault(m => m.GetType().Name == "PlayerCharacterRig");
            if (rig != null) Assert.AreEqual("Off", rig.GetType().GetProperty("View").GetValue(rig).ToString(), "no side/rear inspection view in normal play");
            Assert.IsTrue(hub.LegendVisible, "developer key legend shown on entry");
            var root = hub.hud.rootVisualElement;
            Assert.AreEqual(DisplayStyle.Flex, root.Q("env-key-legend").resolvedStyle.display);
            StringAssert.Contains("MAIN RUN", root.Q<Label>("env-strip-hint").text);
            yield return Tap(kb.lKey);
            Assert.IsFalse(hub.LegendVisible, "L hides the legend");
            yield return Tap(kb.lKey);
            Assert.IsTrue(hub.LegendVisible, "L shows it again");
            // The PLAY ALL pad is the nearest pad to the hub spawn.
            float dAll = Flat(hub.allMissionsPad.position, hub.hubSpawn.position);
            foreach (var m in hub.missions) Assert.Less(dAll, Flat(m.stationPad.position, hub.hubSpawn.position), "PLAY ALL is the first pad in front of the spawn");
            motor.Teleport(hub.allMissionsPad.position + Vector3.up * 0.05f, 0f);
            yield return Frames(3);
            StringAssert.Contains("MAIN RUN", root.Q<Label>("env-center-title").text);
            yield return Tap(kb.eKey);
            Assert.IsTrue(hub.AllMissionsActive, "E on the PLAY ALL pad starts the main run");
            StringAssert.Contains("MAIN RUN", root.Q<Label>("ready-prompt").text);
            yield return BeginLive();
            yield return Tap(kb.digit2Key);
            Assert.IsTrue(hub.AllMissionsActive, "a digit key does not abandon a live main run");
            Assert.AreEqual(RunState.Wave, run.State);
            Assert.AreEqual(1, hub.IgnoredMidRunSwitches);
            StringAssert.Contains("MISSION 1 / 3 · CANNON ALLEY", root.Q<Label>("objective-title").text, "HUD header names the mission, not MINIGAME 1/1");
            Assert.AreEqual(DisplayStyle.None, root.Q("env-mission-strip").resolvedStyle.display, "strip hidden in live play (no overlap with the clock)");
            var map = UnityEngine.Object.FindFirstObjectByType<TacticalMapPresenter>();
            Assert.IsTrue(map.IsVisible, "minimap visible in live play");
            yield return Tap(kb.backspaceKey);
            Assert.IsTrue(hub.InHub);
            AssertNoErrors("R1");
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator R2_M1_SafeRoute_RealWalk_Completes()
        {
            yield return Load();
            yield return Tap(kb.digit1Key);
            health.Damaged += OnDamaged;
            yield return BeginLive();
            // Green route: SW corridor (S1), the covered south lane (S2), vault side (S3), vault entry, podium.
            var pts = new[] { new Vector2(-6f, -4.2f), new Vector2(-6.75f, -5.0f), new Vector2(-6.75f, -8.0f), new Vector2(-7.4f, -9.6f),
                              new Vector2(-7.4f, -11.0f), new Vector2(-7.3f, -13.5f), new Vector2(-7.4f, -11.0f), new Vector2(-7.0f, -9.2f),
                              new Vector2(-5.5f, -7.2f), new Vector2(3f, -7.2f), new Vector2(10.3f, -7.2f), new Vector2(11.5f, -6.5f),
                              new Vector2(11.3f, -4.8f), new Vector2(8.3f, -3.0f) };
            int hitsBeforeVault = 0;
            yield return Route(pts, false, 19f, () => { if (motor.transform.position.x < 10f && motor.transform.position.z < -6f) hitsBeforeVault = hits; return false; });
            float walk = RouteSeconds;
            yield return Until(Ended, 20f, "M1 result");
            health.Damaged -= OnDamaged;
            TestContext.WriteLine($"METRIC M1 safe route: walk {walk:0.00} s (not sprinting), hits {hits} ({damage} HP), hits before the vault side {hitsBeforeVault}; result {run.State} / {run.Objective.Status}");
            Assert.AreEqual(RunState.Victory, run.State);
            Assert.AreEqual(ObjectiveStatus.Succeeded, run.Objective.Status, "the safe route alone completes the mission by walking");
            Assert.AreEqual(0, hitsBeforeVault, "the long green lane itself is covered");
            StringAssert.Contains("MISSION COMPLETE", hub.hud.rootVisualElement.Q<Label>("result-title").text);
            AssertNoErrors("R2");
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator R3_M1_DangerLane_RealWalk_Exposed_StagingSpot_Podium()
        {
            yield return Load();
            yield return Tap(kb.digit1Key);
            health.Damaged += OnDamaged;
            var launched = new List<string>();
            Action<Hazard> onLaunch = h => launched.Add(h.definition != null ? h.definition.name : "?");
            registry.HazardLaunched += onLaunch;
            yield return BeginLive();
            var pts = new[] { new Vector2(-6f, -4.2f), new Vector2(-3f, -3.2f), new Vector2(0.5f, -3.4f), new Vector2(4f, -3.2f), new Vector2(6.2f, -3.8f) };
            yield return Route(pts, false, 10f);
            float lane = RouteSeconds; int laneHits = hits;
            // Staging spot beside the vault door: out of both cannons' sight. Wait there 2.5 s.
            int before = hits;
            yield return Frames(Mathf.CeilToInt(2.5f / Dt));
            int stagingHits = hits - before;
            Assert.AreEqual(RunState.Wave, run.State);
            Assert.AreEqual(ObjectiveStatus.Succeeded, run.Objective.Progress.Children[0].Status, "3 lane cash collected by walking");
            // Through the 0.8 m door onto the podium (real walk).
            motor.Teleport(new Vector3(6.2f, 0.05f, -3.0f), 90f);
            Press(kb.wKey);
            yield return Until(() => motor.transform.position.x > 8.0f || run.State != RunState.Wave, 5f, "walk through the vault door");
            Release(kb.wKey);
            Assert.Greater(motor.transform.position.x, 8.0f, "the vault door is passable on foot");
            yield return Until(Ended, 20f, "M1 result");
            registry.HazardLaunched -= onLaunch;
            health.Damaged -= OnDamaged;
            TestContext.WriteLine($"METRIC M1 danger lane: walk {lane:0.00} s, lane hits {laneHits}, staging hits {stagingHits}, total hits {hits} ({damage} HP); shots {string.Join(",", launched.GroupBy(x => x).Select(g => g.Key + "x" + g.Count()))}; result {run.State}/{run.Objective?.Status}");
            Assert.Greater(launched.Count(n => n.Contains("Cube")), 0, "C1 fires at the lane");
            Assert.Greater(launched.Count(n => n.Contains("HalfMoon")), 0, "C2 fires (vault / podium watch)");
            Assert.AreEqual(0, stagingHits, "the staging spot beside the door is cover");
            Assert.AreEqual(RunState.Victory, run.State);
            Assert.AreEqual(ObjectiveStatus.Succeeded, run.Objective.Status);
            AssertNoErrors("R3");
        }

        [UnityTest, Timeout(150000)]
        public IEnumerator R4_M2_LoopAndBridge_RealSprint_TimesAndExposure()
        {
            yield return Load();
            var loop = new[] { new Vector2(21f, 12.5f), new Vector2(27f, 13.5f), new Vector2(35f, 13.2f), new Vector2(38.5f, 13.3f), new Vector2(38.8f, 18.5f),
                               new Vector2(38.8f, 24f), new Vector2(39.0f, 26.4f), new Vector2(30.5f, 26.3f), new Vector2(28.0f, 27.1f), new Vector2(24.5f, 26f) };
            var bridge = new[] { new Vector2(21f, 12.5f), new Vector2(19.7f, 15.0f), new Vector2(19.7f, 17.5f), new Vector2(19.7f, 20f), new Vector2(19.7f, 22.5f),
                                 new Vector2(19.5f, 25.6f), new Vector2(16.5f, 26.2f), new Vector2(19.0f, 25.9f), new Vector2(24.5f, 26f), new Vector2(28.0f, 27.1f), new Vector2(30.5f, 26.3f) };
            int bridgeShots = 0, smothered = 0, bodyBlocks = 0;
            Action<Hazard> onL = h => { if (motor.transform.position.z > 15.4f && motor.transform.position.z < 24.6f && Mathf.Abs(motor.transform.position.x - 19.7f) < 1.6f) bridgeShots++; };
            var muzzles = new[] { new Vector2(19.7f, 28.0f), new Vector2(10.5f, 28f) }; // H1, H2 (level data)
            var blockedLog = new List<string>();
            Action<Hazard> onB = h => { var b = new Vector2(h.BlockPoint.x, h.BlockPoint.z); blockedLog.Add($"{h.definition?.name} by {h.BlockedBy?.name} at {h.BlockPoint}"); if (h.BlockedBy != null && h.BlockedBy.name == "Solid") bodyBlocks++; else if (muzzles.Any(m => Vector2.Distance(m, b) < 0.8f)) smothered++; };
            registry.HazardLaunched += onL; registry.HazardBlocked += onB;
            float[] times = new float[2]; int[] hitsBy = new int[2]; RunState[] results = new RunState[2]; ObjectiveStatus[] st = new ObjectiveStatus[2];
            for (int r = 0; r < 2; r++)
            {
                if (r > 0) yield return Until(() => run.ResultDismissable, 10f, "result committed before switching");
                yield return Tap(kb.digit2Key);
                Assert.AreEqual(1, hub.Current);
                Assert.Less(Flat(motor.transform.position, hub.missions[1].start.position), 0.6f, $"run {r}: at the M2 start");
                hits = 0; damage = 0;
                health.Damaged += OnDamaged;
                yield return BeginLive();
                var sp = hub.missions[1].start;
                TestContext.WriteLine($"METRIC M2 run {r}: at Live start the player is at {motor.transform.position} ({Flat(motor.transform.position, sp.position):0.00} m from the start), yaw {motor.Yaw:0}");
                motor.Teleport(sp.position + Vector3.up * 0.05f, sp.eulerAngles.y);
                yield return Frames(1);
                float t0 = Time.time;
                yield return Route(r == 0 ? loop : bridge, true, 16f, () => run.State != RunState.Wave);
                yield return Until(Ended, 20f, "M2 result");
                health.Damaged -= OnDamaged;
                times[r] = Time.time - t0; hitsBy[r] = hits; results[r] = run.State; st[r] = run.Objective != null ? run.Objective.Status : ObjectiveStatus.Failed;
                TestContext.WriteLine($"METRIC M2 {(r == 0 ? "green loop" : "red bridge")}: completed in {times[r]:0.00} s game time (sprint), hits {hits} ({damage} HP), result {results[r]}/{st[r]}, limit {run.ActiveLevel.objective.timeLimitSeconds} s");
            }
            registry.HazardLaunched -= onL; registry.HazardBlocked -= onB;
            TestContext.WriteLine($"METRIC M2 Half-Moon shots fired while the runner was on the bridge: {bridgeShots}; shots smothered at a muzzle: {smothered}; shots ending on a cannon body ('Solid', player passing next to H1): {bodyBlocks}; blocked: {string.Join(" | ", blockedLog)}");
            Assert.AreEqual(ObjectiveStatus.Succeeded, st[0], "the green loop completes in time at a full sprint");
            Assert.AreEqual(ObjectiveStatus.Succeeded, st[1], "the bridge route completes (scripted walker does not dodge)");
            Assert.Less(times[1], times[0] * 0.85f, "the bridge shortcut is clearly faster than the loop");
            // Exposure is by line of fire, not by hits on a bot that never stops: H1 must fire down the bridge while the
            // runner is on it, and its shots must leave the muzzle (not be smothered by the cannon's own surroundings).
            Assert.Greater(bridgeShots, 0, "H1 fired while the runner was on the bridge");
            Assert.AreEqual(0, smothered, "no Half-Moon shot was smothered at its own cannon (ended within 0.8 m of it)");
            AssertNoErrors("R4");
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator R5_M3_DeckCubeReachesZone_CrateLee_HoldCompletes()
        {
            yield return Load();
            yield return Tap(kb.digit3Key);
            var cubeOutcomes = new List<string>();
            Action<Hazard> onBlocked = h => { if (h.definition != null && h.definition.name.Contains("Cube")) cubeOutcomes.Add("blocked:" + h.BlockedBy.name); };
            Action<int, string> onDmg = (a, c) => cubeOutcomes.Add("hit:" + c);
            registry.HazardBlocked += onBlocked;
            health.Damaged += onDmg;
            health.Damaged += OnDamaged;
            yield return BeginLive();
            // Open deck just outside the zone (2.6 m north of its centre): the deck Cube (K3) has a clear line now
            // (the crate hid the whole zone from it before ENV-03). No zone time accrues here.
            motor.Teleport(new Vector3(12.5f, 5.05f, 12.6f), 180f);
            yield return Frames(2);
            Assert.IsFalse(world.InAnyZone, "probe spot is outside the zone");
            yield return Until(() => cubeOutcomes.Any(o => o.StartsWith("hit") && o.ToLowerInvariant().Contains("cube")), 30f, "a deck Cube hit on the open deck");
            TestContext.WriteLine("METRIC M3 open-deck events: " + string.Join(" | ", cubeOutcomes));
            // Lee behind the crate at the zone's east edge (inside the zone): Cube shots end on the crate. 5 s < the 6 s hold.
            cubeOutcomes.Clear();
            int cubeLaunches = 0;
            Action<Hazard> onL = h => { if (h.definition != null && h.definition.name.Contains("Cube")) cubeLaunches++; };
            registry.HazardLaunched += onL;
            motor.Teleport(new Vector3(13.9f, 5.05f, 10.3f), 180f);
            yield return Frames(2);
            Assert.IsTrue(world.InAnyZone, "the lee is inside the zone");
            float leeEnd = Time.time + 5f;
            while (Time.time < leeEnd && run.State == RunState.Wave) yield return null;
            registry.HazardLaunched -= onL;
            int cubeHitsLee = cubeOutcomes.Count(o => o.StartsWith("hit") && o.ToLowerInvariant().Contains("cube"));
            TestContext.WriteLine($"METRIC M3 lee (5 s): Cube launches {cubeLaunches}, events: " + string.Join(" | ", cubeOutcomes) + $"; zone seconds {run.Objective.Progress.ZoneSeconds:0.0}");
            Assert.Greater(cubeLaunches, 0, "the Cube kept firing at the player in the lee");
            Assert.AreEqual(0, cubeHitsLee, "the crate lee blocks the deck Cube");
            Assert.IsTrue(cubeOutcomes.Any(o => o.StartsWith("blocked")), "Cube shots end on the crate");
            yield return Until(Ended, 40f, "M3 result");
            registry.HazardBlocked -= onBlocked; health.Damaged -= onDmg; health.Damaged -= OnDamaged;
            TestContext.WriteLine($"METRIC M3 hold: result {run.State}/{run.Objective?.Status}, total hits {hits} ({damage} HP)");
            Assert.AreNotEqual(RunState.Wave, run.State);
            AssertNoErrors("R5");
        }

        [UnityTest, Timeout(240000)]
        public IEnumerator R6_MainRun_Journey_Contract_Deposit_Heal_Buy_SliceComplete()
        {
            yield return Load();
            var root = hub.hud.rootVisualElement;
            var host = run.contractHost;
            Assert.IsNotNull(host, "Contract host wired");
            yield return Tap(kb.digit4Key);
            Assert.IsTrue(hub.AllMissionsActive);
            yield return Tap(kb.spaceKey);
            yield return Until(() => run.State == RunState.Intro, 10f, "M1 intro");
            yield return Frames(3);
            TestContext.WriteLine($"METRIC M1 intro: phase {host.Phase}, contract {host.Current?.Definition?.Id}, intro {run.IntroRemaining:0.0} s; terms '{root.Q<Label>("intro-terms")?.text}'");
            Assert.AreEqual(ContractPhase.Offered, host.Phase, "a Contract is offered in mission 1's intro");
            Assert.GreaterOrEqual(run.IntroRemaining, 8f, "intro card readable: 6 s + 4 s Contract time");
            StringAssert.Contains("MISSION 1 / 3 · CANNON ALLEY", root.Q<Label>("intro-title").text);
            yield return Tap(kb.fKey);
            Assert.AreEqual(ContractPhase.Confirmed, host.Phase, "F accepts the Contract");
            yield return Until(() => run.State == RunState.Wave, 20f, "M1 live");
            health.Invulnerable = true; // clean take
            foreach (var l in new[] { "Cash S1", "Cash S2", "Cash S3" }) { motor.Teleport(MarkerPos(l), 0f); yield return Frames(4); }
            motor.Teleport(MarkerPos("Prize Podium"), 90f);
            yield return Until(() => run.State == RunState.Intermission, 30f, "intermission 1");
            TestContext.WriteLine($"METRIC M1 contract outcome {host.LastResult?.Outcome}; payouts {run.Session.Stats.PayoutsGross}");
            Assert.AreEqual(ContractOutcome.Earned, host.LastResult.Outcome, "Clean Take earned (no Health lost)");
            Assert.Greater(run.Session.Stats.PayoutsGross, run.CurrentMinigame.economy.payout, "Contract doubled the payout");
            StringAssert.Contains("NEXT: MISSION 2 / 3", root.Q<Label>("intermission-title").text);
            yield return Until(() => run.ModalInputArmed, 5f, "armed");
            // Shop: a debt deposit (REPAY) and a Heal in the same intermission = two valid transactions.
            health.Invulnerable = false;
            health.ApplyDamage(40, "test setup: missing Health for the Heal");
            long debt0 = run.Session.Debt; int hp0 = health.Current;
            var repay = run.Repay(IntermissionAction.RepayHalf);
            var heal = run.BuyHeal();
            TestContext.WriteLine($"METRIC intermission 1: repay {repay?.Status} (debt {debt0} -> {run.Session.Debt}), heal {heal?.Status} (HP {hp0} -> {health.Current}), feedback '{root.Q<Label>("intermission-feedback")?.text}'");
            Assert.IsTrue(repay != null && repay.IsApplied, "debt deposit applied");
            Assert.Less(run.Session.Debt, debt0);
            Assert.IsTrue(heal != null && heal.IsApplied, "a second transaction (Heal) applied in the same intermission");
            Assert.Greater(health.Current, hp0);
            Assert.IsTrue(run.ContinueRun(), "Enter: next mission");
            yield return Frames(3);
            Assert.AreEqual(1, hub.ActiveMissionIndex);
            Assert.Less(Flat(motor.transform.position, hub.missions[1].start.position), 0.6f, "leg 2 at The Long Run start");
            if (host.Phase == ContractPhase.Offered) yield return Tap(kb.gKey); // decline: keep the leg short
            yield return Until(() => run.State == RunState.Wave, 20f, "M2 live");
            health.Invulnerable = true;
            foreach (var l in new[] { "Cash B1 Bridge (risky)", "Cash B2 Bridge (risky)", "Cash B3 Bridge (risky)", "Cash A3 Avenue West", "Cash A2 Avenue Mid", "Cash A1 Avenue East" })
            { motor.Teleport(MarkerPos(l), 0f); yield return Frames(4); }
            yield return Until(() => run.State == RunState.Intermission, 30f, "intermission 2");
            yield return Until(() => run.ModalInputArmed, 5f, "armed");
            health.Invulnerable = false;
            health.ApplyDamage(30, "test setup");
            var buy = run.BuyOffer(0) ?? run.BuyOffer(1);
            if (buy == null || !buy.IsApplied) buy = run.SaveCash();
            var heal2 = run.BuyHeal();
            TestContext.WriteLine($"METRIC intermission 2: primary {buy?.Status}/{buy?.Reason}, heal {heal2?.Status}");
            Assert.IsTrue(buy != null && buy.IsApplied, "primary choice applied");
            Assert.IsTrue(heal2 != null && heal2.IsApplied, "Heal applied in the same intermission");
            Assert.IsTrue(run.ContinueRun());
            yield return Frames(3);
            Assert.AreEqual(2, hub.ActiveMissionIndex);
            if (host.Phase == ContractPhase.Offered) yield return Tap(kb.gKey);
            yield return Until(() => run.State == RunState.Wave, 20f, "M3 live");
            health.Invulnerable = true;
            motor.Teleport(new Vector3(12.0f, 5.05f, 10.0f), 0f);
            yield return Until(() => run.State == RunState.Victory || run.State == RunState.Defeat, 30f, "slice end");
            yield return Frames(3);
            string title = root.Q<Label>("result-title").text;
            TestContext.WriteLine($"METRIC slice end: state {run.State}, title '{title}', strip '{hub.BannerTitle()}'");
            Assert.AreEqual(RunState.Victory, run.State);
            StringAssert.Contains("SLICE COMPLETE", title);
            StringAssert.Contains("3 / 3 MISSIONS PASSED", title);
            StringAssert.DoesNotContain("PATH COMPLETE", title);
            yield return Until(() => run.ResultDismissable, 5f, "result hold");
            yield return Tap(kb.rKey);
            Assert.AreEqual(RunState.Ready, run.State, "R replays the main run");
            Assert.IsTrue(hub.AllMissionsActive);
            Assert.Less(Flat(motor.transform.position, hub.missions[0].start.position), 0.6f);
            AssertNoErrors("R6");
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator R7_SingleMission_Failure_Copy_And_MainRunFall()
        {
            yield return Load();
            var root = hub.hud.rootVisualElement;
            health.Invulnerable = true;
            yield return Tap(kb.digit2Key);
            StringAssert.Contains("SINGLE-MISSION DEBUG", root.Q<Label>("ready-prompt").text + hub.BannerTitle());
            yield return BeginLive();
            StringAssert.Contains("MISSION 2 · THE LONG RUN", root.Q<Label>("objective-title").text);
            StringAssert.DoesNotContain("MINIGAME", root.Q<Label>("objective-title").text);
            motor.Teleport(hub.missions[1].start.position + Vector3.up * 0.05f, 90f); // idle: no cash -> time-out failure
            yield return Until(() => run.State == RunState.Victory, 40f, "M2 time-out");
            yield return Frames(3);
            Assert.AreEqual(ObjectiveStatus.Failed, run.Objective.Status);
            Assert.AreEqual("MISSION FAILED", root.Q<Label>("result-title").text, "a failed mission never says PATH COMPLETE");
            // Main run: falling into the deep water returns to this leg's start without restarting the run.
            yield return Tap(kb.digit4Key);
            yield return BeginLive();
            Assert.AreEqual(0, hub.ActiveMissionIndex);
            int falls = hub.FallResets;
            motor.Teleport(new Vector3(-10f, -12f, -4f), 0f); // below Cannon Alley's fall line
            yield return Frames(4);
            Assert.AreEqual(falls + 1, hub.FallResets);
            Assert.AreEqual(RunState.Wave, run.State, "the main run is not restarted by a fall");
            Assert.AreEqual(0, hub.ActiveMissionIndex);
            Assert.Less(Flat(motor.transform.position, hub.missions[0].start.position), 0.6f);
            AssertNoErrors("R7");
        }

        // ---------------- UI at the development resolution and smaller ----------------

        static readonly Vector2Int[] Resolutions = { new Vector2Int(1920, 1080), new Vector2Int(1280, 720), new Vector2Int(1024, 768) };
        static readonly string[] Blocks = { "objective-panel", "intro-panel", "ready-prompt", "map-root", "top-left", "first-run-prompt",
                                            "env-mission-strip", "env-key-legend", "env-center-prompt", "intermission-panel", "result-panel" };
        static readonly HashSet<string> Underlay = new HashSet<string> { "objective-panel", "map-root", "top-left", "first-run-prompt" };

        static bool Shown(VisualElement e)
        {
            for (var p = e; p != null; p = p.parent)
                if (p.resolvedStyle.display == DisplayStyle.None || p.resolvedStyle.visibility == Visibility.Hidden || p.resolvedStyle.opacity < 0.05f) return false;
            return e.layout.width > 1f && e.layout.height > 1f;
        }

        Rect TextRect(VisualElement e)
        {
            // Full-width labels (READY prompt): measure the text, centred.
            var r = e.worldBound;
            if (e is Label l && (e.name == "ready-prompt" || e.name == "first-run-prompt"))
            {
                var size = l.MeasureTextSize(l.text, r.width, VisualElement.MeasureMode.AtMost, 0, VisualElement.MeasureMode.Undefined);
                return new Rect(r.center.x - size.x * 0.5f, r.y, size.x, Mathf.Max(size.y, r.height));
            }
            return r;
        }

        List<string> Overlaps(VisualElement root, bool modal)
        {
            var shown = new List<(string, Rect)>();
            foreach (var n in Blocks)
            {
                if (modal && Underlay.Contains(n)) continue;
                var e = root.Q(n) ?? root.Q(className: n);
                if (e != null && Shown(e)) shown.Add((n, TextRect(e)));
            }
            var o = new List<string>();
            for (int i = 0; i < shown.Count; i++)
                for (int j = i + 1; j < shown.Count; j++)
                    if (shown[i].Item2.Overlaps(shown[j].Item2)) o.Add($"{shown[i].Item1} x {shown[j].Item1}");
            return o;
        }

        string ShownList(VisualElement root) => string.Join(",", Blocks.Where(n => { var e = root.Q(n) ?? root.Q(className: n); return e != null && Shown(e); }));

        /// <summary>Single-line labels whose text is wider than their box (runs past a panel edge).</summary>
        static List<string> Overflows(VisualElement root)
        {
            var o = new List<string>();
            foreach (var panel in new[] { "intro-panel", "objective-panel", "env-mission-strip", "env-key-legend", "env-center-prompt", "ready-prompt", "intermission-panel", "result-panel" })
            {
                var pe = root.Q(panel) ?? root.Q(className: panel);
                if (pe == null || !Shown(pe)) continue;
                var labels = new List<Label>();
                if (pe is Label self) labels.Add(self);
                labels.AddRange(pe.Query<Label>().ToList());
                foreach (var l in labels)
                {
                    if (!Shown(l) || string.IsNullOrEmpty(l.text)) continue;
                    var r = l.worldBound; var pr = pe.worldBound;
                    if (l.resolvedStyle.whiteSpace == WhiteSpace.NoWrap)
                    {
                        var size = l.MeasureTextSize(l.text, 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined);
                        if (size.x > r.width + 2f || r.x + size.x > pr.xMax + 2f) o.Add($"{panel}/{l.name}: text {size.x:0} px in a {r.width:0} px box");
                    }
                    if (r.xMax > pr.xMax + 2f) o.Add($"{panel}/{l.name}: box ends {r.xMax - pr.xMax:0} px past the panel");
                }
            }
            return o;
        }

        [UnityTest, Timeout(240000)]
        public IEnumerator R8_UI_NoOverlap_AtThreeResolutions_WithCaptures()
        {
#if UNITY_EDITOR
            yield return Load();
            string outDir = Path.GetFullPath(Path.Combine(EditorPrefs.GetString("DeathDebt.TestReportDir", Application.temporaryCachePath), "..", "captures"));
            Directory.CreateDirectory(outDir);
            var doc = hub.hud;
            var original = doc.panelSettings;
            var cam = motor.GetComponentInChildren<Camera>();
            var report = new List<string>();
            var failures = new List<string>();
            health.Invulnerable = true;
            foreach (var res in Resolutions)
            {
                var ps = UnityEngine.Object.Instantiate(original);
                var uiRt = new RenderTexture(res.x, res.y, 24, RenderTextureFormat.ARGB32);
                ps.targetTexture = uiRt; ps.clearColor = true; ps.colorClearValue = new Color(0, 0, 0, 0);
                doc.panelSettings = ps;
                yield return Frames(3);
                var root = doc.rootVisualElement;
                string tag = $"{res.x}x{res.y}";
                // Each state: hub, READY, intro (+Contract offer), live (after a hit), intermission, result.
                hub.GoToHub(); yield return Frames(4);
                yield return Check(root, tag, "1_hub", false, cam, uiRt, outDir, report, failures);
                hub.SelectAllMissions(); yield return Frames(4);
                yield return Check(root, tag, "2_ready_main_run", false, cam, uiRt, outDir, report, failures);
                run.BeginTrial(); yield return Frames(6);
                yield return Check(root, tag, "3_intro_contract_offer", false, cam, uiRt, outDir, report, failures);
                yield return Until(() => run.State == RunState.Wave, 30f, "live");
                // A real cannon hit for the hit-feedback capture: stand in the open on the red lane (C1's line).
                health.Invulnerable = false;
                motor.Teleport(new Vector3(0.5f, 0.05f, -3.2f), 0f);
                int hp0 = health.Current;
                yield return Until(() => health.Current < hp0, 15f, "a real cannon hit for the capture");
                health.Invulnerable = true;
                yield return Frames(2);
                yield return Check(root, tag, "4_live_hit_feedback", false, cam, uiRt, outDir, report, failures);
                foreach (var l in new[] { "Cash S1", "Cash S2", "Cash S3" }) { motor.Teleport(MarkerPos(l), 0f); yield return Frames(4); }
                motor.Teleport(MarkerPos("Prize Podium"), 90f);
                yield return Until(() => run.State == RunState.Intermission, 30f, "intermission");
                yield return Frames(4);
                yield return Check(root, tag, "5_intermission", true, cam, uiRt, outDir, report, failures);
                hub.SelectMission(1); yield return Frames(3);
                run.BeginTrial();
                yield return Until(() => run.State == RunState.Wave, 30f, "M2 live");
                motor.Teleport(hub.missions[1].start.position + Vector3.up * 0.05f, 90f);
                yield return Until(() => run.State == RunState.Victory, 40f, "M2 failure result");
                yield return Frames(4);
                yield return Check(root, tag, "6_result_mission_failed", true, cam, uiRt, outDir, report, failures);
                doc.panelSettings = original;
                yield return Frames(2);
                uiRt.Release(); UnityEngine.Object.Destroy(uiRt); UnityEngine.Object.Destroy(ps);
            }
            File.WriteAllLines(Path.Combine(outDir, "ENV03_UI_overlap_report.txt"), report);
            TestContext.WriteLine(string.Join("\n", report));
            Assert.IsEmpty(failures, "UI overlaps:\n" + string.Join("\n", failures));
            AssertNoErrors("R8");
#else
            Assert.Ignore("Editor only");
            yield break;
#endif
        }

        IEnumerator Check(VisualElement root, string res, string state, bool modal, Camera cam, RenderTexture uiRt, string outDir, List<string> report, List<string> failures)
        {
            yield return null;
            var o = Overlaps(root, modal);
            var f = Overflows(root);
            report.Add($"{res} {state} [{run.State}]: shown = {ShownList(root)}; overlaps = {(o.Count == 0 ? "none" : string.Join("; ", o))}; text overflow = {(f.Count == 0 ? "none" : string.Join("; ", f))}");
            foreach (var x in o) failures.Add($"{res} {state}: {x}");
            foreach (var x in f) failures.Add($"{res} {state}: overflow {x}");
            yield return new WaitForEndOfFrame();
            Composite(cam, uiRt, Path.Combine(outDir, $"ENV03_UI_{res}_{state}.png"));
        }

        static void Composite(Camera cam, RenderTexture ui, string file)
        {
            int w = ui.width, h = ui.height;
            var camRt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32);
            var prev = cam.targetTexture;
            cam.targetTexture = camRt; cam.Render(); cam.targetTexture = prev;
            var a = Read(camRt, w, h); var b = Read(ui, w, h);
            var pa = a.GetPixels32(); var pb = b.GetPixels32();
            for (int i = 0; i < pa.Length; i++)
            {
                float t = pb[i].a / 255f;
                pa[i] = new Color32((byte)(pa[i].r * (1 - t) + pb[i].r * t), (byte)(pa[i].g * (1 - t) + pb[i].g * t), (byte)(pa[i].b * (1 - t) + pb[i].b * t), 255);
            }
            a.SetPixels32(pa); a.Apply();
            File.WriteAllBytes(file, a.EncodeToPNG());
            UnityEngine.Object.Destroy(a); UnityEngine.Object.Destroy(b);
            camRt.Release(); UnityEngine.Object.Destroy(camRt);
        }

        static Texture2D Read(RenderTexture rt, int w, int h)
        {
            var old = RenderTexture.active; RenderTexture.active = rt;
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false);
            t.ReadPixels(new Rect(0, 0, w, h), 0, 0); t.Apply();
            RenderTexture.active = old;
            return t;
        }
    }
}
