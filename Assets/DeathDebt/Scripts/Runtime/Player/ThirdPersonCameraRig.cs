using System;
using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// MOVE-V1 third-person gameplay camera (HCD 2026-11-10: animation is judged in third person). Lab only in V1: only the
    /// Movement Lab builder adds it; production scenes have none (R-ISO-03).
    ///
    /// One camera, one writer: in first person <see cref="CameraComfortController"/> poses the camera, unchanged; while this
    /// rig is in third person or blending, it disables that controller and is the only writer. It never moves the player.
    /// Look is unchanged: yaw is the motor's, pitch is the comfort controller's (the motor still calls AddPitch), so aim is
    /// identical in both views (D1 camera-aligned strafing).
    /// Pose: pivot = player root + third-person pivot height (motor.ThirdPersonPivotHeight, the posture reference height; P07 kept it
    /// separate from the first-person eye) + right-shoulder offset (DR-14); boom back along the view; a sphere
    /// cast pulls the camera in front of walls at once and eases it back out (DR-13). No roll, shake, bob or FOV kick.
    /// V / R3 toggles, blending over <see cref="transitionTime"/>.
    /// </summary>
    [DefaultExecutionOrder(300)] // after the motor, the animation adapter (100) and the body presenter (200)
    [RequireComponent(typeof(Camera))]
    public class ThirdPersonCameraRig : MonoBehaviour
    {
        public FirstPersonPlayerMotor motor;
        public CameraComfortController comfortRig;
        public InputRouter input;
        public ComfortSettingsService comfort;

        [Tooltip("Start the lab in third person (HCD D8).")]
        public bool startInThirdPerson = true;
        [Tooltip("TNC-F06-006 (opt-in, default off): keep third person. The view-toggle input and SetThirdPerson(false) are ignored. " +
                 "Set only in scenes that must stay third person (the F06 isolated HCD course).")]
        public bool lockThirdPerson = false;
        [Tooltip("TEMP. Pivot offset from the eye point in the player's frame (m). +x = right shoulder (DR-14, no swap).")]
        public Vector3 shoulderOffset = new Vector3(0.55f, 0f, 0f);
        [Tooltip("TEMP. Boom length behind the pivot (m).")]
        public float distance = 3f;
        [Tooltip("TEMP. Radius of the camera's collision probe (m).")]
        public float collisionRadius = 0.2f;
        [Tooltip("TEMP. Closest the camera may be pulled in (m).")]
        public float minDistance = 0.6f;
        [Tooltip("TEMP. Seconds to ease back out after a wall stops pulling the camera in (pull-in is immediate).")]
        public float pullOutTime = 0.3f;
        [Tooltip("TEMP. Seconds for the first/third-person blend.")]
        public float transitionTime = 0.25f;
        [Tooltip("Layers the camera collides with.")]
        public LayerMask collisionLayers = ~0;

        public bool IsThirdPerson { get; private set; }
        /// <summary>0 = first person … 1 = third person.</summary>
        public float Blend { get; private set; }
        /// <summary>Boom length in use after collision (m).</summary>
        public float CurrentDistance { get; private set; }
        /// <summary>Raised when the view mode is requested to change (true = third person).</summary>
        public event Action<bool> ViewChanged;

        Camera cam;
        bool explicitlySet;
        readonly RaycastHit[] hits = new RaycastHit[8];

        void Awake()
        {
            cam = GetComponent<Camera>();
            CurrentDistance = distance;
        }

        void Start()
        {
            if (!explicitlySet) SetThirdPerson(startInThirdPerson || lockThirdPerson, instant: true);
        }

        /// <summary>Count of first-person requests refused by <see cref="lockThirdPerson"/> (QA evidence).</summary>
        public int FirstPersonRequestsRefused { get; private set; }

        /// <summary>Switches the view. Instant skips the blend (spawn, tests).</summary>
        public void SetThirdPerson(bool thirdPerson, bool instant = false)
        {
            if (!thirdPerson && lockThirdPerson) { FirstPersonRequestsRefused++; return; }   // TNC-F06-006
            explicitlySet = true;
            bool changed = thirdPerson != IsThirdPerson;
            IsThirdPerson = thirdPerson;
            if (instant)
            {
                Blend = thirdPerson ? 1f : 0f;
                CurrentDistance = distance;
            }
            if (comfortRig != null)
            {
                if (thirdPerson) comfortRig.enabled = false;               // this rig writes from now on
                else if (instant) comfortRig.enabled = true;               // first person at once: hand back now
            }
            if (changed || instant) ViewChanged?.Invoke(thirdPerson);
        }

        void Update()
        {
            if (input != null && input.View != null && input.View.WasPressedThisFrame())
            {
                if (lockThirdPerson) { FirstPersonRequestsRefused++; if (!IsThirdPerson) SetThirdPerson(true); }   // TNC-F06-006
                else SetThirdPerson(!IsThirdPerson);
            }
        }

        void LateUpdate()
        {
            if (motor == null || comfortRig == null) return;
            float dt = Time.deltaTime;
            float target = IsThirdPerson ? 1f : 0f;
            Blend = Mathf.MoveTowards(Blend, target, dt / Mathf.Max(0.01f, transitionTime));
            var rotation = Quaternion.Euler(-comfortRig.Pitch, motor.Yaw, 0f);
            var player = motor.transform;
            Vector3 eye = player.position + Vector3.up * motor.StanceEyeHeight;          // first-person camera point (blend start/end)
            Vector3 pivotBase = player.position + Vector3.up * motor.ThirdPersonPivotHeight; // P07: third-person pivot keeps its own height

            if (Blend <= 0f && !IsThirdPerson)
            {
                if (!comfortRig.enabled)
                {
                    // Blend finished: place the first-person pose ourselves this frame (the comfort controller's LateUpdate
                    // already ran), then hand the camera back. From the next frame only the comfort controller writes.
                    transform.SetPositionAndRotation(eye, rotation);
                    comfortRig.enabled = true;
                    CurrentDistance = distance;
                }
                return;
            }
            comfortRig.enabled = false;

            Vector3 pivot = pivotBase + Quaternion.Euler(0f, motor.Yaw, 0f) * shoulderOffset;

            // Keep the pivot itself out of walls (shoulder against a wall), then the boom.
            pivot = pivotBase + (pivot - pivotBase).normalized * Clear(pivotBase, pivot - pivotBase, (pivot - pivotBase).magnitude);
            Vector3 back = rotation * Vector3.back;
            float free = Clear(pivot, back, distance);
            if (free < CurrentDistance) CurrentDistance = free; // pull in at once
            else CurrentDistance = Mathf.MoveTowards(CurrentDistance, free, distance / Mathf.Max(0.01f, pullOutTime) * dt);
            // P04 D4: minDistance is only a preference. It never pushes the camera past the collision-safe distance; when the
            // free distance is shorter, the camera falls back toward the pivot instead of entering geometry.
            CurrentDistance = Mathf.Min(Mathf.Clamp(CurrentDistance, Mathf.Min(minDistance, distance), distance), free);
            Vector3 tpPos = pivot + back * CurrentDistance;
            // Belt and braces: if the probe started inside something (the sweep cannot see colliders it starts in), step back
            // toward the pivot until the camera sphere is clear.
            for (int i = 0; i < 8 && CurrentDistance > 0f && Overlaps(tpPos); i++)
            {
                CurrentDistance = Mathf.Max(0f, CurrentDistance - Mathf.Max(0.1f, CurrentDistance * 0.25f));
                tpPos = pivot + back * CurrentDistance;
            }

            float k = Mathf.SmoothStep(0f, 1f, Blend);
            transform.SetPositionAndRotation(Vector3.Lerp(eye, tpPos, k), rotation);
            if (comfort != null) cam.fieldOfView = comfort.FieldOfView; // FOV only from settings
        }

        readonly Collider[] overlaps = new Collider[8];

        /// <summary>True if a camera-sized sphere at <paramref name="p"/> overlaps level geometry (not the player).
        /// <paramref name="staticOnly"/> (TNC-A6-R02 WP-03 C1b): colliders on a Rigidbody (sweeper arms, pistons, doors) do not count.</summary>
        bool Overlaps(Vector3 p, bool staticOnly = false)
        {
            int n = Physics.OverlapSphereNonAlloc(p, collisionRadius * 0.95f, overlaps, collisionLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                if (overlaps[i].transform.IsChildOf(motor.transform)) continue;
                if (staticOnly && overlaps[i].attachedRigidbody != null) continue;
                return true;
            }
            return false;
        }

        /// <summary>Free distance along <paramref name="dir"/> before the probe sphere touches level geometry (0 if the probe starts inside).</summary>
        float Clear(Vector3 origin, Vector3 dir, float maxDistance)
        {
            if (maxDistance <= 1e-4f) return 0f;
            // Initially inside static geometry: no safe boom from here. WP-03 C1b: a moving hazard passing through the head no longer
            // collapses the boom onto the pivot (inside the hazard); the sweep below skips colliders it starts in, and the step-back in
            // LateUpdate still keeps the camera sphere itself out of every collider, moving ones included.
            if (Overlaps(origin, staticOnly: true)) return 0f;
            dir.Normalize();
            int n = Physics.SphereCastNonAlloc(origin, collisionRadius, dir, hits, maxDistance, collisionLayers, QueryTriggerInteraction.Ignore);
            float best = maxDistance;
            for (int i = 0; i < n; i++)
            {
                var h = hits[i];
                if (h.collider.transform.IsChildOf(motor.transform)) continue; // the player's own capsule and body
                if (h.distance <= 0f && h.point == Vector3.zero) continue;    // started inside: ignore, the next probe handles it
                best = Mathf.Min(best, h.distance);
            }
            return Mathf.Max(0f, best);
        }
    }
}
