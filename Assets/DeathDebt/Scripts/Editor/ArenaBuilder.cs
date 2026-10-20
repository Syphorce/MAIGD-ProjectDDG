using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace DeathDebt.Editor
{
    /// <summary>
    /// Builds the Experiment 1B cylinder arena into the active scene from <see cref="ExperimentTuning"/>.
    /// Re-running replaces the "Arena" root. Mesh assets are updated in place (GUIDs kept);
    /// materials are created only when missing, so hand edits to them survive rebuilds.
    /// </summary>
    public static class ArenaBuilder
    {
        public const string RootName = "Arena";
        /// <summary>GUID of the arena tuning asset (Settings/Arenas/Claude's Default Arena.asset); survives renames and moves.</summary>
        public const string TuningGuid = "44ac2fba80320704b9a17a0c67030745";
        public static string TuningPath => AssetDatabase.GUIDToAssetPath(TuningGuid);
        const string MeshDir = "Assets/DeathDebt/Generated";
        const string MaterialDir = "Assets/DeathDebt/Materials";
        const int DiskSegments = 96;

        [MenuItem("Death Debt/Build Arena In Active Scene")]
        static void BuildMenu()
        {
            var tuning = AssetDatabase.LoadAssetAtPath<ExperimentTuning>(TuningPath);
            if (tuning == null) { Debug.LogError($"[ArenaBuilder] Missing {TuningPath}"); return; }
            Build(tuning);
        }

        public static GameObject Build(ExperimentTuning t)
        {
            foreach (var problem in t.Validate())
                Debug.LogWarning($"[ArenaBuilder] {problem}");

            Directory.CreateDirectory(MeshDir);
            Directory.CreateDirectory(MaterialDir);

            var old = GameObject.Find(RootName);
            if (old != null) Undo.DestroyObjectImmediate(old);

            var root = new GameObject(RootName);
            Undo.RegisterCreatedObjectUndo(root, "Build Arena");
            root.isStatic = true;

            BuildGeometry(t, Child(root, "Geometry"));
            BuildColliders(t, Child(root, "Colliders"));
            BuildLights(t, Child(root, "Lights"));
            BuildAnchors(t, Child(root, "Anchors"));

            var spawn = Child(root, "PlayerSpawn");
            spawn.isStatic = false;
            spawn.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity); // center, facing +Z

            // A rebuilt arena has a new PlayerSpawn; keep an existing player rig pointing at it.
            foreach (var restart in Object.FindObjectsByType<RestartController>(FindObjectsSortMode.None))
            {
                Undo.RecordObject(restart, "Relink spawn");
                restart.spawnPoint = spawn.transform;
            }

            RenderSettings.skybox = null;
            RenderSettings.fog = false;

            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(root.scene);
            return root;
        }

        static void BuildGeometry(ExperimentTuning t, GameObject parent)
        {
            float edge = ArenaMeshFactory.PolygonVertexRadius(t.arenaRadius, t.wallSegments);
            const float lift = 0.002f;

            Visual(parent, "Floor", SaveMesh(ArenaMeshFactory.Disk("ArenaFloor", edge, t.wallSegments, 0f, true)),
                GetOrCreateMaterial("Floor", new Color(0.32f, 0.32f, 0.33f), lit: true));

            var ringMat = GetOrCreateMaterial("FloorRing", new Color(0.38f, 0.38f, 0.39f), lit: true);
            if (t.floorRingRadii != null)
                for (int i = 0; i < t.floorRingRadii.Length; i++)
                {
                    float r = t.floorRingRadii[i], hw = t.floorRingWidth * 0.5f;
                    Visual(parent, $"FloorRing_{r:0.#}m",
                        SaveMesh(ArenaMeshFactory.Annulus($"ArenaFloorRing_{i}", r - hw, r + hw, DiskSegments, lift, true)), ringMat);
                }

            Visual(parent, "Wall", SaveMesh(ArenaMeshFactory.InnerWall("ArenaWall", t.arenaRadius, t.ceilingHeight, t.wallSegments)),
                GetOrCreateMaterial("Wall", new Color(0.36f, 0.36f, 0.38f), lit: true));
            Visual(parent, "Ceiling", SaveMesh(ArenaMeshFactory.Disk("ArenaCeiling", edge, t.wallSegments, t.ceilingHeight, false)),
                GetOrCreateMaterial("Ceiling", new Color(0.28f, 0.28f, 0.29f), lit: true));
            Visual(parent, "CeilingFixture",
                SaveMesh(ArenaMeshFactory.Disk("ArenaCeilingFixture", t.ceilingFixtureRadius, DiskSegments, t.ceilingHeight - lift, false)),
                GetOrCreateMaterial("CeilingFixture", new Color(0.58f, 0.56f, 0.53f), lit: false));
        }

        static void BuildColliders(ExperimentTuning t, GameObject parent)
        {
            float span = 2f * (t.arenaRadius + t.wallThickness) + 1f;

            var floor = Child(parent, "FloorCollider").AddComponent<BoxCollider>();
            floor.center = new Vector3(0f, -0.25f, 0f);
            floor.size = new Vector3(span, 0.5f, span);

            var ceiling = Child(parent, "CeilingCollider").AddComponent<BoxCollider>();
            ceiling.center = new Vector3(0f, t.ceilingHeight + 0.25f, 0f);
            ceiling.size = new Vector3(span, 0.5f, span);

            // One box per wall segment; inner face flush with the nominal radius, slight overlap closes seams.
            float chord = 2f * ArenaMeshFactory.PolygonVertexRadius(t.arenaRadius, t.wallSegments) * Mathf.Sin(Mathf.PI / t.wallSegments);
            var walls = Child(parent, "WallColliders");
            for (int i = 0; i < t.wallSegments; i++)
            {
                float angle = 2f * Mathf.PI * (i + 0.5f) / t.wallSegments;
                var dir = new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle));
                var go = Child(walls, $"Wall_{i:00}");
                go.transform.SetPositionAndRotation(
                    dir * (t.arenaRadius + t.wallThickness * 0.5f) + Vector3.up * (t.ceilingHeight * 0.5f),
                    Quaternion.LookRotation(dir, Vector3.up));
                go.AddComponent<BoxCollider>().size = new Vector3(chord * 1.05f, t.ceilingHeight + 1f, t.wallThickness);
            }
        }

        static void BuildLights(ExperimentTuning t, GameObject parent)
        {
            var ambient = parent.AddComponent<ArenaAmbient>();
            ambient.ambientColor = t.ambientColor;
            ambient.Apply();

            float y = t.lightHeight;
            DownLight(parent, "CenterLight", new Vector3(0f, y, 0f), t.centerLightIntensity, t);
            for (int i = 0; i < t.ringLightCount; i++)
            {
                float a = 2f * Mathf.PI * i / t.ringLightCount;
                DownLight(parent, $"RingLight_{i}", new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * t.ringLightRadius + Vector3.up * y,
                    t.ringLightIntensity, t);
            }
        }

        /// <summary>
        /// Static visual anchors (DV-02): matte wall markers at the four compass bearings (north is twice as tall,
        /// so it differs by shape, not color) and short floor pillars on the diagonals, kept below eye-level hazard paths.
        /// </summary>
        static void BuildAnchors(ExperimentTuning t, GameObject parent)
        {
            var markerMat = GetOrCreateMaterial("WallMarker", new Color(0.50f, 0.50f, 0.52f), lit: true);
            var pillarMat = GetOrCreateMaterial("Pillar", new Color(0.44f, 0.43f, 0.42f), lit: true);
            var cube = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            var cylinder = Resources.GetBuiltinResource<Mesh>("Cylinder.fbx");

            string[] names = { "North", "East", "South", "West" };
            for (int i = 0; i < 4; i++)
            {
                float angle = i * 90f;
                var inward = Quaternion.Euler(0f, angle, 0f) * Vector3.back;
                float height = i == 0 ? t.wallMarkerSize.y * 2f : t.wallMarkerSize.y;
                var go = Child(parent, $"WallMarker_{names[i]}");
                go.transform.SetPositionAndRotation(
                    -inward * (t.arenaRadius - t.wallMarkerDepth * 0.5f) + Vector3.up * t.wallMarkerCenterHeight,
                    Quaternion.LookRotation(inward, Vector3.up));
                var cubeSize = cube.bounds.size;
                go.transform.localScale = new Vector3(t.wallMarkerSize.x / cubeSize.x, height / cubeSize.y, t.wallMarkerDepth / cubeSize.z);
                AddRenderer(go, cube, markerMat);
            }

            for (int i = 0; i < t.pillarCount; i++)
            {
                float angle = (t.pillarAngleOffset + 360f * i / t.pillarCount) * Mathf.Deg2Rad;
                // Collider on an unscaled parent in real meters; the visual child is scaled from the mesh's
                // measured bounds (the built-in cylinder resource is not guaranteed to be 1 m wide).
                var go = Child(parent, $"Pillar_{i}");
                go.transform.position = new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle)) * t.pillarRingRadius;
                var col = go.AddComponent<CapsuleCollider>();
                col.direction = 1;
                col.radius = t.pillarRadius;
                col.height = Mathf.Max(t.pillarHeight, 2f * t.pillarRadius);
                col.center = new Vector3(0f, t.pillarHeight * 0.5f, 0f);

                var visual = Child(go, "Visual");
                var size = cylinder.bounds.size;
                visual.transform.localPosition = new Vector3(0f, t.pillarHeight * 0.5f, 0f) - Vector3.Scale(cylinder.bounds.center,
                    new Vector3(2f * t.pillarRadius / size.x, t.pillarHeight / size.y, 2f * t.pillarRadius / size.z));
                visual.transform.localScale = new Vector3(2f * t.pillarRadius / size.x, t.pillarHeight / size.y, 2f * t.pillarRadius / size.z);
                AddRenderer(visual, cylinder, pillarMat);
            }
        }

        static void AddRenderer(GameObject go, Mesh mesh, Material material)
        {
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        /// <summary>Wide downward spot: lights floor and walls without a hotspot on the ceiling.</summary>
        static void DownLight(GameObject parent, string name, Vector3 position, float intensity, ExperimentTuning t)
        {
            var go = Child(parent, name);
            go.isStatic = false;
            go.transform.SetPositionAndRotation(position, Quaternion.LookRotation(Vector3.down, Vector3.forward));
            var light = go.AddComponent<Light>();
            light.type = LightType.Spot;
            light.spotAngle = t.lightSpotAngle;
            light.innerSpotAngle = t.lightSpotAngle * 0.6f;
            light.intensity = intensity;
            light.range = t.lightRange;
            light.color = t.lightColor;
            light.shadows = LightShadows.None;
            light.lightmapBakeType = LightmapBakeType.Realtime;
        }

        static GameObject Child(GameObject parent, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent.transform, false);
            go.isStatic = parent.isStatic;
            return go;
        }

        static void Visual(GameObject parent, string name, Mesh mesh, Material material)
        {
            var go = Child(parent, name);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        static Mesh SaveMesh(Mesh mesh)
        {
            string path = $"{MeshDir}/{mesh.name}.asset";
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(mesh, path);
                return mesh;
            }
            // Copy through the Mesh API (not CopySerialized) so the GPU buffers are re-uploaded;
            // CopySerialized updated the asset data but kept rendering the previous geometry.
            existing.Clear();
            existing.SetVertices(mesh.vertices);
            existing.SetNormals(mesh.normals);
            existing.SetUVs(0, mesh.uv);
            existing.SetTriangles(mesh.triangles, 0);
            existing.RecalculateBounds();
            existing.RecalculateTangents();
            Object.DestroyImmediate(mesh);
            EditorUtility.SetDirty(existing);
            return existing;
        }

        /// <summary>Matte URP material, created only if missing.</summary>
        static Material GetOrCreateMaterial(string name, Color color, bool lit)
        {
            string path = $"{MaterialDir}/{name}.mat";
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null) return existing;

            var mat = new Material(Shader.Find(lit ? "Universal Render Pipeline/Lit" : "Universal Render Pipeline/Unlit")) { name = name };
            mat.SetColor("_BaseColor", color);
            if (lit)
            {
                mat.SetFloat("_Smoothness", 0f);
                mat.SetFloat("_Metallic", 0f);
                mat.SetFloat("_SpecularHighlights", 0f);
                mat.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
                mat.SetFloat("_EnvironmentReflections", 0f);
                mat.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            }
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }
    }
}
