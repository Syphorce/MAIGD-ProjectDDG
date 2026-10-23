using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// The authored normal path (GDD Rev 2 §5.3): a fixed sequence of minigames (level assets) played one after another,
    /// with an intermission between each pair, plus the run balance. Assigning one to <see cref="RunStateMachine.path"/>
    /// turns on the G2 integrated loop.
    /// </summary>
    [CreateAssetMenu(fileName = "NormalPath", menuName = "Death Debt/Normal Path")]
    public class NormalPathDefinition : ScriptableObject
    {
        public string displayName = "Normal Path";
        [Tooltip("Minigames in play order. Every objective type should appear at least once (GDD §5.3).")]
        public List<DeathDebtLevelDefinition> minigames = new List<DeathDebtLevelDefinition>();
        public RunBalanceSettings balance;

        /// <summary>Human-readable errors, or an empty string when the path can run.</summary>
        public string Validate()
        {
            var sb = new StringBuilder();
            if (balance == null) sb.AppendLine("No run balance assigned.");
            if (minigames.Count == 0) sb.AppendLine("No minigames.");
            for (int i = 0; i < minigames.Count; i++)
            {
                var m = minigames[i];
                if (m == null) { sb.AppendLine($"Minigame {i + 1} is missing."); continue; }
                string problems = m.Validate();
                if (problems.Length > 0) sb.AppendLine($"Minigame {i + 1} '{m.displayName}':\n{problems}");
            }
            return sb.ToString();
        }
    }
}
