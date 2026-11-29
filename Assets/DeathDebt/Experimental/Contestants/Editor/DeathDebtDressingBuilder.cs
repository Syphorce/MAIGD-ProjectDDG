using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DeathDebt.Experimental.StudioArena.Audience;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace DeathDebt.Experimental.Contestants.Editor
{
    /// <summary>
    /// TNC-NPC-004 GD-10..12 — reproducible Death Debt dressing (menu Death Debt ▸ TNC-NPC-004 ▸ Death Debt Style).
    /// <list type="number">
    /// <item><b>Textures + materials</b>: procedural textures (grime, chevrons, torn crown banner, numbered contestant tags, scorch,
    /// scrape rings, cracks) and decal / emissive materials in <c>DeathDebtStyle/Generated</c> and <c>/Materials</c>; owned Synty
    /// Horror Asylum blood decals (invoice-backed) are copied into <c>/ThirdParty</c> with a PROVENANCE note.</item>
    /// <item><b>Level 02 re-skin</b>: the shared L02_* materials take the profile palette + grime (originals recorded for Revert).</item>
    /// <item><b>Module dressing</b>: a "DD_Dressing (generated)" child INSIDE every Level 02 module prefab (decals, beacons, banners,
    /// scaffolding, module-specific damage, a few lights). It travels with its module, so Rebuild Level 02 re-instantiates it and
    /// Regenerate Module Prefabs re-runs it (hook in Npc003Level02Builder). Re-running replaces it (no duplicates).</item>
    /// <item><b>ART03</b>: a "DD_ART03_Dressing (generated)" root under the scene's Environment (decals, banners, beacons, emergency
    /// lights, catwalk + gallery audience with a shared reaction driver) and the ART03 ambient.</item>
    /// </list>
    /// Every generated object is decorative only: colliders are stripped, no gameplay/navigation component is added.
    /// </summary>
    public static class DeathDebtDressingBuilder
    {
        public const string Root = "Assets/DeathDebt/Experimental/Contestants/DeathDebtStyle";
        const string Gen = Root + "/Generated", Mats = Root + "/Materials", ThirdParty = Root + "/ThirdParty/Synty_HorrorAsylum_DD";
        public const string ProfilePath = Root + "/DD_StyleProfile.asset";
        const string OriginalsPath = Root + "/Generated/originals.json";
        public const string DressingName = "DD_Dressing (generated)";
        public const string Art03DressingName = "DD_ART03_Dressing (generated)";
        const string AsylumSource = @"D:\3 - MAIGD\Synty Assets\POLYGON_Horror_Asylum_SourceFiles_v3\Textures\Decals\";
        const string BenchPrefab = "Assets/DeathDebt/Experimental/StudioArena/AudienceArena/ThirdParty/Synty_HorrorAsylum_Targeted/SM_Prop_Bench_01_Damaged_01.prefab";
        const string SpectatorController = "Assets/DeathDebt/Experimental/StudioArena/AudienceArena/Animation/Audience_Spectator.controller";
        const string CharactersDir = "Assets/DeathDebt/Synty - Prototype/PolygonGeneric/Prefabs/Characters";
        static readonly string[] BloodDecals = { "Blood_Drag_Decal_01", "Blood_Pool_Decal_01", "Blood_Splat_Decal_01", "Blood_Drag_Decal_03" };
        const float W = Npc003Level02Builder.W;

        [MenuItem("Death Debt/TNC-NPC-004/Death Debt Style/Apply All (materials, modules, ART03)")]
        static void ApplyAllMenu() => Debug.Log(ApplyAll());
        [MenuItem("Death Debt/TNC-NPC-004/Death Debt Style/Revert Level 02 Material Colours")]
        static void RevertMenu() => Debug.Log(RevertLevel02Materials());
        [MenuItem("Death Debt/TNC-NPC-004/Death Debt Style/Remove ART03 Dressing")]
        static void RemoveArt03Menu() { var go = FindArt03Root(); if (go != null) { Undo.DestroyObjectImmediate(go); EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene()); } }
        [MenuItem("Death Debt/TNC-NPC-004/Death Debt Style/Validate Dressing")]
        static void ValidateMenu() => Debug.Log(Validate());

        public static string ApplyAll()
        {
            var sb = new StringBuilder("[DD] Apply All\n");
            sb.Append(EnsureAssets());
            sb.Append(DressModulePrefabs());
            sb.Append(ApplyLevel02Atmosphere());
            sb.Append(DressArt03(true));
            sb.Append(Validate());
            return sb.ToString();
        }

        // =========================================================================================== profile, textures, materials

        public static DeathDebtStyleProfile Profile()
        {
            Folder(Root); Folder(Gen); Folder(Mats);
            var p = AssetDatabase.LoadAssetAtPath<DeathDebtStyleProfile>(ProfilePath);
            if (p != null) return p;
            p = ScriptableObject.CreateInstance<DeathDebtStyleProfile>();
            AssetDatabase.CreateAsset(p, ProfilePath);
            AssetDatabase.SaveAssetIfDirty(p);
            return p;
        }

        static void Folder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            var parent = Path.GetDirectoryName(path).Replace('\\', '/');
            Folder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        /// <summary>Textures, materials, the Asylum decal import and the Level 02 re-skin. Idempotent.</summary>
        public static string EnsureAssets()
        {
            var sb = new StringBuilder();
            var prof = Profile();
            Folder(ThirdParty);
            // ---- owned Synty Horror Asylum blood decals (invoice SS-439135) ----
            int copied = 0;
            foreach (var n in BloodDecals)
            {
                string src = AsylumSource + n + ".png", dst = ThirdParty + "/" + n + ".png";
                if (!File.Exists(dst) && File.Exists(src)) { File.Copy(src, dst); copied++; }
            }
            string prov = ThirdParty + "/PROVENANCE.md";
            if (!File.Exists(prov))
                File.WriteAllText(prov, "# Provenance — Synty POLYGON Horror Asylum decals (TNC-NPC-004 GD-11)\n\n" +
                    "Copied 2026-11-28 by Claude (TNC-NPC-004 Addendum 01, rulings §6: targeted import of owned assets).\n\n" +
                    "Source (unchanged): `D:\\3 - MAIGD\\Synty Assets\\POLYGON_Horror_Asylum_SourceFiles_v3\\Textures\\Decals\\` " +
                    string.Join(", ", BloodDecals.Select(b => "`" + b + ".png`")) + ". Only these PNG files; no package import, no scripts, no dependencies.\n\n" +
                    "Licence: Synty One Time Purchase Licence, POLYGON - Horror Asylum, Synty Store invoice **SS-439135** (30 Oct 2026; " +
                    "proof recorded in TNC-F06F07 closure). Source files must not be shared outside the team.\n\n" +
                    "Use: non-colliding decal quads (old bloodstains / drag marks) generated by DeathDebtDressingBuilder. To remove: delete this " +
                    "folder; the builder then skips blood decals.\n");
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            foreach (var n in BloodDecals) AlphaTexture(ThirdParty + "/" + n + ".png");
            sb.AppendLine($"  Asylum blood decals: {copied} copied ({BloodDecals.Length} expected)");

            // ---- procedural textures ----
            var rng = new System.Random(prof.seed);
            Tex("DD_Grime", 256, 256, false, (x, y) => { float n = Noise(x, y, 0.05f, rng.GetHashCode()) * 0.5f + Noise(x, y, 0.21f, 7) * 0.35f + Noise(x, y, 0.9f, 3) * 0.15f; float v = 0.62f + n * 0.38f; if (Hash(x * 7 + y * 131) % 97 == 0) v *= 0.7f; return new Color(v, v * 0.98f, v * 0.95f, 1f); });
            Tex("DD_Chevron", 128, 32, false, (x, y) => (((x + y) / 16) % 2 == 0) ? new Color(0.92f, 0.70f, 0.08f) : new Color(0.06f, 0.06f, 0.06f));
            Tex("DD_Banner", 128, 256, true, (x, y) => BannerPixel(x, y));
            Tex("DD_Scorch", 128, 128, true, (x, y) => { float d = Vector2.Distance(new Vector2(x, y), new Vector2(64, 64)) / 64f; float a = Mathf.Clamp01(1f - d) * (0.6f + 0.4f * Noise(x, y, 0.15f, 11)); return new Color(0.04f, 0.035f, 0.03f, a * 0.85f); });
            Tex("DD_ScrapeRing", 512, 512, true, (x, y) => ScrapeRing(x, y));
            Tex("DD_Crack", 128, 128, true, (x, y) => CrackPixel(x, y));
            Tex("DD_Scuff", 64, 256, true, (x, y) => { float lane = Mathf.Abs(Mathf.Sin(x * 0.45f)); float a = (lane > 0.92f ? 0.55f : 0f) * (0.5f + 0.5f * Noise(x, y, 0.08f, 5)); return new Color(0.08f, 0.07f, 0.07f, a); });
            int[] tagNumbers = { 119, 327, 248, 37, 99, 176, 311, 404 };
            for (int i = 0; i < tagNumbers.Length; i++) { int num = tagNumbers[i]; Tex("DD_Tag_" + num, 128, 64, true, (x, y) => TagPixel(x, y, num)); }
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            foreach (var t in new[] { "DD_Banner", "DD_Scorch", "DD_ScrapeRing", "DD_Crack", "DD_Scuff" }) AlphaTexture(Gen + "/" + t + ".png");
            foreach (var num in tagNumbers) AlphaTexture(Gen + "/DD_Tag_" + num + ".png");
            AlphaTexture(Gen + "/DD_Grime.png", repeat: true);
            AlphaTexture(Gen + "/DD_Chevron.png", repeat: true);

            // ---- materials ----
            DecalMat("DD_Decal_Scorch", Gen + "/DD_Scorch.png", Color.white);
            DecalMat("DD_Decal_ScrapeRing", Gen + "/DD_ScrapeRing.png", Color.white);
            DecalMat("DD_Decal_Crack", Gen + "/DD_Crack.png", Color.white);
            DecalMat("DD_Decal_Scuff", Gen + "/DD_Scuff.png", Color.white);
            foreach (var num in tagNumbers) DecalMat("DD_Decal_Tag_" + num, Gen + "/DD_Tag_" + num + ".png", Color.white);
            foreach (var n in BloodDecals) DecalMat("DD_Decal_" + n, ThirdParty + "/" + n + ".png", new Color(0.55f, 0.08f, 0.06f, 0.75f));
            CutoutMat("DD_Banner", Gen + "/DD_Banner.png");
            LitMat("DD_Steel_Dark", new Color(0.09f, 0.09f, 0.10f), Gen + "/DD_Grime.png", 0.35f);
            LitMat("DD_Rust", new Color(0.36f, 0.18f, 0.09f), Gen + "/DD_Grime.png", 0.1f);
            LitMat("DD_HazardChevron", Color.white, Gen + "/DD_Chevron.png", 0.2f);
            EmissiveMat("DD_Beacon_Red", prof.beaconColor * prof.beaconEmission);
            EmissiveMat("DD_Flood_Panel", prof.floodColor * 2.2f);
            sb.AppendLine("  textures + materials generated");
            sb.Append(ReskinLevel02(prof));
            SaveScoped();
            return sb.ToString();
        }

        /// <summary>Never AssetDatabase.SaveAssets() (it writes unrelated dirty assets — project rule): save only our own materials.</summary>
        static void SaveScoped()
        {
            foreach (var g in AssetDatabase.FindAssets("t:Material", new[] { Mats, Npc003Level02Builder.MaterialsDir }))
            {
                var m = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(g));
                if (m != null) AssetDatabase.SaveAssetIfDirty(m);
            }
        }

        // ---- texture helpers ----

        static void Tex(string name, int w, int h, bool alpha, System.Func<int, int, Color> px)
        {
            var t = new Texture2D(w, h, alpha ? TextureFormat.RGBA32 : TextureFormat.RGB24, false);
            var c = new Color[w * h];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) c[y * w + x] = px(x, y);
            t.SetPixels(c);
            t.Apply();
            File.WriteAllBytes(Gen + "/" + name + ".png", t.EncodeToPNG());
            Object.DestroyImmediate(t);
        }

        static void AlphaTexture(string path, bool repeat = false)
        {
            var imp = AssetImporter.GetAtPath(path) as TextureImporter;
            if (imp == null) return;
            imp.alphaIsTransparency = !repeat;
            imp.wrapMode = repeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
            imp.mipmapEnabled = true;
            imp.maxTextureSize = 512;
            imp.SaveAndReimport();
        }

        static int Hash(int v) { unchecked { v = (v ^ 61) ^ (v >> 16); v *= 9; v ^= v >> 4; v *= 0x27d4eb2d; v ^= v >> 15; return v & 0x7fffffff; } }
        static float Noise(int x, int y, float f, int seed) => Mathf.PerlinNoise(x * f + seed * 0.37f, y * f + seed * 0.71f);

        static Color BannerPixel(int x, int y)
        {
            // crimson cloth, darker crown, ragged torn bottom (alpha), stains
            float rag = 18f + 14f * Mathf.Abs(Mathf.Sin(x * 0.31f)) + 10f * Noise(x, 0, 0.2f, 9);
            if (y < rag) return new Color(0, 0, 0, 0);
            if ((x < 3 || x > 124) && y > 40) return new Color(0.25f, 0.03f, 0.03f, 1f);
            var c = new Color(0.55f, 0.05f, 0.06f, 1f) * (0.8f + 0.2f * Noise(x, y, 0.08f, 2));
            // crown: three spikes + band, centred around (64,170)
            float cx = x - 64f, cy = y - 165f;
            bool band = cy > -18 && cy < 0 && Mathf.Abs(cx) < 34;
            const float period = 68f / 3f; // three crown points
            bool spikes = cy >= 0 && cy < 30 && (Mathf.Abs(cx) < 34) && (Mathf.Abs(Mathf.Repeat(cx + 34f, period) - period * 0.5f) < (30f - cy) * 0.38f);
            for (int k = 0; k < 3 && !spikes; k++) spikes = Vector2.Distance(new Vector2(cx, cy), new Vector2(-34f + period * (k + 0.5f), 33f)) < 5f; // jewels on the points
            if (band || spikes) c = new Color(0.92f, 0.88f, 0.84f, 1f) * (0.85f + 0.15f * Noise(x, y, 0.2f, 4));
            if (Noise(x, y, 0.05f, 6) > 0.72f) c *= 0.7f;
            c.a = 1f;
            return c;
        }

        static Color ScrapeRing(int x, int y)
        {
            float r = Vector2.Distance(new Vector2(x, y), new Vector2(256, 256)) / 256f;
            if (r > 1f || r < 0.12f) return new Color(0, 0, 0, 0);
            float ang = Mathf.Atan2(y - 256, x - 256);
            float ring = Mathf.Abs(Mathf.Sin(r * 120f + Noise(x, y, 0.02f, 1) * 3f));
            float a = ring > 0.93f ? 0.35f : 0f;
            a *= 0.5f + 0.5f * Mathf.Abs(Mathf.Sin(ang * 3f + r * 4f));
            return new Color(0.75f, 0.72f, 0.66f, a);
        }

        static Color CrackPixel(int x, int y)
        {
            float a = 0f;
            for (int k = 0; k < 4; k++)
            {
                float ang = k * 1.7f + 0.4f;
                var dir = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
                var p = new Vector2(x - 64, y - 64);
                float along = Vector2.Dot(p, dir), across = Mathf.Abs(dir.x * p.y - dir.y * p.x - 4f * Mathf.Sin(along * 0.25f));
                if (along > 0 && along < 60 && across < 1.4f - along * 0.015f) a = 0.9f;
            }
            return new Color(0.03f, 0.03f, 0.03f, a);
        }

        // 5x7 digits for numbered tags
        static readonly string[] Digits =
        {
            "01110100011001110101110011000101110", "00100011000010000100001000010001110", "01110100010000100010001000100011111",
            "11111000100010000010000011000101110", "00010001100101010010111110001000010", "11111100001111000001000011000101110",
            "00110010001000011110100011000101110", "11111000010001000100010000100001000", "01110100011000101110100011000101110",
            "01110100011000101111000010001001100",
        };

        static Color TagPixel(int x, int y, int number)
        {
            if (x < 3 || x > 124 || y < 3 || y > 60) return new Color(0.1f, 0.1f, 0.1f, 1f);
            var paper = new Color(0.88f, 0.86f, 0.80f, 1f) * (0.85f + 0.15f * Noise(x, y, 0.1f, number));
            string s = number.ToString("000");
            const int scale = 5, x0 = 22, y0 = 14;
            for (int d = 0; d < 3; d++)
            {
                int lx = (x - (x0 + d * 30)) / scale, ly = 6 - (y - y0) / scale;
                if (x - (x0 + d * 30) < 0 || lx > 4 || y - y0 < 0 || ly < 0 || ly > 6) continue;
                if (Digits[s[d] - '0'][ly * 5 + lx] == '1') return new Color(0.05f, 0.05f, 0.05f, 1f);
            }
            if (Noise(x, y, 0.07f, number + 3) > 0.75f) paper *= 0.75f; // grime
            paper.a = 1f;
            return paper;
        }

        // ---- material helpers (URP) ----

        static Material MatAt(string name, string shader)
        {
            string path = Mats + "/" + name + ".mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(Shader.Find(shader)); AssetDatabase.CreateAsset(m, path); }
            else if (m.shader.name != shader) m.shader = Shader.Find(shader);
            return m;
        }

        static void DecalMat(string name, string tex, Color tint)
        {
            var m = MatAt(name, "Universal Render Pipeline/Lit");
            m.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(tex));
            m.SetColor("_BaseColor", tint);
            m.SetFloat("_Surface", 1f); m.SetFloat("_Blend", 0f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha); m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0f);
            m.SetFloat("_Smoothness", 0f);
            // URP draws an alpha-blended Lit surface premultiplied: specular and environment reflections are added even where
            // alpha is 0, which showed every decal as a faint square (r1 captures). Decals keep diffuse lighting only.
            m.SetFloat("_SpecularHighlights", 0f); m.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            m.SetFloat("_EnvironmentReflections", 0f); m.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            m.SetShaderPassEnabled("DepthOnly", false); m.SetShaderPassEnabled("ShadowCaster", false);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)RenderQueue.Transparent - 50; // before other transparents; decals never write depth
            EditorUtility.SetDirty(m);
        }

        static void CutoutMat(string name, string tex)
        {
            var m = MatAt(name, "Universal Render Pipeline/Lit");
            m.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(tex));
            m.SetColor("_BaseColor", Color.white);
            m.SetFloat("_AlphaClip", 1f); m.SetFloat("_Cutoff", 0.5f); m.EnableKeyword("_ALPHATEST_ON");
            m.SetFloat("_Cull", 0f); // double sided
            m.SetFloat("_Smoothness", 0.05f);
            m.renderQueue = (int)RenderQueue.AlphaTest;
            EditorUtility.SetDirty(m);
        }

        static void LitMat(string name, Color c, string tex, float smooth)
        {
            var m = MatAt(name, "Universal Render Pipeline/Lit");
            m.SetColor("_BaseColor", c);
            if (tex != null) m.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(tex));
            m.SetFloat("_Smoothness", smooth);
            EditorUtility.SetDirty(m);
        }

        /// <summary>Unlit HDR colour: script-made emissive Lit materials lose _EMISSION (project gotcha), Unlit always glows.</summary>
        static void EmissiveMat(string name, Color hdr)
        {
            var m = MatAt(name, "Universal Render Pipeline/Unlit");
            m.SetColor("_BaseColor", hdr);
            EditorUtility.SetDirty(m);
        }

        static Material M(string name) => AssetDatabase.LoadAssetAtPath<Material>(Mats + "/" + name + ".mat");

        // ---- Level 02 re-skin (reversible) ----

        [System.Serializable] class Original { public string material; public Color color; public string baseMap; public float smoothness; }
        [System.Serializable] class Originals { public List<Original> items = new List<Original>(); public Color art03Ambient; public bool art03AmbientSaved; }

        static Originals LoadOriginals() => File.Exists(OriginalsPath) ? JsonUtility.FromJson<Originals>(File.ReadAllText(OriginalsPath)) : new Originals();
        static void SaveOriginals(Originals o) => File.WriteAllText(OriginalsPath, JsonUtility.ToJson(o, true));

        static string ReskinLevel02(DeathDebtStyleProfile prof)
        {
            var orig = LoadOriginals();
            var grime = AssetDatabase.LoadAssetAtPath<Texture2D>(Gen + "/DD_Grime.png");
            int n = 0;
            foreach (var t in prof.level02Materials)
            {
                var m = AssetDatabase.LoadAssetAtPath<Material>(Npc003Level02Builder.MaterialsDir + "/" + t.material + ".mat");
                if (m == null) continue;
                if (!orig.items.Any(o => o.material == t.material))
                    orig.items.Add(new Original { material = t.material, color = m.GetColor("_BaseColor"), baseMap = m.GetTexture("_BaseMap") != null ? AssetDatabase.GetAssetPath(m.GetTexture("_BaseMap")) : "", smoothness = m.HasProperty("_Smoothness") ? m.GetFloat("_Smoothness") : 0.5f });
                // grime multiplies the colour by ≈ 0.62–1.0; compensate so the average tone matches the profile colour
                m.SetColor("_BaseColor", t.grime > 0f ? t.color * Mathf.Lerp(1f, 1.2f, t.grime) : t.color);
                m.SetTexture("_BaseMap", t.grime > 0f ? grime : null);
                m.SetTextureScale("_BaseMap", new Vector2(0.5f, 0.5f));
                if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", t.smoothness);
                EditorUtility.SetDirty(m);
                n++;
            }
            SaveOriginals(orig);
            return $"  Level 02 re-skin: {n} materials (originals recorded in {OriginalsPath})\n";
        }

        public static string RevertLevel02Materials()
        {
            var orig = LoadOriginals();
            int n = 0;
            foreach (var o in orig.items)
            {
                var m = AssetDatabase.LoadAssetAtPath<Material>(Npc003Level02Builder.MaterialsDir + "/" + o.material + ".mat");
                if (m == null) continue;
                m.SetColor("_BaseColor", o.color);
                m.SetTexture("_BaseMap", string.IsNullOrEmpty(o.baseMap) ? null : AssetDatabase.LoadAssetAtPath<Texture>(o.baseMap));
                m.SetTextureScale("_BaseMap", Vector2.one);
                if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", o.smoothness);
                EditorUtility.SetDirty(m);
                AssetDatabase.SaveAssetIfDirty(m);
                n++;
            }
            return $"[DD] reverted {n} Level 02 materials to their recorded originals";
        }

        /// <summary>Copies the profile's Level 02 atmosphere into the Level 02 config (applied at run time by Level02Controller).</summary>
        public static string ApplyLevel02Atmosphere()
        {
            var prof = Profile();
            var cfg = AssetDatabase.LoadAssetAtPath<Level02Config>(Npc003Level02Builder.ConfigPath);
            if (cfg == null) return "  Level 02 atmosphere: no config\n";
            Undo.RecordObject(cfg, "DD atmosphere");
            cfg.skyColor = prof.level02Sky;
            cfg.ambientColor = prof.level02Ambient;
            cfg.disableFog = !prof.level02Fog;
            cfg.sunIntensity = prof.level02SunIntensity;
            cfg.fogColor = prof.level02FogColor; cfg.fogStart = prof.level02FogStart; cfg.fogEnd = prof.level02FogEnd;
            EditorUtility.SetDirty(cfg);
            AssetDatabase.SaveAssetIfDirty(cfg);
            return $"  Level 02 atmosphere: sky {prof.level02Sky}, ambient {prof.level02Ambient}, fog {prof.level02Fog}, sun {prof.level02SunIntensity}\n";
        }

        // =========================================================================================== Level 02 module dressing

        public static string DressModulePrefabs()
        {
            var prof = Profile();
            var sb = new StringBuilder("  Level 02 modules:\n");
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { Npc003Level02Builder.ModulesDir }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (path.Contains("_NPC004")) continue; // TNC-NPC-005: preserved NPC-004 baseline copies are never re-dressed
                var root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    var mod = root.GetComponent<L02Module>();
                    if (mod == null) continue;
                    var stats = DressModule(root, mod, prof);
                    PrefabUtility.SaveAsPrefabAsset(root, path);
                    sb.AppendLine($"    {mod.moduleId}: {stats}");
                }
                finally { PrefabUtility.UnloadPrefabContents(root); }
            }
            return sb.ToString();
        }

        sealed class Counter { public int decals, tags, props, lights, banners, beacons; public override string ToString() => $"{decals} decals, {tags} tags, {banners} banners, {beacons} beacons, {props} props, {lights} lights"; }

        static string DressModule(GameObject root, L02Module mod, DeathDebtStyleProfile prof)
        {
            var old = root.transform.Find(DressingName);
            if (old != null) Object.DestroyImmediate(old.gameObject);
            // cracks live on their collapse tiles (they fall with them), outside the dressing root: remove them too (no duplicates)
            foreach (var crack in root.GetComponentsInChildren<Transform>(true).Where(x => x.name == "DD_Crack (generated)").ToList())
                if (crack != null) Object.DestroyImmediate(crack.gameObject);
            var dress = new GameObject(DressingName).transform;
            dress.SetParent(root.transform, false);
            var phys = root.scene.GetPhysicsScene();
            var rng = new System.Random(prof.seed + Hash(mod.moduleId.GetHashCode()));
            var c = new Counter();
            float L = mod.length;
            var t = root.transform;

            // floor decals + contestant tags
            for (int i = 0, tries = 0; i < prof.floorDecalsPerModule && tries < prof.floorDecalsPerModule * 6; tries++)
            {
                var lp = new Vector3((float)(rng.NextDouble() * 2 - 1) * (W * 0.5f - 1.2f), 15f, 0.6f + (float)rng.NextDouble() * (L - 1.2f));
                if (!FloorHit(phys, t, lp, out var hit) || mod.InFinalZone(hit.point)) continue;
                string mat = rng.NextDouble() < 0.55 ? "DD_Decal_" + BloodDecals[rng.Next(BloodDecals.Length)] : rng.NextDouble() < 0.5 ? "DD_Decal_Scorch" : "DD_Decal_Crack";
                float size = 0.7f + (float)rng.NextDouble() * 1.2f;
                Decal(dress, mat, hit.point, hit.normal, new Vector2(size, size * (0.7f + (float)rng.NextDouble() * 0.6f)), (float)rng.NextDouble() * 360f, i);
                c.decals++; i++;
            }
            var tagMats = AssetDatabase.FindAssets("DD_Decal_Tag_ t:Material", new[] { Mats }).Select(AssetDatabase.GUIDToAssetPath).ToArray();
            for (int i = 0, tries = 0; i < prof.contestantTagsPerModule && tries < 60 && tagMats.Length > 0; tries++)
            {
                var lp = new Vector3((float)(rng.NextDouble() * 2 - 1) * (W * 0.5f - 1f), 15f, 0.6f + (float)rng.NextDouble() * (L - 1.2f));
                if (!FloorHit(phys, t, lp, out var hit)) continue;
                Decal(dress, Path.GetFileNameWithoutExtension(tagMats[rng.Next(tagMats.Length)]), hit.point, hit.normal, new Vector2(0.42f, 0.21f), (float)rng.NextDouble() * 360f, 40 + i);
                c.tags++; i++;
            }

            // side dressing: beacon posts on the wall caps, scaffold columns down into the dark, torn banners facing the course
            int post = 0;
            for (float z = 1.5f; z < L - 0.5f; z += prof.sideSpacing, post++)
                foreach (float side in new[] { -1f, 1f })
                {
                    if (!FloorHit(phys, t, new Vector3(side * (W * 0.5f - 1.0f), 15f, z), out var floor)) continue;
                    float fy = t.InverseTransformPoint(floor.point).y, capY = fy + 1.21f;
                    var postGo = Box(dress, "BeaconPost", new Vector3(side * (W * 0.5f + 0.25f), capY + 0.55f, z), new Vector3(0.12f, 1.1f, 0.12f), M("DD_Steel_Dark"));
                    Box(dress, "Beacon", new Vector3(side * (W * 0.5f + 0.25f), capY + 1.18f, z), new Vector3(0.24f, 0.2f, 0.24f), M("DD_Beacon_Red"));
                    c.beacons++;
                    Box(dress, "ScaffoldColumn", new Vector3(side * (W * 0.5f + 0.9f), fy - 7f, z), new Vector3(0.35f, 14f, 0.35f), M("DD_Steel_Dark"));
                    if (post % 2 == 1) Box(dress, "ScaffoldBrace", new Vector3(side * (W * 0.5f + 0.9f), fy - 3f, z - prof.sideSpacing * 0.5f), new Vector3(0.18f, 0.18f, prof.sideSpacing), M("DD_Rust"));
                    if (post % 2 == 0)
                    {
                        var b = GameObject.CreatePrimitive(PrimitiveType.Quad);
                        Strip(b);
                        b.name = "TornBanner";
                        b.transform.SetParent(dress, false);
                        b.transform.localPosition = new Vector3(side * (W * 0.5f + 0.02f), capY + 1.55f, z + prof.sideSpacing * 0.5f);
                        b.transform.localRotation = Quaternion.Euler(0f, side < 0 ? -90f : 90f, 0f);
                        b.transform.localScale = new Vector3(1.3f, 2.3f, 1f);
                        b.GetComponent<Renderer>().sharedMaterial = M("DD_Banner");
                        b.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
                        c.banners++;
                    }
                }

            // lights: one red beacon light per side, one overhead flood
            if (prof.beaconLightIntensity > 0f)
                foreach (float side in new[] { -1f, 1f }) { LightAt(dress, "BeaconLight", new Vector3(side * (W * 0.5f - 0.5f), 3.2f, L * 0.5f), LightType.Point, prof.beaconColor, prof.beaconLightIntensity, 10f, 0f); c.lights++; }
            if (prof.floodIntensity > 0f) { LightAt(dress, "FloodSpot", new Vector3(0f, 16f, L * 0.5f), LightType.Spot, prof.floodColor, prof.floodIntensity, 34f, 78f); c.lights++; }

            // module-specific storytelling
            switch (mod.moduleId)
            {
                case "L02-M01": // Cannon Lane: impact scorches on the inner walls and floor
                    for (int k = 0; k < 6; k++)
                    {
                        float z = 2f + (L - 4f) * k / 5f, side = k % 2 == 0 ? -1f : 1f;
                        if (FloorHit(phys, t, new Vector3(side * (W * 0.5f - 1f), 15f, z), out var f))
                        {
                            float fy = t.InverseTransformPoint(f.point).y;
                            DecalLocal(dress, "DD_Decal_Scorch", new Vector3(side * (W * 0.5f - 0.005f), fy + 0.6f, z), Quaternion.Euler(0f, side < 0 ? -90f : 90f, 0f), new Vector2(1.1f, 0.9f));
                            c.decals++;
                        }
                    }
                    break;
                case "L02-M02":
                case "L02-M05":
                case "S2-M03":
                case "S2-M05": // sweepers: circular scrape marks around the hub (NPC-005: never wider than a disc floor)
                    foreach (var hub in root.GetComponentsInChildren<Transform>(true).Where(x => x.name.EndsWith(" Hub")))
                    {
                        var rot = root.GetComponentInChildren<DeathDebt.Experimental.CourseKit.CourseRotator>(true);
                        float reach = 0f;
                        if (rot != null) foreach (var bc in rot.GetComponentsInChildren<BoxCollider>(true)) if (!bc.isTrigger) reach = Mathf.Max(reach, bc.center.x + bc.size.x * 0.5f);
                        if (reach <= 0f) reach = 6f;
                        var hp = t.InverseTransformPoint(hub.position); hp.y = hub.localPosition.y - hub.localScale.y + 0.011f;
                        float ring = root.GetComponentsInChildren<Transform>(true).Any(x => x.name.EndsWith("Disc Floor")) ? reach - 0.15f : reach + 0.6f;
                        DecalLocal(dress, "DD_Decal_ScrapeRing", hp, Quaternion.Euler(90f, 0f, 0f), new Vector2(ring * 2f, ring * 2f));
                        c.decals++;
                    }
                    break;
                case "L02-M03": // Platform Gap: ominous industrial depth — girders and red lights far below
                    for (float x = -W * 0.5f + 2f; x < W * 0.5f - 1f; x += 4f)
                        foreach (float z in new[] { 5.4f, 18.6f }) { Box(dress, "PitGirder", new Vector3(x, -8f, z), new Vector3(0.4f, 16f, 0.4f), M("DD_Steel_Dark")); c.props++; }
                    for (int k = 0; k < 4; k++) { Box(dress, "PitLamp", new Vector3(-6f + 4f * k, -10f, 8f + 2.5f * k), new Vector3(0.6f, 0.3f, 0.6f), M("DD_Beacon_Red")); c.props++; }
                    LightAt(dress, "PitGlow", new Vector3(0f, -6f, 12f), LightType.Point, prof.beaconColor, 3f, 14f, 0f); c.lights++;
                    break;
                case "L02-M04": // Tumble Ramp: cube scrapes down each lane
                    foreach (float x in new[] { -6f, 0f, 6f })
                        for (float z = 5f; z < 20f; z += 5f)
                            if (FloorHit(phys, t, new Vector3(x + (float)(rng.NextDouble() - 0.5) * 1.5f, 15f, z), out var f))
                            {
                                var dn = Vector3.ProjectOnPlane(-t.forward, f.normal).normalized;
                                var q = Quaternion.LookRotation(-f.normal, dn);
                                DecalWorld(dress, "DD_Decal_Scuff", f.point + f.normal * 0.012f, q, new Vector2(1.4f, 4f));
                                c.decals++;
                            }
                    break;
            }
            // doors: dents / impact marks on the approach face of every door (Door Gauntlet and gates)
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (!r.name.Contains("Door") || r.transform.IsChildOf(dress)) continue;
                var b = r.bounds;
                if (b.size.x < 1f || b.size.y < 1.5f) continue;
                var pos = new Vector3(b.center.x + (float)(rng.NextDouble() - 0.5) * b.size.x * 0.5f, b.min.y + b.size.y * (0.35f + 0.3f * (float)rng.NextDouble()), b.min.z - 0.012f);
                DecalWorld(dress, "DD_Decal_Scorch", pos, Quaternion.identity, new Vector2(0.9f, 0.9f));
                c.decals++;
            }
            // collapsing floors: cracks that fall with their tile
            foreach (var tile in root.GetComponentsInChildren<L02CollapseFloor>(true))
            {
                if (rng.NextDouble() > prof.collapseCrackFraction) continue;
                var col = tile.GetComponent<Collider>();
                if (col == null) continue;
                var tb = col.bounds;
                var q = Quaternion.LookRotation(-tile.transform.up, tile.transform.forward) * Quaternion.Euler(0f, 0f, (float)rng.NextDouble() * 360f);
                var d = DecalWorld(dress, "DD_Decal_Crack", new Vector3(tb.center.x, tb.max.y + 0.011f, tb.center.z), q, new Vector2(1.6f, 1.6f));
                d.SetParent(tile.transform, true);
                d.name = "DD_Crack (generated)";
                c.decals++;
            }
            return c.ToString();
        }

        static bool FloorHit(PhysicsScene phys, Transform t, Vector3 local, out RaycastHit hit)
        {
            if (!phys.Raycast(t.TransformPoint(local), Vector3.down, out hit, 40f, ~0, QueryTriggerInteraction.Ignore)) return false;
            if (hit.normal.y < 0.8f) return false;
            string n = hit.collider.name;
            return !(n.Contains("Wall") || n.Contains("Hub") || n.Contains("Door") || n.Contains("Gate") || n.Contains("Tower") || n.Contains("Curb") || n.Contains("Lip") || n.Contains("Edge") || n.Contains("Beam") || n.Contains("Panel") || n.Contains("Deck"));
        }

        static void Decal(Transform parent, string mat, Vector3 worldPoint, Vector3 normal, Vector2 size, float spin, int order)
        {
            var q = Quaternion.LookRotation(-normal, Vector3.Cross(normal, Vector3.right).sqrMagnitude > 1e-4f ? Vector3.Cross(Vector3.right, normal) : Vector3.forward) * Quaternion.Euler(0f, 0f, spin);
            DecalWorld(parent, mat, worldPoint + normal * (0.010f + 0.0007f * (order % 12)), q, size); // per-decal height offset: no z-fighting between overlapping decals
        }

        static Transform DecalWorld(Transform parent, string mat, Vector3 worldPos, Quaternion worldRot, Vector2 size)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Strip(go);
            go.name = "Decal " + mat.Replace("DD_Decal_", "");
            go.transform.SetParent(parent, true);
            go.transform.SetPositionAndRotation(worldPos, worldRot);
            go.transform.localScale = new Vector3(size.x, size.y, 1f);
            var r = go.GetComponent<Renderer>();
            r.sharedMaterial = M(mat);
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = true;
            return go.transform;
        }

        static void DecalLocal(Transform parent, string mat, Vector3 localPos, Quaternion localRot, Vector2 size)
        {
            var tr = DecalWorld(parent, mat, parent.TransformPoint(localPos), parent.rotation * localRot, size);
            tr.localPosition = localPos; tr.localRotation = localRot;
        }

        static GameObject Box(Transform parent, string name, Vector3 localPos, Vector3 size, Material m)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Strip(go);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = size;
            if (m != null) go.GetComponent<Renderer>().sharedMaterial = m;
            go.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            return go;
        }

        static void LightAt(Transform parent, string name, Vector3 localPos, LightType type, Color color, float intensity, float range, float angle)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            if (type == LightType.Spot) go.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            var l = go.AddComponent<Light>();
            l.type = type; l.color = color; l.intensity = intensity; l.range = range;
            if (type == LightType.Spot) l.spotAngle = angle;
            l.shadows = LightShadows.None;
            l.renderMode = LightRenderMode.Auto;
        }

        /// <summary>Decorative only: no collider of any kind, never static-batched with gameplay.</summary>
        static void Strip(GameObject go) { foreach (var col in go.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(col); }

        // =========================================================================================== ART03 arena

        static GameObject FindArt03Root()
        {
            var env = GameObject.Find("Environment");
            var t = env != null ? env.transform.Find(Art03DressingName) : null;
            return t != null ? t.gameObject : null;
        }

        public static string DressArt03(bool save)
        {
            var scene = EditorSceneManager.GetActiveScene();
            if (scene.path != Npc001SceneBuilder.ScenePath) return $"  ART03: REFUSED (active scene {scene.path})\n";
            if (EditorApplication.isPlaying) return "  ART03: REFUSED (Play Mode)\n";
            var prof = Profile();
            var env = GameObject.Find("Environment");
            if (env == null) return "  ART03: no Environment root\n";
            var old = FindArt03Root();
            if (old != null) Object.DestroyImmediate(old);
            var dress = new GameObject(Art03DressingName).transform;
            dress.SetParent(env.transform, false);
            var rng = new System.Random(prof.seed + 3);
            var phys = scene.GetPhysicsScene();
            var c = new Counter();

            // floor decals + tags (arena floor, radius ≤ 11.5)
            var tagMats = AssetDatabase.FindAssets("DD_Decal_Tag_ t:Material", new[] { Mats }).Select(AssetDatabase.GUIDToAssetPath).ToArray();
            for (int i = 0, tries = 0; i < prof.art03FloorDecals && tries < 300; tries++)
            {
                float a = (float)(rng.NextDouble() * Mathf.PI * 2), r = Mathf.Sqrt((float)rng.NextDouble()) * 11.5f;
                var p = new Vector3(Mathf.Sin(a) * r, 6f, Mathf.Cos(a) * r);
                if (!phys.Raycast(p, Vector3.down, out var hit, 10f, ~0, QueryTriggerInteraction.Ignore) || hit.point.y > 0.3f || hit.normal.y < 0.9f) continue;
                bool tag = i % 4 == 3 && tagMats.Length > 0;
                string mat = tag ? Path.GetFileNameWithoutExtension(tagMats[rng.Next(tagMats.Length)]) : rng.NextDouble() < 0.5 ? "DD_Decal_" + BloodDecals[rng.Next(BloodDecals.Length)] : rng.NextDouble() < 0.5 ? "DD_Decal_Scorch" : "DD_Decal_Crack";
                float size = tag ? 0.42f : 0.8f + (float)rng.NextDouble() * 1.3f;
                Decal(dress, mat, hit.point, hit.normal, tag ? new Vector2(0.42f, 0.21f) : new Vector2(size, size * 0.8f), (float)rng.NextDouble() * 360f, i);
                if (tag) c.tags++; else c.decals++;
                i++;
            }
            // torn banners on the wall above the catwalk, clear of the gallery (north) and the doors (south / west / east)
            float[] angles = { 30f, 60f, 120f, 150f, 210f, 240f, 300f, 330f };
            for (int i = 0; i < Mathf.Min(prof.art03Banners, angles.Length); i++)
            {
                float a = angles[i] * Mathf.Deg2Rad;
                var b = GameObject.CreatePrimitive(PrimitiveType.Quad);
                Strip(b);
                b.name = "TornBanner";
                b.transform.SetParent(dress, false);
                b.transform.localPosition = new Vector3(Mathf.Sin(a) * 12.75f, 6.0f, Mathf.Cos(a) * 12.75f);
                b.transform.localRotation = Quaternion.LookRotation(new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)));
                b.transform.localScale = new Vector3(1.6f, 3.0f, 1f);
                b.GetComponent<Renderer>().sharedMaterial = M("DD_Banner");
                b.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
                c.banners++;
            }
            // beacons on every 6th catwalk post
            var catwalk = env.transform.Find("Catwalk");
            if (catwalk != null)
                foreach (Transform p in catwalk)
                {
                    if (!p.name.StartsWith("Post_")) continue;
                    int idx = int.Parse(p.name.Substring(5));
                    if (idx % 6 != 0) continue;
                    var r = p.GetComponentInChildren<Renderer>();
                    if (r == null) continue;
                    var bc = Box(dress, "Beacon", Vector3.zero, new Vector3(0.22f, 0.18f, 0.22f), M("DD_Beacon_Red"));
                    bc.transform.position = new Vector3(r.bounds.center.x, r.bounds.max.y + 0.1f, r.bounds.center.z);
                    c.beacons++;
                }
            // red emergency lights high on the wall
            for (int i = 0; i < prof.art03EmergencyLights; i++)
            {
                float a = (90f + 180f * i) * Mathf.Deg2Rad;
                LightAt(dress, "EmergencyLight", new Vector3(Mathf.Sin(a) * 10f, 9f, Mathf.Cos(a) * 10f), LightType.Point, prof.beaconColor, 2.4f, 17f, 0f);
                c.lights++;
            }
            // audience: damaged benches on the catwalk with seated spectators, investors in the gallery bays
            var spectators = new List<StudioSpectator>();
            var aud = new GameObject("Audience (presentation only, no colliders)").transform;
            aud.SetParent(dress, false);
            BuildArt03Audience(aud, prof, rng, spectators);
            var driver = dress.gameObject.AddComponent<L02AudienceDriver>();
            driver.director = Object.FindFirstObjectByType<ContestantDirector>();
            driver.level = driver.director != null ? driver.director.level02 : null;
            driver.art03Scope = true;
            driver.spectators = spectators;
            driver.activeSpectators = spectators.Count;
            driver.reactRadius = 40f; // one room: everybody sees everything
            // ambient (recorded for revert)
            var orig = LoadOriginals();
            if (!orig.art03AmbientSaved) { orig.art03Ambient = RenderSettings.ambientLight; orig.art03AmbientSaved = true; SaveOriginals(orig); }
            RenderSettings.ambientLight = prof.art03Ambient;
            EditorSceneManager.MarkSceneDirty(scene);
            if (save) EditorSceneManager.SaveScene(scene);
            return $"  ART03: {c}, {spectators.Count} spectators, ambient {prof.art03Ambient}\n";
        }

        static void BuildArt03Audience(Transform aud, DeathDebtStyleProfile prof, System.Random rng, List<StudioSpectator> list)
        {
            var ctrl = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(SpectatorController);
            var bench = AssetDatabase.LoadAssetAtPath<GameObject>(BenchPrefab);
            var chars = AssetDatabase.FindAssets("t:Prefab SM_Gen_Chr_", new[] { CharactersDir })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(p => !p.Contains("Skeleton") && !p.Contains("Charred") && !p.Contains("Underwear") && !p.Contains("Robot"))
                .OrderBy(p => p).Select(AssetDatabase.LoadAssetAtPath<GameObject>).Where(g => g != null).ToList();
            if (ctrl == null || chars.Count == 0) return;
            int benches = Mathf.CeilToInt(prof.art03CatwalkSpectators / 2f), k = 0;
            for (int b = 0; b < benches; b++)
            {
                float ang = (b + 0.5f) * 360f / benches;
                if (Mathf.Abs(Mathf.DeltaAngle(ang, 0f)) < 16f) continue; // keep the stage alcove view clear
                float a = ang * Mathf.Deg2Rad;
                var dir = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
                var root = new GameObject($"Bench {b:00}").transform;
                root.SetParent(aud, false);
                root.localPosition = dir * 12.78f + Vector3.up * 3.21f;
                root.localRotation = Quaternion.LookRotation(-dir);
                if (bench != null) { var bg = (GameObject)PrefabUtility.InstantiatePrefab(bench, root); Strip(bg); bg.transform.localPosition = Vector3.zero; bg.transform.localRotation = Quaternion.identity; }
                for (int s = 0; s < 2 && k < prof.art03CatwalkSpectators; s++, k++)
                    list.Add(Spectator(chars, ctrl, root, new Vector3(s == 0 ? -0.42f : 0.42f, 0.02f, 0.05f), rng, k));
            }
            // gallery investors (Death Debt investors watching from behind the glass)
            for (int i = 0; i < prof.art03GallerySpectators; i++)
            {
                float x = -6.4f + 12.8f * i / Mathf.Max(1, prof.art03GallerySpectators - 1);
                var root = new GameObject($"Gallery {i}").transform;
                root.SetParent(aud, false);
                root.localPosition = new Vector3(x, 6.83f, 12.25f);
                root.localRotation = Quaternion.LookRotation(Vector3.back);
                list.Add(Spectator(chars, ctrl, root, Vector3.zero, rng, 100 + i));
            }
        }

        static StudioSpectator Spectator(List<GameObject> chars, RuntimeAnimatorController ctrl, Transform parent, Vector3 localPos, System.Random rng, int k)
        {
            var c = (GameObject)PrefabUtility.InstantiatePrefab(chars[(k * 7 + 3) % chars.Count], parent);
            c.name = $"Spectator {k:000}";
            c.transform.localPosition = localPos;
            c.transform.localRotation = Quaternion.identity;
            Strip(c);
            var an = c.GetComponentInChildren<Animator>();
            if (an == null) an = c.AddComponent<Animator>();
            an.runtimeAnimatorController = ctrl;
            an.applyRootMotion = false;
            an.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
            foreach (var r in c.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = ShadowCastingMode.Off;
            var spec = an.gameObject.GetComponent<StudioSpectator>();
            if (spec == null) spec = an.gameObject.AddComponent<StudioSpectator>();
            spec.animator = an;
            spec.restPhase = (float)rng.NextDouble();
            spec.restSpeed = 0.9f + (float)rng.NextDouble() * 0.2f;
            return spec;
        }

        // =========================================================================================== validation

        public static string Validate()
        {
            var sb = new StringBuilder("  Validate dressing:\n");
            int colliders = 0, lights = 0, decals = 0, gameplay = 0;
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { Npc003Level02Builder.ModulesDir }))
            {
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
                var d = go.transform.Find(DressingName);
                var mod = go.GetComponent<L02Module>();
                if (mod == null) continue;
                if (d == null) { sb.AppendLine($"    FAIL {go.name}: no {DressingName}"); continue; }
                Count(d, ref colliders, ref lights, ref decals, ref gameplay);
                foreach (var t in go.GetComponentsInChildren<Transform>(true)) if (t.name == "DD_Crack (generated)") Count(t, ref colliders, ref lights, ref decals, ref gameplay);
            }
            var art = FindArt03Root();
            if (art == null) sb.AppendLine("    FAIL ART03 dressing missing");
            else Count(art.transform, ref colliders, ref lights, ref decals, ref gameplay);
            sb.AppendLine($"    colliders in dressing {colliders} (must be 0), gameplay components {gameplay} (must be 0), lights {lights}, decal quads {decals}");
            return sb.ToString();
        }

        static void Count(Transform root, ref int colliders, ref int lights, ref int decals, ref int gameplay)
        {
            colliders += root.GetComponentsInChildren<Collider>(true).Length;
            lights += root.GetComponentsInChildren<Light>(true).Length;
            decals += root.GetComponentsInChildren<Transform>(true).Count(t => t.name.StartsWith("Decal ") || t.name.StartsWith("DD_Crack"));
            gameplay += root.GetComponentsInChildren<DeathDebt.Experimental.CourseKit.CoursePiece>(true).Length + root.GetComponentsInChildren<L02RouteNode>(true).Length;
        }
    }

}
