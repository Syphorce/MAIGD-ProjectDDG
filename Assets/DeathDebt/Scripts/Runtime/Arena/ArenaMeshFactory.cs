using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// Procedural meshes for the cylindrical arena. Angle 0 points to world +Z (north).
    /// Polygon vertices sit at <see cref="PolygonVertexRadius"/> so every flat face lies exactly
    /// at the nominal radius, matching the box colliders the builder places.
    /// </summary>
    public static class ArenaMeshFactory
    {
        public static float PolygonVertexRadius(float radius, int segments) =>
            radius / Mathf.Cos(Mathf.PI / segments);

        static Vector3 OnCircle(float radius, float angle, float y) =>
            new Vector3(Mathf.Sin(angle) * radius, y, Mathf.Cos(angle) * radius);

        static float Angle(int i, int segments) => 2f * Mathf.PI * i / segments;

        /// <summary>Flat disk at height y, facing up (floor) or down (ceiling).</summary>
        public static Mesh Disk(string name, float radius, int segments, float y, bool faceUp)
        {
            var normal = faceUp ? Vector3.up : Vector3.down;
            var verts = new List<Vector3> { new Vector3(0f, y, 0f) };
            for (int i = 0; i < segments; i++)
                verts.Add(OnCircle(radius, Angle(i, segments), y));

            var tris = new List<int>();
            for (int i = 0; i < segments; i++)
                AddTriangle(tris, verts, 0, 1 + i, 1 + (i + 1) % segments, normal);

            return Build(name, verts, tris, Uniform(verts.Count, normal), PlanarUv(verts));
        }

        /// <summary>Flat ring between inner and outer radius at height y.</summary>
        public static Mesh Annulus(string name, float innerRadius, float outerRadius, int segments, float y, bool faceUp)
        {
            var normal = faceUp ? Vector3.up : Vector3.down;
            var verts = new List<Vector3>();
            for (int i = 0; i < segments; i++)
            {
                float a = Angle(i, segments);
                verts.Add(OnCircle(innerRadius, a, y));
                verts.Add(OnCircle(outerRadius, a, y));
            }

            var tris = new List<int>();
            for (int i = 0; i < segments; i++)
            {
                int i0 = 2 * i, o0 = 2 * i + 1;
                int i1 = 2 * ((i + 1) % segments), o1 = i1 + 1;
                AddTriangle(tris, verts, i0, o0, o1, normal);
                AddTriangle(tris, verts, i0, o1, i1, normal);
            }

            return Build(name, verts, tris, Uniform(verts.Count, normal), PlanarUv(verts));
        }

        /// <summary>Segmented cylinder wall whose faces point toward the arena center.</summary>
        public static Mesh InnerWall(string name, float radius, float height, int segments)
        {
            float vr = PolygonVertexRadius(radius, segments);
            float segmentLength = 2f * vr * Mathf.Sin(Mathf.PI / segments);
            var verts = new List<Vector3>();
            var normals = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();

            for (int i = 0; i < segments; i++)
            {
                float a0 = Angle(i, segments), a1 = Angle(i + 1, segments);
                var inward = -OnCircle(1f, (a0 + a1) * 0.5f, 0f);
                int b = verts.Count;
                verts.Add(OnCircle(vr, a0, 0f));
                verts.Add(OnCircle(vr, a1, 0f));
                verts.Add(OnCircle(vr, a1, height));
                verts.Add(OnCircle(vr, a0, height));
                // Radial (smooth) normals hide the segment seams; winding still uses the flat face direction.
                var n0 = -OnCircle(1f, a0, 0f);
                var n1 = -OnCircle(1f, a1, 0f);
                normals.Add(n0); normals.Add(n1); normals.Add(n1); normals.Add(n0);
                float u0 = i * segmentLength, u1 = u0 + segmentLength;
                uvs.Add(new Vector2(u0, 0f)); uvs.Add(new Vector2(u1, 0f));
                uvs.Add(new Vector2(u1, height)); uvs.Add(new Vector2(u0, height));
                AddTriangle(tris, verts, b, b + 1, b + 2, inward);
                AddTriangle(tris, verts, b, b + 2, b + 3, inward);
            }

            return Build(name, verts, tris, normals, uvs);
        }

        /// <summary>Unity's front face is the side cross(b - a, c - a) points to; swap to face <paramref name="facing"/>.</summary>
        static void AddTriangle(List<int> tris, List<Vector3> verts, int a, int b, int c, Vector3 facing)
        {
            var n = Vector3.Cross(verts[b] - verts[a], verts[c] - verts[a]);
            if (Vector3.Dot(n, facing) >= 0f) { tris.Add(a); tris.Add(b); tris.Add(c); }
            else { tris.Add(a); tris.Add(c); tris.Add(b); }
        }

        static List<Vector3> Uniform(int count, Vector3 n)
        {
            var list = new List<Vector3>(count);
            for (int i = 0; i < count; i++) list.Add(n);
            return list;
        }

        static List<Vector2> PlanarUv(List<Vector3> verts)
        {
            var list = new List<Vector2>(verts.Count);
            foreach (var v in verts) list.Add(new Vector2(v.x, v.z));
            return list;
        }

        static Mesh Build(string name, List<Vector3> verts, List<int> tris, List<Vector3> normals, List<Vector2> uvs)
        {
            var mesh = new Mesh { name = name };
            mesh.SetVertices(verts);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            return mesh;
        }
    }
}
