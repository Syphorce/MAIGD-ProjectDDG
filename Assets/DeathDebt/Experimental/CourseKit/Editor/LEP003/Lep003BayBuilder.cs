// TNC-LEP-003 S03–S07 — the single Unity integrator's bay builder (design 04 §4, X6).
// Builds, idempotently, ONE root "LEP003_ExperimentBay" in the open CharacterLab: the permanent bay shell (entry pad + rails,
// exit apron, catch deck + curbs, transit anchor) and, for every ILep003ExperimentBuilder found by TypeCache, three selectable
// packages (Hazard Solo, Module Solo, Composition), each a CourseHazardLabHost (+ an externally owned CourseRun for the two
// module packages). Nothing outside that root is touched; the scene is saved only when asked. All values TEMP.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using DeathDebt.Experimental.CourseKit;
using Object = UnityEngine.Object;

namespace DeathDebt.Experimental.CourseKit.Lep003Editor
{
    public static class Lep003BayBuilder
    {
        public const string ScenePath = "Assets/DeathDebt/Scenes/Experimental Scenes/CharacterLab.unity";
        public const string RootName = "LEP003_ExperimentBay";
        public const string PrefabFolder = "Assets/DeathDebt/Experimental/CourseKit/Prefabs/LEP003";
        public const string V2Path = "Assets/DeathDebt/Experimental/MovementLab/Profiles/Movement_V2.asset";
        public const string Version = "0.1.0-draft";

        [MenuItem("Death Debt/LEP-003/Build Experiment Bay In Open CharacterLab (no save)")]
        static void MenuBuild() { Debug.Log(Build(false)); }

        [MenuItem("Death Debt/LEP-003/Build Experiment Bay In Open CharacterLab and Save")]
        static void MenuBuildSave() { Debug.Log(Build(true)); }

        [MenuItem("Death Debt/LEP-003/Remove Experiment Bay From Open CharacterLab (no save)")]
        static void MenuRemove() { Debug.Log(Remove(false)); }

        /// <summary>Removes the bay root (rollback of the scene content). Prefabs under PrefabFolder are left for the caller.</summary>
        public static string Remove(bool save)
        {
            var scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath) return "LEP003 remove REFUSED: active scene is " + scene.path;
            if (EditorApplication.isPlayingOrWillChangePlaymode) return "LEP003 remove REFUSED: Play Mode";
            int n = 0;
            foreach (var go in scene.GetRootGameObjects()) if (go.name == RootName) { Object.DestroyImmediate(go); n++; }
            EditorSceneManager.MarkSceneDirty(scene);
            if (save) EditorSceneManager.SaveScene(scene);
            return $"LEP003 remove: {n} root(s) removed, saved={save}";
        }

        /// <summary>Builds everything. Returns the manifest (the caller stores it outside the repo).</summary>
        public static string Build(bool save, string onlyExperimentId = null)
        {
            var log = new StringBuilder();
            var scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath) return "LEP003 build REFUSED: active scene is '" + scene.path + "', expected " + ScenePath;
            if (EditorApplication.isPlayingOrWillChangePlaymode) return "LEP003 build REFUSED: Play Mode";

            var lab = Object.FindFirstObjectByType<HazardLabController>(FindObjectsInactive.Include);
            if (lab == null || lab.motor == null) return "LEP003 build REFUSED: no HazardLabController with a motor in CharacterLab";
            var actor = lab.motor.GetComponent<CourseActor>();
            if (actor == null) return "LEP003 build REFUSED: the lab player has no CourseActor";
            var v2 = AssetDatabase.LoadAssetAtPath<MovementFeelProfile>(V2Path);
            if (v2 == null) return "LEP003 build REFUSED: Movement_V2 not found at " + V2Path;
            var pause = Object.FindFirstObjectByType<PauseController>(FindObjectsInactive.Include);

            EnsureFolder(PrefabFolder);
            foreach (var go in scene.GetRootGameObjects()) if (go.name == RootName) Object.DestroyImmediate(go);
            var root = new GameObject(RootName);
            SceneManager.MoveGameObjectToScene(root, scene);
            log.AppendLine($"LEP003 bay build {DateTime.Now:yyyy-MM-dd HH:mm:ss} scene={scene.path} version={Version}");

            var shell = BuildShell(root.transform, log, out var transit);

            var builders = TypeCache.GetTypesDerivedFrom<ILep003ExperimentBuilder>()
                .Where(t => !t.IsAbstract && !t.IsInterface && t.GetConstructor(Type.EmptyTypes) != null)
                .Select(t => (ILep003ExperimentBuilder)Activator.CreateInstance(t))
                .OrderBy(b => b.ExperimentId, StringComparer.Ordinal).ToList();
            log.AppendLine($"builders found: {builders.Count} [{string.Join(", ", builders.Select(b => b.ExperimentId + " " + b.GetType().Name))}]");
            int packages = 0, failures = 0;

            foreach (var b in builders)
            {
                if (onlyExperimentId != null && b.ExperimentId != onlyExperimentId) continue;
                GameObject prefab = null;
                try
                {
                    var plog = new StringBuilder();
                    prefab = b.BuildModulePrefab(PrefabFolder, plog);
                    log.AppendLine($"[{b.ExperimentId}] module prefab {(prefab != null ? AssetDatabase.GetAssetPath(prefab) : "NULL")}");
                    log.Append(Indent(plog.ToString()));
                }
                catch (Exception e) { failures++; log.AppendLine($"[{b.ExperimentId}] ERROR building module prefab: {e}"); }

                foreach (Lep003PackageKind kind in Enum.GetValues(typeof(Lep003PackageKind)))
                {
                    if (kind != Lep003PackageKind.HazardSolo && prefab == null) { log.AppendLine($"[{b.ExperimentId}] {kind} skipped: no module prefab"); continue; }
                    var ctx = MakePackage(root.transform, b, kind, lab, actor, v2, pause, transit);
                    try
                    {
                        switch (kind)
                        {
                            case Lep003PackageKind.HazardSolo: b.BuildHazardSolo(ctx); break;
                            case Lep003PackageKind.ModuleSolo: b.BuildModuleSolo(ctx, prefab); break;
                            default: b.BuildComposition(ctx, prefab); break;
                        }
                        Finalise(ctx, log);
                        packages++;
                    }
                    catch (Exception e)
                    {
                        failures++;
                        log.AppendLine($"[{ctx.SelectionId}] ERROR in builder, package removed: {e}");
                        Object.DestroyImmediate(ctx.PackageRoot.gameObject);
                    }
                }
            }

            Physics.SyncTransforms();
            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = save && EditorSceneManager.SaveScene(scene);
            log.AppendLine($"LEP003 bay build done: packages={packages} failures={failures} saved={saved}");
            return log.ToString();
        }

        // ---------------------------------------------------------------------------------------------------------------------

        static Transform BuildShell(Transform root, StringBuilder log, out Transform transit)
        {
            var shell = new GameObject("Shell (permanent)").transform;
            shell.SetParent(root, false);
            var mat = ShellMaterial();
            // entry pad x[-4,4] z[14,18], top 0
            Box(shell, "EntryPad", new Vector3(0f, -0.25f, 16f), new Vector3(8f, 0.5f, 4f), mat);
            // rails: south edge and the two sides (outside the module frame); returns to the lab floor are teleport-only.
            // 1.8 m (design 04 said 1.2 m): Movement_V2 jumps 1.4 m, so 1.2 m rails could be cleared (EXP-03 lane, bounded adjustment).
            Box(shell, "EntryRail_S", new Vector3(0f, 0.9f, 13.9f), new Vector3(8.4f, 1.8f, 0.2f), mat);
            Box(shell, "EntryRail_W", new Vector3(-4.1f, 0.9f, 15.95f), new Vector3(0.2f, 1.8f, 4.1f), mat);   // z 13.9–18.0 (ends at the module frame)
            Box(shell, "EntryRail_E", new Vector3(4.1f, 0.9f, 15.95f), new Vector3(0.2f, 1.8f, 4.1f), mat);
            // exit apron x[-15,15] z[58,62], top 0, north rail
            Box(shell, "ExitApron", new Vector3(0f, -0.25f, 60f), new Vector3(30f, 0.5f, 4f), mat);
            Box(shell, "ExitRail_N", new Vector3(0f, 0.9f, 62.1f), new Vector3(30.4f, 1.8f, 0.2f), mat);
            // catch deck x[-16,16] z[14,62], top -6 (above RecoveryPlacement's -10 line), with 1.5 m curbs so nothing leaves the bay
            Box(shell, "CatchDeck", new Vector3(0f, -6.25f, 38f), new Vector3(32f, 0.5f, 48f), mat);
            Box(shell, "CatchCurb_W", new Vector3(-16.1f, -5.25f, 38f), new Vector3(0.2f, 1.5f, 48.4f), mat);
            Box(shell, "CatchCurb_E", new Vector3(16.1f, -5.25f, 38f), new Vector3(0.2f, 1.5f, 48.4f), mat);
            Box(shell, "CatchCurb_S", new Vector3(0f, -5.25f, 13.9f), new Vector3(32.4f, 1.5f, 0.2f), mat);
            Box(shell, "CatchCurb_N", new Vector3(0f, -5.25f, 62.1f), new Vector3(32.4f, 1.5f, 0.2f), mat);
            transit = Anchor(shell, "LAB.ANCHOR.BayTransit", Lep003Bay.TransitAnchor, 0f);
            Anchor(shell, "LAB.ANCHOR.BayEntry", Lep003Bay.EntryAnchor, 0f);
            Anchor(shell, "LAB.CAM.BayOverview", new Vector3(0f, 14f, 11f), 0f, new Vector3(25f, 0f, 0f));
            log.AppendLine("shell: entry pad x[-4,4] z[14,18] top 0 + 1.8 m rails S/W/E; exit apron x[-15,15] z[58,62] top 0 + 1.8 m N rail; " +
                           "catch deck x[-16,16] z[14,62] top -6 + 1.5 m curbs; transit anchor (0,0,15)");
            return shell;
        }

        static Lep003BuildContext MakePackage(Transform root, ILep003ExperimentBuilder b, Lep003PackageKind kind, HazardLabController lab,
                                              CourseActor actor, MovementFeelProfile v2, PauseController pause, Transform transit)
        {
            string id = $"{b.ExperimentId}_{Compact(b.DisplayName)}_{kind}";
            var pkg = new GameObject("PKG " + id);
            pkg.transform.SetParent(root, false);
            var content = new GameObject("Content").transform; content.SetParent(pkg.transform, false);
            var course = new GameObject("Course").transform; course.SetParent(content, false);
            var hazards = new GameObject("Hazards").transform; hazards.SetParent(content, false);
            var start = new GameObject("StartAnchor").transform; start.SetParent(pkg.transform, false);
            start.position = kind == Lep003PackageKind.HazardSolo ? Lep003Bay.SoloStand : Lep003Bay.EntryAnchor;
            var observer = new GameObject("ObserverAnchor").transform; observer.SetParent(pkg.transform, false);
            observer.position = kind == Lep003PackageKind.HazardSolo ? new Vector3(7f, 3.5f, 20f) : new Vector3(0f, 14f, 11f);

            CourseRun run = null;
            if (kind != Lep003PackageKind.HazardSolo)
            {
                var runGo = new GameObject("Run (external, B-4)");
                runGo.SetActive(false);
                runGo.transform.SetParent(pkg.transform, false);
                run = runGo.AddComponent<CourseRun>();
                run.ruleset = actor.ruleset;
                run.actor = actor;
                run.health = lab.health;
                run.input = lab.input;
                run.restart = lab.restart;
                run.pause = pause;
                run.pieceRoots = new[] { course };
            }

            var host = pkg.AddComponent<CourseHazardLabHost>();
            host.selectionId = id;
            host.selectionVersion = Version;
            host.mode = kind == Lep003PackageKind.HazardSolo ? LabMode.HazardSolo : kind == Lep003PackageKind.ModuleSolo ? LabMode.ModuleSolo : LabMode.Composition;
            host.label = id;
            host.packageRoots = new[] { content.gameObject };
            host.hazardRoots = new[] { hazards };
            host.run = run;
            host.safeAnchor = transit;
            host.startAnchor = start;
            host.observerAnchor = observer;
            host.movementProfile = v2;
            host.target = actor;

            return new Lep003BuildContext
            {
                ExperimentId = b.ExperimentId, SelectionId = id, Version = Version, Kind = kind,
                PackageRoot = pkg.transform, Content = content, Course = course, Hazards = hazards,
                StartAnchor = start, ObserverAnchor = observer, Run = run, Actor = actor, Ruleset = actor.ruleset,
                PrefabFolder = PrefabFolder,
            };
        }

        static void Finalise(Lep003BuildContext ctx, StringBuilder log)
        {
            var host = ctx.PackageRoot.GetComponent<CourseHazardLabHost>();
            host.defeatAutoResetSeconds = ctx.DefeatAutoResetSeconds;
            if (ctx.Run != null && (ctx.Run.checkpoints == null || ctx.Run.checkpoints.Length == 0))
                ctx.Run.checkpoints = ctx.Course.GetComponentsInChildren<CourseCheckpoint>(true).OrderBy(c => c.order).ToArray();

            // anchor validation while the content is still active (design 04 §4.3: capsule 2.0/0.35 clear, ground within 0.1 m)
            Physics.SyncTransforms();
            string a = AnchorCheck(ctx.StartAnchor.position);
            int pieces = ctx.Hazards.GetComponentsInChildren<CoursePiece>(true).Length;
            int coursePieces = ctx.Course.GetComponentsInChildren<CoursePiece>(true).Length;
            int colliders = ctx.Content.GetComponentsInChildren<Collider>(true).Length;
            var bounds = ContentBounds(ctx.Content);
            bool inBay = bounds.size == Vector3.zero ||
                         (bounds.min.x >= -16.01f && bounds.max.x <= 16.01f && bounds.min.z >= 13.99f && bounds.max.z <= 62.01f && bounds.min.y >= -8.01f && bounds.max.y <= 12.01f);
            ctx.Content.gameObject.SetActive(false);

            log.AppendLine($"[{ctx.SelectionId}] mode={host.mode} start={V(ctx.StartAnchor.position)} yaw={ctx.StartAnchor.eulerAngles.y:0} anchor={a} " +
                           $"observer={V(ctx.ObserverAnchor.position)} hazardPieces={pieces} coursePieces={coursePieces} colliders={colliders} " +
                           $"run={(ctx.Run != null ? "yes, checkpoints " + ctx.Run.checkpoints.Length : "none")} bounds min{V(bounds.min)} max{V(bounds.max)} inBay={inBay} " +
                           $"defeatAutoReset={host.defeatAutoResetSeconds:0.##}s");
            if (!inBay) log.AppendLine($"[{ctx.SelectionId}] WARNING content leaves the bay reserved volume x[-16,16] z[14,62] y[-8,12]");
            if (ctx.Manifest.Length > 0) log.Append(Indent(ctx.Manifest.ToString()));
            foreach (var w in ctx.Warnings) log.AppendLine($"[{ctx.SelectionId}] WARNING {w}");
        }

        static string AnchorCheck(Vector3 p)
        {
            const float r = 0.35f;
            bool clear = !Physics.CheckCapsule(p + Vector3.up * (r + 0.05f), p + Vector3.up * (2.0f - r), r - 0.01f, ~0, QueryTriggerInteraction.Ignore);
            bool ground = Physics.Raycast(p + Vector3.up * 0.5f, Vector3.down, out var hit, 0.6f, ~0, QueryTriggerInteraction.Ignore);
            return $"clear={clear} ground={(ground ? (p.y - hit.point.y).ToString("0.000") + " m" : "NONE")}";
        }

        static Bounds ContentBounds(Transform t)
        {
            var b = new Bounds(); bool any = false;
            foreach (var c in t.GetComponentsInChildren<Collider>(true)) { if (!any) { b = c.bounds; any = true; } else b.Encapsulate(c.bounds); }
            foreach (var r in t.GetComponentsInChildren<Renderer>(true)) { if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds); }
            return b;
        }

        // ---- small helpers ----

        static Material shellMat;
        static Material ShellMaterial()
        {
            const string path = PrefabFolder + "/LEP003_Shell.mat";
            if (shellMat != null) return shellMat;
            shellMat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (shellMat == null)
            {
                var sh = Shader.Find("Universal Render Pipeline/Lit");
                shellMat = new Material(sh) { name = "LEP003_Shell" };
                shellMat.SetColor("_BaseColor", new Color(0.32f, 0.33f, 0.36f));
                AssetDatabase.CreateAsset(shellMat, path);
            }
            return shellMat;
        }

        static GameObject Box(Transform parent, string name, Vector3 centre, Vector3 size, Material m)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.position = centre;
            go.transform.localScale = size;
            if (m != null) go.GetComponent<Renderer>().sharedMaterial = m;
            GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic);
            return go;
        }

        static Transform Anchor(Transform parent, string name, Vector3 pos, float yaw, Vector3? euler = null)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.position = pos;
            t.rotation = euler.HasValue ? Quaternion.Euler(euler.Value) : Quaternion.Euler(0f, yaw, 0f);
            return t;
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            var parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
        }

        static string Compact(string s) => new string((s ?? "").Where(char.IsLetterOrDigit).ToArray());
        static string V(Vector3 v) => $"({v.x:0.##},{v.y:0.##},{v.z:0.##})";
        static string Indent(string s) => string.IsNullOrEmpty(s) ? "" : "    " + s.TrimEnd().Replace("\n", "\n    ") + "\n";
    }
}
