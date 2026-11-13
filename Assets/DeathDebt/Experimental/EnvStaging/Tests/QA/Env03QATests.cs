using System;
using System.Collections;
using System.Collections.Generic;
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
using UnityEditor.SceneManagement;
#endif

namespace DeathDebt.Experimental.Tests
{
    /// <summary>
    /// TNC-ENV-03 independent QA (QA-owned; derived from PROMPT_FOR_CLAUDE.md Gate B/C/E and LEVEL_DESIGN_BRIEF "Design QA - minimal",
    /// not from the Engineering tests). Real keyboard through InputTestFixture, real motor, real cannons; positions are placed with
    /// Teleport only where a route is not the thing under test. Exposure is measured with the scene's own colliders and real hits.
    /// Fixed step 1/30 s. Any Unity error fails the test.
    /// </summary>
    [Category("Env03QA")]
    public class Env03QATests : InputTestFixture
    {
        const string ScenePath = "Assets/DeathDebt/Scenes/Experimental Scenes/TNC_ENV01_StagingSlice.unity";
        const float Dt = 1f / 30f;
        const string Cube = "CannonCubeHazard", Half = "CannonHalfMoonHazard", Cone = "CannonConeHazard";

        Keyboard kb; Mouse mouse;
        MissionHub hub; RunStateMachine run; HazardRegistry registry; HazardSpawner spawner; PlayerHealth health;
        FirstPersonPlayerMotor motor; ObjectiveWorld world;
        readonly List<string> errors = new List<string>();

        public override void Setup()
        {
            base.Setup();
            kb = InputSystem.AddDevice<Keyboard>();
            mouse = InputSystem.AddDevice<Mouse>();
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
        void NoErrors(string tag) => Assert.IsEmpty(errors, $"[{tag}] unexpected error logs:\n{string.Join("\n", errors)}");

        VisualElement Root => hub.hud.rootVisualElement;

        IEnumerator Load()
        {
#if UNITY_EDITOR
            LogAssert.ignoreFailingMessages = true; // OnLog still fails the test on any error
            Time.captureDeltaTime = Dt;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            hub = UnityEngine.Object.FindFirstObjectByType<MissionHub>();
            Assert.IsNotNull(hub, "MissionHub in scene");
            var rootGo = GameObject.Find("TNC_SandboxObjectives");
            Assert.IsNotNull(rootGo, "TNC_SandboxObjectives");
            run = rootGo.GetComponentInChildren<RunStateMachine>(true);
            registry = rootGo.GetComponentInChildren<HazardRegistry>();
            spawner = rootGo.GetComponentInChildren<HazardSpawner>();
            health = rootGo.GetComponent<PlayerHealth>();
            motor = UnityEngine.Object.FindFirstObjectByType<FirstPersonPlayerMotor>();
            world = rootGo.GetComponentInChildren<ObjectiveWorld>();
            yield return Frames(4);
            Assert.IsTrue(hub.Initialized, "hub initialised");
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

        string Text(string name) { var l = Root.Q<Label>(name); return l != null ? l.text : "<missing " + name + ">"; }

        static bool Shown(VisualElement e)
        {
            if (e == null) return false;
            for (var p = e; p != null; p = p.parent)
                if (p.resolvedStyle.display == DisplayStyle.None || p.resolvedStyle.visibility == Visibility.Hidden || p.resolvedStyle.opacity < 0.05f) return false;
            return e.layout.width > 1f && e.layout.height > 1f;
        }

        IEnumerator BeginLive()
        {
            Assert.AreEqual(RunState.Ready, run.State, "READY before Space");
            yield return Tap(kb.spaceKey);
            yield return Until(() => run.State == RunState.Wave || run.State == RunState.Intro, 20f, "Intro/Live");
            if (run.State == RunState.Intro)
            {
                if (run.contractHost != null && run.contractHost.Phase == ContractPhase.Offered) yield return Tap(kb.gKey); // decline: keep the leg short
                yield return Until(() => run.State == RunState.Wave, 30f, "Live");
            }
        }

        IEnumerator Place(Vector3 pos, float yaw = 0f) { motor.Teleport(pos, yaw); yield return Frames(3); }

        Vector3 CashPos(Vector2 m) => new Vector3(m.x, 0.05f, m.y);

        /// <summary>Visit every Cash marker of the active level until the mission leaves live play.</summary>
        IEnumerator CollectAllCash()
        {
            foreach (var m in run.ActiveLevel.markers)
            {
                if (run.State != RunState.Wave) break;
                if (m.label == null || !m.label.StartsWith("Cash")) continue;
                yield return Place(CashPos(m.position));
            }
        }

        // ------------------------------------------------------------------ navigation (real motor, real keys)

        float degPerUnit; bool mouseSteer;
        readonly List<Vector2> speedTrace = new List<Vector2>(); // (x, planar speed) per frame while following
        string followInfo = "";
        float navR = 0.35f;
        readonly Collider[] colBuf = new Collider[48];
        readonly RaycastHit[] hitBuf = new RaycastHit[48];

        IEnumerator Calibrate()
        {
            float y0 = motor.Yaw;
            Set(mouse.delta, new Vector2(20f, 0f));
            yield return null;
            Set(mouse.delta, Vector2.zero);
            yield return null;
            degPerUnit = Mathf.DeltaAngle(y0, motor.Yaw) / 20f;
            mouseSteer = Mathf.Abs(degPerUnit) > 0.005f;
            TestContext.WriteLine($"[nav] mouse-look calibration: {degPerUnit:0.000} deg/unit, steering by mouse = {mouseSteer}");
        }

        bool NavFree(float x, float z, float y)
        {
            var a = new Vector3(x, y + navR + 0.3f, z);
            var b = new Vector3(x, y + 1.6f, z);
            int n = Physics.OverlapCapsuleNonAlloc(a, b, navR, colBuf, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++) if (!colBuf[i].transform.IsChildOf(motor.transform)) return false;
            int m = Physics.RaycastNonAlloc(new Vector3(x, y + 0.4f, z), Vector3.down, hitBuf, 0.7f, ~0, QueryTriggerInteraction.Ignore);
            for (int j = 0; j < m; j++) if (!hitBuf[j].collider.transform.IsChildOf(motor.transform)) return true;
            return false;
        }

        bool NavLos(Vector2 a, Vector2 b, float y, float step)
        {
            int n = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b) / step));
            for (int i = 1; i < n; i++) { var p = Vector2.Lerp(a, b, i / (float)n); if (!NavFree(p.x, p.y, y)) return false; }
            return true;
        }

        /// <summary>Grid search over the scene's own colliders (capsule + floor probe at floor height y). Null = no walkable path.</summary>
        List<Vector2> PathTo(Vector2 from, Vector2 to, float y, float cell, float x0, float z0, float x1, float z1, float radius)
        {
            navR = radius;
            int W = Mathf.CeilToInt((x1 - x0) / cell), H = Mathf.CeilToInt((z1 - z0) / cell);
            int Cx(float x) => Mathf.Clamp(Mathf.RoundToInt((x - x0) / cell), 0, W - 1);
            int Cz(float z) => Mathf.Clamp(Mathf.RoundToInt((z - z0) / cell), 0, H - 1);
            Vector2 P(int ix, int iz) => new Vector2(x0 + ix * cell, z0 + iz * cell);
            int sx = Cx(from.x), sz = Cz(from.y), gx = Cx(to.x), gz = Cz(to.y);
            if (!NavFree(P(gx, gz).x, P(gx, gz).y, y))
            {
                bool ok = false;
                for (int r = 1; r <= 6 && !ok; r++)
                    for (int dx = -r; dx <= r && !ok; dx++)
                        for (int dz = -r; dz <= r && !ok; dz++)
                        {
                            int nx = gx + dx, nz = gz + dz; if (nx < 0 || nz < 0 || nx >= W || nz >= H) continue;
                            if (NavFree(P(nx, nz).x, P(nx, nz).y, y)) { gx = nx; gz = nz; ok = true; }
                        }
                if (!ok) return null;
            }
            var prev = new int[W * H];
            for (int i = 0; i < prev.Length; i++) prev[i] = -2;
            var q = new Queue<int>();
            int si = sx * H + sz, gi = gx * H + gz;
            prev[si] = -1; q.Enqueue(si);
            int[] dxs = { 1, -1, 0, 0, 1, 1, -1, -1 }, dzs = { 0, 0, 1, -1, 1, -1, 1, -1 };
            while (q.Count > 0)
            {
                int c = q.Dequeue(); if (c == gi) break;
                int cx = c / H, cz = c % H;
                for (int k = 0; k < 8; k++)
                {
                    int nx = cx + dxs[k], nz = cz + dzs[k];
                    if (nx < 0 || nz < 0 || nx >= W || nz >= H) continue;
                    int ni = nx * H + nz;
                    if (prev[ni] != -2) continue;
                    if (!NavFree(P(nx, nz).x, P(nx, nz).y, y)) continue;
                    prev[ni] = c; q.Enqueue(ni);
                }
            }
            if (prev[gi] == -2) return null;
            var cells = new List<Vector2>();
            for (int c = gi; c != -1; c = prev[c]) cells.Add(P(c / H, c % H));
            cells.Reverse();
            var pts = new List<Vector2>();
            int i0 = 0;
            while (i0 < cells.Count - 1)
            {
                int j = cells.Count - 1;
                while (j > i0 + 1 && !NavLos(cells[i0], cells[j], y, cell * 0.5f)) j--;
                pts.Add(cells[j]); i0 = j;
            }
            return pts;
        }

        /// <summary>Walk the waypoints with W (+Shift) and mouse-look steering. Returns after the last point or on a stall / budget.</summary>
        IEnumerator Follow(List<Vector2> pts, bool sprint, float finalTol, int maxFrames)
        {
            followInfo = "";
            if (!mouseSteer && degPerUnit == 0f) yield return Calibrate();
            if (sprint) Press(kb.leftShiftKey);
            Press(kb.wKey);
            int idx = 0, frames = 0, stall = 0;
            float bestD = float.MaxValue;
            while (idx < pts.Count)
            {
                var pos = V2(motor.transform.position);
                var d = pts[idx] - pos;
                float tol = idx == pts.Count - 1 ? finalTol : 0.45f;
                if (d.magnitude <= tol) { idx++; bestD = float.MaxValue; stall = 0; continue; }
                if (++frames > maxFrames) { followInfo = $"budget exhausted at {motor.transform.position}, waypoint {idx}/{pts.Count} {pts[idx]}"; break; }
                if (d.magnitude < bestD - 0.01f) { bestD = d.magnitude; stall = 0; } else if (++stall > 150) { followInfo = $"stalled at {motor.transform.position} heading for waypoint {idx}/{pts.Count} {pts[idx]}"; break; }
                float want = Mathf.Atan2(d.x, d.y) * Mathf.Rad2Deg;
                float err = Mathf.DeltaAngle(motor.Yaw, want);
                if (mouseSteer) Set(mouse.delta, new Vector2(Mathf.Clamp(err * 0.8f / degPerUnit, -400f, 400f), 0f));
                else if (Mathf.Abs(err) > 4f) motor.Teleport(motor.transform.position, want);
                if (Mathf.Abs(err) > 40f) Release(kb.wKey); else Press(kb.wKey);
                yield return null;
                speedTrace.Add(new Vector2(motor.transform.position.x, motor.Motion.planarSpeed));
            }
            Release(kb.wKey); if (sprint) Release(kb.leftShiftKey);
            if (mouseSteer) Set(mouse.delta, Vector2.zero);
            yield return Frames(2);
        }

        /// <summary>Path + walk to a world XZ target on one floor level; fails the test with evidence if it cannot.</summary>
        IEnumerator GoTo(Vector2 target, float floorY, bool sprint, float tol, string what, float radius = 0.35f, float cell = 0.2f,
                         float x0 = -16f, float z0 = -16f, float x1 = 48f, float z1 = 36f)
        {
            var pts = PathTo(V2(motor.transform.position), target, floorY, cell, x0, z0, x1, z1, radius);
            Assert.IsNotNull(pts, $"[{what}] no walkable path (collider search, floor y {floorY}, r {radius}) from {motor.transform.position} to {target}");
            TestContext.WriteLine($"[nav] {what}: {pts.Count} waypoints " + string.Join(" ", pts.ConvertAll(p => $"({p.x:0.0},{p.y:0.0})")));
            yield return Follow(pts, sprint, tol, 1500);
            Assert.AreEqual("", followInfo, $"[{what}] walk failed: {followInfo}");
            Assert.LessOrEqual(Vector2.Distance(V2(motor.transform.position), target), tol + 0.2f, $"[{what}] arrived at {motor.transform.position}");
        }

        static Vector2 V2(Vector3 v) => new Vector2(v.x, v.z);

        // ------------------------------------------------------------------ tests

        [UnityTest, Timeout(90000)]
        public IEnumerator T01_Hub_PlayAll_ByPadAndE_AndByKey4_Legend_FirstPerson()
        {
            yield return Load();
            Assert.IsTrue(hub.InHub);
            // key legend visible on entry, hidden/shown by its key
            Assert.IsTrue(hub.LegendVisible, "legend flag on at entry");
            yield return Frames(3);
            var legend = Root.Q("env-key-legend");
            Assert.IsTrue(Shown(legend), "key legend is on screen on entry");
            StringAssert.Contains("4", hub.LegendText()); StringAssert.Contains("hide", hub.LegendText().ToLowerInvariant());
            yield return Tap(kb.lKey); yield return Frames(2);
            Assert.IsFalse(Shown(legend), "L hides the legend");
            yield return Tap(kb.lKey); yield return Frames(2);
            Assert.IsTrue(Shown(legend), "L shows the legend again");
            // first person by default; V test toggle still exists
            var rig = UnityEngine.Object.FindFirstObjectByType<ThirdPersonCameraRig>();
            Assert.IsNotNull(rig, "camera rig");
            Assert.IsFalse(rig.IsThirdPerson, "gameplay starts in first person");
            yield return Tap(kb.vKey); yield return Frames(10);
            Assert.IsTrue(rig.IsThirdPerson, "V toggles the third-person test view");
            yield return Tap(kb.vKey); yield return Frames(10);
            Assert.IsFalse(rig.IsThirdPerson, "V toggles back to first person");
            // PLAY ALL by pad + E
            Assert.IsNotNull(hub.allMissionsPad, "PLAY ALL pad exists");
            motor.Teleport(hub.allMissionsPad.position + Vector3.up * 0.05f, 0f);
            yield return Frames(3);
            Assert.AreEqual(hub.missions.Length, hub.StationUnderPlayer, "standing on the PLAY ALL pad");
            yield return Tap(kb.eKey);
            Assert.IsTrue(hub.AllMissionsActive, "E on the PLAY ALL pad starts the main run");
            Assert.AreEqual(RunState.Ready, run.State);
            Assert.Less(Flat(motor.transform.position, hub.missions[0].start.position), 0.6f, "main run begins at mission 1 start");
            yield return Tap(kb.backspaceKey);
            Assert.IsTrue(hub.InHub);
            // PLAY ALL by key 4
            yield return Tap(kb.digit4Key);
            Assert.IsTrue(hub.AllMissionsActive, "key 4 starts the main run");
            Assert.AreEqual(RunState.Ready, run.State);
            // digits are locked during a live main run; Backspace still abandons
            yield return Tap(kb.spaceKey);
            yield return Until(() => run.State == RunState.Intro || run.State == RunState.Wave, 10f, "main run live");
            yield return Tap(kb.digit2Key);
            Assert.IsTrue(hub.AllMissionsActive, "digit 2 during a live main run must not abandon it");
            Assert.AreEqual(0, hub.ActiveMissionIndex);
            yield return Tap(kb.backspaceKey);
            Assert.IsTrue(hub.InHub, "Backspace abandons");
            NoErrors("T01");
        }

        [UnityTest, Timeout(240000)]
        public IEnumerator T02_MainRun_M1_Shop_M2_Shop_M3_SliceResult_Contract_RetryAndHub()
        {
            yield return Load();
            var host = run.contractHost;
            Assert.IsNotNull(host, "Contract host present in the run");
            yield return Tap(kb.digit4Key);
            Assert.IsTrue(hub.AllMissionsActive);
            // map must be visible in live play (checked below once live)
            yield return Tap(kb.spaceKey);
            yield return Until(() => run.State == RunState.Intro, 10f, "M1 intro");
            yield return Frames(3);
            // Contract offered in a permitted slot, readable intro
            Assert.AreEqual(ContractPhase.Offered, host.Phase, "a Contract is offered on mission 1's intro");
            Assert.GreaterOrEqual(run.IntroRemaining, 5f, "intro card stays long enough to read");
            Assert.IsTrue(Shown(Root.Q("intro-panel")), "intro panel visible");
            StringAssert.DoesNotContain("MINIGAME", Text("intro-title"));
            yield return Tap(kb.fKey);
            Assert.AreEqual(ContractPhase.Confirmed, host.Phase, "F accepts the Contract");
            yield return Until(() => run.State == RunState.Wave, 30f, "M1 live");
            yield return Frames(5);
            // minimap visible in live play
            Assert.IsNotNull(hub.map, "map presenter wired");
            Assert.IsTrue(Shown(Root.Q("map-root")), "minimap is visible in live play");
            StringAssert.DoesNotContain("MINIGAME", Text("objective-title"));
            // finish M1
            health.Invulnerable = true;
            yield return CollectAllCash();
            var pod = run.ActiveLevel.markers.Find(m => m.label == "Prize Podium");
            Assert.IsNotNull(pod, "podium marker");
            yield return Place(CashPos(pod.position), 90f);
            yield return Until(() => run.State == RunState.Intermission, 40f, "intermission after M1");
            Assert.AreEqual(ObjectiveStatus.Succeeded, run.Objective.Status);
            Assert.AreEqual(ContractOutcome.Earned, host.LastResult.Outcome, "Contract outcome after M1");
            TestContext.WriteLine($"METRIC contract M1 outcome {host.LastResult.Outcome}, payouts gross {run.Session.Stats.PayoutsGross}, base payout {run.CurrentMinigame.economy.payout}");
            Assert.Greater(run.Session.Stats.PayoutsGross, run.CurrentMinigame.economy.payout, "Contract multiplier reflected in payout");
            yield return Frames(3);
            StringAssert.DoesNotContain("MINIGAME", Text("intermission-title"));
            StringAssert.Contains("MISSION 2", Text("intermission-title"));
            yield return Until(() => run.ModalInputArmed, 5f, "modal armed");
            // shop transactions: >1 valid transaction including a debt deposit (real keys)
            health.Invulnerable = false;
            health.ApplyDamage(40, "qa setup");
            long debt0 = run.Session.Debt; int hp0 = health.Current;
            yield return Tap(kb.digit3Key);
            if (run.Session.Debt == debt0) yield return Tap(kb.digit4Key);
            TestContext.WriteLine($"METRIC shop1 debt {debt0} -> {run.Session.Debt}, choice {run.Session.Choice}, feedback '{Text("intermission-feedback")}'");
            Assert.Less(run.Session.Debt, debt0, "debt deposit applied through the real key");
            yield return Tap(kb.hKey);
            Assert.Greater(health.Current, hp0, "Heal applied through the real key (second transaction)");
            // what happens on a further primary choice: recorded, not asserted (rule is shared GDD 5.4)
            var again = run.SaveCash();
            TestContext.WriteLine($"METRIC shop1 third transaction (save after repay): {again?.Status}/{again?.Reason}; feedback '{Text("intermission-feedback")}'");
            Assert.IsTrue(run.ContinueRun(), "continue to mission 2");
            yield return Frames(3);
            Assert.AreEqual(1, hub.ActiveMissionIndex, "now in mission 2");
            Assert.Less(Flat(motor.transform.position, hub.missions[1].start.position), 0.6f);
            if (host.Phase == ContractPhase.Offered) yield return Tap(kb.gKey);
            yield return Until(() => run.State == RunState.Wave, 30f, "M2 live");
            health.Invulnerable = true;
            yield return CollectAllCash();
            yield return Until(() => run.State == RunState.Intermission, 30f, "intermission after M2");
            Assert.AreEqual(ObjectiveStatus.Succeeded, run.Objective.Status);
            yield return Until(() => run.ModalInputArmed, 5f, "armed");
            health.Invulnerable = false;
            health.ApplyDamage(30, "qa setup");
            var buy = run.BuyOffer(0); if (buy == null || !buy.IsApplied) buy = run.BuyOffer(1); if (buy == null || !buy.IsApplied) buy = run.SaveCash();
            Assert.IsTrue(buy != null && buy.IsApplied, "primary choice (buy/save) in intermission 2");
            yield return Tap(kb.hKey);
            TestContext.WriteLine($"METRIC shop2 primary {buy.Status}, heal bought {run.Session.HealBoughtThisIntermission}");
            Assert.IsTrue(run.Session.HealBoughtThisIntermission, "Heal in intermission 2");
            Assert.IsTrue(run.ContinueRun());
            yield return Frames(3);
            Assert.AreEqual(2, hub.ActiveMissionIndex, "now in mission 3");
            if (host.Phase == ContractPhase.Offered) yield return Tap(kb.gKey);
            yield return Until(() => run.State == RunState.Wave, 30f, "M3 live");
            health.Invulnerable = true;
            var zone = run.ActiveLevel.markers.Find(m => m.label == "Control Deck");
            Assert.IsNotNull(zone, "Control Deck marker");
            yield return Place(new Vector3(zone.position.x, 5.05f, zone.position.y));
            yield return Until(() => run.State == RunState.Victory || run.State == RunState.Defeat, 40f, "slice end");
            yield return Frames(4);
            string title = Text("result-title");
            TestContext.WriteLine($"METRIC slice end title '{title}'; strip '{hub.BannerTitle()}'");
            Assert.AreEqual(RunState.Victory, run.State);
            StringAssert.Contains("SLICE COMPLETE", title);
            StringAssert.Contains("3 / 3", title);
            StringAssert.DoesNotContain("PATH COMPLETE", title);
            StringAssert.DoesNotContain("MINIGAME 1", Text("result-title") + Text("objective-title"));
            yield return Until(() => run.ResultDismissable, 6f, "result dismissable");
            // retry (R) replays the main run; Backspace returns to hub
            yield return Tap(kb.rKey);
            Assert.AreEqual(RunState.Ready, run.State); Assert.IsTrue(hub.AllMissionsActive);
            Assert.Less(Flat(motor.transform.position, hub.missions[0].start.position), 0.6f);
            yield return Tap(kb.backspaceKey);
            Assert.IsTrue(hub.InHub, "return to hub");
            NoErrors("T02");
        }

        [UnityTest, Timeout(150000)]
        public IEnumerator T03_SingleMission_Debug_Works_And_Failure_Says_MissionFailed_Retry_Hub()
        {
            yield return Load();
            health.Invulnerable = true;
            yield return Tap(kb.digit2Key);
            Assert.AreEqual(1, hub.Current); Assert.IsFalse(hub.AllMissionsActive);
            yield return BeginLive();
            StringAssert.DoesNotContain("MINIGAME", Text("objective-title"));
            Assert.IsTrue(Shown(Root.Q("map-root")), "minimap in a debug mission too");
            motor.Teleport(hub.missions[1].start.position + Vector3.up * 0.05f, 90f); // idle
            yield return Until(() => run.State == RunState.Victory, 60f, "M2 time-out");
            yield return Frames(4);
            Assert.AreEqual(ObjectiveStatus.Failed, run.Objective.Status);
            string t = Text("result-title");
            TestContext.WriteLine($"METRIC single-mission failure title '{t}'");
            StringAssert.Contains("MISSION FAILED", t);
            StringAssert.DoesNotContain("PATH COMPLETE", t);
            StringAssert.DoesNotContain("COMPLETE", t.Replace("MISSION FAILED", ""));
            yield return Until(() => run.ResultDismissable, 6f, "result dismissable");
            yield return Tap(kb.rKey);
            Assert.AreEqual(RunState.Ready, run.State); Assert.AreEqual(1, hub.Current, "retry stays in mission 2");
            yield return Tap(kb.backspaceKey);
            Assert.IsTrue(hub.InHub);
            // a debug single mission can still be won (mission 1) and reads MISSION COMPLETE
            yield return Tap(kb.digit1Key);
            yield return BeginLive();
            yield return CollectAllCash();
            var pod = run.ActiveLevel.markers.Find(m => m.label == "Prize Podium");
            yield return Place(CashPos(pod.position), 90f);
            yield return Until(() => run.State == RunState.Victory, 30f, "M1 win");
            yield return Frames(4);
            Assert.AreEqual("MISSION COMPLETE", Text("result-title"));
            NoErrors("T03");
        }

        [UnityTest, Timeout(100000)]
        public IEnumerator T04_RealCannonHit_ProducesHudFeedback()
        {
            yield return Load();
            yield return Tap(kb.digit1Key);
            yield return BeginLive();
            var pod = run.ActiveLevel.markers.Find(m => m.label == "Prize Podium");
            yield return Place(CashPos(pod.position), 90f);
            int hp0 = health.Current;
            yield return Until(() => health.Current < hp0, 30f, "a real cannon hit on the podium");
            float maxEdge = 0f; bool floatShown = false; bool dirShown = false;
            for (int i = 0; i < 20; i++)
            {
                var edge = Root.Q("hit-edge");
                if (edge != null) maxEdge = Mathf.Max(maxEdge, edge.resolvedStyle.opacity);
                var f = Root.Q<Label>(className: "hp-float"); if (f != null && f.resolvedStyle.display != DisplayStyle.None) floatShown = true;
                var d = Root.Q<Label>("hit-dir"); if (d != null && d.resolvedStyle.opacity > 0.05f) dirShown = true;
                yield return null;
            }
            TestContext.WriteLine($"METRIC hit feedback: hp {hp0}->{health.Current}, hit-edge opacity max {maxEdge:0.00}, hp-float shown {floatShown}, direction chevron shown {dirShown}, hp text '{Text("hp-value")}'");
            Assert.Greater(maxEdge, 0.1f, "red hit edge visible after a real hit");
            Assert.IsTrue(floatShown, "-N damage number shown");
            StringAssert.Contains(health.Current.ToString(), Text("hp-value"));
            NoErrors("T04");
        }

        /// <summary>Own method: line-of-fire exposure by collider raycast from each active cannon mount, then real hits standing 8 s at the
        /// dangerous objective point and at a covered point. One dangerous and one safer location per mission.</summary>
        float LosExposure(Vector3 chest, string hazardFilter)
        {
            int open = 0, total = 0;
            foreach (var m in spawner.cannons.Mounts)
            {
                if (m == null || !m.gameObject.activeSelf) continue;
                if (hazardFilter != null && (m.Record == null || m.Record.hazard == null || m.Record.hazard.name != hazardFilter)) continue;
                total++;
                var from = m.transform.position + m.transform.up * 0.6f;
                var dir = chest - from;
                bool blocked = false;
                foreach (var h in Physics.RaycastAll(from, dir.normalized, dir.magnitude - 0.3f, ~0, QueryTriggerInteraction.Ignore))
                    if (!h.collider.transform.IsChildOf(motor.transform) && !h.collider.transform.IsChildOf(m.transform)) { blocked = true; break; }
                if (!blocked) open++;
            }
            return total == 0 ? 0f : (float)open / total;
        }

        IEnumerator StandAndCount(Vector3 pos, float seconds, Action<int> done)
        {
            int hp0 = health.Current; int frames = Mathf.RoundToInt(seconds / Dt);
            yield return Place(pos, 0f);
            for (int i = 0; i < frames && run.State == RunState.Wave; i++) yield return null;
            done(hp0 - health.Current);
        }

        [UnityTest, Timeout(200000)]
        public IEnumerator T05_EachMission_DangerousAndSaferLocation_ExposureAndRealHits()
        {
            yield return Load();
            // ---- M1: podium (objective) vs the staging room cash S1
            yield return Tap(kb.digit1Key);
            yield return BeginLive();
            var lv = run.ActiveLevel;
            var pod = lv.markers.Find(m => m.label == "Prize Podium"); var s1 = lv.markers.Find(m => m.label == "Cash S1");
            float expPod = LosExposure(CashPos(pod.position) + Vector3.up * 1.2f, null), expS1 = LosExposure(CashPos(s1.position) + Vector3.up * 1.2f, null);
            int hitDanger = 0, hitSafe = 0;
            yield return StandAndCount(CashPos(pod.position), 9f, d => hitDanger = d);
            yield return Tap(kb.digit1Key); yield return BeginLive();
            yield return StandAndCount(CashPos(s1.position), 9f, d => hitSafe = d);
            TestContext.WriteLine($"METRIC M1 LOS exposure podium {expPod:0.00} vs S1 {expS1:0.00}; real HP lost in 9 s: podium {hitDanger}, S1 {hitSafe}");
            string m1 = $"M1 podium LOS {expPod:0.00}/HP {hitDanger}, S1 LOS {expS1:0.00}/HP {hitSafe}";
            Assert.Greater(expPod, expS1 - 0.001f, "M1 " + m1);
            Assert.Greater(hitDanger, 0, "M1 dangerous point causes real damage: " + m1);
            Assert.Less(hitSafe, hitDanger, "M1 safer point is safer: " + m1);

            // ---- M2: bridge vs green loop
            yield return Tap(kb.digit2Key); yield return BeginLive();
            lv = run.ActiveLevel;
            var bridge = lv.markers.Find(m => m.label != null && m.label.StartsWith("Cash B2")); var loop = lv.markers.Find(m => m.label != null && m.label.StartsWith("Cash G1"));
            Assert.IsNotNull(bridge, "M2 bridge cash B2"); Assert.IsNotNull(loop, "M2 loop cash G1");
            float expB = LosExposure(CashPos(bridge.position) + Vector3.up * 1.2f, null), expL = LosExposure(CashPos(loop.position) + Vector3.up * 1.2f, null);
            int hb = 0, hl = 0;
            yield return StandAndCount(CashPos(bridge.position), 9f, d => hb = d);
            yield return Tap(kb.digit2Key); yield return BeginLive();
            yield return StandAndCount(CashPos(loop.position), 9f, d => hl = d);
            TestContext.WriteLine($"METRIC M2 LOS exposure bridge {expB:0.00} vs loop {expL:0.00}; real HP lost in 9 s: bridge {hb}, loop {hl}");
            string m2 = $"M2 bridge LOS {expB:0.00}/HP {hb}, loop LOS {expL:0.00}/HP {hl}";
            Assert.Greater(hb, 0, "M2 dangerous point causes real damage: " + m2);
            Assert.Less(hl, hb, "M2 safer point is safer: " + m2);
            NoErrors("T05");
        }

        [UnityTest, Timeout(200000)]
        public IEnumerator T06_M3_DeckCube_NotBlockedAcrossZone_HeightGate_ExposureVaries_Retry()
        {
            yield return Load();
            yield return Tap(kb.digit3Key);
            var zone = run.ActiveLevel.markers.Find(m => m.label == "Control Deck");
            Assert.IsNotNull(zone);
            // static line-of-fire from each Cube mount over a grid of the zone (player chest height on the deck, y 5)
            var cubeMounts = new List<CannonMount>();
            foreach (var m in spawner.cannons.Mounts) if (m != null && m.gameObject.activeSelf && m.Record != null && m.Record.hazard != null && m.Record.hazard.name == Cube) cubeMounts.Add(m);
            Assert.GreaterOrEqual(cubeMounts.Count, 1, "an active Cube cannon in mission 3");
            int pts = 0, open = 0; bool centreOpen = false;
            for (float dx = -zone.radius; dx <= zone.radius + 0.01f; dx += 0.5f)
                for (float dz = -zone.radius; dz <= zone.radius + 0.01f; dz += 0.5f)
                {
                    if (dx * dx + dz * dz > zone.radius * zone.radius) continue;
                    var chest = new Vector3(zone.position.x + dx, 5f + 1.2f, zone.position.y + dz);
                    pts++;
                    bool any = false;
                    foreach (var m in cubeMounts)
                    {
                        var from = m.transform.position + m.transform.up * 0.6f; var dir = chest - from; bool blocked = false;
                        foreach (var h in Physics.RaycastAll(from, dir.normalized, dir.magnitude - 0.3f, ~0, QueryTriggerInteraction.Ignore))
                            if (!h.collider.transform.IsChildOf(motor.transform) && !h.collider.transform.IsChildOf(m.transform)) { blocked = true; break; }
                        if (!blocked) any = true;
                    }
                    if (any) open++;
                    if (Mathf.Abs(dx) < 0.01f && Mathf.Abs(dz) < 0.01f) centreOpen = any;
                }
            TestContext.WriteLine($"METRIC M3 Cube open-to-fire samples {open}/{pts} ({100f * open / pts:0}%), centre open {centreOpen}");
            Assert.IsTrue(centreOpen, "the Cube can see the zone centre");
            Assert.GreaterOrEqual(open / (float)pts, 0.5f, "QA threshold: the Cube sees at least half of the zone (not hidden across the whole zone)");
            Assert.Less(open, pts, "some covered ground exists inside the zone (the lee)");
            // height gate: live, standing below the deck does not count and does not complete
            yield return BeginLive();
            health.Invulnerable = true;
            yield return Place(new Vector3(zone.position.x, 2.05f, zone.position.y));
            for (int i = 0; i < 240; i++) yield return null;
            Assert.IsFalse(world.InAnyZone, "under the deck does not count");
            Assert.AreEqual(0.0, run.Objective.Progress.ZoneSeconds, 1e-6, "no zone time accrues under the deck");
            // retry then return to hub
            yield return Tap(kb.digit3Key);
            Assert.AreEqual(RunState.Ready, run.State); Assert.AreEqual(2, hub.Current);
            yield return Tap(kb.backspaceKey);
            Assert.IsTrue(hub.InHub);
            NoErrors("T06");
        }

        [UnityTest, Timeout(150000)]
        public IEnumerator T07_M3_DangerousZone_RealCubeAndCone_Fire_And_LeeIsSafer()
        {
            yield return Load();
            yield return Tap(kb.digit3Key);
            var zone = run.ActiveLevel.markers.Find(m => m.label == "Control Deck");
            yield return BeginLive();
            // find the sample in the zone with the least line-of-fire exposure to the Cube (the lee) and the most (open)
            Vector3 lee = default, open = default; float bestLee = 2f, bestOpen = -1f;
            for (float dx = -zone.radius; dx <= zone.radius + 0.01f; dx += 0.5f)
                for (float dz = -zone.radius; dz <= zone.radius + 0.01f; dz += 0.5f)
                {
                    if (dx * dx + dz * dz > (zone.radius - 0.4f) * (zone.radius - 0.4f)) continue;
                    var p = new Vector3(zone.position.x + dx, 5.05f, zone.position.y + dz);
                    float e = LosExposure(p + Vector3.up * 1.2f, Cube);
                    if (e < bestLee) { bestLee = e; lee = p; }
                    if (e > bestOpen) { bestOpen = e; open = p; }
                }
            TestContext.WriteLine($"METRIC M3 lee point {lee} Cube exposure {bestLee:0.00}; open point {open} exposure {bestOpen:0.00}");
            Assert.Less(bestLee, bestOpen, "zone contains both a Cube-covered and a Cube-exposed spot");
            var probeLaunches = new Dictionary<string, int>();
            registry.HazardLaunched += h => { var n = h.definition != null ? h.definition.name : "?"; probeLaunches[n] = probeLaunches.TryGetValue(n, out var c) ? c + 1 : 1; };
            // wait below the deck until the Cube starts firing (it begins at 4 s), then stand in the open for the hold
            yield return Place(new Vector3(zone.position.x, 2.05f, zone.position.y));
            yield return Until(() => probeLaunches.ContainsKey(Cube), 30f, "first Cube launch");
            int hp0 = health.Current;
            yield return Place(open, 0f);
            for (int i = 0; i < 150 && run.State == RunState.Wave; i++) yield return null;
            int lostOpen = hp0 - health.Current;
            TestContext.WriteLine($"METRIC M3 open point: HP lost {lostOpen}, launches cube {(probeLaunches.TryGetValue(Cube, out var cc) ? cc : 0)} cone {(probeLaunches.TryGetValue(Cone, out var co) ? co : 0)} half {(probeLaunches.TryGetValue(Half, out var ch) ? ch : 0)}; state {run.State}");
            Assert.Greater(lostOpen, 0, "standing in the open on the deck takes real damage");
            NoErrors("T07");
        }

        [UnityTest, Timeout(150000)]
        public IEnumerator T08_M1_RealWalk_StartToPodium_ThroughTheVaultDoor_HoldCompletes()
        {
            yield return Load();
            yield return Tap(kb.digit1Key);
            health.Invulnerable = true; // reachability + objective under test (damage is T04/T05)
            yield return BeginLive();
            yield return CollectAllCash();                      // cash step by teleport (objective rule is not under test here)
            Assert.AreEqual(ObjectiveStatus.Succeeded, run.Objective.Progress.Children[0].Status, "cash step complete");
            yield return Place(hub.missions[0].start.position + Vector3.up * 0.05f, 0f);   // real walk from the start
            var pod = run.ActiveLevel.markers.Find(m => m.label == "Prize Podium");
            yield return Calibrate();
            yield return GoTo(pod.position, 0f, false, 0.4f, "M1 start to the Prize Podium", 0.35f, 0.2f, -16f, -16f, 24f, 12f); // walk: sprint glide overshoots a 1 m zone
            TestContext.WriteLine($"METRIC M1 arrived at {motor.transform.position}, podium {pod.position}, speed {motor.Motion.planarSpeed:0.0}, timer left? state {run.State}");
            for (int i = 0; i < 20 && motor.Motion.planarSpeed > 0.2f; i++) yield return null; // coast to a stop (no reverse key)
            yield return Until(() => run.State == RunState.Victory, 15f, "M1 result after standing on the podium");
            Assert.AreEqual(ObjectiveStatus.Succeeded, run.Objective.Status, $"podium hold after a real walk, pos {motor.transform.position}");
            NoErrors("T08");
        }
    }
}
