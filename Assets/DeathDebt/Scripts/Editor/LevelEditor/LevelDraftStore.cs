using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace DeathDebt.Editor
{
    /// <summary>
    /// Durable mirror of unsaved drafts (Gate G4, plan §7): one JSON file per level in
    /// <c>Library/DeathDebt/LevelDrafts/</c> (gitignored, outside Assets). It covers domain reloads, Preview/Return and
    /// crashes. Files are matched to their asset by GUID. A clean draft has no file.
    /// </summary>
    public static class LevelDraftStore
    {
        public static string Dir => Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", "Library", "DeathDebt", "LevelDrafts");

        /// <summary>Writes the draft (atomically) and returns the file path.</summary>
        public static string Write(LevelDraft d)
        {
            string assetPath = AssetDatabase.GetAssetPath(d.asset);
            var record = new LevelDraftRecord
            {
                assetGuid = AssetDatabase.AssetPathToGUID(assetPath),
                assetPath = assetPath,
                levelId = d.draft.levelId,
                displayName = d.draft.displayName,
                savedUtcTicks = DateTime.UtcNow.Ticks,
                levelJson = EditorJsonUtility.ToJson(d.draft),
            };
            Directory.CreateDirectory(Dir);
            // Named by asset GUID, not levelId: an asset copied in the Project window keeps the same levelId.
            string file = Path.Combine(Dir, record.assetGuid + ".json");
            string tmp = file + ".tmp";
            File.WriteAllText(tmp, JsonUtility.ToJson(record));
            foreach (var old in FilesFor(record.assetGuid)) if (old != file) File.Delete(old); // e.g. G4 files named by levelId
            if (File.Exists(file)) File.Delete(file);
            File.Move(tmp, file);
            return file;
        }

        /// <summary>
        /// Reads a record into a DontSave level. On unreadable data, returns null with a reason and renames the file to
        /// <c>*.corrupt</c> so it's kept for inspection but never offered again.
        /// </summary>
        public static DeathDebtLevelDefinition TryLoad(LevelDraftRecord r, string file, out string error)
        {
            error = null;
            DeathDebtLevelDefinition l = null;
            try { l = LevelLaunch.Load(r); }
            catch (Exception e) { error = e.Message; }
            if (l == null && error == null) error = "the draft holds no level data";
            if (l != null && l.formatVersion > DeathDebtLevelDefinition.CurrentFormatVersion)
                error = $"the draft uses level format {l.formatVersion}, newer than this editor's {DeathDebtLevelDefinition.CurrentFormatVersion}";
            if (error == null) return l;
            if (l != null) UnityEngine.Object.DestroyImmediate(l);
            Quarantine(file);
            return null;
        }

        static void Quarantine(string file)
        {
            if (string.IsNullOrEmpty(file) || !File.Exists(file)) return;
            string dst = file + ".corrupt";
            if (File.Exists(dst)) File.Delete(dst);
            File.Move(file, dst);
        }

        static System.Collections.Generic.List<string> FilesFor(string guid)
        {
            var list = new System.Collections.Generic.List<string>();
            if (string.IsNullOrEmpty(guid) || !Directory.Exists(Dir)) return list;
            foreach (var f in Directory.GetFiles(Dir, "*.json"))
            {
                LevelDraftRecord r = null;
                try { r = JsonUtility.FromJson<LevelDraftRecord>(File.ReadAllText(f)); }
                catch (Exception) { }
                if (r != null && r.assetGuid == guid) list.Add(f);
            }
            return list;
        }

        /// <summary>The newest draft saved for <paramref name="asset"/>, or null.</summary>
        public static LevelDraftRecord Find(DeathDebtLevelDefinition asset, out string file)
        {
            file = null;
            if (asset == null || !Directory.Exists(Dir)) return null;
            string guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(asset));
            LevelDraftRecord best = null;
            foreach (var f in FilesFor(guid))
            {
                var r = JsonUtility.FromJson<LevelDraftRecord>(File.ReadAllText(f));
                if (best == null || r.savedUtcTicks > best.savedUtcTicks) { best = r; file = f; }
            }
            return best;
        }

        /// <summary>Deletes every draft file for <paramref name="asset"/>.</summary>
        public static void Delete(DeathDebtLevelDefinition asset)
        {
            if (asset == null) return;
            foreach (var f in FilesFor(AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(asset)))) File.Delete(f);
        }

        /// <summary>True when the record holds changes the asset doesn't have (same test as <see cref="LevelDraft.IsDirty"/>).</summary>
        public static bool DiffersFrom(LevelDraftRecord r, DeathDebtLevelDefinition asset)
        {
            DeathDebtLevelDefinition l;
            try { l = LevelLaunch.Load(r); }
            catch (Exception) { return true; } // unreadable: let recovery report and quarantine it
            if (l == null) return false;
            bool differs = JsonUtility.ToJson(l) != JsonUtility.ToJson(asset);
            UnityEngine.Object.DestroyImmediate(l);
            return differs;
        }
    }
}
