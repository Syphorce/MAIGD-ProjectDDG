using System.Collections.Generic;
using DeathDebt.Core.MinigameContracts;
using DeathDebt.Core.Economy;
using DeathDebt.Core.Run;
using UnityEngine.UIElements;

namespace DeathDebt
{
    /// <summary>
    /// TNC-INTEG-003 F05 intermission presentation:
    /// <list type="bullet">
    /// <item>the receipt's payout line names the base payout and the Contract / race bonus separately (both modes);</item>
    /// <item>the TEMP opt-in multi-purchase shop (<see cref="RunStateMachine.IntermissionMultiPurchase"/>): offers and repay
    /// stay usable after the first action, enabled state follows live affordability after every change, SAVE keeps the cash,
    /// Continue is always enabled and focusable. Keys ([1] [2] [3] [4] [5] [H] [Enter]) and gamepad navigation are unchanged.</item>
    /// </list>
    /// With the flag off, the one-primary-choice presentation in LoopHudView.cs runs exactly as before.
    /// Copy is PROVISIONAL (not HCD-approved).
    /// </summary>
    public partial class LoopHudView
    {
        // ---------------- receipt (both modes) ----------------

        string ReceiptPayoutText(ObjectiveResolution r) =>
            ReceiptPayoutLine(r.Payout, r.BasePayout, r.ContractBonus, r.ContractOutcome, ReceiptBonusIsRace());

        // The race stage's evaluator (TNC-INTEG-003 E1, Core ExternalObjectiveEvaluator) folds its sphere bonus into the
        // single payout only when no Contract is active, so a bonus on that stage is the race bonus. Matched by type name to
        // avoid a compile-time dependency on another workstream's file; swap for run.IsExternalStage once both are merged.
        bool ReceiptBonusIsRace() => run.IsExternalStage; // INTEG-003 integrator: E1's locked API replaces the type-name match

        /// <summary>
        /// Truthful receipt payout line: the total, then (only when they differ) the base and the bonus that made it up.
        /// Pure text, testable. <paramref name="payout"/> is the gross actually paid (base x multiplier when earned).
        /// </summary>
        public static string ReceiptPayoutLine(long payout, long basePayout, long bonus, ContractOutcome outcome, bool raceStage)
        {
            string head = $"Payout +{Money(payout)}";
            if (bonus > 0)
                return $"{head}\n  Base {Money(basePayout)} + {(raceStage ? "race" : "Contract")} bonus +{Money(bonus)}";
            if (outcome == ContractOutcome.Forfeited) return $"{head}\n  Base only · Contract bonus forfeited";
            return head;
        }

        /// <summary>"2 cards ($9,000) · repaid $4,000 · healed", or "" when nothing happened this visit. Pure text, testable.</summary>
        public static string ShopVisitSummary(int cards, long cardSpend, long repaid, int repays, bool healed)
        {
            var parts = new List<string>();
            if (cards > 0) parts.Add($"{cards} card{(cards == 1 ? "" : "s")} ({Money(cardSpend)})");
            if (repays > 0) parts.Add($"repaid {Money(repaid)}");
            if (healed) parts.Add("healed");
            return string.Join(" · ", parts);
        }

        string VisitSummary()
        {
            var s = run.Session;
            return ShopVisitSummary(s.CardsBoughtThisIntermission, s.CardSpendThisIntermission, s.RepaidThisIntermission, s.RepaysThisIntermission, s.HealBoughtThisIntermission);
        }

        // ---------------- multi-purchase shop (TEMP opt-in) ----------------

        void RefreshShopMulti()
        {
            var s = run.Session;
            bool debtCleared = s.Debt <= 0;
            var fe = GetComponent<UIDocument>().rootVisualElement.panel?.focusController?.focusedElement as VisualElement;
            string focusedOffer = fe != null && offerRow.Contains(fe) ? fe.name : null;

            // Run cash (at risk) vs banked wallet (safe) vs repaid this visit vs outstanding debt, on the existing receipt lines.
            receiptCash.text = $"Cash {Money(s.CarriedCash)} · AT RISK · Wallet {Money(s.Wallet)} banked (safe)";
            receiptDebt.text = s.RepaidThisIntermission > 0
                ? $"Debt {Money(s.Debt)} outstanding · repaid {Money(s.RepaidThisIntermission)} this visit"
                : $"Debt {Money(s.Debt)} outstanding";

            string summary = VisitSummary();
            bool three = RunStateMachine.ThreeOfferKeyLayout; // TNC-FINAL-001 (D-A7-07)
            string kHalf = three ? "[4]" : "[3]", kAll = three ? "[5]" : "[4]", kSave = three ? "[6]" : "[5]";
            string how = debtCleared
                ? (three ? "Buy any cards you can afford [1] [2] [3]. Debt is cleared. Heal [H] once. [6] Save keeps your cash. [Enter] Continue when done."
                         : "Buy any cards you can afford [1] [2]. Debt is cleared. Heal [H] once. [5] Save keeps your cash. [Enter] Continue when done.")
                : (three ? "Buy any cards you can afford [1] [2] [3], repay debt [4] [5] as often as you like, Heal [H] once. [6] Save keeps your cash. [Enter] Continue when done."
                         : "Buy any cards you can afford [1] [2], repay debt [3] [4] as often as you like, Heal [H] once. [5] Save keeps your cash. [Enter] Continue when done.");
            choiceHint.text = summary.Length > 0 ? $"This visit: {summary}.\n{how}" : how;

            BuildOffersMulti();
            if (focusedOffer != null)
            {
                // The offer row was rebuilt under the focus: keep it on the same offer while it can still be bought.
                int i = offerButtons.FindIndex(b => b.name == focusedOffer);
                if (i >= 0 && s.CanBuy(run.Offers[i].id, run.Offers[i].price)) offerButtons[i].Focus();
                else intermissionFocusPending = true;
            }

            long repayable = System.Math.Min(s.CarriedCash, s.Debt);
            Show(repayRow, !debtCleared);
            repayHalf.text = $"{kHalf} REPAY HALF · {Money(System.Math.Min(s.CarriedCash / 2, s.Debt))}";
            repayAll.text = $"{kAll} REPAY ALL · {Money(repayable)}";
            saveButton.text = s.SavedThisIntermission ? $"{kSave} SAVED · keep {Money(s.CarriedCash)}" : $"{kSave} SAVE · keep {Money(s.CarriedCash)}";
            MarkChoice(repayHalf, false, false);
            MarkChoice(repayAll, false, false);
            MarkChoice(saveButton, false, s.SavedThisIntermission);

            healButton.text = s.HealBoughtThisIntermission ? "[H] HEALED"
                : health.Current >= health.Max ? "[H] HEAL · HP is full"
                : $"[H] HEAL +{System.Math.Min(s.HealAmount, health.Max - health.Current)} HP · {Money(s.HealPrice)}";
            healNote.text = $"Fixed price this run: {Money(s.HealPrice)} · once per intermission";
            continueButton.EnableInClassList("button--disabled-look", false);

            string msg = FeedbackText(run.LastFeedback, out bool ok);
            feedback.text = msg;
            feedback.EnableInClassList("feedback--ok", msg.Length > 0 && ok);
            feedback.EnableInClassList("feedback--error", msg.Length > 0 && !ok);
            RefreshArming();
        }

        void BuildOffersMulti()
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
                bool bought = s.IsBoughtThisIntermission(card.id);
                bool affordable = s.CarriedCash >= card.price;
                b.EnableInClassList("offer-card--bought", bought);
                b.EnableInClassList("offer-card--unaffordable", !bought && !affordable);
                b.Add(Text($"[{i + 1}]", "offer-key"));
                b.Add(Text(card.displayName.ToUpperInvariant(), "offer-name"));
                b.Add(Text(card.effectText, "offer-effect"));
                string owned = Owned(card);
                string meta = bought ? $"BOUGHT · {owned}" : $"{card.rarity.ToString().ToUpperInvariant()} · {Money(card.price)} · {owned}";
                if (!bought && !affordable) meta += " · CAN'T AFFORD";
                b.Add(Text(meta, "offer-meta"));
                offerRow.Add(b);
                offerButtons.Add(b);
            }
            if (run.Offers.Count == 0) offerRow.Add(Text("No cards on offer (all at their limit).", "offer-effect"));
        }

        // Enabled state follows the session's live rules every frame: an offer while it is unbought and affordable, repay
        // while there is cash and debt, SAVE once, Heal as before, Continue always (once armed).
        void RefreshArmingMulti()
        {
            bool armed = run.ModalInputArmed;
            var s = run.Session;
            for (int i = 0; i < offerButtons.Count; i++)
                offerButtons[i].SetEnabled(armed && s != null && i < run.Offers.Count && s.CanBuy(run.Offers[i].id, run.Offers[i].price));
            repayHalf.SetEnabled(armed && s != null && s.CanRepay && s.CarriedCash / 2 > 0);
            repayAll.SetEnabled(armed && s != null && s.CanRepay);
            saveButton.SetEnabled(armed && s != null && s.CanSave);
            healButton.SetEnabled(armed && s != null && !s.HealBoughtThisIntermission && health.Current < health.Max);
            continueButton.SetEnabled(armed && s != null && s.CanContinue);
            if (armed) ApplyIntermissionFocus();
        }

        /// <summary>
        /// Focus when the focused control is gone or unusable: on open, the first usable offer, else REPAY, else SAVE; after
        /// any action, CONTINUE (a mashed confirm never buys or repays something the player didn't point at). A control that
        /// stays usable after its own action keeps the focus (ApplyIntermissionFocus returns before calling this).
        /// </summary>
        void FocusMulti()
        {
            var s = run.Session;
            bool acted = s != null && (s.Choice != PrimaryChoice.None || s.HealBoughtThisIntermission);
            Button target = null;
            if (!acted)
            {
                foreach (var b in offerButtons) if (ShopUsable(b)) { target = b; break; }
                if (target == null && ShopUsable(repayHalf)) target = repayHalf;
                if (target == null && ShopUsable(repayAll)) target = repayAll;
                if (target == null && ShopUsable(saveButton)) target = saveButton;
            }
            if (target == null) target = continueButton;
            if (target.enabledInHierarchy) target.Focus();
        }

        static bool ShopUsable(Button b) => b != null && b.enabledInHierarchy && IsDisplayed(b);

        // ---------------- L-27 (TNC-POLISH-005): the pointer's selection is the focus in the multi-purchase shop ----------------
        // Hover (grey) and focus (white border) stay distinct styles. In the opt-in multi-purchase shop only, a REAL pointer
        // movement over an enabled shop button moves the keyboard/gamepad focus onto it, so the button that Enter / South submits
        // is always the one the player last pointed at or navigated to. Only movement counts: a button appearing under a resting
        // pointer (offer row rebuilt after a purchase) never takes focus. Disabled buttons never take it. Arrow keys / d-pad move
        // on from wherever the focus is. The one-choice shop (Exp1B, ART03, G2-G4 paths) is unchanged.
        UnityEngine.Vector2 lastShopPointer = new UnityEngine.Vector2(float.NaN, float.NaN);

        void RegisterShopPointerFocus() => intermission.RegisterCallback<PointerMoveEvent>(OnShopPointerMove, TrickleDown.TrickleDown);

        void OnShopPointerMove(PointerMoveEvent evt)
        {
            var p = (UnityEngine.Vector2)evt.position;
            bool moved = !(p.x == lastShopPointer.x && p.y == lastShopPointer.y); // the first event (NaN) counts as movement
            lastShopPointer = p;
            if (!moved || run == null || !run.IntermissionMultiPurchase || !run.ModalInputArmed || run.State != RunState.Intermission) return;
            Button target = null;
            for (var e = evt.target as VisualElement; e != null && e != intermission; e = e.parent)
                if (e is Button b) { target = b; break; }
            if (target == null || !target.enabledInHierarchy || !IsDisplayed(target)) return;
            if (target.panel?.focusController?.focusedElement != target) target.Focus();
        }

        /// <summary>Multi-purchase-specific acknowledgments; null falls through to the shared texts in FeedbackText.</summary>
        string FeedbackTextMulti(IntermissionFeedback f, out bool ok)
        {
            ok = false;
            var r = f.result;
            if (r == null) return null;
            var s = run.Session;
            string cash = Money(s.CarriedCash);
            if (r.IsApplied)
            {
                ok = true;
                switch (f.action)
                {
                    case IntermissionAction.Buy:
                        return $"OK: Bought {f.card.displayName} for {Money(f.card.price)}. Owned {Owned(f.card).Replace("owned ", "")}. Cash {cash}. Buy, repay or [Enter] Continue.";
                    case IntermissionAction.Save:
                        return $"OK: Saved. You keep {cash} at risk. [Enter] Continue when ready.";
                }
                ok = false;
                return null;
            }
            if (r.IsDuplicate && f.action == IntermissionAction.Buy)
                return $"NO: You already bought {(f.card != null ? f.card.displayName : "that card")} this intermission. No charge.";
            if (r.IsDuplicate && f.action == IntermissionAction.Save) { ok = true; return $"OK: Already saved. You keep {cash} at risk."; }
            return null;
        }
    }
}
