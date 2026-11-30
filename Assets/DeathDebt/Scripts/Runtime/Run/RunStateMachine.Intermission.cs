using DeathDebt.Core.Run;

namespace DeathDebt
{
    /// <summary>
    /// TNC-INTEG-003 F05 intermission helpers (TEMP opt-in multi-purchase shop; see <c>RunSession.MultiPurchase.cs</c>).
    /// The request methods themselves (BuyOffer / Repay / SaveCash / BuyHeal / ContinueRun) stay in RunStateMachine.cs.
    /// </summary>
    public partial class RunStateMachine
    {
        /// <summary>The current run uses the TEMP multi-purchase intermission (RunBalance asset <c>intermissionMultiPurchase</c>).</summary>
        public bool IntermissionMultiPurchase => Session != null && Session.MultiPurchase;

        /// <summary>
        /// Must <see cref="BuyOffer"/> ask the card system whether <paramref name="cardId"/> can still be applied before paying?
        /// One-choice rule (flag off): only while no choice is made (a later Buy is refused by the session anyway; unchanged).
        /// Multi-purchase (flag on): before EVERY purchase, so a second card can never be paid for and then fail to apply;
        /// skipped only for a card already bought this visit, whose repeat the session reports as a Duplicate (no charge).
        /// TNC-FINAL-001 A02: with repeat buys (<see cref="RunSession.RepeatBuysPerVisit"/>) a repeat is a real, charged purchase, so
        /// it is checked too: cash is never taken for an effect that can't apply (HCD: "never charge for an upgrade that cannot apply").
        /// </summary>
        public static bool BuyRequiresEligibilityCheck(RunSession session, string cardId)
        {
            if (session == null) return false;
            return session.MultiPurchase ? session.RepeatBuysPerVisit || !session.IsBoughtThisIntermission(cardId) : session.Choice == PrimaryChoice.None;
        }
    }
}
