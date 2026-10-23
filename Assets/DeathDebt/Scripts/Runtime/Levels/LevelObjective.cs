using System;
using System.Collections.Generic;
using DeathDebt.Core.Objectives;
using UnityEngine;

namespace DeathDebt
{
    public enum ObjectiveMarkerKind
    {
        /// <summary>A Collection item's position.</summary>
        CollectItem = 0,
        /// <summary>An Area Control zone (circle on the arena floor).</summary>
        ControlZone = 1,
    }

    /// <summary>A placed objective point: a collectible item or a control zone, in arena XZ meters (GDD Rev 2 §5.2, §10.5).</summary>
    [Serializable]
    public class ObjectiveMarker
    {
        [HideInInspector] public string markerId = "";
        public string label = "Marker";
        public ObjectiveMarkerKind kind = ObjectiveMarkerKind.CollectItem;
        [Tooltip("Arena floor position (X, Z) in meters; the arena centre is (0, 0).")]
        public Vector2 position;
        [Tooltip("Pickup radius (item) or zone radius, in meters.")]
        [Min(0.1f)] public float radius = 1f;
    }

    /// <summary>One part of a Combination. A component can't itself be a Combination.</summary>
    [Serializable]
    public class ObjectiveComponent
    {
        public ObjectiveType type = ObjectiveType.Survival;
        [Tooltip("Seconds this component has. 0 = the Combination's time limit.")]
        [Min(0f)] public float timeLimitSeconds;
        [Tooltip("Collection: items to collect.")]
        [Min(0)] public int requiredCount = 1;
        [Tooltip("Area Control: seconds inside the zone(s).")]
        [Min(0f)] public float requiredSeconds = 5f;
        [Tooltip("Area Control: TEMP default Cumulative (not HCD-approved).")]
        public AreaControlMode areaMode = AreaControlMode.Cumulative;
        [Tooltip("Labels of the markers this component uses. Empty = every marker of the matching kind.")]
        public List<string> markerLabels = new List<string>();
    }

    /// <summary>
    /// The minigame objective (GDD Rev 2 §5.2). Format 2 adds this block; format-1 levels migrate to Survival with
    /// <see cref="timeLimitSeconds"/> 0, which keeps their old behaviour (survive every enabled wave).
    /// </summary>
    [Serializable]
    public class LevelObjective
    {
        public ObjectiveType type = ObjectiveType.Survival;
        [Tooltip("Live time limit in seconds. 0 = the total length of the enabled waves (required to be set for Collection and Area Control).")]
        [Min(0f)] public float timeLimitSeconds;
        [Tooltip("Collection: items to collect before the time limit.")]
        [Min(0)] public int requiredCount = 1;
        [Tooltip("Area Control: seconds inside the zone(s) before the time limit.")]
        [Min(0f)] public float requiredSeconds = 10f;
        [Tooltip("Area Control: TEMP default Cumulative with a visible meter (not HCD-approved).")]
        public AreaControlMode areaMode = AreaControlMode.Cumulative;
        [Tooltip("Labels of the markers this objective uses. Empty = every marker of the matching kind.")]
        public List<string> markerLabels = new List<string>();
        [Tooltip("Combination: components run together or one after another. TEMP rule: every component must succeed.")]
        public CombinationOrder order = CombinationOrder.Simultaneous;
        public List<ObjectiveComponent> components = new List<ObjectiveComponent>();
    }

    /// <summary>Minigame damage override for one hazard family (GDD Rev 2 §4.3.1: "a minigame can override").</summary>
    [Serializable]
    public class HazardDamageOverride
    {
        public HazardDefinition hazard;
        [Min(0)] public int damage = 10;
    }

    /// <summary>
    /// The minigame's payout and failure penalty (GDD Rev 2 §5.2, §5.5). Provisional G2 balance, not final; whole dollars.
    /// Survival has no objective failure (losing all Health is run death), so its penalty is never assessed.
    /// </summary>
    [Serializable]
    public class MinigameEconomy
    {
        [Tooltip("Paid on objective success; the automatic debt deduction is taken from it.")]
        [Min(0)] public long payout = 10000;
        [Tooltip("What a failed objective costs. Financial: unpaid shortfall converts to Health (APPROVED rule).")]
        public Core.Run.PenaltyKind penalty = Core.Run.PenaltyKind.Financial;
        [Tooltip("Financial penalty in dollars.")]
        [Min(0)] public long financialPenalty = 5000;
        [Tooltip("Health penalty in HP (penalty = Health).")]
        [Min(0)] public int healthPenalty = 10;
        [Tooltip("Optional instruction shown in the intro and HUD. Empty = generated from the objective.")]
        [TextArea] public string briefing = "";
    }
}
