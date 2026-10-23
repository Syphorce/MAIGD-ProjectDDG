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

        public ExperimentTuning tuning;
        public InputRouter input;
        public ComfortSettingsService comfort;
        public CameraComfortController cameraRig;

        [Tooltip("Movement multiplier for temporary upgrades (e.g. Fleet Feet).")]
        public float speedMultiplier = 1f;
        /// <summary>Permanent Movement Speed upgrade (Outer Game Loop Shop), set at Run Start; multiplies with the card multiplier.</summary>
        [NonSerialized] public float permanentSpeedMultiplier = 1f;

        /// <summary>Current horizontal move speed, m/s.</summary>
        public float EffectiveMoveSpeed => tuning.moveSpeed * speedMultiplier * permanentSpeedMultiplier;

        CharacterController controller;
        float verticalVelocity;
        Vector2 smoothedLook;

        public float Yaw { get; private set; }
        public bool IsGrounded => controller.isGrounded;
        public bool InputEnabled { get; set; } = true;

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
            if (InputEnabled && controller.isGrounded && input.Jump.WasPressedThisFrame()) verticalVelocity = tuning.JumpVelocity;
            verticalVelocity += tuning.gravity * dt;

            var flags = controller.Move((horizontal + Vector3.up * verticalVelocity) * dt);
            if ((flags & CollisionFlags.Above) != 0 && verticalVelocity > 0f) verticalVelocity = 0f;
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
            cameraRig.ResetPitch();
        }
    }
}
