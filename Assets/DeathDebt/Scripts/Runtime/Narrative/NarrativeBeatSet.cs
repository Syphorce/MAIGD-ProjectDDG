using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt
{
    /// <summary>The §3.4 trigger a beat answers (GDD Rev 2 §3.4, NC-F4). Finale won is the <see cref="EndingView"/>, not a beat.</summary>
    public enum NarrativeTrigger
    {
        FirstLaunch, RunStart, FirstPayout, FirstIntermission, ObjectiveFailed, RunDeath, NormalVictory, DebtZero, FinaleOffer, FinaleLost
    }

    /// <summary>Which face the Host shows (GDD §3.2.2, D02): Public = warm, on camera; Private = cold, off camera.</summary>
    public enum HostFace { Narration, Public, Private }

    /// <summary>
    /// Narrative beat content (GDD §3.4): one entry per trigger, each a few player-advanced text cards. Text is editable data;
    /// <c>{tokens}</c> are filled from the actual game state by <see cref="NarrativeDirector"/> (amounts are never authored).
    /// <para>Line text is CREATIVE DIRECTOR DECISION REQUIRED unless approved (§3.2.2: "No line is approved"). Every line in the
    /// shipped asset is DRAFT / [PLACEHOLDER] until the HCD approves it; <see cref="Beat.reviewStatus"/> records that.</para>
    /// </summary>
    [CreateAssetMenu(menuName = "Death Debt/Narrative Beat Set", fileName = "NarrativeBeats")]
    public class NarrativeBeatSet : ScriptableObject
    {
        [Serializable]
        public class Card
        {
            public string speaker = "";
            [TextArea(2, 6)] public string text = "";
        }

        [Serializable]
        public class Beat
        {
            [Tooltip("Stable authoring key; also the profile's narrative-seen flag.")]
            public string id = "";
            public NarrativeTrigger trigger;
            public HostFace face;
            [Tooltip("Shown once per profile (first launch / first payout / first intermission / debt $0). Off = every occurrence.")]
            public bool oncePerProfile;
            [Tooltip("DRAFT - HCD approval required, or APPROVED <date> when the HCD approves the text.")]
            public string reviewStatus = "DRAFT - HCD approval required";
            public List<Card> cards = new List<Card>();
        }

        [Tooltip("Seconds each card ignores confirms after it opens, so a held or buffered confirm can't skip it (as the ending).")]
        [Min(0f)] public float cardArmSeconds = 0.35f;
        public List<Beat> beats = new List<Beat>();

        public Beat For(NarrativeTrigger t)
        {
            foreach (var b in beats) if (b != null && b.trigger == t && b.cards.Count > 0) return b;
            return null;
        }
    }
}
