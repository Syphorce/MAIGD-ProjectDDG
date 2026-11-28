using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace DeathDebt.Experimental.StyleKit.Editor
{
    /// <summary>
    /// TNC-A6-R02 WP-03: generates the StyleKit's PSX-style assets procedurally (no imports, no TMP) and fills
    /// <c>Generated/TNC_ShellKit.asset</c>. Idempotent: every run overwrites the same paths (existing assets keep their GUIDs).
    /// <list type="bullet">
    /// <item>Textures (64-128 px, point filter, no mips, 15-bit colour with 4x4 Bayer dither) -> <c>Generated/Textures/*.png</c>.</item>
    /// <item>URP materials (Lit / Unlit; alpha clip / transparent / additive; <c>_EMISSION</c> set on the asset for emissive ones) ->
    /// <c>Generated/Materials/*.mat</c>. Keywords are finalised with URP's own <c>BaseShaderGUI.SetMaterialKeywords</c> (via reflection,
    /// so this assembly needs no URP Editor reference).</item>
    /// <item>Meshes (octagonal prism, low-poly bulb) -> <c>Generated/Meshes/*.asset</c>.</item>
    /// <item>Glyph atlas (gate number plates) rendered with <see cref="BuildSignTexture"/>'s TextMesh path.</item>
    /// </list>
    /// Shader.Find is used here (Editor only); runtime presenters only use the materials stored in the kit.
    /// </summary>
    public static class TncStyleKitAssetBuilder
    {
        public const string Root = "Assets/DeathDebt/Experimental/StyleKit/Generated";
        public const string TexDir = Root + "/Textures";
        public const string MatDir = Root + "/Materials";
        public const string MeshDir = Root + "/Meshes";
        public const string KitPath = Root + "/TNC_ShellKit.asset";
        public const string GlyphChars = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ-#.!";
        public const int GlyphCols = 8, GlyphRows = 5, GlyphCell = 16;

        const string Lit = "Universal Render Pipeline/Lit";
        const string Unlit = "Universal Render Pipeline/Unlit";
        const string ParticlesUnlit = "Universal Render Pipeline/Particles/Unlit";

        // Synty meshes (optional; resolved from prefab paths, first MeshFilter)
        const string SyntyStanchion = "Assets/DeathDebt/Synty - Prototype/PolygonGeneric/Prefabs/Base/SM_Bld_Base_Pillar_05.prefab";
        const string SyntyPipe = "Assets/DeathDebt/Synty - Prototype/PolygonGeneric/Prefabs/Building/SM_Gen_Bld_Pipe_Straight_03.prefab";

        static readonly List<string> log = new List<string>();

        [MenuItem("TNC/StyleKit/Build Assets")]
        public static void BuildAllMenu()
        {
            Debug.Log("[TNC StyleKit] " + BuildAll());
        }

        /// <summary>Builds every texture, material, mesh and the shell kit. Returns a one-line report (plus warnings).</summary>
        public static string BuildAll()
        {
            log.Clear();
            EnsureFolder(Root); EnsureFolder(TexDir); EnsureFolder(MatDir); EnsureFolder(MeshDir);
            var tex = BuildTextures();
            var meshes = BuildMeshes();
            var mats = BuildMaterials(tex);
            var kit = BuildKit(mats, meshes);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            var sb = new StringBuilder();
            sb.Append("textures ").Append(tex.Count).Append(", materials ").Append(mats.Count).Append(", meshes ").Append(meshes.Count)
              .Append(", kit ").Append(kit != null ? KitPath : "FAILED").Append(", kit missing materials ").Append(kit != null ? kit.MissingMaterialCount : -1);
            foreach (var l in log) sb.Append(" | ").Append(l);
            return sb.ToString();
        }

        // =================================================================================================================
        // Folders / files
        // =================================================================================================================

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            int i = path.LastIndexOf('/');
            string parent = path.Substring(0, i), leaf = path.Substring(i + 1);
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, leaf);
        }

        static string FullPath(string assetPath)
        {
            return Path.Combine(Directory.GetParent(Application.dataPath).FullName, assetPath.Replace('/', Path.DirectorySeparatorChar));
        }

        static Texture2D WritePng(string name, int w, int h, Color32[] px, bool alpha, TextureWrapMode wrap)
        {
            return WritePngAt(TexDir + "/" + name + ".png", w, h, px, alpha, wrap);
        }

        static Texture2D WritePngAt(string assetPath, int w, int h, Color32[] px, bool alpha, TextureWrapMode wrap)
        {
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false);
            t.SetPixels32(px);
            t.Apply(false, false);
            var bytes = t.EncodeToPNG();
            UnityEngine.Object.DestroyImmediate(t);
            var full = FullPath(assetPath);
            Directory.CreateDirectory(Path.GetDirectoryName(full));
            File.WriteAllBytes(full, bytes);
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            var ti = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (ti != null)
            {
                ti.textureType = TextureImporterType.Default;
                ti.filterMode = FilterMode.Point;
                ti.mipmapEnabled = false;
                ti.wrapMode = wrap;
                ti.sRGBTexture = true;
                ti.alphaSource = alpha ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
                ti.alphaIsTransparency = alpha;
                ti.textureCompression = TextureImporterCompression.Uncompressed;
                ti.npotScale = TextureImporterNPOTScale.None;
                ti.maxTextureSize = 256;
                ti.isReadable = false;
                ti.SaveAndReimport();
            }
            else log.Add("no importer for " + assetPath);
            return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        }

        // =================================================================================================================
        // Procedural textures (PSX: low-res, point filtered, 15-bit dithered)
        // =================================================================================================================

        static float Hash(int x, int y, int s)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + s * 1442695041);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0xFFFFFF) / 16777216f;
            }
        }

        /// <summary>Tileable value noise with integer period.</summary>
        static float Noise(float x, float y, int period, int s)
        {
            int x0 = Mathf.FloorToInt(x), y0 = Mathf.FloorToInt(y);
            float fx = x - x0, fy = y - y0;
            fx = fx * fx * (3f - 2f * fx); fy = fy * fy * (3f - 2f * fy);
            int p = Mathf.Max(1, period);
            Func<int, int, float> H = (a, b) => Hash(((a % p) + p) % p, ((b % p) + p) % p, s);
            float a0 = Mathf.Lerp(H(x0, y0), H(x0 + 1, y0), fx), a1 = Mathf.Lerp(H(x0, y0 + 1), H(x0 + 1, y0 + 1), fx);
            return Mathf.Lerp(a0, a1, fy);
        }

        static Color Hex(string h) { Color c; ColorUtility.TryParseHtmlString(h, out c); return c; }
        static Color Mul(Color c, float k) { return new Color(c.r * k, c.g * k, c.b * k, c.a); }

        static readonly int[] Bayer = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };

        /// <summary>15-bit colour (5 bits per channel) with 4x4 ordered dither: the PlayStation look.</summary>
        static Color32[] Psx(Color[] src, int w, int h)
        {
            var o = new Color32[src.Length];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    var c = src[y * w + x];
                    float d = (Bayer[(y & 3) * 4 + (x & 3)] / 16f - 0.5f) / 31f;
                    o[y * w + x] = new Color32(Q5(c.r + d), Q5(c.g + d), Q5(c.b + d), (byte)Mathf.RoundToInt(Mathf.Clamp01(c.a) * 255f));
                }
            return o;
        }

        static byte Q5(float v) { int q = Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp01(v) * 31f), 0, 31); return (byte)((q << 3) | (q >> 2)); }

        static Color32[] Fill(int w, int h, Func<int, int, Color> f)
        {
            var c = new Color[w * h];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) c[y * w + x] = f(x, y);
            return Psx(c, w, h);
        }

        static Dictionary<string, Texture2D> BuildTextures()
        {
            var t = new Dictionary<string, Texture2D>();
            Color neutral = Hex("#8A86A8"), gun = Hex("#2E2C36"), cw = Hex("#E8E2D6"), cb = Hex("#141216"), brass = Hex("#B08D57");
            Color plum = Hex("#9B5DE5"), stone = Hex("#3A3530"), plank = Hex("#5A4632"), bulb = Hex("#FFE2B0"), practical = Hex("#FFD6A0");
            Color glass = Hex("#16141C"), iron = Hex("#26242A"), rust = Hex("#4A3426");

            // Round 2: classic straight 45° hazard bands (the old zigzag read as a wavy op-art pattern at distance).
            // 64 px = 1 m at UV scale 1 (box parts use metre UVs); period 16 px -> 4 black + 4 off-white bands per metre.
            t["Chevron"] = WritePng("TNC_T_Chevron", 64, 64, Fill(64, 64, (x, y) => HazardBand(x, y, 16, cb, cw, gun, 11)), false, TextureWrapMode.Repeat);

            t["SteelRivet"] = WritePng("TNC_T_SteelRivet", 64, 64, Fill(64, 64, (x, y) => Rivet(neutral, x, y, 21)), false, TextureWrapMode.Repeat);
            t["Plum"] = WritePng("TNC_T_PlumLacquer", 64, 64, Fill(64, 64, (x, y) =>
            {
                var c = Mul(plum, 0.62f + 0.06f * Noise(x / 8f, y / 8f, 8, 31));
                if (y > 40 && y < 46) c = Mul(c, 1.25f);                             // lacquer highlight band
                if (x == 0 || y == 0) c = Mul(c, 0.6f);
                return c;
            }), false, TextureWrapMode.Repeat);

            t["Stone"] = WritePng("TNC_T_Stone", 128, 128, Fill(128, 128, (x, y) =>
            {
                int row = y / 16, off = (row % 2) * 16, bx = ((x + off) % 128) / 32;
                bool mortar = y % 16 < 2 || (x + off) % 32 < 2;
                if (mortar) return Hex("#1E1A18");
                float tone = 0.8f + 0.35f * Hash(bx, row, 41);
                float n = Noise(x / 6f, y / 6f, 21, 42);
                var c = Mul(stone, tone * (0.85f + 0.3f * n));
                if (Hash(x, y, 43) > 0.985f) c = Mul(c, 0.6f);                      // pits
                return c;
            }), false, TextureWrapMode.Repeat);

            t["Planks"] = WritePng("TNC_T_Planks", 128, 128, Fill(128, 128, (x, y) =>
            {
                int p = y / 32; int yy = y % 32;
                if (yy < 2) return Hex("#1A130D");                                  // gap
                float tone = 0.8f + 0.35f * Hash(p, 0, 51);
                float grain = 0.85f + 0.15f * Mathf.Sin((x * 0.35f) + Noise(x / 16f, y / 3f, 8, 52) * 6f + p * 3f);
                var c = Mul(plank, tone * grain);
                if ((x % 64 == 5 || x % 64 == 58) && (yy == 10 || yy == 22)) c = Hex("#2A2622");   // nails
                float scuff = Noise(x / 10f, y / 10f, 13, 53);
                if (scuff > 0.78f) c = Color.Lerp(c, Hex("#8C7A60"), 0.35f);       // worn stage
                return c;
            }), false, TextureWrapMode.Repeat);

            t["Brass"] = WritePng("TNC_T_Brass", 64, 64, Fill(64, 64, (x, y) =>
            {
                float streak = Noise(x / 1.5f, y / 12f, 43, 61);
                var c = Mul(brass, 0.8f + 0.35f * streak);
                if (Hash(x, y, 62) > 0.97f) c = Mul(c, 1.3f);
                return c;
            }), false, TextureWrapMode.Repeat);

            t["Velvet"] = WritePng("TNC_T_Velvet", 64, 64, Fill(64, 64, (x, y) =>
            {
                float fold = 0.75f + 0.25f * Mathf.Sin(x / 64f * Mathf.PI * 4f);
                return Mul(plum, 0.5f * fold * (0.85f + 0.3f * Noise(x / 1f, y / 4f, 64, 71)));
            }), false, TextureWrapMode.Repeat);

            t["Glass"] = WritePng("TNC_T_SmokedGlass", 64, 64, Fill(64, 64, (x, y) =>
            {
                var c = Mul(glass, 0.9f + 0.2f * Noise(x / 8f, y / 8f, 8, 81));
                if (x % 16 == 0 || y % 16 == 0) c = Hex("#2A2733");
                if (Mathf.Abs((x - y) - 10) < 2) c = Color.Lerp(c, Hex("#4A4658"), 0.5f); // specular streak
                return c;
            }), false, TextureWrapMode.Repeat);

            // Round 3: 50 % coverage bold diagonal hatch (shared by the H10 Warning hatch and the H09 Warning state-panel hatch).
            t["Hatch"] = WritePng("TNC_T_Hatch", 64, 64, Fill(64, 64, (x, y) => ((x + y) % 32) < 16 ? Color.white : new Color(1f, 1f, 1f, 0f)), true, TextureWrapMode.Repeat);

            // Round 3 VFX looks. Dust: 64 px soft round puff, alpha falls off with radius, lumpy noise edge, light grain (RGB white:
            // the particle start colour tints it). Debris: 64 px irregular 6-sided shard, hard alpha (clip), shaded faces.
            // Spark: 32 px soft glint for an additive material.
            t["VfxDust"] = WritePng("TNC_T_VfxDust", 64, 64, Fill(64, 64, (x, y) =>
            {
                float dx = (x + 0.5f - 32f) / 32f, dy = (y + 0.5f - 32f) / 32f;
                float r = Mathf.Sqrt(dx * dx + dy * dy) + 0.25f * (Noise(x / 6f, y / 6f, 11, 151) - 0.5f);
                float a = Mathf.Clamp01(1f - r);
                a = a * a * (3f - 2f * a);
                float g = 0.85f + 0.15f * Noise(x / 3f, y / 3f, 22, 152);
                return new Color(g, g, g, a);
            }), true, TextureWrapMode.Clamp);
            t["VfxDebris"] = WritePng("TNC_T_VfxDebris", 64, 64, Fill(64, 64, (x, y) =>
            {
                float px = (x + 0.5f - 32f) / 30f, py = (y + 0.5f - 32f) / 30f;
                float ang = Mathf.Atan2(py, px), rr = Mathf.Sqrt(px * px + py * py);
                // irregular hexagonal shard: radius varies per sector
                int sec = Mathf.FloorToInt((ang / (2f * Mathf.PI) + 1f) * 6f) % 6;
                float lim = 0.55f + 0.4f * Hash(sec, 0, 161);
                if (rr > lim) return new Color(0f, 0f, 0f, 0f);
                float shade = sec % 2 == 0 ? 1f : 0.7f;                            // faceted look
                return new Color(shade, shade, shade, 1f) * (0.85f + 0.15f * Hash(x, y, 162));
            }), true, TextureWrapMode.Clamp);
            t["VfxSpark"] = WritePng("TNC_T_VfxSpark", 32, 32, Fill(32, 32, (x, y) =>
            {
                float r = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(16f, 16f)) / 16f;
                float a = Mathf.Clamp01(1f - r); a *= a;
                return new Color(1f, 1f, 1f, a);
            }), true, TextureWrapMode.Clamp);

            t["Outline"] = WritePng("TNC_T_Outline", 64, 64, Fill(64, 64, (x, y) =>
            {
                int d = Mathf.Min(Mathf.Min(x, 63 - x), Mathf.Min(y, 63 - y));
                bool corner = (x < 10 || x > 53) && (y < 10 || y > 53) && d < 6;
                return d < 3 || corner ? Color.white : new Color(1f, 1f, 1f, 0f);
            }), true, TextureWrapMode.Clamp);

            var cracks = CrackSets(128, 3);
            for (int k = 1; k <= 3; k++)
            {
                int stage = k;
                t["Crack" + k] = WritePng("TNC_T_Crack" + k, 128, 128, Fill(128, 128, (x, y) =>
                {
                    int s = cracks[y * 128 + x];
                    return s > 0 && s <= stage ? Color.white : new Color(1f, 1f, 1f, 0f);
                }), true, TextureWrapMode.Clamp);
            }

            t["Scuff"] = WritePng("TNC_T_Scuff", 64, 64, Fill(64, 64, (x, y) =>
            {
                float r = Vector2.Distance(new Vector2(x, y), new Vector2(32f, 32f)) / 32f;
                float n = Noise(x / 5f, y / 5f, 13, 91) * (1f - r);
                return n > 0.25f ? new Color(0.18f, 0.14f, 0.1f, Mathf.Clamp01((n - 0.25f) * 2.5f)) : new Color(0f, 0f, 0f, 0f);
            }), true, TextureWrapMode.Clamp);

            // Round 2: same straight diagonal bands; one tile = 0.5 m of ring (the presenter sets uRepeat = circumference / 0.5),
            // period 32 px -> 0.25 m -> 4 bands per metre; black edge lines; worn-through paint as alpha holes near band edges.
            t["SweepRing"] = WritePng("TNC_T_SweepRing", 64, 32, Fill(64, 32, (x, y) =>
            {
                if (y < 2 || y > 29) return cb;
                var c = HazardBand(x, y, 32, cb, cw, gun, 101);
                int ph = (x + y) % 16;
                bool nearEdge = ph < 2 || ph > 13;
                return nearEdge && Noise(x / 2f, y / 2f, 32, 102) < 0.3f ? new Color(c.r, c.g, c.b, 0f) : c;
            }), true, TextureWrapMode.Repeat);

            t["Bulb"] = WritePng("TNC_T_Bulb", 32, 32, Fill(32, 32, (x, y) =>
            {
                float r = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(16f, 16f)) / 16f;
                return r < 0.35f ? Color.white : Color.Lerp(bulb, Mul(bulb, 0.55f), Mathf.Clamp01((r - 0.35f) / 0.65f));
            }), false, TextureWrapMode.Clamp);

            t["Gunmetal"] = WritePng("TNC_T_Gunmetal", 64, 64, Fill(64, 64, (x, y) =>
            {
                var c = Mul(gun, 0.85f + 0.3f * Noise(x / 6f, y / 6f, 11, 111));
                if (Mathf.Abs(((x * 3 + y) % 64) - 20) < 1 && Hash(x, y, 112) > 0.4f) c = Mul(c, 1.5f);   // scratches
                return c;
            }), false, TextureWrapMode.Repeat);

            t["Iron"] = WritePng("TNC_T_Iron", 64, 64, Fill(64, 64, (x, y) =>
            {
                var c = Mul(iron, 0.85f + 0.3f * Noise(x / 4f, y / 4f, 16, 121));
                if (Noise(x / 3f, y / 3f, 21, 122) > 0.8f) c = Color.Lerp(c, rust, 0.6f);
                return c;
            }), false, TextureWrapMode.Repeat);

            t["Cannonball"] = WritePng("TNC_T_Cannonball", 32, 32, Fill(32, 32, (x, y) =>
            {
                var c = Mul(Hex("#18171C"), 0.85f + 0.4f * Noise(x / 3f, y / 3f, 10, 131));
                if (x > 6 && x < 12 && y > 20 && y < 26) c = Mul(c, 1.8f);
                return c;
            }), false, TextureWrapMode.Repeat);

            t["PrizeWheel"] = WritePng("TNC_T_PrizeWheel", 128, 128, Fill(128, 128, (x, y) =>
            {
                var d = new Vector2(x + 0.5f - 64f, y + 0.5f - 64f);
                float r = d.magnitude;
                if (r > 63f) return new Color(0f, 0f, 0f, 0f);
                if (r > 58f || r < 9f) return brass;
                int seg = Mathf.FloorToInt((Mathf.Atan2(d.y, d.x) / (2f * Mathf.PI) + 1f) * 12f) % 12;
                var c = seg % 3 == 0 ? Mul(plum, 0.8f) : seg % 3 == 1 ? cw : brass;
                return Mul(c, 0.9f + 0.1f * Hash(x, y, 141));
            }), true, TextureWrapMode.Clamp);

            t["Lamp"] = WritePng("TNC_T_LampWarm", 32, 32, Fill(32, 32, (x, y) => Mul(practical, 0.75f + 0.25f * Mathf.Sin(y / 32f * Mathf.PI))), false, TextureWrapMode.Clamp);

            t["Screen"] = WritePng("TNC_T_ScreenGlow", 64, 64, Fill(64, 64, (x, y) =>
            {
                var c = Mul(Hex("#FFF0D8"), y % 2 == 0 ? 0.8f : 0.55f);
                float vig = 1f - 0.4f * new Vector2((x - 32f) / 32f, (y - 32f) / 32f).sqrMagnitude;
                return Mul(c, Mathf.Clamp01(vig));
            }), false, TextureWrapMode.Clamp);

            t["SignFrame"] = WritePng("TNC_T_SignBulbFrame", 64, 64, Fill(64, 64, (x, y) =>
            {
                int d = Mathf.Min(Mathf.Min(x, 63 - x), Mathf.Min(y, 63 - y));
                if (d >= 8) return new Color(0f, 0f, 0f, 0f);
                float bx = (x % 8) - 3.5f, by = (y % 8) - 3.5f;
                bool onBulb = d >= 1 && d <= 6 && bx * bx + by * by < 6.5f;
                return onBulb ? bulb : Mul(gun, 0.9f);
            }), true, TextureWrapMode.Clamp);

            t["Glyphs"] = BuildGlyphAtlas(TexDir + "/TNC_T_Glyphs.png");
            return t;
        }

        /// <summary>Straight 45° hazard bands, tileable when the texture size is a multiple of <paramref name="period"/>: half the period
        /// black, half off-white, with slightly chipped band edges (paint worn toward gunmetal) and fine grain.</summary>
        static Color HazardBand(int x, int y, int period, Color black, Color white, Color worn, int seed)
        {
            int ph = (x + y) % period, half = period / 2;
            var c = ph < half ? black : white;
            int edge = Mathf.Min(ph % half, half - 1 - (ph % half));              // 0 at a band edge
            if (edge == 0 && Hash(x, y, seed) < 0.45f) c = Color.Lerp(c, worn, 0.7f);
            if (Noise(x / 4f, y / 4f, 16, seed + 1) < 0.1f) c = Color.Lerp(c, worn, 0.45f);
            return Mul(c, 0.92f + 0.08f * Hash(x, y, seed + 2));
        }

        static Color Rivet(Color baseC, int x, int y, int s)
        {
            var c = Mul(baseC, 0.88f + 0.2f * Noise(x / 8f, y / 8f, 8, s));
            if (x == 0 || y == 0) return Mul(baseC, 0.45f);                    // panel seam
            if (x == 1 || y == 1) c = Mul(c, 1.15f);
            for (int ry = 0; ry < 4; ry++)
                for (int rx = 0; rx < 4; rx++)
                {
                    if (rx != 0 && ry != 0) continue;                                // rivets along the panel borders only
                    float cx = 4f + rx * 16f, cy = 4f + ry * 16f;
                    float dx = x + 0.5f - cx, dy = y + 0.5f - cy;
                    float r2 = dx * dx + dy * dy;
                    if (r2 < 3.2f) return dx + dy < 0f ? Mul(baseC, 1.35f) : Mul(baseC, 0.6f);
                }
            return c;
        }

        /// <summary>Crack stage map: 0 = none, k = drawn in stage k (stages are cumulative: stage 2 shows 1 and 2).</summary>
        static int[] CrackSets(int n, int stages)
        {
            var map = new int[n * n];
            var rnd = new System.Random(20261123);
            for (int s = 1; s <= stages; s++)
            {
                int walks = s == 1 ? 1 : 2;
                for (int w = 0; w < walks; w++)
                {
                    float x = n * (0.35f + 0.3f * (float)rnd.NextDouble()), y = n * (0.35f + 0.3f * (float)rnd.NextDouble());
                    float a = (float)(rnd.NextDouble() * Math.PI * 2.0);
                    int len = (int)(n * (0.35f + 0.2f * s * 0.3f));
                    for (int k = 0; k < len; k++)
                    {
                        a += (float)(rnd.NextDouble() - 0.5) * 0.7f;
                        x += Mathf.Cos(a); y += Mathf.Sin(a);
                        for (int oy = 0; oy < 2; oy++) for (int ox = 0; ox < 2; ox++)
                        {
                            int px = Mathf.Clamp((int)x + ox, 0, n - 1), py = Mathf.Clamp((int)y + oy, 0, n - 1);
                            if (map[py * n + px] == 0) map[py * n + px] = s;
                        }
                        if (s >= 2 && rnd.NextDouble() < 0.04)
                        {
                            float bx = x, by = y, ba = a + (rnd.NextDouble() < 0.5 ? 1.1f : -1.1f);
                            for (int b = 0; b < n / 8; b++)
                            {
                                ba += (float)(rnd.NextDouble() - 0.5) * 0.6f; bx += Mathf.Cos(ba); by += Mathf.Sin(ba);
                                int px = Mathf.Clamp((int)bx, 0, n - 1), py = Mathf.Clamp((int)by, 0, n - 1);
                                if (map[py * n + px] == 0) map[py * n + px] = s;
                            }
                        }
                    }
                }
            }
            return map;
        }

        // =================================================================================================================
        // Text rendering (TextMesh + LegacyRuntime.ttf in a preview scene; bitmap fallback)
        // =================================================================================================================

        /// <summary>
        /// Renders <paramref name="text"/> into a point-filtered PNG of w x h (PSX: hard pixels, foreground/background only) using the legacy
        /// TextMesh and the built-in font LegacyRuntime.ttf, through a temporary camera + RenderTexture in an Editor preview scene that is
        /// closed afterwards. No TMP, no imports. If the render comes back empty (e.g. the pipeline refused the request) a built-in 5x7
        /// bitmap font is used instead. Returns the asset path written.
        /// </summary>
        public static string BuildSignTexture(string text, int w, int h, Color fg, Color bg, string outPath)
        {
            w = Mathf.Clamp(w, 8, 512); h = Mathf.Clamp(h, 8, 512);
            bool viaTextMesh;
            var px = RenderTexts(new[] { text ?? "" }, w, h, fg, bg, out viaTextMesh)[0];
            WritePngAt(outPath, w, h, px, bg.a < 1f, TextureWrapMode.Clamp);
            log.Add("sign '" + text + "' -> " + outPath + (viaTextMesh ? " (TextMesh)" : " (bitmap fallback)"));
            return outPath;
        }

        static Texture2D BuildGlyphAtlas(string path)
        {
            int W = GlyphCols * GlyphCell, H = GlyphRows * GlyphCell;
            var atlas = new Color32[W * H];
            var texts = new List<string>();
            foreach (var ch in GlyphChars) texts.Add(ch.ToString());
            bool viaTextMesh;
            var cells = RenderTexts(texts, GlyphCell, GlyphCell, Color.white, new Color(1f, 1f, 1f, 0f), out viaTextMesh);
            for (int i = 0; i < cells.Length; i++)
            {
                int cx = i % GlyphCols, cy = i / GlyphCols;
                int ox = cx * GlyphCell, oy = H - (cy + 1) * GlyphCell;          // top row first (texture y grows upward)
                for (int y = 0; y < GlyphCell; y++) for (int x = 0; x < GlyphCell; x++) atlas[(oy + y) * W + ox + x] = cells[i][y * GlyphCell + x];
            }
            log.Add("glyph atlas " + W + "x" + H + (viaTextMesh ? " via TextMesh" : " via bitmap fallback"));
            return WritePngAt(path, W, H, atlas, true, TextureWrapMode.Clamp);
        }

        static Color32[][] RenderTexts(IList<string> texts, int w, int h, Color fg, Color bg, out bool allViaTextMesh)
        {
            var result = new Color32[texts.Count][];
            allViaTextMesh = true;
            const int SS = 4;                                                      // supersample, then threshold to hard pixels
            Scene scene = default(Scene);
            GameObject camGo = null, textGo = null;
            RenderTexture rt = null; Texture2D read = null;
            bool sceneOpen = false;
            try
            {
                scene = EditorSceneManager.NewPreviewScene();
                sceneOpen = true;
                camGo = new GameObject("TNC_SignCamera");
                SceneManager.MoveGameObjectToScene(camGo, scene);
                var cam = camGo.AddComponent<Camera>();
                cam.scene = scene;
                cam.enabled = false;
                cam.orthographic = true;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = Color.black;
                cam.nearClipPlane = 0.01f; cam.farClipPlane = 50f;
                cam.cullingMask = ~0;

                var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                textGo = new GameObject("TNC_SignText");
                SceneManager.MoveGameObjectToScene(textGo, scene);
                var tm = textGo.AddComponent<TextMesh>();
                var mr = textGo.GetComponent<MeshRenderer>();
                if (font != null) { tm.font = font; mr.sharedMaterial = font.material; }
                tm.anchor = TextAnchor.MiddleCenter;
                tm.alignment = TextAlignment.Center;
                tm.fontSize = 64;
                tm.characterSize = 0.1f;
                tm.color = Color.white;

                rt = new RenderTexture(w * SS, h * SS, 24, RenderTextureFormat.ARGB32);
                rt.Create();
                read = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
                for (int i = 0; i < texts.Count; i++)
                {
                    string s = texts[i];
                    Color32[] px = null;
                    if (font != null && !string.IsNullOrEmpty(s.Trim()))
                    {
                        font.RequestCharactersInTexture(s, tm.fontSize);
                        tm.text = s;
                        var b = mr.bounds;
                        float aspect = (float)w / h;
                        float half = b.size.sqrMagnitude > 1e-6f ? Mathf.Max(b.extents.y, b.extents.x / aspect) * 1.12f : 0.4f * Mathf.Max(1, s.Length);
                        cam.orthographicSize = Mathf.Max(0.01f, half);
                        cam.transform.position = new Vector3(b.center.x, b.center.y, -10f);
                        cam.transform.rotation = Quaternion.identity;
                        RenderInto(cam, rt);
                        var prev = RenderTexture.active;
                        RenderTexture.active = rt;
                        read.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                        read.Apply(false, false);
                        RenderTexture.active = prev;
                        px = Downsample(read.GetPixels32(), rt.width, rt.height, SS, fg, bg);
                    }
                    if (px == null || !AnyForeground(px, fg))
                    {
                        if (!string.IsNullOrEmpty(s.Trim())) allViaTextMesh = false;
                        px = BitmapText(s, w, h, fg, bg);
                    }
                    result[i] = px;
                }
            }
            catch (Exception e)
            {
                log.Add("TextMesh render failed (" + e.GetType().Name + ": " + e.Message + "); bitmap fallback used");
                allViaTextMesh = false;
                for (int i = 0; i < texts.Count; i++) if (result[i] == null) result[i] = BitmapText(texts[i], w, h, fg, bg);
            }
            finally
            {
                if (read != null) UnityEngine.Object.DestroyImmediate(read);
                if (rt != null) { rt.Release(); UnityEngine.Object.DestroyImmediate(rt); }
                if (textGo != null) UnityEngine.Object.DestroyImmediate(textGo);
                if (camGo != null) UnityEngine.Object.DestroyImmediate(camGo);
                if (sceneOpen) EditorSceneManager.ClosePreviewScene(scene);
            }
            return result;
        }

        /// <summary>SRP render request when the active pipeline supports it (URP 17), else the legacy Camera.Render.</summary>
        static void RenderInto(Camera cam, RenderTexture rt)
        {
            var req = new RenderPipeline.StandardRequest();
            if (GraphicsSettings.currentRenderPipeline != null && RenderPipeline.SupportsRenderRequest(cam, req))
            {
                req.destination = rt;
                RenderPipeline.SubmitRenderRequest(cam, req);
            }
            else
            {
                cam.targetTexture = rt;
                cam.Render();
                cam.targetTexture = null;
            }
        }

        static Color32[] Downsample(Color32[] src, int sw, int sh, int ss, Color fg, Color bg)
        {
            int w = sw / ss, h = sh / ss;
            var o = new Color32[w * h];
            Color32 f = fg, b = bg;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float sum = 0f;
                    for (int j = 0; j < ss; j++) for (int i = 0; i < ss; i++)
                    {
                        var c = src[(y * ss + j) * sw + x * ss + i];
                        sum += (c.r + c.g + c.b) / (3f * 255f);
                    }
                    o[y * w + x] = sum / (ss * ss) > 0.35f ? f : b;
                }
            return o;
        }

        static bool AnyForeground(Color32[] px, Color fg)
        {
            Color32 f = fg;
            for (int i = 0; i < px.Length; i++) if (px[i].r == f.r && px[i].g == f.g && px[i].b == f.b && px[i].a == f.a) return true;
            return false;
        }

        // 5x7 bitmap font, rows top to bottom, 5 bits each (bit 4 = left column), as 14 hex digits per glyph.
        static readonly Dictionary<char, string> Font5x7 = new Dictionary<char, string>
        {
            {'0',"0E11131519110E"}, {'1',"040C040404040E"}, {'2',"0E11010204081F"}, {'3',"1F02040201110E"},
            {'4',"02060A121F0202"}, {'5',"1F101E0101110E"}, {'6',"0608101E11110E"}, {'7',"1F010204080808"},
            {'8',"0E11110E11110E"}, {'9',"0E11110F01020C"}, {'A',"0E1111111F1111"}, {'B',"1E11111E11111E"},
            {'C',"0E11101010110E"}, {'D',"1C12111111121C"}, {'E',"1F10101E10101F"}, {'F',"1F10101E101010"},
            {'G',"0E11101711110F"}, {'H',"1111111F111111"}, {'I',"0E04040404040E"}, {'J',"0702020202120C"},
            {'K',"11121418141211"}, {'L',"1010101010101F"}, {'M',"111B1515111111"}, {'N',"11111915131111"},
            {'O',"0E11111111110E"}, {'P',"1E11111E101010"}, {'Q',"0E11111115120D"}, {'R',"1E11111E141211"},
            {'S',"0F10100E01011E"}, {'T',"1F040404040404"}, {'U',"1111111111110E"}, {'V',"11111111110A04"},
            {'W',"1111111515150A"}, {'X',"11110A040A1111"}, {'Y',"1111110A040404"}, {'Z',"1F01020408101F"},
            {'-',"0000001F000000"}, {'#',"0A0A1F0A1F0A0A"}, {'.',"00000000000C0C"}, {'!',"04040404040004"},
        };

        static int GlyphRow(string hex, int row)
        {
            return Convert.ToInt32(hex.Substring(row * 2, 2), 16);
        }

        /// <summary>Hard-pixel 5x7 text, scaled by an integer factor to fit w x h, centred.</summary>
        static Color32[] BitmapText(string s, int w, int h, Color fg, Color bg)
        {
            var o = new Color32[w * h];
            Color32 f = fg, b = bg;
            for (int i = 0; i < o.Length; i++) o[i] = b;
            s = (s ?? "").ToUpperInvariant();
            if (s.Length == 0) return o;
            int tw = s.Length * 6 - 1, th = 7;
            int k = Mathf.Max(1, Mathf.Min(w / Mathf.Max(1, tw), h / th));
            int x0 = (w - tw * k) / 2, y0 = (h - th * k) / 2;
            for (int c = 0; c < s.Length; c++)
            {
                string g;
                if (!Font5x7.TryGetValue(s[c], out g)) continue;
                for (int row = 0; row < 7; row++)
                {
                    int bits = GlyphRow(g, row);
                    for (int col = 0; col < 5; col++)
                    {
                        if ((bits & (0x10 >> col)) == 0) continue;
                        for (int yy = 0; yy < k; yy++) for (int xx = 0; xx < k; xx++)
                        {
                            int px = x0 + (c * 6 + col) * k + xx, py = y0 + (6 - row) * k + yy;   // texture y grows upward
                            if (px >= 0 && px < w && py >= 0 && py < h) o[py * w + px] = f;
                        }
                    }
                }
            }
            return o;
        }

        // =================================================================================================================
        // Meshes
        // =================================================================================================================

        static Dictionary<string, Mesh> BuildMeshes()
        {
            var d = new Dictionary<string, Mesh>();
            d["Octagon"] = SaveMesh("TNC_OctagonPrism", OctagonPrism());
            d["Bulb"] = SaveMesh("TNC_Bulb", LowSphere(8, 6));
            return d;
        }

        static Mesh SaveMesh(string name, Mesh src)
        {
            string path = MeshDir + "/" + name + ".asset";
            var m = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (m == null)
            {
                src.name = name;
                AssetDatabase.CreateAsset(src, path);
                return src;
            }
            m.Clear();
            m.vertices = src.vertices; m.normals = src.normals; m.uv = src.uv; m.triangles = src.triangles;
            m.RecalculateBounds();
            EditorUtility.SetDirty(m);
            UnityEngine.Object.DestroyImmediate(src);
            return m;
        }

        /// <summary>Octagonal prism fitting the unit cube (flat-shaded sides, u around, v up; planar caps).</summary>
        static Mesh OctagonPrism()
        {
            const int N = 8;
            float r = 0.5f / Mathf.Cos(Mathf.PI / N);
            var v = new List<Vector3>(); var n = new List<Vector3>(); var uv = new List<Vector2>(); var t = new List<int>();
            Func<int, Vector3> P = k => { float a = Mathf.PI / N + 2f * Mathf.PI * k / N; return new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r); };
            for (int k = 0; k < N; k++)
            {
                Vector3 a = P(k), b = P(k + 1);
                var nn = Vector3.Cross(Vector3.up, b - a).normalized;               // outward (see winding note in TncMeshCache)
                int o = v.Count;
                v.Add(a + Vector3.down * 0.5f); v.Add(a + Vector3.up * 0.5f); v.Add(b + Vector3.up * 0.5f); v.Add(b + Vector3.down * 0.5f);
                for (int i = 0; i < 4; i++) n.Add(nn);
                float u0 = (float)k / N * 4f, u1 = (float)(k + 1) / N * 4f;
                uv.Add(new Vector2(u0, 0f)); uv.Add(new Vector2(u0, 1f)); uv.Add(new Vector2(u1, 1f)); uv.Add(new Vector2(u1, 0f));
                t.Add(o); t.Add(o + 1); t.Add(o + 2); t.Add(o); t.Add(o + 2); t.Add(o + 3);
            }
            for (int cap = 0; cap < 2; cap++)
            {
                float y = cap == 0 ? 0.5f : -0.5f;
                var nn = cap == 0 ? Vector3.up : Vector3.down;
                int c = v.Count;
                v.Add(new Vector3(0f, y, 0f)); n.Add(nn); uv.Add(new Vector2(0.5f, 0.5f));
                for (int k = 0; k <= N; k++)
                {
                    var p = P(k); v.Add(p + Vector3.up * y); n.Add(nn); uv.Add(new Vector2(p.x + 0.5f, p.z + 0.5f));
                }
                for (int k = 0; k < N; k++)
                {
                    if (cap == 0) { t.Add(c); t.Add(c + 2 + k); t.Add(c + 1 + k); }
                    else { t.Add(c); t.Add(c + 1 + k); t.Add(c + 2 + k); }
                }
            }
            var m = new Mesh();
            m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv); m.SetTriangles(t, 0);
            m.RecalculateBounds();
            return m;
        }

        /// <summary>Low-poly UV sphere, diameter 1 (PSX bulbs).</summary>
        static Mesh LowSphere(int lon, int lat)
        {
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var t = new List<int>();
            for (int i = 0; i <= lat; i++)
            {
                float th = Mathf.PI * i / lat;
                for (int j = 0; j <= lon; j++)
                {
                    float ph = 2f * Mathf.PI * j / lon;
                    v.Add(new Vector3(Mathf.Sin(th) * Mathf.Cos(ph), Mathf.Cos(th), Mathf.Sin(th) * Mathf.Sin(ph)) * 0.5f);
                    uv.Add(new Vector2((float)j / lon, 1f - (float)i / lat));
                }
            }
            int row = lon + 1;
            for (int i = 0; i < lat; i++)
                for (int j = 0; j < lon; j++)
                {
                    int a = i * row + j, b = a + 1, c = a + row, d = c + 1;
                    t.Add(a); t.Add(b); t.Add(c);
                    t.Add(b); t.Add(d); t.Add(c);
                }
            var m = new Mesh();
            m.SetVertices(v); m.SetUVs(0, uv); m.SetTriangles(t, 0);
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        static Mesh Builtin(string file, PrimitiveType fallback)
        {
            Mesh m = null;
            try { m = Resources.GetBuiltinResource<Mesh>(file); } catch (Exception) { m = null; }
            if (m != null) return m;
            var go = GameObject.CreatePrimitive(fallback);
            m = go.GetComponent<MeshFilter>().sharedMesh;
            UnityEngine.Object.DestroyImmediate(go);
            return m;
        }

        static Mesh SyntyMesh(string prefabPath)
        {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            var mf = go != null ? go.GetComponentInChildren<MeshFilter>(true) : null;
            if (mf == null || mf.sharedMesh == null) { log.Add("Synty mesh not found (fallback primitive): " + prefabPath); return null; }
            return mf.sharedMesh;
        }

        // =================================================================================================================
        // Materials
        // =================================================================================================================

        enum Surface { Opaque, Clip, Transparent, Additive }

        static Dictionary<string, Material> BuildMaterials(Dictionary<string, Texture2D> t)
        {
            var d = new Dictionary<string, Material>();
            Color white = Color.white, bulbC = Hex("#FFE2B0"), practical = Hex("#FFD6A0");
            Func<string, Texture2D> T = k => { Texture2D x; return t.TryGetValue(k, out x) ? x : null; };

            d["steelLacquer"] = Make("TNC_SteelLacquer", Lit, Surface.Opaque, T("SteelRivet"), white, Vector2.one, 0.45f, 0.3f);
            d["gunmetal"] = Make("TNC_Gunmetal", Lit, Surface.Opaque, T("Gunmetal"), white, Vector2.one, 0.5f, 0.6f);
            d["chevron"] = Make("TNC_Chevron", Lit, Surface.Opaque, T("Chevron"), white, Vector2.one, 0.35f, 0.1f);
            d["brass"] = Make("TNC_Brass", Lit, Surface.Opaque, T("Brass"), white, Vector2.one, 0.6f, 0.8f);
            d["plumLacquer"] = Make("TNC_PlumLacquer", Lit, Surface.Opaque, T("Plum"), white, Vector2.one, 0.65f, 0.1f);
            d["velvet"] = Make("TNC_Velvet", Lit, Surface.Opaque, T("Velvet"), white, Vector2.one, 0.08f, 0f);
            d["stone"] = Make("TNC_Stone", Lit, Surface.Opaque, T("Stone"), white, Vector2.one, 0.1f, 0f);
            d["planks"] = Make("TNC_Planks", Lit, Surface.Opaque, T("Planks"), white, Vector2.one, 0.2f, 0f);
            d["iron"] = Make("TNC_Iron", Lit, Surface.Opaque, T("Iron"), white, Vector2.one, 0.3f, 0.5f);
            d["smokedGlass"] = Make("TNC_SmokedGlass", Lit, Surface.Opaque, T("Glass"), white, Vector2.one, 0.85f, 0f);
            d["prizeWheel"] = Make("TNC_PrizeWheel", Lit, Surface.Clip, T("PrizeWheel"), white, Vector2.one, 0.55f, 0.1f);
            d["cannonball"] = Make("TNC_Cannonball", Lit, Surface.Opaque, T("Cannonball"), white, Vector2.one, 0.55f, 0.7f);
            d["accent"] = Make("TNC_Accent", Unlit, Surface.Opaque, null, white, Vector2.one, 0f, 0f);
            // Round 2: HDR emission ~2.5 (bloom comes from the environment Volume); presenters' property blocks use the same factor.
            d["bulb"] = Make("TNC_Bulb", Lit, Surface.Opaque, T("Bulb"), bulbC, Vector2.one, 0.7f, 0f, Mul(bulbC, TncPresentCommon.BulbEmission), T("Bulb"));
            d["lampWarm"] = Make("TNC_LampWarm", Lit, Surface.Opaque, T("Lamp"), practical, Vector2.one, 0.5f, 0f, Mul(practical, 2f), T("Lamp"));
            d["screenGlow"] = Make("TNC_ScreenGlow", Lit, Surface.Opaque, T("Screen"), white, Vector2.one, 0.8f, 0f, Mul(Hex("#FFF0D8"), 1.2f), T("Screen"));
            d["signBulbFrame"] = Make("TNC_SignBulbFrame", Lit, Surface.Clip, T("SignFrame"), white, Vector2.one, 0.5f, 0.2f, Mul(bulbC, 1.6f), T("SignFrame"));
            d["hatchOverlay"] = Make("TNC_HatchOverlay", Unlit, Surface.Clip, T("Hatch"), white, new Vector2(2f, 2f), 0f, 0f);
            d["outlineOverlay"] = Make("TNC_OutlineOverlay", Unlit, Surface.Clip, T("Outline"), white, Vector2.one, 0f, 0f);
            d["crack1"] = Make("TNC_CrackOverlay_1", Unlit, Surface.Clip, T("Crack1"), Hex("#141216"), Vector2.one, 0f, 0f);
            d["crack2"] = Make("TNC_CrackOverlay_2", Unlit, Surface.Clip, T("Crack2"), Hex("#141216"), Vector2.one, 0f, 0f);
            d["crack3"] = Make("TNC_CrackOverlay_3", Unlit, Surface.Clip, T("Crack3"), Hex("#141216"), Vector2.one, 0f, 0f);
            d["scuff"] = Make("TNC_Scuff", Unlit, Surface.Transparent, T("Scuff"), white, Vector2.one, 0f, 0f);
            d["sweepRing"] = Make("TNC_SweepRing", Lit, Surface.Clip, T("SweepRing"), white, Vector2.one, 0.3f, 0f);
            d["ghostGlow"] = Make("TNC_GhostGlow", Unlit, Surface.Additive, null, new Color(0.92f, 0.95f, 1f, 0.5f), Vector2.one, 0f, 0f);
            d["glyphs"] = Make("TNC_Glyphs", Unlit, Surface.Clip, T("Glyphs"), bulbC, Vector2.one, 0f, 0f);
            // Round 3 particle looks (vertex colour from the particle start colour multiplies the white textures)
            d["vfxDust"] = Make("TNC_VFX_Dust", ParticlesUnlit, Surface.Transparent, T("VfxDust"), white, Vector2.one, 0f, 0f);
            d["vfxDebris"] = Make("TNC_VFX_Debris", ParticlesUnlit, Surface.Clip, T("VfxDebris"), white, Vector2.one, 0f, 0f);
            d["vfxSpark"] = Make("TNC_VFX_Spark", ParticlesUnlit, Surface.Additive, T("VfxSpark"), white, Vector2.one, 0f, 0f);
            var missing = new List<string>();
            foreach (var kv in d) if (kv.Value == null) missing.Add(kv.Key);
            foreach (var k in missing) d.Remove(k);
            return d;
        }

        static Material Make(string name, string shaderName, Surface surface, Texture2D tex, Color baseColor, Vector2 tiling, float smooth, float metal,
                             Color? emission = null, Texture2D emissionMap = null)
        {
            var sh = Shader.Find(shaderName);
            if (sh == null) { log.Add("shader not found: " + shaderName + " (" + name + ")"); return null; }
            string path = MatDir + "/" + name + ".mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(sh) { name = name }; AssetDatabase.CreateAsset(m, path); }
            else { m.shader = sh; m.shaderKeywords = new string[0]; }

            SetTex(m, "_BaseMap", tex, tiling);
            SetTex(m, "_MainTex", tex, tiling);
            SetColor(m, "_BaseColor", baseColor);
            SetColor(m, "_Color", baseColor);
            SetFloat(m, "_Smoothness", smooth);
            SetFloat(m, "_Glossiness", smooth);
            SetFloat(m, "_Metallic", metal);
            SetFloat(m, "_WorkflowMode", 1f);
            SetFloat(m, "_SpecularHighlights", 1f);
            SetFloat(m, "_EnvironmentReflections", 1f);
            SetFloat(m, "_ReceiveShadows", 1f);
            SetFloat(m, "_Cull", 2f);
            SetFloat(m, "_QueueOffset", 0f);

            // surface
            bool clip = surface == Surface.Clip, transparent = surface == Surface.Transparent || surface == Surface.Additive;
            SetFloat(m, "_Surface", transparent ? 1f : 0f);
            SetFloat(m, "_Blend", surface == Surface.Additive ? 2f : 0f);
            SetFloat(m, "_AlphaClip", clip ? 1f : 0f);
            SetFloat(m, "_Cutoff", 0.5f);
            if (clip) { m.EnableKeyword("_ALPHATEST_ON"); m.SetOverrideTag("RenderType", "TransparentCutout"); m.renderQueue = (int)RenderQueue.AlphaTest; }
            if (transparent)
            {
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.SetOverrideTag("RenderType", "Transparent");
                SetFloat(m, "_SrcBlend", (float)BlendMode.SrcAlpha);
                SetFloat(m, "_DstBlend", (float)(surface == Surface.Additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
                SetFloat(m, "_SrcBlendAlpha", (float)BlendMode.One);
                SetFloat(m, "_DstBlendAlpha", (float)(surface == Surface.Additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
                SetFloat(m, "_ZWrite", 0f);
                m.renderQueue = (int)RenderQueue.Transparent;
            }
            else
            {
                SetFloat(m, "_SrcBlend", (float)BlendMode.One);
                SetFloat(m, "_DstBlend", (float)BlendMode.Zero);
                SetFloat(m, "_ZWrite", 1f);
            }

            // emission
            if (emission.HasValue)
            {
                SetColor(m, "_EmissionColor", emission.Value);
                if (emissionMap != null) SetTex(m, "_EmissionMap", emissionMap, tiling);
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                m.EnableKeyword("_EMISSION");
            }
            else
            {
                SetColor(m, "_EmissionColor", Color.black);
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
                m.DisableKeyword("_EMISSION");
            }

            ApplyUrpKeywords(m);
            if (emission.HasValue) m.EnableKeyword("_EMISSION");                  // the asset must carry _EMISSION (runtime blocks tint it)
            if (transparent) { m.SetShaderPassEnabled("ShadowCaster", false); m.SetShaderPassEnabled("DepthOnly", false); }
            EditorUtility.SetDirty(m);
            return m;
        }

        static MethodInfo setKeywords;
        static bool setKeywordsSearched;

        /// <summary>Calls URP's own UnityEditor.BaseShaderGUI.SetMaterialKeywords(Material, Action, Action) when it can be found.</summary>
        static void ApplyUrpKeywords(Material m)
        {
            if (!setKeywordsSearched)
            {
                setKeywordsSearched = true;
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    var type = asm.GetType("UnityEditor.BaseShaderGUI", false);
                    if (type == null) continue;
                    setKeywords = type.GetMethod("SetMaterialKeywords", BindingFlags.Public | BindingFlags.Static, null,
                                                 new[] { typeof(Material), typeof(Action<Material>), typeof(Action<Material>) }, null);
                    if (setKeywords != null) break;
                }
                if (setKeywords == null) log.Add("URP BaseShaderGUI.SetMaterialKeywords not found; manual keywords kept");
            }
            if (setKeywords == null) return;
            try { setKeywords.Invoke(null, new object[] { m, null, null }); }
            catch (Exception e) { log.Add("SetMaterialKeywords failed on " + m.name + ": " + e.GetType().Name); }
        }

        static void SetTex(Material m, string p, Texture2D t, Vector2 tiling)
        {
            if (!m.HasProperty(p)) return;
            m.SetTexture(p, t);
            m.SetTextureScale(p, tiling);
            m.SetTextureOffset(p, Vector2.zero);
        }
        static void SetColor(Material m, string p, Color c) { if (m.HasProperty(p)) m.SetColor(p, c); }
        static void SetFloat(Material m, string p, float v) { if (m.HasProperty(p)) m.SetFloat(p, v); }

        // =================================================================================================================
        // Kit
        // =================================================================================================================

        static TncShellKit BuildKit(Dictionary<string, Material> m, Dictionary<string, Mesh> meshes)
        {
            var kit = AssetDatabase.LoadAssetAtPath<TncShellKit>(KitPath);
            if (kit == null) { kit = ScriptableObject.CreateInstance<TncShellKit>(); AssetDatabase.CreateAsset(kit, KitPath); }
            Func<string, Material> M = k => { Material x; return m.TryGetValue(k, out x) ? x : null; };
            Func<string, Mesh> G = k => { Mesh x; return meshes.TryGetValue(k, out x) ? x : null; };
            kit.cubeMesh = Builtin("Cube.fbx", PrimitiveType.Cube);
            kit.cylinderMesh = Builtin("Cylinder.fbx", PrimitiveType.Cylinder);
            kit.sphereMesh = Builtin("Sphere.fbx", PrimitiveType.Sphere);
            kit.quadMesh = Builtin("Quad.fbx", PrimitiveType.Quad);
            kit.octagonPrismMesh = G("Octagon");
            kit.bulbMesh = G("Bulb");
            kit.stanchionPostMesh = SyntyMesh(SyntyStanchion);
            kit.hydraulicPipeMesh = SyntyMesh(SyntyPipe);
            kit.steelLacquer = M("steelLacquer"); kit.gunmetal = M("gunmetal"); kit.chevron = M("chevron"); kit.brass = M("brass");
            kit.plumLacquer = M("plumLacquer"); kit.iron = M("iron"); kit.cannonball = M("cannonball");
            kit.velvet = M("velvet"); kit.stone = M("stone"); kit.planks = M("planks"); kit.smokedGlass = M("smokedGlass"); kit.prizeWheel = M("prizeWheel");
            kit.accent = M("accent"); kit.bulb = M("bulb"); kit.lampWarm = M("lampWarm"); kit.screenGlow = M("screenGlow"); kit.signBulbFrame = M("signBulbFrame");
            kit.hatchOverlay = M("hatchOverlay"); kit.outlineOverlay = M("outlineOverlay");
            kit.crackOverlay1 = M("crack1"); kit.crackOverlay2 = M("crack2"); kit.crackOverlay3 = M("crack3");
            kit.scuff = M("scuff"); kit.sweepRing = M("sweepRing"); kit.ghostGlow = M("ghostGlow");
            kit.vfxDust = M("vfxDust"); kit.vfxDebris = M("vfxDebris"); kit.vfxSpark = M("vfxSpark");
            kit.glyphs = M("glyphs"); kit.glyphChars = GlyphChars; kit.glyphColumns = GlyphCols; kit.glyphRows = GlyphRows;
            kit.uvPerMetre = 1f;
            EditorUtility.SetDirty(kit);
            return kit;
        }
    }
}
