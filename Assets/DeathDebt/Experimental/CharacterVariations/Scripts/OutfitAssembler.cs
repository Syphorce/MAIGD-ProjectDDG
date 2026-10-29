using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace DeathDebt.Experimental
{
    /// <summary>
    /// Builds a character's body and garment meshes from <see cref="BodySourceData"/> and a <see cref="CharacterAppearancePreset"/>
    /// (Character Variations, TEMP). Every garment is a "shell": a chosen set of body triangles pushed outward along the smoothed
    /// normals, keeping the body's bone weights and bindposes, so it deforms with the same skeleton and animations as the body.
    /// Garment edges (sleeve ends, cuffs, hems, open fronts, patches) are exact cuts: triangles are clipped against a "keep"
    /// function and the new corners get blended skin weights. Open edges get a thin inward rim so cloth reads as having
    /// thickness. Body triangles fully under a shell are dropped so skin cannot poke through at bent joints. Colours are per
    /// triangle, written to a small palette texture the UVs point into.
    /// All geometry is in bind space (+Y up, front −X, character's left −Z); tuning numbers are normalised to body height 1.
    /// </summary>
    public static class OutfitAssembler
    {
        public const string BodySlot = "Body", HairSlot = "Hair", UnderwearSlot = "Underwear", UndershirtSlot = "Undershirt",
            PantsSlot = "Pants", JacketSlot = "Jacket", SockLSlot = "Sock_L", SockRSlot = "Sock_R", ShoeLSlot = "Shoe_L", ShoeRSlot = "Shoe_R";
        /// <summary>Every slot, innermost first. A slot whose garment is not worn gets no mesh.</summary>
        public static readonly string[] Slots =
            { BodySlot, HairSlot, UnderwearSlot, UndershirtSlot, PantsSlot, SockLSlot, SockRSlot, ShoeLSlot, ShoeRSlot, JacketSlot };

        public class Result
        {
            public readonly Dictionary<string, Mesh> meshes = new Dictionary<string, Mesh>();
            public Texture2D palette;
        }

        public static Result Build(BodySourceData src, CharacterAppearancePreset preset) => new Context(src, preset).Run();

        // ---------- Colours (TEMP, not HCD-approved) ----------

        static Color32 Hex(uint rgb) => new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
        public static readonly Color32 Orange = Hex(0xC8571E); // R02 Debtor Orange (HCD-selected lab revision)
        static readonly Color32 Frayed = Hex(0xE2B48A), Dirt = Hex(0x4E3F2E), Mud = Hex(0x3F3122), Blood = Hex(0x6A1512),
            FadedTo = Hex(0xE3B08A), Patch = Hex(0x6B6B67), Zip = Hex(0xBDBDB8), Eye = Hex(0x292929), Black = Hex(0x000000);

        public static Color32 SkinColor(SkinTone s) => s switch
        {
            SkinTone.Light => Hex(0xEDC9A8), SkinTone.Tan => Hex(0xD3A27A), SkinTone.Medium => Hex(0xB07D55),
            SkinTone.Brown => Hex(0x8A5A3B), _ => Hex(0x5E3B27),
        };

        public static Color32 HairColorOf(HairColor h) => h switch
        {
            HairColor.Ash => Hex(0xC9BBA3), HairColor.DarkBrown => Hex(0x3A2A1F), _ => Hex(0x1C1917),
        };

        public static Color32 ShirtColor(ShirtStyle s) => s switch
        {
            ShirtStyle.Grey => Hex(0xA9A9A5), ShirtStyle.Faded => Hex(0xD4CDBE), ShirtStyle.Dark => Hex(0x3A3A3C), _ => Hex(0xD6D5D0), // concept "white" reads as soft light grey
        };

        static Color32 SockColor(SockStyle s) => s == SockStyle.Dark ? Hex(0x2F2F31) : Hex(0xE4E4E0);

        static (Color32 upper, Color32 sole) ShoeColors(ShoeStyle s) => s switch
        {
            ShoeStyle.WhiteSneaker => (Hex(0xE2E2DE), Hex(0xCFCFCA)),
            ShoeStyle.DarkSneaker => (Hex(0x2E2E31), Hex(0xE2E2DE)),
            _ => (Hex(0x2B2926), Hex(0x161514)),
        };

        // ---------- Maths helpers ----------

        /// <summary>
        /// Normalise without Unity's 1e-5 cut-off: <see cref="Vector3.normalized"/> returns zero for short vectors, and face normals in
        /// this model's tiny mesh units (body height 0.08) are far shorter than that.
        /// </summary>
        public static Vector3 Unit(Vector3 v)
        {
            float m = Mathf.Sqrt(v.sqrMagnitude);
            return m > 0f ? v / m : Vector3.zero;
        }

        static float Hash(int x, int y, int z, int s)
        {
            unchecked
            {
                int h = x * 374761393 + y * 668265263 + z * 1274126177 + s * 144665;
                h = (h ^ (h >> 13)) * 1103515245;
                h ^= h >> 16;
                return (h & 0xFFFFFF) / (float)0xFFFFFF;
            }
        }

        /// <summary>Smooth 3D value noise in [0,1].</summary>
        static float Noise(Vector3 p, int seed)
        {
            int x = Mathf.FloorToInt(p.x), y = Mathf.FloorToInt(p.y), z = Mathf.FloorToInt(p.z);
            float fx = p.x - x, fy = p.y - y, fz = p.z - z;
            fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy); fz = fz * fz * (3 - 2 * fz);
            float L(int i, int j, int k) => Hash(x + i, y + j, z + k, seed);
            float a = Mathf.Lerp(Mathf.Lerp(L(0, 0, 0), L(1, 0, 0), fx), Mathf.Lerp(L(0, 1, 0), L(1, 1, 0), fx), fy);
            float b = Mathf.Lerp(Mathf.Lerp(L(0, 0, 1), L(1, 0, 1), fx), Mathf.Lerp(L(0, 1, 1), L(1, 1, 1), fx), fy);
            return Mathf.Lerp(a, b, fz);
        }

        static Color32 Mix(Color32 a, Color32 b, float t) => Color32.Lerp(a, b, Mathf.Clamp01(t));

        static IEnumerable<(int bone, float w)> Influences(BoneWeight w)
        {
            yield return (w.boneIndex0, w.weight0); yield return (w.boneIndex1, w.weight1);
            yield return (w.boneIndex2, w.weight2); yield return (w.boneIndex3, w.weight3);
        }

        /// <summary>Skin weights between a and b, trimmed to the four largest influences and renormalised.</summary>
        public static BoneWeight LerpWeights(BoneWeight a, BoneWeight b, float t)
        {
            var sum = new Dictionary<int, float>();
            foreach (var (bone, x) in Influences(a)) if (x > 0f) sum[bone] = (sum.TryGetValue(bone, out var s) ? s : 0f) + x * (1f - t);
            foreach (var (bone, x) in Influences(b)) if (x > 0f) sum[bone] = (sum.TryGetValue(bone, out var s) ? s : 0f) + x * t;
            var top = sum.Where(kv => kv.Value > 0f).OrderByDescending(kv => kv.Value).Take(4).ToArray();
            float total = top.Sum(kv => kv.Value);
            var r = new BoneWeight();
            if (top.Length > 0) { r.boneIndex0 = top[0].Key; r.weight0 = top[0].Value / total; }
            if (top.Length > 1) { r.boneIndex1 = top[1].Key; r.weight1 = top[1].Value / total; }
            if (top.Length > 2) { r.boneIndex2 = top[2].Key; r.weight2 = top[2].Value / total; }
            if (top.Length > 3) { r.boneIndex3 = top[3].Key; r.weight3 = top[3].Value / total; }
            return r;
        }

        // ---------- Mesh accumulation ----------

        class MeshBuilder
        {
            public readonly List<Vector3> pos = new List<Vector3>();
            public readonly List<Vector3> nrm = new List<Vector3>();
            public readonly List<BoneWeight> bw = new List<BoneWeight>();
            public readonly List<Color32> col = new List<Color32>();

            /// <summary>Adds a flat triangle whose normal is the face normal turned towards <paramref name="outward"/>.</summary>
            public void Tri(Vector3 a, Vector3 b, Vector3 c, BoneWeight wa, BoneWeight wb, BoneWeight wc, Color32 color, Vector3 outward)
            {
                var n = Vector3.Cross(b - a, c - a);
                if (n.sqrMagnitude < 1e-30f) return;
                n = Unit(n);
                if (Vector3.Dot(n, outward) < 0f) { n = -n; (b, c) = (c, b); (wb, wc) = (wc, wb); }
                pos.Add(a); pos.Add(b); pos.Add(c);
                nrm.Add(n); nrm.Add(n); nrm.Add(n);
                bw.Add(wa); bw.Add(wb); bw.Add(wc);
                col.Add(color); col.Add(color); col.Add(color);
            }

            public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, BoneWeight wa, BoneWeight wb, BoneWeight wc, BoneWeight wd,
                Color32 color, Vector3 outward)
            {
                Tri(a, b, c, wa, wb, wc, color, outward);
                Tri(a, c, d, wa, wc, wd, color, outward);
            }

            public void Append(MeshBuilder o)
            {
                pos.AddRange(o.pos); nrm.AddRange(o.nrm); bw.AddRange(o.bw); col.AddRange(o.col);
            }

            public bool Empty => pos.Count == 0;
        }

        /// <summary>Shell corner: mesh-space position, smoothed normal, normalised position, weights, and which source edges it lies on.</summary>
        struct Corner
        {
            public Vector3 p, n, q;
            public BoneWeight w;
            public int edgeA, edgeB; // source-triangle edge indices (0–2) this corner lies on, −1 = none
        }

        /// <summary>Signed keep function on a normalised position and normal: ≥ 0 keeps, &lt; 0 cuts.</summary>
        delegate float Keep(Vector3 q, Vector3 n);
        /// <summary>Shell offset in metres at a normalised position and normal.</summary>
        delegate float Offset(Vector3 q, Vector3 n);

        // ---------- Build context ----------

        class Context
        {
            readonly BodySourceData s;
            readonly CharacterAppearancePreset p;
            readonly float H, upm;           // mesh units: body height, per metre
            readonly Vector3[] vn;           // normalised vertex positions
            readonly Vector3[] cen, fn;      // normalised centroid, face normal per triangle
            readonly string[] bone;          // dominant bone name per triangle
            readonly HashSet<int> covered = new HashSet<int>();
            readonly Dictionary<string, MeshBuilder> parts = new Dictionary<string, MeshBuilder>();

            public Context(BodySourceData src, CharacterAppearancePreset preset)
            {
                s = src; p = preset; H = src.height; upm = src.UnitsPerMetre;
                vn = new Vector3[src.positions.Length];
                for (int i = 0; i < vn.Length; i++) vn[i] = src.positions[i] / H;
                int n = src.TriangleCount;
                cen = new Vector3[n]; fn = new Vector3[n]; bone = new string[n];
                for (int t = 0; t < n; t++)
                {
                    Vector3 a = vn[src.triangles[3 * t]], b = vn[src.triangles[3 * t + 1]], c = vn[src.triangles[3 * t + 2]];
                    cen[t] = (a + b + c) / 3f;
                    var nn = Vector3.Cross(b - a, c - a);
                    var avg = src.smoothNormals[src.triangles[3 * t]] + src.smoothNormals[src.triangles[3 * t + 1]] + src.smoothNormals[src.triangles[3 * t + 2]];
                    fn[t] = Unit(Vector3.Dot(nn, avg) < 0 ? -nn : nn);
                    bone[t] = src.boneNames[src.triBones[t]];
                }
            }

            Vector3 Joint(string name) => s.bindposes[s.BoneIndex(name)].inverse.GetColumn(3) / H;
            BoneWeight Rigid(string name) => new BoneWeight { boneIndex0 = s.BoneIndex(name), weight0 = 1f };

            static bool IsHead(string b) => b == "Head" || b == "HeadTop_End" || b == "Neck";
            static bool IsHand(string b) => b.Contains("Hand");
            static bool IsArm(string b) => !IsHand(b) && (b.Contains("Arm") || b.Contains("Shoulder"));
            static bool IsFoot(string b) => b.EndsWith("Foot") || b.Contains("Toe");
            static bool IsLowerLeg(string b) => b == "LeftLeg" || b == "RightLeg";
            static bool IsLeft(string b) => b.StartsWith("Left");
            static bool IsRight(string b) => b.StartsWith("Right");
            bool Front(int t) => fn[t].x < -0.25f;
            static float Sq(float x) => x * x;

            public Result Run()
            {
                Hair();
                Feet();
                Jacket();
                Pants();
                Undershirt();
                Underwear();
                Body(); // last: needs the coverage of every shell
                return Finish();
            }

            MeshBuilder Part(string slot)
            {
                if (!parts.TryGetValue(slot, out var mb)) parts[slot] = mb = new MeshBuilder();
                return mb;
            }

            // ---------- Shells ----------

            /// <summary>The source triangle, clipped to keep ≥ 0 (Sutherland–Hodgman against one implicit surface).</summary>
            List<Corner> Clip(int t, Keep keep, out bool whole)
            {
                var v = new Corner[3];
                for (int i = 0; i < 3; i++)
                {
                    int idx = s.triangles[3 * t + i];
                    v[i] = new Corner { p = s.positions[idx], n = s.smoothNormals[idx], q = vn[idx], w = s.weights[idx], edgeA = (i + 2) % 3, edgeB = i };
                }
                whole = true;
                if (keep == null) return v.ToList();
                var d = v.Select(c => keep(c.q, c.n)).ToArray();
                if (d.All(x => x >= 0f)) return v.ToList();
                whole = false;
                var poly = new List<Corner>(4);
                for (int i = 0; i < 3; i++)
                {
                    int j = (i + 1) % 3;
                    if (d[i] >= 0f) poly.Add(v[i]);
                    if ((d[i] >= 0f) == (d[j] >= 0f)) continue;
                    float k = d[i] / (d[i] - d[j]);
                    poly.Add(new Corner
                    {
                        p = Vector3.Lerp(v[i].p, v[j].p, k), n = Unit(Vector3.Lerp(v[i].n, v[j].n, k)), q = Vector3.Lerp(v[i].q, v[j].q, k),
                        w = LerpWeights(v[i].w, v[j].w, k), edgeA = i, edgeB = -1,
                    });
                }
                return poly;
            }

            static int SharedEdge(Corner a, Corner b)
            {
                if (a.edgeA >= 0 && (a.edgeA == b.edgeA || a.edgeA == b.edgeB)) return a.edgeA;
                if (a.edgeB >= 0 && (a.edgeB == b.edgeA || a.edgeB == b.edgeB)) return a.edgeB;
                return -1;
            }

            long EdgeKey(int t, int e)
            {
                int x = s.weldIds[s.triangles[3 * t + e]], y = s.weldIds[s.triangles[3 * t + (e + 1) % 3]];
                return x < y ? ((long)x << 32) | (uint)y : ((long)y << 32) | (uint)x;
            }

            /// <summary>
            /// Emits the selected triangles, cut to <paramref name="keep"/> (null keeps whole triangles), pushed out by
            /// <paramref name="offset"/> metres, plus rims along every open edge. <paramref name="cover"/> hides body triangles that are
            /// completely under the shell.
            /// </summary>
            void Shell(MeshBuilder mb, Func<int, bool> select, Keep keep, Offset offset, Func<int, Color32> color,
                Color32? rim, float rimDepthM = 0.006f, bool cover = true)
            {
                var pieces = new List<(int t, List<Corner> poly, bool whole)>();
                for (int t = 0; t < s.TriangleCount; t++)
                {
                    if (!select(t)) continue;
                    var poly = Clip(t, keep, out bool whole);
                    if (poly.Count >= 3) pieces.Add((t, poly, whole));
                }
                var edgeUse = new Dictionary<long, int>();
                foreach (var (t, _, _) in pieces)
                    for (int e = 0; e < 3; e++)
                    {
                        long k = EdgeKey(t, e);
                        edgeUse[k] = edgeUse.TryGetValue(k, out var c) ? c + 1 : 1;
                    }

                foreach (var (t, poly, whole) in pieces)
                {
                    var col = color(t);
                    var off = poly.Select(c => offset(c.q, c.n)).ToArray();
                    var outer = poly.Select((c, i) => c.p + c.n * (off[i] * upm)).ToArray();
                    for (int k = 1; k + 1 < poly.Count; k++)
                        mb.Tri(outer[0], outer[k], outer[k + 1], poly[0].w, poly[k].w, poly[k + 1].w, col, fn[t]);
                    if (cover && whole) covered.Add(t);
                    if (rim == null) continue;
                    var centre = outer.Aggregate(Vector3.zero, (a, b) => a + b) / outer.Length;
                    for (int i = 0; i < poly.Count; i++)
                    {
                        int j = (i + 1) % poly.Count;
                        int e = SharedEdge(poly[i], poly[j]);
                        if (e >= 0 && edgeUse[EdgeKey(t, e)] != 1) continue; // interior edge
                        Vector3 ui = poly[i].p + poly[i].n * ((off[i] - Mathf.Min(rimDepthM, off[i] * 0.8f)) * upm);
                        Vector3 wi = poly[j].p + poly[j].n * ((off[j] - Mathf.Min(rimDepthM, off[j] * 0.8f)) * upm);
                        mb.Quad(outer[i], outer[j], wi, ui, poly[i].w, poly[j].w, poly[j].w, poly[i].w, rim.Value, (outer[i] + outer[j]) * 0.5f - centre);
                    }
                }
            }

            // ---------- Wear ----------

            Color32 Worn(Color32 c, Wear w, int t, int salt)
            {
                var q = cen[t];
                int seed = p.seed * 31 + salt;
                if ((w & Wear.Faded) != 0) c = Mix(c, FadedTo, 0.22f + 0.12f * Noise(q * 6f, seed));
                if ((w & Wear.Scuffed) != 0)
                {
                    float h = Hash(t, salt, 7, seed);
                    if (h > 0.72f) c = Mix(c, FadedTo, 0.35f);
                    else if (h < 0.3f) c = Mix(c, Dirt, 0.25f);
                }
                if ((w & Wear.Dirty) != 0)
                {
                    float n = Noise(q * 11f, seed + 1) + (0.45f - q.y) * 0.5f;
                    if (n > 0.55f) c = Mix(c, Dirt, (n - 0.55f) * 2.2f);
                }
                if ((w & Wear.Muddy) != 0)
                {
                    float m = Mathf.InverseLerp(0.30f, 0.08f, q.y) + (Noise(q * 14f, seed + 2) - 0.5f) * 0.6f;
                    if (m > 0.15f) c = Mix(c, Mud, Mathf.Min(0.9f, m));
                }
                if ((w & Wear.Bloodstained) != 0)
                {
                    float n = Noise(q * 9f, seed + 3);
                    if (n > 0.58f) c = Mix(c, Blood, 0.45f + (n - 0.58f) * 2.5f);
                }
                return c;
            }

            /// <summary>Ragged elliptical tear: true when the triangle falls inside. Radii are normalised (body height 1).</summary>
            bool Tear(int t, float cy, float cz, float ry, float rz, int salt)
            {
                var q = cen[t];
                float d = Mathf.Sqrt(Sq((q.y - cy) / ry) + Sq((q.z - cz) / rz));
                return d + (Noise(q * 40f, p.seed * 17 + salt) - 0.5f) * 0.7f < 1f;
            }

            /// <summary>Keep function for an axis-aligned rectangle on the front of the body (y, z half-sizes, normalised).</summary>
            static float FrontRect(Vector3 q, float cy, float cz, float hy, float hz) =>
                Mathf.Min(hy - Mathf.Abs(q.y - cy), hz - Mathf.Abs(q.z - cz)) - Mathf.Max(0f, q.x + 0.01f) * 4f;

            // ---------- Hair ----------

            void Hair()
            {
                var mb = Part(HairSlot);
                var col = HairColorOf(p.hairColor);
                static float Rise(Vector3 q) => Mathf.Clamp01((q.y - 0.86f) / 0.14f);
                static float FrontW(Vector3 n) => n.x < -0.3f ? 1f : 0f;
                int seed = p.seed;
                Offset off = p.hair switch
                {
                    HairStyle.Slick => (q, n) => 0.003f + 0.004f * Rise(q),
                    HairStyle.Swept => (q, n) => 0.005f + 0.018f * Sq(Rise(q)) + 0.01f * Rise(q) * FrontW(n),
                    HairStyle.Long => (q, n) => 0.005f + 0.014f * Sq(Rise(q)) + 0.006f * Rise(q) * FrontW(n),
                    HairStyle.Bun => (q, n) => 0.003f + 0.005f * Rise(q),
                    HairStyle.Curly => (q, n) => 0.012f + 0.014f * Rise(q) + 0.012f * Noise(q * 90f, seed + 5),
                    HairStyle.Locs => (q, n) => 0.005f + 0.008f * Rise(q),
                    _ => (q, n) => 0.004f + 0.009f * Rise(q),
                };
                Shell(mb, t => s.triRegions[t] == BodyRegion.Hair, null, off,
                    t => Mix(col, Black, Hash(t, 3, 1, p.seed) * 0.12f), Mix(col, Black, 0.2f), 0.01f);

                var head = Rigid("Head");
                Vector3 top = Joint("HeadTop_End");
                if (p.hair == HairStyle.Bun)
                    Blob(mb, new Vector3(top.x + 0.06f, top.y - 0.035f, 0f) * H, new Vector3(0.032f, 0.028f, 0.032f), col, head);
                if (p.hair == HairStyle.Long || p.hair == HairStyle.Locs)
                    HairDrape(mb, col, head, p.hair == HairStyle.Locs);
            }

            /// <summary>Long hair hangs from the back and sides of the hair cap to the shoulders; locs hang as separate cords.</summary>
            void HairDrape(MeshBuilder mb, Color32 col, BoneWeight head, bool locs)
            {
                float bottom = locs ? 0.78f : 0.80f;
                var edgeUse = new Dictionary<long, (int n, int a, int b)>();
                for (int t = 0; t < s.TriangleCount; t++)
                {
                    if (s.triRegions[t] != BodyRegion.Hair) continue;
                    for (int e = 0; e < 3; e++)
                    {
                        long k = EdgeKey(t, e);
                        int a = s.triangles[3 * t + e], b = s.triangles[3 * t + (e + 1) % 3];
                        edgeUse[k] = edgeUse.TryGetValue(k, out var u) ? (u.n + 1, a, b) : (1, a, b);
                    }
                }
                float lift = 0.008f * upm / H;
                var rim = new List<(Vector3 a, Vector3 b)>();
                foreach (var e in edgeUse.Values)
                {
                    if (e.n != 1) continue;
                    Vector3 a = vn[e.a] + s.smoothNormals[e.a] * lift, b = vn[e.b] + s.smoothNormals[e.b] * lift;
                    if ((a.x + b.x) * 0.5f < -0.02f) continue; // keep the face clear
                    rim.Add((a, b));
                }
                if (locs)
                {
                    int i = 0;
                    foreach (var (a, _) in rim)
                    {
                        if (i++ % 2 != 0) continue;
                        var end = new Vector3(a.x * 1.15f + 0.01f, bottom + 0.02f * Hash(i, 9, 2, p.seed), a.z * 1.2f) * H;
                        Tube(mb, a * H, end, 0.009f * H, 0.007f * H, 5, col, head, head);
                    }
                    return;
                }
                foreach (var (a, b) in rim)
                {
                    Vector3 a2 = new Vector3(a.x * 1.1f + 0.012f, bottom, a.z * 1.12f), b2 = new Vector3(b.x * 1.1f + 0.012f, bottom, b.z * 1.12f);
                    var outward = (a + b) * 0.5f - new Vector3(0f, 0.9f, 0f);
                    outward.y = 0f;
                    mb.Quad(a * H, b * H, b2 * H, a2 * H, head, head, head, head, col, outward);
                }
            }

            // ---------- Feet ----------

            void Feet()
            {
                FootSide(true, p.leftSock, p.leftShoe);
                FootSide(false, p.rightSock, p.rightShoe);
            }

            void FootSide(bool left, SockStyle sock, ShoeStyle shoe)
            {
                bool LegOrFoot(int t) => (left ? IsLeft(bone[t]) : IsRight(bone[t]))
                    && (IsFoot(bone[t]) || IsLowerLeg(bone[t])) && s.triRegions[t] != BodyRegion.Shirt;
                if (sock != SockStyle.None)
                {
                    const float top = 0.17f;
                    var c = SockColor(sock);
                    var stripe = Hex(0x55555A);
                    Shell(Part(left ? SockLSlot : SockRSlot), t => LegOrFoot(t) && cen[t].y < top + 0.04f, (q, n) => top - q.y,
                        (q, n) => 0.004f, t => sock == SockStyle.Striped && Mathf.FloorToInt(cen[t].y / 0.022f) % 2 == 1 ? stripe : c,
                        Mix(c, Black, 0.15f), 0.003f);
                }
                if (shoe != ShoeStyle.None)
                {
                    float top = shoe == ShoeStyle.Boot ? 0.16f : shoe == ShoeStyle.DarkShoe ? 0.06f : 0.075f;
                    float baseOff = shoe == ShoeStyle.Boot ? 0.016f : 0.013f;
                    var (upper, sole) = ShoeColors(shoe);
                    Shell(Part(left ? ShoeLSlot : ShoeRSlot), t => LegOrFoot(t) && cen[t].y < top + 0.04f, (q, n) => top - q.y,
                        (q, n) => baseOff + 0.006f * Mathf.Clamp01((0.03f - q.y) / 0.03f),
                        t => cen[t].y < 0.02f ? sole : upper, Mix(upper, sole, 0.5f), 0.01f);
                }
            }

            // ---------- Jacket ----------

            const float HemY = 0.42f, SleeveStart = 0.125f;

            float SleeveEnd()
            {
                float elbow = Mathf.Abs(Joint("LeftForeArm").z), wrist = Mathf.Abs(Joint("LeftHand").z), shoulder = Mathf.Abs(Joint("LeftArm").z);
                return p.sleeves switch
                {
                    SleeveStyle.Rolled => elbow + 0.065f,
                    SleeveStyle.Short => (shoulder + elbow) * 0.5f,
                    _ => wrist - 0.015f,
                };
            }

            /// <summary>Half-width (normalised) of the open front at height y, faded out towards the sides so the cut stays continuous.</summary>
            float OpenHalf(Vector3 q)
            {
                float half = p.jacket switch
                {
                    JacketMode.Open => Mathf.Lerp(0.034f, 0.055f, Mathf.InverseLerp(0.62f, 0.80f, q.y)),
                    JacketMode.HalfZipped => Mathf.Lerp(0f, 0.05f, Mathf.InverseLerp(0.63f, 0.80f, q.y)),
                    _ => 0f,
                };
                return half * Mathf.Clamp01(-q.x / 0.03f);
            }

            float JacketKeep(Vector3 q, Vector3 n)
            {
                float k = Mathf.Min(SleeveEnd() - Mathf.Abs(q.z), q.y - HemY);
                if (p.missingSleeve == MissingSleeve.Left) k = Mathf.Min(k, q.z + SleeveStart);
                if (p.missingSleeve == MissingSleeve.Right) k = Mathf.Min(k, SleeveStart - q.z);
                if (p.highCollar) k = Mathf.Min(k, 0.848f - q.y);
                float half = OpenHalf(q);
                if (half > 0f) k = Mathf.Min(k, Mathf.Abs(q.z) - half);
                return k;
            }

            bool JacketDamage(int t)
            {
                var q = cen[t];
                if (p.tornShoulder && q.z < 0f && Tear(t, 0.785f, -0.13f, 0.045f, 0.05f, 11)) return true;
                if (!p.tornJacket) return false;
                float elbow = Mathf.Abs(Joint("LeftForeArm").z);
                return Tear(t, 0.745f, -elbow, 0.03f, 0.03f, 12) || Tear(t, 0.745f, elbow + 0.02f, 0.028f, 0.03f, 13)
                    || (Front(t) && Tear(t, 0.45f, 0.06f, 0.035f, 0.03f, 14));
            }

            /// <summary>Coarse triangle selection for the jacket; <see cref="JacketKeep"/> makes the exact cuts.</summary>
            bool JacketTri(int t)
            {
                var r = s.triRegions[t];
                var b = bone[t];
                var q = cen[t];
                if (r == BodyRegion.Hair || r == BodyRegion.Eye || IsHand(b)) return false;
                bool ok = IsHead(b) ? p.highCollar && r == BodyRegion.Skin && q.y < 0.87f && Mathf.Abs(q.z) < 0.07f
                    : r == BodyRegion.Shirt
                      || (r == BodyRegion.Skin && IsArm(b))
                      || (r == BodyRegion.Skin && (b == "Spine2" || b == "Neck") && q.y < 0.83f)
                      || (r == BodyRegion.Pants && q.y >= HemY - 0.04f && !IsLowerLeg(b));
                return ok && !JacketDamage(t);
            }

            float JacketOffset(Vector3 q, Vector3 n)
            {
                float az = Mathf.Abs(q.z), o = 0.017f;
                o += 0.009f * Mathf.Clamp01((HemY + 0.05f - q.y) / 0.05f); // boxy hem
                if (az < 0.1f) o += (p.highCollar ? 0.014f : 0.011f) * Mathf.Clamp01((q.y - 0.77f) / 0.035f); // collar
                if (az > SleeveStart)
                {
                    float end = SleeveEnd();
                    if (p.sleeves != SleeveStyle.Full) o += 0.01f * Mathf.Clamp01((az - (end - 0.035f)) / 0.02f); // rolled cuff
                    else o += 0.005f * Mathf.Clamp01((az - (end - 0.03f)) / 0.03f);
                }
                float half = OpenHalf(q);
                if (half > 0f && q.y > 0.6f) o += 0.007f * Mathf.Clamp01(1f - (az - half) / 0.03f); // lapel roll
                return o;
            }

            void Jacket()
            {
                if (p.jacket == JacketMode.Off) return;
                var mb = Part(JacketSlot);
                if (p.jacket == JacketMode.TiedAtWaist) { TiedJacket(mb); return; }
                float end = SleeveEnd();
                Color32 Col(int t)
                {
                    var c = Worn(Orange, p.jacketWear, t, 1);
                    float az = Mathf.Abs(cen[t].z);
                    return az > SleeveStart && p.sleeves != SleeveStyle.Full && az > end - 0.035f ? Mix(c, Black, 0.1f) : c; // rolled cuff
                }
                Shell(mb, JacketTri, JacketKeep, JacketOffset, Col, Mix(Orange, Frayed, p.tornJacket || p.tornShoulder ? 0.6f : 0.15f));

                if (p.chestPatch)
                    Shell(mb, t => JacketTri(t) && fn[t].x < -0.1f && Mathf.Abs(cen[t].y - 0.68f) < 0.07f && Mathf.Abs(cen[t].z + 0.066f) < 0.05f,
                        (q, n) => Mathf.Min(JacketKeep(q, n), FrontRect(q, 0.68f, -0.066f, 0.038f, 0.024f)),
                        (q, n) => JacketOffset(q, n) + 0.008f, t => Patch, Mix(Patch, Black, 0.2f), 0.003f, false);

                if (p.jacket == JacketMode.Zipped || p.jacket == JacketMode.HalfZipped)
                    Zipper(mb, HemY + 0.005f, p.jacket == JacketMode.HalfZipped ? 0.635f : (p.highCollar ? 0.84f : 0.8f));
            }

            /// <summary>Thin light strip down the front centre, laid on the jacket surface found by casting rays at z = 0.</summary>
            void Zipper(MeshBuilder jacket, float y0, float y1)
            {
                var strip = new MeshBuilder();
                const int steps = 24;
                float half = 0.004f, lift = 0.0015f * upm;
                Vector3? prevL = null, prevR = null;
                BoneWeight prevW = default;
                for (int i = 0; i <= steps; i++)
                {
                    float y = Mathf.Lerp(y0, y1, i / (float)steps) * H;
                    if (!RayFront(jacket, new Vector3(-H, y, 0f), out var hit, out var n, out var w)) continue;
                    var l = hit + n * lift + Vector3.forward * (-half * H);
                    var r = hit + n * lift + Vector3.forward * (half * H);
                    if (prevL != null) strip.Quad(prevL.Value, prevR.Value, r, l, prevW, prevW, w, w, Zip, Vector3.left);
                    prevL = l; prevR = r; prevW = w;
                }
                jacket.Append(strip);
            }

            static bool RayFront(MeshBuilder mb, Vector3 origin, out Vector3 hit, out Vector3 normal, out BoneWeight weight)
            {
                hit = default; normal = default; weight = default;
                float best = float.MaxValue;
                var dir = Vector3.right;
                for (int i = 0; i < mb.pos.Count; i += 3)
                {
                    if (mb.nrm[i].x > -0.2f) continue; // front-facing only
                    Vector3 a = mb.pos[i], b = mb.pos[i + 1], c = mb.pos[i + 2];
                    Vector3 e1 = b - a, e2 = c - a, pv = Vector3.Cross(dir, e2);
                    float det = Vector3.Dot(e1, pv);
                    if (Mathf.Abs(det) < 1e-14f) continue;
                    float inv = 1f / det;
                    Vector3 tv = origin - a;
                    float u = Vector3.Dot(tv, pv) * inv;
                    if (u < 0f || u > 1f) continue;
                    Vector3 qv = Vector3.Cross(tv, e1);
                    float v = Vector3.Dot(dir, qv) * inv;
                    if (v < 0f || u + v > 1f) continue;
                    float d = Vector3.Dot(e2, qv) * inv;
                    if (d <= 0f || d >= best) continue;
                    best = d;
                    hit = origin + dir * d;
                    normal = mb.nrm[i];
                    weight = u + v < 0.5f ? mb.bw[i] : u > v ? mb.bw[i + 1] : mb.bw[i + 2];
                }
                return best < float.MaxValue;
            }

            /// <summary>Jacket tied round the waist: a thick band, the body of the jacket hanging behind, sleeves knotted in front.</summary>
            void TiedJacket(MeshBuilder mb)
            {
                Color32 Col(int t) => Worn(Orange, p.jacketWear, t, 1);
                var rim = Mix(Orange, Black, 0.18f);
                Shell(mb, t => s.triRegions[t] != BodyRegion.Skin && !IsArm(bone[t]) && cen[t].y > 0.40f && cen[t].y < 0.53f,
                    (q, n) => Mathf.Min(q.y - 0.435f, 0.50f - q.y), (q, n) => 0.03f, Col, rim, 0.02f, false);
                Shell(mb, t => s.triRegions[t] == BodyRegion.Pants && fn[t].x > 0.05f && cen[t].y > 0.25f && cen[t].y < 0.47f,
                    (q, n) => Mathf.Min(q.y - 0.27f, 0.45f - q.y),
                    (q, n) => 0.022f + 0.014f * Mathf.Clamp01((0.45f - q.y) / 0.18f), Col, rim, 0.008f, false);

                // Front of the hips at knot height, measured from the body.
                float frontX = 0f, sideZ = 0f;
                for (int v = 0; v < vn.Length; v++)
                {
                    if (vn[v].y < 0.43f || vn[v].y > 0.48f) continue;
                    frontX = Mathf.Min(frontX, vn[v].x);
                    if (vn[v].x < 0f) sideZ = Mathf.Max(sideZ, Mathf.Abs(vn[v].z));
                }
                var hips = Rigid("Hips");
                float fx = frontX - 0.035f;
                var knot = new Vector3(fx - 0.01f, 0.445f, 0.005f) * H;
                Blob(mb, knot, new Vector3(0.022f, 0.02f, 0.026f), Mix(Orange, Black, 0.08f), hips);
                foreach (float side in new[] { -1f, 1f })
                {
                    var from = new Vector3(fx * 0.7f, 0.465f, side * sideZ * 0.85f) * H;
                    Tube(mb, from, knot, 0.017f * H, 0.014f * H, 6, Orange, hips, hips);
                    var tail = new Vector3(fx - 0.004f, 0.30f + 0.03f * (side + 1f), side * 0.03f) * H;
                    Tube(mb, knot, tail, 0.015f * H, 0.012f * H, 6, Mix(Orange, Black, 0.05f), hips, hips);
                }
            }

            // ---------- Trousers ----------

            const float CuffY = 0.13f;

            Vector3 Knee(float z) => z < 0f ? Joint("LeftLeg") : Joint("RightLeg");

            bool KneeTear(int t, int salt)
            {
                var knee = Knee(cen[t].z);
                return Front(t) && Tear(t, knee.y + 0.005f, knee.z, 0.055f, 0.04f, salt);
            }

            bool PantsTri(int t) => s.triRegions[t] == BodyRegion.Pants && !(p.knees == KneeTreatment.Torn && KneeTear(t, 21));

            float PantsKeep(Vector3 q, Vector3 n)
            {
                float k = 1f;
                if (p.pants == PantsStyle.Cuffed) k = q.y - CuffY;
                if (p.waistbandVisible) k = Mathf.Min(k, 0.43f - q.y);
                return k;
            }

            float PantsOffset(Vector3 q, Vector3 n)
            {
                float o = 0.010f;
                if (p.pants == PantsStyle.Cuffed) o += 0.009f * Mathf.Clamp01((CuffY + 0.03f - q.y) / 0.015f);
                else o += 0.004f * Mathf.Clamp01((0.11f - q.y) / 0.04f);
                return o;
            }

            void Pants()
            {
                var mb = Part(PantsSlot);
                Color32 Col(int t)
                {
                    var c = Worn(Orange, p.pantsWear, t, 2);
                    return p.pants == PantsStyle.Cuffed && cen[t].y < CuffY + 0.03f ? Mix(c, Black, 0.1f) : c;
                }
                Shell(mb, PantsTri, p.pants == PantsStyle.Cuffed || p.waistbandVisible ? PantsKeep : (Keep)null, PantsOffset, Col,
                    Mix(Orange, Frayed, p.knees == KneeTreatment.Torn ? 0.6f : 0.15f));

                if (p.knees == KneeTreatment.Patched)
                    Shell(mb, t => PantsTri(t) && Mathf.Abs(cen[t].y - Knee(cen[t].z).y) < 0.08f && Mathf.Abs(cen[t].z - Knee(cen[t].z).z) < 0.06f,
                        (q, n) => Mathf.Min(PantsKeep(q, n), FrontRect(q, Knee(q.z).y, Knee(q.z).z, 0.05f, 0.034f)),
                        (q, n) => PantsOffset(q, n) + 0.004f, t => Mix(Patch, Black, Hash(t, 4, 4, p.seed) * 0.1f), Mix(Patch, Black, 0.25f), 0.003f, false);
                if (p.sidePocket)
                {
                    float jx = Joint("LeftUpLeg").x;
                    Shell(mb, t => PantsTri(t) && IsLeft(bone[t]) && cen[t].y > 0.26f && cen[t].y < 0.41f && cen[t].z < -0.05f,
                        (q, n) => Mathf.Min(0.045f - Mathf.Abs(q.y - 0.335f), Mathf.Min(-q.z - 0.07f, 0.032f - Mathf.Abs(q.x - jx))),
                        (q, n) => PantsOffset(q, n) + 0.008f, t => Mix(Worn(Orange, p.pantsWear, t, 2), Black, 0.08f),
                        Mix(Orange, Black, 0.25f), 0.008f, false);
                }
            }

            // ---------- Under layers ----------

            void Undershirt()
            {
                if (p.shirt == ShirtStyle.None) return;
                var c = ShirtColor(p.shirt);
                Shell(Part(UndershirtSlot), t => s.triRegions[t] == BodyRegion.Shirt, null, (q, n) => 0.006f,
                    t => Mix(c, Black, Hash(t, 5, 5, p.seed) * 0.04f), Mix(c, Black, 0.15f), 0.004f);
            }

            /// <summary>Always worn under the trousers; with <see cref="CharacterAppearancePreset.waistbandVisible"/> its band shows above them.</summary>
            void Underwear()
            {
                var c = Hex(0xD9D9D5);
                var stripe = Hex(0x3A3A3C);
                if (!p.waistbandVisible)
                {
                    Shell(Part(UnderwearSlot), t => s.triRegions[t] == BodyRegion.Pants && cen[t].y > 0.36f && !IsLowerLeg(bone[t]),
                        (q, n) => q.y - 0.38f, (q, n) => 0.005f, t => c, null);
                    return;
                }
                Shell(Part(UnderwearSlot), t => (s.triRegions[t] == BodyRegion.Pants || s.triRegions[t] == BodyRegion.Shirt)
                        && cen[t].y > 0.36f && cen[t].y < 0.52f && !IsArm(bone[t]),
                    (q, n) => Mathf.Min(q.y - 0.38f, 0.50f - q.y), (q, n) => 0.005f + 0.008f * Mathf.Clamp01((q.y - 0.415f) / 0.02f),
                    t => cen[t].y > 0.47f ? stripe : c, Mix(c, Black, 0.2f), 0.004f);
            }

            // ---------- Body ----------

            void Body()
            {
                var skin = SkinColor(p.skin);
                var hair = HairColorOf(p.hairColor);
                Shell(Part(BodySlot), t => !covered.Contains(t), null, (q, n) => 0f, t => s.triRegions[t] switch
                {
                    BodyRegion.Hair => hair,
                    BodyRegion.Eye => Eye,
                    _ => skin,
                }, null, 0f, false);
            }

            // ---------- Extra geometry ----------

            /// <summary>Low-poly ellipsoid (6 × 4 facets); centre in mesh units, radii normalised.</summary>
            void Blob(MeshBuilder mb, Vector3 centre, Vector3 radii, Color32 col, BoneWeight w)
            {
                const int seg = 6, rings = 4;
                var r = radii * H;
                Vector3 P(int i, int j)
                {
                    float th = Mathf.PI * j / rings, ph = 2f * Mathf.PI * i / seg;
                    return centre + new Vector3(r.x * Mathf.Sin(th) * Mathf.Cos(ph), r.y * Mathf.Cos(th), r.z * Mathf.Sin(th) * Mathf.Sin(ph));
                }
                for (int j = 0; j < rings; j++)
                    for (int i = 0; i < seg; i++)
                    {
                        Vector3 a = P(i, j), b = P(i + 1, j), c = P(i + 1, j + 1), d = P(i, j + 1);
                        var outward = (a + b + c + d) * 0.25f - centre;
                        mb.Tri(a, b, c, w, w, w, col, outward);
                        mb.Tri(a, c, d, w, w, w, col, outward);
                    }
            }

            /// <summary>Capped low-poly tube from a to b (mesh units).</summary>
            static void Tube(MeshBuilder mb, Vector3 a, Vector3 b, float ra, float rb, int sides, Color32 col, BoneWeight wa, BoneWeight wb)
            {
                var axis = Unit(b - a);
                var u = Unit(Vector3.Cross(axis, Mathf.Abs(axis.y) < 0.9f ? Vector3.up : Vector3.right));
                var v = Vector3.Cross(axis, u);
                for (int i = 0; i < sides; i++)
                {
                    float t0 = 2f * Mathf.PI * i / sides, t1 = 2f * Mathf.PI * (i + 1) / sides;
                    Vector3 d0 = u * Mathf.Cos(t0) + v * Mathf.Sin(t0), d1 = u * Mathf.Cos(t1) + v * Mathf.Sin(t1);
                    mb.Quad(a + d0 * ra, a + d1 * ra, b + d1 * rb, b + d0 * rb, wa, wa, wb, wb, col, d0 + d1);
                    mb.Tri(a, a + d1 * ra, a + d0 * ra, wa, wa, wa, col, -axis);
                    mb.Tri(b, b + d0 * rb, b + d1 * rb, wb, wb, wb, col, axis);
                }
            }

            // ---------- Output ----------

            Result Finish()
            {
                var res = new Result();
                var index = new Dictionary<Color32, int>(new ColorEq());
                foreach (var mb in parts.Values)
                    foreach (var c in mb.col)
                        if (!index.ContainsKey(c)) index[c] = index.Count;
                int size = 4;
                while (size * size < index.Count) size *= 2;
                var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = $"CV{p.id:00}_Palette", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                var px = new Color32[size * size];
                foreach (var kv in index) px[kv.Value] = kv.Key;
                tex.SetPixels32(px);
                tex.Apply(false, false);
                res.palette = tex;

                foreach (var slot in Slots)
                {
                    if (!parts.TryGetValue(slot, out var mb) || mb.Empty) continue;
                    var uv = new Vector2[mb.col.Count];
                    for (int i = 0; i < uv.Length; i++)
                    {
                        int k = index[mb.col[i]];
                        uv[i] = new Vector2((k % size + 0.5f) / size, (k / size + 0.5f) / size);
                    }
                    var m = new Mesh { name = $"CV{p.id:00}_{slot}" };
                    if (mb.pos.Count > 65000) m.indexFormat = IndexFormat.UInt32;
                    m.SetVertices(mb.pos);
                    m.SetNormals(mb.nrm);
                    m.uv = uv;
                    var tris = new int[mb.pos.Count];
                    for (int i = 0; i < tris.Length; i++) tris[i] = i;
                    m.SetTriangles(tris, 0);
                    m.boneWeights = mb.bw.ToArray();
                    m.bindposes = s.bindposes;
                    m.RecalculateBounds();
                    res.meshes[slot] = m;
                }
                return res;
            }
        }

        class ColorEq : IEqualityComparer<Color32>
        {
            public bool Equals(Color32 a, Color32 b) => a.r == b.r && a.g == b.g && a.b == b.b && a.a == b.a;
            public int GetHashCode(Color32 c) => (c.r << 24) | (c.g << 16) | (c.b << 8) | c.a;
        }
    }
}
