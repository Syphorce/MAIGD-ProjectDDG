using UnityEngine;

namespace DeathDebt.Experimental
{
    /// <summary>
    /// Procedural foot placement for the shared locomotion (Character Animation, TEMP values). Lives on the Animator's object
    /// (added by <see cref="CharacterLocomotionAnimator"/>) and runs in the IK pass, so it only bends the legs: it never moves
    /// the character or the player.
    /// Foot lock: when a foot comes down it is pinned where it landed until the clip lifts it (or the leg would stretch too far),
    /// so the planted foot does not slide or swing sideways. Foot lift: a foot that would sink into the surface is raised (never tilted) so the toes stay above
    /// the floor. Locking is off while the character is not really travelling (e.g. the gallery's run-on-the-spot demos).
    /// </summary>
    [DisallowMultipleComponent]
    public class CharacterFootLock : MonoBehaviour
    {
        public CharacterLocomotionAnimator driver;
        [Tooltip("Foot (ankle) height above the floor that counts as down, for the 1.85 m prefab (m).")]
        public float plantHeight = 0.13f;
        [Tooltip("Foot height that counts as lifted again (m, 1.85 m prefab); between the two, a foot keeps its state.")]
        public float releaseHeight = 0.17f;
        [Tooltip("A locked foot lets go when the animation pulls it this far from where it landed (m, 1.85 m prefab).")]
        public float maxStretch = 0.4f;
        [Tooltip("Stretch multiplier while the gait plays in reverse (backpedal): a reversed footfall lands with the toe-off's speed.")]
        public float reversedStretchScale = 1.4f;
        [Tooltip("While reversed the foot is low for a shorter part of the step, so the plant/release heights are multiplied by this.")]
        public float reversedHeightScale = 1f; // was 1.5: holding the lock that much longer lifted both feet walking backward (D-P1-1)
        [Tooltip("Seconds to blend a foot into and out of its lock.")]
        public float blendIn = 0.03f, blendOut = 0.1f;
        [Tooltip("Lowest the toe joint may go above the surface under the foot (m, 1.85 m prefab). The joint sits inside the foot, about " +
                 "0.028 m up when the foot is flat, so this stays below that.")]
        public float toeClearance = 0.015f;
        [Tooltip("Lowest the ankle may go above the surface under the foot (m, 1.85 m prefab; about 0.066 m when standing).")]
        public float ankleClearance = 0.05f;
        [Tooltip("Most a foot is raised to stay on top of the surface (m, 1.85 m prefab), e.g. stepping onto a ledge or landing in a crouch. " +
                 "The foot is lifted, never tilted, so it keeps the clip's angle. Only the amount the clip's foot would sink is applied, up to this cap.")]
        public float maxLift = 0.3f;
        [Tooltip("Layers that count as floor for the foot and toe checks.")]
        public LayerMask groundLayers = ~0;

        class Foot
        {
            public AvatarIKGoal goal;
            public Transform foot, toe;
            public float toeLength, weight, lift;
            public bool locked, armed = true;
            public Vector3 lockPos;
        }

        Animator anim;
        Foot[] feet;

        /// <summary>Feet currently pinned (QA hook).</summary>
        public int LockedFeet { get; private set; }

        /// <summary>Current lift of foot 0 (left) or 1 (right), in metres (QA hook).</summary>
        public float Lift(int i) => feet != null && i >= 0 && i < feet.Length ? feet[i].lift : 0f;

        /// <summary>Current lock blend of foot 0 (left) or 1 (right), 0–1 (QA hook).</summary>
        public float LockWeight(int i) => feet != null && i >= 0 && i < feet.Length ? feet[i].weight : 0f;

        void Awake()
        {
            anim = GetComponent<Animator>();
            feet = new[]
            {
                Make(AvatarIKGoal.LeftFoot, HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes),
                Make(AvatarIKGoal.RightFoot, HumanBodyBones.RightFoot, HumanBodyBones.RightToes),
            };
        }

        Foot Make(AvatarIKGoal goal, HumanBodyBones foot, HumanBodyBones toe)
        {
            var f = new Foot { goal = goal, foot = anim.GetBoneTransform(foot), toe = anim.GetBoneTransform(toe) };
            if (f.foot != null && f.toe != null) f.toeLength = Vector3.Distance(f.foot.position, f.toe.position);
            return f;
        }

        /// <summary>Releases both feet at once (respawn, character swap).</summary>
        public void ReleaseAll()
        {
            if (feet == null) return;
            foreach (var f in feet)
            {
                f.locked = false;
                f.armed = true;
                f.weight = 0f;
                f.lift = 0f;
            }
        }

        float Ground(Vector3 p)
        {
            // From above the foot downward; the player's own capsule is not hit because the ray starts inside it.
            if (Physics.Raycast(p + Vector3.up * 0.5f, Vector3.down, out var hit, 1.2f, groundLayers, QueryTriggerInteraction.Ignore))
                return hit.point.y;
            return driver != null ? driver.transform.position.y : transform.position.y;
        }

        void OnAnimatorIK(int layer)
        {
            if (driver == null || feet == null || !anim.isHuman) return;
            float s = driver.HeightScale, dt = Time.deltaTime;
            float hs = s * (driver.Reversed ? reversedHeightScale : 1f);
            bool allow = driver.FootLockAllowed;
            int locked = 0;
            foreach (var f in feet)
            {
                if (f.foot == null) continue;
                // In the IK pass the bones hold this frame's clip pose, and the solver puts the ankle bone on the goal. The
                // reported goal sits about 5 cm off the ankle (in the foot's frame), so writing it back would raise every
                // foot the lock holds (D-R3-1): goals are built from the ankle bone. Plant and release still read the
                // reported goal's height, which the thresholds were tuned on.
                var p = anim.GetIKPosition(f.goal);
                var r = anim.GetIKRotation(f.goal);
                var ankle = f.foot.position;
                float ground = Ground(p), h = p.y - ground;

                if (h > releaseHeight * hs) f.armed = true;
                if (!allow) f.locked = false;
                else if (!f.locked && f.armed && h < plantHeight * hs)
                {
                    f.locked = true;
                    f.armed = false; // one lock per footfall
                    f.lockPos = ankle;
                }
                if (f.locked)
                {
                    var d = ankle - f.lockPos;
                    d.y = 0f;
                    float stretch = maxStretch * s * (driver.Reversed ? reversedStretchScale : 1f);
                    if (h > releaseHeight * hs || d.magnitude > stretch) f.locked = false;
                }
                f.weight = Mathf.MoveTowards(f.weight, f.locked ? 1f : 0f, dt / Mathf.Max(0.001f, f.locked ? blendIn : blendOut));
                if (f.locked) locked++;

                // Foot lift: a foot that would sink into the surface (stepping onto something, landing in a crouch) is raised and
                // the knee bends; it is never tilted. It is worked out fresh each frame from the reported goal's height (as the
                // clearances were tuned), never accumulated, so it can't run away to maxLift (D-R3-1). The ankle-to-toe offset
                // comes from the bones; the lift only translates the foot, so that offset never includes it.
                float target = 0f;
                if (driver.VisualGrounded && h < releaseHeight * hs * 2f)
                {
                    target = ankleClearance * s - h;
                    if (f.toe != null)
                    {
                        var toe = p + (f.toe.position - ankle);
                        target = Mathf.Max(target, toeClearance * s - (toe.y - Ground(toe)));
                    }
                    target = Mathf.Clamp(target, 0f, maxLift * s);
                }
                // Rise at once so the foot never shows inside the floor; settle back down smoothly.
                f.lift = target >= f.lift ? target : Mathf.MoveTowards(f.lift, target, 2f * dt);

                // One goal for both: horizontal pin (by lock weight) and the lift; the rotation goal keeps the clip's foot angle.
                bool active = f.weight > 0f || f.lift > 0.0005f;
                var goal = new Vector3(Mathf.Lerp(ankle.x, f.lockPos.x, f.weight), ankle.y + f.lift, Mathf.Lerp(ankle.z, f.lockPos.z, f.weight));
                anim.SetIKPositionWeight(f.goal, active ? 1f : 0f);
                anim.SetIKPosition(f.goal, goal);
                anim.SetIKRotationWeight(f.goal, active ? 1f : 0f);
                anim.SetIKRotation(f.goal, r);
            }
            LockedFeet = locked;
        }
    }
}
