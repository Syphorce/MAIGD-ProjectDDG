using System.Collections.Generic;
using DeathDebt.Experimental.CourseKit;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-A7 (slide 12): RECOVERABLE pit marker — cyan, moving low-poly water (visual only, no collider). A body that falls in is handled
    /// by its module's own perimeter rule (reset / damage + reset), exactly as before; this only makes "recoverable" readable. Lethal pits
    /// stay open holes (<see cref="L02LethalPit"/> marking). When the owning module's floor COLLAPSES (Pursuit: a collapsed-floor fall is
    /// lethal) the water drains and darkens, so the pit never reads as safe while it is deadly. Values TEMP.
    /// </summary>
    [DisallowMultipleComponent]
    public class TncWater : MonoBehaviour
    {
        [Tooltip("Water surface size (local x × z, metres) and grid resolution (low-poly facets).")]
        public Vector2 size = new Vector2(18f, 20f);
        [Range(2, 48)] public int cells = 14;
        [Tooltip("Wave height (m) and speed.")]
        public float amplitude = 0.12f, speed = 1.3f;
        public Color shallow = new Color(0.1f, 0.85f, 0.95f, 1f), deep = new Color(0.02f, 0.45f, 0.7f, 1f);
        [Tooltip("Metres the surface drops when the module collapses (drain).")]
        public float drainDepth = 6f;

        Mesh mesh; Vector3[] baseVerts, verts; Material mat; L02Module module; float drain;
        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

        void Awake()
        {
            module = GetComponentInParent<L02Module>();
            var mf = GetComponent<MeshFilter>(); if (mf == null) mf = gameObject.AddComponent<MeshFilter>();
            var mr = GetComponent<MeshRenderer>(); if (mr == null) mr = gameObject.AddComponent<MeshRenderer>();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            var sh = Shader.Find("Universal Render Pipeline/Unlit");
            mat = new Material(sh) { name = "TNC Water (runtime)" };
            mat.SetColor(BaseColor, shallow * 1.15f);
            mr.sharedMaterial = mat;
            mesh = BuildFlatShaded(size, cells);
            mf.sharedMesh = mesh;
            baseVerts = mesh.vertices; verts = new Vector3[baseVerts.Length];
        }

        static Mesh BuildFlatShaded(Vector2 s, int n)
        {
            // Unshared vertices per triangle: flat facets (the low-poly look) when the heights move.
            var v = new List<Vector3>(); var t = new List<int>(); var c = new List<Color>();
            float dx = s.x / n, dz = s.y / n, x0 = -s.x * 0.5f, z0 = -s.y * 0.5f;
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    var a = new Vector3(x0 + i * dx, 0f, z0 + j * dz); var b = a + new Vector3(dx, 0f, 0f);
                    var d = a + new Vector3(0f, 0f, dz); var e = a + new Vector3(dx, 0f, dz);
                    int k = v.Count; v.Add(a); v.Add(d); v.Add(e); t.Add(k); t.Add(k + 1); t.Add(k + 2);
                    k = v.Count; v.Add(a); v.Add(e); v.Add(b); t.Add(k); t.Add(k + 1); t.Add(k + 2);
                }
            var m = new Mesh { name = "TNC water grid" };
            m.indexFormat = v.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
            m.SetVertices(v); m.SetTriangles(t, 0); m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }

        void Update()
        {
            if (mesh == null) return;
            float tt = Time.time * speed;
            for (int i = 0; i < baseVerts.Length; i++)
            {
                var p = baseVerts[i];
                p.y = amplitude * (Mathf.Sin(p.x * 0.9f + tt) + Mathf.Cos(p.z * 0.7f + tt * 1.3f)) * 0.5f;
                verts[i] = p;
            }
            mesh.vertices = verts;
            mesh.RecalculateNormals();
            bool dead = module != null && module.Collapsed;
            drain = Mathf.MoveTowards(drain, dead ? 1f : 0f, Time.deltaTime * 0.6f);
            var lp = transform.localPosition; lp.y = BaseY - drain * drainDepth; transform.localPosition = lp;
            float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 1.7f);
            var col = Color.Lerp(Color.Lerp(deep, shallow, pulse) * 1.15f, new Color(0.05f, 0.03f, 0.08f), drain);
            mat.SetColor(BaseColor, col);
        }

        float baseY = float.NaN;
        float BaseY { get { if (float.IsNaN(baseY)) baseY = transform.localPosition.y; return baseY; } }
    }
}
