using UnityEngine;

namespace DeathDebt.Experimental
{
    /// <summary>
    /// TNC-ENV-02 wayfinding: a floating marker over a column of light, with an optional floor ring and a camera-facing label.
    /// Shape, not only colour, tells the kinds apart (works with audio muted): Objective = spinning diamond, Destination =
    /// down arrow + ring, Station = down arrow + label, Start = ring + label only. Visuals are built at run time (no colliders,
    /// so they never block the player or hazards); in Edit mode a gizmo shows where the beacon stands. With Reduce Motion on
    /// (<see cref="ComfortSettingsService.ReduceMotion"/>) it holds still: no bob, no spin. All values TEMP.
    /// </summary>
    [AddComponentMenu("Death Debt/Experimental/Way Beacon (TNC-ENV-02)")]
    public class WayBeacon : MonoBehaviour
    {
        public enum Shape { Objective, Destination, Station, Start }

        public Shape shape = Shape.Objective;
        [Tooltip("Tint (HDR allowed). Alpha sets the light column's opacity.")]
        [ColorUsage(true, true)] public Color color = new Color(1.6f, 1.15f, 0.2f, 0.45f);
        [Tooltip("Unlit transparent material for the light column (tinted per beacon).")]
        public Material beamMaterial;
        [Tooltip("Unlit opaque material for the marker, ring and arrow (tinted per beacon).")]
        public Material solidMaterial;
        [Header("Column of light")]
        public bool showBeam = true;
        [Min(0f)] public float beamHeight = 12f;
        [Min(0.02f)] public float beamWidth = 0.35f;
        [Header("Floating marker")]
        [Min(0f)] public float markerHeight = 3.2f;
        [Min(0.05f)] public float markerSize = 0.8f;
        [Min(0f)] public float bobAmplitude = 0.25f;
        [Min(0f)] public float bobSpeed = 2f;
        [Min(0f)] public float spinDegreesPerSecond = 90f;
        [Header("Floor ring (0 = none)")]
        [Min(0f)] public float ringRadius;
        [Min(0.02f)] public float ringWidth = 0.18f;
        [Header("Label (empty = none)")]
        public string label = "";
        [Min(0f)] public float labelHeight = 4.6f;
        [Min(0.01f)] public float labelSize = 0.12f;
        public Color labelColor = Color.white;
        [Tooltip("Hold still when the player's Reduce Motion comfort setting is on.")]
        public bool respectReduceMotion = true;

        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        Transform built, marker, labelT;
        Renderer[] tinted;
        TextMesh text;
        ComfortSettingsService comfort;
        Camera cam;
        float phase;

        public bool Built => built != null;

        void OnEnable()
        {
            if (!Application.isPlaying) return;
            if (built == null) Build();
            phase = (transform.position.x * 0.37f + transform.position.z * 0.21f) % 6.28f;
        }

        /// <summary>Re-applies Inspector changes (colour, sizes, label) to the built visuals.</summary>
        public void Rebuild()
        {
            if (built != null) Destroy(built.gameObject);
            built = null;
            if (isActiveAndEnabled && Application.isPlaying) Build();
        }

        void Build()
        {
            built = new GameObject("Beacon Visuals (runtime)").transform;
            built.SetParent(transform, false);
            var list = new System.Collections.Generic.List<Renderer>();
            if (showBeam && beamHeight > 0f && shape != Shape.Start)
            {
                var beam = Part(PrimitiveType.Cylinder, "Beam", beamMaterial, list);
                beam.localPosition = new Vector3(0f, beamHeight * 0.5f, 0f);
                beam.localScale = new Vector3(beamWidth, beamHeight * 0.5f, beamWidth);
            }
            if (shape != Shape.Start)
            {
                marker = new GameObject("Marker").transform;
                marker.SetParent(built, false);
                marker.localPosition = new Vector3(0f, markerHeight, 0f);
                var mesh = shape == Shape.Objective ? Diamond() : DownArrow();
                var mr = MeshPart(marker, "Shape", mesh, solidMaterial, list);
                mr.transform.localScale = Vector3.one * markerSize;
            }
            if (ringRadius > 0f)
            {
                var ring = MeshPart(built, "Ring", Ring(ringRadius, ringWidth), solidMaterial, list);
                ring.transform.localPosition = new Vector3(0f, 0.04f, 0f);
            }
            if (!string.IsNullOrEmpty(label))
            {
                labelT = new GameObject("Label").transform;
                labelT.SetParent(built, false);
                labelT.localPosition = new Vector3(0f, shape == Shape.Start ? 1.4f : labelHeight, 0f);
                text = labelT.gameObject.AddComponent<TextMesh>();
                text.text = label;
                text.anchor = TextAnchor.LowerCenter;
                text.alignment = TextAlignment.Center;
                text.fontSize = 64;
                text.characterSize = labelSize;
                text.color = labelColor;
                var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                if (font != null) { text.font = font; labelT.GetComponent<MeshRenderer>().sharedMaterial = font.material; }
            }
            tinted = list.ToArray();
            ApplyColor();
        }

        void ApplyColor()
        {
            if (tinted == null) return;
            var block = new MaterialPropertyBlock();
            foreach (var r in tinted)
            {
                if (r == null) continue;
                r.GetPropertyBlock(block);
                var c = color;
                if (r.name != "Beam") c.a = 1f;
                block.SetColor(BaseColorId, c);
                r.SetPropertyBlock(block);
            }
        }

        /// <summary>Changes the tint at run time (e.g. the driver's per-kind colours).</summary>
        public void SetColor(Color c) { color = c; ApplyColor(); }

        void LateUpdate()
        {
            if (built == null) return;
            if (comfort == null) comfort = FindFirstObjectByType<ComfortSettingsService>();
            bool still = respectReduceMotion && comfort != null && comfort.ReduceMotion;
            if (marker != null)
            {
                float bob = still ? 0f : Mathf.Sin(Time.time * bobSpeed + phase) * bobAmplitude;
                marker.localPosition = new Vector3(0f, markerHeight + bob, 0f);
                marker.localRotation = still ? Quaternion.identity : Quaternion.Euler(0f, Time.time * spinDegreesPerSecond, 0f);
            }
            if (labelT != null)
            {
                if (cam == null || !cam.isActiveAndEnabled) cam = Camera.main != null ? Camera.main : FindFirstObjectByType<Camera>();
                if (cam != null)
                {
                    var away = labelT.position - cam.transform.position;
                    away.y = 0f;
                    if (away.sqrMagnitude > 1e-4f) labelT.rotation = Quaternion.LookRotation(away.normalized, Vector3.up);
                }
            }
        }

        Transform Part(PrimitiveType type, string name, Material mat, System.Collections.Generic.List<Renderer> list)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            var col = go.GetComponent<Collider>();
            if (col != null) Destroy(col);
            go.transform.SetParent(built, false);
            var r = go.GetComponent<Renderer>();
            if (mat != null) r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            list.Add(r);
            return go.transform;
        }

        static Renderer MeshPart(Transform parent, string name, Mesh mesh, Material mat, System.Collections.Generic.List<Renderer> list)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            if (mat != null) r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            list.Add(r);
            return r;
        }

        // ---- procedural meshes (unit size, pivot at the shape's centre) ----

        static Mesh Diamond()
        {
            var v = new[] { new Vector3(0, 0.6f, 0), new Vector3(0.4f, 0, 0), new Vector3(0, 0, 0.4f), new Vector3(-0.4f, 0, 0), new Vector3(0, 0, -0.4f), new Vector3(0, -0.6f, 0) };
            var t = new[] { 0, 2, 1, 0, 3, 2, 0, 4, 3, 0, 1, 4, 5, 1, 2, 5, 2, 3, 5, 3, 4, 5, 4, 1 };
            return Flat(v, t, "Diamond");
        }

        /// <summary>A four-sided arrow pointing down: a square shaft above a pyramid head whose tip is at y = -0.5.</summary>
        static Mesh DownArrow()
        {
            float s = 0.16f, h = 0.42f;
            var v = new[]
            {
                // head base (y 0) and tip
                new Vector3(-h, 0, -h), new Vector3(h, 0, -h), new Vector3(h, 0, h), new Vector3(-h, 0, h), new Vector3(0, -0.5f, 0),
                // shaft bottom (y 0) and top (y 0.55)
                new Vector3(-s, 0, -s), new Vector3(s, 0, -s), new Vector3(s, 0, s), new Vector3(-s, 0, s),
                new Vector3(-s, 0.55f, -s), new Vector3(s, 0.55f, -s), new Vector3(s, 0.55f, s), new Vector3(-s, 0.55f, s),
            };
            var t = new[]
            {
                0, 1, 4, 1, 2, 4, 2, 3, 4, 3, 0, 4, // head sides
                0, 3, 2, 0, 2, 1,                   // head top
                5, 9, 10, 5, 10, 6, 6, 10, 11, 6, 11, 7, 7, 11, 12, 7, 12, 8, 8, 12, 9, 8, 9, 5, // shaft sides
                9, 12, 11, 9, 11, 10,               // shaft top
            };
            return Flat(v, t, "DownArrow");
        }

        static Mesh Ring(float radius, float width)
        {
            const int n = 48;
            var v = new Vector3[n * 2];
            var t = new int[n * 6];
            float rin = Mathf.Max(0.01f, radius - width), rout = radius;
            for (int i = 0; i < n; i++)
            {
                float a = i * Mathf.PI * 2f / n;
                var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                v[i * 2] = d * rin;
                v[i * 2 + 1] = d * rout;
                int j = (i + 1) % n;
                int k = i * 6;
                t[k] = i * 2; t[k + 1] = j * 2; t[k + 2] = i * 2 + 1;
                t[k + 3] = i * 2 + 1; t[k + 4] = j * 2; t[k + 5] = j * 2 + 1;
            }
            var m = new Mesh { name = "Ring", vertices = v, triangles = t };
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        static Mesh Flat(Vector3[] v, int[] t, string name)
        {
            var verts = new Vector3[t.Length];
            var tris = new int[t.Length];
            for (int i = 0; i < t.Length; i++) { verts[i] = v[t[i]]; tris[i] = i; }
            var m = new Mesh { name = name, vertices = verts, triangles = tris };
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        void OnDrawGizmos()
        {
            var c = color; c.a = 1f;
            Gizmos.color = c;
            var p = transform.position;
            if (shape != Shape.Start && showBeam) Gizmos.DrawLine(p, p + Vector3.up * beamHeight);
            if (shape != Shape.Start) Gizmos.DrawWireSphere(p + Vector3.up * markerHeight, markerSize * 0.5f);
            if (ringRadius > 0f)
            {
                const int n = 32;
                for (int i = 0; i < n; i++)
                {
                    float a = i * Mathf.PI * 2f / n, b = (i + 1) * Mathf.PI * 2f / n;
                    Gizmos.DrawLine(p + new Vector3(Mathf.Cos(a), 0.05f, Mathf.Sin(a)) * ringRadius, p + new Vector3(Mathf.Cos(b), 0.05f, Mathf.Sin(b)) * ringRadius);
                }
            }
        }
    }
}
