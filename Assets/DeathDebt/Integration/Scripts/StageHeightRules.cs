using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt.Integration
{
    /// <summary>
    /// TNC-INTEG-004 (HCD-02 / D-07). Per-stage height rules for the full-route run, restoring the two mission-hub features the
    /// integration lost when <c>ENV02_MissionHub</c> stayed inactive:
    /// <list type="bullet">
    /// <item><b>Objective height band.</b> Shared <see cref="ObjectiveWorld"/> checks zones and items horizontally (X/Z) only, so
    /// standing UNDER a raised Area Control deck counted as holding it. <see cref="ObjectiveWorld.player"/> points at
    /// <see cref="detectionProxy"/>; this component moves the proxy onto the player only while the player's feet are inside the
    /// stage's band [<see cref="Entry.objectiveMinFeetY"/>, <see cref="Entry.objectiveMaxFeetY"/>], and far away otherwise, so
    /// nothing below (or above) the band can score or collect. Stance does not matter: the feet height is the motor's pivot.</item>
    /// <item><b>Fall reset.</b> Feet below <see cref="Entry.fallResetBelowY"/> during the stage's Intro/Live put the player back at
    /// the stage spawn (the RestartController spawn point that <see cref="StageSpawnRouter"/> set). The clock, Health and progress
    /// carry on (the fall costs time), as the hub's main run did.</item>
    /// </list>
    /// Stages without an entry use no band and no fall reset (the proxy simply follows the player). Never changes run state, Health,
    /// money or input. All values are HCD-editable in the Inspector; the defaults were copied from the HCD's own mission-hub
    /// settings (M3 High Stakes objectiveMinY 4; M2 Long Run fallResetBelowY -1.6).
    /// </summary>
    [DefaultExecutionOrder(-50)] // before ObjectiveWorld.Update reads the proxy (same order the mission hub used)
    [DisallowMultipleComponent]
    [AddComponentMenu("Death Debt/Integration/Stage Height Rules (INTEG-004)")]
    public sealed class StageHeightRules : MonoBehaviour
    {
        public const float NoLimitLow = -1000f;
        public const float NoLimitHigh = 10000f;

        [Serializable]
        public class Entry
        {
            [Tooltip("The stage (minigame or finale Level Definition) these rules apply to.")]
            public DeathDebtLevelDefinition level;
            [Tooltip("Objective zones/items count only while the player's FEET are at or above this world height (m). " +
                     "Set it a little below the walkable top surface of a raised zone (e.g. deck top 5.0 -> 4). -1000 = no lower limit.")]
            public float objectiveMinFeetY = NoLimitLow;
            [Tooltip("Objective zones/items count only while the player's FEET are at or below this world height (m). 10000 = no upper limit.")]
            public float objectiveMaxFeetY = NoLimitHigh;
            [Tooltip("Feet below this world height during the stage = back to the stage spawn (clock keeps running). -1000 = off.")]
            public float fallResetBelowY = NoLimitLow;
            [Tooltip("World height (m) at which this stage's objective visuals (zone discs, items) are DRAWN. Shared ObjectiveWorld draws " +
                     "them at ground level, which puts a raised zone's disc under the structure. Set it to the walkable top surface " +
                     "(e.g. deck top 5.01). Display only: scoring uses the band above. -1000 = leave the shared default.")]
            public float objectiveDisplayY = NoLimitLow;
            [Tooltip("Optional note for designers (where the values came from).")]
            public string note = "";
        }

        [Tooltip("One entry per stage that needs a height rule. Stages without an entry: no band, no fall reset.")]
        public List<Entry> entries = new List<Entry>();
        public RunStateMachine run;
        [Tooltip("The real player (feet pivot).")]
        public FirstPersonPlayerMotor player;
        [Tooltip("Runtime proxy that ObjectiveWorld.player points at. Do not move it by hand; it is repositioned every frame.")]
        public Transform detectionProxy;
        [Tooltip("Spawn point source for the fall reset (StageSpawnRouter sets its spawn point at each Intro).")]
        public RestartController restart;
        [Tooltip("Optional. When set, the fall reset goes through CourseActor.Respawn, which also ends a course ragdoll.")]
        public Experimental.CourseKit.CourseActor courseActor;

        static readonly Vector3 FarAway = new Vector3(0f, -100000f, 100000f);

        /// <summary>QA: falls reset this play session, and whether the player counted for objectives on the last update.</summary>
        public int FallResets { get; private set; }
        public bool PlayerInsideBand { get; private set; } = true;
        public Entry ActiveEntry => Find(entries, run != null ? run.CurrentMinigame : null);

        void Update()
        {
            UpdateProxy();
            HandleFall();
        }

        void LateUpdate()
        {
            UpdateProxy(); // after teleports from coroutines / other scripts, before the next ObjectiveWorld.Update
            UpdateDisplayHeight();
        }

        /// <summary>QA: world Y of the objective visuals root after the last update (NaN when there is none).</summary>
        public float ObjectiveVisualsY { get; private set; } = float.NaN;

        // ObjectiveWorld builds its visuals under a child named "ObjectiveWorld" (recreated per stage); lift that root for the stage.
        void UpdateDisplayHeight()
        {
            ObjectiveVisualsY = float.NaN;
            var world = run != null ? run.objectiveWorld : null;
            if (world == null) return;
            var root = world.transform.Find("ObjectiveWorld");
            if (root == null) return;
            var e = ActiveEntry;
            var lp = root.localPosition;
            float wantLocalY = 0f;
            if (e != null && e.objectiveDisplayY > NoLimitLow) wantLocalY = e.objectiveDisplayY - world.transform.position.y;
            if (!Mathf.Approximately(lp.y, wantLocalY)) root.localPosition = new Vector3(lp.x, wantLocalY, lp.z);
            ObjectiveVisualsY = root.position.y;
        }

        void UpdateProxy()
        {
            if (detectionProxy == null || player == null) return;
            var p = player.transform.position;
            var e = ActiveEntry;
            PlayerInsideBand = e == null || InsideBand(e, p.y);
            detectionProxy.position = PlayerInsideBand ? p : p + FarAway;
        }

        void HandleFall()
        {
            var e = ActiveEntry;
            if (e == null || player == null || run == null || e.fallResetBelowY <= NoLimitLow) return;
            if (run.State != RunState.Intro && run.State != RunState.Wave) return;
            if (player.transform.position.y >= e.fallResetBelowY) return;
            var spawn = restart != null ? restart.spawnPoint : null;
            if (spawn == null) return;
            FallResets++;
            if (courseActor != null) courseActor.Respawn(spawn.position, spawn.eulerAngles.y);
            else player.Teleport(spawn.position, spawn.eulerAngles.y);
            UpdateProxy();
        }

        /// <summary>True when feet height <paramref name="feetY"/> lies in the entry's objective band (inclusive).</summary>
        public static bool InsideBand(Entry e, float feetY) =>
            e == null || (feetY >= e.objectiveMinFeetY && feetY <= e.objectiveMaxFeetY);

        /// <summary>The first entry for <paramref name="level"/>; null when there is none.</summary>
        public static Entry Find(IList<Entry> list, DeathDebtLevelDefinition level)
        {
            if (list == null || level == null) return null;
            for (int i = 0; i < list.Count; i++)
                if (list[i] != null && list[i].level == level) return list[i];
            return null;
        }
    }
}
