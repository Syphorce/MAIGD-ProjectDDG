namespace DeathDebt.Core.Objectives
{
    /// <summary>Stay in the zone(s) for requiredSeconds before the limit (GDD 5.2).</summary>
    public sealed class AreaControlEvaluator : ObjectiveEvaluatorBase
    {
        private double _meter;

        public AreaControlEvaluator(ObjectiveSpec spec) : base(spec) { }

        public override double Progress01
        {
            get
            {
                if (Status == ObjectiveStatus.Succeeded) return 1;
                return Clamp01(_meter / Spec.requiredSeconds);
            }
        }

        protected override void FillProgress(ObjectiveProgress p)
        {
            p.ZoneSeconds = _meter;
            p.RequiredZoneSeconds = Spec.requiredSeconds;
        }

        public override void Tick(double dt, ObjectiveFrame frame)
        {
            if (!IsRunning || !(dt > 0)) return;
            bool inside = frame != null && frame.Occupies(Spec.zoneIds);
            // TEMP (not HCD-approved): Cumulative is the default; Continuous resets the meter when outside all zones.
            if (!inside && Spec.areaMode == AreaControlMode.Continuous) _meter = 0;

            if (inside)
            {
                double remaining = Spec.requiredSeconds - _meter;
                if (dt >= remaining)
                {
                    // Exact crossing moment inside the tick; counts if <= limit (contract 5).
                    double crossing = Elapsed + remaining;
                    if (crossing <= Spec.timeLimitSeconds)
                    {
                        _meter = Spec.requiredSeconds;
                        Elapsed = crossing;
                        Succeed();
                        return;
                    }
                }
            }

            if (Elapsed + dt >= Spec.timeLimitSeconds)
            {
                if (inside) _meter += Spec.timeLimitSeconds - Elapsed;
                Elapsed = Spec.timeLimitSeconds;
                Fail(ObjectiveFailReason.TimeExpired);
                return;
            }

            if (inside) _meter += dt;
            Elapsed += dt;
        }

        protected override void OnReset()
        {
            _meter = 0;
        }
    }
}
