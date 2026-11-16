using System;
using DeathDebt.Core.MinigameContracts;
using DeathDebt.Core.Objectives;
using DeathDebt.Core.Run;
using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// TNC-INTEG-003 (E1): external-ruleset seam. A level with <see cref="DeathDebtLevelDefinition.externalRulesetId"/> gets its
    /// evaluator from the registered <see cref="IExternalRulesetProvider"/> (e.g. the CourseKit race driver) instead of
    /// <see cref="ObjectiveFactory"/>. RSM keeps the global run: Intro, Live, Resolve, payout, intermission and death. Money still
    /// flows only through <see cref="RunSession.ResolveObjective(bool,int,int,ContractOutcome,decimal)"/>, once.
    /// </summary>
    public partial class RunStateMachine
    {
        /// <summary>The current objective is decided by an external ruleset (e.g. the CourseKit race).</summary>
        public bool IsExternalStage => Objective is ExternalObjectiveEvaluator;

        /// <summary>The current objective as an external evaluator; null on a normal stage.</summary>
        public ExternalObjectiveEvaluator ExternalObjective => Objective as ExternalObjectiveEvaluator;

        ObjectiveResolution lastRaceBonusResolution;

        /// <summary>True when <paramref name="r"/> was made Earned by the race bonus (not by a Contract). HUD wording only.</summary>
        public bool IsRaceBonusResolution(ObjectiveResolution r) => r != null && ReferenceEquals(r, lastRaceBonusResolution);

        /// <summary>
        /// EnterIntroFor call site. Never throws: a missing provider, a null evaluator or a provider exception gives an
        /// evaluator that fails the moment Live begins (no payout; never played as Survival).
        /// </summary>
        IObjectiveEvaluator CreateExternalObjective(DeathDebtLevelDefinition lv, ObjectiveSpec spec)
        {
            string id = lv.externalRulesetId;
            ExternalObjectiveEvaluator ev = null;
            string problem = null;
            if (!ExternalRulesetRegistry.TryGet(id, out var provider)) problem = "no provider is registered for this ruleset";
            else
            {
                try
                {
                    ev = provider.CreateEvaluator(this, lv, spec);
                    if (ev == null) problem = "the provider returned no evaluator";
                }
                catch (Exception e)
                {
                    ev = null;
                    problem = "the provider threw " + e.GetType().Name + ": " + e.Message;
                    Debug.LogException(e);
                }
            }
            if (problem == null) return ev;
            Debug.LogError($"[RunStateMachine] '{lv.displayName}' uses external ruleset '{id}', but {problem}. " +
                           "This minigame will FAIL with no payout (it is never played as Survival).", lv);
            return ExternalObjectiveEvaluator.CreateUnavailable(spec, id, "UNAVAILABLE: this minigame's rules are missing from the scene");
        }

        /// <summary>
        /// ResolveMinigame call site for an external stage. The Contract / race-bonus policy comes from the evaluator (set by the
        /// provider from its serialized setting; HCD ruling R2, default Exclusive). Under Exclusive a confirmed Contract keeps its
        /// own terms; otherwise a successful stage with the race bonus earned is paid as Earned x the ruleset multiplier. Never
        /// both (see <see cref="ExternalObjectiveEvaluator.DecidePayout"/>).
        /// </summary>
        ObjectiveResolution ResolveExternalObjective(bool success, MinigameContractResult contractResult)
        {
            var ext = (ExternalObjectiveEvaluator)Objective;
            var terms = ExternalObjectiveEvaluator.DecidePayout(ext.ContractPolicy, success,
                contractResult != null ? contractResult.Outcome : ContractOutcome.NotOffered,
                contractResult != null ? contractHost.Multiplier : 1m,
                ext.BonusEarned, ext.BonusMultiplier);
            if (terms.PolicyFellBack)
                Debug.LogWarning($"[RunStateMachine] External ruleset '{ext.RulesetId}': Contract/race-bonus policy '{ext.ContractPolicy}' " +
                                 $"is not HCD-approved; '{terms.PolicyApplied}' was used (HCD ruling R2).", this);
            var res = Session.ResolveObjective(success, health.Max, health.Current, terms.Outcome, terms.Multiplier);
            if (res != null && terms.RaceBonusApplied) lastRaceBonusResolution = res;
            return res;
        }
    }
}
