using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants.Editor
{
    /// <summary>
    /// TNC-NPC-003 Stretch A — Level 02 configuration presets (Death Debt ▸ TNC-NPC-003 ▸ Presets ▸ …). Each preset is a
    /// <see cref="Level02Config"/> asset in Level02/Presets (created once, then the HCD's to edit). "Apply" copies the preset's tuning
    /// onto the active config, KEEPING the active config's module sequence, phase times, start pad, launch mode and level origin
    /// (so applying a preset never changes the course or the 120 s pacing). "Save Current As Custom Preset" snapshots the active config.
    /// All values TEMP.
    /// </summary>
    public static class Npc003Presets
    {
        public const string Dir = Npc003Level02Builder.Root + "/Presets";

        static readonly (string name, Action<Level02Config> tune)[] Defaults =
        {
            ("Standard", c => { }),
            ("Lower Difficulty", c =>
            {
                c.cannonIntervalScale = 2.0f; c.sweeperSpeedScale = 0.75f; c.platformPeriodScale = 1.3f; c.dispenserIntervalScale = 1.6f;
                c.exitGraceSeconds = 9f; c.warningSeconds = 6f; c.collapseConsequence = CollapseConsequence.ResetToActiveModule; c.finalZoneSeconds = 4f;
            }),
            ("High Chaos", c =>
            {
                c.cannonIntervalScale = 0.8f; c.sweeperSpeedScale = 1.35f; c.platformPeriodScale = 0.85f; c.dispenserIntervalScale = 0.7f;
                c.exitGraceSeconds = 4f; c.warningSeconds = 4f; c.quietOldModules = false;
            }),
            ("NPC Traversal Test", c =>
            {
                c.cannonsEnabled = false; c.collapseConsequence = CollapseConsequence.ResetToActiveModule; c.quietOldModules = true;
                c.showRouteGizmos = true; c.navigatorDebugLabels = true;
            }),
            ("Physical Comedy", c =>
            {
                c.cannonIntervalScale = 1.1f; c.sweeperSpeedScale = 1.2f; c.dispenserIntervalScale = 0.8f;
                c.collapseConsequence = CollapseConsequence.ResetToActiveModule; c.exitGraceSeconds = 8f;
            }),
        };

        [MenuItem("Death Debt/TNC-NPC-003/Presets/Create Missing Preset Assets")]
        public static void CreateMenu() => Debug.Log(CreateMissing());

        [MenuItem("Death Debt/TNC-NPC-003/Presets/Apply ▸ Standard")] public static void A0() => Debug.Log(Apply("Standard"));
        [MenuItem("Death Debt/TNC-NPC-003/Presets/Apply ▸ Lower Difficulty")] public static void A1() => Debug.Log(Apply("Lower Difficulty"));
        [MenuItem("Death Debt/TNC-NPC-003/Presets/Apply ▸ High Chaos")] public static void A2() => Debug.Log(Apply("High Chaos"));
        [MenuItem("Death Debt/TNC-NPC-003/Presets/Apply ▸ NPC Traversal Test")] public static void A3() => Debug.Log(Apply("NPC Traversal Test"));
        [MenuItem("Death Debt/TNC-NPC-003/Presets/Apply ▸ Physical Comedy")] public static void A4() => Debug.Log(Apply("Physical Comedy"));
        [MenuItem("Death Debt/TNC-NPC-003/Presets/Save Current As Custom Preset")] public static void SaveCustom() => Debug.Log(Snapshot("Custom"));

        static string PathOf(string name) => $"{Dir}/L02Preset_{name.Replace(" ", "")}.asset";

        public static string CreateMissing()
        {
            var active = AssetDatabase.LoadAssetAtPath<Level02Config>(Npc003Level02Builder.ConfigPath);
            if (active == null) return "no active config";
            if (!AssetDatabase.IsValidFolder(Dir)) AssetDatabase.CreateFolder(Npc003Level02Builder.Root, "Presets");
            var made = new List<string>();
            foreach (var (name, tune) in Defaults)
            {
                string p = PathOf(name);
                if (AssetDatabase.LoadAssetAtPath<Level02Config>(p) != null) continue;
                var c = UnityEngine.Object.Instantiate(active);
                ResetTuning(c);
                tune(c);
                AssetDatabase.CreateAsset(c, p);
                made.Add(name);
            }
            return made.Count == 0 ? "all presets exist (kept)" : "created presets: " + string.Join(", ", made);
        }

        /// <summary>The Standard (shipped TEMP) tuning, so each preset starts from the same base.</summary>
        static void ResetTuning(Level02Config c)
        {
            var d = ScriptableObject.CreateInstance<Level02Config>();
            c.collapseEnabled = d.collapseEnabled; c.collapseConsequence = d.collapseConsequence; c.exitGraceSeconds = d.exitGraceSeconds; c.warningSeconds = d.warningSeconds;
            c.quietOldModules = d.quietOldModules; c.completionRule = d.completionRule; c.finalZoneSeconds = d.finalZoneSeconds; c.outsideFinalAreaPenalty = d.outsideFinalAreaPenalty;
            c.cannonIntervalScale = 1.35f; c.cannonsEnabled = true; c.sweeperSpeedScale = 1f; c.platformPeriodScale = 1f; c.dispenserIntervalScale = 1f;
            c.ledgePenalty = 7f; c.platformBoardGap = 0.35f;
            UnityEngine.Object.DestroyImmediate(d);
        }

        /// <summary>Copies a preset's tuning onto the active config; keeps the course (sequence, times, start pad, origin, launch mode, enable).</summary>
        public static string Apply(string name)
        {
            var active = AssetDatabase.LoadAssetAtPath<Level02Config>(Npc003Level02Builder.ConfigPath);
            var preset = AssetDatabase.LoadAssetAtPath<Level02Config>(PathOf(name));
            if (active == null || preset == null) return $"preset '{name}' not found (Create Missing Preset Assets first)";
            var keepSeq = new List<L02SequenceEntry>();
            foreach (var e in active.sequence) keepSeq.Add(new L02SequenceEntry { module = e.module, enabled = e.enabled, phaseSeconds = e.phaseSeconds });
            var keepPad = active.startPad; var keepOrigin = active.levelOrigin; var keepMode = active.launchMode; var keepEnable = active.enableLevel02;
            var keepSingle = active.singleModuleId; var keepSingleSecs = active.singleModuleSeconds; var keepTotal = active.totalSeconds;
            EditorUtility.CopySerialized(preset, active);
            active.name = "NPC003_Level02Config";
            active.sequence = keepSeq; active.startPad = keepPad; active.levelOrigin = keepOrigin; active.launchMode = keepMode; active.enableLevel02 = keepEnable;
            active.singleModuleId = keepSingle; active.singleModuleSeconds = keepSingleSecs; active.totalSeconds = keepTotal;
            EditorUtility.SetDirty(active);
            AssetDatabase.SaveAssetIfDirty(active);
            return $"[NPC003] preset '{name}' applied to the active config (course, pacing and launch mode kept). Applies at the next Play.";
        }

        public static string Snapshot(string name)
        {
            var active = AssetDatabase.LoadAssetAtPath<Level02Config>(Npc003Level02Builder.ConfigPath);
            if (active == null) return "no active config";
            if (!AssetDatabase.IsValidFolder(Dir)) AssetDatabase.CreateFolder(Npc003Level02Builder.Root, "Presets");
            string p = AssetDatabase.GenerateUniqueAssetPath(PathOf(name));
            AssetDatabase.CreateAsset(UnityEngine.Object.Instantiate(active), p);
            return "saved " + p;
        }
    }
}
