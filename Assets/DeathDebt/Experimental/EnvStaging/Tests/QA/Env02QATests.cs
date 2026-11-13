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
using UnityEditor;
using UnityEditor.SceneManagement;
#endif

namespace DeathDebt.Experimental.Tests
{
    /// <summary>
    /// TNC-ENV-02 independent QA (QA-owned; derived from HCD_Authorization_TNC-ENV-02 section 11, not from the Engineering tests).
    /// Player-side checks: real keyboard (1/2/3, E, Backspace, Space, R, W, Shift) and real mouse-look steering through
    /// InputTestFixture; the real motor walks the routes (a grid path search over the scene's own colliders supplies the
    /// waypoints, so routes are not hand-fitted to the implementation). Fixed time step 1/30 s. Every Unity error fails the test.
    /// </summary>
    [Category("Env02QA")]
    public class Env02QATests : InputTestFixture
    {
        const string ScenePath = "Assets/DeathDebt/Scenes/Experimental Scenes/TNC_ENV01_StagingSlice.unity";
        const float Dt = 1f / 30f;
        const string Cube = "CannonCubeHazard", Half = "CannonHalfMoonHazard", Cone = "CannonConeHazard";

        Keyboard kb; Mouse mouse;
        MissionHub hub; RunStateMachine run; HazardRegistry registry; HazardSpawner spawner; PlayerHealth health;
        FirstPersonPlayerMotor motor; ObjectiveWorld world; ObjectiveBeaconDriver beacons; WarnProbe probe;
        readonly List<string> errors = new List<string>();

        /// <summary>Polls warnings every frame and records launches / blocks, to prove "warning precedes projectile".</summary>
        class WarnProbe : MonoBehaviour
        {
            public HazardRegistry reg;
            public Dictionary<string, int> warnFirst = new Dictionary<string, int>();
            public Dictionary<string, int> launchFirst = new Dictionary<string, int>();
            public Dictionary<string, int> launches = new Dictionary<string, int>();
            public int blocked, totalLaunches;
            public void Init(HazardRegistry r) { reg = r; r.HazardLaunched += OnLaunch; r.HazardBlocked += h => blocked++; }
            public void Reset() { warnFirst.Clear(); launchFirst.Clear(); launches.Clear(); blocked = 0; totalLaunches = 0; }
            void Update()
            {
                if (reg == null) return;
                foreach (var w in reg.ActiveWarnings)
                {
                    string n = w != null && w.Definition != null ? w.Definition.name : "?";
                    if (!warnFirst.ContainsKey(n)) warnFirst[n] = Time.frameCount;
                }
            }
            void OnLaunch(Hazard h)
            {
                string n = h.definition != null ? h.definition.name : "?";
                if (!launchFirst.ContainsKey(n)) launchFirst[n] = Time.frameCount;
                launches[n] = launches.TryGetValue(n, out var c) ? c + 1 : 1;
                totalLaunches++;
            }
            public int Launches(string n) => launches.TryGetValue(n, out var c) ? c : 0;
            public bool WarningPrecedesFirstLaunch(string n) => warnFirst.TryGetValue(n, out var w) && launchFirst.TryGetValue(n, out var l) && w < l;
        }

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

        IEnumerator Load()
        {
#if UNITY_EDITOR
            LogAssert.ignoreFailingMessages = true; // OnLog still fails the test on any error
            Time.captureDeltaTime = Dt;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            hub = UnityEngine.Object.FindFirstObjectByType<MissionHub>();
            Assert.IsNotNull(hub, "MissionHub in scene");
            var root = GameObject.Find("TNC_SandboxObjectives");
            Assert.IsNotNull(root, "TNC_SandboxObjectives");
            run = root.GetComponentInChildren<RunStateMachine>(true);
            registry = root.GetComponentInChildren<HazardRegistry>();
            spawner = root.GetComponentInChildren<HazardSpawner>();
            health = root.GetComponent<PlayerHealth>();
            motor = UnityEngine.Object.FindFirstObjectByType<FirstPersonPlayerMotor>();
            world = root.GetComponentInChildren<ObjectiveWorld>();
            beacons = UnityEngine.Object.FindFirstObjectByType<ObjectiveBeaconDriver>();
            probe = new GameObject("QAProbe").AddComponent<WarnProbe>();
            probe.Init(registry);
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
        static Vector2 V2(Vector3 v) => new Vector2(v.x, v.z);

        IEnumerator BeginLive()
        {
            Assert.AreEqual(RunState.Ready, run.State, "READY before Space");
            yield return Tap(kb.spaceKey);
            yield return Until(() => run.State == RunState.Wave, 20f, "Live");
        }

        int ActiveCannons() { int n = 0; foreach (var m in spawner.cannons.Mounts) if (m != null && m.gameObject.activeSelf) n++; return n; }

        HashSet<string> LevelHazardNames()
        {
            var s = new HashSet<string>();
            foreach (var c in run.ActiveLevel.cannons) if (c.enabled && c.hazard != null) s.Add(c.hazard.name);
            return s;
        }

        int EnabledLevelCannons() { int n = 0; foreach (var c in run.ActiveLevel.cannons) if (c.enabled) n++; return n; }

        Vector2 Marker(string label, out float radius)
        {
            foreach (var m in run.ActiveLevel.markers) if (m.label == label) { radius = m.radius; return new Vector2(m.position.x, m.position.y); }
            Assert.Fail("marker not found in the level: " + label);
            radius = 0; return default;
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

        /// <summary>Hold S until the player is (nearly) still: the motor glides about 2 m after W is released at sprint speed (Q04b evidence).</summary>
        IEnumerator Brake()
        {
            for (int i = 0; i < 30 && motor.Motion.planarSpeed > 0.3f; i++) { Press(kb.sKey); yield return null; }
            Release(kb.sKey);
            yield return Frames(2);
        }

        /// <summary>Walk straight (no path search) toward a point, e.g. up a ramp.</summary>
        IEnumerator Straight(Vector2 target, bool sprint, float tol, string what)
        {
            yield return Follow(new List<Vector2> { target }, sprint, tol, 600);
            Assert.AreEqual("", followInfo, $"[{what}] walk failed: {followInfo}");
        }

        // ------------------------------------------------------------------ tests

        [UnityTest, Timeout(60000)]
        public IEnumerator Q00_Scene_NoMissingScripts_NoErrors_HubIsTheStart()
        {
            yield return Load();
            int missing = 0, objects = 0;
#if UNITY_EDITOR
            foreach (var go in UnityEngine.Object.FindObjectsByType<GameObject>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                objects++;
                missing += GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(go);
            }
#endif
            TestContext.WriteLine($"scene objects checked (incl. inactive): {objects}, missing-script components: {missing}");
            Assert.AreEqual(0, missing, "missing-script components in the loaded scene");
            Assert.IsTrue(hub.InHub, "scene opens in the hub");
            Assert.AreEqual(3, hub.missions.Length, "three missions configured");
            foreach (var m in hub.missions)
            {
                Assert.IsNotNull(m.path, m.missionName + " path"); Assert.IsNotNull(m.start, m.missionName + " start");
                Assert.IsNotNull(m.stationPad, m.missionName + " pad"); Assert.AreEqual(1, m.path.minigames.Count, m.missionName + " is a one-level path");
            }
            yield return Frames(30);
            NoErrors("Q00");
        }

        [UnityTest, Timeout(90000)]
        public IEnumerator Q01_Hub_SpaceAndClickDoNotStartARun()
        {
            yield return Load();
            Assert.IsTrue(hub.InHub);
            Assert.IsFalse(run.enabled, "run component is off in the hub");
            Assert.AreEqual(0, spawner.cannons.Mounts.Count, "no cannons in the hub");
            Assert.AreEqual(0, registry.CountLive());
            Assert.AreEqual(100, health.Current);
            yield return Tap(kb.spaceKey);
            Press(mouse.leftButton); yield return null; Release(mouse.leftButton); yield return Frames(2);
            yield return Tap(kb.enterKey);
            yield return Frames(90);
            Assert.AreNotEqual(RunState.Wave, run.State, "Space/click/Enter in the hub must not start a run");
            Assert.AreNotEqual(RunState.Intro, run.State, "no intro in the hub");
            Assert.IsTrue(hub.InHub, "still in the hub");
            Assert.AreEqual(0, registry.CountLive(), "no hazards in the hub");
            Assert.AreEqual(0, world.ItemCount + world.ZoneCount, "no objective objects in the hub");
            foreach (var m in hub.missions) foreach (var g in m.showWhileActive) Assert.IsFalse(g.activeSelf, "no mission guidance in the hub: " + g.name);
            NoErrors("Q01");
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator Q02_EnterEachMission_ByNumberKey_AndByStationPadPlusE_AndReturnToHub()
        {
            yield return Load();
            var keys = new[] { kb.digit1Key, kb.digit2Key, kb.digit3Key };
            for (int i = 0; i < 3; i++)
            {
                var m = hub.missions[i];
                // by number key from the hub
                yield return Tap(keys[i]);
                Assert.AreEqual(i, hub.Current, $"key {i + 1} enters mission {i + 1}");
                Assert.AreEqual(RunState.Ready, run.State); Assert.IsTrue(run.enabled);
                Assert.Less(Flat(motor.transform.position, m.start.position), 0.6f, "at the mission start");
                Assert.AreEqual(EnabledLevelCannons(), ActiveCannons(), $"only mission {i + 1}'s cannons exist");
                Assert.AreEqual(100, health.Current);
                for (int j = 0; j < 3; j++) foreach (var g in hub.missions[j].showWhileActive) Assert.AreEqual(i == j, g.activeSelf, $"guidance of mission {j + 1} while in {i + 1}");
                StringAssert.Contains(m.missionName.ToUpperInvariant(), hub.BannerTitle());
                // back to the hub
                yield return Tap(kb.backspaceKey);
                Assert.IsTrue(hub.InHub, "Backspace returns to the hub");
                Assert.IsFalse(run.enabled); Assert.AreEqual(0, spawner.cannons.Mounts.Count);
                Assert.Less(Flat(motor.transform.position, hub.hubSpawn.position), 0.6f, "player is back at the hub spawn");
                // by station pad + E
                motor.Teleport(m.stationPad.position + Vector3.up * 0.05f, 0f);
                yield return Frames(3);
                Assert.AreEqual(i, hub.StationUnderPlayer, $"standing on station {i + 1}");
                yield return Tap(kb.eKey);
                Assert.AreEqual(i, hub.Current, $"E on station {i + 1} enters mission {i + 1}");
                Assert.AreEqual(RunState.Ready, run.State);
                Assert.Less(Flat(motor.transform.position, m.start.position), 0.6f);
                yield return Tap(kb.backspaceKey);
                Assert.IsTrue(hub.InHub);
            }
            // E away from a pad does nothing
            motor.Teleport(hub.hubSpawn.position + new Vector3(0f, 0.05f, -2.0f), 0f);
            yield return Frames(3);
            if (hub.StationUnderPlayer < 0) { yield return Tap(kb.eKey); Assert.IsTrue(hub.InHub, "E off a pad stays in the hub"); }
            NoErrors("Q02");
        }

        [UnityTest, Timeout(150000)]
        public IEnumerator Q03_OnlySelectedMissionIsActive_SwitchClearsInFlightHazards_StateResets()
        {
            yield return Load();
            // M2 live, find a hazard in flight, change the mission to M1 mid-flight.
            yield return Tap(kb.digit2Key);
            Assert.AreEqual(EnabledLevelCannons(), ActiveCannons());
            yield return BeginLive();
            Assert.Greater(world.ItemCount, 0, "M2 collection tokens exist");
            var m2Hazards = LevelHazardNames();
            motor.Teleport(new Vector3(22f, 0.05f, 26f), 270f); // avenue, exposed to the Half-Moons
            bool caughtFlight = false; bool caughtWarning = false;
            float end = Time.realtimeSinceStartup + 30f;
            while (Time.realtimeSinceStartup < end && !caughtFlight)
            {
                if (registry.ActiveWarnings.Count > 0) caughtWarning = true;
                if (registry.ActiveHazards.Count > 0) { caughtFlight = true; break; }
                yield return null;
            }
            TestContext.WriteLine($"[switch] caught a projectile in flight: {caughtFlight}; saw a pending warning earlier: {caughtWarning}");
            Assert.IsTrue(caughtFlight || caughtWarning, "could not catch a hazard or warning in M2 to test the clear-on-switch");
            health.ApplyDamage(30, "qa");
            Assert.Less(health.Current, 100);
            // M2 -> M1 by key
            yield return Tap(kb.digit1Key);
            probe.Reset();
            Assert.AreEqual(0, registry.CountLive(), "no live hazards or warnings right after the switch");
            Assert.AreEqual(100, health.Current, "health restored by the switch");
            Assert.AreEqual(RunState.Ready, run.State);
            Assert.AreEqual(0, world.ItemCount + world.ZoneCount, "previous mission's objective objects removed");
            Assert.AreEqual(2, EnabledLevelCannons(), "M1 has two enabled cannons (Cube + Half-Moon vault watch; HCD TNC-ENV-03 order enabled C2) [QA-ENV03: expectation 1 -> 2, superseded by HCD order]");
            Assert.AreEqual(EnabledLevelCannons(), ActiveCannons(), "only M1's cannon exists");
            yield return Frames(150); // 5 s in READY: nothing may spawn from the previous mission's spawners
            Assert.AreEqual(0, probe.totalLaunches, "no hazards launched while waiting in READY after the switch");
            Assert.AreEqual(0, registry.CountLive());
            // M1 live: only the Cube family; no Half-Moon from M2
            yield return BeginLive();
            Assert.Greater(world.ItemCount, 0, "M1 tokens spawned");
            yield return Until(() => probe.Launches(Cube) >= 2, 20f, "two Cube launches in M1");
            // [QA-ENV03] Half-Moon assertion removed: M1 now legitimately fires its own Half-Moon (C2, HCD TNC-ENV-03 order). Stale M2 fire is still excluded via the Cone check and the per-level cannon count above.
            Assert.AreEqual(0, probe.Launches(Cone), "stale Cone fire in M1");
            // M1 -> M3: zone objective only, three families allowed
            health.ApplyDamage(20, "qa");
            yield return Tap(kb.digit3Key);
            Assert.AreEqual(100, health.Current); Assert.AreEqual(0, registry.CountLive());
            Assert.AreEqual(0, world.ItemCount + world.ZoneCount);
            Assert.AreEqual(3, ActiveCannons());
            yield return BeginLive();
            Assert.AreEqual(0, world.ItemCount, "M3 has no collection tokens");
            Assert.AreEqual(1, world.ZoneCount, "M3 has exactly one control zone");
            health.Invulnerable = true;
            yield return Until(() => probe.Launches(Cone) >= 1 && probe.Launches(Cube) >= 1 && probe.Launches(Half) >= 1, 40f, "all three M3 families to fire");
            // hub -> M2 -> everything fresh again
            yield return Tap(kb.backspaceKey);
            Assert.IsTrue(hub.InHub); Assert.AreEqual(0, registry.CountLive()); Assert.AreEqual(0, world.ItemCount + world.ZoneCount); Assert.AreEqual(0, spawner.cannons.Mounts.Count);
            NoErrors("Q03");
        }

        [UnityTest, Timeout(150000)]
        public IEnumerator Q04_M1_SafeRoute_RealWalk_CashThenPodium_BeaconsUpdate_Retry()
        {
            yield return Load();
            yield return Tap(kb.digit1Key);
            health.Invulnerable = true; // the damage test is Q05; here the route and the objective are under test
            yield return BeginLive();
            yield return Calibrate();
            int b0 = beacons.VisibleCount;
            TestContext.WriteLine($"[M1] beacons at start: {b0}");
            Assert.GreaterOrEqual(b0, 6, "cash beacons shown at the start");
            // the longer safe route behind the dividers: S1, S2, S3, then the podium
            foreach (var label in new[] { "Cash S1", "Cash S2", "Cash S3" })
            {
                var p = Marker(label, out float r);
                yield return GoTo(p, 0f, true, 0.5f, "M1 to " + label, 0.35f, 0.2f, -16f, -16f, 24f, 12f);
                if (label == "Cash S1") { yield return Frames(2); Assert.Less(beacons.VisibleCount, b0, "collecting a token removes its beacon"); }
            }
            yield return Until(() => run.Objective.Progress.Children[0].Status == ObjectiveStatus.Succeeded, 3f, "cash step complete after 3 real pickups");
            var pod = Marker("Prize Podium", out float pr);
            yield return GoTo(pod, 0f, false, 0.4f, "M1 to the Prize Podium", 0.35f, 0.2f, -16f, -16f, 24f, 12f);
            yield return Brake();
            {
                float endAt = Time.realtimeSinceStartup + 20f; int fr = 0;
                while (run.State != RunState.Victory && Time.realtimeSinceStartup < endAt)
                {
                    if (++fr % 45 == 0) TestContext.WriteLine($"[M1 diag] state {run.State} status {run.Objective.Status} step0 {run.Objective.Progress.Children[0].Status} step1 {run.Objective.Progress.Children[1].Status} inZone {world.InAnyZone} zoneSec {run.Objective.Progress.ZoneSeconds:0.00} zones {world.ZoneCount} items {world.ItemCount} pos {motor.transform.position} health {health.Current}");
                    yield return null;
                }
                Assert.AreEqual(RunState.Victory, run.State, $"M1 result after the podium walk: state {run.State}, status {run.Objective.Status}, inZone {world.InAnyZone}, zoneSec {run.Objective.Progress.ZoneSeconds:0.00}, pos {motor.transform.position}, zones {world.ZoneCount}");
            }
            Assert.AreEqual(ObjectiveStatus.Succeeded, run.Objective.Status, "M1 succeeded by walking the safe route");
            StringAssert.Contains("MISSION COMPLETE", hub.BannerTitle());
            yield return Until(() => run.ResultDismissable, 6f, "result dismissable");
            yield return Tap(kb.rKey);
            Assert.AreEqual(RunState.Ready, run.State, "R retries");
            Assert.AreEqual(0, hub.Current);
            Assert.AreEqual(0, world.ItemCount + world.ZoneCount, "objective objects cleared on retry");
            Assert.AreEqual(100, health.Current);
            Assert.Less(Flat(motor.transform.position, hub.missions[0].start.position), 0.6f);
            yield return BeginLive();
            Assert.Greater(world.ItemCount, 0, "tokens respawned on the retry");
            NoErrors("Q04");
        }

        /// <summary>Isolation of Q04 (named reason: captured failure): per-frame trace after the real walk reaches the podium.</summary>
        [UnityTest, Timeout(120000)]
        public IEnumerator Q04b_Isolate_M1_PodiumHold_AfterRealWalk_PositionTrace()
        {
            yield return Load();
            yield return Tap(kb.digit1Key);
            health.Invulnerable = true;
            yield return BeginLive();
            yield return Calibrate();
            probe.Reset();
            foreach (var label in new[] { "Cash S1", "Cash S2", "Cash S3" })
            {
                var p = Marker(label, out _);
                motor.Teleport(new Vector3(p.x, 0.05f, p.y), 0f);
                yield return Frames(4);
            }
            yield return Until(() => run.Objective.Progress.Children[0].Status == ObjectiveStatus.Succeeded, 3f, "cash step");
            var pod = Marker("Prize Podium", out float pr);
            yield return GoTo(pod, 0f, false, 0.4f, "M1 to the Prize Podium", 0.35f, 0.2f, -16f, -16f, 24f, 12f);
            yield return Brake();
            TestContext.WriteLine($"[Q04b] arrived {motor.transform.position}, podium marker {pod} r {pr}, inZone {world.InAnyZone}, hazards {registry.ActiveHazards.Count}, launches {probe.totalLaunches}");
            Vector3 last = motor.transform.position; int lastHp = health.Current;
            for (int f = 0; f < 150 && run.State == RunState.Wave; f++)
            {
                yield return null;
                var pos = motor.transform.position;
                if ((pos - last).sqrMagnitude > 0.0004f || health.Current != lastHp || f % 30 == 0)
                    TestContext.WriteLine($"[Q04b] f{f} pos {pos} speed {motor.Motion.planarSpeed:0.00} vel {motor.Velocity} inZone {world.InAnyZone} zoneSec {run.Objective.Progress.ZoneSeconds:0.00} liveHaz {registry.ActiveHazards.Count} warn {registry.ActiveWarnings.Count} launches {probe.totalLaunches} blocked {probe.blocked} hp {health.Current}");
                last = pos; lastHp = health.Current;
            }
            yield return Until(() => run.State != RunState.Wave, 10f, "result");
            Assert.AreEqual(ObjectiveStatus.Succeeded, run.Objective.Status, $"podium hold after a real walk: pos {motor.transform.position}");
            NoErrors("Q04b");
        }

        /// <summary>Control for Q04b: the same hold with the player placed on the podium centre (no walking).</summary>
        [UnityTest, Timeout(90000)]
        public IEnumerator Q04c_Control_M1_PodiumHold_PlacedOnCentre()
        {
            yield return Load();
            yield return Tap(kb.digit1Key);
            health.Invulnerable = true;
            yield return BeginLive();
            foreach (var label in new[] { "Cash S1", "Cash S2", "Cash S3" })
            {
                var p = Marker(label, out _);
                motor.Teleport(new Vector3(p.x, 0.05f, p.y), 0f);
                yield return Frames(4);
            }
            yield return Until(() => run.Objective.Progress.Children[0].Status == ObjectiveStatus.Succeeded, 3f, "cash step");
            var pod = Marker("Prize Podium", out _);
            motor.Teleport(new Vector3(pod.x, 0.05f, pod.y), 0f);
            Vector3 last = motor.transform.position;
            for (int f = 0; f < 150 && run.State == RunState.Wave; f++)
            {
                yield return null;
                var pos = motor.transform.position;
                if ((pos - last).sqrMagnitude > 0.0004f || f % 30 == 0) TestContext.WriteLine($"[Q04c] f{f} pos {pos} inZone {world.InAnyZone} zoneSec {run.Objective.Progress.ZoneSeconds:0.00} hp {health.Current}");
                last = pos;
            }
            yield return Until(() => run.State != RunState.Wave, 10f, "result");
            Assert.AreEqual(ObjectiveStatus.Succeeded, run.Objective.Status, $"podium hold on the centre: pos {motor.transform.position}");
            NoErrors("Q04c");
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator Q05_M1_Cover_Blocks_ExposedSpot_Damages_WarningFirst()
        {
            yield return Load();
            // exposed spot (token D3 is in the Cube's sight line): damage + warning-before-projectile
            yield return Tap(kb.digit1Key);
            yield return BeginLive();
            probe.Reset();
            var d3 = Marker("Cash D3", out _);
            motor.Teleport(new Vector3(d3.x, 0.05f, d3.y), 0f);
            yield return Until(() => health.Current < 100, 30f, "the Cube cannon to hit a player standing in its lane");
            int hpExposed = health.Current;
            Assert.IsTrue(probe.WarningPrecedesFirstLaunch(Cube), "a warning precedes the first Cube projectile");
            TestContext.WriteLine($"[M1] exposed spot: health {hpExposed} after first hit; launches {probe.Launches(Cube)}");
            // cover spot (token S1 behind a divider): shots launched, blocked by geometry, no damage
            yield return Tap(kb.digit1Key);
            yield return BeginLive();
            probe.Reset();
            var s1 = Marker("Cash S1", out _);
            motor.Teleport(new Vector3(s1.x, 0.05f, s1.y), 0f);
            yield return Until(() => probe.Launches(Cube) >= 4, 40f, "four Cube shots while the player is in cover");
            yield return Frames(45);
            Assert.AreEqual(100, health.Current, "no damage while standing behind the divider");
            Assert.Greater(probe.blocked, 0, "shots at the player in cover end on geometry");
            TestContext.WriteLine($"[M1] cover spot: launches {probe.Launches(Cube)}, blocked {probe.blocked}, health {health.Current}");
            NoErrors("Q05");
        }

        [UnityTest, Timeout(150000)]
        public IEnumerator Q06_M1_Failure_TimeOut_Retry_Or_ReturnToHub()
        {
            yield return Load();
            yield return Tap(kb.digit1Key);
            health.Invulnerable = true; // isolate the timer
            yield return BeginLive();
            motor.Teleport(hub.missions[0].start.position + Vector3.up * 0.05f, 90f);
            yield return Until(() => run.State == RunState.Victory, 80f, "M1 30 s time-out result");
            Assert.AreEqual(ObjectiveStatus.Failed, run.Objective.Status, "M1 fails on the timer");
            StringAssert.Contains("MISSION FAILED", hub.BannerTitle());
            yield return Until(() => run.ResultDismissable, 6f, "result dismissable");
            yield return Tap(kb.rKey);
            Assert.AreEqual(RunState.Ready, run.State); Assert.AreEqual(0, hub.Current); Assert.AreEqual(0, world.ItemCount + world.ZoneCount);
            // return to the hub from the READY of the retry
            yield return Tap(kb.backspaceKey);
            Assert.IsTrue(hub.InHub);
            NoErrors("Q06");
        }

        [UnityTest, Timeout(200000)]
        public IEnumerator Q07_M2_Sprint_ReachesTopSpeed_RealRoute_CollectionCompletes()
        {
            yield return Load();
            yield return Tap(kb.digit2Key);
            health.Invulnerable = true; // movement test; the Half-Moon test is Q08
            yield return BeginLive();
            yield return Calibrate();
            var start = hub.missions[1].start.position;
            // (a) the long straight: start sprint with W+Shift, east along the gate lane, speed before the first boost pad (x 30.5)
            motor.Teleport(start + Vector3.up * 0.05f, 90f);
            yield return Frames(3);
            Press(kb.leftShiftKey); Press(kb.wKey);
            float peak = 0f; int run8 = 0, best8 = 0; float x0 = motor.transform.position.x; float xAt = x0;
            var tr = new System.Text.StringBuilder();
            for (int f = 0; f < 60 && motor.transform.position.x < 30.0f; f++)
            {
                yield return null;
                float v = motor.Motion.planarSpeed; xAt = motor.transform.position.x;
                peak = Mathf.Max(peak, v);
                run8 = v >= 8.8f ? run8 + 1 : 0; best8 = Mathf.Max(best8, run8);
                tr.Append($"{v:0.0} ");
            }
            Release(kb.wKey); Release(kb.leftShiftKey);
            TestContext.WriteLine($"[M2] straight sprint start x {x0:0.0} -> {xAt:0.0}: peak {peak:0.00} m/s, longest run >= 8.8 m/s = {best8} frames ({best8 * Dt:0.00} s); trace {tr}");
            Assert.GreaterOrEqual(peak, 8.8f, "real W+Shift reaches the controller top speed (9 m/s) on the Long Run straight, before any boost pad");
            Assert.GreaterOrEqual(best8, 12, "top speed is held for at least 0.4 s on the straight");
            Assert.GreaterOrEqual(xAt - x0, 8.0f, "the straight is at least 8 m long before the first boost pad");
            yield return Frames(2);
            // (b) the real route: sprint through the tokens by path-finding + steering (real motor), no teleports
            motor.Teleport(start + Vector3.up * 0.05f, 90f);
            yield return Frames(3);
            speedTrace.Clear();
            var order = new[] { "Cash G1 Gate Lane", "Cash G2 Boost Gate", "Cash E1 East Lane", "Cash E2 East Corner", "Cash A1 Avenue East", "Cash A2 Avenue Mid" };
            foreach (var label in order)
            {
                var p = Marker(label, out _);
                yield return GoTo(p, 0f, true, 0.6f, "M2 to " + label, 0.4f, 0.2f, 12f, 6f, 46f, 33f);
                if (run.State != RunState.Wave) break; // already finished
            }
            float routePeak = 0f; foreach (var s in speedTrace) routePeak = Mathf.Max(routePeak, s.y);
            TestContext.WriteLine($"[M2] route peak speed {routePeak:0.00} m/s over {speedTrace.Count} steered frames");
            yield return Until(() => run.State == RunState.Victory, 8f, "M2 result");
            Assert.AreEqual(ObjectiveStatus.Succeeded, run.Objective.Status, "6 tokens collected by walking the loop");
            StringAssert.Contains("MISSION COMPLETE", hub.BannerTitle());
            yield return Until(() => run.ResultDismissable, 6f, "result dismissable");
            yield return Tap(kb.rKey);
            Assert.AreEqual(RunState.Ready, run.State); Assert.AreEqual(1, hub.Current); Assert.AreEqual(0, world.ItemCount);
            NoErrors("Q07");
        }

        [UnityTest, Timeout(150000)]
        public IEnumerator Q08_M2_HalfMoon_WarningPrecedesRealProjectile_Hit_DefeatAndRetry()
        {
            yield return Load();
            yield return Tap(kb.digit2Key);
            yield return BeginLive();
            probe.Reset();
            motor.Teleport(new Vector3(22f, 0.05f, 26f), 270f); // avenue
            int hp0 = health.Current;
            yield return Until(() => health.Current < hp0, 40f, "a Half-Moon projectile to hit the player on the avenue");
            Assert.Greater(probe.Launches(Half), 0, "Half-Moon projectiles launched");
            Assert.IsTrue(probe.WarningPrecedesFirstLaunch(Half), "a Half-Moon warning is shown before the first projectile launches");
            TestContext.WriteLine($"[M2] Half-Moon: warning frame {probe.warnFirst[Half]}, first launch frame {probe.launchFirst[Half]}, hit -> health {health.Current}");
            // defeat and retry
            health.ApplyDamage(1000, "qa");
            yield return Until(() => run.State == RunState.Defeat, 5f, "defeat");
            StringAssert.Contains("ELIMINATED", hub.BannerTitle());
            yield return Until(() => run.ResultDismissable, 6f, "result dismissable");
            yield return Tap(kb.rKey);
            Assert.AreEqual(RunState.Ready, run.State); Assert.AreEqual(100, health.Current); Assert.AreEqual(1, hub.Current);
            Assert.AreEqual(0, registry.CountLive()); Assert.AreEqual(0, world.ItemCount + world.ZoneCount);
            Assert.Less(Flat(motor.transform.position, hub.missions[1].start.position), 0.6f);
            yield return BeginLive();
            Assert.Greater(world.ItemCount, 0, "M2 tokens respawn after the retry");
            NoErrors("Q08");
        }

        [UnityTest, Timeout(200000)]
        public IEnumerator Q09_M3_ElevatedShortcut_RealWalk_AreaControlCompletes_UnderDeckDoesNotCount()
        {
            yield return Load();
            yield return Tap(kb.digit3Key);
            health.Invulnerable = true; // route + objective under test (Q11 covers damage/defeat)
            yield return BeginLive();
            yield return Calibrate();
            var zone = Marker("Control Deck", out float zr);
            // standing right under the zone (interior floor y2) must not count
            motor.Teleport(new Vector3(zone.x, 2.05f, zone.y), 0f);
            yield return Frames(90);
            Assert.IsFalse(world.InAnyZone, "under the deck does not count as being in the Control Deck zone");
            Assert.AreEqual(0.0, run.Objective.Progress.ZoneSeconds, 1e-6, "no zone time accrued under the deck");
            // the exposed shortcut: gantry ramp from the start
            motor.Teleport(hub.missions[2].start.position + Vector3.up * 0.05f, hub.missions[2].start.eulerAngles.y);
            yield return Frames(3);
            yield return GoTo(new Vector2(13f, 22.2f), 0f, true, 0.35f, "M3 start to the gantry foot", 0.35f, 0.1f, 2f, 8f, 26f, 28f);
            yield return Straight(new Vector2(13f, 15.7f), true, 0.3f, "M3 up the gantry ramp");
            TestContext.WriteLine($"[M3] after the gantry: {motor.transform.position}");
            Assert.Greater(motor.transform.position.y, 4.7f, "the gantry ramp reaches the elevated balcony (y 5)");
            yield return GoTo(zone + new Vector2(0f, 0.5f), 5.0f, false, 0.5f, "M3 balcony to the Control Deck", 0.33f, 0.1f, 8f, 6f, 20f, 19f);
            Assert.Greater(motor.transform.position.y, 4.7f, "player is on the deck");
            Assert.IsTrue(world.InAnyZone, "on the deck the zone counts");
            yield return Until(() => run.State == RunState.Victory, 20f, "M3 result (6 s hold)");
            Assert.AreEqual(ObjectiveStatus.Succeeded, run.Objective.Status, "Area Control succeeded on the deck");
            StringAssert.Contains("MISSION COMPLETE", hub.BannerTitle());
            NoErrors("Q09");
        }

        [UnityTest, Timeout(200000)]
        public IEnumerator Q10_M3_SafeRoute_RealWalk_East_Ramp_Interior_West_Ramp_Deck()
        {
            yield return Load();
            yield return Tap(kb.digit3Key);   // READY: no hazards, real motor
            yield return Calibrate();
            var zone = Marker("Control Deck", out _);
            // stage 1: ground, start -> east ramp base, then up ramp 18 into the interior (y 2)
            yield return GoTo(new Vector2(19.7f, 12f), 0f, false, 0.4f, "M3 safe 1: start to the east ramp base", 0.35f, 0.1f, 6f, 6f, 24f, 28f);
            yield return Straight(new Vector2(15.4f, 12f), false, 0.3f, "M3 safe 2: up the east ramp");
            Assert.Greater(motor.transform.position.y, 1.8f, "east ramp reaches the interior floor");
            // stage 3: interior -> west door -> plinth -> west ramp base (y 2)
            yield return GoTo(new Vector2(6.5f, 9f), 2.0f, false, 0.4f, "M3 safe 3: interior to the west ramp base", 0.35f, 0.1f, 3f, 4f, 19f, 17f);
            yield return Straight(new Vector2(9.6f, 9f), false, 0.3f, "M3 safe 4: up the west ramp");
            TestContext.WriteLine($"[M3] after the west ramp: {motor.transform.position}");
            Assert.Greater(motor.transform.position.y, 4.7f, "west ramp reaches the deck level");
            yield return GoTo(zone + new Vector2(0f, 0.5f), 5.0f, false, 0.5f, "M3 safe 5: ramp top to the Control Deck", 0.33f, 0.1f, 8f, 6f, 20f, 19f);
            Assert.Greater(motor.transform.position.y, 4.7f);
            NoErrors("Q10");
        }

        [UnityTest, Timeout(250000)]
        public IEnumerator Q11_M3_ConeFiresWithWarning_UnderDeckFailsFullTimer_Retry_Defeat_Retry()
        {
            yield return Load();
            yield return Tap(kb.digit3Key);
            health.Invulnerable = true;
            yield return BeginLive();
            probe.Reset();
            var zone = Marker("Control Deck", out _);
            motor.Teleport(new Vector3(zone.x, 2.05f, zone.y), 0f); // under the deck for the whole timer
            yield return Until(() => run.State == RunState.Victory, 100f, "M3 timer expiry with the player under the deck");
            Assert.AreEqual(ObjectiveStatus.Failed, run.Objective.Status, "standing under the deck for the whole mission fails Area Control");
            Assert.AreEqual(0.0, run.Objective.Progress.ZoneSeconds, 1e-6);
            StringAssert.Contains("MISSION FAILED", hub.BannerTitle());
            Assert.Greater(probe.Launches(Cone), 0, "the elevated Cone cannon fired");
            Assert.IsTrue(probe.WarningPrecedesFirstLaunch(Cone), "a Cone warning is shown before the first Cone projectile");
            TestContext.WriteLine($"[M3] launches: cone {probe.Launches(Cone)}, cube {probe.Launches(Cube)}, halfmoon {probe.Launches(Half)}; cone warning frame {probe.warnFirst[Cone]} < launch {probe.launchFirst[Cone]}");
            yield return Until(() => run.ResultDismissable, 6f, "result dismissable");
            yield return Tap(kb.rKey);
            Assert.AreEqual(RunState.Ready, run.State); Assert.AreEqual(2, hub.Current); Assert.AreEqual(100, health.Current);
            Assert.AreEqual(0, registry.CountLive()); Assert.AreEqual(0, world.ItemCount + world.ZoneCount);
            // defeat and retry
            health.Invulnerable = false;
            yield return BeginLive();
            health.ApplyDamage(1000, "qa");
            yield return Until(() => run.State == RunState.Defeat, 5f, "defeat");
            StringAssert.Contains("ELIMINATED", hub.BannerTitle());
            yield return Until(() => run.ResultDismissable, 6f, "result dismissable");
            yield return Tap(kb.rKey);
            Assert.AreEqual(RunState.Ready, run.State); Assert.AreEqual(100, health.Current); Assert.AreEqual(2, hub.Current);
            Assert.AreEqual(0, registry.CountLive());
            NoErrors("Q11");
        }
    }
}
