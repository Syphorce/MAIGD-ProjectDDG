using System;
using DeathDebt.Core.MinigameContracts;
using DeathDebt.Core.Movement;
using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// Collision-aware first-person movement (GDD v1.1 §4.1). The transform pivot is at the feet.
    /// Each frame: look first (yaw on this body, pitch on the camera), then move along the new yaw.
    /// Instant velocity, no acceleration smoothing, no head motion.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public class FirstPersonPlayerMotor : MonoBehaviour
    {
        const float SkinWidth = 0.02f;
        const float GroundStickVelocity = -2f;
        const float SmoothingTime = 0.03f;
        const float WindowEpsilon = 1e-4f;

        public enum JumpKind { Grounded, Coyote, Buffered }

        public ExperimentTuning tuning;
        public InputRouter input;
        public ComfortSettingsService comfort;
        public CameraComfortController cameraRig;
        [Tooltip("Movement R&D: optional jump forgiveness. Empty = production jump rule.")]
        public MovementFeelProfile feel;

        [Tooltip("Movement multiplier for temporary upgrades (e.g. Fleet Feet).")]
        public float speedMultiplier = 1f;
        /// <summary>Permanent Movement Speed upgrade (Outer Game Loop Shop), set at Run Start; multiplies with the card multiplier.</summary>
        [NonSerialized] public float permanentSpeedMultiplier = 1f;

        /// <summary>
        /// Contract-owned stat slot (CC-04). Separate from <see cref="speedMultiplier"/> (cards) and
        /// <see cref="permanentSpeedMultiplier"/>: it holds only its own factors and is composed on read, so cards/upgrades
        /// can change at any time and nothing is cached or restored over them. Deactivate to remove.
        /// </summary>
        public readonly ContractStatModifier contractModifier = new ContractStatModifier();

        /// <summary>Current horizontal move speed, m/s.</summary>
        public float EffectiveMoveSpeed => contractModifier.ComposeMoveSpeed(BaseMoveSpeed, speedMultiplier, permanentSpeedMultiplier);

        bool OverridesMovement => feel != null && feel.overrideMovement;
        float BaseMoveSpeed => OverridesMovement ? feel.moveSpeed : tuning.moveSpeed;
        float Gravity => OverridesMovement ? feel.gravity : tuning.gravity;
        /// <summary>Launch speed for the active jump height and gravity (production: from ExperimentTuning).</summary>
        float JumpVelocity => contractModifier.ComposeJumpVelocity(OverridesMovement ? Mathf.Sqrt(2f * Mathf.Abs(feel.gravity) * feel.jumpHeight) : tuning.JumpVelocity);
        /// <summary>Jump apex height (m) at the current launch speed and gravity, including a Contract's reduction.</summary>
        public float EffectiveJumpHeight { get { float v = JumpVelocity; return v * v / (2f * Mathf.Abs(Gravity)); } }

        CharacterController controller;
        float verticalVelocity;
        Vector2 smoothedLook;
        float airborneTime;
        float jumpPressAge = float.PositiveInfinity;
        bool coyoteAvailable;

        public float Yaw { get; private set; }
        public bool IsGrounded => controller.isGrounded;
        public bool InputEnabled { get; set; } = true;

        /// <summary>
        /// TNC-NPC-001 (opt-in seam): when set, the motor reads movement intent from this source instead of <see cref="input"/>
        /// (no device, camera or comfort setting is read; <see cref="cameraRig"/> may then be null). Null (default, every
        /// production scene) = the original device path, unchanged.
        /// </summary>
        public IMotorInputSource InputSource { get; set; }

        Vector2 ReadMoveIntent() => InputSource != null ? InputSource.Move : input.Move.ReadValue<Vector2>();
        bool JumpPressedNow() => InputSource != null ? InputSource.JumpPressed : input.Jump.WasPressedThisFrame();
        bool CrouchHeldNow() => InputSource != null ? InputSource.CrouchHeld : Held(input.Crouch);
        bool CrouchPressedNow() => InputSource != null ? InputSource.CrouchPressed : PressedNow(input.Crouch);
        bool SprintHeldNow() => InputSource != null ? InputSource.SprintHeld : Held(input.SprintHold);
        bool SprintTogglePressedNow() => InputSource != null ? InputSource.SprintTogglePressed : PressedNow(input.SprintToggle);

        /// <summary>Device look (production), or the input source's desired yaw (TNC-NPC-001; no pitch, no camera).</summary>
        void LookOrFace(float dt)
        {
            if (InputSource == null) { Look(dt); return; }
            if (!InputSource.TryGetDesiredYaw(out float yaw)) return;
            Yaw = Mathf.Repeat(yaw, 360f);
            transform.rotation = Quaternion.Euler(0f, Yaw, 0f);
        }

        /// <summary>Actual velocity of the last move (m/s), including knockback.</summary>
        public Vector3 Velocity => controller != null ? controller.velocity : Vector3.zero;

        // Knockback and knockdown (cannon impacts). The motor is the only writer of the player's position.
        Vector3 externalVelocity;
        float externalDamping;
        double knockdownUntil = double.NegativeInfinity, knockdownImmuneUntil = double.NegativeInfinity;
        public bool IsKnockedDown => Time.timeAsDouble < knockdownUntil;
        /// <summary>Raised once when a knockdown starts (seconds), and once when it ends.</summary>
        public event Action<float> KnockedDown;
        public event Action KnockdownEnded;
        bool knockdownReported;

        /// <summary>Raised on every takeoff, with what allowed it (Coyote/Buffered only with jump forgiveness on).</summary>
        public event Action<JumpKind> Jumped;

        void Awake()
        {
            controller = GetComponent<CharacterController>();
            ConfigureController(controller, tuning);
            baseSlopeLimit = controller.slopeLimit;
            Yaw = transform.eulerAngles.y;
        }

        /// <summary>Applies the GDD capsule; also used by the editor rig builder so the saved scene matches runtime.</summary>
        public static void ConfigureController(CharacterController controller, ExperimentTuning tuning)
        {
            controller.height = tuning.playerHeight;
            controller.radius = tuning.playerRadius;
            controller.skinWidth = SkinWidth;
            // Lift the capsule by the skin so the pivot (and eye offset) rests exactly on the floor.
            controller.center = new Vector3(0f, tuning.playerHeight * 0.5f + SkinWidth, 0f);
            controller.stepOffset = 0.3f;
            controller.slopeLimit = 45f;
            controller.minMoveDistance = 0f;
        }

        void Update()
        {
            // MOVE-V1: the lab's Movement_V1 profile runs the new locomotion; every other profile (and no profile) runs the
            // original code below, unchanged (golden traces Fixtures/golden_v1pre_*.csv, captured on 2763be5 before this edit).
            InputSource?.BeginMotorFrame(Time.deltaTime); // TNC-NPC-001: null in production (no-op)
            if (UsesLocomotionV1) { UpdateV1(); return; }
            if (v1Active) LeaveV1();

            float dt = Time.deltaTime;
            if (InputEnabled) LookOrFace(dt);
            if (knockdownReported && !IsKnockedDown) { knockdownReported = false; KnockdownEnded?.Invoke(); }
            bool steer = InputEnabled && !IsKnockedDown; // knockdown locks steering and jumping, never the look

            Vector2 move = steer ? Vector2.ClampMagnitude(ReadMoveIntent(), 1f) : Vector2.zero;
            Vector3 horizontal =(transform.right * move.x + transform.forward * move.y) * EffectiveMoveSpeed + externalVelocity;
            if (externalVelocity.sqrMagnitude > 0f)
            {
                externalVelocity *= Mathf.Exp(-externalDamping * dt);
                if (externalVelocity.sqrMagnitude < 0.0025f) externalVelocity = Vector3.zero;
            }

            if (controller.isGrounded && verticalVelocity < 0f) verticalVelocity = GroundStickVelocity;
            if (feel != null && feel.jumpForgiveness) ForgivingJump(dt);
            else if (steer && controller.isGrounded && JumpPressedNow())
            {
                verticalVelocity = JumpVelocity;
                Jumped?.Invoke(JumpKind.Grounded);
            }
            verticalVelocity += Gravity * dt;

            var flags = controller.Move((horizontal + Vector3.up * verticalVelocity) * dt);
            if ((flags & CollisionFlags.Above) != 0 && verticalVelocity > 0f) verticalVelocity = 0f;
        }

        /// <summary>
        /// Coyote time: a press up to <see cref="MovementFeelProfile.coyoteTime"/> after walking off a ledge still jumps
        /// (never after a jump). Buffer: a press up to <see cref="MovementFeelProfile.jumpBufferTime"/> before landing
        /// fires on landing. A press while grounded jumps on the same frame, exactly as in production.
        /// </summary>
        /// <param name="allowTakeoff">V1 only: false while the coordinator refuses a jump (no headroom). The press keeps
        /// aging in the buffer as usual. The production path always passes true.</param>
        /// <returns>True if a takeoff happened this frame.</returns>
        bool ForgivingJump(float dt, bool allowTakeoff = true)
        {
            if (IsKnockedDown) { jumpPressAge = float.PositiveInfinity; return false; }
            bool grounded = controller.isGrounded;
            if (grounded) { airborneTime = 0f; coyoteAvailable = true; }
            else airborneTime += dt;

            if (!InputEnabled) { jumpPressAge = float.PositiveInfinity; return false; }
            if (JumpPressedNow()) jumpPressAge = 0f;
            else jumpPressAge += dt;

            bool coyote = !grounded && coyoteAvailable && airborneTime <= feel.coyoteTime + WindowEpsilon;
            if (allowTakeoff && (grounded || coyote) && jumpPressAge <= feel.jumpBufferTime + WindowEpsilon)
            {
                var kind = coyote ? JumpKind.Coyote : jumpPressAge > 0f ? JumpKind.Buffered : JumpKind.Grounded;
                verticalVelocity = JumpVelocity;
                jumpPressAge = float.PositiveInfinity;
                coyoteAvailable = false;
                Jumped?.Invoke(kind);
                return true;
            }
            return false;
        }

        void Look(float dt)
        {
            // Mouse delta is already per-frame; stick is a rate.
            Vector2 look = input.LookMouse.ReadValue<Vector2>() * comfort.MouseSensitivity
                         + input.LookStick.ReadValue<Vector2>() * (comfort.StickSensitivity * dt);
            if (comfort.InvertY) look.y = -look.y;

            if (comfort.LookSmoothing)
            {
                smoothedLook = Vector2.Lerp(smoothedLook, look, 1f - Mathf.Exp(-dt / SmoothingTime));
                look = smoothedLook;
            }

            Yaw = Mathf.Repeat(Yaw + look.x, 360f);
            transform.rotation = Quaternion.Euler(0f, Yaw, 0f);
            cameraRig.AddPitch(look.y);
        }

        /// <summary>
        /// Launches the player: a decaying horizontal velocity plus a vertical velocity. It goes through
        /// CharacterController.Move with everything else, so walls and ceilings still stop it.
        /// </summary>
        public void AddImpulse(Vector3 horizontalVelocity, float upVelocity, float damping)
        {
            horizontalVelocity.y = 0f;
            externalVelocity = horizontalVelocity;
            externalDamping = Mathf.Max(0.1f, damping);
            if (upVelocity > 0f) verticalVelocity = Mathf.Max(verticalVelocity, upVelocity);
        }

        /// <summary>
        /// Moves the player by <paramref name="offset"/> now, through CharacterController.Move, so other geometry still
        /// blocks it. Used to separate the player from a body that moved into them (collision resolution, not damage).
        /// </summary>
        public void Depenetrate(Vector3 offset)
        {
            if (controller == null || !controller.enabled || offset.sqrMagnitude < 1e-10f) return;
            controller.Move(offset);
        }

        /// <summary>
        /// Starts a knockdown. Refused (false) while one is active (never restarted or extended) or inside the
        /// post-knockdown immunity, which is separate from the health invulnerability window.
        /// </summary>
        public bool RequestKnockdown(float seconds, float immunitySeconds)
        {
            double now = Time.timeAsDouble;
            if (seconds <= 0f || now < knockdownUntil || now < knockdownImmuneUntil) return false;
            knockdownUntil = now + seconds;
            knockdownImmuneUntil = knockdownUntil + immunitySeconds;
            knockdownReported = true;
            KnockedDown?.Invoke(seconds);
            return true;
        }

        /// <summary>Instantly places the player (restart/spawn). Clears vertical motion and pitch.</summary>
        public void Teleport(Vector3 position, float yawDegrees)
        {
            controller.enabled = false;
            Yaw = Mathf.Repeat(yawDegrees, 360f);
            transform.SetPositionAndRotation(position, Quaternion.Euler(0f, Yaw, 0f));
            controller.enabled = true;
            verticalVelocity = 0f;
            externalVelocity = Vector3.zero;
            knockdownUntil = knockdownImmuneUntil = double.NegativeInfinity;
            if (knockdownReported) { knockdownReported = false; KnockdownEnded?.Invoke(); }
            smoothedLook = Vector2.zero;
            airborneTime = 0f;
            jumpPressAge = float.PositiveInfinity;
            coyoteAvailable = false;
            if (cameraRig != null) cameraRig.ResetPitch(); // TNC-NPC-001: contestants have no camera
            if (v1Active) ResetV1State();
        }

        // =====================================================================================================
        // MOVE-V1 foundational locomotion (lab only; spec MOVE-V1-P03 Rev 1). Active only with feel.locomotionV1.
        // The motor stays the only writer of the player's position and capsule. The coordinator decides what is
        // legal; this code measures (headroom, ground) and moves.
        // =====================================================================================================

        const float PostureEpsilon = 1e-3f;
        readonly MovementStateCoordinator coordinator = new MovementStateCoordinator();
        readonly Collider[] overlapBuffer = new Collider[8];
        bool v1Active;
        MovementFeelProfile v1Profile;
        Vector3 planarVelocity;
        float takeoffPlanarSpeed, sinceTakeoff = float.PositiveInfinity, stanceEye, stancePivot;
        bool groundedLastFrame, hitWallLastFrame;
        float baseStepOffset = 0.3f;
        /// <summary>The controller's configured slope limit (45°), restored when V1 is left. TNC traversal A.</summary>
        float baseSlopeLimit = 45f;
        /// <summary>TEMP: CharacterController step offset while sliding (m). Below the 0.13 m slide-bar margin.</summary>
        const float SlideStepOffset = 0.05f;
        MotionDecision decision;
        /// <summary>V1 ground snaps performed since wake (diagnostics: P04 D3/D6 attribution).</summary>
        public int GroundSnapCount { get; private set; }

        // ---- P06 feedback: supported slide descent ----
        /// <summary>Seconds a slide counts as "on a descent" after the last frame it measurably went down (stair treads are flat between risers).</summary>
        const float SlideDescentGrace = 0.25f;
        /// <summary>Smallest single drop (m) on flat ground that counts as stepping down (a stair tread), not a surface lip.</summary>
        const float SlideMinStepDrop = 0.02f;
        /// <summary>Gravity energy (J/kg = m²/s²) from height actually descended while sliding and supported, not yet turned into speed.</summary>
        float slideEnergy;
        float slideDescentAge = float.PositiveInfinity;
        /// <summary>Height of the surface the active slide was last standing on (NaN when not sliding).</summary>
        float slideSupportY = float.NaN;
        /// <summary>Slide step-downs (contact corrections onto a lower tread) since wake, and their total downward distance (m).</summary>
        public int SlideStepDownCount { get; private set; }
        public float SlideStepDownDistance { get; private set; }
        /// <summary>Total planar speed (m/s) added by gravity on supported slide descents since wake (telemetry/QA).</summary>
        public float SlideGravitySpeedGain { get; private set; }

        /// <summary>Height of the walkable surface directly under the feet (short downward ray), or NaN if none within reach.</summary>
        float GroundHeight()
        {
            const float lift = 0.1f;
            var origin = transform.position + Vector3.up * (SkinWidth + lift);
            if (!Physics.Raycast(origin, Vector3.down, out var hit, lift + 0.35f, ~0, QueryTriggerInteraction.Ignore)) return float.NaN;
            if (hit.collider == controller || hit.collider.transform.IsChildOf(transform)) return float.NaN;
            return hit.point.y;
        }

        /// <summary>
        /// Slide-only step-down: when a slide leaves the ground over a drop no deeper than the controller's step height (the same
        /// height it may step UP when walking), settle onto the walkable surface below. Flat ground included (stair treads), which
        /// the general ground snap deliberately skips. A deeper drop is a real ledge: nothing happens and the slide goes airborne.
        /// This is a contact correction (a downward placement), counted in <see cref="SlideStepDownCount"/>/<see cref="SlideStepDownDistance"/>.
        /// </summary>
        /// <returns>The downward distance placed this call (m), 0 when no step-down happened (P07 R3 view smoothing reads it).</returns>
        float TrySlideStepDown()
        {
            float maxDrop = Mathf.Max(0f, baseStepOffset);
            const float lift = 0.05f;
            var origin = transform.position + Vector3.up * (SkinWidth + lift);
            if (!Physics.Raycast(origin, Vector3.down, out var hit, maxDrop + lift + SkinWidth, ~0, QueryTriggerInteraction.Ignore)) return 0f;
            if (hit.collider == controller || hit.collider.transform.IsChildOf(transform)) return 0f;
            if (Vector3.Angle(hit.normal, Vector3.up) > controller.slopeLimit) return 0f;
            // QA P06fb: measure the drop from the surface the slide was last supported on, not from the feet — riding down a
            // rounded edge must not turn a deeper ledge into a chain of small step-downs.
            float support = float.IsNaN(slideSupportY) ? transform.position.y : slideSupportY;
            if (support - hit.point.y > maxDrop + 0.005f) return 0f;
            float y0 = transform.position.y;
            controller.Move(Vector3.down * (hit.distance - lift + SkinWidth));
            if (!controller.isGrounded) return 0f;
            SlideStepDownCount++;
            float placed = y0 - transform.position.y;
            SlideStepDownDistance += placed;
            return Mathf.Max(0f, placed);
        }

        // ---- P07 R3 (HCD 2026-11-11): stair-step view smoothing + first-person camera clearance (presentation only) ----
        /// <summary>Seconds for a leftover view offset to release once the player is not supported (jump, fall): ~0.1 s to 95 %.</summary>
        const float StepViewAirReleaseTime = 0.03f;
        /// <summary>Radius of the overhead camera probe (m): larger than the near-clip quad's half-diagonal (≈0.07 m at 0.05 m, 70°).</summary>
        const float EyeProbeRadius = 0.1f;
        readonly RaycastHit[] eyeProbeHits = new RaycastHit[8];
        float stepViewOffset, displayEye, displayPivot;

        /// <summary>
        /// P07 R3: how far the presented view currently trails ABOVE the physical (capsule-driven) eye after supported slide
        /// step-downs (m, ≥ 0, before the clearance probe). 0 whenever V1 or the profile's smoothing is off. QA hook.
        /// </summary>
        public float StepDownViewOffset => v1Active ? stepViewOffset : 0f;
        /// <summary>P07 R3: the first-person eye height the capsule/posture alone gives (no smoothing, no probe). QA hook.</summary>
        public float PhysicalEyeHeight => v1Active ? stanceEye : tuning.eyeHeight;
        /// <summary>P07 R3: presented first-person eye minus <see cref="PhysicalEyeHeight"/> (smoothing lift, minus any overhead limit).</summary>
        public float EyeViewLift => v1Active ? displayEye - stanceEye : 0f;
        /// <summary>P07 R3: highest safe camera height above the feet found by the last overhead probe (m), or +∞ when it was not needed / clear.</summary>
        public float EyeOverheadLimit { get; private set; } = float.PositiveInfinity;

        /// <summary>
        /// P07 R3. Advances the step-down view offset by one frame (frame-rate independent first-order lag: offset × e^(−dt/τ)).
        /// A supported slide step-down adds its drop; τ is the profile's smooth time while grounded, and a short release while not
        /// supported, so a jump or a real ledge never looks supported. Bounded by the profile's max offset.
        /// </summary>
        void UpdateStepViewOffset(float stepDrop, float dt)
        {
            if (!feel.stepDownViewSmoothing || feel.stepDownViewSmoothTime <= 0f) { stepViewOffset = 0f; return; }
            float tau = controller.isGrounded ? feel.stepDownViewSmoothTime : Mathf.Min(feel.stepDownViewSmoothTime, StepViewAirReleaseTime);
            stepViewOffset = Mathf.Min(stepViewOffset + stepDrop, Mathf.Max(0f, feel.stepDownViewMaxOffset)) * Mathf.Exp(-dt / tau);
            if (stepViewOffset < 1e-4f) stepViewOffset = 0f;
        }

        /// <summary>
        /// P07 R3 camera clearance rule (adapts the P07 capsule cap; see the profile tooltips). The presented eye is the physical
        /// eye plus the step-down offset. Wherever the presented eye would be above the capsule-safe height (capsule top − top
        /// clearance), a sphere (<see cref="EyeProbeRadius"/>) is swept up from inside the capsule top and the eye is kept below
        /// what it hits. Cap ON: the physical eye is already inside the capsule (P07 rule unchanged); only the smoothing lift is
        /// limited. Cap OFF (HCD eye-height experiments): the eye itself is also limited, so a raised camera no longer enters a
        /// ceiling the capsule passes under. The third-person pivot gets the same lift, limited the same way.
        /// </summary>
        void UpdatePresentedEye()
        {
            float want = stanceEye + stepViewOffset;
            float capsuleSafe = controller.height + SkinWidth - feel.firstPersonEyeTopClearance;
            EyeOverheadLimit = float.PositiveInfinity;
            if (want > capsuleSafe)
            {
                float originH = Mathf.Max(EyeProbeRadius, controller.height + SkinWidth - controller.radius);
                var origin = transform.position + Vector3.up * originH;
                float reach = want - originH + feel.firstPersonEyeTopClearance;
                if (reach > 0f)
                {
                    float free = reach;
                    int n = Physics.SphereCastNonAlloc(origin, EyeProbeRadius, Vector3.up, eyeProbeHits, reach, ~0, QueryTriggerInteraction.Ignore);
                    for (int i = 0; i < n; i++)
                    {
                        var hit = eyeProbeHits[i];
                        if (hit.collider == controller || hit.collider.transform.IsChildOf(transform)) continue;
                        free = hit.distance <= 0f && hit.point == Vector3.zero ? 0f : Mathf.Min(free, hit.distance);
                    }
                    // The sphere centre stops EyeProbeRadius from the surface; keep the camera the top clearance below that point too.
                    if (free < reach) EyeOverheadLimit = originH + Mathf.Max(0f, free - feel.firstPersonEyeTopClearance);
                }
            }
            float floorEye = feel.capFirstPersonEyeInCapsule ? stanceEye : Mathf.Min(stanceEye, capsuleSafe);
            displayEye = Mathf.Max(Mathf.Min(want, EyeOverheadLimit), floorEye);
            float lift = Mathf.Max(0f, displayEye - stanceEye);
            displayPivot = stancePivot + Mathf.Min(lift, Mathf.Max(0f, EyeOverheadLimit - stancePivot));
        }

        /// <summary>
        /// Gravity on a supported slide descent, counted once. While grounded the motor does not integrate vertical speed (it is
        /// reset to a small ground-stick value every frame), so gravity is applied here instead, from the height the slide really
        /// lost this frame (ramp, snap or step-down): ½v² grows by |g|·drop (energy). The increase is released at most |g|·dt per
        /// frame, so the acceleration never exceeds the project's gravity; the slide's own friction still acts on top.
        /// Flat ground (no drop) and climbing get nothing. While descending recently, the flat duration limit is paused.
        /// </summary>
        void UpdateSlideDescent(float yAtStart, bool groundedAtStart, bool jumped, float dt)
        {
            if (!decision.sliding || jumped || !controller.isGrounded)
            {
                slideEnergy = 0f;
                slideDescentAge = float.PositiveInfinity;
                if (!decision.sliding || jumped) slideSupportY = float.NaN;
                return;
            }
            float yNow = GroundHeight();
            // The surface actually under the feet (not a lower floor seen past an edge while riding its corner).
            if (!float.IsNaN(yNow) && Mathf.Abs(transform.position.y - yNow) < 0.06f) slideSupportY = yNow;
            float drop = float.IsNaN(yAtStart) || float.IsNaN(yNow) ? 0f : yAtStart - yNow;
            // A descent is a downward slope (≥ the snap threshold, 2°) or a real step down (≥ 2 cm). Millimetre lips on flat
            // ground (e.g. the 1 cm lane markings) are not descents, so flat slides keep their limit.
            bool descending = drop > 0.001f && (drop >= SlideMinStepDrop || GroundSlope() >= feel.snapMinSlope);
            if (groundedAtStart && descending)
            {
                slideDescentAge = 0f;
                slideEnergy += Mathf.Abs(Gravity) * drop;
            }
            else slideDescentAge += dt;
            float v = planarVelocity.magnitude;
            if (slideEnergy <= 0f || v < 0.1f) return;
            float vNew = Mathf.Min(Mathf.Sqrt(v * v + 2f * slideEnergy), v + Mathf.Abs(Gravity) * dt);
            slideEnergy = Mathf.Max(0f, slideEnergy - 0.5f * (vNew * vNew - v * v));
            planarVelocity *= vNew / v;
            SlideGravitySpeedGain += vNew - v;
        }

        /// <summary>Slope (degrees) of the ground under the feet, from a short downward ray; 0 if nothing is hit.</summary>
        float GroundSlope()
        {
            const float lift = 0.1f;
            var origin = transform.position + Vector3.up * (SkinWidth + lift);
            if (!Physics.Raycast(origin, Vector3.down, out var hit, lift + 0.3f, ~0, QueryTriggerInteraction.Ignore)) return 0f;
            if (hit.collider == controller || hit.collider.transform.IsChildOf(transform)) return 0f;
            return Vector3.Angle(hit.normal, Vector3.up);
        }

        /// <summary>True while the assigned profile turns on MOVE-V1 locomotion (only Movement_V1 does).</summary>
        public bool UsesLocomotionV1 => feel != null && feel.locomotionV1;
        /// <summary>The state decisions of the last V1 frame (default when V1 is off). Read-only for animation, camera and QA.</summary>
        public MotionState Motion { get; private set; }
        /// <summary>P07R2: the coordinator refused a higher posture this frame for lack of headroom (presentation reads this).</summary>
        public bool HeadroomBlocked => Motion.blocked == BlockReason.NoHeadroom;
        /// <summary>
        /// First-person eye (camera) height for the current posture (equals the tuning eye height whenever V1 is off). P07: with V1
        /// it uses the profile's first-person eye heights (the visible body's eye line), eased with the capsule like before.
        /// P07 R3: the PRESENTED eye (the camera point): physical eye + stair step-down smoothing, kept clear of geometry overhead.
        /// </summary>
        public float StanceEyeHeight => v1Active ? displayEye : tuning.eyeHeight;
        /// <summary>
        /// Third-person camera pivot height for the current posture: the P04–P06 posture reference heights (tuning eye height, crouch
        /// and slide eye heights), eased with the capsule. Unchanged by the P07 first-person eye fields, so third-person framing is kept.
        /// Equals the tuning eye height whenever V1 is off. P07 R3: includes the same stair step-down smoothing lift as the eye.
        /// </summary>
        public float ThirdPersonPivotHeight => v1Active ? displayPivot : tuning.eyeHeight;

        /// <summary>First-person standing eye for the current profile (P07 field, or the tuning eye height when it is 0), capped in the capsule.</summary>
        float FirstPersonStandEye => UsesLocomotionV1 ? FirstPersonEye(feel.firstPersonStandEye, tuning.eyeHeight, StandHeight) : tuning.eyeHeight;

        /// <summary>
        /// A profile first-person eye height, or <paramref name="fallback"/> when it is 0. While the profile's
        /// <c>capFirstPersonEyeInCapsule</c> is on it is held under that posture's capsule top − <c>firstPersonEyeTopClearance</c>;
        /// off, the typed value is used as is (HCD camera-height experiments). Read every frame, so Inspector edits apply live.
        /// </summary>
        float FirstPersonEye(float value, float fallback, float capsuleHeight)
        {
            if (value <= 0f) return fallback;
            return feel.capFirstPersonEyeInCapsule ? Mathf.Min(value, capsuleHeight + SkinWidth - feel.firstPersonEyeTopClearance) : value;
        }
        public MovementStateCoordinator Coordinator => coordinator;

        float StandHeight => tuning.playerHeight;

        void EnterV1()
        {
            v1Active = true;
            v1Profile = feel;
            coordinator.Reset();
            var v = controller.velocity;
            planarVelocity = new Vector3(v.x, 0f, v.z) - new Vector3(externalVelocity.x, 0f, externalVelocity.z);
            takeoffPlanarSpeed = planarVelocity.magnitude;
            sinceTakeoff = float.PositiveInfinity;
            stanceEye = displayEye = FirstPersonStandEye;
            stancePivot = displayPivot = tuning.eyeHeight;
            stepViewOffset = 0f; // P07 R3: profile change / restart / teleport never carries a view offset
            if (cameraRig != null) cameraRig.EyeHeightOffset = stanceEye - tuning.eyeHeight;
            groundedLastFrame = controller.isGrounded;
            hitWallLastFrame = false;
            baseStepOffset = controller.stepOffset;
        }

        /// <summary>The profile changed away from V1: stand up, restore the production eye height, forget V1 state.</summary>
        void LeaveV1()
        {
            SetCapsuleHeight(StandHeight);
            controller.stepOffset = baseStepOffset;
            controller.slopeLimit = baseSlopeLimit;
            if (cameraRig != null) cameraRig.EyeHeightOffset = 0f;
            stepViewOffset = 0f;
            coordinator.Reset();
            v1Active = false;
            v1Profile = null;
            Motion = default;
        }

        void ResetV1State()
        {
            SetCapsuleHeight(StandHeight);
            controller.stepOffset = baseStepOffset;
            planarVelocity = Vector3.zero;
            takeoffPlanarSpeed = 0f;
            sinceTakeoff = float.PositiveInfinity;
            coordinator.Reset();
            stanceEye = displayEye = FirstPersonStandEye;
            stancePivot = displayPivot = tuning.eyeHeight;
            stepViewOffset = 0f; // P07 R3: profile change / restart / teleport never carries a view offset
            if (cameraRig != null) cameraRig.EyeHeightOffset = stanceEye - tuning.eyeHeight;
            slideEnergy = 0f;
            slideDescentAge = float.PositiveInfinity;
            slideSupportY = float.NaN;
        }

        static bool Held(UnityEngine.InputSystem.InputAction a) => a != null && a.IsPressed();
        static bool PressedNow(UnityEngine.InputSystem.InputAction a) => a != null && a.WasPressedThisFrame();

        static MovementRules RulesOf(MovementFeelProfile f) => new MovementRules
        {
            sprintEnabled = f.sprintEnabled, crouchEnabled = f.crouchEnabled, crouchToggleMode = f.crouchToggleMode,
            sprintMaxAngle = f.sprintMaxAngle, sprintAngleHysteresis = f.sprintAngleHysteresis,
            sprintStartMagnitude = f.sprintStartMagnitude, sprintStopMagnitude = f.sprintStopMagnitude, sprintCancelDelay = f.sprintCancelDelay,
            slideEnabled = f.slideEnabled, slideEntryMinSpeed = f.slideEntryMinSpeed, slideMaxEntryAngle = f.slideMaxEntryAngle,
            slideExitSpeed = f.slideExitSpeed, slideMinDuration = f.slideMinDuration, slideMaxDuration = f.slideMaxDuration,
            slideCooldown = f.slideCooldown, slideMaxSlope = 45f, slideJumpAllowed = f.slideJumpAllowed,
        };

        void UpdateV1()
        {
            float dt = Time.deltaTime;
            if (!v1Active || v1Profile != feel) { if (v1Active) coordinator.Reset(); EnterV1(); }
            // TNC traversal A: the profile's walkable slope (45 = original). Read every frame so Inspector edits apply live.
            controller.slopeLimit = Mathf.Clamp(feel.walkableSlopeLimit, 0f, 89f);
            if (InputEnabled) LookOrFace(dt);
            if (knockdownReported && !IsKnockedDown) { knockdownReported = false; KnockdownEnded?.Invoke(); }
            bool steer = InputEnabled && !IsKnockedDown;
            bool groundedAtStart = controller.isGrounded;
            // Ground surface height under the feet (not the capsule's own position, which jitters by a few mm on flat ground).
            float yAtStart = coordinator.IsSliding && groundedAtStart ? GroundHeight() : float.NaN;
            // P06 (Q-LAND-SLIDE-01): compare start-of-frame reads. The previous frame's END state equals this frame's start
            // (nothing moves the controller in between), so comparing against it never reported a landing and the spec §3.3
            // "crouch held on landing may start a slide" rule could not fire.
            bool landed = groundedAtStart && !groundedLastFrame;
            groundedLastFrame = groundedAtStart;
            bool wasSliding = coordinator.IsSliding;

            Vector2 move = steer ? Vector2.ClampMagnitude(ReadMoveIntent(), 1f) : Vector2.zero;
            float moveMag = move.magnitude;
            float planarSpeedNow = planarVelocity.magnitude;
            var snap = new MotionSnapshot
            {
                jumpPressed = steer && JumpPressedNow(),
                landedThisFrame = landed,
                planarSpeed = planarSpeedNow,
                velocityAngle = planarSpeedNow > 1e-3f ? Vector3.Angle(planarVelocity, transform.forward) : 0f,
                groundSlope = groundedAtStart ? GroundSlope() : 0f,
                hitWall = hitWallLastFrame,
                grounded = groundedAtStart,
                inputEnabled = InputEnabled,
                knockedDown = IsKnockedDown,
                moveMagnitude = moveMag,
                moveAngle = moveMag > 1e-4f ? Mathf.Abs(Mathf.Atan2(move.x, move.y) * Mathf.Rad2Deg) : 0f,
                crouchHeld = CrouchHeldNow(),
                crouchPressed = CrouchPressedNow(),
                sprintHeld = SprintHeldNow(),
                sprintTogglePressed = SprintTogglePressedNow(),
                sprintDeviceLost = InputSource == null && coordinator.SprintLatched && UnityEngine.InputSystem.Gamepad.current == null,
                currentPosture = controller.height >= StandHeight - PostureEpsilon ? Posture.Stand : Posture.Crouch,
                standClearance = HasClearance(StandHeight),
                slideOnDescent = coordinator.IsSliding && slideDescentAge <= SlideDescentGrace,
            };
            decision = coordinator.Decide(snap, RulesOf(feel), dt);

            // Vertical first: the production jump and gravity rules, gated by the coordinator's headroom/lock decision.
            // The takeoff is decided BEFORE posture (P04 D1): on a takeoff frame the capsule may only rise, so a same-frame
            // Jump + Crouch never lowers the collider before leaving the ground. Deciding it before the planar step also means
            // a takeoff frame already uses the air rules, so a sprint or slide jump keeps its speed (correction 1).
            if (groundedAtStart && verticalVelocity < 0f) verticalVelocity = GroundStickVelocity;
            bool jumped;
            if (feel.jumpForgiveness) jumped = ForgivingJump(dt, decision.jumpAllowed);
            else
            {
                jumped = steer && decision.jumpAllowed && groundedAtStart && JumpPressedNow();
                if (jumped) { verticalVelocity = JumpVelocity; Jumped?.Invoke(JumpKind.Grounded); }
            }
            if (jumped)
            {
                coordinator.NotifyJump(); // ends an active slide (reason Jump) or withdraws one that started this frame
                sinceTakeoff = 0f;
                if (decision.sliding && !coordinator.IsSliding)
                {
                    if (!decision.slideStarted) decision.slideEnded = SlideEndReason.Jump;
                    decision.sliding = decision.slideStarted = false;
                }
            }
            else sinceTakeoff += dt;
            verticalVelocity += Gravity * dt;

            // Posture: the capsule eases toward the decided height; rising needs headroom every step. Takeoff frame: rise only.
            float crouchH = Mathf.Min(feel.crouchHeight, StandHeight);
            float slideH = Mathf.Min(feel.slideHeight, crouchH);
            float targetH = decision.targetPosture == Posture.Stand ? StandHeight
                          : decision.targetPosture == Posture.Slide ? slideH : crouchH;
            if (jumped) targetH = Mathf.Max(targetH, controller.height);
            UpdatePosture(targetH, dt);
            bool low = controller.height < StandHeight - PostureEpsilon;
            // The CharacterController's auto-step raises the capsule by stepOffset during its sideways sweep, so a 0.9 m
            // slide capsule (top 0.92 m) met a 1.05 m bar as if it were 1.22 m tall (measured, P05 r5). While sliding the
            // step is reduced (TEMP); every other posture keeps the configured value.
            bool slideLow = decision.sliding || controller.height < crouchH - PostureEpsilon;
            controller.stepOffset = slideLow ? Mathf.Min(baseStepOffset, SlideStepOffset) : baseStepOffset;

            // Slide entry (spec §3.5): the brief acceleration, along the current travel direction.
            float speedScale = BaseMoveSpeed > 1e-4f ? EffectiveMoveSpeed / BaseMoveSpeed : 1f;
            if (decision.slideStarted)
            {
                Vector3 dir = planarVelocity.sqrMagnitude > 1e-6f ? planarVelocity.normalized : transform.forward;
                float entry = Mathf.Min(Mathf.Max(planarVelocity.magnitude, EffectiveMoveSpeed) * feel.slideBoost, feel.slideMaxSpeed * speedScale);
                planarVelocity = dir * entry;
            }

            // Planar velocity (spec §4.2 Rev 1; the slide replaces the ground solver while active, §3.5).
            float gaitBase = decision.sprinting ? feel.sprintSpeed : low ? feel.crouchSpeed : BaseMoveSpeed;
            float targetSpeed = contractModifier.ComposeMoveSpeed(gaitBase, speedMultiplier, permanentSpeedMultiplier);
            Vector3 wish = transform.right * move.x + transform.forward * move.y;
            Vector3 planarBefore = planarVelocity;
            if (decision.sliding && groundedAtStart && !jumped)
            {
                float speed = planarVelocity.magnitude * Mathf.Exp(-feel.slideFriction * dt);
                Vector3 dir = planarVelocity.sqrMagnitude > 1e-6f ? planarVelocity.normalized : transform.forward;
                if (wish.sqrMagnitude > 1e-6f)
                    dir = Vector3.RotateTowards(dir, wish.normalized, feel.slideSteerRate * Mathf.Deg2Rad * dt, 0f);
                planarVelocity = dir * speed;
            }
            else if (groundedAtStart && !jumped)
            {
                Vector3 target = wish * targetSpeed;
                float rate;
                if (wish.sqrMagnitude < 1e-8f) rate = feel.groundBrake;
                else if (Vector3.Dot(planarVelocity, target) < 0f) rate = feel.reverseBrake;
                else rate = target.sqrMagnitude >= planarVelocity.sqrMagnitude ? feel.groundAccel : feel.groundBrake;
                planarVelocity = Vector3.MoveTowards(planarVelocity, target, rate * dt);
            }
            else AirSteer(wish, EffectiveMoveSpeed, dt);

            Vector3 external = externalVelocity;
            if (externalVelocity.sqrMagnitude > 0f)
            {
                externalVelocity *= Mathf.Exp(-externalDamping * dt);
                if (externalVelocity.sqrMagnitude < 0.0025f) externalVelocity = Vector3.zero;
            }

            // Average of this step's start and end velocity: distances match v²/2a at any frame rate (time-normalised).
            Vector3 planarStep = (planarBefore + planarVelocity) * 0.5f;
            float yBeforeMove = transform.position.y; // P07 R3 (presentation only)
            var flags = controller.Move((planarStep + external + Vector3.up * verticalVelocity) * dt);
            if ((flags & CollisionFlags.Above) != 0 && verticalVelocity > 0f) verticalVelocity = 0f;
            hitWallLastFrame = (flags & CollisionFlags.Sides) != 0;
            if (hitWallLastFrame)
            {
                // A wall took part of the move: keep only what really happened, so speed is not stored up against walls.
                // A slide into a wall therefore drops below its exit speed and ends naturally (spec §3.5, no special case).
                var actual = controller.velocity - external;
                actual.y = 0f;
                planarVelocity = Vector3.ClampMagnitude(actual, planarVelocity.magnitude);
            }
            TryGroundSnap(groundedAtStart, jumped);
            // P06 feedback (supported slide descent). A slide that runs off a small drop (a stair riser, ≤ the 0.3 m step
            // height) settles onto the walkable ground below instead of going airborne; deeper drops stay real ledges.
            float stepDrop = 0f;
            if (decision.sliding && groundedAtStart && !jumped && !controller.isGrounded && verticalVelocity <= 0f) stepDrop = TrySlideStepDown();
            // P07 R3: on flat (stair-tread) support the whole supported descent of this frame counts, i.e. the capsule rounding
            // over the tread edge as well as the step-down placement. Ramps (slope ≥ the snap slope) are excluded so the view
            // never trails the body on a ramp. Read only by the view smoothing; the motor's movement is already final.
            if (decision.sliding && groundedAtStart && !jumped && controller.isGrounded && GroundSlope() < feel.snapMinSlope)
                stepDrop = Mathf.Max(stepDrop, yBeforeMove - transform.position.y);
            UpdateSlideDescent(yAtStart, groundedAtStart, jumped, dt);
            if (controller.isGrounded) takeoffPlanarSpeed = planarVelocity.magnitude;

            // Eye height follows the actual capsule height (one source of truth for camera and body posture):
            // stand → crouch → slide, piecewise linear in the capsule height.
            float crouchEye = Mathf.Min(feel.crouchEyeHeight, crouchH - 0.05f);
            float slideEye = Mathf.Min(feel.slideEyeHeight, slideH - 0.05f, crouchEye);
            float h = controller.height;
            float t = StandHeight - crouchH > 1e-4f ? Mathf.InverseLerp(crouchH, StandHeight, h) : 1f;
            float ts = crouchH - slideH > 1e-4f ? Mathf.InverseLerp(slideH, crouchH, h) : 1f;
            // Third-person pivot: the P04–P06 posture reference heights, unchanged (third-person framing is kept).
            stancePivot = h >= crouchH ? Mathf.Lerp(crouchEye, tuning.eyeHeight, t) : Mathf.Lerp(slideEye, crouchEye, ts);
            // P07 (HCD 2026-11-11): the first-person camera sits at the visible body's eyes for each posture, same easing. Each
            // value is capped under its capsule top, and the blend between two postures stays under the easing capsule's top too.
            float fpStand = FirstPersonStandEye;
            float fpCrouch = Mathf.Min(FirstPersonEye(feel.firstPersonCrouchEye, crouchEye, crouchH), fpStand);
            float fpSlide = Mathf.Min(FirstPersonEye(feel.firstPersonSlideEye, slideEye, slideH), fpCrouch);
            stanceEye = h >= crouchH ? Mathf.Lerp(fpCrouch, fpStand, t) : Mathf.Lerp(fpSlide, fpCrouch, ts);
            // P07 R3: presentation only. The capsule has already moved; the view follows a supported step-down over a short time.
            UpdateStepViewOffset(stepDrop, dt);
            UpdatePresentedEye();
            if (cameraRig != null) cameraRig.EyeHeightOffset = displayEye - tuning.eyeHeight;

            Motion = new MotionState
            {
                grounded = controller.isGrounded,
                posture = decision.sliding ? Posture.Slide : h >= StandHeight - PostureEpsilon ? Posture.Stand : Posture.Crouch,
                sliding = decision.sliding,
                slideElapsed = decision.sliding ? decision.slideElapsed : 0f,
                lastSlideEnd = coordinator.LastSlideEnd,
                slideCount = coordinator.SlideCount,
                slideDepth = h < crouchH ? Mathf.Clamp01(1f - ts) : 0f,
                slideOnDescent = decision.sliding && slideDescentAge <= SlideDescentGrace,
                targetPosture = decision.targetPosture,
                height = controller.height,
                crouchWeight = Mathf.Clamp01(1f - t),
                sprinting = decision.sprinting,
                sprintLatched = decision.sprintLatched,
                motionLock = decision.motionLock,
                blocked = decision.blocked,
                planarVelocity = planarVelocity,
                planarSpeed = planarVelocity.magnitude,
                stanceEyeHeight = stanceEye,
            };
        }

        /// <summary>
        /// Air steering (spec §4.2 Rev 1, correction 1): only adds speed toward the input, up to the larger of the takeoff
        /// speed and the run speed, and redirects without gaining or losing speed. No input = momentum unchanged.
        /// </summary>
        void AirSteer(Vector3 wish, float runSpeed, float dt)
        {
            float mag = wish.magnitude;
            if (mag < 1e-4f) return;
            Vector3 dir = wish / mag;
            float before = planarVelocity.magnitude;
            float cap = Mathf.Max(takeoffPlanarSpeed, runSpeed);
            float along = Vector3.Dot(planarVelocity, dir);
            float add = Mathf.Clamp(cap * mag - along, 0f, feel.airAccel * dt);
            planarVelocity += dir * add;
            float limit = Mathf.Max(cap, before);
            if (planarVelocity.sqrMagnitude > limit * limit) planarVelocity = planarVelocity.normalized * limit;
        }

        void UpdatePosture(float targetHeight, float dt)
        {
            float h = controller.height;
            if (Mathf.Abs(h - targetHeight) < 1e-5f) return;
            float range = Mathf.Max(0.05f, StandHeight - Mathf.Min(feel.crouchHeight, StandHeight));
            float next = Mathf.MoveTowards(h, targetHeight, range / Mathf.Max(0.01f, feel.postureEaseTime) * dt);
            if (next > h)
            {
                // P07R2 (low-ceiling trap): rise only into measured headroom, so the capsule settles a skin below an overhead
                // obstacle at any frame rate. Before, small high-frame-rate steps let the top creep ~1 cm INTO the ceiling (the
                // check stopped 1 cm short of the new top) and the overlapping controller could no longer move.
                next = Mathf.Min(next, HeadroomLimit(h));
                if (next <= h + 1e-5f || !HasClearance(next)) return; // blocked: hold the current height
            }
            SetCapsuleHeight(next);
        }

        readonly RaycastHit[] headroomHits = new RaycastHit[8];

        /// <summary>
        /// Tallest capsule height reachable from <paramref name="current"/> whose top stays one skin width below anything overhead
        /// (a narrowed sphere swept up from inside the capsule top). +∞ when nothing is overhead within the standing height.
        /// </summary>
        float HeadroomLimit(float current)
        {
            float r = controller.radius - 0.01f;
            Vector3 origin = transform.position + Vector3.up * (SkinWidth + current - controller.radius);
            float reach = StandHeight - current + 2f * SkinWidth + 0.05f;
            int n = Physics.SphereCastNonAlloc(origin, r, Vector3.up, headroomHits, reach, ~0, QueryTriggerInteraction.Ignore);
            float free = float.PositiveInfinity;
            for (int i = 0; i < n; i++)
            {
                var c = headroomHits[i].collider;
                if (c == controller || c.transform.IsChildOf(transform)) continue;
                free = Mathf.Min(free, headroomHits[i].distance); // 0 = already touching at the start
            }
            // The sphere's top starts 0.01 below the capsule top; keep the grown top one skin width under the hit.
            return float.IsPositiveInfinity(free) ? float.PositiveInfinity : current + free - 0.01f - SkinWidth;
        }

        void SetCapsuleHeight(float h)
        {
            if (Mathf.Abs(controller.height - h) < 1e-6f) return;
            controller.height = h;
            controller.center = new Vector3(0f, h * 0.5f + SkinWidth, 0f); // feet stay planted
        }

        /// <summary>
        /// True if the capsule can grow to <paramref name="height"/>: the added volume above the head is free, up to the new
        /// top plus half a skin width (spec §4.3: clearance "from the feet to the new top"). The radius is narrowed by 1 cm so a
        /// wall touching the sides never blocks a rise. P07R2: the test top used to sit 1 cm BELOW the new top (it narrowed the
        /// radius without moving the end sphere up), which let a rise end inside a ceiling.
        /// </summary>
        bool HasClearance(float height)
        {
            float current = controller.height;
            if (height <= current + 1e-4f) return true;
            float r = controller.radius - 0.01f;
            Vector3 feet = transform.position + Vector3.up * SkinWidth;
            Vector3 from = feet + Vector3.up * (current - controller.radius);
            Vector3 to = feet + Vector3.up * (height + 0.5f * SkinWidth - r);
            int n = Physics.OverlapCapsuleNonAlloc(from, to, r, overlapBuffer, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var c = overlapBuffer[i];
                if (c != controller && !c.transform.IsChildOf(transform)) return false;
            }
            return true;
        }

        /// <summary>
        /// Ground snap (spec §4.4 Rev 1, correction 3): after a move that left the ground while descending, pull the player
        /// back onto a walkable ramp. Never for flat surfaces (step-offs, stairs, ledges), never while rising or just after a
        /// takeoff, so coyote time, the jump buffer and normal falls behave exactly as without it.
        /// </summary>
        void TryGroundSnap(bool groundedAtStart, bool jumped)
        {
            if (feel.groundSnapDistance <= 0f || !groundedAtStart || controller.isGrounded || jumped || verticalVelocity > 0f
                || sinceTakeoff < feel.snapJumpGrace) return;
            const float lift = 0.05f;
            var origin = transform.position + Vector3.up * (SkinWidth + lift);
            if (!Physics.Raycast(origin, Vector3.down, out var hit, feel.groundSnapDistance + lift, ~0, QueryTriggerInteraction.Ignore)) return;
            if (hit.collider == controller || hit.collider.transform.IsChildOf(transform)) return;
            float slope = Vector3.Angle(hit.normal, Vector3.up);
            if (slope < feel.snapMinSlope || slope > controller.slopeLimit) return;
            controller.Move(Vector3.down * (hit.distance - lift + SkinWidth));
            GroundSnapCount++;
        }
    }
}
