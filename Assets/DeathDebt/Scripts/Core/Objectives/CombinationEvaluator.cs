using System.Collections.Generic;

namespace DeathDebt.Core.Objectives
{
    /// <summary>
    /// TEMP (not HCD-approved): every child must succeed; any child failure fails the parent at once (ChildFailed).
    /// Simultaneous begins all children together; Sequential begins the next child when the previous succeeds.
    /// When the parent resolves, the remaining children are frozen (never ticked or fed events again).
    /// </summary>
    public sealed class CombinationEvaluator : ObjectiveEvaluatorBase
    {
        private readonly List<ObjectiveEvaluatorBase> _children = new List<ObjectiveEvaluatorBase>();
        private int _current; // Sequential only

        public CombinationEvaluator(ObjectiveSpec spec, List<ObjectiveEvaluatorBase> children) : base(spec)
        {
            _children.AddRange(children);
        }

        public IReadOnlyList<IObjectiveEvaluator> Children
        {
            get { return _children; }
        }

        public override double Progress01
        {
            get
            {
                if (Status == ObjectiveStatus.Succeeded) return 1;
                double sum = 0;
                for (int i = 0; i < _children.Count; i++) sum += _children[i].Progress01;
                return Clamp01(sum / _children.Count);
            }
        }

        protected override void FillProgress(ObjectiveProgress p)
        {
            for (int i = 0; i < _children.Count; i++) p.Children.Add(_children[i].Progress);
        }

        protected override void OnBegin()
        {
            if (Spec.order == CombinationOrder.Simultaneous)
            {
                for (int i = 0; i < _children.Count; i++) _children[i].Begin();
            }
            else
            {
                _current = 0;
                _children[0].Begin();
            }
        }

        public override void Tick(double dt, ObjectiveFrame frame)
        {
            if (!IsRunning || !(dt > 0)) return;
            bool hasLimit = Spec.timeLimitSeconds > 0;
            bool reachesLimit = hasLimit && Elapsed + dt >= Spec.timeLimitSeconds;
            double step = reachesLimit ? Spec.timeLimitSeconds - Elapsed : dt;

            double used = 0;
            if (Spec.order == CombinationOrder.Simultaneous)
            {
                for (int i = 0; i < _children.Count; i++)
                {
                    var c = _children[i];
                    if (c.Status != ObjectiveStatus.Running) continue;
                    double before = c.Elapsed;
                    c.Tick(step, frame);
                    double consumed = c.Elapsed - before;
                    if (consumed > used) used = consumed;
                    if (c.Status == ObjectiveStatus.Failed) break;
                }
            }
            else
            {
                // Time left over when a child succeeds mid-tick carries into the next child.
                double left = step;
                while (left > 0 && _current < _children.Count)
                {
                    var c = _children[_current];
                    if (c.Status != ObjectiveStatus.Running) break;
                    double before = c.Elapsed;
                    c.Tick(left, frame);
                    left -= c.Elapsed - before;
                    if (c.Status == ObjectiveStatus.Succeeded && _current + 1 < _children.Count)
                    {
                        _current++;
                        _children[_current].Begin();
                    }
                    else break;
                }
                used = step - left;
            }

            if (Sync()) { Elapsed += used; return; }
            if (reachesLimit)
            {
                Elapsed = Spec.timeLimitSeconds;
                Fail(ObjectiveFailReason.TimeExpired);
                return;
            }
            Elapsed += dt;
        }

        public override void ReportItemCollected(string itemId)
        {
            if (!IsRunning) return;
            if (Spec.order == CombinationOrder.Simultaneous)
            {
                for (int i = 0; i < _children.Count; i++) _children[i].ReportItemCollected(itemId);
            }
            else
            {
                _children[_current].ReportItemCollected(itemId);
            }
            Sync();
        }

        /// <summary>Applies child results to the parent. Returns true when the parent is now resolved.</summary>
        private bool Sync()
        {
            bool allDone = true;
            for (int i = 0; i < _children.Count; i++)
            {
                if (_children[i].Status == ObjectiveStatus.Failed)
                {
                    Fail(ObjectiveFailReason.ChildFailed);
                    return true;
                }
                if (_children[i].Status != ObjectiveStatus.Succeeded) allDone = false;
            }
            if (allDone)
            {
                Succeed();
                return true;
            }
            if (Spec.order == CombinationOrder.Sequential
                && _children[_current].Status == ObjectiveStatus.Succeeded
                && _current + 1 < _children.Count)
            {
                _current++;
                _children[_current].Begin();
            }
            return false;
        }

        protected override void OnReset()
        {
            _current = 0;
            for (int i = 0; i < _children.Count; i++) _children[i].Reset();
        }
    }
}
