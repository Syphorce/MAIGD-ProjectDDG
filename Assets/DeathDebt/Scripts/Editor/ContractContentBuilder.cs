using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DeathDebt.Editor
{
    /// <summary>
    /// Adds the per-minigame Contract adapter (<see cref="MinigameContractHost"/>) to the RunStateMachine object of the
    /// active scene and wires its references (idempotent). Records come from Resources/MinigameContracts.
    /// </summary>
    public static class ContractContentBuilder
    {
        [MenuItem("Death Debt/Contracts/Wire Contracts Into Active Scene")]
        static void Menu() => Wire();

        public static MinigameContractHost Wire()
        {
            var run = Object.FindFirstObjectByType<RunStateMachine>();
            if (run == null) { Debug.LogError("[Contracts] The active scene has no RunStateMachine."); return null; }
            var host = run.GetComponent<MinigameContractHost>();
            if (host == null) host = Undo.AddComponent<MinigameContractHost>(run.gameObject);
            Undo.RecordObject(host, "Wire Contract host");
            host.health = run.health;
            host.player = run.player;
            host.input = run.input;
            Undo.RecordObject(run, "Wire Contract host");
            run.contractHost = host;
            EditorUtility.SetDirty(host);
            EditorUtility.SetDirty(run);
            EditorSceneManager.MarkSceneDirty(run.gameObject.scene);
            Debug.Log($"[Contracts] Host wired in '{run.gameObject.scene.name}' (health={host.health != null}, player={host.player != null}, input={host.input != null}).");
            return host;
        }
    }
}
