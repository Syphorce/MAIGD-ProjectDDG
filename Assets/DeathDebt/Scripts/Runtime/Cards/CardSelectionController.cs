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
        public PlayerHealth health;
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
        /// <summary>TNC-A7: a card whose effect this controller does not own was applied (card, total picks of it).</summary>
        public static event Action<CardDefinition, int> ExternalEffectApplied;

        public void SetSeed(int seed) => rng = new System.Random(seed);

        void OnEnable() { if (restart != null) restart.Restarted += ResetForAttempt; }
        void OnDisable() { if (restart != null) restart.Restarted -= ResetForAttempt; }

        public int PickCount(CardDefinition card) => picks.TryGetValue(card, out int n) ? n : 0;

        /// <summary>TNC-FINAL-001 (HCD D-F-06; opt-in, default false): card maxPicks is ignored (cash is the only purchase limit).
        /// Capability limits (Spare Life charges, the one-off heading triangle) still apply.</summary>
        public static bool IgnoreMaxPicks;

        /// <summary>
        /// TNC-FINAL-001 A02 (HCD §4 capability limits): an experiment owner of an external effect may say that one more pick would
        /// add nothing (e.g. a mining card at its verified technical capacity). Return a short player-facing reason, or null when the
        /// card can still apply. Never a purchase-count cap.
        /// </summary>
        public static Func<CardDefinition, int, string> ExternalCapacityReason;

        public bool IsEligible(CardDefinition card) => IneligibleReason(card) == null;

        /// <summary>
        /// Why <paramref name="card"/> can't be picked or bought right now (short, player-facing), or null when it can.
        /// The per-card <c>maxPicks</c> cap applies unless <see cref="IgnoreMaxPicks"/>; capability limits always apply.
        /// </summary>
        public string IneligibleReason(CardDefinition card)
        {
            if (card == null) return "NOT AVAILABLE";
            if (!IgnoreMaxPicks && card.maxPicks > 0 && PickCount(card) >= card.maxPicks) return $"AT ITS LIMIT ({card.maxPicks})";
            switch (card.effect)
            {
                case CardEffect.SpareLife: return health.GuardCharges < health.maxGuardCharges ? null : $"GUARDS FULL {health.GuardCharges}/{health.maxGuardCharges}";
                case CardEffect.HeadingTriangle: return !mapUpgrades.HeadingTriangle ? null : "ALREADY OWNED";
                case CardEffect.FleetFeet: case CardEffect.EarlyWarning: return null;
                default: return ExternalCapacityReason?.Invoke(card, PickCount(card));
            }
        }

        public void Present() => Present(null, null, cardsPerMenu);

        /// <summary>
        /// Level card event: an empty <paramref name="menuPool"/> falls back to <see cref="pool"/>; eligible
        /// <paramref name="guaranteed"/> cards are offered first, the rest of the slots are drawn from the pool.
        /// </summary>
        public void Present(IReadOnlyList<CardDefinition> menuPool, IReadOnlyList<CardDefinition> guaranteed, int count)
        {
            IReadOnlyList<CardDefinition> source = menuPool != null && menuPool.Count > 0 ? menuPool : pool;
            count = Mathf.Max(1, count);
            if (guaranteed == null || guaranteed.Count == 0)
                CurrentOffer = CardOfferer.Offer(source, IsEligible, rng, count);
            else
            {
                var offer = new List<CardDefinition>(count);
                foreach (var g in guaranteed)
                    if (g != null && offer.Count < count && !offer.Contains(g) && IsEligible(g)) offer.Add(g);
                var rest = new List<CardDefinition>();
                foreach (var c in source) if (!offer.Contains(c)) rest.Add(c);
                if (offer.Count < count) offer.AddRange(CardOfferer.Offer(rest, IsEligible, rng, count - offer.Count));
                CurrentOffer = offer;
            }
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

        /// <summary>
        /// G2 intermission offers (GDD Rev 2 §8.1–8.2): up to <paramref name="count"/> distinct eligible cards from
        /// <see cref="pool"/>, each draw weighted by its rarity under <paramref name="luck"/>. Opens no menu.
        /// </summary>
        public List<CardDefinition> DrawOffers(int count, Core.Run.RarityTable rarity, long luck) => DrawFrom(pool, count, rarity, luck);

        /// <summary>Same weighted, eligibility-filtered draw from another <paramref name="source"/> (G3 reward chest).</summary>
        public List<CardDefinition> DrawFrom(IReadOnlyList<CardDefinition> source, int count, Core.Run.RarityTable rarity, long luck) =>
            Core.Run.WeightedDraw.Distinct(source, c => IsEligible(c) ? rarity.Weight(c.rarity, luck) : 0, rng, count);

        /// <summary>A bought card (G2 BUY): applied and stacked exactly like a pick. False, with no change, if not eligible.</summary>
        public bool Grant(CardDefinition card)
        {
            if (card == null || !IsEligible(card)) return false;
            picks[card] = PickCount(card) + 1;
            picked.Add(card);
            Apply(card);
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
                case CardEffect.SpareLife: health.AddGuardCharge(); break;
                case CardEffect.EarlyWarning: spawner.warningBonusSeconds = card.amount * n; break;
                case CardEffect.HeadingTriangle: mapUpgrades.UnlockHeadingTriangle(); break;
                default: ExternalEffectApplied?.Invoke(card, n); break; // TNC-A7: economy cards are applied by their experiment owner
            }
        }

        /// <summary>Closes an open offer without choosing (e.g. the run ended during the menu). Picks are kept.</summary>
        public void CloseOffer()
        {
            if (CurrentOffer == null) return;
            CurrentOffer = null;
            OfferChanged?.Invoke(null);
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
