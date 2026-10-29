using UnityEngine;

namespace DeathDebt.Experimental
{
    /// <summary>
    /// Presentation adapter between movement and the shared CharacterLocomotion Animator Controller (Character Animation, TEMP values).
    /// It only reads: the velocity and grounded state of <see cref="source"/> (the player's CharacterController), or values a review
    /// tool sets with <see cref="SetPreviewMotion"/>. It never moves the player, never applies root motion and never writes to the
    /// controller, so movement speed, jump height and collision stay owned by the motor.
    ///
    /// Directional movement without directional clips: the legs turn toward the travel direction (the model's yaw), backward travel
    /// plays the forward gait in reverse, and the spine twists back so the chest keeps facing the view direction.
    /// Runs after the motor (execution order 100) so the Animator sees this frame's movement.
    /// </summary>
    [DefaultExecutionOrder(100)]
    public class CharacterLocomotionAnimator : MonoBehaviour
    {
        // Animator parameters (names match CharacterLocomotion.controller).
        public static readonly int SpeedId = Animator.StringToHash("Speed");
        public static readonly int PlayRateId = Animator.StringToHash("PlayRate");
        public static readonly int GroundedId = Animator.StringToHash("Grounded");
        public static readonly int VerticalSpeedId = Animator.StringToHash("VerticalSpeed");
        public static readonly int JumpId = Animator.StringToHash("Jump");
        public static readonly int LandImpactId = Animator.StringToHash("LandImpact");
        public const string LocomotionState = "Locomotion";

        /// <summary>
        /// Ground speed (m/s) at which each gait's planted foot matches the ground, on the 1.85 m prefab: how fast the foot moves
        /// backward while it is down (within 6 cm of its lowest point) with the character standing still. Blend thresholds in the
        /// controller use these; the adapter divides by the model's height scale so a resized character still matches.
        /// </summary>
        public const float WalkSpeed = 0.83f, JogSpeed = 4.2f, SprintSpeed = 5.25f;

        [Tooltip("Player CharacterController to read. Leave empty for review tools that call SetPreviewMotion.")]
        public CharacterController source;
        public Animator animator;

        [Header("Feel (TEMP)")]
        [Tooltip("Above the fastest clip's speed the gait plays faster to keep feet planted, up to this rate.")]
        public float maxPlaybackRate = 2f;
        [Tooltip("Time off the ground before the fall pose starts; hides step-downs and small bumps.")]
        public float fallDelay = 0.12f;
        [Tooltip("How quickly the legs turn toward the travel direction (degrees per second).")]
        public float legTurnSpeed = 720f;
        [Tooltip("Share of the leg turn the spine undoes, so the chest keeps facing the view (0 = none, 1 = all).")]
        [Range(0f, 1f)] public float torsoCounterTwist = 0.6f;
        [Tooltip("Fall speeds (m/s) mapped to landing weight 0 and 1.")]
        public Vector2 landImpactRange = new Vector2(3f, 12f);
        [Tooltip("Below this ground speed the character counts as standing (no leg turn).")]
        public float standSpeed = 0.2f;
        [Tooltip("A move longer than this in one frame is a respawn/teleport: the character snaps back to standing.")]
        public float teleportDistance = 2f;
        [Tooltip("Standing still while the body turns faster than this (degrees per second, e.g. re-aligning after the view turned): step in place.")]
        public float stepTurnRate = 30f;

        public float LegYaw { get; private set; }
        public bool Reversed { get; private set; }
        public bool VisualGrounded { get; private set; } = true;
        public int Teleports { get; private set; }
        /// <summary>Body yaw relative to the player's view (degrees), e.g. while the body stays planted and the view turns.</summary>
        public float BodyYawOffset { get; private set; }
        public bool SteppingInPlace { get; private set; }
        /// <summary>Model scale relative to the prefab (1 = the 1.85 m prefab); distances tuned on the prefab are multiplied by it.</summary>
        public float HeightScale => baseScale > 0f && model != null ? model.localScale.x / baseScale : 1f;
        /// <summary>
        /// Feet may be pinned: on the ground and either standing or really travelling through the world (not a run on the spot,
        /// such as the gallery demos, where pinned feet would freeze).
        /// </summary>
        public bool FootLockAllowed { get; private set; }
        public CharacterFootLock FootLock { get; private set; }

        static readonly string[] StateNames = { LocomotionState, "JumpRise", "Fall", "Land" };

        /// <summary>Name of the current base-layer state (QA and review overlays).</summary>
        public string StateName
        {
            get
            {
                var info = animator.GetCurrentAnimatorStateInfo(0);
                foreach (var s in StateNames)
                    if (info.IsName(s)) return s;
                return "?";
            }
        }

        Quaternion baseRotation;
        float baseScale;
        Transform model, spine, chest, upperChest;
        Vector3 lastPosition, lastRootPosition;
        float airTime, peakFallSpeed, lastBodyYaw;
        bool hasLast;

        Vector3 previewVelocity;
        bool previewGrounded = true;

        void Awake()
        {
            if (animator == null) animator = GetComponentInChildren<Animator>();
            animator.applyRootMotion = false;
            model = animator.transform;
            baseRotation = model.localRotation;
            baseScale = model.localScale.x;
            if (animator.isHuman)
            {
                spine = animator.GetBoneTransform(HumanBodyBones.Spine);
                chest = animator.GetBoneTransform(HumanBodyBones.Chest);
                upperChest = animator.GetBoneTransform(HumanBodyBones.UpperChest);
                FootLock = animator.GetComponent<CharacterFootLock>();
                if (FootLock == null) FootLock = animator.gameObject.AddComponent<CharacterFootLock>();
                FootLock.driver = this;
            }
            lastRootPosition = transform.position;
        }

        /// <summary>Review tools: motion relative to this character's facing (z forward), and whether it is on the ground.</summary>
        public void SetPreviewMotion(Vector3 localVelocity, bool grounded)
        {
            previewVelocity = localVelocity;
            previewGrounded = grounded;
        }

        /// <summary>Returns to standing at once (respawn, character swap). Clears jump/fall state and the leg turn.</summary>
        public void SnapToStanding()
        {
            airTime = 0f;
            peakFallSpeed = 0f;
            LegYaw = 0f;
            Reversed = false;
            VisualGrounded = true;
            model.localRotation = baseRotation;
            lastBodyYaw = transform.eulerAngles.y;
            lastRootPosition = transform.position;
            if (FootLock != null) FootLock.ReleaseAll();
            animator.ResetTrigger(JumpId);
            animator.SetBool(GroundedId, true);
            animator.SetFloat(SpeedId, 0f);
            animator.SetFloat(VerticalSpeedId, 0f);
            animator.Play(LocomotionState, 0, 0f);
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            Vector3 local;
            bool grounded;
            if (source != null)
            {
                var pos = source.transform.position;
                if (hasLast && (pos - lastPosition).sqrMagnitude > teleportDistance * teleportDistance)
                {
                    lastPosition = pos;
                    Teleports++;
                    SnapToStanding();
                    return;
                }
                lastPosition = pos;
                hasLast = true;
                local = transform.InverseTransformDirection(source.velocity);
                grounded = source.isGrounded;
            }
            else
            {
                local = previewVelocity;
                grounded = previewGrounded;
            }

            float vy = local.y;
            var flat = new Vector2(local.x, local.z);
            float speed = flat.magnitude;

            // Grounded state as the body should show it: a jump leaves at once, a step-down only after fallDelay.
            bool jumped = !grounded && vy > 2f && VisualGrounded;
            if (grounded)
            {
                if (!VisualGrounded)
                    animator.SetFloat(LandImpactId, Mathf.InverseLerp(landImpactRange.x, landImpactRange.y, peakFallSpeed));
                airTime = 0f;
                peakFallSpeed = 0f;
                VisualGrounded = true;
            }
            else
            {
                airTime += dt;
                peakFallSpeed = Mathf.Max(peakFallSpeed, -vy);
                if (jumped || airTime > fallDelay) VisualGrounded = false;
            }
            if (jumped) animator.SetTrigger(JumpId);

            // Leg direction: forward half plays the gait forward toward the travel direction, back half plays it reversed.
            float target = 0f;
            if (speed > standSpeed)
            {
                float angle = Mathf.Atan2(flat.x, flat.y) * Mathf.Rad2Deg; // 0 forward, +90 right, ±180 back
                float abs = Mathf.Abs(angle);
                if (abs > 110f) Reversed = true;
                else if (abs < 70f) Reversed = false; // 70–110: keep the previous choice so pure strafing does not flicker
                target = Reversed ? angle - 180f * Mathf.Sign(angle) : angle;
            }
            else Reversed = false;
            LegYaw = Mathf.MoveTowardsAngle(LegYaw, target, legTurnSpeed * dt);
            model.localRotation = Quaternion.AngleAxis(LegYaw, Vector3.up) * baseRotation;

            // The body may be turned against the view (planted while the view turns). While it turns back in place, step.
            float bodyYaw = transform.eulerAngles.y;
            BodyYawOffset = source != null ? Mathf.DeltaAngle(source.transform.eulerAngles.y, bodyYaw) : 0f;
            SteppingInPlace = speed <= standSpeed && VisualGrounded && Mathf.Abs(Mathf.DeltaAngle(lastBodyYaw, bodyYaw)) / dt > stepTurnRate;
            lastBodyYaw = bodyYaw;

            var travel = transform.position - lastRootPosition;
            travel.y = 0f;
            lastRootPosition = transform.position;
            FootLockAllowed = VisualGrounded && (speed <= standSpeed || travel.magnitude / dt > 0.5f * speed);

            float heightScale = HeightScale;
            float clipSpeed = SteppingInPlace ? WalkSpeed * 0.6f : speed / Mathf.Max(0.01f, heightScale);
            float rate = clipSpeed > SprintSpeed ? Mathf.Min(maxPlaybackRate, clipSpeed / SprintSpeed) : 1f;

            animator.SetFloat(SpeedId, clipSpeed);
            animator.SetFloat(PlayRateId, Reversed ? -rate : rate);
            animator.SetBool(GroundedId, VisualGrounded);
            animator.SetFloat(VerticalSpeedId, vy);
        }

        // After the Animator has posed the skeleton: twist the spine back toward the view direction (one frame behind a planted turn).
        void LateUpdate()
        {
            float turned = LegYaw + BodyYawOffset; // how far the hips face away from the view
            if (torsoCounterTwist <= 0f || Mathf.Abs(turned) < 0.01f || spine == null) return;
            var up = transform.up;
            int n = (spine ? 1 : 0) + (chest ? 1 : 0) + (upperChest ? 1 : 0);
            var step = Quaternion.AngleAxis(-turned * torsoCounterTwist / n, up);
            // Each rotation is around the world up axis and children inherit it, so the twist accumulates up the chain.
            if (spine) spine.rotation = step * spine.rotation;
            if (chest) chest.rotation = step * chest.rotation;
            if (upperChest) upperChest.rotation = step * upperChest.rotation;
        }
    }
}
