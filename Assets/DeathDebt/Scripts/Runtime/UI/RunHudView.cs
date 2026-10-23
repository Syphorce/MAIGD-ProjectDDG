using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeathDebt
{
    /// <summary>
    /// Wave label and time (top-center), picked-card chips (top-left), READY prompt, card menu, defeat and
    /// TRIAL COMPLETE panels (GDD v1.1 §6, §8). Pure presentation over <see cref="RunStateMachine"/> and
    /// <see cref="CardSelectionController"/>; static text, no pulsing or animation beyond show/hide.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class RunHudView : MonoBehaviour
    {
        public RunStateMachine run;
        public CardSelectionController cards;

        VisualElement wavePanel, upgradeRow, cardOverlay, cardRow, defeatOverlay, victoryOverlay;
        Label waveLabel, waveTime, readyPrompt, cardTitle, waveReached, finalHit, survived, victoryStats, victoryCards;

        void Start()
        {
            var root = GetComponent<UIDocument>().rootVisualElement;
            wavePanel = root.Q("wave-panel");
            waveLabel = root.Q<Label>("wave-label");
            waveTime = root.Q<Label>("wave-time");
            readyPrompt = root.Q<Label>("ready-prompt");
            upgradeRow = root.Q("upgrade-row");
            cardOverlay = root.Q("card-overlay");
            cardRow = root.Q("card-row");
            cardTitle = root.Q<Label>("card-title");
            defeatOverlay = root.Q("defeat-overlay");
            waveReached = root.Q<Label>("wave-reached");
            finalHit = root.Q<Label>("final-hit");
            survived = root.Q<Label>("survived");
            victoryOverlay = root.Q("victory-overlay");
            victoryStats = root.Q<Label>("victory-stats");
            victoryCards = root.Q<Label>("victory-cards");
            root.Q<Button>("retry-button").clicked += run.Retry;
            root.Q<Button>("replay-button").clicked += run.Retry;

            run.StateChanged += OnStateChanged;
            cards.OfferChanged += OnOfferChanged;
            cards.Chosen += OnChosen;
            cards.PicksReset += RefreshChips;
            OnStateChanged(run.State);
            OnOfferChanged(cards.CurrentOffer);
            RefreshChips();
        }

        void OnDestroy()
        {
            if (run != null) run.StateChanged -= OnStateChanged;
            if (cards != null)
            {
                cards.OfferChanged -= OnOfferChanged;
                cards.Chosen -= OnChosen;
                cards.PicksReset -= RefreshChips;
            }
        }

        void Update()
        {
            if (run.State == RunState.Wave && !run.IsPathMode) waveTime.text = $"{run.WaveRemaining:0.0}";
        }

        void OnStateChanged(RunState state)
        {
            // Normal path (G2): LoopHudView owns the objective, intermission and result screens; only the prompt stays here.
            bool legacy = !run.IsPathMode;
            readyPrompt.text = legacy ? "CLICK OR PRESS SPACE TO BEGIN WAVE 1" : "CLICK OR PRESS SPACE TO START THE RUN";
            Show(readyPrompt, state == RunState.Ready);
            Show(wavePanel, legacy && state == RunState.Wave); // the card menu names the cleared wave itself
            Show(defeatOverlay, legacy && state == RunState.Defeat);
            Show(victoryOverlay, legacy && state == RunState.Victory);

            var wave = run.CurrentWave;
            if (wave != null) waveLabel.text = $"WAVE {run.WaveIndex + 1} · {wave.label.ToUpperInvariant()}";
            waveTime.text = $"{run.WaveRemaining:0.0}";

            int total = run.WaveCount;
            if (state == RunState.Defeat)
            {
                waveReached.text = $"Reached wave {Mathf.Max(1, run.WaveIndex + 1)} of {total}";
                finalHit.text = !string.IsNullOrEmpty(run.FinalCause) ? $"Cause of death: {run.FinalCause}" : "Cause of death: —";
                survived.text = $"Survived {run.AttemptSeconds:0.0} s";
            }
            else if (state == RunState.Victory)
            {
                victoryStats.text = $"All {total} waves survived · {run.AttemptSeconds:0.0} s";
                victoryCards.text = $"Upgrades: {PickedSummary()}";
            }
        }

        void OnOfferChanged(IReadOnlyList<CardDefinition> offer)
        {
            cardRow.Clear();
            Show(cardOverlay, offer != null);
            if (offer == null) return;
            cardTitle.text = $"WAVE {run.WaveIndex + 1} CLEARED";
            for (int i = 0; i < offer.Count; i++)
            {
                int index = i;
                var card = offer[i];
                var button = new Button(() => cards.Choose(index)) { name = $"card-{i + 1}" };
                button.AddToClassList("card");
                button.Add(Text($"[{i + 1}]", "card-key"));
                button.Add(Text(card.displayName.ToUpperInvariant(), "card-name"));
                button.Add(Text(card.effectText, "card-effect"));
                int picked = cards.PickCount(card);
                if (card.maxPicks > 1) button.Add(Text($"Picked {picked}/{card.maxPicks}", "card-count"));
                cardRow.Add(button);
            }
        }

        void OnChosen(CardDefinition _) => RefreshChips();

        void RefreshChips()
        {
            upgradeRow.Clear();
            var counts = new Dictionary<CardDefinition, int>();
            var order = new List<CardDefinition>();
            foreach (var c in cards.Picked)
            {
                if (!counts.ContainsKey(c)) { counts[c] = 0; order.Add(c); }
                counts[c]++;
            }
            foreach (var c in order)
            {
                if (c.effect == CardEffect.SpareLife) continue; // held shields already show as diamonds
                upgradeRow.Add(Text(counts[c] > 1 ? $"{c.chipLabel} ×{counts[c]}" : c.chipLabel, "upgrade-chip"));
            }
        }

        string PickedSummary()
        {
            if (cards.Picked.Count == 0) return "—";
            var sb = new StringBuilder();
            foreach (var c in cards.Picked)
            {
                if (sb.Length > 0) sb.Append(", ");
                sb.Append(c.displayName);
            }
            return sb.ToString();
        }

        static Label Text(string text, string cls)
        {
            var l = new Label(text) { pickingMode = PickingMode.Ignore };
            l.AddToClassList(cls);
            return l;
        }

        static void Show(VisualElement e, bool on) => e.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
    }
}
