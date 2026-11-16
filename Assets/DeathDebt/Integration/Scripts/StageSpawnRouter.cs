using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt.Integration
{
    /// <summary>
    /// TNC-INTEG-003 (E1). Places the player for each production stage: when the run machine enters a minigame's (or the
    /// finale's) Intro, the matching entry's spawn becomes the RestartController spawn point and the player is teleported there.
    /// It never changes run state, Health, money or input. Levels without an entry (or with an empty spawn) are left alone.
    /// When the run returns to Ready the spawn point captured at Awake is restored (the player is not moved then).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class StageSpawnRouter : MonoBehaviour
    {
        [Serializable]
        public class Entry
        {
            [Tooltip("The minigame (or finale) level this spawn belongs to.")]
            public DeathDebtLevelDefinition level;
            [Tooltip("Player feet position and facing (yaw from this transform) at the level's Intro.")]
            public Transform spawn;
        }

        [Tooltip("TNC-INTEG-003 (TEMP placement): one spawn per stage level. The first matching entry with a spawn wins.")]
        public List<Entry> entries = new List<Entry>();
        public RunStateMachine run;
        public RestartController restart;
        public FirstPersonPlayerMotor motor;
        [Tooltip("Optional. When set, the teleport goes through CourseActor.Respawn, which ends a course ragdoll first.")]
        public Experimental.CourseKit.CourseActor courseActor;

        Transform initialSpawn;

        /// <summary>QA: teleports performed and the level of the last one.</summary>
        public int Teleports { get; private set; }
        public DeathDebtLevelDefinition LastRoutedLevel { get; private set; }

        void Awake()
        {
            if (restart != null) initialSpawn = restart.spawnPoint;
        }

        void OnEnable()
        {
            if (run != null) run.StateChanged += OnRunState;
        }

        void OnDisable()
        {
            if (run != null) run.StateChanged -= OnRunState;
        }

        void OnRunState(RunState s)
        {
            if (s == RunState.Ready)
            {
                if (restart != null && initialSpawn != null) restart.spawnPoint = initialSpawn;
                return;
            }
            if (s != RunState.Intro || run == null) return;
            var entry = Find(entries, run.CurrentMinigame);
            if (entry == null) return;
            if (restart != null) restart.spawnPoint = entry.spawn;
            if (courseActor != null) courseActor.Respawn(entry.spawn.position, entry.spawn.eulerAngles.y);
            else if (motor != null) motor.Teleport(entry.spawn.position, entry.spawn.eulerAngles.y);
            Teleports++;
            LastRoutedLevel = entry.level;
        }

        /// <summary>The first entry for <paramref name="level"/> that has a spawn; null when there is none.</summary>
        public static Entry Find(IList<Entry> list, DeathDebtLevelDefinition level)
        {
            if (list == null || level == null) return null;
            for (int i = 0; i < list.Count; i++)
            {
                var e = list[i];
                if (e != null && e.level == level && e.spawn != null) return e;
            }
            return null;
        }
    }
}
