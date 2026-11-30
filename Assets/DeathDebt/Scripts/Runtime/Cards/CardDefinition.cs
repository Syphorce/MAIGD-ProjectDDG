using UnityEngine;

namespace DeathDebt
{
    public enum CardEffect
    {
        /// <summary>C01: + <see cref="CardDefinition.amount"/> movement speed fraction per pick.</summary>
        FleetFeet,
        /// <summary>C02 Guard (GDD Rev 2 §8.1): +1 charge that absorbs the next damaging hit (held charges capped by health).</summary>
        SpareLife,
        /// <summary>C04: + <see cref="CardDefinition.amount"/> seconds of warning on future hazards per pick.</summary>
        EarlyWarning,
        /// <summary>C05: player map dot becomes the Heading Triangle (shown from Gate E).</summary>
        HeadingTriangle,
        /// <summary>TNC-A7 (appended): + <see cref="CardDefinition.amount"/> (fraction) on the value of cash pickups, per pick.</summary>
        CashPickupBoost,
        /// <summary>TNC-A7 (appended): + amount (fraction) on the value of Treasure Dig chests awarded, per pick (odds unchanged).</summary>
        TreasureBoost,
        /// <summary>TNC-A7 (appended): + amount (fraction) on the Contract bonus part of a Contract payout, per pick.</summary>
        ContractBoost,
        /// <summary>TNC-A7 (appended, TEMP): + amount (fraction) on the human's jump height per pick (runtime clone of the movement profile).</summary>
        JumpHeight,
        /// <summary>TNC-A7 (appended, TEMP): + amount (fraction) on the human's slide boost and slide top speed per pick.</summary>
        SlideSpeed,
        /// <summary>TNC-A7 (appended, TEMP): + amount (fraction) on the human's run and sprint speed per pick.</summary>
        RunSpeed,
        /// <summary>TNC-A7 (appended, TEMP): + amount (fraction) on the human's Treasure Dig mining rate per pick.</summary>
        MiningSpeed,
        /// <summary>TNC-A7 (appended, TEMP): + amount (whole blocks) extra blocks removed per human dig action, per pick.</summary>
        MultiBlockMining,
    }

    /// <summary>One temporary upgrade card (GDD v1.1 §6.3). Effects last until retry; nothing persists between attempts.</summary>
    [CreateAssetMenu(fileName = "Card", menuName = "Death Debt/Card Definition")]
    public class CardDefinition : ScriptableObject
    {
        [Tooltip("Telemetry ID (C01, C02, C04, C05). C03 is reserved for Stack Reveal.")]
        public string id = "C01";
        public string displayName = "Fleet Feet";
        [TextArea] public string effectText = "+15% movement speed";
        [Tooltip("Short label for the picked-cards row.")]
        public string chipLabel = "FLEET";
        public CardEffect effect = CardEffect.FleetFeet;
        [Tooltip("Per-pick amount: speed fraction (0.15) or warning seconds (0.35). Unused by Spare Life / Heading Triangle.")]
        public float amount = 0.15f;
        [Tooltip("Times this card can be picked per attempt. 0 = no pick limit (Spare Life is limited by held charges).")]
        [Min(0)] public int maxPicks = 2;
        [Tooltip("Offered in every menu while still eligible (C05: guaranteed after Wave 1, re-offered if skipped).")]
        public bool alwaysOffer;

        [Header("Intermission BUY offer (G2, GDD Rev 2 §8.1)")]
        [Tooltip("Provisional G2 balance (not final): weight class for the two intermission offers; Luck favours rarer cards.")]
        public Core.Run.CardRarity rarity = Core.Run.CardRarity.Common;
        [Tooltip("Provisional G2 balance (not final): price in carried cash, whole dollars.")]
        [Min(1)] public long price = 6000;
    }
}
