using System;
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

        /// <summary>Current horizontal move speed, m/s.</summary>
        public float EffectiveMoveSpeed => BaseMoveSpeed * speedMultiplier * permanentSpeedMultiplier;

        bool OverridesMovement => feel != null && feel.overrideMovement;
        float BaseMoveSpeed => OverridesMovement ? feel.moveSpeed : tuning.moveSpeed;
        float Gravity => OverridesMovement ? feel.gravity : tuning.gravity;
        /// <summary>Launch speed for the active jump height and gravity (production: from ExperimentTuning).</summary>
        float JumpVelocity => OverridesMovement ? Mathf.Sqrt(2f * Mathf.Abs(feel.gravity) * feel.jumpHeight) : tuning.JumpVelocity;

        CharacterController controller;
        float verticalVelocity;
        Vector2 smoothedLook;
        float airborneTime;
        float jumpPressAge = float.PositiveInfinity;
        bool coyoteAvailable;

        public float Yaw { get; private set; }
        public bool IsGrounded => controller.isGrounded;
        public bool InputEnabled { get; set; } = true;

        /// <summary>Raised on every takeoff, with what allowed it (Coyote/Buffered only with jump forgiveness on).</summary>
        public event Action<JumpKind> Jumped;

        void Awake()
        {
            controller = GetComponent<CharacterController>();
            ConfigureController(controller, tuning);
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
            float dt = Time.deltaTime;
            if (InputEnabled) Look(dt);

            Vector2 move = InputEnabled ? Vector2.ClampMagnitude(input.Move.ReadValue<Vector2>(), 1f) : Vector2.zero;
            Vector3 horizontal = (transform.right * move.x + transform.forward * move.y) * EffectiveMoveSpeed;

            if (controller.isGrounded && verticalVelocity < 0f) verticalVelocity = GroundStickVelocity;
            if (feel != null && feel.jumpForgiveness) ForgivingJump(dt);
            else if (InputEnabled && controller.isGrounded && input.Jump.WasPressedThisFrame())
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
        void ForgivingJump(float dt)
        {
            bool grounded = controller.isGrounded;
            if (grounded) { airborneTime = 0f; coyoteAvailable = true; }
            else airborneTime += dt;

            if (!InputEnabled) { jumpPressAge = float.PositiveInfinity; return; }
            if (input.Jump.WasPressedThisFrame()) jumpPressAge = 0f;
            else jumpPressAge += dt;

            bool coyote = !grounded && coyoteAvailable && airborneTime <= feel.coyoteTime + WindowEpsilon;
            if ((grounded || coyote) && jumpPressAge <= feel.jumpBufferTime + WindowEpsilon)
            {
                var kind = coyote ? JumpKind.Coyote : jumpPressAge > 0f ? JumpKind.Buffered : JumpKind.Grounded;
                verticalVelocity = JumpVelocity;
                jumpPressAge = float.PositiveInfinity;
                coyoteAvailable = false;
                Jumped?.Invoke(kind);
            }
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

        /// <summary>Instantly places the player (restart/spawn). Clears vertical motion and pitch.</summary>
        public void Teleport(Vector3 position, float yawDegrees)
        {
            controller.enabled = false;
            Yaw = Mathf.Repeat(yawDegrees, 360f);
            transform.SetPositionAndRotation(position, Quaternion.Euler(0f, Yaw, 0f));
            controller.enabled = true;
            verticalVelocity = 0f;
            smoothedLook = Vector2.zero;
            airborneTime = 0f;
            jumpPressAge = float.PositiveInfinity;
            coyoteAvailable = false;
            cameraRig.ResetPitch();
        }
    }
}
