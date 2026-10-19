using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// Procedural hazard silhouettes (GDD v1.1 §3.1, §5). Every mesh is centered on its origin with the
    /// direction of travel along local +Z, so a hazard's transform forward is its heading.
    /// </summary>
    public static class HazardMeshFactory
    {
        /// <summary>Flat-shaded cube with the given edge length.</summary>
        public static Mesh Box(string name, float edge)
        {
            var b = new Builder();
            float h = edge * 0.5f;
            var c = new[]
            {
                new Vector3(-h, -h, -h), new Vector3(h, -h, -h), new Vector3(h, h, -h), new Vector3(-h, h, -h),
                new Vector3(-h, -h, h), new Vector3(h, -h, h), new Vector3(h, h, h), new Vector3(-h, h, h),
            };
            b.Quad(c[0], c[1], c[2], c[3], Vector3.back);
            b.Quad(c[5], c[4], c[7], c[6], Vector3.forward);
            b.Quad(c[4], c[0], c[3], c[7], Vector3.left);
            b.Quad(c[1], c[5], c[6], c[2], Vector3.right);
            b.Quad(c[3], c[2], c[6], c[7], Vector3.up);
            b.Quad(c[4], c[5], c[1], c[0], Vector3.down);
            return b.Build(name);
        }

        /// <summary>
        /// Outline of a half-moon in the local XY plane with horns pointing up: an outer disc of the given
        /// diameter minus an inner disc offset upward. Returns matching outer and inner arcs (same sample count,
        /// shared end points at the two horn tips).
        /// </summary>
        public static void CrescentArcs(float diameter, int samples, out Vector2[] outer, out Vector2[] inner)
        {
            float R = diameter * 0.5f, r = 0.8f * R, d = 0.45f * R;
            float y = (R * R - r * r + d * d) / (2f * d);
            float x = Mathf.Sqrt(Mathf.Max(0f, R * R - y * y));
            float thetaA = Mathf.Atan2(y, x), thetaB = Mathf.PI - thetaA - 2f * Mathf.PI; // sweep clockwise through the bottom
            float phiA = Mathf.Atan2(y - d, x), phiB = Mathf.PI - phiA - 2f * Mathf.PI;
            outer = new Vector2[samples + 1];
            inner = new Vector2[samples + 1];
            for (int i = 0; i <= samples; i++)
            {
                float t = (float)i / samples;
                float th = Mathf.Lerp(thetaA, thetaB, t), ph = Mathf.Lerp(phiA, phiB, t);
                outer[i] = new Vector2(Mathf.Cos(th) * R, Mathf.Sin(th) * R);
                inner[i] = new Vector2(Mathf.Cos(ph) * r, Mathf.Sin(ph) * r + d);
            }
        }

        /// <summary>Extruded crescent, faces toward ±Z (so the targeted player sees the full half-moon outline).</summary>
        public static Mesh Crescent(string name, float diameter, float thickness, int samples = 24)
        {
            CrescentArcs(diameter, samples, out var outer, out var inner);
            float R = diameter * 0.5f, d = 0.45f * R;
            var innerCenter = new Vector3(0f, d, 0f);
            float hz = thickness * 0.5f;
            var b = new Builder();
            for (int i = 0; i < samples; i++)
            {
                Vector3 o0 = outer[i], o1 = outer[i + 1], n0 = inner[i], n1 = inner[i + 1];
                // Front (+Z) and back (−Z) faces.
                b.Quad(Z(o0, hz), Z(o1, hz), Z(n1, hz), Z(n0, hz), Vector3.forward);
                b.Quad(Z(o0, -hz), Z(o1, -hz), Z(n1, -hz), Z(n0, -hz), Vector3.back);
                // Outer rim faces away from the disc center; inner rim faces into the hollow.
                var outN = ((Vector3)(o0 + o1) * 0.5f).normalized;
                b.Quad(Z(o0, -hz), Z(o1, -hz), Z(o1, hz), Z(o0, hz), outN);
                var inN = (innerCenter - (Vector3)(n0 + n1) * 0.5f).normalized;
                b.Quad(Z(n0, -hz), Z(n1, -hz), Z(n1, hz), Z(n0, hz), inN);
            }
            return b.Build(name);
        }

        /// <summary>Cone with its apex along +Z (pointing where it travels), base cap at −Z.</summary>
        public static Mesh Cone(string name, float length, float baseRadius, int segments = 24)
        {
            var b = new Builder();
            float hz = length * 0.5f;
            var apex = new Vector3(0f, 0f, hz);
            var baseCenter = new Vector3(0f, 0f, -hz);
            for (int i = 0; i < segments; i++)
            {
                float a0 = 2f * Mathf.PI * i / segments, a1 = 2f * Mathf.PI * (i + 1) / segments, am = (a0 + a1) * 0.5f;
                var p0 = new Vector3(Mathf.Cos(a0) * baseRadius, Mathf.Sin(a0) * baseRadius, -hz);
                var p1 = new Vector3(Mathf.Cos(a1) * baseRadius, Mathf.Sin(a1) * baseRadius, -hz);
                // Smooth side: outward normal tilts toward the apex by the cone's slope.
                Vector3 N(float a) => new Vector3(Mathf.Cos(a) * length, Mathf.Sin(a) * length, baseRadius).normalized;
                b.Triangle(p0, p1, apex, N(am), N(a0), N(a1), N(am));
                b.Triangle(baseCenter, p1, p0, Vector3.back);
            }
            return b.Build(name);
        }

        /// <summary>Thin isosceles triangle plate, apex up, faces ±Z (the Cone's warning glyph).</summary>
        public static Mesh TrianglePlate(string name, float height, float width, float thickness)
        {
            var b = new Builder();
            float hz = thickness * 0.5f, hy = height * 0.5f, hx = width * 0.5f;
            Vector2 top = new Vector2(0f, hy), left = new Vector2(-hx, -hy), right = new Vector2(hx, -hy);
            b.Triangle(Z(left, hz), Z(right, hz), Z(top, hz), Vector3.forward);
            b.Triangle(Z(left, -hz), Z(right, -hz), Z(top, -hz), Vector3.back);
            Vector2[] ring = { left, right, top };
            for (int i = 0; i < 3; i++)
            {
                Vector2 p = ring[i], q = ring[(i + 1) % 3];
                var mid = (p + q) * 0.5f;
                b.Quad(Z(p, -hz), Z(q, -hz), Z(q, hz), Z(p, hz), new Vector3(mid.x, mid.y + hy / 3f, 0f).normalized);
            }
            return b.Build(name);
        }

        static Vector3 Z(Vector2 p, float z) => new Vector3(p.x, p.y, z);

        /// <summary>Accumulates triangles, fixing winding so each faces its intended direction.</summary>
        class Builder
        {
            readonly List<Vector3> verts = new List<Vector3>();
            readonly List<Vector3> normals = new List<Vector3>();
            readonly List<int> tris = new List<int>();

            public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 facing)
            {
                Triangle(a, b, c, facing);
                Triangle(a, c, d, facing);
            }

            public void Triangle(Vector3 a, Vector3 b, Vector3 c, Vector3 facing) => Triangle(a, b, c, facing, facing, facing, facing);

            public void Triangle(Vector3 a, Vector3 b, Vector3 c, Vector3 facing, Vector3 na, Vector3 nb, Vector3 nc)
            {
                var cross = Vector3.Cross(b - a, c - a);
                if (cross.sqrMagnitude < 1e-14f) return; // degenerate (e.g. crescent horn tips where arcs meet)
                if (Vector3.Dot(cross, facing) < 0f)
                {
                    (b, c) = (c, b);
                    (nb, nc) = (nc, nb);
                }
                int i = verts.Count;
                verts.Add(a); verts.Add(b); verts.Add(c);
                normals.Add(na); normals.Add(nb); normals.Add(nc);
                tris.Add(i); tris.Add(i + 1); tris.Add(i + 2);
            }

            public Mesh Build(string name)
            {
                var mesh = new Mesh { name = name };
                mesh.SetVertices(verts);
                mesh.SetNormals(normals);
                mesh.SetTriangles(tris, 0);
                mesh.RecalculateBounds();
                return mesh;
            }
        }
    }
}
