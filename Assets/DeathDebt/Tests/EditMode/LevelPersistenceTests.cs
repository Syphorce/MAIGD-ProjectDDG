using System.IO;
using System.Linq;
using System.Security.Cryptography;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using DeathDebt.Editor;

namespace DeathDebt.Tests
{
    /// <summary>
    /// Gate G5: Save / Save As / Revert hardening, draft-store isolation and corrupt drafts, invalid-data validation,
    /// and the editor UX helpers (inactive-field hints, Convert to Authored). Assets live in a temporary folder.
    /// </summary>
    public class LevelPersistenceTests
    {
        const string TmpDir = "Assets/DeathDebt/Levels/_G5Tmp";

        static DeathDebtLevelDefinition NewAsset(string name)
        {
            if (!AssetDatabase.IsValidFolder(TmpDir)) AssetDatabase.CreateFolder("Assets/DeathDebt/Levels", "_G5Tmp");
            return LevelAssetOps.New($"{TmpDir}/{name}.asset", name);
        }

        static string FileHash(string assetPath)
        {
            using var md5 = MD5.Create();
            return System.BitConverter.ToString(md5.ComputeHash(File.ReadAllBytes(assetPath)));
        }

        [TearDown]
        public void TearDown()
        {
            if (!AssetDatabase.IsValidFolder(TmpDir)) return;
            foreach (var guid in AssetDatabase.FindAssets("t:DeathDebtLevelDefinition", new[] { TmpDir }))
                LevelDraftStore.Delete(AssetDatabase.LoadAssetAtPath<DeathDebtLevelDefinition>(AssetDatabase.GUIDToAssetPath(guid)));
            AssetDatabase.DeleteAsset(TmpDir);
            if (Directory.Exists(LevelDraftStore.Dir))
                foreach (var f in Directory.GetFiles(LevelDraftStore.Dir, "*.corrupt")) if (f.Contains("G5")) File.Delete(f);
        }

        // ---- Save / Save As / Revert ----

        [Test]
        public void Save_WritesAssetAndClearsMirror()
        {
            var asset = NewAsset("G5Save");
            string path = AssetDatabase.GetAssetPath(asset);
            var d = LevelDraft.Open(asset);
            try
            {
                d.draft.displayName = "Saved Name";
                d.draft.hazards.waves[0].activeSeconds = 41f;
                LevelDraftStore.Write(d);
                Assert.IsTrue(LevelAssetOps.Save(d));
                Assert.IsNull(LevelDraftStore.Find(asset, out _), "Save must drop the draft mirror");
                Assert.IsFalse(d.IsDirty);
                Assert.AreEqual(HideFlags.None, asset.hideFlags);
                StringAssert.Contains("displayName: Saved Name", File.ReadAllText(path));
                StringAssert.Contains("m_ObjectHideFlags: 0", File.ReadAllText(path));
            }
            finally { d.Destroy(); }
        }

        [Test]
        public void SaveAs_NewAssetWithNewIds_OriginalUnchanged_OldMirrorDropped()
        {
            var asset = NewAsset("G5Orig");
            string origPath = AssetDatabase.GetAssetPath(asset);
            string hash = FileHash(origPath);
            var d = LevelDraft.Open(asset);
            try
            {
                string oldLevelId = d.draft.levelId, oldSpawnerId = d.draft.hazards.waves[0].groups[0].spawners[0].spawnerId;
                var hazard = d.draft.hazards.waves[0].groups[0].spawners[0].hazard;
                d.draft.hazards.waves[0].groups[0].spawners[0].bearingDegrees = 123f;
                LevelDraftStore.Write(d);

                var copy = LevelAssetOps.SaveAs(d, $"{TmpDir}/G5Copy.asset");
                Assert.IsNotNull(copy);
                Assert.AreSame(copy, d.asset, "editing continues on the new asset");
                Assert.IsFalse(d.IsDirty);
                Assert.AreNotEqual(oldLevelId, copy.levelId);
                Assert.AreNotEqual(oldSpawnerId, copy.hazards.waves[0].groups[0].spawners[0].spawnerId);
                Assert.AreSame(hazard, copy.hazards.waves[0].groups[0].spawners[0].hazard, "shared hazard reference kept");
                Assert.AreEqual(123f, copy.hazards.waves[0].groups[0].spawners[0].bearingDegrees, 1e-4f);
                Assert.AreEqual(hash, FileHash(origPath), "original asset file must not change");
                Assert.IsNull(LevelDraftStore.Find(asset, out _), "the original's mirror is stale after Save As");
                Assert.IsEmpty(copy.Validate());
            }
            finally { d.Destroy(); }
        }

        [Test]
        public void SaveAs_RejectsPathOutsideAssets()
        {
            var d = LevelDraft.Open(NewAsset("G5Reject"));
            try
            {
                Assert.IsNull(LevelAssetOps.SaveAs(d, "C:/Temp/G5.asset"));
                Assert.IsNull(LevelAssetOps.SaveAs(d, $"{TmpDir}/G5.txt"));
            }
            finally { d.Destroy(); }
        }

        [Test]
        public void Revert_RestoresAssetValuesAndClearsMirror()
        {
            var asset = NewAsset("G5Revert");
            var d = LevelDraft.Open(asset);
            try
            {
                d.draft.hazards.waves[0].maxActive = 9;
                LevelDraftStore.Write(d);
                Assert.IsTrue(LevelAssetOps.Revert(d));
                Assert.AreEqual(asset.hazards.waves[0].maxActive, d.draft.hazards.waves[0].maxActive);
                Assert.IsFalse(d.IsDirty);
                Assert.IsNull(LevelDraftStore.Find(asset, out _));
            }
            finally { d.Destroy(); }
        }

        [Test]
        public void MissingAsset_SaveAndRevertRefuse_SaveAsKeepsDraft()
        {
            var asset = NewAsset("G5Missing");
            var d = LevelDraft.Open(asset);
            try
            {
                d.draft.displayName = "Orphan draft";
                AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(asset));
                Assert.IsTrue(d.AssetMissing);
                Assert.IsTrue(d.IsDirty);
                Assert.IsFalse(LevelAssetOps.Save(d));
                Assert.IsFalse(LevelAssetOps.Revert(d));
                var kept = LevelAssetOps.SaveAs(d, $"{TmpDir}/G5Rescued.asset");
                Assert.IsNotNull(kept);
                Assert.AreEqual("Orphan draft", kept.displayName);
                Assert.IsFalse(d.AssetMissing);
            }
            finally { d.Destroy(); }
        }

        // ---- draft store ----

        [Test]
        public void DraftStore_AssetsSharingLevelIdKeepSeparateDrafts()
        {
            var a = NewAsset("G5SameIdA");
            string pathB = $"{TmpDir}/G5SameIdB.asset";
            Assert.IsTrue(AssetDatabase.CopyAsset(AssetDatabase.GetAssetPath(a), pathB)); // Project-window style copy: same levelId
            var b = AssetDatabase.LoadAssetAtPath<DeathDebtLevelDefinition>(pathB);
            Assert.AreEqual(a.levelId, b.levelId);
            var da = LevelDraft.Open(a);
            var db = LevelDraft.Open(b);
            try
            {
                da.draft.displayName = "Draft A";
                db.draft.displayName = "Draft B";
                string fa = LevelDraftStore.Write(da), fb = LevelDraftStore.Write(db);
                Assert.AreNotEqual(fa, fb);
                Assert.AreEqual("Draft A", LevelDraftStore.Find(a, out _).displayName);
                Assert.AreEqual("Draft B", LevelDraftStore.Find(b, out _).displayName);
            }
            finally { da.Destroy(); db.Destroy(); }
        }

        [Test]
        public void DraftStore_CorruptOrNewerDraftIsQuarantinedNotLoaded()
        {
            var asset = NewAsset("G5Corrupt");
            var d = LevelDraft.Open(asset);
            try
            {
                d.draft.displayName = "x";
                string file = LevelDraftStore.Write(d);
                var record = LevelDraftStore.Find(asset, out _);

                record.levelJson = record.levelJson.Replace($"\"formatVersion\":{DeathDebtLevelDefinition.CurrentFormatVersion}", "\"formatVersion\":99");
                StringAssert.Contains("\"formatVersion\":99", record.levelJson);
                Assert.IsNull(LevelDraftStore.TryLoad(record, file, out string error));
                StringAssert.Contains("newer", error);
                Assert.IsFalse(File.Exists(file));
                Assert.IsTrue(File.Exists(file + ".corrupt"));
                Assert.IsNull(LevelDraftStore.Find(asset, out _), "a quarantined draft is never offered again");
                File.Delete(file + ".corrupt");

                file = LevelDraftStore.Write(d);
                record = LevelDraftStore.Find(asset, out _);
                record.levelJson = "{ this is not json";
                LogAssertNoThrow(() => Assert.IsNull(LevelDraftStore.TryLoad(record, file, out error)));
                Assert.IsNotNull(error);
                Assert.IsTrue(File.Exists(file + ".corrupt"));
                File.Delete(file + ".corrupt");
            }
            finally { d.Destroy(); }
        }

        static void LogAssertNoThrow(System.Action a)
        {
            UnityEngine.TestTools.LogAssert.ignoreFailingMessages = true;
            try { a(); }
            finally { UnityEngine.TestTools.LogAssert.ignoreFailingMessages = false; }
        }

        // ---- invalid data ----

        static DeathDebtLevelDefinition AuthoredLevel(out LevelSpawner s)
        {
            var l = ScriptableObject.CreateInstance<DeathDebtLevelDefinition>();
            l.hazards.waves.Add(LevelEditOps.NewWave(1, LevelAssetOps.DefaultHazard()));
            l.EnsureIds();
            s = l.hazards.waves[0].groups[0].spawners[0];
            return l;
        }

        [Test]
        public void Validator_NonFiniteValuesAreErrorsAndPausePreview()
        {
            var l = AuthoredLevel(out var s);
            try
            {
                Assert.IsTrue(LevelValidator.CanLaunch(l));
                Assert.IsNull(LevelValidator.PreviewBlocker(l.hazards.waves[0]));
                foreach (var set in new System.Action[] { () => s.interval = float.NaN, () => s.duration = float.PositiveInfinity, () => s.speed = float.NaN })
                {
                    var keep = JsonUtility.ToJson(s);
                    set();
                    var issues = LevelValidator.Validate(l);
                    Assert.IsTrue(issues.Any(i => i.severity == Severity.Error && i.message.Contains("not a number")), string.Join("\n", issues));
                    Assert.IsFalse(LevelValidator.CanLaunch(l));
                    Assert.IsNotNull(LevelValidator.PreviewBlocker(l.hazards.waves[0]));
                    JsonUtility.FromJsonOverwrite(keep, s);
                }
                l.hazards.waves[0].groups[0].startTime = float.NaN;
                Assert.IsFalse(LevelValidator.CanLaunch(l));
            }
            finally { Object.DestroyImmediate(l); }
        }

        [Test]
        public void Validator_RunawayEmissionCountPausesPreview()
        {
            var l = AuthoredLevel(out var s);
            try
            {
                s.count = 0; s.interval = 0.05f; s.duration = 100000f;
                StringAssert.Contains("emits more than", LevelValidator.PreviewBlocker(l.hazards.waves[0]));
                Assert.IsFalse(LevelValidator.CanLaunch(l));
            }
            finally { Object.DestroyImmediate(l); }
        }

        [Test]
        public void Validator_NewerFormatVersionBlocksLaunch()
        {
            var l = AuthoredLevel(out _);
            try
            {
                l.formatVersion = DeathDebtLevelDefinition.CurrentFormatVersion + 1;
                Assert.IsTrue(LevelValidator.Validate(l).Any(i => i.severity == Severity.Error && i.message.Contains("newer")));
            }
            finally { Object.DestroyImmediate(l); }
        }

        [Test]
        public void Validator_CapWarningSaysItDoesNotBlock()
        {
            var l = AuthoredLevel(out var s);
            try
            {
                l.hazards.waves[0].maxActive = 1;
                s.count = 10; s.interval = 0.5f; s.delay = 0f;
                var issues = LevelValidator.Validate(l);
                var cap = issues.First(i => i.message.Contains("cap is 1"));
                Assert.AreEqual(Severity.Warning, cap.severity);
                StringAssert.Contains("Warning only", cap.message);
                Assert.IsTrue(LevelValidator.CanLaunch(l));
            }
            finally { Object.DestroyImmediate(l); }
        }

        // ---- power-up sequence (G12) ----

        [Test]
        public void CardEvent_PoolOverrideGuaranteedFirstAndChoiceCount()
        {
            var cards = Enumerable.Range(0, 4).Select(i => { var c = ScriptableObject.CreateInstance<CardDefinition>(); c.id = "G5C" + i; return c; }).ToList();
            var go = new GameObject("G5Cards");
            try
            {
                var ctl = go.AddComponent<CardSelectionController>();
                ctl.pool = new System.Collections.Generic.List<CardDefinition> { cards[0], cards[1] };
                ctl.SetSeed(12);
                for (int i = 0; i < 50; i++)
                {
                    ctl.Present(new[] { cards[2], cards[3] }, new[] { cards[3] }, 2);
                    Assert.AreEqual(2, ctl.CurrentOffer.Count);
                    Assert.AreSame(cards[3], ctl.CurrentOffer[0], "guaranteed card offered first");
                    CollectionAssert.IsSubsetOf(ctl.CurrentOffer, new[] { cards[2], cards[3] }, "event pool replaces the default pool");
                }
                ctl.Present(System.Array.Empty<CardDefinition>(), null, 1);
                Assert.AreEqual(1, ctl.CurrentOffer.Count);
                CollectionAssert.IsSubsetOf(ctl.CurrentOffer, ctl.pool, "an empty event pool falls back to the default pool");
            }
            finally
            {
                Object.DestroyImmediate(go);
                foreach (var c in cards) Object.DestroyImmediate(c);
            }
        }

        // ---- UX helpers ----

        [Test]
        public void FieldHints_FlagOnlyFieldsWithoutEffect()
        {
            var s = new LevelSpawner { aim = AimMode.TowardCenter, count = 1 };
            Assert.IsNotNull(LevelFieldHints.ForSpawner(s, nameof(LevelSpawner.aimDegrees)));
            Assert.IsNotNull(LevelFieldHints.ForSpawner(s, nameof(LevelSpawner.angularSweepPerShot)));
            Assert.IsNotNull(LevelFieldHints.ForSpawner(s, nameof(LevelSpawner.interval)));
            Assert.IsNull(LevelFieldHints.ForSpawner(s, nameof(LevelSpawner.bearingDegrees)));

            s.aim = AimMode.HeadingAngle;
            s.count = 0; s.interval = 1f; s.duration = 5f;
            Assert.IsNull(LevelFieldHints.ForSpawner(s, nameof(LevelSpawner.aimDegrees)));
            Assert.IsNull(LevelFieldHints.ForSpawner(s, nameof(LevelSpawner.angularSweepPerShot)));
            Assert.IsNull(LevelFieldHints.ForSpawner(s, nameof(LevelSpawner.interval)));

            var w = new LevelWave { mode = WaveMode.Authored };
            Assert.IsNotNull(LevelFieldHints.ForWave(w, nameof(WaveSchedule.Wave.spawnInterval)));
            Assert.IsNull(LevelFieldHints.ForWave(w, nameof(WaveSchedule.Wave.activeSeconds)));
            w.mode = WaveMode.Mixed;
            Assert.IsNull(LevelFieldHints.ForWave(w, nameof(WaveSchedule.Wave.spawnInterval)));
        }

        [Test]
        public void ConvertToAuthored_MakesVisibleSpawnersAtTheRandomRate_AndUndoes()
        {
            var hazards = AssetDatabase.FindAssets("t:HazardDefinition")
                .Select(g => AssetDatabase.LoadAssetAtPath<HazardDefinition>(AssetDatabase.GUIDToAssetPath(g)))
                .Where(h => h != null && !h.IsCannon).Take(2).ToList(); // WP2: ordinary hazards only; a cannon hazard needs placed cannons to be valid
            Assume.That(hazards.Count, Is.EqualTo(2));
            var l = ScriptableObject.CreateInstance<DeathDebtLevelDefinition>();
            try
            {
                var w = new LevelWave { mode = WaveMode.Random, activeSeconds = 20f, spawnInterval = 2f, firstSpawnDelay = 1f, maxActive = 3 };
                w.families.Add(new WaveSchedule.Family { hazard = hazards[0], weight = 1f });
                w.families.Add(new WaveSchedule.Family { hazard = hazards[1], weight = 3f });
                l.hazards.waves.Add(w);
                l.EnsureIds();
                Assert.IsEmpty(LevelTimeline.Emissions(w, l.rules));

                Undo.IncrementCurrentGroup();
                var node = LevelEditOps.ConvertToAuthored(l, 0, null);
                Undo.IncrementCurrentGroup();
                Assert.AreEqual(NodeKind.Group, node.kind);
                Assert.AreEqual(WaveMode.Authored, w.mode);
                var sp = w.groups[0].spawners;
                Assert.AreEqual(2, sp.Count);
                Assert.AreSame(hazards[0], sp[0].hazard);
                Assert.AreEqual(8f, sp[0].interval, 1e-4f);      // 2 s * total 4 / weight 1
                Assert.AreEqual(8f / 3f, sp[1].interval, 1e-4f); // weight 3
                Assert.AreEqual(1f, sp[0].delay, 1e-4f);
                Assert.AreEqual(3f, sp[1].delay, 1e-4f);
                Assert.IsFalse(string.IsNullOrEmpty(sp[0].spawnerId));

                var em = LevelTimeline.Emissions(w, l.rules);
                Assert.That(em.Count, Is.InRange(8, 12), "about one emission per spawn interval, like the random wave");
                Assert.IsTrue(em.All(e => e.plannedTime < w.activeSeconds), "nothing planned after the wave ends");
                Assert.IsTrue(LevelValidator.CanLaunch(l), string.Join("\n", LevelValidator.Validate(l)));

                Undo.PerformUndo();
                Assert.AreEqual(WaveMode.Random, l.hazards.waves[0].mode);
                Assert.AreEqual(0, l.hazards.waves[0].groups.Count);

                // A Random wave that already has spawners only switches mode.
                l.hazards.waves[0].groups.Add(LevelEditOps.NewGroup(hazards[0]));
                LevelEditOps.ConvertToAuthored(l, 0, null);
                Assert.AreEqual(WaveMode.Authored, l.hazards.waves[0].mode);
                Assert.AreEqual(1, l.hazards.waves[0].groups.Count);
            }
            finally { Undo.ClearUndo(l); Object.DestroyImmediate(l); }
        }
    }
}
