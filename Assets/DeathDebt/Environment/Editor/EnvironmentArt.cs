using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace DeathDebt.Environment.Editor
{
    /// <summary>
    /// Procedural, low-resolution (PSX-style, point-filtered) textures for the Gate H environment, plus a 5×7 dot-matrix font
    /// for signs. Everything is drawn here from code: no imported or third-party art. Textures are regenerated on every build
    /// (they derive from <see cref="EnvironmentTuning"/>); the PNGs keep their GUIDs, so materials keep pointing at them.
    /// </summary>
    public static class EnvironmentArt
    {
        public const string TextureDir = "Assets/DeathDebt/Environment/Textures";

        // ---------------------------------------------------------------- surfaces

        /// <summary>4 m × 4 m of cast concrete: 2 m form panels, tie holes and rain streaks.</summary>
        public static Texture2D WallConcrete(Color concrete) => Save("Env_WallConcrete", 128, 128, false, (x, y) =>
        {
            float u = x / 128f, v = y / 128f;
            float n = 0.82f + 0.3f * Fbm(u, v, 3, 8, 4);
            float streak = Fbm(u, 0f, 9, 32, 2);
            n *= 1f - 0.22f * Mathf.Clamp01(streak - 0.45f) * 3f * v;
            if (x % 64 == 0 || y % 64 == 0) n *= 0.62f;
            if ((x % 32 == 15 || x % 32 == 16) && (y % 32 == 15 || y % 32 == 16)) n *= 0.45f;
            return Scale(concrete, n);
        });

        /// <summary>4 m × 4 m of floor slab: 2 m saw cuts, stains and scuffs.</summary>
        public static Texture2D FloorConcrete(Color concrete) => Save("Env_FloorConcrete", 128, 128, false, (x, y) =>
        {
            float u = x / 128f, v = y / 128f;
            float n = 0.52f + 0.16f * Fbm(u, v, 5, 4, 3) + 0.08f * Fbm(u, v, 6, 32, 2);
            if (x % 64 == 0 || y % 64 == 0) n *= 0.55f;
            if (Hash(x, y, 77) > 0.985f) n *= 0.7f;
            return Scale(concrete, n);
        });

        /// <summary>Dark steel plate: brushed lines, light wear.</summary>
        public static Texture2D Steel(Color charcoal) => Save("Env_Steel", 64, 64, false, (x, y) =>
        {
            float n = 1.6f + 0.5f * Fbm(x / 64f, y / 64f, 12, 4, 3) + 0.25f * Hash(0, y, 13);
            if (x % 32 < 2 && y % 32 < 2) n += 0.9f;
            return Scale(charcoal, n);
        });

        /// <summary>Walkway grating (alpha-clipped): 8 px cells.</summary>
        public static Texture2D Grating(Color charcoal) => Save("Env_Grating", 64, 64, true, (x, y) =>
        {
            bool bar = x % 8 < 2 || y % 8 < 2;
            var c = Scale(charcoal, 2.2f + 0.4f * Hash(x / 8, y / 8, 21));
            c.a = bar ? 1f : 0f;
            return c;
        });

        /// <summary>Lighting truss face (alpha-clipped): top and bottom chords with a zig-zag web; tile it 4× along a beam.</summary>
        public static Texture2D Truss(Color charcoal) => Save("Env_Truss", 64, 64, true, (x, y) =>
        {
            bool chord = y < 7 || y > 56;
            float zig = Mathf.Abs((x % 64) / 32f - 1f) * 64f; // 0..64..0
            bool web = Mathf.Abs(y - zig) < 4.5f || x < 4 || x > 59;
            var c = Scale(charcoal, 2.4f);
            c.a = chord || web ? 1f : 0f;
            return c;
        });

        /// <summary>45° danger stripes, 0.5 m pitch per 1 m tile, slightly worn.</summary>
        public static Texture2D DangerStripes(Color danger, Color charcoal) => Save("Env_DangerStripes", 64, 64, false, (x, y) =>
        {
            bool red = ((x + y) / 16) % 2 == 0;
            float wear = Fbm(x / 64f, y / 64f, 31, 8, 2);
            var c = red ? danger : Scale(charcoal, 1.4f);
            return Color.Lerp(c, Scale(charcoal, 1.8f), wear > 0.7f ? 0.5f : 0f);
        });

        /// <summary>Bollard sleeve: horizontal danger bands over dark steel.</summary>
        public static Texture2D BollardBands(Color danger, Color charcoal) => Save("Env_BollardBands", 16, 64, false, (x, y) =>
            (y / 8) % 2 == 0 && y > 8 ? Scale(danger, 0.85f) : Scale(charcoal, 1.8f));

        /// <summary>One leaf of a heavy double door (1.3 m × 2.8 m): ribbed steel, dark edges, striped kick band.</summary>
        public static Texture2D Door(Color charcoal, Color danger) => Save("Env_Door", 128, 128, false, (x, y) =>
        {
            if (y < 12) return ((x + y) / 8) % 2 == 0 ? danger : Scale(charcoal, 1.3f);
            float n = 2.4f + 0.4f * Fbm(x / 128f, y / 128f, 41, 8, 2);
            if (y % 16 == 0) n *= 0.55f;
            if (y % 16 == 1) n *= 1.25f;
            if (x < 3 || x > 124 || y > 124) n *= 0.6f;
            return Scale(charcoal, n);
        });

        /// <summary>
        /// Two Investor Gallery bays side by side (use tiling 0.5 and offset 0 / 0.5): a dim lounge behind glass with
        /// standing silhouettes, warm lamps along the top and a diagonal reflection.
        /// </summary>
        public static Texture2D Gallery(Color amber) => Save("Env_GalleryInterior", 256, 64, false, (x, y) =>
        {
            float v = y / 64f;
            var room = Color.Lerp(new Color(0.05f, 0.07f, 0.09f), Scale(amber, 0.45f), Mathf.SmoothStep(0.3f, 1f, v));
            for (int lamp = 0; lamp < 8; lamp++)
            {
                float d = new Vector2(x - (16 + lamp * 32), (y - 58) * 2f).magnitude;
                room += Scale(amber, 0.9f * Mathf.Clamp01(1f - d / 14f));
            }
            if (Silhouette(x, y)) room = new Color(0.01f, 0.01f, 0.012f);
            float glint = Mathf.Abs(((x + y * 1.4f) % 90f) - 45f);
            if (glint < 3f) room += new Color(0.06f, 0.07f, 0.08f);
            if (x % 128 < 2 || y < 2 || y > 61) room *= 0.2f;
            room.a = 1f;
            return room;
        });

        static bool Silhouette(int x, int y)
        {
            // Hand-placed figures (x centre, height scale) per 128 px bay: suited torsos with heads.
            int[] cx = { 22, 47, 70, 101, 150, 176, 205, 236 };
            float[] h = { 1f, 0.9f, 1.05f, 0.95f, 1f, 1.08f, 0.9f, 0.97f };
            for (int i = 0; i < cx.Length; i++)
            {
                float s = h[i];
                float headY = 36f * s, headR = 4.5f * s;
                if (new Vector2(x - cx[i], y - headY).magnitude < headR) return true;
                float top = headY - headR - 1f, halfW = Mathf.Lerp(5f, 10f * s, Mathf.Clamp01((top - y) / 6f));
                if (y < top && Mathf.Abs(x - cx[i]) < halfW) return true;
            }
            return false;
        }

        /// <summary>Teller window: an open, warmly lit booth with a teller silhouette behind the counter (reads as open for business).</summary>
        public static Texture2D Booth(Color amber) => Save("Env_BoothWindow", 64, 64, false, (x, y) =>
        {
            var c = Scale(amber, Mathf.Lerp(0.55f, 1f, y / 64f));
            float dx = x - 32f;
            bool head = new Vector2(dx, y - 36f).magnitude < 7f;
            bool torso = y < 30f && Mathf.Abs(dx) < Mathf.Lerp(8f, 19f, Mathf.Clamp01((30f - y) / 12f));
            if (head || torso) c = new Color(0.02f, 0.02f, 0.025f);
            if (y < 8) c = new Color(0.03f, 0.03f, 0.03f);
            if (x < 2 || x > 61 || y > 61) c = new Color(0.02f, 0.02f, 0.02f);
            c.a = 1f;
            return c;
        });

        /// <summary>The House's stage mark on the floor (alpha-clipped, worn paint): rings, cardinal ticks and a centre diamond.</summary>
        public static Texture2D Emblem(Color amber) => Save("Env_HouseEmblem", 256, 256, true, (x, y) =>
        {
            float u = x / 255f - 0.5f, v = y / 255f - 0.5f, r = Mathf.Sqrt(u * u + v * v);
            bool paint = (r > 0.44f && r < 0.48f) || (r > 0.30f && r < 0.315f);
            bool tick = r > 0.33f && r < 0.43f && (Mathf.Abs(u) < 0.012f || Mathf.Abs(v) < 0.012f);
            float d = Mathf.Abs(u) + Mathf.Abs(v);
            bool glyph = d < 0.12f && d > 0.07f || d < 0.035f;
            var c = Scale(amber, 0.9f);
            c.a = glyph || ((paint || tick) && Fbm(x / 256f, y / 256f, 51, 16, 2) > 0.28f) ? 1f : 0f;
            return c;
        });

        // ---------------------------------------------------------------- dot-matrix signs

        /// <summary>
        /// White-on-black LED mask for one sign (each character 5×7 dots plus a 1-dot gap; unlit dots faintly visible).
        /// Tint it through the material's emission colour. Returns the texture; <paramref name="aspect"/> is width/height.
        /// </summary>
        public static Texture2D LedSign(string assetName, IList<string> lines, out float aspect)
        {
            const int cell = 4, border = 2, lineGap = 2;
            int cols = 1;
            foreach (var l in lines) cols = Mathf.Max(cols, l.Length * 6 - 1);
            cols += border * 2;
            int rows = lines.Count * 7 + (lines.Count - 1) * lineGap + border * 2;
            var on = new bool[cols, rows];
            for (int li = 0; li < lines.Count; li++)
            {
                string text = lines[li].ToUpperInvariant();
                int start = (cols - (text.Length * 6 - 1)) / 2, top = border + li * (7 + lineGap);
                for (int ci = 0; ci < text.Length; ci++)
                    for (int gy = 0; gy < 7; gy++)
                        for (int gx = 0; gx < 5; gx++)
                            if (Lit(text[ci], gx, gy)) on[start + ci * 6 + gx, top + gy] = true;
            }
            aspect = (float)cols / rows;
            return Save(assetName, cols * cell, rows * cell, false, (x, y) =>
            {
                int dx = x / cell, dy = rows - 1 - y / cell;
                bool dot = x % cell < cell - 1 && y % cell < cell - 1;
                float k = !dot ? 0f : on[dx, dy] ? 1f : 0.06f;
                return new Color(k, k, k, 1f);
            });
        }

        static readonly Dictionary<char, string> Glyphs = new Dictionary<char, string>
        {
            { 'A', "01110100011000111111100011000110001" }, { 'B', "11110100011000111110100011000111110" },
            { 'C', "01110100011000010000100001000101110" }, { 'D', "11110100011000110001100011000111110" },
            { 'E', "11111100001000011110100001000011111" }, { 'F', "11111100001000011110100001000010000" },
            { 'G', "01110100011000010111100011000101111" }, { 'H', "10001100011000111111100011000110001" },
            { 'I', "01110001000010000100001000010001110" }, { 'J', "00111000100001000010000101001001100" },
            { 'K', "10001100101010011000101001001010001" }, { 'L', "10000100001000010000100001000011111" },
            { 'M', "10001110111010110101100011000110001" }, { 'N', "10001100011100110101100111000110001" },
            { 'O', "01110100011000110001100011000101110" }, { 'P', "11110100011000111110100001000010000" },
            { 'Q', "01110100011000110001101011001001101" }, { 'R', "11110100011000111110101001001010001" },
            { 'S', "01111100001000001110000010000111110" }, { 'T', "11111001000010000100001000010000100" },
            { 'U', "10001100011000110001100011000101110" }, { 'V', "10001100011000110001100010101000100" },
            { 'W', "10001100011000110101101011010101010" }, { 'X', "10001100010101000100010101000110001" },
            { 'Y', "10001100010101000100001000010000100" }, { 'Z', "11111000010001000100010001000011111" },
            { '0', "01110100011001110101110011000101110" }, { '1', "00100011000010000100001000010001110" },
            { '2', "01110100010000100010001000100011111" }, { '3', "11111000100010000010000011000101110" },
            { '4', "00010001100101010010111110001000010" }, { '5', "11111100001111000001000011000101110" },
            { '6', "00110010001000011110100011000101110" }, { '7', "11111000010001000100010000100001000" },
            { '8', "01110100011000101110100011000101110" }, { '9', "01110100011000101111000010001001100" },
            { '$', "00100011111010001110001011111000100" }, { '#', "01010010101111101010111110101001010" },
            { '.', "00000000000000000000000000110001100" }, { ',', "00000000000000000000011000010001000" },
            { ':', "00000011000110000000011000110000000" }, { '-', "00000000000000011111000000000000000" },
            { '!', "00100001000010000100001000000000100" }, { '\'', "00100001000100000000000000000000000" },
            { '/', "00001000100001000100010000100010000" }, { '%', "11001110100001000100010000101110011" },
        };

        /// <summary>True when dot (gx, gy) of character c is lit; gy = 0 is the top row. Unknown characters are blank.</summary>
        public static bool Lit(char c, int gx, int gy) =>
            gx >= 0 && gx < 5 && gy >= 0 && gy < 7 && Glyphs.TryGetValue(char.ToUpperInvariant(c), out var g) && g[gy * 5 + gx] == '1';

        // ---------------------------------------------------------------- helpers

        static Color Scale(Color c, float k) => new Color(c.r * k, c.g * k, c.b * k, c.a);

        static Texture2D Save(string name, int w, int h, bool alpha, System.Func<int, int, Color> pixel)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var px = new Color[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    var c = pixel(x, y);
                    if (!alpha) c.a = 1f;
                    px[y * w + x] = c;
                }
            tex.SetPixels(px);
            Directory.CreateDirectory(TextureDir);
            string path = $"{TextureDir}/{name}.png";
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Default;
            importer.filterMode = FilterMode.Point;
            importer.wrapMode = TextureWrapMode.Repeat;
            importer.mipmapEnabled = true;
            importer.alphaIsTransparency = alpha;
            importer.alphaSource = alpha ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        static float Hash(int x, int y, int seed)
        {
            unchecked
            {
                int h = x * 374761393 + y * 668265263 + seed * 1442695041;
                h = (h ^ (h >> 13)) * 1274126177;
                return ((h ^ (h >> 16)) & 0xffff) / 65535f;
            }
        }

        /// <summary>Tileable value noise over [0,1)² with <paramref name="period"/> cells per side.</summary>
        static float Noise(float u, float v, int seed, int period)
        {
            float x = u * period, y = v * period;
            int x0 = Mathf.FloorToInt(x), y0 = Mathf.FloorToInt(y);
            float fx = x - x0, fy = y - y0;
            fx = fx * fx * (3f - 2f * fx);
            fy = fy * fy * (3f - 2f * fy);
            int Wrap(int i) => ((i % period) + period) % period;
            float a = Hash(Wrap(x0), Wrap(y0), seed), b = Hash(Wrap(x0 + 1), Wrap(y0), seed);
            float c = Hash(Wrap(x0), Wrap(y0 + 1), seed), d = Hash(Wrap(x0 + 1), Wrap(y0 + 1), seed);
            return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
        }

        static float Fbm(float u, float v, int seed, int period, int octaves)
        {
            float sum = 0f, amp = 0.5f, norm = 0f;
            for (int o = 0; o < octaves; o++)
            {
                sum += amp * Noise(u, v, seed + o * 17, period << o);
                norm += amp;
                amp *= 0.5f;
            }
            return sum / norm;
        }
    }
}
