using DeathDebt.Core.MinigameContracts;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeathDebt
{
    /// <summary>
    /// TNC-INTEG-003 F04 (VS24-10, VS24-11): small upper-left Contract tracker. Reads the host every frame (single source of
    /// truth: the Core tracker inside <see cref="MinigameContractHost"/>); holds no Contract state of its own beyond a short
    /// expansion timer (<see cref="ContractTrackerModel"/>). Shown in Live (Wave) and on the Resolve banner, under the
    /// money panel in the same 400 px <c>top-left</c> column, so it never overlaps the health/money block, the top-centre
    /// objective panel, the top-right map or the lower prompts/captions. Opt-in (TEMP): when on, the old counter line inside
    /// the objective panel is hidden so the player sees one Contract display, not two.
    /// Also: while the Contract offer holds the Intro (host waitForDecision), the Intro countdown shows "--" instead of a
    /// frozen number.
    /// </summary>
    public partial class LoopHudView
    {
        [Tooltip("TNC-INTEG-003 F04 TEMP opt-in (default off = approved layout: Contract line inside the objective panel). On = small upper-left Contract tracker under the money panel; the objective-panel Contract line is then hidden.")]
        public bool contractTrackerEnabled = false;
        [Tooltip("TEMP provisional: seconds the tracker stays expanded (one explanatory line) after Accepted / On target / Failed / Completed.")]
        [Min(0f)] public float contractTrackerExpandSeconds = (float)ContractTrackerModel.DefaultExpandSeconds;

        VisualElement contractTrackerRoot;
        Label contractTrackerHead, contractTrackerState, contractTrackerProgress, contractTrackerDetail;
        ContractTrackerModel contractTrackerModel;

        /// <summary>The objective-panel counter line is replaced by the tracker (one user-facing Contract display).</summary>
        bool ContractTrackerReplacesCounter => contractTrackerEnabled && contractTrackerRoot != null;

        /// <summary>Builds the tracker inside the top-left column, directly under the money panel. Called once from Start.</summary>
        void BuildContractTracker(VisualElement root)
        {
            contractTrackerModel = new ContractTrackerModel(contractTrackerExpandSeconds);
            contractTrackerRoot = new VisualElement { name = "contract-tracker", pickingMode = PickingMode.Ignore };
            var s = contractTrackerRoot.style;
            s.display = DisplayStyle.None;
            s.width = 400; // same column width as health-panel / money-panel (reference 1920x1080)
            s.marginTop = 8;
            s.paddingLeft = 10; s.paddingRight = 10; s.paddingTop = 6; s.paddingBottom = 6;
            s.backgroundColor = new Color(14f / 255f, 14f / 255f, 18f / 255f, 0.8f); // A-10 dark backing, same as money-panel
            s.borderLeftWidth = 3;
            s.borderLeftColor = new Color(1f, 0.85f, 0.25f);

            contractTrackerHead = TrackerLabel(18, true, new Color(0.92f, 0.92f, 0.92f));
            contractTrackerState = TrackerLabel(22, true, new Color(1f, 0.85f, 0.25f));
            contractTrackerProgress = TrackerLabel(18, false, new Color(0.84f, 0.84f, 0.87f));
            contractTrackerDetail = TrackerLabel(18, false, new Color(0.92f, 0.92f, 0.92f));
            contractTrackerDetail.style.whiteSpace = WhiteSpace.Normal;
            contractTrackerDetail.style.marginTop = 4;
            contractTrackerDetail.style.display = DisplayStyle.None;
            contractTrackerRoot.Add(contractTrackerHead);
            contractTrackerRoot.Add(contractTrackerState);
            contractTrackerRoot.Add(contractTrackerProgress);
            contractTrackerRoot.Add(contractTrackerDetail);

            var column = root.Q("top-left");
            if (column != null)
            {
                int i = moneyPanel != null ? column.IndexOf(moneyPanel) : -1;
                column.Insert(i >= 0 ? i + 1 : column.childCount, contractTrackerRoot);
            }
            else
            {
                // Fallback (no top-left column in this UXML): absolute, below where the health + money block ends.
                s.position = Position.Absolute;
                s.left = 28; s.top = 300;
                root.Add(contractTrackerRoot);
            }
        }

        static Label TrackerLabel(int size, bool bold, Color color)
        {
            var l = new Label { pickingMode = PickingMode.Ignore };
            l.style.fontSize = size;
            l.style.color = color;
            if (bold) l.style.unityFontStyleAndWeight = FontStyle.Bold;
            return l;
        }

        /// <summary>Per-frame refresh (called at the end of Update). Cheap: text is set only while visible.</summary>
        void RefreshContractTracker()
        {
            var host = run != null ? run.contractHost : null;

            // Intro held by an undecided offer: no frozen countdown digit (waitForDecision only).
            if (introCountdown != null && run != null && run.State == RunState.Intro && run.ContractOfferHolding) introCountdown.text = "--";

            if (contractTrackerRoot == null || contractTrackerModel == null) return;
            bool context = contractTrackerEnabled && host != null && run.IsPathMode
                           && (run.State == RunState.Wave || run.State == RunState.Resolve);
            var state = context ? host.TrackerState : ContractTrackerState.Hidden;
            double now = Time.unscaledTimeAsDouble; // Resolve runs at timeScale 0
            contractTrackerModel.Observe(state, now);

            if (state == ContractTrackerState.Hidden || host.Current == null)
            {
                contractTrackerRoot.style.display = DisplayStyle.None;
                return;
            }
            var c = host.Current;
            contractTrackerRoot.style.display = DisplayStyle.Flex;
            contractTrackerHead.text = $"CONTRACT · {c.Title}";
            contractTrackerState.text = ContractTrackerRules.Wording(state);
            contractTrackerState.style.color = TrackerColour(state); // colour is redundant: the word carries the state
            contractTrackerProgress.text = ContractTrackerRules.ProgressText(state, c.Definition.Metric, host.Count, c.Definition.Target);
            bool expanded = contractTrackerModel.IsExpanded(now);
            contractTrackerDetail.text = expanded ? ContractTrackerRules.DetailFor(contractTrackerModel.LastEvent) : "";
            contractTrackerDetail.style.display = expanded ? DisplayStyle.Flex : DisplayStyle.None;
        }

        static Color TrackerColour(ContractTrackerState s)
        {
            switch (s)
            {
                case ContractTrackerState.OnTarget: return new Color(0.55f, 0.9f, 0.55f);
                case ContractTrackerState.Failed: return new Color(1f, 0.47f, 0.43f);
                case ContractTrackerState.Earned: return new Color(1f, 0.85f, 0.25f);
                default: return new Color(0.92f, 0.92f, 0.92f);
            }
        }
    }
}
