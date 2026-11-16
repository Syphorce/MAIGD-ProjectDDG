using DeathDebt.Core.Economy;
using DeathDebt.Core.Run;
using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// Normal-path balance and pacing in one inspector-editable asset (GDD Rev 2 §8, §10.4: no tuning in UI handlers).
    /// APPROVED values are marked; everything else is provisional G2 balance for the HCD to review, not final.
    /// </summary>
    [CreateAssetMenu(fileName = "RunBalance", menuName = "Death Debt/Run Balance")]
    public class RunBalanceSettings : ScriptableObject
    {
        [Header("Economy (GDD §8.4)")]
        [Tooltip("Provisional: share of each payout applied to debt automatically (rounded down, capped at the debt).")]
        [Range(0f, 1f)] public float deductionRate = 0.05f;
        [Tooltip("Provisional: run Luck per whole dollar repaid (0.0001 = 1 Luck per $10,000, floored).")]
        [Min(0f)] public float luckPerDollarRepaid = 0.0001f;

        [Header("Objective penalty → Health (APPROVED, HCD G2 Decisions 1–2)")]
        [Tooltip("APPROVED 10%: zero-cash Health penalty as a share of max Health (rounded up, minimum 1, can kill, bypasses invulnerability).")]
        [Range(0f, 1f)] public float zeroCashPenaltyPercent = 0.10f;

        [Header("Guaranteed Heal (GDD §8.3)")]
        [Tooltip("Provisional: price, fixed at Run Start for the whole run.")]
        [Min(1)] public long healPrice = 5000;
        [Tooltip("Provisional: Health restored before Luck (clamped to max).")]
        [Min(1)] public int healBaseAmount = 25;
        [Tooltip("Provisional: extra Heal per point of effective Luck, as a fraction of the base amount.")]
        [Min(0f)] public float healLuckBonusPerLuck = 0.05f;

        [Header("Card offers (GDD §8.1–8.2)")]
        [Min(1)] public int offersPerIntermission = 2;
        [Tooltip("Provisional rarity weights.")]
        [Min(0f)] public float commonWeight = 70f, uncommonWeight = 25f, rareWeight = 5f;
        [Tooltip("Provisional: weight multiplier gained per Luck point: weight × (1 + bonus × Luck).")]
        [Min(0f)] public float uncommonLuckBonus = 0.15f, rareLuckBonus = 0.25f;

        [Header("Intermission shop (TNC-INTEG-003 F05, TEMP opt-in)")]
        [Tooltip("TEMP / provisional, not HCD-approved. Off (default) = the approved rule: ONE primary choice per intermission " +
                 "(BUY or REPAY or SAVE) and Continue needs that choice. On = several purchases (each offer once), any number of " +
                 "repayments, Heal once, any order, Continue always allowed. Turn on only in the integration candidate's own asset.")]
        public bool intermissionMultiPurchase = false;

        [Header("Pacing (seconds)")]
        [Tooltip("Minigame intro / prewarning: the objective is shown, nothing spawns, timers don't run.")]
        [Min(0f)] public float introSeconds = 3f;
        [Tooltip("Resolve banner before the intermission or run result (world frozen).")]
        [Min(0f)] public float resolveSeconds = 1.75f;
        [Tooltip("Input ignored after a modal screen opens, so a held or buffered key can't confirm anything (GDD §9.2).")]
        [Min(0f)] public float modalInputArmSeconds = 0.35f;
        [Tooltip("The run result can't be dismissed before this (GDD §9.2: no buffered skip).")]
        [Min(0f)] public float resultHoldSeconds = 0.75f;

        public EconomyConfig ToEconomyConfig()
        {
            var c = new EconomyConfig
            {
                DeductionRate = (decimal)deductionRate,
                LuckPerDollarRepaid = (decimal)luckPerDollarRepaid,
                Shortfall = ShortfallPolicy.TakeCashThenProportionalHealth, // APPROVED
            };
            c.Penalty.Percent = (decimal)zeroCashPenaltyPercent;
            return c;
        }

        public RunBalance ToRunBalance() => new RunBalance
        {
            HealPrice = healPrice,
            HealBaseAmount = healBaseAmount,
            HealLuckBonusPerLuck = healLuckBonusPerLuck,
            OffersPerIntermission = offersPerIntermission,
            IntermissionMultiPurchase = intermissionMultiPurchase,
            Rarity = new RarityTable
            {
                CommonWeight = commonWeight,
                UncommonWeight = uncommonWeight,
                RareWeight = rareWeight,
                UncommonLuckBonus = uncommonLuckBonus,
                RareLuckBonus = rareLuckBonus,
            },
        };
    }
}
