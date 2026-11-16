using UnityEngine;

namespace DeathDebt.Experimental.CourseKit
{
    /// <summary>
    /// GP-FALL-ZONE: a trigger volume that sends the player back to the active checkpoint (HCD Q4).
    /// The race clock keeps running; that rule lives in <see cref="CourseRun"/>.
    /// Use <see cref="carryablesAreLost"/> = true for real out-of-bounds (the void under the course) and
    /// false for a "floor you may not touch" inside the course.
    /// </summary>
    [RequireComponent(typeof(Collider))]
    public sealed class CourseFallZone : CoursePiece
    {
        [Tooltip("Shown on the HUD when the player is returned, e.g. 'Fell through the Checkered Lane'.")]
        public string message = "Fell";
        [Tooltip("True: a sphere that enters (or is carried in) is out of bounds and the bonus is lost. False: only the player is returned.")]
        public bool carryablesAreLost = true;
        [Tooltip("Reason shown when a sphere is lost here.")]
        public string carryableLostReason = "sphere out of bounds";

        public int PlayerFalls { get; private set; }
        public int CarryablesLost { get; private set; }

        void OnTriggerEnter(Collider other)
        {
            Handle(other);
        }

        void OnTriggerStay(Collider other)
        {
            // A player who respawns inside, or a zone that was re-enabled around them, is still caught.
            Handle(other);
        }

        void Handle(Collider other)
        {
            if (Run == null || !enabled) return;

            var actor = CourseActor.Find(other);
            if (actor != null)
            {
                int before = Run.FallCount;
                Run.NotifyFall(actor, this);
                if (Run.FallCount != before) PlayerFalls++;
                return;
            }

            if (!carryablesAreLost) return;
            var carryable = other.GetComponentInParent<ICourseCarryable>();
            if (carryable != null && !carryable.IsLost && !carryable.IsCarried)
            {
                Run.NotifyCarryableLost(carryable, carryableLostReason);
                CarryablesLost++;
            }
        }

        public override string ValidateConfiguration()
        {
            var c = GetComponent<Collider>();
            return c != null && c.isTrigger ? null : "fall zone collider must be a trigger";
        }

        void OnDrawGizmos()
        {
            var b = GetComponent<BoxCollider>();
            if (b == null) return;
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = carryablesAreLost ? new Color(0.85f, 0.08f, 0.05f, 0.18f) : new Color(1f, 0.5f, 0.05f, 0.18f);
            Gizmos.DrawCube(b.center, b.size);
        }
    }
}
