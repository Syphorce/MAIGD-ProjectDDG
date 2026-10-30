using System;
using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// A launched hazard in the world. Moves by its <see cref="HazardFlight"/> in scaled time (so pause freezes it),
    /// faces only its heading (no decorative spin), and finishes on expiry, at the wall, or when a hit is accepted.
    /// A rejected hit (e.g. during immunity) lets it fly on; it damages at most once.
    /// While the camera is inside (or touching) the hazard its renderers are hidden: seen from inside, the outline
    /// shell would black out the whole view (GDD §8: no full-screen flashes). Collision is unaffected.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class Hazard : MonoBehaviour
    {
        public HazardDefinition definition;
        [Tooltip("Renderers hide while the camera is within this distance of the hazard's bounds (> camera near clip).")]
        [Min(0f)] public float viewerClearance = 0.15f;

        HazardFlight flight;
        Transform target, viewer;
        float arenaRadius;
        Func<Hazard, bool> hitHandler;
        Action<Hazard> finished;
        Renderer[] renderers;
        bool hidden;

        public HazardFlight Flight => flight;
        public bool IsActive { get; private set; }
        /// <summary>True while hidden because the camera is inside it.</summary>
        public bool IsHiddenFromViewer => hidden;

        /// <summary>Added to the player's position for homing (cannon launches target the body, not the feet).</summary>
        Vector3 aimOffset;

        public void Launch(HazardFlight newFlight, Transform playerTarget, float radius, Func<Hazard, bool> onHit,
                           Action<Hazard> onFinished, Transform cameraViewer = null, Vector3 bodyAimOffset = default)
        {
            aimOffset = bodyAimOffset;
            flight = newFlight;
            target = playerTarget;
            viewer = cameraViewer;
            arenaRadius = radius;
            hitHandler = onHit;
            finished = onFinished;
            transform.SetPositionAndRotation(flight.Position, Quaternion.LookRotation(flight.Direction, Vector3.up));
            if (renderers == null) CacheShape();
            SetHidden(false);
            IsActive = true;
            gameObject.SetActive(true);
        }

        // Hazard-space bounds of every mesh (outline included). Renderer.bounds is unreliable while inactive/hidden.
        void CacheShape()
        {
            renderers = GetComponentsInChildren<Renderer>(true);
            bool any = false;
            foreach (var mf in GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                var b = mf.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var p = transform.InverseTransformPoint(mf.transform.TransformPoint(corner));
                    if (!any) { localBounds = new Bounds(p, Vector3.zero); any = true; }
                    else localBounds.Encapsulate(p);
                }
            }
        }

        Bounds localBounds;

        // After all movement (player, camera, hazard) for the frame; also runs while paused.
        void LateUpdate()
        {
            if (!IsActive || viewer == null) return;
            var local = transform.InverseTransformPoint(viewer.position);
            SetHidden(localBounds.SqrDistance(local) <= viewerClearance * viewerClearance);
        }

        void SetHidden(bool hide)
        {
            if (hidden == hide && renderers != null) return;
            hidden = hide;
            foreach (var r in renderers) r.enabled = !hide;
        }

        void Update()
        {
            if (!IsActive) return;
            flight.Step(Time.deltaTime, target.position + aimOffset);
            transform.SetPositionAndRotation(flight.Position, Quaternion.LookRotation(flight.Direction, Vector3.up));
            if (flight.IsExpired || ReachedWall()) Finish();
        }

        bool ReachedWall()
        {
            var flat = new Vector3(flight.Position.x, 0f, flight.Position.z);
            return flat.magnitude > arenaRadius - definition.size * 0.5f && Vector3.Dot(flat, flight.Direction) > 0f;
        }

        void OnTriggerEnter(Collider other)
        {
            if (!IsActive || other.GetComponentInParent<FirstPersonPlayerMotor>() == null) return;
            if (hitHandler != null && hitHandler(this)) Finish();
        }

        /// <summary>Removes the hazard from play and returns it to its pool. Idempotent.</summary>
        public void Finish()
        {
            if (!IsActive) return;
            IsActive = false;
            gameObject.SetActive(false);
            var callback = finished;
            finished = null;
            hitHandler = null;
            callback?.Invoke(this);
        }
    }
}
