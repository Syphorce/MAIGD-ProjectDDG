using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace DeathDebt.Integration.Editor
{
    /// <summary>
    /// TNC-INTEG-004 editor tools. Every action here is ADDITIVE: it never regenerates a scene and never overwrites a value a
    /// designer already set.
    /// <list type="bullet">
    /// <item><see cref="ApplyToOpenScene"/> (scene-mutating, additive): adds <see cref="StageHeightRules"/> and its detection proxy
    /// if missing, points <see cref="ObjectiveWorld.player"/> at the proxy, and adds an entry for each route stage that has a
    /// mission-hub height setting and no entry yet (existing entries are left exactly as they are). Leaves the scene dirty for
    /// the user to save.</item>
    /// <item><see cref="VerifyOpenScene"/> (read-only): checks the wiring the HCD-02 fix depends on.</item>
    /// <item><see cref="PromoteCandidateToWorkingScene"/> (creates a file, once): copies the generated INTEG-003 candidate to the
    /// HCD working scene (new GUID). No builder ever writes the working scene.</item>
    /// </list>
    /// </summary>
    public static class Integ004Stabilization
    {
        public const string WorkingScene = "Assets/DeathDebt/Scenes/Experimental Scenes/TNC_INTEG004_HCD_Working.unity";
        public const string ConfirmPromote = "PROMOTE-INTEG004";
        public const string RulesObjectName = "INTEG004_StageHeightRules";
        public const string ProxyObjectName = "INTEG004_ObjectiveDetectionProxy (runtime - do not move)";
        const string MissionHubRootName = "ENV02_MissionHub";
        const string MissionHubType = "MissionHub";

        // ============================================================================================ menu

        [MenuItem("Death Debt/INTEG-004/Apply Stage Height Rules to Open Scene (additive, keeps your edits)")]
        static void MenuApply()
        {
            var lines = ApplyToOpenScene();
            Debug.Log(string.Join("\n", lines));
        }

        [MenuItem("Death Debt/INTEG-004/Verify Open Scene Height Rules (read-only)")]
        static void MenuVerify() => Debug.Log(VerifyOpenScene());

        [MenuItem("Death Debt/INTEG-004/Verify HCD Working Scene (INTEG-003 route checks, read-only)")]
        static void MenuVerifyWorking() => Debug.Log(Integ003SceneBuilder.Verify(WorkingScene) +
            "\nNOTE: these checks pin the INTEG-003 TEMP route order, Contract rotation, finale and ending; a deliberate HCD change to those shows as an expected FAIL line.");

        [MenuItem("Death Debt/INTEG-004/Promote INTEG-003 Candidate to HCD Working Scene (one-time copy)")]
        static void MenuPromote()
        {
            if (!EditorUtility.DisplayDialog("INTEG-004", "Copy\n" + Integ003SceneBuilder.TargetScene + "\nto\n" + WorkingScene +
                    "\n\nThe copy gets a new GUID. No builder ever writes the working scene. Refused if it already exists.", "Copy", "Cancel")) return;
            Debug.Log(PromoteCandidateToWorkingScene(ConfirmPromote));
        }

        // ============================================================================================ apply (additive)

        /// <summary>Adds the height rules to the active scene where missing. Returns a log (one line per action).</summary>
        public static List<string> ApplyToOpenScene()
        {
            var log = new List<string>();
            if (EditorApplication.isPlayingOrWillChangePlaymode) { log.Add("REFUSED: leave Play Mode first"); return log; }
            Apply(SceneManager.GetActiveScene(), log);
            return log;
        }

        /// <summary>Additive core (also called by the INTEG-003 builder after a rebuild).</summary>
        public static void Apply(Scene scene, List<string> log)
        {
            var run = FindFirst<RunStateMachine>(scene);
            if (run == null || run.objectiveWorld == null || run.player == null) { log.Add("FAIL no RunStateMachine with objectiveWorld and player in " + scene.path); return; }

            var rules = FindFirst<StageHeightRules>(scene);
            if (rules == null)
            {
                var go = new GameObject(RulesObjectName);
                SceneManager.MoveGameObjectToScene(go, scene);
                var root = FindIntegRoot(scene);
                if (root != null) go.transform.SetParent(root, false);
                rules = go.AddComponent<StageHeightRules>();
                log.Add("ADDED " + PathOf(go.transform) + " (StageHeightRules)");
            }
            else log.Add("KEPT existing StageHeightRules on " + PathOf(rules.transform));

            if (rules.detectionProxy == null)
            {
                var proxy = new GameObject(ProxyObjectName).transform;
                proxy.SetParent(rules.transform, false);
                rules.detectionProxy = proxy;
                log.Add("ADDED detection proxy " + PathOf(proxy));
            }
            if (rules.run == null) { rules.run = run; log.Add("SET StageHeightRules.run"); }
            if (rules.player == null) { rules.player = run.player; log.Add("SET StageHeightRules.player = " + PathOf(run.player.transform)); }
            if (rules.restart == null) { rules.restart = run.restart; log.Add("SET StageHeightRules.restart"); }
            if (rules.courseActor == null)
            {
                rules.courseActor = FindFirst<Experimental.CourseKit.CourseActor>(scene);
                if (rules.courseActor != null) log.Add("SET StageHeightRules.courseActor (fall reset also ends a course ragdoll)");
            }

            var world = run.objectiveWorld;
            if (world.player != rules.detectionProxy)
            {
                log.Add("SET ObjectiveWorld.player: " + PathOf(world.player) + " -> " + PathOf(rules.detectionProxy) + " (height-gated proxy; HCD-02)");
                world.player = rules.detectionProxy;
                EditorUtility.SetDirty(world);
            }

            // Entries from the HCD's mission-hub settings, only for route stages that have none yet.
            var hubValues = ReadHubValues(scene, log);
            var route = run.path;
            if (route != null)
            {
                foreach (var lv in route.minigames)
                {
                    if (lv == null || StageHeightRules.Find(rules.entries, lv) != null) continue;
                    if (!hubValues.TryGetValue(lv, out var hv)) continue;
                    if (hv.minY <= StageHeightRules.NoLimitLow && hv.fall <= -9.99f && hv.fall >= -10.01f) continue; // hub defaults: nothing to restore
                    var e = new StageHeightRules.Entry
                    {
                        level = lv,
                        objectiveMinFeetY = hv.minY,
                        objectiveMaxFeetY = StageHeightRules.NoLimitHigh,
                        fallResetBelowY = hv.fall,
                        note = "INTEG-004: copied from ENV02_MissionHub mission '" + hv.mission + "' (objectiveMinY " + hv.minY + ", fallResetBelowY " + hv.fall + ")"
                    };
                    rules.entries.Add(e);
                    log.Add("ADDED entry " + lv.name + ": objectiveMinFeetY=" + e.objectiveMinFeetY + " fallResetBelowY=" + e.fallResetBelowY + " (from hub mission '" + hv.mission + "')");
                }
            }
            // HCD-02 visuals: draw a raised stage's zone disc on its top surface (measured by a downward ray at the zone), only
            // where the display height is still unset (a designer's value is never overwritten).
            foreach (var e in rules.entries)
            {
                if (e == null || e.level == null || e.objectiveMinFeetY <= StageHeightRules.NoLimitLow || e.objectiveDisplayY > StageHeightRules.NoLimitLow) continue;
                float top = float.NaN;
                Physics.SyncTransforms();
                foreach (var m in e.level.markers ?? new List<ObjectiveMarker>())
                {
                    if (m == null || m.kind != ObjectiveMarkerKind.ControlZone) continue;
                    var hits = Physics.RaycastAll(new Vector3(m.position.x, e.objectiveMinFeetY + 30f, m.position.y), Vector3.down, 60f, ~0, QueryTriggerInteraction.Ignore);
                    foreach (var h in hits) if (h.point.y >= e.objectiveMinFeetY && (float.IsNaN(top) || h.point.y < top)) top = h.point.y;
                }
                if (float.IsNaN(top)) { log.Add("NOTE " + e.level.name + ": no walkable surface found above the band; objectiveDisplayY left unset"); continue; }
                e.objectiveDisplayY = Mathf.Round(top * 100f) / 100f;
                log.Add("SET entry " + e.level.name + ".objectiveDisplayY = " + e.objectiveDisplayY + " (top surface measured at the zone; display only)");
            }
            EditorUtility.SetDirty(rules);

            // HCD-01: readable hit outcome text (presentation only, TEMP), on the HUD object.
            var hudView = FindFirst<LoopHudView>(scene);
            if (hudView != null && hudView.GetComponent<HitOutcomeCue>() == null)
            {
                var cue = hudView.gameObject.AddComponent<HitOutcomeCue>();
                cue.health = run.health;
                cue.hud = hudView.GetComponent<UnityEngine.UIElements.UIDocument>();
                EditorUtility.SetDirty(cue);
                log.Add("ADDED HitOutcomeCue on " + PathOf(hudView.transform) + " (HCD-01: '-25 HALF-MOON' / 'IMMUNE' text; TEMP)");
            }
            else if (hudView != null) log.Add("KEPT existing HitOutcomeCue");
            EditorSceneManager.MarkSceneDirty(scene);
            log.Add("DONE (scene left dirty: save it to keep the changes)");
        }

        struct HubValue { public float minY, fall; public string mission; }

        static Dictionary<DeathDebtLevelDefinition, HubValue> ReadHubValues(Scene scene, List<string> log)
        {
            var map = new Dictionary<DeathDebtLevelDefinition, HubValue>();
            Component hub = null;
            foreach (var go in scene.GetRootGameObjects())
            {
                if (go.name != MissionHubRootName) continue;
                foreach (var mb in go.GetComponentsInChildren<MonoBehaviour>(true))
                    if (mb != null && mb.GetType().Name == MissionHubType) { hub = mb; break; }
            }
            if (hub == null) { log.Add("NOTE no " + MissionHubRootName + " MissionHub found: no entries copied"); return map; }
            var so = new SerializedObject(hub);
            var missions = so.FindProperty("missions");
            for (int i = 0; missions != null && i < missions.arraySize; i++)
            {
                var m = missions.GetArrayElementAtIndex(i);
                var p = m.FindPropertyRelative("path")?.objectReferenceValue as NormalPathDefinition;
                if (p == null || p.minigames == null || p.minigames.Count == 0 || p.minigames[0] == null) continue;
                map[p.minigames[0]] = new HubValue
                {
                    minY = m.FindPropertyRelative("objectiveMinY").floatValue,
                    fall = m.FindPropertyRelative("fallResetBelowY").floatValue,
                    mission = m.FindPropertyRelative("missionName").stringValue
                };
            }
            return map;
        }

        // ============================================================================================ verify (read-only)

        public static string VerifyOpenScene()
        {
            var sb = new StringBuilder();
            int fails = 0;
            void C(bool ok, string what) { if (!ok) fails++; sb.AppendLine((ok ? "PASS " : "FAIL ") + what); }
            var scene = SceneManager.GetActiveScene();
            sb.AppendLine("INTEG-004 height-rule verify of " + scene.path);
            var run = FindFirst<RunStateMachine>(scene);
            var rules = FindFirst<StageHeightRules>(scene);
            C(run != null, "RunStateMachine present");
            C(rules != null, "StageHeightRules present");
            if (run == null || rules == null) return Summary(sb, fails);
            C(rules.detectionProxy != null, "StageHeightRules.detectionProxy set");
            C(run.objectiveWorld != null && run.objectiveWorld.player == rules.detectionProxy, "ObjectiveWorld.player is the height-gated proxy (not the raw player)");
            C(rules.player == run.player, "StageHeightRules.player is the run's player");
            C(rules.run == run, "StageHeightRules.run is the run");
            C(rules.restart == run.restart, "StageHeightRules.restart is the run's RestartController");
            C(rules.enabled && rules.gameObject.activeInHierarchy, "StageHeightRules enabled and active");
            var cueC = FindFirst<HitOutcomeCue>(scene);
            C(cueC != null && cueC.health == run.health && cueC.hud != null, "HitOutcomeCue present and wired to the run's Health and the HUD document");
            if (run.path != null)
                foreach (var e in rules.entries)
                {
                    C(e.level != null && (run.path.minigames.Contains(e.level) || run.path.finale == e.level), "entry level is in the route: " + (e.level ? e.level.name : "null"));
                    C(e.objectiveMinFeetY <= e.objectiveMaxFeetY, "entry band min <= max: " + (e.level ? e.level.name : "null") + " [" + e.objectiveMinFeetY + ", " + e.objectiveMaxFeetY + "] fall<" + e.fallResetBelowY);
                }
            return Summary(sb, fails);
        }

        static string Summary(StringBuilder sb, int fails) { sb.AppendLine("RESULT: " + (fails == 0 ? "PASS" : "FAIL") + " (" + fails + " failed)"); return sb.ToString(); }

        // ============================================================================================ promote (one-time copy)

        public static string PromoteCandidateToWorkingScene(string confirm)
        {
            if (confirm != ConfirmPromote) return "REFUSED: confirm must be '" + ConfirmPromote + "'";
            if (EditorApplication.isPlayingOrWillChangePlaymode) return "REFUSED: leave Play Mode first";
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(WorkingScene) != null) return "REFUSED: " + WorkingScene + " already exists (it is the HCD's scene; never overwritten)";
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(Integ003SceneBuilder.TargetScene) == null) return "REFUSED: source missing " + Integ003SceneBuilder.TargetScene;
            for (int i = 0; i < SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i).isDirty) return "REFUSED: an open scene has unsaved changes; save first";
            if (!AssetDatabase.CopyAsset(Integ003SceneBuilder.TargetScene, WorkingScene)) return "FAILED: AssetDatabase.CopyAsset";
            return "COPIED " + Integ003SceneBuilder.TargetScene + " -> " + WorkingScene + " guid=" + AssetDatabase.AssetPathToGUID(WorkingScene);
        }

        // ============================================================================================ helpers

        static T FindFirst<T>(Scene scene) where T : Component
        {
            foreach (var go in scene.GetRootGameObjects())
            {
                var c = go.GetComponentInChildren<T>(true);
                if (c != null) return c;
            }
            return null;
        }

        static Transform FindIntegRoot(Scene scene)
        {
            foreach (var go in scene.GetRootGameObjects())
                if (go.name.StartsWith("INTEG003_Integration", StringComparison.Ordinal)) return go.transform;
            return null;
        }

        static string PathOf(Transform t)
        {
            if (t == null) return "null";
            var sb = new StringBuilder(t.name);
            for (var p = t.parent; p != null; p = p.parent) sb.Insert(0, p.name + "/");
            return sb.ToString();
        }
    }
}
