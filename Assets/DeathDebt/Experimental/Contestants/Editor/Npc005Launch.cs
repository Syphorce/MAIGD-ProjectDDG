using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants.Editor
{
    /// <summary>
    /// TNC-NPC-005 development / HCD review controls (menu Death Debt ▸ TNC-NPC-005). Launches only write the ACTIVE sequence preset's
    /// launch fields (and put the NPC-004 / Level 02 launch fields back on Full Path, so an old shortcut never overrides the sequence).
    /// Single-stage and single-module launches run on an in-memory profile (nothing banked or saved). Set "Full Competition" again
    /// before a real playtest. "NPC-004 Baseline" replays the preserved ART03 → Level 02 experience through the unchanged NPC-003/004 code.
    /// </summary>
    public static class Npc005Launch
    {
        public const string ConfigDir = "Assets/DeathDebt/Experimental/Contestants/Config";
        public const string ThreeStagePath = ConfigDir + "/NPC005_Sequence_ThreeStage.asset";

        [MenuItem("Death Debt/TNC-NPC-005/Launch ▸ Full Competition (playtest)", priority = 0)] static void LFull() => SetLaunch(CompetitionLaunch.FullCompetition, 1, null);
        [MenuItem("Death Debt/TNC-NPC-005/Launch ▸ Stage 01 only (Elimination Gauntlet)", priority = 1)] static void L1() => SetLaunch(CompetitionLaunch.SingleStage, 1, null);
        [MenuItem("Death Debt/TNC-NPC-005/Launch ▸ Stage 02 only (Obstacle Track)", priority = 2)] static void L2() => SetLaunch(CompetitionLaunch.SingleStage, 2, null);
        [MenuItem("Death Debt/TNC-NPC-005/Launch ▸ Stage 03 only (ART03 Final Survival Arena)", priority = 3)] static void L3() => SetLaunch(CompetitionLaunch.SingleStage, 3, null);
        [MenuItem("Death Debt/TNC-NPC-005/Launch ▸ Sweeper Hub only (L02-M02)", priority = 4)] static void LSweep() => SetLaunch(CompetitionLaunch.SingleModule, 1, "L02-M02");
        [MenuItem("Death Debt/TNC-NPC-005/Launch ▸ NPC-004 Baseline (ART03 → Level 02, preserved)", priority = 5)] static void LBase() => SetLaunch(CompetitionLaunch.Npc004Baseline, 1, null);
        [MenuItem("Death Debt/TNC-NPC-005/Sequence ▸ Create Presets + Wire Into Experiment Scene", priority = 20)] static void WireMenu() => Debug.Log(Wire(true));
        [MenuItem("Death Debt/TNC-NPC-005/Sequence ▸ Select Active Preset", priority = 21)]
        static void SelectActive()
        {
            var d = Object.FindFirstObjectByType<ContestantDirector>();
            if (d != null && d.sequenceConfig != null) { Selection.activeObject = d.sequenceConfig; EditorGUIUtility.PingObject(d.sequenceConfig); }
        }

        public static CompetitionSequenceConfig EnsureThreeStage(StringBuilder sb)
        {
            var c = AssetDatabase.LoadAssetAtPath<CompetitionSequenceConfig>(ThreeStagePath);
            if (c != null) return c;
            c = ScriptableObject.CreateInstance<CompetitionSequenceConfig>();
            c.presetName = "Three-stage competition (NPC-005 default; comparison preset)";
            c.stages.Add(new CompetitionStage { kind = CompetitionStageKind.Course, courseId = "L02", title = "THE ELIMINATION GAUNTLET" });
            c.stages.Add(new CompetitionStage { kind = CompetitionStageKind.Course, courseId = "S2", title = "THE OBSTACLE TRACK" });
            c.stages.Add(new CompetitionStage { kind = CompetitionStageKind.Art03Minigames, courseId = "", title = "THE FINAL SURVIVAL ARENA" });
            AssetDatabase.CreateAsset(c, ThreeStagePath);
            sb?.AppendLine("created " + ThreeStagePath);
            return c;
        }

        /// <summary>Creates the default preset if missing and points the scene's Director at it (only when it has none). Saves the scene.</summary>
        public static string Wire(bool save)
        {
            var sb = new StringBuilder("[NPC005] Wire\n");
            var scene = EditorSceneManager.GetActiveScene();
            if (scene.path != Npc001SceneBuilder.ScenePath) return $"REFUSED: active scene is '{scene.path}', not the experiment scene.";
            if (EditorApplication.isPlaying) return "REFUSED: exit Play Mode first.";
            var c = EnsureThreeStage(sb);
            var d = Object.FindFirstObjectByType<ContestantDirector>();
            if (d == null) return "no ContestantDirector";
            if (d.sequenceConfig == null) { Undo.RecordObject(d, "NPC005 wire"); d.sequenceConfig = c; EditorUtility.SetDirty(d); sb.AppendLine("director.sequenceConfig = " + c.name); }
            else sb.AppendLine("director.sequenceConfig kept: " + d.sequenceConfig.name);
            d.courses.RemoveAll(x => x == null);
            sb.AppendLine($"courses: {string.Join(", ", System.Linq.Enumerable.Select(d.AllCourses, x => x.courseId))}");
            EditorSceneManager.MarkSceneDirty(scene);
            if (save) EditorSceneManager.SaveScene(scene);
            return sb.ToString();
        }

        public static string SetLaunch(CompetitionLaunch launch, int stage, string module)
        {
            var d = Object.FindFirstObjectByType<ContestantDirector>();
            var c = d != null && d.sequenceConfig != null ? d.sequenceConfig : AssetDatabase.LoadAssetAtPath<CompetitionSequenceConfig>(ThreeStagePath);
            if (c == null) { Debug.LogError("[NPC005] No sequence preset (Death Debt ▸ TNC-NPC-005 ▸ Sequence ▸ Create Presets + Wire)."); return "no preset"; }
            Undo.RecordObject(c, "NPC005 launch");
            c.launch = launch;
            c.launchStageNumber = stage;
            if (module != null) c.launchModuleId = module;
            EditorUtility.SetDirty(c);
            AssetDatabase.SaveAssetIfDirty(c);
            // Older shortcuts must not override the sequence: NPC-004 ART03 launch and the Level 02 launch back on Full Path.
            var cc = AssetDatabase.LoadAssetAtPath<CompetitionConfig>(Npc004Builder.ConfigPath);
            if (cc != null && cc.launch != Art03Launch.FullPath) { cc.launch = Art03Launch.FullPath; EditorUtility.SetDirty(cc); AssetDatabase.SaveAssetIfDirty(cc); }
            var l02 = AssetDatabase.LoadAssetAtPath<Level02Config>(Npc003Level02Builder.ConfigPath);
            if (l02 != null && l02.launchMode != L02LaunchMode.FullPath) { l02.launchMode = L02LaunchMode.FullPath; EditorUtility.SetDirty(l02); AssetDatabase.SaveAssetIfDirty(l02); }
            string s = $"[NPC005] Launch = {launch}{(launch == CompetitionLaunch.SingleStage ? " " + stage : launch == CompetitionLaunch.SingleModule ? " " + module : "")} on preset '{c.presetName}'. Press Play, then Space." +
                       (launch == CompetitionLaunch.FullCompetition || launch == CompetitionLaunch.Npc004Baseline ? "" : " Development launch: in-memory profile, nothing is saved. Set Full Competition again for a real playtest.");
            Debug.Log(s);
            return s;
        }
    }
}
