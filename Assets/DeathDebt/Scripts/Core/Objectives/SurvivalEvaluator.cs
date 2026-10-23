namespace DeathDebt.Core.Objectives
{
    /// <summary>Succeeds when elapsed reaches the limit while alive (GDD 5.2). Death is the only failure.</summary>
    public sealed class SurvivalEvaluator : ObjectiveEvaluatorBase
    {
        public SurvivalEvaluator(ObjectiveSpec spec) : base(spec) { }

        public override double Progress01
        {
            get
            {
                if (Status == ObjectiveStatus.Succeeded) return 1;
                return Clamp01(Elapsed / Spec.timeLimitSeconds);
            }
        }

        public override void Tick(double dt, ObjectiveFrame frame)
        {
            if (!IsRunning || !(dt > 0)) return;
            // Contract 5: deadline reached when elapsed >= limit. A tick reaching it succeeds before any later death report.
            if (Elapsed + dt >= Spec.timeLimitSeconds)
            {
                Elapsed = Spec.timeLimitSeconds;
                Succeed();
            }
            else
            {
                Elapsed += dt;
            }
        }

        protected override void OnReset() { }
    }
}
