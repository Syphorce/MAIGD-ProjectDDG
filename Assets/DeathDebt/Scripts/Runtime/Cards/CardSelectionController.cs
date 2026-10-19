using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// Presents a three-card menu, applies the chosen temporary effect exactly once, and resets every effect on retry
    /// (GDD v1.1 §6.3, §6.1). Keys 1/2/3 or a click choose; input is ignored while the pause menu is open.
    /// </summary>
    public class CardSelectionController : MonoBehaviour
    {
        public List<CardDefinition> pool = new List<CardDefinition>();
        public InputRouter input;
        public PauseController pause;
        public RestartController restart;
        public FirstPersonPlayerMotor player;
        public HazardSpawner spawner;
        public PlayerHealthAndShield health;
        public MapUpgradeState mapUpgrades;
        [Min(1)] public int cardsPerMenu = 3;

        readonly Dictionary<CardDefinition, int> picks = new Dictionary<CardDefinition, int>();
        readonly List<CardDefinition> picked = new List<CardDefinition>();
        System.Random rng = new System.Random();

        public IReadOnlyList<CardDefinition> CurrentOffer { get; private set; }
        public bool IsOffering => CurrentOffer != null;
        /// <summary>Cards picked this attempt, in order.</summary>
        public IReadOnlyList<CardDefinition> Picked => picked;

        /// <summary>Offer opened (non-null) or closed (null).</summary>
        public event Action<IReadOnlyList<CardDefinition>> OfferChanged;
        public event Action<CardDefinition> Chosen;
        /// <summary>All picks and effects cleared (retry).</summary>
        public event Action PicksReset;

        public void SetSeed(int seed) => rng = new System.Random(seed);

        void OnEnable() { if (restart != null) restart.Restarted += ResetForAttempt; }
        void OnDisable() { if (restart != null) restart.Restarted -= ResetForAttempt; }

        public int PickCount(CardDefinition card) => picks.TryGetValue(card, out int n) ? n : 0;

        public bool IsEligible(CardDefinition card)
        {
            if (card.maxPicks > 0 && PickCount(card) >= card.maxPicks) return false;
            switch (card.effect)
            {
                case CardEffect.SpareLife: return health.ShieldCharges < health.maxShieldCharges;
                case CardEffect.HeadingTriangle: return !mapUpgrades.HeadingTriangle;
                default: return true;
            }
        }

        public void Present()
        {
            CurrentOffer = CardOfferer.Offer(pool, IsEligible, rng, cardsPerMenu);
            OfferChanged?.Invoke(CurrentOffer);
        }

        /// <summary>Applies the card at <paramref name="index"/> of the current offer. False if there is no such offer.</summary>
        public bool Choose(int index)
        {
            if (CurrentOffer == null || index < 0 || index >= CurrentOffer.Count) return false;
            var card = CurrentOffer[index];
            CurrentOffer = null; // closes the menu first, so a double click can't apply twice
            picks[card] = PickCount(card) + 1;
            picked.Add(card);
            Apply(card);
            OfferChanged?.Invoke(null);
            Chosen?.Invoke(card);
            return true;
        }

        void Update()
        {
            if (CurrentOffer == null || (pause != null && pause.IsPaused)) return;
            for (int i = 0; i < input.MenuCards.Length; i++)
                if (input.MenuCards[i].WasPressedThisFrame() && Choose(i)) return;
        }

        void Apply(CardDefinition card)
        {
            int n = PickCount(card);
            switch (card.effect)
            {
                case CardEffect.FleetFeet: player.speedMultiplier = 1f + card.amount * n; break;
                case CardEffect.SpareLife: health.AddShieldCharge(); break;
                case CardEffect.EarlyWarning: spawner.warningBonusSeconds = card.amount * n; break;
                case CardEffect.HeadingTriangle: mapUpgrades.UnlockHeadingTriangle(); break;
            }
        }

        public void ResetForAttempt()
        {
            picks.Clear();
            picked.Clear();
            player.speedMultiplier = 1f;
            spawner.warningBonusSeconds = 0f;
            if (CurrentOffer != null)
            {
                CurrentOffer = null;
                OfferChanged?.Invoke(null);
            }
            PicksReset?.Invoke();
        }
    }
}
