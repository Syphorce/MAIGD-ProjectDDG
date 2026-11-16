using DeathDebt.Core.Objectives;
using DeathDebt.Core.Run;

namespace DeathDebt
{
    /// <summary>
    /// TNC-INTEG-003 (E1): HUD wording for a stage whose outcome is decided by an external ruleset (the CourseKit timed race).
    /// The objective panel shows the driver's status line (never "SURVIVE until the timer ends"), shows no clock of its own
    /// (the race clock is the course HUD's, one clock only), and the resolve panel names the sphere bonus as a race bonus,
    /// not a Contract. All copy is TEMP / PROVISIONAL (HCD copy review pending).
    /// </summary>
    public partial class LoopHudView
    {
        /// <summary>Objective-panel text for an external stage. Returns false (nothing written) for the four standard evaluators.</summary>
        bool FillExternalObjectiveText(IObjectiveEvaluator o)
        {
            var ext = o as ExternalObjectiveEvaluator;
            if (ext == null) return false;
            objectiveText.text = ExternalObjectiveLine(ext);
            progressText.text = ExternalProgressLine(ext);
            return true;
        }

        /// <summary>TEMP copy: the driver's status line, or a generic line when it supplied none.</summary>
        public static string ExternalObjectiveLine(ExternalObjectiveEvaluator ext)
        {
            if (ext == null) return "";
            if (!string.IsNullOrWhiteSpace(ext.StatusText)) return ext.StatusText;
            return ext.ProviderMissing ? "UNAVAILABLE" : "COMPLETE THE " + ExternalTypeName(ext.RulesetId);
        }

        /// <summary>TEMP copy: elapsed race time mirrored from the external clock (display only), or empty before it starts.</summary>
        public static string ExternalProgressLine(ExternalObjectiveEvaluator ext)
        {
            if (ext == null || ext.Status != ObjectiveStatus.Running || !(ext.Elapsed > 0)) return "";
            return ext.Elapsed.ToString("0.0", Inv) + " s elapsed";
        }

        /// <summary>Header type name for a level: the external ruleset's name when it has one, else the objective type.</summary>
        public static string StageTypeName(DeathDebtLevelDefinition m)
        {
            if (m == null) return "";
            return m.UsesExternalRuleset ? ExternalTypeName(m.externalRulesetId) : TypeName(m.objective.type);
        }

        /// <summary>TEMP copy: display name of an external ruleset id.</summary>
        public static string ExternalTypeName(string rulesetId) =>
            rulesetId == DeathDebtLevelDefinition.CourseRaceRulesetId ? "TIMED RACE" : "SPECIAL STAGE";

        /// <summary>TEMP copy: resolve-panel line when the race bonus (not a Contract) made the payout Earned.</summary>
        static string RaceBonusLine(ObjectiveResolution r) =>
            r.ContractBonus > 0
                ? $"RACE BONUS - sphere delivered: +{Money(r.ContractBonus)} (total {Money(r.Payout)})\n"
                : "RACE BONUS - sphere delivered (this payout was $0)\n";
    }
}
