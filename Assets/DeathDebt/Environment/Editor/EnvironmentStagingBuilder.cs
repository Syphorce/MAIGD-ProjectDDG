using System.Collections.Generic;
using System.IO;
using DeathDebt.Experimental;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace DeathDebt.Environment.Editor
{
    /// <summary>
    /// Gate H environment staging (art TEMP / provisional). Two menu steps:
    /// <list type="number">
    /// <item>Create Staging Scene: copies the production arena (Exp1B_Arena) to Environment_Staging once. Production is never written.</item>
    /// <item>Build Environment In Staging Scene: (re)builds the "Environment" root from <see cref="EnvironmentTuning"/> and wires the
    /// approved character. Refuses to run in any other scene.</item>
    /// </list>
    /// The generated Arena keeps every collider, the spawn and all hazard geometry; only its visuals and lights are switched off and
    /// redrawn here. The environment adds no colliders. Below <see cref="LowZoneTop"/> nothing comes closer to the centre than
    /// <see cref="LowClearRadius"/> (wall 13 m; hazard warning plates 12.88 m; the player capsule stops at 12.65 m and the camera near plane is 0.3 m), so decoration can
    /// neither block the player, hide a telegraph nor sit in a hazard's path. Re-running "Build Arena In Active Scene" restores the
    /// plain arena visuals; run this build again afterwards. Materials, textures and the post profile are re-derived from the tuning
    /// asset on every build: edit the tuning asset, not the generated materials.
    /// </summary>
    public static class EnvironmentStagingBuilder
    {
        public const string ProductionScenePath = "Assets/DeathDebt/Scenes/Experimental Scenes/Exp1B_Arena.unity";
        public const string StagingScenePath = "Assets/DeathDebt/Scenes/Experimental Scenes/Environment_Staging.unity";
        public const string TuningPath = "Assets/DeathDebt/Environment/Settings/EnvironmentTuning.asset";
        const string PostProfilePath = "Assets/DeathDebt/Environment/Settings/Env_PostProfile.asset";
        const string MaterialDir = "Assets/DeathDebt/Environment/Materials";
        const string MeshDir = "Assets/DeathDebt/Environment/Generated";
        const string LibraryPath = "Assets/DeathDebt/Experimental/CharacterVariations/CharacterVariationLibrary.asset";
        public const string RootName = "Environment";

        /// <summary>Hazards and the jumping player's visible head (2.0 m body + 0.65 m jump) stay below this height.</summary>
        public const float LowZoneTop = 3.0f;
        /// <summary>Minimum distance from the arena centre for any decoration below <see cref="LowZoneTop"/>.</summary>
        public const float LowClearRadius = 12.95f;

        const float CatwalkY = 3.2f, CatwalkInner = 11.9f, RailRadius = 11.95f, TrussY = 9.6f, TrussRadius = 8.5f;

        static Mesh cube, quad, cylinder, sphere;
        static float wall;

        class Palette
        {
            public Material wall, floor, ceiling, steel, plaque, grating, truss, danger, dangerPost, line, amberPaint, bollard, door,
                emblem, booth, galleryA, galleryB, lampDanger, lampConfirm, lampAmber, lens, glassDark, tally;
            public EnvironmentTuning t;
        }

        // ---------------------------------------------------------------- menu

        [MenuItem("Death Debt/Environment/Create Staging Scene (copy of production arena)")]
        public static bool CreateStagingScene()
        {
            if (File.Exists(StagingScenePath))
            {
                Debug.LogError($"[Environment] {StagingScenePath} already exists; it was not overwritten.");
                return false;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return false;
            if (!AssetDatabase.CopyAsset(ProductionScenePath, StagingScenePath))
            {
                Debug.LogError($"[Environment] Could not copy {ProductionScenePath}.");
                return false;
            }
            EditorSceneManager.OpenScene(StagingScenePath, OpenSceneMode.Single);
            Debug.Log($"[Environment] Created {StagingScenePath} from {ProductionScenePath}.");
            return true;
        }

        [MenuItem("Death Debt/Environment/Build Environment In Staging Scene")]
        static void BuildMenu() => Build();

        [MenuItem("Death Debt/Environment/Open Staging Scene")]
        static void OpenMenu()
        {
            if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                EditorSceneManager.OpenScene(StagingScenePath, OpenSceneMode.Single);
        }

        // ---------------------------------------------------------------- build

        public static GameObject Build()
        {
            var scene = EditorSceneManager.GetActiveScene();
            if (scene.path != StagingScenePath)
            {
                Debug.LogError($"[Environment] Open {StagingScenePath} first; the environment is only built into the staging scene.");
                return null;
            }
            var arena = GameObject.Find("Arena");
            var spawner = Object.FindFirstObjectByType<HazardSpawner>();
            var arenaTuning = spawner != null ? spawner.tuning : null;
            if (arena == null || arenaTuning == null)
            {
                Debug.LogError("[Environment] The staging scene needs the generated Arena and a HazardSpawner with arena tuning.");
                return null;
            }

            var t = LoadOrCreateTuning();
            wall = arenaTuning.arenaRadius;
            cube = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            quad = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
            cylinder = Resources.GetBuiltinResource<Mesh>("Cylinder.fbx");
            sphere = Resources.GetBuiltinResource<Mesh>("Sphere.fbx");
            Directory.CreateDirectory(MaterialDir);
            Directory.CreateDirectory(MeshDir);

            var old = GameObject.Find(RootName);
            if (old != null) Undo.DestroyObjectImmediate(old);
            var root = new GameObject(RootName);
            Undo.RegisterCreatedObjectUndo(root, "Build Environment");
            root.isStatic = true;
            var ambient = root.AddComponent<ArenaAmbient>();
            ambient.ambientColor = t.ambientColor;
            ambient.Apply();

            var p = CreatePalette(t);
            HideArenaVisuals(arena);

            var chest = ChestPosition();
            float settlementBearing = chest.HasValue ? Bearing(chest.Value) : 90f;

            BuildShell(Group(root, "Shell"), arena, arenaTuning, p);
            BuildFloorMarkings(Group(root, "FloorMarkings"), arena, arenaTuning, p, chest);
            BuildCatwalk(Group(root, "Catwalk"), p);
            BuildHouse(Group(root, "House"), p);
            BuildGallery(Group(root, "InvestorGallery"), p);
            BuildDoor(Group(root, "IntakeDoor"), 180f, t.intakeLabel, t.amber, p.lampDanger, p);
            BuildDoor(Group(root, "ReleaseDoor"), 270f, t.releaseLabel, t.confirm, p.lampConfirm, p);
            BuildSettlement(Group(root, "SettlementCounter"), settlementBearing, p);
            BuildCompass(Group(root, "Compass"), p);
            var speakers = BuildSurveillance(Group(root, "Surveillance"), p);
            BuildLighting(Group(root, "Lighting"), p, chest);
            BuildAtmosphere(root, p, speakers);
            WireCharacter(t);

            var problems = ValidateClearance(root);
            foreach (var problem in problems) Debug.LogWarning($"[Environment] Clearance: {problem}");

            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log($"[Environment] Built {RootName} in {StagingScenePath}: {root.GetComponentsInChildren<Renderer>(true).Length} renderers, " +
                      $"{root.GetComponentsInChildren<Light>(true).Length} lights, {problems.Count} clearance problems.");
            return root;
        }

        static EnvironmentTuning LoadOrCreateTuning()
        {
            var t = AssetDatabase.LoadAssetAtPath<EnvironmentTuning>(TuningPath);
            if (t != null) return t;
            Directory.CreateDirectory(Path.GetDirectoryName(TuningPath));
            t = ScriptableObject.CreateInstance<EnvironmentTuning>();
            AssetDatabase.CreateAsset(t, TuningPath);
            return t;
        }

        /// <summary>The production arena's visuals and lights go dark; its colliders, spawn and anchor colliders stay as built.</summary>
        static void HideArenaVisuals(GameObject arena)
        {
            foreach (var name in new[] { "Geometry", "Lights" })
            {
                var child = arena.transform.Find(name);
                if (child == null) continue;
                Undo.RecordObject(child.gameObject, "Hide arena visuals");
                child.gameObject.SetActive(false);
            }
            var anchors = arena.transform.Find("Anchors");
            if (anchors != null)
                foreach (var r in anchors.GetComponentsInChildren<Renderer>(true))
                {
                    Undo.RecordObject(r, "Hide arena visuals");
                    r.enabled = false;
                }
        }

        static Vector3? ChestPosition()
        {
            var run = Object.FindFirstObjectByType<RunStateMachine>();
            var settings = run != null && run.path != null ? run.path.rewardChest : null;
            if (settings == null || !settings.enabled) return null;
            return new Vector3(settings.position.x, 0f, settings.position.y);
        }

        // ---------------------------------------------------------------- shell

        static void BuildShell(Transform parent, GameObject arena, ExperimentTuning at, Palette p)
        {
            var geometry = arena.transform.Find("Geometry");
            CopyVisual(parent, geometry, "Floor", p.floor, true);
            CopyVisual(parent, geometry, "Wall", p.wall, false);
            CopyVisual(parent, geometry, "Ceiling", p.ceiling, false);

            // Steel skirting with a danger band: the wall is where hazards come from.
            MeshPart(parent, "Skirting", SaveMesh(ArenaMeshFactory.InnerWall("Env_Skirting", wall - 0.04f, 0.45f, at.wallSegments)),
                p.steel, Vector3.zero);
            MeshPart(parent, "SkirtingBand", SaveMesh(ArenaMeshFactory.InnerWall("Env_SkirtingBand", wall - 0.045f, 0.1f, at.wallSegments)),
                p.danger, new Vector3(0f, 0.45f, 0f));

            // Structural ribs above the catwalk, kept clear of the north (House and Gallery) wall.
            for (int i = 0; i < 16; i++)
            {
                float b = 11.25f + 22.5f * i;
                if (Mathf.Abs(Mathf.DeltaAngle(b, 0f)) < 40f) continue;
                Box(AtWall(parent, $"Rib_{i:00}", b, 0f, wall - 0.25f, (CatwalkY + at.ceilingHeight) * 0.5f),
                    new Vector3(0.35f, at.ceilingHeight - CatwalkY, 0.5f), p.steel);
            }

            // Anchors (DV-02): same meshes and transforms as the arena's wall markers and pillars, repainted.
            var anchors = arena.transform.Find("Anchors");
            if (anchors == null) return;
            foreach (var mf in anchors.GetComponentsInChildren<MeshFilter>(true))
            {
                bool pillar = mf.transform.parent != anchors;
                var go = Part(parent, (pillar ? "Bollard_" : "Plaque_") + (pillar ? mf.transform.parent.name : mf.name), mf.sharedMesh,
                    pillar ? p.bollard : p.plaque);
                go.transform.SetPositionAndRotation(mf.transform.position, mf.transform.rotation);
                go.transform.localScale = mf.transform.lossyScale;
            }
        }

        static void CopyVisual(Transform parent, Transform geometry, string name, Material material, bool receiveShadows)
        {
            var source = geometry != null ? geometry.Find(name) : null;
            var mf = source != null ? source.GetComponent<MeshFilter>() : null;
            if (mf == null) { Debug.LogWarning($"[Environment] Arena/Geometry/{name} not found."); return; }
            var go = Part(parent, name, mf.sharedMesh, material);
            go.transform.SetPositionAndRotation(source.position, source.rotation);
            go.GetComponent<MeshRenderer>().receiveShadows = receiveShadows;
        }

        static void BuildFloorMarkings(Transform parent, GameObject arena, ExperimentTuning at, Palette p, Vector3? chest)
        {
            var geometry = arena.transform.Find("Geometry");
            float outer = 0f;
            if (at.floorRingRadii != null) foreach (var r in at.floorRingRadii) outer = Mathf.Max(outer, r);
            if (at.floorRingRadii != null)
                foreach (var r in at.floorRingRadii)
                {
                    if (Mathf.Approximately(r, outer))
                    {
                        // The outermost ring becomes the danger edge: hazards enter just beyond it.
                        MeshPart(parent, "DangerEdge", SaveMesh(ArenaMeshFactory.Annulus("Env_DangerEdge", r - 0.2f, r + 0.2f, 96, 0.003f, true)),
                            p.danger, Vector3.zero);
                        continue;
                    }
                    CopyVisual(parent, geometry, $"FloorRing_{r:0.#}m", p.line, true);
                }

            var emblem = Part(parent, "HouseEmblem", quad, p.emblem);
            emblem.transform.SetPositionAndRotation(new Vector3(0f, 0.004f, 0f), Quaternion.Euler(90f, 0f, 0f));
            emblem.transform.localScale = new Vector3(5f, 5f, 1f);

            if (chest.HasValue)
                MeshPart(parent, "SettlementPad", SaveMesh(ArenaMeshFactory.Annulus("Env_SettlementPad", 1.65f, 1.8f, 48, 0.004f, true)),
                    p.amberPaint, chest.Value);
        }

        // ---------------------------------------------------------------- catwalk (above the low zone)

        static void BuildCatwalk(Transform parent, Palette p)
        {
            const int segments = 48;
            float step = 360f / segments, depth = wall - CatwalkInner;
            float deckWidth = 2f * wall * Mathf.Sin(step * 0.5f * Mathf.Deg2Rad) + 0.02f;
            float railChord = 2f * RailRadius * Mathf.Sin(step * 0.5f * Mathf.Deg2Rad) + 0.01f;
            for (int i = 0; i < segments; i++)
            {
                float mid = step * (i + 0.5f);
                Box(AtWall(parent, $"Deck_{i:00}", mid, 0f, wall - depth * 0.5f, CatwalkY - 0.075f), new Vector3(deckWidth, 0.15f, depth), p.grating);
                Box(AtWall(parent, $"Post_{i:00}", step * i, 0f, RailRadius, CatwalkY + 0.5f), new Vector3(0.06f, 1f, 0.06f), p.steel);
                float railRadius = RailRadius * Mathf.Cos(step * 0.5f * Mathf.Deg2Rad);
                Box(AtWall(parent, $"Rail_{i:00}", mid, 0f, railRadius, CatwalkY + 1f), new Vector3(railChord, 0.06f, 0.06f), p.steel);
                Box(AtWall(parent, $"MidRail_{i:00}", mid, 0f, railRadius, CatwalkY + 0.5f), new Vector3(railChord, 0.04f, 0.04f), p.steel);
            }
        }

        // ---------------------------------------------------------------- the House (north)

        static void BuildHouse(Transform parent, Palette p)
        {
            var t = p.t;
            Sign(parent, "LedgerBoard", 0f, 12.45f, 5.35f, t.ledgerLines, 7f, 1.8f, t.amber, p, framed: true);
            for (int i = 0; i < t.slogans.Length && i < 4; i++)
                Sign(parent, $"Slogan_{i}", 45f + 90f * i, 12.3f, 4.75f, new[] { t.slogans[i] }, 4.6f, 0.42f, t.amber, p, framed: true); // in front of the ribs (12.5 m)
        }

        static void BuildGallery(Transform parent, Palette p)
        {
            const float y = 7.9f, h = 2.2f, bayDegrees = 12f;
            float bayWidth = 2f * wall * Mathf.Sin(bayDegrees * 0.5f * Mathf.Deg2Rad) - 0.12f;
            float r = Flush(bayWidth * 0.5f) - 0.1f;
            for (int i = 0; i < 6; i++)
            {
                float b = -30f + bayDegrees * i;
                var bay = AtWall(parent, $"Bay_{i}", b, 0f, r, y);
                Sign(bay, quad, i % 2 == 0 ? p.galleryA : p.galleryB, new Vector2(bayWidth, h));
                Box(AtWall(parent, $"Sill_{i}", b, 0f, r - 0.1f, y - h * 0.5f - 0.12f), new Vector3(bayWidth + 0.2f, 0.25f, 0.55f), p.steel);
                Box(AtWall(parent, $"Head_{i}", b, 0f, r - 0.1f, y + h * 0.5f + 0.12f), new Vector3(bayWidth + 0.2f, 0.25f, 0.55f), p.steel);
            }
            for (int i = 0; i <= 6; i++)
                Box(AtWall(parent, $"Mullion_{i}", -36f + bayDegrees * i, 0f, r - 0.05f, y), new Vector3(0.3f, h + 0.5f, 0.45f), p.steel);
            Sign(parent, "GalleryLabel", 0f, 12.6f, y + h * 0.5f + 0.65f, new[] { p.t.galleryLabel }, 5f, 0.5f, p.t.amber, p, framed: true);
        }

        // ---------------------------------------------------------------- doors and the Settlement Counter (low zone: flush)

        static void BuildDoor(Transform parent, float bearing, string label, Color labelColor, Material lamp, Palette p)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                var leaf = AtWall(parent, side < 0 ? "LeafLeft" : "LeafRight", bearing, side * 0.65f, 12.975f, 1.4f);
                Sign(leaf, quad, p.door, new Vector2(1.3f, 2.8f));
                Box(AtWall(parent, side < 0 ? "PostLeft" : "PostRight", bearing, side * 1.45f, 12.975f, 1.425f), new Vector3(0.3f, 2.85f, 0.05f), p.dangerPost);
            }
            ArcStrip(parent, "Header", bearing, 3.2f, 3.025f, 0.35f, 0.08f, LowClearRadius, p.steel);
            Box(AtWall(parent, "Lamp", bearing, 0f, 12.975f, 2.7f), new Vector3(0.5f, 0.1f, 0.05f), lamp);
            Sign(parent, "Label", bearing, RailRadius - 0.07f, CatwalkY + 0.55f, new[] { label }, 2.6f, 0.45f, labelColor, p, framed: true);
        }

        static void BuildSettlement(Transform parent, float bearing, Palette p)
        {
            ArcStrip(parent, "Backdrop", bearing, 3.9f, 1.45f, 2.2f, 0.03f, 12.975f, p.steel);
            for (int side = -1; side <= 1; side += 2)
            {
                var window = AtWall(parent, side < 0 ? "TellerLeft" : "TellerRight", bearing, side * 1.25f, 12.965f, 1.6f);
                Sign(window, quad, p.booth, new Vector2(1.0f, 1.0f));
            }
            ArcStrip(parent, "Counter", bearing, 3.9f, 1.0f, 0.08f, 0.07f, LowClearRadius, p.steel);
            ArcStrip(parent, "Lintel", bearing, 3.9f, 2.55f, 0.1f, 0.07f, LowClearRadius, p.amberPaint);
            Sign(parent, "Label", bearing, RailRadius - 0.07f, CatwalkY + 0.55f, new[] { p.t.settlementLabel }, 3.8f, 0.45f, p.t.amber, p, framed: true);

            // Open for business: a lit OPEN sign between the windows (above the wall marker), and a lit counter edge.
            FlatSign(parent, "OpenSign", bearing, 0f, 2.3f, new[] { p.t.settlementOpenLabel }, 1.3f, 0.4f, p.t.confirm, p, framed: false);
            ArcStrip(parent, "CounterLight", bearing, 3.9f, 1.1f, 0.04f, 0.02f, LowClearRadius, p.lampAmber);
        }

        // ---------------------------------------------------------------- compass (N/E/S/W markers on the walls)

        /// <summary>
        /// A lit letter high on each cardinal wall, centred on the cardinal bearing, so the player can tell which wall they face
        /// by looking up (HCD placement, 2026-10-30: keeps the eye-level wall clear for hazards). Bearings: 0 = N (+Z), 90 = E (+X), 180 = S, 270 = W.
        /// </summary>
        const float CompassY = 11f, CompassRadius = 12.9f;

        static void BuildCompass(Transform parent, Palette p)
        {
            string[] letters = { "N", "E", "S", "W" };
            for (int i = 0; i < 4; i++)
                FlatSign(parent, letters[i], 90f * i, 0f, CompassY, new[] { letters[i] }, 1.8f, 1.5f, p.t.amber, p, framed: true, radius: CompassRadius);
        }

        // ---------------------------------------------------------------- surveillance

        static Transform[] BuildSurveillance(Transform parent, Palette p)
        {
            for (int i = 0; i < 4; i++)
            {
                float b = 45f + 90f * i;
                var mount = AtWall(parent, $"Camera_{i}", b, 0f, wall - 0.05f, 6.1f);
                Box(Child(mount, "Plate", Vector3.zero), new Vector3(0.22f, 0.22f, 0.1f), p.steel);
                Box(Child(mount, "Arm", new Vector3(0f, 0f, 0.25f)), new Vector3(0.08f, 0.08f, 0.5f), p.steel);
                var pivot = Child(mount, "Pivot", new Vector3(0f, 0f, 0.5f));
                pivot.gameObject.isStatic = false;
                Box(Child(pivot, "Head", new Vector3(0f, 0f, 0.15f)), new Vector3(0.24f, 0.24f, 0.5f), p.steel).isStatic = false;
                var lens = Part(pivot, "Lens", cylinder, p.glassDark);
                lens.isStatic = false;
                lens.transform.localPosition = new Vector3(0f, 0f, 0.41f);
                lens.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                lens.transform.localScale = new Vector3(0.16f, 0.02f, 0.16f);
                // Red recording light: a sphere on the front face beside the lens, so it turns with the head toward the player.
                var tally = Part(pivot, "Tally", sphere, p.tally);
                tally.isStatic = false;
                tally.transform.localPosition = new Vector3(0.085f, 0.085f, 0.42f);
                tally.transform.localScale = Vector3.one * 0.1f;
                var cam = mount.gameObject.AddComponent<SurveillanceCamera>();
                cam.head = pivot;
                cam.tally = tally.GetComponent<Renderer>();
                mount.gameObject.isStatic = false;
            }

            var speakers = new List<Transform>();
            foreach (float b in new[] { 67.5f, 157.5f, 202.5f, 292.5f })
            {
                var mount = AtWall(parent, $"Speaker_{b:0}", b, 0f, wall - 0.05f, 5.6f);
                Box(Child(mount, "Plate", Vector3.zero), new Vector3(0.4f, 0.3f, 0.1f), p.steel);
                var horn = Part(mount, "Horn", cylinder, p.steel);
                horn.transform.localPosition = new Vector3(0f, -0.05f, 0.22f);
                horn.transform.localRotation = Quaternion.Euler(115f, 0f, 0f);
                horn.transform.localScale = new Vector3(0.42f, 0.17f, 0.42f);
                var mouth = Part(mount, "Mouth", cylinder, p.glassDark);
                mouth.transform.localPosition = new Vector3(0f, -0.12f, 0.37f);
                mouth.transform.localRotation = Quaternion.Euler(115f, 0f, 0f);
                mouth.transform.localScale = new Vector3(0.36f, 0.01f, 0.36f);
                speakers.Add(mount);
            }
            return speakers.ToArray();
        }

        // ---------------------------------------------------------------- lighting and atmosphere

        static void BuildLighting(Transform parent, Palette p, Vector3? chest)
        {
            var t = p.t;
            // Truss ring with suspension rods: the stage rig the spots hang from.
            const int trussSegments = 24;
            float chord = 2f * TrussRadius * Mathf.Sin(180f / trussSegments * Mathf.Deg2Rad) + 0.02f;
            for (int i = 0; i < trussSegments; i++)
                Box(AtWall(parent, $"Truss_{i:00}", 360f / trussSegments * (i + 0.5f), 0f, TrussRadius * Mathf.Cos(180f / trussSegments * Mathf.Deg2Rad), TrussY),
                    new Vector3(chord, 0.45f, 0.45f), p.truss);
            float ceiling = 12.6f;
            for (int i = 0; i < 6; i++)
            {
                float rodLength = ceiling - (TrussY + 0.225f);
                Box(AtWall(parent, $"Rod_{i}", 60f * i, 0f, TrussRadius, TrussY + 0.225f + rodLength * 0.5f), new Vector3(0.05f, rodLength, 0.05f), p.steel);
            }

            Spot(parent, "HeroSpot", new Vector3(0f, 11.6f, 0f), Vector3.zero, 75f, 18f, t.heroLightIntensity, t.keyLightColor, t.heroShadows, p);
            for (int i = 0; i < 4; i++)
            {
                var dir = HazardEntryPicker.DirectionFromBearing(45f + 90f * i);
                Spot(parent, $"KeySpot_{i}", dir * TrussRadius + Vector3.up * (TrussY - 0.4f), dir * 6.5f, t.keySpotAngle, 22f,
                    t.keyLightIntensity, t.keyLightColor, false, p);
            }
            if (chest.HasValue)
                Spot(parent, "SettlementSpot", chest.Value + Vector3.up * (TrussY - 0.4f), chest.Value, 32f, 14f,
                    t.settlementLightIntensity, t.amber, false, p);
        }

        static void Spot(Transform parent, string name, Vector3 position, Vector3 aim, float angle, float range, float intensity, Color color,
            bool shadows, Palette p)
        {
            var dir = (aim - position).normalized;
            var rotation = Quaternion.LookRotation(dir, Mathf.Abs(dir.y) > 0.99f ? Vector3.forward : Vector3.up);
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(position + dir * 0.05f, rotation);
            var light = go.AddComponent<Light>();
            light.type = LightType.Spot;
            light.spotAngle = angle;
            light.innerSpotAngle = angle * 0.55f;
            light.range = range;
            light.intensity = intensity;
            light.color = color;
            light.shadows = shadows ? LightShadows.Soft : LightShadows.None;
            light.lightmapBakeType = LightmapBakeType.Realtime;

            var can = Part(parent, name + "_Fixture", cylinder, p.steel);
            can.transform.SetPositionAndRotation(position - dir * 0.22f, rotation * Quaternion.Euler(90f, 0f, 0f));
            can.transform.localScale = new Vector3(0.35f, 0.22f, 0.35f);
            var lens = Part(parent, name + "_Lens", cylinder, p.lens);
            lens.transform.SetPositionAndRotation(position, rotation * Quaternion.Euler(90f, 0f, 0f));
            lens.transform.localScale = new Vector3(0.3f, 0.01f, 0.3f);
        }

        static void BuildAtmosphere(GameObject root, Palette p, Transform[] speakers)
        {
            var t = p.t;
            RenderSettings.fog = t.fog;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = t.fogColor;
            RenderSettings.fogStartDistance = t.fogStart;
            RenderSettings.fogEndDistance = t.fogEnd;

            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(PostProfilePath);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, PostProfilePath);
            }
            var bloom = Override<Bloom>(profile);
            bloom.threshold.Override(t.bloomThreshold);
            bloom.intensity.Override(t.bloomIntensity);
            bloom.scatter.Override(0.65f);
            var vignette = Override<Vignette>(profile);
            vignette.intensity.Override(t.vignette);
            vignette.smoothness.Override(0.45f);
            EditorUtility.SetDirty(profile);

            var post = new GameObject("PostProcessing");
            post.transform.SetParent(root.transform, false);
            var volume = post.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.sharedProfile = profile;
            volume.enabled = t.postProcessing;

            var cameraGo = GameObject.Find("PlayerCamera");
            var data = cameraGo != null ? cameraGo.GetComponent<UniversalAdditionalCameraData>() : null;
            if (data != null)
            {
                Undo.RecordObject(data, "Environment post-processing");
                data.renderPostProcessing = t.postProcessing;
            }
            else Debug.LogWarning("[Environment] PlayerCamera with UniversalAdditionalCameraData not found; post-processing not enabled.");

            var audio = new GameObject("Audio");
            audio.transform.SetParent(root.transform, false);
            var ambience = audio.AddComponent<EnvironmentAmbience>();
            ambience.ambienceVolume = t.ambienceVolume;
            ambience.paVolume = t.paVolume;
            ambience.paIntervalSeconds = t.paIntervalSeconds;
            ambience.startCueVolume = t.startCueVolume;
            ambience.paSpeakers = speakers;
        }

        static T Override<T>(VolumeProfile profile) where T : VolumeComponent
        {
            if (profile.TryGet(out T component)) return component;
            component = profile.Add<T>();
            component.name = typeof(T).Name;
            AssetDatabase.AddObjectToAsset(component, profile);
            return component;
        }

        // ---------------------------------------------------------------- character

        /// <summary>Same wiring as the Movement Lab (MovementLabCharacterWiring), plus <see cref="StagingCharacterBinding"/>.</summary>
        static void WireCharacter(EnvironmentTuning t)
        {
            var motor = Object.FindFirstObjectByType<FirstPersonPlayerMotor>();
            var restart = Object.FindFirstObjectByType<RestartController>();
            var library = AssetDatabase.LoadAssetAtPath<CharacterVariationLibrary>(LibraryPath);
            if (motor == null || library == null)
            {
                Debug.LogError("[Environment] Player motor or character library missing; character not wired.");
                return;
            }
            var rig = Object.FindFirstObjectByType<PlayerCharacterRig>();
            if (rig == null)
            {
                rig = new GameObject("PlayerCharacterRig").AddComponent<PlayerCharacterRig>();
                Undo.RegisterCreatedObjectUndo(rig.gameObject, "Wire character");
            }
            Undo.RecordObject(rig, "Wire character");
            rig.motor = motor;
            rig.restart = restart;
            rig.library = library;
            int outfit = t.outfitId;
            if (System.Array.IndexOf(library.approvedIds, outfit) < 0)
            {
                Debug.LogError($"[Environment] Outfit CV{outfit:00} is not approved; using CV{library.approvedIds[0]:00}.");
                outfit = library.approvedIds[0];
            }
            rig.startOutfitId = outfit;
            rig.startView = PlayerCharacterRig.InspectionView.Off;
            rig.showOverlay = false;

            var binding = rig.GetComponent<StagingCharacterBinding>();
            if (binding == null) binding = Undo.AddComponent<StagingCharacterBinding>(rig.gameObject);
            binding.rig = rig;
            binding.restart = restart;
        }

        // ---------------------------------------------------------------- validation

        /// <summary>
        /// Every mesh vertex of the environment between floor paint height and <see cref="LowZoneTop"/> must be at least
        /// <see cref="LowClearRadius"/> from the arena centre (floor-level paint and the copied DV-02 anchors excepted:
        /// the anchors keep the production arena's own positions). Returns one line per offending object.
        /// </summary>
        public static List<string> ValidateClearance(GameObject root)
        {
            var problems = new List<string>();
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null || mf.name.StartsWith("Bollard_") || mf.name.StartsWith("Plaque_")) continue;
                float closest = float.MaxValue;
                foreach (var v in mf.sharedMesh.vertices)
                {
                    var w = mf.transform.TransformPoint(v);
                    if (w.y <= 0.02f || w.y >= LowZoneTop) continue;
                    closest = Mathf.Min(closest, new Vector2(w.x, w.z).magnitude);
                }
                if (closest < LowClearRadius - 0.002f) problems.Add($"{PathOf(mf.transform)} reaches {closest:0.000} m from the centre below {LowZoneTop} m.");
            }
            return problems;
        }

        static string PathOf(Transform t) => t.parent == null ? t.name : PathOf(t.parent) + "/" + t.name;

        // ---------------------------------------------------------------- materials

        static Palette CreatePalette(EnvironmentTuning t)
        {
            var p = new Palette { t = t };
            var concrete = t.concrete;
            p.wall = Mat("Env_WallConcrete", Color.white, EnvironmentArt.WallConcrete(concrete), new Vector2(0.25f, 0.25f), 0.05f);
            p.floor = Mat("Env_FloorConcrete", Color.white, EnvironmentArt.FloorConcrete(concrete), new Vector2(0.25f, 0.25f), 0.15f);
            p.ceiling = Mat("Env_Ceiling", t.charcoal, null, Vector2.one, 0f);
            var steel = EnvironmentArt.Steel(t.charcoal);
            p.steel = Mat("Env_Steel", Color.white, steel, Vector2.one, 0.3f);
            p.plaque = Mat("Env_Plaque", new Color(0.78f, 0.76f, 0.70f), null, Vector2.one, 0.1f);
            p.grating = Mat("Env_Grating", Color.white, EnvironmentArt.Grating(t.charcoal), new Vector2(6f, 4f), 0.3f, clip: true, twoSided: true);
            p.truss = Mat("Env_Truss", Color.white, EnvironmentArt.Truss(t.charcoal), new Vector2(4f, 1f), 0.3f, clip: true, twoSided: true);
            var stripes = EnvironmentArt.DangerStripes(t.danger, t.charcoal);
            p.danger = Mat("Env_DangerStripes", Color.white, stripes, Vector2.one, 0.1f);
            p.dangerPost = Mat("Env_DangerPost", Color.white, stripes, new Vector2(1f, 9f), 0.1f);
            p.line = Mat("Env_FloorLine", new Color(0.50f, 0.48f, 0.43f), null, Vector2.one, 0.1f);
            p.amberPaint = Mat("Env_AmberPaint", t.amber, null, Vector2.one, 0.1f);
            p.bollard = Mat("Env_Bollard", Color.white, EnvironmentArt.BollardBands(t.danger, t.charcoal), Vector2.one, 0.2f);
            p.door = Mat("Env_Door", Color.white, EnvironmentArt.Door(t.charcoal, t.danger), Vector2.one, 0.3f);
            p.emblem = Mat("Env_HouseEmblem", Color.white, EnvironmentArt.Emblem(t.amber), Vector2.one, 0.1f, clip: true);
            p.booth = Emissive("Env_BoothWindow", EnvironmentArt.Booth(t.amber), Color.white * t.windowEmission, Vector2.one, Vector2.zero);
            var gallery = EnvironmentArt.Gallery(t.amber);
            p.galleryA = Emissive("Env_GalleryA", gallery, Color.white * t.windowEmission, new Vector2(0.5f, 1f), Vector2.zero);
            p.galleryB = Emissive("Env_GalleryB", gallery, Color.white * t.windowEmission, new Vector2(0.5f, 1f), new Vector2(0.5f, 0f));
            p.lampDanger = Emissive("Env_LampDanger", null, t.danger * t.lampEmission, Vector2.one, Vector2.zero);
            p.lampConfirm = Emissive("Env_LampConfirm", null, t.confirm * t.lampEmission, Vector2.one, Vector2.zero);
            p.lampAmber = Emissive("Env_LampAmber", null, t.amber * t.windowEmission, Vector2.one, Vector2.zero);
            p.tally = Emissive("Env_CameraTally", null, t.tallyColor * t.tallyEmission, Vector2.one, Vector2.zero);
            p.lens = Emissive("Env_FixtureLens", null, t.keyLightColor * t.fixtureEmission, Vector2.one, Vector2.zero);
            p.glassDark = Mat("Env_GlassDark", new Color(0.02f, 0.02f, 0.025f), null, Vector2.one, 0.85f);
            return p;
        }

        /// <summary>URP Lit, matte by default, no environment reflections (there is no reflection probe). Re-derived on every build.</summary>
        static Material Mat(string name, Color color, Texture2D texture, Vector2 tiling, float smoothness, bool clip = false, bool twoSided = false)
        {
            string path = $"{MaterialDir}/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = name };
                AssetDatabase.CreateAsset(m, path);
            }
            m.SetColor("_BaseColor", color);
            m.SetTexture("_BaseMap", texture);
            m.SetTextureScale("_BaseMap", tiling);
            m.SetTextureOffset("_BaseMap", Vector2.zero);
            m.SetFloat("_Smoothness", smoothness);
            m.SetFloat("_Metallic", 0f);
            m.SetFloat("_EnvironmentReflections", 0f);
            m.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            m.SetFloat("_AlphaClip", clip ? 1f : 0f);
            m.SetFloat("_Cutoff", 0.5f);
            if (clip) m.EnableKeyword("_ALPHATEST_ON"); else m.DisableKeyword("_ALPHATEST_ON");
            m.renderQueue = clip ? (int)RenderQueue.AlphaTest : -1;
            m.SetFloat("_Cull", twoSided ? 0f : 2f);
            m.SetColor("_EmissionColor", Color.black);
            m.DisableKeyword("_EMISSION");
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
            EditorUtility.SetDirty(m);
            return m;
        }

        /// <summary>
        /// Self-lit surface on URP Unlit: <paramref name="mask"/> (or flat white) times an HDR colour, so bloom picks it up and the
        /// lighting cannot darken it. Unlit needs no _EMISSION keyword: URP's material postprocessor dropped that keyword from
        /// newly created Lit materials when they were saved, leaving every sign black on a first build.
        /// </summary>
        static Material Emissive(string name, Texture2D mask, Color hdrColor, Vector2 tiling, Vector2 offset)
        {
            string path = $"{MaterialDir}/{name}.mat";
            var shader = Shader.Find("Universal Render Pipeline/Unlit");
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(shader) { name = name };
                AssetDatabase.CreateAsset(m, path);
            }
            else if (m.shader != shader) m.shader = shader;
            m.SetColor("_BaseColor", hdrColor);
            m.SetTexture("_BaseMap", mask);
            m.SetTextureScale("_BaseMap", tiling);
            m.SetTextureOffset("_BaseMap", offset);
            EditorUtility.SetDirty(m);
            return m;
        }

        // ---------------------------------------------------------------- placement helpers

        static float Bearing(Vector3 p) => Mathf.Repeat(Mathf.Atan2(p.x, p.z) * Mathf.Rad2Deg, 360f);

        /// <summary>Largest distance from the centre at which a flat piece of this half-width stays in front of the wall.</summary>
        static float Flush(float halfWidth) => Mathf.Sqrt(wall * wall - halfWidth * halfWidth) - 0.01f;

        /// <summary>
        /// A transform on the wall at <paramref name="bearing"/> (0 = north/+Z, 90 = east/+X), moved <paramref name="lateral"/> metres
        /// along the wall, <paramref name="radius"/> from the centre at height <paramref name="y"/>. Local +Z faces the arena centre.
        /// </summary>
        static Transform AtWall(Transform parent, string name, float bearing, float lateral, float radius, float y)
        {
            float b = bearing + lateral / wall * Mathf.Rad2Deg;
            var dir = HazardEntryPicker.DirectionFromBearing(b);
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(dir * radius + Vector3.up * y, Quaternion.LookRotation(-dir, Vector3.up));
            go.isStatic = true;
            return go.transform;
        }

        /// <summary>A flat strip that follows the wall curve: pieces of at most 1 m, front face at <paramref name="frontRadius"/>.</summary>
        static void ArcStrip(Transform parent, string name, float bearing, float width, float y, float height, float depth, float frontRadius, Material m)
        {
            int pieces = Mathf.CeilToInt(width);
            float piece = width / pieces;
            for (int i = 0; i < pieces; i++)
                Box(AtWall(parent, $"{name}_{i}", bearing, -width * 0.5f + piece * (i + 0.5f), frontRadius + depth * 0.5f, y),
                    new Vector3(piece + 0.01f, height, depth), m);
        }

        /// <summary>A dot-matrix sign facing the centre, sized to its text within maxWidth × maxHeight, optionally on a steel frame.</summary>
        static void Sign(Transform parent, string name, float bearing, float radius, float y, IList<string> lines, float maxWidth, float maxHeight,
            Color color, Palette p, bool framed)
        {
            var mask = EnvironmentArt.LedSign($"Env_Sign_{parent.name}_{name}", lines, out float aspect);
            var material = Emissive($"Env_Sign_{parent.name}_{name}", mask, color * p.t.ledEmission, Vector2.one, Vector2.zero);
            float h = maxHeight, w = h * aspect;
            if (w > maxWidth) { w = maxWidth; h = w / aspect; }
            radius = Mathf.Min(radius, Flush(w * 0.5f + 0.15f) - 0.15f);
            var anchor = AtWall(parent, name, bearing, 0f, radius, y);
            Sign(anchor, quad, material, new Vector2(w, h));
            if (framed) Box(Child(anchor, "Frame", new Vector3(0f, 0f, -0.08f)), new Vector3(w + 0.2f, h + 0.2f, 0.14f), p.steel);
        }

        /// <summary>
        /// A dot-matrix sign: by default flush with the wall for the low zone (never in front of <see cref="LowClearRadius"/>), shifted
        /// <paramref name="lateral"/> metres along the wall, optionally on a thin steel backing. Unlike <see cref="Sign"/> it never moves toward the centre.
        /// Pass <paramref name="radius"/> only for signs above the low zone (3 m).
        /// </summary>
        static void FlatSign(Transform parent, string name, float bearing, float lateral, float y, IList<string> lines, float maxWidth, float maxHeight,
            Color color, Palette p, bool framed, float radius = -1f)
        {
            var mask = EnvironmentArt.LedSign($"Env_Sign_{parent.name}_{name}", lines, out float aspect);
            var material = Emissive($"Env_Sign_{parent.name}_{name}", mask, color * p.t.ledEmission, Vector2.one, Vector2.zero);
            float h = maxHeight, w = h * aspect;
            if (w > maxWidth) { w = maxWidth; h = w / aspect; }
            var anchor = AtWall(parent, name, bearing, lateral, radius > 0f ? radius : LowClearRadius + 0.005f, y);
            Sign(anchor, quad, material, new Vector2(w, h));
            if (framed) Box(Child(anchor, "Frame", new Vector3(0f, 0f, -0.02f)), new Vector3(w + 0.16f, h + 0.16f, 0.03f), p.steel);
        }

        /// <summary>A quad facing the arena centre under a wall anchor.</summary>
        static void Sign(Transform anchor, Mesh mesh, Material material, Vector2 size)
        {
            var go = Part(anchor, "Face", mesh, material);
            go.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            go.transform.localScale = new Vector3(size.x, size.y, 1f);
        }

        static Transform Group(GameObject root, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root.transform, false);
            go.isStatic = true;
            return go.transform;
        }

        static Transform Child(Transform parent, string name, Vector3 localPosition)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPosition;
            go.isStatic = parent.gameObject.isStatic;
            return go.transform;
        }

        static GameObject Box(Transform at, Vector3 size, Material m)
        {
            var go = at.gameObject;
            go.AddComponent<MeshFilter>().sharedMesh = cube;
            AddRenderer(go, m);
            go.transform.localScale = size;
            return go;
        }

        static GameObject Part(Transform parent, string name, Mesh mesh, Material m)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.isStatic = parent.gameObject.isStatic;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            AddRenderer(go, m);
            return go;
        }

        static void MeshPart(Transform parent, string name, Mesh mesh, Material m, Vector3 position)
        {
            var go = Part(parent, name, mesh, m);
            go.transform.position = position;
        }

        /// <summary>Decoration casts no shadows (only the hero spot casts, so the character grounds itself on the floor).</summary>
        static void AddRenderer(GameObject go, Material m)
        {
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = m;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = true;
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
    }
}
