using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>TNC-NPC-005: what one competition stage plays.</summary>
    public enum CompetitionStageKind
    {
        /// <summary>A modular course (a <see cref="Level02Controller"/> in the scene, found by its <see cref="Level02Controller.courseId"/>): one minigame of five modules.</summary>
        Course,
        /// <summary>ART03's own minigames (the original survival arena), in their path order, each a minigame of its own.</summary>
        Art03Minigames,
    }

    /// <summary>TNC-NPC-005: how the experiment scene starts a run (development / HCD review controls).</summary>
    public enum CompetitionLaunch
    {
        /// <summary>The playtest: every enabled stage in order, one run, one victory bank at the end, then the existing Finale offer.</summary>
        FullCompetition = 0,
        /// <summary>Only stage <see cref="CompetitionSequenceConfig.launchStageNumber"/> (development shortcut).</summary>
        SingleStage = 1,
        /// <summary>Only module <see cref="CompetitionSequenceConfig.launchModuleId"/> of whichever course holds it (development shortcut).</summary>
        SingleModule = 2,
        /// <summary>The preserved NPC-004 experience: ART03 → Level 02 through the unchanged NPC-003/004 path code.</summary>
        Npc004Baseline = 3,
    }

    /// <summary>
    /// TNC-NPC-005 §7: what an elimination counts as in the survival statistics. A contestant making a poor decision is gameplay;
    /// a fall with no knock-down and no risky route feature is flagged for review as a possible navigation defect (not gameplay).
    /// </summary>
    /// <summary>
    /// TNC-NPC-006 HCD Addendum 01 §13 gameplay experiments (data-driven: they set the progression mode and the cash prototype on RUNTIME
    /// copies of the Stage 1 (L02) and Stage 2 (S2) course configs; assets, scenes and the NPC-004 baseline course are never changed).
    /// </summary>
    public enum Npc006Experiment
    {
        /// <summary>HCD target candidate (= EXP-D): Stage 1 Pursuit + optional cash pickups, Stage 2 Free Race, Stage 3 unchanged.</summary>
        Target = 0,
        /// <summary>EXP-A Timed Gate Control: the NPC-005 synchronized phases in Stages 1 and 2 (comparison baseline).</summary>
        ExpA_TimedGates = 1,
        /// <summary>EXP-B Free Race: Stages 1 and 2 continuous, no gates, no collapse, no cash.</summary>
        ExpB_FreeRace = 2,
        /// <summary>EXP-C Pursuit: Stage 1 continuous with scheduled collapse, NO cash (the HCD's "cash off" check); Stage 2 Free Race.</summary>
        ExpC_Pursuit = 3,
        /// <summary>EXP-D High Stakes Pursuit: Stage 1 Pursuit + cash pickups; Stage 2 Free Race (same rules as the target).</summary>
        ExpD_HighStakes = 4,
    }

    /// <summary>TNC-NPC-006 §11 tuning presets (development / review only; Standard = normal gameplay). All values TEMP.</summary>
    public enum Npc006Preset
    {
        /// <summary>The configs exactly as authored (the NPC-005 Standard Stage 1 is unchanged).</summary>
        Standard = 0,
        /// <summary>Traversal only: no cannons, collapses reset instead of eliminating, ordinary edges reset without damage.</summary>
        TraversalDiagnostic = 1,
        /// <summary>Learning / accessibility: slower cannons, sweepers and dispensers, longer grace and warning, half edge damage.</summary>
        LowerDifficulty = 2,
        /// <summary>Intense interactions: faster cannons, sweepers and dispensers, shorter grace, old modules keep firing.</summary>
        HighChaos = 3,
        /// <summary>Spectacle: faster sweepers and dispensers, collapses and ordinary edges reset (bodies fly, nobody is eliminated by falls).</summary>
        PhysicalComedy = 4,
        /// <summary>Comparison: the NPC-005 rules in this build (lethal ordinary edges, no NPC-006 traversal safety, no NPC healing).</summary>
        Npc005Rules = 5,
    }

    public static class EliminationCategory
    {
        public const string Hazard = "Hazard damage";
        public const string EdgeFall = "Fall off an edge (damage + reset rule)";
        public const string LethalFall = "Lethal fall (pit)";
        public const string Collapse = "Floor collapse";
        public const string Objective = "Objective failure";
        public const string QaForced = "QA forced";
        public const string NavSuspect = "Suspected navigation defect (review)";
        /// <summary>TNC-NPC-006 Addendum 01 GD-26: alive at the stage deadline without having reached the finish.</summary>
        public const string TimedOut = "Timed out (did not finish)";

        /// <param name="cause">The elimination cause text.</param>
        /// <param name="downRecently">The contestant was knocked down / ragdolled in the last ~2 s.</param>
        /// <param name="riskyRouteFeature">Its route target was a jump, beam or platform (falls there are execution, not navigation).</param>
        public static string Classify(string cause, bool downRecently, bool riskyRouteFeature)
        {
            cause = cause ?? "";
            if (cause.StartsWith("QA forced")) return QaForced;
            if (cause.StartsWith("Timed out")) return TimedOut;
            if (cause.Contains("collapsed floor")) return Collapse;
            if (cause.Contains("qualify") || cause.Contains("Objective") || cause.Contains("objective")) return Objective;
            bool edge = cause.StartsWith("Fell off the edge"), pit = cause.StartsWith("Fell into the pit");
            if (edge || pit)
            {
                if (!downRecently && !riskyRouteFeature) return NavSuspect;
                return edge ? EdgeFall : LethalFall;
            }
            return Hazard;
        }
    }

    /// <summary>One entry of the competition (Inspector-editable; reorder, add or disable freely).</summary>
    [Serializable]
    public class CompetitionStage
    {
        [Tooltip("Off = skipped (stage numbers and the HUD count only enabled stages).")]
        public bool enabled = true;
        public CompetitionStageKind kind = CompetitionStageKind.Course;
        [Tooltip("Course: the courseId of a Level02Controller in the experiment scene (e.g. L02 = the opening gauntlet, S2 = the new track).")]
        public string courseId = "L02";
        [Tooltip("Shown on the HUD and the stage cards, e.g. THE ELIMINATION GAUNTLET.")]
        public string title = "STAGE";
        [Tooltip("Art03Minigames: the ART03 minigames to play, by levelId. Empty = all of the source path's minigames in their order.")]
        public List<string> art03LevelIds = new List<string>();
    }

    /// <summary>
    /// TNC-NPC-005: the competition order of the experiment scene (data-driven; no stage index or count is hard-coded). The Director
    /// reads it once in READY and builds a runtime COPY of the run path (assets are never written at runtime):
    /// minigames = the stages' minigames in order; the reward chest is re-anchored to its intended ART03 minigame by identity; the
    /// single victory bank, the survivor share and the Finale stay where the run state machine puts them (after the last minigame).
    /// All values are experimental (TEMP) unless the HCD approves them.
    /// </summary>
    [CreateAssetMenu(menuName = "Death Debt/TNC-NPC-005/Competition Sequence", fileName = "NPC005_Sequence")]
    public class CompetitionSequenceConfig : ScriptableObject
    {
        [Tooltip("Shown in logs and the HCD guide, e.g. 'Three-stage (comparison preset)'.")]
        public string presetName = "Competition";
        [Tooltip("Stages in play order. Every Course stage is one minigame of five modules; the ART03 stage expands into its minigames.")]
        public List<CompetitionStage> stages = new List<CompetitionStage>();

        [Header("Launch (RESET; development / HCD review shortcut — set Full Competition for a real playtest)")]
        public CompetitionLaunch launch = CompetitionLaunch.FullCompetition;
        [Tooltip("SingleStage: 1-based number among the ENABLED stages.")]
        [Min(1)] public int launchStageNumber = 1;
        [Tooltip("SingleModule: the module to play alone (e.g. L02-M02 = the Sweeper Hub).")]
        public string launchModuleId = "L02-M02";
        [Tooltip("Development launches (single stage / single module) play on an in-memory profile, so they can never bank persistent rewards.")]
        public bool devLaunchesUseMemoryProfile = true;
        [Tooltip("TNC-NPC-006: courses that are NOT competition stages (the NPC-006 lab 'N6'). Only a Single Module launch can play one of their modules; a Full Competition or Single Stage launch never includes them (no extra stage).")]
        public List<string> devOnlyCourses = new List<string> { "N6" };
        [Tooltip("TNC-NPC-006 §11: tuning preset applied to RUNTIME COPIES of the course / experiment configs at READY (assets are never written). Standard = the configs as authored (normal gameplay). Launch ▸ Full Competition always sets Standard.")]
        public Npc006Preset tuningPreset = Npc006Preset.Standard;
        [Tooltip("TNC-NPC-006 Addendum 01 §13: gameplay experiment (Target = HCD target candidate: S1 Pursuit + cash, S2 Free Race). " +
                 "Applied to runtime copies only. Launch ▸ Full Competition resets it to Target.")]
        public Npc006Experiment experiment = Npc006Experiment.Target;

        [Header("Reward chest (identity, not position)")]
        [Tooltip("levelId of the minigame whose intro offers the chest. Empty = the minigame the SOURCE path's chest pointed at (ART03 MG3). " +
                 "If that minigame is not in this run, no chest is offered.")]
        public string rewardChestAnchorLevelId = "";

        [Header("Presentation (TEMP)")]
        [Tooltip("Seconds of the 'STAGE n COMPLETE — k advance' card when leaving a course for the ART03 arena.")]
        [Min(0.5f)] public float stageExitCardSeconds = 3.5f;

        public int EnabledStageCount { get { int n = 0; foreach (var s in stages) if (s != null && s.enabled) n++; return n; } }

        /// <summary>The enabled stages in order (1-based numbering = list index + 1).</summary>
        public List<CompetitionStage> EnabledStages()
        {
            var list = new List<CompetitionStage>();
            foreach (var s in stages) if (s != null && s.enabled) list.Add(s);
            return list;
        }

        public bool IsDevLaunch => launch == CompetitionLaunch.SingleStage || launch == CompetitionLaunch.SingleModule;

        /// <summary>One stage this launch plays: its number among the enabled stages, and the single module (SingleModule launch) or null.</summary>
        public struct PlannedStage { public int number; public CompetitionStage stage; public string module; }

        /// <summary>
        /// The stages this launch plays, in order (pure: no scene). <paramref name="courseHasModule"/>(courseId, moduleId) answers the
        /// single-module search. Empty = nothing playable (the Director then falls back to the NPC-004 path).
        /// </summary>
        public List<PlannedStage> Plan(Func<string, string, bool> courseHasModule)
        {
            var en = EnabledStages();
            var plan = new List<PlannedStage>();
            if (launch == CompetitionLaunch.FullCompetition)
                for (int i = 0; i < en.Count; i++) plan.Add(new PlannedStage { number = i + 1, stage = en[i] });
            else if (launch == CompetitionLaunch.SingleStage)
            {
                if (launchStageNumber >= 1 && launchStageNumber <= en.Count) plan.Add(new PlannedStage { number = launchStageNumber, stage = en[launchStageNumber - 1] });
            }
            else if (launch == CompetitionLaunch.SingleModule)
            {
                for (int i = 0; i < en.Count; i++)
                    if (en[i].kind == CompetitionStageKind.Course && courseHasModule != null && courseHasModule(en[i].courseId, launchModuleId))
                    { plan.Add(new PlannedStage { number = i + 1, stage = en[i], module = launchModuleId }); break; }
                // TNC-NPC-006: a lab module (dev-only course), played alone as "stage 1 of 1"; never part of a competition.
                if (plan.Count == 0 && devOnlyCourses != null)
                    foreach (var id in devOnlyCourses)
                        if (!string.IsNullOrEmpty(id) && courseHasModule != null && courseHasModule(id, launchModuleId))
                        { plan.Add(new PlannedStage { number = 1, stage = new CompetitionStage { kind = CompetitionStageKind.Course, courseId = id, title = "NPC-006 LAB (not a competition stage)" }, module = launchModuleId }); break; }
            }
            return plan;
        }

        /// <summary>The runtime index of the chest's anchor minigame among this run's minigame levelIds (−1 = not in this run: no chest).</summary>
        public static int ChestIndex(IList<string> runLevelIds, string anchorLevelId)
        {
            if (string.IsNullOrEmpty(anchorLevelId) || runLevelIds == null) return -1;
            for (int i = 0; i < runLevelIds.Count; i++) if (runLevelIds[i] == anchorLevelId) return i;
            return -1;
        }

        /// <summary>Data checks that need no scene (the Director adds the scene checks). Null = OK.</summary>
        public string Validate()
        {
            var sb = new StringBuilder();
            var en = EnabledStages();
            if (en.Count == 0) sb.AppendLine("no enabled stage");
            var ids = new HashSet<string>();
            int art = 0;
            foreach (var s in en)
            {
                if (s.kind == CompetitionStageKind.Course)
                {
                    if (string.IsNullOrWhiteSpace(s.courseId)) sb.AppendLine("a Course stage has no courseId");
                    else if (!ids.Add(s.courseId)) sb.AppendLine($"course '{s.courseId}' appears twice (a course plays once per run)");
                }
                else art++;
            }
            if (art > 1) sb.AppendLine("more than one ART03 stage (its minigames would repeat)");
            if (launch == CompetitionLaunch.SingleStage && (launchStageNumber < 1 || launchStageNumber > en.Count))
                sb.AppendLine($"launch stage {launchStageNumber} is not between 1 and {en.Count}");
            return sb.Length == 0 ? null : sb.ToString().TrimEnd();
        }
    }
}
