using System;
using System.Collections.Generic;
using System.IO;
using DeathDebt.Core.Profile;
using DeathDebt.Core.Progression;

namespace DeathDebt.Core.Economy
{
    public enum FinaleOutcome { Won, Failed }

    /// <summary>
    /// The only writer of Debt, Wallet and CarriedCash (GDD 8.4). Every operation takes a transaction id and returns a
    /// TransactionResult. Ids that touch the profile persist with it; run-only ids live in memory (a run is not resumable).
    /// A rejected operation does not consume its id.
    /// </summary>
    public sealed class EconomyService
    {
        sealed class RunState { public bool Victory, Death, Finale; }

        readonly ProfileService profile;
        readonly UpgradeCatalog upgrades;
        readonly ContractCatalog contracts;
        readonly EconomyConfig config;
        readonly TransactionLog runLog = new TransactionLog();
        readonly Dictionary<string, RunState> runs = new Dictionary<string, RunState>();
        string currentRunId;

        public EconomyService(ProfileService profile, UpgradeCatalog upgrades, ContractCatalog contracts, EconomyConfig config = null)
        {
            this.profile = profile;
            this.upgrades = upgrades;
            this.contracts = contracts;
            this.config = config ?? new EconomyConfig();
        }

        public long Debt { get { return profile.Debt; } }
        public long Wallet { get { return profile.Wallet; } }
        public bool FinalUnlocked { get { return profile.FinalUnlocked; } }
        public bool FinaleWon { get { return profile.FinaleWon; } }
        public long CarriedCash { get; private set; }
        public long RunLuck { get; private set; }
        public string CurrentRunId { get { return currentRunId; } }

        // ---- run lifecycle ----

        /// <summary>Starts a run: carried cash = starter cash from owned contracts (else 0), run Luck 0. Requires the previous run to be over.</summary>
        public TransactionResult StartRun(string runId)
        {
            string tx = "start:" + runId;
            if (string.IsNullOrEmpty(runId)) return Reject(tx, RejectReason.InvalidTransactionId);
            if (runs.ContainsKey(runId)) return Reject(tx, RejectReason.AlreadyStarted);
            if (currentRunId != null && !Ended(runs[currentRunId])) return Reject(tx, RejectReason.RunInProgress);
            var mods = GetRunStartModifiers();
            runs[runId] = new RunState();
            currentRunId = runId;
            CarriedCash = mods.StarterCash;
            RunLuck = 0;
            var r = Applied(tx);
            r.CarriedCashDelta = mods.StarterCash;
            return Finish(r);
        }

        public RunStartModifiers GetRunStartModifiers()
        {
            return RunStartModifiers.Compute(profile.Snapshot(), upgrades, contracts);
        }

        // ---- in-run money ----

        /// <summary>Objective success payout: A = floor(P x rate) capped at debt goes to debt; P - A to carried cash.</summary>
        public TransactionResult Payout(string txId, long payout)
        {
            TransactionResult r;
            if (Precheck(txId, out r)) return r;
            if (payout <= 0) return Reject(txId, RejectReason.InvalidAmount);
            var bad = RequireOpenRun(txId);
            if (bad != null) return bad;

            long deduction = 0;
            if (profile.Debt > 0)
                deduction = Math.Min(profile.Debt, (long)decimal.Floor(payout * config.DeductionRate));
            if (deduction > 0)
            {
                if (!Persist(txId, d => ReduceDebt(d, deduction))) return Reject(txId, RejectReason.SaveFailed);
            }
            else runLog.TryRecord(txId);

            CarriedCash += payout - deduction;
            r = Applied(txId);
            r.DebtDelta = -deduction;
            r.CarriedCashDelta = payout - deduction;
            return Finish(r);
        }

        /// <summary>REPAY: min(requested, carried cash, debt) leaves both. Returns run-Luck gained.</summary>
        public TransactionResult Repay(string txId, long requested)
        {
            TransactionResult r;
            if (Precheck(txId, out r)) return r;
            if (requested <= 0) return Reject(txId, RejectReason.InvalidAmount);
            var bad = RequireOpenRun(txId);
            if (bad != null) return bad;

            long amount = Math.Min(requested, Math.Min(CarriedCash, profile.Debt));
            if (amount <= 0) return Reject(txId, RejectReason.NothingToRepay);
            if (!Persist(txId, d => ReduceDebt(d, amount))) return Reject(txId, RejectReason.SaveFailed);

            CarriedCash -= amount;
            long luck = (long)decimal.Floor(amount * config.LuckPerDollarRepaid);
            RunLuck += luck;
            r = Applied(txId);
            r.DebtDelta = -amount;
            r.CarriedCashDelta = -amount;
            r.LuckGained = luck;
            return Finish(r);
        }

        /// <summary>BUY card / Heal: from carried cash only; rejected with no change if insufficient.</summary>
        public TransactionResult Spend(string txId, long amount)
        {
            TransactionResult r;
            if (Precheck(txId, out r)) return r;
            if (amount <= 0) return Reject(txId, RejectReason.InvalidAmount);
            var bad = RequireOpenRun(txId);
            if (bad != null) return bad;
            if (CarriedCash < amount) return Reject(txId, RejectReason.InsufficientFunds);

            runLog.TryRecord(txId);
            CarriedCash -= amount;
            r = Applied(txId);
            r.CarriedCashDelta = -amount;
            return Finish(r);
        }

        /// <summary>
        /// Failed-objective financial penalty (GDD 5.5). Cash is never driven negative. At exactly $0 cash the Health
        /// substitution is returned in HealthPenalty. For 0 &lt; cash &lt; penalty the configured ShortfallPolicy decides
        /// (default APPROVED: all cash, then the unpaid share as Health, HCD G2 Decision 2).
        /// </summary>
        public TransactionResult ApplyFinancialPenalty(string txId, long penalty, int maxHealth, int currentHealth)
        {
            TransactionResult r;
            if (Precheck(txId, out r)) return r;
            if (penalty <= 0) return Reject(txId, RejectReason.InvalidAmount);
            var bad = RequireOpenRun(txId);
            if (bad != null) return bad;

            long taken = 0;
            int damage = 0;
            if (CarriedCash >= penalty) taken = penalty;
            else if (CarriedCash == 0) damage = PenaltyCalculator.ComputeDamage(config.Penalty, maxHealth, currentHealth);
            else
            {
                switch (config.Shortfall)
                {
                    case ShortfallPolicy.TakeCashThenProportionalHealth: // APPROVED
                        damage = PenaltyCalculator.ConvertShortfall(config.Penalty, maxHealth, currentHealth, penalty, CarriedCash);
                        taken = CarriedCash;
                        break;
                    case ShortfallPolicy.HealthPenaltyInstead:
                        damage = PenaltyCalculator.ComputeDamage(config.Penalty, maxHealth, currentHealth);
                        break;
                    default: // TakeAvailableCashOnly
                        taken = CarriedCash;
                        break;
                }
            }

            runLog.TryRecord(txId);
            CarriedCash -= taken;
            r = Applied(txId);
            r.CarriedCashDelta = -taken;
            if (damage > 0)
                r.HealthPenalty = new HealthPenalty
                {
                    Damage = damage,
                    CanKill = config.Penalty.CanKill,
                    IgnoresInvulnerability = config.Penalty.IgnoresInvulnerability,
                    StartsInvulnerability = config.Penalty.StartsInvulnerability
                };
            return Finish(r);
        }

        // ---- run end ----

        /// <summary>GDD 5.6: banks all carried cash to the wallet, once per run. Conflicts with RunDeath.</summary>
        public TransactionResult NormalPathVictoryCommitted(string txId, string runId)
        {
            return NormalPathVictoryCommitted(txId, runId, null);
        }

        /// <summary>
        /// As above. TNC-NPC-001 (opt-in): <paramref name="bankShare"/> is the player's share of the carried cash when it is
        /// split between surviving contestants; only that share reaches the wallet and the rest leaves the run with the carried
        /// cash (NPC shares and the house remainder are recorded by the caller, never in the profile). Clamped to [0, carried].
        /// Null = bank all carried cash (production). Same once-per-run and idempotency rules.
        /// </summary>
        public TransactionResult NormalPathVictoryCommitted(string txId, string runId, long? bankShare)
        {
            TransactionResult r;
            if (Precheck(txId, out r)) return r;
            RunState run;
            if (!TryGetCurrentRun(runId, out run)) return Reject(txId, RejectReason.UnknownRun);
            if (run.Victory) return Reject(txId, RejectReason.VictoryAlreadyCommitted);
            if (run.Death) return Reject(txId, RejectReason.DeathAlreadyCommitted);

            long carried = CarriedCash;
            long banked = bankShare.HasValue ? Math.Max(0, Math.Min(carried, bankShare.Value)) : carried;
            if (!Persist(txId, d => d.wallet += banked)) return Reject(txId, RejectReason.SaveFailed);
            run.Victory = true;
            RunLuck = 0; // run Luck clears at run end (GDD §5.5, §8.2; G2-QA-01)
            CarriedCash = 0;
            r = Applied(txId);
            r.WalletDelta = banked;
            r.CarriedCashDelta = -carried;
            return Finish(r);
        }

        /// <summary>Forfeits carried cash. Valid only before the run's victory bank; committed debt/wallet/unlock persist.</summary>
        public TransactionResult RunDeathForfeit(string txId, string runId)
        {
            TransactionResult r;
            if (Precheck(txId, out r)) return r;
            RunState run;
            if (!TryGetCurrentRun(runId, out run)) return Reject(txId, RejectReason.UnknownRun);
            if (run.Victory) return Reject(txId, RejectReason.VictoryAlreadyCommitted);
            if (run.Death) return Reject(txId, RejectReason.DeathAlreadyCommitted);

            runLog.TryRecord(txId);
            long forfeited = CarriedCash;
            run.Death = true;
            RunLuck = 0; // run Luck clears at run end (GDD §5.5, §8.2; G2-QA-01)
            CarriedCash = 0;
            r = Applied(txId);
            r.CarriedCashDelta = -forfeited;
            return Finish(r);
        }

        /// <summary>GDD 5.7: only after the run's victory, at most once per run. Failed changes no ledger or flag; Won sets FinaleWon.</summary>
        public TransactionResult FinaleOutcomeCommitted(string txId, string runId, FinaleOutcome outcome)
        {
            TransactionResult r;
            if (Precheck(txId, out r)) return r;
            RunState run;
            if (string.IsNullOrEmpty(runId) || !runs.TryGetValue(runId, out run)) return Reject(txId, RejectReason.UnknownRun);
            if (!run.Victory) return Reject(txId, RejectReason.VictoryRequired);
            if (run.Finale) return Reject(txId, RejectReason.FinaleAlreadyCommitted);

            if (outcome == FinaleOutcome.Won)
            {
                if (!Persist(txId, d => d.finaleWon = true)) return Reject(txId, RejectReason.SaveFailed);
            }
            else runLog.TryRecord(txId);
            run.Finale = true;
            return Finish(Applied(txId));
        }

        // ---- shop (Outer Game Loop Shop, wallet-funded) ----

        /// <summary>Stable id of "buy tier <paramref name="tier"/> of <paramref name="type"/>": a repeated confirm can never buy the next tier.</summary>
        public static string UpgradeTransactionId(UpgradeType type, int tier) { return "shop:upgrade:" + type + ":t" + tier; }
        public static string ContractTransactionId(string contractId) { return "shop:contract:" + contractId; }

        /// <summary>
        /// G3 shop request: buys exactly <paramref name="tier"/> (1-based) of <paramref name="type"/> under its stable id.
        /// A repeat of a committed request is a Duplicate; a request for any tier other than the next one is StaleRequest.
        /// </summary>
        public TransactionResult PurchaseUpgradeTier(UpgradeType type, int tier)
        {
            string txId = UpgradeTransactionId(type, tier);
            TransactionResult r;
            if (Precheck(txId, out r)) return r;
            if (tier != profile.Snapshot().GetTier(type) + 1) return Reject(txId, RejectReason.StaleRequest);
            return PurchaseUpgrade(txId, type);
        }

        /// <summary>G3 shop request: buys a Contract under its stable id (one purchase per Contract per profile).</summary>
        public TransactionResult PurchaseContract(string contractId)
        {
            return PurchaseContract(ContractTransactionId(contractId), contractId);
        }

        public TransactionResult PurchaseUpgrade(string txId, UpgradeType type)
        {
            TransactionResult r;
            if (Precheck(txId, out r)) return r;
            int tier = profile.Snapshot().GetTier(type);
            if (tier >= upgrades.MaxTier(type)) return Reject(txId, RejectReason.MaxTier);
            var next = upgrades.GetTier(type, tier + 1);
            if (next == null) return Reject(txId, RejectReason.UnknownItem); // e.g. a negative tier written outside the game
            long price = next.Price;
            if (profile.Wallet < price) return Reject(txId, RejectReason.InsufficientFunds);
            if (!Persist(txId, d => { d.wallet -= price; d.SetTier(type, tier + 1); })) return Reject(txId, RejectReason.SaveFailed);
            r = Applied(txId);
            r.WalletDelta = -price;
            return Finish(r);
        }

        public TransactionResult PurchaseContract(string txId, string contractId)
        {
            TransactionResult r;
            if (Precheck(txId, out r)) return r;
            var def = contracts.Find(contractId);
            if (def == null) return Reject(txId, RejectReason.UnknownItem);
            if (profile.Snapshot().ownedContracts.Contains(contractId)) return Reject(txId, RejectReason.AlreadyOwned);
            if (profile.Wallet < def.Price) return Reject(txId, RejectReason.InsufficientFunds);
            if (!Persist(txId, d => { d.wallet -= def.Price; d.ownedContracts.Add(contractId); })) return Reject(txId, RejectReason.SaveFailed);
            r = Applied(txId);
            r.WalletDelta = -def.Price;
            return Finish(r);
        }

        // ---- helpers ----

        static bool Ended(RunState s) { return s.Victory || s.Death; }

        static void ReduceDebt(ProfileData d, long amount)
        {
            d.debt -= amount;
            if (d.debt <= 0) { d.debt = 0; d.finalUnlocked = true; } // never clears
        }

        bool Persist(string txId, Action<ProfileData> change)
        {
            try { profile.Commit(txId, change); return true; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        /// <summary>True (with the Duplicate or Rejected result) when the id is empty or already applied in either scope.</summary>
        bool Precheck(string txId, out TransactionResult result)
        {
            result = null;
            if (string.IsNullOrEmpty(txId)) { result = Reject(txId, RejectReason.InvalidTransactionId); return true; }
            if (profile.HasTransaction(txId) || runLog.Contains(txId))
            {
                var d = new TransactionResult { TransactionId = txId, Status = TransactionStatus.Duplicate };
                result = Finish(d);
                return true;
            }
            return false;
        }

        TransactionResult RequireOpenRun(string txId)
        {
            if (currentRunId == null) return Reject(txId, RejectReason.NoActiveRun);
            if (Ended(runs[currentRunId])) return Reject(txId, RejectReason.RunEnded);
            return null;
        }

        bool TryGetCurrentRun(string runId, out RunState run)
        {
            run = null;
            return !string.IsNullOrEmpty(runId) && runId == currentRunId && runs.TryGetValue(runId, out run);
        }

        static TransactionResult Applied(string txId)
        {
            return new TransactionResult { TransactionId = txId, Status = TransactionStatus.Applied };
        }

        TransactionResult Reject(string txId, RejectReason reason)
        {
            return Finish(new TransactionResult { TransactionId = txId, Status = TransactionStatus.Rejected, Reason = reason });
        }

        TransactionResult Finish(TransactionResult r)
        {
            r.DebtAfter = profile.Debt;
            r.WalletAfter = profile.Wallet;
            r.CarriedCashAfter = CarriedCash;
            return r;
        }
    }
}
