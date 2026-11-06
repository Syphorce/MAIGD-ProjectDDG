using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// ART-03 closure: a non-colliding housing volume (art only) behind a wall that is thinner than a wall cannon's buried body.
    /// <see cref="CannonMount"/>'s concealment check accepts the part of the hidden body that extends past the thin surface only
    /// when every such corner lies inside one of these volumes; otherwise it still reports the issue. Gameplay colliders and the
    /// arena boundary are never changed. The volume is local to this transform (so a rotated mount frame works).
    /// </summary>
    public class CannonBacking : MonoBehaviour
    {
        [Tooltip("Volume centre in this transform's local space (m).")]
        public Vector3 localCenter;
        [Tooltip("Volume size in this transform's local space (m).")]
        public Vector3 localSize = Vector3.one;

        public bool Contains(Vector3 worldPoint, float tolerance = 0.02f)
        {
            var p = transform.InverseTransformPoint(worldPoint) - localCenter;
            var h = localSize * 0.5f + Vector3.one * tolerance;
            return Mathf.Abs(p.x) <= h.x && Mathf.Abs(p.y) <= h.y && Mathf.Abs(p.z) <= h.z;
        }

        /// <summary>
        /// QA D3: the volume counts only while the housing art it stands for is really there: an active, enabled renderer under
        /// this transform whose box (the housing is a unit-cube mesh scaled by its transform, as the ART-03 builder makes it)
        /// contains all eight corners of the volume, and whose world bounds do too. The transform is used rather than the
        /// mesh data because static batching replaces a static mesh with a combined one at runtime. A marker left behind after
        /// its housing was removed, hidden, moved or shrunk stops suppressing the concealment warning.
        /// </summary>
        public bool BackedByHousing(out string why, float tolerance = 0.02f)
        {
            foreach (var r in GetComponentsInChildren<MeshRenderer>())
            {
                if (!r.enabled || !r.gameObject.activeInHierarchy || r.transform == transform) continue;
                var world = r.bounds;
                world.Expand(tolerance * 2f);
                var t = r.transform;
                bool all = true;
                for (int i = 0; i < 8 && all; i++)
                {
                    var corner = transform.TransformPoint(localCenter + Vector3.Scale(localSize * 0.5f, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1)));
                    var unit = t.InverseTransformPoint(corner);
                    float h = 0.5f + tolerance / Mathf.Max(1e-3f, Mathf.Min(t.lossyScale.x, Mathf.Min(t.lossyScale.y, t.lossyScale.z)));
                    all = Mathf.Abs(unit.x) <= h && Mathf.Abs(unit.y) <= h && Mathf.Abs(unit.z) <= h && world.Contains(corner);
                }
                if (all) { why = ""; return true; }
            }
            why = $"backing '{name}' has no active housing renderer that fills its volume";
            return false;
        }
    }
}
