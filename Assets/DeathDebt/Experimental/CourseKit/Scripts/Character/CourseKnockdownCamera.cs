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
    /// TNC-A6-R02 WP-03 C4: the follow is a critically damped spring with a speed cap; a side change needs the boom to stay blocked
    /// for sideSwitchHold and then swings round the body instead of cutting across it; moving colliders (Rigidbody: sweeper arms,
    /// pistons, doors) passing between camera and body no longer snap the camera in; optionally (hazardFramingYaw, scene opt-in) the
    /// boom starts turned off "behind the push" so the hazard stays in frame. When the camera starts and stops is unchanged.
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
        [Tooltip("Stiffness of the critically damped follow (1/s): the camera settles in about 5/value seconds without overshoot. " +
                 "Higher = tighter. TEMP. Safe range 2-15.")]
        public float followSharpness = 6f;
        [Tooltip("The camera looks at the body (hips) plus this height (m). TEMP. Safe range 0-1.5.")]
        public float lookHeight = 0.6f;
        [Tooltip("Layers that block the view. Triggers and the player's own capsule and ragdoll never block.")]
        public LayerMask obstructionMask = ~0;
        [Tooltip("If the boom would be pulled closer than this (m), the camera looks for a clearer side of the body. TEMP. Safe range 0.5-3.")]
        public float minDistance = 1.5f;
        [Tooltip("Radius of the camera's collision probe (m). TEMP. Safe range 0.1-0.4.")]
        public float collisionRadius = 0.2f;

        [Header("WP-03 C4 smoothing - TEMP")]
        [Tooltip("Top speed of the camera while it follows (m/s). Caps how far it can travel in one frame. TEMP. Safe range 6-30.")]
        public float maxFollowSpeed = 12f;
        [Tooltip("Seconds the boom must stay blocked before another side is tried, and the least time between two side changes. TEMP. Safe range 0.1-1.")]
        public float sideSwitchHold = 0.3f;
        [Tooltip("Seconds the camera takes to swing round the body to a new side (critically damped). TEMP. Safe range 0.2-1.")]
        public float sideSwingTime = 0.4f;
        [Tooltip("Degrees the boom starts turned away from straight behind the push, toward the side the player was looking from, so the " +
                 "hazard that hit the player stays in frame beside the body. 0 (default) = the previous framing (hazard behind the camera); " +
                 "keep 0 on a camera used as CourseVictoryEmote.victoryCamera (its front view comes from the same 'behind' rule). " +
                 "WP-03 sets 70 on the Sweeper production candidate's knockdown camera. TEMP. Safe range 0-100.")]
        [Range(0f, 120f)] public float hazardFramingYaw = 0f;
        [Tooltip("On: moving colliders (with a Rigidbody: sweeper arms, pistons, doors) passing between the camera and the body neither pull the " +
                 "camera in nor make it change side; the camera only steps in if one reaches the camera itself. Off = every collider blocks (previous behaviour).")]
        public bool movingCollidersSoft = true;

        static readonly float[] SideOffsets = { 90f, -90f, 180f };

        readonly RaycastHit[] hits = new RaycastHit[16];
        readonly Collider[] overlaps = new Collider[16];
        Camera cam;
        Func<Vector3> bodyPoint;
        float boomYaw, targetYaw, yawVelocity;
        float blockedFor, sinceSwitch;
        Vector3 camPos, camVelocity;
        bool gameplayWasEnabled;

        public bool Active { get; private set; }

        // ---- QA ------------------------------------------------------------------------------------
        public int Begins { get; private set; }
        public int SideSwitches { get; private set; }
        /// <summary>Boom length in use after obstruction (m).</summary>
        public float CurrentDistance { get; private set; }
        /// <summary>WP-03: times static geometry between body and camera pulled the camera in at once.</summary>
        public int ObstructionSnaps { get; private set; }
        /// <summary>WP-03: times a moving collider reached the camera itself and the camera stepped in front of it.</summary>
        public int MovingSnaps { get; private set; }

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

            // Behind the push: the player watches the body travel away from the camera. WP-03: turned hazardFramingYaw toward the side
            // the player was looking from, so the hazard (behind the push) is beside the body in frame instead of behind the camera.
            Vector3 d = hitDirection;
            d.y = 0f;
            if (d.sqrMagnitude < 1e-4f && gameplayCamera != null) { d = gameplayCamera.transform.forward; d.y = 0f; }
            float pushYaw = d.sqrMagnitude > 1e-4f ? Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg : transform.eulerAngles.y;
            targetYaw = pushYaw + FramingOffset(pushYaw);

            if (Active) return;   // a repeated Begin only re-aims; the swing to it is smoothed
            Active = true;
            Begins++;
            boomYaw = targetYaw;
            yawVelocity = 0f;
            camVelocity = Vector3.zero;
            blockedFor = 0f;
            sinceSwitch = sideSwitchHold;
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
            bool soft = movingCollidersSoft;

            // Side choice. Only geometry that stays put counts (with movingCollidersSoft), the boom must stay short for sideSwitchHold,
            // and sides change at most once per sideSwitchHold. At Begin (dt == 0) the best side is taken at once, as before.
            sinceSwitch += dt;
            float free = Clear(look, BoomDirection(targetYaw), length, soft);
            if (free < minDistance && free < length)
            {
                blockedFor += dt;
                if (dt <= 0f || (blockedFor >= sideSwitchHold && sinceSwitch >= sideSwitchHold))
                {
                    // Only a short boom is possible on this side: try the other sides and keep the clearest.
                    float bestYaw = targetYaw, bestFree = free;
                    for (int i = 0; i < SideOffsets.Length; i++)
                    {
                        float y = targetYaw + SideOffsets[i];
                        float f = Clear(look, BoomDirection(y), length, soft);
                        if (f > bestFree + 0.05f) { bestFree = f; bestYaw = y; }
                        if (f >= length) break;
                    }
                    if (!Mathf.Approximately(bestYaw, targetYaw))
                    {
                        SideSwitches++;
                        sinceSwitch = 0f;
                        blockedFor = 0f;
                    }
                    targetYaw = bestYaw;
                }
            }
            else blockedFor = 0f;

            // Swing round the body to the chosen side (no straight-line cut through the body).
            if (dt > 0f) boomYaw = Mathf.SmoothDampAngle(boomYaw, targetYaw, ref yawVelocity, Mathf.Max(0.01f, sideSwingTime), Mathf.Infinity, dt);
            else { boomYaw = targetYaw; yawVelocity = 0f; }

            Vector3 dir = BoomDirection(boomYaw);
            CurrentDistance = Mathf.Min(Clear(look, dir, length, soft), length);
            Vector3 want = look + dir * CurrentDistance;

            // Critically damped follow with a speed cap (dt == 0 at Begin: stay where the gameplay camera was and glide out from there).
            if (dt > 0f)
                camPos = Vector3.SmoothDamp(camPos, want, ref camVelocity, 2f / Mathf.Max(0.5f, followSharpness), Mathf.Max(0.5f, maxFollowSpeed), dt);

            // The glide must never pass through a wall: pull in at once when the smoothed position is blocked by static geometry.
            Vector3 toCam = camPos - look;
            float dist = toCam.magnitude;
            if (dist > 1e-3f)
            {
                float clear = Clear(look, toCam, dist, soft);
                if (clear < dist)
                {
                    camPos = look + toCam / dist * clear;
                    camVelocity = Vector3.zero;
                    ObstructionSnaps++;
                }
                else if (soft && OverlapsMoving(camPos))
                {
                    // A moving hazard has reached the camera itself: step in front of it rather than render from inside it.
                    float c2 = Clear(look, toCam, dist, false);
                    if (c2 < dist)
                    {
                        camPos = look + toCam / dist * c2;
                        camVelocity = Vector3.zero;
                        MovingSnaps++;
                    }
                }
            }

            Vector3 view = look - camPos;
            if (view.sqrMagnitude > 1e-6f) transform.SetPositionAndRotation(camPos, Quaternion.LookRotation(view, Vector3.up));
            else transform.position = camPos;
        }

        /// <summary>WP-03: the side (+/- hazardFramingYaw) whose boom starts nearer the gameplay camera, so the opening glide is shortest.</summary>
        float FramingOffset(float pushYaw)
        {
            float a = Mathf.Max(0f, hazardFramingYaw);
            if (a <= 0f) return 0f;
            if (gameplayCamera == null || bodyPoint == null) return a;
            Vector3 body = bodyPoint();
            Vector3 from = gameplayCamera.transform.position;
            float plus = (body + BoomDirection(pushYaw + a) * BoomLength - from).sqrMagnitude;
            float minus = (body + BoomDirection(pushYaw - a) * BoomLength - from).sqrMagnitude;
            return plus <= minus ? a : -a;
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

        /// <summary>
        /// Free distance from <paramref name="origin"/> along <paramref name="dir"/> before the probe touches the level.
        /// <paramref name="staticOnly"/>: colliders on a Rigidbody (moving hazards, doors, props) do not count.
        /// </summary>
        float Clear(Vector3 origin, Vector3 dir, float maxDistance, bool staticOnly)
        {
            if (maxDistance <= 1e-4f) return 0f;
            dir.Normalize();
            int n = Physics.SphereCastNonAlloc(origin, collisionRadius, dir, hits, maxDistance, obstructionMask, QueryTriggerInteraction.Ignore);
            float best = maxDistance;
            for (int i = 0; i < n; i++)
            {
                var c = hits[i].collider;
                if (c == null || CourseActor.Find(c) != null) continue;   // the player's capsule and ragdoll parts
                if (staticOnly && c.attachedRigidbody != null) continue;   // WP-03: a moving hazard passing through the view
                if (hits[i].distance <= 0f) continue;                      // started inside it (the body lies on it): not a view blocker
                if (hits[i].distance < best) best = hits[i].distance;
            }
            return Mathf.Max(0f, best);
        }

        /// <summary>WP-03: true if a moving collider (one on a Rigidbody, not the player) overlaps a camera-sized sphere at <paramref name="p"/>.</summary>
        bool OverlapsMoving(Vector3 p)
        {
            int n = Physics.OverlapSphereNonAlloc(p, collisionRadius * 0.95f, overlaps, obstructionMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var c = overlaps[i];
                if (c == null || c.attachedRigidbody == null || CourseActor.Find(c) != null) continue;
                return true;
            }
            return false;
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
