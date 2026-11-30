using System;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>TNC-NPC-003: how a level route node is used by <see cref="ContestantNavigator"/>. Annotations inform decisions only;
    /// the shared motor always does the moving.</summary>
    public enum L02NodeKind
    {
        /// <summary>Walk to it.</summary>
        Waypoint,
        /// <summary>A place to wait for the next gate (contestants spread round it with a personal offset).</summary>
        Hold,
        /// <summary>Gap edge: jump toward the next node when close (sprinting).</summary>
        JumpGap,
        /// <summary>Pit edge: wait until the observed platform (next node's mover) is close, then step on.</summary>
        PlatformBoard,
        /// <summary>A point riding on a mover (child of the platform): stay on it until the next node's edge is close.</summary>
        PlatformRide,
        /// <summary>Edge of a sweeper's circle: wait for a safe observed gap in the arms, then cross.</summary>
        SweeperCross,
        /// <summary>In front of a door row: choose one of the linked door nodes (avoid doors known to be fake, prefer open ones).</summary>
        DoorChoice,
        /// <summary>A door's own node (walk through; a fake one bumps you back).</summary>
        Door,
        /// <summary>A narrow beam: walk it carefully (no sprint).</summary>
        Narrow,
        /// <summary>The final area of the level.</summary>
        Finish,
        /// <summary>TNC-NPC-005: a low opening (a bar at ≥ 1.3 m with a wall above): approach, then crouch under it (or slide when
        /// already fast). Shared motor rules: the crouch capsule (1.2 m) fits, standing does not.</summary>
        Crouch,
        /// <summary>TNC-NPC-006 GD-20/21: in front of a timed hazard (<see cref="L02RouteNode.hazard"/>: H09 gate, H10 floor). Watch its
        /// telegraph, wait while it is dangerous, cross in an observed safe window (learned by watching, per personality).</summary>
        HazardGate,
        /// <summary>TNC-A7: a bounce pad (CourseBouncePad). Walk onto its centre without jumping; once launched, steer to the linked
        /// landing node (the next node). Appended LAST so serialized node kinds keep their values.</summary>
        Bounce,
    }

    /// <summary>TNC-NPC-003 DR-01: what a collapsing floor does to a contestant still on it.</summary>
    public enum CollapseConsequence
    {
        /// <summary>They fall into the pit and are eliminated (human: Defeat) — the default.</summary>
        Lethal,
        /// <summary>Non-lethal comparison: anyone who falls is reset to the active module's entry (existing reset-style mechanic).</summary>
        ResetToActiveModule,
    }

    /// <summary>
    /// TNC-NPC-005 (HCD amendment §6): what falling off THIS module's perimeter does during live play. Per module, so a lethal
    /// edge is never applied to every sweeper automatically. Collapsed floors behind the course always use the level's
    /// <see cref="CollapseConsequence"/> (unchanged NPC-003 rule).
    /// </summary>
    public enum PerimeterRule
    {
        /// <summary>The level's pit rule (<see cref="Level02Config.collapseConsequence"/>): the NPC-003/004 behaviour.</summary>
        InheritLevel,
        /// <summary>Terminal elimination (human: Defeat).</summary>
        Lethal,
        /// <summary>Health damage (<see cref="L02Module.perimeterDamage"/>, through the existing penalty path; lethal only when
        /// health is that low), then a safe reset to this module's re-entry points.</summary>
        DamageAndReset,
        /// <summary>No damage; reset to this module's re-entry points.</summary>
        ResetOnly,
    }

    /// <summary>TNC-NPC-003 DR-08: how Level 02 is completed.</summary>
    public enum L02CompletionRule
    {
        /// <summary>Survive the timer only (Survival objective).</summary>
        TimerOnly,
        /// <summary>Survive the timer AND spend <see cref="Level02Config.finalZoneSeconds"/> in the final area (existing Combination: Survival + Area Control).</summary>
        RequireFinalArea,
    }

    /// <summary>
    /// TNC-NPC-006 HCD Addendum 01: how contestants progress through a course stage.
    /// <list type="bullet">
    /// <item><see cref="TimedGates"/>: the NPC-005 synchronized phases (gates open on a shared clock, the previous module collapses behind
    /// the field). EXP-A control and the recoverable baseline.</item>
    /// <item><see cref="FreeRace"/>: GD-24 continuous race, every gate open at GO, every module live, no collapse, finish-based
    /// qualification (GD-26).</item>
    /// <item><see cref="Pursuit"/>: GD-23 free traversal plus modules collapsing on a stage-wide elapsed schedule.</item>
    /// </list>
    /// </summary>
    /// <summary>TNC-NPC-007 Workstream B: collapse-pressure profiles (TEMP values in <c>ContinuousCompetition.ProfileDeadlines</c>).</summary>
    public enum CollapsePressure { Custom = 0, Forgiving = 1, Standard = 2, Aggressive = 3 }

    public enum L02Progression
    {
        TimedGates = 0,
        FreeRace = 1,
        Pursuit = 2,
    }

    /// <summary>How the experiment scene starts a run.</summary>
    public enum L02LaunchMode
    {
        /// <summary>ART03 (Level 01) then Level 02 (requires Enable Level 02).</summary>
        FullPath,
        /// <summary>Level 02 only (development shortcut; one-minigame run with its own bank).</summary>
        Level02Only,
        /// <summary>One module only (development shortcut; see <see cref="Level02Config.singleModuleId"/>).</summary>
        SingleModule,
    }

    /// <summary>One entry of the Level 02 module sequence (Inspector-editable).</summary>
    [Serializable]
    public class L02SequenceEntry
    {
        [Tooltip("The module prefab (Level02/Modules). The builder places the sequence end to end along +Z.")]
        public L02Module module;
        [Tooltip("Off = skipped by the builder and the runtime sequence (its time is NOT redistributed; the validator reports the new total).")]
        public bool enabled = true;
        [Tooltip("DR-02 (TEMP): active seconds of this module's phase. The enabled phases must add up to Level02Config.totalSeconds (120).")]
        [Min(4f)] public float phaseSeconds = 24f;
    }

    /// <summary>Per-contestant progress through Level 02 (DR-08 evidence).</summary>
    [Serializable]
    public class L02Progress
    {
        public string who;
        public int furthestModule = -1;         // index in the active sequence
        public float[] enteredAt = new float[0]; // level seconds, -1 = never
        public float finalZoneSeconds;
        public string endState = "";
        /// <summary>TNC-NPC-006 Addendum 01 GD-26: finished (qualified) in a continuous stage, when, and in which position.</summary>
        public bool qualified;
        public float qualifiedAt = -1f;
        public int position;
    }
}
