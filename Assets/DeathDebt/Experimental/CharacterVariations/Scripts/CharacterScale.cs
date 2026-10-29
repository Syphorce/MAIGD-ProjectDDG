using UnityEngine;

namespace DeathDebt.Experimental
{
    /// <summary>Character height helpers (Character Animation). Height is the top of the skull, read from the rig, not the hair.</summary>
    public static class CharacterScale
    {
        /// <summary>
        /// Height of the top of the skull above <paramref name="ground"/> in the Animator's current pose: the highest transform under the
        /// head bone (the rig's HeadTop end bone). Returns 0 for non-humanoid rigs.
        /// </summary>
        public static float SkullTop(Animator animator, Transform ground)
        {
            var head = animator != null && animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.Head) : null;
            if (head == null) return 0f;
            float top = head.position.y;
            foreach (var t in head.GetComponentsInChildren<Transform>(true)) top = Mathf.Max(top, t.position.y);
            return top - ground.position.y;
        }

        /// <summary>Scales the Animator's transform so the skull top sits at <paramref name="height"/>. Returns the factor applied.</summary>
        public static float FitHeight(Animator animator, Transform ground, float height)
        {
            animator.Update(0f); // current pose
            float now = SkullTop(animator, ground);
            if (now <= 0.01f || height <= 0f) return 1f;
            float k = height / now;
            animator.transform.localScale *= k;
            return k;
        }
    }
}
