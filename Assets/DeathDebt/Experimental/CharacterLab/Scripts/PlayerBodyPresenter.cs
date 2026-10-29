using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace DeathDebt.Experimental
{
    /// <summary>
    /// Visual-only full-body representation of the player (Stage 2 Character Lab, TEMP).
    /// Lives on a child of the Player root, so it inherits the motor's position and yaw and never writes back:
    /// the motor, CharacterController and camera stay authoritative. The Animator never applies root motion.
    ///
    /// First-person head treatment ("split renderer"): each body SkinnedMeshRenderer is duplicated once.
    /// The original draws for the camera with shadows off and its head bones remapped to a zero-scale proxy,
    /// so the head never covers the view. The duplicate is ShadowsOnly and keeps the real bones, so the
    /// shadow still has a head and the animated skeleton is never deformed.
    /// </summary>
    public class PlayerBodyPresenter : MonoBehaviour
    {
        [Tooltip("Animator on the character model (Humanoid avatar). Root motion is forced off.")]
        public Animator animator;
        [Tooltip("True on the player (head hidden from the first-person camera); false for lineup display copies.")]
        public bool firstPerson = true;
        [Tooltip("How far the body sits behind the camera (m), so looking down shows the torso without seeing inside the neck. TEMP.")]
        public float bodyBackOffset = 0.12f;
        [Tooltip("In first person, scale the model so its head bone sits this far below the player camera (m). 0 disables the fit. TEMP.")]
        public float headBelowEye = 0.10f;
        [Tooltip("Renderers that are only head parts (hair, eyebrows, hats). In first person they become ShadowsOnly.")]
        public List<Renderer> headOnlyRenderers = new List<Renderer>();

        readonly List<GameObject> shadowCopies = new List<GameObject>();
        Transform headProxy;

        void Awake()
        {
            if (animator == null) animator = GetComponentInChildren<Animator>();
            if (animator != null)
            {
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            }
        }

        // Start, not Awake, so a spawner can set firstPerson right after Instantiate.
        void Start()
        {
            if (firstPerson) EnableFirstPerson();
        }

        /// <summary>Applies the body offset and the split-renderer head treatment. Idempotent; also used by edit-mode captures.</summary>
        public void EnableFirstPerson()
        {
            transform.localPosition = new Vector3(0f, 0f, -bodyBackOffset);
            if (headProxy == null)
            {
                FitToEye();
                ApplyFirstPersonHead();
            }
        }

        /// <summary>
        /// Scales the model so the head bone sits <see cref="headBelowEye"/> under the player camera. Reads the camera
        /// height only; the camera, motor and capsule are untouched. Models with large heads end up taller than the capsule.
        /// </summary>
        void FitToEye()
        {
            var motor = GetComponentInParent<FirstPersonPlayerMotor>();
            if (headBelowEye <= 0f || motor == null || motor.cameraRig == null || animator == null || !animator.isHuman) return;
            animator.Update(0f); // current (idle) pose
            var head = animator.GetBoneTransform(HumanBodyBones.Head);
            float headY = head.position.y - transform.position.y;
            float targetY = motor.cameraRig.transform.localPosition.y - headBelowEye;
            if (headY <= 0.01f) return;
            animator.transform.localScale *= targetY / headY;
            FitScale = targetY / headY;
        }

        /// <summary>Scale factor applied by the first-person fit (1 = none). QA hook.</summary>
        public float FitScale { get; private set; } = 1f;

        void ApplyFirstPersonHead()
        {
            if (animator == null) animator = GetComponentInChildren<Animator>();
            var head = animator != null && animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.Head) : null;
            if (head == null)
            {
                Debug.LogWarning($"[PlayerBodyPresenter] {name}: no humanoid head bone; head stays visible.", this);
                return;
            }
            headProxy = new GameObject("FirstPersonHeadProxy").transform;
            headProxy.SetParent(head.parent, false);
            headProxy.SetPositionAndRotation(head.position, head.rotation);
            headProxy.localScale = Vector3.one * 0.0001f;

            var headBones = new HashSet<Transform>(head.GetComponentsInChildren<Transform>(true));
            foreach (var r in animator.GetComponentsInChildren<Renderer>(true))
            {
                if (headOnlyRenderers.Contains(r)) { r.shadowCastingMode = ShadowCastingMode.ShadowsOnly; continue; }
                if (!(r is SkinnedMeshRenderer smr)) continue;

                var copy = new GameObject(smr.name + "_Shadow");
                copy.transform.SetParent(smr.transform.parent, false);
                copy.transform.SetLocalPositionAndRotation(smr.transform.localPosition, smr.transform.localRotation);
                copy.transform.localScale = smr.transform.localScale;
                var shadow = copy.AddComponent<SkinnedMeshRenderer>();
                shadow.sharedMesh = smr.sharedMesh;
                shadow.sharedMaterials = smr.sharedMaterials;
                shadow.rootBone = smr.rootBone;
                shadow.bones = smr.bones;
                shadow.localBounds = smr.localBounds;
                shadow.updateWhenOffscreen = true;
                shadow.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
                shadowCopies.Add(copy);

                var bones = smr.bones;
                for (int i = 0; i < bones.Length; i++)
                    if (headBones.Contains(bones[i])) bones[i] = headProxy;
                smr.bones = bones;
                smr.shadowCastingMode = ShadowCastingMode.Off;
                smr.updateWhenOffscreen = true; // bounds stay valid when the camera is inside the body
            }
        }

        /// <summary>Plays a named Animator state (lab clip preview only; Stage 3 owns the real state machine).</summary>
        public void Play(string state)
        {
            if (animator != null) animator.CrossFadeInFixedTime(state, 0.2f);
        }

        /// <summary>Number of ShadowsOnly copies created (QA hook).</summary>
        public int ShadowCopyCount => shadowCopies.Count;
        public Transform HeadProxy => headProxy;
    }
}
