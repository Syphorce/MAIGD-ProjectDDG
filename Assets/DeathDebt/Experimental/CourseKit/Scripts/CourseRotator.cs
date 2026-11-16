using UnityEngine;

namespace DeathDebt.Experimental.CourseKit
{
    /// <summary>
    /// GP-ROTATOR: spins at a constant speed about one local axis (sweeper arms, turntables, rotating hubs).
    /// Frame-synced like <see cref="CourseLinearMover"/>: the angle is a closed-form function of
    /// <see cref="CoursePiece.PieceTime"/> (<see cref="CourseMotion.RotatorAngle"/>), set in Update at order -60.
    /// A player standing on it is carried round by <see cref="CourseGroundRider"/> (position only; the player's
    /// facing is owned by the motor and is not turned).
    /// </summary>
    [DefaultExecutionOrder(-60)]
    [RequireComponent(typeof(Rigidbody))]
    public sealed class CourseRotator : CoursePiece, ICourseMovingSupport
    {
        [Header("Spin - TEMP values")]
        [Tooltip("Rotation speed in degrees per second. TEMP value.")]
        public float degreesPerSecond = 60f;
        [Tooltip("True: clockwise seen from above (from the tip of the axis looking down it). False: counter-clockwise.")]
        public bool clockwise = true;
        [Tooltip("Starting angle in degrees when the course clock is 0. Use it to put several rotators out of step.")]
        public float phaseDegrees;
        [Tooltip("Spin axis in this object's local space. Up (0,1,0) = a turntable / sweeper.")]
        public Vector3 localAxis = Vector3.up;

        const float GizmoFallbackRadius = 1.5f;
        const float GizmoArcDegrees = 270f;
        const int GizmoArcSegments = 27;

        bool captured;
        Quaternion homeLocalRotation = Quaternion.identity;
        Quaternion frameRotation = Quaternion.identity;
        int frameRotationFrame = -1;

        // ---- QA ------------------------------------------------------------------------------------
        /// <summary>Current angle about the axis in degrees, in [0, 360).</summary>
        public float CurrentAngle { get; private set; }
        /// <summary>Positive = clockwise seen from above (positive about the axis in Unity's convention).</summary>
        public float SignedDegreesPerSecond { get { return degreesPerSecond * (clockwise ? 1f : -1f); } }
        /// <summary>Local rotation captured at start. In Edit Mode: the current local rotation.</summary>
        public Quaternion HomeLocalRotation { get { return captured ? homeLocalRotation : transform.localRotation; } }

        Vector3 AxisLocal
        {
            get { return localAxis.sqrMagnitude > 1e-8f ? localAxis.normalized : Vector3.up; }
        }

        void Awake()
        {
            EnsureCaptured();
        }

        /// <summary>Captures the home rotation once (also from reset, which can reach a piece whose Awake has not run).</summary>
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
            homeLocalRotation = transform.localRotation;
        }

        Quaternion PoseAt(float angle)
        {
            return homeLocalRotation * Quaternion.AngleAxis(angle, AxisLocal);
        }

        void Update()
        {
            EnsureCaptured();
            if (!PieceActive)
            {
                frameRotation = Quaternion.identity;
                return;
            }

            // "Previous" is read from the live transform, so a reset snap earlier this frame never reaches a rider.
            Quaternion previous = transform.rotation;
            CurrentAngle = CourseMotion.RotatorAngle(PieceTime, degreesPerSecond, phaseDegrees, clockwise);
            transform.localRotation = PoseAt(CurrentAngle);
            frameRotation = transform.rotation * Quaternion.Inverse(previous);
            frameRotationFrame = Time.frameCount;
            CourseMotionSync.MarkDirty();
        }

        void OnDisable()
        {
            frameRotation = Quaternion.identity;
        }

        protected override void OnCourseReset(CourseResetScope scope)
        {
            EnsureCaptured();
            CurrentAngle = CourseMotion.RotatorAngle(0f, degreesPerSecond, phaseDegrees, clockwise);
            transform.localRotation = PoseAt(CurrentAngle);
            frameRotation = Quaternion.identity;
            CourseMotionSync.MarkDirty();
        }

        // ---- ICourseMovingSupport ------------------------------------------------------------------
        public Vector3 SupportPointDelta(Vector3 worldPoint)
        {
            if (frameRotationFrame != Time.frameCount) return Vector3.zero;
            Vector3 pivot = transform.position;
            Vector3 arm = worldPoint - pivot;
            return frameRotation * arm - arm;
        }

        public Vector3 SupportPointVelocity(Vector3 worldPoint)
        {
            if (!PieceActive || !isActiveAndEnabled) return Vector3.zero;
            // The world axis is invariant under the spin itself, so the live transform gives it directly.
            Vector3 omega = transform.TransformDirection(AxisLocal) * (SignedDegreesPerSecond * Mathf.Deg2Rad);
            return Vector3.Cross(omega, worldPoint - transform.position);
        }

        // ---- Authoring -----------------------------------------------------------------------------
        public override string ValidateConfiguration()
        {
            if (localAxis.sqrMagnitude < 1e-8f) return "rotator localAxis is zero";
            if (Mathf.Approximately(degreesPerSecond, 0f)) return "rotator degreesPerSecond is 0 (it would not move)";
            foreach (var c in GetComponentsInChildren<Collider>(true))
                if (c != null && !c.isTrigger) return null;
            return "rotator has no non-trigger collider on itself or its children";
        }

        void OnDrawGizmosSelected()
        {
            Vector3 pivot = transform.position;
            Vector3 worldAxis = transform.TransformDirection(AxisLocal);
            Vector3 perp = Vector3.Cross(worldAxis, Vector3.forward);
            if (perp.sqrMagnitude < 1e-4f) perp = Vector3.Cross(worldAxis, Vector3.right);
            perp.Normalize();

            float radius = GizmoFallbackRadius;
            foreach (var c in GetComponentsInChildren<Collider>())
            {
                if (c == null || c.isTrigger || !c.enabled) continue;
                var e = c.bounds.extents;
                radius = Mathf.Max(radius, Mathf.Max(e.x, Mathf.Max(e.y, e.z)));
            }

            // Arc drawn in the direction of travel; the arrow head marks where it is heading.
            float sign = SignedDegreesPerSecond >= 0f ? 1f : -1f;
            Gizmos.color = new Color(1f, 0.6f, 0.1f, 0.9f);
            Vector3 prev = pivot + perp * radius;
            Vector3 last = prev, beforeLast = prev;
            for (int i = 1; i <= GizmoArcSegments; i++)
            {
                float deg = sign * GizmoArcDegrees * i / GizmoArcSegments;
                Vector3 p = pivot + Quaternion.AngleAxis(deg, worldAxis) * perp * radius;
                Gizmos.DrawLine(prev, p);
                beforeLast = prev;
                prev = p;
                last = p;
            }
            Vector3 tangent = (last - beforeLast).normalized;
            Vector3 side = Vector3.Cross(worldAxis, tangent).normalized;
            float head = radius * 0.15f;
            Gizmos.DrawLine(last, last - tangent * head + side * head * 0.6f);
            Gizmos.DrawLine(last, last - tangent * head - side * head * 0.6f);
            Gizmos.DrawLine(pivot, pivot + worldAxis * radius * 0.5f);
        }
    }
}
