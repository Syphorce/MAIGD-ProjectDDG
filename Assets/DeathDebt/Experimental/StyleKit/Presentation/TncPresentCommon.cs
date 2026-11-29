using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;
using DeathDebt.Experimental.CourseKit.Hazards;

namespace DeathDebt.Experimental.StyleKit
{
    /// <summary>TNC-A6-R02 WP-03 palette (spec section 1). Hazard-state hues keep the existing semantics (ENV-10, C-04).</summary>
    public static class TncPalette
    {
        static Color H(int rgb) { return new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, 1f); }

        // Base layer
        public static readonly Color Stone = H(0x3A3530);
        public static readonly Color Plank = H(0x5A4632);
        // Show layer
        public static readonly Color BulbWarm = H(0xFFE2B0);      // never yellow
        public static readonly Color Brass = H(0xB08D57);
        public static readonly Color Plum = H(0x9B5DE5);          // branding only, never a hazard state
        // Hazard bodies
        public static readonly Color Neutral = H(0x8A86A8);
        public static readonly Color Gunmetal = H(0x2E2C36);
        public static readonly Color ChevronWhite = H(0xE8E2D6);
        public static readonly Color ChevronBlack = H(0x141216);
        // Hazard state accents
        public static readonly Color Danger = H(0xE5484D);        // can hit now / next
        public static readonly Color Yellow = H(0xFFD23F);        // sweeper Approaching, cannon warning, H15 trim
        public static readonly Color White = Color.white;         // sweeper Imminent, H09 safety halt
        public static readonly Color HotRim = new Color(1f, 0.96f, 0.96f, 1f);
        // Light
        public static readonly Color PracticalWarm = H(0xFFD6A0);
        public static readonly Color OffstageCool = H(0x6F8FB0);
        public static readonly Color DangerLight = H(0xFF5A46);   // red-warm light for red states
        public static readonly Color DarkGlass = H(0x16141C);
        public static readonly Color GhostWhite = new Color(0.92f, 0.95f, 1f, 1f);
    }

    /// <summary>
    /// Shared helpers for the TNC hazard presenters: comfort lookup, the 2 Hz pulse, property-block tinting, greybox concealment,
    /// shell-part creation (no colliders, explicit shadow mode) and generated meshes. Presentation only: nothing here calls a
    /// gameplay API.
    /// </summary>
    public static class TncPresentCommon
    {
        public const string ShellPrefix = "TNC_Shell";
        public static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        public static readonly int ColorId = Shader.PropertyToID("_Color");
        public static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        /// <summary>Round 2: show-bulb diameter on the sweeper hub and H09 plates (m).</summary>
        public const float BulbSize = 0.12f;
        /// <summary>Round 2: HDR emission multiplier of a fully lit bulb (_EmissionColor = BulbWarm x this); the material asset uses the same.</summary>
        public const float BulbEmission = 2.5f;

        // ---- comfort ---------------------------------------------------------------------------------------------------
        static ComfortSettingsService comfort;
        static float nextComfortSearch = -1f;

        /// <summary>
        /// ComfortSettingsService.ReduceMotion (DeathDebt\Scripts\Runtime\Settings\ComfortSettingsService.cs:27; default true via
        /// ComfortDefaults). A missing service counts as false (spec). The lookup is cached and retried at most once per second
        /// while missing (FindAnyObjectByType, no per-frame search).
        /// </summary>
        public static bool ReducedMotion
        {
            get
            {
                if (comfort == null)
                {
                    float now = Time.realtimeSinceStartup;
                    if (now >= nextComfortSearch || nextComfortSearch - now > 2f)
                    {
                        nextComfortSearch = now + 1f;
                        comfort = UnityEngine.Object.FindAnyObjectByType<ComfortSettingsService>();
                    }
                }
                return comfort != null && comfort.ReduceMotion;
            }
        }

        /// <summary>Forget the cached service (tests / scene swaps).</summary>
        public static void ResetComfortCache() { comfort = null; nextComfortSearch = -1f; }

        /// <summary>Smooth sine brightness multiplier (VFX-17): hz clamped to [0, 2], depth to [0, 0.25]; 1 when steady.</summary>
        public static float Pulse(float t, float hz, float depth = 0.25f, bool steady = false)
        {
            if (steady) return 1f;
            hz = Mathf.Clamp(hz, 0f, 2f);
            depth = Mathf.Clamp(depth, 0f, 0.25f);
            return 1f + depth * Mathf.Sin(2f * Mathf.PI * hz * t);
        }

        public static Color Scale(Color c, float k) { return new Color(c.r * k, c.g * k, c.b * k, c.a); }

        /// <summary>Round 6: scales a colour down (hue kept) so its largest channel is ≤ max, alpha 1 (bloom-safe unlit accents).</summary>
        public static Color CapValue(Color c, float max)
        {
            float m = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
            if (m > max && m > 1e-5f) { float k = max / m; c.r *= k; c.g *= k; c.b *= k; }
            c.a = 1f;
            return c;
        }
        public static Color WithAlpha(Color c, float a) { c.a = a; return c; }

        // ---- property blocks ------------------------------------------------------------------------------------------
        /// <summary>Overwrites the renderer's block with _BaseColor/_Color (+ _EmissionColor). Our own parts only.</summary>
        public static void SetTint(Renderer r, MaterialPropertyBlock b, Color baseColor, Color emission)
        {
            if (r == null || b == null) return;
            b.Clear();
            b.SetColor(BaseColorId, baseColor);
            b.SetColor(ColorId, baseColor);
            b.SetColor(EmissionColorId, emission);
            r.SetPropertyBlock(b);
        }

        // ---- concealment ----------------------------------------------------------------------------------------------
        /// <summary>Renderer.enabled = false on every listed renderer (colliders untouched). Returns how many were switched off now.</summary>
        public static int HideRenderers(IList<Renderer> list)
        {
            if (list == null) return 0;
            int n = 0;
            for (int i = 0; i < list.Count; i++)
            {
                var r = list[i];
                if (r != null && r.enabled) { r.enabled = false; n++; }
            }
            return n;
        }

        public static int CountHidden(IList<Renderer> list)
        {
            if (list == null) return 0;
            int n = 0;
            for (int i = 0; i < list.Count; i++) if (list[i] != null && !list[i].enabled) n++;
            return n;
        }

        /// <summary>Restores the greybox (Clear()).</summary>
        public static void ShowRenderers(IList<Renderer> list)
        {
            if (list == null) return;
            for (int i = 0; i < list.Count; i++) if (list[i] != null && !list[i].enabled) list[i].enabled = true;
        }

        public static void SetEnabled(IList<Renderer> list, bool on)
        {
            if (list == null) return;
            for (int i = 0; i < list.Count; i++) { var r = list[i]; if (r != null && r.enabled != on) r.enabled = on; }
        }

        public static void AddRenderer(List<Renderer> into, Transform parent, string childName)
        {
            if (parent == null) return;
            var t = parent.Find(childName);
            var r = t != null ? t.GetComponent<Renderer>() : null;
            if (r != null && !into.Contains(r)) into.Add(r);
        }

        // ---- object lifetime ------------------------------------------------------------------------------------------
        public static void DestroySafe(UnityEngine.Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(o); else UnityEngine.Object.DestroyImmediate(o);
        }

        /// <summary>Destroys only generated (non-asset) meshes.</summary>
        public static void DestroyGeneratedMeshes(List<Mesh> meshes)
        {
            if (meshes == null) return;
            for (int i = 0; i < meshes.Count; i++)
            {
                var m = meshes[i];
                if (m == null) continue;
#if UNITY_EDITOR
                if (UnityEditor.AssetDatabase.Contains(m)) continue;
#endif
                DestroySafe(m);
            }
            meshes.Clear();
        }

        /// <summary>Destroys every direct child of <paramref name="parent"/> named <paramref name="name"/> (renamed first so a deferred
        /// runtime Destroy never collides with a fresh object of the same name).</summary>
        public static int DestroyChildrenNamed(Transform parent, string name)
        {
            if (parent == null) return 0;
            int n = 0;
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                var c = parent.GetChild(i);
                if (c.name != name) continue;
                c.name = name + "_dead";
                c.gameObject.SetActive(false);
                DestroySafe(c.gameObject);
                n++;
            }
            return n;
        }

        /// <summary>Destroys any existing child with this name, then creates a fresh empty child with an identity local transform.</summary>
        public static Transform NewRoot(Transform parent, string name)
        {
            DestroyChildrenNamed(parent, name);
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;
            return go.transform;
        }

        public static Transform Group(Transform parent, string name, Vector3 localPos, Quaternion localRot)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            go.transform.localScale = Vector3.one;
            return go.transform;
        }

        public static void MarkDirty(UnityEngine.Object o)
        {
#if UNITY_EDITOR
            if (o != null && !Application.isPlaying) UnityEditor.EditorUtility.SetDirty(o);
#endif
        }

        // ---- shell parts ----------------------------------------------------------------------------------------------
        /// <summary>
        /// Creates a child with MeshFilter + MeshRenderer (no Collider is ever added), the given material and shadow mode.
        /// Returns null (and counts nothing) when the mesh or material is missing; the caller counts that as a missing asset.
        /// </summary>
        public static MeshRenderer Part(Transform parent, string name, Mesh mesh, Material mat, Vector3 localPos, Quaternion localRot,
                                        Vector3 localScale, ShadowCastingMode shadows, bool receiveShadows = true)
        {
            if (parent == null || mesh == null || mat == null) return null;
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            go.transform.localScale = localScale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = shadows;
            r.receiveShadows = receiveShadows;
            r.lightProbeUsage = LightProbeUsage.BlendProbes;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            return r;
        }

        /// <summary>A box of <paramref name="size"/> centred at <paramref name="center"/> built from a generated mesh with metre-scaled UVs
        /// (consistent PSX texel density); the transform keeps scale 1.</summary>
        public static MeshRenderer BoxPart(Transform parent, string name, TncMeshCache cache, Material mat, Vector3 center, Vector3 size,
                                           Quaternion rot, ShadowCastingMode shadows, float uvPerMetre = 1f)
        {
            if (cache == null) return null;
            return Part(parent, name, cache.Box(size, uvPerMetre), mat, center, rot, Vector3.one, shadows);
        }

        /// <summary>Scales and offsets any mesh so its bounds exactly fill the box (center, size) in the parent's space, rotated by rot.</summary>
        public static MeshRenderer FitPart(Transform parent, string name, Mesh mesh, Material mat, Vector3 center, Vector3 size, Quaternion rot,
                                           ShadowCastingMode shadows)
        {
            if (mesh == null) return null;
            var b = mesh.bounds;
            var s = new Vector3(SafeDiv(size.x, b.size.x), SafeDiv(size.y, b.size.y), SafeDiv(size.z, b.size.z));
            var pos = center - rot * Vector3.Scale(b.center, s);
            return Part(parent, name, mesh, mat, pos, rot, s, shadows);
        }

        static float SafeDiv(float a, float b) { return Mathf.Abs(b) < 1e-5f ? a : a / b; }

        /// <summary>A cylinder (Unity built-in: height 2 on local Y, diameter 1) between two points in parent space.</summary>
        public static MeshRenderer CylinderBetween(Transform parent, string name, Mesh cylinder, Material mat, Vector3 a, Vector3 b, float diameter,
                                                   ShadowCastingMode shadows)
        {
            var d = b - a;
            float len = d.magnitude;
            if (len < 1e-4f) return null;
            var rot = Quaternion.FromToRotation(Vector3.up, d / len);
            return FitPart(parent, name, cylinder, mat, (a + b) * 0.5f, new Vector3(diameter, len, diameter), rot, shadows);
        }

        /// <summary>Removes every Collider under root (shell parts are never solid). Returns how many were removed.</summary>
        public static int StripColliders(GameObject root)
        {
            if (root == null) return 0;
            var cols = root.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++) UnityEngine.Object.DestroyImmediate(cols[i]);
            return cols.Length;
        }

        public static int CountColliders(GameObject root)
        {
            return root == null ? 0 : root.GetComponentsInChildren<Collider>(true).Length;
        }

        public static int CountRenderers(GameObject root)
        {
            return root == null ? 0 : root.GetComponentsInChildren<Renderer>(true).Length;
        }

        public static Light AddLight(Transform parent, string name, LightType type, Vector3 localPos, Quaternion localRot, Color color,
                                     float intensity, float range, float spotAngle = 40f)
        {
            if (parent == null) return null;
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            var l = go.AddComponent<Light>();
            l.type = type;
            l.color = color;
            l.intensity = intensity;
            l.range = range;
            if (type == LightType.Spot) { l.spotAngle = spotAngle; l.innerSpotAngle = spotAngle * 0.6f; }
            l.shadows = LightShadows.None;
            l.renderMode = LightRenderMode.Auto;
#if UNITY_EDITOR
            l.lightmapBakeType = LightmapBakeType.Realtime; // Editor-only API (not in player builds); runtime lights are realtime anyway
#endif
            return l;
        }

        // ---- geometry reads -------------------------------------------------------------------------------------------
        /// <summary>Axis-aligned bounds, in <paramref name="space"/>, of a renderer's mesh (8 transformed corners). Falls back to the world AABB.</summary>
        public static bool TryLocalBounds(Transform space, Renderer r, out Bounds b)
        {
            b = new Bounds();
            if (space == null || r == null) return false;
            var mf = r.GetComponent<MeshFilter>();
            Bounds src; Transform from;
            if (mf != null && mf.sharedMesh != null) { src = mf.sharedMesh.bounds; from = r.transform; }
            else { src = r.bounds; from = null; }
            bool any = false;
            for (int i = 0; i < 8; i++)
            {
                var corner = src.center + Vector3.Scale(src.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                var w = from != null ? from.TransformPoint(corner) : corner;
                var p = space.InverseTransformPoint(w);
                if (!any) { b = new Bounds(p, Vector3.zero); any = true; } else b.Encapsulate(p);
            }
            return any;
        }

        /// <summary>Axis-aligned bounds of a BoxCollider in <paramref name="space"/>.</summary>
        public static bool TryLocalBounds(Transform space, BoxCollider c, out Bounds b)
        {
            b = new Bounds();
            if (space == null || c == null) return false;
            for (int i = 0; i < 8; i++)
            {
                var corner = c.center + Vector3.Scale(c.size * 0.5f, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                var p = space.InverseTransformPoint(c.transform.TransformPoint(corner));
                if (i == 0) b = new Bounds(p, Vector3.zero); else b.Encapsulate(p);
            }
            return true;
        }

        /// <summary>Bounds in <paramref name="space"/> of a unit-cube child (e.g. H09 primitives: size = localScale).</summary>
        public static bool TryLocalBoxOfTransform(Transform space, Transform part, out Bounds b)
        {
            b = new Bounds();
            if (space == null || part == null) return false;
            for (int i = 0; i < 8; i++)
            {
                var corner = new Vector3((i & 1) == 0 ? -0.5f : 0.5f, (i & 2) == 0 ? -0.5f : 0.5f, (i & 4) == 0 ? -0.5f : 0.5f);
                var p = space.InverseTransformPoint(part.TransformPoint(corner));
                if (i == 0) b = new Bounds(p, Vector3.zero); else b.Encapsulate(p);
            }
            return true;
        }

        /// <summary>Scale that cancels the parent's lossy scale (so world-sized children can be authored in metres).</summary>
        public static Vector3 InverseLossy(Transform parent)
        {
            if (parent == null) return Vector3.one;
            var s = parent.lossyScale;
            return new Vector3(SafeDiv(1f, s.x), SafeDiv(1f, s.y), SafeDiv(1f, s.z));
        }

        // ---- private-field reads (presentation only, read-only, cached FieldInfo) -------------------------------------
        static readonly Dictionary<string, FieldInfo> fieldCache = new Dictionary<string, FieldInfo>();

        /// <summary>Reads a private serialized field by name (read-only; never writes). Returns the fallback when absent.</summary>
        public static T ReadField<T>(object o, string name, T fallback)
        {
            if (o == null) return fallback;
            var type = o.GetType();
            string key = type.FullName + "." + name;
            FieldInfo f;
            if (!fieldCache.TryGetValue(key, out f))
            {
                f = type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                fieldCache[key] = f;
            }
            if (f == null) return fallback;
            var v = f.GetValue(o);
            return v is T ? (T)v : fallback;
        }

        // ---- cannon helpers -------------------------------------------------------------------------------------------
        /// <summary>
        /// The muzzle the cannon will fire next. Lep003LinearCannon keeps it in the private int <c>nextMuzzle</c>
        /// (Lep003LinearCannon.cs:112; reset 0 at :189; read at :372 and :475, incremented at :373). Read-only reflection;
        /// <paramref name="fallback"/> is used when the field cannot be read.
        /// </summary>
        public static int PredictNextMuzzle(Lep003LinearCannon c, int fallback)
        {
            if (c == null || c.muzzles == null || c.muzzles.Length == 0) return 0;
            int n = ReadField(c, "nextMuzzle", fallback);
            return ((n % c.muzzles.Length) + c.muzzles.Length) % c.muzzles.Length;
        }

        /// <summary>Index of the muzzle closest to a world point (a fresh projectile sits at its muzzle: Hazard.Launch sets the pose to flight.Position).</summary>
        public static int NearestMuzzle(Lep003LinearCannon c, Vector3 p)
        {
            if (c == null || c.muzzles == null) return -1;
            int best = -1; float bd = float.MaxValue;
            for (int i = 0; i < c.muzzles.Length; i++)
            {
                if (c.muzzles[i] == null) continue;
                float d = (c.muzzles[i].position - p).sqrMagnitude;
                if (d < bd) { bd = d; best = i; }
            }
            return best;
        }

        /// <summary>Trailing short id: "H09-G1" -> "G1", "M09.H15.CORE" -> "CORE".</summary>
        public static string ShortId(string pieceId, string fallback)
        {
            string s = string.IsNullOrEmpty(pieceId) ? fallback : pieceId;
            if (string.IsNullOrEmpty(s)) return "";
            int i = Mathf.Max(s.LastIndexOf('-'), s.LastIndexOf('.'));
            if (i >= 0 && i < s.Length - 1) s = s.Substring(i + 1);
            return s.ToUpperInvariant();
        }
    }

    /// <summary>
    /// Runtime tint group: a fixed set of renderers that always show the same colour. Applies the property block only when the
    /// colour or visibility actually changes (no allocations, no redundant SetPropertyBlock calls).
    /// </summary>
    public sealed class TncTintGroup
    {
        readonly Renderer[] renderers;
        Color lastBase = new Color(-1f, -1f, -1f, -1f), lastEmit = new Color(-1f, -1f, -1f, -1f);
        int lastVisible = -1;

        public TncTintGroup(IList<Renderer> list)
        {
            int n = 0;
            if (list != null) for (int i = 0; i < list.Count; i++) if (list[i] != null) n++;
            renderers = new Renderer[n];
            n = 0;
            if (list != null) for (int i = 0; i < list.Count; i++) if (list[i] != null) renderers[n++] = list[i];
        }

        public int Count { get { return renderers.Length; } }
        public bool Visible { get { return lastVisible == 1; } }

        public void Apply(MaterialPropertyBlock b, Color baseColor, Color emission)
        {
            if (baseColor == lastBase && emission == lastEmit) return;
            lastBase = baseColor; lastEmit = emission;
            for (int i = 0; i < renderers.Length; i++) TncPresentCommon.SetTint(renderers[i], b, baseColor, emission);
        }

        public void SetVisible(bool on)
        {
            int v = on ? 1 : 0;
            if (v == lastVisible)
            {
                // cheap guard: someone else may have toggled one of ours
                for (int i = 0; i < renderers.Length; i++) if (renderers[i] != null && renderers[i].enabled != on) { lastVisible = -1; break; }
                if (lastVisible == v) return;
            }
            lastVisible = v;
            for (int i = 0; i < renderers.Length; i++) if (renderers[i] != null && renderers[i].enabled != on) renderers[i].enabled = on;
        }

        public void Invalidate() { lastBase = new Color(-1f, -1f, -1f, -1f); lastVisible = -1; }
    }

    /// <summary>
    /// Generated meshes for one Build() call: boxes with metre-scaled UVs (shared by identical sizes), merged box sets, flat annuli
    /// and glyph quads. Every created mesh is recorded in <see cref="Created"/> so the presenter can destroy it in Clear().
    /// Meshes created in Edit Mode are saved inside the scene (like ProBuilder meshes).
    /// </summary>
    public sealed class TncMeshCache
    {
        readonly Dictionary<string, Mesh> byKey = new Dictionary<string, Mesh>();
        public readonly List<Mesh> Created = new List<Mesh>();

        static int Q(float v) { return Mathf.RoundToInt(v * 1000f); }

        public Mesh Box(Vector3 size, float uvPerMetre)
        {
            string key = "B" + Q(size.x) + "_" + Q(size.y) + "_" + Q(size.z) + "_" + Q(uvPerMetre);
            Mesh m;
            if (byKey.TryGetValue(key, out m) && m != null) return m;
            m = BoxSet(new[] { new Bounds(Vector3.zero, size) }, uvPerMetre, "TNC_Box_" + size.x.ToString("0.###") + "x" + size.y.ToString("0.###") + "x" + size.z.ToString("0.###"));
            byKey[key] = m;
            return m;
        }

        /// <summary>One mesh made of several axis-aligned boxes (frames, grilles): one renderer instead of many.</summary>
        public Mesh BoxSet(IList<Bounds> boxes, float uvPerMetre, string name)
        {
            var v = new List<Vector3>(boxes.Count * 24);
            var n = new List<Vector3>(boxes.Count * 24);
            var uv = new List<Vector2>(boxes.Count * 24);
            var t = new List<int>(boxes.Count * 36);
            for (int i = 0; i < boxes.Count; i++) AppendBox(boxes[i].center, boxes[i].size, uvPerMetre, v, n, uv, t);
            var m = new Mesh { name = name };
            m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv); m.SetTriangles(t, 0);
            m.RecalculateBounds();
            Created.Add(m);
            return m;
        }

        static readonly Vector3[] FaceN = { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };
        static readonly Vector3[] FaceA = { Vector3.forward, Vector3.back, Vector3.right, Vector3.right, Vector3.left, Vector3.right };

        static void AppendBox(Vector3 c, Vector3 s, float uvs, List<Vector3> v, List<Vector3> n, List<Vector2> uv, List<int> t)
        {
            var h = s * 0.5f;
            for (int f = 0; f < 6; f++)
            {
                var nn = FaceN[f];
                var a = FaceA[f];
                var b = Vector3.Cross(a, nn);              // Cross(b, a) == n -> clockwise front face toward n (Unity winding)
                float hn = Mathf.Abs(Vector3.Dot(h, nn)), ha = Mathf.Abs(Vector3.Dot(h, a)), hb = Mathf.Abs(Vector3.Dot(h, b));
                var fc = c + nn * hn;
                int o = v.Count;
                v.Add(fc - a * ha - b * hb); v.Add(fc - a * ha + b * hb); v.Add(fc + a * ha + b * hb); v.Add(fc + a * ha - b * hb);
                for (int k = 0; k < 4; k++) n.Add(nn);
                float U = 2f * ha * uvs, V = 2f * hb * uvs;
                uv.Add(new Vector2(0f, 0f)); uv.Add(new Vector2(0f, V)); uv.Add(new Vector2(U, V)); uv.Add(new Vector2(U, 0f));
                t.Add(o); t.Add(o + 1); t.Add(o + 2); t.Add(o); t.Add(o + 2); t.Add(o + 3);
            }
        }

        /// <summary>
        /// Tapered tube (truncated cone) along +Y from y = 0 (radius <paramref name="r0"/>) to y = <paramref name="h"/> (radius
        /// <paramref name="r1"/>), smooth sides with <paramref name="sides"/> facets (PSX low poly), u around (<paramref name="uRepeat"/>
        /// repeats), v along (<paramref name="vRepeat"/>), optional flat caps. Used for the cannon barrels, bands and muzzle lip.
        /// </summary>
        public Mesh Frustum(float r0, float r1, float h, int sides, float uRepeat, float vRepeat, bool caps)
        {
            sides = Mathf.Clamp(sides, 6, 64);
            var v = new List<Vector3>(); var n = new List<Vector3>(); var uv = new List<Vector2>(); var t = new List<int>();
            float slope = h > 1e-5f ? (r0 - r1) / h : 0f;
            for (int k = 0; k <= sides; k++)
            {
                float a = 2f * Mathf.PI * k / sides;
                float cs = Mathf.Cos(a), sn = Mathf.Sin(a);
                var nn = new Vector3(cs, slope, sn).normalized;
                v.Add(new Vector3(cs * r0, 0f, sn * r0)); n.Add(nn); uv.Add(new Vector2((float)k / sides * uRepeat, 0f));
                v.Add(new Vector3(cs * r1, h, sn * r1)); n.Add(nn); uv.Add(new Vector2((float)k / sides * uRepeat, vRepeat));
            }
            for (int k = 0; k < sides; k++)
            {
                int b0 = k * 2, t0 = b0 + 1, b1 = b0 + 2, t1 = b0 + 3;
                // (bottom_k, top_k, top_k+1), (bottom_k, top_k+1, bottom_k+1): outward front faces (same winding as the octagon prism)
                t.Add(b0); t.Add(t0); t.Add(t1);
                t.Add(b0); t.Add(t1); t.Add(b1);
            }
            if (caps)
            {
                for (int cap = 0; cap < 2; cap++)
                {
                    float y = cap == 0 ? h : 0f, r = cap == 0 ? r1 : r0;
                    var nn = cap == 0 ? Vector3.up : Vector3.down;
                    int c = v.Count;
                    v.Add(new Vector3(0f, y, 0f)); n.Add(nn); uv.Add(new Vector2(0.5f, 0.5f));
                    for (int k = 0; k <= sides; k++)
                    {
                        float a = 2f * Mathf.PI * k / sides;
                        v.Add(new Vector3(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r)); n.Add(nn); uv.Add(new Vector2(0.5f + 0.5f * Mathf.Cos(a), 0.5f + 0.5f * Mathf.Sin(a)));
                    }
                    for (int k = 0; k < sides; k++)
                    {
                        if (cap == 0) { t.Add(c); t.Add(c + 2 + k); t.Add(c + 1 + k); }
                        else { t.Add(c); t.Add(c + 1 + k); t.Add(c + 2 + k); }
                    }
                }
            }
            var m = new Mesh { name = "TNC_Frustum_" + r0.ToString("0.###") + "_" + r1.ToString("0.###") + "_" + h.ToString("0.###") };
            m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv); m.SetTriangles(t, 0);
            m.RecalculateBounds();
            Created.Add(m);
            return m;
        }

        /// <summary>Flat ring in the XZ plane facing +Y; u runs around the ring (<paramref name="uRepeat"/> repeats), v from inner (0) to outer (1).</summary>
        public Mesh Annulus(float inner, float outer, int segments, float uRepeat)
        {
            segments = Mathf.Clamp(segments, 8, 256);
            var v = new Vector3[(segments + 1) * 2];
            var n = new Vector3[v.Length];
            var uv = new Vector2[v.Length];
            var t = new int[segments * 6];
            for (int i = 0; i <= segments; i++)
            {
                float a = 2f * Mathf.PI * i / segments;
                float cs = Mathf.Cos(a), sn = Mathf.Sin(a);
                v[i * 2] = new Vector3(cs * inner, 0f, sn * inner);
                v[i * 2 + 1] = new Vector3(cs * outer, 0f, sn * outer);
                n[i * 2] = n[i * 2 + 1] = Vector3.up;
                float u = (float)i / segments * uRepeat;
                uv[i * 2] = new Vector2(u, 0f);
                uv[i * 2 + 1] = new Vector2(u, 1f);
            }
            for (int i = 0; i < segments; i++)
            {
                int a = i * 2, k = i * 6;
                // (in_i, in_i+1, out_i) and (out_i, in_i+1, out_i+1): front face +Y
                t[k] = a; t[k + 1] = a + 2; t[k + 2] = a + 1;
                t[k + 3] = a + 1; t[k + 4] = a + 2; t[k + 5] = a + 3;
            }
            var m = new Mesh { name = "TNC_Annulus_" + inner.ToString("0.##") + "_" + outer.ToString("0.##") };
            m.vertices = v; m.normals = n; m.uv = uv; m.triangles = t;
            m.RecalculateBounds();
            Created.Add(m);
            return m;
        }

        /// <summary>Unit quad (XY, visible from -Z like Unity's Quad) whose UVs select one glyph cell of the kit atlas (top row first).</summary>
        public Mesh GlyphQuad(int index, int columns, int rows)
        {
            string key = "G" + index + "_" + columns + "_" + rows;
            Mesh m;
            if (byKey.TryGetValue(key, out m) && m != null) return m;
            columns = Mathf.Max(1, columns); rows = Mathf.Max(1, rows);
            int cx = index % columns, cy = index / columns;
            float u0 = (float)cx / columns, u1 = (float)(cx + 1) / columns;
            float v1 = 1f - (float)cy / rows, v0 = 1f - (float)(cy + 1) / rows;
            m = new Mesh { name = "TNC_Glyph_" + index };
            m.vertices = new[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f), new Vector3(0.5f, 0.5f, 0f) };
            m.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back };
            m.uv = new[] { new Vector2(u0, v0), new Vector2(u1, v0), new Vector2(u0, v1), new Vector2(u1, v1) };
            m.triangles = new[] { 0, 3, 1, 3, 0, 2 };
            m.RecalculateBounds();
            byKey[key] = m;
            Created.Add(m);
            return m;
        }
    }
}
