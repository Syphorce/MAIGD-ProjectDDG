using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DeathDebt.Experimental.CourseKit.Editor
{
    /// <summary>
    /// One-time wiring tool for the protected working copy of the HCD's ProBuilder course (TNC-MGPS-002).
    /// It creates the reusable piece prefabs (if missing), places instances of them around the authored
    /// geometry and records every change in a ledger. It refuses to run on any scene except the candidate,
    /// creates missing objects only, and never overwrites a value on an object that already exists
    /// (so Inspector tuning survives a re-run). It does not save the scene; the caller does.
    /// </summary>
    public static partial class CourseCandidateBuilder
    {
        public const string CandidatePath = "Assets/DeathDebt/Scenes/Experimental Scenes/TNC_HCDLevel01_Integrated_Candidate.unity";
        public const string OriginalPath = "Assets/DeathDebt/Scenes/Experimental Scenes/TNC_ENV01_StagingSlice.unity";
        public const string KitRoot = "Assets/DeathDebt/Experimental/CourseKit";
        public const string HcdRootName = "HCD Level Design #1";
        public const string CourseRootName = "MGPS_Course";

        /// <summary>Travel runs from +X to -X. Yaw 270 faces -X.</summary>
        const float FaceTravel = 270f;
        static StringBuilder ledger;
        static int created, changed;

        [MenuItem("Death Debt/Course Kit/HCD Level 01/Wire Candidate Scene (I1-I6)")]
        public static void BuildAllMenu()
        {
            Debug.Log(Build(6));
        }

        /// <summary>Wire increments 1..<paramref name="upToIncrement"/>. Returns the ledger text of this run.</summary>
        public static string Build(int upToIncrement)
        {
            var scene = SceneManager.GetActiveScene();
            if (scene.path != CandidatePath)
                throw new InvalidOperationException("CourseCandidateBuilder only runs on " + CandidatePath + " (active: " + scene.path + "). The HCD original is never edited.");
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Exit Play Mode first.");

            ledger = new StringBuilder();
            created = changed = 0;
            ledger.AppendLine("# CourseCandidateBuilder run " + DateTime.UtcNow.ToString("u") + " upToIncrement=" + upToIncrement);
            ledger.AppendLine("KIND\tOBJECT\tPROPERTY\tBEFORE\tAFTER\tWHY");

            Physics.SyncTransforms();
            var ctx = new Ctx(scene);
            StageFoundation(ctx);
            if (upToIncrement >= 2) StageHud(ctx);
            if (upToIncrement >= 3) StageMovers(ctx);
            if (upToIncrement >= 4) StageImpacts(ctx);
            if (upToIncrement >= 5) StageCarryAndReward(ctx);
            if (upToIncrement >= 6) StageModules(ctx);
            StageRunReferences(ctx);

            EditorSceneManager.MarkSceneDirty(scene);
            ledger.AppendLine("# created=" + created + " changed=" + changed);
            string text = ledger.ToString();
            try
            {
                string dir = ReportDir();
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "CandidateBuilder_Ledger.tsv"), text);
            }
            catch (Exception e) { Debug.LogWarning("CourseCandidateBuilder: could not write the ledger file: " + e.Message); }
            return text;
        }

        /// <summary>
        /// Engineering iteration tool (no menu on purpose): throws away the candidate scene's content, copies the
        /// HCD original's bytes over it (the original is only read), wires it again and saves it.
        /// NEVER use this once the HCD has started tuning the candidate in the Inspector: those edits would be lost.
        /// </summary>
        public static string RebuildFromOriginal(string confirm, int upToIncrement)
        {
            if (confirm != "DISCARD-CANDIDATE") throw new InvalidOperationException("Pass \"DISCARD-CANDIDATE\" to confirm that the candidate scene may be replaced.");
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Exit Play Mode first.");
            for (int i = 0; i < SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i).isDirty) throw new InvalidOperationException("A loaded scene has unsaved changes: " + SceneManager.GetSceneAt(i).path);

            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            File.Copy(Path.GetFullPath(OriginalPath), Path.GetFullPath(CandidatePath), true);
            AssetDatabase.ImportAsset(CandidatePath, ImportAssetOptions.ForceUpdate);
            try { File.Delete(Path.Combine(ReportDir(), "CandidateBuilder_Ledger.tsv")); } catch (Exception) { }
            EditorSceneManager.OpenScene(CandidatePath, OpenSceneMode.Single);
            string text = Build(upToIncrement);
            EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
            return text;
        }

        // =================================================================================================
        // Context and helpers
        // =================================================================================================
        sealed class Ctx
        {
            public Scene scene;
            public Transform hcd;
            public Transform course;
            public FirstPersonPlayerMotor motor;
            public GameObject player;
            public PlayerHealth health;
            public InputRouter input;
            public PauseController pause;
            public RestartController restart;
            public CourseRuleset ruleset;
            public CourseRun run;
            public CourseActor actor;
            public readonly List<CourseCheckpoint> checkpoints = new List<CourseCheckpoint>();
            /// <summary>Pieces per HCD section name, for the module metadata.</summary>
            public readonly Dictionary<string, List<CoursePiece>> sectionPieces = new Dictionary<string, List<CoursePiece>>();

            public Ctx(Scene s)
            {
                scene = s;
                var hcdGo = FindRoot(s, HcdRootName);
                if (hcdGo == null) throw new InvalidOperationException("Scene has no '" + HcdRootName + "' root.");
                hcd = hcdGo.transform;
                motor = UnityEngine.Object.FindFirstObjectByType<FirstPersonPlayerMotor>(FindObjectsInactive.Include);
                if (motor == null) throw new InvalidOperationException("No FirstPersonPlayerMotor in the scene.");
                player = motor.gameObject;
                health = UnityEngine.Object.FindFirstObjectByType<PlayerHealth>(FindObjectsInactive.Include);
                input = UnityEngine.Object.FindFirstObjectByType<InputRouter>(FindObjectsInactive.Include);
                pause = UnityEngine.Object.FindFirstObjectByType<PauseController>(FindObjectsInactive.Include);
                restart = UnityEngine.Object.FindFirstObjectByType<RestartController>(FindObjectsInactive.Include);
            }

            /// <summary>Finds an HCD object by walking child names (names may contain characters Transform.Find dislikes).</summary>
            public Transform Hcd(params string[] names)
            {
                Transform t = hcd;
                foreach (var n in names)
                {
                    Transform next = null;
                    foreach (Transform ch in t) if (ch.name == n) { next = ch; break; }
                    if (next == null) throw new InvalidOperationException("HCD object not found: " + string.Join(" > ", names) + " (missing '" + n + "')");
                    t = next;
                }
                return t;
            }

            public Transform Group(string name)
            {
                return Child(course, name).transform;
            }

            public void AddPiece(string section, CoursePiece p)
            {
                if (p == null) return;
                List<CoursePiece> list;
                if (!sectionPieces.TryGetValue(section, out list)) { list = new List<CoursePiece>(); sectionPieces[section] = list; }
                if (!list.Contains(p)) list.Add(p);
            }
        }

        static GameObject FindRoot(Scene s, string name)
        {
            foreach (var go in s.GetRootGameObjects()) if (go.name == name) return go;
            return null;
        }

        static Transform FindChild(Transform parent, string name)
        {
            if (parent == null) return null;
            foreach (Transform ch in parent) if (ch.name == name) return ch;
            return null;
        }

        static string PathOf(Transform t)
        {
            string s = t.name;
            while (t.parent != null) { t = t.parent; s = t.name + " > " + s; }
            return s;
        }

        static string V(Vector3 v) { return v.x.ToString("F3") + "," + v.y.ToString("F3") + "," + v.z.ToString("F3"); }

        static void Log(string kind, UnityEngine.Object target, string property, string before, string after, string why)
        {
            string path = target is Component c ? PathOf(c.transform) + " <" + target.GetType().Name + ">"
                : target is GameObject g ? PathOf(g.transform)
                : target != null ? AssetDatabase.GetAssetPath(target) : "-";
            ledger.AppendLine(kind + "\t" + path + "\t" + property + "\t" + before + "\t" + after + "\t" + why);
            if (kind == "CREATE") created++; else changed++;
        }

        static void Dirty(UnityEngine.Object o)
        {
            if (o == null) return;
            EditorUtility.SetDirty(o);
            if (PrefabUtility.IsPartOfPrefabInstance(o)) PrefabUtility.RecordPrefabInstancePropertyModifications(o);
        }

        /// <summary>Find a direct child by name or create an empty one (identity local transform).</summary>
        static GameObject Child(Transform parent, string name)
        {
            return Child(parent, name, out _);
        }

        static GameObject Child(Transform parent, string name, out bool isNew)
        {
            var t = FindChild(parent, name);
            if (t != null) { isNew = false; return t.gameObject; }
            var go = new GameObject(name);
            if (parent != null) go.transform.SetParent(parent, false);
            isNew = true;
            if (ledger != null && parent != null && parent.gameObject.scene.IsValid())
                Log("CREATE", go, "GameObject", "-", "created", "course wiring");
            return go;
        }

        static T Ensure<T>(GameObject go, out bool isNew) where T : Component
        {
            var c = go.GetComponent<T>();
            if (c != null) { isNew = false; return c; }
            c = go.AddComponent<T>();
            isNew = true;
            if (go.scene.IsValid()) Log("CREATE", c, "Component", "-", "added", "course wiring");
            return c;
        }

        static T Ensure<T>(GameObject go) where T : Component
        {
            return Ensure<T>(go, out _);
        }

        static void SetWorld(Transform t, Vector3 position, float yaw)
        {
            t.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
            Dirty(t);
        }

        static void SetBox(BoxCollider b, Vector3 center, Vector3 size, bool trigger)
        {
            b.isTrigger = trigger;
            b.center = center;
            b.size = size;
            Dirty(b);
        }

        static string ReportDir()
        {
            string pref = EditorPrefs.GetString("DeathDebt.TestReportDir", "");
            if (!string.IsNullOrEmpty(pref) && Directory.Exists(pref)) return pref;
            return Path.Combine(Directory.GetCurrentDirectory(), "Library", "CourseKit");
        }

        static void EnsureFolder(string assetFolder)
        {
            if (AssetDatabase.IsValidFolder(assetFolder)) return;
            string parent = Path.GetDirectoryName(assetFolder).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(assetFolder));
        }

        /// <summary>Load-or-create a material. Unlit for glows and markers, Lit for solid shapes that need shading.</summary>
        static Material Mat(string name, Color color, bool unlit)
        {
            EnsureFolder(KitRoot + "/Materials");
            string path = KitRoot + "/Materials/" + name + ".mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m != null) return m;
            var shader = Shader.Find(unlit ? "Universal Render Pipeline/Unlit" : "Universal Render Pipeline/Lit");
            m = new Material(shader) { name = name };
            m.SetColor("_BaseColor", color);
            if (m.HasProperty("_Color")) m.SetColor("_Color", color);
            if (!unlit && m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.15f);
            AssetDatabase.CreateAsset(m, path);
            AssetDatabase.SaveAssetIfDirty(m);
            if (ledger != null) Log("CREATE", m, "Material", "-", (unlit ? "URP Unlit " : "URP Lit ") + color, "course marker material");
            return m;
        }

        static Material MatStart { get { return Mat("CK_StartGlow_Unlit", new Color(0.1f, 0.9f, 0.35f, 1f), true); } }
        static Material MatFinish { get { return Mat("CK_Finish_Unlit", new Color(1.6f, 1.15f, 0.3f, 1f), true); } }
        static Material MatFloorHazard { get { return Mat("CK_FloorHazard_Unlit", new Color(0.55f, 0.06f, 0.05f, 1f), true); } }
        static Material MatWarning { get { return Mat("CK_Warning_Unlit", new Color(1.8f, 0.5f, 0.05f, 1f), true); } }
        static Material MatHazard { get { return Mat("CK_Hazard_Lit", new Color(0.85f, 0.12f, 0.08f, 1f), false); } }
        static Material MatCube { get { return Mat("CK_TumbleCube_Lit", new Color(0.95f, 0.45f, 0.05f, 1f), false); } }
        static Material MatDoor { get { return Mat("CK_Door_Lit", new Color(0.15f, 0.4f, 0.9f, 1f), false); } }
        static Material MatPad { get { return Mat("CK_BouncePad_Lit", new Color(0.05f, 0.75f, 0.7f, 1f), false); } }
        static Material MatHelper { get { return Mat("CK_HelperStep_Lit", new Color(0.55f, 0.55f, 0.6f, 1f), false); } }
        static Material MatSphere { get { return Mat("CK_Sphere_Lit", new Color(0.95f, 0.8f, 0.15f, 1f), false); } }

        /// <summary>A flat, collider-free quad whose face points along the holder's local +Y.</summary>
        static GameObject FlatQuad(Transform parent, string name, Vector3 localCenter, Vector2 sizeXZ, Material mat)
        {
            var holder = new GameObject(name);
            holder.transform.SetParent(parent, false);
            holder.transform.localPosition = localCenter;
            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            UnityEngine.Object.DestroyImmediate(quad.GetComponent<Collider>());
            quad.name = "Quad";
            quad.transform.SetParent(holder.transform, false);
            quad.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            quad.transform.localScale = new Vector3(sizeXZ.x, sizeXZ.y, 1f);
            var r = quad.GetComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return holder;
        }

        static void SetActiveLogged(GameObject go, bool active, string why)
        {
            if (go == null || go.activeSelf == active) return;
            Log("CHANGE", go, "activeSelf", go.activeSelf.ToString(), active.ToString(), why);
            go.SetActive(active);
            Dirty(go);
        }

        // ---- prefab-backed pieces ----------------------------------------------------------------------
        /// <summary>Returns the reusable prefab, building it from <paramref name="template"/> the first time.</summary>
        static GameObject Prefab(string prefabName, Func<GameObject> template)
        {
            EnsureFolder(KitRoot + "/Prefabs");
            string path = KitRoot + "/Prefabs/" + prefabName + ".prefab";
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (asset != null) return asset;
            var temp = template();
            temp.name = prefabName;
            asset = PrefabUtility.SaveAsPrefabAsset(temp, path);
            UnityEngine.Object.DestroyImmediate(temp);
            if (ledger != null) Log("CREATE", asset, "Prefab", "-", "created", "reusable game piece");
            return asset;
        }

        /// <summary>Find the named child or place a linked instance of the prefab there.</summary>
        static GameObject Piece(GameObject prefab, Transform parent, string instanceName, out bool isNew)
        {
            var t = FindChild(parent, instanceName);
            if (t != null) { isNew = false; return t.gameObject; }
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            go.name = instanceName;
            isNew = true;
            Log("CREATE", go, "PrefabInstance", "-", prefab.name, "course wiring");
            return go;
        }

        // =================================================================================================
        // Stage 1: foundation (I1 + I2 infrastructure)
        // =================================================================================================
        static void StageFoundation(Ctx c)
        {
            // ---- settings asset (never overwritten) ----
            EnsureFolder(KitRoot + "/Data");
            string rulesetPath = KitRoot + "/Data/HCDLevel01_CourseRuleset.asset";
            c.ruleset = AssetDatabase.LoadAssetAtPath<CourseRuleset>(rulesetPath);
            if (c.ruleset == null)
            {
                c.ruleset = ScriptableObject.CreateInstance<CourseRuleset>();
                AssetDatabase.CreateAsset(c.ruleset, rulesetPath);
                AssetDatabase.SaveAssetIfDirty(c.ruleset);
                Log("CREATE", c.ruleset, "CourseRuleset", "-", "defaults (all TEMP)", "race rules, impact tiers, bonus");
            }

            // ---- the mission slice systems are switched off in this working copy only ----
            SetActiveLogged(FindRoot(c.scene, "ENV02_MissionHub"), false, "mission hub (digit keys, station pads, hub teleport) would fight the course controller");
            SetActiveLogged(FindRoot(c.scene, "MovementV1_Staging"), false, "its fall reset below y -10 teleports to the mission hub; F8-F11 lab keys");
            var slice = FindRoot(c.scene, "TNC_ENV01_Slice");
            if (slice != null)
                foreach (Transform t in slice.transform)
                    if (t.name.StartsWith("Start At Spawn Point")) SetActiveLogged(t.gameObject, false, "teleports the player to the mission spawn on Play");
            var legacyRun = UnityEngine.Object.FindFirstObjectByType<RunStateMachine>(FindObjectsInactive.Include);
            if (legacyRun != null && legacyRun.enabled)
            {
                Log("CHANGE", legacyRun, "enabled", "True", "False", "Space/LMB must not start a mission; no Intro, hazard spawner, debt or intermission flow in the course");
                legacyRun.enabled = false;
                Dirty(legacyRun);
            }

            // ---- course root and groups ----
            var rootGo = FindRoot(c.scene, CourseRootName);
            if (rootGo == null)
            {
                rootGo = new GameObject(CourseRootName);
                SceneManager.MoveGameObjectToScene(rootGo, c.scene);
                Log("CREATE", rootGo, "GameObject", "-", "created", "holds the objects this order added, so the HCD hierarchy stays readable");
            }
            c.course = rootGo.transform;
            Child(c.course, "HOW TO - Play, climb the stairs, (optional) E picks up the sphere, drop into the lane, stand in the green zone 3 s. Backspace restarts the course, R returns to the checkpoint, ] and [ jump between practice stations, L shows the keys.");

            // ---- player facade ----
            bool actorNew;
            c.actor = Ensure<CourseActor>(c.player, out actorNew);
            if (actorNew)
            {
                c.actor.motor = c.motor;
                c.actor.health = c.health;
                c.actor.pause = c.pause;
                c.actor.ruleset = c.ruleset;
                Dirty(c.actor);
            }

            // ---- race controller ----
            var runGo = Child(c.course, "Run (course rules live on the CourseRun component)");
            bool runNew;
            c.run = Ensure<CourseRun>(runGo, out runNew);
            if (runNew)
            {
                c.run.ruleset = c.ruleset;
                c.run.actor = c.actor;
                c.run.health = c.health;
                c.run.input = c.input;
                c.run.pause = c.pause;
                c.run.restart = c.restart;
                c.run.map = UnityEngine.Object.FindFirstObjectByType<TacticalMapPresenter>(FindObjectsInactive.Include);
                Dirty(c.run);
            }

            // ---- checkpoints / practice stations (travel order) ----
            var cps = c.Group("Checkpoints (gates + respawn points, travel order)");
            c.checkpoints.Clear();
            //                     id       label                        order respawn feet                           gate centre                           gate size
            AddCheckpoint(c, cps, "CP-00", "00 Spawn",                    0, new Vector3(59.30f, 0.05f, 52.09f),  new Vector3(59.30f, 1.50f, 52.09f), new Vector3(0.2f, 0.2f, 0.2f), false);
            AddCheckpoint(c, cps, "CP-02", "02 Bonus Objective",          1, new Vector3(50.50f, 3.05f, 50.20f),  new Vector3(50.50f, 4.20f, 52.01f), new Vector3(1.0f, 2.2f, 7.9f), true);
            AddCheckpoint(c, cps, "CP-01", "01 Starting Lane",            2, new Vector3(48.00f, 0.05f, 52.01f),  new Vector3(48.50f, 1.50f, 52.01f), new Vector3(2.5f, 3.0f, 7.9f), true);
            AddCheckpoint(c, cps, "CP-03", "03 Fake Door Maze",           3, new Vector3(40.60f, 0.05f, 52.01f),  new Vector3(40.30f, 1.50f, 52.01f), new Vector3(0.6f, 3.0f, 7.9f), true);
            AddCheckpoint(c, cps, "CP-04", "04 Sweeping Lane",            4, new Vector3(29.75f, 0.05f, 52.01f),  new Vector3(30.40f, 1.50f, 52.01f), new Vector3(0.6f, 3.0f, 7.9f), true);
            AddCheckpoint(c, cps, "CP-05", "05 Floating Platforms",       5, new Vector3(20.80f, 0.05f, 50.00f),  new Vector3(21.00f, 1.50f, 52.01f), new Vector3(0.6f, 3.0f, 7.9f), true);
            AddCheckpoint(c, cps, "CP-06", "06 Floating Platforms Rev",   6, new Vector3(7.75f, 2.25f, 54.00f),   new Vector3(10.00f, 3.60f, 52.01f), new Vector3(0.6f, 6.0f, 7.9f), true);
            AddCheckpoint(c, cps, "CP-07", "07 Bouncing Drum Pads",       7, new Vector3(2.05f, 0.85f, 54.00f),   new Vector3(0.10f, 3.60f, 52.01f),  new Vector3(0.6f, 6.0f, 7.9f), true);
            AddCheckpoint(c, cps, "CP-08", "08 Drum Pads Reversed",       8, new Vector3(-13.05f, 2.30f, 51.91f), new Vector3(-9.85f, 4.30f, 52.01f), new Vector3(0.6f, 7.0f, 7.9f), true);
            AddCheckpoint(c, cps, "CP-09", "09 Checkered Lane",           9, new Vector3(-20.80f, 0.05f, 53.00f), new Vector3(-20.30f, 2.50f, 52.01f), new Vector3(0.6f, 5.0f, 7.9f), true);
            AddCheckpoint(c, cps, "CP-10", "10 45 Degree Incline",       10, new Vector3(-28.80f, 0.05f, 52.75f), new Vector3(-29.60f, 1.50f, 52.01f), new Vector3(0.6f, 3.0f, 7.9f), true);
            AddCheckpoint(c, cps, "CP-11", "11 Finish Lane",             11, new Vector3(-45.00f, 14.05f, 52.01f), new Vector3(-44.40f, 15.50f, 52.01f), new Vector3(0.6f, 3.0f, 7.9f), true);

            // ---- start zone (inside the Starting Lane) ----
            var zones = c.Group("Start and Finish");
            bool isNew;
            var startGo = Piece(Prefab("GP_StartZone", TemplateStartZone), zones, "GP_StartZone (stand here 3 s)", out isNew);
            var start = startGo.GetComponent<CourseStartZone>();
            if (isNew)
            {
                SetWorld(startGo.transform, new Vector3(45.0f, 0f, 52.01f), 0f);
                start.pieceId = "01-START-ZONE";
                start.checkpoint = FindCheckpoint(c, "CP-01");
                Dirty(start);
            }
            c.AddPiece("Starting Lane", start);

            // ---- finish zone (the Finish Lane tile) ----
            var finishGo = Piece(Prefab("GP_FinishZone", TemplateFinishZone), zones, "GP_FinishZone", out isNew);
            var finish = finishGo.GetComponent<CourseFinishZone>();
            if (isNew)
            {
                SetWorld(finishGo.transform, new Vector3(-49.5f, 14f, 52.01f), 0f);
                finish.pieceId = "11-FINISH-ZONE";
                Dirty(finish);
            }
            c.AddPiece("Finish Lane", finish);

            // ---- fall zones ----
            var falls = c.Group("Fall Zones (return to checkpoint)");
            var voidZone = AddFallZone(falls, "GP_FallZone Void (under and around the whole course)", "00-FALL-VOID",
                new Vector3(2f, -7f, 52f), new Vector3(140f, 6f, 44f), "Fell off the course", true, out _);
            c.AddPiece("Checkered Lane", voidZone);
            AddFallZone(falls, "GP_FallZone WallTop South (z 47 wall, sections 03 to 09)", "00-FALL-WALL-S",
                new Vector3(5.1f, 1.75f, 47.45f), new Vector3(69.8f, 1.4f, 1.0f), "Left the lane (the wall top is out of bounds)", false, out _);
            AddFallZone(falls, "GP_FallZone WallTop North (z 57 wall, sections 03 to 09)", "00-FALL-WALL-N",
                new Vector3(5.1f, 1.75f, 56.60f), new Vector3(69.8f, 1.4f, 1.06f), "Left the lane (the wall top is out of bounds)", false, out _);
            bool floorNew;
            var floor = AddFallZone(falls, "GP_FallZone Floor 05 to 08 (HCD DECISION - untick this object to make the floor under the platforms and pads safe)", "05-08-FALL-FLOOR",
                new Vector3(0.05f, 0.16f, 52.01f), new Vector3(38.9f, 0.28f, 7.9f), "Touched the red floor (out of bounds in sections 05-08)", false, out floorNew);
            if (floorNew)
            {
                var red = FlatQuad(floor.transform, "RedFloor (visual only)", new Vector3(0f, -0.135f, 0f), new Vector2(38.9f, 7.9f), MatFloorHazard);
                Log("CREATE", red, "GameObject", "-", "red floor quad 38.9 x 7.9 m at y 0.025", "shows which floor is out of bounds");
            }

            // ---- bounce pads (I1) ----
            StagePads(c);

            // ---- player start pose (edit-time convenience; CourseRun places the player on Play) ----
            var spawn = FindCheckpoint(c, "CP-00");
            if (spawn != null && (c.player.transform.position - spawn.RespawnPosition).sqrMagnitude > 0.01f)
            {
                Log("CHANGE", c.player.transform, "position/yaw", V(c.player.transform.position) + " yaw " + c.player.transform.eulerAngles.y.ToString("F0"),
                    V(spawn.RespawnPosition) + " yaw " + FaceTravel.ToString("F0"), "player starts at the HCD pawn marker, facing the course");
                c.player.transform.SetPositionAndRotation(spawn.RespawnPosition, Quaternion.Euler(0f, FaceTravel, 0f));
                Dirty(c.player.transform);
            }
        }

        static CourseCheckpoint FindCheckpoint(Ctx c, string id)
        {
            foreach (var cp in c.checkpoints) if (cp != null && cp.pieceId == id) return cp;
            return null;
        }

        static void AddCheckpoint(Ctx c, Transform parent, string id, string label, int order, Vector3 respawnFeet, Vector3 gateCenter, Vector3 gateSize, bool showSign)
        {
            bool isNew;
            var go = Piece(Prefab("GP_Station", TemplateStation), parent, "GP_Station " + label, out isNew);
            var cp = go.GetComponent<CourseCheckpoint>();
            if (isNew)
            {
                SetWorld(go.transform, gateCenter, 0f);
                SetBox(go.GetComponent<BoxCollider>(), Vector3.zero, gateSize, true);
                cp.pieceId = id;
                cp.displayName = label;
                cp.order = order;
                Dirty(cp);
                SetWorld(cp.respawnPoint, respawnFeet, FaceTravel);
            }
            c.checkpoints.Add(cp);
        }

        static CourseFallZone AddFallZone(Transform parent, string name, string id, Vector3 center, Vector3 size, string message, bool carryablesLost, out bool isNew)
        {
            var go = Piece(Prefab("GP_FallZone", TemplateFallZone), parent, name, out isNew);
            var z = go.GetComponent<CourseFallZone>();
            if (!isNew) return z;
            SetWorld(go.transform, center, 0f);
            SetBox(go.GetComponent<BoxCollider>(), Vector3.zero, size, true);
            z.pieceId = id;
            z.message = message;
            z.carryablesAreLost = carryablesLost;
            Dirty(z);
            return z;
        }

        // ---- templates (clean, no scene references; saved once as prefabs) -----------------------------
        static GameObject TemplateStation()
        {
            var go = new GameObject("GP_Station");
            var box = go.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = new Vector3(0.6f, 3f, 7.9f);
            var cp = go.AddComponent<CourseCheckpoint>();
            var respawn = new GameObject("Respawn (move me - feet position and facing)");
            respawn.transform.SetParent(go.transform, false);
            respawn.transform.localPosition = new Vector3(0f, -1.45f, 0f);
            cp.respawnPoint = respawn.transform;
            // No world-space sign: TextMesh draws through walls and filled the view in the Play Mode captures.
            // The HUD announces each checkpoint instead.
            return go;
        }

        static GameObject TemplateFallZone()
        {
            var go = new GameObject("GP_FallZone");
            var box = go.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = new Vector3(4f, 1f, 4f);
            go.AddComponent<CourseFallZone>();
            return go;
        }

        static GameObject TemplateStartZone()
        {
            var go = new GameObject("GP_StartZone");
            var box = go.AddComponent<BoxCollider>();   // before the piece: RequireComponent would add a solid default box
            box.isTrigger = true;
            box.center = new Vector3(0f, 1.25f, 0f);
            box.size = new Vector3(4f, 2.5f, 6f);
            var zone = go.AddComponent<CourseStartZone>();
            var glow = FlatQuad(go.transform, "Glow", new Vector3(0f, 0.03f, 0f), new Vector2(4f, 6f), MatStart);
            zone.glow = glow.GetComponentInChildren<MeshRenderer>();
            return go;
        }

        static GameObject TemplateFinishZone()
        {
            var go = new GameObject("GP_FinishZone");
            var box = go.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.center = new Vector3(0f, 1.25f, 0f);
            box.size = new Vector3(9f, 2.5f, 7.9f);
            go.AddComponent<CourseFinishZone>();
            FlatQuad(go.transform, "FinishLine", new Vector3(4.2f, 0.03f, 0f), new Vector2(0.6f, 7.9f), MatFinish);
            return go;
        }

        // =================================================================================================
        // Final pass: CourseRun references that depend on everything else
        // =================================================================================================
        static void StageRunReferences(Ctx c)
        {
            var cps = c.checkpoints.ToArray();
            Array.Sort(cps, (a, b) => a.order.CompareTo(b.order));
            c.run.checkpoints = cps;
            c.run.pieceRoots = new[] { c.course, c.hcd, c.player.transform };
            c.run.startZone = c.course.GetComponentInChildren<CourseStartZone>(true);
            c.run.finishZone = c.course.GetComponentInChildren<CourseFinishZone>(true);
            var pawn = FindChild(c.Hcd("Starting Lane"), "SM_Pawn_Run_Male_01 (6)");
            if (pawn != null && pawn.GetComponent<Renderer>() != null) c.run.hideOnPlay = new[] { pawn.GetComponent<Renderer>() };
            Dirty(c.run);
        }
    }
}
