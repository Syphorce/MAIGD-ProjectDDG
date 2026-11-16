using UnityEngine;

namespace DeathDebt.Experimental.CourseKit
{
    /// <summary>
    /// GP-FINISH-ZONE: the trigger that ends the race. The run result itself (once only, practice vs official,
    /// reward) is decided by <see cref="CourseRun"/>; this piece only reports "the player is here".
    /// The same volume decides whether the sphere arrived (carried, or resting inside it).
    /// </summary>
    [RequireComponent(typeof(BoxCollider))]
    public sealed class CourseFinishZone : CoursePiece
    {
        BoxCollider box;

        public int PlayerEntries { get; private set; }

        BoxCollider Box
        {
            get { if (box == null) box = GetComponent<BoxCollider>(); return box; }
        }

        public bool Contains(Vector3 worldPoint)
        {
            var b = Box;
            Vector3 local = transform.InverseTransformPoint(worldPoint) - b.center;
            Vector3 half = b.size * 0.5f;
            return Mathf.Abs(local.x) <= half.x && Mathf.Abs(local.y) <= half.y && Mathf.Abs(local.z) <= half.z;
        }

        void OnTriggerEnter(Collider other)
        {
            var a = CourseActor.Find(other);
            if (a == null) return;
            PlayerEntries++;
            if (Run != null) Run.NotifyFinish(a);
        }

        void OnTriggerStay(Collider other)
        {
            // Covers a player who was already inside when the race started.
            if (Run == null || Run.State != CourseState.Running) return;
            var a = CourseActor.Find(other);
            if (a != null) Run.NotifyFinish(a);
        }

        public override string ValidateConfiguration()
        {
            return Box.isTrigger ? null : "finish zone BoxCollider must be a trigger";
        }

        void OnDrawGizmos()
        {
            var b = GetComponent<BoxCollider>();
            if (b == null) return;
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = new Color(1f, 0.85f, 0.2f, 0.25f);
            Gizmos.DrawCube(b.center, b.size);
        }
    }
}
