using System.Collections;
using DeathDebt.Core.Movement;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem.Controls;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace DeathDebt.Experimental.Tests
{
    /// <summary>
    /// Engineering L1 regression for the TEMP walkable-slope override (TNC traversal A, round 3):
    /// <see cref="MovementFeelProfile.walkableSlopeLimit"/>, applied by the V1 motor each frame and restored on leaving V1.
    /// Every profile except the scene-only Synty staging copy keeps 45, so the lab behaves as before. A steep runtime copy
    /// applies its value, F9 to Baseline (V1 off) restores the controller's 45, and F9 back applies it again. A flat-lane
    /// slide is unchanged by the steep value (the slide keeps its own 45° rule). Driven by Keyboard events in the real lab.
    /// </summary>
    public class SlopeOverrideRegressionTests : MovementLabFixture
    {
        public const string Category = "Regression.SlopeOverride";
        const string StagingCopy = "Movement_V1_SyntyStaging";

        IEnumerator Tap(KeyControl key)
        {
            Press(key);
            yield return null;
            Release(key);
            yield return null;
        }

        CharacterController Cc => motor.GetComponent<CharacterController>();

#if UNITY_EDITOR
        [Test, Category(Category)]
        public void EveryProfileExceptTheStagingCopy_Keeps45()
        {
            int checkedCount = 0;
            foreach (var guid in AssetDatabase.FindAssets("t:MovementFeelProfile"))
            {
                var p = AssetDatabase.LoadAssetAtPath<MovementFeelProfile>(AssetDatabase.GUIDToAssetPath(guid));
                if (p == null) continue;
                TestContext.WriteLine($"METRIC profile {p.name} walkableSlopeLimit {p.walkableSlopeLimit}");
                if (p.name == StagingCopy) continue;
                Assert.AreEqual(45f, p.walkableSlopeLimit, $"{p.name} must keep the original 45° limit");
                checkedCount++;
            }
            Assert.Greater(checkedCount, 0, "no MovementFeelProfile assets found");
        }
#endif

        [UnityTest, Category(Category), Timeout(60000)]
        public IEnumerator LabUses45_SteepCopyApplies_F9RestoresThenReapplies()
        {
            yield return LoadLab();
            Assert.IsTrue(motor.UsesLocomotionV1, "lab starts on the V1 Experimental profile");
            Assert.AreEqual(45f, Cc.slopeLimit, 0.001f, "Movement_V1 (45) leaves the controller at 45");

            var steep = Object.Instantiate(lab.experimentalProfile);
            steep.name = "Steep72_RuntimeCopy";
            steep.walkableSlopeLimit = 72f;
            var original = lab.experimentalProfile;
            try
            {
                lab.experimentalProfile = steep;
                motor.feel = steep;
                yield return Frames(2);
                Assert.AreEqual(72f, Cc.slopeLimit, 0.001f, "a 72° V1 profile sets the controller limit");

                yield return Tap(keyboard.f9Key);
                yield return Frames(2);
                Assert.AreSame(lab.baselineProfile, motor.feel, "F9 switches to Baseline");
                Assert.IsFalse(motor.UsesLocomotionV1, "Baseline is the production (non-V1) path");
                Assert.AreEqual(45f, Cc.slopeLimit, 0.001f, "leaving V1 restores the controller's configured 45°");

                yield return Tap(keyboard.f9Key);
                yield return Frames(2);
                Assert.AreSame(steep, motor.feel, "F9 switches back to the steep copy");
                Assert.AreEqual(72f, Cc.slopeLimit, 0.001f, "re-entering V1 applies 72° again");
            }
            finally
            {
                lab.experimentalProfile = original;
                if (motor != null) motor.feel = original;
                Object.Destroy(steep);
            }
        }

        [UnityTest, Category(Category), Timeout(90000)]
        public IEnumerator FlatLaneSlide_Unchanged_BySteepProfile_AfterF9RoundTrip()
        {
            yield return LoadLab();
            var a = new float[3];
            yield return SlideOnLane(a);
            TestContext.WriteLine($"METRIC slide Movement_V1(45) distance {a[0]:F3} m frames {a[1]} end {(SlideEndReason)(int)a[2]}");
            Assert.Greater(a[1], 0f, "a sprint + C press on the lane starts a slide with Movement_V1");

            var steep = Object.Instantiate(lab.experimentalProfile);
            steep.walkableSlopeLimit = 72f;
            var original = lab.experimentalProfile;
            try
            {
                lab.experimentalProfile = steep;
                motor.feel = steep;
                yield return Tap(keyboard.f9Key); // to Baseline (leaves V1)
                yield return Frames(2);
                yield return Tap(keyboard.f9Key); // back to the steep V1 copy
                yield return Frames(2);
                Assert.AreSame(steep, motor.feel);

                var b = new float[3];
                yield return SlideOnLane(b);
                TestContext.WriteLine($"METRIC slide steep(72) after F9 round trip distance {b[0]:F3} m frames {b[1]} end {(SlideEndReason)(int)b[2]}");
                Assert.Greater(b[1], 0f, "the slide still starts with the steep profile after the F9 round trip");
                Assert.AreEqual(a[2], b[2], "same slide end reason on the flat lane");
                Assert.AreEqual(a[1], b[1], 1f, "same slide duration (±1 frame)");
                Assert.AreEqual(a[0], b[0], 0.02f * Mathf.Max(1f, a[0]), "same slide distance (±2%)");
            }
            finally
            {
                lab.experimentalProfile = original;
                if (motor != null) motor.feel = original;
                Object.Destroy(steep);
            }
        }

        /// <summary>From the lane station: W + Shift for 0.75 s, then C held until the slide ends. out: distance, frames, end reason.</summary>
        IEnumerator SlideOnLane(float[] result)
        {
            yield return SettleAt(LaneStation);
            Press(keyboard.wKey);
            yield return null;
            Press(keyboard.leftShiftKey);
            yield return Frames(45);
            int before = motor.Motion.slideCount;
            Vector3 start = motor.transform.position;
            Press(keyboard.cKey);
            yield return null;
            int frames = 0;
            bool started = false;
            for (int i = 0; i < 240; i++)
            {
                yield return null;
                if (motor.Motion.sliding) { started = true; frames++; }
                else if (started) break;
            }
            Vector3 end = motor.transform.position;
            Release(keyboard.cKey);
            yield return null;
            Release(keyboard.leftShiftKey);
            yield return null;
            Release(keyboard.wKey);
            yield return Frames(20);
            result[0] = Vector3.ProjectOnPlane(end - start, Vector3.up).magnitude;
            result[1] = motor.Motion.slideCount > before ? frames : 0;
            result[2] = (int)motor.Motion.lastSlideEnd;
        }
    }
}
