using UnityEngine;

namespace DeathDebt
{
    public enum EmissionStatus
    {
        /// <summary>Not yet attempted, or waiting (blocked) for room.</summary>
        Pending,
        /// <summary>Warning shown; the hazard has not launched yet.</summary>
        Warning,
        Launched,
        /// <summary>Blocked (wave/group/spawner cap, or the player stayed too close) past the max wait; nothing launched.</summary>
        ExpiredBlocked,
        /// <summary>The wave ended first; nothing launched.</summary>
        ExpiredWaveEnd,
    }

    /// <summary>Overrides applied to one launch. 0 = use the hazard definition.</summary>
    public readonly struct SpawnOverrides
    {
        public readonly float speed, warningDuration, lifetime;
        public SpawnOverrides(float speed, float warningDuration, float lifetime)
        {
            this.speed = speed; this.warningDuration = warningDuration; this.lifetime = lifetime;
        }
    }

    /// <summary>One planned emission and what actually happened to it (tests now, editor timeline in G3).</summary>
    public class EmissionRecord
    {
        public LevelSpawner spawner;
        public SpawnGroup group;
        public int index;
        public float plannedTime;
        public float bearing;
        public float headingBearing;
        public SpawnOverrides overrides;

        public float deadline;
        public EmissionStatus status;
        /// <summary>The first attempt was blocked, or activation was held past the planned warning.</summary>
        public bool delayed;
        public float? warningTime;
        public float? activationTime;
        /// <summary>Warning requested for this emission has not finished yet (counts toward group/spawner caps).</summary>
        public bool live;
        /// <summary>Warning length the host expects (hazard warning time + bonus); set by the host.</summary>
        public float expectedWarningSeconds;

        internal bool deferred;

        public Vector3 HeadingVector => HazardEntryPicker.DirectionFromBearing(headingBearing);
        public override string ToString() =>
            $"#{index} {spawner?.spawnerId} planned {plannedTime:0.00}s @{bearing:0}° {status}{(delayed ? " (delayed)" : "")}";
    }
}
