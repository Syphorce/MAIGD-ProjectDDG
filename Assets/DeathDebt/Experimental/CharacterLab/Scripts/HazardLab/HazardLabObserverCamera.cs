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
        [Tooltip("Follow view only. Off (default): when geometry blocks the camera it is pulled in front of the obstruction and keeps its side, " +
                 "so it never swings round to the player's front during traversal. On: the old readability search (QA D-QA-02) that swings " +
                 "the camera to the nearest clear side, e.g. out of a low-ceiling alcove, and keeps it. TEMP.")]
        public bool flipToClearSide = false;
        [Tooltip("How quickly the camera catches up with the body (1/s).")]
        public float followSharpness = 6f;

        [Header("Look input (TNC-F06-007, lab only, TEMP)")]
        [Tooltip("Set by the Hazard Lab: true while this camera owns mouse / right-stick look (a camera view is active). The player " +
                 "motor's look actions are switched off meanwhile, so the character does not turn.")]
        public bool lookInput;
        [Tooltip("Degrees of orbit per mouse count while the cursor is captured (TEMP).")]
        public float mouseDegreesPerCount = 0.12f;
        [Tooltip("Degrees of orbit per second at full right-stick deflection (TEMP).")]
        public float stickDegreesPerSecond = 140f;

        /// <summary>Set by the lab: the cursor is captured for play, so plain mouse movement orbits.</summary>
        public bool MouseLookCaptured { get; set; }
        /// <summary>Set by the lab: the right stick may orbit (play, or the panel has the mouse; not while paused).</summary>
        public bool StickLookAllowed { get; set; } = true;
        /// <summary>Set by the lab: the panel's screen rect (GUI coordinates, top-left origin). A free mouse over it never moves the camera.</summary>
        public Rect PanelScreenRect { get; set; }
        /// <summary>Set by the lab: horizontal screen position (0–1) where the body is framed, the middle of the area left of the
        /// panel, so the panel never covers the body (0.5 = screen centre, no panel).</summary>
        public float ScreenCenterX { get; set; } = 0.5f;
        /// <summary>QA hook: frames in which look input changed this camera's angle or zoom.</summary>
        public int LookInputFrames { get; private set; }
        /// <summary>QA hook: last frame's look change (degrees yaw, pitch).</summary>
        public Vector2 LastLookDelta { get; private set; }

        Vector3 smoothed;
        bool hasTarget;

        public Camera Camera => GetComponent<Camera>();

        /// <summary>True when a free (uncaptured) mouse is over the lab panel.</summary>
        public bool PointerOverPanel(Vector2 mouseScreen)
        {
            if (PanelScreenRect.width <= 0f) return false;
            var gui = new Vector2(mouseScreen.x, Screen.height - mouseScreen.y);   // Input System: bottom-left origin; IMGUI: top-left
            return PanelScreenRect.Contains(gui);
        }

        /// <summary>
        /// Mouse and right stick → yaw / pitch / zoom (TNC-F06-007). Captured cursor: plain mouse movement orbits. Free cursor (panel
        /// open): only a right-drag outside the panel orbits and the wheel zooms only outside it, so slider drags (left button) and
        /// panel scrolling never move the camera. Fixed mode ignores look input.
        /// </summary>
        void ApplyLook()
        {
            LastLookDelta = Vector2.zero;
            if (mode == Mode.Fixed) return;
            // Without the lab (lookInput false) Orbit keeps its original right-drag + wheel controls.
            bool owns = lookInput || mode == Mode.Orbit;
            if (!owns) return;
            Vector2 look = Vector2.zero;
            float zoom = 0f;
            var m = Mouse.current;
            if (m != null)
            {
                bool over = !MouseLookCaptured && PointerOverPanel(m.position.ReadValue());
                var delta = m.delta.ReadValue();
                if (lookInput && MouseLookCaptured) look += delta * mouseDegreesPerCount;
                else if (m.rightButton.isPressed && !over) look += delta * 0.25f;
                float wheel = m.scroll.ReadValue().y;
                if (Mathf.Abs(wheel) > 0.01f && !over) zoom = -Mathf.Sign(wheel) * 0.4f;
            }
            var g = Gamepad.current;
            if (g != null && lookInput && StickLookAllowed)
                look += g.rightStick.ReadValue() * (stickDegreesPerSecond * Time.unscaledDeltaTime);
            if (look.sqrMagnitude < 1e-8f && zoom == 0f) return;
            float p0 = pitch;
            yaw += look.x;
            pitch = Mathf.Clamp(pitch - look.y, -10f, 70f);
            if (zoom != 0f) distance = Mathf.Clamp(distance + zoom, 1.5f, 12f);
            LastLookDelta = new Vector2(look.x, pitch - p0);
            LookInputFrames++;
        }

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

            ApplyLook();

            if (mode == Mode.Fixed && fixedAnchor != null)
            {
                transform.position = fixedAnchor.position;
                transform.rotation = Framed(Quaternion.LookRotation(smoothed - transform.position, Vector3.up));
                return;
            }
            // Readability (QA D-QA-02): when level geometry blocks the Follow view, look for the nearest clear angle around the
            // body (8 directions, normal and low pitch, e.g. out of a low-ceiling alcove), keep that side, and use the low pitch only
            // while needed. Orbit keeps the user's angle. A view still blocked is pulled in front of the obstruction (camera boom).
            // The camera glides to its new spot, so a change of side never jumps. The actor never blocks.
            float usePitch = pitch;
            if (flipToClearSide && mode == Mode.Follow && Blocked(smoothed, yaw, pitch, distance, out _))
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
            transform.SetPositionAndRotation(camPos, Framed(Quaternion.LookRotation(smoothed - camPos, Vector3.up)));
        }

        /// <summary>Turns the camera about world up so the body sits at <see cref="ScreenCenterX"/> instead of the screen centre.</summary>
        Quaternion Framed(Quaternion look)
        {
            float cx = Mathf.Clamp(ScreenCenterX, 0.15f, 0.5f);
            if (cx >= 0.499f) return look;
            var cam = Camera;
            float halfH = Camera.VerticalToHorizontalFieldOfView(cam.fieldOfView, cam.aspect) * 0.5f * Mathf.Deg2Rad;
            float off = Mathf.Atan((0.5f - cx) * 2f * Mathf.Tan(halfH)) * Mathf.Rad2Deg;
            return Quaternion.AngleAxis(off, Vector3.up) * look;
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
