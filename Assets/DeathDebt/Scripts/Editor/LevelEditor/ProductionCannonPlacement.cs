using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace DeathDebt.Editor
{
    /// <summary>
    /// HZ-09 (ART-03 run): places wall cannons in the nine production levels (<c>NormalPath_G4</c>: four minigames plus the finale;
    /// <c>NormalPath_G2</c>: four minigames) through the Level Editor's own <see cref="LevelEditOps.AddCannon"/>, so the result is ordinary saved level
    /// data (edit it in the Level Editor like any cannon). Two cannons per hazard family the level actually uses; waves,
    /// spawn intervals, objectives, damage and economy are not touched. Idempotent: a level that already has a cannon labelled
    /// "ART03 …" is skipped. Bearings avoid the stage opening (0°), settlement counter (90°) and doors (180°, 270°).
    /// PROVISIONAL placement for HCD review.
    /// </summary>
    public static class ProductionCannonPlacement
    {
        static readonly string[] PathAssets = { "Assets/DeathDebt/Settings/NormalPath_G4.asset", "Assets/DeathDebt/Settings/NormalPath_G2.asset" };
        const string CannonHazardDir = "Assets/DeathDebt/Settings/CannonHazards/";
        /// <summary>Mount plane just in front of the Synty wall face (13.12 m), clear of the 12.65 m player limit.</summary>
        public const float MountRadius = 13.1f;
        public const float MountHeight = 1.5f;

        static readonly Dictionary<HazardKind, float[]> Bearings = new Dictionary<HazardKind, float[]>
        {
            { HazardKind.Cube, new[] { 45f, 225f } },
            { HazardKind.HalfMoon, new[] { 135f, 315f } },
            { HazardKind.Cone, new[] { 67.5f, 247.5f } },
        };

        [MenuItem("Death Debt/ART-03/Place Production Cannons (HZ-09)")]
        static void Menu() => Debug.Log(Place());

        public static string Place()
        {
            // Nine production levels: G4 path (4 minigames + finale) and the G2 rollback path (4 minigames); shared assets once.
            var levels = new List<DeathDebtLevelDefinition>();
            foreach (var pa in PathAssets)
            {
                var path = AssetDatabase.LoadAssetAtPath<NormalPathDefinition>(pa);
                if (path == null) return $"[HZ-09] {pa} not found.";
                foreach (var m in path.minigames) if (m != null && !levels.Contains(m)) levels.Add(m);
                if (path.finale != null && !levels.Contains(path.finale)) levels.Add(path.finale);
            }
            var report = new System.Text.StringBuilder("[HZ-09] ");
            foreach (var l in levels)
            {
                if (l == null) continue;
                bool done = false;
                foreach (var c in l.cannons) if (c.label != null && c.label.StartsWith("ART03 ")) done = true;
                if (done) { report.Append($"{l.displayName}: already placed; "); continue; }

                var kinds = new SortedSet<HazardKind>();
                foreach (var w in l.hazards.waves)
                    foreach (var f in w.families)
                        if (f.hazard != null) kinds.Add(f.hazard.kind);
                int added = 0;
                foreach (var k in kinds)
                {
                    var hz = AssetDatabase.LoadAssetAtPath<HazardDefinition>($"{CannonHazardDir}Cannon{k}Hazard.asset");
                    if (hz == null) { report.Append($"MISSING cannon hazard for {k}; "); continue; }
                    foreach (float bearing in Bearings[k])
                    {
                        var node = LevelEditOps.AddCannon(l, hz, true);
                        var c = l.cannons[l.cannons.Count - 1];
                        float rad = bearing * Mathf.Deg2Rad;
                        c.label = $"ART03 {k} {bearing:0.#}°";
                        c.position = new Vector3(Mathf.Sin(rad) * MountRadius, MountHeight, Mathf.Cos(rad) * MountRadius);
                        c.mountEuler = new Vector3(-90f, bearing, 0f); // +Y (mount normal) points to the arena centre
                        added++;
                    }
                }
                EditorUtility.SetDirty(l);
                report.Append($"{l.displayName}: +{added} cannons ({string.Join("/", kinds)}); ");
            }
            AssetDatabase.SaveAssets();
            return report.ToString();
        }
    }
}
