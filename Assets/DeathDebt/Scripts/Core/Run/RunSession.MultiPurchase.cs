using System;
using System.Collections.Generic;
using DeathDebt.Core.Economy;

namespace DeathDebt.Core.Run
{
    /// <summary>
    /// TNC-INTEG-003 F05 — TEMP / provisional opt-in intermission shop (not HCD-approved; off by default).
    /// <para>Off (<see cref="RunBalance.IntermissionMultiPurchase"/> = false): nothing in this file runs; the approved
    /// one-primary-choice rule (GDD §5.4) applies exactly as before.</para>
    /// <para>On: in one intermission visit the player may BUY several offers (each distinct card at most once), REPAY any
    /// number of times (each from carried cash, capped by cash and debt), Heal once (unchanged), SAVE (keep the cash; no
    /// money moves) and Continue at any time, including without a purchase. Every money action still goes through
    /// <see cref="EconomyService"/> with its own deterministic, idempotent transaction id:</para>
    /// <list type="bullet">
    /// <item>the first applied BUY/REPAY/SAVE of the visit keeps <c>run:&lt;id&gt;:i&lt;n&gt;:primary</c> (same as today);</item>
    /// <item>later buys: <c>run:&lt;id&gt;:i&lt;n&gt;:buy:&lt;cardId&gt;</c> (a repeat of the same card is a Duplicate, no charge);</item>
    /// <item>later repays: <c>run:&lt;id&gt;:i&lt;n&gt;:repay:&lt;k&gt;</c>, k = repays already applied this visit, so a rejected
    /// repay (including a failed save) re-uses its id on retry and an applied one is never applied twice;</item>
    /// <item>a later SAVE: <c>run:&lt;id&gt;:i&lt;n&gt;:save</c> (run-local, moves nothing).</item>
    /// </list>
    /// Affordability is never cached: each request is checked by the economy against the current carried cash, so the
    /// player can never spend more than they carry. <see cref="Choice"/> keeps meaning "the first applied action".
    /// </summary>
    public sealed partial class RunSession
    {
        readonly Dictionary<string, string> boughtThisVisit = new Dictionary<string, string>(StringComparer.Ordinal);
        readonly Dictionary<string, int> buysThisVisit = new Dictionary<string, int>(StringComparer.Ordinal);

        /// <summary>
        /// TNC-FINAL-001 (HCD D-F-06; opt-in with <see cref="MultiPurchase"/>, default false): the same card may be bought again in the
        /// same visit while the player can afford it. Each purchase gets its own deterministic id (<c>...:buy:&lt;cardId&gt;:&lt;k&gt;</c>,
        /// k = earlier applied buys of that card this visit), so a retried request is never charged twice.
        /// </summary>
        public bool RepeatBuysPerVisit { get; set; }

        /// <summary>Applied buys of <paramref name="cardId"/> in the current visit.</summary>
        public int BuysThisIntermission(string cardId) { int n; return buysThisVisit.TryGetValue(cardId ?? "", out n) ? n : 0; }

        /// <summary>TNC-FINAL-001 A02: all applied card buys in the current visit, repeats included (the shop summary count).</summary>
        public int BuysThisIntermissionTotal { get { int t = 0; foreach (var kv in buysThisVisit) t += kv.Value; return t; } }
        string savedTx;

        /// <summary>TEMP opt-in read from <see cref="RunBalance.IntermissionMultiPurchase"/> at <see cref="Start"/>.</summary>
        public bool MultiPurchase { get; private set; }

        /// <summary>Distinct cards bought in the current intermission visit.</summary>
        public int CardsBoughtThisIntermission { get { return boughtThisVisit.Count; } }
        /// <summary>Dollars spent on cards in the current visit (Heal not included).</summary>
        public long CardSpendThisIntermission { get; private set; }
        /// <summary>Applied repayments in the current visit.</summary>
        public int RepaysThisIntermission { get; private set; }
        /// <summary>Debt actually repaid in the current visit.</summary>
        public long RepaidThisIntermission { get; private set; }
        /// <summary>SAVE was pressed in the current visit (multi-purchase mode; it moves no money).</summary>
        public bool SavedThisIntermission { get; private set; }

        /// <summary>True when <paramref name="cardId"/> was bought in the current intermission visit.</summary>
        public bool IsBoughtThisIntermission(string cardId) { return boughtThisVisit.ContainsKey(cardId ?? ""); }

        bool InOpenIntermission { get { return Phase == RunPhase.Intermission && !IsTerminal; } }

        /// <summary>Continue would be accepted now (one-choice rule: after a choice; multi-purchase: always).</summary>
        public bool CanContinue { get { return InOpenIntermission && (MultiPurchase || Choice != PrimaryChoice.None); } }

        /// <summary>A BUY of this card at this price would be accepted by the session and is affordable right now (card-limit eligibility is the caller's).</summary>
        public bool CanBuy(string cardId, long price)
        {
            if (!InOpenIntermission || price <= 0 || eco.CarriedCash < price) return false;
            return MultiPurchase ? RepeatBuysPerVisit || !IsBoughtThisIntermission(cardId) : Choice == PrimaryChoice.None;
        }

        /// <summary>A REPAY would move money right now (there is cash and debt, and the rule allows another repayment).</summary>
        public bool CanRepay
        {
            get { return InOpenIntermission && eco.CarriedCash > 0 && eco.Debt > 0 && (MultiPurchase || Choice == PrimaryChoice.None); }
        }

        /// <summary>SAVE would be accepted now.</summary>
        public bool CanSave { get { return InOpenIntermission && (MultiPurchase ? !SavedThisIntermission : Choice == PrimaryChoice.None); } }

        // ---- multi-purchase operations (only reached when MultiPurchase is on) ----

        string VisitTx(string suffix) { return Tx("i" + Index + ":" + suffix); }

        // The first applied BUY/REPAY/SAVE of the visit keeps the legacy primary id.
        string ActionTx(string later) { return Choice == PrimaryChoice.None ? PrimaryTx() : later; }

        TransactionResult BuyMulti(string cardId, long price)
        {
            string id = cardId ?? "";
            if (!InOpenIntermission) return Rejected(VisitTx("buy"), RejectReason.WrongPhase);
            string earlier;
            int k = BuysThisIntermission(id);
            if (!RepeatBuysPerVisit && boughtThisVisit.TryGetValue(id, out earlier)) return Result(earlier, TransactionStatus.Duplicate, RejectReason.None);
            var r = eco.Spend(ActionTx(VisitTx(RepeatBuysPerVisit ? "buy:" + id + ":" + k : "buy:" + id)), price);
            if (r.IsApplied)
            {
                if (Choice == PrimaryChoice.None) Choice = PrimaryChoice.Buy;
                boughtThisVisit[id] = r.TransactionId;
                buysThisVisit[id] = k + 1;
                CardSpendThisIntermission += price;
                Stats.CardsBought++;
                Stats.CardSpend += price;
                Stats.CardIdsBought.Add(id);
            }
            return r;
        }

        TransactionResult RepayMulti(long amount)
        {
            if (!InOpenIntermission) return Rejected(VisitTx("repay"), RejectReason.WrongPhase);
            var r = eco.Repay(ActionTx(VisitTx("repay:" + RepaysThisIntermission)), amount);
            if (r.IsApplied)
            {
                if (Choice == PrimaryChoice.None) Choice = PrimaryChoice.Repay;
                RepaysThisIntermission++;
                RepaidThisIntermission += r.DebtReduction;
                Stats.Repaid += r.DebtReduction;
                Stats.LuckGained += r.LuckGained;
            }
            return r;
        }

        TransactionResult SaveMulti()
        {
            if (!InOpenIntermission) return Rejected(VisitTx("save"), RejectReason.WrongPhase);
            if (SavedThisIntermission) return Result(savedTx, TransactionStatus.Duplicate, RejectReason.None);
            string tx = ActionTx(VisitTx("save"));
            local.Add(tx);
            if (Choice == PrimaryChoice.None) Choice = PrimaryChoice.Save;
            SavedThisIntermission = true;
            savedTx = tx;
            return Result(tx, TransactionStatus.Applied, RejectReason.None);
        }

        void ResetVisit()
        {
            boughtThisVisit.Clear();
            buysThisVisit.Clear();
            CardSpendThisIntermission = 0;
            RepaysThisIntermission = 0;
            RepaidThisIntermission = 0;
            SavedThisIntermission = false;
            savedTx = null;
        }
    }
}
