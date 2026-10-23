using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace DeathDebt.Tests
{
    /// <summary>
    /// Gate F automated proxies for GDD v1.1 U04 (circle the arena looking up) and U21 (sustained mixed hazards: no
    /// spin, no flash, no camera reaction), plus an input-stability guard. Human comfort (U23) is recorded separately.
    /// </summary>
    public class ComfortQATests : InputTestFixture
    {
        Keyboard keyboard;
        Mouse mouse;
        FirstPersonPlayerMotor player;
        CameraComfortController eye;
        ComfortSettingsService comfort;
        HazardRegistry registry;
        RunStateMachine run;
        CardSelectionController cards;
        PlayerHealth health;

        public override void Setup()
        {
            base.Setup();
            keyboard = InputSystem.AddDevice<Keyboard>();
            mouse = InputSystem.AddDevice<Mouse>();
        }

        [TearDown]
        public void RestoreTime() => Time.timeScale = 1f;

        IEnumerator LoadArena()
        {
            yield return SceneManager.LoadSceneAsync("Exp1B_Arena", LoadSceneMode.Single);
            UnityEngine.Object.FindFirstObjectByType<RunStateMachine>().UseLegacyWaveLoop(); // G2: the arena now runs the normal path; these tests cover the legacy wave loop
            player = Object.FindFirstObjectByType<FirstPersonPlayerMotor>();
            eye = Object.FindFirstObjectByType<CameraComfortController>();
            comfort = Object.FindFirstObjectByType<ComfortSettingsService>();
            registry = Object.FindFirstObjectByType<HazardRegistry>();
            run = Object.FindFirstObjectByType<RunStateMachine>();
            cards = Object.FindFirstObjectByType<CardSelectionController>();
            health = Object.FindFirstObjectByType<PlayerHealth>();
            comfort.persist = false;
            comfort.Load();
            Object.FindFirstObjectByType<HazardQASpawner>().enabled = false;
            for (int i = 0; i < 10; i++) yield return null;
        }

        [UnityTest]
        public IEnumerator U04_CircleAlongWall_LookingUp_NoFovChange_NoJitter_NoClipping()
        {
            yield return LoadArena();
            float r = player.tuning.arenaRadius;
            // Near the east wall, facing the center; strafing right then slides along the curved wall.
            player.Teleport(new Vector3(r - 1.5f, 0f, 0f), 270f);
            eye.AddPitch(90f); // clamps at the pitch limit (looking up)
            for (int i = 0; i < 5; i++) yield return null;
            Assert.AreEqual(player.tuning.pitchMax, eye.Pitch, 1e-3f, "Looking up at the clamp");

            var cam = eye.Camera;
            float fov = cam.fieldOfView;
            float startY = cam.transform.position.y;
            Vector3 last = cam.transform.position;
            float maxStep = 0f, maxDy = 0f, maxRadius = 0f, maxRoll = 0f, travelled = 0f;
            Press(keyboard.dKey);
            float t = 0f;
            while (t < 4f)
            {
                yield return null;
                t += Time.deltaTime;
                var p = cam.transform.position;
                float step = Vector3.Distance(p, last);
                maxStep = Mathf.Max(maxStep, step / Mathf.Max(Time.deltaTime, 1e-4f));
                travelled += step;
                maxDy = Mathf.Max(maxDy, Mathf.Abs(p.y - startY));
                maxRadius = Mathf.Max(maxRadius, new Vector2(p.x, p.z).magnitude);
                maxRoll = Mathf.Max(maxRoll, Mathf.Abs(Mathf.DeltaAngle(0f, cam.transform.eulerAngles.z)));
                Assert.AreEqual(fov, cam.fieldOfView, 1e-4f, "FOV changed while circling");
                last = p;
            }
            Release(keyboard.dKey);

            TestContext.WriteLine($"METRIC U04 travelled={travelled:0.0} m, maxEyeDy={maxDy * 1000f:0.00} mm, maxRoll={maxRoll:0.000}°, " +
                                  $"maxSpeed={maxStep:0.00} m/s, maxCamRadius={maxRadius:0.000} m, fov={fov:0.0}, pitch={eye.Pitch:0.0}°");
            Assert.Greater(travelled, 8f, "Should have slid a good way along the wall");
            Assert.Less(maxDy, 0.005f, "Eye height jittered while circling");
            Assert.Less(maxRoll, 0.01f, "Camera rolled");
            Assert.LessOrEqual(maxStep, player.tuning.moveSpeed * 1.05f, "Camera jumped faster than walking speed");
            Assert.Less(maxRadius, r - player.tuning.playerRadius + 0.05f, "Camera clipped into the wall");
        }

        [UnityTest]
        public IEnumerator U21_SixtySecondsOfWaves3And4_NoSpin_NoFlash_NoCameraReaction()
        {
            yield return LoadArena();
            // Real contacts, but enough Health to survive the soak: hits, immunity pass-throughs and edge tints all happen.
            health.baseMaxHealth = 1000000;
            health.ResetForAttempt();
            var hitEdge = Object.FindFirstObjectByType<CombatHudView>().GetComponent<UIDocument>().rootVisualElement.Q("hit-edge");
            int hits = 0;
            health.Hit += _ => hits++;

            run.BeginTrial();
            run.CompleteWave(); cards.Choose(0);
            run.CompleteWave(); cards.Choose(0);
            Assert.AreEqual(2, run.WaveIndex, "Starting the soak in Wave 3");

            var launchRotation = new Dictionary<Hazard, Quaternion>();
            var lastRotation = new Dictionary<Hazard, Quaternion>();
            registry.HazardLaunched += h => { launchRotation[h] = h.transform.rotation; lastRotation[h] = h.transform.rotation; };

            var cam = eye.Camera;
            var camLocalPos = cam.transform.localPosition;
            var camLocalRot = cam.transform.localRotation;
            float fov = cam.fieldOfView;
            float maxEdge = 0f, worstCubeSpin = 0f, worstConeRate = 0f;
            int insideVisible = 0, peakLive = 0;

            float t = 0f;
            bool extendedWave4 = false;
            while (t < 60f)
            {
                yield return null;
                float dt = Time.deltaTime;
                t += dt;
                if (run.State == RunState.Cards) { cards.Choose(0); continue; }
                if (run.WaveIndex == 3 && !extendedWave4) { run.waveDurationScale = 2f; extendedWave4 = true; } // keep Wave 4 running past 60 s
                Assert.AreEqual(RunState.Wave, run.State, "Soak ended early");

                foreach (var h in registry.ActiveHazards)
                {
                    if (!lastRotation.TryGetValue(h, out var prev)) continue;
                    var now = h.transform.rotation;
                    if (h.definition.kind == HazardKind.Cone)
                        worstConeRate = Mathf.Max(worstConeRate, YawDelta(prev, now) / Mathf.Max(dt, 1e-4f));
                    else
                        worstCubeSpin = Mathf.Max(worstCubeSpin, Quaternion.Angle(launchRotation[h], now));
                    lastRotation[h] = now;
                    if (Vector3.Distance(h.transform.position, cam.transform.position) < 0.05f && !h.IsHiddenFromViewer) insideVisible++;
                }
                peakLive = Mathf.Max(peakLive, registry.ActiveHazards.Count);
                maxEdge = Mathf.Max(maxEdge, hitEdge.resolvedStyle.opacity);

                Assert.Less(Vector3.Distance(camLocalPos, cam.transform.localPosition), 1e-4f, "Camera moved relative to the player");
                Assert.Less(Quaternion.Angle(camLocalRot, cam.transform.localRotation), 1e-3f, "Camera rotated relative to the player");
                Assert.AreEqual(fov, cam.fieldOfView, 1e-4f, "FOV changed during play");
            }

            TestContext.WriteLine($"METRIC U21 {t:0.0} s, waves reached {run.WaveIndex + 1}, hits={hits}, peakLive={peakLive}, launched={launchRotation.Count}, " +
                                  $"worstCubeOrHalfMoonRotation={worstCubeSpin:0.0000}°, worstConeTurn={worstConeRate:0.0}°/s, " +
                                  $"maxHitEdgeOpacity={maxEdge:0.000}, visibleWithCameraInside={insideVisible}");
            Assert.Greater(hits, 0, "The soak should include real hits");
            Assert.GreaterOrEqual(peakLive, 4, "The soak should be dense");
            Assert.Less(worstCubeSpin, 0.01f, "A Cube or Half-Moon rotated in flight");
            Assert.LessOrEqual(worstConeRate, 120f * 1.02f, "A Cone turned faster than 120°/s");
            Assert.LessOrEqual(maxEdge, 0.15f + 1e-3f, "Hit feedback exceeded 15 % opacity");
            Assert.AreEqual(0, insideVisible, "A hazard was visible with the camera inside it");
        }

        // Cones only yaw. Quaternion.Angle's float acos over-reads small per-frame turns by up to ~5 % at 1–2 ms frames,
        // so measure heading via Atan2 instead (accurate to ~0.02 % there).
        static float YawDelta(Quaternion a, Quaternion b)
        {
            Vector3 fa = a * Vector3.forward, fb = b * Vector3.forward;
            return Mathf.Abs(Mathf.DeltaAngle(Mathf.Atan2(fa.x, fa.z) * Mathf.Rad2Deg, Mathf.Atan2(fb.x, fb.z) * Mathf.Rad2Deg));
        }

        [UnityTest]
        public IEnumerator InputStability_ReloadsWithMovingMouse_LogNoInputErrors()
        {
            // Any error/exception log fails a Unity test, so this passes only if the Input System stays quiet.
            for (int i = 0; i < 4; i++)
            {
                yield return LoadArena();
                run.waveDurationScale = 0.05f;
                run.BeginTrial();
                for (int f = 0; f < 40; f++)
                {
                    Set(mouse.position, new Vector2(400f + f * 7f, 300f + f * 3f));
                    Move(mouse.delta, new Vector2(3f, -1f));
                    if (run.State == RunState.Cards && f % 10 == 5) cards.Choose(0);
                    yield return null;
                }
            }
        }
    }
}
