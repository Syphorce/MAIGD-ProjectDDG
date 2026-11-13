using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DeathDebt.Editor
{
    /// <summary>
    /// The developer-only authoring scene (G01): arena geometry from <see cref="ArenaBuilder"/> only, no player rig,
    /// no gameplay systems, not in Build Settings. One scene serves every level.
    /// </summary>
    public static class LevelEditorScene
    {
        public const string ScenePath = "Assets/DeathDebt/Scenes/HCD Sandbox/Level Editor.unity";

        [MenuItem("Death Debt/Level Editor Scene/Open (create if missing)")]
        public static void OpenMenu() => Open();

        [MenuItem("Death Debt/Level Editor Scene/Rebuild")]
        static void RebuildMenu() => Create();

        public static bool Open()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return false;
            if (!File.Exists(ScenePath)) return Create();
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            return true;
        }

        /// <summary>Generates the scene from the tuning asset and saves it. Not added to Build Settings.</summary>
        public static bool Create()
        {
            var tuning = AssetDatabase.LoadAssetAtPath<ExperimentTuning>(ArenaBuilder.TuningPath);
            if (tuning == null) { Debug.LogError($"[LevelEditorScene] Missing {ArenaBuilder.TuningPath}"); return false; }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return false;

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            ArenaBuilder.Build(tuning);
            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
            return EditorSceneManager.SaveScene(scene, ScenePath);
        }
    }
}
