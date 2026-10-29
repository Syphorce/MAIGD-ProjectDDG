using UnityEngine;

namespace DeathDebt.Environment
{
    /// <summary>
    /// Cosmetic wall camera (Gate H): turns its head toward the player within limits and blinks a tally lamp.
    /// No colliders and no gameplay effect. Local +Z of this object points into the arena; the head pivots under it.
    /// </summary>
    public class SurveillanceCamera : MonoBehaviour
    {
        public Transform head;
        [Tooltip("Followed target; the main camera when empty.")]
        public Transform target;
        public Renderer tally;
        [Range(0f, 90f)] public float maxYaw = 70f;
        [Range(-90f, 0f)] public float minPitch = -60f;
        [Range(0f, 45f)] public float maxPitch = 10f;
        [Min(1f)] public float turnDegreesPerSecond = 45f;
        [Min(0.1f)] public float blinkPeriod = 1.6f;

        void Update()
        {
            if (target == null && Camera.main != null) target = Camera.main.transform;
            if (head != null && target != null)
            {
                var dir = transform.InverseTransformDirection(target.position - head.position);
                float yaw = Mathf.Clamp(Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg, -maxYaw, maxYaw);
                float pitch = Mathf.Clamp(-Mathf.Atan2(dir.y, new Vector2(dir.x, dir.z).magnitude) * Mathf.Rad2Deg, -maxPitch, -minPitch);
                head.localRotation = Quaternion.RotateTowards(head.localRotation, Quaternion.Euler(pitch, yaw, 0f),
                    turnDegreesPerSecond * Time.deltaTime);
            }
            if (tally != null) tally.enabled = Mathf.Repeat(Time.time, blinkPeriod) < blinkPeriod * 0.5f;
        }
    }
}
