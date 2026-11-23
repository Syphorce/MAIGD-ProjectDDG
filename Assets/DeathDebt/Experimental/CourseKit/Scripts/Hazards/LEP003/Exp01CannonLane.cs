using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt.Experimental.CourseKit.Hazards
{
    /// <summary>
    /// TNC-LEP-003 S04 EXP-01: a <b>data-only</b> description of the M07 Crossfire Atrium Linear Cannon firing lane, placed on the
    /// M07 module root by <c>Exp01CrossfireAtriumBuilder</c>. It has no Update, no physics and no gameplay effect.
    /// <para>Why it exists: the parallel cannon lane (S05) and the EXP-01 PlayMode tests need the lane geometry at runtime
    /// (mount pose, muzzle band, gating zone, cover colliders, protected cells, routes) without referencing the editor-only
    /// builder assembly. One serialized copy written by the builder is the single source for both.</para>
    /// <para>Frame: every <c>*Local</c> value is module-local (origin = entry socket at floor level, +Z = travel, +X = player's
    /// right), i.e. relative to this transform. All values are TEMP (not HCD approved).</para>
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Exp01CannonLane : MonoBehaviour
    {
        [Tooltip("Lane id passed to Lep003Hooks.PlaceLinearCannon.")]
        public string laneId = "EXP01.LANE.C1";
        [Tooltip("M07.MNT.C1: floor-level mount pose. Its +Z is the REST aim, yaw 125° (inside the Rev B fan 104.04°–153.43°, bisector " +
                 "128.7°). The rest yaw does not affect reach or cover: the cannon turns to the player before each shot. TEMP.")]
        public Transform mount;
        [Tooltip("Muzzle height above the mount floor (m): read from the placed cannon's muzzles at build time (S05 PBX-06: 0.775). " +
                 "The cover analysis holds for any muzzle height in [muzzleHeightMin, muzzleHeightMax]. TEMP.")]
        public float muzzleHeight = 0.775f;
        public float muzzleHeightMin = 0.6f;
        public float muzzleHeightMax = 1.2f;
        [Tooltip("Largest sideways offset of a muzzle from the aim line through the mount axis (m). The cover analysis samples a disc of " +
                 "this radius. A muzzle further FORWARD along the aim line does not matter: its line to the target is part of the same line. TEMP.")]
        public float muzzleRadius = 0.45f;
        [Tooltip("Half the projectile size (m): Linear cube 0.55 m → 0.275.")]
        public float projectileHalfSize = 0.275f;
        [Tooltip("Firing fan through the bay window (yaw degrees, 0 = +Z). Anything outside it hits the bay walls.")]
        public float fanYawMin = 104f, fanYawMax = 153.4f;
        [Tooltip("Longest possible flight from the muzzle to a module wall (m), for the quiet-window rule C-4.")]
        public float maxFlightMetres = 21.9f;

        [Tooltip("Layers that can stop a shot. MUST equal the scene HazardRegistry.blockingLayers (CharacterLab: Default only); " +
                 "call SyncFromRegistry at runtime. With ~0, colliders on other layers would count as cover the real shot ignores.")]
        public LayerMask blockingLayers = 1;

        [Header("Real projectile (swept box) — used for the exposure / threat metric")]
        [Tooltip("Barrel tip sideways offset from the aim line (m); S05 PBX-06 = 0.323 (measured at build time).")]
        public float barrelSide = 0.323f;
        [Tooltip("Barrel tip distance ahead of the mount axis along the aim (m); S05 PBX-06 = 0.069 + 0.62 = 0.689.")]
        public float barrelForward = 0.689f;
        [Tooltip("Half extent of the box Hazard sweeps against geometry (m): 0.55/2 + Hazard.GeometrySkin 0.02 = 0.295.")]
        public float geometryHalfExtent = 0.295f;
        [Tooltip("Centre distance at which the projectile trigger touches a standing capsule (m): 0.275 + 0.35 = 0.625.")]
        public float hitDistance = 0.625f;

        [Header("Target region (recommended cannon gating zone: the H10 grid, module-local)")]
        public Vector3 gridZoneCenterLocal = new Vector3(0f, 1.25f, 8f);
        public Vector3 gridZoneSizeLocal = new Vector3(12f, 2.5f, 10f);

        [Header("H10 grid in this module (module-local)")]
        public Vector3 gridOriginLocal = new Vector3(0f, 0f, 3f);
        public int columns = 6, rows = 5;
        public float tileSize = 2f;
        public string[] blockedCells = { "C1", "E3" };
        [Tooltip("Cells where every capsule-centre position is shadowed from every muzzle sample (offline arithmetic + PlayMode ray test).")]
        public string[] protectedCells = new string[0];

        [Header("Routes (module-local feet positions)")]
        public Vector3[] standardRouteLocal = new Vector3[0];
        public Vector3[] coverRouteLocal = new Vector3[0];
        [Tooltip("Cover route: index i of the ONE segment (i → i+1) that is allowed to be exposed (the short hop). −1 = none.")]
        public int coverRouteExposedSegment = -1;
        [Tooltip("Index of the last landing waypoint before the grid (staging point) in both routes.")]
        public int stagingIndex = 3;

        [Header("Cover and cannon")]
        [Tooltip("Cover blocking volumes (pylons P1/P2, entry baffle). Walls also block but are not listed.")]
        public Collider[] cover = new Collider[0];
        [Tooltip("The cannon root placed by the cannon lane (or the inert placeholder). Its colliders never count as cover.")]
        public GameObject cannonRoot;
        public bool cannonIsPlaceholder;

        static readonly RaycastHit[] Hits = new RaycastHit[64];
        static readonly RaycastHit[] BoxHits = new RaycastHit[64];

        public Vector3 LocalToWorld(Vector3 local) { return transform.TransformPoint(local); }

        /// <summary>
        /// Copies the scene registry's real blocking rule. Returns false (and leaves the mask unchanged) when the registry is
        /// missing or <c>geometryBlocksHazards</c> is off: then no geometry stops a shot and every cover claim of this lane is void.
        /// </summary>
        public bool SyncFromRegistry(HazardRegistry registry)
        {
            if (registry == null || !registry.geometryBlocksHazards) return false;
            blockingLayers = registry.blockingLayers;
            return true;
        }

        public bool InGridZone(Vector3 world)
        {
            return new Bounds(gridZoneCenterLocal, gridZoneSizeLocal).Contains(transform.InverseTransformPoint(world));
        }

        /// <summary>Module-local centre of a cell such as "C4" (row letter A.. along +Z, column 1.. along +X).</summary>
        public bool TryCellCenterLocal(string cell, out Vector3 local)
        {
            local = Vector3.zero;
            if (string.IsNullOrEmpty(cell) || cell.Length < 2) return false;
            int r = char.ToUpperInvariant(cell[0]) - 'A';
            int c;
            if (!int.TryParse(cell.Substring(1), out c)) return false;
            c -= 1;
            if (r < 0 || r >= rows || c < 0 || c >= columns) return false;
            local = gridOriginLocal + new Vector3((c + 0.5f) * tileSize - columns * tileSize * 0.5f, 0f, (r + 0.5f) * tileSize);
            return true;
        }

        /// <summary>Muzzle sample <paramref name="sample"/> (0 = mount axis, 1..8 = ring of <see cref="muzzleRadius"/>) at a height.</summary>
        public Vector3 MuzzleSampleWorld(int sample, float height)
        {
            Vector3 c = mount != null ? mount.position : transform.position;
            Vector3 off = Vector3.zero;
            if (sample > 0)
            {
                float a = (sample - 1) * Mathf.PI * 2f / 8f;
                off = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * muzzleRadius;
            }
            return new Vector3(c.x, (mount != null ? mount.position.y : transform.position.y) + height, c.z) + off;
        }

        /// <summary>
        /// True when something that stops a Linear Cannon projectile lies on the segment. Mirrors <c>Hazard.Blocks</c>: solid
        /// (non-trigger) colliders count, except anything under a HazardPassThrough (the bay grille), the player, a Hazard, or
        /// the cannon root itself.
        /// </summary>
        public bool IsBlocked(Vector3 from, Vector3 to, out Collider blocker)
        {
            float distance;
            return IsBlocked(from, to, out blocker, out distance);
        }

        /// <summary>As <see cref="IsBlocked(Vector3, Vector3, out Collider)"/>, plus the distance from <paramref name="from"/> to the blocker.</summary>
        public bool IsBlocked(Vector3 from, Vector3 to, out Collider blocker, out float distance)
        {
            blocker = null;
            distance = float.PositiveInfinity;
            Vector3 d = to - from;
            float len = d.magnitude;
            if (len < 1e-4f) return false;
            int n = Physics.RaycastNonAlloc(from, d / len, Hits, len, blockingLayers.value, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                var c = Hits[i].collider;
                if (!StopsShots(c)) continue;
                if (Hits[i].distance < best) { best = Hits[i].distance; blocker = c; }
            }
            if (blocker != null) distance = best;
            return blocker != null;
        }

        public bool StopsShots(Collider c)
        {
            if (c == null || c.isTrigger) return false;
            if (cannonRoot != null && c.transform.IsChildOf(cannonRoot.transform)) return false;
            if (c.GetComponentInParent<HazardPassThrough>() != null) return false;
            if (c.GetComponentInParent<FirstPersonPlayerMotor>() != null) return false;
            return c.GetComponentInParent<Hazard>() == null;
        }

        /// <summary>World position of barrel tip <paramref name="side"/> (−1 / +1) when the cannon aims at <paramref name="targetFeetWorld"/>
        /// (S05 aiming: the aim pivot turns toward the target; tips ±barrelSide sideways, barrelForward ahead), at the muzzle height.</summary>
        public Vector3 BarrelMuzzleWorld(Vector3 targetFeetWorld, int side)
        {
            Vector3 c = mount != null ? mount.position : transform.position;
            Vector3 f = targetFeetWorld - c; f.y = 0f;
            f = f.sqrMagnitude > 1e-8f ? f.normalized : Vector3.forward;
            Vector3 r = new Vector3(f.z, 0f, -f.x);
            return c + f * barrelForward + r * (barrelSide * Mathf.Sign(side)) + Vector3.up * muzzleHeight;
        }

        /// <summary>
        /// Real-projectile reach (the S05 / Hazard metric): the projectile's geometry box (half <see cref="geometryHalfExtent"/>,
        /// oriented along the flight) is swept flat from the barrel tip toward the target until its centre is
        /// <see cref="hitDistance"/> from the target's axis. True when nothing that stops shots (as <c>Hazard.Blocks</c>) is touched,
        /// i.e. the shot can reach the player's capsule. A start overlap counts as blocked, as in <c>Hazard.LaunchPoseBlocked</c>.
        /// </summary>
        public bool BoxReaches(Vector3 muzzleWorld, Vector3 targetFeetWorld)
        {
            Vector3 to = new Vector3(targetFeetWorld.x, muzzleWorld.y, targetFeetWorld.z) - muzzleWorld;
            float len = to.magnitude;
            if (len <= hitDistance) return true;
            Vector3 dir = to / len;
            var half = Vector3.one * geometryHalfExtent;
            int n = Physics.BoxCastNonAlloc(muzzleWorld, half, dir, BoxHits, Quaternion.LookRotation(dir, Vector3.up), len - hitDistance, blockingLayers.value,
                                            QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++) if (StopsShots(BoxHits[i].collider)) return false;
            return true;
        }

        /// <summary>How many of the two barrels can reach a standing player at <paramref name="targetFeetWorld"/> (0, 1 or 2).</summary>
        public int BarrelsReaching(Vector3 targetFeetWorld)
        {
            int k = 0;
            if (BoxReaches(BarrelMuzzleWorld(targetFeetWorld, -1), targetFeetWorld)) k++;
            if (BoxReaches(BarrelMuzzleWorld(targetFeetWorld, +1), targetFeetWorld)) k++;
            return k;
        }

        /// <summary>A target point (feet position) is shadowed when the flat line at <paramref name="height"/> from EVERY muzzle
        /// sample to it is blocked (Linear shots keep the muzzle height).</summary>
        public bool IsShadowed(Vector3 targetFeetWorld, float height)
        {
            Collider b;
            for (int s = 0; s <= 8; s++)
            {
                var m = MuzzleSampleWorld(s, height);
                var t = new Vector3(targetFeetWorld.x, m.y, targetFeetWorld.z);
                if (!IsBlocked(m, t, out b)) return false;
            }
            return true;
        }

        /// <summary>World feet positions along a module-local polyline, every <paramref name="step"/> metres.</summary>
        public void SampleRoute(Vector3[] routeLocal, float step, List<Vector3> into, int fromIndex = 0, int toIndex = -1)
        {
            if (routeLocal == null || routeLocal.Length == 0) return;
            if (toIndex < 0 || toIndex >= routeLocal.Length) toIndex = routeLocal.Length - 1;
            for (int i = fromIndex; i < toIndex; i++)
            {
                Vector3 a = routeLocal[i], b = routeLocal[i + 1];
                int k = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(a, b) / step));
                for (int j = 0; j < k; j++) into.Add(LocalToWorld(Vector3.Lerp(a, b, j / (float)k)));
            }
            into.Add(LocalToWorld(routeLocal[toIndex]));
        }

        void OnDrawGizmosSelected()
        {
            if (mount == null) return;
            Gizmos.color = new Color(1f, 0.85f, 0.15f, 0.9f);
            Vector3 m = mount.position + Vector3.up * muzzleHeight;
            for (float y = fanYawMin; y <= fanYawMax + 0.01f; y += (fanYawMax - fanYawMin) / 6f)
                Gizmos.DrawRay(m, transform.rotation * (Quaternion.Euler(0f, y, 0f) * Vector3.forward) * maxFlightMetres);
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = new Color(1f, 0.3f, 0.3f, 0.25f);
            Gizmos.DrawWireCube(gridZoneCenterLocal, gridZoneSizeLocal);
            Gizmos.color = new Color(0.3f, 1f, 0.5f, 0.9f);
            for (int i = 0; coverRouteLocal != null && i + 1 < coverRouteLocal.Length; i++)
                Gizmos.DrawLine(coverRouteLocal[i] + Vector3.up * 0.1f, coverRouteLocal[i + 1] + Vector3.up * 0.1f);
        }
    }
}
