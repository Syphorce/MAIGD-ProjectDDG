using System.Collections.Generic;
using System.Linq;
using DeathDebt.Core.Objectives;
using DeathDebt.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DeathDebt.Tests.QA
{
    /// <summary>Independent QA (G1): level format 2 migration and Level Editor validation of the objective block.</summary>
    public class QA_G1_LevelMigrationTests
    {
        static readonly string[] LevelPaths =
        {
            "Assets/DeathDebt/Levels/DD_Level_2.asset",
            "Assets/DeathDebt/Levels/G5_Demo.asset",
            "Assets/DeathDebt/Levels/G5_Demo_Copy.asset",
            "Assets/DeathDebt/Levels/Level_Exp1B_FourWave.asset",
            "Assets/DeathDebt/Levels/MyFirstLevel.asset",
        };

        readonly List<Object> temps = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in temps) if (o != null) Object.DestroyImmediate(o);
            temps.Clear();
        }

        DeathDebtLevelDefinition Fresh()
        {
            var l = ScriptableObject.CreateInstance<DeathDebtLevelDefinition>();
            temps.Add(l);
            return l;
        }

        DeathDebtLevelDefinition Clone(DeathDebtLevelDefinition src)
        {
            var c = Object.Instantiate(src);
            temps.Add(c);
            return c;
        }

        static List<Issue> Errors(DeathDebtLevelDefinition l)
        {
            return LevelValidator.Validate(l).Where(i => i.severity == Severity.Error).ToList();
        }

        [Test]
        public void LM01_AllFiveLevelAssets_AreFormat2_DefaultSurvival_NoMarkersNoOverrides_AndValid()
        {
            foreach (var p in LevelPaths)
            {
                var l = AssetDatabase.LoadAssetAtPath<DeathDebtLevelDefinition>(p);
                Assert.IsNotNull(l, p);
                Assert.AreEqual(2, l.formatVersion, p);
                Assert.AreEqual(ObjectiveType.Survival, l.objective.type, p);
                Assert.AreEqual(0f, l.objective.timeLimitSeconds, p + ": 0 = total waves (old behaviour)");
                Assert.AreEqual(0, l.markers.Count, p);
                Assert.AreEqual(0, l.damageOverrides.Count, p);
                Assert.AreEqual(GameMode.Survival, l.rules.gameMode, p);
                Assert.IsFalse(string.IsNullOrEmpty(l.levelId), p + " levelId");
                Assert.Greater(l.EnabledWaves().Count, 0, p);
                Assert.AreEqual(string.Empty, l.Validate(), p + " should validate");
                Assert.AreEqual(0, Errors(l).Count, p + ": " + string.Join(" | ", Errors(l).Select(e => e.ToString()).ToArray()));
                var spec = l.ToObjectiveSpec();
                Assert.AreEqual(l.TotalWaveSeconds(), spec.timeLimitSeconds, 1e-4, p + " survival limit = total wave seconds");
                Assert.AreEqual(0, spec.Validate().Count, p);
            }
        }

        [Test]
        public void LM02_AllIdsUniqueAndNonEmpty_InEveryLevel()
        {
            foreach (var p in LevelPaths)
            {
                var l = AssetDatabase.LoadAssetAtPath<DeathDebtLevelDefinition>(p);
                var ids = new List<string> { l.levelId };
                foreach (var w in l.hazards.waves)
                {
                    ids.Add(w.waveId);
                    foreach (var g in w.groups) { ids.Add(g.groupId); foreach (var s in g.spawners) ids.Add(s.spawnerId); }
                }
                foreach (var e in l.powerUps.events) ids.Add(e.eventId);
                Assert.IsFalse(ids.Any(string.IsNullOrEmpty), p + " has an empty id");
                Assert.AreEqual(ids.Count, ids.Distinct().Count(), p + " has duplicate ids");
            }
        }

        [Test]
        public void LM03_UpgradeFormat_FromFormat1_ChangesOnlyObjectiveBlocks_PreservesWavesSpawnersIdsTiming()
        {
            foreach (var p in LevelPaths)
            {
                var src = AssetDatabase.LoadAssetAtPath<DeathDebtLevelDefinition>(p);
                var c = Clone(src);
                string wavesBefore = EditorJsonUtility.ToJson(c.hazards);
                string cardsBefore = EditorJsonUtility.ToJson(c.powerUps);
                string rulesBefore = EditorJsonUtility.ToJson(c.rules);
                string idBefore = c.levelId + "|" + c.displayName;
                c.formatVersion = 1;
                c.objective = null;
                c.markers = null;
                c.damageOverrides = null;
                Assert.IsTrue(c.UpgradeFormat(), p);
                Assert.AreEqual(2, c.formatVersion);
                Assert.IsNotNull(c.objective);
                Assert.IsNotNull(c.markers);
                Assert.IsNotNull(c.damageOverrides);
                Assert.AreEqual(wavesBefore, EditorJsonUtility.ToJson(c.hazards), p + ": waves/spawners/timing changed");
                Assert.AreEqual(cardsBefore, EditorJsonUtility.ToJson(c.powerUps), p + ": card events changed");
                Assert.AreEqual(rulesBefore, EditorJsonUtility.ToJson(c.rules), p + ": rules changed");
                Assert.AreEqual(idBefore, c.levelId + "|" + c.displayName);
                Assert.IsFalse(c.UpgradeFormat(), "second upgrade is a no-op (idempotent)");
            }
        }

        [Test]
        public void LM04_UpgradeFormat_Format1_ModeMapping_Observed()
        {
            // Observation: format-1 Collect/Area levels (never shipped; all 5 assets are Survival) migrate to a
            // Collection/AreaControl objective with no markers. Record what the validator says about the result.
            var l = Fresh();
            l.formatVersion = 1;
            l.rules.gameMode = GameMode.Collect;
            l.UpgradeFormat();
            Assert.AreEqual(ObjectiveType.Collection, l.objective.type);
            Assert.AreEqual(GameMode.Survival, l.rules.gameMode);
            Debug.Log("[QA_G1 LM04] migrated Collect level validates as: '" + l.Validate().Replace("\n", " / ") + "'");
            var a = Fresh();
            a.formatVersion = 1;
            a.rules.gameMode = GameMode.Countdown;
            a.UpgradeFormat();
            Assert.AreEqual(ObjectiveType.Survival, a.objective.type, "Countdown maps to Survival");
        }

        [Test]
        public void LM05_NewerFormat_IsNotDowngraded_AndValidatorErrors()
        {
            var l = Fresh();
            l.formatVersion = 3;
            Assert.IsFalse(l.UpgradeFormat());
            Assert.AreEqual(3, l.formatVersion);
            Assert.IsTrue(Errors(l).Any(e => e.message.Contains("format 3")), "newer format must be an error");
        }

        // ---- validator ----

        DeathDebtLevelDefinition ValidBase()
        {
            var src = AssetDatabase.LoadAssetAtPath<DeathDebtLevelDefinition>(LevelPaths[3]);
            return Clone(src);
        }

        static ObjectiveMarker Item(string label, float x = 0, float y = 0) { return new ObjectiveMarker { label = label, kind = ObjectiveMarkerKind.CollectItem, position = new Vector2(x, y), radius = 0.5f }; }
        static ObjectiveMarker Zone(string label, float x = 0, float y = 0) { return new ObjectiveMarker { label = label, kind = ObjectiveMarkerKind.ControlZone, position = new Vector2(x, y), radius = 2f }; }

        [Test]
        public void LM06_Validator_Collection_TooFewItemMarkers_IsError()
        {
            var l = ValidBase();
            l.objective.type = ObjectiveType.Collection;
            l.objective.timeLimitSeconds = 30;
            l.objective.requiredCount = 3;
            l.markers.Add(Item("a"));
            l.markers.Add(Item("b", 1, 1));
            var errs = Errors(l);
            Assert.Greater(errs.Count, 0);
            Assert.IsTrue(errs.Any(e => e.message.Contains("needs 3 item marker")), string.Join(" | ", errs.Select(e => e.message).ToArray()));
            l.markers.Add(Item("c", 2, 2));
            Assert.AreEqual(0, Errors(l).Count, "with 3 markers it is valid: " + string.Join(" | ", Errors(l).Select(e => e.message).ToArray()));
        }

        [Test]
        public void LM07_Validator_Collection_NoMarkersAtAll_DefaultRequiredCount_IsError()
        {
            var l = ValidBase();
            l.objective.type = ObjectiveType.Collection;
            l.objective.timeLimitSeconds = 30;
            l.objective.requiredCount = 0; // below minimum
            Assert.Greater(Errors(l).Count, 0, "requiredCount 0 / no markers must not pass");
        }

        [Test]
        public void LM08_Validator_AreaControl_NoZone_Or_RequiredAboveLimit_IsError()
        {
            var l = ValidBase();
            l.objective.type = ObjectiveType.AreaControl;
            l.objective.timeLimitSeconds = 20;
            l.objective.requiredSeconds = 10;
            Assert.IsTrue(Errors(l).Any(e => e.message.Contains("zone marker")), "no zone");
            l.markers.Add(Zone("z1"));
            Assert.AreEqual(0, Errors(l).Count, string.Join(" | ", Errors(l).Select(e => e.message).ToArray()));
            l.objective.requiredSeconds = 25;
            Assert.Greater(Errors(l).Count, 0, "required 25 s in a 20 s limit");
            l.objective.requiredSeconds = 0;
            Assert.Greater(Errors(l).Count, 0, "required 0 s");
        }

        [Test]
        public void LM09_Validator_Combination_Rules()
        {
            var l = ValidBase();
            l.objective.type = ObjectiveType.Combination;
            Assert.IsTrue(Errors(l).Any(e => e.message.Contains("at least 2")), "0 components");
            l.objective.components.Add(new ObjectiveComponent { type = ObjectiveType.Survival });
            Assert.IsTrue(Errors(l).Any(e => e.message.Contains("at least 2")), "1 component");
            l.objective.components.Add(new ObjectiveComponent { type = ObjectiveType.Combination });
            Assert.IsTrue(Errors(l).Any(e => e.message.Contains("can't be a Combination")), "nested combination");
            l.objective.components[1] = new ObjectiveComponent { type = ObjectiveType.Survival };
            Assert.AreEqual(0, Errors(l).Count, string.Join(" | ", Errors(l).Select(e => e.message).ToArray()));
        }

        [Test]
        public void LM10_Validator_MarkerProblems_AreErrors()
        {
            var l = ValidBase();
            l.markers.Add(Item("dup"));
            l.markers.Add(Item("dup", 1, 1));
            Assert.IsTrue(Errors(l).Any(e => e.message.Contains("used by another marker")), "duplicate labels");
            l.markers.Clear();
            l.markers.Add(new ObjectiveMarker { label = "", kind = ObjectiveMarkerKind.CollectItem, radius = 1 });
            Assert.IsTrue(Errors(l).Any(e => e.message.Contains("no label")), "empty label");
            l.markers.Clear();
            l.markers.Add(new ObjectiveMarker { label = "nan", position = new Vector2(float.NaN, 0), radius = 1 });
            Assert.Greater(Errors(l).Count, 0, "NaN position");
            l.markers.Clear();
            l.markers.Add(new ObjectiveMarker { label = "far", position = new Vector2(1000, 0), radius = 1 });
            Assert.IsTrue(Errors(l).Any(e => e.message.Contains("outside the arena")), "outside arena");
            l.markers.Clear();
            l.markers.Add(new ObjectiveMarker { label = "r0", position = Vector2.zero, radius = 0 });
            Assert.Greater(Errors(l).Count, 0, "radius 0");
        }

        [Test]
        public void LM11_Validator_BadLabelReferences_AreErrors()
        {
            var l = ValidBase();
            l.objective.type = ObjectiveType.Survival;
            l.objective.markerLabels.Add("ghost");
            Assert.IsTrue(Errors(l).Any(e => e.message.Contains("doesn't exist")));
            l.objective.markerLabels.Clear();
            l.markers.Add(Zone("z"));
            l.objective.type = ObjectiveType.Collection;
            l.objective.timeLimitSeconds = 20;
            l.objective.requiredCount = 1;
            l.objective.markerLabels.Add("z");
            Assert.IsTrue(Errors(l).Any(e => e.message.Contains("expected")), "wrong marker kind");
        }

        [Test]
        public void LM12_Validator_DamageOverride_WithoutHazard_IsError_AndOverrideResolves()
        {
            var l = ValidBase();
            l.damageOverrides.Add(new HazardDamageOverride { hazard = null, damage = 5 });
            Assert.IsTrue(Errors(l).Any(e => e.message.Contains("damage override")));
            l.damageOverrides.Clear();
            var cube = AssetDatabase.LoadAssetAtPath<HazardDefinition>("Assets/DeathDebt/Settings/Hazards/CubeHazard.asset");
            var cone = AssetDatabase.LoadAssetAtPath<HazardDefinition>("Assets/DeathDebt/Settings/Hazards/ConeHazard.asset");
            Assert.IsNotNull(cube);
            Assert.IsNotNull(cone);
            Assert.AreEqual(cube.damage, l.DamageFor(cube));
            l.damageOverrides.Add(new HazardDamageOverride { hazard = cube, damage = 77 });
            Assert.AreEqual(77, l.DamageFor(cube));
            Assert.AreEqual(cone.damage, l.DamageFor(cone), "families not listed keep their own damage");
            Assert.AreEqual(0, l.DamageFor(null));
        }

        [Test]
        public void LM13_HazardAssets_HaveDistinctPositiveDamage()
        {
            var cube = AssetDatabase.LoadAssetAtPath<HazardDefinition>("Assets/DeathDebt/Settings/Hazards/CubeHazard.asset");
            var moon = AssetDatabase.LoadAssetAtPath<HazardDefinition>("Assets/DeathDebt/Settings/Hazards/HalfMoonHazard.asset");
            var cone = AssetDatabase.LoadAssetAtPath<HazardDefinition>("Assets/DeathDebt/Settings/Hazards/ConeHazard.asset");
            Assert.Greater(cube.damage, 0);
            Assert.Greater(moon.damage, 0);
            Assert.Greater(cone.damage, 0);
            Assert.AreEqual(3, new HashSet<int> { cube.damage, moon.damage, cone.damage }.Count, "per-family damage differs");
        }

        [Test]
        public void LM14_ToObjectiveSpec_ResolvesZeroLimit_AndMarkerIds()
        {
            var l = ValidBase();
            l.EnsureIds();
            l.objective.type = ObjectiveType.Collection;
            l.objective.timeLimitSeconds = 0;
            l.objective.requiredCount = 2;
            l.markers.Add(Item("a"));
            l.markers.Add(Item("b", 1, 1));
            l.markers.Add(Zone("zz", 3, 3));
            l.EnsureIds();
            var spec = l.ToObjectiveSpec();
            Assert.AreEqual(l.TotalWaveSeconds(), spec.timeLimitSeconds, 1e-4);
            Assert.AreEqual(2, spec.itemIds.Count, "only item markers, not zones");
            Assert.AreEqual(0, spec.Validate().Count);
        }
    }
}
