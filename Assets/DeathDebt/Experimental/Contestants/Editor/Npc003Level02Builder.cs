using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using DeathDebt.Experimental.CourseKit;
using DeathDebt.Experimental.StudioArena.Audience;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants.Editor
{
    /// <summary>
    /// TNC-NPC-003 authoring (menu Death Debt ▸ TNC-NPC-003). What each command preserves, replaces or regenerates (DR-06):
    /// <list type="bullet">
    /// <item><b>Create Missing Module Prefabs</b> — creates only module prefabs that do not exist. Existing prefabs (HCD edits) are never touched.</item>
    /// <item><b>Regenerate Module Prefab (overwrite)</b> — the only command that replaces prefab content; it asks first.</item>
    /// <item><b>Rebuild Level 02 In Scene</b> — REPLACES the scene's Level 02 root (module instances in the config's order, start pad,
    /// audience stands, backdrop) and REGENERATES the level asset's generated sections (placed cannons labelled "L02 …", the phase waves,
    /// the final-area marker). Preserved: every prefab, the config asset, the level asset's rules/economy/damage tuning, ART03.
    /// Edit modules in their prefabs, not on the scene instances (instance edits are lost by a rebuild).</item>
    /// <item><b>Validate Level 02</b> — read-only report (hazard groups 1/2/2/3/3, routes, sockets, pacing = 120 s, final area).</item>
    /// <item><b>Launch ▸ …</b> — writes only the config's launch mode (Full Path for playtests).</item>
    /// </list>
    /// Refuses any scene but the experiment scene (ART03 protection).
    /// </summary>
    public static partial class Npc003Level02Builder
    {
        public const string Root = "Assets/DeathDebt/Experimental/Contestants/Level02";
        public const string ModulesDir = Root + "/Modules";
        public const string MaterialsDir = Root + "/Materials";
        public const string ConfigPath = Root + "/NPC003_Level02Config.asset";
        public const string LevelAssetPath = Root + "/NPC003_L02_ModularSurvival.asset";
        const string SourceLevelPath = "Assets/DeathDebt/Levels/G4/G4_MG1_Survival.asset";
        const string CubeHazard = "Assets/DeathDebt/Settings/CannonHazards/CannonCubeHazard.asset";
        const string HalfMoonHazard = "Assets/DeathDebt/Settings/CannonHazards/CannonHalfMoonHazard.asset";
        const string ConeHazard = "Assets/DeathDebt/Settings/CannonHazards/CannonConeHazard.asset";
        const string Kit = "Assets/DeathDebt/Experimental/CourseKit/Prefabs/";
        const string SpectatorController = "Assets/DeathDebt/Experimental/StudioArena/AudienceArena/Animation/Audience_Spectator.controller";
        const string CharactersDir = "Assets/DeathDebt/Synty - Prototype/PolygonGeneric/Prefabs/Characters/";
        public const string LevelRootName = "NPC003_Level02";
        public const float W = 18f; // bay width (m) — sized for 20 contestants + 8.6 m sweeper arms (HCD scale directive)

        /// <summary>
        /// TNC-NPC-005: one buildable modular course (the NPC-003 Level 02 is the first; the NPC-005 Stage 02 track the second).
        /// Every course uses the same generators style, prefab folder, config type, level-asset generation and validation.
        /// </summary>
        public class CourseSpec
        {
            public string courseId;          // Level02Controller.courseId (L02, S2, ...)
            public string configPath;        // Level02Config asset
            public string levelAssetPath;    // generated DeathDebtLevelDefinition
            public string rootName;          // scene root of the course
            public string hostName;          // null = the controller sits on the director object (L02); else a child object of that name
            public string levelIdSeed, levelDisplayName;
            public string startPadFile;
            public (string file, Func<GameObject> build)[] generators;
            public string[] sequenceFiles;   // default sequence (EnsureConfig only)
            public float[] sequenceSeconds;
            public Vector3 origin;
            public string expectedHazardDistribution; // validator hint ("" = no check)
            public string[] sweeperFiles = new string[0], dispenserFiles = new string[0];
            public string[] sweeperPrefabs => sweeperFiles.Select(f => $"{ModulesDir}/{f}.prefab").ToArray();
            public string[] dispenserPrefabs => dispenserFiles.Select(f => $"{ModulesDir}/{f}.prefab").ToArray();
            /// <summary>Optional per-course post-processing after the hazard geometry (e.g. a tumble assist range).</summary>
            public Func<string> postProcess;
            /// <summary>Preserved course (NPC-004 baseline copies): no generation, no hazard geometry pass, no re-dressing.</summary>
            public bool preserved;
        }

        public static readonly CourseSpec L02Spec = new CourseSpec
        {
            courseId = "L02", configPath = ConfigPath, levelAssetPath = LevelAssetPath, rootName = LevelRootName, hostName = null,
            levelIdSeed = "NPC003-L02", levelDisplayName = "Level 2: Modular Survival", startPadFile = "L02_StartPad",
            generators = new (string, Func<GameObject>)[]
            {
                ("L02_StartPad", BuildStartPad),
                ("L02_M01_CannonLane", BuildM01),
                ("L02_M02_SweeperHub", BuildM02),
                ("L02_M03_PlatformGap", BuildM03),
                ("L02_M04_TumbleRamp", BuildM04),
                ("L02_M05_DoorGauntlet", BuildM05),
            },
            sequenceFiles = new[] { "L02_M01_CannonLane", "L02_M02_SweeperHub", "L02_M03_PlatformGap", "L02_M04_TumbleRamp", "L02_M05_DoorGauntlet" },
            sequenceSeconds = new[] { 20f, 24f, 26f, 26f, 24f },
            origin = new Vector3(250f, 0f, 0f),
            expectedHazardDistribution = "1/2/2/3/3",
            sweeperFiles = new[] { "L02_M02_SweeperHub", "L02_M05_DoorGauntlet" },
            dispenserFiles = new[] { "L02_M04_TumbleRamp" },
        };

        /// <summary>The course's hazard geometry pass (L02: the original NPC-004 call, unchanged).</summary>
        static string HazardGeometry(CourseSpec spec) =>
            spec == L02Spec ? Npc004Builder.ApplyHazardGeometry()
                            : Npc004Builder.ApplyHazardGeometry(spec.configPath, spec.sweeperPrefabs, spec.dispenserPrefabs) + (spec.postProcess != null ? spec.postProcess() : "");

        // ===================================================================================== menus

        [MenuItem("Death Debt/TNC-NPC-003/Create Missing Module Prefabs")]
        public static void CreateMissingMenu() => Debug.Log(CreateMissingPrefabs(false));

        [MenuItem("Death Debt/TNC-NPC-003/Regenerate ALL Module Prefabs (overwrite)…")]
        public static void RegenerateMenu()
        {
            if (!EditorUtility.DisplayDialog("Regenerate module prefabs", "This OVERWRITES all Level 02 module prefabs with the generated defaults. Prefab edits are lost.", "Overwrite", "Cancel")) return;
            Debug.Log(CreateMissingPrefabs(true));
        }

        [MenuItem("Death Debt/TNC-NPC-003/Rebuild Level 02 In Scene")]
        public static void RebuildMenu() => Debug.Log(Rebuild(save: true));

        [MenuItem("Death Debt/TNC-NPC-003/Validate Level 02")]
        public static void ValidateMenu() => Debug.Log(Validate());

        [MenuItem("Death Debt/TNC-NPC-003/Launch ▸ Full Path (ART03 → Level 02)")]
        public static void LaunchFull() => SetLaunch(L02LaunchMode.FullPath, null);
        [MenuItem("Death Debt/TNC-NPC-003/Launch ▸ Level 02 Only")]
        public static void LaunchL02() => SetLaunch(L02LaunchMode.Level02Only, null);
        [MenuItem("Death Debt/TNC-NPC-003/Launch ▸ Single Module ▸ L02-M01 Cannon Lane")] public static void LaunchM1() => SetLaunch(L02LaunchMode.SingleModule, "L02-M01");
        [MenuItem("Death Debt/TNC-NPC-003/Launch ▸ Single Module ▸ L02-M02 Sweeper Hub")] public static void LaunchM2() => SetLaunch(L02LaunchMode.SingleModule, "L02-M02");
        [MenuItem("Death Debt/TNC-NPC-003/Launch ▸ Single Module ▸ L02-M03 Platform Gap")] public static void LaunchM3() => SetLaunch(L02LaunchMode.SingleModule, "L02-M03");
        [MenuItem("Death Debt/TNC-NPC-003/Launch ▸ Single Module ▸ L02-M04 Tumble Ramp")] public static void LaunchM4() => SetLaunch(L02LaunchMode.SingleModule, "L02-M04");
        [MenuItem("Death Debt/TNC-NPC-003/Launch ▸ Single Module ▸ L02-M05 Door Gauntlet")] public static void LaunchM5() => SetLaunch(L02LaunchMode.SingleModule, "L02-M05");
        [MenuItem("Death Debt/TNC-NPC-003/Toggle Level 02 (CP3 baseline when off)")]
        public static void ToggleL02()
        {
            var cfg = AssetDatabase.LoadAssetAtPath<Level02Config>(ConfigPath);
            if (cfg == null) return;
            cfg.enableLevel02 = !cfg.enableLevel02;
            EditorUtility.SetDirty(cfg);
            AssetDatabase.SaveAssetIfDirty(cfg);
            Debug.Log($"[NPC003] Enable Level 02 = {cfg.enableLevel02} (applies at the next Play).");
        }

        public static string SetLaunch(L02LaunchMode mode, string module)
        {
            var cfg = AssetDatabase.LoadAssetAtPath<Level02Config>(ConfigPath);
            if (cfg == null) return "no config";
            cfg.launchMode = mode;
            if (module != null) cfg.singleModuleId = module;
            EditorUtility.SetDirty(cfg);
            AssetDatabase.SaveAssetIfDirty(cfg);
            string s = $"[NPC003] Launch mode = {mode}{(module != null ? " " + module : "")} (applies at the next Play). Set Full Path again for a playtest.";
            Debug.Log(s);
            return s;
        }

        // ===================================================================================== materials

        static readonly Dictionary<string, Material> mats = new Dictionary<string, Material>();

        static Material Mat(string name, Color c, float smooth = 0.25f)
        {
            if (mats.TryGetValue(name, out var m) && m != null) return m;
            string path = $"{MaterialsDir}/L02_{name}.mat";
            m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                EnsureFolder(MaterialsDir);
                m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                m.SetColor("_BaseColor", c);
                m.SetFloat("_Smoothness", smooth);
                AssetDatabase.CreateAsset(m, path);
            }
            mats[name] = m;
            return m;
        }

        static Material Pink => Mat("Pink", new Color(0.98f, 0.36f, 0.72f));
        static Material Purple => Mat("Purple", new Color(0.52f, 0.30f, 0.86f));
        static Material DeepPurple => Mat("DeepPurple", new Color(0.27f, 0.13f, 0.48f));
        static Material Yellow => Mat("Yellow", new Color(1f, 0.82f, 0.18f));
        static Material Orange => Mat("Orange", new Color(1f, 0.58f, 0.2f));
        static Material Blue => Mat("Blue", new Color(0.22f, 0.62f, 1f));
        static Material Red => Mat("Red", new Color(0.95f, 0.18f, 0.32f));
        static Material White => Mat("White", new Color(0.97f, 0.95f, 0.98f));
        static Material Magenta => Mat("Magenta", new Color(0.86f, 0.12f, 0.62f));
        static Material AbyssMat => Mat("Abyss", new Color(0.16f, 0.06f, 0.26f), 0f);
        static Material Hazard => Mat("HazardStripe", new Color(0.12f, 0.1f, 0.12f));

        // ===================================================================================== geometry helpers

        static GameObject Box(Transform parent, string name, Vector3 center, Vector3 size, Material m, bool collider = true, Quaternion? rot = null)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = center;
            go.transform.localRotation = rot ?? Quaternion.identity;
            go.transform.localScale = size;
            go.GetComponent<MeshRenderer>().sharedMaterial = m;
            if (!collider) UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
            return go;
        }

        static GameObject Cyl(Transform parent, string name, Vector3 center, float radius, float height, Material m, bool collider = true, Quaternion? rot = null)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = center;
            go.transform.localRotation = rot ?? Quaternion.identity;
            go.transform.localScale = new Vector3(radius * 2f, height * 0.5f, radius * 2f);
            go.GetComponent<MeshRenderer>().sharedMaterial = m;
            if (!collider) UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
            return go;
        }

        static GameObject Empty(Transform parent, string name, Vector3 pos)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            return go;
        }

        /// <summary>Checkerboard collapsible floor tiles (top at y), skipping cells where <paramref name="skip"/> is true.</summary>
        static void Tiles(Transform parent, string name, float x0, float x1, float z0, float z1, float y, float tile, Material a, Material b, Func<float, float, bool> skip = null)
        {
            var root = Empty(parent, name, Vector3.zero).transform;
            int nx = Mathf.Max(1, Mathf.RoundToInt((x1 - x0) / tile));
            int nz = Mathf.Max(1, Mathf.RoundToInt((z1 - z0) / tile));
            float tx = (x1 - x0) / nx, tz = (z1 - z0) / nz;
            for (int i = 0; i < nx; i++)
                for (int j = 0; j < nz; j++)
                {
                    float cx = x0 + tx * (i + 0.5f), cz = z0 + tz * (j + 0.5f);
                    if (skip != null && skip(cx, cz)) continue;
                    var t = Box(root, $"Tile_{i}_{j}", new Vector3(cx, y - 0.25f, cz), new Vector3(tx - 0.03f, 0.5f, tz - 0.03f), (i + j) % 2 == 0 ? a : b);
                    t.AddComponent<L02CollapseFloor>();
                }
        }

        /// <summary>Side barriers: a 1.1 m visible wall with a yellow cap and an invisible 3.6 m panel (keeps bodies on the course), between z0 and z1.</summary>
        static void SideWall(Transform parent, float side, float z0, float z1, float y0 = 0f, float y1 = 0f)
        {
            if (z1 - z0 < 0.05f) return;
            float x = side * (W * 0.5f + 0.25f);
            float len = z1 - z0, zc = (z0 + z1) * 0.5f;
            float slope = Mathf.Atan2(y1 - y0, len) * Mathf.Rad2Deg;
            var rot = Quaternion.Euler(-slope, 0f, 0f);
            float yc = (y0 + y1) * 0.5f;
            float l = Mathf.Sqrt(len * len + (y1 - y0) * (y1 - y0));
            Box(parent, "Wall", new Vector3(x, yc + 0.55f, zc), new Vector3(0.5f, 1.1f, l), Purple, true, rot);
            Box(parent, "WallCap", new Vector3(x, yc + 1.15f, zc), new Vector3(0.62f, 0.12f, l), Yellow, false, rot);
            var glass = Box(parent, "SafetyPanel (invisible)", new Vector3(x, yc + 2.35f, zc), new Vector3(0.3f, 2.5f, l), Purple, true, rot);
            UnityEngine.Object.DestroyImmediate(glass.GetComponent<MeshRenderer>());
            UnityEngine.Object.DestroyImmediate(glass.GetComponent<MeshFilter>());
            for (float z = z0 + 1f; z < z1 - 0.5f; z += 4f)
            {
                float yy = Mathf.Lerp(y0, y1, (z - z0) / len);
                Box(parent, "Post", new Vector3(x, yy + 2.0f, z), new Vector3(0.22f, 1.8f, 0.22f), Yellow, false);
                Box(parent, "Pennant", new Vector3(x, yy + 3.2f, z + 0.35f), new Vector3(0.05f, 0.6f, 0.7f), (Mathf.RoundToInt(z) / 4) % 2 == 0 ? Pink : Blue, false);
            }
        }

        /// <summary>The exit gate (sinks when the next phase starts) with its arch and a sign.</summary>
        static Transform Gate(Transform parent, float z, float y, string sign, Material color)
        {
            var g = Empty(parent, "ExitGate", new Vector3(0f, y, z)).transform;
            Box(g, "Barrier", new Vector3(0f, 1.7f, 0f), new Vector3(W, 3.4f, 0.5f), color);
            for (int i = -2; i <= 2; i++) Box(g, "Chevron", new Vector3(i * 3.2f, 1.7f, -0.28f), new Vector3(1.2f, 1.2f, 0.06f), Yellow, false, Quaternion.Euler(0f, 0f, 45f));
            var arch = Empty(parent, "GateArch", new Vector3(0f, y, z)).transform;
            Box(arch, "PillarL", new Vector3(-W * 0.5f - 0.9f, 2.8f, 0f), new Vector3(1.2f, 5.6f, 1.2f), DeepPurple, false);
            Box(arch, "PillarR", new Vector3(W * 0.5f + 0.9f, 2.8f, 0f), new Vector3(1.2f, 5.6f, 1.2f), DeepPurple, false);
            Box(arch, "Beam", new Vector3(0f, 5.9f, 0f), new Vector3(W + 3f, 1.0f, 1.2f), Magenta, false);
            for (int i = 0; i < 9; i++) Box(arch, "Bulb", new Vector3(-W * 0.5f + i * W / 8f, 5.35f, -0.62f), new Vector3(0.3f, 0.3f, 0.1f), Yellow, false);
            if (!string.IsNullOrEmpty(sign)) Text(arch, sign, new Vector3(0f, 5.9f, -0.65f), 0.16f, Color.white);
            return g;
        }

        static void Text(Transform parent, string text, Vector3 pos, float size, Color c)
        {
            var go = Empty(parent, "Sign: " + text, pos);
            var tm = go.AddComponent<TextMesh>();
            tm.text = text;
            tm.fontSize = 64;
            tm.characterSize = size;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.color = c;
            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            tm.font = font;
            go.GetComponent<MeshRenderer>().sharedMaterial = font.material;
        }

        /// <summary>A cannon tower in the side wall with its socket on the inner face (the barrel emerges into the bay).</summary>
        static L02CannonSocket Tower(Transform parent, string id, float side, float z, float y, string hazardPath, string group, float delay, float interval, int maxActive)
        {
            var hz = AssetDatabase.LoadAssetAtPath<HazardDefinition>(hazardPath);
            Box(parent, "Tower " + id, new Vector3(side * (W * 0.5f + 1.1f), y + 1.9f, z), new Vector3(1.8f, 3.8f, 2.6f), hz != null && hz.kind == HazardKind.Cone ? Blue : hz != null && hz.kind == HazardKind.HalfMoon ? Orange : Pink);
            Box(parent, "TowerStripe " + id, new Vector3(side * (W * 0.5f + 1.1f), y + 3.85f, z), new Vector3(1.9f, 0.18f, 2.7f), Yellow, false);
            var s = Empty(parent, "CannonSocket " + id, new Vector3(side * (W * 0.5f + 0.18f), y + 1.5f, z));
            s.transform.localRotation = Quaternion.LookRotation(new Vector3(-side, 0f, 0f));
            var sock = s.AddComponent<L02CannonSocket>();
            sock.hazard = hz;
            sock.group = group;
            sock.firstShotDelay = delay;
            sock.interval = interval;
            sock.maxActive = maxActive;
            return sock;
        }

        static L02RouteNode Node(Transform parent, string id, L02NodeKind kind, Vector3 pos, float radius = 0.9f, float risk = 0.5f)
        {
            var go = Empty(parent, "Node " + id, pos);
            var n = go.AddComponent<L02RouteNode>();
            n.nodeId = id; n.kind = kind; n.radius = radius; n.routeRisk = risk;
            return n;
        }

        static void Link(L02RouteNode a, params L02RouteNode[] next) { foreach (var b in next) if (!a.next.Contains(b)) a.next.Add(b); }

        static void SpawnGrid(L02Module m, Transform parent, float z, float y, int cols = 10, int rows = 2, float dx = 1.7f, float dz = 0.9f)
        {
            var root = Empty(parent, "SpawnGrid", Vector3.zero).transform;
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++)
                    m.spawnPoints.Add(Empty(root, $"Spawn_{r}_{c}", new Vector3((c - (cols - 1) * 0.5f) * dx, y + 0.05f, z + r * dz)).transform);
        }

        /// <summary>A two-or-more-arm sweeper built on the GP_Rotator prefab: candy-striped low arms (jumpable: top ≈ 0.55 m), hub post,
        /// arm colliders (solid) and Medium CourseImpactSource triggers along each arm.</summary>
        static CourseRotator Sweeper(Transform parent, string id, Vector3 center, float reach, int arms, float degPerSec, float phase)
        {
            Cyl(parent, $"{id} Hub", center + new Vector3(0f, 0.75f, 0f), 0.95f, 1.5f, Yellow);
            Cyl(parent, $"{id} HubCap", center + new Vector3(0f, 1.55f, 0f), 1.05f, 0.15f, Magenta, false);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Kit + "GP_Rotator.prefab");
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            go.name = $"{id} Sweeper (GP_Rotator)";
            go.transform.localPosition = center + new Vector3(0f, 0.3f, 0f);
            var rot = go.GetComponent<CourseRotator>();
            rot.pieceId = id + "-SWEEP";
            rot.degreesPerSecond = degPerSec;
            rot.clockwise = true;
            rot.phaseDegrees = phase;
            const float thick = 0.58f; // top ≈ 0.59 m: still under the V1 jump height (0.65 m)
            for (int a = 0; a < arms; a++)
            {
                var arm = Empty(go.transform, $"Arm {a}", Vector3.zero).transform;
                arm.localRotation = Quaternion.Euler(0f, a * 360f / arms, 0f);
                float r0 = 1.0f;
                int seg = 0;
                for (float r = r0; r < reach - 0.01f; r += 1f, seg++)
                    Cyl(arm, "Stripe", new Vector3(r + 0.5f, 0f, 0f), thick * 0.5f, 1f, seg % 2 == 0 ? Red : White, false, Quaternion.Euler(0f, 0f, 90f));
                Cyl(arm, "Tip", new Vector3(reach, 0f, 0f), thick * 0.55f, 0.2f, Yellow, false, Quaternion.Euler(0f, 0f, 90f));
                var col = arm.gameObject.AddComponent<BoxCollider>();
                col.center = new Vector3((r0 + reach) * 0.5f, 0f, 0f);
                col.size = new Vector3(reach - r0, thick, thick);
                // Impact triggers along the arm (each one's source = its own centre, so pushes are mostly sideways off the arm).
                for (int k = 0; k < 3; k++)
                {
                    float c0 = r0 + (reach - r0) * (k + 0.5f) / 3f;
                    var trig = Empty(arm, $"ArmImpact {k}", new Vector3(c0, 0f, 0f));
                    var bc = trig.AddComponent<BoxCollider>();
                    bc.isTrigger = true;
                    bc.size = new Vector3((reach - r0) / 3f + 0.05f, thick + 0.35f, thick + 0.35f);
                    var src = trig.AddComponent<CourseImpactSource>();
                    src.pieceId = $"{id}-ARM{a}-{k}";
                    src.tier = CourseImpactTier.Medium;
                    src.direction = CourseImpactSource.DirectionMode.AwayFromSource;
                    src.cooldownSeconds = 1f;
                }
            }
            return rot;
        }

        static void Abyss(Transform parent, float z0, float z1, float y)
        {
            Box(parent, "Abyss (no collider)", new Vector3(0f, y - 16f, (z0 + z1) * 0.5f), new Vector3(W + 60f, 0.2f, z1 - z0 + 40f), AbyssMat, false);
        }

        // ===================================================================================== modules

        static GameObject NewModule(string id, string name, int difficulty, float length, out L02Module m)
        {
            var go = new GameObject($"{id} {name}");
            m = go.AddComponent<L02Module>();
            m.moduleId = id;
            m.displayName = name;
            m.difficulty = difficulty;
            m.length = length;
            m.width = W;
            return go;
        }

        static GameObject BuildStartPad()
        {
            var go = NewModule("L02-START", "Start Pad", 0, 9f, out var m);
            m.isStartPad = true;
            m.primaryChallenge = "Line-up and first gate (no hazards).";
            var t = go.transform;
            Tiles(t, "Floor", -W * 0.5f, W * 0.5f, 0f, 9f, 0f, 3f, Purple, DeepPurple);
            SideWall(t, -1f, 0f, 9f); SideWall(t, 1f, 0f, 9f);
            Box(t, "BackWall", new Vector3(0f, 1.7f, -0.25f), new Vector3(W + 1f, 3.4f, 0.5f), Purple);
            Text(t, "LEVEL 2 · MODULAR SURVIVAL", new Vector3(0f, 9.6f, 9f), 0.24f, new Color(1f, 0.9f, 0.3f));
            m.exitGate = Gate(t, 9f, 0f, "NEXT LEVEL OPENING!", Magenta);
            SpawnGrid(m, t, 2.0f, 0f, 5, 4, 3f, 1.5f);
            m.holdNode = Node(t, "START-HOLD", L02NodeKind.Hold, new Vector3(0f, 0f, 5.5f), 3f);
            var exit = Node(t, "START-EXIT", L02NodeKind.Waypoint, new Vector3(0f, 0f, 8.3f), 1.5f);
            Link(m.holdNode, exit);
            m.entryNodes.Add(m.holdNode);
            m.exitNodes.Add(exit);
            Abyss(t, 0f, 9f, 0f);
            return go;
        }

        static GameObject BuildM01()
        {
            float L = 24f;
            var go = NewModule("L02-M01", "Cannon Lane", 1, L, out var m);
            m.primaryChallenge = "Timing and hazard avoidance: cross a long lane under Linear crossfire, using the pillars as cover.";
            m.hazardGroups.Add(new L02Module.HazardGroup { label = "Linear cannon crossfire (4 Cube cannons, both walls)", source = "Production cannons: CannonCubeHazard", skill = "timing, cover use" });
            var t = go.transform;
            Tiles(t, "Floor", -W * 0.5f, W * 0.5f, 0f, L, 0f, 3f, Yellow, Orange);
            // Cover pillars (substantial; hazard-striped tops)
            var pillars = new[] { new Vector2(-4.5f, 6f), new Vector2(4.5f, 6f), new Vector2(0f, 11.5f), new Vector2(-6f, 11.5f), new Vector2(6f, 11.5f), new Vector2(-4.5f, 17f), new Vector2(4.5f, 17f) };
            foreach (var p in pillars)
            {
                Box(t, "CoverPillar", new Vector3(p.x, 1.5f, p.y), new Vector3(1.6f, 3f, 1.6f), Pink);
                Box(t, "PillarStripe", new Vector3(p.x, 3.05f, p.y), new Vector3(1.66f, 0.12f, 1.66f), Hazard, false);
            }
            SideWall(t, -1f, 0f, 4.7f); SideWall(t, -1f, 7.3f, 14.7f); SideWall(t, -1f, 17.3f, L);
            SideWall(t, 1f, 0f, 9.7f); SideWall(t, 1f, 12.3f, 19.7f); SideWall(t, 1f, 22.3f, L);
            Tower(t, "M01-L1", -1f, 6f, 0f, CubeHazard, m.hazardGroups[0].label, 0.6f, 3.8f, 2);
            Tower(t, "M01-L2", -1f, 16f, 0f, CubeHazard, m.hazardGroups[0].label, 2.4f, 3.8f, 2);
            Tower(t, "M01-R1", 1f, 11f, 0f, CubeHazard, m.hazardGroups[0].label, 1.5f, 3.8f, 2);
            Tower(t, "M01-R2", 1f, 21f, 0f, CubeHazard, m.hazardGroups[0].label, 3.2f, 3.8f, 2);
            Text(t, "01 · CANNON LANE", new Vector3(0f, 7.2f, 0.2f), 0.2f, Color.white);
            m.exitGate = Gate(t, L, 0f, "", Magenta);
            SpawnGrid(m, t, 0.8f, 0f);
            var n0 = Node(t, "M01-IN", L02NodeKind.Waypoint, new Vector3(0f, 0f, 1.2f), 1.4f);
            var n1 = Node(t, "M01-ROW1", L02NodeKind.Waypoint, new Vector3(0f, 0f, 6f), 1.2f);
            var n2l = Node(t, "M01-ROW2-L", L02NodeKind.Waypoint, new Vector3(-3f, 0f, 11.5f), 1.1f, 0.45f);
            var n2r = Node(t, "M01-ROW2-R", L02NodeKind.Waypoint, new Vector3(3f, 0f, 11.5f), 1.1f, 0.55f);
            var n3 = Node(t, "M01-ROW3", L02NodeKind.Waypoint, new Vector3(0f, 0f, 17f), 1.2f);
            m.holdNode = Node(t, "M01-HOLD", L02NodeKind.Hold, new Vector3(0f, 0f, 21f), 3f);
            var ex = Node(t, "M01-EXIT", L02NodeKind.Waypoint, new Vector3(0f, 0f, L - 0.7f), 1.5f);
            Link(n0, n1); Link(n1, n2l, n2r); Link(n2l, n3); Link(n2r, n3); Link(n3, m.holdNode); Link(m.holdNode, ex);
            m.entryNodes.Add(n0); m.exitNodes.Add(ex);
            Abyss(t, 0f, L, 0f);
            return go;
        }

        static GameObject BuildM02()
        {
            // TNC-NPC-005 P03: the arena is now the sweeper's own disc (no permanent refuge). Arm reach (7.6 m), speed (55°/s) and the
            // low/high arms are kept (HCD: length and feel are right). Rules: floor radius ≤ reach − 0.1 m, so even a contestant whose
            // capsule overhangs the edge (centre ≤ floor + 0.35 m) is inside the swept circle (reach + 0.35 m); entry through a 4 m
            // funnel straight onto the disc; the exit gate face sits just outside the arm circle, so its waiting area is swept; the
            // perimeter is a pit with this module's own rule (DamageAndReset, TEMP: 20 HP + reset onto the disc).
            const float reach = 7.6f, R = 7.5f, cz = 7.6f, door = 2.0f; // 4 m doorways (20 contestants; 3 m jammed in J3)
            float gateZ = cz + reach + 0.1f + 0.2f; // gate centre (face at cz + 7.7)
            float L = gateZ + 0.2f + 2.3f;
            var go = NewModule("L02-M02", "Sweeper Hub", 2, L, out var m);
            m.primaryChallenge = "Timing and spatial awareness: enter the sweeper's disc through the funnel, then survive on it - jump the low arm, slide or crouch under the high arm - until the gate opens. No corner is out of reach; the edge drops into the pit.";
            m.hazardGroups.Add(new L02Module.HazardGroup { label = "Rotating sweeper (2 arms, 7.6 m reach)", source = "CourseKit GP_Rotator + CourseImpactSource (Medium)", skill = "jump / slide timing" });
            m.hazardGroups.Add(new L02Module.HazardGroup { label = "Half-Moon snapshot cannons (2)", source = "Production cannons: CannonHalfMoonHazard", skill = "spatial awareness" });
            m.perimeterRule = PerimeterRule.DamageAndReset;
            m.perimeterDamage = 20;
            m.catalogStatus = "MODIFIED (NPC-005 P03: circular arena) - HCD review pending";
            m.difficultyNotes = "reach 7.6 m · 55°/s (config sweeperSpeedScale) · floor radius 7.5 m · edge DamageAndReset 20 HP";
            var t = go.transform;
            // Entry landing (the previous module's gate slot) + funnel wall with a 3 m doorway onto the disc.
            var land = Box(t, "EntryLanding", new Vector3(0f, -0.25f, 0.2f), new Vector3(W, 0.5f, 0.4f), Yellow); land.AddComponent<L02CollapseFloor>();
            foreach (float sx in new[] { -1f, 1f })
            {
                float x0 = door, x1 = W * 0.5f;
                Box(t, "FunnelWall", new Vector3(sx * (x0 + x1) * 0.5f, 1.7f, 0.35f), new Vector3(x1 - x0, 3.4f, 0.2f), Purple);
                var fp = Box(t, "FunnelPanel (invisible)", new Vector3(sx * (x0 + x1) * 0.5f, 4.7f, 0.35f), new Vector3(x1 - x0, 2.6f, 0.2f), Purple);
                UnityEngine.Object.DestroyImmediate(fp.GetComponent<MeshRenderer>()); UnityEngine.Object.DestroyImmediate(fp.GetComponent<MeshFilter>());
                Box(t, "FunnelStripe", new Vector3(sx * (x0 + x1) * 0.5f, 3.45f, 0.35f), new Vector3(x1 - x0, 0.1f, 0.24f), Hazard, false);
            }
            // The disc floor: one exact mesh collider (a primitive cylinder's capsule would be a dome), collapses with the module.
            var disc = Cyl(t, "M02 Disc Floor", new Vector3(0f, -0.25f, cz), R, 0.5f, Orange);
            var capsule = disc.GetComponent<CapsuleCollider>(); if (capsule != null) UnityEngine.Object.DestroyImmediate(capsule);
            disc.AddComponent<MeshCollider>().sharedMesh = disc.GetComponent<MeshFilter>().sharedMesh;
            disc.AddComponent<L02CollapseFloor>();
            // Readable edge (HCD 06-12): a 0.4 m warning band at the rim, painted only (no collider).
            Cyl(t, "DiscEdgeBand (paint)", new Vector3(0f, 0.008f, cz), R, 0.01f, Mat("EdgeWarn", new Color(1f, 0.82f, 0.18f)), false);
            Cyl(t, "DiscInner (paint)", new Vector3(0f, 0.012f, cz), R - 0.4f, 0.01f, Mat("Disc", new Color(1f, 0.66f, 0.3f)), false);
            SideWall(t, -1f, 0f, L); SideWall(t, 1f, 0f, L);
            var sweep = Sweeper(t, "M02", new Vector3(0f, 0f, cz), reach, 2, 55f, 0f);
            Tower(t, "M02-L", -1f, cz - 1f, 0f, HalfMoonHazard, m.hazardGroups[1].label, 1.2f, 4.2f, 2);
            Tower(t, "M02-R", 1f, cz + 4f, 0f, HalfMoonHazard, m.hazardGroups[1].label, 3.2f, 4.2f, 2);
            Text(t, "02 · SWEEPER HUB", new Vector3(0f, 7.2f, 0.2f), 0.2f, Color.white);
            // Exit: a 4 m gate whose face is just outside the arm circle; fixed wings (with invisible panels) fill the rest of the bay,
            // so nobody can jump round a closed gate onto the exit bridge.
            m.exitGate = NarrowGate(t, gateZ, door, Magenta);
            var bridge = Box(t, "ExitBridge", new Vector3(0f, -0.25f, (cz + R - 0.3f + L) * 0.5f), new Vector3(door * 2f, 0.5f, L - (cz + R - 0.3f)), Yellow);
            bridge.AddComponent<L02CollapseFloor>();
            // Spawn / re-entry ring ON the disc (single-module launch and perimeter resets land in the sweep, never in a refuge).
            var sg = Empty(t, "SpawnRing", Vector3.zero).transform;
            for (int i = 0; i < 20; i++)
            {
                float a = (i + 0.5f) * Mathf.PI * 2f / 20f, rr = i % 2 == 0 ? 4.4f : 5.6f;
                m.spawnPoints.Add(Empty(sg, $"Spawn_{i}", new Vector3(Mathf.Sin(a) * rr, 0.05f, cz + Mathf.Cos(a) * rr)).transform);
            }
            var n0 = Node(t, "M02-IN", L02NodeKind.Waypoint, new Vector3(0f, 0f, 0.9f), 1.0f);
            var cl = Node(t, "M02-CROSS-L", L02NodeKind.SweeperCross, new Vector3(-2.2f, 0f, 2.4f), 0.9f, 0.4f);
            var cr = Node(t, "M02-CROSS-R", L02NodeKind.SweeperCross, new Vector3(2.2f, 0f, 2.4f), 0.9f, 0.6f);
            cl.rotator = cr.rotator = sweep; cl.sweeperReach = cr.sweeperReach = reach;
            var wl = Node(t, "M02-SIDE-L", L02NodeKind.Waypoint, new Vector3(-5f, 0f, cz), 1.2f);
            var wr = Node(t, "M02-SIDE-R", L02NodeKind.Waypoint, new Vector3(5f, 0f, cz), 1.2f);
            m.holdNode = Node(t, "M02-HOLD", L02NodeKind.Hold, new Vector3(0f, 0f, cz + 4f), 1.6f);
            var ex = Node(t, "M02-EXIT", L02NodeKind.Waypoint, new Vector3(0f, 0f, L - 0.7f), 1.2f);
            Link(n0, cl, cr); Link(cl, wl); Link(cr, wr); Link(wl, m.holdNode); Link(wr, m.holdNode); Link(m.holdNode, ex);
            m.entryNodes.Add(n0); m.exitNodes.Add(ex);
            Abyss(t, 0f, L, 0f);
            return go;
        }

        /// <summary>
        /// TNC-NPC-005: an exit gate only <paramref name="halfWidth"/>·2 wide (the barrier sinks like <see cref="Gate"/>), with fixed
        /// wings and invisible panels across the rest of the bay (no jumping round it), and the usual arch.
        /// </summary>
        static Transform NarrowGate(Transform parent, float z, float halfWidth, Material color, float y = 0f)
        {
            var g = Empty(parent, "ExitGate", new Vector3(0f, y, z)).transform;
            Box(g, "Barrier", new Vector3(0f, 1.7f, 0f), new Vector3(halfWidth * 2f, 3.4f, 0.4f), color);
            Box(g, "Chevron", new Vector3(0f, 1.7f, -0.23f), new Vector3(1.0f, 1.0f, 0.06f), Yellow, false, Quaternion.Euler(0f, 0f, 45f));
            foreach (float sx in new[] { -1f, 1f })
            {
                float x0 = halfWidth, x1 = W * 0.5f;
                Box(parent, "GateWing", new Vector3(sx * (x0 + x1) * 0.5f, y + 1.7f, z), new Vector3(x1 - x0, 3.4f, 0.4f), Purple);
                var wp = Box(parent, "GateWingPanel (invisible)", new Vector3(sx * (x0 + x1) * 0.5f, y + 4.7f, z), new Vector3(x1 - x0, 2.6f, 0.4f), Purple);
                UnityEngine.Object.DestroyImmediate(wp.GetComponent<MeshRenderer>()); UnityEngine.Object.DestroyImmediate(wp.GetComponent<MeshFilter>());
                Box(parent, "GateWingStripe", new Vector3(sx * (x0 + x1) * 0.5f, y + 3.45f, z), new Vector3(x1 - x0, 0.1f, 0.44f), Hazard, false);
            }
            var arch = Empty(parent, "GateArch", new Vector3(0f, y, z)).transform;
            Box(arch, "PillarL", new Vector3(-halfWidth - 0.6f, 2.8f, 0f), new Vector3(0.8f, 5.6f, 0.8f), DeepPurple, false);
            Box(arch, "PillarR", new Vector3(halfWidth + 0.6f, 2.8f, 0f), new Vector3(0.8f, 5.6f, 0.8f), DeepPurple, false);
            Box(arch, "Beam", new Vector3(0f, 5.9f, 0f), new Vector3(halfWidth * 2f + 2.4f, 0.8f, 0.8f), Magenta, false);
            return g;
        }

        static CourseLinearMover Platform(Transform parent, string id, Vector3 home, float amplitude, float period, float phase01, out Transform deck)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Kit + "GP_MoverLinear.prefab");
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            go.name = $"{id} Platform (GP_MoverLinear)";
            go.transform.localPosition = home;
            var mv = go.GetComponent<CourseLinearMover>();
            mv.pieceId = id;
            mv.axis = CourseLinearMover.MoveAxis.Z;
            mv.space = CourseLinearMover.AxisSpace.Local;
            mv.amplitude = amplitude;
            mv.period = period;
            mv.phase01 = phase01;
            var d = Box(go.transform, "Deck", new Vector3(0f, -0.25f, 0f), new Vector3(4.5f, 0.5f, 3.5f), Blue);
            d.AddComponent<L02CollapseFloor>();
            foreach (float sx in new[] { -1f, 1f }) Box(go.transform, "DeckSideLip", new Vector3(sx * 2.15f, 0.2f, 0f), new Vector3(0.2f, 0.4f, 3.5f), Yellow).AddComponent<L02CollapseFloor>();
            Box(d.transform, "Chevron", new Vector3(0f, 0.51f, 0f), new Vector3(0.35f, 0.02f, 0.35f), White, false, Quaternion.Euler(0f, 45f, 0f));
            deck = go.transform;
            return mv;
        }

        static GameObject BuildM03()
        {
            float L = 26f;
            var go = NewModule("L02-M03", "Platform Gap", 2, L, out var m);
            m.perimeterRule = PerimeterRule.DamageAndReset; m.perimeterDamage = 20; // TNC-NPC-005 (TEMP, HCD 06-08): was the lethal level pit rule
            m.catalogStatus = "MODIFIED (NPC-005: pit falls DamageAndReset 20 HP, TEMP) - HCD review pending";
            m.primaryChallenge = "Precision jumping and route selection: ride the moving platforms (wait, board, alight) or risk the narrow beam, while Cone shots home in.";
            m.hazardGroups.Add(new L02Module.HazardGroup { label = "Moving platforms over a lethal pit (2 platforms + island; beam alternative)", source = "CourseKit GP_MoverLinear + L02 pit rule", skill = "precision jumping, route selection" });
            m.hazardGroups.Add(new L02Module.HazardGroup { label = "Cone homing cannons (2)", source = "Production cannons: CannonConeHazard", skill = "recovery, awareness" });
            var t = go.transform;
            Tiles(t, "NearLedge", -W * 0.5f, W * 0.5f, 0f, 5f, 0f, 3f, Pink, Purple);
            Tiles(t, "FarLedge", -W * 0.5f, W * 0.5f, 19f, L, 0f, 3.5f, Pink, Purple);
            Tiles(t, "Island", 1.75f, 6.25f, 12.5f, 15.5f, 0f, 1.5f, Yellow, Orange); // as wide as the platform decks
            var beam = Box(t, "Beam (narrow route)", new Vector3(-5f, -0.2f, 12f), new Vector3(0.75f, 0.4f, 14f), Yellow);
            beam.AddComponent<L02CollapseFloor>();
            for (float z = 6f; z < 19f; z += 2f) Box(t, "BeamStripe", new Vector3(-5f, 0.005f, z), new Vector3(0.77f, 0.01f, 0.25f), Hazard, false);
            SideWall(t, -1f, 0f, 5f); SideWall(t, -1f, 19f, 19.7f); SideWall(t, -1f, 22.3f, L);
            SideWall(t, 1f, 0f, 5f); SideWall(t, 1f, 19f, 19.7f); SideWall(t, 1f, 22.3f, L);
            // Pit sides: only the invisible panels continue over the pit (bodies stay inside; the pit is the danger).
            foreach (float side in new[] { -1f, 1f })
            {
                var p = Box(t, "PitPanel (invisible)", new Vector3(side * (W * 0.5f + 0.25f), 1.0f, 12f), new Vector3(0.3f, 7f, 14f), Purple);
                UnityEngine.Object.DestroyImmediate(p.GetComponent<MeshRenderer>()); UnityEngine.Object.DestroyImmediate(p.GetComponent<MeshFilter>());
            }
            // P1 docks exactly against the near ledge (z 5) and the island (z 12.5): deck 3.5 m, travel 4 m.
            var p1 = Platform(t, "M03-P1", new Vector3(4f, 0f, 8.75f), 2.0f, 7f, 0f, out var deck1);
            var p2 = Platform(t, "M03-P2", new Vector3(4f, 0f, 17.25f), 0.35f, 3.4f, 0.3f, out var deck2);
            Tower(t, "M03-L", -1f, 21f, 0f, ConeHazard, m.hazardGroups[1].label, 2.5f, 7f, 1);
            Tower(t, "M03-R", 1f, 21f, 0f, ConeHazard, m.hazardGroups[1].label, 6f, 7f, 1);
            // Edge lips (0.55 m) along the pit, open only where the beam and the platforms are boarded (DR-03: no accidental walk-offs).
            void Lip(float x0, float x1, float z) { if (x1 - x0 > 0.05f) { var lip = Box(t, "EdgeWall", new Vector3((x0 + x1) * 0.5f, 0.6f, z), new Vector3(x1 - x0, 1.2f, 0.3f), Hazard); lip.AddComponent<L02CollapseFloor>(); } }
            Lip(-W * 0.5f, -5.6f, 4.85f); Lip(-4.4f, 2.5f, 4.85f); Lip(5.5f, W * 0.5f, 4.85f);
            // Dock gates: open only while P1 is docked against them (no stepping into an empty pit).
            void Dock(string id, float z, float x0, float x1, float side)
            {
                var g = Empty(t, $"DockGate {id}", new Vector3((x0 + x1) * 0.5f, 0f, z));
                var gate = g.AddComponent<L02DockGate>();
                gate.mover = p1; gate.deckHalfLength = 1.75f; gate.side = side; gate.dockTolerance = 0.45f;
                var bar = Box(g.transform, "Barrier", new Vector3(0f, 0.6f, 0f), new Vector3(x1 - x0, 1.2f, 0.3f), Magenta);
                Box(bar.transform, "Stripe", new Vector3(0f, 0.52f, 0f), new Vector3(1.01f, 0.08f, 1.05f), Yellow, false);
                gate.barrier = bar.transform;
            }
            Dock("NEAR", 4.85f, 2.5f, 5.5f, 1f);
            Dock("ISLAND", 12.65f, 1.75f, 6.25f, -1f);
            Lip(-W * 0.5f, -5.6f, 19.15f); Lip(-4.4f, 2.5f, 19.15f); Lip(5.5f, W * 0.5f, 19.15f);
            foreach (float ix in new[] { 1.87f, 6.13f }) { var side = Box(t, "IslandLip", new Vector3(ix, 0.27f, 14f), new Vector3(0.25f, 0.55f, 3f), Hazard); side.AddComponent<L02CollapseFloor>(); }
            Text(t, "03 · PLATFORM GAP", new Vector3(0f, 7.2f, 0.2f), 0.2f, Color.white);
            m.exitGate = Gate(t, L, 0f, "", Magenta);
            SpawnGrid(m, t, 0.8f, 0f);
            var n0 = Node(t, "M03-IN", L02NodeKind.Waypoint, new Vector3(0f, 0f, 1.5f), 1.4f);
            // Platform route (wait, board, ride, alight ×2)
            var b1 = Node(t, "M03-BOARD-1", L02NodeKind.PlatformBoard, new Vector3(4f, 0f, 4.2f), 0.55f, 0.35f);
            var r1 = Node(deck1, "M03-RIDE-1", L02NodeKind.PlatformRide, new Vector3(0f, 0f, 0f), 2.25f); r1.mover = p1; b1.mover = p1;
            var a1 = Node(t, "M03-ISLAND-IN", L02NodeKind.Waypoint, new Vector3(4f, 0f, 12.75f), 0.6f);
            var b2 = Node(t, "M03-BOARD-2", L02NodeKind.PlatformBoard, new Vector3(4f, 0f, 14.9f), 0.55f, 0.35f);
            var r2 = Node(deck2, "M03-RIDE-2", L02NodeKind.PlatformRide, new Vector3(0f, 0f, 0f), 2.25f); r2.mover = p2; b2.mover = p2;
            var a2 = Node(t, "M03-LEDGE-P", L02NodeKind.Waypoint, new Vector3(4f, 0f, 19.4f), 0.7f);
            // Beam route (careful walk)
            var s0 = Node(t, "M03-BEAM-START", L02NodeKind.Narrow, new Vector3(-5f, 0f, 4.5f), 0.5f, 0.7f);
            var s1 = Node(t, "M03-BEAM-MID", L02NodeKind.Narrow, new Vector3(-5f, 0f, 12f), 0.45f, 0.7f);
            var s2 = Node(t, "M03-BEAM-END", L02NodeKind.Narrow, new Vector3(-5f, 0f, 19.3f), 0.5f, 0.7f);
            m.holdNode = Node(t, "M03-HOLD", L02NodeKind.Hold, new Vector3(0f, 0f, 22.5f), 3f);
            var ex = Node(t, "M03-EXIT", L02NodeKind.Waypoint, new Vector3(0f, 0f, L - 0.7f), 1.5f);
            Link(n0, b1, s0); Link(b1, r1); Link(r1, a1); Link(a1, b2); Link(b2, r2); Link(r2, a2); Link(a2, m.holdNode);
            Link(s0, s1); Link(s1, s2); Link(s2, m.holdNode); Link(m.holdNode, ex);
            m.entryNodes.Add(n0); m.exitNodes.Add(ex);
            Abyss(t, 0f, L, 0f);
            return go;
        }

        static GameObject BuildM04()
        {
            float L = 27f, rise = 3f, r0 = 3f, r1 = 21f;
            var go = NewModule("L02-M04", "Tumble Ramp", 3, L, out var m);
            m.exitFloorHeight = rise;
            m.primaryChallenge = "Route selection and recovery: climb a three-lane ramp against 3 m tumbling cubes while Linear crossfire and a Cone cannon cover it.";
            m.hazardGroups.Add(new L02Module.HazardGroup { label = "Tumble-cube dispensers (3 lanes, paired)", source = "CourseKit GP_BoxDispenser + GP_TumbleCube_3m (PT-FINAL dispensers)", skill = "route selection, recovery" });
            m.hazardGroups.Add(new L02Module.HazardGroup { label = "Linear crossfire (2 Cube cannons)", source = "Production cannons: CannonCubeHazard", skill = "timing" });
            m.hazardGroups.Add(new L02Module.HazardGroup { label = "Cone homing cannon (plateau)", source = "Production cannons: CannonConeHazard", skill = "awareness under pressure" });
            var t = go.transform;
            Tiles(t, "FlatEntry", -W * 0.5f, W * 0.5f, 0f, r0, 0f, 3f, Pink, Magenta);
            // Ramp tiles (rotated), 6 × 6
            float slope = Mathf.Atan2(rise, r1 - r0);
            var rampRoot = Empty(t, "Ramp", Vector3.zero).transform;
            int nz = 6; float dz = (r1 - r0) / nz; float tl = dz / Mathf.Cos(slope);
            for (int i = 0; i < 6; i++)
                for (int j = 0; j < nz; j++)
                {
                    float cx = -W * 0.5f + 1.5f + i * 3f, cz = r0 + dz * (j + 0.5f), cy = rise * (cz - r0) / (r1 - r0);
                    var normal = new Vector3(0f, Mathf.Cos(slope), -Mathf.Sin(slope));
                    var tile = Box(rampRoot, $"RampTile_{i}_{j}", new Vector3(cx, cy, cz) - normal * 0.25f, new Vector3(2.97f, 0.5f, tl - 0.03f), (i + j) % 2 == 0 ? Pink : Magenta, true, Quaternion.Euler(-slope * Mathf.Rad2Deg, 0f, 0f));
                    tile.AddComponent<L02CollapseFloor>();
                }
            Tiles(t, "Plateau", -W * 0.5f, W * 0.5f, r1, L, rise, 3f, Pink, Purple);
            // Lane curbs (low, striped)
            foreach (float x in new[] { -3f, 3f })
            {
                float cz = (r0 + 2f + r1 - 2f) * 0.5f, len = (r1 - 2f) - (r0 + 2f);
                float cy = rise * (cz - r0) / (r1 - r0);
                var curb = Box(rampRoot, "LaneCurb", new Vector3(x, cy + 0.2f, cz), new Vector3(0.5f, 0.4f, len / Mathf.Cos(slope)), Hazard, true, Quaternion.Euler(-slope * Mathf.Rad2Deg, 0f, 0f));
                curb.AddComponent<L02CollapseFloor>();
            }
            SideWall(t, -1f, 0f, r0); SideWall(t, 1f, 0f, r0);
            SideWall(t, -1f, r0, 10.7f, 0f, rise * (10.7f - r0) / (r1 - r0)); SideWall(t, -1f, 13.3f, r1, rise * (13.3f - r0) / (r1 - r0), rise);
            SideWall(t, 1f, r0, 10.7f, 0f, rise * (10.7f - r0) / (r1 - r0)); SideWall(t, 1f, 13.3f, r1, rise * (13.3f - r0) / (r1 - r0), rise);
            SideWall(t, -1f, r1, 24.7f, rise, rise); SideWall(t, -1f, 27.3f, L, rise, rise); SideWall(t, 1f, r1, L, rise, rise);
            // Dispensers at the top of the ramp, facing downhill (−Z)
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Kit + "GP_BoxDispenser.prefab");
            var cube = AssetDatabase.LoadAssetAtPath<GameObject>(Kit + "GP_TumbleCube_3m.prefab");
            var keep = Empty(t, "CubeKeepInside (trigger)", new Vector3(0f, rise * 0.5f + 2f, (r0 + 1.5f + r1 + 1f) * 0.5f));
            var kb = keep.AddComponent<BoxCollider>();
            kb.isTrigger = true;
            kb.size = new Vector3(W, rise + 9f, (r1 + 1f) - (r0 + 1.5f));
            var spawners = new List<CourseTumblerSpawner>();
            float[] lanes = { -6f, 0f, 6f };
            for (int i = 0; i < 3; i++)
            {
                var d = (GameObject)PrefabUtility.InstantiatePrefab(prefab, t);
                d.name = $"M04 Dispenser {i + 1} (GP_BoxDispenser)";
                d.transform.localPosition = new Vector3(lanes[i], rise, r1 + 1.4f);
                d.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
                var sp = d.GetComponent<CourseTumblerSpawner>();
                sp.pieceId = $"M04-DISP-{i + 1}";
                if (sp.cubePrefab == null && cube != null) sp.cubePrefab = cube.GetComponent<CourseTumbleCube>();
                sp.firstSpawnDelay = 1.5f + i * 2.2f;
                sp.interval = 6.5f;
                sp.warningSeconds = 1.5f;
                sp.maxAlive = 2;
                sp.poolSize = 3;
                sp.keepInside = kb;
                sp.seedOffset = 11 * (i + 1);
                sp.maxCubeSpeed = 8f;
                spawners.Add(sp);
            }
            spawners[0].partner = spawners[1];
            spawners[1].partner = spawners[2];
            spawners[2].partner = spawners[0];
            Tower(t, "M04-L", -1f, 12f, rise * (12f - r0) / (r1 - r0), CubeHazard, m.hazardGroups[1].label, 1.0f, 4.4f, 2);
            Tower(t, "M04-R", 1f, 12f, rise * (12f - r0) / (r1 - r0), CubeHazard, m.hazardGroups[1].label, 3.0f, 4.4f, 2);
            Tower(t, "M04-P", -1f, 26f, rise, ConeHazard, m.hazardGroups[2].label, 2.0f, 6f, 1);
            Text(t, "04 · TUMBLE RAMP", new Vector3(0f, 7.2f, 0.2f), 0.2f, Color.white);
            m.exitGate = Gate(t, L, rise, "", Magenta);
            SpawnGrid(m, t, 0.7f, 0f);
            var n0 = Node(t, "M04-IN", L02NodeKind.Waypoint, new Vector3(0f, 0f, 1.5f), 1.4f);
            var lanesNodes = new List<L02RouteNode>();
            float[] risk = { 0.35f, 0.65f, 0.35f };
            string[] nm = { "L", "C", "R" };
            float[] lx = { -6f, 0f, 6f };
            var top = Node(t, "M04-TOP", L02NodeKind.Waypoint, new Vector3(0f, rise, 23f), 1.5f);
            for (int i = 0; i < 3; i++)
            {
                var a = Node(t, $"M04-LANE-{nm[i]}-LOW", L02NodeKind.Waypoint, new Vector3(lx[i], rise * (6f - r0) / (r1 - r0), 6f), 1.2f, risk[i]);
                var b = Node(t, $"M04-LANE-{nm[i]}-MID", L02NodeKind.Waypoint, new Vector3(lx[i], rise * (12.5f - r0) / (r1 - r0), 12.5f), 1.2f, risk[i]);
                var c = Node(t, $"M04-LANE-{nm[i]}-HIGH", L02NodeKind.Waypoint, new Vector3(lx[i] * 0.6f, rise * (19f - r0) / (r1 - r0), 19f), 1.2f, risk[i]);
                Link(n0, a); Link(a, b); Link(b, c); Link(c, top);
            }
            m.holdNode = Node(t, "M04-HOLD", L02NodeKind.Hold, new Vector3(0f, rise, 24.8f), 2.6f);
            var ex = Node(t, "M04-EXIT", L02NodeKind.Waypoint, new Vector3(0f, rise, L - 0.7f), 1.5f);
            Link(top, m.holdNode); Link(m.holdNode, ex);
            m.entryNodes.Add(n0); m.exitNodes.Add(ex);
            Abyss(t, 0f, L, 0f);
            return go;
        }

        static GameObject BuildM05()
        {
            float L = 30f;
            var go = NewModule("L02-M05", "Door Gauntlet", 3, L, out var m);
            m.collapses = false;
            m.primaryChallenge = "Decision making and movement chaining: pick through two rows of mystery doors (one fake per row), then hold the final plaza against a sweeper and a Half-Moon barrage.";
            m.hazardGroups.Add(new L02Module.HazardGroup { label = "Bumper door rows (2 × 3 doors, 1 fake per row)", source = "CourseKit GP_BumperDoor + CourseDoorMaze", skill = "decision making, learning" });
            m.hazardGroups.Add(new L02Module.HazardGroup { label = "Plaza rotating sweeper guarding the final area (2 arms)", source = "CourseKit GP_Rotator + CourseImpactSource (Medium)", skill = "jump timing" });
            m.hazardGroups.Add(new L02Module.HazardGroup { label = "Half-Moon barrage (3 cannons)", source = "Production cannons: CannonHalfMoonHazard", skill = "spatial awareness" });
            var t = go.transform;
            Tiles(t, "Floor", -W * 0.5f, W * 0.5f, 0f, L, 0f, 3f, Pink, Magenta);
            Cyl(t, "PlazaDisc (paint)", new Vector3(0f, 0.012f, 21.5f), 5.6f, 0.02f, Mat("Disc", new Color(1f, 0.66f, 0.3f)), false);
            SideWall(t, -1f, 0f, 17.7f); SideWall(t, -1f, 20.3f, 25.7f); SideWall(t, -1f, 28.3f, L);
            SideWall(t, 1f, 0f, 21.7f); SideWall(t, 1f, 24.3f, L);
            Box(t, "BackWall", new Vector3(0f, 1.7f, L + 0.25f), new Vector3(W + 1f, 3.4f, 0.5f), Purple);
            // Door rows
            var doorPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(Kit + "GP_BumperDoor.prefab");
            var mazeGo = Empty(t, "DoorMaze (CourseDoorMaze)", Vector3.zero);
            var maze = mazeGo.AddComponent<CourseDoorMaze>();
            maze.pieceId = "M05-MAZE";
            maze.fakesPerRow = 1;
            maze.useRunSeed = false;
            maze.fixedSeed = 1;
            var rows = new List<CourseDoorMaze.Row>();
            float[] rowZ = { 6f, 12f };
            float[] dx = { -5f, 0f, 5f };
            var doorNodes = new List<List<L02RouteNode>>();
            for (int r = 0; r < 2; r++)
            {
                var doors = new CourseBumperDoor[3];
                var nodes = new List<L02RouteNode>();
                for (int i = 0; i < 3; i++)
                {
                    var d = (GameObject)PrefabUtility.InstantiatePrefab(doorPrefab, mazeGo.transform);
                    d.name = $"Door R{r + 1} D{i + 1} (GP_BumperDoor)";
                    d.transform.localPosition = new Vector3(dx[i], 0f, rowZ[r]);
                    d.transform.localScale = new Vector3(1.6f, 1.6f, 1f);
                    var door = d.GetComponent<CourseBumperDoor>();
                    door.pieceId = $"M05-R{r + 1}-D{i + 1}";
                    doors[i] = door;
                    var dn = Node(t, $"M05-R{r + 1}-D{i + 1}", L02NodeKind.Door, new Vector3(dx[i], 0f, rowZ[r] + 0.9f), 0.8f);
                    dn.door = door;
                    nodes.Add(dn);
                    Text(d.transform, "?", new Vector3(0f, 1.5f, -0.2f), 0.35f, new Color(1f, 0.9f, 0.3f));
                }
                rows.Add(new CourseDoorMaze.Row { name = $"Row {r + 1}", doors = doors });
                doorNodes.Add(nodes);
                // Walls between the doors (door width 1.46 × 1.6 ≈ 2.34 m)
                float half = 1.17f;
                float[] edges = { -W * 0.5f, dx[0] - half, dx[0] + half, dx[1] - half, dx[1] + half, dx[2] - half, dx[2] + half, W * 0.5f };
                for (int k = 0; k < edges.Length; k += 2)
                {
                    float a = edges[k], b = edges[k + 1];
                    Box(t, "DoorWall", new Vector3((a + b) * 0.5f, 2.25f, rowZ[r]), new Vector3(b - a, 4.5f, 0.6f), Purple);
                    Box(t, "DoorWallCap", new Vector3((a + b) * 0.5f, 4.55f, rowZ[r]), new Vector3(b - a + 0.05f, 0.15f, 0.7f), Yellow, false);
                }
            }
            maze.rows = rows.ToArray();
            m.doorMaze = maze;
            var sweep = Sweeper(t, "M05", new Vector3(0f, 0f, 21.5f), 5.4f, 2, 42f, 90f);
            Tower(t, "M05-L1", -1f, 19f, 0f, HalfMoonHazard, m.hazardGroups[2].label, 1.0f, 4.6f, 2);
            Tower(t, "M05-R1", 1f, 23f, 0f, HalfMoonHazard, m.hazardGroups[2].label, 2.6f, 4.6f, 2);
            Tower(t, "M05-L2", -1f, 27f, 0f, HalfMoonHazard, m.hazardGroups[2].label, 4.0f, 4.6f, 2);
            Text(t, "05 · DOOR GAUNTLET", new Vector3(0f, 7.2f, 0.2f), 0.2f, Color.white);
            // Finish arch (decor) and the final area
            var arch = Empty(t, "FinishArch", new Vector3(0f, 0f, L - 0.3f)).transform;
            Box(arch, "PillarL", new Vector3(-4f, 3f, 0f), new Vector3(1.4f, 6f, 1.4f), White, false);
            Box(arch, "PillarR", new Vector3(4f, 3f, 0f), new Vector3(1.4f, 6f, 1.4f), White, false);
            Box(arch, "Beam", new Vector3(0f, 6.5f, 0f), new Vector3(10f, 1.2f, 1.4f), Magenta, false);
            Text(arch, "FINAL AREA", new Vector3(0f, 6.5f, -0.75f), 0.2f, new Color(1f, 0.9f, 0.3f));
            // TNC-NPC-006 GD-22 (HCD): the finish area is OUTSIDE the plaza sweeper's reach. Measured (G1): arm reach 5.4 m from z 21.5
            // → a body (r 0.4) is struck up to z 27.3; the NPC-005 ring (z 27.6, r 2.6) overlapped the sweep by 1.9 m. Now z 28.95, r 1.45:
            // near edge 27.5 (0.2 m clear of any capsule centre the arm can reach), same place (in front of the finish arch).
            m.finalZone = Empty(t, "FinalZone", new Vector3(0f, 0f, 28.95f)).transform;
            m.finalZoneRadius = 1.45f;
            Cyl(m.finalZone, "FinalZoneRing (paint)", new Vector3(0f, 0.02f, 0f), 1.45f, 0.02f, Mat("FinalZone", new Color(1f, 0.95f, 0.5f)), false);
            SpawnGrid(m, t, 0.7f, 0f);
            var n0 = Node(t, "M05-IN", L02NodeKind.Waypoint, new Vector3(0f, 0f, 1.2f), 1.4f);
            var c1 = Node(t, "M05-CHOICE-1", L02NodeKind.DoorChoice, new Vector3(0f, 0f, 3.6f), 1.6f);
            var mid = Node(t, "M05-CHOICE-2", L02NodeKind.DoorChoice, new Vector3(0f, 0f, 9.2f), 1.6f);
            var xl = Node(t, "M05-CROSS-L", L02NodeKind.SweeperCross, new Vector3(-4.5f, 0f, 15.7f), 0.9f, 0.4f);
            var xr = Node(t, "M05-CROSS-R", L02NodeKind.SweeperCross, new Vector3(4.5f, 0f, 15.7f), 0.9f, 0.6f);
            xl.rotator = xr.rotator = sweep; xl.sweeperReach = xr.sweeperReach = 5.4f;
            var wl = Node(t, "M05-SIDE-L", L02NodeKind.Waypoint, new Vector3(-4.2f, 0f, 22.5f), 1.1f);
            var wr = Node(t, "M05-SIDE-R", L02NodeKind.Waypoint, new Vector3(4.2f, 0f, 22.5f), 1.1f);
            m.holdNode = Node(t, "M05-FINISH", L02NodeKind.Finish, new Vector3(0f, 0f, 28.9f), 0.9f); // GD-22: spread ≤ 1.2 m stays outside the sweep
            Link(n0, c1);
            foreach (var d in doorNodes[0]) { Link(c1, d); Link(d, mid); }
            var after2 = Node(t, "M05-AFTER-DOORS", L02NodeKind.Waypoint, new Vector3(0f, 0f, 14.4f), 1.6f);
            foreach (var d in doorNodes[1]) { Link(mid, d); Link(d, after2); }
            Link(after2, xl, xr); Link(xl, wl); Link(xr, wr); Link(wl, m.holdNode); Link(wr, m.holdNode);
            m.entryNodes.Add(n0);
            Abyss(t, 0f, L, 0f);
            return go;
        }

        public static string CreateMissingPrefabs(bool overwrite) => CreateMissingPrefabs(L02Spec, overwrite);

        public static string CreateMissingPrefabs(CourseSpec spec, bool overwrite)
        {
            EnsureFolder(ModulesDir);
            var sb = new StringBuilder();
            foreach (var (file, build) in spec.generators)
            {
                string path = $"{ModulesDir}/{file}.prefab";
                if ((!overwrite || spec.preserved) && AssetDatabase.LoadAssetAtPath<GameObject>(path) != null) { sb.AppendLine($"kept   {path}"); continue; }
                if (build == null) { sb.AppendLine($"MISSING {path} (preserved copy, no generator: restore it from the CP0 checkpoint)"); continue; }
                var go = build();
                PrefabUtility.SaveAsPrefabAsset(go, path);
                UnityEngine.Object.DestroyImmediate(go);
                sb.AppendLine($"{(overwrite ? "WROTE" : "created")} {path}");
            }
            EnsureConfig(spec, sb);
            if (spec.preserved) return sb.ToString(); // the NPC-004 copies are never touched
            sb.Append(HazardGeometry(spec)); // TNC-NPC-004: jump/slide sweeper arms + elevated dispenser release (idempotent)
            if (AssetDatabase.LoadAssetAtPath<DeathDebtStyleProfile>(DeathDebtDressingBuilder.ProfilePath) != null) // TNC-NPC-004 GD-10/11: re-dress regenerated modules
            {
                sb.Append(DeathDebtDressingBuilder.EnsureAssets());
                sb.Append(DeathDebtDressingBuilder.DressModulePrefabs());
            }
            return sb.ToString();
        }

        /// <summary>
        /// TNC-NPC-005: overwrites ONE module prefab with its generator (then re-applies the NPC-004 hazard geometry and the Death Debt
        /// dressing, both idempotent). Other prefabs are untouched. Disclosed: any manual edit of that prefab is replaced.
        /// </summary>
        public static string RegenerateModule(CourseSpec spec, string file)
        {
            var gen = spec.generators.FirstOrDefault(g => g.file == file);
            if (gen.build == null) return $"no generator '{file}' in course {spec.courseId}";
            EnsureFolder(ModulesDir);
            string path = $"{ModulesDir}/{file}.prefab";
            var go = gen.build();
            PrefabUtility.SaveAsPrefabAsset(go, path);
            UnityEngine.Object.DestroyImmediate(go);
            var sb = new StringBuilder($"REGENERATED {path} (manual prefab edits replaced)\n");
            sb.Append(HazardGeometry(spec));
            if (AssetDatabase.LoadAssetAtPath<DeathDebtStyleProfile>(DeathDebtDressingBuilder.ProfilePath) != null)
            {
                sb.Append(DeathDebtDressingBuilder.EnsureAssets());
                sb.Append(DeathDebtDressingBuilder.DressModulePrefabs());
            }
            return sb.ToString();
        }

        static Level02Config EnsureConfig(StringBuilder sb) => EnsureConfig(L02Spec, sb);

        static Level02Config EnsureConfig(CourseSpec spec, StringBuilder sb)
        {
            var cfg = AssetDatabase.LoadAssetAtPath<Level02Config>(spec.configPath);
            if (cfg != null) return cfg;
            // A new course copies the opening course's tuning, atmosphere and NPC traversal values (TEMP), then gets its own sequence.
            var l02 = spec == L02Spec ? null : AssetDatabase.LoadAssetAtPath<Level02Config>(ConfigPath);
            cfg = l02 != null ? UnityEngine.Object.Instantiate(l02) : ScriptableObject.CreateInstance<Level02Config>();
            cfg.sequence = new List<L02SequenceEntry>();
            cfg.startPad = Prefab(spec.startPadFile);
            cfg.levelOrigin = spec.origin;
            cfg.launchMode = L02LaunchMode.FullPath;
            for (int i = 0; i < spec.sequenceFiles.Length; i++) cfg.sequence.Add(new L02SequenceEntry { module = Prefab(spec.sequenceFiles[i]), enabled = true, phaseSeconds = spec.sequenceSeconds[i] });
            AssetDatabase.CreateAsset(cfg, spec.configPath);
            sb?.AppendLine("created " + spec.configPath);
            return cfg;
        }

        static L02Module Prefab(string file)
        {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>($"{ModulesDir}/{file}.prefab");
            return go != null ? go.GetComponent<L02Module>() : null;
        }

        // ===================================================================================== scene rebuild

        public static string Rebuild(bool save) => RebuildCourse(L02Spec, save);

        public static string RebuildCourse(CourseSpec spec, bool save)
        {
            var scene = EditorSceneManager.GetActiveScene();
            if (scene.path != Npc001SceneBuilder.ScenePath) return $"REFUSED: active scene is '{scene.path}', not the experiment scene.";
            if (EditorApplication.isPlaying) return "REFUSED: exit Play Mode first.";
            var sb = new StringBuilder();
            sb.Append(CreateMissingPrefabs(spec, false));
            var cfg = EnsureConfig(spec, sb);
            var director = UnityEngine.Object.FindFirstObjectByType<ContestantDirector>();
            if (director == null) return "No ContestantDirector in the scene (run Death Debt ▸ TNC-NPC-001 ▸ Wire first).";

            // Replace the course root
            foreach (var old in scene.GetRootGameObjects()) if (old.name == spec.rootName) UnityEngine.Object.DestroyImmediate(old);
            var root = new GameObject(spec.rootName);
            root.transform.position = cfg.levelOrigin;
            var placed = new List<L02Module>();
            float z = 0f, y = 0f;
            var seq = new List<L02Module>();
            if (cfg.startPad != null) seq.Add(cfg.startPad);
            foreach (var e in cfg.sequence) if (e != null && e.enabled && e.module != null) seq.Add(e.module);
            foreach (var pm in seq)
            {
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(pm.gameObject, root.transform);
                inst.transform.localPosition = new Vector3(0f, y, z);
                var m = inst.GetComponent<L02Module>();
                placed.Add(m);
                z += m.length;
                y += m.exitFloorHeight;
            }
            // Cross-module route links (scene-level overrides on the instances)
            for (int i = 0; i + 1 < placed.Count; i++)
                foreach (var ex in placed[i].exitNodes)
                    if (ex != null)
                    {
                        foreach (var en in placed[i + 1].entryNodes) if (en != null && !ex.next.Contains(en)) ex.next.Add(en);
                        PrefabUtility.RecordPrefabInstancePropertyModifications(ex);
                    }
            int spectators = BuildAudience(root.transform, placed, out var specList);
            var sun = new GameObject("Sun (Level 02 only)").AddComponent<Light>();
            sun.transform.SetParent(root.transform, false);
            sun.transform.rotation = Quaternion.Euler(52f, -35f, 0f);
            sun.type = LightType.Directional;
            sun.color = new Color(1f, 0.96f, 0.9f);
            sun.intensity = 1.25f;
            sun.shadows = LightShadows.Soft;
            sb.AppendLine($"placed {placed.Count} modules ({string.Join(", ", placed.Select(p => p.moduleId))}) over {z:0} m; audience {spectators} spectators");

            // Level data
            var lv = BuildLevelAsset(spec, cfg, placed, sb);

            // Controller + audience driver: on the experiment object (L02) or on a named child of it (NPC-005 courses)
            GameObject host = director.gameObject;
            if (spec.hostName != null)
            {
                var ht = director.transform.Find(spec.hostName);
                if (ht == null) { ht = new GameObject(spec.hostName).transform; ht.SetParent(director.transform, false); }
                host = ht.gameObject;
            }
            var ctl = host.GetComponent<Level02Controller>();
            if (ctl == null) ctl = host.AddComponent<Level02Controller>();
            ctl.courseId = spec.courseId;
            ctl.config = cfg;
            ctl.director = director;
            ctl.levelRoot = root;
            ctl.levelAsset = lv;
            ctl.hideDuringLevel02.Clear();
            foreach (var tm in UnityEngine.Object.FindObjectsByType<TacticalMapPresenter>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (tm.GetComponents<Component>().Length <= 4 && tm.transform.childCount < 8) ctl.hideDuringLevel02.Add(tm.gameObject);
                else sb.AppendLine($"note: TacticalMapPresenter on '{tm.name}' shares its object with other HUD parts; not hidden (minimap is centred on ART03 during Level 02).");
            if (spec == L02Spec) director.level02 = ctl;
            else if (!director.courses.Contains(ctl)) director.courses.Add(ctl);
            var aud = host.GetComponent<L02AudienceDriver>();
            if (aud == null) aud = host.AddComponent<L02AudienceDriver>();
            aud.director = director;
            aud.level = ctl;
            aud.spectators = specList;
            aud.activeSpectators = Mathf.Min(aud.activeSpectators <= 0 ? 64 : aud.activeSpectators, specList.Count);
            EditorUtility.SetDirty(director); EditorUtility.SetDirty(ctl); EditorUtility.SetDirty(aud);
            root.SetActive(false); // inactive until Level 02's intro
            EditorSceneManager.MarkSceneDirty(scene);
            if (save) EditorSceneManager.SaveScene(scene);
            sb.AppendLine(save ? "scene saved" : "scene NOT saved");
            sb.Append(Validate(spec));
            return sb.ToString();
        }

        static int BuildAudience(Transform root, List<L02Module> placed, out List<StudioSpectator> list)
        {
            list = new List<StudioSpectator>();
            var ctrl = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(SpectatorController);
            var chars = AssetDatabase.FindAssets("t:Prefab SM_Gen_Chr_", new[] { CharactersDir.TrimEnd('/') })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(p => !p.Contains("Skeleton") && !p.Contains("Charred") && !p.Contains("Underwear") && !p.Contains("Robot"))
                .OrderBy(p => p).Select(AssetDatabase.LoadAssetAtPath<GameObject>).Where(g => g != null).ToList();
            var aud = new GameObject("Audience (presentation only, no colliders)").transform;
            aud.SetParent(root, false);
            var rng = new System.Random(2811);
            int k = 0;
            foreach (var m in placed)
            {
                if (m.isStartPad) continue;
                var mt = m.transform;
                foreach (float side in new[] { -1f, 1f })
                {
                    if ((m.difficulty + (side > 0 ? 1 : 0)) % 2 == 1 && m.moduleId != "L02-M05" && m.moduleId != "L02-M01") continue; // alternate sides; both sides at the start and the finish
                    var stand = new GameObject($"Stand {m.moduleId} {(side < 0 ? "L" : "R")}").transform;
                    stand.SetParent(aud, false);
                    stand.position = mt.TransformPoint(new Vector3(side * (W * 0.5f + 6.2f), 0f, m.length * 0.5f));
                    stand.rotation = Quaternion.Euler(0f, side < 0 ? 90f : -90f, 0f); // faces the course
                    float len = Mathf.Min(14f, m.length - 4f);
                    for (int tier = 0; tier < 3; tier++)
                    {
                        float back = tier * 1.4f, h = 1.2f + tier * 0.8f;
                        Box(stand, "Tier", new Vector3(0f, h * 0.5f - 0.5f, -back), new Vector3(len, h, 1.4f), tier % 2 == 0 ? DeepPurple : Purple, false);
                        Box(stand, "TierEdge", new Vector3(0f, h - 0.5f, -back + 0.66f), new Vector3(len, 0.08f, 0.1f), Yellow, false);
                        if (tier == 2) continue; // back row: banners instead of people (performance)
                        int per = 5;
                        for (int s = 0; s < per; s++)
                        {
                            if (chars.Count == 0 || ctrl == null) break;
                            var pf = chars[(k * 7 + s * 3 + tier) % chars.Count];
                            var c = (GameObject)PrefabUtility.InstantiatePrefab(pf, stand);
                            c.name = $"Spectator {k:000}";
                            c.transform.localPosition = new Vector3(-len * 0.5f + len * (s + 0.5f) / per + (float)(rng.NextDouble() - 0.5) * 0.4f, h - 0.5f - 0.02f, -back - 0.1f);
                            c.transform.localRotation = Quaternion.identity;
                            foreach (var col in c.GetComponentsInChildren<Collider>(true)) UnityEngine.Object.DestroyImmediate(col);
                            var an = c.GetComponentInChildren<Animator>();
                            if (an == null) an = c.AddComponent<Animator>();
                            an.runtimeAnimatorController = ctrl;
                            an.applyRootMotion = false;
                            an.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
                            foreach (var r in c.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                            var spec = an.gameObject.GetComponent<StudioSpectator>() ?? an.gameObject.AddComponent<StudioSpectator>();
                            spec.animator = an;
                            spec.restPhase = (float)rng.NextDouble();
                            spec.restSpeed = 0.9f + (float)rng.NextDouble() * 0.2f;
                            list.Add(spec);
                            k++;
                        }
                    }
                    Box(stand, "Roof", new Vector3(0f, 5.2f, -1.6f), new Vector3(len, 0.25f, 4.4f), Magenta, false);
                    for (int b = 0; b < 3; b++) Box(stand, "Banner", new Vector3(-len * 0.33f + b * len * 0.33f, 3.6f, -3.0f), new Vector3(1.6f, 2.2f, 0.08f), b % 2 == 0 ? Pink : Yellow, false);
                    for (int l = 0; l < 4; l++) Box(stand, "Floodlight", new Vector3(-len * 0.38f + l * len * 0.25f, 5.45f, -0.2f), new Vector3(0.7f, 0.45f, 0.45f), White, false);
                }
            }
            return list.Count;
        }

        static string Hash(string s)
        {
            using (var md5 = MD5.Create())
                return BitConverter.ToString(md5.ComputeHash(Encoding.UTF8.GetBytes(s))).Replace("-", "").ToLowerInvariant();
        }

        static DeathDebtLevelDefinition BuildLevelAsset(CourseSpec spec, Level02Config cfg, List<L02Module> placed, StringBuilder sb)
        {
            var lv = AssetDatabase.LoadAssetAtPath<DeathDebtLevelDefinition>(spec.levelAssetPath);
            if (lv == null)
            {
                // NPC-005 courses copy the OPENING course's level asset (its rules, damage and the 15,000 TEMP payout), so every
                // course plays under the same economy and health rules; L02 copies G4 MG1 as before.
                var src = spec == L02Spec ? AssetDatabase.LoadAssetAtPath<DeathDebtLevelDefinition>(SourceLevelPath)
                                          : AssetDatabase.LoadAssetAtPath<DeathDebtLevelDefinition>(LevelAssetPath);
                lv = UnityEngine.Object.Instantiate(src);
                lv.levelId = Hash(spec.levelIdSeed).Substring(0, 32);
                lv.displayName = spec.levelDisplayName;
                lv.economy.briefing = "";
                AssetDatabase.CreateAsset(lv, spec.levelAssetPath);
                sb.AppendLine($"created {spec.levelAssetPath} (rules / damage / economy copied from {(spec == L02Spec ? "G4_MG1_Survival" : "the Level 02 asset")}; TEMP)");
            }
            // Generated sections. Cannons: ALL records are regenerated from the sockets (QA info: records copied from G4 MG1 would build
            // idle ART03 cannons at the ART03 wall during Level 02). Rules, damage overrides and economy are kept.
            lv.cannons.Clear();
            lv.hazards.waves.Clear();
            lv.markers.RemoveAll(mk => mk == null || mk.label == Level02Controller.FinalMarkerLabel);
            int cannons = 0;
            foreach (var m in placed)
            {
                if (m.isStartPad) continue;
                var wave = new LevelWave { waveId = m.moduleId, label = m.displayName, enabled = true, mode = WaveMode.Authored, activeSeconds = 24f, maxActive = 12, spawnInterval = 2f, firstSpawnDelay = 0f };
                var groups = new Dictionary<string, SpawnGroup>();
                foreach (var s in m.GetComponentsInChildren<L02CannonSocket>(true))
                {
                    if (s.hazard == null) continue;
                    string path = m.moduleId + "/" + s.name;
                    string cid = Hash("cannon:" + path);
                    lv.cannons.Add(new PlacedCannon
                    {
                        cannonId = cid, enabled = true, label = $"L02 {m.moduleId} {s.name.Replace("CannonSocket ", "")}", hazard = s.hazard, family = s.hazard.kind,
                        position = s.transform.position, mountEuler = s.MountEuler,
                    });
                    if (!groups.TryGetValue(s.group ?? "", out var g))
                    {
                        g = new SpawnGroup { groupId = Hash("group:" + m.moduleId + s.group), name = s.group, enabled = true, startTime = 0f };
                        groups[s.group ?? ""] = g;
                        wave.groups.Add(g);
                    }
                    g.spawners.Add(new LevelSpawner
                    {
                        spawnerId = Hash("spawner:" + path), enabled = true, hazard = s.hazard, cannonId = cid,
                        delay = s.firstShotDelay, interval = s.interval, count = 0, duration = 24f, maxActive = s.maxActive, warningDuration = s.warningOverride,
                    });
                    cannons++;
                }
                lv.hazards.waves.Add(wave);
            }
            var last = placed.LastOrDefault(p => !p.isStartPad);
            if (last != null && last.finalZone != null)
            {
                var fz = last.finalZone.position;
                lv.markers.Add(new ObjectiveMarker { markerId = Hash("marker:final"), label = Level02Controller.FinalMarkerLabel, kind = ObjectiveMarkerKind.ControlZone, position = new Vector2(fz.x, fz.z), radius = last.finalZoneRadius });
            }
            lv.arena = null; // validation-only reference to ART03's 13 m radius; Level 02 is elsewhere
            lv.objective.type = Core.Objectives.ObjectiveType.Survival;
            lv.objective.timeLimitSeconds = cfg.totalSeconds; // the runtime copy sets the real objective from the config (DR-08)
            EditorUtility.SetDirty(lv);
            AssetDatabase.SaveAssetIfDirty(lv);
            sb.AppendLine($"level asset: {cannons} placed cannons in {lv.hazards.waves.Count} phase waves; final-area marker {(last != null && last.finalZone != null ? "yes" : "NO")}");
            return lv;
        }

        // ===================================================================================== validation

        public static string Validate() => Validate(L02Spec);

        public static string Validate(CourseSpec spec)
        {
            var sb = new StringBuilder($"[NPC003] Course {spec.courseId} validation\n");
            var cfg = AssetDatabase.LoadAssetAtPath<Level02Config>(spec.configPath);
            if (cfg == null) return sb.Append("FAIL: no config\n").ToString();
            var p = cfg.ValidatePacing();
            sb.AppendLine(p == null ? $"PASS pacing: enabled phases total {cfg.EnabledSeconds:0.#} s = {cfg.totalSeconds:0} s" : "FAIL pacing: " + p);
            var counts = new List<int>();
            foreach (var e in cfg.sequence)
            {
                if (e == null || !e.enabled || e.module == null) continue;
                var m = e.module;
                counts.Add(m.hazardGroups.Count);
                var issues = new List<string>();
                if (m.holdNode == null) issues.Add("no hold node");
                if (m.entryNodes.Count == 0) issues.Add("no entry nodes");
                var nodes = m.GetComponentsInChildren<L02RouteNode>(true);
                var seen = new HashSet<L02RouteNode>();
                var q = new Queue<L02RouteNode>(m.entryNodes.Where(n => n != null));
                while (q.Count > 0) { var n = q.Dequeue(); if (!seen.Add(n)) continue; foreach (var s in n.next) if (s != null && s.transform.IsChildOf(m.transform)) q.Enqueue(s); }
                if (m.holdNode != null && !seen.Contains(m.holdNode)) issues.Add("hold node unreachable from the entry");
                int unreached = nodes.Count(n => !seen.Contains(n));
                if (unreached > 0) issues.Add($"{unreached} node(s) unreachable");
                foreach (var n in nodes)
                {
                    if ((n.kind == L02NodeKind.PlatformBoard || n.kind == L02NodeKind.PlatformRide) && n.mover == null) issues.Add($"{n.nodeId}: no mover");
                    if (n.kind == L02NodeKind.SweeperCross && n.rotator == null) issues.Add($"{n.nodeId}: no rotator");
                    if (n.kind == L02NodeKind.Door && n.door == null) issues.Add($"{n.nodeId}: no door");
                }
                var sockets = m.GetComponentsInChildren<L02CannonSocket>(true);
                foreach (var s in sockets)
                {
                    if (s.hazard == null) issues.Add($"{s.name}: no hazard");
                    if (!m.hazardGroups.Any(g => g.label == s.group)) issues.Add($"{s.name}: group '{s.group}' not listed in hazardGroups");
                }
                if (m.exitGate == null && m.finalZone == null) issues.Add("no exit gate");
                sb.AppendLine($"{(issues.Count == 0 ? "PASS" : "FAIL")} {m.moduleId} {m.displayName}: {m.hazardGroups.Count} hazard group(s), {sockets.Length} cannon socket(s), {nodes.Length} route nodes, phase {e.phaseSeconds:0} s{(issues.Count > 0 ? " — " + string.Join("; ", issues) : "")}");
            }
            if (!string.IsNullOrEmpty(spec.expectedHazardDistribution))
                sb.AppendLine($"hazard distribution {string.Join("/", counts)} = {counts.Sum()} groups (target {spec.expectedHazardDistribution}): {(string.Join("/", counts) == spec.expectedHazardDistribution ? "PASS" : "DIFFERENT")}");
            else sb.AppendLine($"hazard distribution {string.Join("/", counts)} = {counts.Sum()} groups");
            sb.AppendLine(counts.Count == 5 ? "PASS five playable modules (HCD 07-08)" : $"FAIL {counts.Count} playable modules (HCD 07-08 requires five)");
            sb.Append(Npc005Coverage.ConfigNote());
            var last = cfg.sequence.LastOrDefault(e => e != null && e.enabled && e.module != null);
            sb.AppendLine(last != null && last.module.finalZone != null ? $"PASS final area in {last.module.moduleId}" : "WARN last module has no final area (completion falls back to the timer)");
            var lv = AssetDatabase.LoadAssetAtPath<DeathDebtLevelDefinition>(spec.levelAssetPath);
            sb.AppendLine(lv != null ? $"level asset: {lv.cannons.Count(c => c.label.StartsWith("L02 "))} generated cannons, {lv.hazards.waves.Count} waves" : "level asset missing (Rebuild the course)");
            return sb.ToString();
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            var parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
        }
    }
}
