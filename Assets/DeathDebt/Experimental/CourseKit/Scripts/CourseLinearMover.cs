using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt.Experimental.CourseKit
{
    /// <summary>
    /// GP-MOVER-LINEAR: a platform or obstacle that slides back and forth along one axis.
    /// Frame-synced: the pose is set in Update (order -60) from <see cref="CourseMotion.LinearOffset"/> at
    /// <see cref="CoursePiece.PieceTime"/>, so the player, who also moves in Update, never sees a one-physics-step lag
    /// and the pose depends only on the course clock (exact phase after any reset). The player is carried by
    /// <see cref="CourseGroundRider"/>; loose physics objects resting on top are carried here (<see cref="carryRigidbodies"/>).
    /// </summary>
    [DefaultExecutionOrder(-60)]
    [RequireComponent(typeof(Rigidbody))]
    public sealed class CourseLinearMover : CoursePiece, ICourseMovingSupport
    {
        public enum MoveAxis { X, Y, Z }
        public enum AxisSpace { Local, World }

        [Header("Path - TEMP values")]
        [Tooltip("Axis of travel.")]
        public MoveAxis axis = MoveAxis.Y;
        [Tooltip("Local: this object's own axis as placed in the scene. World: the global axis.")]
        public AxisSpace space = AxisSpace.Local;
        [Tooltip("Metres the piece travels either side of the centre of travel (total travel = 2 x amplitude). TEMP value.")]
        public float amplitude = 1f;
        [Tooltip("Seconds for one full there-and-back cycle. Must be above 0. TEMP value.")]
        public float period = 6f;
        [Tooltip("Where in the cycle the piece is when the course clock is 0 (0..1). Give neighbouring movers different phases so they are out of step.")]
        [Range(0f, 1f)] public float phase01;
        [Tooltip("Metres to shift the centre of travel along the axis. bias = amplitude makes the placed position the lowest/first end of the travel.")]
        public float bias;
        [Tooltip("Run the cycle the other way round (mirror about the centre of travel).")]
        public bool reverse;

        [Header("Loose physics objects")]
        [Tooltip("Carry loose physics objects resting on top (the sphere, cubes, a ragdoll) sideways with the platform. Up/down motion is left to normal physics contact.")]
        public bool carryRigidbodies = true;

        // A contact counts as "resting on top" when its normal is this close to vertical (cos of ~45 degrees).
        const float RestingNormalMinY = 0.7f;
        const float MinFrameMove = 1e-10f;

        readonly List<Rigidbody> carried = new List<Rigidbody>();
        bool captured;
        Vector3 homePosition;
        Vector3 axisWorld = Vector3.up;
        Vector3 frameDelta;
        int frameDeltaFrame = -1;
        Vector3 lastFixedPosition;

        // ---- QA ------------------------------------------------------------------------------------
        /// <summary>World position captured at start (offset 0 along the axis). In Edit Mode: the current position.</summary>
        public Vector3 HomePosition { get { return captured ? homePosition : transform.position; } }
        /// <summary>Unit travel axis in world space, captured at start. In Edit Mode: from the current rotation.</summary>
        public Vector3 AxisWorld { get { return captured ? axisWorld : ComputeAxisWorld(); } }
        /// <summary>Current offset from <see cref="HomePosition"/> along <see cref="AxisWorld"/>, in metres.</summary>
        public float CurrentOffset { get; private set; }
        /// <summary>How far the piece moved during the current frame. Zero while inactive and on a reset.</summary>
        public Vector3 FrameDelta { get { return frameDelta; } }
        /// <summary>Peak speed along the axis, m/s.</summary>
        public float MaxSpeed { get { return CourseMotion.MaxLinearSpeed(amplitude, period); } }
        /// <summary>Loose bodies moved sideways since the last full restart (one count per body per physics step).</summary>
        public int CarriedBodySteps { get; private set; }

        void Awake()
        {
            EnsureCaptured();
        }

        /// <summary>
        /// Captures the home pose once. Also called from reset and Update because CourseRun resets pieces that may
        /// still be inactive (their Awake has not run yet); without this they would be snapped to the world origin.
        /// </summary>
        void EnsureCaptured()
        {
            if (captured) return;
            captured = true;
            var rb = GetComponent<Rigidbody>();
            if (rb != null)
            {
                rb.isKinematic = true;
                rb.useGravity = false;
                rb.interpolation = RigidbodyInterpolation.None;
            }
            homePosition = transform.position;
            axisWorld = ComputeAxisWorld();
            lastFixedPosition = transform.position;
        }

        Vector3 ComputeAxisWorld()
        {
            Vector3 unit = axis == MoveAxis.X ? Vector3.right : axis == MoveAxis.Z ? Vector3.forward : Vector3.up;
            return space == AxisSpace.Local ? transform.TransformDirection(unit) : unit;
        }

        float OffsetAt(float time)
        {
            return CourseMotion.LinearOffset(time, amplitude, period, phase01, bias, reverse);
        }

        void Update()
        {
            EnsureCaptured();
            if (!PieceActive)
            {
                frameDelta = Vector3.zero;
                return;
            }

            CurrentOffset = OffsetAt(PieceTime);
            Vector3 target = homePosition + axisWorld * CurrentOffset;
            // Measured from where the piece actually is, so a reset snap earlier this frame is never passed on to a rider.
            frameDelta = target - transform.position;
            frameDeltaFrame = Time.frameCount;
            if (frameDelta.sqrMagnitude > MinFrameMove)
            {
                transform.position = target;
                CourseMotionSync.MarkDirty();
            }
        }

        void FixedUpdate()
        {
            Vector3 now = transform.position;
            Vector3 movedFull = now - lastFixedPosition;
            Vector3 moved = movedFull;
            moved.y = 0f;
            lastFixedPosition = now;

            // Any motion (vertical included) keeps resting bodies awake: moving a kinematic body by its transform does
            // not wake what rests on it, and a sleeping body stops reporting contacts, so it would be left behind (or
            // be passed through by a vertical mover). Only the horizontal part is added to the body's position.
            if (carryRigidbodies && movedFull.sqrMagnitude > MinFrameMove)
            {
                bool shift = moved.sqrMagnitude > MinFrameMove;
                for (int i = 0; i < carried.Count; i++)
                {
                    var body = carried[i];
                    if (body == null || body.isKinematic) continue;
                    if (shift)
                    {
                        body.position += moved;
                        CarriedBodySteps++;
                    }
                    body.WakeUp();
                }
            }
            carried.Clear();
        }

        void OnCollisionStay(Collision collision)
        {
            // Collision messages also reach disabled behaviours.
            if (!carryRigidbodies || !enabled) return;
            var body = collision.rigidbody;
            if (body == null || body.isKinematic || carried.Contains(body)) return;
            if (RestsOnTop(collision, body)) carried.Add(body);
        }

        static bool RestsOnTop(Collision collision, Rigidbody body)
        {
            // Sign-agnostic normal test plus "centre of mass above the contact", so it holds whichever way
            // Unity orients the normal for this callback.
            float comY = body.worldCenterOfMass.y;
            int n = collision.contactCount;
            for (int i = 0; i < n; i++)
            {
                var c = collision.GetContact(i);
                if (Mathf.Abs(c.normal.y) >= RestingNormalMinY && comY > c.point.y) return true;
            }
            return false;
        }

        void OnDisable()
        {
            frameDelta = Vector3.zero;
            carried.Clear();
        }

        protected override void OnCourseReset(CourseResetScope scope)
        {
            EnsureCaptured();
            CurrentOffset = OffsetAt(0f);
            transform.position = homePosition + axisWorld * CurrentOffset;
            frameDelta = Vector3.zero;
            lastFixedPosition = transform.position;
            carried.Clear();
            if (scope == CourseResetScope.FullRestart) CarriedBodySteps = 0;
            CourseMotionSync.MarkDirty();
        }

        // ---- ICourseMovingSupport ------------------------------------------------------------------
        public Vector3 SupportPointDelta(Vector3 worldPoint)
        {
            // Only this frame's motion: a disabled or not-yet-updated piece must never repeat an old delta.
            return frameDeltaFrame == Time.frameCount ? frameDelta : Vector3.zero;
        }

        public Vector3 SupportPointVelocity(Vector3 worldPoint)
        {
            if (!PieceActive || !isActiveAndEnabled) return Vector3.zero;
            EnsureCaptured();
            return axisWorld * CourseMotion.LinearVelocity(PieceTime, amplitude, period, phase01, reverse);
        }

        // ---- Authoring -----------------------------------------------------------------------------
        public override string ValidateConfiguration()
        {
            if (period <= 0f) return "linear mover period must be above 0";
            if (Mathf.Approximately(amplitude, 0f)) return "linear mover amplitude is 0 (it would not move)";
            if (!HasSolidCollider()) return "linear mover has no non-trigger collider on itself or its children";
            return null;
        }

        bool HasSolidCollider()
        {
            foreach (var c in GetComponentsInChildren<Collider>(true))
                if (c != null && !c.isTrigger) return true;
            return false;
        }

        void OnDrawGizmosSelected()
        {
            // In Edit Mode the current transform is the home pose; in Play Mode use the captured one.
            Vector3 home = HomePosition;
            Vector3 dir = AxisWorld;
            float a = Mathf.Abs(amplitude);
            Vector3 low = home + dir * (bias - a);
            Vector3 high = home + dir * (bias + a);

            Gizmos.color = new Color(0.2f, 0.75f, 1f, 0.9f);
            Gizmos.DrawLine(low, high);

            bool any = false;
            var bounds = new Bounds();
            foreach (var c in GetComponentsInChildren<Collider>())
            {
                if (c == null || c.isTrigger || !c.enabled) continue;
                var b = c.bounds;
                if (b.size == Vector3.zero) continue;
                if (!any) { bounds = b; any = true; }
                else bounds.Encapsulate(b);
            }
            if (!any) return;
            Vector3 rel = bounds.center - transform.position;
            Gizmos.DrawWireCube(low + rel, bounds.size);
            Gizmos.DrawWireCube(high + rel, bounds.size);
        }
    }
}
