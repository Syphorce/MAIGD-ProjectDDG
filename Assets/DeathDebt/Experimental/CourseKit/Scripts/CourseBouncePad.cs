using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt.Experimental.CourseKit
{
    /// <summary>
    /// GP-BOUNCEPAD: launches whatever lands on it along <see cref="localLaunchDirection"/>. One behaviour for every pad.
    /// The collider on this object is a trigger volume just above the pad surface. Each receiver (the player as a whole,
    /// or one loose physics body) is launched once per contact: it must leave the pad (<see cref="separationSeconds"/>)
    /// before it can be launched again, and a cooldown applies on top. The player goes through
    /// <see cref="CourseActor.Launch"/> (motor impulse in control, whole-body velocity change while ragdolled).
    /// </summary>
    [RequireComponent(typeof(Collider))]
    public sealed class CourseBouncePad : CoursePiece
    {
        [Header("Launch - TEMP values")]
        [Tooltip("Launch direction in this object's local space. Up (0,1,0) = straight up from the pad surface.")]
        public Vector3 localLaunchDirection = Vector3.up;
        [Tooltip("Player launch speed (m/s). With the player's gravity of -20, 10 m/s rises about 2.5 m. TEMP value.")]
        public float playerLaunchSpeed = 10f;
        [Tooltip("Loose physics objects (sphere, cubes): their speed along the launch direction is SET to this (m/s), never added. TEMP value.")]
        public float rigidbodyLaunchSpeed = 8f;
        [Tooltip("Ragdolled player: velocity change (m/s) added to the whole body once. TEMP value.")]
        public float ragdollLaunchSpeed = 6f;
        [Tooltip("How fast the sideways part of a player launch fades (1/s). Only matters for a tilted launch direction. TEMP value.")]
        public float horizontalDamping = 1.5f;

        [Header("Repeat protection - TEMP values")]
        [Tooltip("Seconds after a launch before the same receiver can be launched again.")]
        public float cooldownSeconds = 0.25f;
        [Tooltip("True: a receiver must leave the pad before it can be launched again (no launch every physics step while standing on it).")]
        public bool requireSeparation = true;
        [Tooltip("Seconds without contact that count as having left the pad.")]
        public float separationSeconds = 0.08f;
        [Tooltip("Ignore a receiver already moving along the launch direction faster than this (m/s), e.g. still rising through the trigger.")]
        public float maxApproachUpSpeed = 0.5f;

        [Header("Who is launched")]
        [Tooltip("Launch the player while in control (motor impulse at playerLaunchSpeed).")]
        public bool affectPlayer = true;
        [Tooltip("Launch loose physics objects (sphere, tumbling cubes). Carried or lost carryables are never launched.")]
        public bool affectRigidbodies = true;
        [Tooltip("Launch the player's body while it is ragdolled (one velocity change of ragdollLaunchSpeed to the whole body).")]
        public bool affectRagdoll = true;

        [Header("Footprint (optional)")]
        [Tooltip("Half-width (m) of an elliptical footprint along local X, centred on this object's pivot. 0 (with Z also 0) = the whole trigger counts. Lets a box trigger stand in for a round pad.")]
        public float footprintRadiusX;
        [Tooltip("Half-depth (m) of the elliptical footprint along local Z. Both radii must be above 0 to use the footprint.")]
        public float footprintRadiusZ;

        // Records for receivers not seen for this long are dropped (any later contact starts fresh, armed).
        const float RecordLifetime = 5f;
        const float PruneInterval = 1f;
        const float GizmoArrowLength = 1.5f;

        sealed class Record
        {
            public float lastSeen = float.NegativeInfinity;
            public float lastLaunch = float.NegativeInfinity;
            public bool armed;
            public bool suppressionCounted;
        }

        readonly Dictionary<Object, Record> records = new Dictionary<Object, Record>();
        readonly List<Object> pruneBuffer = new List<Object>();
        float nextPrune;

        // ---- QA ------------------------------------------------------------------------------------
        public int PlayerLaunches { get; private set; }
        public int RagdollLaunches { get; private set; }
        public int RigidbodyLaunches { get; private set; }
        /// <summary>Contacts that were ready to launch but refused (cooldown or already moving up). Counted once per contact.</summary>
        public int SuppressedLaunches { get; private set; }
        /// <summary>Receivers currently remembered.</summary>
        public int TrackedReceivers { get { return records.Count; } }

        /// <summary>Unit launch direction in world space.</summary>
        public Vector3 LaunchDirectionWorld
        {
            get
            {
                Vector3 d = transform.TransformDirection(localLaunchDirection);
                return d.sqrMagnitude > 1e-8f ? d.normalized : transform.up;
            }
        }

        void OnTriggerEnter(Collider other)
        {
            Consider(other);
        }

        void OnTriggerStay(Collider other)
        {
            Consider(other);
        }

        void Consider(Collider other)
        {
            // Trigger messages also reach disabled behaviours.
            if (!enabled || other == null) return;

            // One key per character: the capsule and every ragdoll body share the CourseActor, so a character
            // is launched once per contact, never once per body part.
            Object key;
            var actor = CourseActor.Find(other);
            Rigidbody body = null;
            if (actor != null)
            {
                if (actor.IsDown ? !affectRagdoll : !affectPlayer) return;
                key = actor;
            }
            else
            {
                if (!affectRigidbodies) return;
                body = other.attachedRigidbody;
                if (body == null || body.isKinematic) return;
                var carryable = other.GetComponentInParent<ICourseCarryable>();
                if (carryable != null && (carryable.IsCarried || carryable.IsLost)) return;
                key = body;
            }

            bool playerInControl = actor != null && !actor.IsDown;
            if (!InFootprint(playerInControl ? actor.Position : other.bounds.center)) return;

            float now = Time.time;
            Record r;
            if (!records.TryGetValue(key, out r))
            {
                r = new Record();
                records.Add(key, r);
            }
            bool newContact = now - r.lastSeen > separationSeconds;
            if (!requireSeparation || newContact) r.armed = true;
            // The suppression flag belongs to the contact, not to the arming: with requireSeparation off the receiver is
            // re-armed every step, and resetting here would count one suppression per physics step of the cooldown.
            if (newContact) r.suppressionCounted = false;
            r.lastSeen = now;

            // Stays armed while paused for the countdown, so a receiver already on the pad is launched at GO.
            if (!PieceActive || !r.armed) return;

            Vector3 dir = LaunchDirectionWorld;
            Vector3 velocity;
            if (actor == null) velocity = body.linearVelocity;
            else if (actor.IsDown && other.attachedRigidbody != null) velocity = other.attachedRigidbody.linearVelocity;
            else velocity = actor.Velocity;

            if (now - r.lastLaunch < cooldownSeconds || Vector3.Dot(velocity, dir) > maxApproachUpSpeed)
            {
                // Still armed: a receiver that slows down while in contact is launched then.
                if (!r.suppressionCounted)
                {
                    r.suppressionCounted = true;
                    SuppressedLaunches++;
                }
                return;
            }

            r.armed = false;
            r.lastLaunch = now;

            if (actor != null)
            {
                if (actor.IsDown)
                {
                    actor.Launch(dir * ragdollLaunchSpeed, 0f);
                    RagdollLaunches++;
                }
                else
                {
                    actor.Launch(dir * playerLaunchSpeed, horizontalDamping);
                    PlayerLaunches++;
                }
                return;
            }

            // Set (not add) the speed along the launch direction, so repeated contacts cannot stack.
            Vector3 v = body.linearVelocity;
            v += dir * (rigidbodyLaunchSpeed - Vector3.Dot(v, dir));
            body.linearVelocity = v;
            RigidbodyLaunches++;
        }

        bool InFootprint(Vector3 worldPoint)
        {
            if (footprintRadiusX <= 0f || footprintRadiusZ <= 0f) return true;
            // Metres along the pad's local X/Z (direction only, so object scale does not change the footprint).
            Vector3 d = worldPoint - transform.position;
            float x = Vector3.Dot(d, transform.right) / footprintRadiusX;
            float z = Vector3.Dot(d, transform.forward) / footprintRadiusZ;
            return x * x + z * z <= 1f;
        }

        void FixedUpdate()
        {
            float now = Time.time;
            if (now < nextPrune) return;
            nextPrune = now + PruneInterval;
            pruneBuffer.Clear();
            foreach (var pair in records)
                if (pair.Key == null || now - pair.Value.lastSeen > RecordLifetime) pruneBuffer.Add(pair.Key);
            for (int i = 0; i < pruneBuffer.Count; i++) records.Remove(pruneBuffer[i]);
        }

        protected override void OnCourseReset(CourseResetScope scope)
        {
            records.Clear();
            nextPrune = 0f;
            if (scope == CourseResetScope.FullRestart)
            {
                PlayerLaunches = 0;
                RagdollLaunches = 0;
                RigidbodyLaunches = 0;
                SuppressedLaunches = 0;
            }
        }

        // ---- Authoring -----------------------------------------------------------------------------
        public override string ValidateConfiguration()
        {
            // Any trigger on this object counts: a pad may also carry a solid collider, and GetComponent<Collider>()
            // would return whichever one comes first.
            bool hasTrigger = false;
            foreach (var c in GetComponents<Collider>())
                if (c != null && c.isTrigger) { hasTrigger = true; break; }
            if (!hasTrigger) return "bounce pad collider must be a trigger";
            if (localLaunchDirection.sqrMagnitude < 1e-8f) return "bounce pad launch direction is zero";
            if (affectPlayer && playerLaunchSpeed <= 0f) return "bounce pad playerLaunchSpeed must be above 0";
            if (affectRigidbodies && rigidbodyLaunchSpeed <= 0f) return "bounce pad rigidbodyLaunchSpeed must be above 0";
            if (affectRagdoll && ragdollLaunchSpeed <= 0f) return "bounce pad ragdollLaunchSpeed must be above 0";
            return null;
        }

        void OnDrawGizmosSelected()
        {
            Vector3 origin = transform.position;
            Vector3 dir = LaunchDirectionWorld;
            Vector3 tip = origin + dir * GizmoArrowLength;
            Gizmos.color = new Color(0.3f, 1f, 0.4f, 0.9f);
            Gizmos.DrawLine(origin, tip);
            Vector3 side = Vector3.Cross(dir, Mathf.Abs(dir.y) > 0.9f ? transform.right : Vector3.up).normalized;
            Gizmos.DrawLine(tip, tip - dir * 0.3f + side * 0.2f);
            Gizmos.DrawLine(tip, tip - dir * 0.3f - side * 0.2f);

            if (footprintRadiusX <= 0f || footprintRadiusZ <= 0f) return;
            const int segments = 32;
            Vector3 prev = origin + transform.right * footprintRadiusX;
            for (int i = 1; i <= segments; i++)
            {
                float a = i * Mathf.PI * 2f / segments;
                Vector3 p = origin + transform.right * (Mathf.Cos(a) * footprintRadiusX) + transform.forward * (Mathf.Sin(a) * footprintRadiusZ);
                Gizmos.DrawLine(prev, p);
                prev = p;
            }
        }
    }
}
