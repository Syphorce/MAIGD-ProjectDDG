using System;
using DeathDebt.Core.Health;

namespace DeathDebt.Core.MinigameContracts
{
    public class MinigameContractTracker
    {
        readonly MinigameContractDefinition def;
        MinigameContractResult cached;
        bool wasLive;

        public ContractPhase Phase { get; private set; }
        public int Count { get; private set; }

        public MinigameContractTracker(MinigameContractDefinition def)
        {
            this.def = def ?? throw new ArgumentNullException(nameof(def));
            Phase = ContractPhase.None;
        }

        public ContractOutcome CurrentOutcome
        {
            get
            {
                if (cached != null) return cached.Outcome;
                switch (Phase)
                {
                    case ContractPhase.Live: return ContractOutcome.Pending;
                    case ContractPhase.Declined: return ContractOutcome.Declined;
                    case ContractPhase.Offered:
                    case ContractPhase.Confirmed: return ContractOutcome.Pending;
                    default: return ContractOutcome.NotOffered;
                }
            }
        }

        public bool StillAchievable => Count <= def.Target;

        public bool Offer(string objectiveType, bool isFinale)
        {
            if (Phase != ContractPhase.None) return false;
            if (isFinale) return false;
            var excluded = def.ExcludedObjectiveTypes;
            if (excluded != null && objectiveType != null)
            {
                for (int i = 0; i < excluded.Length; i++)
                    if (string.Equals(excluded[i], objectiveType, StringComparison.Ordinal)) return false;
            }
            Phase = ContractPhase.Offered;
            return true;
        }

        public bool Confirm()
        {
            if (Phase != ContractPhase.Offered) return false;
            Phase = ContractPhase.Confirmed;
            return true;
        }

        public bool Decline()
        {
            if (Phase != ContractPhase.Offered) return false;
            Phase = ContractPhase.Declined;
            return true;
        }

        public void BeginLive()
        {
            if (Phase != ContractPhase.Confirmed) return;
            Phase = ContractPhase.Live;
            wasLive = true;
            Count = 0;
        }

        public void OnHitResult(HitResult r, HitSource source)
        {
            if (Phase != ContractPhase.Live) return;
            if (source == HitSource.Penalty) return;
            if (def.Metric == ContractMetric.HealthLossEvents)
            {
                if (r.outcome == HitOutcome.Applied && r.damageApplied > 0) Count++;
            }
            else if (def.Metric == ContractMetric.HitInstances)
            {
                if (r.outcome == HitOutcome.Applied || r.outcome == HitOutcome.AbsorbedByGuard) Count++;
            }
        }

        public MinigameContractResult Freeze(bool baseObjectiveSucceeded)
        {
            if (cached != null) return cached;

            ContractOutcome outcome;
            if (Phase == ContractPhase.Declined) outcome = ContractOutcome.Declined;
            else if (wasLive && Phase == ContractPhase.Live)
            {
                bool earned = baseObjectiveSucceeded && Count == def.Target;
                outcome = earned ? ContractOutcome.Earned : ContractOutcome.Forfeited;
            }
            else outcome = ContractOutcome.NotOffered;

            cached = new MinigameContractResult(outcome, Count, baseObjectiveSucceeded);
            Phase = ContractPhase.Frozen;
            return cached;
        }

        public void Reset()
        {
            Phase = ContractPhase.None;
            Count = 0;
            cached = null;
            wasLive = false;
        }
    }
}
