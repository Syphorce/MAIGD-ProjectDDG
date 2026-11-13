using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// Player-movement tuning for <see cref="FirstPersonPlayerMotor"/>. The shipped game assigns
    /// Settings/PlayerMovement.asset (HCD-approved 2026-10-28, DV-05): jump forgiveness on, plus speed, jump height and
    /// gravity (the values the game uses while Override Movement is on). A motor with no profile, or a profile with
    /// Override Movement off, reads the ExperimentTuning asset instead (the original G5 rules).
    /// The Movement Lab keeps its own sandbox profiles (Experimental, Baseline) so tuning can be tried before it is
    /// copied into PlayerMovement. Edit in the Inspector; in Play Mode, changes to an asset apply immediately and are kept.
    /// </summary>
    [CreateAssetMenu(menuName = "Death Debt/Movement Feel Profile", fileName = "MovementFeelProfile")]
    public class MovementFeelProfile : ScriptableObject
    {
        public const float ProductionMoveSpeed = 6.5f, ProductionJumpHeight = 0.65f, ProductionGravity = -20f;

        [Header("Movement (replaces ExperimentTuning while 'Override Movement' is on)")]
        [Tooltip("Off = use the production values from the ExperimentTuning asset (the Baseline profile keeps this off).")]
        public bool overrideMovement;
        [Tooltip("TEMP. Horizontal speed in metres per second. Production: 6.5. Upgrade multipliers (Fleet Feet, shop) still apply on top.")]
        [Range(1f, 15f)] public float moveSpeed = ProductionMoveSpeed;
        [Tooltip("TEMP. Peak height of a jump in metres. Production: 0.65. The launch speed is derived from this and gravity.")]
        [Range(0.1f, 2f)] public float jumpHeight = ProductionJumpHeight;
        [Tooltip("TEMP. Gravity in m/s^2 (negative = down). Production: -20. Stronger gravity = a snappier, shorter jump for the same height. Airtime scales with jumpHeight / gravity.")]
        [Range(-60f, -5f)] public float gravity = ProductionGravity;

        [Header("Jump forgiveness")]
        [Tooltip("Off = production jump: only on the frame Jump is pressed while grounded.")]
        public bool jumpForgiveness;
        [Tooltip("TEMP. A jump pressed up to this long after walking off a ledge still jumps (coyote time). Not after a jump.")]
        [Range(0f, 0.3f)] public float coyoteTime = 0.10f;
        [Tooltip("TEMP. A jump pressed up to this long before landing fires on landing (jump buffer).")]
        [Range(0f, 0.3f)] public float jumpBufferTime = 0.12f;

        // ---------- MOVE-V1 foundational locomotion (lab only; every production profile keeps it off) ----------

        [Header("MOVE-V1 locomotion (Movement Lab only)")]
        [Tooltip("Off = the existing controller, unchanged (production, Baseline and the DV-05 sandbox keep this off). " +
                 "On = acceleration, braking, air steering, sprint, crouch and ground snap below. Only Movement_V1 turns it on.")]
        public bool locomotionV1;

        [Header("V1 acceleration (m/s², TEMP)")]
        [Tooltip("TEMP. How fast you reach the target speed on the ground. 60 reaches 6.5 m/s in about 0.11 s.")]
        [Range(5f, 200f)] public float groundAccel = 60f;
        [Tooltip("TEMP. How fast you slow down on the ground when you let go or when the target speed drops (e.g. sprint to run). 70 stops a 6.5 m/s run in about 0.3 m.")]
        [Range(5f, 200f)] public float groundBrake = 70f;
        [Tooltip("TEMP. Deceleration while the input points against your travel (a turn-around). Higher = snappier reversals.")]
        [Range(5f, 200f)] public float reverseBrake = 90f;
        [Tooltip("TEMP. Air steering: speed added per second toward the input. Air steering only adds or redirects speed; " +
                 "with no input your momentum is kept, so a sprint jump is never slowed by letting go.")]
        [Range(0f, 200f)] public float airAccel = 20f;

        [Header("V1 sprint (TEMP)")]
        public bool sprintEnabled = true;
        [Tooltip("TEMP. Grounded sprint speed (m/s). Speed upgrades and Contracts multiply it like the run speed.")]
        [Range(6.5f, 14f)] public float sprintSpeed = 9f;
        [Tooltip("TEMP. Largest angle (degrees) between your input and where you face that can start a sprint.")]
        [Range(0f, 90f)] public float sprintMaxAngle = 50f;
        [Tooltip("TEMP. Extra angle allowed once sprinting so it does not flicker at the limit.")]
        [Range(0f, 30f)] public float sprintAngleHysteresis = 10f;
        [Tooltip("TEMP. Stick deflection needed to start a sprint (keyboard is always 1).")]
        [Range(0f, 1f)] public float sprintStartMagnitude = 0.5f;
        [Tooltip("TEMP. Below this stick deflection a sprint stops.")]
        [Range(0f, 1f)] public float sprintStopMagnitude = 0.3f;
        [Tooltip("TEMP. Gamepad L3 latch: seconds the stick may stay idle or off-angle on the ground before the latch is cleared.")]
        [Range(0f, 1f)] public float sprintCancelDelay = 0.15f;

        [Header("V1 crouch (TEMP)")]
        public bool crouchEnabled = true;
        [Tooltip("Off = hold to crouch (HCD D3 default). On = press to toggle.")]
        public bool crouchToggleMode;
        [Tooltip("TEMP. Capsule height while crouched (m). Standing height comes from the arena tuning (1.8 m).")]
        [Range(0.8f, 1.7f)] public float crouchHeight = 1.2f;
        [Tooltip("TEMP. Posture reference height while crouched (m): the third-person camera pivot, and the first-person eye when " +
                 "'First Person Crouch Eye' is 0. Must stay below the crouch height.")]
        [Range(0.5f, 1.6f)] public float crouchEyeHeight = 1.05f;
        [Tooltip("TEMP. Crouch-walk speed (m/s). UNRESOLVED TEMPORARY DEVIATION (P04 D5): spec §5 says 3.0; 2.0 is kept for " +
                 "continuity until the HCD rules. Change only this value to retune. The reused UAL1 crouch-walk clip is a slow sneak " +
                 "(about 0.65 m/s at natural rate); it plays faster to keep up, so much above 2 m/s the feet start to skate.")]
        [Range(0.5f, 6.5f)] public float crouchSpeed = 2f;
        [Tooltip("TEMP. Seconds to go between standing and crouched height. The capsule, the camera and the body pose all follow the same value.")]
        [Range(0.03f, 0.4f)] public float postureEaseTime = 0.12f;

        // ---------- MOVE-V1-P07 first-person eye (HCD 2026-11-11: look through the character's eyes; TEMP, lab only) ----------
        [Header("V1 first-person eye (TEMP, P07)")]
        [Tooltip("TEMP. First-person camera height while standing, walking, running and sprinting (m above the feet). Set it to the " +
                 "visible body's eye line: the lab body (2.0 m to the top of the hair) has its eyes at 1.76 m at idle. One steady " +
                 "height for every standing gait (no head bob). 0 = the arena tuning eye height (1.65 m, sized for a 1.8 m person). " +
                 "Capped under the capsule top (1.82 m standing) only while 'Cap First Person Eye In Capsule' is on. Live in Play Mode. " +
                 "The third-person camera does not use it.")]
        [Range(0f, 2.5f)] public float firstPersonStandEye;
        [Tooltip("TEMP. First-person camera height while crouched (m). Lab body crouched: eyes at 0.92 m idle, 0.98 m walking. " +
                 "0 = Crouch Eye Height above. Capped 0.05 m under the crouch capsule top (1.22 m).")]
        [Range(0f, 1.6f)] public float firstPersonCrouchEye;
        [Tooltip("TEMP. First-person camera height while sliding (m). The lab body's slide pose has its eyes near 1.14 m, which is above " +
                 "the 0.9 m slide capsule (top 0.92 m); the camera may not leave the capsule, so 0.85 m is the highest safe value. " +
                 "0 = Slide Eye Height below. Never above the crouch eye; capped under the slide capsule top while the cap below is on.")]
        [Range(0f, 1.1f)] public float firstPersonSlideEye;
        [Tooltip("TEMP (P07). On = each first-person eye height above is held at least 'First Person Eye Top Clearance' under the top of the " +
                 "player capsule for that posture (1.82 m standing, 1.22 m crouched, 0.92 m sliding), so the camera can never enter a ceiling " +
                 "the player fits under. Off = the values above are used exactly as typed (for camera-height experiments); then a standing " +
                 "eye above ~1.77 m can clip into geometry lower than the eye that the 1.8 m capsule still passes under.")]
        public bool capFirstPersonEyeInCapsule = true;
        [Tooltip("TEMP (P07). Gap kept between the first-person camera and the capsule top while the cap is on (m). 0.05 m covers the camera's near clip plane.")]
        [Range(0f, 0.3f)] public float firstPersonEyeTopClearance = 0.05f;

        [Header("V1 stair-step view smoothing (TEMP, P07 R3)")]
        [Tooltip("TEMP (P07 R3, HCD 2026-11-11). Presentation only: when a supported slide steps down onto a lower stair tread (the " +
                 "motor's slide step-down), the first-person camera and the third-person pivot follow the drop over a short time " +
                 "instead of in one frame. The capsule, speed, slide distance, gravity and ledge detection are unchanged. Off = old behaviour.")]
        public bool stepDownViewSmoothing;
        [Tooltip("TEMP (P07 R3). Time constant of the view catching up after a step-down (s): ~63% of the drop is shown after this long, " +
                 "~95% after three times it. Frame-rate independent. Bigger = smoother but the view trails the body more on long stairs.")]
        [Range(0.01f, 0.3f)] public float stepDownViewSmoothTime = 0.07f;
        [Tooltip("TEMP (P07 R3). Most the view may trail above the physical eye (m). A larger accumulated drop is shown at once. " +
                 "The view is also never placed closer than 'First Person Eye Top Clearance' to geometry overhead (camera clearance probe).")]
        [Range(0f, 0.5f)] public float stepDownViewMaxOffset = 0.3f;

        [Header("V1 walkable slope (TEMP)")]
        [Tooltip("TEMP (TNC traversal A, HCD 2026-11-12). Steepest surface (degrees) the player can walk up while this V1 profile is " +
                 "active. Default 45 = the controller's original limit, so profiles that keep 45 behave exactly as before. Slides still end on " +
                 "ground steeper than 45. The ramp ground snap and the slide step-down use the same limit. Live in Play Mode.")]
        [Range(10f, 85f)] public float walkableSlopeLimit = 45f;

        [Header("V1 ground snap (TEMP)")]
        [Tooltip("TEMP. Keeps you on a descending ramp at speed (0 = off). Never applies to flat step-offs, stairs or ledges, " +
                 "so coyote time, the jump buffer and normal falls are unchanged.")]
        [Range(0f, 0.6f)] public float groundSnapDistance = 0.3f;
        [Tooltip("TEMP. Only surfaces steeper than this (degrees) are snapped to; flatter ones count as a step-off.")]
        [Range(0.5f, 20f)] public float snapMinSlope = 2f;
        [Tooltip("TEMP. No snap for this long after a takeoff (s).")]
        [Range(0f, 0.5f)] public float snapJumpGrace = 0.1f;

        // ---------- MOVE-V1-P05 slide (spec §3.5 / §5; all TEMP, lab only) ----------
        [Header("V1 slide (TEMP)")]
        [Tooltip("TEMP. Crouch pressed while running fast enough starts a slide.")]
        public bool slideEnabled = true;
        [Tooltip("TEMP. Capsule height while sliding (m). Fits under a 1.05 m bar that blocks the 1.2 m crouch.")]
        [Range(0.6f, 1.2f)] public float slideHeight = 0.9f;
        [Tooltip("TEMP. Posture reference height while sliding (m above the feet): the third-person camera pivot, and the first-person " +
                 "eye when 'First Person Slide Eye' is 0. Kept at least 5 cm below the slide capsule top.")]
        [Range(0.4f, 1.1f)] public float slideEyeHeight = 0.75f;
        [Tooltip("TEMP. Slowest planar speed (m/s) that can start a slide.")]
        [Range(0f, 12f)] public float slideEntryMinSpeed = 5f;
        [Tooltip("TEMP. Largest angle (degrees) between travel and facing that can start a slide.")]
        [Range(0f, 180f)] public float slideMaxEntryAngle = 50f;
        [Tooltip("TEMP. Entry speed = min(max(speed, run speed) x boost, max speed): the brief acceleration.")]
        [Range(1f, 2f)] public float slideBoost = 1.3f;
        [Tooltip("TEMP. Entry speed cap (m/s), scaled by speed upgrades and Contracts like every gait.")]
        [Range(5f, 20f)] public float slideMaxSpeed = 12f;
        [Tooltip("TEMP. Exponential decay rate (1/s): speed x e^(-friction x dt). 1.7 takes 11.7 m/s to 3 m/s in about 0.8 s.")]
        [Range(0.1f, 6f)] public float slideFriction = 1.7f;
        [Tooltip("TEMP. The slide ends below this speed (m/s).")]
        [Range(0.5f, 8f)] public float slideExitSpeed = 3f;
        [Tooltip("TEMP. Releasing crouch ends the slide only after this long (s).")]
        [Range(0f, 1f)] public float slideMinDuration = 0.25f;
        [Tooltip("TEMP. The slide always ends after this long (s).")]
        [Range(0.2f, 3f)] public float slideMaxDuration = 1f;
        [Tooltip("TEMP. Seconds after a slide ends before another can start.")]
        [Range(0f, 2f)] public float slideCooldown = 0.4f;
        [Tooltip("TEMP. Steering while sliding (degrees per second of direction change).")]
        [Range(0f, 360f)] public float slideSteerRate = 90f;
        [Tooltip("TEMP (D6). Jumping out of a slide keeps its momentum, with no extra boost.")]
        public bool slideJumpAllowed = true;
        // Slide pose and lean-spring weights live on CharacterLocomotionAnimator (presentation, TEMP), not here.
    }
}
