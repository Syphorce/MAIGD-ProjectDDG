using System.Collections.Generic;
using System.IO;
using DeathDebt.Experimental;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace DeathDebt.Environment.Editor
{
    /// <summary>
    /// ART-03 review candidate (art TEMP / provisional): Synty-led staging in <c>ART03_Synty_Arena</c>, a one-time copy of
    /// <c>Environment_Staging</c> (Gate H is left untouched). The builder owns only the "SyntyEnvironment" root and, in the
    /// ART-03 scene alone, hides the Gate H parts it replaces and swaps the remaining Gate H renderers onto ART-03-owned
    /// cloned materials (the shared <c>Env_*.mat</c> assets are never written). Colliders, spawn, hazards, cannons, pillar ring
    /// and wall markers are the copied gameplay owners and are not changed. Re-running is idempotent.
    /// Vendor files under SyntyArena/Vendor are unmodified copies; materials under SyntyArena/Materials are project-owned.
    /// </summary>
    public static class SyntyEnvironmentBuilder
    {
        public const string StagingScenePath = EnvironmentStagingBuilder.StagingScenePath;
        public const string ScenePath = "Assets/DeathDebt/Scenes/Prebuilt Staged Scenes/ART03_Synty_Arena.unity";
        public const string RootName = "SyntyEnvironment";
        const string Dir = "Assets/DeathDebt/Experimental/SyntyArena";
        const string ModelDir = Dir + "/Vendor/Models/";
        const string TexDir = Dir + "/Vendor/Textures/";
        const string MatDir = Dir + "/Materials/";

        const float ModuleWidth = 2.5f, ModuleHeight = 3.01f, ModuleDepth = 0.38f;
        const int Modules = 32;
        const float WallFaceRadius = 13.12f;
        /// <summary>Bearing (deg, 0 = +Z) of the stage proscenium and its half width in wall modules.</summary>
        const int StageModules = 1;

        static float wallR, wallH;
        static readonly Dictionary<string, Material> cache = new Dictionary<string, Material>();

        [MenuItem("Death Debt/ART-03/Create Synty Scene (copy of Environment_Staging)")]
        public static bool CreateScene()
        {
            if (File.Exists(ScenePath)) { Debug.LogError($"[ART03] {ScenePath} already exists; not overwritten."); return false; }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return false;
            if (!AssetDatabase.CopyAsset(StagingScenePath, ScenePath)) { Debug.LogError("[ART03] copy failed"); return false; }
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            return true;
        }

        [MenuItem("Death Debt/ART-03/Build Synty Environment In ART03 Scene")]
        static void BuildMenu() => Build();

        public static GameObject Build()
        {
            var scene = EditorSceneManager.GetActiveScene();
            if (scene.path != ScenePath) { Debug.LogError($"[ART03] Open {ScenePath} first."); return null; }
            var spawner = Object.FindFirstObjectByType<HazardSpawner>();
            var at = spawner != null ? spawner.tuning : null;
            if (at == null) { Debug.LogError("[ART03] No HazardSpawner/arena tuning."); return null; }
            wallR = at.arenaRadius; wallH = at.ceilingHeight;
            Directory.CreateDirectory(MatDir);
            cache.Clear();

            var old = GameObject.Find(RootName);
            if (old != null) Undo.DestroyObjectImmediate(old);
            var root = new GameObject(RootName) { isStatic = true };
            Undo.RegisterCreatedObjectUndo(root, "Build Synty Environment");

            // Gate H's staging copy predates WP2: add the impact receiver, cannon registry and spawner link (idempotent, ART-03 scene only).
            EditorApplication.ExecuteMenuItem("Death Debt/WP2/Wire Cannons Into Active Scene");
            HideReplacedGateH();
            BuildFloorAndCeiling(Group(root, "FloorCeiling"), at);
            BuildWalls(Group(root, "Walls"));
            BuildGallery(Group(root, "InvestorBox"));
            BuildStage(Group(root, "StageAlcove"));
            BuildIntake(Group(root, "Intake"));
            BuildMoneyPanel(Group(root, "MoneyPanel"));
            BuildCannonHousings(Group(root, "CannonHousings"));
            ReskinKeptGateH();
            WireChest();

            var problems = Validate(root);
            foreach (var p in problems) Debug.LogWarning("[ART03] " + p);
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log($"[ART03] Built {RootName}: {root.GetComponentsInChildren<Renderer>(true).Length} renderers, {problems.Count} problems.");
            return root;
        }

        /// <summary>
        /// ART-03 closure: the wall cannons' hidden bodies are buried 1.11 m below the mount plane but the Gate H boundary collider is
        /// thinner, so the body extends past its back face. One non-colliding housing (art only, behind the Synty module, outside the
        /// player-reachable space) per production-cannon mount covers that volume; <see cref="CannonBacking"/> lets the mount's
        /// concealment check verify it. Gameplay colliders and the boundary are unchanged.
        /// </summary>
        // Must match Scripts/Editor/LevelEditor/ProductionCannonPlacement (HZ-09): bearings per family, mount radius/height.
        const float CannonMountRadius = 13.1f, CannonMountHeight = 1.5f;
        static readonly (string, float)[] CannonMounts =
        {
            ("Cube", 45f), ("Cube", 225f), ("HalfMoon", 135f), ("HalfMoon", 315f), ("Cone", 67.5f), ("Cone", 247.5f),
        };

        static void BuildCannonHousings(Transform parent)
        {
            var steel = Flat("A3_CannonHousing", new Color(0.07f, 0.07f, 0.08f));
            foreach (var (kind, bearing) in CannonMounts)
                {
                    float rad = bearing * Mathf.Deg2Rad;
                    var frame = new GameObject($"Housing_{kind}_{bearing:0.#}").transform;
                    frame.SetParent(parent, false);
                    frame.SetPositionAndRotation(new Vector3(Mathf.Sin(rad) * CannonMountRadius, CannonMountHeight, Mathf.Cos(rad) * CannonMountRadius),
                        Quaternion.Euler(-90f, bearing, 0f)); // local +Y = out of the wall toward the arena centre
                    // Behind the module's back face (0.30 m below the mount plane) down to 1.60 m (body is buried 1.11 m).
                    var center = new Vector3(0f, -0.95f, 0f); var size = new Vector3(2.4f, 1.3f, 2.4f);
                    var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    box.name = "Housing"; box.transform.SetParent(frame, false);
                    box.transform.localPosition = center; box.transform.localScale = size;
                    box.GetComponent<Renderer>().sharedMaterial = steel;
                    box.isStatic = true; RemoveColliders(box);
                    var backing = frame.gameObject.AddComponent<CannonBacking>();
                    backing.localCenter = center; backing.localSize = size;
                }
        }

        // ------------------------------------------------------------ Gate H interplay (ART-03 scene only)

        static void HideReplacedGateH()
        {
            var env = GameObject.Find(EnvironmentStagingBuilder.RootName);
            if (env == null) { Debug.LogWarning("[ART03] No Gate H Environment root in this scene."); return; }
            foreach (var path in new[] { "Shell/Floor", "Shell/Wall", "Shell/Ceiling", "Shell/Skirting", "Shell/SkirtingBand", "InvestorGallery", "House/LedgerBoard" })
            {
                var t = env.transform.Find(path);
                if (t != null) t.gameObject.SetActive(false);
            }
            var shell = env.transform.Find("Shell");
            if (shell != null)
                foreach (Transform c in shell) if (c.name.StartsWith("Rib_")) c.gameObject.SetActive(false);
        }

        static void ReskinKeptGateH()
        {
            var env = GameObject.Find(EnvironmentStagingBuilder.RootName);
            if (env == null) return;
            var map = new Dictionary<string, Material>
            {
                ["Env_Steel"] = Lit("A3_Concrete", "Concrete_01.png", null, null, new Vector2(2, 2), new Color(0.55f, 0.55f, 0.58f)),
                ["Env_Truss"] = Lit("A3_Concrete", "Concrete_01.png", null, null, new Vector2(2, 2), new Color(0.55f, 0.55f, 0.58f)),
                ["Env_Grating"] = Lit("A3_Concrete", "Concrete_01.png", null, null, new Vector2(2, 2), new Color(0.55f, 0.55f, 0.58f)),
                ["Env_Bollard"] = Lit("A3_Brick", "Wall_Brick_01.png", "Wall_Brick_01_Normals_01.png", null, new Vector2(1, 1), Color.white),
                ["Env_Plaque"] = Lit("A3_Tiles", "Wall_Tiles_Trimmed_01.png", "Wall_Tiles_Trimmed_01_Normals_01.png", null, new Vector2(1, 1), Color.white),
            };
            foreach (var r in env.GetComponentsInChildren<Renderer>(true))
            {
                var mats = r.sharedMaterials; bool changed = false;
                for (int i = 0; i < mats.Length; i++)
                    if (mats[i] != null && map.TryGetValue(mats[i].name, out var m)) { mats[i] = m; changed = true; }
                if (changed) { Undo.RecordObject(r, "Reskin"); r.sharedMaterials = mats; }
            }
        }

        // ------------------------------------------------------------ shell

        static void BuildFloorAndCeiling(Transform parent, ExperimentTuning at)
        {
            var floorMat = Lit("A3_Floor", "Floor_Tiles_Large_01.png", "Floor_Tiles_Large_01_Normals_01.png", null, Vector2.one, new Color(0.75f, 0.75f, 0.78f));
            var ceilMat = Lit("A3_Ceiling", "Concrete_01.png", null, null, Vector2.one, new Color(0.75f, 0.72f, 0.7f));
            MeshPart(parent, "Floor", Disc("A3_Floor", wallR - 0.02f, 96, 0f, true, 3f), floorMat);
            MeshPart(parent, "Ceiling", Disc("A3_Ceiling", wallR - 0.02f, 96, wallH, false, 4f), ceilMat);
        }

        static void BuildWalls(Transform parent)
        {
            var model = Load("SM_Bld_Wall_Basement_01");
            var window = Load("SM_Bld_Wall_Window_Double_01");
            int rows = Mathf.Max(1, Mathf.RoundToInt(wallH / ModuleHeight));
            float sy = wallH / (rows * ModuleHeight);
            float apothem = WallFaceRadius;
            float chord = 2f * apothem * Mathf.Tan(Mathf.PI / Modules);
            float sx = chord / ModuleWidth * 1.002f;
            for (int i = 0; i < Modules; i++)
            {
                float bearing = 360f / Modules * i;
                bool stage = Mathf.Abs(Mathf.DeltaAngle(bearing, 0f)) < 360f / Modules * (StageModules + 0.5f);
                bool gallery = i >= 3 && i <= 7;
                for (int row = 0; row < rows; row++)
                {
                    if (stage && row == 0) continue; // proscenium opening (collider stays; no walkable access)
                    if (gallery && (row == 1 || row == 2))
                    {
                        if (row == 1) PlaceAtWall(parent, window, $"Window_{i}", bearing, apothem, 1 * ModuleHeight * sy, 6.01f * sy, sx, sy, 6.01f);
                        continue;
                    }
                    PlaceAtWall(parent, model, $"Wall_{i}_{row}", bearing, apothem, row * ModuleHeight * sy, ModuleHeight * sy, sx, sy, ModuleHeight);
                }
            }
        }

        /// <summary>Places a module whose pivot is its right edge, local +Z towards the arena centre, bottom on y.</summary>
        static void PlaceAtWall(Transform parent, GameObject prefab, string name, float bearing, float apothem, float y, float height, float sx, float sy, float modelHeight)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            go.name = name;
            go.isStatic = true;
            var rot = Quaternion.Euler(0f, bearing, 0f); // local +Z points outward; the visible face is local -Z (towards the arena)
            var dir = Quaternion.Euler(0f, bearing, 0f) * Vector3.forward;
            go.transform.rotation = rot;
            go.transform.localScale = new Vector3(sx, sy, 1f);
            // Pivot sits at the module's centre line: mesh x spans -2.5..0, so shift half a (scaled) width along the tangent.
            var tangent = rot * Vector3.right;
            go.transform.position = dir * (apothem + 0.11f) + tangent * (ModuleWidth * sx * 0.5f) + Vector3.up * y;
            ApplyMaterials(go);
            RemoveColliders(go);
        }

        // ------------------------------------------------------------ investor box

        static void BuildGallery(Transform parent)
        {
            float step = 360f / Modules;
            var chair = Load("SM_Gen_Prop_Chair_01");
            var back = Lit("A3_Carpet", "Carpet_01.png", null, null, new Vector2(3, 1), new Color(0.55f, 0.15f, 0.15f));
            var dark = Flat("A3_InvestorSilhouette", new Color(0.04f, 0.04f, 0.05f));
            float floorY = 3.1f;
            for (int i = 3; i <= 7; i++)
            {
                float b = step * i;
                var anchor = new GameObject($"Bay_{i}").transform;
                anchor.SetParent(parent, false);
                anchor.rotation = Quaternion.Euler(0f, b, 0f);
                // Behind the wall (r > 13.4): floor, back panel, two rows of chairs with faceless silhouettes.
                Box(anchor, "Floor", new Vector3(0f, floorY - 0.1f, 14.4f), new Vector3(3.2f, 0.2f, 2.4f), back);
                Box(anchor, "Back", new Vector3(0f, floorY + 2.5f, 15.65f), new Vector3(3.4f, 5.2f, 0.1f), dark);
                for (int c = -1; c <= 1; c += 2)
                    for (int row = 0; row < 2; row++)
                    {
                        var ch = (GameObject)PrefabUtility.InstantiatePrefab(chair, anchor);
                        ch.name = $"Chair_{c}_{row}";
                        ch.transform.localPosition = new Vector3(c * 0.8f, floorY, 14.3f + row * 0.9f);
                        ch.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
                        ch.transform.localScale = Vector3.one * 1.3f;
                        ApplyMaterials(ch); RemoveColliders(ch);
                        if (row == 1 || c == -1)
                        {
                            var sil = Prim(anchor, $"Investor_{c}_{row}", PrimitiveType.Capsule, new Vector3(c * 0.8f, floorY + 0.95f, 14.3f + row * 0.9f), new Vector3(0.5f, 0.55f, 0.5f), dark);
                            RemoveColliders(sil);
                        }
                    }
                var l = new GameObject("BoxLight").AddComponent<Light>();
                l.transform.SetParent(anchor, false); l.transform.localPosition = new Vector3(0f, floorY + 4.2f, 14.2f);
                l.type = LightType.Point; l.range = 6f; l.intensity = 6f; l.color = new Color(1f, 0.82f, 0.55f); l.shadows = LightShadows.None;
            }
        }

        // ------------------------------------------------------------ stage alcove (out of play: beyond the wall at bearing 0)

        static void BuildStage(Transform parent)
        {
            var carpet = Lit("A3_StageDeck", "Carpet_01.png", null, null, new Vector2(4, 2), new Color(0.5f, 0.1f, 0.12f));
            var tiles = Lit("A3_Tiles", "Wall_Tiles_Trimmed_01.png", "Wall_Tiles_Trimmed_01_Normals_01.png", null, new Vector2(4, 3), Color.white);
            var brick = Lit("A3_Brick", "Wall_Brick_01.png", "Wall_Brick_01_Normals_01.png", null, new Vector2(4, 3), Color.white);
            float z0 = 13.45f, z1 = 20f, halfW = 6f, deck = 1.1f;
            Box(parent, "Deck", new Vector3(0f, deck * 0.5f, (z0 + z1) * 0.5f), new Vector3(halfW * 2f, deck, z1 - z0), carpet);
            Box(parent, "Floor", new Vector3(0f, 0.0f, (z0 + z1) * 0.5f), new Vector3(halfW * 2f, 0.02f, z1 - z0), tiles);
            Box(parent, "Backdrop", new Vector3(0f, wallH * 0.5f, z1), new Vector3(halfW * 2f + 0.4f, wallH, 0.4f), brick);
            Box(parent, "SideL", new Vector3(-halfW, wallH * 0.5f, (z0 + z1) * 0.5f), new Vector3(0.4f, wallH, z1 - z0), brick);
            Box(parent, "SideR", new Vector3(halfW, wallH * 0.5f, (z0 + z1) * 0.5f), new Vector3(0.4f, wallH, z1 - z0), brick);
            Box(parent, "Roof", new Vector3(0f, wallH + 0.1f, (z0 + z1) * 0.5f), new Vector3(halfW * 2f + 0.8f, 0.2f, z1 - z0 + 0.8f), tiles);

            var neon = Load("SM_Prop_Sign_Neon_01");
            var sign = Spawn(parent, neon, "Marquee", new Vector3(-2.6f, 2.9f, z1 - 0.3f), Quaternion.Euler(0f, 0f, 0f), Vector3.one * 1.6f);
            ApplyMaterials(sign);

            var spot = Load("SM_Prop_Spotlight_01");
            var speaker = Load("SM_Prop_Speaker_01");
            for (int i = -1; i <= 1; i++)
            {
                var s = Spawn(parent, spot, $"Spotlight_{i + 1}", new Vector3(i * 3.5f, wallH - 1.2f, 16.5f), Quaternion.Euler(60f, 180f, 0f), Vector3.one * 1.6f);
                ApplyMaterials(s);
                var l = new GameObject($"StageKey_{i + 1}").AddComponent<Light>();
                l.transform.SetParent(parent, false);
                l.transform.position = new Vector3(i * 3.5f, wallH - 1.4f, 16.2f);
                l.transform.rotation = Quaternion.LookRotation(new Vector3(i * 0.8f, deck + 1.2f, 16.2f) - l.transform.position);
                l.type = LightType.Spot; l.spotAngle = 55f; l.range = 20f; l.intensity = 260f; l.color = new Color(1f, 0.88f, 0.68f);
                l.shadows = LightShadows.None;
            }
            for (int side = -1; side <= 1; side += 2)
                ApplyMaterials(Spawn(parent, speaker, $"Speaker_{side}", new Vector3(side * (halfW - 0.4f), 6.5f, 17f), Quaternion.Euler(0f, side * -90f, 0f), Vector3.one * 2f));

            // HOST PLACEHOLDER (abstract; bespoke Host model deferred). Warm public mask facing the arena.
            var body = Flat("A3_HostBody", new Color(0.08f, 0.08f, 0.1f));
            var maskW = Flat("A3_HostMaskWarm", new Color(0.95f, 0.78f, 0.45f));
            var host = new GameObject("Host_PLACEHOLDER").transform;
            host.SetParent(parent, false); host.position = new Vector3(0f, deck, 16.8f);
            RemoveColliders(Prim(host, "Body", PrimitiveType.Capsule, new Vector3(0f, 0.95f, 0f), new Vector3(0.7f, 0.95f, 0.5f), body));
            RemoveColliders(Prim(host, "Mask", PrimitiveType.Sphere, new Vector3(0f, 2.0f, -0.05f), new Vector3(0.42f, 0.5f, 0.2f), maskW));
        }

        // ------------------------------------------------------------ intake / settlement

        static void BuildIntake(Transform parent)
        {
            // A12 booth: dressing on the catwalk above the Settlement Counter (no second transaction system).
            var env = GameObject.Find(EnvironmentStagingBuilder.RootName);
            float bearing = 90f;
            var run = Object.FindFirstObjectByType<RunStateMachine>();
            if (run != null && run.path != null && run.path.rewardChest != null && run.path.rewardChest.enabled)
                bearing = Mathf.Repeat(Mathf.Atan2(run.path.rewardChest.position.x, run.path.rewardChest.position.y) * Mathf.Rad2Deg, 360f);
            bearing += 16f; // beside (not in front of) the Settlement Counter label
            var booth = Spawn(parent, Load("SM_Prop_Ticket_Booth_01"), "TicketBooth_A12", Vector3.zero, Quaternion.identity, Vector3.one);
            booth.transform.rotation = Quaternion.Euler(0f, bearing + 180f, 0f);
            booth.transform.position = Quaternion.Euler(0f, bearing, 0f) * Vector3.forward * 12.35f + Vector3.up * 3.2f;
            ApplyMaterials(booth); RemoveColliders(booth);
        }

        static void BuildMoneyPanel(Transform parent)
        {
            // Read-only live display above the stage proscenium, inside the wall (above the low zone), facing the arena.
            var go = new GameObject("LiveMoneyDisplay");
            go.transform.SetParent(parent, false);
            go.transform.position = new Vector3(0f, 5.6f, 12.55f);
            go.AddComponent<WorldMoneyDisplay>();
        }

        static void WireChest()
        {
            var chest = Object.FindFirstObjectByType<RewardChest>();
            if (chest == null) { Debug.LogWarning("[ART03] No RewardChest in scene."); return; }
            Undo.RecordObject(chest, "ART03 chest model");
            chest.modelPrefab = Load("SM_Gen_Prop_Chest_01");
            chest.modelMaterial = Atlas("generic");
            chest.modelScale = 1.45f;
            EditorUtility.SetDirty(chest);
        }

        // ------------------------------------------------------------ validation

        static string PathOf(Transform t) => t.parent == null ? t.name : PathOf(t.parent) + "/" + t.name;

        static List<string> Validate(GameObject root)
        {
            var list = new List<string>();
            foreach (var c in root.GetComponentsInChildren<Collider>(true))
                list.Add($"collider under SyntyEnvironment: {c.name}");
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                foreach (var m in r.sharedMaterials)
                    if (m == null || m.shader == null || m.shader.name == "Hidden/InternalErrorShader") list.Add($"missing material: {r.name}");
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
            {
                var r = mf.GetComponent<Renderer>();
                if (r == null || mf.sharedMesh == null || r.name == "Floor" || r.name == "Ceiling") continue;
                // Anything reaching below 3 m must stay outside the low-clear radius (checked on world-space vertices).
                float min = float.MaxValue; bool low = false;
                foreach (var v in mf.sharedMesh.vertices)
                {
                    var w = mf.transform.TransformPoint(v);
                    if (w.y < EnvironmentStagingBuilder.LowZoneTop) { low = true; min = Mathf.Min(min, Mathf.Sqrt(w.x * w.x + w.z * w.z)); }
                }
                if (low && min < EnvironmentStagingBuilder.LowClearRadius - 0.1f) list.Add($"inside low zone: {PathOf(mf.transform)} nearest vertex {min:F2} m");
            }
            return list;
        }

        // ------------------------------------------------------------ materials

        static GameObject Load(string model)
        {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(ModelDir + model + ".fbx");
            if (go == null) throw new FileNotFoundException(model);
            return go;
        }

        static Texture2D Tex(string file) => file == null ? null : AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + file);

        static Material Lit(string name, string albedo, string normal, string emission, Vector2 tiling, Color tint)
        {
            string key = name;
            if (cache.TryGetValue(key, out var hit)) return hit;
            string path = MatDir + name + ".mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(m, path); }
            m.SetTexture("_BaseMap", Tex(albedo)); m.SetTextureScale("_BaseMap", tiling);
            m.SetColor("_BaseColor", tint);
            m.SetFloat("_Smoothness", 0.15f); m.SetFloat("_Metallic", 0f);
            if (normal != null)
            {
                m.SetTexture("_BumpMap", Tex(normal)); m.SetTextureScale("_BumpMap", tiling);
                m.EnableKeyword("_NORMALMAP");
            }
            if (emission != null)
            {
                m.SetTexture("_EmissionMap", Tex(emission)); m.SetColor("_EmissionColor", Color.white * 1.5f);
                m.EnableKeyword("_EMISSION");
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            }
            EditorUtility.SetDirty(m);
            cache[key] = m;
            return m;
        }

        static Material Flat(string name, Color c)
        {
            if (cache.TryGetValue(name, out var hit)) return hit;
            string path = MatDir + name + ".mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(m, path); }
            m.SetColor("_BaseColor", c); m.SetFloat("_Smoothness", 0.2f);
            EditorUtility.SetDirty(m);
            cache[name] = m;
            return m;
        }

        static Material Atlas(string which)
        {
            switch (which)
            {
                case "asylum": return Lit("A3_AtlasAsylum", "PolygonHorrorAsylum_Texture_01_A.png", null, "PolygonHorrorAsylum_Emissive_01_A.png", Vector2.one, Color.white);
                case "carnival": return Lit("A3_AtlasCarnival", "PolygonHorrorCarnival_Texture_01_A.png", null, "PolygonHorrorCarnival_Emissive_01_A.png", Vector2.one, Color.white);
                default: return Lit("A3_AtlasGeneric", "Generic_01_A.png", "Generic_Normals_01.png", "Generic_Emissive_01_A.png", Vector2.one, Color.white);
            }
        }

        static Material Glass()
        {
            var m = Flat("A3_Glass", new Color(0.55f, 0.75f, 0.85f, 0.18f));
            m.SetFloat("_Surface", 1f); m.SetFloat("_Blend", 0f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha); m.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha); m.SetInt("_ZWrite", 0);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)RenderQueue.Transparent;
            EditorUtility.SetDirty(m);
            return m;
        }

        /// <summary>Maps each imported (embedded) material slot to a project-owned URP material by pack and slot name (MaterialList_*.txt).</summary>
        static void ApplyMaterials(GameObject go)
        {
            string asset = go.name;
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                var src = r.sharedMaterials; var dst = new Material[src.Length];
                for (int i = 0; i < src.Length; i++)
                {
                    string n = src[i] != null ? src[i].name : "";
                    string rn = r.name;
                    if (rn.Contains("Glass")) dst[i] = Glass();
                    else if (rn.Contains("Lights")) dst[i] = Lit("A3_Neon", "PolygonHorrorCarnival_Neon_01.png", null, "PolygonHorrorCarnival_Neon_01.png", Vector2.one, Color.white);
                    else if (n == "Ayslum" || n == "A_Wall37" || n == "lambert2103") dst[i] = Lit("A3_Tiles", "Wall_Tiles_Trimmed_01.png", "Wall_Tiles_Trimmed_01_Normals_01.png", null, Vector2.one, Color.white);
                    else if (n == "alt" || n == "A_Wall" || n == "A_Wall36" || n == "A_Wall38") dst[i] = Lit("A3_Brick", "Wall_Brick_01.png", "Wall_Brick_01_Normals_01.png", null, Vector2.one, Color.white);
                    else if (n == "Ayslum2") dst[i] = Lit("A3_Carpet", "Carpet_01.png", null, null, Vector2.one, new Color(0.55f, 0.15f, 0.15f));
                    else if (n.Contains("Generic") || n == "MAT_01A13") dst[i] = Atlas("generic");
                    else if (n.Contains("Carnival") || n == "lambert3" || n == "MAT_01A4") dst[i] = Atlas("carnival");
                    else dst[i] = Atlas("asylum");
                }
                r.sharedMaterials = dst;
            }
        }

        // ------------------------------------------------------------ helpers

        static void RemoveColliders(GameObject go)
        {
            foreach (var c in go.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
        }

        static Transform Group(GameObject root, string name)
        {
            var t = new GameObject(name).transform; t.SetParent(root.transform, false); return t;
        }

        static GameObject Spawn(Transform parent, GameObject prefab, string name, Vector3 pos, Quaternion rot, Vector3 scale)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            go.name = name; go.transform.SetPositionAndRotation(pos, rot); go.transform.localScale = scale;
            return go;
        }

        static GameObject Prim(Transform parent, string name, PrimitiveType type, Vector3 pos, Vector3 scale, Material m)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name; go.transform.SetParent(parent, false);
            go.transform.localPosition = pos; go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = m;
            return go;
        }

        static void Box(Transform parent, string name, Vector3 pos, Vector3 size, Material m)
        {
            var go = Prim(parent, name, PrimitiveType.Cube, pos, size, m);
            go.isStatic = true; RemoveColliders(go);
        }

        static void MeshPart(Transform parent, string name, Mesh mesh, Material m)
        {
            var go = new GameObject(name); go.transform.SetParent(parent, false); go.isStatic = true;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = m;
        }

        /// <summary>Disc with world-planar UVs (uv = xz / tile) so Synty tiles keep a constant texel size.</summary>
        static Mesh Disc(string name, float radius, int segments, float y, bool faceUp, float tileMeters)
        {
            var verts = new List<Vector3> { new Vector3(0f, y, 0f) };
            var uvs = new List<Vector2> { Vector2.zero };
            for (int i = 0; i < segments; i++)
            {
                float a = 2f * Mathf.PI * i / segments;
                var v = new Vector3(Mathf.Sin(a) * radius, y, Mathf.Cos(a) * radius);
                verts.Add(v); uvs.Add(new Vector2(v.x, v.z) / tileMeters);
            }
            var tris = new List<int>();
            for (int i = 0; i < segments; i++)
            {
                int a = 1 + i, b = 1 + (i + 1) % segments;
                if (faceUp) { tris.Add(0); tris.Add(a); tris.Add(b); } else { tris.Add(0); tris.Add(b); tris.Add(a); }
            }
            var mesh = new Mesh { name = name + "_mesh" };
            mesh.SetVertices(verts); mesh.SetUVs(0, uvs); mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals(); mesh.RecalculateTangents(); mesh.RecalculateBounds();
            string path = Dir + "/Materials/" + name + "_mesh.asset";
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing != null) { existing.Clear(); EditorUtility.CopySerialized(mesh, existing); return existing; }
            AssetDatabase.CreateAsset(mesh, path);
            return mesh;
        }
    }
}
