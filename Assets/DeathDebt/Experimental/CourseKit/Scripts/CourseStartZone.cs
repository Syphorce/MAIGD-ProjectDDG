using UnityEngine;

namespace DeathDebt.Experimental.CourseKit
{
    /// <summary>
    /// GP-START-ZONE: the glowing zone the player stands in to start an official race (HCD Q3).
    /// The BoxCollider (trigger) on this object IS the zone volume; occupancy is a position test, so a
    /// teleport or a respawn can never leave a stale "inside" flag. Timing lives in the CourseRuleset.
    /// </summary>
    [RequireComponent(typeof(BoxCollider))]
    public sealed class CourseStartZone : CoursePiece
    {
        [Tooltip("The checkpoint the race starts from (falls before the first gate return here).")]
        public CourseCheckpoint checkpoint;

        [Header("Glow (optional)")]
        public Renderer glow;
        [ColorUsage(true, true)] public Color idleColor = new Color(0.1f, 0.9f, 0.35f, 1f);
        [ColorUsage(true, true)] public Color dwellColor = new Color(1.6f, 1.15f, 0.3f, 1f);
        [ColorUsage(true, true)] public Color countdownColor = new Color(1.4f, 0.25f, 0.1f, 1f);
        [ColorUsage(true, true)] public Color racingColor = new Color(0.25f, 0.25f, 0.25f, 1f);
        [Tooltip("Idle pulses per second.")]
        public float pulseSpeed = 1.5f;

        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        BoxCollider box;
        MaterialPropertyBlock block;

        BoxCollider Box
        {
            get { if (box == null) box = GetComponent<BoxCollider>(); return box; }
        }

        /// <summary>True when the world point is inside the zone volume.</summary>
        public bool Contains(Vector3 worldPoint)
        {
            var b = Box;
            Vector3 local = transform.InverseTransformPoint(worldPoint) - b.center;
            Vector3 half = b.size * 0.5f;
            return Mathf.Abs(local.x) <= half.x && Mathf.Abs(local.y) <= half.y && Mathf.Abs(local.z) <= half.z;
        }

        void LateUpdate()
        {
            if (glow == null) return;
            Color c = idleColor;
            if (Run != null)
            {
                switch (Run.State)
                {
                    case CourseState.Waiting:
                        c = idleColor * (0.75f + 0.25f * Mathf.Sin(Time.time * pulseSpeed * Mathf.PI * 2f));
                        break;
                    case CourseState.Dwell:
                        c = Color.Lerp(idleColor, dwellColor, Run.DwellProgress01);
                        break;
                    case CourseState.Countdown:
                        c = countdownColor;
                        break;
                    default:
                        c = racingColor;
                        break;
                }
            }
            if (block == null) block = new MaterialPropertyBlock();
            glow.GetPropertyBlock(block);
            block.SetColor(BaseColor, c);
            glow.SetPropertyBlock(block);
        }

        public override string ValidateConfiguration()
        {
            if (!Box.isTrigger) return "start zone BoxCollider must be a trigger";
            if (checkpoint == null) return "start zone has no checkpoint";
            return null;
        }

        void OnDrawGizmos()
        {
            var b = GetComponent<BoxCollider>();
            if (b == null) return;
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = new Color(0.1f, 0.9f, 0.35f, 0.25f);
            Gizmos.DrawCube(b.center, b.size);
        }
    }
}
