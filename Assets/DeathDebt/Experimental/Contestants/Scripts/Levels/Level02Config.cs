using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-003 — every HCD control for the same-scene Level 02 (Modular Survival) in one Inspector asset
    /// (Experimental/Contestants/Level02/NPC003_Level02Config.asset). <b>All values are TEMP / provisional, not HCD-approved.</b>
    /// RESET = applied when the scene starts (the run path is built once, in READY). LIVE = read every frame.
    /// BUILD = applied by Death Debt ▸ TNC-NPC-003 ▸ Rebuild Level 02 (layout + level data).
    /// </summary>
    /// <summary>TNC-NPC-004: which sweeper arms are low (jump) and which are high (slide).</summary>
    public enum SweeperArmPattern
    {
        /// <summary>Arm 0 low, arm 1 high, arm 2 low…: every hub offers both avoidance skills.</summary>
        AlternateLowHigh = 0,
        AllLow = 1,
        AllHigh = 2,
        /// <summary>TNC-NPC-004 (V2 movement): every arm at the single "dual" height between the slide body and the jump apex, so each
        /// arm can be jumped OR slid under. Geometrically valid with Movement_V2 but the jump window is only ~0.16 s (see Decision Log).</summary>
        AllDual = 3,
    }

    [CreateAssetMenu(fileName = "NPC003_Level02Config", menuName = "Death Debt/TNC-NPC-003/Level 02 Config")]
    public class Level02Config : ScriptableObject
    {
        [Header("Level 02 on/off and launch (RESET)")]
        [Tooltip("RESET. Off = the experiment is exactly the NPC-001/002 CP3 path (ART03 only). On = Level 02 follows ART03 in the same scene.")]
        public bool enableLevel02 = true;
        [Tooltip("RESET. FullPath = ART03 then Level 02. Level02Only / SingleModule = development shortcuts (a one-minigame run with its own bank). " +
                 "Use Death Debt ▸ TNC-NPC-003 ▸ Launch … to switch; set back to FullPath for a playtest.")]
        public L02LaunchMode launchMode = L02LaunchMode.FullPath;
        [Tooltip("RESET. SingleModule launch: the module ID to test (e.g. L02-M03).")]
        public string singleModuleId = "L02-M01";
        [Tooltip("RESET. SingleModule launch: seconds of that module's phase (0 = its sequence phase time).")]
        [Min(0f)] public float singleModuleSeconds = 0f;

        [Header("Sequence and pacing (DR-02; BUILD for layout, RESET for times)")]
        [Tooltip("The start pad (gate 0; no hazards).")]
        public L02Module startPad;
        [Tooltip("Modules in play order. Reorder / disable here, then Rebuild Level 02. Phase seconds apply at the next scene start.")]
        public List<L02SequenceEntry> sequence = new List<L02SequenceEntry>();
        [Tooltip("Required active gameplay seconds (the validator checks the enabled phases add up to this).")]
        [Min(10f)] public float totalSeconds = 120f;
        [Tooltip("BUILD. World position of the Level 02 root (isolated from ART03, which spans ≈ ±20 m round the origin).")]
        public Vector3 levelOrigin = new Vector3(250f, 0f, 0f);

        [Header("Collapsing floor (DR-01, TEMP)")]
        [Tooltip("LIVE (next phase). Off = no module ever collapses (comparison configuration).")]
        public bool collapseEnabled = true;
        public CollapseConsequence collapseConsequence = CollapseConsequence.Lethal;
        [Tooltip("Exit grace: seconds after the next gate opens before the previous module starts its warning.")]
        [Min(0f)] public float exitGraceSeconds = 6f;
        [Tooltip("Seconds of visible flashing warning before the floor drops.")]
        [Min(0.5f)] public float warningSeconds = 5f;
        [Tooltip("Old modules go quiet: when a phase ends its hazards stop and contestants still inside are not targeted by the new phase's cannons (fairness; DR-03).")]
        public bool quietOldModules = true;

        [Header("Completion (DR-08, TEMP)")]
        public L02CompletionRule completionRule = L02CompletionRule.RequireFinalArea;
        [Tooltip("RequireFinalArea: seconds the human must spend in the final area (cumulative) before the timer ends.")]
        [Min(1f)] public float finalZoneSeconds = 6f;
        [Tooltip("RequireFinalArea: what failing to reach it costs (the existing objective-failure rules). None = only the Level 02 payout is lost.")]
        public Core.Run.PenaltyKind outsideFinalAreaPenalty = Core.Run.PenaltyKind.None;

        [Header("Hazard tuning (RESET unless noted)")]
        [Tooltip("Multiplies every cannon socket's interval (turret density). 1 = authored; 0.5 = twice as often.")]
        [Range(0.25f, 3f)] public float cannonIntervalScale = 1f;
        [Tooltip("Turns all Level 02 cannons off (CourseKit hazards and collapse only).")]
        public bool cannonsEnabled = true;
        [Tooltip("RESET. Sweeper speed multiplier (degrees/s × this).")]
        [Range(0.25f, 2.5f)] public float sweeperSpeedScale = 1f;
        [Tooltip("RESET. Moving platform period multiplier (> 1 = slower, easier).")]
        [Range(0.5f, 2f)] public float platformPeriodScale = 1f;
        [Tooltip("RESET. Tumble-cube dispenser interval multiplier (> 1 = fewer cubes).")]
        [Range(0.5f, 3f)] public float dispenserIntervalScale = 1f;

        [Header("TNC-NPC-004 sweeper arms (BUILD: Death Debt ▸ TNC-NPC-004 ▸ Apply Hazard Geometry To Module Prefabs)")]
        [Tooltip("BUILD. Which arms are low (jump over) and which are high (slide under). Under Movement_V1 ONE arm cannot be both: " +
                 "the jump apex lifts the feet only 0.65 m, the slide capsule is 0.92 m tall (see the NPC-004 Decision Log).")]
        public SweeperArmPattern sweeperArmPattern = SweeperArmPattern.AlternateLowHigh;
        [Tooltip("BUILD. Low arm: bottom of its collider above the module floor (m).")]
        [Min(0f)] public float lowArmBottom = 0.02f;
        [Tooltip("BUILD. Low arm diameter (m): visible cylinder = solid capsule collider. Top = bottom + thickness must stay well under 0.65 m.")]
        [Min(0.05f)] public float lowArmThickness = 0.30f;
        [Tooltip("BUILD. High arm: bottom above the floor (m). Above the 0.92 m slide capsule AND the 1.2 m crouch capsule (a slide that ends in a crouch still passes), below the 1.8 m standing body.")]
        [Min(0.5f)] public float highArmBottom = 1.30f;
        [Tooltip("BUILD. High arm diameter (m).")]
        [Min(0.05f)] public float highArmThickness = 0.30f;
        [Tooltip("BUILD. AllDual pattern: arm bottom (m). Must clear the 0.92 m slide capsule.")]
        [Min(0.5f)] public float dualArmBottom = 1.03f;
        [Tooltip("BUILD. AllDual pattern: arm diameter (m). bottom + thickness + trigger margin must stay under the measured V2 jump apex (1.36 m feet).")]
        [Min(0.05f)] public float dualArmThickness = 0.22f;
        [Tooltip("BUILD. Height (m) of the sweeper hub column. Above the V2 jump reach (≈ 1.72 m with the step offset) so nobody can stand on it out of the arms' reach.")]
        [Min(0.5f)] public float sweeperHubHeight = 2.4f;
        [Tooltip("BUILD. Extra radius (m) of the impact triggers around the visible arm (NPC-003 used +0.175). Small = what you see is what hits.")]
        [Min(0f)] public float sweeperTriggerMargin = 0.025f;

        [Header("TNC-NPC-004 tumble dispenser (BUILD: geometry; RESET: lifetime)")]
        [Tooltip("RESET. Seconds a released cube lives, counted from its release, wherever it is (HCD GD-07: 10).")]
        [Min(1f)] public float cubeLifetimeSeconds = 10f;
        [Tooltip("BUILD. Gap (m) between the hatch opening and the top of a cube waiting inside the dispenser housing.")]
        [Min(0f)] public float dispenserReleaseGap = 0.05f;
        [Tooltip("BUILD. Downhill speed (m/s) given to a cube as it drops out of the dispenser, so it lands on the ramp, not the plateau.")]
        [Min(0f)] public float dispenserReleaseSpeed = 4.5f;
        [Tooltip("BUILD. Forward tumble spin (deg/s) given to a cube as it drops out of the dispenser.")]
        [Min(0f)] public float dispenserReleaseSpin = 250f;
        [Tooltip("RESET. Keep released cubes tumbling down the ramp (L02RampTumbleAssist): without it a 3 m cube stalls on the gentle ramp after the drop.")]
        public bool cubeTumbleAssist = true;
        [Tooltip("BUILD. On = a cube that rolls out of the Tumble Ramp module (into the previous module or the abyss) is removed at once, before its lifetime. Off (default, GD-07) = every cube lives exactly its lifetime wherever it goes.")]
        public bool cubeRecycleOutsideModule = false;
        [Tooltip("RESET. Minimum downhill speed (m/s) the assist keeps a cube at while it is on the ramp (contestants run 6.5 m/s).")]
        [Min(0f)] public float cubeMinDownhillSpeed = 3.5f;
        [Tooltip("RESET. Minimum forward tumble (deg/s) the assist keeps while the cube is on the ramp.")]
        [Min(0f)] public float cubeMinTumbleDegreesPerSecond = 120f;
        [Tooltip("BUILD. Hide the dispenser's hatch plate so the opening the cubes fall through is visibly open.")]
        public bool dispenserOpenHatch = true;

        [Header("TNC-NPC-005 (TEMP)")]
        [Tooltip("When a module's phase ends, its sweepers keep turning until its floor collapses (cannons still go quiet). Off = NPC-003/004 behaviour: every hazard stops at the phase end, leaving stopped arms lying across the floor (contestants stalled behind them).")]
        public bool sweepersRunUntilCollapse = false;

        [Header("Transition (TEMP)")]
        [Tooltip("Seconds of the 'LEVEL 1 COMPLETE' card + fade before the Level 02 countdown (the run's intro is held meanwhile).")]
        [Min(0.5f)] public float transitionSeconds = 3.5f;
        [Tooltip("Metres below the lowest Level 02 floor at which a falling contestant counts as in the pit.")]
        [Min(1f)] public float pitDepth = 5f;

        [Header("Atmosphere while Level 02 is active (restored on leaving, TEMP)")]
        [Tooltip("Player camera background (the outdoor game-show sky).")]
        public Color skyColor = new Color(0.55f, 0.78f, 1f);
        [Tooltip("Player camera far plane in Level 02 (ART03's is 100 m; the course is ≈140 m long).")]
        public float cameraFarClip = 320f;
        [Tooltip("Scene fog off in Level 02 (ART03 uses dark fog).")]
        public bool disableFog = true;
        public Color ambientColor = new Color(0.72f, 0.70f, 0.82f);
        [Tooltip("TNC-NPC-004 GD-10: intensity of Level 02's directional light while Level 02 is active (< 0 = leave the scene value).")]
        public float sunIntensity = -1f;
        [Tooltip("TNC-NPC-004 GD-10: fog while Level 02 is active (when fog is on). End ≤ 0 = keep the scene's fog distances.")]
        public Color fogColor = new Color(0.07f, 0.05f, 0.06f);
        public float fogStart = 35f, fogEnd = 0f;

        [Header("NPC traversal (LIVE, TEMP)")]
        [Tooltip("Metres ahead a ledge probe looks for floor (pits, gaps, collapsed tiles).")]
        public float ledgeProbeDistance = 1.1f;
        [Tooltip("Score penalty for a heading that walks off an edge.")]
        public float ledgePenalty = 7f;
        [Tooltip("Gap (m) between platform edge and pit edge at which a contestant steps on.")]
        public float platformBoardGap = 0.35f;
        [Tooltip("Contestants a platform deck takes before others wait for the next trip (observable crowding).")]
        [Min(1)] public int platformCapacity = 4;
        [Tooltip("Seconds a cautious contestant wants between sweeper arms (scaled down by risk tolerance).")]
        public float sweeperGapSeconds = 1.4f;
        [Tooltip("Seconds after the next gate opens before a contestant (by archetype) starts advancing: Daredevil × 0, Rookie × 1.")]
        public float advanceHesitationSeconds = 2.5f;
        [Tooltip("Metres from a JumpGap node at which the jump is pressed (± personal noise).")]
        public float jumpTakeoffDistance = 0.9f;

        [Header("TNC-NPC-006 Addendum 01: continuous competition (TEMP)")]
        [Tooltip("How contestants progress (asset default = TimedGates: the NPC-005 synchronized phases, EXP-A). The competition experiment " +
                 "(CompetitionSequenceConfig.experiment) sets this on a RUNTIME COPY: FreeRace (GD-24) or Pursuit (GD-23). The asset is never written.")]
        public L02Progression progression = L02Progression.TimedGates;
        [Tooltip("GD-23 Pursuit: escape deadline of each challenge module, in stage seconds from GO (TEMP 20/44/70/96/120, HCD provisional). " +
                 "A value at or past the stage deadline (sum of the phase seconds, 120) means the module never collapses (the finish module).")]
        public List<float> collapseDeadlines = new List<float> { 20f, 44f, 70f, 96f, 120f };
        [Tooltip("GD-23 Pursuit: seconds of floor warning (flashing tiles, banner, HUD countdown) before the first tiles of a module drop. " +
                 "The drop then runs over the module's collapse-wave seconds (entry end first) and ends at the escape deadline. TEMP 6.")]
        [Min(1f)] public float collapseWarningSeconds = 6f;
        [Header("TNC-NPC-007 Workstream B/D (TEMP)")]
        [Tooltip("Collapse-pressure profile for Pursuit. Custom = use 'Collapse Deadlines' + 'Collapse Warning Seconds' above as typed. " +
                 "Forgiving 24/48/72/96 s (warn 8), Standard 18/36/54/72 s (warn 7), Aggressive 15/30/45/60 s (warn 6): derived from the NPC-006 " +
                 "scripted finish distribution (first finisher ≈ 28–38 s, median ≈ 43–46 s ⇒ ≈ 9 s per module for the median contestant, ≈ 14 s for the slowest decile).")]
        public CollapsePressure collapsePressure = CollapsePressure.Standard;
        [Tooltip("F2: the start pad starts flashing this many seconds BEFORE the first module's warning (it collapses with the first module — it can never outlive it, or a late leaver would be cut off), with its own named banner.")]
        [Min(0f)] public float startPadWarnLeadSeconds = 6f;
        [Tooltip("Workstream D: extra cash for the FIRST contestant to qualify on this course (final cash before the usual deduction; ×5 never applies). Every qualifier keeps its normal stage payout. 0 = off.")]
        [Min(0)] public long firstPlaceBonus = 10000;

        [Tooltip("GD-25: optional cash pickups in this course (only in Stage 1 by default; off in Standard Stage 2). Set on the runtime copy by the experiment.")]
        public bool cashPickups = false;
        [Tooltip("GD-26: a qualified contestant walks into the protected qualified pen behind the finish (Free Race / Pursuit only).")]
        public bool useQualifiedPen = true;

        [Tooltip("Addendum 01 (A5 diagnosis): CourseKit bumper doors open from physics trigger contacts, which were never reported for the NPCs' " +
                 "CharacterControllers (only the human ever opened a door; with the human elsewhere NPCs stood at closed doors for 120 s). On: every " +
                 "controlled contestant (human and NPC alike) whose capsule overlaps a door's trigger box is reported to that door each frame, so the " +
                 "door applies its own unchanged rule (real → opens, fake → bump with its cooldown). Off = the NPC-004 baseline behaviour.")]
        public bool doorContactAssist = true;

        [Header("TNC-NPC-006 GD-16 edges (TEMP)")]
        [Tooltip("GD-16 (HCD): the rule for an ordinary edge, i.e. a module whose own Perimeter Rule is 'Inherit Level'. InheritLevel = the NPC-003..005 behaviour (the level's collapse consequence, Lethal by default). DamageAndReset = the HCD ruling: ordinary edges damage and reset; only clearly marked lethal pits (L02LethalPit) and collapsed floors eliminate.")]
        public PerimeterRule ordinaryEdgeRule = PerimeterRule.InheritLevel;
        [Tooltip("Health lost for an ordinary-edge fall under DamageAndReset (modules with their own rule keep their own Perimeter Damage).")]
        [Min(1)] public int ordinaryEdgeDamage = 20;

        [Header("TNC-NPC-006 GD-19 traversal safety (LIVE, TEMP)")]
        [Tooltip("Per-frame edge guard: a grounded contestant whose predicted stopping point has no floor brakes or turns to the best supported heading (what a player does on seeing the edge). Never moves the body, never blocks a jump line, a platform boarding or a knock-back.")]
        public bool edgeGuard = true;
        [Tooltip("Seconds of current travel the edge guard looks ahead (≈ stopping distance), plus the margin below.")]
        [Min(0f)] public float edgeGuardLookahead = 0.28f;
        [Min(0f)] public float edgeGuardMargin = 0.45f;
        [Tooltip("Airborne contestants (not on a committed jump line) whose predicted landing has no floor steer back toward their last footing (air control, same as the player's).")]
        public bool airGuard = true;
        [Tooltip("A route jump is taken only when the run-up is lined up with the landing node within this angle and the predicted landing has floor; otherwise the contestant lines up again (no diagonal leaps).")]
        [Range(5f, 90f)] public float jumpAlignDegrees = 25f;
        public bool jumpLandingCheck = true;
        [Tooltip("Air time of the shared V2 jump used for the landing prediction (gravity −20, 1.4 m apex → 0.75 s).")]
        [Min(0.2f)] public float jumpAirSeconds = 0.75f;
        [Tooltip("A slide (flourish, evasive or under a high arm) needs floor along its run-out; otherwise the contestant crouches without sprinting or brakes.")]
        public bool slideRunoutCheck = true;
        [Tooltip("Seconds after a reset / transfer before a route jump may be taken (no leap straight from a reset point).")]
        [Min(0f)] public float postResetJumpLock = 0.6f;
        [Tooltip("Recovery placement (GD-16): choose the re-entry point clear of contestants, sweeper arms and hot hazard zones, with edge clearance after repeated falls; never ahead of the fall position when a point behind exists.")]
        public bool safeRecoveryPlacement = true;

        [Header("Debug (LIVE)")]
        public bool showRouteGizmos = true;
        public bool showModuleBounds = true;
        [Tooltip("NPC labels (F11) also show the navigator's node and decision.")]
        public bool navigatorDebugLabels = true;

        /// <summary>Enabled phase seconds total (DR-02 validation).</summary>
        public float EnabledSeconds
        {
            get { float t = 0f; foreach (var e in sequence) if (e != null && e.enabled && e.module != null) t += e.phaseSeconds; return t; }
        }

        public string ValidatePacing()
        {
            float t = EnabledSeconds;
            return Mathf.Abs(t - totalSeconds) > 0.01f ? $"Enabled phases total {t:0.##} s, not {totalSeconds:0.##} s (DR-02)." : null;
        }
    }
}
