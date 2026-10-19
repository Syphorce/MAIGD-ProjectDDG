using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace DeathDebt.Editor
{
    /// <summary>
    /// Builds one hazard prefab and one warning-plate prefab per <see cref="HazardDefinition"/> (GDD v1.1 §3.1, §5).
    /// Hazards: matte silhouette + static inverted-hull outline, kinematic trigger colliders that follow the
    /// visible shape. Warnings: flat, transparent plate in the hazard's silhouette (alpha driven at runtime).
    /// Meshes, materials and prefabs are regenerated from the definitions on every run.
    /// </summary>
    public static class HazardPrefabBuilder
    {
        public const string DefinitionDir = "Assets/DeathDebt/Settings/Hazards";
        public const string PrefabDir = "Assets/DeathDebt/Prefabs/Hazards";
        const string MeshDir = "Assets/DeathDebt/Generated/Hazards";
        const string MaterialDir = "Assets/DeathDebt/Materials/Hazards";
        const float OutlineScale = 1.08f;
        const float WarningPlateScale = 1.25f;
        // Creator review (Gate C2): 12 cm read as a thin bar from the side; doubled for a solid side silhouette.
        const float CrescentThickness = 0.24f;
        const float ConeBaseRatio = 0.32f; // base radius as a fraction of length

        [MenuItem("Death Debt/Build Hazard Prefabs")]
        public static void BuildAll()
        {
            Directory.CreateDirectory(PrefabDir);
            Directory.CreateDirectory(MeshDir);
            Directory.CreateDirectory(MaterialDir);
            var outline = Material("HazardOutline", new Color(0.09f, 0.09f, 0.10f), lit: false, transparent: false, cullFront: true);

            foreach (var guid in AssetDatabase.FindAssets("t:HazardDefinition", new[] { DefinitionDir }))
            {
                var def = AssetDatabase.LoadAssetAtPath<HazardDefinition>(AssetDatabase.GUIDToAssetPath(guid));
                BuildHazard(def, outline);
                BuildWarning(def);
            }
            AssetDatabase.SaveAssets();
        }

        static void BuildHazard(HazardDefinition def, Material outline)
        {
            var mesh = SaveMesh(HazardMesh(def, $"Hazard_{def.kind}"));
            var root = new GameObject($"Hazard_{def.kind}");
            var body = root.AddComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;
            body.interpolation = RigidbodyInterpolation.None;

            var visual = Child(root, "Visual");
            AddRenderer(visual, mesh, Material($"Hazard_{def.kind}", def.color, lit: true, transparent: false, cullFront: false));
            var rim = Child(visual, "Outline");
            rim.transform.localScale = Vector3.one * OutlineScale;
            AddRenderer(rim, mesh, outline);

            AddColliders(def, root, mesh);
            root.AddComponent<Hazard>().definition = def;
            var asset = Save(root, $"{PrefabDir}/Hazard_{def.kind}.prefab");
            def.hazardPrefab = asset.GetComponent<Hazard>();
            EditorUtility.SetDirty(def);
        }

        static void BuildWarning(HazardDefinition def)
        {
            float s = def.size * WarningPlateScale;
            Mesh plate = def.kind switch
            {
                HazardKind.HalfMoon => HazardMeshFactory.Crescent($"Warning_{def.kind}", s, 0.02f),
                HazardKind.Cone => HazardMeshFactory.TrianglePlate($"Warning_{def.kind}", s, s * 2f * ConeBaseRatio * 1.4f, 0.02f),
                _ => HazardMeshFactory.Box($"Warning_{def.kind}", 1f),
            };
            plate = SaveMesh(plate);
            var root = new GameObject($"Warning_{def.kind}");
            var visual = Child(root, "Plate");
            if (def.kind == HazardKind.Cube) visual.transform.localScale = new Vector3(s, s, 0.02f);
            var warningMat = Material($"Warning_{def.kind}", def.color, lit: false, transparent: true, cullFront: false);
            AddRenderer(visual, plate, warningMat);

            // Floor line showing a Cube's launch heading during its warning (world-space, set at runtime).
            var lineGo = Child(root, "HeadingLine");
            var line = lineGo.AddComponent<LineRenderer>();
            line.useWorldSpace = true;
            line.widthMultiplier = 0.05f;
            line.positionCount = 2;
            line.sharedMaterial = warningMat;
            line.shadowCastingMode = ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.alignment = LineAlignment.TransformZ;
            lineGo.transform.rotation = Quaternion.Euler(-90f, 0f, 0f); // TransformZ points up: line lies flat on the floor
            line.enabled = false;

            var warning = root.AddComponent<HazardWarning>();
            warning.headingLine = line;
            var asset = Save(root, $"{PrefabDir}/Warning_{def.kind}.prefab");
            def.warningPrefab = asset.GetComponent<HazardWarning>();
            EditorUtility.SetDirty(def);
        }

        static Mesh HazardMesh(HazardDefinition def, string name) => def.kind switch
        {
            HazardKind.HalfMoon => HazardMeshFactory.Crescent(name, def.size, CrescentThickness),
            HazardKind.Cone => HazardMeshFactory.Cone(name, def.size, def.size * ConeBaseRatio),
            _ => HazardMeshFactory.Box(name, def.size),
        };

        /// <summary>Colliders follow the visible silhouette (honest hitboxes, GDD §4.2 near-view rule).</summary>
        static void AddColliders(HazardDefinition def, GameObject root, Mesh mesh)
        {
            switch (def.kind)
            {
                case HazardKind.Cube:
                    var box = root.AddComponent<BoxCollider>();
                    box.size = Vector3.one * def.size;
                    box.isTrigger = true;
                    break;
                case HazardKind.Cone:
                    var hull = root.AddComponent<MeshCollider>();
                    hull.sharedMesh = mesh;
                    hull.convex = true; // a cone is convex, so the hull is exact
                    hull.isTrigger = true;
                    break;
                case HazardKind.HalfMoon:
                    // Concave: a convex hull would fill the hollow. Use boxes along the crescent band instead.
                    const int segments = 6;
                    HazardMeshFactory.CrescentArcs(def.size, segments, out var outer, out var inner);
                    for (int i = 0; i < segments; i++)
                    {
                        Vector2 a = (outer[i] + inner[i]) * 0.5f, b = (outer[i + 1] + inner[i + 1]) * 0.5f;
                        float band = ((outer[i] - inner[i]).magnitude + (outer[i + 1] - inner[i + 1]).magnitude) * 0.5f;
                        var seg = Child(root, $"Collider_{i}");
                        seg.transform.localPosition = (Vector2)((a + b) * 0.5f);
                        seg.transform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(b.y - a.y, b.x - a.x) * Mathf.Rad2Deg);
                        var c = seg.AddComponent<BoxCollider>();
                        c.size = new Vector3((b - a).magnitude, Mathf.Max(band, 0.04f), CrescentThickness);
                        c.isTrigger = true;
                    }
                    break;
            }
        }

        static GameObject Child(GameObject parent, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent.transform, false);
            return go;
        }

        static void AddRenderer(GameObject go, Mesh mesh, Material material)
        {
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
        }

        static GameObject Save(GameObject root, string path)
        {
            var asset = PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
            return asset;
        }

        /// <summary>Creates or updates a mesh asset in place (Mesh API copy keeps GPU buffers in sync).</summary>
        static Mesh SaveMesh(Mesh mesh)
        {
            string path = $"{MeshDir}/{mesh.name}.asset";
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing == null) { AssetDatabase.CreateAsset(mesh, path); return mesh; }
            existing.Clear();
            existing.SetVertices(mesh.vertices);
            existing.SetNormals(mesh.normals);
            existing.SetTriangles(mesh.triangles, 0);
            existing.RecalculateBounds();
            Object.DestroyImmediate(mesh);
            EditorUtility.SetDirty(existing);
            return existing;
        }

        /// <summary>Builder-owned material, refreshed from the definition color on every build.</summary>
        static Material Material(string name, Color color, bool lit, bool transparent, bool cullFront)
        {
            string path = $"{MaterialDir}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            var shader = Shader.Find(lit ? "Universal Render Pipeline/Lit" : "Universal Render Pipeline/Unlit");
            if (mat == null)
            {
                mat = new Material(shader) { name = name };
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.shader = shader;
            if (lit)
            {
                mat.SetFloat("_Smoothness", 0f);
                mat.SetFloat("_Metallic", 0f);
                mat.SetFloat("_SpecularHighlights", 0f);
                mat.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
                mat.SetFloat("_EnvironmentReflections", 0f);
                mat.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            }
            if (transparent)
            {
                color.a = 0.65f;
                mat.SetFloat("_Surface", 1f);
                mat.SetFloat("_Blend", 0f);
                mat.SetFloat("_ZWrite", 0f);
                mat.SetOverrideTag("RenderType", "Transparent");
                mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                mat.renderQueue = (int)RenderQueue.Transparent;
            }
            // Transparent warning plates/lines are double-sided so they read from any side.
            var cull = cullFront ? CullMode.Front : transparent ? CullMode.Off : CullMode.Back;
            mat.SetFloat("_Cull", (float)cull);
            mat.SetColor("_BaseColor", color);
            EditorUtility.SetDirty(mat);
            return mat;
        }
    }
}
