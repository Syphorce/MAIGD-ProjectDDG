using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace DeathDebt.Experimental.Editor
{
    /// <summary>
    /// Builds the one Animator Controller every character variation shares (Character Animation, TEMP timings) and puts it, with the
    /// <see cref="CharacterLocomotionAnimator"/> adapter, on CV_Base, so all variants inherit it without re-baking meshes.
    ///
    /// Layer 0 states:
    ///   Locomotion (1D blend on Speed: Idle 0 · Walk · Jog · Sprint at each clip's measured ground speed; PlayRate multiplies, negative = reverse)
    ///   JumpRise (Jump_Start from 10 %, skipping the crouch so takeoff is not delayed) → Fall (Jump_Loop) when VerticalSpeed &lt; 0
    ///   Fall when Grounded turns false · Land (1D blend on LandImpact: Idle → Jump_Land) when Grounded turns true → Locomotion.
    /// The controller is a tuning asset: Ensure never overwrites it; Rebuild does.
    /// </summary>
    public static class CharacterAnimationBuilder
    {
        public const string ControllerPath = CharacterVariationBuilder.Dir + "/Animation/CharacterLocomotion.controller";
        const string UalPath = "Assets/DeathDebt/Experimental/CharacterLab/ThirdParty/Quaternius/UniversalAnimationLibrary/UAL1_Standard.fbx";

        [MenuItem("Death Debt/Character Animation/Apply Shared Animation To Variations")]
        public static void ApplyToVariations()
        {
            var controller = EnsureController();
            PatchBasePrefab(controller);
            AssetDatabase.SaveAssets();
            Debug.Log($"[CharacterAnimationBuilder] CV_Base uses {ControllerPath}; every variant inherits it.");
        }

        [MenuItem("Death Debt/Character Animation/Rebuild Locomotion Controller (overwrites edits)")]
        public static void RebuildController()
        {
            AssetDatabase.DeleteAsset(ControllerPath);
            ApplyToVariations();
            // Loaded prefabs keep a stale (null) link to the deleted controller until they are reimported.
            AssetDatabase.ImportAsset(CharacterVariationBuilder.PrefabDir, ImportAssetOptions.ImportRecursive | ImportAssetOptions.ForceUpdate);
        }

        public static AnimatorController EnsureController()
        {
            var existing = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            return existing != null ? existing : CreateController();
        }

        static AnimationClip Clip(string take)
        {
            var clip = AssetDatabase.LoadAllAssetsAtPath(UalPath).OfType<AnimationClip>()
                .FirstOrDefault(c => c.name == "Armature|" + take); // exact take; skips the __preview__ copies
            if (clip == null) throw new FileNotFoundException($"UAL clip '{take}' not found in {UalPath}.");
            return clip;
        }

        static AnimatorController CreateController()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ControllerPath));
            var c = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            c.AddParameter("Speed", AnimatorControllerParameterType.Float);
            c.AddParameter(new AnimatorControllerParameter { name = "PlayRate", type = AnimatorControllerParameterType.Float, defaultFloat = 1f });
            c.AddParameter(new AnimatorControllerParameter { name = "Grounded", type = AnimatorControllerParameterType.Bool, defaultBool = true });
            c.AddParameter("VerticalSpeed", AnimatorControllerParameterType.Float);
            c.AddParameter("Jump", AnimatorControllerParameterType.Trigger);
            c.AddParameter("LandImpact", AnimatorControllerParameterType.Float);
            c.AddParameter("Crouch", AnimatorControllerParameterType.Float); // MOVE-V1: 0 stand … 1 crouch, from the capsule
            var layers = c.layers;
            layers[0].iKPass = true; // CharacterFootLock pins feet and bends toes in the IK pass
            c.layers = layers;
            var sm = c.layers[0].stateMachine;

            // MOVE-V1: Locomotion = 1D blend on Crouch between the standing gait (unchanged) and the crouch gait, so crouching
            // is a continuous blend that follows the capsule, never a clip switch. At Crouch 0 it is exactly the old tree.
            var idle = Clip("Idle_Loop");
            var loco = c.CreateBlendTreeInController(CharacterLocomotionAnimator.LocomotionState, out var posture, 0);
            posture.name = "Posture";
            posture.blendType = BlendTreeType.Simple1D;
            posture.blendParameter = "Crouch";
            posture.useAutomaticThresholds = false;
            var gait = posture.CreateBlendTreeChild(0f);
            gait.name = "Gait";
            gait.blendType = BlendTreeType.Simple1D;
            gait.blendParameter = "Speed";
            gait.useAutomaticThresholds = false;
            gait.AddChild(idle, 0f);
            gait.AddChild(Clip("Walk_Loop"), CharacterLocomotionAnimator.WalkSpeed);
            gait.AddChild(Clip("Jog_Fwd_Loop"), CharacterLocomotionAnimator.JogSpeed);
            gait.AddChild(Clip("Sprint_Loop"), CharacterLocomotionAnimator.SprintSpeed);
            var crouchGait = posture.CreateBlendTreeChild(1f);
            crouchGait.name = "CrouchGait";
            crouchGait.blendType = BlendTreeType.Simple1D;
            crouchGait.blendParameter = "Speed";
            crouchGait.useAutomaticThresholds = false;
            crouchGait.AddChild(Clip("Crouch_Idle_Loop"), 0f);
            crouchGait.AddChild(Clip("Crouch_Fwd_Loop"), CharacterLocomotionAnimator.CrouchWalkSpeed);
            loco.speedParameterActive = true;
            loco.speedParameter = "PlayRate";
            sm.defaultState = loco;

            var rise = sm.AddState("JumpRise", new Vector3(500f, -60f));
            rise.motion = Clip("Jump_Start");
            var fall = sm.AddState("Fall", new Vector3(500f, 80f));
            fall.motion = Clip("Jump_Loop");
            var land = c.CreateBlendTreeInController("Land", out var landTree, 0);
            landTree.name = "LandWeight";
            landTree.blendType = BlendTreeType.Simple1D;
            landTree.blendParameter = "LandImpact";
            landTree.useAutomaticThresholds = false;
            var landClip = Clip("Jump_Land");
            landTree.AddChild(idle, 0f);
            landTree.AddChild(landClip, 1f);
            // Play Idle at Jump_Land's length so a light landing lasts as long as a heavy one (not the 2.5 s idle loop).
            var landChildren = landTree.children;
            landChildren[0].timeScale = idle.length / landClip.length;
            landTree.children = landChildren;

            var jump = sm.AddAnyStateTransition(rise);
            Setup(jump, 0.05f);
            jump.offset = 0.1f;
            jump.canTransitionToSelf = false;
            jump.AddCondition(AnimatorConditionMode.If, 0f, "Jump");

            Setup(rise.AddTransition(fall), 0.2f).AddCondition(AnimatorConditionMode.Less, 0f, "VerticalSpeed");
            // MOVE-V1: a takeoff that lands quickly (buffered / low ledge) may cut the rise→fall blend short.
            var riseLand = Setup(rise.AddTransition(land), 0.05f);
            riseLand.interruptionSource = TransitionInterruptionSource.Destination;
            riseLand.AddCondition(AnimatorConditionMode.If, 0f, "Grounded");
            Setup(loco.AddTransition(fall), 0.2f).AddCondition(AnimatorConditionMode.IfNot, 0f, "Grounded");
            Setup(fall.AddTransition(land), 0.05f).AddCondition(AnimatorConditionMode.If, 0f, "Grounded");
            Setup(land.AddTransition(fall), 0.15f).AddCondition(AnimatorConditionMode.IfNot, 0f, "Grounded");

            // Moving again cuts the landing short after the first dip; standing still lets it finish.
            var landMoving = Setup(land.AddTransition(loco), 0.2f);
            landMoving.interruptionSource = TransitionInterruptionSource.Destination; // a buffered jump / fall may interrupt it
            landMoving.hasExitTime = true;
            landMoving.exitTime = 0.12f;
            landMoving.AddCondition(AnimatorConditionMode.Greater, 1f, "Speed");
            var landDone = Setup(land.AddTransition(loco), 0.25f);
            landDone.hasExitTime = true;
            landDone.exitTime = 0.55f;
            landDone.interruptionSource = TransitionInterruptionSource.Destination;

            // MOVE-V1-P05 (spec §8.1): Slide state. Placeholder motion = crouch idle; the slide pose itself is procedural
            // (CharacterLocomotionAnimator: body tilt + spine back-lean). Sliding is only ever true with V1 locomotion on, so
            // these transitions are inert in production scenes. Swappable for a real clip later.
            c.AddParameter("Sliding", AnimatorControllerParameterType.Bool);
            var slide = sm.AddState(CharacterLocomotionAnimator.SlideState, new Vector3(250f, 220f));
            slide.motion = Clip("Crouch_Idle_Loop");
            var toSlide = Setup(sm.AddAnyStateTransition(slide), 0.08f);
            toSlide.canTransitionToSelf = false;
            toSlide.AddCondition(AnimatorConditionMode.If, 0f, "Sliding");
            toSlide.AddCondition(AnimatorConditionMode.If, 0f, "Grounded");
            Setup(slide.AddTransition(loco), 0.15f).AddCondition(AnimatorConditionMode.IfNot, 0f, "Sliding");
            Setup(slide.AddTransition(fall), 0.1f).AddCondition(AnimatorConditionMode.IfNot, 0f, "Grounded");
            // A slide-jump: the Jump trigger's Any-state transition already leaves Slide (JumpRise via Any-state, §8.4).

            EditorUtility.SetDirty(c);
            AssetDatabase.SaveAssets();
            return c;
        }

        static AnimatorStateTransition Setup(AnimatorStateTransition t, float duration)
        {
            t.hasExitTime = false;
            t.hasFixedDuration = true;
            t.duration = duration;
            return t;
        }

        /// <summary>Sets the shared controller and adds the adapter on CV_Base (variants inherit both).</summary>
        static void PatchBasePrefab(RuntimeAnimatorController controller)
        {
            var root = PrefabUtility.LoadPrefabContents(CharacterVariationBuilder.BasePrefabPath);
            try
            {
                Configure(root, controller);
                PrefabUtility.SaveAsPrefabAsset(root, CharacterVariationBuilder.BasePrefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        /// <summary>Used by the base-prefab builder too, so a full library rebuild produces the same setup.</summary>
        public static void Configure(GameObject root, RuntimeAnimatorController controller)
        {
            var animator = root.GetComponentInChildren<Animator>();
            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
            var adapter = root.GetComponent<CharacterLocomotionAnimator>();
            if (adapter == null) adapter = root.AddComponent<CharacterLocomotionAnimator>();
            adapter.animator = animator;
        }
    }
}
