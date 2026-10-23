using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace DeathDebt.Editor
{
    /// <summary>
    /// Converts the legacy <see cref="WaveSchedule"/> into a <see cref="DeathDebtLevelDefinition"/> (Gate G1). Waves are
    /// copied as Random-mode waves with identical parameters; <c>WaveSchedule.asset</c> is never modified.
    /// </summary>
    public static class LevelMigration
    {
        public const string LevelDir = "Assets/DeathDebt/Levels";
        public const string FourWavePath = LevelDir + "/Level_Exp1B_FourWave.asset";

        [MenuItem("Death Debt/Levels/Create Four-Wave Level From WaveSchedule")]
        static void Menu()
        {
            var level = EnsureFourWaveLevel();
            Selection.activeObject = level;
            EditorGUIUtility.PingObject(level);
        }

        /// <summary>
        /// Saves every level asset whose file is older than <see cref="DeathDebtLevelDefinition.CurrentFormatVersion"/>
        /// (G1: format 1 → 2). Loading already upgrades in memory; this writes the result. Returns the paths saved.
        /// </summary>
        [MenuItem("Death Debt/Levels/Upgrade All Levels To Current Format")]
        public static List<string> UpgradeAllLevelAssets()
        {
            var saved = new List<string>();
            foreach (var guid in AssetDatabase.FindAssets("t:DeathDebtLevelDefinition"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var l = AssetDatabase.LoadAssetAtPath<DeathDebtLevelDefinition>(path);
                if (l == null || System.IO.File.ReadAllText(path).Contains($"formatVersion: {DeathDebtLevelDefinition.CurrentFormatVersion}")) continue;
                l.UpgradeFormat();
                EditorUtility.SetDirty(l);
                saved.Add(path);
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[LevelMigration] Upgraded {saved.Count} level(s) to format {DeathDebtLevelDefinition.CurrentFormatVersion}: {string.Join(", ", saved)}");
            return saved;
        }

        /// <summary>Loads the migrated level, creating it from the schedule if missing. An existing asset is never overwritten.</summary>
        public static DeathDebtLevelDefinition EnsureFourWaveLevel()
        {
            var existing = AssetDatabase.LoadAssetAtPath<DeathDebtLevelDefinition>(FourWavePath);
            if (existing != null) return existing;

            var level = Convert(RunContentBuilder.EnsureSchedule(), RunContentBuilder.EnsureCards(),
                                AssetDatabase.LoadAssetAtPath<ExperimentTuning>(ArenaBuilder.TuningPath));
            level.displayName = "Exp 1B · Four-Wave Trial";
            if (!AssetDatabase.IsValidFolder(LevelDir)) AssetDatabase.CreateFolder("Assets/DeathDebt", "Levels");
            AssetDatabase.CreateAsset(level, FourWavePath);
            AssetDatabase.SaveAssets();
            return level;
        }

        /// <summary>Pure conversion (in memory): no asset is created or changed.</summary>
        public static DeathDebtLevelDefinition Convert(WaveSchedule schedule, IReadOnlyList<CardDefinition> cardPool, ExperimentTuning arena)
        {
            var level = ScriptableObject.CreateInstance<DeathDebtLevelDefinition>();
            level.arena = arena;
            level.rules.entrySeparationDegrees = schedule.entrySeparationDegrees;
            foreach (var w in schedule.waves)
            {
                var lw = new LevelWave
                {
                    label = w.label, activeSeconds = w.activeSeconds, maxActive = w.maxActive,
                    spawnInterval = w.spawnInterval, firstSpawnDelay = w.firstSpawnDelay,
                    mode = WaveMode.Random,
                    families = new List<WaveSchedule.Family>(),
                };
                foreach (var f in w.families)
                    lw.families.Add(new WaveSchedule.Family { hazard = f.hazard, weight = f.weight, maxActive = f.maxActive });
                level.hazards.waves.Add(lw);
            }
            // One card menu after each non-final wave, using the game's pool (C05 stays guaranteed through alwaysOffer).
            for (int i = 0; i < schedule.waves.Count - 1; i++)
                level.powerUps.events.Add(new CardEvent { pool = new List<CardDefinition>(cardPool), cardsPerMenu = 3 });
            level.EnsureIds();
            return level;
        }
    }
}
