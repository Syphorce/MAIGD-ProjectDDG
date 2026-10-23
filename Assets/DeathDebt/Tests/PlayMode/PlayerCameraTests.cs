using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace DeathDebt.Tests
{
    /// <summary>
    /// Automated proxies for GDD v1.1 U01–U03 plus wall/pitch/restart checks.
    /// They do not replace the human comfort check (U23).
    /// </summary>
    public class PlayerCameraTests : InputTestFixture
    {
        const string SceneName = "Exp1B_Arena";

        Keyboard keyboard;
        Mouse mouse;
        FirstPersonPlayerMotor motor;
        CameraComfortController rig;
        ComfortSettingsService comfort;
        RestartController restart;

        public override void Setup()
        {
            base.Setup();
            keyboard = InputSystem.AddDevice<Keyboard>();
            mouse = InputSystem.AddDevice<Mouse>();
        }

        IEnumerator LoadArena()
        {
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
            UnityEngine.Object.FindFirstObjectByType<RunStateMachine>().UseLegacyWaveLoop(); // G2: the arena now runs the normal path; these tests cover the legacy wave loop
            motor = Object.FindFirstObjectByType<FirstPersonPlayerMotor>();
            rig = Object.FindFirstObjectByType<CameraComfortController>();
            comfort = Object.FindFirstObjectByType<ComfortSettingsService>();
            restart = Object.FindFirstObjectByType<RestartController>();
            Assert.IsNotNull(motor, "Player motor missing from scene");
            // Never write the tester's PlayerPrefs from tests; start from GDD defaults.
            comfort.persist = false;
            comfort.Load();
            // Let the controller settle onto the floor.
            for (int i = 0; i < 10; i++) yield return null;
        }

        static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        [UnityTest]
        public IEnumerator U01_SpawnPose_EyeHeightFovRoll_NoIdleMotion()
        {
            yield return LoadArena();
            var cam = rig.Camera;
            Assert.AreEqual(1.65f, cam.transform.position.y, 0.03f, "Standing eye height");
            Assert.AreEqual(70f, cam.fieldOfView, 0.01f, "Default FOV");
            Assert.AreEqual(0f, cam.transform.eulerAngles.z, 0.01f, "Roll");
            Assert.IsFalse(cam.GetComponent<UniversalAdditionalCameraData>().renderPostProcessing, "Post-processing must be off");
            Assert.AreEqual(0, Object.FindObjectsByType<Volume>(FindObjectsSortMode.None).Length, "No post-processing volumes in the arena");

            var pos = cam.transform.position;
            var rot = cam.transform.rotation;
            float t = 0f;
            while (t < 2f) { t += Time.deltaTime; yield return null; }
            Assert.Less(Vector3.Distance(pos, cam.transform.position), 0.001f, "Camera drifted while idle");
            Assert.Less(Quaternion.Angle(rot, cam.transform.rotation), 0.01f, "Camera rotated while idle");
        }

        [UnityTest]
        public IEnumerator U03_WalkForward_MatchesSpeedAlongFacing()
        {
            yield return LoadArena();
            var start = motor.transform.position;
            var forward = motor.transform.forward;
            Press(keyboard.wKey);
            float t = 0f;
            while (t < 1f) { t += Time.deltaTime; yield return null; }
            Release(keyboard.wKey);
            var moved = Flat(motor.transform.position - start);
            float expected = motor.tuning.moveSpeed * t;
            Assert.AreEqual(expected, moved.magnitude, expected * 0.1f, "Distance after ~1 s");
            Assert.Greater(Vector3.Dot(moved.normalized, forward), 0.99f, "Moved along facing");
        }

        [UnityTest]
        public IEnumerator U03_Strafe_NoRollNoBob_FixedEyeOffset()
        {
            yield return LoadArena();
            var cam = rig.Camera;
            var yawBefore = motor.Yaw;
            Press(keyboard.dKey);
            float t = 0f;
            float maxRoll = 0f, maxOffsetError = 0f;
            while (t < 1f)
            {
                t += Time.deltaTime;
                yield return null;
                maxRoll = Mathf.Max(maxRoll, Mathf.Abs(Mathf.DeltaAngle(0f, cam.transform.eulerAngles.z)));
                maxOffsetError = Mathf.Max(maxOffsetError, Mathf.Abs(cam.transform.localPosition.y - motor.tuning.eyeHeight));
            }
            Release(keyboard.dKey);
            Assert.AreEqual(0f, maxRoll, 0.001f, "Camera rolled while strafing");
            Assert.AreEqual(0f, maxOffsetError, 0.0001f, "Camera bobbed while strafing");
            Assert.AreEqual(yawBefore, motor.Yaw, 0.001f, "Strafing changed yaw");
            Assert.AreEqual(70f, cam.fieldOfView, 0.01f, "FOV changed while moving");
        }

        [UnityTest]
        public IEnumerator U03_Jump_ReachesConfiguredApex_AndLands()
        {
            yield return LoadArena();
            float floorY = motor.transform.position.y;
            PressAndRelease(keyboard.spaceKey);
            float apex = floorY, t = 0f;
            while (t < 1.2f)
            {
                t += Time.deltaTime;
                yield return null;
                apex = Mathf.Max(apex, motor.transform.position.y);
            }
            Assert.AreEqual(motor.tuning.jumpHeight, apex - floorY, 0.06f, "Jump apex");
            Assert.IsTrue(motor.IsGrounded, "Landed");
            Assert.AreEqual(floorY, motor.transform.position.y, 0.02f, "Back on the floor");
            Assert.AreEqual(70f, rig.Camera.fieldOfView, 0.01f, "FOV changed during jump");
        }

        [UnityTest]
        public IEnumerator Wall_BlocksMovement_AtArenaRadius()
        {
            yield return LoadArena();
            Press(keyboard.wKey);
            float t = 0f;
            while (t < 3f) { t += Time.deltaTime; yield return null; } // 13 m at 6.5 m/s needs 2 s
            Release(keyboard.wKey);
            float r = Flat(motor.transform.position).magnitude;
            float limit = motor.tuning.arenaRadius - motor.tuning.playerRadius;
            Assert.LessOrEqual(r, limit + 0.03f, "Escaped through the wall");
            Assert.Greater(r, limit - 0.2f, "Stopped short of the wall");
        }

        [UnityTest]
        public IEnumerator Pillar_BlocksMovement()
        {
            yield return LoadArena();
            var t = motor.tuning;
            Assume.That(t.pillarCount, Is.GreaterThan(0));
            // Face the first pillar (on the pillarAngleOffset bearing) and walk into it.
            motor.Teleport(restart.spawnPoint.position, t.pillarAngleOffset);
            yield return null;
            Press(keyboard.wKey);
            float time = 0f;
            while (time < 1.5f) { time += Time.deltaTime; yield return null; }
            Release(keyboard.wKey);
            float r = Flat(motor.transform.position).magnitude;
            float contact = t.pillarRingRadius - t.pillarRadius - t.playerRadius;
            Assert.LessOrEqual(r, contact + 0.05f, "Walked through a pillar");
            Assert.Greater(r, contact - 0.3f, "Stopped well short of the pillar");
        }

        [UnityTest]
        public IEnumerator Look_MouseYawsBody_PitchClamps_RollZero()
        {
            yield return LoadArena();
            float yaw0 = motor.Yaw;
            // 100 counts * 0.1 deg/count = 10 degrees of yaw.
            Set(mouse.delta, new Vector2(100f, 0f));
            yield return null;
            Set(mouse.delta, Vector2.zero);
            yield return null;
            Assert.AreEqual(10f, Mathf.DeltaAngle(yaw0, motor.Yaw), 0.5f, "Yaw from mouse");

            for (int i = 0; i < 10; i++) { Set(mouse.delta, new Vector2(0f, 500f)); yield return null; }
            Set(mouse.delta, Vector2.zero);
            yield return null;
            Assert.AreEqual(75f, rig.Pitch, 0.01f, "Pitch up clamps at +75");

            for (int i = 0; i < 20; i++) { Set(mouse.delta, new Vector2(0f, -500f)); yield return null; }
            Set(mouse.delta, Vector2.zero);
            yield return null;
            Assert.AreEqual(-75f, rig.Pitch, 0.01f, "Pitch down clamps at -75");
            Assert.AreEqual(0f, Mathf.DeltaAngle(0f, rig.Camera.transform.eulerAngles.z), 0.01f, "Roll");
        }

        [UnityTest]
        public IEnumerator Pause_FreezesPlayerAndTime_FreesCursor_ResumeRestores()
        {
            yield return LoadArena();
            var pause = Object.FindFirstObjectByType<PauseController>();
            var input = Object.FindFirstObjectByType<InputRouter>();

            PressAndRelease(keyboard.escapeKey);
            yield return null;
            Assert.IsTrue(pause.IsPaused, "Escape pauses");
            Assert.AreEqual(0f, Time.timeScale, "Simulation time stops");
            Assert.AreEqual(InputRouter.Mode.Menu, input.CurrentMode, "Menu input map active");
            Assert.AreEqual(CursorLockMode.None, Cursor.lockState, "Cursor freed");

            var before = motor.transform.position;
            Press(keyboard.wKey);
            for (int i = 0; i < 20; i++) yield return null;
            Release(keyboard.wKey);
            Set(mouse.delta, new Vector2(200f, 0f));
            float yaw = motor.Yaw;
            yield return null;
            Set(mouse.delta, Vector2.zero);
            Assert.Less(Vector3.Distance(before, motor.transform.position), 0.001f, "Player moved while paused");
            Assert.AreEqual(yaw, motor.Yaw, 0.001f, "Player looked while paused");

            PressAndRelease(keyboard.escapeKey);
            yield return null;
            Assert.IsFalse(pause.IsPaused, "Escape resumes");
            Assert.AreEqual(1f, Time.timeScale, "Time restored");
            Assert.AreEqual(InputRouter.Mode.Gameplay, input.CurrentMode, "Gameplay input map active");
        }

        [UnityTest]
        public IEnumerator PauseMenu_Restart_ResumesAtSpawn()
        {
            yield return LoadArena();
            var pause = Object.FindFirstObjectByType<PauseController>();
            Press(keyboard.wKey);
            float t = 0f;
            while (t < 0.5f) { t += Time.deltaTime; yield return null; }
            Release(keyboard.wKey);
            // Fixture keyboard events carry full device state; let the release apply before the next key event.
            yield return null;
            PressAndRelease(keyboard.escapeKey);
            yield return null;
            PressAndRelease(keyboard.rKey);
            var input = Object.FindFirstObjectByType<InputRouter>();
            var trace = new System.Text.StringBuilder();
            for (int i = 0; i < 3; i++)
            {
                yield return null;
                trace.Append($"[f{i} paused={pause.IsPaused} wKey={keyboard.wKey.isPressed} move={input.Move.ReadValue<Vector2>()} pos={motor.transform.position:F3}] ");
            }
            Assert.IsFalse(pause.IsPaused, "Restart from menu resumes play");
            Assert.AreEqual(1f, Time.timeScale);
            Assert.Less(Flat(motor.transform.position - restart.spawnPoint.position).magnitude, 0.01f, "At spawn " + trace);
        }

        [UnityTest]
        public IEnumerator Restart_ReturnsToSpawn_KeepsComfortSettings()
        {
            yield return LoadArena();
            var spawn = restart.spawnPoint;
            comfort.SetFieldOfView(80f);
            Press(keyboard.wKey);
            float t = 0f;
            while (t < 0.5f) { t += Time.deltaTime; yield return null; }
            Release(keyboard.wKey);
            Set(mouse.delta, new Vector2(300f, 200f));
            yield return null;
            Set(mouse.delta, Vector2.zero);
            yield return null;

            PressAndRelease(keyboard.rKey);
            yield return null;
            yield return null;
            Assert.Less(Vector3.Distance(Flat(spawn.position), Flat(motor.transform.position)), 0.01f, "Back at spawn");
            Assert.AreEqual(spawn.eulerAngles.y, motor.Yaw, 0.01f, "Spawn facing");
            Assert.AreEqual(0f, rig.Pitch, 0.01f, "Pitch reset");
            Assert.AreEqual(80f, rig.Camera.fieldOfView, 0.01f, "Comfort FOV must survive restart");
        }
    }
}
