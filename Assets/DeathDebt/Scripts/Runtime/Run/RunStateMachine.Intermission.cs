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
        /// </summary>
        public static bool BuyRequiresEligibilityCheck(RunSession session, string cardId)
        {
            if (session == null) return false;
            return session.MultiPurchase ? !session.IsBoughtThisIntermission(cardId) : session.Choice == PrimaryChoice.None;
        }
    }
}
