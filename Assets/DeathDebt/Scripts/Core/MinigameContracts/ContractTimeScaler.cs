using System.Collections.Generic;
using DeathDebt.Core.Objectives;

namespace DeathDebt.Core.MinigameContracts
{
    /// <summary>The outcome of planning a Game Clock reduction for one objective spec.</summary>
    public sealed class ContractTimeScale
    {
        public bool Eligible;
        /// <summary>Why the Contract cannot apply (empty when eligible).</summary>
        public string Reason = "";
        /// <summary>A scaled COPY of the spec, ready for ObjectiveFactory.Create. Null when not eligible. The input spec is never changed.</summary>
        public ObjectiveSpec Spec;
        public double OriginalClock;
        public double ScaledClock;
    }

    /// <summary>
    /// CC-05 Time Shaver (HCD decision 2026-11-07): reduces the OVERALL Game Clock by a factor, once, on a copy of the
    /// runtime spec. Component timers are never shortened. Not offered, and never applied, when a component's own
    /// limit exceeds the shortened clock (this includes a limit equal to the authored clock, which cannot be told apart from an inherited one), or when:
    /// the objective is a standalone Survival (its clock is the survive duration), has no overall clock, is invalid,
    /// or the shortened clock cannot fit the fixed time the objective still needs (zone seconds, a Survival component).
    /// Pure logic: no Unity types.
    /// </summary>
    public static class ContractTimeScaler
    {
        public static ContractTimeScale Plan(ObjectiveSpec spec, double factor)
        {
            if (spec == null) return No("no objective");
            if (double.IsNaN(factor) || double.IsInfinity(factor) || factor <= 0 || factor > 1) return No("factor must be in (0, 1]");
            var errors = spec.Validate();
            if (errors.Count > 0) return No("the authored objective is invalid: " + errors[0]);
            if (spec.type == ObjectiveType.Survival) return No("standalone Survival is excluded (its clock is the survive duration)");
            if (!(spec.timeLimitSeconds > 0)) return No("the objective has no overall Game Clock");

            var copy = Clone(spec);
            double original = spec.timeLimitSeconds;
            double scaled = original * factor;
            copy.timeLimitSeconds = scaled;

            if (spec.type == ObjectiveType.AreaControl && spec.requiredSeconds > scaled)
                return No($"needs {spec.requiredSeconds:0.#} s in the zone but the shortened clock is {scaled:0.#} s");

            if (spec.type == ObjectiveType.Combination)
            {
                double fixedMax = 0, fixedSum = 0;
                bool flexible = false; // a component with no fixed duration (Collection) still needs some time
                for (int i = 0; i < copy.children.Count; i++)
                {
                    var c = copy.children[i];
                    // H-05: component timers are never shortened. A component whose own limit is above the shortened clock cannot keep it
                    // (a child limit may never exceed its parent's, ObjectiveSpec.Validate), and a limit equal to the authored clock cannot be told
                    // apart from one inherited from it. Both cases decline the offer instead of silently clamping the component.
                    if (c.timeLimitSeconds > scaled)
                        return No($"a component timer ({c.timeLimitSeconds:0.#} s) would not fit under the shortened Game Clock ({scaled:0.#} s) and component timers must stay unchanged");
                    double need = c.type == ObjectiveType.Survival ? c.timeLimitSeconds
                                : c.type == ObjectiveType.AreaControl ? c.requiredSeconds : 0;
                    if (need == 0) flexible = true;
                    if (need > fixedMax) fixedMax = need;
                    fixedSum += need;
                }
                bool sequential = spec.order == CombinationOrder.Sequential;
                double required = sequential ? fixedSum : fixedMax;
                // Sequentially, fixed time that fills the whole clock leaves nothing for a flexible component.
                if (required > scaled || (sequential && flexible && required >= scaled))
                    return No($"the shortened clock ({scaled:0.#} s) cannot fit the fixed time its components still need ({required:0.#} s)");
            }

            var after = copy.Validate();
            if (after.Count > 0) return No("the shortened objective would be invalid: " + after[0]);
            return new ContractTimeScale { Eligible = true, Spec = copy, OriginalClock = original, ScaledClock = scaled };
        }

        static ContractTimeScale No(string reason) { return new ContractTimeScale { Eligible = false, Reason = reason }; }

        static ObjectiveSpec Clone(ObjectiveSpec s)
        {
            var c = new ObjectiveSpec
            {
                type = s.type, timeLimitSeconds = s.timeLimitSeconds, requiredCount = s.requiredCount,
                requiredSeconds = s.requiredSeconds, areaMode = s.areaMode, order = s.order,
                itemIds = new List<string>(s.itemIds), zoneIds = new List<string>(s.zoneIds),
                children = new List<ObjectiveSpec>(),
            };
            foreach (var child in s.children) c.children.Add(child == null ? null : Clone(child));
            return c;
        }
    }
}
