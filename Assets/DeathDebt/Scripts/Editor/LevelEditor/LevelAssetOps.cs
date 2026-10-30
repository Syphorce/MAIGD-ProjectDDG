using System.IO;
using UnityEditor;
using UnityEngine;

namespace DeathDebt.Editor
{
    /// <summary>
    /// Editing session over one level asset: the window edits <see cref="draft"/> (an in-memory copy, never an asset),
    /// so nothing touches disk until Save. Undo/Redo works on the draft.
    /// </summary>
    public sealed class LevelDraft
    {
        public DeathDebtLevelDefinition asset;
        public DeathDebtLevelDefinition draft;
        public SerializedObject so;

        public static LevelDraft Open(DeathDebtLevelDefinition asset)
        {
            var d = new LevelDraft();
            d.Reload(asset);
            return d;
        }

        /// <summary>Continues editing an existing draft instance (survived a domain reload, or read from the draft store).</summary>
        public static LevelDraft Adopt(DeathDebtLevelDefinition asset, DeathDebtLevelDefinition existingDraft)
        {
            existingDraft.name = asset.name;
            existingDraft.hideFlags = HideFlags.DontSave;
            existingDraft.EnsureIds();
            return new LevelDraft { asset = asset, draft = existingDraft, so = new SerializedObject(existingDraft) };
        }

        public void Reload(DeathDebtLevelDefinition source)
        {
            DestroyDraft();
            asset = source;
            draft = Object.Instantiate(source);
            draft.name = source.name;
            // DontSave only: HideAndDontSave includes NotEditable, which locks every bound inspector field.
            draft.hideFlags = HideFlags.DontSave;
            draft.EnsureIds();
            so = new SerializedObject(draft);
        }

        /// <summary>The level file was deleted or moved out of the project while the draft was open; only Save As can keep it.</summary>
        public bool AssetMissing => asset == null;

        public bool IsDirty => draft != null && (AssetMissing || JsonUtility.ToJson(draft) != JsonUtility.ToJson(asset));

        public void Destroy()
        {
            DestroyDraft();
            draft = null; so = null;
        }

        /// <summary>Also drops the draft's Undo entries, so Undo never targets a destroyed draft.</summary>
        void DestroyDraft()
        {
            if (draft == null) return;
            Undo.ClearUndo(draft);
            Object.DestroyImmediate(draft);
        }
    }

    /// <summary>File operations on level assets: New / Open / Duplicate / Save / Save As / Revert.</summary>
    public static class LevelAssetOps
    {
        public static HazardDefinition DefaultHazard()
        {
            foreach (var guid in AssetDatabase.FindAssets("t:HazardDefinition"))
            {
                var h = AssetDatabase.LoadAssetAtPath<HazardDefinition>(AssetDatabase.GUIDToAssetPath(guid));
                if (h != null && !h.IsCannon) return h; // new waves/spawners start from an ordinary hazard
            }
            return null;
        }

        /// <summary>The first cannon hazard asset (new placed cannons start as this), or null when none exist yet.</summary>
        public static HazardDefinition DefaultCannonHazard()
        {
            foreach (var guid in AssetDatabase.FindAssets("t:HazardDefinition"))
            {
                var h = AssetDatabase.LoadAssetAtPath<HazardDefinition>(AssetDatabase.GUIDToAssetPath(guid));
                if (h != null && h.IsCannon) return h;
            }
            return null;
        }

        static string Unique(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? LevelMigration.LevelDir);
            return AssetDatabase.GenerateUniqueAssetPath(path);
        }

        /// <summary>Creates a level asset with one authored wave (group + spawner), ready to edit without code.</summary>
        public static DeathDebtLevelDefinition New(string path, string displayName = "New Level")
        {
            var l = ScriptableObject.CreateInstance<DeathDebtLevelDefinition>();
            l.displayName = displayName;
            l.arena = AssetDatabase.LoadAssetAtPath<ExperimentTuning>(ArenaBuilder.TuningPath);
            l.hazards.waves.Add(LevelEditOps.NewWave(1, DefaultHazard()));
            l.EnsureIds();
            AssetDatabase.CreateAsset(l, Unique(path));
            AssetDatabase.SaveAssets();
            return l;
        }

        /// <summary>Copies the asset to a new file with all-new IDs. Hazard/card/arena references stay shared.</summary>
        public static DeathDebtLevelDefinition Duplicate(DeathDebtLevelDefinition source, string path)
        {
            string src = AssetDatabase.GetAssetPath(source);
            string dst = Unique(path);
            if (!AssetDatabase.CopyAsset(src, dst)) return null;
            var copy = AssetDatabase.LoadAssetAtPath<DeathDebtLevelDefinition>(dst);
            copy.RegenerateIds();
            copy.displayName = source.displayName + " Copy";
            EditorUtility.SetDirty(copy);
            AssetDatabase.SaveAssets();
            return copy;
        }

        /// <summary>Writes the draft over its asset and drops the draft mirror. False when the asset no longer exists.</summary>
        public static bool Save(LevelDraft d)
        {
            if (d.AssetMissing || d.draft == null) return false;
            d.draft.EnsureIds();
            string keep = d.asset.name;
            EditorUtility.CopySerialized(d.draft, d.asset);
            d.asset.name = keep;
            d.asset.hideFlags = HideFlags.None; // defensive: never persist the draft's DontSave flag
            EditorUtility.SetDirty(d.asset);
            AssetDatabase.SaveAssetIfDirty(d.asset);
            LevelDraftStore.Delete(d.asset);
            return true;
        }

        /// <summary>
        /// Writes the draft to a new asset (inside Assets) with new IDs and continues editing that asset. The old asset
        /// is left as it was on disk, and its draft mirror is dropped because the edits moved to the new file.
        /// </summary>
        public static DeathDebtLevelDefinition SaveAs(LevelDraft d, string path)
        {
            if (d.draft == null || string.IsNullOrEmpty(path) || !path.Replace('\\', '/').StartsWith("Assets/") || !path.EndsWith(".asset"))
                return null;
            var copy = ScriptableObject.CreateInstance<DeathDebtLevelDefinition>();
            EditorUtility.CopySerialized(d.draft, copy);
            copy.hideFlags = HideFlags.None;
            copy.RegenerateIds();
            AssetDatabase.CreateAsset(copy, Unique(path));
            AssetDatabase.SaveAssets();
            if (!d.AssetMissing) LevelDraftStore.Delete(d.asset);
            d.Reload(copy);
            return copy;
        }

        /// <summary>Discards the draft (re-cloned from the asset) and its mirror. False when the asset no longer exists.</summary>
        public static bool Revert(LevelDraft d)
        {
            if (d.AssetMissing) return false;
            LevelDraftStore.Delete(d.asset);
            d.Reload(d.asset);
            return true;
        }
    }
}
