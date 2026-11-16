using System;
using UnityEngine;

namespace DeathDebt.Experimental.CourseKit
{
    /// <summary>
    /// Follows the ragdolled body while the player is down. The player root (and the gameplay camera on it) stays where the hit
    /// happened, so without this the body can tumble out of view. While active this Camera renders and the gameplay Camera
    /// COMPONENT is off; its GameObject stays active, so its AudioListener and camera scripts keep running untouched.
    /// The UI Toolkit HUD is a screen overlay and does not depend on either camera.
    /// Execution order 400: after the reaction controller (250) has drawn the body and the gameplay camera rigs (300).
    /// </summary>
    [DefaultExecutionOrder(400)]
    [RequireComponent(typeof(Camera))]
    [DisallowMultipleComponent]
    public sealed class CourseKnockdownCamera : MonoBehaviour
    {
        [Tooltip("The player's normal camera. Only its Camera component is switched off while this one shows the body.")]
        public Camera gameplayCamera;
        [Tooltip("Boom length behind the body, horizontally (m). TEMP. Safe range 2.5-8.")]
        public float distance = 4.5f;
        [Tooltip("Camera height above the body (m). TEMP. Safe range 0.5-5.")]
        public float height = 2.2f;
        [Tooltip("How quickly the camera catches up with its target position (1/s). Higher = tighter. TEMP. Safe range 2-15.")]
        public float followSharpness = 6f;
        [Tooltip("The camera looks at the body (hips) plus this height (m). TEMP. Safe range 0-1.5.")]
        public float lookHeight = 0.6f;
        [Tooltip("Layers that block the view. Triggers and the player's own capsule and ragdoll never block.")]
        public LayerMask obstructionMask = ~0;
        [Tooltip("If the boom would be pulled closer than this (m), the camera looks for a clearer side of the body. TEMP. Safe range 0.5-3.")]
        public float minDistance = 1.5f;
        [Tooltip("Radius of the camera's collision probe (m). TEMP. Safe range 0.1-0.4.")]
        public float collisionRadius = 0.2f;

        static readonly float[] SideOffsets = { 90f, -90f, 180f };

        readonly RaycastHit[] hits = new RaycastHit[16];
        Camera cam;
        Func<Vector3> bodyPoint;
        float boomYaw;
        Vector3 camPos;
        bool gameplayWasEnabled;

        public bool Active { get; private set; }

        // ---- QA ------------------------------------------------------------------------------------
        public int Begins { get; private set; }
        public int SideSwitches { get; private set; }
        /// <summary>Boom length in use after obstruction (m).</summary>
        public float CurrentDistance { get; private set; }

        void Awake()
        {
            cam = GetComponent<Camera>();
            if (gameplayCamera == cam)
            {
                // Placed on the gameplay camera itself: switching "the other" camera off would black out the game.
                Debug.LogWarning("[CourseKit] CourseKnockdownCamera must be on its own camera, not on the gameplay camera. It is disabled.", this);
                enabled = false;
                return;
            }
            cam.enabled = false;   // never renders on its own, only between Begin and End
            if (gameplayCamera == null)
                Debug.LogWarning("[CourseKit] CourseKnockdownCamera has no gameplay camera: while the player is down both cameras would render.", this);
            // One listener in the scene: the gameplay camera's.
            var listener = GetComponent<AudioListener>();
            if (listener != null) listener.enabled = false;
        }

        void OnDisable()
        {
            End();
        }

        public void Begin(Func<Vector3> bodyPoint, Vector3 hitDirection)
        {
            if (bodyPoint == null) return;
            if (cam == null) cam = GetComponent<Camera>();
            this.bodyPoint = bodyPoint;

            // Behind the push: the player watches the body travel away from the camera.
            Vector3 d = hitDirection;
            d.y = 0f;
            if (d.sqrMagnitude < 1e-4f && gameplayCamera != null) { d = gameplayCamera.transform.forward; d.y = 0f; }
            boomYaw = d.sqrMagnitude > 1e-4f ? Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg : transform.eulerAngles.y;

            if (Active) return;
            Active = true;
            Begins++;
            if (gameplayCamera != null && gameplayCamera != cam)
            {
                CopySettings(gameplayCamera);
                gameplayWasEnabled = gameplayCamera.enabled;
                // Start where the player was looking from and glide out, so the cut does not jump.
                camPos = gameplayCamera.transform.position;
                cam.enabled = true;
                gameplayCamera.enabled = false;
            }
            else
            {
                gameplayWasEnabled = false;
                camPos = bodyPoint() + BoomDirection(boomYaw) * BoomLength;
                cam.enabled = true;
            }
            Place(0f);
        }

        public void End()
        {
            if (!Active) return;
            Active = false;
            bodyPoint = null;
            if (cam != null) cam.enabled = false;
            if (gameplayCamera != null && gameplayCamera != cam) gameplayCamera.enabled = gameplayWasEnabled;
        }

        void LateUpdate()
        {
            if (!Active) return;
            Place(Time.deltaTime);
        }

        void Place(float dt)
        {
            Vector3 look = bodyPoint() + Vector3.up * lookHeight;
            float length = BoomLength;
            float free = Clear(look, BoomDirection(boomYaw), length);
            if (free < minDistance && free < length)
            {
                // Only a short boom is possible on this side: try the other sides and keep the clearest.
                float bestYaw = boomYaw, bestFree = free;
                for (int i = 0; i < SideOffsets.Length; i++)
                {
                    float y = boomYaw + SideOffsets[i];
                    float f = Clear(look, BoomDirection(y), length);
                    if (f > bestFree + 0.05f) { bestFree = f; bestYaw = y; }
                    if (f >= length) break;
                }
                if (!Mathf.Approximately(bestYaw, boomYaw)) SideSwitches++;
                boomYaw = bestYaw;
                free = bestFree;
            }
            CurrentDistance = Mathf.Min(free, length);
            Vector3 want = look + BoomDirection(boomYaw) * CurrentDistance;

            float k = dt > 0f ? 1f - Mathf.Exp(-followSharpness * dt) : 0f;
            camPos = Vector3.Lerp(camPos, want, k);

            // The glide must never pass through a wall: pull in at once when the smoothed position is blocked.
            Vector3 toCam = camPos - look;
            float dist = toCam.magnitude;
            if (dist > 1e-3f)
            {
                float clear = Clear(look, toCam, dist);
                if (clear < dist) camPos = look + toCam / dist * clear;
            }

            Vector3 view = look - camPos;
            if (view.sqrMagnitude > 1e-6f) transform.SetPositionAndRotation(camPos, Quaternion.LookRotation(view, Vector3.up));
            else transform.position = camPos;
        }

        float BoomLength
        {
            get { return Mathf.Sqrt(distance * distance + height * height); }
        }

        Vector3 BoomDirection(float yaw)
        {
            Vector3 local = new Vector3(0f, height, -distance);
            return local.sqrMagnitude > 1e-6f ? Quaternion.Euler(0f, yaw, 0f) * local.normalized : Vector3.up;
        }

        /// <summary>Free distance from <paramref name="origin"/> along <paramref name="dir"/> before the probe touches the level.</summary>
        float Clear(Vector3 origin, Vector3 dir, float maxDistance)
        {
            if (maxDistance <= 1e-4f) return 0f;
            dir.Normalize();
            int n = Physics.SphereCastNonAlloc(origin, collisionRadius, dir, hits, maxDistance, obstructionMask, QueryTriggerInteraction.Ignore);
            float best = maxDistance;
            for (int i = 0; i < n; i++)
            {
                var c = hits[i].collider;
                if (c == null || CourseActor.Find(c) != null) continue;   // the player's capsule and ragdoll parts
                if (hits[i].distance <= 0f) continue;                      // started inside it (the body lies on it): not a view blocker
                if (hits[i].distance < best) best = hits[i].distance;
            }
            return Mathf.Max(0f, best);
        }

        void CopySettings(Camera src)
        {
            cam.orthographic = false;
            cam.fieldOfView = src.fieldOfView;
            cam.nearClipPlane = src.nearClipPlane;
            cam.farClipPlane = src.farClipPlane;
            cam.clearFlags = src.clearFlags;
            cam.backgroundColor = src.backgroundColor;
            cam.cullingMask = src.cullingMask;
            cam.depth = src.depth;
            cam.rect = src.rect;
            cam.targetDisplay = src.targetDisplay;
            cam.allowHDR = src.allowHDR;
            cam.allowMSAA = src.allowMSAA;
        }
    }
}
