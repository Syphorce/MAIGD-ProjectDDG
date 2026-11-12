namespace DeathDebt.Core.Movement
{
    /// <summary>Body posture. Slide is produced only by the P05 slide rules (spec §3.5).</summary>
    public enum Posture { Stand, Crouch, Slide }

    /// <summary>Why the last slide ended (spec §3.5 exit list; telemetry and tests).</summary>
    public enum SlideEndReason { None, Released, SpeedLow, Wall, Timeout, Jump, LeftGround, Locked, Reset, Disabled, Slope }

    /// <summary>What currently prevents traversal actions (MOVE-V1 spec §3.3 "Lock" axis).</summary>
    public enum MotionLock { None, InputDisabled, KnockedDown }

    /// <summary>Why the last requested posture or action was refused (telemetry only).</summary>
    public enum BlockReason { None, NoHeadroom, Airborne, Locked }

    /// <summary>Tuning the coordinator needs (copied from the movement profile each frame; all TEMP).</summary>
    public struct MovementRules
    {
        public bool sprintEnabled, crouchEnabled, crouchToggleMode;
        /// <summary>Largest angle (degrees) between the move input and facing that may start a sprint.</summary>
        public float sprintMaxAngle;
        /// <summary>Extra angle allowed once sprinting, so the gait does not flicker at the limit.</summary>
        public float sprintAngleHysteresis;
        /// <summary>Stick magnitude needed to start a sprint, and below which a sprint (or latch) stops.</summary>
        public float sprintStartMagnitude, sprintStopMagnitude;
        /// <summary>Seconds the stick must stay idle/off-angle on the ground before the gamepad latch is cleared.</summary>
        public float sprintCancelDelay;

        // ---- Slide (P05, spec §3.5 / §5; all TEMP) ----
        public bool slideEnabled;
        /// <summary>Minimum planar speed (m/s) and largest velocity angle from facing (degrees) that may start a slide.</summary>
        public float slideEntryMinSpeed, slideMaxEntryAngle;
        /// <summary>Slide ends below this planar speed (m/s).</summary>
        public float slideExitSpeed;
        /// <summary>Release is honoured only after the min duration; the slide always ends at the max duration (s).</summary>
        public float slideMinDuration, slideMaxDuration;
        /// <summary>Seconds after a slide ends before another may start.</summary>
        public float slideCooldown;
        /// <summary>Steepest ground (degrees) a slide may start on or continue over (the CC slope limit).</summary>
        public float slideMaxSlope;
        /// <summary>D6: a slide may end in a jump (momentum kept, no extra boost).</summary>
        public bool slideJumpAllowed;

        public static MovementRules Defaults => new MovementRules
        {
            sprintEnabled = true, crouchEnabled = true, crouchToggleMode = false,
            sprintMaxAngle = 50f, sprintAngleHysteresis = 10f,
            sprintStartMagnitude = 0.5f, sprintStopMagnitude = 0.3f, sprintCancelDelay = 0.15f,
            slideEnabled = true, slideEntryMinSpeed = 5f, slideMaxEntryAngle = 50f, slideExitSpeed = 3f,
            slideMinDuration = 0.25f, slideMaxDuration = 1f, slideCooldown = 0.4f, slideMaxSlope = 45f, slideJumpAllowed = true,
        };
    }

    /// <summary>One frame of facts the motor measured. The coordinator never queries physics itself.</summary>
    public struct MotionSnapshot
    {
        public bool grounded;
        public bool inputEnabled, knockedDown;
        /// <summary>Move input magnitude 0..1 and its absolute angle from facing in degrees (0 forward, 180 back).</summary>
        public float moveMagnitude, moveAngle;
        public bool crouchHeld, crouchPressed;
        /// <summary>Keyboard hold (Left Shift) and gamepad toggle press (L3) this frame.</summary>
        public bool sprintHeld, sprintTogglePressed;
        /// <summary>True when the gamepad that could hold the latch is gone.</summary>
        public bool sprintDeviceLost;
        /// <summary>Posture the capsule actually has now (Stand only when fully at standing height).</summary>
        public Posture currentPosture;
        /// <summary>True if a standing capsule fits from the current height (headroom).</summary>
        public bool standClearance;
        /// <summary>Jump pressed this frame (raw). Same-frame Jump + Crouch: a legal grounded jump wins and the crouch press is ignored (spec §3.4).</summary>
        public bool jumpPressed;
        /// <summary>Grounded now but not on the previous frame (landing). Crouch held on landing may start a slide (spec §3.3).</summary>
        public bool landedThisFrame;
        /// <summary>Planar speed (m/s), the angle of the planar velocity from facing (degrees), and the ground slope (degrees).</summary>
        public float planarSpeed, velocityAngle, groundSlope;
        /// <summary>The last move hit a wall (sides).</summary>
        public bool hitWall;
        /// <summary>
        /// P06 feedback: the active slide is on a supported descent (a ramp or stairs the motor measured going down). While true the
        /// flat-ground duration limit (<see cref="MovementRules.slideMaxDuration"/>) does not advance; every other exit still applies.
        /// </summary>
        public bool slideOnDescent;
    }

    public struct MotionDecision
    {
        public Posture targetPosture;
        public bool sprinting, sprintLatched;
        /// <summary>False while locked or crouched without headroom: the motor must not take off.</summary>
        public bool jumpAllowed;
        public MotionLock motionLock;
        public BlockReason blocked;
        /// <summary>Slide active this frame; true on the start frame together with <see cref="slideStarted"/>.</summary>
        public bool sliding, slideStarted;
        /// <summary>Set on the frame a slide ends (None otherwise).</summary>
        public SlideEndReason slideEnded;
        /// <summary>Seconds since the active slide started.</summary>
        public float slideElapsed;
    }

    /// <summary>
    /// MOVE-V1 Movement State Coordinator (spec §3, Rev 1 §6). Decides which posture and gait are legal this frame; it never
    /// moves anything. Pure C# (no UnityEngine) so every rule is unit-tested outside Unity. Deterministic: the same
    /// snapshots and dt produce the same decisions. Priority: Lock &gt; headroom &gt; jump &gt; crouch &gt; sprint &gt; locomotion.
    /// </summary>
    public sealed class MovementStateCoordinator
    {
        bool crouchToggled, latched, sprintingLast, jumpedToStand;
        float cancelTimer;
        bool sliding;
        float slideElapsed, slideFlatElapsed, slideCooldownLeft;
        const float Epsilon = 1e-4f;

        public bool SprintLatched => latched;
        public bool IsSliding => sliding;
        public float SlideElapsed => slideElapsed;
        /// <summary>Seconds of the active slide spent off a supported descent (counts toward the flat duration limit).</summary>
        public float SlideFlatElapsed => slideFlatElapsed;
        /// <summary>Why the most recent slide ended (None until one has ended).</summary>
        public SlideEndReason LastSlideEnd { get; private set; }
        /// <summary>Slides started since construction (telemetry and tests).</summary>
        public int SlideCount { get; private set; }

        /// <summary>Teleport, restart, profile change or V1 switched off: back to standing, no latch, no toggles, no slide.</summary>
        public void Reset()
        {
            crouchToggled = latched = sprintingLast = jumpedToStand = false;
            cancelTimer = 0f;
            if (sliding) LastSlideEnd = SlideEndReason.Reset;
            sliding = false;
            slideElapsed = slideFlatElapsed = slideCooldownLeft = 0f;
        }

        /// <summary>
        /// The motor took off this frame: an airborne crouch stands up (a jump always stands, spec §3.3) and an active slide
        /// ends with reason Jump. A slide that started on this same frame (landing with crouch held while a buffered jump
        /// fires) is withdrawn instead: the jump has priority (spec §3.4), so it never counts as a slide and starts no cooldown.
        /// </summary>
        public void NotifyJump()
        {
            jumpedToStand = true;
            if (!sliding) return;
            if (slideElapsed <= 0f) { sliding = false; SlideCount--; return; }
            EndSlide(SlideEndReason.Jump, lastCooldown);
        }

        void EndSlide(SlideEndReason reason, float cooldown)
        {
            sliding = false;
            slideCooldownLeft = cooldown;
            LastSlideEnd = reason;
        }

        /// <summary>Cooldown from the rules of the last Decide, for a slide ended by <see cref="NotifyJump"/>.</summary>
        float lastCooldown = 0.4f;

        public MotionDecision Decide(in MotionSnapshot s, in MovementRules r, float dt)
        {
            var d = new MotionDecision
            {
                motionLock = s.knockedDown ? MotionLock.KnockedDown : !s.inputEnabled ? MotionLock.InputDisabled : MotionLock.None,
            };
            bool locked = d.motionLock != MotionLock.None;
            if (s.grounded) jumpedToStand = false;
            lastCooldown = r.slideCooldown;
            bool lowNow = s.currentPosture != Posture.Stand;

            // Same-frame Jump + Crouch (spec §3.4 priority 3 over 4/5): a legal grounded jump wins; the crouch press is
            // ignored this frame (no crouch, no slide, no toggle, no latch clear). P04 defect D1.
            bool jumpWins = s.jumpPressed && s.grounded && !locked && (!lowNow || s.standClearance)
                            && !(sliding && !r.slideJumpAllowed);
            bool crouchPressed = s.crouchPressed && !jumpWins;

            // ---- Posture ----
            if (!r.crouchEnabled || locked) crouchToggled = false;
            else if (r.crouchToggleMode && crouchPressed && s.grounded) crouchToggled = !crouchToggled;
            bool crouchRequested = r.crouchEnabled && !locked && (r.crouchToggleMode ? crouchToggled : s.crouchHeld);

            // ---- Slide (spec §3.5): exits first, then entry ----
            if (sliding)
            {
                slideElapsed += dt;
                if (!s.slideOnDescent) slideFlatElapsed += dt; // the duration limit is a flat-ground limit (P06 feedback)
                var end = SlideEndReason.None;
                if (locked) end = SlideEndReason.Locked;
                else if (!r.slideEnabled || !r.crouchEnabled) end = SlideEndReason.Disabled;
                else if (!s.grounded) end = SlideEndReason.LeftGround;
                else if (s.groundSlope > r.slideMaxSlope + Epsilon) end = SlideEndReason.Slope;
                else if (s.planarSpeed < r.slideExitSpeed - Epsilon) end = s.hitWall ? SlideEndReason.Wall : SlideEndReason.SpeedLow;
                else if (slideFlatElapsed >= r.slideMaxDuration - Epsilon) end = SlideEndReason.Timeout;
                else if (!crouchRequested && slideElapsed >= r.slideMinDuration - Epsilon) end = SlideEndReason.Released;
                if (end != SlideEndReason.None)
                {
                    EndSlide(end, r.slideCooldown);
                    d.slideEnded = end;
                    if (end == SlideEndReason.LeftGround) jumpedToStand = true; // ledge: stand in the air if clear (§3.3)
                }
            }
            else if (slideCooldownLeft > 0f) slideCooldownLeft = System.Math.Max(0f, slideCooldownLeft - dt);

            if (!sliding && d.slideEnded == SlideEndReason.None)
            {
                bool entryInput = crouchPressed || (s.landedThisFrame && crouchRequested && !jumpWins);
                bool eligible = r.slideEnabled && r.crouchEnabled && s.grounded && !locked
                                && s.planarSpeed >= r.slideEntryMinSpeed - Epsilon
                                && s.velocityAngle <= r.slideMaxEntryAngle + Epsilon
                                && slideCooldownLeft <= Epsilon
                                && s.groundSlope <= r.slideMaxSlope + Epsilon;
                if (entryInput && eligible)
                {
                    sliding = true;
                    slideElapsed = slideFlatElapsed = 0f;
                    SlideCount++;
                    d.slideStarted = true;
                }
            }
            d.sliding = sliding;
            d.slideElapsed = slideElapsed;

            if (sliding) d.targetPosture = Posture.Slide;
            else if (s.grounded)
            {
                if (crouchRequested) d.targetPosture = Posture.Crouch;
                else if (!lowNow || s.standClearance) d.targetPosture = Posture.Stand;
                else { d.targetPosture = Posture.Crouch; d.blocked = BlockReason.NoHeadroom; }
            }
            else
            {
                // No posture is entered in the air; an airborne crouch may only rise (released, or after a jump).
                if (!lowNow) d.targetPosture = Posture.Stand;
                else if ((jumpedToStand || !crouchRequested) && s.standClearance) d.targetPosture = Posture.Stand;
                else
                {
                    d.targetPosture = Posture.Crouch;
                    if (!s.standClearance) d.blocked = BlockReason.NoHeadroom;
                }
                if (s.crouchPressed && !lowNow) d.blocked = BlockReason.Airborne;
            }

            d.jumpAllowed = !locked && (!lowNow || s.standClearance) && !(sliding && !r.slideJumpAllowed);
            // Telemetry precedence: Locked > Airborne (refused air crouch) > NoHeadroom (low with no room to stand or jump).
            if (lowNow && !s.standClearance && d.blocked == BlockReason.None) d.blocked = BlockReason.NoHeadroom;
            if (locked) d.blocked = BlockReason.Locked;

            // ---- Sprint (keyboard hold + gamepad latch) ----
            bool standing = s.grounded && !locked && d.targetPosture == Posture.Stand && !lowNow;
            float startAngle = r.sprintMaxAngle + Epsilon;
            float keepAngle = r.sprintMaxAngle + r.sprintAngleHysteresis + Epsilon;
            bool canStart = r.sprintEnabled && standing && s.moveMagnitude >= r.sprintStartMagnitude - Epsilon && s.moveAngle <= startAngle;
            bool canKeep = r.sprintEnabled && standing && s.moveMagnitude >= r.sprintStopMagnitude - Epsilon && s.moveAngle <= keepAngle;

            if (!r.sprintEnabled || locked || s.sprintDeviceLost) latched = false;
            if (s.sprintTogglePressed && r.sprintEnabled && !locked)
            {
                if (latched) latched = false;
                else if (canStart) latched = true; // ineligible presses are ignored, never queued
            }
            if (crouchPressed && s.grounded) latched = false;

            if (latched && s.grounded)
            {
                bool off = s.moveMagnitude < r.sprintStopMagnitude - Epsilon || s.moveAngle > keepAngle;
                cancelTimer = off ? cancelTimer + dt : 0f;
                if (cancelTimer >= r.sprintCancelDelay - Epsilon) { latched = false; cancelTimer = 0f; }
            }
            else cancelTimer = 0f; // airborne: the stick rule is not evaluated; it restarts timing on landing

            bool requested = s.sprintHeld || latched;
            d.sprinting = requested && (sprintingLast ? canKeep : canStart);
            sprintingLast = d.sprinting;
            d.sprintLatched = latched;
            return d;
        }
    }
}
