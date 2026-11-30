using System;
using DeathDebt.Core.MinigameContracts;
using System.Collections.Generic;
using DeathDebt.Core.Economy;

namespace DeathDebt.Core.Run
{
    /// <summary>Normal-path phases (GDD §5.1). Health and the world live in Unity; this tracks the run and its money.</summary>
    public enum RunPhase
    {
        NotStarted,
        MinigameIntro,
        Live,
        /// <summary>Objective resolved; payout or penalty committed; waiting for <see cref="RunSession.CompleteResolve"/>.</summary>
        Resolve,
        Intermission,
        /// <summary>Terminal: exactly one of NormalPathVictory / Death was committed.</summary>
        RunResult,
    }

    public enum RunOutcome { None, NormalPathVictory, Death }

    /// <summary>A profile commit that could not be saved yet and is being retried under the same transaction id (G3; Finale G4).</summary>
    public enum PendingCommit { None, Payout, Victory, Finale }

    /// <summary>
    /// G4 final gauntlet of one run (GDD §5.7), after its normal-path victory: Offered (FinalUnlocked at the bank) →
    /// Declined, or Intro → Live → Won | Failed (FinaleOutcomeCommitted, once).
    /// </summary>
    public enum FinaleStage { None, Offered, Declined, Intro, Live, Won, Failed }

    /// <summary>The one primary intermission choice (GDD §5.4).</summary>
    public enum PrimaryChoice { None, Buy, Repay, Save }

    /// <summary>What a failed objective costs (GDD §5.2/§5.5). Serialized by value: never reorder.</summary>
    public enum PenaltyKind
    {
        None = 0,
        /// <summary>Dollars from carried cash; an unpaid shortfall converts to Health (APPROVED Decisions 1–2).</summary>
        Financial = 1,
        /// <summary>Health damage directly, under the same lethality/invulnerability rules as the conversion.</summary>
        Health = 2,
    }

    /// <summary>One minigame's economy terms (payout and failure penalty; provisional G2 balance).</summary>
    public sealed class MinigameTerms
    {
        public string Name = "";
        public long Payout;
        public PenaltyKind Penalty;
        public long FinancialPenalty;
        public int HealthPenalty;
    }

    /// <summary>What one objective resolution committed. Apply <see cref="HealthPenalty"/> (if any) before <see cref="RunSession.CompleteResolve"/>.</summary>
    public sealed class ObjectiveResolution
    {
        public int MinigameIndex;
        public bool Success;
        public long Payout;
        /// <summary>Ordinary gross payout before any Contract bonus (equals <see cref="Payout"/> unless a Contract was earned).</summary>
        public long BasePayout;
        /// <summary>Extra gross paid because the Contract was earned (total minus base); 0 otherwise.</summary>
        public long ContractBonus;
        /// <summary>The frozen Contract outcome this resolution used (NotOffered when none).</summary>
        public ContractOutcome ContractOutcome;
        /// <summary>Automatic debt deduction taken from the payout.</summary>
        public long Deduction;
        /// <summary>Payout minus deduction, added to carried cash.</summary>
        public long CashToCarried;
        public PenaltyKind PenaltyKind;
        public long PenaltyAssessed;
        public long CashTaken;
        public long Shortfall;
        /// <summary>Health damage to apply now, or null.</summary>
        public HealthPenalty HealthPenalty;
        /// <summary>The economy transaction (payout or financial penalty), or null when none was needed.</summary>
        public TransactionResult Transaction;
        /// <summary>G3: the payout could not be saved yet; <see cref="RunSession.RetryPendingCommit"/> retries it (same id).</summary>
        public bool Pending;
    }

    /// <summary>Run Result figures (GDD §5.1). Damage taken and run time come from the Unity side.</summary>
    public sealed class RunStats
    {
        public long DebtAtStart;
        public int MinigamesCleared;
        public int ObjectivesFailed;
        public long PayoutsGross;
        public long AutomaticDeductions;
        public long Repaid;
        public long LuckGained;
        public int CardsBought;
        public long CardSpend;
        public int HealsBought;
        public long HealSpend;
        public long PenaltyCashTaken;
        public int PenaltyHealthDamage;
        public long CashBanked;
        public long CashForfeited;
        public readonly List<string> CardIdsBought = new List<string>();
        /// <summary>Free cards from reward chests (G3; never a purchase).</summary>
        public readonly List<string> ChestCardIds = new List<string>();
    }

    /// <summary>
    /// The normal-path sequencer's authoritative core (GDD §5.1, §5.4–5.6, §10.6): RunStart → [Intro → Live → Resolve →
    /// Intermission] × N → NormalPathVictoryCommitted → RunResult, with RunDeathForfeit from any non-terminal phase.
    /// Every money change goes through <see cref="EconomyService"/> with a run-scoped transaction id, so repeating a
    /// request never repeats its effect: one payout or penalty per minigame, one primary choice and one Heal per
    /// intermission, and exactly one terminal commit per run. After the terminal commit every request is refused.
    /// </summary>
    public sealed partial class RunSession
    {
        readonly EconomyService eco;
        readonly EconomyConfig config;
        readonly RunBalance balance;
        readonly List<MinigameTerms> path;
        readonly HashSet<string> local = new HashSet<string>();

        public RunSession(EconomyService economy, EconomyConfig economyConfig, RunBalance runBalance, IList<MinigameTerms> minigames, string runId, int permanentLuck = 0, bool hasFinale = false)
        {
            HasFinale = hasFinale;
            if (economy == null) throw new ArgumentNullException("economy");
            if (minigames == null || minigames.Count == 0) throw new ArgumentException("A normal path needs at least one minigame.", "minigames");
            if (string.IsNullOrEmpty(runId)) throw new ArgumentException("runId is required.", "runId");
            eco = economy;
            config = economyConfig ?? new EconomyConfig();
            balance = runBalance ?? new RunBalance();
            path = new List<MinigameTerms>(minigames);
            RunId = runId;
            PermanentLuck = Math.Max(0, permanentLuck);
        }

        public string RunId { get; private set; }

        /// <summary>
        /// TNC-NPC-004 GD-08 (opt-in seam): multiplier on every EARNED base payout (minigame payouts; a Contract or race bonus
        /// multiplies the scaled base, so the increase is applied exactly once per transaction). Default 1 = every production
        /// scene unchanged. Never applied to costs, prices, penalties, debt, the victory bank (which only moves already-earned
        /// cash) or saved balances. Set it before the first minigame resolves (the NPC experiment sets it at run start).
        /// </summary>
        public decimal EarningsMultiplier
        {
            get { return earningsMultiplier; }
            set { earningsMultiplier = value > 0m ? value : 1m; }
        }
        decimal earningsMultiplier = 1m;

        /// <summary>floor(base x <see cref="EarningsMultiplier"/>); the base itself when the multiplier is 1 or the base is not positive.</summary>
        public long ScaledEarning(long basePayout)
        {
            if (basePayout <= 0 || earningsMultiplier == 1m) return basePayout;
            return (long)decimal.Floor(basePayout * earningsMultiplier);
        }
        public RunPhase Phase { get; private set; }
        public RunOutcome Outcome { get; private set; }
        /// <summary>0-based minigame index (current, or last played once terminal).</summary>
        public int Index { get; private set; }
        public int MinigameCount { get { return path.Count; } }
        public bool IsLastMinigame { get { return Index == path.Count - 1; } }
        public MinigameTerms Current { get { return path[Index]; } }
        public bool IsTerminal { get { return Outcome != RunOutcome.None; } }

        public PrimaryChoice Choice { get; private set; }
        public bool HealBoughtThisIntermission { get; private set; }
        /// <summary>Fixed at <see cref="Start"/> for the whole run (D16).</summary>
        public long HealPrice { get; private set; }
        public int PermanentLuck { get; private set; }
        public long EffectiveLuck { get { return PermanentLuck + eco.RunLuck; } }
        public int HealAmount { get { return balance.HealAmount(EffectiveLuck); } }

        /// <summary>
        /// G3: a payout or victory bank whose save failed. The run stays in Resolve (nothing else commits, the run can't be
        /// abandoned) until <see cref="RetryPendingCommit"/> saves it. It is never applied twice and never reported as saved early.
        /// </summary>
        public PendingCommit Pending { get; private set; }
        public bool HasPendingCommit { get { return Pending != PendingCommit.None; } }

        long frozenGross;
        /// <summary>Gross payout frozen at the last resolve (base, or base x Contract multiplier). Retries pay exactly this.</summary>
        public long FrozenGross { get { return frozenGross; } }
        public ObjectiveResolution LastResolution { get; private set; }
        public TransactionResult TerminalTransaction { get; private set; }
        public string CauseOfDeath { get; private set; } = "";
        public RunStats Stats { get; } = new RunStats();

        /// <summary>G4: this path has a final gauntlet (it is offered after the victory bank when the profile has FinalUnlocked).</summary>
        public bool HasFinale { get; private set; }
        /// <summary>TNC-A7 opt-in (default false): offer this path's finale after the victory bank even without FinalUnlocked (the
        /// A7 playtest makes the Final Gauntlet mandatory after Race 3, HCD D-A7-01 / R-01). Never changes the profile flag.</summary>
        public bool OfferFinaleWithoutUnlock { get; set; }

        /// <summary>
        /// TNC-FINAL-001 (HCD D-F-05; opt-in, default false = production unchanged): the last minigame is followed by one more
        /// intermission (a final shop) before the victory bank. Continue from that shop commits the victory (<see cref="ContinueToNext"/>).
        /// </summary>
        public bool IntermissionBeforeVictory { get; set; }
        /// <summary>The final shop's Continue has been taken (the victory bank follows / followed).</summary>
        public bool FinalShopDone { get; private set; }
        public FinaleStage Finale { get; private set; }
        public bool FinaleOffered { get { return Finale == FinaleStage.Offered; } }
        /// <summary>The finale is being played (intro or live).</summary>
        public bool InFinale { get { return Finale == FinaleStage.Intro || Finale == FinaleStage.Live; } }
        public TransactionResult FinaleTransaction { get; private set; }
        public string FinaleCause { get; private set; } = "";
        bool pendingFinaleWon;

        public long CarriedCash { get { return eco.CarriedCash; } }
        public long Debt { get { return eco.Debt; } }
        public long Wallet { get { return eco.Wallet; } }

        // ---- run start ----

        /// <summary>Run Start (§5.1): opens the economy run (carried cash $0, run Luck 0) and fixes the Heal price.</summary>
        public TransactionResult Start()
        {
            if (Phase != RunPhase.NotStarted) return Rejected("start", RejectReason.WrongPhase);
            var r = eco.StartRun(RunId);
            if (!r.IsApplied) return r;
            HealPrice = balance.HealPrice;
            MultiPurchase = balance.IntermissionMultiPurchase; // TEMP opt-in (F05); fixed for the whole run
            Stats.DebtAtStart = eco.Debt;
            Index = 0;
            Phase = RunPhase.MinigameIntro;
            return r;
        }

        /// <summary>Intro → Live. False in any other phase.</summary>
        public bool BeginLive()
        {
            if (Phase != RunPhase.MinigameIntro) return false;
            Phase = RunPhase.Live;
            return true;
        }

        // ---- resolve ----

        /// <summary>
        /// Live → Resolve, once per minigame: success commits the payout (with the automatic debt deduction); failure
        /// commits the configured penalty. Returns null outside Live (a second report is ignored).
        /// </summary>
        public ObjectiveResolution ResolveObjective(bool success, int maxHealth, int currentHealth)
        {
            return ResolveObjective(success, maxHealth, currentHealth, ContractOutcome.NotOffered, 1m);
        }

        /// <summary>
        /// As above, with the frozen Contract outcome. The final gross payout is computed here exactly once
        /// (base x multiplier when the Contract was Earned on a successful objective, else the base) and kept in
        /// <c>frozenGross</c>, so a save-failure retry pays the same amount under the same transaction id.
        /// A Contract never changes failure handling: only the success branch reads it.
        /// </summary>
        public ObjectiveResolution ResolveObjective(bool success, int maxHealth, int currentHealth, ContractOutcome contract, decimal contractMultiplier)
        {
            if (Phase != RunPhase.Live) return null;
            Phase = RunPhase.Resolve;
            var t = path[Index];
            var res = new ObjectiveResolution { MinigameIndex = Index, Success = success, ContractOutcome = contract }; // set on failure too, so the HUD can say the bonus was forfeited
            if (success)
            {
                Stats.MinigamesCleared++;
                long basePayout = ScaledEarning(t.Payout); // TNC-NPC-004: the earnings multiplier is applied once, here, to the base
                frozenGross = MinigameContractReward.Total(basePayout, contract, contractMultiplier);
                res.BasePayout = basePayout;
                res.ContractBonus = frozenGross > basePayout ? frozenGross - basePayout : 0;
                if (basePayout > 0)
                {
                    var r = eco.Payout(PayoutTx(), frozenGross);
                    res.Transaction = r;
                    if (r.IsApplied) RecordPayout(res, t, r);
                    else if (r.Reason == RejectReason.SaveFailed)
                    {
                        res.Pending = true;
                        Pending = PendingCommit.Payout;
                    }
                }
            }
            else
            {
                Stats.ObjectivesFailed++;
                res.PenaltyKind = t.Penalty;
                string tx = Tx("mg" + Index + ":penalty");
                if (t.Penalty == PenaltyKind.Financial && t.FinancialPenalty > 0)
                {
                    long cashBefore = eco.CarriedCash;
                    var r = eco.ApplyFinancialPenalty(tx, t.FinancialPenalty, maxHealth, currentHealth);
                    res.Transaction = r;
                    res.PenaltyAssessed = t.FinancialPenalty;
                    if (r.IsApplied)
                    {
                        res.CashTaken = -r.CarriedCashDelta;
                        res.Shortfall = Math.Max(0, t.FinancialPenalty - cashBefore);
                        res.HealthPenalty = r.HealthPenalty;
                    }
                }
                else if (t.Penalty == PenaltyKind.Health && t.HealthPenalty > 0 && local.Add(tx))
                {
                    res.HealthPenalty = new HealthPenalty
                    {
                        Damage = t.HealthPenalty,
                        CanKill = config.Penalty.CanKill,
                        IgnoresInvulnerability = config.Penalty.IgnoresInvulnerability,
                        StartsInvulnerability = config.Penalty.StartsInvulnerability
                    };
                }
                Stats.PenaltyCashTaken += res.CashTaken;
                if (res.HealthPenalty != null) Stats.PenaltyHealthDamage += res.HealthPenalty.Damage;
            }
            LastResolution = res;
            return res;
        }

        /// <summary>
        /// Call after any Health penalty has been applied (penalties commit before the victory bank, HCD Decision 3).
        /// Health 0 → RunDeathForfeit. Otherwise the last minigame commits NormalPathVictoryCommitted (→ RunResult) and
        /// any other goes to Intermission. Returns the terminal transaction, or null.
        /// </summary>
        public TransactionResult CompleteResolve(int currentHealth)
        {
            if (Phase != RunPhase.Resolve || IsTerminal || HasPendingCommit) return null;
            if (currentHealth <= 0) return PlayerDied("Objective penalty");
            if (IsLastMinigame && (!IntermissionBeforeVictory || FinalShopDone)) return CommitVictory();
            Phase = RunPhase.Intermission;
            Choice = PrimaryChoice.None;
            HealBoughtThisIntermission = false;
            ResetVisit();
            return null;
        }

        /// <summary>
        /// G3: retries the pending payout or victory bank under its original transaction id. Applied (now saved),
        /// Rejected SaveFailed (still pending), or null when nothing is pending. A payout that commits leaves the run in
        /// Resolve; call <see cref="CompleteResolve"/> next.
        /// </summary>
        public TransactionResult RetryPendingCommit()
        {
            if (Pending == PendingCommit.Payout)
            {
                var t = path[Index];
                var r = eco.Payout(PayoutTx(), frozenGross); // the amount frozen at resolve; never recomputed
                if (r.IsApplied || r.IsDuplicate)
                {
                    Pending = PendingCommit.None;
                    if (r.IsApplied && LastResolution != null)
                    {
                        LastResolution.Pending = false;
                        LastResolution.Transaction = r;
                        RecordPayout(LastResolution, t, r);
                    }
                }
                return r;
            }
            if (Pending == PendingCommit.Victory)
            {
                Pending = PendingCommit.None;
                return CommitVictory();
            }
            if (Pending == PendingCommit.Finale)
            {
                Pending = PendingCommit.None;
                return CommitFinale(pendingFinaleWon);
            }
            return null;
        }

        /// <summary>
        /// TNC-NPC-001 (opt-in): at the victory bank, maps the carried cash (the shared pot) to the player's share. The caller
        /// must return the same value for the same run (a save-failure retry asks again under the same transaction id).
        /// Null (production) = the player banks all carried cash.
        /// </summary>
        public Func<long, long> VictoryShareResolver { get; set; }

        /// <summary>TNC-NPC-001: carried cash at the moment the victory bank was asked for (the distributable pot); -1 before.</summary>
        public long VictoryPot { get; private set; } = -1;

        TransactionResult CommitVictory()
        {
            long? share = null;
            if (VictoryShareResolver != null)
            {
                VictoryPot = eco.CarriedCash;
                share = VictoryShareResolver(VictoryPot);
            }
            var r = eco.NormalPathVictoryCommitted(Tx("victory"), RunId, share);
            TerminalTransaction = r;
            if (r.IsApplied)
            {
                Outcome = RunOutcome.NormalPathVictory;
                Stats.CashBanked = r.WalletDelta;
                Phase = RunPhase.RunResult;
                // GDD §5.7: offered only after the bank; the unlock may have happened earlier on this same path.
                if (HasFinale && (eco.FinalUnlocked || OfferFinaleWithoutUnlock)) Finale = FinaleStage.Offered;
            }
            else if (r.Reason == RejectReason.SaveFailed) Pending = PendingCommit.Victory;
            return r;
        }

        // ---- final gauntlet (G4, GDD §5.7) ----

        /// <summary>NOT YET: the offer closes for this run (the next completed normal path offers it again).</summary>
        public bool DeclineFinale()
        {
            if (Finale != FinaleStage.Offered) return false;
            Finale = FinaleStage.Declined;
            return true;
        }

        /// <summary>ENTER NOW: Offered → Intro. The normal path stays settled (banked); nothing is committed yet.</summary>
        public bool EnterFinale()
        {
            if (Finale != FinaleStage.Offered) return false;
            Finale = FinaleStage.Intro;
            return true;
        }

        public bool BeginFinaleLive()
        {
            if (Finale != FinaleStage.Intro) return false;
            Finale = FinaleStage.Live;
            return true;
        }

        /// <summary>
        /// Live → FinaleOutcomeCommitted(Won/Failed), once. Failed changes no money or flag (banked cash and FinalUnlocked
        /// stay) and never fires a RunDeath; Won sets FinaleWon. A Won whose save fails pends (<see cref="RetryPendingCommit"/>).
        /// Returns null outside the finale or while a commit is pending (from Intro only an abandoned attempt, i.e. Failed).
        /// </summary>
        public TransactionResult ResolveFinale(bool won, string cause = "")
        {
            if (!InFinale || HasPendingCommit || won && Finale != FinaleStage.Live) return null;
            FinaleCause = won ? "" : cause ?? "";
            return CommitFinale(won);
        }

        TransactionResult CommitFinale(bool won)
        {
            var r = eco.FinaleOutcomeCommitted(Tx("finale"), RunId, won ? FinaleOutcome.Won : FinaleOutcome.Failed);
            FinaleTransaction = r;
            if (r.IsApplied || r.IsDuplicate) Finale = won ? FinaleStage.Won : FinaleStage.Failed;
            else if (r.Reason == RejectReason.SaveFailed)
            {
                pendingFinaleWon = won;
                Pending = PendingCommit.Finale;
            }
            return r;
        }

        void RecordPayout(ObjectiveResolution res, MinigameTerms t, TransactionResult r)
        {
            res.Payout = frozenGross;
            res.Deduction = r.DebtReduction;
            res.CashToCarried = r.CarriedCashDelta;
            Stats.PayoutsGross += frozenGross;
            Stats.AutomaticDeductions += r.DebtReduction;
        }

        // ---- reward chest (G3, GDD §5.4.1) ----

        /// <summary>
        /// Claims reward chest <paramref name="chestId"/> once per run, while a minigame is in its intro or live. Applied:
        /// the caller grants the free card now (no money moves). A second claim is a Duplicate (AlreadyClaimed).
        /// </summary>
        public TransactionResult ClaimChest(string chestId, string cardId)
        {
            string tx = Tx("chest:" + (chestId ?? ""));
            if (string.IsNullOrEmpty(chestId)) return Rejected(tx, RejectReason.InvalidTransactionId);
            if (local.Contains(tx)) return Result(tx, TransactionStatus.Duplicate, RejectReason.AlreadyClaimed);
            if (IsTerminal || (Phase != RunPhase.MinigameIntro && Phase != RunPhase.Live)) return Rejected(tx, RejectReason.WrongPhase);
            local.Add(tx);
            Stats.ChestCardIds.Add(cardId ?? "");
            return Result(tx, TransactionStatus.Applied, RejectReason.None);
        }

        public bool HasClaimedChest(string chestId) { return local.Contains(Tx("chest:" + (chestId ?? ""))); }

        // ---- intermission ----

        /// <summary>BUY (primary choice): pays <paramref name="price"/> from carried cash. The caller applies the card only when Applied.</summary>
        public TransactionResult Buy(string cardId, long price)
        {
            if (MultiPurchase) return BuyMulti(cardId, price);
            var bad = RequireChoiceOpen("buy");
            if (bad != null) return bad;
            var r = eco.Spend(PrimaryTx(), price);
            if (r.IsApplied)
            {
                Choice = PrimaryChoice.Buy;
                Stats.CardsBought++;
                Stats.CardSpend += price;
                Stats.CardIdsBought.Add(cardId ?? "");
            }
            return r;
        }

        /// <summary>REPAY (primary choice): moves up to <paramref name="amount"/> of carried cash to the debt; grants run Luck.</summary>
        public TransactionResult Repay(long amount)
        {
            if (MultiPurchase) return RepayMulti(amount);
            var bad = RequireChoiceOpen("repay");
            if (bad != null) return bad;
            var r = eco.Repay(PrimaryTx(), amount);
            if (r.IsApplied)
            {
                Choice = PrimaryChoice.Repay;
                Stats.Repaid += r.DebtReduction;
                Stats.LuckGained += r.LuckGained;
            }
            return r;
        }

        /// <summary>SAVE (primary choice): keeps the carried cash.</summary>
        public TransactionResult Save()
        {
            if (MultiPurchase) return SaveMulti();
            var bad = RequireChoiceOpen("save");
            if (bad != null) return bad;
            string tx = PrimaryTx();
            local.Add(tx);
            Choice = PrimaryChoice.Save;
            return Result(tx, TransactionStatus.Applied, RejectReason.None);
        }

        /// <summary>
        /// The guaranteed Heal, separate from the primary choice: at most once per intermission, at the run's fixed price,
        /// refused at full Health. The caller heals <see cref="HealAmount"/> (clamped to max) only when Applied.
        /// </summary>
        public TransactionResult BuyHeal(int currentHealth, int maxHealth)
        {
            string tx = Tx("i" + Index + ":heal");
            if (Phase != RunPhase.Intermission || IsTerminal) return Rejected(tx, RejectReason.WrongPhase);
            if (HealBoughtThisIntermission) return Result(tx, TransactionStatus.Duplicate, RejectReason.None);
            if (currentHealth >= maxHealth) return Rejected(tx, RejectReason.HealthFull);
            var r = eco.Spend(tx, HealPrice);
            if (r.IsApplied)
            {
                HealBoughtThisIntermission = true;
                Stats.HealsBought++;
                Stats.HealSpend += HealPrice;
            }
            return r;
        }

        /// <summary>
        /// Intermission → next minigame's intro. Requires the primary choice (SAVE counts). False otherwise.
        /// With the TEMP <see cref="MultiPurchase"/> opt-in, Continue is always allowed (a no-purchase exit keeps the cash).
        /// </summary>
        public bool ContinueToNext()
        {
            if (Phase != RunPhase.Intermission || IsTerminal || Choice == PrimaryChoice.None && !MultiPurchase) return false;
            if (IsLastMinigame && IntermissionBeforeVictory)
            {
                // TNC-FINAL-001 D-F-05: leaving the final shop banks the victory (a failed save pends and is retried as usual).
                FinalShopDone = true;
                Choice = PrimaryChoice.None;
                HealBoughtThisIntermission = false;
                ResetVisit();
                Phase = RunPhase.Resolve;
                CommitVictory();
                return true;
            }
            Index++;
            Phase = RunPhase.MinigameIntro;
            Choice = PrimaryChoice.None;
            HealBoughtThisIntermission = false;
            ResetVisit();
            return true;
        }

        // ---- death ----

        /// <summary>
        /// Zero Health (or abandoning the run) before the victory bank: RunDeathForfeit, once. Ignored after any terminal
        /// commit, so a late hit can never turn a committed victory into a death.
        /// </summary>
        public TransactionResult PlayerDied(string cause)
        {
            if (Phase == RunPhase.NotStarted || IsTerminal) return null;
            if (HasPendingCommit) return Rejected(Tx("death"), RejectReason.CommitPending); // never discard an unsaved payout/bank
            var r = eco.RunDeathForfeit(Tx("death"), RunId);
            TerminalTransaction = r;
            if (r.IsApplied)
            {
                Outcome = RunOutcome.Death;
                CauseOfDeath = cause ?? "";
                Stats.CashForfeited = -r.CarriedCashDelta;
                Phase = RunPhase.RunResult;
            }
            return r;
        }

        // ---- helpers ----

        string Tx(string suffix) { return "run:" + RunId + ":" + suffix; }
        string PayoutTx() { return Tx("mg" + Index + ":payout"); }
        string PrimaryTx() { return Tx("i" + Index + ":primary"); }

        TransactionResult RequireChoiceOpen(string what)
        {
            if (Phase != RunPhase.Intermission || IsTerminal) return Rejected(Tx("i" + Index + ":" + what), RejectReason.WrongPhase);
            if (Choice != PrimaryChoice.None) return Rejected(PrimaryTx(), RejectReason.ChoiceAlreadyMade);
            return null;
        }

        TransactionResult Rejected(string tx, RejectReason reason) { return Result(tx, TransactionStatus.Rejected, reason); }

        TransactionResult Result(string tx, TransactionStatus status, RejectReason reason)
        {
            return new TransactionResult
            {
                TransactionId = tx,
                Status = status,
                Reason = reason,
                DebtAfter = eco.Debt,
                WalletAfter = eco.Wallet,
                CarriedCashAfter = eco.CarriedCash
            };
        }
    }
}
