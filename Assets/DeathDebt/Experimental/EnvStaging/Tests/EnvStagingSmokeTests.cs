using System;
using System.Collections;
using System.Collections.Generic;
using DeathDebt.Core.Objectives;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
#endif

namespace DeathDebt.Experimental.Tests
{
    /// <summary>
    /// TNC-ENV-01 Engineering L1 smoke (not the independent QA suite). Loads the staging slice scene
    /// (TNC_ENV01_StagingSlice) and checks:
    ///  - EnvGeometry: hazard vs level geometry with the real player, on a test platform 60 m up (no slice geometry there):
    ///    cover blocks every family with no damage, an open path hits exactly once, geometry off = legacy pass-through,
    ///    a thin wall stops a fast shot, a player flush behind a thin wall takes nothing, a muzzle inside cover is smothered,
    ///    the firing cannon's own collider and HazardPassThrough decor never block.
    ///  - EnvSlice: the real encounter through the run stack: telegraph before launch, muzzle origin and aim, an exposed player
    ///    is hit once with feedback, cover and the divider block, the objective completes, failure on time-out, retry cleans up.
    /// Each test is bounded (Timeout) and runs with a fixed capture delta so game time advances quickly (QA-003).
    /// </summary>
    public class EnvStagingSmokeTests
    {
        public const string ScenePath = "Assets/DeathDebt/Scenes/Experimental Scenes/TNC_ENV01_StagingSlice.unity";
        public const string GeometryCategory = "EnvGeometry";
        public const string SliceCategory = "EnvSlice";
        const string HazardDir = "Assets/DeathDebt/Settings/CannonHazards/";

        RunStateMachine run;
        HazardRegistry registry;
        HazardSpawner spawner;
        PlayerHealth health;
        FirstPersonPlayerMotor motor;
        HitFlinchPresenter flinch;
        HazardBlockedPuff puff;
        readonly List<string> unexpectedErrors = new List<string>();
        readonly List<GameObject> temp = new List<GameObject>();
        int hits;

        [SetUp]
        public void SetUp()
        {
            unexpectedErrors.Clear();
            temp.Clear();
            hits = 0;
            Application.logMessageReceived += OnLog;
        }

        [TearDown]
        public void TearDown()
        {
            Application.logMessageReceived -= OnLog;
            Time.captureDeltaTime = 0f;
            foreach (var g in temp) if (g != null) UnityEngine.Object.Destroy(g);
        }

        void OnLog(string message, string stack, LogType type)
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) unexpectedErrors.Add($"{type}: {message}");
        }

        void AssertNoErrors(string tag) =>
            Assert.IsEmpty(unexpectedErrors, $"[{tag}] unexpected errors:\n{string.Join("\n", unexpectedErrors)}");

        IEnumerator Load()
        {
#if UNITY_EDITOR
            LogAssert.ignoreFailingMessages = true; // OnLog still fails the test on any error
            Time.captureDeltaTime = 1f / 30f;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            var root = GameObject.Find("TNC_SandboxObjectives");
            Assert.IsNotNull(root, "run stack root");
            run = root.GetComponentInChildren<RunStateMachine>();
            registry = root.GetComponentInChildren<HazardRegistry>();
            spawner = root.GetComponentInChildren<HazardSpawner>();
            health = root.GetComponent<PlayerHealth>();
            motor = UnityEngine.Object.FindFirstObjectByType<FirstPersonPlayerMotor>();
            flinch = UnityEngine.Object.FindFirstObjectByType<HitFlinchPresenter>();
            puff = UnityEngine.Object.FindFirstObjectByType<HazardBlockedPuff>();
            Assert.IsNotNull(run); Assert.IsNotNull(registry); Assert.IsNotNull(motor); Assert.IsNotNull(health);
            Assert.IsNotNull(spawner.cannons, "the slice spawner has a CannonRegistry");
            Assert.IsTrue(registry.geometryBlocksHazards, "the slice registry opts in to geometry blocking");
            Assert.IsFalse(registry.cullAtArenaRadius, "the slice registry turns the circular-arena cull off");
            yield return Frames(3);
            Assert.AreEqual(RunState.Ready, run.State);
            Assert.IsTrue(run.IsPathMode);
            Assert.AreEqual("ENV01_Path_CannonAlley", run.path.name);
#else
            Assert.Ignore("Editor only");
            yield break;
#endif
        }

        static IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }

        static IEnumerator Until(Func<bool> cond, float maxRealSeconds, string what)
        {
            float end = Time.realtimeSinceStartup + maxRealSeconds;
            while (!cond())
            {
                if (Time.realtimeSinceStartup > end) Assert.Fail("timed out waiting for " + what);
                yield return null;
            }
        }

        static HazardDefinition Def(string name)
        {
#if UNITY_EDITOR
            var d = AssetDatabase.LoadAssetAtPath<HazardDefinition>(HazardDir + name + ".asset");
            Assert.IsNotNull(d, name);
            return d;
#else
            return null;
#endif
        }

        static readonly string[] Families = { "CannonCubeHazard", "CannonHalfMoonHazard", "CannonConeHazard" };

        // ------------------------------------------------------------------ EnvGeometry (isolated probes)

        const float LabY = 60f;

        IEnumerator LoadLab()
        {
            yield return Load();
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.name = "EnvLab_Floor";
            floor.transform.position = new Vector3(0f, LabY - 0.5f, 0f);
            floor.transform.localScale = new Vector3(40f, 1f, 40f);
            temp.Add(floor);
            registry.HitHandler = h => { hits++; return true; }; // count contacts the way PlayerHealth would accept them
            motor.Teleport(new Vector3(0f, LabY, 0f), 0f);
            yield return Frames(10);
        }

        GameObject Box(string name, Vector3 center, Vector3 size)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
            g.name = name;
            g.transform.position = center;
            g.transform.localScale = size;
            temp.Add(g);
            Physics.SyncTransforms();
            return g;
        }

        Vector3 Body => motor.transform.position + Vector3.up * 0.9f;

        Hazard Fire(HazardDefinition def, Vector3 muzzle, SpawnOverrides ov = default, Transform launcher = null)
        {
            var aim = Body;
            return registry.Launch(def, def.LaunchFromMuzzle(muzzle, aim - muzzle, aim, ov), motor.transform, 13f, Vector3.up * 0.9f, launcher);
        }

        IEnumerator Fly(Hazard h, float maxGameSeconds)
        {
            float t = 0f;
            while (h.IsActive && t < maxGameSeconds) { t += Time.deltaTime; yield return null; }
            yield return Frames(2);
        }

        [UnityTest, Category(GeometryCategory), Timeout(90000)]
        public IEnumerator G1_Cover_Blocks_AllFamilies_NoDamage_OpenPath_HitsOnce()
        {
            yield return LoadLab();
            int blockedEvents = 0;
            registry.HazardBlocked += _ => blockedEvents++;
            var muzzle = new Vector3(0f, LabY + 0.9f, 8f);
            foreach (var name in Families)
            {
                var def = Def(name);
                var wall = Box("EnvLab_Wall_" + name, new Vector3(0f, LabY + 1.5f, 4f), new Vector3(4f, 3f, 0.3f));
                hits = 0;
                var h = Fire(def, muzzle);
                yield return Fly(h, 5f);
                Assert.IsFalse(h.IsActive, name + " ended");
                Assert.AreSame(wall.GetComponent<Collider>(), h.BlockedBy, name + " was stopped by the wall");
                Assert.Greater(h.BlockPoint.z, 4.1f, name + " stopped on the wall's near face");
                Assert.AreEqual(0, hits, name + ": no contact through the wall");
                UnityEngine.Object.Destroy(wall);
                yield return Frames(2);

                hits = 0;
                var open = Fire(def, muzzle);
                yield return Fly(open, 6f);
                Assert.IsFalse(open.IsActive, name + " open shot ended");
                Assert.IsNull(open.BlockedBy, name + " open shot was not blocked");
                Assert.AreEqual(1, hits, name + ": an unobstructed shot hits exactly once");
                TestContext.WriteLine($"METRIC {name}: half extents {h.GeometryHalfExtents}");
            }
            Assert.AreEqual(3, blockedEvents, "HazardBlocked raised once per blocked shot");
            AssertNoErrors("G1");
        }

        [UnityTest, Category(GeometryCategory), Timeout(60000)]
        public IEnumerator G2_GeometryOff_IsLegacy_PassesThroughWall()
        {
            yield return LoadLab();
            registry.geometryBlocksHazards = false;
            Box("EnvLab_Wall", new Vector3(0f, LabY + 1.5f, 4f), new Vector3(4f, 3f, 0.3f));
            var h = Fire(Def("CannonCubeHazard"), new Vector3(0f, LabY + 0.9f, 8f));
            yield return Fly(h, 5f);
            Assert.IsNull(h.BlockedBy, "legacy: geometry never stops a hazard");
            Assert.AreEqual(1, hits, "legacy: the shot reaches the player through the wall (unchanged behaviour)");
            AssertNoErrors("G2");
        }

        [UnityTest, Category(GeometryCategory), Timeout(60000)]
        public IEnumerator G3_ThinWall_FastShot_And_PlayerFlush_NoDamage()
        {
            yield return LoadLab();
            Time.captureDeltaTime = 1f / 20f;
            var def = Def("CannonCubeHazard");
            var thin = Box("EnvLab_Thin", new Vector3(0f, LabY + 1.5f, 4f), new Vector3(4f, 3f, 0.02f));
            var h = Fire(def, new Vector3(0f, LabY + 0.9f, 12f), new SpawnOverrides(60f, 0f, 0f)); // 3 m per frame
            yield return Fly(h, 3f);
            Assert.AreSame(thin.GetComponent<Collider>(), h.BlockedBy, "no tunnelling through a 2 cm wall at 60 m/s");
            Assert.AreEqual(0, hits);
            UnityEngine.Object.Destroy(thin);
            Time.captureDeltaTime = 1f / 30f;

            // Player pressed against the back of a 10 cm wall.
            var cc = motor.GetComponent<CharacterController>();
            float back = 0.35f;
            Box("EnvLab_Flush", new Vector3(0f, LabY + 1.5f, back + 0.05f), new Vector3(4f, 3f, 0.1f));
            motor.Teleport(new Vector3(0f, LabY, back - cc.radius - 0.01f), 0f);
            yield return Frames(6);
            hits = 0;
            foreach (var name in Families)
            {
                var s = Fire(Def(name), new Vector3(0f, LabY + 0.9f, 6f));
                yield return Fly(s, 5f);
                Assert.IsNotNull(s.BlockedBy, name + " blocked by the flush wall");
            }
            Assert.AreEqual(0, hits, "no damage through a wall the player is pressed against");
            AssertNoErrors("G3");
        }

        [UnityTest, Category(GeometryCategory), Timeout(60000)]
        public IEnumerator G4_Smothered_Launcher_PassThrough_Backface()
        {
            yield return LoadLab();
            var def = Def("CannonCubeHazard");
            var muzzle = new Vector3(0f, LabY + 0.9f, 6f);

            var cover = Box("EnvLab_Cover", muzzle, new Vector3(1.5f, 1.5f, 1.5f));
            var smothered = Fire(def, muzzle);
            Assert.IsTrue(smothered.SmotheredAtLaunch, "a muzzle inside cover is smothered");
            Assert.IsFalse(smothered.IsActive);
            Assert.IsFalse(smothered.gameObject.activeSelf, "never active in physics");
            yield return Frames(5);
            Assert.AreEqual(0, hits);

            // The same box as the firing cannon's own body: ignored.
            var own = Fire(def, muzzle, default, cover.transform);
            Assert.IsFalse(own.SmotheredAtLaunch, "the firing cannon's own collider never blocks its shot");
            yield return Fly(own, 5f);
            Assert.AreEqual(1, hits, "the launcher-ignored shot reaches the player");
            UnityEngine.Object.Destroy(cover);
            yield return Frames(2);

            // Decor marked HazardPassThrough.
            hits = 0;
            var decor = Box("EnvLab_Decor", new Vector3(0f, LabY + 1.5f, 3f), new Vector3(4f, 3f, 0.3f));
            decor.AddComponent<HazardPassThrough>();
            var through = Fire(def, muzzle);
            yield return Fly(through, 5f);
            Assert.IsNull(through.BlockedBy);
            Assert.AreEqual(1, hits, "pass-through decor does not block");
            UnityEngine.Object.Destroy(decor);
            yield return Frames(2);

            // One-sided quad (MeshCollider) from its front and from its back: recorded, the slice uses closed modules.
            foreach (var flip in new[] { false, true })
            {
                hits = 0;
                var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
                temp.Add(quad);
                quad.transform.position = new Vector3(0f, LabY + 1.0f, 3f);
                quad.transform.localScale = new Vector3(4f, 3f, 1f);
                quad.transform.rotation = Quaternion.Euler(0f, flip ? 180f : 0f, 0f);
                Physics.SyncTransforms();
                var q = Fire(def, muzzle);
                yield return Fly(q, 5f);
                TestContext.WriteLine($"METRIC one-sided quad (yaw {(flip ? 180 : 0)}; the shot travels -Z): blocked={q.BlockedBy != null} hits={hits}");
                UnityEngine.Object.Destroy(quad);
                yield return Frames(2);
            }
            AssertNoErrors("G4");
        }

        // ------------------------------------------------------------------ EnvSlice (real encounter)

        CannonMount C1 => spawner.cannons.Mounts.Count > 0 ? spawner.cannons.Mounts[0] : null;

        IEnumerator BeginToLive()
        {
            run.BeginTrial();
            yield return Until(() => run.State == RunState.Wave, 30f, "Live after the intro");
            yield return Frames(2);
        }

        IEnumerator Stand(Vector2 xz, float yaw = 0f)
        {
            motor.Teleport(new Vector3(xz.x, 0f, xz.y), yaw);
            yield return Frames(4);
        }

        [UnityTest, Category(SliceCategory), Timeout(120000)]
        public IEnumerator S1_Telegraph_Origin_Hit_Feedback_Cover()
        {
            yield return Load();
            var lv = run.path.minigames[0];
            yield return BeginToLive();
            var mounts = spawner.cannons.Mounts;
            Assert.AreEqual(3, mounts.Count, "one mount per Placed Cannon record");
            Assert.IsTrue(mounts[0].gameObject.activeSelf); Assert.IsFalse(mounts[1].gameObject.activeSelf); Assert.IsFalse(mounts[2].gameObject.activeSelf);
            Assert.Less(Vector3.Distance(mounts[0].transform.position, lv.cannons[0].position), 0.001f, "C1 sits at its record position");

            // Exposed gap on the danger lane.
            yield return Stand(new Vector2(-1.5f, -3.0f), 0f);
            float warnAt = -1f, launchAt = -1f, gameT = 0f;
            Hazard shot = null;
            Vector3 launchPos = default, launchDir = default;
            float muzzleDist = 99f;
            Action<Hazard> onLaunch = h =>
            {
                if (shot != null) return;
                shot = h; launchAt = gameT; launchPos = h.Flight.Position; launchDir = h.Flight.Direction;
                foreach (var t in C1.GetComponentsInChildren<Transform>()) if (t.name.StartsWith("gunpoint")) muzzleDist = Mathf.Min(muzzleDist, Vector3.Distance(t.position, launchPos));
            };
            registry.HazardLaunched += onLaunch;
            int hp0 = health.Current, hitEvents = 0, flinch0 = flinch != null ? flinch.Flinches : 0;
            health.Hit += _ => hitEvents++;
            float end = Time.realtimeSinceStartup + 30f;
            while ((shot == null || shot.IsActive) && Time.realtimeSinceStartup < end)
            {
                if (warnAt < 0f) foreach (var w in registry.ActiveWarnings) if (w.IsActive && w.HasLiveAim) { warnAt = gameT; break; }
                gameT += Time.deltaTime;
                yield return null;
            }
            registry.HazardLaunched -= onLaunch;
            Assert.IsNotNull(shot, "C1 fired");
            Assert.GreaterOrEqual(warnAt, 0f, "a live-aim warning was shown");
            float lead = launchAt - warnAt;
            TestContext.WriteLine($"METRIC warning lead {lead:0.00} s, muzzle offset {muzzleDist:0.000} m, hp {hp0}->{health.Current}");
            Assert.GreaterOrEqual(lead, shot.definition.warningTime - 0.05f, "the warning precedes the launch by the hazard's warning time");
            Assert.Less(muzzleDist, 0.05f, "the projectile starts at a C1 muzzle");
            var toPlayer = motor.transform.position - launchPos; toPlayer.y = 0f;
            var flatDir = launchDir; flatDir.y = 0f;
            Assert.Greater(Vector3.Dot(flatDir.normalized, toPlayer.normalized), 0.98f, "aimed at the player");
            yield return Frames(3);
            Assert.AreEqual(1, hitEvents, "exactly one hit from one shot");
            Assert.AreEqual(hp0 - shot.definition.damage, health.Current, "damage applied once");
            if (flinch != null) Assert.AreEqual(flinch0 + 1, flinch.Flinches, "visual flinch started");

            // Behind Cover_B, then in the safe lane behind the divider: shots are stopped, no damage.
            int hp1 = health.Current, blocked = 0, launched = 0, puffs0 = puff != null ? puff.Shown : 0;
            var names = new List<string>();
            var mine = new HashSet<Hazard>();
            Action<Hazard> onBlocked = h => { if (!mine.Contains(h)) return; blocked++; names.Add(h.BlockedBy.name); };
            Action<Hazard> onL = h => { mine.Add(h); launched++; };
            registry.HazardBlocked += onBlocked;
            foreach (var spot in new[] { new Vector2(1.0f, -3.0f), new Vector2(0.5f, -7.5f) })
            {
                yield return Stand(spot, 0f);
                yield return Until(() => registry.ActiveHazards.Count == 0, 15f, "earlier shots resolved");
                registry.HazardLaunched += onL; // aim is taken at fire time, so these shots target this spot
                int target = launched + 2;
                yield return Until(() => launched >= target, 30f, "two shots at " + spot);
                registry.HazardLaunched -= onL;
                yield return Until(() => registry.ActiveHazards.Count == 0, 15f, "shots resolved at " + spot);
            }
            registry.HazardBlocked -= onBlocked;
            TestContext.WriteLine($"METRIC protected spots: launched {launched}, blocked {blocked} by [{string.Join(", ", names)}], hp {hp1}->{health.Current}");
            Assert.AreEqual(launched, blocked, "every shot at a protected spot was stopped by geometry");
            Assert.AreEqual(hp1, health.Current, "no damage while protected");
            if (puff != null) Assert.AreEqual(puffs0 + blocked, puff.Shown, "one puff per blocked shot");
            AssertNoErrors("S1");
        }

        [UnityTest, Category(SliceCategory), Timeout(120000)]
        public IEnumerator S2_Objective_Completes_Then_Retry_Is_Clean()
        {
            yield return Load();
            var lv = run.path.minigames[0];
            yield return BeginToLive();
            foreach (var label in new[] { "Cash S1", "Cash S2", "Cash S3" })
            {
                var m = lv.markers.Find(x => x.label == label);
                yield return Stand(m.position);
                yield return Frames(3);
            }
            var podium = lv.markers.Find(x => x.label == "Prize Podium");
            yield return Stand(podium.position);
            yield return Until(() => run.State != RunState.Wave, 20f, "objective resolved");
            Assert.AreEqual(ObjectiveStatus.Succeeded, run.Objective.Status, "Combination succeeded (3 cash, then the podium)");
            yield return Until(() => run.State == RunState.Victory, 10f, "Victory");
            yield return Frames(30);
            Assert.AreEqual(0, registry.CountLive(), "no hazard or warning survives the result");

            run.Retry();
            yield return Until(() => run.State == RunState.Ready, 10f, "Ready after retry");
            yield return Frames(3);
            Assert.AreEqual(0, registry.CountLive());
            foreach (var m in spawner.cannons.Mounts) if (m != null && m.gameObject.activeSelf) Assert.AreEqual(CannonMount.MountState.Hidden, m.State, "cannons hidden after retry");
            Assert.Less(Vector3.Distance(motor.transform.position, GameObject.Find("MovementV1_Staging/PlayerSpawn").transform.position), 0.6f, "player back at PlayerSpawn");
            yield return BeginToLive();
            Assert.AreEqual(health.Max, health.Current, "full health on the new attempt");
            Assert.AreEqual(RunState.Wave, run.State, "a second attempt starts");
            AssertNoErrors("S2");
        }

        [UnityTest, Category(SliceCategory), Timeout(120000)]
        public IEnumerator S3_TimeLimit_Fails_Then_Retry()
        {
            yield return Load();
            yield return BeginToLive();
            yield return Stand(new Vector2(0.5f, -7.5f)); // safe lane: wait out the clock
            Time.captureDeltaTime = 1f / 10f;
            yield return Until(() => run.State != RunState.Wave, 60f, "time limit");
            Time.captureDeltaTime = 1f / 30f;
            Assert.AreEqual(ObjectiveStatus.Failed, run.Objective.Status, "the objective fails on time-out");
            yield return Frames(30);
            Assert.AreEqual(0, registry.CountLive());
            run.Retry();
            yield return Until(() => run.State == RunState.Ready, 10f, "Ready after retry");
            Assert.AreEqual(0, registry.CountLive());
            AssertNoErrors("S3");
        }
    }
}
