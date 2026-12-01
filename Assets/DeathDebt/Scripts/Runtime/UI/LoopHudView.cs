using System.Collections.Generic;
using DeathDebt.Core.MinigameContracts;
using System.Globalization;
using DeathDebt.Core.Economy;
using DeathDebt.Core.Objectives;
using DeathDebt.Core.Run;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeathDebt
{
    /// <summary>
    /// Normal-path HUD (G2; Docs/UX/G2_UX_Spec.md copy deck): objective panel, cash/debt/Luck, minigame intro, resolve
    /// banner, intermission (receipt, two offers, REPAY / SAVE, separate Heal, acknowledgments) and Run Result; G4 adds the
    /// final gauntlet (intro, HUD header, resolve), the finale offer on the Run Result (ENTER NOW / NOT YET), the finale-failed
    /// result and the debt-zero unlock lines (Docs/UX/G4_UX_Spec.md; copy PROVISIONAL).
    /// Pure presentation over <see cref="RunStateMachine"/>: buttons only send requests; balances change only through the
    /// economy. Hidden entirely on the legacy wave loop.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public partial class LoopHudView : MonoBehaviour
    {
        public RunStateMachine run;
        public PlayerHealth health;
        public CardSelectionController cards;
        public ObjectiveWorld world;
        [Tooltip("TEMP: objective time at or below this shows LOW TIME.")]
        [Min(0f)] public float lowTimeSeconds = 10f;

        VisualElement objectivePanel, progressFill, objectiveSub, moneyPanel, introPanel, resolvePanel;
        VisualElement intermission, offerRow, repayRow, resultOverlay, resultStats, resultLedger;
        Label objectiveTitle, objectiveText, objectiveTime, progressText, cashValue, debtValue, luckValue, unsavedTag;
        // G3 gamepad / keyboard focus: set once the modal's buttons are armed (they are disabled before that).
        bool intermissionFocusPending, resultFocusPending;
        Label contractCounter;
        Label introTitle, introText, introTerms, introCountdown, resolveTitle, resolveDetail;
        Label intermissionTitle, receiptResult, receiptPayout, receiptDeduction, receiptCash, receiptDebt, receiptHealth, receiptLuck;
        Label choiceHint, healNote, feedback, resultTitle, resultSubtitle, resultHint;
        Button repayHalf, repayAll, saveButton, healButton, continueButton, newRun;
        // G4 finale offer (built in code inside the result panel)
        VisualElement finaleOffer;
        Label offerHeading, offerHost, offerNote, offerDeclined;
        Button finaleEnter, finaleLater;
        bool offerFocusPending;
        readonly List<Button> offerButtons = new List<Button>();

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        void Start()
        {
            var root = GetComponent<UIDocument>().rootVisualElement;
            objectivePanel = root.Q("objective-panel");
            objectiveTitle = root.Q<Label>("objective-title");
            objectiveText = root.Q<Label>("objective-text");
            objectiveTime = root.Q<Label>("objective-time");
            progressFill = root.Q("objective-progress-fill");
            progressText = root.Q<Label>("objective-progress-text");
            objectiveSub = root.Q("objective-sub");
            // Contract counter: its own bold line under the objective, shown only while an accepted Contract is running.
            contractCounter = new Label { pickingMode = PickingMode.Ignore };
            contractCounter.style.fontSize = 22;
            contractCounter.style.unityFontStyleAndWeight = FontStyle.Bold;
            contractCounter.style.color = new Color(1f, 0.85f, 0.25f);
            contractCounter.style.marginTop = 6;
            contractCounter.style.display = DisplayStyle.None;
            objectivePanel.Add(contractCounter);
            moneyPanel = root.Q("money-panel");
            cashValue = root.Q<Label>("cash-value");
            debtValue = root.Q<Label>("debt-value");
            luckValue = root.Q<Label>("luck-value");
            unsavedTag = root.Q<Label>("unsaved-tag");
            resultLedger = root.Q("result-ledger");
            introPanel = root.Q("intro-panel");
            introTitle = root.Q<Label>("intro-title");
            introText = root.Q<Label>("intro-text");
            introTerms = root.Q<Label>("intro-terms");
            introCountdown = root.Q<Label>("intro-countdown");
            resolvePanel = root.Q("resolve-panel");
            resolveTitle = root.Q<Label>("resolve-title");
            resolveDetail = root.Q<Label>("resolve-detail");
            intermission = root.Q("intermission-overlay");
            intermissionTitle = root.Q<Label>("intermission-title");
            receiptResult = root.Q<Label>("receipt-result");
            receiptPayout = root.Q<Label>("receipt-payout");
            receiptDeduction = root.Q<Label>("receipt-deduction");
            receiptCash = root.Q<Label>("receipt-cash");
            receiptDebt = root.Q<Label>("receipt-debt");
            receiptHealth = root.Q<Label>("receipt-health");
            receiptLuck = root.Q<Label>("receipt-luck");
            choiceHint = root.Q<Label>("choice-hint");
            offerRow = root.Q("offer-row");
            repayRow = root.Q("repay-row");
            repayHalf = root.Q<Button>("repay-half");
            repayAll = root.Q<Button>("repay-all");
            saveButton = root.Q<Button>("save-button");
            healButton = root.Q<Button>("heal-button");
            healNote = root.Q<Label>("heal-note");
            feedback = root.Q<Label>("intermission-feedback");
            continueButton = root.Q<Button>("continue-button");
            resultOverlay = root.Q("result-overlay");
            resultTitle = root.Q<Label>("result-title");
            resultSubtitle = root.Q<Label>("result-subtitle");
            resultStats = root.Q("result-stats");
            resultHint = root.Q<Label>("result-hint");
            newRun = root.Q<Button>("result-new-run");

            repayHalf.clicked += () => run.Repay(IntermissionAction.RepayHalf);
            repayAll.clicked += () => run.Repay(IntermissionAction.RepayAll);
            saveButton.clicked += () => run.SaveCash();
            healButton.clicked += () => run.BuyHeal();
            continueButton.clicked += () => run.ContinueRun();
            newRun.clicked += () => { if (run.IsShowingResults && run.ResultDismissable && !run.FinaleOffered) run.Retry(); };
            BuildFinaleOffer();
            BuildContractTracker(root); // TNC-INTEG-003 F04 (LoopHudView.ContractTracker.cs)

            // Back (Escape / East-B) inside the intermission moves focus to Continue (G3_UX_Spec §9.1); never leaves.
            intermission.RegisterCallback<NavigationCancelEvent>(_ => { if (continueButton.enabledInHierarchy) continueButton.Focus(); });
            RegisterShopPointerFocus(); // TNC-POLISH-005 L-27: pointer movement selects (multi-purchase shop only; LoopHudView.Intermission.cs)

            if (run.contractHost != null) run.contractHost.Changed += OnContractChanged;
            run.StateChanged += OnStateChanged;
            run.IntermissionChanged += RefreshIntermission;
            run.CommitStatusChanged += OnCommitStatusChanged;
            run.FinaleChanged += OnFinaleChanged;
            run.UiOwnsSubmit = UiOwnsSubmit;
            BriefingStart(root); // TNC-INTEG-003 F05 objective review overlay + key (LoopHudView.Briefing.cs)
            OnStateChanged(run.State);
        }

        void OnDestroy()
        {
            BriefingDestroy(); // TNC-INTEG-003 F05
            if (run == null) return;
            if (run.contractHost != null) run.contractHost.Changed -= OnContractChanged;
            run.StateChanged -= OnStateChanged;
            run.IntermissionChanged -= RefreshIntermission;
            run.CommitStatusChanged -= OnCommitStatusChanged;
            run.FinaleChanged -= OnFinaleChanged;
            if (run.UiOwnsSubmit == (System.Func<bool>)UiOwnsSubmit) run.UiOwnsSubmit = null;
        }

        // Contract offer / confirmation / progress changed: refresh whichever panel shows it.
        void OnContractChanged()
        {
            if (run.State == RunState.Intro) FillIntro();
            else if (run.State == RunState.Resolve) FillResolve();
        }

        void OnCommitStatusChanged()
        {
            if (run.State != RunState.Resolve) return;
            Show(resolvePanel, run.IsPathMode && ResolvePanelShown(run.State, run.Session));
            FillResolve();
        }

        /// <summary>
        /// A03 D-UI4-01: the banking Resolve after the final shop has no objective result of its own (Race 3's was shown before
        /// the shop), so the panel stays hidden there unless a failed save needs its retry message.
        /// </summary>
        public static bool ResolvePanelShown(RunState state, RunSession s)
        {
            if (state != RunState.Resolve) return false;
            if (s == null) return true;
            // A successful bank sets Finale = Offered at once (RunSession.CommitVictory), so only a finale that has started or ended
            // (Intro/Live/Won/Failed) has a result of its own here; Offered/Declined/None do not (QA-IT1: the frame came from Offered).
            bool finaleResult = s.InFinale || s.Finale == FinaleStage.Won || s.Finale == FinaleStage.Failed;
            return !s.FinalShopDone || finaleResult || s.HasPendingCommit;
        }

        /// <summary>
        /// Enter both submits the focused button (UI Toolkit) and is the intermission's Continue key. When another enabled
        /// button has focus, the button owns the press, so one press never does two things.
        /// </summary>
        bool UiOwnsSubmit()
        {
            var focused = GetComponent<UIDocument>().rootVisualElement.panel?.focusController?.focusedElement as Button;
            return focused != null && focused != continueButton && focused.enabledInHierarchy && IsDisplayed(focused);
        }

        static bool IsDisplayed(VisualElement e)
        {
            for (var v = e; v != null; v = v.parent)
                if (v.resolvedStyle.display == DisplayStyle.None) return false;
            return true;
        }

        void OnStateChanged(RunState s)
        {
            bool on = run.IsPathMode;
            Show(moneyPanel, on && s != RunState.Ending);
            Show(objectivePanel, on && s == RunState.Wave);
            Show(introPanel, on && s == RunState.Intro);
            Show(resolvePanel, on && ResolvePanelShown(s, run.Session));
            Show(intermission, on && s == RunState.Intermission);
            Show(resultOverlay, on && run.IsShowingResults);
            if (!on) return;
            intermissionFocusPending = s == RunState.Intermission;
            resultFocusPending = run.IsShowingResults;
            offerFocusPending = run.FinaleOffered;
            if (s != RunState.Intermission && !run.IsShowingResults) BlurIfFocusedInside(intermission, resultOverlay);
            if (s == RunState.Intro) FillIntro();
            else if (s == RunState.Resolve) FillResolve();
            else if (s == RunState.Intermission) RefreshIntermission();
            else if (run.IsShowingResults) FillResult();
            RefreshMoney();
        }

        // A hidden button must not keep focus (gamepad South / Enter would still submit it during play).
        void BlurIfFocusedInside(params VisualElement[] containers)
        {
            var focused = GetComponent<UIDocument>().rootVisualElement.panel?.focusController?.focusedElement as VisualElement;
            if (focused == null) return;
            foreach (var c in containers)
                if (c != null && (c == focused || c.Contains(focused))) { focused.Blur(); return; }
        }

        void Update()
        {
            BriefingUpdate(); // TNC-INTEG-003 F05 review toggle (closes itself outside live play)
            if (!run.IsPathMode) return;
            RefreshMoney();
            switch (run.State)
            {
                case RunState.Intro:
                    introCountdown.text = Mathf.Max(1, Mathf.CeilToInt(run.IntroRemaining)).ToString(Inv);
                    break;
                case RunState.Wave:
                    RefreshObjective();
                    break;
                case RunState.Resolve:
                    if (run.Session != null && run.Session.HasPendingCommit) FillResolve();
                    break;
                case RunState.Intermission:
                    RefreshArming();
                    break;
                case RunState.Defeat:
                case RunState.Victory:
                case RunState.FinaleResult:
                    bool offered = run.FinaleOffered;
                    Show(finaleOffer, offered || run.Session != null && run.Session.Finale == FinaleStage.Declined && run.State == RunState.Victory);
                    Show(newRun, !offered);
                    finaleEnter.SetEnabled(offered && run.ResultDismissable);
                    finaleLater.SetEnabled(offered && run.ResultDismissable);
                    if (offered)
                    {
                        offerNote.text = OfferNote();
                        resultHint.text = run.ResultDismissable ? "[Arrows / D-pad] Choose  [Enter / A] Confirm" : "(wait)";
                        if (offerFocusPending && run.ResultDismissable)
                        {
                            offerFocusPending = false;
                            resultFocusPending = false;
                            finaleLater.Focus(); // the safe choice is the default (G4_UX_Spec G4-A4)
                        }
                        break;
                    }
                    newRun.SetEnabled(run.ResultDismissable);
                    bool front = MetaFlowView.FrontEndActive;
                    resultHint.text = front
                        ? (run.ResultDismissable ? "[Enter / A] Continue" : "Continue (wait)")
                        : (run.ResultDismissable ? "[R] New run" : "[R] New run (wait)");
                    if (resultFocusPending && run.ResultDismissable)
                    {
                        resultFocusPending = false;
                        newRun.Focus();
                    }
                    break;
            }
            RefreshContractTracker(); // TNC-INTEG-003 F04 (LoopHudView.ContractTracker.cs)
        }

        // ---------------- live ----------------

        void RefreshMoney()
        {
            var s = run.Session;
            long cash = s != null ? s.CarriedCash : 0;
            long debt = run.Economy != null ? run.Economy.Debt : Core.Profile.ProfileData.StartingDebt;
            cashValue.text = $"CASH {Money(cash)} · AT RISK";
            debtValue.text = $"DEBT {Money(debt)}";
            luckValue.text = s != null
                ? $"LUCK {s.EffectiveLuck} (perm {s.PermanentLuck} + run {s.EffectiveLuck - s.PermanentLuck})"
                : "LUCK 0";
            Show(unsavedTag, s != null && s.HasPendingCommit);
        }

        /// <summary>
        /// TNC-NPC-003 (opt-in seam): an experiment scene may title the intro itself (e.g. "LEVEL 2 / 2"). Null (default, every
        /// production scene) or a null return = the header below, unchanged.
        /// </summary>
        public static System.Func<RunStateMachine, string> HeaderOverride;

        /// <summary>
        /// TNC-NPC-004 (opt-in seam): an experiment scene with individual objectives may brief the minigame itself. Null (default,
        /// every production scene) or a null return = the authored briefing / generated text, unchanged.
        /// </summary>
        public static System.Func<RunStateMachine, DeathDebtLevelDefinition, string> IntroTextOverride;

        /// <summary>
        /// TNC-NPC-004 (opt-in seam): the objective panel's two lines {headline, progress} for an individual objective (e.g.
        /// "3 / 5 collected (yours)"). Null (default, every production scene) or a null return = the lines below, unchanged.
        /// </summary>
        public static System.Func<RunStateMachine, ObjectiveProgress, string[]> ObjectiveLinesOverride;

        string Header() => HeaderOverride?.Invoke(run) ?? (run.InFinale ? "FINAL GAUNTLET"
            : $"MINIGAME {run.MinigameIndex + 1} / {run.MinigameCount} · {StageTypeName(run.CurrentMinigame)}"); // TNC-INTEG-003: race shows TIMED RACE

        void FillIntro()
        {
            var m = run.CurrentMinigame;
            var t = m.ToMinigameTerms();
            introTitle.text = Header();
            if (run.InFinale)
            {
                introText.text = !string.IsNullOrWhiteSpace(m.economy.briefing) ? m.economy.briefing
                    : "No cards. No cash. No second chances. Outlast every hazard.";
                introTerms.text = $"You enter at HP {health.Current} / {health.Max} · Your banked money is safe";
                return;
            }
            introText.text = IntroTextOverride?.Invoke(run, m)
                ?? (!string.IsNullOrWhiteSpace(m.economy.briefing) ? m.economy.briefing : BriefingIntroText(m)); // F05: full Combination instruction
            string fail = t.Penalty == PenaltyKind.Financial ? $"Failure: -{Money(t.FinancialPenalty)}"
                : t.Penalty == PenaltyKind.Health ? $"Failure: -{t.HealthPenalty} HP"
                : "Stay alive to collect";
            long pays = run.Session != null ? run.Session.ScaledEarning(t.Payout) : t.Payout; // TNC-NPC-004: x1 outside the experiment
            introTerms.text = $"Pays {Money(pays)} · {fail}";
            string offer = run.contractHost != null ? run.contractHost.OfferText(Money, pays) : "";
            if (offer.Length > 0) introTerms.text += "\n" + "\n" + offer;
        }

        string IntroText(DeathDebtLevelDefinition m)
        {
            var spec = m.ToObjectiveSpec();
            switch (spec.type)
            {
                case ObjectiveType.Collection: return $"Collect all {spec.requiredCount} items before time runs out.";
                case ObjectiveType.AreaControl: return $"Stand in the marked zone for {spec.requiredSeconds:0.0} s in total. Progress is kept when you step out.";
                case ObjectiveType.Combination: return "Complete every task before time runs out. If one fails, the game fails.";
                default: return "Stay alive until the timer runs out.";
            }
        }

        void RefreshObjective()
        {
            var o = run.Objective;
            if (o == null) return;
            var p = o.Progress;
            objectiveTitle.text = Header();
            objectiveTime.text = p.HasTimeLimit ? p.TimeRemaining.ToString("0.0", Inv) : "--";
            objectivePanel.EnableInClassList("objective-panel--low-time", p.HasTimeLimit && p.TimeRemaining <= lowTimeSeconds);
            progressFill.style.width = Length.Percent((float)p.Progress01 * 100f);
            objectiveSub.Clear();
            var linesOverride = ObjectiveLinesOverride?.Invoke(run, p);
            if (linesOverride != null && linesOverride.Length >= 2) { objectiveText.text = linesOverride[0]; progressText.text = linesOverride[1]; }
            else if (!FillExternalObjectiveText(o)) // TNC-INTEG-003: an external ruleset (race) shows its own status line, never a Survival line
            switch (p.Type)
            {
                case ObjectiveType.Collection:
                    objectiveText.text = $"COLLECT all {p.RequiredCount} items";
                    progressText.text = $"{p.Collected} / {p.RequiredCount} collected";
                    break;
                case ObjectiveType.AreaControl:
                    objectiveText.text = world.InAnyZone ? "HOLD THE ZONE · [IN] counting" : "HOLD THE ZONE · [OUT] progress kept";
                    progressText.text = $"{p.ZoneSeconds.ToString("0.0", Inv)} / {p.RequiredZoneSeconds.ToString("0.0", Inv)} s in zone";
                    break;
                case ObjectiveType.Combination:
                    int done = 0;
                    foreach (var c in p.Children)
                    {
                        if (c.Status == ObjectiveStatus.Succeeded) done++;
                        var line = new Label(BriefingSubLine(p.Children.IndexOf(c), c)) { pickingMode = PickingMode.Ignore }; // F05: + component limit
                        line.AddToClassList("objective-sub-line");
                        objectiveSub.Add(line);
                    }
                    objectiveText.text = BriefingHeadline(); // F05: IN ORDER / ALL AT ONCE + review hint
                    progressText.text = $"{done} / {p.Children.Count} tasks done";
                    break;
                default:
                    double elapsed = o.Elapsed, limit = o.Elapsed + p.TimeRemaining;
                    objectiveText.text = "SURVIVE until the timer ends";
                    progressText.text = $"{elapsed.ToString("0.0", Inv)} / {limit.ToString("0.0", Inv)} s survived";
                    break;
            }
            string contractLine = run.contractHost != null ? run.contractHost.LiveText() : "";
            contractCounter.text = contractLine;
            contractCounter.style.display = contractLine.Length > 0 && !ContractTrackerReplacesCounter ? DisplayStyle.Flex : DisplayStyle.None; // F04: one Contract display when the tracker is on
        }

        static string SubLine(ObjectiveProgress c)
        {
            string what;
            switch (c.Type)
            {
                case ObjectiveType.Collection: what = $"Collect {c.Collected} / {c.RequiredCount}"; break;
                case ObjectiveType.AreaControl: what = $"Hold zone {c.ZoneSeconds.ToString("0.0", Inv)} / {c.RequiredZoneSeconds.ToString("0.0", Inv)} s"; break;
                default: what = $"Survive {c.TimeRemaining.ToString("0.0", Inv)} s"; break;
            }
            switch (c.Status)
            {
                case ObjectiveStatus.Succeeded: return "[OK] " + what;
                case ObjectiveStatus.Failed: return $"[X] {TypeName(c.Type)} failed";
                case ObjectiveStatus.NotStarted: return "[--] LOCKED · " + what;
                default: return "[  ] " + what;
            }
        }

        // ---------------- resolve ----------------

        void FillResolve()
        {
            var r = run.Session.LastResolution;
            if (r == null) return;
            resolvePanel.EnableInClassList("resolve-panel--success", r.Success);
            resolvePanel.EnableInClassList("resolve-panel--fail", !r.Success);
            var s = run.Session;
            if (s.Finale == FinaleStage.Won || s.Finale == FinaleStage.Failed || s.Pending == PendingCommit.Finale)
            {
                bool won = s.Finale == FinaleStage.Won || s.Pending == PendingCommit.Finale;
                resolvePanel.EnableInClassList("resolve-panel--success", won);
                resolvePanel.EnableInClassList("resolve-panel--fail", !won);
                resolveTitle.text = won ? "GAUNTLET CLEARED" : "GAUNTLET FAILED";
                resolveDetail.text = s.HasPendingCommit
                    ? $"SAVING...\n[!] PROGRESS NOT SAVED - retrying ({run.CommitRetryCount} tries, next in {Mathf.CeilToInt(run.CommitRetryRemaining)} s).\nDon't quit."
                    : won ? "The show is over. Nobody has done this before." : "Your Health is gone. The door stays shut.";
                return;
            }
            resolveTitle.text = r.Success ? "OBJECTIVE COMPLETE" : "OBJECTIVE FAILED";
            if (s.HasPendingCommit)
            {
                string what = s.Pending == PendingCommit.Payout ? $"Payout {Money(s.FrozenGross)}{(r.ContractOutcome == ContractOutcome.Earned ? " (Contract bonus included)" : "")}" : "Banking your carried cash";
                resolveDetail.text = $"{what} - SAVING...\n[!] PROGRESS NOT SAVED - retrying ({run.CommitRetryCount} tries, next in {Mathf.CeilToInt(run.CommitRetryRemaining)} s).\nNothing is lost while the game stays open. Don't quit.";
                return;
            }
            string why = r.Success ? "" : FailureReason();
            resolveDetail.text = r.Success ? SuccessDetail(r) : (why.Length > 0 ? "WHY: " + why + "\n" : "") + (r.ContractOutcome == ContractOutcome.Forfeited ? "Contract forfeited with the objective\n" : "") + PenaltyDetail(r, "\n");
        }

        /// <summary>Plain-language reason the objective failed, from the evaluator's own fail reason and progress.</summary>
        string FailureReason()
        {
            var o = run.Objective;
            if (o == null) return "";
            var p = o.Progress;
            string reason = o.FailReason == ObjectiveFailReason.PlayerDied ? "You were defeated"
                : o.FailReason == ObjectiveFailReason.TimeExpired ? "Time ran out" : "";
            if (p.Type == ObjectiveType.Combination)
            {
                var failed = new List<string>();
                foreach (var c in p.Children) if (c.Status == ObjectiveStatus.Failed) failed.Add(ChildFailText(c));
                if (failed.Count > 0) return "a task failed (all tasks must succeed) - " + string.Join("; ", failed);
                return reason.Length > 0 ? reason : "a task failed";
            }
            string detail = ProgressDetail(p);
            return reason.Length == 0 ? detail : detail.Length > 0 ? reason + " - " + detail : reason;
        }

        static string ChildFailText(ObjectiveProgress c)
        {
            string d = ProgressDetail(c);
            return TypeName(c.Type).ToLowerInvariant() + (d.Length > 0 ? " (" + d + ")" : "") + (c.HasTimeLimit && c.TimeRemaining <= 0 ? " ran out of time" : " failed");
        }

        static string ProgressDetail(ObjectiveProgress p)
        {
            switch (p.Type)
            {
                case ObjectiveType.Collection: return $"{p.Collected} / {p.RequiredCount} collected";
                case ObjectiveType.AreaControl: return $"{p.ZoneSeconds.ToString("0.0", Inv)} / {p.RequiredZoneSeconds.ToString("0.0", Inv)} s in zone";
                default: return "";
            }
        }

        string SuccessDetail(ObjectiveResolution r)
        {
            string house = r.Deduction > 0 ? $"The House took {Money(r.Deduction)} toward your debt" : "Debt is cleared - all of it is yours";
            string unlocked = r.Deduction > 0 && run.Session.Debt <= 0 ? "\nDEBT PAID IN FULL - FINAL GAUNTLET UNLOCKED" : "";
            string contract = run.IsRaceBonusResolution(r) ? RaceBonusLine(r) // TNC-INTEG-003: sphere bonus, not a Contract
                : r.ContractOutcome == ContractOutcome.Earned ? (r.ContractBonus > 0 ? $"CONTRACT COMPLETE - bonus +{Money(r.ContractBonus)} (total {Money(r.Payout)})\n" : "CONTRACT COMPLETE - no bonus, this payout was $0\n")
                : r.ContractOutcome == ContractOutcome.Forfeited ? "Contract forfeited - normal payout\n" : "";
            return $"{contract}Payout {Money(r.Payout)}\n{house}\n+{Money(r.CashToCarried)} to your cash{unlocked}";
        }

        static string PenaltyDetail(ObjectiveResolution r, string sep)
        {
            int hp = r.HealthPenalty != null ? r.HealthPenalty.Damage : 0;
            if (r.PenaltyKind == PenaltyKind.Health) return $"Penalty: -{hp} HP";
            if (r.PenaltyKind != PenaltyKind.Financial) return "No penalty";
            if (hp == 0) return $"Penalty: -{Money(r.CashTaken)} cash";
            if (r.CashTaken == 0) return $"No cash to cover {Money(r.PenaltyAssessed)} - lost {hp} HP";
            return $"Couldn't cover {Money(r.PenaltyAssessed)} - paid {Money(r.CashTaken)}, lost {hp} HP";
        }

        // ---------------- intermission ----------------

        void RefreshIntermission()
        {
            if (run.State != RunState.Intermission || run.Session == null) return;
            var s = run.Session;
            var r = s.LastResolution;
            var m = run.CurrentMinigame;
            intermissionTitle.text = s.IsLastMinigame && s.IntermissionBeforeVictory
                ? "FINAL SHOP · POWER UP FOR THE FINAL GAUNTLET" // TNC-FINAL-001 D-F-05
                : $"INTERMISSION {s.Index + 1} / {s.MinigameCount - (s.IntermissionBeforeVictory ? 0 : 1)} · THE SHOW IS PAUSED";
            receiptResult.text = $"MINIGAME {s.Index + 1} · {TypeName(m.objective.type)} · {(r != null && r.Success ? "COMPLETE" : "FAILED")}";
            if (r != null && r.Success)
            {
                receiptPayout.text = ReceiptPayoutText(r); // F05: base vs Contract/race bonus
                receiptDeduction.text = r.Deduction > 0 ? $"Debt payment (automatic) -{Money(r.Deduction)} [PAID]" : "Debt payment (automatic) $0 · debt cleared";
            }
            else
            {
                receiptPayout.text = "Payout $0 (objective failed)";
                int hp = r?.HealthPenalty != null ? r.HealthPenalty.Damage : 0;
                receiptDeduction.text = r == null ? "" : r.PenaltyKind == PenaltyKind.Health ? $"Penalty -{hp} HP"
                    : hp > 0 && r.CashTaken > 0 ? $"Penalty -{Money(r.CashTaken)} cash, -{hp} HP"
                    : hp > 0 ? $"Penalty -{hp} HP"
                    : $"Penalty -{Money(r.CashTaken)} cash";
            }
            receiptCash.text = $"Cash {Money(s.CarriedCash)} · AT RISK";
            receiptDebt.text = $"Debt {Money(s.Debt)}";
            receiptHealth.text = $"HP {health.Current} / {health.Max}";
            receiptLuck.text = $"Luck {s.EffectiveLuck}";
            if (run.IntermissionMultiPurchase) { RefreshShopMulti(); return; } // F05 TEMP opt-in (LoopHudView.Intermission.cs)

            bool chosen = s.Choice != PrimaryChoice.None;
            bool debtCleared = s.Debt <= 0;
            // Re-place focus after this refresh when the choice changed or an offer button is rebuilt under the focus.
            var fe = GetComponent<UIDocument>().rootVisualElement.panel?.focusController?.focusedElement as VisualElement;
            string focusedOffer = fe != null && offerRow.Contains(fe) ? fe.name : null;
            if (chosen && fe != healButton && fe != continueButton) intermissionFocusPending = true;
            bool three = RunStateMachine.ThreeOfferKeyLayout; // TNC-FINAL-001 (D-A7-07): [1][2][3] cards, [4] half, [5] all, [6] save
            string kHalf = three ? "[4]" : "[3]", kAll = three ? "[5]" : "[4]", kSave = three ? "[6]" : "[5]";
            choiceHint.text = chosen
                ? $"Choice made: {ChoiceSummary()}. Heal [H] is still open. [Enter] to continue."
                : debtCleared ? (three ? "Choose ONE: buy a card [1] [2] [3] or save [6]. Debt is cleared. Heal [H] is separate."
                                       : "Choose ONE: buy a card [1] [2] or save [5]. Debt is cleared. Heal [H] is separate.")
                : (three ? "Choose ONE: buy a card [1] [2] [3], repay debt [4] [5], or save [6]. Heal [H] is separate."
                         : "Choose ONE: buy a card [1] [2], repay debt [3] [4], or save [5]. Heal [H] is separate.");

            BuildOffers(chosen);
            if (focusedOffer != null && !chosen)
            {
                var again = offerRow.Q<Button>(focusedOffer);
                if (again != null) again.Focus();
            }

            long repayable = System.Math.Min(s.CarriedCash, s.Debt);
            Show(repayRow, !debtCleared);
            repayHalf.text = s.Choice == PrimaryChoice.Repay && run.LastFeedback.action == IntermissionAction.RepayHalf
                ? $"{kHalf} REPAID {Money(s.Stats.Repaid)}" : $"{kHalf} REPAY HALF · {Money(repayable / 2)}";
            repayAll.text = s.Choice == PrimaryChoice.Repay && run.LastFeedback.action == IntermissionAction.RepayAll
                ? $"{kAll} REPAID {Money(s.Stats.Repaid)}" : $"{kAll} REPAY ALL · {Money(repayable)}";
            saveButton.text = s.Choice == PrimaryChoice.Save ? $"{kSave} SAVED {Money(s.CarriedCash)}" : $"{kSave} SAVE · keep {Money(s.CarriedCash)}";
            MarkChoice(repayHalf, chosen, s.Choice == PrimaryChoice.Repay && run.LastFeedback.action == IntermissionAction.RepayHalf);
            MarkChoice(repayAll, chosen, s.Choice == PrimaryChoice.Repay && run.LastFeedback.action == IntermissionAction.RepayAll);
            MarkChoice(saveButton, chosen, s.Choice == PrimaryChoice.Save);

            healButton.text = s.HealBoughtThisIntermission ? "[H] HEALED"
                : health.Current >= health.Max ? "[H] HEAL · HP is full"
                : $"[H] HEAL +{System.Math.Min(s.HealAmount, health.Max - health.Current)} HP · {Money(s.HealPrice)}";
            healNote.text = $"Fixed price this run: {Money(s.HealPrice)} · once per intermission";
            continueButton.EnableInClassList("button--disabled-look", !chosen);

            string msg = FeedbackText(run.LastFeedback, out bool ok);
            feedback.text = msg;
            feedback.EnableInClassList("feedback--ok", msg.Length > 0 && ok);
            feedback.EnableInClassList("feedback--error", msg.Length > 0 && !ok);
            RefreshArming();
        }

        void BuildOffers(bool chosen)
        {
            offerRow.Clear();
            offerButtons.Clear();
            var s = run.Session;
            for (int i = 0; i < run.Offers.Count; i++)
            {
                int index = i;
                var card = run.Offers[i];
                var b = new Button(() => run.BuyOffer(index)) { name = $"offer-{i + 1}" };
                b.AddToClassList("offer-card");
                bool bought = s.Choice == PrimaryChoice.Buy && run.LastFeedback.card == card;
                bool affordable = s.CarriedCash >= card.price;
                b.EnableInClassList("offer-card--bought", bought);
                b.EnableInClassList("offer-card--locked", chosen && !bought);
                b.EnableInClassList("offer-card--unaffordable", !chosen && !affordable);
                b.Add(Text($"[{i + 1}]", "offer-key"));
                b.Add(Text(card.displayName.ToUpperInvariant(), "offer-name"));
                b.Add(Text(card.effectText, "offer-effect"));
                string owned = Owned(card);
                string meta = bought ? $"BOUGHT · {owned}" : $"{card.rarity.ToString().ToUpperInvariant()} · {Money(card.price)} · {owned}";
                if (!chosen && !affordable) meta += " · CAN'T AFFORD";
                if (chosen && !bought) meta = "LOCKED · " + meta;
                b.Add(Text(meta, "offer-meta"));
                offerRow.Add(b);
                offerButtons.Add(b);
            }
            if (run.Offers.Count == 0) offerRow.Add(Text("No cards on offer (all at their limit).", "offer-effect"));
        }

        string Owned(CardDefinition card)
        {
            if (card.effect == CardEffect.SpareLife) return $"owned {health.GuardCharges}/{health.maxGuardCharges}";
            return card.maxPicks > 0 && !CardSelectionController.IgnoreMaxPicks ? $"owned {cards.PickCount(card)}/{card.maxPicks}" : $"owned {cards.PickCount(card)}";
        }

        void RefreshArming()
        {
            if (run.IntermissionMultiPurchase) { RefreshArmingMulti(); return; } // F05 TEMP opt-in
            bool armed = run.ModalInputArmed;
            bool chosen = run.Session != null && run.Session.Choice != PrimaryChoice.None;
            foreach (var b in offerButtons) b.SetEnabled(armed && !chosen);
            repayHalf.SetEnabled(armed && !chosen);
            repayAll.SetEnabled(armed && !chosen);
            saveButton.SetEnabled(armed && !chosen);
            healButton.SetEnabled(armed && run.Session != null && !run.Session.HealBoughtThisIntermission && health.Current < health.Max);
            continueButton.SetEnabled(armed && chosen);
            if (armed) ApplyIntermissionFocus();
        }

        /// <summary>
        /// Keeps keyboard/gamepad focus on something usable (G3_UX_Spec §9.1): on open the first enabled offer, else SAVE;
        /// after the primary choice the Heal if it can still be bought, else CONTINUE.
        /// </summary>
        void ApplyIntermissionFocus()
        {
            var focused = GetComponent<UIDocument>().rootVisualElement.panel?.focusController?.focusedElement as VisualElement;
            bool focusUsable = focused is Button fb && fb.enabledInHierarchy && intermission.Contains(fb);
            if (!intermissionFocusPending && focusUsable) return;
            intermissionFocusPending = false;
            if (run.IntermissionMultiPurchase) { FocusMulti(); return; } // F05 TEMP opt-in
            bool chosen = run.Session != null && run.Session.Choice != PrimaryChoice.None;
            Button target = null;
            if (!chosen)
            {
                foreach (var b in offerButtons) if (b.enabledInHierarchy) { target = b; break; }
                if (target == null) target = saveButton;
            }
            // "Usable" Heal (G3_UX_Spec §9.1) includes affordable: an unaffordable Heal must not take Enter / South from CONTINUE (G5-D01).
            else target = healButton.enabledInHierarchy && run.Session.CarriedCash >= run.Session.HealPrice ? healButton : continueButton;
            if (target != null && target.enabledInHierarchy) target.Focus();
        }

        static void MarkChoice(Button b, bool chosen, bool taken)
        {
            b.EnableInClassList("choice--locked", chosen);
            b.EnableInClassList("choice--taken", taken);
        }

        string ChoiceSummary()
        {
            var s = run.Session;
            switch (s.Choice)
            {
                case PrimaryChoice.Buy: return $"Bought {(run.LastFeedback.card != null ? run.LastFeedback.card.displayName : "a card")}";
                case PrimaryChoice.Repay: return $"Repaid {Money(s.Stats.Repaid)}";
                default: return $"Saved {Money(s.CarriedCash)}";
            }
        }

        string FeedbackText(IntermissionFeedback f, out bool ok)
        {
            ok = false;
            var s = run.Session;
            if (run.IntermissionMultiPurchase) { string multi = FeedbackTextMulti(f, out ok); if (multi != null) return multi; } // F05 TEMP opt-in
            if (f.note == "choose first") return "NO: Make one choice first: BUY, REPAY or SAVE.";
            var r = f.result;
            if (r == null) return "";
            string cash = Money(s.CarriedCash);
            if (r.IsApplied)
            {
                ok = true;
                switch (f.action)
                {
                    case IntermissionAction.Buy: return $"OK: Bought {f.card.displayName} for {Money(f.card.price)}. Owned {Owned(f.card).Replace("owned ", "")}. Cash {cash}.";
                    case IntermissionAction.RepayHalf:
                    case IntermissionAction.RepayAll:
                        return $"OK: Repaid {Money(r.DebtReduction)}. Debt now {Money(s.Debt)}. Luck +{r.LuckGained} this run (Luck {s.EffectiveLuck}).";
                    case IntermissionAction.Save: return $"OK: Saved. You keep {cash} at risk.";
                    case IntermissionAction.Heal: return $"OK: Healed +{f.healed} HP for {Money(s.HealPrice)}. HP {health.Current} / {health.Max}.";
                }
                return "";
            }
            if (f.action == IntermissionAction.Heal && r.IsDuplicate) return "NO: Heal already bought this intermission.";
            switch (r.Reason)
            {
                case RejectReason.ChoiceAlreadyMade: return $"NO: You already chose this intermission ({s.Choice.ToString().ToUpperInvariant()}). Heal is still open.";
                case RejectReason.HealthFull: return "NO: HP is full. No charge.";
                case RejectReason.NothingToRepay: return s.Debt <= 0 ? "NO: Debt is already $0." : "NO: Nothing to repay: you have no cash.";
                case RejectReason.NotEligible:
                    // TNC-FINAL-001 A02: say the real reason (Guard full, owned, a mining card at capacity); a count cap only off the A7 shop
                    return f.card != null && cards != null && cards.IneligibleReason(f.card) is string why
                        ? $"NO: {f.card.displayName} can't be bought now: {why}. No charge."
                        : $"NO: {(f.card != null ? f.card.displayName : "That card")} is at its limit.";
                case RejectReason.InsufficientFunds:
                    return f.action == IntermissionAction.Heal
                        ? $"NO: Can't afford Heal: costs {Money(s.HealPrice)}, you have {cash}."
                        : $"NO: Can't afford {f.card.displayName}: costs {Money(f.card.price)}, you have {cash}.";
                default: return $"NO: Not available ({r.Reason}).";
            }
        }

        // ---------------- result ----------------

        void FillResult()
        {
            var s = run.Session;
            if (s == null) return;
            var st = s.Stats;
            if (run.State == RunState.FinaleResult) { FillFinaleFailed(s); return; }
            bool won = s.Outcome == RunOutcome.NormalPathVictory;
            FillOffer(s);
            resultTitle.text = won ? "PATH COMPLETE" : "YOU DIED";
            resultSubtitle.text = won ? $"{Money(st.CashBanked)} banked to your wallet." : $"Cause: {(string.IsNullOrEmpty(s.CauseOfDeath) ? "-" : s.CauseOfDeath)}";
            resultStats.Clear();
            if (won) Row("Minigames cleared", $"{st.MinigamesCleared} / {s.MinigameCount}");
            else Row("Reached minigame", $"{s.Index + 1} / {s.MinigameCount}");
            Row("Objectives failed", st.ObjectivesFailed.ToString(Inv));
            Row("Damage taken", $"{health.DamageTakenThisRun} HP");
            Row("Payouts earned", Money(st.PayoutsGross));
            if (won)
            {
                Row("Automatic debt payments", Money(st.AutomaticDeductions));
                Row("Voluntary repayments", Money(st.Repaid));
            }
            else Row("Debt payments kept", Money(st.AutomaticDeductions + st.Repaid));
            Row("Cards bought", st.CardsBought.ToString(Inv));
            Row("Heals bought", st.HealsBought.ToString(Inv));
            int secs = Mathf.FloorToInt(run.AttemptSeconds);
            Row("Run time (live)", $"{secs / 60}:{secs % 60:00}");
            FillLedger(s, won);
            newRun.text = MetaFlowView.FrontEndActive ? "CONTINUE" : "[R] NEW RUN";
        }

        // G3_UX_Spec §3: what happened to the money — banked (wallet) vs lost (carried cash), debt before/after.
        void FillLedger(RunSession s, bool won)
        {
            var st = s.Stats;
            resultLedger.Clear();
            resultLedger.EnableInClassList("result-ledger--lost", !won);
            resultLedger.Add(Text("WHAT HAPPENED TO YOUR MONEY", "ledger-heading"));
            long carried = won ? st.CashBanked : st.CashForfeited;
            resultLedger.Add(Text($"Carried cash this run  {Money(carried)}", "ledger-line"));
            if (won) resultLedger.Add(Text($"[BANKED] +{Money(st.CashBanked)} moved to your wallet", "ledger-line"));
            else
            {
                resultLedger.Add(Text($"[LOST] {Money(st.CashForfeited)} carried cash forfeited", "ledger-line"));
                resultLedger.Add(Text($"Kept: {Money(st.AutomaticDeductions + st.Repaid)} paid toward debt (automatic + repaid)", "ledger-line"));
            }
            resultLedger.Add(Text(won ? $"Wallet {Money(s.Wallet - st.CashBanked)} -> {Money(s.Wallet)}" : $"Wallet {Money(s.Wallet)} (unchanged)", "ledger-line"));
            resultLedger.Add(Text($"Debt {Money(st.DebtAtStart)} -> {Money(s.Debt)}", "ledger-line"));
            if (st.DebtAtStart > 0 && s.Debt <= 0)
                resultLedger.Add(Text(won && s.HasFinale ? "[UNLOCKED] Debt is $0. The Final Gauntlet is open."
                    : "[UNLOCKED] Debt is $0. Complete a normal path to be offered the Final Gauntlet.", "ledger-line"));
        }

        // ---------------- final gauntlet (G4) ----------------

        void BuildFinaleOffer()
        {
            var footer = resultOverlay.Q(className: "result-footer");
            finaleOffer = new VisualElement { name = "finale-offer" };
            finaleOffer.AddToClassList("result-ledger");
            offerHeading = Text("THE FINAL GAUNTLET IS OPEN", "ledger-heading");
            offerHost = Text("HOST: Your debt is paid in full. One last act, and the house lets you walk. Shall we?", "ledger-line");
            offerNote = Text("", "ledger-line");
            offerDeclined = Text("HOST: Take your time. The door will still be here after your next run.", "ledger-line");
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.justifyContent = Justify.Center;
            row.style.marginTop = 10;
            finaleLater = new Button(() => run.DeclineFinale()) { name = "finale-later", text = "NOT YET" };
            finaleEnter = new Button(() => run.EnterFinale()) { name = "finale-enter", text = "ENTER NOW" };
            foreach (var b in new[] { finaleLater, finaleEnter })
            {
                b.AddToClassList("dd-button");
                b.AddToClassList("result-new-run");
                b.style.marginLeft = b.style.marginRight = 12;
                row.Add(b);
            }
            finaleOffer.Add(offerHeading);
            finaleOffer.Add(offerHost);
            finaleOffer.Add(offerNote);
            finaleOffer.Add(offerDeclined);
            finaleOffer.Add(row);
            footer.parent.Insert(footer.parent.IndexOf(footer), finaleOffer);
            Show(finaleOffer, false);
        }

        string OfferNote() =>
            $"Banked money is already safe in your Wallet. You enter with your current Health, HP {health.Current} / {health.Max}. " +
            "No Heal is available: your carried cash was banked to $0.";

        void FillOffer(RunSession s)
        {
            bool offered = run.FinaleOffered;
            bool declined = s.Finale == FinaleStage.Declined && run.State == RunState.Victory;
            Show(finaleOffer, offered || declined);
            Show(offerHost, offered);
            Show(offerNote, offered);
            Show(offerDeclined, declined);
            Show(finaleEnter.parent, offered);
            Show(newRun, !offered);
            offerNote.text = OfferNote();
        }

        void OnFinaleChanged()
        {
            if (run.State != RunState.Victory || run.Session == null) return;
            FillOffer(run.Session);
            resultFocusPending = true; // CONTINUE takes focus once it is armed again
        }

        void FillFinaleFailed(RunSession s)
        {
            Show(finaleOffer, false);
            Show(newRun, true);
            resultTitle.text = "GAUNTLET FAILED";
            resultSubtitle.text = $"The final act ended. Your debt is still {Money(s.Debt)}.";
            resultStats.Clear();
            Row("Entered with", $"HP {run.FinaleEntryHealth}");
            Row("Cause", string.IsNullOrEmpty(s.FinaleCause) ? "-" : s.FinaleCause);
            Row("Damage taken (run)", $"{health.DamageTakenThisRun} HP");
            resultLedger.Clear();
            resultLedger.EnableInClassList("result-ledger--lost", false);
            resultLedger.Add(Text("WHAT YOU KEEP", "ledger-heading"));
            resultLedger.Add(Text($"[KEPT] Banked money stays in your Wallet: {Money(s.Wallet)}", "ledger-line"));
            resultLedger.Add(Text("[KEPT] Final Gauntlet stays unlocked", "ledger-line"));
            resultLedger.Add(Text("[NEXT] Complete another normal path to face it again", "ledger-line"));
            resultLedger.Add(Text($"Wallet {Money(s.Wallet)}   Debt {Money(s.Debt)}", "ledger-line"));
            resultLedger.Add(Text("HOST: Close. The door doesn't mind waiting. Neither do we.", "ledger-line"));
            newRun.text = MetaFlowView.FrontEndActive ? "CONTINUE" : "[R] NEW RUN";
        }

        void Row(string key, string value)
        {
            var row = new VisualElement { pickingMode = PickingMode.Ignore };
            row.AddToClassList("result-row");
            row.Add(Text(key, "result-key"));
            row.Add(Text(value, "result-value"));
            resultStats.Add(row);
        }

        // ---------------- helpers ----------------

        public static string Money(long v) => v < 0 ? "-$" + (-v).ToString("N0", Inv) : "$" + v.ToString("N0", Inv);

        static string TypeName(ObjectiveType t) =>
            t == ObjectiveType.AreaControl ? "AREA CONTROL" : t.ToString().ToUpperInvariant();

        static Label Text(string text, string cls)
        {
            var l = new Label(text) { pickingMode = PickingMode.Ignore };
            l.AddToClassList(cls);
            return l;
        }

        static void Show(VisualElement e, bool on)
        {
            if (e != null) e.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
        }
    }
}
