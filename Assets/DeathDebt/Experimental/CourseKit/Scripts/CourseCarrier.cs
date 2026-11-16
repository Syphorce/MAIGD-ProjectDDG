using UnityEngine;

namespace DeathDebt.Experimental.CourseKit
{
    /// <summary>
    /// The player's carry ability (lives on the Player object, next to the CharacterController, so
    /// OnControllerColliderHit reaches it). Interact picks up the nearest <see cref="CourseCarryable"/> and sits it on
    /// the head; Interact again drops it in front. Walking into a pushable sphere rolls it. Hits and falls release it
    /// through <see cref="ForceDrop"/>, which CourseActor and CourseRun call.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CourseCarrier : MonoBehaviour, ICourseCarrier
    {
        [Header("Scene references (empty = taken from this object)")]
        [Tooltip("The player's CourseActor (hit/down/lock state). Empty = the one on this object.")]
        public CourseActor actor;
        [Tooltip("The player's motor (velocity, input lock, knockdown). Empty = the one on this object.")]
        public FirstPersonPlayerMotor motor;
        [Tooltip("Empty = the motor's InputRouter.")]
        public InputRouter input;
        [Tooltip("The player's CharacterController. Must be on THIS object, or push mode never fires. Empty = the one on this object.")]
        public CharacterController controller;

        [Header("Carry - TEMP values")]
        [Tooltip("How close (m) the sphere's centre must be to the middle of the player's capsule to pick it up. Safe 1-3.")]
        public float pickupRange = 2f;
        [Tooltip("True: a wall between the player and the sphere blocks the pick-up.")]
        public bool requireLineOfSight = true;
        [Tooltip("Gap (m) between the top of the capsule and the carried sphere. Safe 0-0.3.")]
        public float headGap = 0.05f;
        [Tooltip("Forward speed (m/s) added to a sphere the player drops, on top of the player's horizontal speed. Safe 0-4.")]
        public float dropForwardSpeed = 1.5f;
        [Tooltip("Height of the drop point as a fraction of the current capsule height, so crouch and slide drop lower. Safe 0.4-0.9.")]
        public float dropHeightFraction = 0.6f;
        [Tooltip("Clear gap (m) between the capsule and the dropped sphere in front of the player. Safe 0-0.3.")]
        public float dropFrontGap = 0.1f;
        [Tooltip("Upward speed (m/s) given to a sphere knocked off by a hit or a fall. Safe 0-4.")]
        public float forcedDropUpSpeed = 1.5f;
        [Tooltip("Share of the player's velocity a knocked-off sphere keeps. Safe 0-1.")]
        public float forcedDropInheritFactor = 0.5f;

        [Header("Push mode - TEMP values")]
        [Tooltip("Slowest roll speed (m/s) a push gives the sphere, even when the player is barely moving. Safe 0.5-4.")]
        public float pushMinSpeed = 1.5f;
        [Tooltip("Sphere speed = player speed x this. 1 = the sphere rolls as fast as the player moves. Safe 0.5-1.5.")]
        public float pushSpeedFactor = 1f;
        [Tooltip("A contact whose move direction points down more than this (y, -1..0) is standing on the sphere, not pushing it.")]
        public float standOnThreshold = -0.3f;

        [Header("HUD prompts (plain ASCII)")]
        [Tooltip("Shown when a sphere is in pick-up range. Plain ASCII only (HUD font).")]
        public string pickUpPrompt = "E / X button: pick up the sphere";
        [Tooltip("Shown while carrying. Plain ASCII only (HUD font).")]
        public string dropPrompt = "E / X button: drop the sphere";
        [Tooltip("Seconds between pick-up range checks for the prompt (TEMP). Safe 0.05-0.5.")]
        public float promptRefreshSeconds = 0.1f;

        CourseCarryable carried;
        Transform anchor;
        readonly Collider[] queryBuffer = new Collider[64];
        readonly RaycastHit[] castBuffer = new RaycastHit[16];
        float promptCheckedAt = float.NegativeInfinity;
        bool carryableInRange;
        Rigidbody lastPushedBody;
        int lastPushFrame = -2;   // "not last frame" without the overflow int.MinValue would cause
        bool warnedSetup;

        // ---- QA ------------------------------------------------------------------------------------
        public int Pickups { get; private set; }
        /// <summary>Player-initiated drops.</summary>
        public int Drops { get; private set; }
        /// <summary>Drops caused by a hit, a fall or the carrier being disabled.</summary>
        public int ForcedDrops { get; private set; }
        /// <summary>Push contacts; a continuous push counts once.</summary>
        public int Pushes { get; private set; }
        public string LastForcedDropReason { get; private set; }
        public CourseCarryable CarriedObject { get { return IsCarrying ? carried : null; } }
        /// <summary>The runtime head anchor. Created in Awake/OnEnable; null before that (a QA read never creates objects).</summary>
        public Transform Anchor { get { return anchor; } }

        public void ResetCounters()
        {
            Pickups = Drops = ForcedDrops = Pushes = 0;
            LastForcedDropReason = null;
        }

        // ---- ICourseCarrier ------------------------------------------------------------------------
        /// <summary>Asks the sphere, so a reset or loss handled elsewhere is never reported as still carried.</summary>
        public bool IsCarrying
        {
            get { return carried != null && anchor != null && carried.IsCarried && carried.CarryAnchor == anchor; }
        }

        public ICourseCarryable Carried { get { return IsCarrying ? carried : null; } }

        public string InteractPrompt
        {
            get
            {
                if (!CanInteract()) return null;
                if (IsCarrying) return dropPrompt;
                if (Time.time - promptCheckedAt >= promptRefreshSeconds)
                {
                    promptCheckedAt = Time.time;
                    carryableInRange = FindNearest() != null;
                }
                return carryableInRange ? pickUpPrompt : null;
            }
        }

        /// <summary>Release now (hit, fall). Velocity = part of the player's + <paramref name="addVelocity"/> + a small hop. No-op when empty-handed.</summary>
        public void ForceDrop(Vector3 addVelocity, string reason)
        {
            if (!IsCarrying) { carried = null; return; }
            var c = carried;
            carried = null;
            Vector3 inherited = motor != null ? motor.Velocity * forcedDropInheritFactor : Vector3.zero;
            c.EndCarry(anchor.position, inherited + addVelocity + Vector3.up * forcedDropUpSpeed, controller);
            ForcedDrops++;
            LastForcedDropReason = reason;
        }

        // ---- Lifecycle -----------------------------------------------------------------------------
        void Reset()
        {
            FillReferences();
        }

        void Awake()
        {
            FillReferences();
            EnsureAnchor();
        }

        void OnEnable()
        {
            EnsureAnchor();
            if (actor != null) actor.Carrier = this;
            if (warnedSetup) return;
            if (actor == null || input == null || controller == null)
            {
                warnedSetup = true;
                Debug.LogWarning("[CourseCarrier] " + name + ": missing CourseActor, InputRouter or CharacterController; carrying is disabled.", this);
            }
            else if (controller.gameObject != gameObject)
            {
                warnedSetup = true;
                Debug.LogWarning("[CourseCarrier] " + name + ": must sit on the CharacterController's object, otherwise push mode never fires.", this);
            }
        }

        void OnDisable()
        {
            // Reparenting is illegal while the hierarchy itself is being deactivated; then the sphere simply goes
            // inactive with the player and is still carried when it comes back. During a scene unload / Play Mode exit
            // (scene no longer loaded) the sphere's home parent may already be destroyed, so do not reparent either.
            if (gameObject.activeInHierarchy && gameObject.scene.isLoaded && IsCarrying) ForceDrop(Vector3.zero, "carrier disabled");
            if (actor != null && ReferenceEquals(actor.Carrier, this)) actor.Carrier = null;
        }

        void FillReferences()
        {
            if (motor == null) motor = GetComponent<FirstPersonPlayerMotor>();
            if (controller == null) controller = GetComponent<CharacterController>();
            if (actor == null) actor = GetComponent<CourseActor>();
            if (input == null && motor != null) input = motor.input;
        }

        void EnsureAnchor()
        {
            if (anchor != null) return;
            anchor = new GameObject("CarryAnchor").transform;
            anchor.SetParent(transform, false);
        }

        void Update()
        {
            if (carried != null && !IsCarrying) carried = null;   // reset or lost elsewhere
            if (input == null || input.Interact == null || !input.Interact.WasPressedThisFrame()) return;
            Interact();
        }

        /// <summary>
        /// Exactly what the interact control does: drop if carrying, otherwise pick up the nearest sphere in range.
        /// Returns true if something happened. Public so tests and scripted probes can use it without a key press.
        /// </summary>
        public bool Interact()
        {
            if (carried != null && !IsCarrying) carried = null;
            if (!CanInteract()) return false;
            if (IsCarrying) { Drop(); return true; }
            return TryPickUp();
        }

        void LateUpdate()
        {
            if (carried != null && !IsCarrying) carried = null;
            // After the motor's Update, so a crouch or slide this frame already lowers the sphere.
            if (IsCarrying) PlaceAnchor(carried.radius);
        }

        bool CanInteract()
        {
            if (input == null || input.CurrentMode != InputRouter.Mode.Gameplay) return false;
            if (controller == null || !controller.enabled) return false;
            if (actor != null && (actor.IsDown || actor.MovementLocked)) return false;
            if (motor != null && (!motor.enabled || !motor.InputEnabled || motor.IsKnockedDown)) return false;
            return true;
        }

        // ---- Pick up / drop ------------------------------------------------------------------------
        bool TryPickUp()
        {
            var target = FindNearest();
            if (target == null) return false;
            PlaceAnchor(target.radius);
            if (!target.BeginCarry(anchor)) return false;
            carried = target;
            Pickups++;
            return true;
        }

        CourseCarryable FindNearest()
        {
            if (controller == null) return null;
            Vector3 centre = CapsuleCentre();
            int n = Physics.OverlapSphereNonAlloc(centre, pickupRange, queryBuffer, ~0, QueryTriggerInteraction.Ignore);
            CourseCarryable best = null;
            float bestSqr = pickupRange * pickupRange;
            for (int i = 0; i < n; i++)
            {
                var col = queryBuffer[i];
                if (col == null) continue;
                var candidate = col.GetComponentInParent<CourseCarryable>();
                if (candidate == null || candidate == best || candidate.IsLost || candidate.IsCarried) continue;
                float d = (candidate.Position - centre).sqrMagnitude;
                if (d > bestSqr) continue;
                if (requireLineOfSight && !ClearLine(centre, candidate)) continue;
                bestSqr = d;
                best = candidate;
            }
            return best;
        }

        bool ClearLine(Vector3 from, CourseCarryable target)
        {
            Vector3 delta = target.Position - from;
            float len = delta.magnitude;
            if (len < 1e-4f) return true;
            int n = Physics.RaycastNonAlloc(from, delta / len, castBuffer, len, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var c = castBuffer[i].collider;
                if (c == null || IsOwn(c) || c.transform.IsChildOf(target.transform)) continue;
                return false;
            }
            return true;
        }

        void Drop()
        {
            var c = carried;
            carried = null;
            Vector3 velocity = Flat(motor != null ? motor.Velocity : controller.velocity) + transform.forward * dropForwardSpeed;
            Vector3 point;
            if (TryFrontDropPoint(c.radius, out point)) c.EndCarry(point, velocity, null);
            // Boxed in: release from the head. The anchor sits headGap above the capsule, so the CC ignore is usually lifted
            // on the next physics step (no overlap) and the sphere lands on / rolls off the head rather than falling through.
            else c.EndCarry(anchor.position, velocity, controller);
            Drops++;
        }

        /// <summary>A point in front at chest height that the sphere can reach without passing through anything.</summary>
        bool TryFrontDropPoint(float sphereRadius, out Vector3 point)
        {
            float height = Mathf.Max(controller.height * dropHeightFraction, sphereRadius);
            Vector3 origin = transform.position + Vector3.up * height;
            Vector3 forward = Flat(transform.forward);
            if (forward.sqrMagnitude < 1e-6f) forward = Vector3.forward;
            forward.Normalize();
            float distance = controller.radius + sphereRadius + dropFrontGap;
            point = origin + forward * distance;

            // The sweep stops a drop through a thin wall; the overlap catches anything sitting at the drop point.
            int n = Physics.SphereCastNonAlloc(origin, sphereRadius, forward, castBuffer, distance, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++) if (!IsOwn(castBuffer[i].collider)) return false;
            n = Physics.OverlapSphereNonAlloc(point, sphereRadius, queryBuffer, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++) if (!IsOwn(queryBuffer[i])) return false;
            return true;
        }

        // ---- Push mode -----------------------------------------------------------------------------
        void OnControllerColliderHit(ControllerColliderHit hit)
        {
            if (hit.collider == null || hit.moveDirection.y < standOnThreshold) return;
            var rb = hit.collider.attachedRigidbody;
            if (rb == null || rb.isKinematic) return;
            var c = rb.GetComponent<CourseCarryable>();
            if (c == null || !c.pushable || c.IsCarried || c.IsLost) return;
            Vector3 dir = Flat(hit.moveDirection);
            if (dir.sqrMagnitude < 1e-6f) return;
            dir.Normalize();

            float playerSpeed = Flat(motor != null ? motor.Velocity : controller.velocity).magnitude;
            // Capped at the sphere's release speed so a sprinting push cannot fire it off the course.
            float speed = Mathf.Min(Mathf.Max(pushMinSpeed, playerSpeed) * pushSpeedFactor, c.maxReleaseSpeed);
            // Set, not add: repeated contacts every frame cannot stack into a launch.
            rb.linearVelocity = dir * speed + Vector3.up * rb.linearVelocity.y;
            c.NotifyPushed();

            if (rb != lastPushedBody || Time.frameCount - lastPushFrame > 1) Pushes++;
            lastPushedBody = rb;
            lastPushFrame = Time.frameCount;
        }

        // ---- Helpers -------------------------------------------------------------------------------
        void PlaceAnchor(float sphereRadius)
        {
            if (anchor == null || controller == null) return;
            Vector3 c = controller.center;
            float top = c.y + controller.height * 0.5f;
            anchor.localPosition = new Vector3(c.x, top + sphereRadius + headGap, c.z);
            anchor.localRotation = Quaternion.identity;
        }

        Vector3 CapsuleCentre()
        {
            return transform.TransformPoint(controller.center);
        }

        bool IsOwn(Collider c)
        {
            return c != null && c.transform.IsChildOf(transform);
        }

        static Vector3 Flat(Vector3 v)
        {
            v.y = 0f;
            return v;
        }

        void OnDrawGizmosSelected()
        {
            var cc = controller != null ? controller : GetComponent<CharacterController>();
            if (cc == null) return;
            Gizmos.color = new Color(1f, 0.85f, 0.2f, 0.6f);
            Gizmos.DrawWireSphere(transform.TransformPoint(cc.center), pickupRange);
        }
    }
}
