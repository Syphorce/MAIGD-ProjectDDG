using UnityEngine;

namespace DeathDebt.Experimental.CourseKit
{
    /// <summary>
    /// Opt-in moving-ground support for the CharacterController player (goes on the Player object).
    /// Runs at order -55: after the movers have set this frame's pose (-60) and before the motor moves (0).
    /// Each frame it probes what the player stands on; if that is an <see cref="ICourseMovingSupport"/>, it moves the
    /// player by the distance that spot moved this frame. Uses only the motor's public API; the motor is not modified.
    /// The support is re-probed every frame, so nothing is remembered across a fall, a ragdoll or a teleport.
    /// </summary>
    [DefaultExecutionOrder(-55)]
    [DisallowMultipleComponent]
    public sealed class CourseGroundRider : MonoBehaviour
    {
        public enum CarryMode
        {
            /// <summary>Move the transform and sync physics. Keeps the controller's grounded state. Not collision-checked.</summary>
            TransformSync,
            /// <summary>Move through CharacterController.Move (motor.Depenetrate). Collision-checked, but can lose grounding.</summary>
            ControllerMove
        }

        [Header("Player references")]
        [Tooltip("The player's motor on this object (filled automatically when the component is added). Required.")]
        public FirstPersonPlayerMotor motor;
        [Tooltip("The player's CharacterController on this object (filled automatically when the component is added). Required.")]
        public CharacterController controller;

        [Header("Ground probe")]
        [Tooltip("How far below the feet (m) a moving surface is still found while the player is grounded. TEMP value.")]
        public float probeDistance = 0.35f;
        [Tooltip("Layers that can carry the player. Default: everything.")]
        public LayerMask groundMask = ~0;

        [Header("Carry")]
        [Tooltip("TransformSync (default): exact carry, keeps the grounded state. ControllerMove: collision-checked fallback; try it if a platform pushes the player into walls.")]
        public CarryMode carryMode = CarryMode.TransformSync;
        [Tooltip("When the player walks or jumps off a moving surface, keep its sideways speed as a fading push.")]
        public bool inheritVelocityOnLeave = true;
        [Tooltip("Sideways surface speed (m/s) below which nothing is inherited. TEMP value.")]
        public float inheritMinSpeed = 0.2f;
        [Tooltip("How fast the inherited push fades (1/s). Higher = shorter. TEMP value.")]
        public float inheritDamping = 2f;
        [Tooltip("If the player was moved more than this (m) between frames by something else (respawn, station, restart, get-up), it counts as a teleport: the old surface is forgotten and no speed is inherited. 0 = detection off. TEMP value.")]
        public float teleportDistance = 0.5f;

        // Probe geometry from the spec: a slightly narrower sphere than the capsule, started just above the feet,
        // so walls touching the capsule's sides are never mistaken for ground.
        const float ProbeLift = 0.05f;
        const float ProbeRadiusFactor = 0.9f;
        const float MinCarry = 1e-10f;

        readonly RaycastHit[] hits = new RaycastHit[16];
        ICourseMovingSupport support;
        Component supportComponent;
        Vector3 supportVelocity;
        Vector3 lastLatePosition;
        bool hasLatePosition;
        // Set on a paused frame: the motor's zero-length Move while paused clears controller.isGrounded, so the first
        // frame after a pause must not read "not grounded" as "left the platform".
        bool groundedUnreliable;

        // ---- QA ------------------------------------------------------------------------------------
        /// <summary>True while the player stands on a moving support this frame.</summary>
        public bool Riding { get { return support != null; } }
        /// <summary>The support as a Component (null when not riding, or if it was destroyed).</summary>
        public Component CurrentSupport { get { return supportComponent; } }
        public int CarryFrames { get; private set; }
        public Vector3 LastCarryDelta { get; private set; }
        public float TotalCarriedDistance { get; private set; }
        /// <summary>Times a leave inherited the surface speed.</summary>
        public int Inherits { get; private set; }
        /// <summary>Times an outside move larger than <see cref="teleportDistance"/> was seen.</summary>
        public int TeleportsDetected { get; private set; }
        /// <summary>Velocity of the surface point under the player last frame (m/s).</summary>
        public Vector3 SupportVelocity { get { return supportVelocity; } }

        public void ResetCounters()
        {
            CarryFrames = 0;
            LastCarryDelta = Vector3.zero;
            TotalCarriedDistance = 0f;
            Inherits = 0;
            TeleportsDetected = 0;
        }

        void Reset()
        {
            motor = GetComponent<FirstPersonPlayerMotor>();
            controller = GetComponent<CharacterController>();
        }

        void OnEnable()
        {
            hasLatePosition = false;
            hasUpdatePosition = false;
            groundedUnreliable = false;
            Forget();
        }

        void OnDisable()
        {
            Forget();
        }

        void Update()
        {
            Tick();
            // Remembered so LateUpdate can tell the motor's own movement from a teleport made later this frame.
            updatePosition = transform.position;
            hasUpdatePosition = true;
        }

        void Tick()
        {
            CourseMotionSync.Flush();
            DetectTeleport();

            // Paused (timeScale 0): nothing moves, and the controller's grounded flag is unreliable after a
            // zero-length Move. Keep the current support so a pause never counts as "left the platform".
            if (Time.deltaTime <= 0f)
            {
                groundedUnreliable = true;
                return;
            }
            bool resumeFrame = groundedUnreliable;
            groundedUnreliable = false;

            if (controller == null || !controller.enabled || motor == null || !motor.enabled)
            {
                // Ragdoll / cutscene / disabled player: never inherit, never carry.
                Forget();
                return;
            }

            // isGrounded is the result of the motor's Move last frame. On the first frame after a pause that Move had
            // zero length, so a player who was riding before the pause is re-probed instead (the probe range still
            // rejects a player who is really airborne).
            Component foundComponent = null;
            ICourseMovingSupport found = null;
            // Also re-probe while a support is already held: the controller's grounded flag can drop for a single frame
            // (seen in the Play Mode probes on sideways platforms), and that must not count as leaving the platform.
            // The probe range still ends the ride on a real jump or a step off the edge.
            if (controller.isGrounded || support != null) found = ProbeSupport(out foundComponent);
            if (found != null && !controller.isGrounded && found != support) found = null;   // never start a ride in mid-air

            if (found != null)
            {
                Vector3 delta = found.SupportPointDelta(transform.position);
                if (delta.sqrMagnitude > MinCarry)
                {
                    if (carryMode == CarryMode.TransformSync)
                    {
                        transform.position += delta;
                        // autoSyncTransforms is off: without this the motor's Move would start from the old position.
                        Physics.SyncTransforms();
                    }
                    else
                    {
                        motor.Depenetrate(delta);
                    }
                    CarryFrames++;
                    LastCarryDelta = delta;
                    TotalCarriedDistance += delta.magnitude;
                }
                support = found;
                supportComponent = foundComponent;
                supportVelocity = found.SupportPointVelocity(transform.position);
                return;
            }

            if (support != null && inheritVelocityOnLeave)
            {
                Vector3 h = supportVelocity;
                h.y = 0f;
                if (h.magnitude > inheritMinSpeed)
                {
                    motor.AddImpulse(h, 0f, inheritDamping);
                    Inherits++;
                }
            }
            Forget();
        }

        /// <summary>Upper bound on how fast the motor itself moves the player (slide cap 12 m/s plus margin).</summary>
        const float MaxMotorSpeed = 15f;
        Vector3 updatePosition;
        bool hasUpdatePosition;

        void LateUpdate()
        {
            // While paused the motor cannot move the player, so any jump here is a teleport made after this frame's
            // rider Update (the pause-menu Restart: PauseController.Update -> RestartController.Restart -> motor.Teleport).
            // Without this check the post-teleport position would be recorded below and the teleport never seen.
            if (Time.deltaTime <= 0f) DetectTeleport();
            // A teleport made after this frame's rider Update by a coroutine or a later script (found in the Play Mode
            // probes): the player moved further than the motor could have. Forget the support so no push is inherited
            // at the destination.
            else if (hasUpdatePosition && teleportDistance > 0f)
            {
                float limit = teleportDistance + MaxMotorSpeed * Time.deltaTime;
                if ((transform.position - updatePosition).sqrMagnitude > limit * limit)
                {
                    TeleportsDetected++;
                    Forget();
                }
            }
            // After the motor has moved: anything that moves the player before the next rider Update is not the motor.
            lastLatePosition = transform.position;
            hasLatePosition = true;
        }

        void DetectTeleport()
        {
            if (!hasLatePosition || teleportDistance <= 0f) return;
            if ((transform.position - lastLatePosition).sqrMagnitude > teleportDistance * teleportDistance)
            {
                TeleportsDetected++;
                Forget();
            }
        }

        ICourseMovingSupport ProbeSupport(out Component component)
        {
            component = null;
            float r = controller.radius;
            Vector3 origin = transform.position + Vector3.up * (r + ProbeLift);
            int n = Physics.SphereCastNonAlloc(origin, r * ProbeRadiusFactor, Vector3.down, hits,
                probeDistance + ProbeLift, groundMask, QueryTriggerInteraction.Ignore);

            Collider best = null;
            float bestDistance = float.PositiveInfinity;
            for (int i = 0; i < n; i++)
            {
                var c = hits[i].collider;
                if (c == null || c.transform.IsChildOf(transform)) continue;   // own capsule and ragdoll bodies
                if (hits[i].distance < bestDistance)
                {
                    bestDistance = hits[i].distance;
                    best = c;
                }
            }
            if (best == null) return null;
            var s = best.GetComponentInParent<ICourseMovingSupport>();
            component = s as Component;
            return s;
        }

        void Forget()
        {
            support = null;
            supportComponent = null;
            supportVelocity = Vector3.zero;
        }
    }
}
