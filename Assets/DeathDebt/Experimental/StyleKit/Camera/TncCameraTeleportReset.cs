using UnityEngine;

namespace DeathDebt.Experimental.StyleKit
{
    /// <summary>
    /// TNC-A6-R02 WP-03 audit risk 5 (presentation only). <see cref="FirstPersonPlayerMotor.Teleport"/> (respawn, section reset, lab
    /// package start, the ragdoll get-up hand-off) moves the player instantly, but <see cref="ThirdPersonCameraRig"/> keeps the boom
    /// length it had at the OLD place. If that boom was short (a wall behind the old spot), the camera starts too close at the new
    /// place and eases out over up to pullOutTime (measured: lab package start, boom 0.8 m carried from z 15 to z 17, the camera
    /// slid 0.9 m forward and back within 0.2 s).
    ///
    /// This component notices the jump (root moved further in one frame than any locomotion can) and, before the rig's
    /// LateUpdate, re-applies the CURRENT view through the rig's own public API (SetThirdPerson(true, instant: true)), which resets
    /// the boom to full length; the rig then pulls it in at once to whatever is free at the new place. Nothing else changes:
    /// same view, same pitch/yaw, the rig still owns the pose. It acts only when the rig is settled in third person (blend 1), so
    /// a V-toggle blend, first person, a locked rig's refusals and the rig's Start-time view choice are never touched.
    /// ViewChanged (raised by that call) has no subscribers in the project (checked 2026-11-23).
    ///
    /// Put it on the gameplay camera next to the rig. Execution order 290: before ThirdPersonCameraRig (300).
    /// </summary>
    [DefaultExecutionOrder(290)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Camera))]
    public sealed class TncCameraTeleportReset : MonoBehaviour
    {
        [Tooltip("A root move longer than this in one frame (m) counts as a teleport. TEMP. Safe range 1-3.")]
        public float teleportDistance = 1.5f;
        [Tooltip("Fastest the player can really travel (m/s, launch pads included). A move longer than this x frame time also has to be " +
                 "exceeded, so a frame hitch is never taken for a teleport. TEMP. Safe range 20-60.")]
        public float maxTravelSpeed = 30f;
        [Tooltip("Optional. The gameplay third-person rig. Empty = the ThirdPersonCameraRig on this object, found when it appears.")]
        public ThirdPersonCameraRig rig;

        // ---- QA receipts (read-only) ----------------------------------------------------------------------------------
        public bool Bound { get { return rig != null && rig.motor != null; } }
        /// <summary>Teleports seen (root jumps above the limit).</summary>
        public int TeleportsSeen { get; private set; }
        /// <summary>Boom resets applied (teleports seen while the rig was settled in third person).</summary>
        public int BoomResets { get; private set; }
        /// <summary>Length of the last root jump counted as a teleport (m).</summary>
        public float LastJump { get; private set; }

        Vector3 lastRoot;
        bool hasLast;
        float nextBindTry;

        void OnEnable()
        {
            hasLast = false;
        }

        void LateUpdate()
        {
            if (!Bound)
            {
                if (Time.unscaledTime < nextBindTry) return;
                nextBindTry = Time.unscaledTime + 0.5f;
                if (rig == null) rig = GetComponent<ThirdPersonCameraRig>();
                if (!Bound) return;
                hasLast = false;
            }
            Vector3 root = rig.motor.transform.position;
            if (hasLast && Time.deltaTime > 0f)
            {
                float jump = Vector3.Distance(root, lastRoot);
                float limit = Mathf.Max(teleportDistance, maxTravelSpeed * Time.deltaTime);
                if (jump > limit)
                {
                    TeleportsSeen++;
                    LastJump = jump;
                    if (rig.isActiveAndEnabled && rig.IsThirdPerson && rig.Blend >= 1f)
                    {
                        rig.SetThirdPerson(true, instant: true);   // boom back to full length; the rig pulls it in to the free length this frame
                        BoomResets++;
                    }
                }
            }
            lastRoot = root;
            hasLast = true;
        }

        void OnValidate()
        {
            teleportDistance = Mathf.Max(0.5f, teleportDistance);
            maxTravelSpeed = Mathf.Max(1f, maxTravelSpeed);
        }
    }
}
