using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Collections;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace DeathDebt.Experimental.Editor
{
    /// <summary>
    /// Generates the Character Variations library (review only; never in Build Settings, never touches production, Movement Lab or
    /// Character Lab assets, which are only read): the body source data, the 20 concept-sheet presets (created only when missing,
    /// so Inspector edits survive), the material template (created only when missing), a base prefab, one baked prefab variant
    /// per preset, the library index and CharacterVariationGallery.unity. Everything except presets and the template is
    /// regenerated on every run. Looks, colours and numbers are TEMP.
    /// </summary>
    public static class CharacterVariationBuilder
    {
        public const string Dir = "Assets/DeathDebt/Experimental/CharacterVariations";
        public const string ScenePath = Dir + "/CharacterVariationGallery.unity";
        public const string PresetDir = Dir + "/Presets";
        public const string PrefabDir = Dir + "/Prefabs";
        public const string GeneratedDir = Dir + "/Generated";
        public const string SourcePath = GeneratedDir + "/BodySource.asset";
        public const string LibraryPath = Dir + "/CharacterVariationLibrary.asset";
        public const string TemplatePath = Dir + "/Materials/CV_OutfitTemplate.mat";
        public const string BasePrefabPath = PrefabDir + "/CV_Base.prefab";

        // Read-only inputs from the Character Lab (HCD-selected base body, CC0).
        const string LabDir = "Assets/DeathDebt/Experimental/CharacterLab";
        const string ModelPath = LabDir + "/ThirdParty/Quaternius/AnimatedHuman/AnimatedHuman.fbx";
        const string SourcePalette = LabDir + "/ThirdParty/Quaternius/AnimatedHuman/Textures/ClothedLightSkin.png";
        const string ControllerPath = LabDir + "/Animation/CharacterLab_Preview.controller";

        /// <summary>Character height (m); matches the Character Lab's HCD-approved 2.0 m lab scale.</summary>
        public const float TargetHeight = 2.0f;
        public const float ColumnSpacing = 1.6f, RowHeight = 2.6f;

        // ---------- The 20 concept-sheet designs (initial values for new presets) ----------

        static readonly (int id, string name, Action<CharacterAppearancePreset> set)[] Specs =
        {
            (1, "Standard Inmate", p => { p.skin = SkinTone.Deep; p.hair = HairStyle.Swept; p.jacket = JacketMode.Zipped; p.shirt = ShirtStyle.None; }),
            (2, "Casual Inmate", p => { p.skin = SkinTone.Light; p.hair = HairStyle.Swept; p.hairColor = HairColor.Ash; p.jacket = JacketMode.Open; p.sleeves = SleeveStyle.Rolled; p.leftShoe = p.rightShoe = ShoeStyle.WhiteSneaker; }),
            (3, "Half Zipped", p => { p.skin = SkinTone.Deep; p.hair = HairStyle.Short; p.jacket = JacketMode.HalfZipped; p.shirt = ShirtStyle.Grey; p.leftShoe = p.rightShoe = ShoeStyle.DarkShoe; }),
            (4, "Cuffed Barefoot", p => { p.skin = SkinTone.Tan; p.hair = HairStyle.Swept; p.jacket = JacketMode.Open; p.sleeves = SleeveStyle.Rolled; p.pants = PantsStyle.Cuffed; }),
            (5, "Tied Jacket", p => { p.skin = SkinTone.Light; p.hair = HairStyle.Swept; p.jacket = JacketMode.TiedAtWaist; p.leftShoe = p.rightShoe = ShoeStyle.DarkShoe; }),
            (6, "Weathered", p => { p.skin = SkinTone.Light; p.hair = HairStyle.Swept; p.hairColor = HairColor.Ash; p.jacket = JacketMode.Open; p.jacketWear = p.pantsWear = Wear.Dirty | Wear.Scuffed; p.leftShoe = p.rightShoe = ShoeStyle.DarkShoe; }),
            (7, "White Socks", p => { p.skin = SkinTone.Brown; p.hair = HairStyle.Short; p.jacket = JacketMode.Open; p.sleeves = SleeveStyle.Rolled; p.leftSock = p.rightSock = SockStyle.White; }),
            (8, "Torn", p => { p.skin = SkinTone.Tan; p.hair = HairStyle.Swept; p.hairColor = HairColor.DarkBrown; p.jacket = JacketMode.Open; p.sleeves = SleeveStyle.Rolled; p.tornJacket = true; p.knees = KneeTreatment.Torn; p.jacketWear = p.pantsWear = Wear.Scuffed; }),
            (9, "Bloodstained", p => { p.skin = SkinTone.Light; p.hair = HairStyle.Long; p.jacket = JacketMode.Open; p.sleeves = SleeveStyle.Rolled; p.jacketWear = Wear.Bloodstained | Wear.Dirty; p.pantsWear = Wear.Bloodstained; p.leftShoe = p.rightShoe = ShoeStyle.DarkShoe; }),
            (10, "Waistband", p => { p.skin = SkinTone.Brown; p.hair = HairStyle.Curly; p.jacket = JacketMode.Open; p.shirt = ShirtStyle.None; p.waistbandVisible = true; p.pants = PantsStyle.Cuffed; p.leftShoe = ShoeStyle.WhiteSneaker; p.rightShoe = ShoeStyle.DarkSneaker; }),
            (11, "Bun", p => { p.skin = SkinTone.Brown; p.hair = HairStyle.Bun; p.jacket = JacketMode.Open; p.sleeves = SleeveStyle.Rolled; p.pants = PantsStyle.Cuffed; p.leftSock = SockStyle.Striped; p.rightSock = SockStyle.White; }),
            (12, "High Collar", p => { p.skin = SkinTone.Light; p.hair = HairStyle.Swept; p.jacket = JacketMode.Zipped; p.highCollar = true; p.shirt = ShirtStyle.None; p.knees = KneeTreatment.Patched; p.leftShoe = p.rightShoe = ShoeStyle.Boot; }),
            (13, "Missing Sleeve", p => { p.skin = SkinTone.Deep; p.hair = HairStyle.Short; p.jacket = JacketMode.Open; p.missingSleeve = MissingSleeve.Right; p.knees = KneeTreatment.Patched; p.rightShoe = ShoeStyle.DarkSneaker; p.jacketWear = Wear.Scuffed; }),
            (14, "Muddy", p => { p.skin = SkinTone.Light; p.hair = HairStyle.Swept; p.hairColor = HairColor.Ash; p.jacket = JacketMode.Open; p.sleeves = SleeveStyle.Rolled; p.pantsWear = Wear.Muddy; }),
            (15, "Tied Mismatched", p => { p.skin = SkinTone.Tan; p.hair = HairStyle.Swept; p.jacket = JacketMode.TiedAtWaist; p.knees = KneeTreatment.Patched; p.pantsWear = Wear.Faded | Wear.Scuffed; p.rightSock = SockStyle.White; p.leftShoe = ShoeStyle.DarkShoe; }),
            (16, "Patched", p => { p.skin = SkinTone.Brown; p.hair = HairStyle.Short; p.jacket = JacketMode.Open; p.chestPatch = true; p.knees = KneeTreatment.Patched; p.leftShoe = p.rightShoe = ShoeStyle.DarkShoe; }),
            (17, "Distressed", p => { p.skin = SkinTone.Light; p.hair = HairStyle.Long; p.jacket = JacketMode.Open; p.jacketWear = Wear.Dirty | Wear.Scuffed; p.pantsWear = Wear.Dirty | Wear.Scuffed | Wear.Muddy; }),
            (18, "Short Sleeves", p => { p.skin = SkinTone.Light; p.hair = HairStyle.Swept; p.jacket = JacketMode.Open; p.sleeves = SleeveStyle.Short; p.pants = PantsStyle.Cuffed; p.leftSock = p.rightSock = SockStyle.White; p.leftShoe = p.rightShoe = ShoeStyle.DarkSneaker; }),
            (19, "Locs Pocket", p => { p.skin = SkinTone.Deep; p.hair = HairStyle.Locs; p.jacket = JacketMode.Open; p.sleeves = SleeveStyle.Rolled; p.shirt = ShirtStyle.Dark; p.pants = PantsStyle.Cuffed; p.sidePocket = true; p.rightShoe = ShoeStyle.DarkSneaker; }),
            (20, "Severely Damaged", p => { p.skin = SkinTone.Light; p.hair = HairStyle.Swept; p.hairColor = HairColor.Ash; p.jacket = JacketMode.Open; p.sleeves = SleeveStyle.Rolled; p.tornJacket = p.tornShoulder = true; p.knees = KneeTreatment.Torn; p.jacketWear = p.pantsWear = Wear.Dirty | Wear.Scuffed; }),
        };

        public static int SpecCount => Specs.Length;

        // ---------- Menu ----------

        [MenuItem("Death Debt/Character Variations/Rebuild Library And Gallery")]
        public static void BuildAll()
        {
            var source = BuildSource();
            var presets = EnsurePresets();
            var template = EnsureTemplate();
            var basePrefab = BuildBasePrefab(source, template);
            var prefabs = presets.Select(p => BakeVariant(basePrefab, p)).ToArray();
            BuildLibrary(presets, prefabs);
            BuildGallery(prefabs);
            AssetDatabase.SaveAssets();
            Debug.Log($"[CharacterVariationBuilder] Rebuilt {prefabs.Length} variations and {ScenePath}.");
        }

        // ---------- Body source ----------

        // Source palette cells of ClothedLightSkin.png (the model's UVs sample one flat cell per region).
        static readonly (Color32 c, BodyRegion r)[] RegionCells =
        {
            (new Color32(0xFF, 0xD1, 0x9F, 255), BodyRegion.Skin), (new Color32(0x73, 0xA7, 0xC4, 255), BodyRegion.Shirt),
            (new Color32(0x15, 0x60, 0xBD, 255), BodyRegion.Pants), (new Color32(0x7C, 0x58, 0x23, 255), BodyRegion.Hair),
            (new Color32(0x29, 0x29, 0x29, 255), BodyRegion.Eye),
        };

        /// <summary>Copies the base body into <see cref="BodySourceData"/>: regions, dominant bones, one subdivision below the neck.</summary>
        public static BodySourceData BuildSource()
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            var smr = model.GetComponentInChildren<SkinnedMeshRenderer>();
            var mesh = smr.sharedMesh;
            Vector3[] pos, nrm; Vector2[] uv; int[] idx;
            using (var data = Mesh.AcquireReadOnlyMeshData(mesh)) // works on non-readable meshes in the Editor
            {
                var d = data[0];
                using var p = new NativeArray<Vector3>(d.vertexCount, Allocator.Temp);
                using var n = new NativeArray<Vector3>(d.vertexCount, Allocator.Temp);
                using var u = new NativeArray<Vector2>(d.vertexCount, Allocator.Temp);
                using var i = new NativeArray<int>(d.GetSubMesh(0).indexCount, Allocator.Temp);
                d.GetVertices(p); d.GetNormals(n); d.GetUVs(0, u); d.GetIndices(i, 0);
                pos = p.ToArray(); nrm = n.ToArray(); uv = u.ToArray(); idx = i.ToArray();
            }
            var weights = ReadWeights(mesh);
            var boneNames = smr.bones.Select(b => b.name).ToArray();

            var outPos = new List<Vector3>(); var outN = new List<Vector3>(); var outW = new List<BoneWeight>();
            var outTri = new List<int>(); var outRegion = new List<BodyRegion>(); var outBone = new List<byte>();
            void Emit(Vector3 a, Vector3 b, Vector3 c, Vector3 na, Vector3 nb, Vector3 nc, BoneWeight wa, BoneWeight wb, BoneWeight wc, BodyRegion r, byte bone)
            {
                int k = outPos.Count;
                outPos.AddRange(new[] { a, b, c }); outN.AddRange(new[] { na, nb, nc }); outW.AddRange(new[] { wa, wb, wc });
                outTri.AddRange(new[] { k, k + 1, k + 2 });
                outRegion.Add(r); outBone.Add(bone);
            }

            var tex = new Texture2D(2, 2);
            tex.LoadImage(File.ReadAllBytes(SourcePalette));
            for (int t = 0; t < idx.Length; t += 3)
            {
                int a = idx[t], b = idx[t + 1], c = idx[t + 2];
                var region = Region(tex.GetPixelBilinear((uv[a].x + uv[b].x + uv[c].x) / 3f, (uv[a].y + uv[b].y + uv[c].y) / 3f));
                byte bone = DominantBone(weights[a], weights[b], weights[c]);
                string bn = boneNames[bone];
                bool subdivide = !(bn.Contains("Head") || bn == "Neck" || bn.Contains("Hand"));
                if (!subdivide)
                {
                    Emit(pos[a], pos[b], pos[c], nrm[a], nrm[b], nrm[c], weights[a], weights[b], weights[c], region, bone);
                    continue;
                }
                Vector3 ab = (pos[a] + pos[b]) * 0.5f, bc = (pos[b] + pos[c]) * 0.5f, ca = (pos[c] + pos[a]) * 0.5f;
                Vector3 nab = (nrm[a] + nrm[b]).normalized, nbc = (nrm[b] + nrm[c]).normalized, nca = (nrm[c] + nrm[a]).normalized;
                BoneWeight wab = OutfitAssembler.LerpWeights(weights[a], weights[b], 0.5f), wbc = OutfitAssembler.LerpWeights(weights[b], weights[c], 0.5f),
                    wca = OutfitAssembler.LerpWeights(weights[c], weights[a], 0.5f);
                Emit(pos[a], ab, ca, nrm[a], nab, nca, weights[a], wab, wca, region, bone);
                Emit(ab, pos[b], bc, nab, nrm[b], nbc, wab, weights[b], wbc, region, bone);
                Emit(ca, bc, pos[c], nca, nbc, nrm[c], wca, wbc, weights[c], region, bone);
                Emit(ab, bc, ca, nab, nbc, nca, wab, wbc, wca, region, bone);
            }
            Object.DestroyImmediate(tex);

            float minY = outPos.Min(v => v.y), maxY = outPos.Max(v => v.y);
            float height = maxY - minY;
            var weld = new int[outPos.Count];
            var keys = new Dictionary<Vector3Int, int>();
            float q = 1e5f / height;
            for (int v = 0; v < outPos.Count; v++)
            {
                var key = new Vector3Int(Mathf.RoundToInt(outPos[v].x * q), Mathf.RoundToInt(outPos[v].y * q), Mathf.RoundToInt(outPos[v].z * q));
                if (!keys.TryGetValue(key, out var id)) keys[key] = id = keys.Count;
                weld[v] = id;
            }
            var sum = new Vector3[keys.Count];
            for (int t = 0; t < outTri.Count; t += 3)
            {
                int a = outTri[t], b = outTri[t + 1], c = outTri[t + 2];
                var fn = Vector3.Cross(outPos[b] - outPos[a], outPos[c] - outPos[a]); // length = 2 × area
                if (Vector3.Dot(fn, outN[a] + outN[b] + outN[c]) < 0f) fn = -fn;
                sum[weld[a]] += fn; sum[weld[b]] += fn; sum[weld[c]] += fn;
            }
            var smooth = new Vector3[outPos.Count];
            for (int v = 0; v < smooth.Length; v++) smooth[v] = sum[weld[v]].sqrMagnitude > 0f ? OutfitAssembler.Unit(sum[weld[v]]) : outN[v]; // .normalized zeroes tiny vectors

            Directory.CreateDirectory(GeneratedDir);
            var src = AssetDatabase.LoadAssetAtPath<BodySourceData>(SourcePath);
            bool create = src == null;
            if (create) src = ScriptableObject.CreateInstance<BodySourceData>();
            src.height = height;
            src.targetHeightMetres = TargetHeight;
            src.boneNames = boneNames;
            src.bindposes = mesh.bindposes;
            src.positions = outPos.ToArray();
            src.smoothNormals = smooth;
            src.weights = outW.ToArray();
            src.weldIds = weld;
            src.triangles = outTri.ToArray();
            src.triRegions = outRegion.ToArray();
            src.triBones = outBone.ToArray();
            if (create) AssetDatabase.CreateAsset(src, SourcePath);
            else EditorUtility.SetDirty(src);
            return src;
        }

        /// <summary>Per-vertex top-4 skin weights (GetAllBoneWeights works without Read/Write; the boneWeights property does not).</summary>
        static BoneWeight[] ReadWeights(Mesh mesh)
        {
            var perVertex = mesh.GetBonesPerVertex();
            var all = mesh.GetAllBoneWeights();
            var result = new BoneWeight[perVertex.Length];
            int k = 0;
            for (int v = 0; v < perVertex.Length; v++)
            {
                int n = perVertex[v];
                var top = Enumerable.Range(k, n).Select(i => all[i]).OrderByDescending(w => w.weight).Take(4).ToArray();
                float total = top.Sum(w => w.weight);
                var r = new BoneWeight();
                if (top.Length > 0) { r.boneIndex0 = top[0].boneIndex; r.weight0 = top[0].weight / total; }
                if (top.Length > 1) { r.boneIndex1 = top[1].boneIndex; r.weight1 = top[1].weight / total; }
                if (top.Length > 2) { r.boneIndex2 = top[2].boneIndex; r.weight2 = top[2].weight / total; }
                if (top.Length > 3) { r.boneIndex3 = top[3].boneIndex; r.weight3 = top[3].weight / total; }
                result[v] = r;
                k += n;
            }
            return result;
        }

        static BodyRegion Region(Color c)
        {
            var best = BodyRegion.Skin;
            float bestD = float.MaxValue;
            foreach (var (cell, r) in RegionCells)
            {
                Color k = cell;
                float d = (c.r - k.r) * (c.r - k.r) + (c.g - k.g) * (c.g - k.g) + (c.b - k.b) * (c.b - k.b);
                if (d < bestD) { bestD = d; best = r; }
            }
            return best;
        }

        static IEnumerable<(int bone, float w)> Pairs(BoneWeight w)
        {
            yield return (w.boneIndex0, w.weight0); yield return (w.boneIndex1, w.weight1);
            yield return (w.boneIndex2, w.weight2); yield return (w.boneIndex3, w.weight3);
        }

        static byte DominantBone(params BoneWeight[] ws)
        {
            var sum = new Dictionary<int, float>();
            foreach (var w in ws)
                foreach (var (b, x) in Pairs(w))
                    if (x > 0f) sum[b] = sum.TryGetValue(b, out var s) ? s + x : x;
            return (byte)sum.OrderByDescending(kv => kv.Value).First().Key;
        }

        // ---------- Presets and template ----------

        /// <summary>
        /// Creates any missing preset from <see cref="Specs"/> (existing presets are left untouched), then returns every preset in
        /// <see cref="PresetDir"/> ordered by id, so presets added in the Editor (e.g. a 21st design) are baked too.
        /// </summary>
        public static CharacterAppearancePreset[] EnsurePresets()
        {
            Directory.CreateDirectory(PresetDir);
            foreach (var (id, name, set) in Specs)
            {
                string path = $"{PresetDir}/{PresetFileName(id, name)}.asset";
                if (AssetDatabase.LoadAssetAtPath<CharacterAppearancePreset>(path) != null) continue;
                var p = ScriptableObject.CreateInstance<CharacterAppearancePreset>();
                p.id = id;
                p.displayName = name;
                p.seed = id;
                set(p);
                AssetDatabase.CreateAsset(p, path);
            }
            var all = AssetDatabase.FindAssets("t:CharacterAppearancePreset", new[] { PresetDir })
                .Select(g => AssetDatabase.LoadAssetAtPath<CharacterAppearancePreset>(AssetDatabase.GUIDToAssetPath(g)))
                .OrderBy(p => p.id).ToArray();
            foreach (var dup in all.GroupBy(p => p.id).Where(g => g.Count() > 1))
                Debug.LogWarning($"[CharacterVariationBuilder] Several presets share id {dup.Key}: {string.Join(", ", dup.Select(p => p.name))}.");
            return all;
        }

        public static string PresetFileName(int id, string name) => $"CV{id:00}_{name.Replace(' ', '_')}";

        static Material EnsureTemplate()
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(TemplatePath);
            if (m != null) return m;
            Directory.CreateDirectory(Path.GetDirectoryName(TemplatePath));
            m = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "CV_OutfitTemplate" };
            m.SetColor("_BaseColor", Color.white);
            m.SetFloat("_Smoothness", 0.12f);
            m.SetFloat("_Cull", (float)CullMode.Off); // open garment edges and tears are seen from inside
            m.doubleSidedGI = true;
            AssetDatabase.CreateAsset(m, TemplatePath);
            return m;
        }

        // ---------- Prefabs ----------

        static GameObject BuildBasePrefab(BodySourceData source, Material template)
        {
            Directory.CreateDirectory(PrefabDir);
            var root = new GameObject("CV_Base");
            var model = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath));
            model.transform.SetParent(root.transform, false);
            var smr = model.GetComponentInChildren<SkinnedMeshRenderer>();
            float h = smr.bounds.size.y;
            if (h > 0.01f) model.transform.localScale = Vector3.one * (TargetHeight / h);
            var animator = model.GetComponent<Animator>();
            if (animator == null) animator = model.AddComponent<Animator>();
            animator.runtimeAnimatorController = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(ControllerPath);
            animator.applyRootMotion = false;

            var app = root.AddComponent<CharacterAppearance>();
            app.source = source;
            app.materialTemplate = template;
            app.body = smr;
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, BasePrefabPath);
            Object.DestroyImmediate(root);
            return prefab;
        }

        /// <summary>Instantiates the base, dresses it from the preset, saves the generated meshes/palette/material and a prefab variant.</summary>
        static GameObject BakeVariant(GameObject basePrefab, CharacterAppearancePreset preset)
        {
            Directory.CreateDirectory(GeneratedDir);
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(basePrefab);
            inst.name = PresetFileName(preset.id, preset.displayName);
            var app = inst.GetComponent<CharacterAppearance>();
            app.preset = preset;
            var res = app.Apply(preset);

            string outfitPath = $"{GeneratedDir}/CV{preset.id:00}_Outfit.asset";
            AssetDatabase.DeleteAsset(outfitPath);
            var main = res.meshes[OutfitAssembler.BodySlot]; // one file per character: meshes, palette and material
            AssetDatabase.CreateAsset(main, outfitPath);
            AssetDatabase.AddObjectToAsset(app.LastMaterial, main);
            AssetDatabase.AddObjectToAsset(res.palette, main);
            foreach (var m in res.meshes.Values)
                if (m != main) AssetDatabase.AddObjectToAsset(m, main);
            app.ForgetGenerated();

            var prefab = PrefabUtility.SaveAsPrefabAsset(inst, $"{PrefabDir}/{inst.name}.prefab");
            Object.DestroyImmediate(inst);
            return prefab;
        }

        static void BuildLibrary(CharacterAppearancePreset[] presets, GameObject[] prefabs)
        {
            var lib = AssetDatabase.LoadAssetAtPath<CharacterVariationLibrary>(LibraryPath);
            if (lib == null)
            {
                lib = ScriptableObject.CreateInstance<CharacterVariationLibrary>();
                AssetDatabase.CreateAsset(lib, LibraryPath);
            }
            lib.presets = presets;
            lib.prefabs = prefabs;
            EditorUtility.SetDirty(lib);
        }

        // ---------- Gallery scene ----------

        /// <summary>Gallery slot of the n-th character (0-based): rows of five, each row on its own shelf, facing −Z (row 4+ continues below).</summary>
        public static Vector3 GalleryPosition(int i) =>
            new Vector3((i % 5 - 2) * ColumnSpacing, (3 - i / 5) * RowHeight, 0f);

        static void BuildGallery(GameObject[] prefabs)
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var key = new GameObject("KeyLight").AddComponent<Light>();
            key.type = LightType.Directional;
            key.intensity = 1.1f;
            key.shadows = LightShadows.Soft;
            key.transform.rotation = Quaternion.Euler(30f, 24f, 0f);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.45f, 0.46f, 0.48f);

            var wallMat = EnvMat("CV_Backdrop", new Color(0.30f, 0.31f, 0.32f));
            var shelfMat = EnvMat("CV_Shelf", new Color(0.36f, 0.36f, 0.37f));
            var env = new GameObject("Environment").transform;
            var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wall.name = "Backdrop";
            wall.transform.SetParent(env, false);
            wall.transform.position = new Vector3(0f, RowHeight * 2f, 2.5f);
            wall.transform.localScale = new Vector3(30f, RowHeight * 6f, 0.2f);
            wall.GetComponent<MeshRenderer>().sharedMaterial = wallMat;

            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var gallery = new GameObject("Gallery").transform;
            var characters = new List<CharacterAppearance>();
            int rows = (prefabs.Length + 4) / 5;
            for (int row = 0; row < rows; row++)
            {
                var rowT = new GameObject($"Row_{row + 1}").transform;
                rowT.SetParent(gallery, false);
                var shelf = GameObject.CreatePrimitive(PrimitiveType.Cube);
                shelf.name = $"Shelf_{row + 1}";
                shelf.transform.SetParent(env, false);
                shelf.transform.position = new Vector3(0f, (3 - row) * RowHeight - 0.05f, 0.4f);
                shelf.transform.localScale = new Vector3(ColumnSpacing * 5f + 0.4f, 0.1f, 2.0f);
                var shelfRenderer = shelf.GetComponent<MeshRenderer>();
                shelfRenderer.sharedMaterial = shelfMat;
                shelfRenderer.shadowCastingMode = ShadowCastingMode.Off; // would shade the row below
                for (int col = 0; col < 5; col++)
                {
                    int i = row * 5 + col;
                    if (i >= prefabs.Length) break;
                    var go = (GameObject)PrefabUtility.InstantiatePrefab(prefabs[i]);
                    go.transform.SetParent(rowT, false);
                    go.transform.SetPositionAndRotation(GalleryPosition(i), Quaternion.Euler(0f, 180f, 0f));
                    characters.Add(go.GetComponent<CharacterAppearance>());

                    var label = new GameObject($"Label_{i + 1:00}");
                    label.transform.SetParent(go.transform.parent, false);
                    label.transform.position = GalleryPosition(i) + new Vector3(0f, -0.16f, -0.62f);
                    var tm = label.AddComponent<TextMesh>();
                    tm.text = (i + 1).ToString("00");
                    tm.font = font;
                    tm.fontSize = 64;
                    tm.characterSize = 0.035f;
                    tm.anchor = TextAnchor.UpperCenter;
                    tm.color = new Color(0.92f, 0.92f, 0.92f);
                    label.GetComponent<MeshRenderer>().sharedMaterial = font.material;
                }
            }

            var centre = new Vector3(0f, RowHeight * 1.5f + 1f, 0f);
            var front = NewCamera("Camera_FrontOverview", centre + Vector3.back * 30f, Quaternion.identity, 0);
            front.orthographic = true;
            front.orthographicSize = RowHeight * 2f + 0.3f;
            var tq = NewCamera("Camera_ThreeQuarterOverview", Vector3.zero, Quaternion.identity, -1);
            var dir = Quaternion.Euler(8f, -35f, 0f) * Vector3.back;
            tq.transform.position = centre + dir * 22f;
            tq.transform.LookAt(centre);
            tq.fieldOfView = 34f;
            tq.enabled = false;
            var inspect = NewCamera("Camera_Inspect", centre + Vector3.back * 4f, Quaternion.identity, -2);
            inspect.fieldOfView = 34f;
            inspect.enabled = false;

            var ctrl = new GameObject("GalleryController").AddComponent<CharacterGalleryController>();
            ctrl.characters = characters.ToArray();
            ctrl.frontCamera = front;
            ctrl.threeQuarterCamera = tq;
            ctrl.inspectCamera = inspect;

            EditorSceneManager.SaveScene(scene, ScenePath);
        }

        static Camera NewCamera(string name, Vector3 pos, Quaternion rot, int depth)
        {
            var cam = new GameObject(name).AddComponent<Camera>();
            cam.transform.SetPositionAndRotation(pos, rot);
            cam.depth = depth;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.30f, 0.31f, 0.32f);
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 100f;
            return cam;
        }

        static Material EnvMat(string name, Color color)
        {
            string path = $"{Dir}/Materials/{name}.mat";
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null) return existing;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var m = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = name };
            m.SetColor("_BaseColor", color);
            m.SetFloat("_Smoothness", 0.05f);
            AssetDatabase.CreateAsset(m, path);
            return m;
        }
    }
}
