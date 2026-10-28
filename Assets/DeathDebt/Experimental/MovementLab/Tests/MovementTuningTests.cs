using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace DeathDebt.Experimental.Tests
{
    /// <summary>
    /// The HCD-editable movement values on <see cref="MovementFeelProfile"/> (speed, jump height, gravity). Tests use
    /// throwaway profile copies so the real assets are never edited; an Editor Play Mode edit to an asset would persist.
    /// </summary>
    public class MovementTuningTests : MovementLabFixture
    {
        MovementFeelProfile NewProfile(bool over, float speed, float height, float gravity)
        {
            var p = ScriptableObject.CreateInstance<MovementFeelProfile>();
            p.overrideMovement = over;
            p.moveSpeed = speed;
            p.jumpHeight = height;
            p.gravity = gravity;
            return p;
        }

        /// <summary>Horizontal speed (m/s) measured over 6 frames of walking forward, after a 6-frame run-up.</summary>
        IEnumerator MeasureWalkSpeed(float[] result)
        {
            yield return SettleAt(LaneStation);
            Press(keyboard.wKey);
            yield return Frames(6);
            var a = motor.transform.position;
            yield return Frames(6);
            var b = motor.transform.position;
            Release(keyboard.wKey);
            result[0] = new Vector2(b.x - a.x, b.z - a.z).magnitude / (6 * Dt);
            yield return Frames(2);
        }

        IEnumerator MeasureJump(float[] apexAndFrames)
        {
            yield return SettleAt(LaneStation);
            float floor = Y, apex = floor;
            Press(keyboard.spaceKey);
            yield return null;
            Release(keyboard.spaceKey);
            int frames = 1;
            while (frames < 240) { yield return null; frames++; apex = Mathf.Max(apex, Y); if (motor.IsGrounded) break; }
            apexAndFrames[0] = apex - floor;
            apexAndFrames[1] = frames;
            yield return Frames(3);
        }

        [UnityTest]
        public IEnumerator Defaults_EqualProductionValues_AndExperimentalProfileOverridesOn()
        {
            yield return LoadLab();
            Assert.IsTrue(lab.experimentalProfile.overrideMovement, "Experimental overrides movement so its values are live");
            Assert.IsFalse(lab.baselineProfile.overrideMovement, "Baseline keeps the production values");
            Assert.AreEqual(motor.tuning.moveSpeed, lab.experimentalProfile.moveSpeed, 1e-4f, "Default speed = production");
            Assert.AreEqual(motor.tuning.jumpHeight, lab.experimentalProfile.jumpHeight, 1e-4f, "Default jump height = production");
            Assert.AreEqual(motor.tuning.gravity, lab.experimentalProfile.gravity, 1e-4f, "Default gravity = production");
            Assert.AreEqual(motor.tuning.moveSpeed, motor.EffectiveMoveSpeed, 1e-4f, "Speed with default Experimental = production");
        }

        [UnityTest]
        public IEnumerator OverrideOff_IgnoresTheProfileValues()
        {
            yield return LoadLab();
            var p = NewProfile(false, 12f, 1.5f, -45f);
            motor.feel = p;
            var speed = new float[1];
            yield return MeasureWalkSpeed(speed);
            var jump = new float[2];
            yield return MeasureJump(jump);
            Assert.AreEqual(motor.tuning.moveSpeed, motor.EffectiveMoveSpeed, 1e-4f);
            Assert.AreEqual(motor.tuning.moveSpeed, speed[0], 0.1f, "Walk speed stays production with override off");
            Assert.AreEqual(0.608f, jump[0], 0.02f, "Jump height stays production with override off");
            Assert.AreEqual(30f, jump[1], 0.5f, "Airtime stays production with override off");
            Object.Destroy(p);
        }

        [UnityTest]
        public IEnumerator MoveSpeed_Override_ChangesWalkSpeed_AndStillStacksWithUpgradeMultipliers()
        {
            yield return LoadLab();
            var p = NewProfile(true, 10f, 0.65f, -20f);
            motor.feel = p;
            var speed = new float[1];
            yield return MeasureWalkSpeed(speed);
            Assert.AreEqual(10f, speed[0], 0.1f, "Measured walk speed");
            Assert.AreEqual(10f, motor.EffectiveMoveSpeed, 1e-4f);
            motor.speedMultiplier = 1.5f;
            motor.permanentSpeedMultiplier = 1.2f;
            Assert.AreEqual(10f * 1.5f * 1.2f, motor.EffectiveMoveSpeed, 1e-3f, "Upgrade multipliers still apply on top");
            motor.speedMultiplier = 1f;
            motor.permanentSpeedMultiplier = 1f;
            Object.Destroy(p);
        }

        [UnityTest]
        public IEnumerator JumpHeight_Override_ChangesApex()
        {
            yield return LoadLab();
            var p = NewProfile(true, 6.5f, 1.2f, -20f);
            motor.feel = p;
            var jump = new float[2];
            yield return MeasureJump(jump);
            Metric($"tuning jump_height_override=1.2 measured_apex={jump[0]:F3} airborne_frames={jump[1]}");
            Assert.AreEqual(1.2f, jump[0], 1.2f * 0.07f, "Apex follows the configured jump height (within frame discretization)");
            Object.Destroy(p);
        }

        [UnityTest]
        public IEnumerator Gravity_Override_ChangesAirtime_NotApex()
        {
            yield return LoadLab();
            var normal = new float[2];
            var p = NewProfile(true, 6.5f, 0.65f, -20f);
            motor.feel = p;
            yield return MeasureJump(normal);
            p.gravity = -40f; // live edit of the profile, as the HCD would in the Inspector
            var strong = new float[2];
            yield return MeasureJump(strong);
            Metric($"tuning gravity -20 airborne_frames={normal[1]} apex={normal[0]:F3}; gravity -40 airborne_frames={strong[1]} apex={strong[0]:F3}");
            Assert.Less(strong[1], normal[1] * 0.8f, "Stronger gravity shortens the jump");
            Assert.AreEqual(normal[0], strong[0], 0.06f, "Same apex: height is configured, not gravity");
            Object.Destroy(p);
        }

        [UnityTest]
        public IEnumerator LiveEdit_WhileWalking_AppliesNextFrame()
        {
            yield return LoadLab();
            var p = NewProfile(true, 6.5f, 0.65f, -20f);
            motor.feel = p;
            yield return SettleAt(LaneStation);
            Press(keyboard.wKey);
            yield return Frames(8);
            var a = motor.transform.position;
            p.moveSpeed = 3f; // edited mid-run
            yield return null;
            var b = motor.transform.position;
            Release(keyboard.wKey);
            float speed = new Vector2(b.x - a.x, b.z - a.z).magnitude / Dt;
            Assert.AreEqual(3f, speed, 0.1f, "The edit takes effect on the next frame");
            yield return Frames(2);
            Object.Destroy(p);
        }

        [UnityTest]
        public IEnumerator ProductionArena_StillUsesTuningAsset_NoProfile()
        {
            yield return LoadArena();
            Assert.IsNotNull(motor.feel, "The production arena uses the shipped PlayerMovement profile");
            Assert.AreEqual(motor.feel.moveSpeed * motor.speedMultiplier * motor.permanentSpeedMultiplier, motor.EffectiveMoveSpeed, 1e-4f, "Production speed comes from the shipped profile while its override is on");
            Assert.AreEqual(motor.tuning.moveSpeed, motor.EffectiveMoveSpeed / (motor.speedMultiplier * motor.permanentSpeedMultiplier), 1e-4f, "...and equals the original ExperimentTuning speed at the shipped defaults");
        }
    }
}
