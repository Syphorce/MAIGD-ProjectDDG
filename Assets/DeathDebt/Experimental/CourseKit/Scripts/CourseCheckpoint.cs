using UnityEngine;

namespace DeathDebt.Experimental.CourseKit
{
    /// <summary>
    /// GP-STATION: a section checkpoint and practice station. The trigger collider on this object is the
    /// gate that activates it; <see cref="respawnPoint"/> is where the player returns after a fall.
    /// The respawn point may be a child of a moving platform.
    /// </summary>
    public sealed class CourseCheckpoint : CoursePiece
    {
        [Tooltip("Shown on the HUD, e.g. '04 Sweeping Lane'.")]
        public string displayName;
        [Tooltip("Travel order. Progress only moves to a higher number during play.")]
        public int order;
        [Tooltip("Feet position and facing after a reset. Empty = this object.")]
        public Transform respawnPoint;

        public string DisplayName { get { return string.IsNullOrEmpty(displayName) ? name : displayName; } }
        public Transform RespawnTransform { get { return respawnPoint != null ? respawnPoint : transform; } }
        public Vector3 RespawnPosition { get { return RespawnTransform.position; } }
        public float RespawnYaw { get { return RespawnTransform.eulerAngles.y; } }
        public int Activations { get; private set; }

        void OnTriggerEnter(Collider other)
        {
            if (Run == null || !PieceActive) return;
            var a = CourseActor.Find(other);
            if (a == null) return;
            var before = Run.ActiveCheckpoint;
            Run.ActivateCheckpoint(this);
            if (Run.ActiveCheckpoint == this && before != this) Activations++;
        }

        public override string ValidateConfiguration()
        {
            if (string.IsNullOrEmpty(pieceId)) return "checkpoint has no pieceId";
            return null;
        }

        void OnDrawGizmos()
        {
            var t = RespawnTransform;
            Gizmos.color = new Color(0.1f, 0.9f, 0.35f, 0.9f);
            Gizmos.DrawWireSphere(t.position + Vector3.up * 0.9f, 0.35f);
            Gizmos.DrawRay(t.position + Vector3.up * 0.9f, t.forward * 1.2f);
        }
    }
}
