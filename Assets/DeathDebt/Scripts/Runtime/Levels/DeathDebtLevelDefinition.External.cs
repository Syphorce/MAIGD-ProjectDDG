using UnityEngine;

namespace DeathDebt
{
    /// <summary>TNC-INTEG-003 (E1): optional external ruleset (e.g. the CourseKit timed race) that decides this level's outcome.</summary>
    public partial class DeathDebtLevelDefinition
    {
        /// <summary>TNC-INTEG-003 ruleset id for the CourseKit timed race (RaceStageDriver).</summary>
        public const string CourseRaceRulesetId = "course.race";

        [Tooltip("TNC-INTEG-003 (TEMP, experimental). Empty = a normal objective (Survival / Collection / Area Control / Combination). " +
                 "Set = the outcome is reported by the scene's external ruleset provider with this id (\"course.race\" = the CourseKit " +
                 "timed race). If no provider is registered when the minigame starts, the minigame FAILS with no payout; it is never " +
                 "played as Survival. The objective block still needs a valid spec (e.g. Survival with a time limit above 0); its clock is not used.")]
        public string externalRulesetId = "";

        /// <summary>True when an external ruleset decides this level's outcome.</summary>
        public bool UsesExternalRuleset => !string.IsNullOrEmpty(externalRulesetId);
    }
}
