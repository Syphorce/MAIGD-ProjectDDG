using System.Collections.Generic;
using DeathDebt.Core.Objectives;

namespace DeathDebt
{
    /// <summary>Maps the authored objective block to the pure-C# <see cref="ObjectiveSpec"/> evaluated by Core (G1).</summary>
    public partial class DeathDebtLevelDefinition
    {
        /// <summary>Payout and failure penalty as Core terms (G2 normal path).</summary>
        public Core.Run.MinigameTerms ToMinigameTerms() => new Core.Run.MinigameTerms
        {
            Name = displayName,
            Payout = economy.payout,
            Penalty = objective.type == ObjectiveType.Survival ? Core.Run.PenaltyKind.None : economy.penalty,
            FinancialPenalty = economy.financialPenalty,
            HealthPenalty = economy.healthPenalty,
        };

        /// <summary>
        /// The objective as Core data. Time limit 0 resolves to the enabled waves' total (level) or the Combination's limit
        /// (component); marker labels resolve to the selected markers' IDs.
        /// </summary>
        public ObjectiveSpec ToObjectiveSpec()
        {
            var o = objective;
            double limit = o.timeLimitSeconds > 0f ? o.timeLimitSeconds : TotalWaveSeconds();
            var spec = Leaf(o.type, limit, o.requiredCount, o.requiredSeconds, o.areaMode, o.markerLabels);
            if (o.type != ObjectiveType.Combination) return spec;
            spec.order = o.order;
            foreach (var c in o.components)
            {
                if (c == null) continue;
                double childLimit = c.timeLimitSeconds > 0f ? c.timeLimitSeconds : limit;
                spec.children.Add(Leaf(c.type, childLimit, c.requiredCount, c.requiredSeconds, c.areaMode, c.markerLabels));
            }
            return spec;
        }

        ObjectiveSpec Leaf(ObjectiveType type, double limit, int requiredCount, float requiredSeconds, AreaControlMode mode, List<string> labels)
        {
            var s = new ObjectiveSpec { type = type, timeLimitSeconds = limit, requiredCount = requiredCount, requiredSeconds = requiredSeconds, areaMode = mode };
            if (type == ObjectiveType.Collection)
                foreach (var m in MarkersFor(ObjectiveMarkerKind.CollectItem, labels)) s.itemIds.Add(m.markerId);
            else if (type == ObjectiveType.AreaControl)
                foreach (var m in MarkersFor(ObjectiveMarkerKind.ControlZone, labels)) s.zoneIds.Add(m.markerId);
            return s;
        }

        IEnumerable<string> ObjectiveSpecErrors()
        {
            foreach (var e in ToObjectiveSpec().Validate()) yield return "Objective: " + e;
        }
    }
}
