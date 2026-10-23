using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using DeathDebt.Core.Objectives;

namespace DeathDebt.Tests
{
    /// <summary>
    /// G1 schema migration (level format 1 → 2): every authored level, exactly as committed at the G0 snapshot
    /// (42d1eab, copied to Fixtures/LevelFormat1), imports as a real asset, upgrades to a Survival objective that keeps
    /// its old behaviour, and keeps all IDs, wave timings and spawner bearings, including after a save and reload.
    /// </summary>
    public class LevelFormatMigrationTests
    {
        const string FixtureDir = "Assets/DeathDebt/Tests/EditMode/Fixtures/LevelFormat1";
        const string TmpDir = "Assets/DeathDebt/Levels/_G1MigrationTmp";

        static IEnumerable<string> Fixtures() => new[] { "DD_Level_2", "G5_Demo", "G5_Demo_Copy", "Level_Exp1B_FourWave", "MyFirstLevel" };

        [TearDown]
        public void TearDown()
        {
            if (AssetDatabase.IsValidFolder(TmpDir)) AssetDatabase.DeleteAsset(TmpDir);
        }

        static List<string> Matches(string yaml, string pattern)
        {
            var list = new List<string>();
            foreach (Match m in Regex.Matches(yaml, pattern, RegexOptions.Multiline)) list.Add(m.Groups[1].Value);
            return list;
        }

        // Unity writes floats in their shortest round-trip form, so parsing gives back the exact stored value.
        static List<float> Floats(List<string> values) =>
            values.ConvertAll(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture));

        static List<string> Ids(DeathDebtLevelDefinition l)
        {
            var ids = new List<string> { l.levelId };
            foreach (var w in l.hazards.waves)
            {
                ids.Add(w.waveId);
                foreach (var g in w.groups) { ids.Add(g.groupId); foreach (var s in g.spawners) ids.Add(s.spawnerId); }
            }
            foreach (var e in l.powerUps.events) ids.Add(e.eventId);
            ids.RemoveAll(string.IsNullOrEmpty);
            ids.Sort(System.StringComparer.Ordinal);
            return ids;
        }

        static List<float> Seconds(DeathDebtLevelDefinition l)
        {
            var list = new List<float>();
            foreach (var w in l.hazards.waves) list.Add(w.activeSeconds);
            return list;
        }

        static List<float> Bearings(DeathDebtLevelDefinition l)
        {
            var list = new List<float>();
            foreach (var w in l.hazards.waves)
                foreach (var g in w.groups)
                    foreach (var s in g.spawners) list.Add(s.bearingDegrees);
            return list;
        }

        DeathDebtLevelDefinition ImportFixture(string name, out string yaml)
        {
            yaml = File.ReadAllText(Path.Combine(FixtureDir, name + ".asset.txt"));
            StringAssert.Contains("formatVersion: 1", yaml, "fixture is a format-1 level");
            if (!AssetDatabase.IsValidFolder(TmpDir)) AssetDatabase.CreateFolder("Assets/DeathDebt/Levels", "_G1MigrationTmp");
            string path = $"{TmpDir}/{name}.asset";
            File.WriteAllText(path, yaml);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var l = AssetDatabase.LoadAssetAtPath<DeathDebtLevelDefinition>(path);
            Assert.IsNotNull(l, $"{name} imports as a level");
            return l;
        }

        [Test]
        public void EveryCommittedFormat1Level_UpgradesWithoutLosingData([ValueSource(nameof(Fixtures))] string name)
        {
            var l = ImportFixture(name, out string yaml);

            var expectedIds = Matches(yaml, @"^\s*-?\s*(?:levelId|waveId|groupId|spawnerId|eventId): ([0-9a-f]+)\s*$");
            expectedIds.Sort(System.StringComparer.Ordinal);
            var expectedSeconds = Floats(Matches(yaml, @"^\s*activeSeconds: ([-0-9.eE]+)\s*$"));
            var expectedBearings = Floats(Matches(yaml, @"^\s*bearingDegrees: ([-0-9.eE]+)\s*$"));

            Assert.AreEqual(DeathDebtLevelDefinition.CurrentFormatVersion, l.formatVersion, "upgraded on load");
            Assert.AreEqual(2, DeathDebtLevelDefinition.CurrentFormatVersion);
            Assert.AreEqual(ObjectiveType.Survival, l.objective.type, "format-1 levels only ever ran Survival");
            Assert.AreEqual(0f, l.objective.timeLimitSeconds, "0 = the enabled waves' total: the old behaviour");
            Assert.AreEqual(0, l.markers.Count);
            Assert.AreEqual(0, l.damageOverrides.Count);
            CollectionAssert.AreEqual(expectedIds, Ids(l), "level/wave/group/spawner/event IDs survive");
            CollectionAssert.AreEqual(expectedSeconds, Seconds(l), "wave durations survive");
            CollectionAssert.AreEqual(expectedBearings, Bearings(l), "spawner bearings survive");
            Assert.AreEqual(l.TotalWaveSeconds(), l.ToObjectiveSpec().timeLimitSeconds, 1e-6, "Survival limit = old wave total");
            StringAssert.DoesNotContain("Objective", l.Validate(), "the migrated objective is valid");

            // Save at format 2, reload from disk: nothing changes.
            string path = AssetDatabase.GetAssetPath(l);
            string before = JsonUtility.ToJson(l);
            EditorUtility.SetDirty(l);
            AssetDatabase.SaveAssets();
            StringAssert.Contains($"formatVersion: {DeathDebtLevelDefinition.CurrentFormatVersion}", File.ReadAllText(path));
            Resources.UnloadAsset(l);
            var reloaded = AssetDatabase.LoadAssetAtPath<DeathDebtLevelDefinition>(path);
            Assert.AreEqual(before, JsonUtility.ToJson(reloaded), "format-2 save/reload round trip");
        }

        [Test]
        public void Format1Draft_UpgradesOnLoad()
        {
            var l = ScriptableObject.CreateInstance<DeathDebtLevelDefinition>();
            try
            {
                l.formatVersion = 1;
                l.rules.gameMode = GameMode.Collect;
                l.objective = null;
                Assert.IsTrue(l.UpgradeFormat());
                Assert.AreEqual(ObjectiveType.Collection, l.objective.type, "legacy reserved mode maps to its objective");
                Assert.AreEqual(GameMode.Survival, l.rules.gameMode, "legacy field neutralised");
                Assert.IsFalse(l.UpgradeFormat(), "idempotent");
            }
            finally { Object.DestroyImmediate(l); }
        }

        [Test]
        public void NewerFormat_IsLeftAlone()
        {
            var l = ScriptableObject.CreateInstance<DeathDebtLevelDefinition>();
            try
            {
                l.formatVersion = DeathDebtLevelDefinition.CurrentFormatVersion + 1;
                Assert.IsFalse(l.UpgradeFormat());
                Assert.AreEqual(DeathDebtLevelDefinition.CurrentFormatVersion + 1, l.formatVersion);
            }
            finally { Object.DestroyImmediate(l); }
        }
    }
}
