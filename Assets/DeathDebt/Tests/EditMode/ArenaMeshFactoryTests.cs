using NUnit.Framework;
using UnityEngine;

namespace DeathDebt.Tests
{
    public class ArenaMeshFactoryTests
    {
        static void AssertAllTrianglesFace(Mesh mesh, System.Func<Vector3, Vector3> expectedNormalAt)
        {
            var v = mesh.vertices;
            var t = mesh.triangles;
            for (int i = 0; i < t.Length; i += 3)
            {
                Vector3 a = v[t[i]], b = v[t[i + 1]], c = v[t[i + 2]];
                var n = Vector3.Cross(b - a, c - a);
                var centroid = (a + b + c) / 3f;
                Assert.Greater(Vector3.Dot(n, expectedNormalAt(centroid)), 0f, $"{mesh.name} triangle {i / 3} faces the wrong way");
            }
        }

        [Test]
        public void FloorDisk_FacesUp_AtFloorHeight()
        {
            var m = ArenaMeshFactory.Disk("f", 13f, 64, 0f, faceUp: true);
            AssertAllTrianglesFace(m, _ => Vector3.up);
            Assert.AreEqual(0f, m.bounds.center.y, 1e-5f);
            Object.DestroyImmediate(m);
        }

        [Test]
        public void CeilingDisk_FacesDown_AtCeilingHeight()
        {
            var m = ArenaMeshFactory.Disk("c", 13f, 64, 3.6f, faceUp: false);
            AssertAllTrianglesFace(m, _ => Vector3.down);
            Assert.AreEqual(3.6f, m.bounds.max.y, 1e-5f);
            Object.DestroyImmediate(m);
        }

        [Test]
        public void InnerWall_FacesCenter_SpansFloorToCeiling()
        {
            var m = ArenaMeshFactory.InnerWall("w", 13f, 3.6f, 64);
            AssertAllTrianglesFace(m, p => -new Vector3(p.x, 0f, p.z));
            Assert.AreEqual(0f, m.bounds.min.y, 1e-5f);
            Assert.AreEqual(3.6f, m.bounds.max.y, 1e-5f);
            Object.DestroyImmediate(m);
        }

        [Test]
        public void InnerWall_FacesLieAtNominalRadius()
        {
            const int segments = 64;
            var m = ArenaMeshFactory.InnerWall("w", 13f, 3.6f, segments);
            var v = m.vertices;
            for (int i = 0; i < v.Length; i += 4)
            {
                // Midpoint of each segment's bottom edge is the closest point of the flat face to the center.
                var mid = (v[i] + v[i + 1]) * 0.5f;
                Assert.AreEqual(13f, new Vector2(mid.x, mid.z).magnitude, 1e-3f);
            }
            Object.DestroyImmediate(m);
        }

        [Test]
        public void Annulus_HasRequestedRadii()
        {
            var m = ArenaMeshFactory.Annulus("r", 3.925f, 4.075f, 96, 0.002f, faceUp: true);
            AssertAllTrianglesFace(m, _ => Vector3.up);
            foreach (var p in m.vertices)
            {
                float r = new Vector2(p.x, p.z).magnitude;
                Assert.That(Mathf.Abs(r - 3.925f) < 1e-3f || Mathf.Abs(r - 4.075f) < 1e-3f, $"radius {r}");
            }
            Object.DestroyImmediate(m);
        }

        [Test]
        public void AngleZero_PointsNorth()
        {
            var m = ArenaMeshFactory.Disk("f", 10f, 4, 0f, faceUp: true);
            var first = m.vertices[1];
            Assert.AreEqual(0f, first.x, 1e-4f);
            Assert.Greater(first.z, 0f);
            Object.DestroyImmediate(m);
        }
    }
}
