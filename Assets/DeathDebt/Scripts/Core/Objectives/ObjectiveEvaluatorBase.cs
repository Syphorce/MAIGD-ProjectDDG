namespace DeathDebt.Core.Objectives
{
    /// <summary>Shared state and the resolution rules every evaluator follows.</summary>
    public abstract class ObjectiveEvaluatorBase : IObjectiveEvaluator
    {
        protected readonly ObjectiveSpec Spec;

        public ObjectiveStatus Status { get; protected set; }
        public ObjectiveFailReason FailReason { get; protected set; }
        public double Elapsed { get; protected set; }
        public abstract double Progress01 { get; }

        protected ObjectiveEvaluatorBase(ObjectiveSpec spec)
        {
            Spec = spec;
        }

        public ObjectiveProgress Progress
        {
            get
            {
                var p = new ObjectiveProgress
                {
                    Type = Spec.type,
                    Status = Status,
                    Progress01 = Progress01,
                    HasTimeLimit = Spec.timeLimitSeconds > 0,
                };
                if (p.HasTimeLimit)
                {
                    double left = Spec.timeLimitSeconds - Elapsed;
                    p.TimeRemaining = left > 0 ? left : 0;
                }
                FillProgress(p);
                return p;
            }
        }

        protected virtual void FillProgress(ObjectiveProgress p) { }

        protected bool IsRunning { get { return Status == ObjectiveStatus.Running; } }

        public void Begin()
        {
            if (Status != ObjectiveStatus.NotStarted) return;
            Status = ObjectiveStatus.Running;
            OnBegin();
        }

        protected virtual void OnBegin() { }

        public abstract void Tick(double dt, ObjectiveFrame frame);

        public virtual void ReportItemCollected(string itemId) { }

        public virtual void ReportPlayerDied()
        {
            if (IsRunning) Fail(ObjectiveFailReason.PlayerDied);
        }

        public void Reset()
        {
            Status = ObjectiveStatus.NotStarted;
            FailReason = ObjectiveFailReason.None;
            Elapsed = 0;
            OnReset();
        }

        protected abstract void OnReset();

        protected void Succeed()
        {
            Status = ObjectiveStatus.Succeeded;
        }

        protected void Fail(ObjectiveFailReason reason)
        {
            Status = ObjectiveStatus.Failed;
            FailReason = reason;
        }

        protected static double Clamp01(double v)
        {
            return v < 0 ? 0 : (v > 1 ? 1 : v);
        }
    }
}
