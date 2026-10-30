using System;
using System.Collections.Generic;

namespace DeathDebt
{
    public enum WaveMode
    {
        /// <summary>Interval + weighted random families (the legacy behavior).</summary>
        Random,
        /// <summary>Only the authored groups/spawners emit.</summary>
        Authored,
        /// <summary>Random families and authored spawners run together under one wave cap.</summary>
        Mixed,
    }

    public enum AimMode
    {
        /// <summary>Travels inward, straight through the arena center.</summary>
        TowardCenter,
        /// <summary><see cref="LevelSpawner.aimDegrees"/> is the absolute travel bearing (degrees clockwise from north).</summary>
        HeadingAngle,
        /// <summary>Inward, rotated by <see cref="LevelSpawner.aimDegrees"/>.</summary>
        AimOffsetDegrees,
    }

    /// <summary>
    /// A wave of a level. Extends the legacy wave so <c>RunStateMachine.CurrentWave</c>, <see cref="WaveSpawnPlanner"/>
    /// and the HUD keep working unchanged; the inherited fields drive the Random part.
    /// </summary>
    [Serializable]
    public class LevelWave : WaveSchedule.Wave
    {
        public string waveId = "";
        public bool enabled = true;
        public WaveMode mode = WaveMode.Random;
        public List<SpawnGroup> groups = new List<SpawnGroup>();
    }

    [Serializable]
    public class SpawnGroup
    {
        public string groupId = "";
        public string name = "Group";
        public bool enabled = true;
        [UnityEngine.Min(0f)] public float startTime;
        [UnityEngine.Tooltip("Live + warning cap for this group. 0 = only the wave cap applies.")]
        [UnityEngine.Min(0)] public int maxActive;
        public List<LevelSpawner> spawners = new List<LevelSpawner>();
    }

    /// <summary>One authored emitter: a hazard fired from a wall bearing, optionally sweeping around the wall.</summary>
    [Serializable]
    public class LevelSpawner
    {
        public string spawnerId = "";
        public bool enabled = true;
        public HazardDefinition hazard;

        [UnityEngine.Header("Placement")]
        [UnityEngine.Tooltip("Placed cannon (by its ID) that fires this emitter. Empty = legacy wall emitter at the bearing below (compatibility only; the validator warns).")]
        public string cannonId = "";
        [UnityEngine.Tooltip("Wall bearing, degrees clockwise from north (+Z).")]
        public float bearingDegrees;
        [UnityEngine.Tooltip("Degrees added to the bearing after every emission.")]
        public float angularSweepPerShot;
        public AimMode aim = AimMode.TowardCenter;
        public float aimDegrees;

        [UnityEngine.Header("Timing (seconds from group start)")]
        [UnityEngine.Min(0f)] public float delay;
        [UnityEngine.Min(0.05f)] public float interval = 1f;
        [UnityEngine.Tooltip("Emission count. 0 = bounded by Duration (or a single emission if Duration is also 0).")]
        [UnityEngine.Min(0)] public int count = 1;
        [UnityEngine.Tooltip("Stop emitting this long after the first emission. 0 = count only.")]
        [UnityEngine.Min(0f)] public float duration;

        [UnityEngine.Header("Overrides (0 = use the hazard definition)")]
        [UnityEngine.Min(0f)] public float speed;
        [UnityEngine.Min(0f)] public float warningDuration;
        [UnityEngine.Min(0f)] public float lifetime;

        [UnityEngine.Tooltip("Live + warning cap for this spawner. 0 = no spawner cap.")]
        [UnityEngine.Min(0)] public int maxActive;
        public int seed;
    }

    [Serializable]
    public class HazardSequence
    {
        public List<LevelWave> waves = new List<LevelWave>();
    }
}
