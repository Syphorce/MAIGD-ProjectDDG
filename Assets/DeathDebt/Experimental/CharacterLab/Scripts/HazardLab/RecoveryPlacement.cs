using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt.Experimental
{
    /// <summary>
    /// TNC-HAZLAB-01 (lab only, TEMP): where a fallen actor may stand up. Every candidate needs walkable ground under it, a clear
    /// standing capsule (the player's own capsule size) and a clear line from the fallen hips (so it never stands up on the
    /// other side of a wall). Order: straight under the hips → the nearest clear spot on rings around the hips → the last spot
    /// the actor stood safely → Blocked (the caller keeps the ragdoll and tries again; nothing is ever forced upright inside
    /// geometry). The actor's own colliders, triggers and hazards are ignored.
    /// </summary>
    public static class RecoveryPlacement
    {
        public enum Method { Direct, Nearby, LastSafe, Blocked }

        public struct Result
        {
            public Method method;
            /// <summary>Feet position for the standing capsule (valid unless Blocked).</summary>
            public Vector3 position;
            public int probes;
            public string note;
            public bool Relocated => method == Method.Nearby || method == Method.LastSafe;
        }

        /// <summary>Extra lift of the test capsule's bottom sphere above the ground (a capsule touching the floor always reads blocked).</summary>
        public const float GroundLift = 0.06f;
        public const float OutOfWorldY = -10f;

        static readonly RaycastHit[] Hits = new RaycastHit[32];
        static readonly Collider[] Overlaps = new Collider[32];

        public static Result Find(Vector3 hips, Vector3? lastSafe, float height, float radius, float searchRadius, float maxSlopeDeg,
                                  Func<Collider, bool> ignore)
        {
            var r = new Result { method = Method.Blocked };
            float minNormalY = Mathf.Cos(maxSlopeDeg * Mathf.Deg2Rad);
            if (hips.y > OutOfWorldY)
            {
                if (TryAt(hips, hips, height, radius, minNormalY, ignore, ref r, out var p))
                {
                    r.method = Method.Direct; r.position = p; r.note = "under hips";
                    return r;
                }
                // Rings, nearest first: 12 directions per ring.
                for (float ring = 0.35f; ring <= searchRadius + 1e-3f; ring += 0.35f)
                    for (int i = 0; i < 12; i++)
                    {
                        float a = i * Mathf.PI / 6f;
                        var probe = hips + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * ring;
                        if (TryAt(probe, hips, height, radius, minNormalY, ignore, ref r, out p))
                        {
                            r.method = Method.Nearby; r.position = p; r.note = $"ring {ring:F2} m";
                            return r;
                        }
                    }
            }
            if (lastSafe.HasValue && TryAt(lastSafe.Value + Vector3.up * 0.3f, null, height, radius, minNormalY, ignore, ref r, out var safe))
            {
                r.method = Method.LastSafe; r.position = safe; r.note = hips.y <= OutOfWorldY ? "out of world" : "no clear spot near the body";
                return r;
            }
            r.note = "no clear standing spot";
            return r;
        }

        /// <summary>Ground under <paramref name="probe"/>, then a clear standing capsule there, then a clear line from the hips.</summary>
        static bool TryAt(Vector3 probe, Vector3? hips, float height, float radius, float minNormalY, Func<Collider, bool> ignore,
                          ref Result r, out Vector3 feet)
        {
            r.probes++;
            feet = default;
            if (!Ground(probe, minNormalY, ignore, out feet)) return false;
            if (!CapsuleClear(feet, height, radius, ignore)) return false;
            if (hips.HasValue && !LineClear(hips.Value + Vector3.up * 0.15f, feet + Vector3.up * Mathf.Min(1f, height * 0.5f), ignore)) return false;
            return true;
        }

        public static bool Ground(Vector3 probe, float minNormalY, Func<Collider, bool> ignore, out Vector3 feet)
        {
            feet = default;
            var from = probe + Vector3.up * 0.6f;
            int n = Physics.RaycastNonAlloc(from, Vector3.down, Hits, 3.5f, ~0, QueryTriggerInteraction.Ignore);
            float best = float.PositiveInfinity;
            bool found = false;
            for (int i = 0; i < n; i++)
            {
                var h = Hits[i];
                if (ignore(h.collider) || h.distance >= best) continue;
                best = h.distance;
                found = h.normal.y >= minNormalY;
                feet = h.point;
            }
            return found;
        }

        public static bool CapsuleClear(Vector3 feet, float height, float radius, Func<Collider, bool> ignore)
        {
            var bottom = feet + Vector3.up * (radius + GroundLift);
            var top = feet + Vector3.up * Mathf.Max(radius + GroundLift, height - radius);
            int n = Physics.OverlapCapsuleNonAlloc(bottom, top, radius, Overlaps, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++) if (!ignore(Overlaps[i])) return false;
            return true;
        }

        static bool LineClear(Vector3 a, Vector3 b, Func<Collider, bool> ignore)
        {
            var d = b - a;
            float len = d.magnitude;
            if (len < 1e-4f) return true;
            int n = Physics.RaycastNonAlloc(a, d / len, Hits, len, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++) if (!ignore(Hits[i].collider)) return false;
            return true;
        }

        /// <summary>Default ignore rule: the actor's own colliders, anything under the player root, and hazards.</summary>
        public static Func<Collider, bool> IgnoreActor(Transform actorRoot, HashSet<Collider> extra = null) =>
            c => c == null || (extra != null && extra.Contains(c)) || (actorRoot != null && c.transform.IsChildOf(actorRoot))
                 || c.GetComponentInParent<Hazard>() != null;
    }
}
