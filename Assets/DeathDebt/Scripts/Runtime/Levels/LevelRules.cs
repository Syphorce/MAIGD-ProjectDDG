using System;

namespace DeathDebt
{
    public enum GameMode
    {
        Survival,
        // Format 1 only. Level format 2 (G1) moved the objective to DeathDebtLevelDefinition.objective; these map on upgrade.
        Countdown,
        Collect,
        Area,
    }

    [Serializable]
    public class LevelRules
    {
        [UnityEngine.HideInInspector, UnityEngine.Tooltip("Format 1 only; superseded by the level objective (format 2).")]
        public GameMode gameMode = GameMode.Survival;
        [UnityEngine.Tooltip("0 = random every run.")]
        public int seed;
        [UnityEngine.Range(0f, 90f)] public float entrySeparationDegrees = 30f;

        [UnityEngine.Header("Authored spawns (Gate G D2)")]
        [UnityEngine.Tooltip("A blocked authored event (wave cap or player too close) expires this long after its planned time.")]
        [UnityEngine.Min(0f)] public float authoredMaxWaitSeconds = 2f;
        [UnityEngine.Tooltip("Deferred authored events are released at most one per this interval.")]
        [UnityEngine.Min(0f)] public float authoredReleaseGapSeconds = 0.25f;
    }
}
