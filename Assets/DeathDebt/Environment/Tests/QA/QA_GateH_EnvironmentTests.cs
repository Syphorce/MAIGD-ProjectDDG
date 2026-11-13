using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using DeathDebt.Core.Profile;
using DeathDebt.Experimental;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using UnityEditor.SceneManagement;
#endif

namespace DeathDebt.Environment.Tests.QA
{
    [SetUpFixture]
    public class QA_GateH_Env
    {
        [OneTimeSetUp] public void Setup() { ProfileHost.StoreFactoryOverride = () => new MemoryProfileStore(); MetaFlowView.SuppressFrontEnd = true; }
        [OneTimeTearDown] public void TearDown() { ProfileHost.StoreFactoryOverride = null; MetaFlowView.SuppressFrontEnd = false; }
    }

    /// <summary>
    /// Gate H independent QA. Derived from the HCD directive, not from the builder: differential checks against the production
    /// arena (Exp1B_Arena) plus absolute geometric rules (capsule 1.8 m, eye 1.65 m, warning plates ~12.88 m).
    /// </summary>
    public class QA_GateH_EnvironmentTests : InputTestFixture
    {
        const string StagingPath = "Assets/DeathDebt/Scenes/Experimental Scenes/Environment_Staging.unity";
        const string ProdName = "Exp1B_Arena";
        const float Dt = 1f / 60f;
        const float WarningRadius = 12.88f;

        Keyboard kb; Mouse mouse;
        FirstPersonPlayerMotor motor; CameraComfortController eye; RestartController restart; HazardSpawner spawner; HazardRegistry registry; HazardQASpawner qa; RunStateMachine run;
        readonly List<string> logLines = new List<string>();
        static int seqIndex;

        static string QaDir => System.Environment.GetEnvironmentVariable("DD_QA_DIR") ?? @"D:\3 - MAIGD\MAIGD-ProjectDDG-logs\GateH_Env_2026-10-29\qa";

        public override void Setup()
        {
            base.Setup();
            kb = InputSystem.AddDevice<Keyboard>();
            mouse = InputSystem.AddDevice<Mouse>();
            Time.captureDeltaTime = Dt;
            Application.logMessageReceived += OnLog;
        }
        public override void TearDown()
        {
            Application.logMessageReceived -= OnLog;
            Time.captureDeltaTime = 0f;
            try { Directory.CreateDirectory(QaDir); File.AppendAllText(Path.Combine(QaDir, "console_during_tests.txt"), "== " + TestContext.CurrentContext.Test.Name + "\n" + string.Join("\n", logLines) + "\n"); } catch { }
            base.TearDown();
        }
        void OnLog(string c, string s, LogType t) { if (t != LogType.Log) logLines.Add(t + ": " + c); }

        void NoErrors() => Assert.AreEqual(0, logLines.Count(l => l.StartsWith("Error") || l.StartsWith("Exception") || l.StartsWith("Assert")), string.Join(" | ", logLines));

        static IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }

        IEnumerator Load(bool staging, bool legacy)
        {
            if (staging)
            {
#if UNITY_EDITOR
                yield return EditorSceneManager.LoadSceneAsyncInPlayMode(StagingPath, new LoadSceneParameters(LoadSceneMode.Single));
#else
                Assert.Ignore("Editor only");
#endif
            }
            else yield return SceneManager.LoadSceneAsync(ProdName, LoadSceneMode.Single);
            Bind(legacy);
            yield return Frames(10);
        }

        void Bind(bool legacy)
        {
            motor = UnityEngine.Object.FindFirstObjectByType<FirstPersonPlayerMotor>();
            eye = UnityEngine.Object.FindFirstObjectByType<CameraComfortController>();
            restart = UnityEngine.Object.FindFirstObjectByType<RestartController>();
            spawner = UnityEngine.Object.FindFirstObjectByType<HazardSpawner>();
            registry = UnityEngine.Object.FindFirstObjectByType<HazardRegistry>();
            qa = UnityEngine.Object.FindFirstObjectByType<HazardQASpawner>();
            run = UnityEngine.Object.FindFirstObjectByType<RunStateMachine>();
            Assert.IsNotNull(motor, "no player motor");
            var comfort = UnityEngine.Object.FindFirstObjectByType<ComfortSettingsService>();
            comfort.persist = false; comfort.Load();
            if (legacy)
            {
                run.UseLegacyWaveLoop();
                spawner.spawningEnabled = false;
                if (qa != null) qa.enabled = false;
            }
            UnityEngine.Object.FindFirstObjectByType<PlayerHealth>().Invulnerable = true;
        }

        // ---------------- snapshots (production vs staging) ----------------

        class Snap
        {
            public float capH, capR; public Vector3 capCenter; public Vector3 camLocal; public float eyeY; public Vector3 spawn, start;
            public List<string> colliders = new List<string>();
            public List<string> grid = new List<string>();
            public List<string> boundary = new List<string>();
        }

        static string Q(float v) => Math.Round(v, 2).ToString("F2", CultureInfo.InvariantCulture);

        IEnumerator TakeSnap(Snap s)
        {
            var cc = motor.GetComponent<CharacterController>();
            s.capH = cc.height; s.capR = cc.radius; s.capCenter = cc.center;
            s.camLocal = eye.transform.localPosition; s.eyeY = eye.transform.position.y - motor.transform.position.y;
            s.start = motor.transform.position;
            var sp = restart.spawnPoint; s.spawn = sp.position;
            foreach (var c in UnityEngine.Object.FindObjectsByType<Collider>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (!c.enabled) continue;
                var b = c.bounds;
                s.colliders.Add($"{c.GetType().Name}|trig={c.isTrigger}|c=({Q(b.center.x)},{Q(b.center.y)},{Q(b.center.z)})|s=({Q(b.size.x)},{Q(b.size.y)},{Q(b.size.z)})|layer={c.gameObject.layer}");
            }
            s.colliders.Sort(StringComparer.Ordinal);
            // ground grid: teleport across the arena, settle, record resting height / grounded
            foreach (float r in new[] { 0f, 3f, 6f, 9f, 11.5f })
                for (int a = 0; a < 8; a++)
                {
                    float ang = a * 45f * Mathf.Deg2Rad;
                    if (r == 0f && a > 0) continue;
                    var p = new Vector3(Mathf.Sin(ang) * r, 0.02f, Mathf.Cos(ang) * r);
                    motor.Teleport(p, 0f);
                    yield return Frames(14);
                    s.grid.Add($"r={r} a={a * 45}: y={Q(motor.transform.position.y)} ground={motor.IsGrounded} x={Q(motor.transform.position.x)} z={Q(motor.transform.position.z)}");
                }
            // boundary walk: hold W for 5 s outward from the centre in 8 directions
            for (int a = 0; a < 8; a++)
            {
                motor.Teleport(new Vector3(0f, 0.02f, 0f), a * 45f);
                yield return Frames(8);
                Press(kb.wKey);
                float maxR = 0f, minY = 99f;
                for (int f = 0; f < 300; f++)
                {
                    yield return null;
                    var p = motor.transform.position;
                    maxR = Mathf.Max(maxR, new Vector2(p.x, p.z).magnitude); minY = Mathf.Min(minY, p.y);
                }
                Release(kb.wKey);
                yield return Frames(3);
                s.boundary.Add($"yaw={a * 45}: maxR={Q(maxR)} minY={Q(minY)}");
            }
        }

        // ---------------- 1. stability ----------------

        [UnityTest]
        public IEnumerator R1_StagingScene_LoadsAndPlays_NoErrorsOrExceptions()
        {
            yield return Load(true, false); // default (normal path) loop, as the HCD would run it
            yield return Frames(480);
            Assert.IsNotNull(GameObject.Find("Environment"), "Environment root missing");
            Assert.AreEqual(0, logLines.Count(l => l.StartsWith("Error") || l.StartsWith("Exception") || l.StartsWith("Assert")), string.Join("\n", logLines));
            NoErrors();
        }

        // ---------------- 2/4. differential vs production ----------------

        [UnityTest]
        public IEnumerator R2_R4_StagingMatchesProduction_Capsule_Eye_Colliders_Ground_Boundary()
        {
            var prod = new Snap(); var stag = new Snap();
            yield return Load(false, true); yield return TakeSnap(prod);
            yield return Load(true, true); yield return TakeSnap(stag);

            var sb = new StringBuilder();
            sb.AppendLine($"PROD cap h={prod.capH} r={prod.capR} center={prod.capCenter} camLocal={prod.camLocal} eyeAboveFeet={prod.eyeY} spawn={prod.spawn} colliders={prod.colliders.Count}");
            sb.AppendLine($"STAG cap h={stag.capH} r={stag.capR} center={stag.capCenter} camLocal={stag.camLocal} eyeAboveFeet={stag.eyeY} spawn={stag.spawn} colliders={stag.colliders.Count}");
            sb.AppendLine("--- grid (staging)"); stag.grid.ForEach(l => sb.AppendLine(l));
            sb.AppendLine("--- boundary (staging)"); stag.boundary.ForEach(l => sb.AppendLine(l));
            sb.AppendLine("--- boundary (prod)"); prod.boundary.ForEach(l => sb.AppendLine(l));
            Directory.CreateDirectory(QaDir);
            File.WriteAllText(Path.Combine(QaDir, "differential_snapshot.txt"), sb.ToString());

            Assert.AreEqual(1.8f, stag.capH, 0.001f, "capsule height");
            Assert.AreEqual(1.65f, stag.eyeY, 0.02f, "eye height above feet (standing)");
            Assert.AreEqual(prod.capH, stag.capH); Assert.AreEqual(prod.capR, stag.capR); Assert.AreEqual(prod.capCenter, stag.capCenter);
            Assert.AreEqual(prod.camLocal.y, stag.camLocal.y, 0.001f, "camera local height");
            Assert.AreEqual(prod.spawn, stag.spawn, "spawn point");
            Assert.AreEqual(prod.colliders.Count, stag.colliders.Count, "active collider count");
            CollectionAssert.AreEqual(prod.colliders, stag.colliders, "active collider set (type/bounds/trigger/layer) differs from production");
            CollectionAssert.AreEqual(prod.grid, stag.grid, "ground settle grid differs from production");
            CollectionAssert.AreEqual(prod.boundary, stag.boundary, "boundary walk differs from production");
            foreach (var l in stag.grid) { StringAssert.Contains("ground=True", l); Assert.IsFalse(l.Contains("y=-"), l); }
            foreach (var l in stag.boundary)
            {
                float maxR = float.Parse(l.Split(new[] { "maxR=" }, StringSplitOptions.None)[1].Split(' ')[0], CultureInfo.InvariantCulture);
                Assert.Less(maxR, 12.8f, "player escaped boundary: " + l);
                Assert.Greater(maxR, 5f, "invisible barrier close to centre: " + l);
            }
            NoErrors();
        }

        [UnityTest]
        public IEnumerator R2_PlayerSpawnsAtSpawnPoint_AndIsGrounded()
        {
            yield return Load(true, false);
            Vector3 sp = restart.spawnPoint.position;
            Assert.Less(Vector2.Distance(new Vector2(sp.x, sp.z), new Vector2(motor.transform.position.x, motor.transform.position.z)), 0.5f);
            Assert.IsTrue(motor.IsGrounded);
            var cam = eye.GetComponentInChildren<Camera>();
            Assert.IsNotNull(cam); Assert.AreEqual(1.65f, cam.transform.position.y - motor.transform.position.y, 0.02f);
            NoErrors();
        }

        // ---------------- 3. real input movement ----------------

        [UnityTest]
        public IEnumerator R3_RealInput_MoveForward_Jump_Land_Turn()
        {
            yield return Load(true, true);
            motor.Teleport(new Vector3(0f, 0.02f, 0f), 0f);
            yield return Frames(10);
            var start = motor.transform.position;
            Directory.CreateDirectory(Path.Combine(QaDir, "sequence"));
            Press(kb.wKey);
            for (int f = 0; f < 60; f++) { yield return null; if (f % 20 == 0) Capture("move"); }
            var mid = motor.transform.position;
            Vector3 fwd = Quaternion.Euler(0, motor.Yaw, 0) * Vector3.forward;
            float adv = Vector3.Dot(mid - start, fwd);
            Assert.Greater(adv, 2.0f, $"W moved only {adv:F2} m in 1 s");
            Assert.IsTrue(motor.IsGrounded);
            float y0 = motor.transform.position.y, peak = y0; bool airborne = false;
            Release(kb.wKey); yield return null;
            Press(kb.spaceKey); yield return null; Release(kb.spaceKey);
            int landed = -1;
            for (int f = 0; f < 90; f++)
            {
                yield return null;
                peak = Mathf.Max(peak, motor.transform.position.y);
                if (!motor.IsGrounded) airborne = true;
                else if (airborne && landed < 0) landed = f;
                if (f == 15) Capture("jump");
            }
            Assert.IsTrue(airborne, "never left the ground"); Assert.Greater(peak - y0, 0.3f, "jump apex too low");
            Assert.GreaterOrEqual(landed, 0, "did not land"); Assert.IsTrue(motor.IsGrounded);
            Assert.AreEqual(y0, motor.transform.position.y, 0.05f, "landed at a different ground height");
            float yaw0 = motor.Yaw;
            for (int f = 0; f < 10; f++) { Set(mouse.delta, new Vector2(30f, 0f)); yield return null; }
            Set(mouse.delta, Vector2.zero); yield return null;
            Assert.Greater(Mathf.Abs(Mathf.DeltaAngle(yaw0, motor.Yaw)), 0.5f, "mouse look did not turn the player");
            Capture("turn");
            NoErrors();
        }

        // ---------------- 4. derived geometry clearance ----------------

        static IEnumerable<(Renderer r, Mesh m)> EnvMeshes(Transform env)
        {
            foreach (var mf in env.GetComponentsInChildren<MeshFilter>(false))
            {
                var r = mf.GetComponent<Renderer>();
                if (r != null && r.enabled && mf.sharedMesh != null) yield return (r, mf.sharedMesh);
            }
        }

        [UnityTest]
        public IEnumerator R4_Environment_HasNoCollidersOrRigidbodies()
        {
            yield return Load(true, true);
            var env = GameObject.Find("Environment").transform;
            Assert.AreEqual(0, env.GetComponentsInChildren<Collider>(true).Length, "Environment contains colliders");
            Assert.AreEqual(0, env.GetComponentsInChildren<Rigidbody>(true).Length, "Environment contains rigidbodies");
            NoErrors();
        }

        // ---------------- 5. hazards ----------------

        [UnityTest]
        public IEnumerator R5_Hazards_Telegraph_Spawn_Fly_InStagingScene()
        {
            yield return Load(true, true);
            spawner.spawningEnabled = true;
            yield return Frames(10);
            var defs = new[] { qa.cube, qa.halfMoon, qa.cone };
            var summary = new StringBuilder();
            foreach (var def in defs)
            {
                Assert.IsNotNull(def);
                Hazard launched = null; Action<Hazard> hook = h => launched = h; registry.HazardLaunched += hook;
                spawner.SetSeed(7);
                Assert.IsTrue(spawner.RequestSpawn(def), def.name + ": RequestSpawn failed");
                yield return null;
                Assert.AreEqual(1, registry.ActiveWarnings.Count, def.name + ": no warning telegraph");
                var warn = registry.ActiveWarnings[0];
                float wr = new Vector2(warn.transform.position.x, warn.transform.position.z).magnitude;
                Assert.AreEqual(WarningRadius, wr, 0.4f, def.name + ": warning plate radius");
                Vector3 d = warn.transform.position - motor.transform.position; float yaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
                motor.Teleport(motor.transform.position, yaw);
                float t = 0f; bool captured = false;
                while (launched == null && t < def.warningTime + 1.5f)
                {
                    t += Dt; yield return null;
                    if (!captured && t > def.warningTime * 0.5f) { Capture("warn_" + def.name); captured = true; }
                }
                registry.HazardLaunched -= hook;
                Assert.IsNotNull(launched, def.name + " never launched");
                Assert.AreEqual(0, registry.ActiveWarnings.Count, "warning released at launch");
                Assert.AreEqual(1.65f, launched.transform.position.y, 0.05f, def.name + ": launch height");
                float maxR = 0f, travelled = 0f; Vector3 prev = launched.transform.position; int frames = 0;
                while (launched.IsActive && frames < 360)
                {
                    yield return null; frames++;
                    var p = launched.transform.position; travelled += Vector3.Distance(p, prev); prev = p;
                    maxR = Mathf.Max(maxR, new Vector2(p.x, p.z).magnitude);
                    if (frames == 20) Capture("fly_" + def.name);
                }
                Assert.Greater(travelled, 4f, def.name + ": hazard did not fly");
                summary.AppendLine($"{def.name}: warningR={wr:F2} launchY=1.65 flewFrames={frames} travelled={travelled:F1} maxR={maxR:F2}");
                registry.ClearAll(); yield return Frames(5);
            }
            File.WriteAllText(Path.Combine(QaDir, "hazard_summary.txt"), summary.ToString());
            NoErrors();
        }

        // ---------------- 6. character ----------------

        [UnityTest]
        public IEnumerator R6_Character_ApprovedOutfit_Cosmetic_NoColliders_RestartRecovers()
        {
            yield return Load(true, true);
            var rig = UnityEngine.Object.FindFirstObjectByType<PlayerCharacterRig>(FindObjectsInactive.Include);
            Assert.IsNotNull(rig, "no PlayerCharacterRig");
            Assert.Contains(rig.OutfitId, rig.library.approvedIds, "worn outfit not in approvedIds");
            var body = motor.transform.Find("PlayerBody");
            Assert.IsNotNull(body, "Player/PlayerBody missing");
            Assert.AreEqual(0, body.GetComponentsInChildren<Collider>(true).Length, "body has colliders");
            Assert.AreEqual(0, body.GetComponentsInChildren<Rigidbody>(true).Length, "body has rigidbody");
            Assert.Greater(body.GetComponentsInChildren<Renderer>(true).Length, 0, "body has no renderers");
            Assert.AreEqual(1.8f, motor.GetComponent<CharacterController>().height, 0.001f);
            motor.Teleport(new Vector3(-7f, 0.02f, 5f), 90f); yield return Frames(20);
            restart.GameplayKeyEnabled = true;
            Press(kb.rKey); yield return null; Release(kb.rKey); yield return Frames(10);
            Vector3 sp = restart.spawnPoint.position;
            Assert.Less(Vector2.Distance(new Vector2(sp.x, sp.z), new Vector2(motor.transform.position.x, motor.transform.position.z)), 0.3f, "R key did not return to spawn");
            Assert.IsTrue(motor.IsGrounded);
            motor.Teleport(new Vector3(6f, 0.02f, -4f), 10f); yield return Frames(10);
            run.Retry(); yield return Frames(10);
            Assert.Less(Vector2.Distance(new Vector2(sp.x, sp.z), new Vector2(motor.transform.position.x, motor.transform.position.z)), 0.3f, "Retry did not return to spawn");
            Assert.IsTrue(motor.IsGrounded);
            Assert.AreEqual(1.65f, eye.transform.position.y - motor.transform.position.y, 0.05f, "eye height after restart");
            NoErrors();
        }

        // ---------------- 7. chest ----------------

        [UnityTest]
        public IEnumerator R7_RewardChest_Reachable_ByWalking()
        {
            yield return Load(true, false);
            var cs = run.path != null ? run.path.rewardChest : null;
            Assert.IsNotNull(cs); Assert.IsTrue(cs.enabled, "chest disabled in path");
            var chestXZ = cs.position; float reach = cs.interactRadius;
            run.UseLegacyWaveLoop(); spawner.spawningEnabled = false;
            motor.Teleport(new Vector3(0f, 0.02f, 0f), 90f);
            yield return Frames(10);
            Press(kb.wKey);
            float best = 99f;
            for (int f = 0; f < 180; f++)
            {
                yield return null;
                var p = motor.transform.position; best = Mathf.Min(best, Vector2.Distance(new Vector2(p.x, p.z), chestXZ));
            }
            Release(kb.wKey);
            Assert.Less(best, reach, $"never within interact radius {reach} of chest at {chestXZ}; best {best:F2}");
            NoErrors();
        }

        // ---------------- capture (RenderTexture, no screen capture) ----------------

        void Capture(string tag)
        {
            try
            {
                var cam = eye.GetComponentInChildren<Camera>();
                if (cam == null) return;
                string dir = Path.Combine(QaDir, "sequence"); Directory.CreateDirectory(dir);
                var rt = RenderTexture.GetTemporary(960, 540, 24);
                var prevT = cam.targetTexture; cam.targetTexture = rt; cam.Render(); cam.targetTexture = prevT;
                var prevA = RenderTexture.active; RenderTexture.active = rt;
                var tex = new Texture2D(960, 540, TextureFormat.RGB24, false); tex.ReadPixels(new Rect(0, 0, 960, 540), 0, 0); tex.Apply();
                RenderTexture.active = prevA; RenderTexture.ReleaseTemporary(rt);
                File.WriteAllBytes(Path.Combine(dir, $"seq_{seqIndex++:D2}_{tag}.png"), tex.EncodeToPNG());
                UnityEngine.Object.Destroy(tex);
            }
            catch (Exception e) { logLines.Add("CaptureFailed: " + e.Message); }
        }
    }
}
