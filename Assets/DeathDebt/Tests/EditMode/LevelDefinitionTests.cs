using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using DeathDebt.Editor;

namespace DeathDebt.Tests
{
    /// <summary>Gate G1: the embedded level model serializes, copies independently, validates, and matches the legacy schedule.</summary>
    public class LevelDefinitionTests
    {
        readonly List<Object> made = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in made) if (o != null) Object.DestroyImmediate(o);
            made.Clear();
        }

        T Track<T>(T o) where T : Object { made.Add(o); return o; }

        static WaveSchedule Schedule() => AssetDatabase.LoadAssetAtPath<WaveSchedule>(RunContentBuilder.SchedulePath);
        static List<CardDefinition> Cards() => RunContentBuilder.EnsureCards();

        DeathDebtLevelDefinition Converted() =>
            Track(LevelMigration.Convert(Schedule(), Cards(), AssetDatabase.LoadAssetAtPath<ExperimentTuning>(ArenaBuilder.TuningPath)));

        static void AssertSameWave(WaveSchedule.Wave a, WaveSchedule.Wave b, string ctx)
        {
            Assert.AreEqual(a.label, b.label, ctx);
            Assert.AreEqual(a.activeSeconds, b.activeSeconds, ctx + " activeSeconds");
            Assert.AreEqual(a.maxActive, b.maxActive, ctx + " maxActive");
            Assert.AreEqual(a.spawnInterval, b.spawnInterval, ctx + " spawnInterval");
            Assert.AreEqual(a.firstSpawnDelay, b.firstSpawnDelay, ctx + " firstSpawnDelay");
            Assert.AreEqual(a.families.Count, b.families.Count, ctx + " family count");
            for (int i = 0; i < a.families.Count; i++)
            {
                Assert.AreSame(a.families[i].hazard, b.families[i].hazard, ctx + " family hazard");
                Assert.AreEqual(a.families[i].weight, b.families[i].weight, ctx + " family weight");
                Assert.AreEqual(a.families[i].maxActive, b.families[i].maxActive, ctx + " family maxActive");
            }
        }

        // ---- serialization ----

        [Test]
        public void SerializedObject_ExposesInheritedLevelWaveFields_AndPersistsEdits()
        {
            var level = Converted();
            var so = new SerializedObject(level);
            var wave0 = so.FindProperty("hazards.waves.Array.data[0]");
            Assert.IsNotNull(wave0.FindPropertyRelative("label"), "inherited label");
            Assert.IsNotNull(wave0.FindPropertyRelative("families"), "inherited families");
            Assert.AreEqual(20f, wave0.FindPropertyRelative("activeSeconds").floatValue);
            Assert.AreEqual((int)WaveMode.Random, wave0.FindPropertyRelative("mode").enumValueIndex);

            wave0.FindPropertyRelative("activeSeconds").floatValue = 33f;
            wave0.FindPropertyRelative("label").stringValue = "Edited";
            so.ApplyModifiedPropertiesWithoutUndo();
            Assert.AreEqual(33f, level.hazards.waves[0].activeSeconds);
            Assert.AreEqual("Edited", level.hazards.waves[0].label);
        }

        [Test]
        public void JsonRoundTrip_KeepsNestedValuesAndAssetReferences()
        {
            var level = Converted();
            var cube = level.hazards.waves[0].families[0].hazard;
            var card = level.powerUps.events[0].pool[0];
            var g = new SpawnGroup { name = "G", startTime = 1.5f };
            g.spawners.Add(new LevelSpawner { hazard = cube, bearingDegrees = 123f, angularSweepPerShot = 7f, count = 4, speed = 2.5f });
            level.hazards.waves[1].groups.Add(g);
            level.hazards.waves[1].mode = WaveMode.Mixed;
            level.rules.authoredMaxWaitSeconds = 1.25f;
            level.EnsureIds();

            string json = EditorJsonUtility.ToJson(level);
            var copy = Track(ScriptableObject.CreateInstance<DeathDebtLevelDefinition>());
            EditorJsonUtility.FromJsonOverwrite(json, copy);

            Assert.AreEqual(level.levelId, copy.levelId);
            Assert.AreEqual(level.hazards.waves.Count, copy.hazards.waves.Count);
            AssertSameWave(level.hazards.waves[2], copy.hazards.waves[2], "wave 3");
            var s = copy.hazards.waves[1].groups[0].spawners[0];
            Assert.AreSame(cube, s.hazard, "hazard reference kept");
            Assert.AreEqual(123f, s.bearingDegrees);
            Assert.AreEqual(7f, s.angularSweepPerShot);
            Assert.AreEqual(2.5f, s.speed);
            Assert.AreEqual(WaveMode.Mixed, copy.hazards.waves[1].mode);
            Assert.AreEqual(g.spawners[0].spawnerId, s.spawnerId);
            Assert.AreSame(card, copy.powerUps.events[0].pool[0], "card reference kept");
            Assert.AreEqual(1.25f, copy.rules.authoredMaxWaitSeconds);
            Assert.AreSame(level.arena, copy.arena);
        }

        // ---- IDs and duplicates ----

        [Test]
        public void Ids_AreUniqueAndStable_RegenerateChangesAll()
        {
            var level = Converted();
            level.hazards.waves[0].groups.Add(new SpawnGroup { spawners = { new LevelSpawner() } });
            level.EnsureIds();
            var before = new List<string> { level.levelId, level.hazards.waves[0].waveId, level.hazards.waves[0].groups[0].groupId,
                                            level.hazards.waves[0].groups[0].spawners[0].spawnerId, level.powerUps.events[0].eventId };
            CollectionAssert.AllItemsAreUnique(before);
            foreach (var id in before) Assert.IsNotEmpty(id);

            level.EnsureIds();
            Assert.AreEqual(before[0], level.levelId, "EnsureIds never changes an existing ID");
            Assert.AreEqual(before[3], level.hazards.waves[0].groups[0].spawners[0].spawnerId);

            level.RegenerateIds();
            Assert.AreNotEqual(before[0], level.levelId);
            Assert.AreNotEqual(before[1], level.hazards.waves[0].waveId);
            Assert.AreNotEqual(before[2], level.hazards.waves[0].groups[0].groupId);
            Assert.AreNotEqual(before[3], level.hazards.waves[0].groups[0].spawners[0].spawnerId);
            Assert.AreNotEqual(before[4], level.powerUps.events[0].eventId);
        }

        [Test]
        public void Duplicate_IsAnIndependentDeepCopy()
        {
            var level = Converted();
            var dup = Track(Object.Instantiate(level));
            dup.hazards.waves[0].label = "Changed";
            dup.hazards.waves[0].families[0].weight = 99f;
            dup.hazards.waves[0].families.Add(new WaveSchedule.Family());
            dup.hazards.waves[0].groups.Add(new SpawnGroup());
            dup.powerUps.events[0].pool.Clear();
            dup.rules.seed = 5;

            Assert.AreNotEqual("Changed", level.hazards.waves[0].label);
            Assert.AreNotEqual(99f, level.hazards.waves[0].families[0].weight);
            Assert.AreEqual(1, level.hazards.waves[0].families.Count);
            Assert.AreEqual(0, level.hazards.waves[0].groups.Count);
            Assert.AreEqual(4, level.powerUps.events[0].pool.Count);
            Assert.AreEqual(0, level.rules.seed);

            string idBefore = level.levelId;
            dup.RegenerateIds();
            Assert.AreEqual(idBefore, level.levelId, "Regenerating the copy's IDs leaves the original alone");
            Assert.AreNotEqual(idBefore, dup.levelId);
        }

        // ---- validation ----

        [Test]
        public void Validate_AcceptsMigratedLevel()
        {
            Assert.AreEqual("", Converted().Validate());
        }

        [Test]
        public void Validate_RejectsInvalidObjectivesAndBrokenWaves()
        {
            var level = Converted();
            // G1 (format 2): an objective type without the markers it needs replaces the old "unsupported mode" case.
            level.objective = new LevelObjective { type = DeathDebt.Core.Objectives.ObjectiveType.Collection, requiredCount = 2, timeLimitSeconds = 30f };
            StringAssert.Contains("needs 2 item marker(s)", level.Validate());
            level.objective = new LevelObjective();

            level.hazards.waves[0].mode = WaveMode.Authored;
            StringAssert.Contains("no enabled spawners", level.Validate());

            level.hazards.waves[0].groups.Add(new SpawnGroup { spawners = { new LevelSpawner() } });
            StringAssert.Contains("no hazard", level.Validate());

            level.hazards.waves[0].groups.Clear();
            level.hazards.waves[0].mode = WaveMode.Random;
            level.hazards.waves[1].families.Clear();
            StringAssert.Contains("no families", level.Validate());
        }

        [Test]
        public void Validate_FlagsDuplicateIds()
        {
            var level = Converted();
            level.hazards.waves[1].waveId = level.hazards.waves[0].waveId;
            StringAssert.Contains("Duplicate ID", level.Validate());
        }

        // ---- equivalence with the legacy schedule ----

        [Test]
        public void Converted_MatchesWaveSchedule_FieldForField()
        {
            var schedule = Schedule();
            var level = Converted();
            Assert.AreEqual(schedule.Count, level.EnabledWaves().Count);
            Assert.AreEqual(schedule.entrySeparationDegrees, level.rules.entrySeparationDegrees);
            for (int i = 0; i < schedule.Count; i++)
            {
                AssertSameWave(schedule.waves[i], level.hazards.waves[i], $"wave {i + 1}");
                Assert.AreEqual(WaveMode.Random, level.hazards.waves[i].mode);
            }
            Assert.AreEqual(schedule.Count - 1, level.powerUps.events.Count, "one card menu after each non-final wave");
            foreach (var e in level.powerUps.events)
            {
                Assert.IsTrue(e.enabled);
                Assert.AreEqual(3, e.cardsPerMenu);
                Assert.AreEqual(0, e.guaranteed.Count, "C05 stays guaranteed through alwaysOffer");
                CollectionAssert.AreEqual(Cards(), e.pool);
            }
        }

        [Test]
        public void Converted_FamilyPicks_MatchWaveSchedule_ForSameSeed()
        {
            var schedule = Schedule();
            var level = Converted();
            for (int w = 0; w < schedule.Count; w++)
            {
                var a = new System.Random(1234 + w);
                var b = new System.Random(1234 + w);
                for (int i = 0; i < 200; i++)
                {
                    int live = i % (schedule.waves[w].maxActive + 1);
                    var pa = WaveSpawnPlanner.PickFamily(schedule.waves[w], live, h => i % 3 == 0 ? 1 : 0, a);
                    var pb = WaveSpawnPlanner.PickFamily(level.hazards.waves[w], live, h => i % 3 == 0 ? 1 : 0, b);
                    Assert.AreSame(pa, pb, $"wave {w + 1} pick {i}");
                }
            }
        }

        [Test]
        public void MigratedAsset_OnDisk_MatchesConversion_AndLeavesScheduleUntouched()
        {
            var onDisk = LevelMigration.EnsureFourWaveLevel();
            Assert.IsNotNull(onDisk);
            Assert.AreEqual("", onDisk.Validate());
            var fresh = Converted();
            Assert.AreEqual(fresh.hazards.waves.Count, onDisk.hazards.waves.Count);
            for (int i = 0; i < fresh.hazards.waves.Count; i++)
                AssertSameWave(fresh.hazards.waves[i], onDisk.hazards.waves[i], $"disk wave {i + 1}");
            Assert.IsNotEmpty(onDisk.levelId);
            Assert.AreSame(onDisk, LevelMigration.EnsureFourWaveLevel(), "Creating again returns the existing asset");
        }
    }
}
