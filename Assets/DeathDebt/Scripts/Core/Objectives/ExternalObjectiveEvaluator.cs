using DeathDebt.Core.MinigameContracts;

namespace DeathDebt.Core.Objectives
{
    /// <summary>
    /// TNC-INTEG-003 (E1). Objective whose outcome is reported by an external ruleset (e.g. the CourseKit timed race).
    /// It has NO clock of its own: <see cref="Tick"/> never advances time and never resolves it. The external ruleset owns
    /// the official clock; the driver only mirrors it with <see cref="SetElapsed"/> for display. Resolution happens only
    /// through <see cref="ReportSucceeded"/> / <see cref="ReportFailed"/>, once, while Running.
    /// The <see cref="ObjectiveType"/> enum (D01) is not changed: the spec keeps whatever type the level authored
    /// (Survival for the race level); only display and payout code look at this class.
    /// </summary>
    public sealed class ExternalObjectiveEvaluator : ObjectiveEvaluatorBase
    {
        double progress01;
        string statusText = "";
        bool bonusEarned;
        decimal bonusMultiplier = 1m;
        readonly bool failOnBegin;

        public ExternalObjectiveEvaluator(ObjectiveSpec spec, string rulesetId) : this(spec, rulesetId, false) { }

        ExternalObjectiveEvaluator(ObjectiveSpec spec, string rulesetId, bool failOnBegin) : base(spec ?? new ObjectiveSpec())
        {
            RulesetId = rulesetId ?? "";
            this.failOnBegin = failOnBegin;
        }

        /// <summary>
        /// The stage's ruleset has no provider (misconfigured scene). The evaluator fails with
        /// <see cref="ObjectiveFailReason.None"/> the moment it begins: the stage fails, nothing is paid, and it is never
        /// silently played as Survival.
        /// </summary>
        public static ExternalObjectiveEvaluator CreateUnavailable(ObjectiveSpec spec, string rulesetId, string statusText)
        {
            var e = new ExternalObjectiveEvaluator(spec, rulesetId, true);
            e.statusText = statusText ?? "";
            return e;
        }

        public string RulesetId { get; }
        /// <summary>HUD line supplied by the driver (plain text).</summary>
        public string StatusText { get { return statusText; } }
        /// <summary>Race-local bonus (sphere delivered). Only reported here; RSM folds it into the single payout.</summary>
        public bool BonusEarned { get { return bonusEarned; } }
        /// <summary>Multiplier for the bonus (e.g. 2.0). Always at least 1.</summary>
        public decimal BonusMultiplier { get { return bonusMultiplier; } }
        /// <summary>True when this evaluator stands in for a ruleset that had no provider.</summary>
        public bool ProviderMissing { get { return failOnBegin; } }

        public override double Progress01
        {
            get { return Status == ObjectiveStatus.Succeeded ? 1 : progress01; }
        }

        /// <summary>No clock: time never advances here and the objective never resolves on its own.</summary>
        public override void Tick(double dt, ObjectiveFrame frame) { }

        /// <summary>Items belong to the normal objective families; an external ruleset ignores them.</summary>
        public override void ReportItemCollected(string itemId) { }

        /// <summary>Mirror of the external clock (display only). Ignored unless Running; negative / NaN / infinite values are ignored.</summary>
        public void SetElapsed(double seconds)
        {
            if (!IsRunning || double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0) return;
            Elapsed = seconds;
        }

        /// <summary>Progress (clamped 0..1) and the HUD line. Accepted before the objective starts (intro text) and while Running.</summary>
        public void SetProgress(double progress, string text)
        {
            if (Status != ObjectiveStatus.NotStarted && Status != ObjectiveStatus.Running) return;
            if (!double.IsNaN(progress) && !double.IsInfinity(progress)) progress01 = Clamp01(progress);
            statusText = text ?? "";
        }

        /// <summary>Race-local bonus. Only while Running (a result can't gain a bonus afterwards). Multiplier below 1 counts as 1.</summary>
        public void SetBonus(bool earned, decimal multiplier)
        {
            if (!IsRunning) return;
            bonusEarned = earned;
            bonusMultiplier = multiplier < 1m ? 1m : multiplier;
        }

        /// <summary>Idempotent; only while Running.</summary>
        public void ReportSucceeded()
        {
            if (IsRunning) Succeed();
        }

        /// <summary>Idempotent; only while Running.</summary>
        public void ReportFailed(ObjectiveFailReason reason)
        {
            if (IsRunning) Fail(reason);
        }

        protected override void OnBegin()
        {
            if (failOnBegin) Fail(ObjectiveFailReason.None);
        }

        protected override void OnReset()
        {
            progress01 = 0;
            bonusEarned = false;
            bonusMultiplier = 1m;
        }

        /// <summary>The external ruleset owns the clock: this objective never presents a time limit of its own.</summary>
        protected override void FillProgress(ObjectiveProgress p)
        {
            p.HasTimeLimit = false;
            p.TimeRemaining = 0;
        }

        /// <summary>
        /// HCD ruling R2 (2026-11-15): how a confirmed Contract and the race bonus combine on this stage. Set by the provider
        /// (from its serialized setting) before the stage begins; RSM passes it to <see cref="DecidePayout"/>. Default
        /// <see cref="RaceBonusContractPolicy.Exclusive"/>. Configuration, so <see cref="ObjectiveEvaluatorBase.Reset"/> keeps it.
        /// </summary>
        public RaceBonusContractPolicy ContractPolicy { get; private set; } = RaceBonusContractPolicies.Default;

        /// <summary>
        /// Accepted only before the stage begins (NotStarted), so the rule can't change mid-race. The raw value is kept;
        /// <see cref="DecidePayout"/> treats any unapproved value as <see cref="RaceBonusContractPolicy.Exclusive"/>.
        /// </summary>
        public void SetContractPolicy(RaceBonusContractPolicy policy)
        {
            if (Status == ObjectiveStatus.NotStarted) ContractPolicy = policy;
        }

        /// <summary>
        /// The Contract / race-bonus rule (TNC-INTEG-003 ADR "Race bonus"; HCD ruling R2): which outcome and multiplier the ONE
        /// <c>RunSession.ResolveObjective</c> call receives for an external stage. The policy is an input (R2: a configurable
        /// current-design restriction, not hard-coded). Under <see cref="RaceBonusContractPolicy.Exclusive"/> (the only approved
        /// value; any other value falls back to it and sets <see cref="ExternalPayoutTerms.PolicyFellBack"/>):
        /// <list type="bullet">
        /// <item>A confirmed Contract (outcome Earned, Forfeited or Pending) keeps exactly its own terms; the race bonus is
        /// never added on top (never both).</item>
        /// <item>Otherwise, a successful stage with the bonus earned is paid as <see cref="ContractOutcome.Earned"/> x the
        /// ruleset multiplier (floor(base x multiplier) total, never base + bonusCash).</item>
        /// <item>Otherwise the given (non-confirmed) outcome and multiplier pass through unchanged, which pays the base.</item>
        /// </list>
        /// A failed stage never gets the bonus.
        /// </summary>
        public static ExternalPayoutTerms DecidePayout(RaceBonusContractPolicy policy, bool success, ContractOutcome contractOutcome,
                                                       decimal contractMultiplier, bool bonusEarned, decimal bonusMultiplier)
        {
            var applied = RaceBonusContractPolicies.Normalize(policy, out bool fellBack);
            // Only Exclusive exists today. A future approved policy (e.g. "Both") gets its own branch here with its approved formula.
            bool contractConfirmed = contractOutcome == ContractOutcome.Earned || contractOutcome == ContractOutcome.Forfeited
                                     || contractOutcome == ContractOutcome.Pending;
            if (!contractConfirmed && success && bonusEarned)
                return new ExternalPayoutTerms(ContractOutcome.Earned, bonusMultiplier < 1m ? 1m : bonusMultiplier, true, applied, fellBack);
            return new ExternalPayoutTerms(contractOutcome, contractMultiplier, false, applied, fellBack); // unchanged: exactly today's Contract terms
        }
    }

    /// <summary>
    /// TNC-INTEG-003, HCD ruling R2 (2026-11-15): how a confirmed Contract and the race-local bonus combine on an external stage.
    /// A configurable current-design restriction, not an architectural prohibition. Only HCD-approved values are listed:
    /// a stacking value ("Both") is added only together with an HCD-approved formula. Until then any other value falls back
    /// to <see cref="Exclusive"/> (see <see cref="RaceBonusContractPolicies.Normalize"/>).
    /// </summary>
    public enum RaceBonusContractPolicy
    {
        /// <summary>APPROVED for the current candidate (HCD R2): a confirmed Contract keeps its own terms and the race bonus is
        /// not paid; the two never stack. Default (value 0, so unset serialized data is Exclusive).</summary>
        Exclusive = 0,
    }

    /// <summary>Helpers for <see cref="RaceBonusContractPolicy"/> (pure, no UnityEngine; callers log the fallback warning).</summary>
    public static class RaceBonusContractPolicies
    {
        /// <summary>HCD R2 default.</summary>
        public const RaceBonusContractPolicy Default = RaceBonusContractPolicy.Exclusive;

        /// <summary>True only for values the HCD has approved (today: Exclusive).</summary>
        public static bool IsApproved(RaceBonusContractPolicy policy) => policy == RaceBonusContractPolicy.Exclusive;

        /// <summary>The policy actually applied: the value itself when approved, otherwise <see cref="Default"/> with
        /// <paramref name="fellBack"/> = true (the caller logs a warning).</summary>
        public static RaceBonusContractPolicy Normalize(RaceBonusContractPolicy policy, out bool fellBack)
        {
            fellBack = !IsApproved(policy);
            return fellBack ? Default : policy;
        }
    }

    /// <summary>What an external stage's single payout is resolved with (see <see cref="ExternalObjectiveEvaluator.DecidePayout"/>).</summary>
    public readonly struct ExternalPayoutTerms
    {
        public ExternalPayoutTerms(ContractOutcome outcome, decimal multiplier, bool raceBonusApplied)
            : this(outcome, multiplier, raceBonusApplied, RaceBonusContractPolicies.Default, false) { }

        public ExternalPayoutTerms(ContractOutcome outcome, decimal multiplier, bool raceBonusApplied,
                                   RaceBonusContractPolicy policyApplied, bool policyFellBack)
        {
            Outcome = outcome;
            Multiplier = multiplier;
            RaceBonusApplied = raceBonusApplied;
            PolicyApplied = policyApplied;
            PolicyFellBack = policyFellBack;
        }

        public ContractOutcome Outcome { get; }
        public decimal Multiplier { get; }
        /// <summary>True when the race bonus (not a Contract) is what makes this payout Earned.</summary>
        public bool RaceBonusApplied { get; }
        /// <summary>The Contract / race-bonus policy the decision actually used (after any fallback).</summary>
        public RaceBonusContractPolicy PolicyApplied { get; }
        /// <summary>True when the requested policy was not HCD-approved and Exclusive was used instead (caller warns).</summary>
        public bool PolicyFellBack { get; }
    }
}
