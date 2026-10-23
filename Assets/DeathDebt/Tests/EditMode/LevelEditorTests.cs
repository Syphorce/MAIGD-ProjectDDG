using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using DeathDebt.Editor;

namespace DeathDebt.Tests
{
    /// <summary>Gate G2: level editor CRUD, validation severities, duplicate isolation, Undo, scene.</summary>
    public class LevelEditorTests
    {
        const string TmpDir = "Assets/DeathDebt/Levels/_G2Tmp";
        readonly List<Object> made = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in made) if (o != null) Object.DestroyImmediate(o);
            made.Clear();
            if (AssetDatabase.IsValidFolder(TmpDir)) AssetDatabase.DeleteAsset(TmpDir);
        }

        static HazardDefinition Hazard() => LevelAssetOps.DefaultHazard();

        DeathDebtLevelDefinition NewLevel()
        {
            var l = ScriptableObject.CreateInstance<DeathDebtLevelDefinition>();
            made.Add(l);
            l.arena = AssetDatabase.LoadAssetAtPath<ExperimentTuning>(ArenaBuilder.TuningPath);
            l.hazards.waves.Add(LevelEditOps.NewWave(1, Hazard()));
            l.EnsureIds();
            return l;
        }

        static string TmpPath(string name)
        {
            if (!AssetDatabase.IsValidFolder(TmpDir)) AssetDatabase.CreateFolder("Assets/DeathDebt/Levels", "_G2Tmp");
            return $"{TmpDir}/{name}.asset";
        }

        static IEnumerable<string> AllIds(DeathDebtLevelDefinition l)
        {
            yield return l.levelId;
            foreach (var w in l.hazards.waves)
            {
                yield return w.waveId;
                foreach (var g in w.groups)
                {
                    yield return g.groupId;
                    foreach (var s in g.spawners) yield return s.spawnerId;
                }
            }
            foreach (var e in l.powerUps.events) yield return e.eventId;
        }

        [Test]
        public void HazardLibraryExists() => Assert.IsNotNull(Hazard());

        [Test]
        public void Crud_AddWaveGroupSpawner_AssignsUniqueIdsAndCardEvents()
        {
            var l = NewLevel();
            for (int i = 0; i < 3; i++) LevelEditOps.Add(l, NodeRef.Level, Hazard());
            Assert.AreEqual(4, l.hazards.waves.Count);
            Assert.AreEqual(3, l.powerUps.events.Count, "one card event per gap");

            var g = LevelEditOps.Add(l, new NodeRef(NodeKind.Wave, 0), Hazard());
            Assert.AreEqual(NodeKind.Group, g.kind);
            Assert.AreEqual(2, l.hazards.waves[0].groups.Count);
            var s = LevelEditOps.Add(l, g, Hazard());
            Assert.AreEqual(NodeKind.Spawner, s.kind);
            Assert.AreEqual(2, l.hazards.waves[0].groups[1].spawners.Count);
            var s2 = LevelEditOps.Add(l, s, Hazard()); // sibling
            Assert.AreEqual(3, l.hazards.waves[0].groups[1].spawners.Count);
            Assert.AreEqual(2, s2.s);

            var ids = AllIds(l).ToList();
            Assert.IsTrue(ids.All(x => !string.IsNullOrEmpty(x)));
            Assert.AreEqual(ids.Count, ids.Distinct().Count());
        }

        [Test]
        public void Crud_CloneIsDeepWithNewIds()
        {
            var l = NewLevel();
            var s0 = l.hazards.waves[0].groups[0].spawners[0];
            s0.bearingDegrees = 123f;
            var clone = LevelEditOps.Clone(l, new NodeRef(NodeKind.Wave, 0));
            Assert.AreEqual(1, clone.w);
            var a = l.hazards.waves[0];
            var b = l.hazards.waves[1];
            Assert.AreNotSame(a, b);
            Assert.AreNotEqual(a.waveId, b.waveId);
            Assert.AreNotEqual(a.groups[0].groupId, b.groups[0].groupId);
            Assert.AreNotEqual(a.groups[0].spawners[0].spawnerId, b.groups[0].spawners[0].spawnerId);
            Assert.AreEqual(123f, b.groups[0].spawners[0].bearingDegrees);
            Assert.AreSame(a.groups[0].spawners[0].hazard, b.groups[0].spawners[0].hazard, "library asset stays shared");
            b.groups[0].spawners[0].bearingDegrees = 5f;
            Assert.AreEqual(123f, a.groups[0].spawners[0].bearingDegrees, "clone edits do not leak");
            Assert.AreEqual(1, l.powerUps.events.Count);

            var sc = LevelEditOps.Clone(l, new NodeRef(NodeKind.Spawner, 0, 0, 0));
            Assert.AreEqual(2, l.hazards.waves[0].groups[0].spawners.Count);
            Assert.AreEqual(1, sc.s);
            var ids = AllIds(l).ToList();
            Assert.AreEqual(ids.Count, ids.Distinct().Count());
        }

        [Test]
        public void Crud_ToggleMoveRemove()
        {
            var l = NewLevel();
            LevelEditOps.Add(l, NodeRef.Level, Hazard());
            l.hazards.waves[0].label = "A";
            l.hazards.waves[1].label = "B";

            Assert.IsFalse(LevelEditOps.ToggleEnabled(l, new NodeRef(NodeKind.Wave, 1)));
            Assert.IsFalse(l.hazards.waves[1].enabled);
            Assert.IsTrue(LevelEditOps.ToggleEnabled(l, new NodeRef(NodeKind.Wave, 1)));

            var moved = LevelEditOps.Move(l, new NodeRef(NodeKind.Wave, 1), -1);
            Assert.AreEqual(0, moved.w);
            Assert.AreEqual("B", l.hazards.waves[0].label);
            Assert.AreEqual("A", l.hazards.waves[1].label);
            var edge = LevelEditOps.Move(l, moved, -1);
            Assert.AreEqual(0, edge.w, "cannot move past the first sibling");

            LevelEditOps.Remove(l, new NodeRef(NodeKind.Wave, 0));
            Assert.AreEqual(1, l.hazards.waves.Count);
            Assert.AreEqual("A", l.hazards.waves[0].label);
            Assert.AreEqual(0, l.powerUps.events.Count, "events trimmed to gaps after removal");

            LevelEditOps.Remove(l, new NodeRef(NodeKind.Spawner, 0, 0, 0));
            Assert.AreEqual(0, l.hazards.waves[0].groups[0].spawners.Count);
            LevelEditOps.Remove(l, NodeRef.Level); // no-op
            Assert.AreEqual(1, l.hazards.waves.Count);
        }

        [Test]
        public void Undo_RestoresStructuralEdits()
        {
            var l = NewLevel();
            Undo.IncrementCurrentGroup();
            LevelEditOps.Add(l, NodeRef.Level, Hazard());
            Undo.IncrementCurrentGroup();
            Assert.AreEqual(2, l.hazards.waves.Count);
            Undo.PerformUndo();
            Assert.AreEqual(1, l.hazards.waves.Count, "Undo");
            Undo.PerformRedo();
            Assert.AreEqual(2, l.hazards.waves.Count, "Redo");
            Undo.ClearUndo(l);
        }

        [Test]
        public void Undo_RestoresSerializedObjectEdits()
        {
            var l = NewLevel();
            var so = new SerializedObject(l);
            Undo.IncrementCurrentGroup();
            var p = so.FindProperty("hazards.waves.Array.data[0].groups.Array.data[0].spawners.Array.data[0].bearingDegrees");
            Assert.IsNotNull(p, "inspector path resolves through inherited LevelWave");
            p.floatValue = 77f;
            so.ApplyModifiedProperties();
            Undo.IncrementCurrentGroup();
            Assert.AreEqual(77f, l.hazards.waves[0].groups[0].spawners[0].bearingDegrees);
            Undo.PerformUndo();
            Assert.AreEqual(0f, l.hazards.waves[0].groups[0].spawners[0].bearingDegrees);
            Undo.ClearUndo(l);
        }

        [Test]
        public void Validator_ValidNewLevel_HasNoErrors()
        {
            var l = NewLevel();
            Assert.IsFalse(LevelValidator.HasErrors(LevelValidator.Validate(l)));
            Assert.IsTrue(LevelValidator.CanLaunch(l));
        }

        [Test]
        public void Validator_MissingHazardAndBadValues_AreErrorsAndBlockLaunch()
        {
            var l = NewLevel();
            var s = l.hazards.waves[0].groups[0].spawners[0];
            s.hazard = null;
            s.delay = -1f;
            s.interval = 0f;
            var issues = LevelValidator.Validate(l);
            Assert.IsTrue(issues.Any(i => i.severity == Severity.Error && i.message.Contains("no hazard")));
            Assert.IsTrue(issues.Any(i => i.severity == Severity.Error && i.message.Contains("delay cannot be negative")));
            Assert.IsTrue(issues.Any(i => i.severity == Severity.Error && i.message.Contains("interval")));
            Assert.IsFalse(LevelValidator.CanLaunch(l));
        }

        [Test]
        public void Validator_InvalidObjectiveAndNoWaves_AreErrors()
        {
            var l = NewLevel();
            // G1 (format 2): an Area Control objective with no zone replaces the old "unsupported mode" case.
            l.objective = new LevelObjective { type = DeathDebt.Core.Objectives.ObjectiveType.AreaControl, timeLimitSeconds = 30f, requiredSeconds = 10f };
            Assert.IsTrue(LevelValidator.Validate(l).Any(i => i.severity == Severity.Error && i.message.Contains("zone marker")));
            l.objective = new LevelObjective();
            l.hazards.waves.Clear();
            Assert.IsTrue(LevelValidator.Validate(l).Any(i => i.severity == Severity.Error && i.message.Contains("No enabled waves")));
        }

        [Test]
        public void Validator_MarkerAndSeparation_AreWarningsOnly()
        {
            var l = NewLevel();
            var w = l.hazards.waves[0];
            var s = w.groups[0].spawners[0];
            s.bearingDegrees = 0f; // on the north marker
            var second = LevelEditOps.NewSpawner(Hazard());
            second.bearingDegrees = 10f; // within 30° separation, same time
            second.delay = s.delay;
            w.groups[0].spawners.Add(second);
            l.EnsureIds();
            var issues = LevelValidator.Validate(l);
            Assert.IsTrue(issues.Any(i => i.severity == Severity.Warning && i.message.Contains("compass marker")), "marker warning");
            Assert.IsTrue(issues.Any(i => i.severity == Severity.Warning && i.message.Contains("closer than")), "separation warning");
            Assert.IsFalse(LevelValidator.HasErrors(issues), "warnings never block");
            Assert.IsTrue(LevelValidator.CanLaunch(l));
        }

        [Test]
        public void Validator_CapInducedDelayAndLateEmissions_AreWarnings()
        {
            var l = NewLevel();
            var w = l.hazards.waves[0];
            w.maxActive = 1;
            w.activeSeconds = 5f;
            var s = w.groups[0].spawners[0];
            s.bearingDegrees = 45f;
            s.count = 4;
            s.interval = 0.5f;
            var late = LevelEditOps.NewSpawner(Hazard());
            late.bearingDegrees = 200f;
            late.delay = 30f;
            w.groups[0].spawners.Add(late);
            var issues = LevelValidator.Validate(l);
            Assert.IsTrue(issues.Any(i => i.severity == Severity.Warning && i.message.Contains("cap is 1")));
            Assert.IsTrue(issues.Any(i => i.severity == Severity.Warning && i.message.Contains("after the wave ends")));
            Assert.IsFalse(LevelValidator.HasErrors(issues));
        }

        [Test]
        public void Validator_RunawayEmissionCount_IsError()
        {
            var l = NewLevel();
            var s = l.hazards.waves[0].groups[0].spawners[0];
            s.count = 0;
            s.interval = 0.05f;
            s.duration = 100000f;
            Assert.IsTrue(LevelValidator.Validate(l).Any(i => i.severity == Severity.Error && i.message.Contains("emits more than")));
        }

        [Test]
        public void Validator_MigratedFourWaveLevel_HasNoErrors()
        {
            var l = LevelMigration.EnsureFourWaveLevel();
            Assert.IsNotNull(l);
            Assert.IsFalse(LevelValidator.HasErrors(LevelValidator.Validate(l)));
        }

        [Test]
        public void Duplicate_HasNewIdsIsIndependentAndSharesLibraryAssets()
        {
            var src = LevelAssetOps.New(TmpPath("Src"), "Src");
            LevelEditOps.Add(src, NodeRef.Level, Hazard());
            EditorUtility.SetDirty(src);
            AssetDatabase.SaveAssets();

            var copy = LevelAssetOps.Duplicate(src, TmpPath("Copy"));
            Assert.IsNotNull(copy);
            Assert.AreNotSame(src, copy);
            Assert.AreNotEqual(src.levelId, copy.levelId);
            var srcIds = AllIds(src).ToList();
            var copyIds = AllIds(copy).ToList();
            Assert.IsFalse(srcIds.Intersect(copyIds).Any(), "no ID shared between original and duplicate");
            Assert.AreEqual(src.hazards.waves.Count, copy.hazards.waves.Count);

            copy.hazards.waves[0].groups[0].spawners[0].bearingDegrees = 222f;
            copy.hazards.waves[0].label = "Changed";
            LevelEditOps.Add(copy, NodeRef.Level, Hazard());
            Assert.AreNotEqual(222f, src.hazards.waves[0].groups[0].spawners[0].bearingDegrees);
            Assert.AreNotEqual("Changed", src.hazards.waves[0].label);
            Assert.AreEqual(2, src.hazards.waves.Count);
            Assert.AreEqual(3, copy.hazards.waves.Count);
            Assert.AreSame(src.hazards.waves[0].groups[0].spawners[0].hazard, copy.hazards.waves[0].groups[0].spawners[0].hazard, "shared library asset");
        }

        [Test]
        public void SaveAs_NewIds_SaveAndRevert_Roundtrip()
        {
            var asset = LevelAssetOps.New(TmpPath("Base"), "Base");
            var d = LevelDraft.Open(asset);
            made.Add(d.draft);
            Assert.IsFalse(d.IsDirty);
            Assert.IsTrue((d.draft.hideFlags & HideFlags.NotEditable) == 0, "draft must stay editable in the inspector");

            d.draft.hazards.waves[0].label = "Edited";
            Assert.IsTrue(d.IsDirty);
            LevelAssetOps.Revert(d);
            Assert.AreNotEqual("Edited", d.draft.hazards.waves[0].label, "revert discards the draft edit");
            Assert.IsFalse(d.IsDirty);

            d.draft.hazards.waves[0].label = "Saved";
            LevelAssetOps.Save(d);
            Assert.AreEqual("Saved", asset.hazards.waves[0].label);
            Assert.AreEqual("Base", asset.name, "asset name survives Save");
            Assert.IsFalse(d.IsDirty);

            string oldId = asset.levelId;
            var other = LevelAssetOps.SaveAs(d, TmpPath("Other"));
            Assert.AreNotSame(asset, other);
            Assert.AreNotEqual(oldId, other.levelId);
            Assert.AreSame(other, d.asset);
            Assert.AreEqual("Saved", other.hazards.waves[0].label);
            d.Destroy();
        }

        [Test]
        public void LevelEditorScene_HasArenaOnly_AndIsNotInBuildSettings()
        {
            if (!System.IO.File.Exists(LevelEditorScene.ScenePath)) Assert.IsTrue(LevelEditorScene.Create(), "scene created");
            Assert.IsFalse(EditorBuildSettings.scenes.Any(s => s.path == LevelEditorScene.ScenePath), "not in Build Settings");

            var scene = EditorSceneManager.OpenScene(LevelEditorScene.ScenePath, OpenSceneMode.Additive);
            try
            {
                var roots = scene.GetRootGameObjects().Select(g => g.name).ToList();
                CollectionAssert.Contains(roots, "Arena");
                foreach (var name in new[] { "PlayerRig", "XR Origin", "Player", "RunStateMachine" })
                    CollectionAssert.DoesNotContain(roots, name);
                foreach (var go in scene.GetRootGameObjects())
                {
                    Assert.IsNull(go.GetComponentInChildren<RunStateMachine>(true), "no gameplay systems");
                    Assert.IsNull(go.GetComponentInChildren<HazardSpawner>(true), "no hazard spawner");
                }
            }
            finally { EditorSceneManager.CloseScene(scene, true); }
        }
    }
}
