using NUnit.Framework;
using UnityEngine;

namespace DeathDebt.Tests
{
    public class HazardMeshFactoryTests
    {
        /// <summary>Every triangle's front face must point away from the solid (outward from its centroid side).</summary>
        static void AssertClosedOutward(Mesh m, System.Func<Vector3, Vector3, bool> facesOut)
        {
            var v = m.vertices; var t = m.triangles;
            for (int i = 0; i < t.Length; i += 3)
            {
                Vector3 a = v[t[i]], b = v[t[i + 1]], c = v[t[i + 2]];
                var n = Vector3.Cross(b - a, c - a);
                Assert.IsTrue(facesOut((a + b + c) / 3f, n), $"{m.name} triangle {i / 3} faces inward");
            }
        }

        [Test]
        public void Box_HasEdgeLength_AndFacesOutward()
        {
            var m = HazardMeshFactory.Box("cube", 0.55f);
            Assert.AreEqual(0.55f, m.bounds.size.x, 1e-4f);
            Assert.AreEqual(0.55f, m.bounds.size.y, 1e-4f);
            Assert.AreEqual(0.55f, m.bounds.size.z, 1e-4f);
            Assert.AreEqual(Vector3.zero, m.bounds.center);
            AssertClosedOutward(m, (p, n) => Vector3.Dot(p, n) > 0f);
            Object.DestroyImmediate(m);
        }

        [Test]
        public void Cone_PointsAlongPlusZ_WithRequestedLength()
        {
            var m = HazardMeshFactory.Cone("cone", 0.7f, 0.22f);
            Assert.AreEqual(0.7f, m.bounds.size.z, 1e-4f);
            Assert.AreEqual(0.44f, m.bounds.size.x, 0.01f);
            float maxZ = float.MinValue; Vector3 tip = Vector3.zero;
            foreach (var p in m.vertices) if (p.z > maxZ) { maxZ = p.z; tip = p; }
            Assert.AreEqual(0f, tip.x, 1e-4f); Assert.AreEqual(0f, tip.y, 1e-4f);
            Assert.AreEqual(0.35f, maxZ, 1e-4f, "Apex leads at +Z");
            // Convex solid around its axis midpoint: outward faces point away from the axis center.
            AssertClosedOutward(m, (p, n) => Vector3.Dot(p - new Vector3(0f, 0f, -0.1f), n) > 0f);
            Object.DestroyImmediate(m);
        }

        [Test]
        public void Crescent_HasDiameter_HornsUp_HollowOpen()
        {
            var m = HazardMeshFactory.Crescent("moon", 0.65f, 0.12f);
            Assert.AreEqual(0.65f, m.bounds.size.x, 0.02f, "Width ≈ diameter");
            Assert.AreEqual(0.12f, m.bounds.size.z, 1e-4f, "Thickness along travel axis");
            Assert.AreEqual(-0.325f, m.bounds.min.y, 1e-3f, "Bottom of the outer disc");
            // The disc center lies in the hollow: no material there.
            HazardMeshFactory.CrescentArcs(0.65f, 24, out var outer, out var inner);
            Assert.Greater(outer[0].y, 0f, "Horn tips point up");
            Assert.AreEqual(outer[0], inner[0], "Arcs meet at a horn tip");
            float innerBottom = float.MaxValue;
            foreach (var p in inner) innerBottom = Mathf.Min(innerBottom, p.y);
            Assert.Less(innerBottom, 0f, "Hollow dips below the center");
            Assert.Greater(innerBottom, -0.325f + 0.15f, "Crescent band is at least 15 cm thick at the bottom");
            Object.DestroyImmediate(m);
        }

        [Test]
        public void Crescent_FrontAndBackFacesPointAlongTravelAxis()
        {
            var m = HazardMeshFactory.Crescent("moon", 0.65f, 0.12f);
            var v = m.vertices; var t = m.triangles;
            int front = 0, back = 0;
            for (int i = 0; i < t.Length; i += 3)
            {
                var n = Vector3.Cross(v[t[i + 1]] - v[t[i]], v[t[i + 2]] - v[t[i]]).normalized;
                float z = (v[t[i]].z + v[t[i + 1]].z + v[t[i + 2]].z) / 3f;
                if (Mathf.Abs(z - 0.06f) < 1e-4f) { Assert.Greater(n.z, 0.99f); front++; }
                if (Mathf.Abs(z + 0.06f) < 1e-4f) { Assert.Less(n.z, -0.99f); back++; }
            }
            Assert.Greater(front, 0); Assert.AreEqual(front, back);
            Object.DestroyImmediate(m);
        }
    }
}
