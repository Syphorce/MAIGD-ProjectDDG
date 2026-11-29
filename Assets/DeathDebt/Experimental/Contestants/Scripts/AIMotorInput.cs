using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-001: the brain's side of <see cref="IMotorInputSource"/>. The brain writes WORLD-space intent at its own pace
    /// (decision ticks); the motor reads it once per motor frame.
    /// <list type="bullet">
    /// <item>Presses (jump, crouch, sprint toggle) are LATCHED: a request survives until the next motor frame consumes it, so a
    /// press made between two motor frames (or in the same frame after the motor ran) is never lost, and it is consumed once.</item>
    /// <item>Holds (crouch, sprint) are levels with an optional expiry time, so a slide's crouch is held for a bounded time.</item>
    /// <item>The body turns toward the wished heading at a bounded rate; the move is converted into the motor's local frame at
    /// read time from the motor's CURRENT yaw, so the travel direction is right even while the body is still turning.</item>
    /// </list>
    /// </summary>
    public sealed class AIMotorInput : IMotorInputSource
    {
        readonly FirstPersonPlayerMotor motor;

        Vector3 wishWorld;      // planar unit (or zero) world direction
        float wishMagnitude;    // 0..1
        float yaw;              // presented body yaw
        bool hasYaw;
        public float TurnRateDegrees = 600f;

        bool pendingJump, pendingCrouchPress, pendingSprintToggle;
        bool jumpNow, crouchPressNow, sprintToggleNow;
        float crouchHoldUntil = float.NegativeInfinity, sprintHoldUntil = float.NegativeInfinity;
        float clock;

        /// <summary>Presses consumed by the motor since creation (QA: no press lost, none consumed twice).</summary>
        public int JumpsRequested { get; private set; }
        public int JumpsDelivered { get; private set; }

        public AIMotorInput(FirstPersonPlayerMotor motor)
        {
            this.motor = motor;
            yaw = motor != null ? motor.Yaw : 0f;
        }

        // ---- brain side ----

        /// <summary>Wished planar travel direction (world) and magnitude 0..1. Zero = stand still.</summary>
        public void SetWish(Vector3 worldDirection, float magnitude)
        {
            worldDirection.y = 0f;
            if (worldDirection.sqrMagnitude < 1e-6f || magnitude <= 1e-3f) { wishWorld = Vector3.zero; wishMagnitude = 0f; return; }
            wishWorld = worldDirection.normalized;
            wishMagnitude = Mathf.Clamp01(magnitude);
        }

        public Vector3 WishDirection => wishWorld;
        public float WishMagnitude => wishMagnitude;

        public void RequestJump() => RequestJump("");
        /// <summary>TNC-NPC-006 GD-19 diagnostics: the reason is only recorded (fall analysis), it never changes the press.</summary>
        public void RequestJump(string why) { pendingJump = true; JumpsRequested++; LastJumpWhy = why ?? ""; LastJumpTime = Time.time; }
        /// <summary>TNC-NPC-006 diagnostics: why and when (game time) the last jump was requested.</summary>
        public string LastJumpWhy { get; private set; } = "";
        public float LastJumpTime { get; private set; } = -99f;
        public void PressCrouch(float holdSeconds) { pendingCrouchPress = true; crouchHoldUntil = clock + Mathf.Max(0f, holdSeconds); }
        public void HoldSprint(float seconds) => sprintHoldUntil = Mathf.Max(sprintHoldUntil, clock + Mathf.Max(0f, seconds));
        public void ReleaseSprint() => sprintHoldUntil = float.NegativeInfinity;

        /// <summary>Drops every intent and pending press (knockdown, elimination, non-interactive phases).</summary>
        public void Clear()
        {
            wishWorld = Vector3.zero;
            wishMagnitude = 0f;
            pendingJump = pendingCrouchPress = pendingSprintToggle = false;
            jumpNow = crouchPressNow = sprintToggleNow = false;
            crouchHoldUntil = sprintHoldUntil = float.NegativeInfinity;
        }

        /// <summary>Re-seats the presented yaw (spawn / teleport).</summary>
        public void SnapYaw(float degrees) { yaw = degrees; hasYaw = true; }

        // ---- motor side ----

        public void BeginMotorFrame(float deltaTime)
        {
            clock += deltaTime;
            jumpNow = pendingJump;
            crouchPressNow = pendingCrouchPress;
            sprintToggleNow = pendingSprintToggle;
            pendingJump = pendingCrouchPress = pendingSprintToggle = false;
            if (jumpNow) JumpsDelivered++;
            if (wishMagnitude > 0f)
            {
                float target = Mathf.Atan2(wishWorld.x, wishWorld.z) * Mathf.Rad2Deg;
                if (!hasYaw) { yaw = motor != null ? motor.Yaw : target; hasYaw = true; }
                yaw = Mathf.MoveTowardsAngle(yaw, target, TurnRateDegrees * deltaTime);
            }
        }

        public bool TryGetDesiredYaw(out float yawDegrees)
        {
            yawDegrees = yaw;
            return hasYaw;
        }

        public Vector2 Move
        {
            get
            {
                if (wishMagnitude <= 0f || motor == null) return Vector2.zero;
                var local = Quaternion.Inverse(Quaternion.Euler(0f, motor.Yaw, 0f)) * wishWorld;
                return new Vector2(local.x, local.z) * wishMagnitude;
            }
        }

        public bool JumpPressed => jumpNow;
        public bool CrouchHeld => clock < crouchHoldUntil;
        public bool CrouchPressed => crouchPressNow;
        public bool SprintHeld => clock < sprintHoldUntil;
        public bool SprintTogglePressed => sprintToggleNow;
    }
}
