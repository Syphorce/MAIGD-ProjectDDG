using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using DeathDebt.Core.Objectives;
using DeathDebt.Core.Run;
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
    /// Engineering L1 lifecycle probes for the hazard-free sandbox objectives in the Synty staging scene
    /// (root TNC_SandboxObjectives; one SB_Path_* asset per objective). Each test loads the saved scene from disk (reopen),
    /// selects one path the way the HCD does (RunStateMachine.path), presses Begin (Space) and Retry (R) as simulated Keyboard
    /// events through the scene's real InputRouter, and moves the player with Teleport (an API probe, not walking). Progress is
    /// read from the objective evaluator and the live HUD labels. Hazards: the registry must never instantiate or hold a hazard.
    /// Game time runs at a fixed 0.05 s per frame (Time.captureDeltaTime); resolve and result holds use real time.
    /// </summary>
    public class SandboxObjectiveLifecycleTests : InputTestFixture
    {
        public const string ScenePath = "Assets/DeathDebt/Scenes/Experimental Scenes/TNC_SyntyPrototype_MovementV1.unity";
        public const string AssetDir = "Assets/DeathDebt/Experimental/SandboxObjectives/";
        public const string CategoryA = "SandboxObjectives.A";
        public const string CategoryB = "SandboxObjectives.B";
        const float Dt = 0.05f;

        Keyboard keyboard;
        RunStateMachine run;
        ObjectiveWorld world;
        PlayerHealth health;
        HazardRegistry registry;
        FirstPersonPlayerMotor motor;
        Transform spawn;
        UIDocument hud;
        readonly List<RunState> states = new List<RunState>();
        int maxLiveHazards;

        /// <summary>
        /// Known, expected: the sandbox levels have no hazard waves, and the existing level validator reports that as an error
        /// ("No enabled waves.") whenever a path is applied, an intro starts or the run restarts. It is the only error tolerated;
        /// any other error or exception fails the test (<see cref="AssertNoUnexpectedErrors"/>).
        /// </summary>
        public const string KnownValidatorMessage = "No enabled waves.";
        readonly List<string> unexpectedErrors = new List<string>();
        int knownValidatorErrors;

        public override void Setup()
        {
            base.Setup();
            keyboard = InputSystem.AddDevice<Keyboard>();
            Time.captureDeltaTime = Dt;
            unexpectedErrors.Clear();
            knownValidatorErrors = 0;
            LogAssert.ignoreFailingMessages = true;
            Application.logMessageReceived += OnLog;
        }

        public override void TearDown()
        {
            Application.logMessageReceived -= OnLog;
            LogAssert.ignoreFailingMessages = false;
            Time.captureDeltaTime = 0f;
            if (run != null) run.StateChanged -= OnState;
            base.TearDown();
        }

        void OnLog(string message, string stack, LogType type)
        {
            if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
            if (type == LogType.Error && message.Contains(KnownValidatorMessage)) { knownValidatorErrors++; return; }
            unexpectedErrors.Add($"{type}: {message}");
        }

        void AssertNoUnexpectedErrors(string tag)
        {
            TestContext.WriteLine($"METRIC [{tag}] console: known validator errors {knownValidatorErrors}, other errors/exceptions {unexpectedErrors.Count}");
            Assert.IsEmpty(unexpectedErrors, "unexpected console errors:\n" + string.Join("\n", unexpectedErrors));
        }

        void OnState(RunState s) => states.Add(s);

        int Count(RunState s) { int n = 0; foreach (var x in states) if (x == s) n++; return n; }

        IEnumerator Load(string pathAsset)
        {
#if UNITY_EDITOR
            LogAssert.ignoreFailingMessages = true; // per test scope (reset by the framework); OnLog still fails on any other error
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            var root = GameObject.Find("TNC_SandboxObjectives");
            Assert.IsNotNull(root, "TNC_SandboxObjectives root missing from the staging scene");
            run = root.GetComponentInChildren<RunStateMachine>();
            world = root.GetComponentInChildren<ObjectiveWorld>();
            health = root.GetComponent<PlayerHealth>();
            registry = root.GetComponentInChildren<HazardRegistry>();
            hud = root.GetComponentInChildren<UIDocument>();
            motor = UnityEngine.Object.FindFirstObjectByType<FirstPersonPlayerMotor>();
            spawn = UnityEngine.Object.FindFirstObjectByType<RestartController>().spawnPoint;
            Assert.AreEqual(1, UnityEngine.Object.FindObjectsByType<RunStateMachine>(FindObjectsSortMode.None).Length, "exactly one run state machine");
            Assert.AreEqual(1, UnityEngine.Object.FindObjectsByType<FirstPersonPlayerMotor>(FindObjectsSortMode.None).Length, "exactly one player");
            Assert.AreEqual(1, UnityEngine.Object.FindObjectsByType<InputRouter>(FindObjectsSortMode.None).Length, "exactly one input router");
            int cams = 0; foreach (var c in UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsSortMode.None)) if (c.isActiveAndEnabled) cams++;
            Assert.AreEqual(1, cams, "exactly one active camera");
            var path = AssetDatabase.LoadAssetAtPath<NormalPathDefinition>(AssetDir + pathAsset + ".asset");
            Assert.IsNotNull(path, pathAsset);
            run.path = path; // runtime-only selection (the saved scene keeps its own choice)
            run.ApplySource();
            run.StateChanged += OnState;
            states.Clear();
            maxLiveHazards = 0;
            yield return Step(4);
            Assert.AreEqual(RunState.Ready, run.State);
            Assert.IsTrue(run.IsPathMode);
            Assert.AreEqual(0, world.ItemCount + world.ZoneCount, "nothing is built before Begin");
            TestContext.WriteLine($"METRIC [{pathAsset}] Ready HUD: {Hud("ready-prompt")}");
#else
            Assert.Ignore("Editor only");
            yield break;
#endif
        }

        IEnumerator Step(int frames)
        {
            for (int i = 0; i < frames; i++)
            {
                yield return null;
                maxLiveHazards = Mathf.Max(maxLiveHazards, registry.CountLive());
            }
        }

        IEnumerator Until(Func<bool> cond, float maxRealSeconds, string what)
        {
            float end = Time.realtimeSinceStartup + maxRealSeconds;
            while (!cond())
            {
                if (Time.realtimeSinceStartup > end) Assert.Fail($"timed out waiting for {what} (state {run.State})");
                yield return Step(1);
            }
        }

        IEnumerator Tap(KeyControl key)
        {
            Press(key);
            yield return Step(1);
            Release(key);
            yield return Step(1);
        }

        IEnumerator BeginToLive()
        {
            yield return Tap(keyboard.spaceKey);
            yield return Until(() => run.State == RunState.Intro, 5f, "Intro after Begin");
            TestContext.WriteLine($"METRIC Intro HUD: {Hud("intro-title")} {Hud("intro-countdown")}");
            yield return Until(() => run.State == RunState.Wave, 30f, "Live after the intro");
            yield return Step(2);
        }

        IEnumerator Teleport(Vector2 xz)
        {
            motor.Teleport(new Vector3(xz.x, 0f, xz.y), 0f);
            yield return Step(3);
        }

        IEnumerator RetryToReady()
        {
            yield return new WaitForSecondsRealtime(1f); // the result ignores input for its hold time
            yield return Tap(keyboard.rKey);
            yield return Until(() => run.State == RunState.Ready, 5f, "Ready after R");
            yield return Step(2);
            Assert.IsNull(run.Objective, "objective cleared on retry");
            Assert.AreEqual(0, world.ItemCount + world.ZoneCount, "objective objects cleared on retry");
            Assert.Less(Vector3.Distance(motor.transform.position, spawn.position), 0.2f, "player back at spawn");
            Assert.AreEqual(health.Max, health.Current, "health restored for the next attempt");
        }

        ObjectiveProgress P => run.Objective.Progress;

        List<ObjectiveMarker> Markers(ObjectiveMarkerKind kind) => run.CurrentMinigame.MarkersFor(kind, null);

        /// <summary>A label's text and whether it is actually displayed (itself and every ancestor).</summary>
        string Hud(string name)
        {
            var e = hud.rootVisualElement.Q<Label>(name);
            if (e == null) return $"{name}=<missing>";
            bool shown = true;
            for (VisualElement v = e; v != null; v = v.parent)
                if (v.resolvedStyle.display == DisplayStyle.None || !v.visible) { shown = false; break; }
            return $"{name}={(shown ? "SHOWN" : "hidden")}:'{e.text}'";
        }

        bool Shown(string name) => Hud(name).Contains("=SHOWN:");

        void AssertNoHazards(string tag)
        {
            TestContext.WriteLine($"METRIC [{tag}] hazards: instantiated {registry.InstantiatedCount}, max live {maxLiveHazards}, live now {registry.CountLive()}, damage taken {health.DamageTakenThisRun}");
            Assert.AreEqual(0, registry.InstantiatedCount, "no hazard was ever instantiated");
            Assert.AreEqual(0, maxLiveHazards, "no live hazard or warning at any sampled frame");
            AssertNoUnexpectedErrors(tag);
        }

        IEnumerator ExpectResult(RunState terminal, string tag)
        {
            yield return Until(() => run.State == terminal, 10f, terminal.ToString());
            yield return Step(3);
            yield return new WaitForSecondsRealtime(0.2f);
            TestContext.WriteLine($"METRIC [{tag}] result HUD: {Hud("result-title")} {Hud("result-subtitle")} {Hud("result-hint")}");
            Assert.IsTrue(Shown("result-title"), "the result title is displayed");
        }

        // ------------------------------------------------------------------ Collection

        [UnityTest, Category(CategoryA), Timeout(150000)]
        public IEnumerator Collection_Distinct_Success_Retry_Replay()
        {
            yield return Load("SB_Path_Collection");
            yield return BeginToLive();
            var items = Markers(ObjectiveMarkerKind.CollectItem);
            Assert.AreEqual(10, world.ItemCount, "only the Collection level's 10 tokens are built");
            Assert.AreEqual(0, world.ZoneCount);
            Assert.AreEqual(0, P.Collected);
            Assert.AreEqual(10, P.RequiredCount);
            TestContext.WriteLine($"METRIC [Collection] live HUD: {Hud("objective-title")} {Hud("objective-text")} {Hud("objective-time")} {Hud("objective-progress-text")}");
            Assert.IsTrue(Shown("objective-title") && Shown("objective-progress-text"), "objective and progress are displayed");

            yield return Teleport(items[0].position);
            Assert.AreEqual(1, P.Collected, "first token counts");
            yield return Step(10);
            Assert.AreEqual(1, P.Collected, "standing on a taken token does not count again");
            yield return Teleport(new Vector2(spawn.position.x, spawn.position.z));
            yield return Teleport(items[0].position);
            Assert.AreEqual(1, P.Collected, "returning to a taken token does not count again");
            Assert.AreEqual(9, world.ItemsLeft);
            TestContext.WriteLine($"METRIC [Collection] after 1: {Hud("objective-progress-text")}");

            for (int i = 1; i < items.Count; i++) yield return Teleport(items[i].position);
            yield return Until(() => run.State != RunState.Wave, 5f, "resolve");
            Assert.AreEqual(ObjectiveStatus.Succeeded, run.Objective.Status);
            yield return ExpectResult(RunState.Victory, "Collection success");
            Assert.AreEqual(1, Count(RunState.Resolve), "resolved exactly once");
            Assert.AreEqual(1, Count(RunState.Victory), "one result");
            Assert.AreEqual(0, Count(RunState.Defeat));
            Assert.AreEqual(1, run.Session.Stats.MinigamesCleared);
            Assert.AreEqual(20000, run.Session.Stats.PayoutsGross, "payout paid once (G4 value 20000)");
            long debtAfterFirst = run.Profile.Snapshot().debt;

            yield return RetryToReady();
            states.Clear();
            yield return BeginToLive(); // replay once
            Assert.AreEqual(10, world.ItemCount, "tokens rebuilt");
            Assert.AreEqual(10, world.ItemsLeft, "every token available again");
            Assert.AreEqual(0, P.Collected, "count reset");
            Assert.Greater(P.TimeRemaining, 39.0, "timer reset");
            yield return Teleport(items[3].position);
            Assert.AreEqual(1, P.Collected, "one token counts once after retry (no stale listener)");
            for (int i = 0; i < items.Count; i++) if (i != 3) yield return Teleport(items[i].position);
            yield return ExpectResult(RunState.Victory, "Collection replay");
            Assert.AreEqual(1, Count(RunState.Resolve));
            Assert.AreEqual(1, Count(RunState.Victory));
            Assert.AreEqual(20000, run.Session.Stats.PayoutsGross, "the new run is paid once, not twice");
            TestContext.WriteLine($"METRIC [Collection] debt after run 1 {debtAfterFirst}, after run 2 {run.Profile.Snapshot().debt}");
            AssertNoHazards("Collection");
        }

        [UnityTest, Category(CategoryA), Timeout(150000)]
        public IEnumerator Collection_TimeLimit_FailsOnce()
        {
            yield return Load("SB_Path_Collection");
            yield return BeginToLive();
            yield return Teleport(Markers(ObjectiveMarkerKind.CollectItem)[0].position);
            Assert.AreEqual(1, P.Collected);
            int hpBefore = health.Current;
            yield return Until(() => run.State != RunState.Wave, 60f, "time limit");
            Assert.AreEqual(ObjectiveStatus.Failed, run.Objective.Status);
            Assert.AreEqual(ObjectiveFailReason.TimeExpired, run.Objective.FailReason);
            TestContext.WriteLine($"METRIC [Collection fail] resolve HUD: {Hud("resolve-title")} {Hud("resolve-detail")}");
            yield return Until(() => run.IsShowingResults, 10f, "result after failure");
            yield return Step(3);
            yield return new WaitForSecondsRealtime(0.2f);
            TestContext.WriteLine($"METRIC [Collection fail] terminal {run.State} outcome {run.Session.Outcome} HP {hpBefore}->{health.Current} penalty taken {run.Session.Stats.PenaltyCashTaken} penalty HP {run.Session.Stats.PenaltyHealthDamage} result HUD: {Hud("result-title")} {Hud("result-subtitle")}");
            Assert.AreEqual(1, Count(RunState.Resolve), "resolved exactly once");
            Assert.AreEqual(1, run.Session.Stats.ObjectivesFailed);
            Assert.AreEqual(1, Count(RunState.Victory) + Count(RunState.Defeat), "exactly one result");
            Assert.IsTrue(Shown("result-title"));
            yield return RetryToReady();
            AssertNoHazards("Collection fail");
        }

        // ------------------------------------------------------------------ Survival

        [UnityTest, Category(CategoryA), Timeout(150000)]
        public IEnumerator Survival_TimerSuccess_Retry_ControlledDefeat()
        {
            yield return Load("SB_Path_Survival");
            yield return BeginToLive();
            Assert.AreEqual(0, world.ItemCount + world.ZoneCount);
            double t0 = P.TimeRemaining;
            yield return Step(40); // 2 s game time
            Assert.AreEqual(t0 - 2.0, P.TimeRemaining, 0.2, "timer counts down");
            TestContext.WriteLine($"METRIC [Survival] live HUD: {Hud("objective-title")} {Hud("objective-time")} {Hud("objective-progress-text")}");
            Assert.IsTrue(Shown("objective-title"));
            yield return Until(() => run.State != RunState.Wave, 40f, "survival timer");
            Assert.AreEqual(ObjectiveStatus.Succeeded, run.Objective.Status);
            yield return ExpectResult(RunState.Victory, "Survival success");
            Assert.AreEqual(1, Count(RunState.Resolve));
            Assert.AreEqual(1, Count(RunState.Victory));
            Assert.AreEqual(15000, run.Session.Stats.PayoutsGross);
            Assert.AreEqual(health.Max, health.Current, "no damage in the hazard-free pass");

            yield return RetryToReady();
            states.Clear();
            yield return BeginToLive();
            // Controlled QA setup (not a gameplay hazard): fatal damage through the health API during Live.
            health.ApplyDamage(health.Max, "QA controlled damage");
            yield return ExpectResult(RunState.Defeat, "Survival defeat");
            Assert.AreEqual(RunOutcome.Death, run.Session.Outcome);
            Assert.AreEqual(0, Count(RunState.Victory), "defeat and victory are exclusive");
            Assert.AreEqual(1, Count(RunState.Defeat), "defeat resolved once");
            yield return RetryToReady();
            AssertNoHazards("Survival");
        }

        // ------------------------------------------------------------------ Area Control

        [UnityTest, Category(CategoryB), Timeout(150000)]
        public IEnumerator AreaControl_EnterLeaveCumulative_Success_Retry()
        {
            yield return Load("SB_Path_AreaControl");
            yield return BeginToLive();
            var zones = Markers(ObjectiveMarkerKind.ControlZone);
            Assert.AreEqual(2, world.ZoneCount, "only the Area Control level's zones are built");
            Assert.AreEqual(0, world.ItemCount);
            Assert.AreEqual(AreaControlMode.Cumulative, run.CurrentMinigame.objective.areaMode);

            yield return Teleport(zones[0].position);
            Assert.IsTrue(world.InAnyZone, "entering the zone is detected");
            yield return Step(100); // 5 s inside
            double inside5 = P.ZoneSeconds;
            Assert.AreEqual(5.0, inside5, 0.4, "meter fills while inside");
            TestContext.WriteLine($"METRIC [Area] inside HUD: {Hud("objective-title")} {Hud("objective-time")} {Hud("objective-progress-text")}");
            yield return Teleport(new Vector2(spawn.position.x, spawn.position.z));
            Assert.IsFalse(world.InAnyZone, "leaving is detected");
            yield return Step(60); // 3 s outside
            Assert.AreEqual(inside5 + 3 * Dt, P.ZoneSeconds, 0.3, "Cumulative (current TEMP rule): leaving pauses, does not reset");
            TestContext.WriteLine($"METRIC [Area] outside HUD: {Hud("objective-progress-text")}");
            yield return Teleport(zones[1].position); // the other zone also counts (no labels = any zone)
            Assert.IsTrue(world.InAnyZone);
            yield return Until(() => run.State != RunState.Wave, 30f, "area complete");
            Assert.AreEqual(ObjectiveStatus.Succeeded, run.Objective.Status);
            yield return ExpectResult(RunState.Victory, "Area success");
            Assert.AreEqual(1, Count(RunState.Resolve));
            Assert.AreEqual(1, Count(RunState.Victory));
            Assert.AreEqual(25000, run.Session.Stats.PayoutsGross);

            yield return RetryToReady();
            yield return BeginToLive();
            Assert.AreEqual(0.0, P.ZoneSeconds, 1e-6, "meter reset after retry");
            Assert.AreEqual(2, world.ZoneCount);
            AssertNoHazards("Area");
        }

        [UnityTest, Category(CategoryB), Timeout(150000)]
        public IEnumerator AreaControl_TimeLimit_FailsOnce()
        {
            yield return Load("SB_Path_AreaControl");
            yield return BeginToLive();
            yield return Until(() => run.State != RunState.Wave, 60f, "area time limit");
            Assert.AreEqual(ObjectiveStatus.Failed, run.Objective.Status);
            Assert.AreEqual(ObjectiveFailReason.TimeExpired, run.Objective.FailReason);
            yield return Until(() => run.IsShowingResults, 10f, "result");
            Assert.AreEqual(1, Count(RunState.Resolve));
            Assert.AreEqual(1, Count(RunState.Victory) + Count(RunState.Defeat));
            TestContext.WriteLine($"METRIC [Area fail] terminal {run.State} HP {health.Current}/{health.Max} penalty HP {run.Session.Stats.PenaltyHealthDamage}");
            AssertNoHazards("Area fail");
        }

        // ------------------------------------------------------------------ Combination

        [UnityTest, Category(CategoryB), Timeout(150000)]
        public IEnumerator Combination_SequentialRelationship_Success()
        {
            yield return Load("SB_Path_Combination");
            var spec = run.CurrentMinigame.ToObjectiveSpec();
            TestContext.WriteLine($"METRIC [Combination] configured order {spec.order}, limit {spec.timeLimitSeconds}, children: " +
                string.Join(", ", spec.children.ConvertAll(c => $"{c.type}(limit {c.timeLimitSeconds}, count {c.requiredCount}, seconds {c.requiredSeconds})")));
            Assert.AreEqual(CombinationOrder.Sequential, spec.order, "G4 'The Triple' is Sequential");
            yield return BeginToLive();
            var chips = Markers(ObjectiveMarkerKind.CollectItem);
            var zone = Markers(ObjectiveMarkerKind.ControlZone)[0];
            Assert.AreEqual(5, world.ItemCount);
            Assert.AreEqual(1, world.ZoneCount);
            var comb = (CombinationEvaluator)run.Objective;

            // Sequential: during child 1 (Survival) a chip must not count and must stay in the world.
            yield return Teleport(chips[0].position);
            Assert.AreEqual(ObjectiveStatus.Running, comb.Children[0].Status);
            Assert.AreEqual(ObjectiveStatus.NotStarted, comb.Children[1].Status);
            Assert.AreEqual(0, P.Children[1].Collected, "a chip during the Survival step does not count");
            Assert.AreEqual(5, world.ItemsLeft, "the chip stays available");
            TestContext.WriteLine($"METRIC [Combination] step 1 HUD: {Hud("objective-title")} {Hud("objective-text")} {Hud("objective-progress-text")}");
            yield return Teleport(new Vector2(spawn.position.x, spawn.position.z));
            yield return Until(() => comb.Children[0].Status == ObjectiveStatus.Succeeded, 40f, "Survival step");
            Assert.AreEqual(ObjectiveStatus.Running, comb.Children[1].Status, "Collection step begins after Survival");
            TestContext.WriteLine($"METRIC [Combination] step 2 HUD: {Hud("objective-text")} {Hud("objective-progress-text")}");
            foreach (var c in chips) yield return Teleport(c.position);
            Assert.AreEqual(ObjectiveStatus.Succeeded, comb.Children[1].Status);
            Assert.AreEqual(ObjectiveStatus.Running, comb.Children[2].Status, "Area step begins after Collection");
            Assert.AreEqual(ObjectiveStatus.Running, run.Objective.Status, "parent still running until every step succeeds");
            yield return Teleport(zone.position);
            yield return Until(() => run.State != RunState.Wave, 30f, "Area step");
            Assert.AreEqual(ObjectiveStatus.Succeeded, run.Objective.Status);
            yield return ExpectResult(RunState.Victory, "Combination success");
            Assert.AreEqual(1, Count(RunState.Resolve));
            Assert.AreEqual(1, Count(RunState.Victory));
            Assert.AreEqual(40000, run.Session.Stats.PayoutsGross);
            yield return RetryToReady();
            AssertNoHazards("Combination");
        }

        [UnityTest, Category(CategoryB), Timeout(150000)]
        public IEnumerator Combination_ChildFailure_FailsParentOnce()
        {
            yield return Load("SB_Path_Combination");
            yield return BeginToLive();
            var comb = (CombinationEvaluator)run.Objective;
            yield return Until(() => comb.Children[0].Status == ObjectiveStatus.Succeeded, 40f, "Survival step");
            // Collect nothing: the Collection step's own 30 s limit fails it, which fails the Combination (ChildFailed).
            yield return Until(() => run.State != RunState.Wave, 50f, "Collection step limit");
            Assert.AreEqual(ObjectiveStatus.Failed, comb.Children[1].Status);
            Assert.AreEqual(ObjectiveFailReason.ChildFailed, run.Objective.FailReason);
            Assert.AreEqual(ObjectiveStatus.NotStarted, comb.Children[2].Status, "later steps never start");
            yield return Until(() => run.IsShowingResults, 10f, "result");
            Assert.AreEqual(1, Count(RunState.Resolve));
            Assert.AreEqual(1, Count(RunState.Victory) + Count(RunState.Defeat));
            TestContext.WriteLine($"METRIC [Combination fail] terminal {run.State} HP {health.Current}/{health.Max}");
            AssertNoHazards("Combination fail");
        }
    }
}
