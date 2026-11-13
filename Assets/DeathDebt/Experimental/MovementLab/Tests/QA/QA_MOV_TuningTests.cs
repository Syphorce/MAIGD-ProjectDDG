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
    /// Independent QA for the lab's tunable movement parameters (R-MOV-14..19). Derived from requirements only.
    /// Throwaway MovementFeelProfile instances are used everywhere; the real profile assets are never mutated.
    /// Deterministic: Time.captureDeltaTime = 1/60 and frame counting.
    /// </summary>
    public class QA_MOV_TuningTests : InputTestFixture
    {
        const string LabPath = "Assets/DeathDebt/Scenes/Experimental Scenes/MovementLab.unity";
        const float Dt = 1f / 60f;

        Keyboard kb;
        MovementLabController lab;
        FirstPersonPlayerMotor motor;
        readonly List<MovementFeelProfile> made = new List<MovementFeelProfile>();

        public override void Setup()
        {
            base.Setup();
            kb = InputSystem.AddDevice<Keyboard>();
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

        MovementFeelProfile Make(bool overrideOn, float speed, float jump, float gravity, bool forgiveness = false)
        {
            var p = ScriptableObject.CreateInstance<MovementFeelProfile>();
            p.overrideMovement = overrideOn;
            p.moveSpeed = speed;
            p.jumpHeight = jump;
            p.gravity = gravity;
            p.jumpForgiveness = forgiveness;
            made.Add(p);
            return p;
        }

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

        void ToLane()
        {
            var s = lab.stations[0];
            motor.Teleport(s.position, s.eulerAngles.y);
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

        class Meas
        {
            public float speed;     // m/s horizontal over the window
            public float effective; // EffectiveMoveSpeed read at the end of the window
            public float apex;
            public int airFrames = -1;
        }

        /// <summary>Walks W on the lane: 20 frames to settle, then measures horizontal speed over the next 30 frames.</summary>
        IEnumerator MeasureWalk(Meas m)
        {
            ToLane();
            for (int i = 0; i < 6; i++) yield return null;
            Press(kb.wKey);
            for (int i = 0; i < 20; i++) yield return null;
            var a = motor.transform.position;
            for (int i = 0; i < 30; i++) yield return null;
            var b = motor.transform.position;
            m.speed = new Vector2(b.x - a.x, b.z - a.z).magnitude / (30 * Dt);
            m.effective = motor.EffectiveMoveSpeed;
            Release(kb.wKey);
            yield return null;
        }

        /// <summary>Grounded jump on the lane (optionally walking); measures apex gained and airtime in frames.</summary>
        IEnumerator MeasureJump(Meas m, bool walk = false, System.Action onFrame = null)
        {
            ToLane();
            for (int i = 0; i < 6; i++) yield return null;
            Assert.IsTrue(motor.IsGrounded, "grounded before the press");
            if (walk) { Press(kb.wKey); yield return null; yield return null; }
            float y0 = motor.transform.position.y;
            Press(kb.spaceKey);
            bool wasAir = false;
            int landed = -1;
            for (int frames = 1; frames <= 200; frames++)
            {
                yield return null;
                onFrame?.Invoke();
                if (frames == 1) Release(kb.spaceKey);
                m.apex = Mathf.Max(m.apex, motor.transform.position.y - y0);
                if (!motor.IsGrounded) wasAir = true;
                else if (wasAir && landed < 0) { landed = frames; m.airFrames = frames; }
                if (landed > 0 && frames >= landed + 5) break;
            }
            if (walk) { yield return null; Release(kb.wKey); yield return null; }
            Assert.Greater(m.airFrames, 0, "jump landed");
        }

        // ------------------------------------------------------------------ tests

        // R-MOV-14
        [UnityTest]
        public IEnumerator QA_MOV_14_OverrideOff_ProductionTuningApplies_WhateverTheProfileNumbers()
        {
            yield return LoadLab();
            motor.feel = null; // production reference
            var refWalk = new Meas(); yield return MeasureWalk(refWalk);
            var refJump = new Meas(); yield return MeasureJump(refJump);

            motor.feel = Make(overrideOn: false, speed: 12f, jump: 2.0f, gravity: -50f);
            var w = new Meas(); yield return MeasureWalk(w);
            var j = new Meas(); yield return MeasureJump(j);

            Assert.AreEqual(motor.tuning.moveSpeed, refWalk.speed, 0.1f, "reference walk speed is production");
            Assert.AreEqual(refWalk.speed, w.speed, 0.05f, "override off: profile moveSpeed ignored");
            Assert.AreEqual(motor.tuning.moveSpeed, w.effective, 0.001f, "override off: EffectiveMoveSpeed is production");
            Assert.AreEqual(refJump.apex, j.apex, 0.005f, "override off: profile jumpHeight ignored");
            Assert.AreEqual(refJump.airFrames, j.airFrames, "override off: profile gravity ignored (airtime)");
        }

        // R-MOV-15
        [UnityTest]
        public IEnumerator QA_MOV_15_OverrideOn_WalkSpeedFollowsProfile_EffectiveSpeedMultipliers()
        {
            yield return LoadLab();
            motor.feel = Make(overrideOn: true, speed: 9f, jump: 0.65f, gravity: -20f);
            var w = new Meas(); yield return MeasureWalk(w);
            Assert.AreEqual(9f, w.speed, 0.1f, "measured horizontal walking speed = profile moveSpeed");

            // EffectiveMoveSpeed = moveSpeed x speedMultiplier x permanentSpeedMultiplier (permanent factor taken from the 1x reading)
            motor.speedMultiplier = 1f;
            float e1 = motor.EffectiveMoveSpeed;
            Assert.AreEqual(9f, e1, 0.001f, "EffectiveMoveSpeed = profile moveSpeed when multipliers are 1");
            motor.speedMultiplier = 1.5f;
            Assert.AreEqual(e1 * 1.5f, motor.EffectiveMoveSpeed, 0.001f, "EffectiveMoveSpeed scales with speedMultiplier");
            motor.speedMultiplier = 1f;
        }

        // R-MOV-16 (apex)
        [UnityTest]
        public IEnumerator QA_MOV_16_OverrideOn_JumpApexFollowsProfileJumpHeight()
        {
            yield return LoadLab();
            foreach (float h in new[] { 0.65f, 1.0f, 1.5f })
            {
                motor.feel = Make(overrideOn: true, speed: 6.5f, jump: h, gravity: -20f);
                var j = new Meas(); yield return MeasureJump(j);
                Assert.GreaterOrEqual(j.apex, h * 0.90f, $"apex for jumpHeight {h}");
                Assert.LessOrEqual(j.apex, h * 1.02f, $"apex for jumpHeight {h}");
            }
        }

        // R-MOV-16 (gravity)
        [UnityTest]
        public IEnumerator QA_MOV_16b_OverrideOn_StrongerGravity_ShorterAirtime_SameApex()
        {
            yield return LoadLab();
            motor.feel = Make(overrideOn: true, speed: 6.5f, jump: 1.0f, gravity: -20f);
            var slow = new Meas(); yield return MeasureJump(slow);
            motor.feel = Make(overrideOn: true, speed: 6.5f, jump: 1.0f, gravity: -40f);
            var fast = new Meas(); yield return MeasureJump(fast);

            Assert.Less(fast.airFrames, slow.airFrames * 0.85f, "gravity -40 shortens airtime (nominal ratio 0.71)");
            Assert.GreaterOrEqual(fast.apex, 0.90f, "apex unchanged by gravity (within discretization): stronger");
            Assert.LessOrEqual(fast.apex, 1.02f);
            Assert.GreaterOrEqual(slow.apex, 0.90f);
            Assert.LessOrEqual(slow.apex, 1.02f);
        }

        // R-MOV-17
        [UnityTest]
        public IEnumerator QA_MOV_17_Defaults_ExperimentalEqualsProduction_BaselineOff_ArenaCarriesPlayerMovement()
        {
            yield return LoadLab();
            var t = motor.tuning;
            Assert.IsTrue(lab.experimentalProfile.overrideMovement, "experimental profile has override on");
            Assert.IsTrue(lab.experimentalProfile.jumpForgiveness, "experimental profile has forgiveness on");
            Assert.AreEqual(t.moveSpeed, lab.experimentalProfile.moveSpeed, 1e-4f, "default moveSpeed = production");
            Assert.AreEqual(t.jumpHeight, lab.experimentalProfile.jumpHeight, 1e-4f, "default jumpHeight = production");
            Assert.AreEqual(t.gravity, lab.experimentalProfile.gravity, 1e-4f, "default gravity = production");
            Assert.IsFalse(lab.baselineProfile.overrideMovement, "baseline profile override off");
            Assert.AreSame(lab.experimentalProfile, motor.feel, "lab starts on Experimental");

            yield return LoadArena();
            QA_MOV_ProductionProfileCheck.Assert(motor); // R-MOV-20 (DV-05): production ships the PlayerMovement profile, equal to tuning
            Assert.AreEqual(motor.tuning.moveSpeed, motor.EffectiveMoveSpeed, 0.001f, "arena EffectiveMoveSpeed = tuning.moveSpeed (profile equals tuning)");
        }

        // R-MOV-18
        [UnityTest]
        public IEnumerator QA_MOV_18_ComfortContract_UnderTunedSpeedAndJump()
        {
            yield return LoadLab();
            motor.feel = Make(overrideOn: true, speed: 10f, jump: 1.2f, gravity: -20f, forgiveness: true);
            var c = new Comfort();
            var j = new Meas();
            yield return MeasureJump(j, walk: true, onFrame: () => c.Sample(motor));

            Assert.Greater(j.apex, 1.0f, "tuned jump actually happened");
            Assert.Greater(c.samples, 20, "sampled");
            Assert.Less(c.maxRoll, 0.01f, "camera roll stays 0");
            Assert.Less(c.maxEyeErr, 0.005f, "eye local Y = tuning.eyeHeight");
            Assert.Less(c.maxFovErr, 0.001f, "FOV unchanged");
            Assert.LessOrEqual(c.maxStepRatio, 1.05f, "horizontal camera step <= EffectiveMoveSpeed*dt*1.05");
        }

        // R-MOV-19
        [UnityTest]
        public IEnumerator QA_MOV_19_EditingProfileWhilePlaying_TakesEffectWithoutRestart()
        {
            yield return LoadLab();
            var p = Make(overrideOn: true, speed: 6.5f, jump: 0.65f, gravity: -20f);
            motor.feel = p;
            ToLane();
            for (int i = 0; i < 6; i++) yield return null;
            Press(kb.wKey);
            for (int i = 0; i < 20; i++) yield return null;
            var a = motor.transform.position;
            for (int i = 0; i < 20; i++) yield return null;
            var b = motor.transform.position;
            float before = new Vector2(b.x - a.x, b.z - a.z).magnitude / (20 * Dt);
            Assert.AreEqual(6.5f, before, 0.1f, "speed before the edit");

            p.moveSpeed = 10f; // edit while walking
            for (int i = 0; i < 3; i++) yield return null;
            Assert.AreEqual(10f, motor.EffectiveMoveSpeed, 0.001f, "EffectiveMoveSpeed follows the edit");
            var c = motor.transform.position;
            for (int i = 0; i < 20; i++) yield return null;
            var d = motor.transform.position;
            float after = new Vector2(d.x - c.x, d.z - c.z).magnitude / (20 * Dt);
            Release(kb.wKey);
            yield return null;
            Assert.AreEqual(10f, after, 0.15f, "walking speed follows the edit without a restart");
        }
    }
}
