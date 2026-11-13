using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace DeathDebt.Experimental.Tests.QA
{
    /// <summary>
    /// Independent QA for the Movement R&amp;D jump-forgiveness experiment (coyote time + jump buffering).
    /// Derived from requirements R-MOV-01..12 only. Deterministic: Time.captureDeltaTime = 1/60 and frame counting,
    /// no wall-clock waits. Timing windows are asserted with one-frame (1/60 s) tolerance, so inside-window presses
    /// are at least one frame inside and outside-window presses at least two frames outside the window.
    /// Frame bookkeeping: an input event queued after frame N's yield is processed by the motor in frame N+1.
    /// </summary>
    public class QA_MOV_JumpForgivenessTests : InputTestFixture
    {
        const string LabPath = "Assets/DeathDebt/Scenes/Experimental Scenes/MovementLab.unity";
        const float Dt = 1f / 60f;

        Keyboard kb;
        Gamepad pad;
        MovementLabController lab;
        FirstPersonPlayerMotor motor;
        readonly List<MovementFeelProfile> made = new List<MovementFeelProfile>();

        public override void Setup()
        {
            base.Setup();
            kb = InputSystem.AddDevice<Keyboard>();
            pad = InputSystem.AddDevice<Gamepad>();
            Time.captureDeltaTime = Dt;
        }

        public override void TearDown()
        {
            Time.captureDeltaTime = 0f;
            Time.timeScale = 1f;
            foreach (var p in made) if (p != null) Object.Destroy(p);
            made.Clear();
            base.TearDown();
        }

        // ------------------------------------------------------------------ helpers

        class Run
        {
            public int leftAt = -1;     // frame index (1-based) at which IsGrounded was first seen false
            public int landedAt = -1;   // frames after leftAt at which IsGrounded was first seen true again
            public int airFrames = -1;  // ground jump: frames from press queued until grounded again
            public float apex;          // ground jump: max height gained
            public float firstFrameLift;
            public readonly List<FirstPersonPlayerMotor.JumpKind> kinds = new List<FirstPersonPlayerMotor.JumpKind>();
        }

        class Comfort
        {
            public float maxRoll, maxEyeErr, maxFovErr, maxStepRatio;
            public int samples;
            float fov0;
            Vector3 last;
            bool has;
            public void Sample(FirstPersonPlayerMotor m)
            {
                var cam = m.cameraRig.Camera;
                var p = cam.transform.position;
                if (!has) { fov0 = cam.fieldOfView; last = p; has = true; return; }
                maxRoll = Mathf.Max(maxRoll, Mathf.Abs(Mathf.DeltaAngle(0f, cam.transform.eulerAngles.z)));
                maxEyeErr = Mathf.Max(maxEyeErr, Mathf.Abs(cam.transform.localPosition.y - m.tuning.eyeHeight));
                maxFovErr = Mathf.Max(maxFovErr, Mathf.Abs(cam.fieldOfView - fov0));
                float step = new Vector2(p.x - last.x, p.z - last.z).magnitude;
                float allowed = Mathf.Max(m.EffectiveMoveSpeed * Time.deltaTime, 1e-4f);
                maxStepRatio = Mathf.Max(maxStepRatio, step / allowed);
                last = p;
                samples++;
            }
        }

        MovementFeelProfile MakeProfile(float coyote = 0.10f, float buffer = 0.12f)
        {
            var p = ScriptableObject.CreateInstance<MovementFeelProfile>();
            p.jumpForgiveness = true;
            p.coyoteTime = coyote;
            p.jumpBufferTime = buffer;
            made.Add(p);
            return p;
        }

        void PressJump(bool gp) { if (gp) Press(pad.buttonSouth); else Press(kb.spaceKey); }
        void ReleaseJump(bool gp) { if (gp) Release(pad.buttonSouth); else Release(kb.spaceKey); }

        // Press seen by the motor m frames after the frame in which IsGrounded was first seen false.
        static int AfterLeaving(int m) => m - 1;
        // Press seen by the motor n frames before the landing frame (landing frame = calibrated landedAt).
        static int BeforeLanding(int landedAt, int n) => landedAt - n - 1;

        IEnumerator LoadLab()
        {
#if UNITY_EDITOR
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(
                LabPath, new LoadSceneParameters(LoadSceneMode.Single));
#else
            Assert.Ignore("Movement Lab tests are Editor-only.");
            yield break;
#endif
            lab = Object.FindFirstObjectByType<MovementLabController>();
            Assert.IsNotNull(lab, "MovementLabController in the lab scene");
            motor = lab.motor;
            Assert.IsNotNull(motor, "lab motor");
            for (int i = 0; i < 10; i++) yield return null;
            motor.InputEnabled = true;
        }

        IEnumerator LoadArena()
        {
            yield return SceneManager.LoadSceneAsync("Exp1B_Arena", LoadSceneMode.Single);
            Object.FindFirstObjectByType<RunStateMachine>().UseLegacyWaveLoop();
            var spawner = Object.FindFirstObjectByType<HazardSpawner>();
            if (spawner != null) spawner.spawningEnabled = false;
            motor = Object.FindFirstObjectByType<FirstPersonPlayerMotor>();
            Assert.IsNotNull(motor, "arena motor");
            for (int i = 0; i < 10; i++) yield return null;
            Time.timeScale = 1f;
            motor.InputEnabled = true;
        }

        void TeleportToStation(int i)
        {
            var s = lab.stations[i];
            motor.Teleport(s.position, s.eulerAngles.y);
        }

        /// <summary>
        /// Teleports to A_Ledge, holds W (walks off the ledge edge) and counts frames from the first frame IsGrounded
        /// is false. pressAt holds tick indices (frames since leaving, 0 = detection frame) at which a jump press is
        /// queued; the release is queued on the following tick (so pressAt entries must not be consecutive).
        /// </summary>
        IEnumerator Drop(Run r, ICollection<int> pressAt, bool gp = false, int endF = 90,
                         System.Action onFrame = null, System.Action<int> onTick = null)
        {
            TeleportToStation(1);
            for (int i = 0; i < 4; i++) yield return null;
            Assert.IsTrue(motor.IsGrounded, "starts grounded on the ledge");
            System.Action<FirstPersonPlayerMotor.JumpKind> h = k => r.kinds.Add(k);
            motor.Jumped += h;
            Press(kb.wKey);
            int frames = 0;
            while (frames < 250)
            {
                yield return null;
                frames++;
                onFrame?.Invoke();
                if (r.leftAt < 0 && !motor.IsGrounded) r.leftAt = frames;
                if (r.leftAt < 0) continue;
                int f = frames - r.leftAt;
                if (r.landedAt < 0 && f > 0 && motor.IsGrounded) r.landedAt = f;
                if (pressAt != null && pressAt.Contains(f)) PressJump(gp);
                else if (pressAt != null && pressAt.Contains(f - 1)) ReleaseJump(gp);
                onTick?.Invoke(f);
                if (f >= endF) break;
            }
            yield return null;
            Release(kb.wKey);
            yield return null;
            motor.Jumped -= h;
            Assert.GreaterOrEqual(r.leftAt, 0, "player walked off the ledge");
        }

        /// <summary>Flat-lane grounded jump on A_Lane; cal.airFrames (measured 30 at 60 Hz) is the landing frame used for buffer windows.</summary>
        IEnumerator CalibrateLane(Run cal)
        {
            var st = lab.stations[0];
            yield return GroundJump(cal, false, st.position, st.eulerAngles.y);
            Assert.GreaterOrEqual(cal.airFrames, 20, "lane jump airtime long enough for the window tests to be well posed");
        }

        /// <summary>Lane jump with a second press seen n frames before landing (calibrated landing frame L).</summary>
        IEnumerator LaneBuffered(Run r, int L, int n, bool gp = false, System.Action onFrame = null,
                                 System.Action<int> onTick = null, bool walk = false)
        {
            var st = lab.stations[0];
            yield return GroundJump(r, gp, st.position, st.eulerAngles.y, BeforeLanding(L, n), onFrame, onTick, walk);
        }

        /// <summary>Grounded press at pos; measures lift, apex and airtime. latePress = frames after the press at which a second press is queued (-1 none).</summary>
        IEnumerator GroundJump(Run r, bool gp, Vector3 pos, float yaw, int latePress = -1, System.Action onFrame = null,
                              System.Action<int> onTick = null, bool walk = false)
        {
            motor.Teleport(pos, yaw);
            for (int i = 0; i < 6; i++) yield return null;
            Assert.IsTrue(motor.IsGrounded, "grounded before the press");
            if (walk) { Press(kb.wKey); yield return null; yield return null; }
            float y0 = motor.transform.position.y;
            System.Action<FirstPersonPlayerMotor.JumpKind> h = k => r.kinds.Add(k);
            motor.Jumped += h;
            PressJump(gp);
            bool wasAir = false;
            int landed = -1;
            for (int frames = 1; frames <= 150; frames++)
            {
                yield return null;
                onFrame?.Invoke();
                onTick?.Invoke(frames);
                float dy = motor.transform.position.y - y0;
                if (frames == 1) r.firstFrameLift = dy;
                r.apex = Mathf.Max(r.apex, dy);
                if (frames == 1) ReleaseJump(gp);
                if (latePress >= 0 && frames == latePress) PressJump(gp);
                else if (latePress >= 0 && frames == latePress + 1) ReleaseJump(gp);
                if (!motor.IsGrounded) wasAir = true;
                else if (wasAir && landed < 0) { landed = frames; r.airFrames = frames; }
                if (landed > 0 && frames >= landed + 30) break;
            }
            if (walk) { yield return null; Release(kb.wKey); yield return null; }
            motor.Jumped -= h;
        }

        // ------------------------------------------------------------------ tests

        // R-MOV-01 / R-MOV-20 (HCD decision DV-05: production ships the PlayerMovement profile)
        [UnityTest]
        public IEnumerator QA_MOV_01_ProductionArena_PlayerMovementProfile_ProductionJumpFeel()
        {
            yield return LoadArena();
            QA_MOV_ProductionProfileCheck.Assert(motor);
            var r = new Run();
            yield return GroundJump(r, false, Vector3.zero, 0f);
            CollectionAssert.AreEqual(new[] { FirstPersonPlayerMotor.JumpKind.Grounded }, r.kinds, "grounded press takes off as Grounded");
            Assert.Greater(r.firstFrameLift, 0.01f, "grounded press lifts on the same frame it is seen");
            Assert.AreEqual(motor.tuning.jumpHeight, r.apex, 0.06f, "production apex");
        }

        // R-MOV-21: the shipped game buffers a press made just before landing
        [UnityTest]
        public IEnumerator QA_MOV_21_ProductionArena_BufferedJumpFiresOnLanding()
        {
            yield return LoadArena();
            QA_MOV_ProductionProfileCheck.Assert(motor);
            var cal = new Run();
            yield return GroundJump(cal, false, Vector3.zero, 0f);
            Assert.GreaterOrEqual(cal.airFrames, 20, "arena jump airtime");

            var r = new Run();
            yield return GroundJump(r, false, Vector3.zero, 0f, latePress: BeforeLanding(cal.airFrames, 3));
            CollectionAssert.AreEqual(new[] { FirstPersonPlayerMotor.JumpKind.Grounded, FirstPersonPlayerMotor.JumpKind.Buffered },
                r.kinds, "press 3 frames before landing fires on landing in production");
        }

        // R-MOV-22: production comfort contract during the same jumps
        [UnityTest]
        public IEnumerator QA_MOV_22_ProductionArena_ComfortContract_DuringGroundedAndBufferedJumps()
        {
            yield return LoadArena();
            var start = new Vector3(0f, 0f, -3f);
            var cal = new Run();
            yield return GroundJump(cal, false, start, 0f);

            var cg = new Comfort();
            var g = new Run();
            yield return GroundJump(g, false, start, 0f, onFrame: () => cg.Sample(motor), walk: true);
            AssertComfort(cg, "production grounded jump");
            Assert.AreEqual(1, g.kinds.Count);

            var cb = new Comfort();
            var b = new Run();
            yield return GroundJump(b, false, start, 0f, BeforeLanding(cal.airFrames, 3), () => cb.Sample(motor), null, true);
            AssertComfort(cb, "production buffered jump");
            Assert.AreEqual(2, b.kinds.Count, "grounded + buffered takeoff");
        }

        // R-MOV-02
        [UnityTest]
        public IEnumerator QA_MOV_02_Baseline_NoCoyote_NoBuffer_GroundedJumpStillWorks()
        {
            yield return LoadLab();
            Assert.IsFalse(lab.baselineProfile.jumpForgiveness, "baseline asset has forgiveness off");
            motor.feel = lab.baselineProfile; // HCD decision: the lab now starts on Experimental; this test sets its Baseline precondition explicitly
            Assert.AreSame(lab.baselineProfile, motor.feel, "baseline profile assigned");

            var ground = new Run();
            yield return CalibrateLane(ground);
            CollectionAssert.AreEqual(new[] { FirstPersonPlayerMotor.JumpKind.Grounded }, ground.kinds, "grounded press still jumps");

            var coyote = new Run();
            yield return Drop(coyote, new[] { AfterLeaving(2) });
            Assert.AreEqual(0, coyote.kinds.Count, "baseline: no jump after walking off a ledge");

            var buffered = new Run();
            yield return LaneBuffered(buffered, ground.airFrames, 3);
            CollectionAssert.AreEqual(new[] { FirstPersonPlayerMotor.JumpKind.Grounded }, buffered.kinds, "baseline: a press shortly before landing never jumps on landing");
        }

        // R-MOV-03 (window edge): ledge drop, buffer off to isolate coyote
        [UnityTest]
        public IEnumerator QA_MOV_03_Coyote_InsideWindowJumps_OneFramePastEdgeDoesNot()
        {
            yield return LoadLab();
            motor.feel = MakeProfile(coyote: 0.10f, buffer: 0f);

            foreach (int m in new[] { 1, 5 }) // 1/60 s and 5/60 s after leaving: inside 0.10 s
            {
                var r = new Run();
                yield return Drop(r, new[] { AfterLeaving(m) });
                CollectionAssert.AreEqual(new[] { FirstPersonPlayerMotor.JumpKind.Coyote }, r.kinds, $"press {m} frame(s) after leaving takes off as Coyote");
            }
            var late = new Run();
            yield return Drop(late, new[] { AfterLeaving(8) }); // 8/60 = 0.133 s > 0.10 s + one frame
            Assert.AreEqual(0, late.kinds.Count, "press 8 frames after leaving is outside the coyote window");
        }

        // R-MOV-03 (no coyote after a jump)
        [UnityTest]
        public IEnumerator QA_MOV_03b_NoCoyoteAfterJump_NoDoubleJump()
        {
            yield return LoadLab();
            motor.feel = MakeProfile();
            var r = new Run();
            // grounded takeoff, then a second press 3 frames later (well inside 0.10 s of leaving the ground)
            yield return GroundJump(r, false, lab.stations[0].position, lab.stations[0].eulerAngles.y, latePress: 4);
            CollectionAssert.AreEqual(new[] { FirstPersonPlayerMotor.JumpKind.Grounded }, r.kinds, "no double jump via coyote");
            Assert.AreEqual(motor.tuning.jumpHeight, r.apex, 0.06f, "apex unchanged by the mid-air press");
        }

        // R-MOV-04 (window edge): landing cases use the flat-lane jump (airtime 30 frames)
        [UnityTest]
        public IEnumerator QA_MOV_04_Buffer_InsideWindowJumpsOnLanding_EarlierDoesNot()
        {
            yield return LoadLab();
            motor.feel = MakeProfile(coyote: 0f, buffer: 0.12f);
            var cal = new Run();
            yield return CalibrateLane(cal);

            foreach (int n in new[] { 2, 6 }) // 2/60 and 6/60 = 0.10 s before landing: inside 0.12 s
            {
                var r = new Run();
                yield return LaneBuffered(r, cal.airFrames, n);
                CollectionAssert.AreEqual(new[] { FirstPersonPlayerMotor.JumpKind.Grounded, FirstPersonPlayerMotor.JumpKind.Buffered },
                    r.kinds, $"press {n} frame(s) before landing takes off on landing as Buffered");
            }
            var early = new Run();
            yield return LaneBuffered(early, cal.airFrames, 9); // 0.15 s > 0.12 s + one frame
            CollectionAssert.AreEqual(new[] { FirstPersonPlayerMotor.JumpKind.Grounded }, early.kinds, "press 9 frames before landing is outside the buffer window");
        }

        // R-MOV-05
        [UnityTest]
        public IEnumerator QA_MOV_05_GroundedPress_SameFrameLift_ApexAndAirtimeUnchanged()
        {
            yield return LoadLab();
            var st = lab.stations[0];
            var b = new Run();
            yield return GroundJump(b, false, st.position, st.eulerAngles.y);
            motor.feel = MakeProfile();
            var f = new Run();
            yield return GroundJump(f, false, st.position, st.eulerAngles.y);

            Assert.Greater(f.firstFrameLift, 0.01f, "lifts on the same frame the press is seen");
            Assert.AreEqual(motor.tuning.jumpHeight, f.apex, 0.06f, "forgiveness apex");
            Assert.AreEqual(b.airFrames, f.airFrames, 1, "airtime within one frame of baseline");
            CollectionAssert.AreEqual(new[] { FirstPersonPlayerMotor.JumpKind.Grounded }, f.kinds);
        }

        // R-MOV-06
        [UnityTest]
        public IEnumerator QA_MOV_06_AtMostOneTakeoffPerContactAndPerPress()
        {
            yield return LoadLab();
            motor.feel = MakeProfile(coyote: 0.10f, buffer: 0f);

            // Press spam inside the coyote window: one takeoff, then no more until the next ground contact.
            var spam = new Run();
            yield return Drop(spam, new[] { 0, 2, 4, 6 });
            CollectionAssert.AreEqual(new[] { FirstPersonPlayerMotor.JumpKind.Coyote }, spam.kinds, "one takeoff for the whole airborne period");

            // One press held down through the landing: still one takeoff per press.
            motor.feel = MakeProfile();
            var st = lab.stations[0];
            motor.Teleport(st.position, st.eulerAngles.y);
            for (int i = 0; i < 6; i++) yield return null;
            int count = 0;
            System.Action<FirstPersonPlayerMotor.JumpKind> h = k => count++;
            motor.Jumped += h;
            Press(kb.spaceKey);
            for (int i = 0; i < 80; i++) yield return null;
            Release(kb.spaceKey);
            yield return null;
            motor.Jumped -= h;
            Assert.AreEqual(1, count, "holding the key does not re-trigger takeoffs on landing");
        }

        // R-MOV-07
        [UnityTest]
        public IEnumerator QA_MOV_07_BufferedPress_DiscardedWhenInputDisabled()
        {
            yield return LoadLab();
            motor.feel = MakeProfile(coyote: 0f, buffer: 0.12f);
            var cal = new Run();
            yield return CalibrateLane(cal);
            int L = cal.airFrames;
            int pressTick = BeforeLanding(L, 5);

            var control = new Run(); // control: same timing without disabling input does buffer-jump
            yield return LaneBuffered(control, L, 5);
            CollectionAssert.AreEqual(new[] { FirstPersonPlayerMotor.JumpKind.Grounded, FirstPersonPlayerMotor.JumpKind.Buffered },
                control.kinds, "control: press 5 frames before landing buffers");

            var r = new Run();
            yield return LaneBuffered(r, L, 5, onTick: f =>
            {
                if (f == pressTick + 1) motor.InputEnabled = false;      // press has been seen and buffered
                else if (f == pressTick + 2) motor.InputEnabled = true;  // re-enabled before landing
            });
            motor.InputEnabled = true;
            CollectionAssert.AreEqual(new[] { FirstPersonPlayerMotor.JumpKind.Grounded }, r.kinds, "buffered press must be discarded by an input-disabled period");
        }

        // R-MOV-07
        [UnityTest]
        public IEnumerator QA_MOV_07b_BufferedPress_DiscardedOnTeleport()
        {
            yield return LoadLab();
            motor.feel = MakeProfile(coyote: 0f, buffer: 0.12f);
            var cal = new Run();
            yield return CalibrateLane(cal);
            int L = cal.airFrames;
            int pressTick = BeforeLanding(L, 5);

            var r = new Run();
            var lane = lab.stations[0];
            yield return LaneBuffered(r, L, 5, onTick: f =>
            {
                if (f == pressTick + 1) motor.Teleport(lane.position, lane.eulerAngles.y); // restart while a press is buffered
            });
            CollectionAssert.AreEqual(new[] { FirstPersonPlayerMotor.JumpKind.Grounded }, r.kinds, "no buffered takeoff after Teleport (restart)");
        }

        // R-MOV-08
        [UnityTest]
        public IEnumerator QA_MOV_08_JumpedEvent_ReportsGroundedCoyoteBuffered()
        {
            yield return LoadLab();
            motor.feel = MakeProfile();
            var g = new Run();
            yield return CalibrateLane(g);
            CollectionAssert.AreEqual(new[] { FirstPersonPlayerMotor.JumpKind.Grounded }, g.kinds);

            var c = new Run();
            yield return Drop(c, new[] { AfterLeaving(3) });
            CollectionAssert.AreEqual(new[] { FirstPersonPlayerMotor.JumpKind.Coyote }, c.kinds);

            var b = new Run();
            yield return LaneBuffered(b, g.airFrames, 4);
            CollectionAssert.AreEqual(new[] { FirstPersonPlayerMotor.JumpKind.Grounded, FirstPersonPlayerMotor.JumpKind.Buffered }, b.kinds);
        }

        // R-MOV-09
        [UnityTest]
        public IEnumerator QA_MOV_09_GamepadParity_CoyoteAndBuffer_ButtonSouth()
        {
            yield return LoadLab();
            var cal = new Run();
            yield return CalibrateLane(cal);

            motor.feel = lab.baselineProfile;
            var off = new Run();
            yield return Drop(off, new[] { AfterLeaving(3) }, gp: true);
            Assert.AreEqual(0, off.kinds.Count, "baseline: gamepad press after leaving a ledge does not jump");

            motor.feel = MakeProfile();
            var c = new Run();
            yield return Drop(c, new[] { AfterLeaving(3) }, gp: true);
            CollectionAssert.AreEqual(new[] { FirstPersonPlayerMotor.JumpKind.Coyote }, c.kinds, "gamepad coyote");

            var b = new Run();
            yield return LaneBuffered(b, cal.airFrames, 4, gp: true);
            CollectionAssert.AreEqual(new[] { FirstPersonPlayerMotor.JumpKind.Grounded, FirstPersonPlayerMotor.JumpKind.Buffered }, b.kinds, "gamepad buffered (first takeoff is also via buttonSouth)");
        }

        // R-MOV-10
        [UnityTest]
        public IEnumerator QA_MOV_10_ComfortContract_DuringGroundedCoyoteAndBufferedJumps()
        {
            yield return LoadLab();
            motor.feel = MakeProfile();
            var st = lab.stations[0];

            var cg = new Comfort();
            var g = new Run();
            yield return GroundJump(g, false, st.position, st.eulerAngles.y, onFrame: () => cg.Sample(motor), walk: true);
            AssertComfort(cg, "grounded jump");
            Assert.AreEqual(1, g.kinds.Count);

            var cc = new Comfort();
            var c = new Run();
            yield return Drop(c, new[] { AfterLeaving(3) }, onFrame: () => cc.Sample(motor));
            AssertComfort(cc, "coyote jump");
            Assert.AreEqual(1, c.kinds.Count);

            var cb = new Comfort();
            var b = new Run();
            yield return LaneBuffered(b, g.airFrames, 4, onFrame: () => cb.Sample(motor), walk: true);
            AssertComfort(cb, "buffered jump");
            Assert.AreEqual(2, b.kinds.Count, "grounded + buffered takeoff");
        }

        void AssertComfort(Comfort c, string label)
        {
            Assert.Greater(c.samples, 20, label + ": sampled");
            Assert.Less(c.maxRoll, 0.01f, label + ": camera roll stays 0");
            Assert.Less(c.maxEyeErr, 0.005f, label + ": eye local Y = tuning.eyeHeight");
            Assert.Less(c.maxFovErr, 0.001f, label + ": FOV unchanged");
            Assert.LessOrEqual(c.maxStepRatio, 1.05f, label + ": horizontal camera step <= EffectiveMoveSpeed*dt*1.05");
        }

        // R-MOV-11
        [UnityTest]
        public IEnumerator QA_MOV_11_Isolation_LabNotInBuild_ArenaHasNoLabComponents()
        {
#if UNITY_EDITOR
            foreach (var s in UnityEditor.EditorBuildSettings.scenes)
                Assert.IsFalse(s.path.Contains("MovementLab"), "lab scene must not be in Build Settings: " + s.path);
#endif
            yield return LoadArena();
            Assert.IsNull(Object.FindFirstObjectByType<MovementLabController>(), "no MovementLabController in Exp1B_Arena");
            foreach (var mb in Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (mb == null) continue;
                string n = mb.GetType().Name;
                Assert.AreNotEqual("MovementLabController", n, "arena component");
                Assert.AreNotEqual("MovementTelemetry", n, "arena component");
            }
        }

        // R-MOV-13 (HCD decision: open-course lab, no arena or hazards, starts on Experimental at A_Lane)
        [UnityTest]
        public IEnumerator QA_MOV_13_OpenCourseLab_NoArenaNoHazards_StartsOnLaneExperimental_LaneIsOpen()
        {
            yield return LoadLab();
            foreach (var go in Object.FindObjectsByType<GameObject>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                Assert.IsFalse(go.name.StartsWith("Arena"), "no arena object in the lab: " + go.name);
            Assert.IsNull(Object.FindFirstObjectByType<HazardSpawner>(FindObjectsInactive.Include), "no HazardSpawner in the lab");

            Assert.AreSame(lab.experimentalProfile, motor.feel, "starts on the experimental profile");
            Assert.IsTrue(lab.ExperimentalActive);
            var lane = lab.stations[0];
            Assert.AreEqual("A_Lane", lane.name);
            var p0 = motor.transform.position;
            Assert.Less(new Vector2(p0.x - lane.position.x, p0.z - lane.position.z).magnitude, 1f, "starts at the lane station");
            Assert.IsTrue(motor.IsGrounded, "grounded at start");

            Press(kb.wKey);
            for (int i = 0; i < 60; i++) yield return null;
            Release(kb.wKey);
            yield return null;
            Assert.Greater(motor.transform.position.z - p0.z, 5f, "W for 60 frames moves > 5 m down +Z, unblocked");
        }

        // R-MOV-12
        [UnityTest]
        public IEnumerator QA_MOV_12_ToggleProfile_TakesEffectOnNextJump_NoRestart()
        {
            yield return LoadLab();
            Assert.IsTrue(lab.experimentalProfile.jumpForgiveness, "experimental profile has forgiveness on");
            if (lab.ExperimentalActive) lab.ToggleProfile(); // lab now starts on Experimental (HCD decision): start from Baseline explicitly
            Assert.IsFalse(lab.ExperimentalActive);
            Assert.AreSame(lab.baselineProfile, motor.feel);

            var off = new Run();
            yield return Drop(off, new[] { AfterLeaving(3) });
            Assert.AreEqual(0, off.kinds.Count, "baseline active: no coyote");

            lab.ToggleProfile();
            Assert.IsTrue(lab.ExperimentalActive);
            Assert.AreSame(lab.experimentalProfile, motor.feel);
            var on = new Run();
            yield return Drop(on, new[] { AfterLeaving(3) });
            CollectionAssert.AreEqual(new[] { FirstPersonPlayerMotor.JumpKind.Coyote }, on.kinds, "experimental active: coyote works immediately");

            lab.ToggleProfile();
            Assert.IsFalse(lab.ExperimentalActive);
            var back = new Run();
            yield return Drop(back, new[] { AfterLeaving(3) });
            Assert.AreEqual(0, back.kinds.Count, "toggled back: baseline behaviour again");
        }
    }
    /// <summary>R-MOV-20: the shipped arena motor carries the PlayerMovement profile (HCD decision DV-05).</summary>
    internal static class QA_MOV_ProductionProfileCheck
    {
        public static void Assert(FirstPersonPlayerMotor m)
        {
            var f = m.feel;
            NUnit.Framework.Assert.IsNotNull(f, "arena motor.feel is the PlayerMovement profile");
            NUnit.Framework.Assert.AreEqual("PlayerMovement", f.name, "profile asset name");
#if UNITY_EDITOR
            NUnit.Framework.Assert.AreEqual("Assets/DeathDebt/Settings/PlayerMovement.asset", UnityEditor.AssetDatabase.GetAssetPath(f), "profile asset path");
#endif
            NUnit.Framework.Assert.AreNotEqual("Movement_Baseline", f.name, "not a lab profile");
            NUnit.Framework.Assert.AreNotEqual("Movement_Experimental", f.name, "not a lab profile");
            NUnit.Framework.Assert.IsTrue(f.overrideMovement, "override on");
            NUnit.Framework.Assert.AreEqual(6.5f, f.moveSpeed, 1e-4f);
            NUnit.Framework.Assert.AreEqual(0.65f, f.jumpHeight, 1e-4f);
            NUnit.Framework.Assert.AreEqual(-20f, f.gravity, 1e-4f);
            NUnit.Framework.Assert.IsTrue(f.jumpForgiveness, "forgiveness on");
            NUnit.Framework.Assert.AreEqual(0.10f, f.coyoteTime, 1e-4f);
            NUnit.Framework.Assert.AreEqual(0.12f, f.jumpBufferTime, 1e-4f);
            NUnit.Framework.Assert.AreEqual(m.tuning.moveSpeed, f.moveSpeed, 1e-4f, "identical to ExperimentTuning");
            NUnit.Framework.Assert.AreEqual(m.tuning.jumpHeight, f.jumpHeight, 1e-4f);
            NUnit.Framework.Assert.AreEqual(m.tuning.gravity, f.gravity, 1e-4f);
            float keep = m.speedMultiplier;
            m.speedMultiplier = 1f;
            float e1 = m.EffectiveMoveSpeed;
            m.speedMultiplier = 2f;
            float e2 = m.EffectiveMoveSpeed;
            m.speedMultiplier = keep;
            NUnit.Framework.Assert.AreEqual(6.5f, e1, 0.001f, "EffectiveMoveSpeed = 6.5 x multipliers (1x reading)");
            NUnit.Framework.Assert.AreEqual(e1 * 2f, e2, 0.001f, "scales with speedMultiplier");
        }
    }
}
