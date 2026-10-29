using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DeathDebt.Experimental.Editor
{
    /// <summary>
    /// Adds the animated player body (<see cref="PlayerCharacterRig"/>) to MovementLab.unity. Idempotent: an existing rig is
    /// re-wired, never duplicated. Run it again after "Build Movement Lab Scene", which regenerates the scene without it.
    /// Touches only the rig object; the player, motor, course and lab controller are read, not changed.
    /// </summary>
    public static class MovementLabCharacterWiring
    {
        const string LibraryPath = "Assets/DeathDebt/Experimental/CharacterVariations/CharacterVariationLibrary.asset";

        [MenuItem("Death Debt/Character Animation/Add Player Character To Movement Lab")]
        public static void Wire()
        {
            if (EditorSceneManager.GetActiveScene().isDirty)
            {
                Debug.LogError("[MovementLabCharacterWiring] Save or discard the open scene first.");
                return;
            }
            var scene = EditorSceneManager.OpenScene(MovementLabBuilder.ScenePath, OpenSceneMode.Single);
            var motor = Object.FindFirstObjectByType<FirstPersonPlayerMotor>();
            var rig = Object.FindFirstObjectByType<PlayerCharacterRig>();
            if (rig == null) rig = new GameObject("PlayerCharacterRig").AddComponent<PlayerCharacterRig>();
            rig.motor = motor;
            rig.restart = Object.FindFirstObjectByType<RestartController>();
            rig.library = AssetDatabase.LoadAssetAtPath<CharacterVariationLibrary>(LibraryPath);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log($"[MovementLabCharacterWiring] {MovementLabBuilder.ScenePath}: rig wired to {motor.name}, outfit CV{rig.startOutfitId:00}.");
        }
    }
}
