using System;
using System.IO;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace DeathDebt
{
    /// <summary>One unsaved level draft on disk (Library/DeathDebt/LevelDrafts), written by the editor's draft store.</summary>
    [Serializable]
    public class LevelDraftRecord
    {
        public string assetGuid;
        public string assetPath;
        public string levelId;
        public string displayName;
        public long savedUtcTicks;
        [Tooltip("EditorJsonUtility format, so asset references (hazards, cards, arena) survive.")]
        public string levelJson;

        public DateTime SavedLocal => new DateTime(savedUtcTicks, DateTimeKind.Utc).ToLocalTime();
    }

    /// <summary>
    /// Preview Game handoff (Gate G4, plan §7). When the Level Editor starts a preview, it stores the draft file in
    /// SessionState; before the arena scene loads, this reads it into a DontSave level, which
    /// <see cref="RunStateMachine"/> runs instead of its own level. Never active in player builds, and never saves.
    /// </summary>
    public static class LevelLaunch
    {
        public const string ActiveKey = "DeathDebt.Preview.Active";
        public const string DraftFileKey = "DeathDebt.Preview.DraftFile";

        /// <summary>The draft being previewed, or null when this is a normal run.</summary>
        public static DeathDebtLevelDefinition Override { get; private set; }
        public static bool IsPreview => Override != null;

        /// <summary>Drops the preview level (the editor calls this when Play Mode ends).</summary>
        public static void Clear()
        {
            if (Override != null)
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(Override);
                else UnityEngine.Object.DestroyImmediate(Override);
            }
            Override = null;
        }

        /// <summary>Leaves the preview (F10 / Return button). Editor only; does nothing in a normal run.</summary>
        public static void RequestReturn()
        {
#if UNITY_EDITOR
            if (IsPreview && EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
#endif
        }

#if UNITY_EDITOR
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void LoadPreviewDraft()
        {
            Override = null;
            if (!SessionState.GetBool(ActiveKey, false)) return;
            string file = SessionState.GetString(DraftFileKey, "");
            try { Override = Load(file); }
            catch (Exception e) { Debug.LogError($"[LevelLaunch] Could not read preview draft {file}: {e.Message}"); }
            if (Override == null)
            {
                Debug.LogError($"[LevelLaunch] Preview draft missing: {file}. Running the scene's level instead.");
                return;
            }
            var banner = new GameObject("PreviewBanner").AddComponent<PreviewBanner>();
            banner.levelName = Override.displayName;
            UnityEngine.Object.DontDestroyOnLoad(banner.gameObject);
        }

        /// <summary>Reads a draft file into a new DontSave level instance, or null if the file is missing.</summary>
        public static DeathDebtLevelDefinition Load(string file)
        {
            if (string.IsNullOrEmpty(file) || !File.Exists(file)) return null;
            return Load(JsonUtility.FromJson<LevelDraftRecord>(File.ReadAllText(file)));
        }

        public static DeathDebtLevelDefinition Load(LevelDraftRecord record)
        {
            if (record == null || string.IsNullOrEmpty(record.levelJson)) return null;
            PreloadReferences(record.levelJson);
            var l = ScriptableObject.CreateInstance<DeathDebtLevelDefinition>();
            EditorJsonUtility.FromJsonOverwrite(record.levelJson, l);
            l.UpgradeFormat(); // drafts written by an older format
            l.name = string.IsNullOrEmpty(record.assetPath) ? l.displayName : Path.GetFileNameWithoutExtension(record.assetPath);
            l.hideFlags = HideFlags.DontSave;
            return l;
        }

        /// <summary>
        /// Loads every asset the draft references (hazards, cards, arena) before deserializing it. Otherwise one not yet
        /// in memory (e.g. draft recovery right after Editor start) is loaded mid-transfer, which Unity reports as
        /// "Unexpected recursive transfer of scripted class". The references resolve either way.
        /// </summary>
        static void PreloadReferences(string json)
        {
            const string key = "\"guid\":\"";
            for (int i = json.IndexOf(key, StringComparison.Ordinal); i >= 0; i = json.IndexOf(key, i + key.Length, StringComparison.Ordinal))
            {
                if (i + key.Length + 32 > json.Length) break;
                string path = AssetDatabase.GUIDToAssetPath(json.Substring(i + key.Length, 32));
                if (!string.IsNullOrEmpty(path)) AssetDatabase.LoadAllAssetsAtPath(path);
            }
        }
#endif
    }
}
