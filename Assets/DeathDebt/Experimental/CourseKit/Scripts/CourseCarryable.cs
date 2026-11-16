using UnityEngine;

namespace DeathDebt.Experimental.CourseKit
{
    /// <summary>
    /// GP-CARRYABLE: the optional bonus sphere. An ordinary dynamic Rigidbody that the player can roll (push mode, see
    /// <see cref="CourseCarrier"/>) or carry on the head. While carried it is kinematic with every collider off and
    /// parented to the carrier's anchor, so it can never shove the player, trip a trigger or be hit by a hazard.
    /// Lost = frozen in place, tinted and inert until a full restart (the bonus rules live in <see cref="CourseRun"/>).
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    [DisallowMultipleComponent]
    public sealed class CourseCarryable : CoursePiece, ICourseCarryable
    {
        [Header("Body - TEMP values")]
        [Tooltip("Sphere radius in metres. Must match the SphereCollider and the visible mesh: the carrier uses it to sit the sphere on the head and to place a drop. Safe 0.2-1.")]
        public float radius = 0.5f;
        [Tooltip("Rigidbody mass in kg (TEMP). Heavier = moved less by tumbling cubes and other bodies. Pushing sets the speed directly, so mass does not slow the player's push. Safe 2-30.")]
        public float mass = 8f;
        [Tooltip("Rigidbody linear damping (TEMP). Higher = rolls to a stop sooner. Safe 0-2.")]
        public float linearDamping = 0.1f;
        [Tooltip("Rigidbody angular damping (TEMP). Higher = spins down sooner. Safe 0.05-2.")]
        public float angularDamping = 0.3f;

        [Header("Handling - TEMP values")]
        [Tooltip("True: walking into the sphere rolls it (push mode). False: it can only be carried.")]
        public bool pushable = true;
        [Tooltip("Fastest a released sphere may leave the player, m/s (TEMP). Stops a drop while sprinting or launching from flinging it out of bounds. Safe 2-12.")]
        public float maxReleaseSpeed = 6f;
        [Tooltip("Longest time (s) a sphere released inside the player ignores the player's capsule (TEMP). Collision normally returns as soon as they stop overlapping. Safe 0.2-2.")]
        public float separationTimeout = 0.75f;
        [Tooltip("Extra distance (m) beyond the radius that still counts as overlapping the player when deciding whether collision can return (TEMP). Safe 0-0.2.")]
        public float separationMargin = 0.05f;

        [Header("Lost marker")]
        [Tooltip("Renderers tinted when the sphere is lost (usually the visible mesh child).")]
        public Renderer[] tintRenderers;
        [Tooltip("Tint written to _BaseColor (and _Color) while lost. Cleared on a full restart.")]
        public Color lostColor = new Color(0.2f, 0.2f, 0.2f, 1f);

        // Authoring check only: how far the radius field may differ from the SphereCollider's world radius.
        const float RadiusMismatchTolerance = 0.05f;
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int ColorId = Shader.PropertyToID("_Color");

        Rigidbody body;
        Collider[] colliders;
        bool[] colliderAuthoredEnabled;
        bool homeCaptured;
        Transform homeParent;
        Vector3 homeLocalPosition;
        Quaternion homeLocalRotation;
        Vector3 homeLocalScale = Vector3.one;
        MaterialPropertyBlock block;
        bool tinted;
        Collider ignoredOther;
        float ignoreStartTime;
        readonly Collider[] overlapBuffer = new Collider[32];

        public bool IsCarried { get; private set; }
        public bool IsLost { get; private set; }
        public Vector3 Position { get { return transform.position; } }
        /// <summary>The carrier anchor this sphere is parented to, or null.</summary>
        public Transform CarryAnchor { get; private set; }

        // ---- QA ------------------------------------------------------------------------------------
        public int Pickups { get; private set; }
        public int Drops { get; private set; }
        public string LostReason { get; private set; }
        /// <summary>True while a released sphere still ignores the collider it was released inside.</summary>
        public bool IgnoringCollision { get { return ignoredOther != null; } }

        Rigidbody Body
        {
            get { if (body == null) body = GetComponent<Rigidbody>(); return body; }
        }

        // ---- Lifecycle -----------------------------------------------------------------------------
        void Awake()
        {
            EnsureSetup();
        }

        protected override void OnCourseInitialize()
        {
            EnsureSetup();
            if (Run != null) Run.RegisterCarryable(this);
        }

        protected override void OnCourseReset(CourseResetScope scope)
        {
            // RunStart: carryables stay where they are (a sphere carried into the start zone keeps its place).
            if (scope != CourseResetScope.FullRestart) return;
            ResetToHome();
            Pickups = 0;
            Drops = 0;
        }

        /// <summary>
        /// Captures the authored pose and collider states once, whichever runs first (Awake, or CourseInitialize on an
        /// object that starts inactive and so has not had Awake yet).
        /// </summary>
        void EnsureSetup()
        {
            if (homeCaptured) return;
            homeCaptured = true;
            homeParent = transform.parent;
            homeLocalPosition = transform.localPosition;
            homeLocalRotation = transform.localRotation;
            homeLocalScale = transform.localScale;
            colliders =GetComponentsInChildren<Collider>(true);
            colliderAuthoredEnabled = new bool[colliders.Length];
            for (int i = 0; i < colliders.Length; i++) colliderAuthoredEnabled[i] = colliders[i].enabled;
            ApplyBodySettings();
            if (!Body.isKinematic) MakeDynamic();
        }

        // ---- Carry ---------------------------------------------------------------------------------
        /// <summary>Parent to <paramref name="anchor"/> as an inert passenger. Refused when lost or already carried.</summary>
        public bool BeginCarry(Transform anchor)
        {
            if (anchor == null || IsLost || IsCarried) return false;
            EnsureSetup();
            ClearIgnore();
            MakeKinematic();
            SetCollidersEnabled(false);
            transform.SetParent(anchor, true);
            transform.localPosition = Vector3.zero;
            CarryAnchor = anchor;
            IsCarried = true;
            Pickups++;
            if (Run != null) Run.NotifyCarryableTouched(this);
            return true;
        }

        /// <summary>
        /// One-shot hand-off back to physics at <paramref name="worldPosition"/>. When the release point is inside
        /// <paramref name="ignoreUntilSeparated"/> (the player's capsule), collision with it stays off until they no
        /// longer overlap or <see cref="separationTimeout"/> passes, so the sphere is not fired out of the body.
        /// </summary>
        public void EndCarry(Vector3 worldPosition, Vector3 velocity, Collider ignoreUntilSeparated)
        {
            if (!IsCarried) return;
            ReleaseFromAnchor();
            transform.position = worldPosition;
            ApplyBodySettings();
            SetCollidersEnabled(true);
            MakeDynamic();
            var rb = Body;
            // Physics.autoSyncTransforms is off in this project: set the body pose too, so this step uses it.
            rb.position = worldPosition;
            rb.linearVelocity = Vector3.ClampMagnitude(velocity, Mathf.Max(0f, maxReleaseSpeed));
            rb.angularVelocity = Vector3.zero;
            rb.WakeUp();
            Drops++;
            if (ignoreUntilSeparated != null) BeginIgnore(ignoreUntilSeparated);
        }

        /// <summary>Called by the carrier's push mode. Starts the bonus objective ("in play").</summary>
        public void NotifyPushed()
        {
            if (Run != null && !IsLost) Run.NotifyCarryableTouched(this);
        }

        // ---- ICourseCarryable ----------------------------------------------------------------------
        public void MarkLost(string reason)
        {
            if (IsLost) return;
            EnsureSetup();
            if (IsCarried) ReleaseFromAnchor();
            ClearIgnore();   // while our colliders are still enabled; IgnoreCollision errors on disabled ones
            MakeKinematic();
            SetCollidersEnabled(false);
            SetTint(true);
            IsLost = true;
            LostReason = string.IsNullOrEmpty(reason) ? "lost" : reason;
        }

        public void ResetToHome()
        {
            EnsureSetup();
            if (IsCarried) ReleaseFromAnchor();
            ClearIgnore();
            transform.SetParent(homeParent != null ? homeParent : null, false);
            transform.localPosition = homeLocalPosition;
            transform.localRotation = homeLocalRotation;
            // Reparenting through the (possibly scaled) carrier anchor rescales to keep the world size; undo any drift.
            transform.localScale = homeLocalScale;
            ApplyBodySettings();
            SetCollidersEnabled(true);
            MakeDynamic();
            var rb = Body;
            rb.position = transform.position;
            rb.rotation = transform.rotation;
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            SetTint(false);
            IsLost = false;
            LostReason = null;
        }

        // ---- Collision ignore after a release inside the player -----------------------------------
        void FixedUpdate()
        {
            if (ignoredOther == null) { ignoredOther = null; return; }   // also forgets a destroyed collider
            // A disabled collider cannot take IgnoreCollision calls; try again when it is back.
            if (!Usable(ignoredOther)) return;
            if (Time.time - ignoreStartTime >= separationTimeout || !StillOverlapping(ignoredOther)) ClearIgnore();
        }

        void BeginIgnore(Collider other)
        {
            if (!Usable(other)) return;
            SetIgnore(other, true);
            ignoredOther = other;
            ignoreStartTime = Time.time;
        }

        void ClearIgnore()
        {
            if (ignoredOther != null && Usable(ignoredOther)) SetIgnore(ignoredOther, false);
            ignoredOther = null;
        }

        void SetIgnore(Collider other, bool ignore)
        {
            if (colliders == null) return;
            for (int i = 0; i < colliders.Length; i++)
            {
                var c = colliders[i];
                if (c == null || c.isTrigger || !Usable(c)) continue;
                Physics.IgnoreCollision(c, other, ignore);
            }
        }

        bool StillOverlapping(Collider other)
        {
            // Scene queries are not affected by IgnoreCollision, so an overlap test tells us whether they still touch.
            int n = Physics.OverlapSphereNonAlloc(Body.position, radius + separationMargin, overlapBuffer, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++) if (overlapBuffer[i] == other) return true;
            return n >= overlapBuffer.Length;   // buffer full: cannot tell, so wait for the timeout
        }

        static bool Usable(Collider c)
        {
            return c != null && c.enabled && c.gameObject.activeInHierarchy;
        }

        // ---- Helpers -------------------------------------------------------------------------------
        void ReleaseFromAnchor()
        {
            transform.SetParent(homeParent != null ? homeParent : null, true);
            IsCarried = false;
            CarryAnchor = null;
        }

        void ApplyBodySettings()
        {
            var rb = Body;
            if (mass > 0f) rb.mass = mass;
            rb.linearDamping = Mathf.Max(0f, linearDamping);
            rb.angularDamping = Mathf.Max(0f, angularDamping);
        }

        void MakeDynamic()
        {
            var rb = Body;
            rb.isKinematic = false;
            rb.useGravity = true;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
        }

        void MakeKinematic()
        {
            var rb = Body;
            // Velocities can only be written on a dynamic body; kinematic bodies support only speculative CCD; and
            // interpolation would fight the parent anchor moving the transform, so it is off while carried.
            if (!rb.isKinematic)
            {
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }
            rb.interpolation = RigidbodyInterpolation.None;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            rb.isKinematic = true;
        }

        void SetCollidersEnabled(bool on)
        {
            if (colliders == null) return;
            for (int i = 0; i < colliders.Length; i++)
                if (colliders[i] != null) colliders[i].enabled = on && colliderAuthoredEnabled[i];
        }

        void SetTint(bool on)
        {
            if (tintRenderers == null || (!on && !tinted)) return;
            if (block == null) block = new MaterialPropertyBlock();
            for (int i = 0; i < tintRenderers.Length; i++)
            {
                var r = tintRenderers[i];
                if (r == null) continue;
                block.Clear();
                if (on)
                {
                    block.SetColor(BaseColorId, lostColor);
                    block.SetColor(ColorId, lostColor);
                }
                // An empty block removes the override (and any other block on these renderers).
                r.SetPropertyBlock(block);
            }
            tinted = on;
        }

        public override string ValidateConfiguration()
        {
            if (radius <= 0f) return "carryable radius must be > 0";
            if (mass <= 0f) return "carryable mass must be > 0";
            bool solid = false;
            foreach (var c in GetComponentsInChildren<Collider>(true)) if (!c.isTrigger) { solid = true; break; }
            if (!solid) return "carryable needs a non-trigger collider (SphereCollider on the root)";
            var sphere = GetComponent<SphereCollider>();
            if (sphere != null)
            {
                Vector3 s = transform.lossyScale;
                float world = sphere.radius * Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z));
                if (Mathf.Abs(world - radius) > RadiusMismatchTolerance)
                    return "carryable radius " + radius + " does not match the SphereCollider (" + world + " m)";
            }
            return null;
        }
    }
}
