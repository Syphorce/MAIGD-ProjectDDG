using System;
using System.Collections.Generic;

namespace DeathDebt
{
    /// <summary>One card menu, shown after the wave at the same position in the level (never after the last wave).</summary>
    [Serializable]
    public class CardEvent
    {
        public string eventId = "";
        [UnityEngine.Tooltip("Disabled events skip the menu; the next wave starts at once.")]
        public bool enabled = true;
        [UnityEngine.Tooltip("Cards that may be offered. Empty = the game's default pool.")]
        public List<CardDefinition> pool = new List<CardDefinition>();
        [UnityEngine.Min(1)] public int cardsPerMenu = 3;
        [UnityEngine.Tooltip("Offered first while eligible.")]
        public List<CardDefinition> guaranteed = new List<CardDefinition>();
    }

    [Serializable]
    public class PowerUpSequence
    {
        public List<CardEvent> events = new List<CardEvent>();

        /// <summary>The event after enabled-wave <paramref name="waveIndex"/>, or null for the default menu.</summary>
        public CardEvent EventAfter(int waveIndex) =>
            waveIndex >= 0 && waveIndex < events.Count ? events[waveIndex] : null;
    }
}
