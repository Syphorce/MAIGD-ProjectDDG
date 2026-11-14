using UnityEngine;
using UnityEngine.InputSystem;

namespace DeathDebt.Experimental
{
    /// <summary>
    /// TNC-HAZLAB-01 (lab only): a review camera that always shows the whole body. Follow = side-on to the last shot, smoothly
    /// tracking the body (world up, no roll, shake or FOV change). Orbit = the same target, hold the right mouse button and drag
    /// to circle, mouse wheel to zoom. Fixed = a wide shot from <see cref="fixedAnchor"/> that keeps the body centred.
    /// It never moves the player or the gameplay camera. Runs after the reaction controller's pose blend.
    /// </summary>
    [DefaultExecutionOrder(400)]
    [RequireComponent(typeof(Camera))]
    public class HazardLabObserverCamera : MonoBehaviour
    {
        public enum Mode { Follow, Orbit, Fixed }

        public Mode mode = Mode.Follow;
        public HazardLabReactionController reaction;
        public Transform fixedAnchor;
        [Range(1.5f, 12f)] public float distance = 4.6f;
        [Range(-10f, 70f)] public float pitch = 14f;
        public float yaw = 90f;
        [Tooltip("How quickly the camera catches up with the body (1/s).")]
        public float followSharpness = 6f;

        Vector3 smoothed;
        bool hasTarget;

        public Camera Camera => GetComponent<Camera>();

        /// <summary>Follow mode looks across the shot's path from the side (called when the lab fires).</summary>
        public void LookAcross(Vector3 shotDirection)
        {
            shotDirection.y = 0f;
            if (shotDirection.sqrMagnitude < 1e-4f || mode != Mode.Follow) return;
            yaw = Mathf.Atan2(shotDirection.x, shotDirection.z) * Mathf.Rad2Deg - 90f;
        }

        public void Snap() => hasTarget = hasCam = false;

        void LateUpdate()
        {
            if (reaction == null) return;
            var target = reaction.BodyPoint();
            float k = 1f - Mathf.Exp(-followSharpness * Time.unscaledDeltaTime);
            smoothed = hasTarget ? Vector3.Lerp(smoothed, target, k) : target;
            hasTarget = true;

            if (mode == Mode.Orbit)
            {
                var m = Mouse.current;
                if (m != null)
                {
                    if (m.rightButton.isPressed)
                    {
                        var drag = m.delta.ReadValue();
                        yaw += drag.x * 0.25f;
                        pitch = Mathf.Clamp(pitch - drag.y * 0.25f, -10f, 70f);
                    }
                    float wheel = m.scroll.ReadValue().y;
                    if (Mathf.Abs(wheel) > 0.01f) distance = Mathf.Clamp(distance - Mathf.Sign(wheel) * 0.4f, 1.5f, 12f);
                }
            }

            if (mode == Mode.Fixed && fixedAnchor != null)
            {
                transform.position = fixedAnchor.position;
                transform.rotation = Quaternion.LookRotation(smoothed - transform.position, Vector3.up);
                return;
            }
            // Readability (QA D-QA-02): when level geometry blocks the Follow view, look for the nearest clear angle around the
            // body (8 directions, normal and low pitch, e.g. out of a low-ceiling alcove), keep that side, and use the low pitch only
            // while needed. Orbit keeps the user's angle. A view still blocked is pulled in front of the obstruction (camera boom).
            // The camera glides to its new spot, so a change of side never jumps. The actor never blocks.
            float usePitch = pitch;
            if (mode == Mode.Follow && Blocked(smoothed, yaw, pitch, distance, out _))
            {
                float bestYaw = yaw, bestPitch = pitch, bestClear = -1f;
                foreach (float p in new[] { pitch, LowPitch })
                    foreach (float off in SearchOffsets)
                    {
                        Blocked(smoothed, yaw + off, p, distance, out float clear);
                        if (clear > bestClear + 0.05f) { bestClear = clear; bestYaw = yaw + off; bestPitch = p; }
                        if (clear >= distance) goto found;
                    }
                found:
                yaw = bestYaw;
                usePitch = bestPitch;
            }
            var rot = Quaternion.Euler(usePitch, yaw, 0f);
            float d = Blocked(smoothed, yaw, usePitch, distance, out float hitAt) ? Mathf.Max(0.6f, hitAt - 0.15f) : distance;
            var want = smoothed - rot * Vector3.forward * d;
            camPos = hasCam ? Vector3.Lerp(camPos, want, 1f - Mathf.Exp(-8f * Time.unscaledDeltaTime)) : want;
            hasCam = true;
            transform.SetPositionAndRotation(camPos, Quaternion.LookRotation(smoothed - camPos, Vector3.up));
        }

        const float LowPitch = 4f;
        static readonly float[] SearchOffsets = { 0f, 180f, 90f, -90f, 45f, -45f, 135f, -135f };
        Vector3 camPos;
        bool hasCam;
        static readonly RaycastHit[] Hits = new RaycastHit[16];

        bool Blocked(Vector3 target, float atYaw, float atPitch, float dist, out float hitDistance)
        {
            hitDistance = dist;
            var back = -(Quaternion.Euler(atPitch, atYaw, 0f) * Vector3.forward);
            var actor = reaction != null && reaction.motor != null ? reaction.motor.transform : null;
            int n = Physics.SphereCastNonAlloc(target, 0.2f, back, Hits, dist, ~0, QueryTriggerInteraction.Ignore);
            bool any = false;
            for (int i = 0; i < n; i++)
            {
                var c = Hits[i].collider;
                if (c == null || (actor != null && c.transform.IsChildOf(actor)) || c.GetComponentInParent<Hazard>() != null) continue;
                if (Hits[i].distance <= 0f) continue; // the cast started inside it (e.g. the body lies on it): not a view blocker
                if (Hits[i].distance < hitDistance) hitDistance = Hits[i].distance;
                any = true;
            }
            return any;
        }
    }
}
