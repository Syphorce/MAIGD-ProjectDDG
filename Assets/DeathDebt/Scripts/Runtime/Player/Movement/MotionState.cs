using DeathDebt.Core.Movement;
using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// MOVE-V1: what the motor did this frame, published for presentation (animation, camera, overlay) and QA.
    /// Read-only for everyone except <see cref="FirstPersonPlayerMotor"/>. All default (zero) while V1 is off.
    /// </summary>
    public struct MotionState
    {
        public bool grounded;
        /// <summary>Posture the capsule has now (Crouch while below standing height, including while easing).</summary>
        public Posture posture;
        /// <summary>Posture the coordinator asked for this frame.</summary>
        public Posture targetPosture;
        /// <summary>Actual capsule height (m).</summary>
        public float height;
        /// <summary>0 standing … 1 at crouch height, from the actual capsule (clamped). Drives the animator's Crouch blend.</summary>
        public float crouchWeight;
        public bool sprinting, sprintLatched;
        public MotionLock motionLock;
        public BlockReason blocked;
        /// <summary>Motor-owned horizontal velocity (excludes knockback), m/s.</summary>
        public Vector3 planarVelocity;
        public float planarSpeed;
        /// <summary>First-person eye height for this posture (m above the feet).</summary>
        public float stanceEyeHeight;

        // ---- P05 slide ----
        /// <summary>A slide is active (the motor's slide rule replaced the ground solver this frame).</summary>
        public bool sliding;
        /// <summary>Seconds since the active slide started (0 when not sliding).</summary>
        public float slideElapsed;
        /// <summary>Why the most recent slide ended (None until one has ended).</summary>
        public SlideEndReason lastSlideEnd;
        /// <summary>Slides started since the motor woke (telemetry and tests).</summary>
        public int slideCount;
        /// <summary>0 at crouch height … 1 at slide height, from the actual capsule (clamped). The extra lowering beyond crouch.</summary>
        public float slideDepth;
        /// <summary>P06 feedback: the slide is on a supported descent (ramp/stairs); gravity feeds it and the flat duration limit is paused.</summary>
        public bool slideOnDescent;
    }
}
