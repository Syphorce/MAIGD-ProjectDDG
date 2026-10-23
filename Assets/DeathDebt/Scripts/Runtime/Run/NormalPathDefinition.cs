using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// The reward chest on the normal path (GDD Rev 2 §5.4.1, HCD Oct 22): one physical chest that grants one free
    /// temporary run card, once per run. Placement is PROVISIONAL (mid-run, during a safe minigame intro).
    /// </summary>
    [System.Serializable]
    public class RewardChestSettings
    {
        [Tooltip("Authored per path: off for a new path (NormalPath_G2 has it on).")]
        public bool enabled;
        [Tooltip("Stable id of this chest (claim idempotency key per run).")]
        public string chestId = "chest_mid_run";
        [Tooltip("PROVISIONAL: the chest appears at the intro of this minigame (1-based) and stays until that minigame resolves.")]
        [Min(1)] public int minigameNumber = 3;
        [Tooltip("PROVISIONAL: arena floor position (X, Z) in meters; the arena centre is (0, 0).")]
        public Vector2 position = new Vector2(4f, 0f);
        [Tooltip("Interaction distance from the chest centre, meters.")]
        [Min(0.5f)] public float interactRadius = 1.75f;
        [Tooltip("PROVISIONAL: extra safe intro seconds while the chest is unclaimed. 0 keeps the HCD-accepted G2 pacing; the chest still stands through the safe intro and stays claimable during live play.")]
        [Min(0f)] public float extraIntroSeconds;
        [Tooltip("Cards this chest can grant. Empty = the run's card pool. Eligibility and stack caps always apply; Luck weights rarity.")]
        public List<CardDefinition> cardPool = new List<CardDefinition>();
    }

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
        [Tooltip("G3 reward chest (one free temporary card per run).")]
        public RewardChestSettings rewardChest = new RewardChestSettings();

        [Header("G4 final gauntlet (GDD §5.7)")]
        [Tooltip("The debt-zero finale: an authored level in the same arena (waves, hazards, caps, damage and objective are " +
                 "edited on that level, also in the Live Level Editor). Offered after a completed path when the profile has " +
                 "FinalUnlocked. None = no finale on this path.")]
        public DeathDebtLevelDefinition finale;
        [Tooltip("Finale intro countdown, seconds (nothing spawns, no timers).")]
        [Min(0f)] public float finaleIntroSeconds = 4f;
        [Tooltip("The ending played after a finale win (text cards, still, audio).")]
        public EndingSequence ending;

        /// <summary>Human-readable errors, or an empty string when the path can run.</summary>
        public string Validate()
        {
            var sb = new StringBuilder();
            if (balance == null) sb.AppendLine("No run balance assigned.");
            if (minigames.Count == 0) sb.AppendLine("No minigames.");
            if (finale != null)
            {
                string fp = finale.Validate();
                if (fp.Length > 0) sb.AppendLine($"Finale '{finale.displayName}':\n{fp}");
                if (ending == null) sb.AppendLine("Finale has no ending assigned.");
            }
            if (rewardChest != null && rewardChest.enabled)
            {
                if (string.IsNullOrEmpty(rewardChest.chestId)) sb.AppendLine("Reward chest has no id.");
                if (rewardChest.minigameNumber > minigames.Count) sb.AppendLine($"Reward chest minigame {rewardChest.minigameNumber} is past the last minigame.");
            }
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
