using System;
using System.Collections.Generic;

namespace DeathDebt
{
    /// <summary>
    /// Builds one card menu (GDD v1.1 §6.3): distinct eligible cards only; <see cref="CardDefinition.alwaysOffer"/> cards
    /// first while eligible; the remaining slots are a seeded random draw. Pure, for deterministic tests.
    /// </summary>
    public static class CardOfferer
    {
        public static List<CardDefinition> Offer(IReadOnlyList<CardDefinition> pool, Func<CardDefinition, bool> isEligible,
                                                 Random rng, int count = 3)
        {
            var offer = new List<CardDefinition>(count);
            var rest = new List<CardDefinition>();
            foreach (var card in pool)
            {
                if (card == null || offer.Contains(card) || rest.Contains(card) || !isEligible(card)) continue;
                if (card.alwaysOffer && offer.Count < count) offer.Add(card);
                else rest.Add(card);
            }

            // Fisher–Yates over the remaining eligible cards.
            for (int i = rest.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                (rest[i], rest[j]) = (rest[j], rest[i]);
            }
            for (int i = 0; i < rest.Count && offer.Count < count; i++) offer.Add(rest[i]);

            // Present in a random order so the guaranteed card isn't always in slot 1.
            for (int i = offer.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                (offer[i], offer[j]) = (offer[j], offer[i]);
            }
            return offer;
        }
    }
}
