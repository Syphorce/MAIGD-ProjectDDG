using System;
using System.Collections.Generic;

namespace DeathDebt.Core.Objectives
{
    public static class ObjectiveFactory
    {
        /// <summary>Builds the evaluator for a spec. Throws ArgumentException when the spec is invalid.</summary>
        public static IObjectiveEvaluator Create(ObjectiveSpec spec)
        {
            if (spec == null) throw new ArgumentNullException("spec");
            List<string> errors = spec.Validate();
            if (errors.Count > 0)
                throw new ArgumentException("Invalid ObjectiveSpec: " + string.Join("; ", errors.ToArray()));
            return Build(spec);
        }

        private static ObjectiveEvaluatorBase Build(ObjectiveSpec spec)
        {
            switch (spec.type)
            {
                case ObjectiveType.Survival: return new SurvivalEvaluator(spec);
                case ObjectiveType.Collection: return new CollectionEvaluator(spec);
                case ObjectiveType.AreaControl: return new AreaControlEvaluator(spec);
                default:
                    var kids = new List<ObjectiveEvaluatorBase>();
                    for (int i = 0; i < spec.children.Count; i++) kids.Add(Build(spec.children[i]));
                    return new CombinationEvaluator(spec, kids);
            }
        }
    }
}
