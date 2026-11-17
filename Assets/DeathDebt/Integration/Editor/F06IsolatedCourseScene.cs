using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using DeathDebt.Experimental.CourseKit;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace DeathDebt.Integration.Editor
{
    /// <summary>
    /// TNC-F06-006 Increment A. Builds the isolated HCD Level Design #1 scene from a COPY of the HCD working scene:
    /// only the course, its rules (CourseRun), the player, the course HUD and Health remain. The five-stage route,
    /// RunStateMachine, title/narrative flow, hazards, cannons, mission hub and the cluttered Synty environment are DELETED
    /// from the copy (not hidden). The working scene itself is never modified.
    /// The copy uses its own private ruleset (dwell 0 = countdown on entry) and a third-person lock on the camera rig.
    /// </summary>
    public static class F06IsolatedCourseScene
    {
        public const string IsolatedScene = "Assets/DeathDebt/Scenes/Experimental Scenes/TNC_F06_HCDCourse_Isolated.unity";
        public const string SourceRuleset = HcdPrivateAuthoringCopies.PrivateFolder + "/HCD_HCDLevel01_CourseRuleset.asset";
        public const string IsolatedRuleset = HcdPrivateAuthoringCopies.PrivateFolder + "/HCD_F06_IsolatedCourse_Ruleset.asset";
        public const string BuildToken = "BUILD-F06-ISOLATED-COURSE";
        public const string DiscardToken = "REBUILD-F06-ISOLATED-DISCARD-EDITS";

        /// <summary>Roots deleted from the copy. Anything not listed here and not in <see cref="KeptRoots"/> fails Verify.</summary>
        public static readonly string[] DeletedRoots =
        {
            "Environment", "Icons", "Characters", "Main Camera", "MovementV1_Staging", "TNC_RouteEdits_A", "TNC_ENV01_Slice",
            "ENV02_MissionHub", "ENV02_M01_CannonAlley", "ENV02_M02_LongRun", "ENV02_M03_HighStakes", "INTEG003_Integration",
        };

        /// <summary>Roots the isolated course needs (dependency map: TNC-F06-006 preflight\dependency_map_before.txt).</summary>
        public static readonly string[] KeptRoots =
        {
            "Lights", "Global Volume", "ExperimentSystems", "Player", "PlayerCharacterRig", "TNC_SandboxObjectives",
            "HCD Level Design #1", "Plane", "Plane (1)", "MGPS_Course", NoteName,
        };

        /// <summary>Children of TNC_SandboxObjectives that belong to the old route (only Health on the root and the HUD stay).</summary>
        static readonly string[] DeletedSandboxChildPrefixes = { "HOW TO", "Hazards", "Run", "SandboxMap", "Cannons" };
        /// <summary>HUD presenters of the old route (map of the Synty sandbox, cannon cues).</summary>
        /// RunHudView (waves/cards) and LoopHudView (intermission/shop/briefing) need the RunStateMachine. CombatHudView (HP bar) stays.
        static readonly string[] DeletedHudComponents = { "TacticalMapPresenter", "CannonCuePresenter", "RunHudView", "LoopHudView" };
        /// <summary>Production HUD panels with static default text that the course must not show (added to CourseHud.hideElementNames).</summary>
        static readonly string[] ExtraHiddenHudElements = { "wave-panel" };
        /// <summary>The HP HUD (CombatHudView) reads hazard warnings for its threat arrows; it gets an EMPTY registry (no spawner, no cannons).</summary>
        public const string EmptyRegistryName = "Hazard registry (EMPTY - only for the HP HUD's threat arrows; no spawner, no cannons)";

        /// <summary>Component types that must not exist in the isolated scene (old route, hazards, narrative, integration).</summary>
        public static readonly string[] ForbiddenComponents =
        {
            "RunStateMachine", "WaveScheduler", "CardSelectionController", "MinigameContractHost", "ObjectiveWorld", "MapUpgradeState",
            "HazardSpawner", "HazardQASpawner", "CannonRegistry", "MissionHub", "NarrativeDirector", "MetaFlowView", "EndingView",
            "RaceStageDriver", "StageSpawnRouter", "StageHeightRules", "StartAtSpawnPoint", "MovementLabController", "SceneMapDefinition",
            "TacticalMapPresenter", "CannonCuePresenter", "RunHudView", "LoopHudView",
        };

        const string NoteName = "HOW TO - F06 isolated HCD course: Play starts at the spawn in third person. Walk into the glowing start zone = countdown starts at once. R = back to checkpoint, Backspace = full restart, [ ] = practice stations. Rules: HCD_F06_IsolatedCourse_Ruleset.";

        // ============================================================================================ menu

        [MenuItem("Death Debt/HCD Authoring/F06 Isolated Course/Open Isolated Course Scene")]
        static void MenuOpen()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogWarning("Leave Play Mode first."); return; }
            if (!File.Exists(IsolatedScene)) { Debug.LogWarning("Not built yet: " + IsolatedScene); return; }
            if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) EditorSceneManager.OpenScene(IsolatedScene, OpenSceneMode.Single);
        }

        [MenuItem("Death Debt/HCD Authoring/F06 Isolated Course/Verify Isolated Course Scene (read-only)")]
        static void MenuVerify() => Debug.Log(Verify());

        // ============================================================================================ build

        /// <summary>
        /// Creates the isolated scene from the working scene. Refuses if it already exists (HCD edits are never discarded)
        /// unless <paramref name="discardToken"/> = <see cref="DiscardToken"/>. Leaves the isolated scene open.
        /// </summary>
        public static string Build(string token, string discardToken = null)
        {
            var log = new StringBuilder("F06 isolated course: BUILD\n");
            if (token != BuildToken) return Fail(log, "refused: confirmation token missing");
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling) return Fail(log, "refused: leave Play Mode / wait for compilation first");
            for (int i = 0; i < SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i).isDirty) return Fail(log, "refused: an open scene has unsaved changes (" + SceneManager.GetSceneAt(i).path + ")");
            if (!File.Exists(Integ004Stabilization.WorkingScene)) return Fail(log, "refused: working scene missing: " + Integ004Stabilization.WorkingScene);
            bool exists = File.Exists(IsolatedScene);
            if (exists && discardToken != DiscardToken) return Fail(log, "refused: " + IsolatedScene + " already exists (it may hold HCD edits). Rebuild needs the discard token.");

            string workingSha = Sha(Integ004Stabilization.WorkingScene);
            log.AppendLine("source working scene sha256 " + workingSha + " (never written)");

            // 1) ruleset copy (kept across rebuilds: it may hold HCD tuning)
            if (AssetDatabase.LoadMainAssetAtPath(IsolatedRuleset) == null)
            {
                if (AssetDatabase.LoadMainAssetAtPath(SourceRuleset) == null) return Fail(log, "refused: private course ruleset missing: " + SourceRuleset);
                if (!AssetDatabase.CopyAsset(SourceRuleset, IsolatedRuleset)) return Fail(log, "FAILED: CopyAsset " + SourceRuleset + " -> " + IsolatedRuleset);
                var rs = AssetDatabase.LoadAssetAtPath<CourseRuleset>(IsolatedRuleset);
                var so = new SerializedObject(rs);
                var dwell = so.FindProperty("race.dwellSeconds");
                log.AppendLine("ruleset copied " + SourceRuleset + " -> " + IsolatedRuleset + "; dwellSeconds " + dwell.floatValue + " -> 0 (countdown on entry, L-16/L-17)");
                dwell.floatValue = 0f;
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(rs);
                AssetDatabase.SaveAssetIfDirty(rs);
            }
            else log.AppendLine("ruleset kept (exists): " + IsolatedRuleset);

            // 2) scene copy
            if (exists && !AssetDatabase.DeleteAsset(IsolatedScene)) return Fail(log, "FAILED: could not delete the old isolated scene");
            if (!AssetDatabase.CopyAsset(Integ004Stabilization.WorkingScene, IsolatedScene)) return Fail(log, "FAILED: CopyAsset working scene -> " + IsolatedScene);
            var scene = EditorSceneManager.OpenScene(IsolatedScene, OpenSceneMode.Single);
            var ruleset = AssetDatabase.LoadAssetAtPath<CourseRuleset>(IsolatedRuleset);   // reload after OpenScene (stale-asset gotcha)
            log.AppendLine("scene copied and opened: " + IsolatedScene);

            // 3) delete old roots
            foreach (var root in scene.GetRootGameObjects())
                if (DeletedRoots.Any(n => root.name == n || root.name.StartsWith(n + " ")))
                {
                    log.AppendLine("  deleted root: " + root.name + " (" + root.GetComponentsInChildren<Transform>(true).Length + " objects)");
                    Object.DestroyImmediate(root);
                }

            // 4) TNC_SandboxObjectives: keep PlayerHealth (root) + HUD
            var sandbox = scene.GetRootGameObjects().FirstOrDefault(r => r.name == "TNC_SandboxObjectives");
            if (sandbox == null) return Fail(log, "FAILED: TNC_SandboxObjectives (Health + HUD) not found in the copy");
            foreach (Transform c in sandbox.transform.Cast<Transform>().ToList())
                if (DeletedSandboxChildPrefixes.Any(p => c.name.StartsWith(p)))
                {
                    log.AppendLine("  deleted TNC_SandboxObjectives/" + c.name);
                    Object.DestroyImmediate(c.gameObject);
                }
            var hud = sandbox.transform.Find("HUD");
            if (hud == null) return Fail(log, "FAILED: TNC_SandboxObjectives/HUD not found");
            foreach (var comp in hud.GetComponents<MonoBehaviour>().ToList())
                if (comp != null && DeletedHudComponents.Contains(comp.GetType().Name))
                {
                    log.AppendLine("  removed HUD component " + comp.GetType().Name);
                    Object.DestroyImmediate(comp);
                }

            // 4b) empty hazard registry for the HP HUD (CombatHudView.UpdateArrows dereferences it every frame)
            var regGo = new GameObject(EmptyRegistryName);
            regGo.transform.SetParent(sandbox.transform, false);
            var registry = regGo.AddComponent<HazardRegistry>();
            var systemsForReg = scene.GetRootGameObjects().FirstOrDefault(r => r.name == "ExperimentSystems");
            var cam = FindAll<ThirdPersonCameraRig>(scene).FirstOrDefault();
            if (systemsForReg != null) SetRef(registry, "restart", systemsForReg.GetComponent<RestartController>(), log);
            if (cam != null) SetRef(registry, "viewer", cam.transform, log);
            foreach (var combat in hud.GetComponents<CombatHudView>()) SetRef(combat, "registry", registry, log);
            log.AppendLine("  added " + EmptyRegistryName);

            // 4c) course HUD hides the production panels that would show static default text
            var courseHud = FindAll<CourseHud>(scene).FirstOrDefault();
            if (courseHud != null)
            {
                var so = new SerializedObject(courseHud);
                var arr = so.FindProperty("hideElementNames");
                foreach (var name in ExtraHiddenHudElements)
                {
                    bool has = false;
                    for (int i = 0; i < arr.arraySize; i++) if (arr.GetArrayElementAtIndex(i).stringValue == name) has = true;
                    if (has) continue;
                    arr.InsertArrayElementAtIndex(arr.arraySize);
                    arr.GetArrayElementAtIndex(arr.arraySize - 1).stringValue = name;
                    log.AppendLine("  CourseHud.hideElementNames += " + name);
                }
                so.ApplyModifiedPropertiesWithoutUndo();
            }

            // 5) title / narrative / ending flow
            var systems = scene.GetRootGameObjects().FirstOrDefault(r => r.name == "ExperimentSystems");
            var meta = systems != null ? systems.transform.Find("MetaUI") : null;
            if (meta != null) { Object.DestroyImmediate(meta.gameObject); log.AppendLine("  deleted ExperimentSystems/MetaUI (title, narrative beats, ending)"); }

            // 6) course rules -> isolated ruleset; not externally owned (no RaceStageDriver exists any more)
            var run = FindAll<CourseRun>(scene).SingleOrDefault();
            if (run == null) return Fail(log, "FAILED: exactly one CourseRun expected");
            SetRef(run, "ruleset", ruleset, log);
            SetRef(run, "map", null, log);
            foreach (var actor in FindAll<CourseActor>(scene)) SetRef(actor, "ruleset", ruleset, log);

            // 7) third person from the first frame and locked
            foreach (var rig in FindAll<DeathDebt.ThirdPersonCameraRig>(scene))
            {
                var so = new SerializedObject(rig);
                so.FindProperty("startInThirdPerson").boolValue = true;
                so.FindProperty("lockThirdPerson").boolValue = true;
                so.ApplyModifiedPropertiesWithoutUndo();
                log.AppendLine("  " + PathOf(rig.transform) + ": startInThirdPerson = true, lockThirdPerson = true");
            }

            // 8) signposting: the start zone name no longer promises a 3 s hold
            if (run.startZone != null && run.startZone.name.Contains("stand here"))
            {
                log.AppendLine("  renamed '" + run.startZone.name + "' -> 'GP_StartZone (countdown starts on entry)'");
                run.startZone.name = "GP_StartZone (countdown starts on entry)";
            }

            // 9) note for the HCD
            if (!scene.GetRootGameObjects().Any(r => r.name == NoteName))
            {
                var note = new GameObject(NoteName);
                SceneManager.MoveGameObjectToScene(note, scene);
                note.transform.SetSiblingIndex(0);
            }

            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) return Fail(log, "FAILED: could not save " + IsolatedScene);
            log.AppendLine("saved " + IsolatedScene + " sha256 " + Sha(IsolatedScene));
            string after = Sha(Integ004Stabilization.WorkingScene);
            log.AppendLine("working scene unchanged: " + (after == workingSha ? "YES" : "NO (" + after + ")"));
            log.Append(Verify());
            return log.ToString();
        }

        // ============================================================================================ verify

        /// <summary>Read-only. Checks the open isolated scene (does not open it). Named checks are F06A-V01..V12.</summary>
        public static string Verify()
        {
            var sb = new StringBuilder("F06 isolated course: VERIFY (read-only)\n");
            int fails = 0;
            void C(bool ok, string label) { if (!ok) fails++; sb.AppendLine((ok ? "PASS " : "FAIL ") + label); }
            var scene = SceneManager.GetActiveScene();
            if (!string.Equals(scene.path, IsolatedScene, StringComparison.OrdinalIgnoreCase))
            {
                sb.AppendLine("SKIP: open " + IsolatedScene + " first (open scene is '" + scene.path + "')");
                return sb.ToString();
            }
            var roots = scene.GetRootGameObjects();
            var unexpected = roots.Where(r => !KeptRoots.Contains(r.name)).Select(r => r.name).ToList();
            C(unexpected.Count == 0, "F06A-V01 only course roots exist" + (unexpected.Count > 0 ? ": unexpected " + string.Join(", ", unexpected) : ""));
            var forbidden = new List<string>();
            foreach (var r in roots)
                foreach (var mb in r.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (mb == null) { forbidden.Add("MISSING SCRIPT under " + r.name); continue; }
                    if (ForbiddenComponents.Contains(mb.GetType().Name)) forbidden.Add(mb.GetType().Name + " @ " + PathOf(mb.transform));
                }
            C(forbidden.Count == 0, "F06A-V02 no old-route / hazard / narrative / integration component and no missing script" + (forbidden.Count > 0 ? ": " + string.Join("; ", forbidden.Take(10)) : ""));
            var runs = FindAll<CourseRun>(scene).ToList();
            C(runs.Count == 1, "F06A-V03 exactly one CourseRun (" + runs.Count + ")");
            var run = runs.FirstOrDefault();
            var rs = AssetDatabase.LoadAssetAtPath<CourseRuleset>(IsolatedRuleset);
            C(run != null && rs != null && run.ruleset == rs, "F06A-V04 CourseRun.ruleset = " + IsolatedRuleset);
            C(FindAll<CourseActor>(scene).All(a => a.ruleset == rs), "F06A-V05 every CourseActor.ruleset = isolated ruleset");
            C(rs != null && rs.race.dwellSeconds <= 0f, "F06A-V06 isolated ruleset dwellSeconds = 0 (countdown on entry) (" + (rs != null ? rs.race.dwellSeconds.ToString("0.###") : "null") + ")");
            var src = AssetDatabase.LoadAssetAtPath<CourseRuleset>(SourceRuleset);
            C(rs != null && src != null && Mathf.Approximately(rs.race.countdownSeconds, src.race.countdownSeconds) && Mathf.Approximately(rs.race.raceSeconds, src.race.raceSeconds),
                "F06A-V07 countdown / race seconds unchanged from the private source ruleset (" + (rs != null ? rs.race.countdownSeconds + " s / " + rs.race.raceSeconds + " s" : "null") + ")");
            var rigs = FindAll<DeathDebt.ThirdPersonCameraRig>(scene).ToList();
            C(rigs.Count == 1 && rigs[0].startInThirdPerson && rigs[0].lockThirdPerson, "F06A-V08 one camera rig, starts and stays third person");
            bool spawnOutside = run != null && run.startZone != null && run.checkpoints != null && run.checkpoints.Length > 0 && run.checkpoints[0] != null
                                && !run.startZone.Contains(run.checkpoints[0].RespawnPosition);
            C(spawnOutside, "F06A-V09 spawn (checkpoint 0) is outside the start zone" + (run != null && run.checkpoints != null && run.checkpoints.Length > 0 && run.checkpoints[0] != null ? " (" + run.checkpoints[0].RespawnPosition.ToString("F1") + ")" : ""));
            C(run != null && run.health != null && run.input != null && run.restart != null && run.actor != null, "F06A-V10 CourseRun has Health, InputRouter, RestartController and CourseActor");
            var hud = FindAll<CourseHud>(scene).FirstOrDefault();
            C(hud != null && hud.hud != null, "F06A-V11 CourseHud has a UIDocument");
            var combats = FindAll<CombatHudView>(scene).ToList();
            C(combats.Count == 1 && combats[0].registry != null && combats[0].registry.name == EmptyRegistryName && FindAll<HazardRegistry>(scene).Count() == 1,
                "F06A-V13 HP HUD kept; its hazard registry is the single EMPTY one (no spawner exists: see V02)");
            var hideProp = hud != null ? new SerializedObject(hud).FindProperty("hideElementNames") : null;
            bool hidesWave = false;
            for (int i = 0; hideProp != null && i < hideProp.arraySize; i++) if (hideProp.GetArrayElementAtIndex(i).stringValue == "wave-panel") hidesWave = true;
            C(hidesWave, "F06A-V14 course HUD hides the old wave panel");
            C(!EditorBuildSettings.scenes.Any(s => string.Equals(s.path, IsolatedScene, StringComparison.OrdinalIgnoreCase)), "F06A-V12 isolated scene is not in Build Settings (candidate only)");
            sb.AppendLine("RESULT: " + (fails == 0 ? "PASS" : "FAIL") + " (" + fails + " failed)");
            return sb.ToString();
        }

        // ============================================================================================ helpers

        static IEnumerable<T> FindAll<T>(Scene scene) where T : Component
        {
            foreach (var r in scene.GetRootGameObjects())
                foreach (var c in r.GetComponentsInChildren<T>(true))
                    yield return c;
        }

        static void SetRef(Component c, string field, Object value, StringBuilder log)
        {
            var so = new SerializedObject(c);
            var p = so.FindProperty(field);
            if (p == null) { log.AppendLine("  WARN " + c.GetType().Name + "." + field + " not found"); return; }
            var before = p.objectReferenceValue;
            p.objectReferenceValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
            log.AppendLine("  " + PathOf(c.transform) + " [" + c.GetType().Name + "." + field + "] " + (before != null ? before.name : "null") + " -> " + (value != null ? value.name : "null"));
        }

        static string PathOf(Transform t)
        {
            var s = t.name;
            while (t.parent != null) { t = t.parent; s = t.name + "/" + s; }
            return s;
        }

        static string Sha(string assetPath)
        {
            using (var sha = SHA256.Create())
            using (var f = File.OpenRead(Path.GetFullPath(assetPath)))
                return BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
        }

        static string Fail(StringBuilder log, string msg)
        {
            log.AppendLine(msg);
            return log.ToString();
        }
    }
}
