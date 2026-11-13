using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DeathDebt.Editor
{
    /// <summary>
    /// Preview Game / Return (Gate G4, plan §7). Preview writes the draft file, stores the editing context (level,
    /// selection, timeline time, Scene View camera) in SessionState, points <c>playModeStartScene</c> at the arena and
    /// enters Play Mode. The open editor scene is not saved or changed. On return to Edit Mode (or after an interrupted
    /// preview), the start scene is cleared and the window gets its draft and context back. Nothing is ever saved.
    /// </summary>
    [InitializeOnLoad]
    public static class PreviewSession
    {
        public const string ArenaScenePath = "Assets/DeathDebt/Scenes/Experimental Scenes/Exp1B_Arena.unity";
        const string K = "DeathDebt.Preview.";
        public const string Art03ScenePath = "Assets/DeathDebt/Scenes/Prebuilt Staged Scenes/ART03_Synty_Arena.unity";
        const string StartScenePref = "DeathDebt.Preview.StartScenePath";

        /// <summary>
        /// Scene Preview Game starts in (ART-03). Per-machine EditorPrefs setting; default and fallback is
        /// <see cref="ArenaScenePath"/> when unset or the chosen scene is missing. Never touches level data.
        /// </summary>
        public static string StartScenePath
        {
            get
            {
                string p = EditorPrefs.GetString(StartScenePref, ArenaScenePath);
                return AssetDatabase.LoadAssetAtPath<SceneAsset>(p) != null ? p : ArenaScenePath;
            }
            set { EditorPrefs.SetString(StartScenePref, string.IsNullOrEmpty(value) ? ArenaScenePath : value); }
        }

        [MenuItem("Death Debt/Levels/Preview Game Scene/Exp1B_Arena (default)")]
        static void UseArena() => StartScenePath = ArenaScenePath;
        [MenuItem("Death Debt/Levels/Preview Game Scene/ART03_Synty_Arena")]
        static void UseArt03() => StartScenePath = Art03ScenePath;
        [MenuItem("Death Debt/Levels/Preview Game Scene/Exp1B_Arena (default)", true)]
        static bool ArenaChecked() { Menu.SetChecked("Death Debt/Levels/Preview Game Scene/Exp1B_Arena (default)", StartScenePath == ArenaScenePath); return true; }
        [MenuItem("Death Debt/Levels/Preview Game Scene/ART03_Synty_Arena", true)]
        static bool Art03Checked() { Menu.SetChecked("Death Debt/Levels/Preview Game Scene/ART03_Synty_Arena", StartScenePath == Art03ScenePath); return true; }

        public static bool IsActive => SessionState.GetBool(LevelLaunch.ActiveKey, false);
        /// <summary>Where the last return got the draft from ("memory", "json" or "asset"), for tests and logs.</summary>
        public static string LastRestoreSource { get; private set; } = "";

        static PreviewSession()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            // Still flagged in Edit Mode = the preview never started or was interrupted: restore the same way.
            if (IsActive && !EditorApplication.isPlayingOrWillChangePlaymode) EditorApplication.delayCall += Finish;
        }

        public static bool CanStart(LevelDraft s, out string reason)
        {
            reason = null;
            if (s == null || s.draft == null) reason = "Open a level first.";
            else if (EditorApplication.isPlayingOrWillChangePlaymode) reason = "Already in Play Mode.";
            else if (EditorApplication.isCompiling || EditorApplication.isUpdating) reason = "Wait for compiling/importing to finish.";
            else if (EditorUtility.scriptCompilationFailed) reason = "Fix the compile errors first.";
            else if (!LevelValidator.CanLaunch(s.draft)) reason = "Fix the validation errors first (see the list below).";
            else if (AssetDatabase.LoadAssetAtPath<SceneAsset>(StartScenePath) == null) reason = $"Missing {StartScenePath}.";
            return reason == null;
        }

        /// <summary>Preview Game: prepares the handoff, then enters Play Mode.</summary>
        public static bool Start(LevelEditorWindow w, out string reason)
        {
            if (!Prepare(w, out reason)) return false;
            EditorApplication.EnterPlaymode();
            // If Play Mode was refused, don't leave the arena as the start scene for the next normal Play.
            EditorApplication.delayCall += () => { if (!EditorApplication.isPlayingOrWillChangePlaymode) Finish(); };
            return true;
        }

        /// <summary>Everything Preview Game does except entering Play Mode (tests enter it themselves).</summary>
        public static bool Prepare(LevelEditorWindow w, out string reason)
        {
            var s = w.Session;
            if (!CanStart(s, out reason)) return false;

            SessionState.SetString(LevelLaunch.DraftFileKey, LevelDraftStore.Write(s));
            SessionState.SetString(K + "LevelGuid", AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(s.asset)));
            var n = w.Selected;
            SessionState.SetIntArray(K + "Selection", new[] { (int)n.kind, n.w, n.g, n.s });
            SessionState.SetFloat(K + "Time", w.PreviewTime);
            var sv = SceneView.lastActiveSceneView;
            SessionState.SetBool(K + "HasView", sv != null);
            if (sv != null)
            {
                SessionState.SetVector3(K + "Pivot", sv.pivot);
                var q = sv.rotation;
                SessionState.SetVector3(K + "RotXYZ", new Vector3(q.x, q.y, q.z));
                SessionState.SetFloat(K + "RotW", q.w);
                SessionState.SetFloat(K + "Size", sv.size);
                SessionState.SetBool(K + "Ortho", sv.orthographic);
            }

            EditorSceneManager.playModeStartScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(StartScenePath);
            SessionState.SetBool(LevelLaunch.ActiveKey, true);
            return true;
        }

        /// <summary>Return: leaves Play Mode; the restore runs on EnteredEditMode.</summary>
        public static void Return()
        {
            if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
        }

        static void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.EnteredEditMode) Finish();
        }

        /// <summary>Clears the handoff and gives the window back its draft, selection, timeline time and camera.</summary>
        static void Finish()
        {
            if (!IsActive || EditorApplication.isPlayingOrWillChangePlaymode) return;
            SessionState.SetBool(LevelLaunch.ActiveKey, false);
            EditorSceneManager.playModeStartScene = null;
            LevelLaunch.Clear();

            string path = AssetDatabase.GUIDToAssetPath(SessionState.GetString(K + "LevelGuid", ""));
            var asset = AssetDatabase.LoadAssetAtPath<DeathDebtLevelDefinition>(path);
            if (asset == null) { Debug.LogWarning("[PreviewSession] Previewed level asset is gone; nothing to restore."); return; }

            var sel = SessionState.GetIntArray(K + "Selection", new int[0]);
            var node = sel.Length == 4 ? new NodeRef((NodeKind)sel[0], sel[1], sel[2], sel[3]) : NodeRef.Level;
            var windows = Resources.FindObjectsOfTypeAll<LevelEditorWindow>();
            var w = windows.Length > 0 ? windows[0] : EditorWindow.GetWindow<LevelEditorWindow>();
            LastRestoreSource = w.RestoreAfterPreview(asset, SessionState.GetString(LevelLaunch.DraftFileKey, ""), node, SessionState.GetFloat(K + "Time", 0f));

            var sv = SceneView.lastActiveSceneView;
            if (sv != null && SessionState.GetBool(K + "HasView", false))
            {
                var r = SessionState.GetVector3(K + "RotXYZ", Vector3.zero);
                sv.pivot = SessionState.GetVector3(K + "Pivot", sv.pivot);
                sv.rotation = new Quaternion(r.x, r.y, r.z, SessionState.GetFloat(K + "RotW", 1f));
                sv.size = SessionState.GetFloat(K + "Size", sv.size);
                sv.orthographic = SessionState.GetBool(K + "Ortho", sv.orthographic);
                sv.Repaint();
            }
            Debug.Log($"[PreviewSession] Returned from preview of '{asset.name}'; draft restored from {LastRestoreSource}. Asset not saved.");
        }
    }
}
