using UnityEngine;

namespace DeathDebt.Experimental.CourseKit
{
    /// <summary>
    /// GP-BUMPER-DOOR: one door panel. Every door looks the same. A real door swings open when touched and
    /// stays open until the course resets; a fake door stays solid and gives a gentle Light bump (no ragdoll,
    /// no Health). Which doors are fake is decided by <see cref="CourseDoorMaze"/> through <see cref="Configure"/>.
    /// The BoxCollider on this object is a trigger slightly thicker than the panel; local +Z points through the door.
    /// </summary>
    [RequireComponent(typeof(BoxCollider))]
    public sealed class CourseBumperDoor : CoursePiece
    {
        [Header("Parts")]
        [Tooltip("The visible slab. It rotates about the hinge when the door opens. Must not be this object.")]
        public Transform panel;
        [Tooltip("The panel's solid (non-trigger) collider. Disabled the moment a real door opens.")]
        public Collider solid;
        [Tooltip("A point on the hinge edge, in THIS object's local space. The panel swings about this object's up axis through this point.")]
        public Vector3 hingeLocalPoint;

        [Header("Real door - TEMP")]
        [Tooltip("Degrees the panel swings when it opens. Safe range 60-120.")]
        public float openAngle = 100f;
        [Tooltip("Seconds the swing takes. Visual only: the door is passable from the first touch. Safe range 0.1-1.")]
        public float openSeconds = 0.25f;
        [Tooltip("True: a pushed (not carried) sphere also opens a real door.")]
        public bool opensForCarryables = true;

        [Header("Fake door bump (Light tier) - TEMP")]
        [Tooltip("Horizontal push speed in m/s back to the side the player came from. Safe range 2-8.")]
        public float bumpSpeed = 5f;
        [Tooltip("Upward push speed in m/s. 0 = flat push. Safe range 0-3.")]
        public float bumpUpSpeed = 0f;
        [Tooltip("How fast the push fades (1/s). Higher = shorter shove. Safe range 3-12.")]
        public float bumpDamping = 6f;
        [Tooltip("Seconds before the same fake door can bump again. Safe range 0.2-1.")]
        public float rebumpCooldown = 0.4f;

        [Tooltip("TNC-A7 (additive, default Light = unchanged): impact tier a fake door applies. Medium = the shared course rule's Medium " +
                 "damage (10) + knock-down through the actor's ragdoll bridge, with its post-recovery immunity (no stacking on repeat contact).")]
        public CourseImpactTier fakeImpactTier = CourseImpactTier.Light;
        /// <summary>TNC-A7: raised after a fake door's bump was accepted (not ignored) by an actor: presentation (blast VFX) only.</summary>
        public static event System.Action<CourseBumperDoor, CourseActor, ImpactDecision> FakeBumped;

        [Header("Bump flash (optional)")]
        [Tooltip("The slab's renderer (URP material with _BaseColor). Flashes on a fake-door bump. Also used to find which side of the hinge the slab lies on. Empty = no flash.")]
        public Renderer panelRenderer;
        [Tooltip("HDR colour the panel flashes on a bump, fading back to the material's own _BaseColor.")]
        [ColorUsage(true, true)] public Color bumpFlashColor = new Color(1.6f, 0.35f, 0.1f, 1f);
        [Tooltip("Seconds the flash takes to fade back to the panel's own colour. 0 = no flash.")]
        public float flashSeconds = 0.25f;

        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        bool captured;
        Vector3 closedLocalPos;       // panel position in THIS object's local space
        Quaternion closedLocalRot;    // panel rotation relative to THIS object
        Vector3 closedCenterLocal;    // centre of the slab's geometry in THIS object's local space (the pivot may sit on the hinge)
        float swingSign = 1f;
        float openElapsed;
        float bumpCooldownUntil = float.NegativeInfinity;
        float flashUntil = float.NegativeInfinity;
        bool flashApplied;
        MaterialPropertyBlock block;

        // ---- State and QA ---------------------------------------------------------------------------
        public bool IsFake { get; private set; }
        public bool IsOpen { get; private set; }
        public int Bumps { get; private set; }
        public int Opens { get; private set; }
        /// <summary>0 = closed pose, 1 = fully swung.</summary>
        public float OpenProgress01 { get { return IsOpen ? (openSeconds <= 0f ? 1f : Mathf.Clamp01(openElapsed / openSeconds)) : 0f; } }

        void Awake()
        {
            CaptureClosedPose();
        }

        /// <summary>Set by the door maze. Puts the door into its closed state with the new identity.</summary>
        public void Configure(bool fake)
        {
            IsFake = fake;
            CloseNow();
        }

        protected override void OnCourseReset(CourseResetScope scope)
        {
            // Never changes IsFake: the maze owns the pattern and re-configures on the same resets.
            CloseNow();
            bumpCooldownUntil = float.NegativeInfinity;
            ClearFlash();
            if (scope == CourseResetScope.FullRestart) { Bumps = 0; Opens = 0; }
        }

        void OnTriggerEnter(Collider other) { Consider(other); }
        void OnTriggerStay(Collider other) { Consider(other); }

        void Consider(Collider other)
        {
            if (!enabled || !PieceActive) return;

            var actor = CourseActor.Find(other);
            if (actor != null)
            {
                if (!IsFake) { if (!IsOpen) Open(actor.Position); }
                else Bump(actor);
                return;
            }

            // A carried sphere has no active colliders, so a contact here is always a free (pushed or rolling) one.
            if (IsFake || IsOpen || !opensForCarryables) return;
            var carryable = other.GetComponentInParent<ICourseCarryable>();
            if (carryable != null && !carryable.IsCarried && !carryable.IsLost) Open(carryable.Position);
        }

        void Open(Vector3 toucherPosition)
        {
            CaptureClosedPose();
            IsOpen = true;
            Opens++;
            openElapsed = 0f;
            if (solid != null) solid.enabled = false;

            // Swing away from the toucher. Rotating +angle about +Y moves local +X towards -Z (Unity is left-handed),
            // so the sign depends on which side of the hinge the panel lies.
            float side = SideOf(toucherPosition, Vector3.zero);
            float awayZ = -side;
            // Use the slab's geometric centre, not its pivot: a door panel is often authored with its pivot ON the hinge,
            // which would leave the lever undefined and could swing the panel into the toucher.
            float panelX = closedCenterLocal.x - hingeLocalPoint.x;
            float lever = Mathf.Abs(panelX) < 1e-4f ? 1f : Mathf.Sign(panelX);
            swingSign = -awayZ * lever;
            ApplyAngle(OpenProgress01);   // openSeconds <= 0 snaps fully open here
        }

        void Bump(CourseActor actor)
        {
            float now = Time.time;
            if (now < bumpCooldownUntil) return;
            // Start the cooldown even if the actor ignores the push (e.g. a body lying against the door),
            // so the door does not send an impact every physics step.
            bumpCooldownUntil = now + Mathf.Max(0f, rebumpCooldown);

            float side = SideOf(actor.Position, actor.Velocity);
            Vector3 normal = transform.forward * side;
            var impact = new CourseImpact
            {
                tier = fakeImpactTier,
                source = string.IsNullOrEmpty(pieceId) ? name : pieceId,
                sourcePosition = transform.position,
                contactPoint = transform.position,
                direction = normal,
                speed = 0f,
                pushSpeed = bumpSpeed,
                pushUpSpeed = bumpUpSpeed,
                pushDamping = bumpDamping
            };
            var d = actor.ApplyImpact(impact);
            if (!d.ignored)
            {
                Bumps++;
                StartFlash();
                FakeBumped?.Invoke(this, actor, d);
            }
        }

        /// <summary>+1 when the point is on this door's +Z side, -1 on the -Z side. On the plane, the side the mover came from.</summary>
        float SideOf(Vector3 worldPoint, Vector3 velocity)
        {
            float z = transform.InverseTransformPoint(worldPoint).z;
            if (Mathf.Abs(z) > 0.01f) return Mathf.Sign(z);
            float along = Vector3.Dot(velocity, transform.forward);
            if (Mathf.Abs(along) > 0.01f) return -Mathf.Sign(along);
            return -1f;   // by definition the door is walked through along +Z
        }

        void Update()
        {
            if (flashApplied) UpdateFlash();
            if (!IsOpen || !PieceActive || panel == null) return;
            if (openElapsed >= openSeconds) return;
            openElapsed += Time.deltaTime;
            ApplyAngle(OpenProgress01);
        }

        void ApplyAngle(float progress01)
        {
            if (panel == null || !captured) return;
            float eased = progress01 * progress01 * (3f - 2f * progress01);
            var rot = Quaternion.AngleAxis(openAngle * eased * swingSign, Vector3.up);
            Vector3 local = hingeLocalPoint + rot * (closedLocalPos - hingeLocalPoint);
            panel.SetPositionAndRotation(transform.TransformPoint(local), transform.rotation * (rot * closedLocalRot));
        }

        void CloseNow()
        {
            CaptureClosedPose();
            IsOpen = false;
            openElapsed = 0f;
            if (panel != null && captured)
                panel.SetPositionAndRotation(transform.TransformPoint(closedLocalPos), transform.rotation * closedLocalRot);
            if (solid != null) solid.enabled = true;
        }

        void CaptureClosedPose()
        {
            if (captured || panel == null || panel == transform) return;
            closedLocalPos = transform.InverseTransformPoint(panel.position);
            closedLocalRot = Quaternion.Inverse(transform.rotation) * panel.rotation;
            Vector3 centerWorld = panel.position;
            if (panelRenderer != null) centerWorld = panelRenderer.bounds.center;
            else if (solid != null && solid.enabled && solid.gameObject.activeInHierarchy) centerWorld = solid.bounds.center;
            closedCenterLocal = transform.InverseTransformPoint(centerWorld);
            captured = true;
        }

        // ---- Flash -----------------------------------------------------------------------------------
        void StartFlash()
        {
            if (panelRenderer == null || flashSeconds <= 0f) return;
            flashUntil = Time.time + flashSeconds;
            flashApplied = true;
            UpdateFlash();
        }

        void UpdateFlash()
        {
            if (panelRenderer == null) { flashApplied = false; return; }
            float left = flashUntil - Time.time;
            if (left <= 0f) { ClearFlash(); return; }
            var mat = panelRenderer.sharedMaterial;
            Color baseColor = mat != null && mat.HasProperty(BaseColorId) ? mat.GetColor(BaseColorId) : bumpFlashColor;
            if (block == null) block = new MaterialPropertyBlock();
            panelRenderer.GetPropertyBlock(block);
            block.SetColor(BaseColorId, Color.Lerp(baseColor, bumpFlashColor, left / Mathf.Max(1e-4f, flashSeconds)));
            panelRenderer.SetPropertyBlock(block);
        }

        void ClearFlash()
        {
            flashUntil = float.NegativeInfinity;
            if (flashApplied && panelRenderer != null) panelRenderer.SetPropertyBlock(null);
            flashApplied = false;
        }

        public override string ValidateConfiguration()
        {
            var box = GetComponent<BoxCollider>();
            if (box == null || !box.isTrigger) return "bumper door BoxCollider must be a trigger";
            if (panel == null) return "bumper door has no panel";
            if (panel == transform) return "bumper door panel must be a separate object (the trigger must not swing)";
            if (solid == null) return "bumper door has no solid collider";
            if (solid.isTrigger) return "bumper door solid collider must not be a trigger";
            return null;
        }

        void OnDrawGizmosSelected()
        {
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = new Color(1f, 0.8f, 0.1f, 0.9f);
            Gizmos.DrawLine(hingeLocalPoint + Vector3.down, hingeLocalPoint + Vector3.up * 3f);
            Gizmos.DrawRay(Vector3.up, Vector3.forward * 1.2f);
        }
    }
}
