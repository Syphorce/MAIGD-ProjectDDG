using System.Collections;
using System.IO;
using System.Security.Cryptography;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using DeathDebt.Editor;

namespace DeathDebt.Tests
{
    /// <summary>
    /// Gate G4: draft store, recovery, launch gate, and Preview/Return through real Play Mode (domain reload included).
    /// State that must outlive a domain reload is kept in SessionState. A Level Editor window with unsaved changes is
    /// never touched (the tests are ignored instead).
    /// </summary>
    public class LevelPreviewSessionTests
    {
        const string TmpDir = "Assets/DeathDebt/Levels/_G4Tmp";
        const string CycleKey = "DeathDebt.Tests.G4.Cycle";
        const string PathKey = "DeathDebt.Tests.G4.Path";
        const string HashKey = "DeathDebt.Tests.G4.Hash";
        const string PrevKey = "DeathDebt.Tests.G4.PrevAsset";
        const int Cycles = 5;

        static DeathDebtLevelDefinition NewAsset(string name)
        {
            if (!AssetDatabase.IsValidFolder(TmpDir)) AssetDatabase.CreateFolder("Assets/DeathDebt/Levels", "_G4Tmp");
            return LevelAssetOps.New($"{TmpDir}/{name}.asset", name);
        }

        static string FileHash(string assetPath)
        {
            using var md5 = MD5.Create();
            return System.BitConverter.ToString(md5.ComputeHash(File.ReadAllBytes(assetPath)));
        }

        static LevelEditorWindow Window()
        {
            var ws = Resources.FindObjectsOfTypeAll<LevelEditorWindow>();
            return ws.Length > 0 ? ws[0] : null;
        }

        static string Marker(int i) => $"G4 cycle draft {i}";

        [SetUp]
        public void SetUp()
        {
            var w = Window();
            if (w != null && w.Session != null && w.Session.IsDirty && !AssetDatabase.GetAssetPath(w.Session.asset).StartsWith(TmpDir))
                Assert.Ignore("The Level Editor has unsaved changes; save or revert them before running the G4 tests.");
            if (SessionState.GetString(PrevKey, null) == null)
                SessionState.SetString(PrevKey, w != null && w.Session != null ? AssetDatabase.GetAssetPath(w.Session.asset) : "");
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (EditorApplication.isPlaying) yield return new ExitPlayMode();
            var w = Window();
            if (w != null && w.Session != null && AssetDatabase.GetAssetPath(w.Session.asset).StartsWith(TmpDir))
            {
                w.Revert();
                string prev = SessionState.GetString(PrevKey, "");
                var prevAsset = string.IsNullOrEmpty(prev) ? null : AssetDatabase.LoadAssetAtPath<DeathDebtLevelDefinition>(prev);
                if (prevAsset != null) LevelEditorWindow.Open(prevAsset);
                else w.Close();
            }
            if (AssetDatabase.IsValidFolder(TmpDir))
            {
                foreach (var guid in AssetDatabase.FindAssets("t:DeathDebtLevelDefinition", new[] { TmpDir }))
                    LevelDraftStore.Delete(AssetDatabase.LoadAssetAtPath<DeathDebtLevelDefinition>(AssetDatabase.GUIDToAssetPath(guid)));
                AssetDatabase.DeleteAsset(TmpDir);
            }
            SessionState.EraseInt(CycleKey);
            SessionState.EraseString(PathKey);
            SessionState.EraseString(HashKey);
            SessionState.EraseString(PrevKey);
        }

        [Test]
        public void DraftStore_RoundTripKeepsValuesAndReferences()
        {
            var asset = NewAsset("G4Store");
            var d = LevelDraft.Open(asset);
            try
            {
                d.draft.displayName = "Changed";
                d.draft.hazards.waves[0].activeSeconds = 33f;
                string file = LevelDraftStore.Write(d);
                StringAssert.StartsWith(Path.GetFullPath(LevelDraftStore.Dir), Path.GetFullPath(file));
                StringAssert.DoesNotContain(Path.GetFullPath(Application.dataPath), Path.GetFullPath(file), "drafts must stay outside Assets");

                var record = LevelDraftStore.Find(asset, out string found);
                Assert.AreEqual(file, found);
                Assert.IsTrue(LevelDraftStore.DiffersFrom(record, asset));
                var l = LevelLaunch.Load(found);
                Assert.AreEqual("Changed", l.displayName);
                Assert.AreEqual(33f, l.hazards.waves[0].activeSeconds, 1e-4f);
                Assert.AreEqual(d.draft.levelId, l.levelId);
                Assert.IsNotNull(l.hazards.waves[0].groups[0].spawners[0].hazard);
                Assert.AreSame(d.draft.hazards.waves[0].groups[0].spawners[0].hazard, l.hazards.waves[0].groups[0].spawners[0].hazard);
                Assert.AreSame(asset.arena, l.arena);
                Object.DestroyImmediate(l);

                LevelDraftStore.Delete(asset);
                Assert.IsNull(LevelDraftStore.Find(asset, out _));
                Assert.AreEqual("G4Store", AssetDatabase.LoadAssetAtPath<DeathDebtLevelDefinition>(AssetDatabase.GetAssetPath(asset)).displayName);
            }
            finally { d.Destroy(); LevelDraftStore.Delete(asset); }
        }

        [Test]
        public void Banner_LongNameIsShortened_UnsavedDraftAlwaysFits()
        {
            var style = new GUIStyle { fontSize = 14, fontStyle = FontStyle.Bold, wordWrap = false };
            string shortText = PreviewBanner.Text("Lvl", style, 2000f);
            StringAssert.Contains("PREVIEW · Lvl · UNSAVED DRAFT", shortText);
            float width = style.CalcSize(new GUIContent(shortText)).x + 60f;
            string longText = PreviewBanner.Text(new string('W', 80), style, width);
            StringAssert.Contains("UNSAVED DRAFT", longText);
            StringAssert.Contains("…", longText);
            Assert.LessOrEqual(style.CalcSize(new GUIContent(longText)).x, width);
        }

        [Test]
        public void CanStart_BlocksInvalidOrMissingLevel()
        {
            Assert.IsFalse(PreviewSession.CanStart(null, out _));
            var d = LevelDraft.Open(NewAsset("G4Invalid"));
            try
            {
                Assert.IsTrue(PreviewSession.CanStart(d, out string ok), ok);
                d.draft.hazards.waves.Clear();
                Assert.IsFalse(PreviewSession.CanStart(d, out string reason));
                StringAssert.Contains("validation", reason);
            }
            finally { d.Destroy(); }
        }

        [Test]
        public void Window_RecoversStoredDraft_OrDiscardsIt()
        {
            var asset = NewAsset("G4Recover");
            var prompt = LevelEditorWindow.RecoveryPrompt;
            try
            {
                var d = LevelDraft.Open(asset);
                d.draft.displayName = "Recovered";
                LevelDraftStore.Write(d);
                d.Destroy();
                LevelEditorWindow.RecoveryPrompt = _ => true;
                var w = LevelEditorWindow.Open(asset);
                Assert.AreEqual("Recovered", w.Session.draft.displayName);
                Assert.IsTrue(w.Session.IsDirty);
                w.Revert();
                w.Close(); // clean: the close removes the mirror
                Assert.IsNull(LevelDraftStore.Find(asset, out _));

                d = LevelDraft.Open(asset);
                d.draft.displayName = "Dropped";
                LevelDraftStore.Write(d);
                d.Destroy();
                LevelEditorWindow.RecoveryPrompt = _ => false;
                w = LevelEditorWindow.Open(asset);
                Assert.AreEqual("G4Recover", w.Session.draft.displayName);
                Assert.IsNull(LevelDraftStore.Find(asset, out _), "a discarded draft must be deleted");
            }
            finally { LevelEditorWindow.RecoveryPrompt = prompt; }
        }

        /// <summary>G15: repeated Preview/Return keeps the draft, selection and timeline, and never writes the asset.</summary>
        [UnityTest]
        public IEnumerator PreviewReturn_FiveCycles_RestoreDraftAndNeverSave()
        {
            if (SessionState.GetInt(CycleKey, -1) < 0)
            {
                var asset = NewAsset("G4Cycle");
                string p = AssetDatabase.GetAssetPath(asset);
                SessionState.SetString(PathKey, p);
                SessionState.SetString(HashKey, FileHash(p));
                SessionState.SetInt(CycleKey, 0);
                LevelEditorWindow.Open(asset);
            }

            while (SessionState.GetInt(CycleKey, 0) < Cycles)
            {
                int i = SessionState.GetInt(CycleKey, 0);
                // Locals don't survive the Play Mode domain reload; re-read state from SessionState after each yield.
                var w = Window();
                Assert.IsNotNull(w, "Level Editor window missing");
                Assert.IsNotNull(w.Session, "window lost its session");
                var so = w.Session.so;
                so.Update();
                so.FindProperty("displayName").stringValue = Marker(i);
                so.FindProperty("hazards.waves.Array.data[0].activeSeconds").floatValue = 10f + i;
                so.ApplyModifiedProperties();
                w.SelectNode(new NodeRef(NodeKind.Spawner, 0, 0, 0));
                w.SetPreviewTime(1f + i);
                Assert.IsTrue(PreviewSession.Prepare(w, out string reason), reason);

                yield return new EnterPlayMode();
                yield return null;
                yield return null;
                i = SessionState.GetInt(CycleKey, 0);

                Assert.IsTrue(LevelLaunch.IsPreview, "no preview level in Play Mode");
                var run = Object.FindFirstObjectByType<RunStateMachine>();
                Assert.IsNotNull(run, "arena scene not loaded");
                Assert.AreSame(LevelLaunch.Override, run.ActiveLevel, "RunStateMachine is not running the draft");
                Assert.AreEqual(Marker(i), run.ActiveLevel.displayName);
                Assert.AreEqual(10f + i, run.ActiveLevel.hazards.waves[0].activeSeconds, 1e-4f);
                Assert.IsNotNull(run.ActiveLevel.hazards.waves[0].groups[0].spawners[0].hazard, "hazard reference lost in the handoff");
                Assert.IsNotNull(Object.FindFirstObjectByType<PreviewBanner>(), "preview banner missing");
                var hud = Object.FindFirstObjectByType<ExperimentHudView>();
                Assert.IsNotNull(hud, "HUD missing");
                var pauseMenu = UnityEngine.UIElements.UQueryExtensions.Q(
                    hud.GetComponent<UnityEngine.UIElements.UIDocument>().rootVisualElement, "pause-overlay");
                Assert.IsNotNull(UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.Button>(pauseMenu, "return-to-editor-button"),
                    "pause menu has no Return to Editor button during preview");
                Assert.AreNotEqual(Marker(i), AssetDatabase.LoadAssetAtPath<DeathDebtLevelDefinition>(SessionState.GetString(PathKey, "")).displayName);

                yield return new ExitPlayMode();
                yield return null;
                i = SessionState.GetInt(CycleKey, 0);

                w = Window();
                Assert.IsFalse(PreviewSession.IsActive);
                Assert.IsNull(EditorSceneManager.playModeStartScene);
                Assert.IsFalse(LevelLaunch.IsPreview);
                Assert.IsNotNull(w?.Session);
                Assert.AreEqual(Marker(i), w.Session.draft.displayName);
                Assert.AreEqual(10f + i, w.Session.draft.hazards.waves[0].activeSeconds, 1e-4f);
                Assert.IsTrue(w.Session.IsDirty);
                Assert.AreEqual(NodeKind.Spawner, w.Selected.kind);
                Assert.AreEqual(1f + i, w.PreviewTime, 0.05f);
                Assert.AreEqual(SessionState.GetString(HashKey, ""), FileHash(SessionState.GetString(PathKey, "")), "the level asset file changed");
                TestContext.WriteLine($"METRIC G4 cycle {i + 1}/{Cycles}: draft restored from {PreviewSession.LastRestoreSource}");
                SessionState.SetInt(CycleKey, i + 1);
            }
        }
    }
}
