using UnityEditor;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants.Editor
{
    /// <summary>
    /// TNC-NPC-006 review / test launches (menu Death Debt ▸ TNC-NPC-006). Each one writes ONLY the active sequence preset's launch
    /// fields (launch, stage, module, tuning preset) through <see cref="Npc005Launch.SetLaunch"/>. Every launch except Full Competition
    /// and the NPC-004 Baseline is a development launch on an in-memory profile (nothing banked or saved). Tuning presets are applied to
    /// RUNTIME COPIES at READY (assets are never written). "Full Competition (playtest)" always resets the preset to Standard.
    /// </summary>
    public static class Npc006Launch
    {
        const string M = "Death Debt/TNC-NPC-006/";

        [MenuItem(M + "Launch ▸ Full Competition (playtest, Standard)", priority = 0)] static void LFull() => Set(CompetitionLaunch.FullCompetition, 1, null, Npc006Preset.Standard, Npc006Experiment.Target);
        // TNC-NPC-006 Addendum 01 §13 experiments (Full Competition, Standard tuning; Stage 3 always unchanged). Stage-only launches below
        // keep whichever experiment was chosen last.
        [MenuItem(M + "Experiment ▸ Target candidate (S1 Pursuit + cash, S2 Free Race)", priority = 10)] static void ET() => Set(CompetitionLaunch.FullCompetition, 1, null, Npc006Preset.Standard, Npc006Experiment.Target);
        [MenuItem(M + "Experiment ▸ EXP-A Timed Gate Control (NPC-005 progression)", priority = 11)] static void EA() => Set(CompetitionLaunch.FullCompetition, 1, null, Npc006Preset.Standard, Npc006Experiment.ExpA_TimedGates);
        [MenuItem(M + "Experiment ▸ EXP-B Free Race (S1 + S2, no collapse, no cash)", priority = 12)] static void EB() => Set(CompetitionLaunch.FullCompetition, 1, null, Npc006Preset.Standard, Npc006Experiment.ExpB_FreeRace);
        [MenuItem(M + "Experiment ▸ EXP-C Pursuit (S1 collapse, cash OFF)", priority = 13)] static void EC() => Set(CompetitionLaunch.FullCompetition, 1, null, Npc006Preset.Standard, Npc006Experiment.ExpC_Pursuit);
        [MenuItem(M + "Experiment ▸ EXP-D High Stakes Pursuit (S1 collapse + cash)", priority = 14)] static void ED() => Set(CompetitionLaunch.FullCompetition, 1, null, Npc006Preset.Standard, Npc006Experiment.ExpD_HighStakes);
        [MenuItem(M + "Launch ▸ Stage 01 only (Elimination Gauntlet)", priority = 1)] static void L1() => Set(CompetitionLaunch.SingleStage, 1, null, null);
        [MenuItem(M + "Launch ▸ Stage 02 only (Obstacle Track)", priority = 2)] static void L2() => Set(CompetitionLaunch.SingleStage, 2, null, null);
        [MenuItem(M + "Launch ▸ Stage 03 only (Final Survival Arena)", priority = 3)] static void L3() => Set(CompetitionLaunch.SingleStage, 3, null, null);
        [MenuItem(M + "Launch ▸ Sweeper Hub only (L02-M02)", priority = 4)] static void LHub() => Set(CompetitionLaunch.SingleModule, 1, "L02-M02", null);
        [MenuItem(M + "Launch ▸ Twin Sweepers only (S2-M03)", priority = 5)] static void LTwin() => Set(CompetitionLaunch.SingleModule, 1, "S2-M03", null);
        [MenuItem(M + "Launch ▸ Door Gauntlet only (L02-M05)", priority = 6)] static void LDoor() => Set(CompetitionLaunch.SingleModule, 1, "L02-M05", null);
        [MenuItem(M + "Launch ▸ LAB Edge & Lethal Pit (N6-M01)", priority = 20)] static void LEdge() => Set(CompetitionLaunch.SingleModule, 1, "N6-M01", null);
        [MenuItem(M + "Launch ▸ LAB H09 Piston Crusher Lane (N6-M02)", priority = 21)] static void LH09() => Set(CompetitionLaunch.SingleModule, 1, "N6-M02", null);
        [MenuItem(M + "Launch ▸ LAB H10 Pulse Floor (N6-M03)", priority = 22)] static void LH10() => Set(CompetitionLaunch.SingleModule, 1, "N6-M03", null);
        [MenuItem(M + "Launch ▸ NPC-005 Rules comparison (Full Competition)", priority = 30)] static void L005() => Set(CompetitionLaunch.FullCompetition, 1, null, Npc006Preset.Npc005Rules);
        [MenuItem(M + "Launch ▸ NPC-004 Baseline (preserved)", priority = 31)] static void LB4() => Set(CompetitionLaunch.Npc004Baseline, 1, null, Npc006Preset.Standard);

        [MenuItem(M + "Preset ▸ Standard (normal gameplay)", priority = 60)] static void P0() => Preset(Npc006Preset.Standard);
        [MenuItem(M + "Preset ▸ Traversal Diagnostic (dev only)", priority = 61)] static void P1() => Preset(Npc006Preset.TraversalDiagnostic);
        [MenuItem(M + "Preset ▸ Lower Difficulty (dev only)", priority = 62)] static void P2() => Preset(Npc006Preset.LowerDifficulty);
        [MenuItem(M + "Preset ▸ High Chaos (dev only)", priority = 63)] static void P3() => Preset(Npc006Preset.HighChaos);
        [MenuItem(M + "Preset ▸ Physical Comedy (dev only)", priority = 64)] static void P4() => Preset(Npc006Preset.PhysicalComedy);

        static CompetitionSequenceConfig Active()
        {
            var d = Object.FindFirstObjectByType<ContestantDirector>();
            return d != null && d.sequenceConfig != null ? d.sequenceConfig : AssetDatabase.LoadAssetAtPath<CompetitionSequenceConfig>(Npc005Launch.ThreeStagePath);
        }

        /// <param name="preset">null = keep the current tuning preset.</param>
        public static string Set(CompetitionLaunch launch, int stage, string module, Npc006Preset? preset) => Set(launch, stage, module, preset, null);

        /// <param name="experiment">null = keep the current experiment (Addendum 01 §13).</param>
        public static string Set(CompetitionLaunch launch, int stage, string module, Npc006Preset? preset, Npc006Experiment? experiment)
        {
            string s = Npc005Launch.SetLaunch(launch, stage, module);
            var c = Active();
            if (c != null && preset.HasValue && c.tuningPreset != preset.Value)
            {
                Undo.RecordObject(c, "NPC006 preset");
                c.tuningPreset = preset.Value;
                EditorUtility.SetDirty(c);
                AssetDatabase.SaveAssetIfDirty(c);
            }
            if (c != null && experiment.HasValue && c.experiment != experiment.Value)
            {
                Undo.RecordObject(c, "NPC006 experiment");
                c.experiment = experiment.Value;
                EditorUtility.SetDirty(c);
                AssetDatabase.SaveAssetIfDirty(c);
            }
            s += $" Tuning preset: {(c != null ? c.tuningPreset.ToString() : "-")}. Experiment: {(c != null ? c.experiment.ToString() : "-")}.";
            Debug.Log("[NPC006] " + s);
            return s;
        }

        public static string Preset(Npc006Preset p)
        {
            var c = Active();
            if (c == null) return "no preset asset";
            Undo.RecordObject(c, "NPC006 preset");
            c.tuningPreset = p;
            EditorUtility.SetDirty(c);
            AssetDatabase.SaveAssetIfDirty(c);
            string s = $"[NPC006] Tuning preset = {p} (applied to runtime copies at READY; assets unchanged). {(p == Npc006Preset.Standard ? "" : "DEV ONLY: set Standard (or Launch ▸ Full Competition) before a real playtest.")}";
            Debug.Log(s);
            return s;
        }
    }
}
