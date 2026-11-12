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
    ///
    /// Visual facing owner (MOVE-V1 facing fix): this component is the ONE writer of the visible body's yaw. It rotates only the
    /// model transform (the Animator's object, a child of the adapter root), never the player, the motor or the body parent.
    /// First person (default, faceMovement = false): unchanged rule above (legs turn within +-90 degrees, backward = reversed
    /// gait, torso counter-twist). Third person (faceMovement = true, set by PlayerCharacterRig): the whole body turns to face
    /// the travel direction at any angle, plays the gait forward, holds that facing when stopping, and does not counter-twist.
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
        /// <summary>MOVE-V1: 0 standing … 1 crouched, from the player's actual capsule height (clamped).</summary>
        public static readonly int CrouchId = Animator.StringToHash("Crouch");
        /// <summary>MOVE-V1-P05: true while the motor reports an active slide (never from keys).</summary>
        public static readonly int SlidingId = Animator.StringToHash("Sliding");
        public const string LocomotionState = "Locomotion";
        public const string SlideState = "Slide";

        // ---------------- MOVE-V1-P05 procedural layer (TEMP; active only when the rig turns it on for V1) ----------------
        /// <summary>Reads the motor's slide state (wired by PlayerCharacterRig). Null = never sliding (production, review tools).</summary>
        public System.Func<bool> slidingSource;
        /// <summary>
        /// MOVE-V1-P07: the motor's planar (horizontal) velocity, read only while <see cref="slidingSource"/> reports a slide (wired by
        /// PlayerCharacterRig). Null = always use the CharacterController's velocity (production, review tools).
        /// Why: the motor's slide is the authoritative "supported slide" state. On stairs the motor settles the capsule onto each
        /// tread with an extra vertical-only move (slide step-down), after which <c>CharacterController.velocity</c> reports
        /// ~0 horizontal speed for one or two frames although the slide carries on at full speed. Read raw, that dropped the
        /// Speed and PlayRate parameters to 0 and snapped the facing trim at every riser (measured P07: Speed 8.6 → 0,
        /// trim −20.5° → 0° per step-down).
        /// </summary>
        public System.Func<Vector3> slideVelocitySource;
        /// <summary>
        /// P07R2: true while the motor refuses to raise the capsule for lack of headroom (wired by PlayerCharacterRig). Together with a
        /// capsule below crouch height it means "held low by a ceiling" (see <see cref="holdLowPoseUnderCeiling"/>). Null = never.
        /// A capsule that is merely still rising after a slide in open space is not blocked, so ordinary slide exits keep their timing.
        /// </summary>
        public System.Func<bool> headroomBlockedSource;
        /// <summary>Horizontal velocity the body was animated with this frame (world, m/s). QA hook.</summary>
        public Vector3 PresentedVelocity { get; private set; }
        /// <summary>Turns on the acceleration/turn lean spring. Off by default so production and ART03 poses are unchanged.</summary>
        [System.NonSerialized] public bool proceduralEnabled;
        /// <summary>
        /// Third-person movement facing (set by PlayerCharacterRig from the camera view). When true and a <see cref="source"/> is
        /// read, the body yaw (<see cref="LegYaw"/>, relative to this root) follows the travel direction over the full circle;
        /// <see cref="Reversed"/> stays false and the spine counter-twist is skipped. False = the first-person rule, unchanged.
        /// </summary>
        [System.NonSerialized] public bool faceMovement;
        /// <summary>True while the third-person movement-facing rule is in effect (QA hook).</summary>
        public bool FaceMovementActive => faceMovement && source != null;
        /// <summary>Trim (degrees) applied to the model yaw this frame (0 in first person and at idle). QA hook.</summary>
        public float FacingTrimApplied { get; private set; }
        [Header("Third-person facing (TEMP)")]
        [Tooltip("TEMP. Degrees per second the body turns toward the travel direction in third person (180 degrees in 1/3 s).")]
        public float facingTurnSpeed = 540f;
        [Tooltip("TEMP. Seconds the third-person body keeps its last facing after stopping, before it turns back to the view direction.")]
        public float facingHoldTime = 0.6f;
        [Tooltip("TEMP. Visual yaw trim (degrees, + = right) added to the third-person facing while moving, to cancel the moving clips' " +
                 "built-in body yaw. Measured 2026-11-11: Jog/Sprint loops turn the pelvis +20.5° and chest +21° right of the root; idle ≈ 0°.")]
        public float facingTrim = -20.5f;
        [Tooltip("TEMP. Speed (m/s) at which the facing trim is fully applied; it fades in from standSpeed (idle clips need no trim).")]
        public float facingTrimFullSpeed = 2f;
        float idleTime;

        [Header("MOVE-V1 slide pose: feet-first baseball slide (TEMP, P07 R2)")]
        [Tooltip("TEMP (P07 R2). How far the pelvis and torso lie back from upright at full slide weight (degrees; 0 = upright, 90 = flat " +
                 "on the surface). Measured from the supporting surface's slope, so the torso stays near parallel on ramps and stairs too. " +
                 "Applied to the humanoid body in the IK pass (CharacterFootLock), so the legs, spine, arms and head follow it.")]
        [Range(0f, 90f)] public float slideRecline = 86f;
        [Tooltip("TEMP (P07 R2). Height of the humanoid body centre (pelvis) above the supporting surface at full slide weight " +
                 "(m, 1.85 m prefab; scaled with the character). A contact check then lifts the body if any part would sink into the surface.")]
        public float slideHipHeight = 0.2f;
        [Tooltip("TEMP (P07 R2). The pelvis sits this far behind the capsule centre along travel (m, 1.85 m prefab), so the legs lead " +
                 "ahead of the capsule and the reclined torso trails behind it.")]
        public float slideHipsBack = 0.15f;
        [Tooltip("TEMP (P07 R2). Head look-at weight while sliding (0 = the clip's head; 1 = the head turns to look along the travel " +
                 "direction, chin toward the chest). The spine share is small so the torso stays reclined.")]
        [Range(0f, 1f)] public float slideHeadLook = 0.75f;
        [Tooltip("TEMP (P07 R2). Seconds the slide pose takes to follow a change of surface slope (ramp start/end, stair edges).")]
        public float slideSlopeFollowTime = 0.08f;
        [Tooltip("TEMP. Seconds for the slide pose to blend in / out (exit ≤ 0.1 s so a slide-jump is never held back).")]
        public float slideBlendIn = 0.08f, slideBlendOut = 0.1f;
        [Tooltip("TEMP (P07R2). When no slide is active but an overhead obstacle holds the capsule below crouch height (a space only " +
                 "a slide fits), keep the existing low slide pose instead of the full crouch clip, so the visible body follows the " +
                 "collider and stays out of the ceiling. It returns to the crouch as soon as the capsule reaches crouch height. " +
                 "Presentation only: movement rules are unchanged. Off = the old full crouch (which pokes through a slide-only ceiling).")]
        public bool holdLowPoseUnderCeiling = true;
        [Tooltip("TEMP (P07R2). The capsule counts as held low when it is at least this far (m) below the crouch height. Small on purpose: " +
                 "a ceiling just under the crouch fit (≈1.21–1.24 m) holds the capsule at 1.17–1.20, where the full crouch pose would meet it. " +
                 "When crouch fits, the capsule reaches exactly the crouch height, so this never flickers.")]
        public float lowPoseHeightMargin = 0.005f;
        /// <summary>P08 (TEMP, Engineering review): once held, the low pose is released only when the capsule is back within this
        /// distance (m) of crouch height, so a capsule hovering at the entry threshold cannot flicker between poses.</summary>
        public const float LowPoseReleaseMargin = 0.001f;
        [Header("MOVE-V1 lean spring (TEMP)")]
        [Tooltip("TEMP. Degrees of pitch per m/s² of forward acceleration (+ = lean into acceleration).")]
        public float leanPerAccel = 0.12f;
        [Tooltip("TEMP. Degrees of roll per m/s² of sideways (turning) acceleration.")]
        public float leanPerTurn = 0.15f;
        public float leanMaxPitch = 10f, leanMaxRoll = 12f;
        [Tooltip("TEMP. Lean spring settle time (s), critically damped.")]
        public float leanSettleTime = 0.12f;

        /// <summary>
        /// MOVE-V1-P05 speed-tier comparison (spec §8.1; the HCD picks one visually).
        /// Physical: today's thresholds (the clip whose natural foot speed matches; above Sprint_Loop's speed it plays faster).
        /// TierMapped: run speed shows the Jog clip and sprint speed shows the Sprint clip, each at ≤ maxPlaybackRate, so
        /// sprint reads as a different gait rather than "the same clip, faster".
        /// </summary>
        public enum SpeedTierMapping { Physical, TierMapped }
        [System.NonSerialized] public SpeedTierMapping speedTierMapping = SpeedTierMapping.Physical;
        float tierRun = 6.5f, tierSprint = 9f;
        /// <summary>Run and sprint ground speeds (m/s) used by the tier-mapped mode (set each frame by the rig).</summary>
        public void SetSpeedTiers(float run, float sprint) { tierRun = Mathf.Max(WalkSpeed + 0.1f, run); tierSprint = Mathf.Max(tierRun + 0.1f, sprint); }

        /// <summary>Tier-mapped blend value for a ground speed (in prefab metres per second), and the play rate that keeps feet planted.</summary>
        void TierMap(float clipSpeed, out float param, out float rate)
        {
            float run = tierRun / Mathf.Max(0.01f, HeightScale), sprint = tierSprint / Mathf.Max(0.01f, HeightScale);
            if (clipSpeed <= WalkSpeed) { param = clipSpeed; rate = 1f; return; }
            if (clipSpeed <= run) param = Mathf.Lerp(WalkSpeed, JogSpeed, (clipSpeed - WalkSpeed) / (run - WalkSpeed));
            else if (clipSpeed <= sprint) param = Mathf.Lerp(JogSpeed, SprintSpeed, (clipSpeed - run) / (sprint - run));
            else param = SprintSpeed;
            rate = Mathf.Min(maxPlaybackRate, clipSpeed / Mathf.Max(0.01f, param));
        }

        /// <summary>Slide pose weight 0..1 (eased). QA hook.</summary>
        public float SlideWeight { get; private set; }

        /// <summary>P07R2: true while the low pose is held because the capsule is below crouch height without a slide. QA hook.</summary>
        public bool LowPoseHeld { get; private set; }

        // ---- P07 R2 slide frame (computed in Update while the slide pose is on; read by CharacterFootLock's IK pass) ----
        /// <summary>Travel direction along the supporting surface (world, unit). Valid while <see cref="SlideWeight"/> &gt; 0.</summary>
        public Vector3 SlideForward { get; private set; } = Vector3.forward;
        /// <summary>Supporting-surface normal used by the slide pose (world, unit; slope along travel only, eased).</summary>
        public Vector3 SlideUp { get; private set; } = Vector3.up;
        /// <summary>Point on the supporting surface under the capsule centre (world).</summary>
        public Vector3 SlideSupportPoint { get; private set; }
        /// <summary>QA hook: angle (degrees) of the hips-to-neck direction above the support plane after the final pose (0 = parallel; 90 = upright).</summary>
        public float SlideTorsoPitch { get; private set; } = 90f;
        /// <summary>QA hook: how far the contact check lifted the body this frame so no part sinks into the surface (m).</summary>
        public float SlideContactLift { get; private set; }
        float slideSlope, slideSlopeVel;
        Vector3 baseLocalPosition;
        readonly RaycastHit[] slideHits = new RaycastHit[6];

        /// <summary>Height of the surface under <paramref name="p"/> (ray from <paramref name="up"/> m above it), ignoring the player; NaN if none.</summary>
        public float SurfaceBelow(Vector3 p, float up = 0.35f, float down = 1.2f)
        {
            int n = Physics.RaycastNonAlloc(p + Vector3.up * up, Vector3.down, slideHits, up + down, ~0, QueryTriggerInteraction.Ignore);
            float best = float.NaN, bestDist = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                var hit = slideHits[i];
                if (source != null && hit.collider.transform.IsChildOf(source.transform)) continue; // the player's capsule and body
                if (hit.distance < bestDist) { bestDist = hit.distance; best = hit.point.y; }
            }
            return best;
        }

        /// <summary>
        /// P07 R2: slide frame for this frame's pose: travel direction, the supporting surface under the capsule and its slope along
        /// travel (from the surface heights 0.8 m ahead and behind, so a staircase reads as its incline and a ramp as its slope).
        /// </summary>
        void UpdateSlideFrame(float travelYaw, float dt)
        {
            var root = transform.position;
            var flatF = transform.rotation * (Quaternion.AngleAxis(travelYaw, Vector3.up) * Vector3.forward);
            flatF = Vector3.ProjectOnPlane(flatF, Vector3.up).normalized;
            if (flatF.sqrMagnitude < 1e-6f) flatF = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
            float g0 = SurfaceBelow(root);
            if (float.IsNaN(g0)) g0 = root.y;
            float gf = SurfaceBelow(root + flatF * 0.8f), gb = SurfaceBelow(root - flatF * 0.8f);
            if (float.IsNaN(gf)) gf = g0;
            if (float.IsNaN(gb)) gb = g0;
            float target = Mathf.Clamp(Mathf.Atan2(gb - gf, 1.6f) * Mathf.Rad2Deg, -35f, 35f); // + = surface descends along travel
            if (SlideWeight <= 0f) { slideSlope = target; slideSlopeVel = 0f; }
            else slideSlope = Mathf.SmoothDamp(slideSlope, target, ref slideSlopeVel, Mathf.Max(0.01f, slideSlopeFollowTime), Mathf.Infinity, dt);
            var right = Vector3.Cross(Vector3.up, flatF);
            var tilt = Quaternion.AngleAxis(slideSlope, right);
            SlideForward = tilt * flatF;
            SlideUp = tilt * Vector3.up;
            SlideSupportPoint = new Vector3(root.x, g0, root.z);
        }

        static readonly HumanBodyBones[] ContactBones =
        {
            HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest, HumanBodyBones.Head,
            HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot,
            HumanBodyBones.LeftHand, HumanBodyBones.RightHand, HumanBodyBones.LeftLowerArm, HumanBodyBones.RightLowerArm,
            HumanBodyBones.LeftToes, HumanBodyBones.RightToes,
        };
        /// <summary>Approximate mesh thickness below each contact bone (m, 1.85 m prefab): skin/clothing under the joint when lying.</summary>
        static readonly float[] ContactMargins = { 0.12f, 0.14f, 0.16f, 0.16f, 0.1f, 0.06f, 0.06f, 0.06f, 0.06f, 0.04f, 0.04f, 0.05f, 0.05f, 0.03f, 0.03f };

        /// <summary>
        /// P07 R2 contact check (after the IK pass has posed the body): no contact bone may sit closer to the surface under it than
        /// its mesh margin. If one would, the whole model is lifted by the largest shortfall this frame (never lowered, never
        /// accumulated: Update resets the model position). Riding over a stair edge therefore lifts the body instead of burying it.
        /// </summary>
        void ApplySlideContact()
        {
            SlideContactLift = 0f;
            if (SlideWeight <= 0f || !animator.isHuman) return;
            float s = HeightScale, lift = 0f;
            for (int i = 0; i < ContactBones.Length; i++)
            {
                var b = animator.GetBoneTransform(ContactBones[i]);
                if (b == null) continue;
                float g = SurfaceBelow(b.position, 0.35f, 0.8f);
                if (float.IsNaN(g)) continue;
                lift = Mathf.Max(lift, g + ContactMargins[i] * s - b.position.y);
            }
            if (lift > 0f)
            {
                model.position += Vector3.up * lift;
                SlideContactLift = lift;
            }
        }

        void MeasureSlideTorso()
        {
            var hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            var neck = animator.GetBoneTransform(HumanBodyBones.Neck);
            if (hips == null || neck == null) { SlideTorsoPitch = 90f; return; }
            var d = (neck.position - hips.position).normalized;
            SlideTorsoPitch = 90f - Vector3.Angle(d, SlideWeight > 0f ? SlideUp : Vector3.up);
        }
        /// <summary>Current lean (degrees): x = pitch forward, y = roll right. QA hook.</summary>
        public Vector2 Lean => lean;
        Vector2 lean, leanVel;
        Vector3 lastVelocity;
        bool hasSlidingParam;

        /// <summary>
        /// Ground speed (m/s) at which each gait's planted foot matches the ground, on the 1.85 m prefab: how fast the foot moves
        /// backward while it is down (within 6 cm of its lowest point) with the character standing still. Blend thresholds in the
        /// controller use these; the adapter divides by the model's height scale so a resized character still matches.
        /// </summary>
        public const float WalkSpeed = 0.83f, JogSpeed = 4.2f, SprintSpeed = 5.25f;
        /// <summary>
        /// MOVE-V1 (TEMP): ground speed of UAL1 Crouch_Fwd_Loop at natural rate, same basis as the constants above (measured
        /// 2026-11-10 by AnimationMode sampling: 0.69 m/s raw, scaled by the walk calibration 0.83/0.95).
        /// </summary>
        public const float CrouchWalkSpeed = 0.6f;

        [Tooltip("MOVE-V1 (TEMP): the crouch-walk clip may play up to this rate to keep up with the crouch speed.")]
        public float crouchMaxPlaybackRate = 3f;

        /// <summary>Crouch weight sent to the Animator this frame (0 standing … 1 crouched). QA hook.</summary>
        public float CrouchWeight { get; private set; }

        float standHeight, crouchHeight;
        bool hasCrouchParam;

        /// <summary>
        /// MOVE-V1: capsule heights that mean standing and fully crouched. The crouch weight is read from the source
        /// CharacterController's actual height, so the pose follows the collider. Equal heights (the default) = never crouched.
        /// </summary>
        public void SetPostureReference(float stand, float crouch)
        {
            standHeight = stand;
            crouchHeight = crouch;
        }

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

        static readonly string[] StateNames = { LocomotionState, "JumpRise", "Fall", "Land", SlideState };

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
            baseLocalPosition = model.localPosition;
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
            foreach (var p in animator.parameters)
            {
                if (p.nameHash == CrouchId && p.type == AnimatorControllerParameterType.Float) hasCrouchParam = true;
                if (p.nameHash == SlidingId && p.type == AnimatorControllerParameterType.Bool) hasSlidingParam = true;
            }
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
            SlideWeight = 0f;
            lean = leanVel = Vector2.zero;
            model.localRotation = baseRotation;
            model.localPosition = baseLocalPosition;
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
            // MOVE-V1-P05: the motor's state (never keys). P07: also decides which velocity and support the body shows below.
            bool sliding = slidingSource != null && slidingSource();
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
                var world = source.velocity;
                if (sliding && slideVelocitySource != null)
                {
                    // P07: a supported slide shows the motor's slide velocity, not the frame's last contact move (see slideVelocitySource).
                    var planar = slideVelocitySource();
                    world = new Vector3(planar.x, world.y, planar.z);
                }
                PresentedVelocity = new Vector3(world.x, 0f, world.z);
                local = transform.InverseTransformDirection(world);
                // P07: the motor only keeps a slide while it is supported (it ends it with LeftGround on the first unsupported
                // frame, and a jump ends it in the same frame), so an active slide counts as grounded for the body. Real ledges and
                // jumps fall through to the raw contact because the motor has already ended the slide when this runs.
                grounded = source.isGrounded || sliding;
            }
            else
            {
                local = previewVelocity;
                grounded = previewGrounded;
                PresentedVelocity = transform.TransformDirection(new Vector3(local.x, 0f, local.z));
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
            bool facing = FaceMovementActive;
            if (facing)
            {
                // Third person: face the travel direction over the full circle; the gait always plays forward.
                Reversed = false;
                if (speed > standSpeed)
                {
                    target = Mathf.Atan2(flat.x, flat.y) * Mathf.Rad2Deg; // 0 forward, +90 right, ±180 back
                    idleTime = 0f;
                }
                else
                {
                    idleTime += dt;
                    target = idleTime > facingHoldTime ? 0f : LegYaw; // keep the last facing, then square up to the view
                }
            }
            else if (speed > standSpeed)
            {
                idleTime = 0f;
                float angle = Mathf.Atan2(flat.x, flat.y) * Mathf.Rad2Deg; // 0 forward, +90 right, ±180 back
                float abs = Mathf.Abs(angle);
                if (abs > 110f) Reversed = true;
                else if (abs < 70f) Reversed = false; // 70–110: keep the previous choice so pure strafing does not flicker
                target = Reversed ? angle - 180f * Mathf.Sign(angle) : angle;
            }
            else Reversed = false;
            float turnRate = facing ? (speed > standSpeed ? facingTurnSpeed : facingTurnSpeed * 0.5f) : legTurnSpeed;
            LegYaw = Mathf.MoveTowardsAngle(LegYaw, target, turnRate * dt);
            // Frame the procedural lean works in: the view frame normally, the body's facing frame in third person.
            Quaternion lookFrame = facing ? Quaternion.AngleAxis(LegYaw, Vector3.up) : Quaternion.identity;

            // MOVE-V1-P05 slide: the motor's state (never keys) drives the eased pose weight. Exit is fast so a slide-jump
            // is never held back (spec §8.4: slide weight → 0 over ≤ 0.1 s). (P07: grounded already includes the supported slide.)
            // P07R2: the physical posture is authoritative. A capsule held below crouch height by a ceiling keeps the low pose.
            // P08 hysteresis (QA v4: at a ~1.235 m roof and 144 fps the capsule hovers at crouch - margin and the pose flipped once
            // while crouch-walking). Enter: blocked AND below crouch - margin. Stay: until the capsule is back within
            // LowPoseReleaseMargin of crouch height (a momentary blocked=false is ignored; the capsule height decides). Same idea
            // as the Reversed 70–110° band above.
            bool lowPoseEligible = holdLowPoseUnderCeiling && !sliding && grounded && source != null && standHeight - crouchHeight > 1e-3f;
            LowPoseHeld = lowPoseEligible && (LowPoseHeld
                ? source.height < crouchHeight - Mathf.Min(LowPoseReleaseMargin, lowPoseHeightMargin)
                : source.height < crouchHeight - lowPoseHeightMargin && headroomBlockedSource != null && headroomBlockedSource());
            float wTarget = (sliding && grounded) || LowPoseHeld ? 1f : 0f;
            float wRate = 1f / Mathf.Max(0.01f, wTarget > SlideWeight ? slideBlendIn : slideBlendOut);
            SlideWeight = Mathf.MoveTowards(SlideWeight, wTarget, wRate * dt);
            FacingTrimApplied = facing ? facingTrim * Mathf.InverseLerp(standSpeed, Mathf.Max(standSpeed + 0.01f, facingTrimFullSpeed), speed) : 0f;
            var yawRot = Quaternion.AngleAxis(LegYaw + FacingTrimApplied, Vector3.up);
            // P07 R2: the slide body pose (recline, pelvis height, feet, head) is applied to the humanoid body in the IK pass
            // (CharacterFootLock), in this slide frame. The model root only yaws; its position is reset here each frame and only
            // the post-IK contact check may lift it.
            float travelYaw = Reversed ? LegYaw + 180f : LegYaw;
            if (SlideWeight > 0f || wTarget > 0f) UpdateSlideFrame(travelYaw, dt);
            model.localRotation = yawRot * baseRotation;
            model.localPosition = baseLocalPosition;

            // The body may be turned against the view (planted while the view turns). While it turns back in place, step.
            float bodyYaw = transform.eulerAngles.y;
            BodyYawOffset = source != null ? Mathf.DeltaAngle(source.transform.eulerAngles.y, bodyYaw) : 0f;
            SteppingInPlace = speed <= standSpeed && VisualGrounded && Mathf.Abs(Mathf.DeltaAngle(lastBodyYaw, bodyYaw)) / dt > stepTurnRate;
            lastBodyYaw = bodyYaw;

            var travel = transform.position - lastRootPosition;
            travel.y = 0f;
            lastRootPosition = transform.position;
            // Foot lock is off while sliding (spec §8.2, R-ANI-07): the feet travel with the body.
            FootLockAllowed = VisualGrounded && !sliding && SlideWeight <= 0f && (speed <= standSpeed || travel.magnitude / dt > 0.5f * speed);

            // MOVE-V1-P05 lean spring: planar acceleration in the body frame → pitch (accelerate/brake) and roll (turning),
            // critically damped and clamped. Only with V1 on (proceduralEnabled); otherwise it stays at zero.
            if (proceduralEnabled && source != null)
            {
                Vector3 v = PresentedVelocity; // horizontal; the motor's slide velocity during a slide (P07)
                Vector3 a = grounded ? (v - lastVelocity) / dt : Vector3.zero;
                lastVelocity = v;
                Vector3 la = facing ? Quaternion.Inverse(lookFrame) * transform.InverseTransformDirection(a) : transform.InverseTransformDirection(a);
                var leanTarget = new Vector2(Mathf.Clamp(la.z * leanPerAccel, -leanMaxPitch, leanMaxPitch),
                                             Mathf.Clamp(la.x * leanPerTurn, -leanMaxRoll, leanMaxRoll)) * (1f - SlideWeight);
                lean.x = Mathf.SmoothDamp(lean.x, leanTarget.x, ref leanVel.x, leanSettleTime, Mathf.Infinity, dt);
                lean.y = Mathf.SmoothDamp(lean.y, leanTarget.y, ref leanVel.y, leanSettleTime, Mathf.Infinity, dt);
            }
            else { lean = leanVel = Vector2.zero; lastVelocity = PresentedVelocity; }

            // MOVE-V1 crouch weight from the actual capsule (never from keys), clamped (spec Rev 1 correction 2).
            float crouch = source != null && standHeight - crouchHeight > 1e-3f
                ? Mathf.Clamp01((standHeight - source.height) / (standHeight - crouchHeight)) : 0f;
            CrouchWeight = crouch;

            float heightScale = HeightScale;
            float clipSpeed = SteppingInPlace ? WalkSpeed * 0.6f : speed / Mathf.Max(0.01f, heightScale);
            float rate = clipSpeed > SprintSpeed ? Mathf.Min(maxPlaybackRate, clipSpeed / SprintSpeed) : 1f;
            float speedParam = clipSpeed;
            if (speedTierMapping == SpeedTierMapping.TierMapped && !SteppingInPlace) TierMap(clipSpeed, out speedParam, out rate);
            if (crouch > 0f)
            {
                // The crouch tree tops out at the slow crouch-walk clip: speed it up so the feet keep pace, blended by weight.
                float crouchRate = clipSpeed > CrouchWalkSpeed ? Mathf.Min(crouchMaxPlaybackRate, clipSpeed / CrouchWalkSpeed) : 1f;
                rate = Mathf.Lerp(rate, crouchRate, crouch);
            }

            if (hasCrouchParam) animator.SetFloat(CrouchId, crouch);
            if (hasSlidingParam) animator.SetBool(SlidingId, sliding);
            animator.SetFloat(SpeedId, speedParam);
            animator.SetFloat(PlayRateId, Reversed ? -rate : rate);
            animator.SetBool(GroundedId, VisualGrounded);
            animator.SetFloat(VerticalSpeedId, vy);
        }

        // After the Animator has posed the skeleton: twist the spine back toward the view direction (one frame behind a planted turn).
        void LateUpdate()
        {
            if (spine == null) return;
            ApplySlideContact(); // P07 R2: after the IK pass posed the slide body
            MeasureSlideTorso();
            int n = (spine ? 1 : 0) + (chest ? 1 : 0) + (upperChest ? 1 : 0);
            // MOVE-V1-P05: acceleration lean over the spine chain (zero unless V1 drives it; faded out by the slide weight).
            // P07 R2: the slide recline is now the IK body pose, so no extra spine back-lean here.
            float pitch = lean.x;
            float roll = lean.y;
            if (Mathf.Abs(pitch) > 0.01f || Mathf.Abs(roll) > 0.01f)
            {
                var frame = FaceMovementActive ? Quaternion.AngleAxis(LegYaw, Vector3.up) : Quaternion.identity;
                var fwd = frame * transform.forward; var right = frame * transform.right;
                var bend = Quaternion.AngleAxis(pitch / n, right) * Quaternion.AngleAxis(-roll / n, fwd);
                if (spine) spine.rotation = bend * spine.rotation;
                if (chest) chest.rotation = bend * chest.rotation;
                if (upperChest) upperChest.rotation = bend * upperChest.rotation;
            }

            if (FaceMovementActive) return; // third person: the whole body faces the travel direction, nothing to counter-twist
            float turned = (LegYaw + BodyYawOffset) * (1f - SlideWeight); // how far the hips face away from the view; none in the slide pose
            if (torsoCounterTwist <= 0f || Mathf.Abs(turned) < 0.01f) return;
            var up = transform.up;
            var step = Quaternion.AngleAxis(-turned * torsoCounterTwist / n, up);
            // Each rotation is around the world up axis and children inherit it, so the twist accumulates up the chain.
            if (spine) spine.rotation = step * spine.rotation;
            if (chest) chest.rotation = step * chest.rotation;
            if (upperChest) upperChest.rotation = step * upperChest.rotation;
        }
    }
}
