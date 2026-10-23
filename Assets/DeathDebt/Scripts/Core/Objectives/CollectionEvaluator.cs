using System.Collections.Generic;

namespace DeathDebt.Core.Objectives
{
    /// <summary>Collect requiredCount distinct items before the limit (GDD 5.2).</summary>
    public sealed class CollectionEvaluator : ObjectiveEvaluatorBase
    {
        private readonly HashSet<string> _collected = new HashSet<string>();

        public CollectionEvaluator(ObjectiveSpec spec) : base(spec) { }

        public override double Progress01
        {
            get
            {
                if (Status == ObjectiveStatus.Succeeded) return 1;
                return Clamp01((double)_collected.Count / Spec.requiredCount);
            }
        }

        protected override void FillProgress(ObjectiveProgress p)
        {
            p.Collected = _collected.Count;
            p.RequiredCount = Spec.requiredCount;
        }

        public override void Tick(double dt, ObjectiveFrame frame)
        {
            if (!IsRunning || !(dt > 0)) return;
            if (Elapsed + dt >= Spec.timeLimitSeconds)
            {
                Elapsed = Spec.timeLimitSeconds;
                Fail(ObjectiveFailReason.TimeExpired);
            }
            else
            {
                Elapsed += dt;
            }
        }

        public override void ReportItemCollected(string itemId)
        {
            // While Running, Elapsed < limit always holds, so the event counts (contract 5).
            if (!IsRunning || itemId == null) return;
            if (Spec.itemIds.Count > 0 && !Spec.itemIds.Contains(itemId)) return;
            _collected.Add(itemId);
            if (_collected.Count >= Spec.requiredCount) Succeed();
        }

        protected override void OnReset()
        {
            _collected.Clear();
        }
    }
}
