using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// G4 genuine-freedom ending (GDD §3.4 "Finale won", §5.7; Docs/UX/G4_UX_Spec.md §7–§10): player-advanced text cards
    /// over an authored still, a completion card with credits, then the Title with its "Completed" mark. All copy is
    /// PROVISIONAL pending HCD tone approval and is edited here, not in code.
    /// </summary>
    [CreateAssetMenu(fileName = "Ending", menuName = "Death Debt/Ending Sequence")]
    public class EndingSequence : ScriptableObject
    {
        [Serializable]
        public class Card
        {
            [Tooltip("HOST, CONTESTANT, or empty for narration.")]
            public string speaker = "";
            [TextArea(2, 4)] public string text = "";
            [Tooltip("Show the still's cold variant (dimmer door, colder luxury box) while this card is up.")]
            public bool cold;
        }

        public string displayName = "Freedom Ending (PROVISIONAL)";
        public List<Card> cards = new List<Card>();
        public string completionTitle = "YOU ARE FREE";
        public string completionSubtitle = "The Next Contestant - the show is over.";
        [TextArea(3, 8)] public string credits = "";
        [Tooltip("Shown on the Title once FinaleWon is saved.")]
        public string titleCompletedMark = "[COMPLETED] You escaped the show.";
        [Tooltip("A confirm is ignored for this long after each card appears (held-confirm hygiene, GDD §4.2.1).")]
        [Min(0f)] public float cardArmSeconds = 0.35f;
        [Tooltip("Optional music. None = the built-in procedural score (original, synthesized in code).")]
        public AudioClip music;
        [Range(0f, 1f)] public float musicVolume = 0.5f;
    }
}
