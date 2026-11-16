using System;
using UnityEngine;

namespace DeathDebt.Experimental.CourseKit
{
    /// <summary>What a player must be able to do to get through a module.</summary>
    [Flags]
    public enum CourseAbility
    {
        None = 0,
        Walk = 1,
        Jump = 2,
        Sprint = 4,
        Crouch = 8,
        Slide = 16,
        Carry = 32,
        RideMovingGround = 64
    }

    /// <summary>Can the optional sphere get through this module?</summary>
    public enum SphereFeasibility
    {
        Unknown,
        PushAndCarry,
        CarryOnly,
        NotFeasible
    }

    /// <summary>
    /// Metadata for one hand-built course section (put it on the section root). It changes nothing at runtime:
    /// the authoring check and the saved course record read it. Nothing here assembles or places geometry.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CourseModule : MonoBehaviour
    {
        [Header("Identity")]
        [Tooltip("Stable ID that never changes when the section is moved or renamed. Example: MOD-04-SWEEPER.")]
        public string moduleId;
        [Tooltip("Readable name for reports.")]
        public string displayName;
        [Tooltip("Bump this when the section is rebuilt (r1, r2, ...).")]
        public string revision = "r1";
        [Tooltip("Travel order from the start (smallest) to the finish (largest). Seams are checked between neighbours in this order.")]
        public int order;
        [Tooltip("Exactly one module in the course is the start.")]
        public bool isStart;
        [Tooltip("At least one module is the finish.")]
        public bool isFinish;

        [Header("Footprint (world space, metres)")]
        [Tooltip("Centre of the section's bounding box in world space. Use the context menu 'Capture Bounds From Renderers And Colliders' to fill it.")]
        public Vector3 boundsCenter;
        [Tooltip("Full size of the bounding box. All three must be above zero.")]
        public Vector3 boundsSize;

        [Header("Sockets and checkpoint")]
        [Tooltip("Where the player arrives. Put it on the floor, inside the bounds, facing the way the player walks.")]
        public Transform entry;
        [Tooltip("Where the player leaves. Should sit within the seam limit of the next module's entry.")]
        public Transform exit;
        [Tooltip("The checkpoint gate for this section.")]
        public CourseCheckpoint checkpoint;

        [Header("Play requirements")]
        [Tooltip("Skills the player needs to pass this section. Documentation only.")]
        public CourseAbility requiredAbilities = CourseAbility.Walk;
        [Tooltip("Hazards and behaviours that belong to this section. The authoring check reports empty entries and misconfigured pieces.")]
        public CoursePiece[] pieces;

        [Header("Sphere and notes")]
        [Tooltip("Whether the optional sphere can get through this section.")]
        public SphereFeasibility sphere = SphereFeasibility.Unknown;
        [Tooltip("Why the sphere can or cannot pass this section (free text, goes into the course record).")]
        [TextArea] public string sphereNote;
        [Tooltip("Design intent for this section. An empty section with a note here is not warned about.")]
        [TextArea] public string designNotes;
        [Tooltip("Approval is set by the Human Creative Director only. Leave as PENDING.")]
        public string hcdApproval = "PENDING";

        public Bounds WorldBounds
        {
            get { return new Bounds(boundsCenter, boundsSize); }
        }

        /// <summary>Plain-data copy for the authoring check. <paramref name="socketBlocked"/> is asked about the entry and exit positions.</summary>
        public ModuleSnapshot ToSnapshot(Func<Vector3, bool> socketBlocked = null)
        {
            var s = new ModuleSnapshot
            {
                id = moduleId,
                displayName = string.IsNullOrEmpty(displayName) ? name : displayName,
                revision = revision,
                order = order,
                isStart = isStart,
                isFinish = isFinish,
                hasEntry = entry != null,
                hasExit = exit != null,
                hasCheckpoint = checkpoint != null
            };

            if (entry != null)
            {
                var p = entry.position;
                s.entryX = p.x; s.entryY = p.y; s.entryZ = p.z;
                s.entryBlocked = socketBlocked != null && socketBlocked(p);
            }
            if (exit != null)
            {
                var p = exit.position;
                s.exitX = p.x; s.exitY = p.y; s.exitZ = p.z;
                s.exitBlocked = socketBlocked != null && socketBlocked(p);
            }

            // A zero or negative size means the bounds were never set. Report it as inverted so the check flags it.
            bool unset = boundsSize.x <= 0f || boundsSize.y <= 0f || boundsSize.z <= 0f;
            var half = boundsSize * 0.5f;
            s.minX = boundsCenter.x - half.x; s.minY = boundsCenter.y - half.y; s.minZ = boundsCenter.z - half.z;
            s.maxX = boundsCenter.x + half.x; s.maxY = boundsCenter.y + half.y; s.maxZ = boundsCenter.z + half.z;
            if (unset) { s.maxX = s.minX - 1f; }

            if (pieces != null)
            {
                for (int i = 0; i < pieces.Length; i++)
                {
                    var piece = pieces[i];
                    if (piece == null) { s.missingPieceRefs++; continue; }
                    s.pieceCount++;
                    if (!string.IsNullOrEmpty(SafeValidate(piece))) s.unconfiguredHazards++;
                }
            }
            return s;
        }

        /// <summary>A piece must never be able to break the check itself.</summary>
        static string SafeValidate(CoursePiece piece)
        {
            try { return piece.ValidateConfiguration(); }
            catch (Exception e) { return "ValidateConfiguration threw " + e.GetType().Name; }
        }

        [ContextMenu("Capture Bounds From Renderers And Colliders")]
        public void CaptureBounds()
        {
            bool any = false;
            var b = new Bounds();

            // Collider.bounds reads the physics copy of the transform; make sure moved objects are pushed first.
            Physics.SyncTransforms();

            foreach (var r in GetComponentsInChildren<Renderer>())
            {
                // Particle and trail renderers swell far beyond the section and would ruin the bounds.
                if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            // Triggers are gameplay volumes (zones, doors), not part of the footprint.
            foreach (var c in GetComponentsInChildren<Collider>())
            {
                // A disabled collider reports an empty box at the world origin, which would stretch the bounds there.
                if (c.isTrigger || !c.enabled) continue;
                if (!any) { b = c.bounds; any = true; } else b.Encapsulate(c.bounds);
            }

            if (!any)
            {
                Debug.LogWarning("CourseModule '" + name + "': no renderers or solid colliders found, bounds unchanged.", this);
                return;
            }

#if UNITY_EDITOR
            UnityEditor.Undo.RecordObject(this, "Capture Course Module Bounds");
#endif
            boundsCenter = b.center;
            boundsSize = b.size;
#if UNITY_EDITOR
            UnityEditor.EditorUtility.SetDirty(this);
#endif
        }

        void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(0.2f, 0.8f, 1f, 0.9f);
            Gizmos.DrawWireCube(boundsCenter, boundsSize);

            DrawSocket(entry, new Color(0.1f, 0.9f, 0.3f, 1f));
            DrawSocket(exit, new Color(1f, 0.85f, 0.1f, 1f));

#if UNITY_EDITOR
            UnityEditor.Handles.Label(boundsCenter + Vector3.up * (boundsSize.y * 0.5f + 0.3f),
                (string.IsNullOrEmpty(moduleId) ? "(no ID)" : moduleId) + "  order " + order + "  " + revision);
#endif
        }

        static void DrawSocket(Transform t, Color color)
        {
            if (t == null) return;
            Gizmos.color = color;
            Gizmos.DrawWireSphere(t.position + Vector3.up * 0.1f, 0.2f);
            Gizmos.DrawRay(t.position + Vector3.up * 0.1f, t.forward * 1.5f);
        }
    }
}
