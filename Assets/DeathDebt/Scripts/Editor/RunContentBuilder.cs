using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace DeathDebt.Editor
{
    /// <summary>
    /// Creates the wave schedule and card assets with GDD v1.1 §6.2/§6.3 values and the creator-approved Gate D
    /// pacing (plan D1) — only when an asset is missing. Existing assets are never overwritten, so tuning survives.
    /// </summary>
    public static class RunContentBuilder
    {
        public const string SchedulePath = "Assets/DeathDebt/Settings/WaveSchedule.asset";
        public const string CardDir = "Assets/DeathDebt/Settings/Cards";

        [MenuItem("Death Debt/Create Missing Run Content")]
        static void Menu()
        {
            EnsureSchedule();
            EnsureCards();
            AssetDatabase.SaveAssets();
        }

        public static WaveSchedule EnsureSchedule()
        {
            var existing = AssetDatabase.LoadAssetAtPath<WaveSchedule>(SchedulePath);
            if (existing != null) return existing;

            string dir = HazardPrefabBuilder.DefinitionDir;
            var cube = AssetDatabase.LoadAssetAtPath<HazardDefinition>($"{dir}/CubeHazard.asset");
            var halfMoon = AssetDatabase.LoadAssetAtPath<HazardDefinition>($"{dir}/HalfMoonHazard.asset");
            var cone = AssetDatabase.LoadAssetAtPath<HazardDefinition>($"{dir}/ConeHazard.asset");

            var s = ScriptableObject.CreateInstance<WaveSchedule>();
            s.entrySeparationDegrees = 30f;
            s.waves = new List<WaveSchedule.Wave>
            {
                Wave("The Sweep", 20f, 3, 2.0f, F(cube, 1f)),
                Wave("The Lock", 20f, 5, 1.5f, F(cube, 60f), F(halfMoon, 40f)),
                Wave("The Hunt", 20f, 6, 1.2f, F(cube, 40f), F(halfMoon, 30f), F(cone, 30f, 2)),
                Wave("The Gauntlet", 25f, 8, 0.9f, F(cube, 35f), F(halfMoon, 35f), F(cone, 30f, 3)),
            };
            AssetDatabase.CreateAsset(s, SchedulePath);
            return s;
        }

        public static List<CardDefinition> EnsureCards()
        {
            if (!AssetDatabase.IsValidFolder(CardDir)) AssetDatabase.CreateFolder("Assets/DeathDebt/Settings", "Cards");
            return new List<CardDefinition>
            {
                Card("C01_FleetFeet", "C01", "Fleet Feet", "+15% movement speed (up to +30%)", "FLEET", CardEffect.FleetFeet, 0.15f, 2, false),
                Card("C02_SpareLife", "C02", "Spare Life", "+1 shield charge that absorbs one hit before your hearts (hold up to 2)", "SHIELD", CardEffect.SpareLife, 0f, 0, false),
                Card("C04_EarlyWarning", "C04", "Early Warning", "Future hazards warn +0.35 s earlier (up to +0.70 s)", "WARN", CardEffect.EarlyWarning, 0.35f, 2, false),
                Card("C05_HeadingTriangle", "C05", "Heading Triangle", "See which way you face on the tactical map", "HEADING", CardEffect.HeadingTriangle, 0f, 1, true),
            };
        }

        static CardDefinition Card(string file, string id, string name, string text, string chip, CardEffect effect,
                                   float amount, int maxPicks, bool alwaysOffer)
        {
            string path = $"{CardDir}/{file}.asset";
            var existing = AssetDatabase.LoadAssetAtPath<CardDefinition>(path);
            if (existing != null) return existing;
            var c = ScriptableObject.CreateInstance<CardDefinition>();
            c.id = id;
            c.displayName = name;
            c.effectText = text;
            c.chipLabel = chip;
            c.effect = effect;
            c.amount = amount;
            c.maxPicks = maxPicks;
            c.alwaysOffer = alwaysOffer;
            AssetDatabase.CreateAsset(c, path);
            return c;
        }

        static WaveSchedule.Wave Wave(string label, float seconds, int maxActive, float interval, params WaveSchedule.Family[] families) =>
            new WaveSchedule.Wave
            {
                label = label, activeSeconds = seconds, maxActive = maxActive, spawnInterval = interval,
                firstSpawnDelay = 1f, families = new List<WaveSchedule.Family>(families),
            };

        static WaveSchedule.Family F(HazardDefinition hazard, float weight, int maxActive = 0) =>
            new WaveSchedule.Family { hazard = hazard, weight = weight, maxActive = maxActive };
    }
}
