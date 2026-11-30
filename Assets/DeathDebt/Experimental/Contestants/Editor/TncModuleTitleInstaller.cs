using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants.Editor
{
    /// <summary>
    /// TNC-FINAL-001 A01 (FINAL-BUG-004): installs <see cref="TncModuleTitle"/> on the R1/R2/R3 module prefabs and on existing scene
    /// instances. Idempotent: re-running changes nothing once wired, and existing tuning values on the component are kept.
    /// The course builders (Npc008A7Courses / Npc008Race3Content) call <see cref="InstallOnCoursePrefabs"/> so regeneration keeps it.
    /// </summary>
    public static class TncModuleTitleInstaller
    {
        const string ModulesDir = "Assets/DeathDebt/Experimental/Contestants/Level02/Modules";

        [MenuItem("Death Debt/TNC-FINAL-001/Install Module Titles On R1-R3 Prefabs")]
        static void MenuPrefabs() => Debug.Log(InstallOnCoursePrefabs("R1_", "R2_", "R3_"));

        [MenuItem("Death Debt/TNC-FINAL-001/Install Module Titles On Active Scene Instances (does not save)")]
        static void MenuScene() => Debug.Log(InstallOnSceneInstances());

        /// <summary>Installs on every module prefab whose file name starts with one of the prefixes (default R1_, R2_, R3_).</summary>
        public static string InstallOnCoursePrefabs(params string[] prefixes)
        {
            if (prefixes == null || prefixes.Length == 0) prefixes = new[] { "R1_", "R2_", "R3_" };
            var sb = new StringBuilder("[A01] module titles on prefabs\n");
            int saved = 0, none = 0, kept = 0;
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { ModulesDir }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                string file = System.IO.Path.GetFileNameWithoutExtension(path);
                bool match = false;
                foreach (var p in prefixes) if (file.StartsWith(p, System.StringComparison.Ordinal)) { match = true; break; }
                if (!match) continue;
                var root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    var c = TncModuleTitle.Install(root, out bool changed);
                    if (c == null) { none++; sb.AppendLine($"  {file}: no module-title sign (nothing to drive)"); }
                    else if (!changed) { kept++; sb.AppendLine($"  {file}: already installed ({c.titles.Length} title)"); }
                    else
                    {
                        PrefabUtility.SaveAsPrefabAsset(root, path);
                        saved++;
                        sb.AppendLine($"  {file}: installed ({c.titles.Length} title, approach {c.approachDistance:0} m, show {c.showSeconds:0.0} s, fade {c.fadeSeconds:0.0} s)");
                    }
                }
                finally { PrefabUtility.UnloadPrefabContents(root); }
            }
            sb.AppendLine($"  prefabs saved {saved}, already installed {kept}, without title {none}");
            return sb.ToString();
        }

        /// <summary>For module objects already in the open scene(s) that do not yet carry the component (for example instances of a prefab that was
        /// not re-saved, or scene-built modules). Instances of an updated prefab get the component from the prefab and are skipped.
        /// Does not save the scene; the integrator saves it.</summary>
        public static string InstallOnSceneInstances()
        {
            var sb = new StringBuilder("[A01] module titles on scene instances\n");
            int n = 0, skipped = 0;
            foreach (var m in Object.FindObjectsByType<L02Module>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (m == null || m.gameObject.scene.rootCount == 0 || !m.gameObject.scene.IsValid()) continue;
                if (EditorUtility.IsPersistent(m)) continue; // prefab assets are handled by InstallOnCoursePrefabs
                string id = m.moduleId ?? "";
                if (!(id.StartsWith("R1-") || id.StartsWith("R2-") || id.StartsWith("R3-"))) continue;
                if (m.GetComponent<TncModuleTitle>() != null) { skipped++; continue; }
                var c = TncModuleTitle.Install(m.gameObject, out bool changed);
                if (c == null || !changed) continue;
                if (PrefabUtility.IsPartOfPrefabInstance(c)) PrefabUtility.RecordPrefabInstancePropertyModifications(c);
                EditorUtility.SetDirty(c);
                EditorSceneManager.MarkSceneDirty(m.gameObject.scene);
                n++;
                sb.AppendLine($"  {id}: installed on scene instance");
            }
            sb.AppendLine($"  scene instances installed {n}, already had it {skipped} (scene not saved)");
            return sb.ToString();
        }
    }
}
