using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants.Editor
{
    /// <summary>
    /// TNC-NPC-001: wires the experiment into the COPY of ART03 (never into ART03 itself). Idempotent: an existing experiment
    /// object is reused and only missing references are filled; the HCD's Inspector tuning on the config asset is never reset.
    /// Scene-local changes: the human's movement profile → Movement_V1 (Baseline B), the profile slot → "npc001_exp".
    /// </summary>
    public static class Npc001SceneBuilder
    {
        public const string ScenePath = "Assets/DeathDebt/Scenes/Experimental Scenes/TNC_NPC001_ART03_Survival_Exp.unity";
        public const string ProtectedScenePath = "Assets/DeathDebt/Scenes/Prebuilt Staged Scenes/ART03_Synty_Arena.unity";
        public const string ConfigPath = "Assets/DeathDebt/Experimental/Contestants/Config/NPC001_ExperimentConfig.asset";
        /// <summary>TNC-NPC-004 GD-13/15: the ONE supported movement configuration for this target path = the verified Assignment #6
        /// profile (Movement_V2: jump 1.4 m, walkable slope 72°; identical values to Movement_V1_SyntyStaging). Movement_V1 (jump 0.65)
        /// is DEPRECATED for this scene and is kept only for historical experiments.</summary>
        public const string MovementPath = Npc004Builder.ModernMovementPath;
        public const string ExperimentSlot = "npc001_exp";
        public const string HazardLabProfilePath = "Assets/DeathDebt/Experimental/CharacterLab/HazardLab/Settings/HazardLab_Profile.asset";

        [MenuItem("Death Debt/TNC-NPC-001/Open Experiment Scene")]
        public static void OpenScene()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        }

        [MenuItem("Death Debt/TNC-NPC-001/Wire Experiment Into Open Scene")]
        public static void WireMenu() => Debug.Log(Wire(save: true));

        /// <summary>Wires the open experiment scene. Refuses any other scene (ART03 protection).</summary>
        public static string Wire(bool save)
        {
            var scene = EditorSceneManager.GetActiveScene();
            if (scene.path != ScenePath) return $"REFUSED: active scene is '{scene.path}', not the experiment scene.";
            var config = AssetDatabase.LoadAssetAtPath<ContestantExperimentConfig>(ConfigPath);
            if (config == null)
            {
                config = ScriptableObject.CreateInstance<ContestantExperimentConfig>();
                AssetDatabase.CreateAsset(config, ConfigPath);
                EditorUtility.SetDirty(config);
                AssetDatabase.SaveAssetIfDirty(config);
            }
            var movement = AssetDatabase.LoadAssetAtPath<MovementFeelProfile>(MovementPath);
            var human = Object.FindFirstObjectByType<FirstPersonPlayerMotor>();
            var run = Object.FindFirstObjectByType<RunStateMachine>();
            var registry = Object.FindFirstObjectByType<HazardRegistry>();
            var spawner = Object.FindFirstObjectByType<HazardSpawner>();
            var health = Object.FindFirstObjectByType<PlayerHealth>();
            var objectives = Object.FindFirstObjectByType<ObjectiveWorld>();
            var restart = Object.FindFirstObjectByType<RestartController>();
            var rig = Object.FindFirstObjectByType<PlayerCharacterRig>();
            var profileHost = Object.FindFirstObjectByType<ProfileHost>();
            if (human == null || run == null || registry == null || spawner == null || health == null || objectives == null || restart == null)
                return "FAILED: scene is missing a required production component.";

            Undo.RecordObject(human, "NPC001 movement");
            human.feel = movement; // TNC-NPC-004: the modern A6 profile (was Baseline B / Movement_V1, deprecated)
            Npc004Builder.EnsureThirdPersonRig(human); // TNC-NPC-004 GD-14: first/third person (V / right-stick press)
            EditorUtility.SetDirty(human);
            if (profileHost != null)
            {
                Undo.RecordObject(profileHost, "NPC001 slot");
                profileHost.sceneSlotOverride = ExperimentSlot;
                EditorUtility.SetDirty(profileHost);
            }

            var go = GameObject.Find("NPC001_Experiment");
            if (go == null) go = new GameObject("NPC001_Experiment");
            var director = go.GetComponent<ContestantDirector>();
            if (director == null) director = go.AddComponent<ContestantDirector>();
            var hud = go.GetComponent<ContestantHud>();
            if (hud == null) hud = go.AddComponent<ContestantHud>();
            director.config = config;
            director.npcMovement = movement;
            director.library = rig != null ? rig.library : director.library;
            director.characterHeight = rig != null ? rig.characterHeight : 2f;
            director.run = run; director.registry = registry; director.spawner = spawner; director.humanHealth = health;
            director.human = human; director.objectives = objectives; director.restart = restart; director.humanRig = rig;
            var root = GameObject.Find("NPC_Contestants");
            if (root == null) { root = new GameObject("NPC_Contestants"); }
            director.npcRoot = root.transform;
            director.ragdollProfileTemplate = AssetDatabase.LoadAssetAtPath<HazardLabProfile>(HazardLabProfilePath); // TNC-NPC-002 (read-only template)
            hud.director = director;
            EditorUtility.SetDirty(director);
            EditorUtility.SetDirty(hud);
            EditorSceneManager.MarkSceneDirty(scene);
            if (save) EditorSceneManager.SaveScene(scene);
            return $"WIRED: {scene.path} (human feel={movement?.name}, slot={ExperimentSlot}, library={(director.library != null ? director.library.name : "null")}, saved={save}, ragdollTemplate={(director.ragdollProfileTemplate != null ? director.ragdollProfileTemplate.name : "MISSING")})";
        }
    }
}
