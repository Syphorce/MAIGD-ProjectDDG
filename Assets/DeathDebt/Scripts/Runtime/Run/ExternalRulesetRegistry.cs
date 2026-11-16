using System.Collections.Generic;
using DeathDebt.Core.Objectives;
using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// TNC-INTEG-003 (E1). A scene component that decides a level's outcome for <see cref="RunStateMachine"/> when the level's
    /// <see cref="DeathDebtLevelDefinition.externalRulesetId"/> matches <see cref="RulesetId"/> (e.g. the CourseKit race driver).
    /// </summary>
    public interface IExternalRulesetProvider
    {
        string RulesetId { get; }
        /// <summary>Called by RSM at EnterIntroFor for a level whose externalRulesetId matches. Return the evaluator RSM will tick.</summary>
        ExternalObjectiveEvaluator CreateEvaluator(RunStateMachine run, DeathDebtLevelDefinition level, ObjectiveSpec spec);
    }

    /// <summary>
    /// TNC-INTEG-003 (E1). Process-wide lookup of external ruleset providers by id. The last registration wins for an id;
    /// unregistering a provider that is no longer the registered one does nothing. A destroyed Unity provider counts as missing.
    /// </summary>
    public static class ExternalRulesetRegistry
    {
        static readonly Dictionary<string, IExternalRulesetProvider> providers = new Dictionary<string, IExternalRulesetProvider>();

        /// <summary>Number of registered ids (QA).</summary>
        public static int Count => providers.Count;

        public static void Register(IExternalRulesetProvider p)
        {
            if (IsGone(p)) return;
            string id = p.RulesetId;
            if (string.IsNullOrEmpty(id))
            {
                Debug.LogWarning("[ExternalRulesetRegistry] A provider with an empty ruleset id was not registered.");
                return;
            }
            providers[id] = p;
        }

        public static void Unregister(IExternalRulesetProvider p)
        {
            if (ReferenceEquals(p, null)) return;
            List<string> remove = null;
            foreach (var kv in providers)
                if (ReferenceEquals(kv.Value, p)) (remove ??= new List<string>()).Add(kv.Key);
            if (remove != null) foreach (var k in remove) providers.Remove(k);
        }

        public static bool TryGet(string rulesetId, out IExternalRulesetProvider p)
        {
            p = null;
            if (string.IsNullOrEmpty(rulesetId)) return false;
            if (!providers.TryGetValue(rulesetId, out var found)) return false;
            if (IsGone(found))
            {
                providers.Remove(rulesetId);
                return false;
            }
            p = found;
            return true;
        }

        /// <summary>Removes every provider (tests; also runs at play-mode start when domain reload is off).</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Clear() => providers.Clear();

        // A destroyed MonoBehaviour is not a C# null but compares equal to null through UnityEngine.Object.
        static bool IsGone(IExternalRulesetProvider p) => ReferenceEquals(p, null) || p is Object o && o == null;
    }
}
