namespace DeathDebt.Core.Economy
{
    public enum TransactionStatus { Applied, Duplicate, Rejected }

    public enum RejectReason
    {
        None,
        InvalidTransactionId,
        InvalidAmount,
        InsufficientFunds,
        NothingToRepay,
        NoActiveRun,
        RunEnded,
        RunInProgress,
        AlreadyStarted,
        UnknownRun,
        VictoryAlreadyCommitted,
        DeathAlreadyCommitted,
        VictoryRequired,
        FinaleAlreadyCommitted,
        UnknownItem,
        AlreadyOwned,
        MaxTier,
        SaveFailed,
        // Run sequencing (G2, RunSession)
        WrongPhase,
        ChoiceAlreadyMade,
        HealthFull,
        NotEligible,
        // G3
        /// <summary>A shop request for a tier that is no longer the next one (e.g. a second confirm after the first committed).</summary>
        StaleRequest,
        /// <summary>A previous profile commit of this run is still waiting to be saved; nothing else may commit first.</summary>
        CommitPending,
        AlreadyClaimed
    }

    /// <summary>Health damage for the Health system to apply (the economy never models Health). Flags per <see cref="PenaltyConfig"/> (APPROVED defaults).</summary>
    public sealed class HealthPenalty
    {
        public int Damage;
        public bool CanKill;
        public bool IgnoresInvulnerability;
        public bool StartsInvulnerability;
    }

    /// <summary>Outcome of one economy operation. Deltas are the amounts actually moved (zero for Duplicate/Rejected).</summary>
    public sealed class TransactionResult
    {
        public TransactionResult() { }

        /// <summary>A result decided outside the economy (e.g. the run refused the request first); it moves no money.</summary>
        public TransactionResult(string transactionId, TransactionStatus status, RejectReason reason)
        {
            TransactionId = transactionId;
            Status = status;
            Reason = reason;
        }

        public string TransactionId { get; internal set; }
        public TransactionStatus Status { get; internal set; }
        public RejectReason Reason { get; internal set; }
        /// <summary>Always <= 0: debt is never increased.</summary>
        public long DebtDelta { get; internal set; }
        public long WalletDelta { get; internal set; }
        public long CarriedCashDelta { get; internal set; }
        public long LuckGained { get; internal set; }
        /// <summary>Non-null only when the Health system must apply damage.</summary>
        public HealthPenalty HealthPenalty { get; internal set; }
        public long DebtAfter { get; internal set; }
        public long WalletAfter { get; internal set; }
        public long CarriedCashAfter { get; internal set; }

        public bool IsApplied => Status == TransactionStatus.Applied;
        public bool IsDuplicate => Status == TransactionStatus.Duplicate;
        public bool IsRejected => Status == TransactionStatus.Rejected;
        /// <summary>Debt removed by this operation (automatic deduction or REPAY), >= 0.</summary>
        public long DebtReduction => -DebtDelta;
    }
}
