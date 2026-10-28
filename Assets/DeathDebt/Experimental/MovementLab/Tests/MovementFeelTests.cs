using System.Collections;
using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace DeathDebt.Experimental.Tests
{
    /// <summary>
    /// Phase 2 (Engineering): optional jump forgiveness. Baseline equivalence against the Phase 0 goldens, the
    /// coyote/buffer windows measured in frames, and the edge cases (no double jump, apex unchanged, input off,
    /// teleport). Window values come from the lab's Experimental profile (TEMP 0.10 s / 0.12 s).
    /// </summary>
    public class MovementFeelTests : MovementLabFixture
    {
        static int WindowFrames(float seconds) => Mathf.FloorToInt((seconds + 1e-4f) / Dt);

        IEnumerator UseExperimental()
        {
            motor.feel = lab.experimentalProfile;
            Assert.IsTrue(motor.feel.jumpForgiveness, "Experimental profile has jump forgiveness on");
            yield return null;
        }

        [UnityTest]
        public IEnumerator Equivalence_Arena_BaselineProfile_MatchesGolden()
        {
            yield return LoadArena();
            Assert.IsNotNull(motor.feel, "The production arena assigns the shipped PlayerMovement profile (DV-05)");
            motor.feel = ScriptableObject.CreateInstance<MovementFeelProfile>(); // override and forgiveness off = the original G5 rules
            var rows = new List<string>();
            yield return RecordSequence(rows);
            Object.Destroy(motor.feel);
            CompareWithGolden("arena", rows);
        }

        [UnityTest]
        public IEnumerator Equivalence_Lab_BaselineProfile_MatchesGolden()
        {
            yield return LoadLab();
            Assert.AreSame(lab.experimentalProfile, motor.feel, "The lab starts on the Experimental profile");
            ForceBaseline();
            Assert.IsFalse(motor.feel.jumpForgiveness, "Baseline profile = production jump rule");
            yield return SettleAt(LedgeStation);
            var rows = new List<string>();
            yield return RecordSequence(rows);
            CompareWithGolden("lab_ledge", rows);
        }

        [UnityTest]
        public IEnumerator Experimental_CoyoteTime_WindowMatchesProfile()
        {
            yield return LoadLab();
            yield return UseExperimental();
            int window = WindowFrames(motor.feel.coyoteTime);
            var kinds = new List<FirstPersonPlayerMotor.JumpKind>();
            motor.Jumped += kinds.Add;
            var r = new bool[1];
            var results = new StringBuilder();
            for (int k = 1; k <= window + 3; k++)
            {
                kinds.Clear();
                yield return LatePressTrial(k, r);
                results.Append(r[0] ? '1' : '0');
                Assert.AreEqual(k <= window, r[0], $"Late press {k} frame(s) ({S(k * Dt)} s) after leaving the ledge");
                if (r[0]) CollectionAssert.AreEqual(new[] { FirstPersonPlayerMotor.JumpKind.Coyote }, kinds, "Reported as a coyote jump");
            }
            Metric($"experimental late_press_after_ledge frames1..{window + 3}={results} coyote_window_s={S(window * Dt)} profile_s={S(motor.feel.coyoteTime)}");
        }

        [UnityTest]
        public IEnumerator Experimental_JumpBuffer_WindowMatchesProfile()
        {
            yield return LoadLab();
            yield return UseExperimental();
            int window = WindowFrames(motor.feel.jumpBufferTime);
            var air = new int[1];
            yield return MeasureAirborneFrames(air);
            var kinds = new List<FirstPersonPlayerMotor.JumpKind>();
            motor.Jumped += kinds.Add;
            var r = new bool[1];
            var results = new StringBuilder();
            for (int m = 1; m <= window + 3; m++)
            {
                kinds.Clear();
                yield return EarlyPressTrial(air[0], m, r);
                results.Append(r[0] ? '1' : '0');
                Assert.AreEqual(m <= window, r[0], $"Press {m} frame(s) ({S(m * Dt)} s) before landing");
                var expected = r[0]
                    ? new[] { FirstPersonPlayerMotor.JumpKind.Grounded, FirstPersonPlayerMotor.JumpKind.Buffered }
                    : new[] { FirstPersonPlayerMotor.JumpKind.Grounded };
                CollectionAssert.AreEqual(expected, kinds, "Takeoffs reported");
            }
            Metric($"experimental early_press_before_landing frames1..{window + 3}={results} buffer_window_s={S(window * Dt)} profile_s={S(motor.feel.jumpBufferTime)} airborne_frames={air[0]}");
        }

        [UnityTest]
        public IEnumerator Experimental_JumpShapeAndLatency_Unchanged()
        {
            yield return LoadLab();
            yield return UseExperimental();
            yield return SettleAt(LaneStation);
            float floor = Y, apex = floor;
            Press(keyboard.spaceKey);
            yield return null;
            Release(keyboard.spaceKey);
            Assert.Greater(Y, floor + 0.001f, "Lifts on the frame the press is seen (no added latency)");
            for (int f = 0; f < 60; f++) { yield return null; apex = Mathf.Max(apex, Y); }
            var air = new int[1];
            yield return MeasureAirborneFrames(air);
            Metric($"experimental jump press_to_lift_frames=1 apex_m={apex - floor:F3} airborne_frames={air[0]} ({S(air[0] * Dt)} s)");
            Assert.AreEqual(motor.tuning.jumpHeight, apex - floor, 0.06f, "Jump apex (U03)");
            Assert.AreEqual(30, air[0], "Airtime equals the Phase 0 baseline (30 frames)");
        }

        [UnityTest]
        public IEnumerator Experimental_NoDoubleJump_CoyoteNotGrantedAfterJumping()
        {
            yield return LoadLab();
            yield return UseExperimental();
            yield return SettleAt(LedgeStation);
            float floor = Y, apex = floor;
            int jumps = 0;
            motor.Jumped += _ => jumps++;
            Press(keyboard.spaceKey);
            yield return null; // takeoff
            Release(keyboard.spaceKey);
            yield return Frames(2);
            Press(keyboard.spaceKey); // airborne, inside the coyote time measured from takeoff
            yield return null;
            Release(keyboard.spaceKey);
            for (int f = 0; f < 60; f++) { yield return null; apex = Mathf.Max(apex, Y); }
            Assert.AreEqual(1, jumps, "Only one takeoff");
            Assert.AreEqual(motor.tuning.jumpHeight, apex - floor, 0.06f, "Apex of a single jump");
        }

        [UnityTest]
        public IEnumerator Experimental_InputDisabled_DropsBufferedPress()
        {
            yield return LoadLab();
            yield return UseExperimental();
            var air = new int[1];
            yield return MeasureAirborneFrames(air);
            yield return SettleAt(LaneStation);
            float floor = Y;
            int jumps = 0;
            motor.Jumped += _ => jumps++;
            Press(keyboard.spaceKey);
            yield return null; // takeoff
            Release(keyboard.spaceKey);
            for (int f = 1; f < air[0] - 3; f++) yield return null;
            Press(keyboard.spaceKey); // seen 3 frames before landing: inside the buffer
            yield return null;
            Release(keyboard.spaceKey);
            motor.InputEnabled = false; // e.g. defeat or a menu
            yield return Frames(10);
            Assert.IsTrue(motor.IsGrounded, "Landed");
            motor.InputEnabled = true;
            yield return Frames(10);
            Assert.AreEqual(1, jumps, "A press buffered before input was disabled must not fire later");
            Assert.AreEqual(floor, Y, 0.02f, "Still on the floor");
        }

        [UnityTest]
        public IEnumerator Experimental_Teleport_ClearsBufferedPress()
        {
            yield return LoadLab();
            yield return UseExperimental();
            var air = new int[1];
            yield return MeasureAirborneFrames(air);
            yield return SettleAt(LaneStation);
            int jumps = 0;
            motor.Jumped += _ => jumps++;
            Press(keyboard.spaceKey);
            yield return null; // takeoff
            Release(keyboard.spaceKey);
            for (int f = 1; f < air[0] - 3; f++) yield return null;
            Press(keyboard.spaceKey); // seen 3 frames before landing: inside the buffer
            yield return null;
            Release(keyboard.spaceKey);
            var ledge = lab.stations[LedgeStation];
            motor.Teleport(ledge.position, 0f); // restart onto solid ground while the press is still buffered
            yield return Frames(10);
            Assert.AreEqual(1, jumps, "A restart must not carry a buffered jump to the spawn");
            Assert.AreEqual(ledge.position.y, Y, 0.02f, "Standing at the spawn");
        }
    }
}
