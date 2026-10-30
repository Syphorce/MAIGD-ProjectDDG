using System.Collections.Generic;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeathDebt.Editor
{
    /// <summary>
    /// Death Debt ▸ Level Editor (Gate G2–G3): Level ▸ Wave ▸ Group ▸ Spawner tree, property inspector on the draft's
    /// SerializedObject (Undo/Redo), validation list, file operations, and the live preview (timeline + Scene View
    /// overlay) of the wave that contains the selection, and Preview Game / Return (G4, <see cref="PreviewSession"/>).
    /// Unsaved drafts survive domain reloads (kept in memory) and crashes (<see cref="LevelDraftStore"/> mirror).
    /// </summary>
    public class LevelEditorWindow : EditorWindow, ILevelPreviewSource
    {
        const string UssPath = "Assets/DeathDebt/Scripts/Editor/LevelEditor/LevelEditor.uss";
        const long MirrorDelayMs = 500;

        /// <summary>Asks whether to recover a stored draft (true) or discard it. Tests replace it to avoid the dialog.</summary>
        public static System.Func<LevelDraftRecord, bool> RecoveryPrompt = r => EditorUtility.DisplayDialog("Unsaved draft found",
            $"An unsaved draft of '{r.displayName}' from {r.SavedLocal:g} was found. Recover it?", "Recover", "Discard");

        [SerializeField] DeathDebtLevelDefinition lastAsset;
        /// <summary>The draft instance itself (DontSave), so unsaved edits and Undo survive domain reloads.</summary>
        [SerializeField] DeathDebtLevelDefinition liveDraft;
        [SerializeField] DummyPlayer dummy = new DummyPlayer();
        [SerializeField] float previewTime;

        LevelDraft session;
        NodeRef selected = NodeRef.Level;
        bool suppressSelection;

        ObjectField levelField;
        TreeView tree;
        ScrollView inspector;
        ScrollView issueList;
        Label status;
        Label titleLabel;
        LevelTimelineView timeline;
        VisualElement draftTracker;
        PreviewResult preview;
        int previewWave = -1;
        Button previewButton, returnButton;
        IVisualElementScheduledItem mirrorJob;
        int errorCount;
        /// <summary>Inspector fields that can be inactive, with their hint labels (G5).</summary>
        readonly List<(PropertyField field, Label hint, string name)> hinted = new List<(PropertyField, Label, string)>();
        System.Func<string, string> hintRule;
        string inspectorKey;

        [MenuItem("Death Debt/Level Editor")]
        static void OpenWindow()
        {
            var w = GetWindow<LevelEditorWindow>();
            w.titleContent = new GUIContent("Level Editor");
            w.minSize = new Vector2(640, 420);
        }

        /// <summary>Opens the window on <paramref name="asset"/> (asks before discarding unsaved changes).</summary>
        public static LevelEditorWindow Open(DeathDebtLevelDefinition asset)
        {
            OpenWindow();
            var w = GetWindow<LevelEditorWindow>();
            if (asset != null && asset != w.session?.asset) w.OpenAsset(asset, null);
            return w;
        }

        void CreateGUI()
        {
            var sheet = AssetDatabase.LoadAssetAtPath<StyleSheet>(UssPath);
            if (sheet != null) rootVisualElement.styleSheets.Add(sheet);

            // Toolbar
            var bar = new VisualElement();
            bar.AddToClassList("dd-toolbar");
            levelField = new ObjectField("Level") { objectType = typeof(DeathDebtLevelDefinition), allowSceneObjects = false };
            levelField.style.minWidth = 260;
            levelField.RegisterValueChangedCallback(e => { if (e.newValue != (session?.asset)) OpenAsset(e.newValue as DeathDebtLevelDefinition, e.previousValue); });
            bar.Add(levelField);
            bar.Add(new Button(OnNew) { text = "New" });
            bar.Add(new Button(OnDuplicate) { text = "Duplicate" });
            bar.Add(new Button(OnSave) { text = "Save" });
            bar.Add(new Button(OnSaveAs) { text = "Save As…" });
            bar.Add(new Button(OnRevert) { text = "Revert" });
            bar.Add(new Button(() => RefreshIssues()) { text = "Validate" });
            bar.Add(new Button(() => LevelEditorScene.Open()) { text = "Open Level Editor Scene" });
            previewButton = new Button(OnPreview) { text = "▶ Preview Game", tooltip = "Play this unsaved draft in the arena. Nothing is saved." };
            bar.Add(previewButton);
            returnButton = new Button(PreviewSession.Return) { text = "■ Return", tooltip = "Leave the preview (F10 in game)." };
            bar.Add(returnButton);
            titleLabel = new Label();
            bar.Add(titleLabel);
            rootVisualElement.Add(bar);

            // Body: tree | inspector
            var split = new TwoPaneSplitView(0, 300, TwoPaneSplitViewOrientation.Horizontal);
            split.AddToClassList("dd-body");
            var left = new VisualElement();
            left.AddToClassList("dd-tree-pane");
            var buttons = new VisualElement();
            buttons.AddToClassList("dd-tree-buttons");
            buttons.Add(new Button(() => Apply(() => LevelEditOps.Add(session.draft, selected, LevelAssetOps.DefaultHazard()))) { text = "Add" });
            buttons.Add(new Button(() => Apply(() => LevelEditOps.AddCannon(session.draft, LevelAssetOps.DefaultCannonHazard(), false))) { text = "+ Floor Cannon", tooltip = "Place a cannon on the floor (emerges up). Edit position and orientation numerically or with the Scene View handle." });
            buttons.Add(new Button(() => Apply(() => LevelEditOps.AddCannon(session.draft, LevelAssetOps.DefaultCannonHazard(), true))) { text = "+ Wall Cannon", tooltip = "Place a cannon on the wall (emerges into the arena). Adjust orientation numerically." });
            buttons.Add(new Button(() => Apply(() => LevelEditOps.Clone(session.draft, selected))) { text = "Clone" });
            buttons.Add(new Button(() => Apply(() => { LevelEditOps.ToggleEnabled(session.draft, selected); return selected; })) { text = "Enable/Disable" });
            buttons.Add(new Button(() => Apply(() => LevelEditOps.Move(session.draft, selected, -1))) { text = "▲" });
            buttons.Add(new Button(() => Apply(() => LevelEditOps.Move(session.draft, selected, +1))) { text = "▼" });
            buttons.Add(new Button(OnRemove) { text = "Remove" });
            left.Add(buttons);

            tree = new TreeView { fixedItemHeight = 20, selectionType = SelectionType.Single };
            tree.style.flexGrow = 1;
            tree.makeItem = () => new Label();
            tree.bindItem = (e, i) =>
            {
                var n = tree.GetItemDataForIndex<NodeRef>(i);
                var lbl = (Label)e;
                bool on = true;
                lbl.text = session == null ? "" : LevelTreeView.Label(session.draft, n, out on);
                lbl.EnableInClassList("dd-disabled", !on);
            };
            tree.selectionChanged += OnTreeSelection;
            left.Add(tree);
            split.Add(left);

            inspector = new ScrollView();
            inspector.AddToClassList("dd-inspector");
            split.Add(inspector);
            rootVisualElement.Add(split);

            timeline = new LevelTimelineView();
            timeline.TimeChanged += t => { previewTime = t; LevelSceneGizmos.Repaint(); };
            timeline.DummyChanged += RefreshPreview;
            timeline.SpawnerClicked += SelectNode;
            timeline.CameraRequested += top => LevelSceneGizmos.FrameArena(top, preview != null ? preview.arenaRadius : 13f);
            rootVisualElement.Add(timeline);

            issueList = new ScrollView();
            issueList.AddToClassList("dd-issues");
            rootVisualElement.Add(issueList);
            status = new Label();
            status.AddToClassList("dd-status");
            rootVisualElement.Add(status);

            Undo.undoRedoPerformed -= OnUndoRedo;
            Undo.undoRedoPerformed += OnUndoRedo;

            Resume();
        }

        void OnEnable()
        {
            LevelSceneGizmos.Attach(this);
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        void OnDisable()
        {
            Undo.undoRedoPerformed -= OnUndoRedo;
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            LevelSceneGizmos.Detach(this);
            FlushMirror(); // also runs before every domain reload
        }

        void OnDestroy() { session?.Destroy(); }

        // ---- session ----

        /// <summary>Continues the current session, or the draft that survived a domain reload, or reopens the last asset.</summary>
        void Resume()
        {
            if (session == null && lastAsset != null)
            {
                if (liveDraft != null) session = LevelDraft.Adopt(lastAsset, liveDraft);
                else { OpenAsset(lastAsset, null, silent: true); return; }
            }
            levelField?.SetValueWithoutNotify(session?.asset);
            TrackDraft();
            Refresh();
        }

        void OpenAsset(DeathDebtLevelDefinition asset, Object previous, bool silent = false)
        {
            if (!silent && session != null && session.IsDirty && !ConfirmDiscard())
            {
                levelField.SetValueWithoutNotify(session.asset);
                return;
            }
            if (session != null) LevelDraftStore.Delete(session.asset); // its changes were discarded (or there were none)
            session?.Destroy();
            session = asset == null ? null : LevelDraft.Open(asset);
            if (session != null) OfferRecovery(auto: PreviewSession.IsActive);
            lastAsset = asset;
            selected = NodeRef.Level;
            levelField?.SetValueWithoutNotify(asset);
            TrackDraft();
            Refresh();
        }

        /// <summary>Picks up a draft left in the store (crash, editor restart): asks first unless a preview is returning.</summary>
        void OfferRecovery(bool auto)
        {
            var record = LevelDraftStore.Find(session.asset, out string file);
            if (record == null) return;
            var restored = LevelDraftStore.TryLoad(record, file, out string error);
            if (restored == null)
            {
                string msg = $"Could not recover the unsaved draft of '{record.displayName}' ({error}). It was kept as {System.IO.Path.GetFileName(file)}.corrupt in {LevelDraftStore.Dir}; the saved level is open.";
                Debug.LogWarning("[Level Editor] " + msg);
                if (status != null) status.text = msg;
                return;
            }
            bool differs = JsonUtility.ToJson(restored) != JsonUtility.ToJson(session.asset);
            if (!differs || !(auto || RecoveryPrompt(record)))
            {
                DestroyImmediate(restored);
                LevelDraftStore.Delete(session.asset);
                return;
            }
            var asset = session.asset;
            session.Destroy();
            session = LevelDraft.Adopt(asset, restored);
        }

        /// <summary>Called by <see cref="PreviewSession"/> on return. Returns where the draft came from.</summary>
        public string RestoreAfterPreview(DeathDebtLevelDefinition asset, string draftFile, NodeRef node, float time)
        {
            string source = "memory";
            if (session == null || session.asset != asset || session.draft == null)
            {
                session?.Destroy();
                session = null;
                if (liveDraft != null && lastAsset == asset) session = LevelDraft.Adopt(asset, liveDraft);
                else
                {
                    DeathDebtLevelDefinition d = null;
                    try { d = LevelLaunch.Load(draftFile); }
                    catch (System.Exception e) { Debug.LogWarning($"[Level Editor] Preview draft unreadable ({e.Message}); reopening the saved level."); }
                    session = d != null ? LevelDraft.Adopt(asset, d) : LevelDraft.Open(asset);
                    source = d != null ? "json" : "asset";
                }
            }
            lastAsset = asset;
            levelField?.SetValueWithoutNotify(asset);
            TrackDraft();
            selected = LevelEditOps.Valid(session.draft, node) ? node : NodeRef.Level;
            Refresh();
            SetPreviewTime(time);
            return source;
        }

        /// <summary>An element can track only one SerializedObject, so each session gets a fresh tracker element.</summary>
        void TrackDraft()
        {
            draftTracker?.RemoveFromHierarchy();
            draftTracker = null;
            liveDraft = session?.draft;
            if (session == null) return;
            draftTracker = new VisualElement { name = "draft-tracker" };
            draftTracker.style.display = DisplayStyle.None;
            rootVisualElement.Add(draftTracker);
            draftTracker.TrackSerializedObjectValue(session.so, _ => OnDraftChanged());
        }

        bool ConfirmDiscard() =>
            EditorUtility.DisplayDialog("Unsaved changes", "Discard unsaved changes to this level?", "Discard", "Cancel");

        void OnDraftChanged()
        {
            RefreshTree(keepSelection: true);
            RefreshIssues();
            UpdateTitle();
            if (InspectorKey() != inspectorKey) ShowInspector(); // e.g. the wave mode changed
            else UpdateHints();
            RefreshPreview();
            ScheduleMirror();
        }

        // ---- draft mirror + Preview Game (G4) ----

        /// <summary>Debounced write of the draft mirror (or its removal once the draft matches the asset again).</summary>
        void ScheduleMirror()
        {
            if (rootVisualElement == null) { FlushMirror(); return; }
            mirrorJob ??= rootVisualElement.schedule.Execute(FlushMirror);
            mirrorJob.ExecuteLater(MirrorDelayMs);
        }

        void FlushMirror()
        {
            mirrorJob?.Pause();
            if (session == null || session.AssetMissing || session.draft == null) return;
            if (session.IsDirty) LevelDraftStore.Write(session);
            else LevelDraftStore.Delete(session.asset);
        }

        void OnPreview()
        {
            FlushMirror();
            if (!PreviewSession.Start(this, out string reason)) status.text = "Preview: " + reason;
        }

        void OnPlayModeChanged(PlayModeStateChange _) => UpdatePlayButtons();

        void UpdatePlayButtons()
        {
            if (previewButton == null) return;
            bool busy = EditorApplication.isPlayingOrWillChangePlaymode;
            previewButton.SetEnabled(!busy && session != null && !session.AssetMissing && errorCount == 0);
            returnButton.SetEnabled(EditorApplication.isPlaying && PreviewSession.IsActive);
        }

        public override void DiscardChanges()
        {
            if (session != null) LevelDraftStore.Delete(session.asset);
            session?.Destroy();
            session = null; // so the closing OnDisable doesn't write the discarded draft back
            liveDraft = null;
            base.DiscardChanges();
        }

        // ---- preview (G3) ----

        public LevelDraft Session => session;
        public NodeRef Selected => selected;
        public int PreviewWave => previewWave;
        public PreviewResult Preview => preview;
        public float PreviewTime => previewTime;
        public DummyPlayer Dummy => dummy;

        public void SelectNode(NodeRef node)
        {
            if (session == null || !LevelEditOps.Valid(session.draft, node)) return;
            selected = node;
            RefreshTree(keepSelection: true);
            ShowInspector();
            RefreshPreview();
        }

        public void PreviewInputsChanged() => RefreshPreview();

        /// <summary>Moves the preview clock (scrub) to <paramref name="t"/> seconds into the previewed wave.</summary>
        public void SetPreviewTime(float t)
        {
            if (timeline != null) timeline.SetTime(Mathf.Clamp(t, 0f, preview?.wave != null ? preview.wave.activeSeconds : 0f), notify: true);
            else previewTime = t;
        }

        /// <summary>Re-simulates the wave containing the selection, then repaints the timeline and Scene View.</summary>
        void RefreshPreview()
        {
            dummy ??= new DummyPlayer();
            previewWave = session == null ? -1 : PreviewSimulator.WaveIndexFor(session.draft, selected);
            if (previewWave < 0) preview = null;
            else
            {
                var l = session.draft;
                var w = l.hazards.waves[previewWave];
                string blocked = LevelValidator.PreviewBlocker(w);
                preview = blocked == null ? PreviewSimulator.Simulate(w, l.rules, PreviewSimulator.ResolveArena(l), dummy) : null;
                if (blocked != null && status != null) status.text = $"Preview paused: {blocked}. Fix the error in the issue list.";
            }
            timeline?.Show(session?.draft, previewWave, selected, preview, dummy, previewTime);
            if (timeline != null) previewTime = timeline.Now;
            LevelSceneGizmos.Repaint();
        }

        void OnUndoRedo()
        {
            if (session == null) return;
            session.so.Update();
            if (!LevelEditOps.Valid(session.draft, selected)) selected = NodeRef.Level;
            Refresh();
        }

        // ---- toolbar actions ----

        void OnNew()
        {
            if (session != null && session.IsDirty && !ConfirmDiscard()) return;
            string path = EditorUtility.SaveFilePanelInProject("New Level", "Level_New", "asset", "Choose where to create the level.", LevelMigration.LevelDir);
            if (string.IsNullOrEmpty(path)) return;
            OpenAsset(LevelAssetOps.New(path), null, silent: true);
        }

        void OnDuplicate()
        {
            if (session == null || session.AssetMissing) return;
            if (session.IsDirty && !EditorUtility.DisplayDialog("Duplicate",
                    "Duplicate copies the saved level file, without your unsaved changes. To copy the changes too, use Save As instead.",
                    "Duplicate saved file", "Cancel"))
                return;
            string src = AssetDatabase.GetAssetPath(session.asset);
            string path = src.Replace(".asset", "_Copy.asset");
            var copy = LevelAssetOps.Duplicate(session.asset, path);
            if (copy != null) OpenAsset(copy, null);
        }

        void OnSave()
        {
            if (session == null) return;
            if (session.AssetMissing)
            {
                EditorUtility.DisplayDialog("Level file missing",
                    "The level file was deleted or moved out of the project. Choose where to save this draft.", "Save As…");
                OnSaveAs();
                return;
            }
            string path = AssetDatabase.GetAssetPath(session.asset);
            LevelAssetOps.Save(session);
            Refresh();
            status.text = errorCount > 0
                ? $"Saved {path}. It has {errorCount} error(s), so it can't be launched until they're fixed."
                : $"Saved {path}";
        }

        void OnSaveAs()
        {
            if (session == null) return;
            string suggested = (session.AssetMissing ? session.draft.name : session.asset.name) + "_Copy";
            string path = EditorUtility.SaveFilePanelInProject("Save Level As", suggested,"asset", "Choose where to save the copy.", LevelMigration.LevelDir);
            if (string.IsNullOrEmpty(path)) return;
            var a = LevelAssetOps.SaveAs(session, path);
            if (a == null) { status.text = "Save As failed: choose a .asset path inside the project's Assets folder."; return; }
            lastAsset = a;
            levelField.SetValueWithoutNotify(a);
            TrackDraft();
            Refresh();
            status.text = $"Saved as {AssetDatabase.GetAssetPath(a)}";
        }

        void OnRevert()
        {
            if (session == null || !session.IsDirty) return;
            if (session.AssetMissing) { status.text = "Nothing to revert to: the level file is missing. Use Save As to keep this draft."; return; }
            if (!EditorUtility.DisplayDialog("Revert", "Discard all unsaved changes?", "Revert", "Cancel")) return;
            Revert();
        }

        /// <summary>Discards the draft without asking (callers confirm first). Keeps the selection when it still exists.</summary>
        public void Revert()
        {
            if (session == null || !LevelAssetOps.Revert(session)) return;
            if (!LevelEditOps.Valid(session.draft, selected)) selected = NodeRef.Level;
            TrackDraft();
            Refresh();
        }

        void OnRemove()
        {
            if (session == null || selected.kind == NodeKind.Level) return;
            if (!EditorUtility.DisplayDialog("Remove", "Remove the selected node and everything under it?", "Remove", "Cancel")) return;
            Apply(() => { LevelEditOps.Remove(session.draft, selected); return NodeRef.Level; });
        }

        /// <summary>Runs a structural edit on the draft, then refreshes everything and selects the returned node.</summary>
        void Apply(System.Func<NodeRef> edit)
        {
            if (session == null) return;
            Undo.IncrementCurrentGroup();
            var result = edit();
            Undo.IncrementCurrentGroup();
            session.so.Update();
            selected = LevelEditOps.Valid(session.draft, result) ? result : NodeRef.Level;
            Refresh();
        }

        // ---- views ----

        void Refresh()
        {
            RefreshTree(keepSelection: true);
            ShowInspector();
            RefreshIssues();
            UpdateTitle();
            RefreshPreview();
            ScheduleMirror();
        }

        void RefreshTree(bool keepSelection)
        {
            if (tree == null) return;
            suppressSelection = true;
            if (session == null) tree.SetRootItems(new List<TreeViewItemData<NodeRef>>());
            else tree.SetRootItems(LevelTreeView.BuildItems(session.draft));
            tree.Rebuild();
            tree.ExpandAll();
            if (session != null && keepSelection) tree.SetSelectionByIdWithoutNotify(new[] { selected.Key });
            suppressSelection = false;
        }

        void OnTreeSelection(IEnumerable<object> items)
        {
            if (suppressSelection) return;
            foreach (var o in items) { selected = (NodeRef)o; break; }
            ShowInspector();
            RefreshPreview();
        }

        void ShowInspector()
        {
            // Before CreateGUI (e.g. a preview return right after the domain reload); CreateGUI's Resume rebuilds it.
            if (inspector == null) return;
            inspector.Clear();
            hinted.Clear();
            hintRule = null;
            inspectorKey = InspectorKey();
            if (session == null) { inspector.Add(new Label("Open or create a level (toolbar).")); return; }
            var so = session.so;
            so.Update();

            SerializedProperty prop;
            HashSet<string> skip;
            string id = "";
            switch (selected.kind)
            {
                case NodeKind.Level:
                    id = session.draft.levelId;
                    AddField(so.FindProperty("displayName"));
                    AddField(so.FindProperty("arena"));
                    AddField(so.FindProperty("rules"));
                    AddField(so.FindProperty("objective"));
                    AddField(so.FindProperty("economy"));
                    AddField(so.FindProperty("markers"));
                    AddField(so.FindProperty("damageOverrides"));
                    AddField(so.FindProperty("powerUps"));
                    break;
                case NodeKind.Cannon:
                    prop = so.FindProperty($"cannons.Array.data[{selected.s}]");
                    id = session.draft.cannons[selected.s].cannonId;
                    skip = new HashSet<string> { "cannonId" };
                    AddChildren(prop, skip);
                    break;
                case NodeKind.Wave:
                    prop = so.FindProperty($"hazards.waves.Array.data[{selected.w}]");
                    id = session.draft.hazards.waves[selected.w].waveId;
                    skip = new HashSet<string> { "groups", "waveId" };
                    hintRule = n => LevelFieldHints.ForWave(SelectedWave(), n);
                    AddChildren(prop, skip);
                    break;
                case NodeKind.Group:
                    prop = so.FindProperty($"hazards.waves.Array.data[{selected.w}].groups.Array.data[{selected.g}]");
                    id = session.draft.hazards.waves[selected.w].groups[selected.g].groupId;
                    skip = new HashSet<string> { "spawners", "groupId" };
                    AddChildren(prop, skip);
                    break;
                default:
                    prop = so.FindProperty($"hazards.waves.Array.data[{selected.w}].groups.Array.data[{selected.g}].spawners.Array.data[{selected.s}]");
                    id = session.draft.hazards.waves[selected.w].groups[selected.g].spawners[selected.s].spawnerId;
                    skip = new HashSet<string> { "spawnerId", "cannonId" };
                    hintRule = n => LevelFieldHints.ForSpawner(SelectedSpawner(), n);
                    AddCannonBinding(prop);
                    AddChildren(prop, skip);
                    break;
            }
            var idLabel = new Label($"{selected.kind} ID {id}");
            idLabel.AddToClassList("dd-id");
            inspector.Insert(0, idLabel);

            var wave = SelectedWave();
            if (wave != null && wave.mode == WaveMode.Random)
            {
                var note = new VisualElement();
                note.AddToClassList("dd-note");
                note.Add(new Label(LevelFieldHints.RandomWaveNote));
                int wi = selected.w;
                note.Add(new Button(() => Apply(() => LevelEditOps.ConvertToAuthored(session.draft, wi, LevelAssetOps.DefaultHazard())))
                    { text = "Convert to Authored", tooltip = "Switch this wave to Authored and add a starter spawner per family. Undo-able." });
                inspector.Insert(1, note);
            }
            UpdateHints();
        }

        /// <summary>The inspector is rebuilt when this changes (node or wave mode), otherwise only its hints update.</summary>
        string InspectorKey()
        {
            var w = SelectedWave();
            return session == null ? "" : $"{selected.Key}:{w?.mode}";
        }

        LevelWave SelectedWave() =>
            session != null && selected.kind != NodeKind.Level && selected.kind != NodeKind.Cannon && LevelEditOps.Valid(session.draft, selected) ? session.draft.hazards.waves[selected.w] : null;

        LevelSpawner SelectedSpawner() =>
            session != null && selected.kind == NodeKind.Spawner && LevelEditOps.Valid(session.draft, selected)
                ? session.draft.hazards.waves[selected.w].groups[selected.g].spawners[selected.s] : null;

        /// <summary>Greys fields that currently have no effect and shows why (they stay editable).</summary>
        void UpdateHints()
        {
            foreach (var (field, hint, name) in hinted)
            {
                string why = hintRule?.Invoke(name);
                field.EnableInClassList("dd-inactive", why != null);
                hint.text = why ?? "";
                hint.style.display = why == null ? DisplayStyle.None : DisplayStyle.Flex;
            }
        }

        /// <summary>Dropdown that binds the selected spawner to one of the level's placed cannons (or none = legacy wall emitter).</summary>
        void AddCannonBinding(SerializedProperty spawnerProp)
        {
            var idProp = spawnerProp.FindPropertyRelative("cannonId");
            if (idProp == null) return;
            var cannons = session.draft.cannons;
            var spawnerHazard = spawnerProp.FindPropertyRelative("hazard")?.objectReferenceValue as HazardDefinition;
            var choices = new List<string> { spawnerHazard != null && spawnerHazard.IsCannon ? "(automatic: a placed cannon of this hazard)" : "(none: legacy wall emitter)" };
            int index = 0;
            for (int i = 0; i < cannons.Count; i++)
            {
                var c = cannons[i];
                string type = c.hazard != null ? c.hazard.name : $"{c.Kind}, legacy";
                string warn = spawnerHazard != null && spawnerHazard.kind != c.Kind ? "⚠ different family · " : "";
                choices.Add($"{warn}{c.label} · {type} · {c.cannonId.Substring(0, System.Math.Min(6, c.cannonId.Length))}");
                if (c.cannonId == idProp.stringValue) index = i + 1;
            }
            var dd = new DropdownField("Cannon", choices, index)
            {
                tooltip = "Optional. A spawner whose Hazard is a cannon hazard fires from a placed cannon of that hazard automatically; pick one here to fix which cannon fires it."
            };
            string path = idProp.propertyPath;
            dd.RegisterValueChangedCallback(_ =>
            {
                var so = session.so;
                so.Update();
                var p = so.FindProperty(path);
                if (p == null) return;
                int k = dd.index - 1;
                p.stringValue = k >= 0 && k < cannons.Count ? cannons[k].cannonId : "";
                so.ApplyModifiedProperties();
                RefreshIssues();
            });
            inspector.Add(dd);
        }

        void AddChildren(SerializedProperty prop, HashSet<string> skip)
        {
            if (prop == null) return;
            var it = prop.Copy();
            var end = prop.GetEndProperty();
            bool enter = it.NextVisible(true);
            while (enter && !SerializedProperty.EqualContents(it, end))
            {
                if (!skip.Contains(it.name)) AddField(it, hintable: hintRule != null);
                enter = it.NextVisible(false);
            }
        }

        void AddField(SerializedProperty p, bool hintable = false)
        {
            if (p == null) return;
            var f = new PropertyField(p.Copy());
            f.Bind(session.so);
            inspector.Add(f);
            if (!hintable) return;
            var hint = new Label();
            hint.AddToClassList("dd-hint");
            hint.style.display = DisplayStyle.None;
            inspector.Add(hint);
            hinted.Add((f, hint, p.name));
        }

        void RefreshIssues()
        {
            if (issueList == null) return;
            issueList.Clear();
            errorCount = 0;
            if (session == null) { UpdatePlayButtons(); return; }
            var issues = LevelValidator.Validate(session.draft);
            int errors = 0, warnings = 0;
            foreach (var i in issues)
            {
                if (i.severity == Severity.Error) errors++; else warnings++;
                var row = new Label((i.severity == Severity.Error ? "✖ " : "⚠ ") + i.message);
                row.AddToClassList(i.severity == Severity.Error ? "dd-error" : "dd-warning");
                var node = i.node;
                row.RegisterCallback<ClickEvent>(_ => { selected = node; Refresh(); });
                issueList.Add(row);
            }
            if (issues.Count == 0)
            {
                var ok = new Label("✔ No problems found.");
                ok.AddToClassList("dd-ok");
                issueList.Add(ok);
            }
            status.text = errors > 0 ? $"{errors} error(s) block launching · {warnings} warning(s)"
                : warnings > 0 ? $"Valid, ready to launch · {warnings} warning(s) (warnings don't block launching)" : "Valid, ready to launch";
            errorCount = errors;
            UpdatePlayButtons();
        }

        void UpdateTitle()
        {
            bool dirty = session != null && session.IsDirty;
            hasUnsavedChanges = dirty;
            saveChangesMessage = "This level has unsaved changes. Save before closing?";
            if (titleLabel != null)
                titleLabel.text = session == null ? "" : session.AssetMissing ? "● unsaved · level file missing (use Save As)" : dirty ? "● unsaved" : "saved";
        }

        public override void SaveChanges()
        {
            if (session != null && !LevelAssetOps.Save(session)) OnSaveAs(); // file missing: ask where to keep the draft
            base.SaveChanges();
        }
    }
}
