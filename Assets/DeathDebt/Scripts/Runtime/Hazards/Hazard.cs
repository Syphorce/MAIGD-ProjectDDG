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
    /// TNC-ENV-01 (opt-in through <see cref="HazardRegistry"/>): solid level geometry can also end the flight, with no damage.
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

        // ---- world geometry (TNC-ENV-01). Configured by HazardRegistry before each launch; mask 0 = legacy pass-through. ----
        /// <summary>Clearance added around the trigger box when sweeping against geometry (m).</summary>
        public const float GeometrySkin = 0.02f;
        static readonly RaycastHit[] SweepHits = new RaycastHit[64];
        static readonly Collider[] OverlapHits = new Collider[64];
        int blockingMask;
        bool cullAtArenaRadius = true;
        Transform ignoreRoot;
        Bounds triggerBounds; // hazard-local union of the trigger colliders (the volume that can damage)

        /// <summary>The solid collider that stopped this flight (null unless it ended on geometry). Reset at every launch.</summary>
        public Collider BlockedBy { get; private set; }
        /// <summary>Contact point on <see cref="BlockedBy"/> (world); the hazard's position if it was smothered at launch.</summary>
        public Vector3 BlockPoint { get; private set; }
        /// <summary>True when the launch pose itself already overlapped solid geometry: the shot never became active in physics.</summary>
        public bool SmotheredAtLaunch { get; private set; }
        /// <summary>World half extents of the box swept against geometry: the trigger union plus <see cref="GeometrySkin"/>.</summary>
        public Vector3 GeometryHalfExtents => Vector3.Scale(triggerBounds.extents, Abs(transform.lossyScale)) + Vector3.one * GeometrySkin;

        /// <summary>
        /// Opt-in geometry rules for the next launch. <paramref name="geometryMask"/> 0 keeps the legacy behaviour (level geometry is
        /// ignored). <paramref name="cullAtRadius"/> false drops the circular-arena edge rule (lifetime and geometry still end the flight).
        /// <paramref name="launcher"/>: the firing cannon; its own colliders never stop its shot (the muzzle starts inside it).
        /// </summary>
        public void ConfigureWorld(int geometryMask, bool cullAtRadius, Transform launcher = null)
        {
            blockingMask = geometryMask;
            cullAtArenaRadius = cullAtRadius;
            ignoreRoot = launcher;
        }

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
            BlockedBy = null;
            SmotheredAtLaunch = false;
            SetHidden(false);
            IsActive = true;
            // A muzzle already inside solid cover would let the trigger touch a player behind it on the very next physics
            // step, before any sweep runs. Such a shot stays inactive; HazardRegistry finishes it right after the launch event.
            if (blockingMask != 0 && LaunchPoseBlocked()) return;
            gameObject.SetActive(true);
        }

        bool LaunchPoseBlocked()
        {
            var rot = transform.rotation;
            int n = Physics.OverlapBoxNonAlloc(transform.position + rot * Vector3.Scale(triggerBounds.center, transform.lossyScale),
                                               GeometryHalfExtents, OverlapHits, rot, blockingMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                if (!Blocks(OverlapHits[i])) continue;
                BlockedBy = OverlapHits[i];
                BlockPoint = transform.position;
                SmotheredAtLaunch = true;
                return true;
            }
            return false;
        }

        // Hazard-space bounds of every mesh (outline included, for the viewer check) and of the trigger colliders (for geometry).
        // Renderer/Collider.bounds are unreliable while inactive, so both come from local shape data.
        void CacheShape()
        {
            renderers = GetComponentsInChildren<Renderer>(true);
            bool any = false;
            foreach (var mf in GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                Encapsulate(ref localBounds, ref any, mf.transform, mf.sharedMesh.bounds);
            }
            bool anyTrigger = false;
            foreach (var c in GetComponentsInChildren<Collider>(true))
            {
                if (!c.isTrigger) continue;
                if (c is BoxCollider bc) Encapsulate(ref triggerBounds, ref anyTrigger, bc.transform, new Bounds(bc.center, bc.size));
                else if (c is MeshCollider mc && mc.sharedMesh != null) Encapsulate(ref triggerBounds, ref anyTrigger, mc.transform, mc.sharedMesh.bounds);
                else if (c is SphereCollider sc) Encapsulate(ref triggerBounds, ref anyTrigger, sc.transform, new Bounds(sc.center, Vector3.one * sc.radius * 2f));
                else if (c is CapsuleCollider cc) Encapsulate(ref triggerBounds, ref anyTrigger, cc.transform, new Bounds(cc.center, new Vector3(cc.radius * 2f, cc.height, cc.radius * 2f)));
            }
            if (!anyTrigger) triggerBounds = localBounds; // no trigger found: fall back to the visible shape
        }

        void Encapsulate(ref Bounds into, ref bool any, Transform space, Bounds b)
        {
            for (int i = 0; i < 8; i++)
            {
                var corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                var p = transform.InverseTransformPoint(space.TransformPoint(corner));
                if (!any) { into = new Bounds(p, Vector3.zero); any = true; }
                else into.Encapsulate(p);
            }
        }

        static Vector3 Abs(Vector3 v) => new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));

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
            var from = flight.Position;
            flight.Step(Time.deltaTime, target.position + aimOffset);
            var rot = Quaternion.LookRotation(flight.Direction, Vector3.up);
            // Geometry is checked here, before the next physics step evaluates the trigger, so a blocked hazard never
            // reaches a pose past (or inside) the obstacle and cannot touch (damage) a player behind it.
            if (blockingMask != 0 && SweptIntoGeometry(from, flight.Position, rot, out var stopAt))
            {
                transform.SetPositionAndRotation(stopAt, rot);
                Finish();
                return;
            }
            transform.SetPositionAndRotation(flight.Position, rot);
            if (flight.IsExpired || (cullAtArenaRadius && ReachedWall())) Finish();
        }

        /// <summary>
        /// Sweeps the trigger box (end-of-frame orientation, plus skin) along this frame's path. The nearest solid collider it
        /// touches, including one it starts inside (something moved into it), stops the flight.
        /// </summary>
        bool SweptIntoGeometry(Vector3 from, Vector3 to, Quaternion rot, out Vector3 stopAt)
        {
            stopAt = to;
            var delta = to - from;
            float dist = delta.magnitude;
            if (dist < 1e-5f) return false; // paused / timeScale 0: nothing moved
            var dir = delta / dist;
            var offset = rot * Vector3.Scale(triggerBounds.center, transform.lossyScale);
            int n = Physics.BoxCastNonAlloc(from + offset, GeometryHalfExtents, dir, SweepHits, rot, dist, blockingMask, QueryTriggerInteraction.Ignore);
            int best = -1;
            for (int i = 0; i < n; i++)
            {
                if (!Blocks(SweepHits[i].collider)) continue;
                if (best < 0 || SweepHits[i].distance < SweepHits[best].distance) best = i;
            }
            if (best < 0) return false;
            var hit = SweepHits[best];
            BlockedBy = hit.collider;
            BlockPoint = hit.distance > 0f ? hit.point : from; // a start-overlap reports no contact point
            stopAt = from + dir * hit.distance;
            return true;
        }

        /// <summary>
        /// What can stop a hazard: any solid (non-trigger) collider on the blocking layers except the player (hits are the
        /// trigger's job), the firing cannon (its muzzle starts inside it), hazards, and anything under a <see cref="HazardPassThrough"/>.
        /// </summary>
        bool Blocks(Collider c)
        {
            if (c == null || c.isTrigger || c.transform.IsChildOf(transform)) return false;
            if (ignoreRoot != null && c.transform.IsChildOf(ignoreRoot)) return false;
            if (c.GetComponentInParent<FirstPersonPlayerMotor>() != null) return false;
            if (c.GetComponentInParent<HazardPassThrough>() != null) return false;
            return c.GetComponentInParent<Hazard>() == null;
        }

        bool ReachedWall()
        {
            var flat = new Vector3(flight.Position.x, 0f, flight.Position.z);
            return flat.magnitude > arenaRadius - definition.size * 0.5f && Vector3.Dot(flat, flight.Direction) > 0f;
        }

        /// <summary>
        /// TNC-NPC-001 (opt-in, set by <see cref="HazardRegistry"/> per launch): when non-null, a contact is routed to the
        /// contestant whose motor was touched (true = counted, the hazard finishes). Null (production) = the original handler.
        /// </summary>
        Func<Hazard, FirstPersonPlayerMotor, bool> contactRouter;
        internal void SetContactRouter(Func<Hazard, FirstPersonPlayerMotor, bool> router) => contactRouter = router;

        /// <summary>The motor this hazard is homing on / was aimed at (TNC-NPC-001 telemetry; the player in production).</summary>
        public Transform Target => target;

        void OnTriggerEnter(Collider other)
        {
            if (!IsActive) return;
            var motor = other.GetComponentInParent<FirstPersonPlayerMotor>();
            if (motor == null) return;
            bool counted = contactRouter != null ? contactRouter(this, motor) : hitHandler != null && hitHandler(this);
            if (counted) Finish();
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
            contactRouter = null;
            callback?.Invoke(this);
        }
    }
}
