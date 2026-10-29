using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace DeathDebt.Experimental.Tests
{
    /// <summary>
    /// Engineering L1 checks for the animated player body in the Movement Lab (Character Animation). Real input drives the real
    /// motor; the tests read the Animator through <see cref="CharacterLocomotionAnimator"/>. Movement itself is covered by the
    /// Movement Lab suite (golden traces), which now runs with the body in the scene.
    /// </summary>
    [Category("CharacterAnimation")]
    public class CharacterAnimationTests : MovementLabFixture
    {
        static readonly int[] Approved = { 4, 5, 7, 9, 14, 18, 19 };
        PlayerCharacterRig bodyRig;

        CharacterLocomotionAnimator Driver => bodyRig.Driver;
        Animator Anim => bodyRig.Driver.animator;
        float SkullHeight => CharacterScale.SkullTop(Anim, motor.transform);

        IEnumerator LoadRig()
        {
            yield return LoadLab();
            bodyRig = Object.FindFirstObjectByType<PlayerCharacterRig>();
            Assert.IsNotNull(bodyRig, "PlayerCharacterRig missing (Death Debt > Character Animation > Add Player Character To Movement Lab)");
            yield return SettleAt(LaneStation);
            yield return Frames(20);
        }

        IEnumerator Hold(UnityEngine.InputSystem.Controls.ButtonControl key, int frames)
        {
            Press(key);
            yield return Frames(frames);
        }

        void AssertBodyIntact(string context)
        {
            var model = Driver.gameObject;
            Assert.AreEqual(0, model.GetComponentsInChildren<Collider>(true).Length, $"{context}: the body must have no colliders");
            Assert.IsFalse(Anim.applyRootMotion, $"{context}: root motion must be off");
            var body = bodyRig.Appearance.body;
            foreach (var r in model.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                Assert.AreSame(body.rootBone, r.rootBone, $"{context}: {r.name} is not on the body's root bone");
                Assert.AreEqual(body.bones.Length, r.bones.Length, $"{context}: {r.name} bone count differs from the body");
            }
        }

        [UnityTest]
        public IEnumerator Lab_WearsCV04_SharedController_AtProductionHeight() // body height: PlayerCharacterRig.characterHeight (HCD: 2.0 m)
        {
            yield return LoadRig();
            Assert.AreEqual(4, bodyRig.OutfitId);
            Assert.AreEqual("CharacterLocomotion", Anim.runtimeAnimatorController.name);
            Assert.IsTrue(Anim.isHuman && Anim.isInitialized, "Animator not initialised with a humanoid avatar");
            Assert.AreEqual("Locomotion", Driver.StateName);
            Assert.AreEqual(bodyRig.characterHeight, SkullHeight, 0.01f, "Skull top height (m)");
            Assert.Greater(bodyRig.Presenter.ShadowCopyCount, 0, "First-person split renderer not applied");
            AssertBodyIntact("CV04");
        }

        [UnityTest]
        public IEnumerator Locomotion_FollowsRealMovement_AllDirections()
        {
            yield return LoadRig();
            yield return Hold(keyboard.wKey, 10);
            var start = motor.transform.position; // steady motion: measure a whole-frame window
            yield return Frames(20);
            float measured = (motor.transform.position - start).magnitude / (20 * Dt);
            Assert.AreEqual(motor.EffectiveMoveSpeed, measured, 0.15f, "Ground speed changed with the body present");
            Assert.AreEqual("Locomotion", Driver.StateName);
            Assert.Greater(Anim.GetFloat(CharacterLocomotionAnimator.SpeedId), CharacterLocomotionAnimator.SprintSpeed, "Speed parameter");
            Assert.Less(Mathf.Abs(Driver.LegYaw), 5f, "Forward: legs should face forward");
            Assert.IsFalse(Driver.Reversed);
            if (bodyRig.firstPersonHideFrom == HumanBodyBones.Head)
            {
                float neckZ = motor.transform.InverseTransformPoint(Anim.GetBoneTransform(HumanBodyBones.Neck).position).z;
                Assert.Less(neckZ, -0.22f, "First person: the run's forward lean must not bring the neck to the camera");
            }
            else // the first-person camera must not draw the hidden part (chest, arms, neck, head) at all
                Assert.AreSame(Anim.GetBoneTransform(bodyRig.firstPersonHideFrom).parent, bodyRig.Presenter.HeadProxy.parent,
                    "First person: the hidden upper body is not collapsed for the player camera");
            if (bodyRig.firstPersonArms && bodyRig.firstPersonHideFrom != HumanBodyBones.Head)
            {
                Assert.Greater(bodyRig.Presenter.ArmRendererCount, 0, "First person: no arm copy was built");
                Assert.Greater(bodyRig.Presenter.ArmBlend, 0.9f, "First person: arms not shown while running");
            }
            Release(keyboard.wKey);
            yield return Frames(20);
            if (bodyRig.firstPersonArms) Assert.Less(bodyRig.Presenter.ArmBlend, 0.1f, "First person: arms still shown after stopping");
            Assert.Less(Anim.GetFloat(CharacterLocomotionAnimator.SpeedId), 0.1f, "Stopping should return to idle speed");

            yield return Hold(keyboard.sKey, 30);
            Assert.IsTrue(Driver.Reversed, "Backward should play the gait in reverse");
            Assert.Less(Anim.GetFloat(CharacterLocomotionAnimator.PlayRateId), 0f);
            Release(keyboard.sKey);
            yield return Frames(20);

            yield return Hold(keyboard.dKey, 30);
            Assert.AreEqual(90f, Driver.LegYaw, 10f, "Strafe right: legs turn toward travel");
            Release(keyboard.dKey);
            yield return Frames(20);
            yield return Hold(keyboard.aKey, 30);
            Assert.AreEqual(-90f, Driver.LegYaw, 10f, "Strafe left: legs turn toward travel");
            Release(keyboard.aKey);
            yield return Frames(30);
            Assert.Less(Mathf.Abs(Driver.LegYaw), 1f, "Legs return to forward when standing");
            Assert.AreEqual("Locomotion", Driver.StateName);
        }

        [UnityTest]
        public IEnumerator Jump_PlaysTakeoffFallLand_InOrder_WithUnchangedHeight()
        {
            yield return LoadRig();
            float y0 = Y, apex = Y;
            var states = new List<string>();
            Press(keyboard.spaceKey);
            yield return null;
            Release(keyboard.spaceKey);
            for (int f = 0; f < 120; f++) // ~0.5 s airborne + landing settles in under 1 s
            {
                yield return null;
                apex = Mathf.Max(apex, Y);
                var s = Driver.StateName;
                if (states.Count == 0 || states[states.Count - 1] != s) states.Add(s);
            }
            string seq = string.Join(" > ", states);
            Assert.AreEqual(new[] { "JumpRise", "Fall", "Land", "Locomotion" }, states.SkipWhile(s => s == "Locomotion").ToArray(), $"State sequence: {seq}");
            // The motor adds gravity before each 1/60 s move, so its apex is the discrete sum, a few cm under v0²/2g.
            bool over = motor.feel != null && motor.feel.overrideMovement;
            float h = over ? motor.feel.jumpHeight : motor.tuning.jumpHeight, g = Mathf.Abs(over ? motor.feel.gravity : motor.tuning.gravity);
            float v = Mathf.Sqrt(2f * g * h), expectedApex = 0f;
            for (v -= g * Dt; v > 0f; v -= g * Dt) expectedApex += v * Dt;
            Assert.AreEqual(expectedApex, apex - y0, 0.01f, $"Jump apex (m); nominal {h}");
        }

        [UnityTest]
        public IEnumerator FallOffCourse_ResetsToStanding()
        {
            yield return LoadRig();
            int resets = lab.FallResets;
            var p = motor.transform.position;
            motor.Teleport(p + new Vector3(60f, 3f, 0f), motor.Yaw); // off the course, nothing below
            bool sawFall = false;
            for (int f = 0; f < 150 && lab.FallResets == resets; f++)
            {
                yield return null;
                sawFall |= Driver.StateName == "Fall";
            }
            Assert.IsTrue(sawFall, "Never showed the fall pose");
            Assert.AreEqual(resets + 1, lab.FallResets, "Lab did not reset the fall");
            yield return Frames(10);
            Assert.AreEqual("Locomotion", Driver.StateName, "Not standing after the reset");
            Assert.IsTrue(Driver.VisualGrounded);
            yield return Hold(keyboard.wKey, 20);
            Assert.Greater(Anim.GetFloat(CharacterLocomotionAnimator.SpeedId), 1f, "Does not walk after the reset");
            Release(keyboard.wKey);
        }

        [UnityTest]
        public IEnumerator AllApprovedOutfits_ShareRig_Animate_AndKeepHead()
        {
            yield return LoadRig();
            Press(keyboard.f3Key); // change skin; must survive outfit changes
            yield return null;
            Release(keyboard.f3Key);
            yield return Frames(3);
            var skin = bodyRig.Skin;
            RuntimeAnimatorController shared = null;
            foreach (int id in Approved)
            {
                bodyRig.Wear(id);
                yield return Frames(15);
                string ctx = $"CV{id:00}";
                Assert.AreEqual(id, bodyRig.OutfitId, ctx);
                Assert.AreEqual(skin, bodyRig.Skin, $"{ctx}: skin did not carry over");
                Assert.AreEqual(skin, bodyRig.Appearance.Head.skin, $"{ctx}: body not dressed with the chosen skin");
                if (shared == null) shared = Anim.runtimeAnimatorController;
                Assert.AreSame(shared, Anim.runtimeAnimatorController, $"{ctx}: not on the shared controller");
                Assert.AreEqual(bodyRig.characterHeight, SkullHeight, 0.01f, $"{ctx}: height");
                AssertBodyIntact(ctx);
                yield return Hold(keyboard.wKey, 20);
                Assert.Greater(Anim.GetFloat(CharacterLocomotionAnimator.SpeedId), 1f, $"{ctx}: not animating with movement");
                Release(keyboard.wKey);
                yield return Frames(15);
                motor.Teleport(lab.stations[LaneStation].position, lab.stations[LaneStation].eulerAngles.y);
                yield return Frames(5);
            }
        }
    }
}
