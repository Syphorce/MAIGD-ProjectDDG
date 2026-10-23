using System;
using System.IO;
using DeathDebt.Core.Economy;
using DeathDebt.Core.Profile;
using DeathDebt.Core.Progression;
using NUnit.Framework;

namespace DeathDebt.Tests.QA
{
    /// <summary>Independent QA (G1): EconomyService + Profile persistence against GDD 5.5-5.7, 8.4, 10.6 and the G1 contract.</summary>
    public class QA_G1_EconomyTests
    {
        sealed class Env
        {
            public string Dir, Path;
            public EconomyConfig Config;
            public ProfileService Profile;
            public EconomyService Eco;
            public readonly UpgradeCatalog Up = UpgradeCatalog.CreateTemp();
            public readonly ContractCatalog Con = ContractCatalog.CreateTemp();

            public Env(EconomyConfig cfg = null)
            {
                Dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "qa_g1_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(Dir);
                Path = System.IO.Path.Combine(Dir, "profile.json");
                Config = cfg ?? new EconomyConfig();
                Launch();
            }

            public void Launch()
            {
                Profile = new ProfileService(new FileProfileStore(Path));
                Profile.Load();
                Eco = new EconomyService(Profile, Up, Con, Config);
            }

            public void Cleanup() { try { Directory.Delete(Dir, true); } catch (IOException) { } }

            public string State() { return Eco.Debt + "/" + Eco.Wallet + "/" + Eco.CarriedCash + "/" + Eco.RunLuck + "/" + Eco.FinalUnlocked + "/" + Eco.FinaleWon; }
        }

        Env env;

        [TearDown]
        public void TearDown() { if (env != null) env.Cleanup(); env = null; }

        static void AssertNoChange(Env e, string before, TransactionResult r, TransactionStatus expected, string what)
        {
            Assert.AreEqual(expected, r.Status, what + " status");
            Assert.AreEqual(before, e.State(), what + " must not change any ledger");
        }

        // ---------- idempotency: every operation ----------

        [Test]
        public void EC01_DuplicateId_IsNoOp_ForEveryOperation()
        {
            env = new Env();
            env.Eco.StartRun("r1");
            env.Profile.Commit(null, d => d.wallet = 20000);

            Func<Func<string, TransactionResult>, string, TransactionResult> twice = (op, name) =>
            {
                var first = op(name);
                Assert.AreEqual(TransactionStatus.Applied, first.Status, name + " first application: " + first.Reason);
                string before = env.State();
                var second = op(name);
                AssertNoChange(env, before, second, TransactionStatus.Duplicate, name + " repeat");
                return first;
            };

            twice(id => env.Eco.Payout(id, 10000), "payout");
            twice(id => env.Eco.Repay(id, 1000), "repay");
            twice(id => env.Eco.Spend(id, 100), "spend");
            twice(id => env.Eco.ApplyFinancialPenalty(id, 50, 100, 100), "penalty");
            twice(id => env.Eco.PurchaseUpgrade(id, UpgradeType.MaxHealth), "buy-upgrade");
            twice(id => env.Eco.PurchaseContract(id, "temp_contract_starter_cash"), "buy-contract");
            twice(id => env.Eco.NormalPathVictoryCommitted(id, "r1"), "victory");
            twice(id => env.Eco.FinaleOutcomeCommitted(id, "r1", FinaleOutcome.Won), "finale-won");
        }

        [Test]
        public void EC02_DuplicateDeath_And_DuplicateFinaleFailed_AreNoOps()
        {
            env = new Env();
            env.Eco.StartRun("r1");
            env.Eco.Payout("p", 1000);
            var d1 = env.Eco.RunDeathForfeit("death", "r1");
            Assert.AreEqual(TransactionStatus.Applied, d1.Status);
            Assert.AreEqual(0, env.Eco.CarriedCash);
            string before = env.State();
            AssertNoChange(env, before, env.Eco.RunDeathForfeit("death", "r1"), TransactionStatus.Duplicate, "death repeat same id");
            AssertNoChange(env, before, env.Eco.RunDeathForfeit("death2", "r1"), TransactionStatus.Rejected, "death repeat other id");

            env.Eco.StartRun("r2");
            env.Eco.NormalPathVictoryCommitted("v2", "r2");
            Assert.AreEqual(TransactionStatus.Applied, env.Eco.FinaleOutcomeCommitted("f2", "r2", FinaleOutcome.Failed).Status);
            before = env.State();
            AssertNoChange(env, before, env.Eco.FinaleOutcomeCommitted("f2", "r2", FinaleOutcome.Failed), TransactionStatus.Duplicate, "finale-failed repeat");
        }

        [Test]
        public void EC03_StartRun_Repeat_NoEffect_AndCannotStartWhileRunOpen()
        {
            env = new Env();
            env.Profile.Commit(null, d => d.ownedContracts.Add("temp_contract_starter_cash"));
            Assert.AreEqual(TransactionStatus.Applied, env.Eco.StartRun("r1").Status);
            Assert.AreEqual(500, env.Eco.CarriedCash, "starter cash from owned contract");
            string before = env.State();
            AssertNoChange(env, before, env.Eco.StartRun("r1"), TransactionStatus.Rejected, "same run id again");
            var other = env.Eco.StartRun("r2");
            AssertNoChange(env, before, other, TransactionStatus.Rejected, "second run while first open");
            Assert.AreEqual(RejectReason.RunInProgress, other.Reason);
            Assert.AreEqual("r1", env.Eco.CurrentRunId);
        }

        [Test]
        public void EC04_Id_Shared_Across_Operations_Is_Duplicate()
        {
            env = new Env();
            env.Eco.StartRun("r1");
            env.Eco.Payout("same", 1000);
            string before = env.State();
            AssertNoChange(env, before, env.Eco.Spend("same", 10), TransactionStatus.Duplicate, "different op, same id");
            AssertNoChange(env, before, env.Eco.Repay("same", 10), TransactionStatus.Duplicate, "different op, same id");
        }

        [Test]
        public void EC05_EmptyOrNullId_Rejected()
        {
            env = new Env();
            env.Eco.StartRun("r1");
            string before = env.State();
            AssertNoChange(env, before, env.Eco.Payout(null, 100), TransactionStatus.Rejected, "null id");
            AssertNoChange(env, before, env.Eco.Payout("", 100), TransactionStatus.Rejected, "empty id");
            AssertNoChange(env, before, env.Eco.StartRun(""), TransactionStatus.Rejected, "empty run id");
        }

        [Test]
        public void EC06_RejectedOperation_DoesNotConsumeItsId()
        {
            env = new Env();
            env.Eco.StartRun("r1");
            var r = env.Eco.Spend("s1", 100);
            Assert.AreEqual(TransactionStatus.Rejected, r.Status);
            Assert.AreEqual(RejectReason.InsufficientFunds, r.Reason);
            env.Eco.Payout("p1", 1000);
            var again = env.Eco.Spend("s1", 100);
            Assert.AreEqual(TransactionStatus.Applied, again.Status, "contract: a rejected operation does not consume its id");
            Assert.AreEqual(850, env.Eco.CarriedCash);
        }

        // ---------- payout / deduction / repay / spend ----------

        [Test]
        public void EC07_Payout_DeductionIsFloorOfRate_CarriedGetsRemainder()
        {
            env = new Env();
            env.Eco.StartRun("r1");
            var r = env.Eco.Payout("p1", 1000);
            Assert.AreEqual(-50, r.DebtDelta);
            Assert.AreEqual(950, r.CarriedCashDelta);
            Assert.AreEqual(999950, env.Eco.Debt);
            Assert.AreEqual(950, env.Eco.CarriedCash);
            Assert.AreEqual(0, env.Eco.Wallet, "wallet is separate");
            var small = env.Eco.Payout("p2", 19);
            Assert.AreEqual(0, small.DebtDelta, "floor(19*0.05)=0");
            Assert.AreEqual(969, env.Eco.CarriedCash);
            var r3 = env.Eco.Payout("p3", 39);
            Assert.AreEqual(-1, r3.DebtDelta, "floor(1.95)=1");
        }

        [Test]
        public void EC08_Payout_Invalid_Amounts_Rejected_NoChange()
        {
            env = new Env();
            env.Eco.StartRun("r1");
            string before = env.State();
            AssertNoChange(env, before, env.Eco.Payout("a", 0), TransactionStatus.Rejected, "zero");
            AssertNoChange(env, before, env.Eco.Payout("b", -500), TransactionStatus.Rejected, "negative");
            AssertNoChange(env, before, env.Eco.Repay("c", -1), TransactionStatus.Rejected, "repay negative");
            AssertNoChange(env, before, env.Eco.Spend("d", -1), TransactionStatus.Rejected, "spend negative");
            AssertNoChange(env, before, env.Eco.ApplyFinancialPenalty("e", -1, 100, 100), TransactionStatus.Rejected, "penalty negative");
        }

        [Test]
        public void EC09_Debt_CappedAtZero_UnlocksFinal_NeverClears_NeverIncreases()
        {
            env = new Env();
            env.Profile.Commit(null, d => d.debt = 30);
            env.Eco.StartRun("r1");
            var r = env.Eco.Payout("p1", 1000); // wants 50, only 30 left
            Assert.AreEqual(-30, r.DebtDelta);
            Assert.AreEqual(0, env.Eco.Debt);
            Assert.IsTrue(env.Eco.FinalUnlocked);
            Assert.AreEqual(970, env.Eco.CarriedCash);
            var r2 = env.Eco.Payout("p2", 1000);
            Assert.AreEqual(0, r2.DebtDelta);
            Assert.AreEqual(0, env.Eco.Debt);
            Assert.AreEqual(1970, env.Eco.CarriedCash, "no deduction once debt is 0: 970 + full 1000");
            Assert.AreEqual(TransactionStatus.Rejected, env.Eco.Repay("rp", 100).Status);
            Assert.IsTrue(env.Eco.FinalUnlocked, "never clears");
            env.Eco.RunDeathForfeit("d", "r1");
            env.Launch();
            Assert.IsTrue(env.Eco.FinalUnlocked, "persisted across relaunch");
            Assert.AreEqual(0, env.Eco.Debt);
        }

        [Test]
        public void EC10_Repay_CappedByCarriedAndDebt_ReturnsLuck_UnlocksAtZero()
        {
            env = new Env();
            env.Eco.StartRun("r1");
            env.Eco.Payout("p1", 100000); // debt -5000, carried 95000
            Assert.AreEqual(995000, env.Eco.Debt);
            var r = env.Eco.Repay("rp1", 1000000); // capped at carried 95000
            Assert.AreEqual(-95000, r.DebtDelta);
            Assert.AreEqual(-95000, r.CarriedCashDelta);
            Assert.AreEqual(0, env.Eco.CarriedCash);
            Assert.AreEqual(900000, env.Eco.Debt);
            Assert.AreEqual(9, r.LuckGained, "TEMP 1 luck per $10,000, floored");
            Assert.AreEqual(9, env.Eco.RunLuck);
            var none = env.Eco.Repay("rp2", 1000);
            Assert.AreEqual(RejectReason.NothingToRepay, none.Reason);
        }

        [Test]
        public void EC11_Repay_CannotOverpayDebt_ClearingDebtUnlocksFinal()
        {
            env = new Env();
            env.Profile.Commit(null, d => d.debt = 200);
            env.Eco.StartRun("r1");
            env.Eco.Payout("p1", 1000); // -50 => debt 150, carried 950
            var r = env.Eco.Repay("rp", 5000);
            Assert.AreEqual(-150, r.DebtDelta);
            Assert.AreEqual(0, env.Eco.Debt);
            Assert.AreEqual(800, env.Eco.CarriedCash);
            Assert.IsTrue(env.Eco.FinalUnlocked);
        }

        [Test]
        public void EC12_Spend_OnlyFromCarried_ExactBalanceOk_InsufficientRejected()
        {
            env = new Env();
            env.Profile.Commit(null, d => d.wallet = 99999);
            env.Eco.StartRun("r1");
            var bad = env.Eco.Spend("s0", 1);
            Assert.AreEqual(RejectReason.InsufficientFunds, bad.Reason, "wallet money is not spendable in-run");
            env.Eco.Payout("p", 100); // carried 95
            Assert.AreEqual(TransactionStatus.Rejected, env.Eco.Spend("s1", 96).Status);
            Assert.AreEqual(95, env.Eco.CarriedCash);
            Assert.AreEqual(TransactionStatus.Applied, env.Eco.Spend("s2", 95).Status);
            Assert.AreEqual(0, env.Eco.CarriedCash);
            Assert.AreEqual(99999, env.Eco.Wallet);
        }

        // ---------- run end ----------

        [Test]
        public void EC13_Victory_BanksAllCarriedExactlyOnce_ThenCarriedZero()
        {
            env = new Env();
            env.Eco.StartRun("r1");
            env.Eco.Payout("p", 1000);
            var v = env.Eco.NormalPathVictoryCommitted("v1", "r1");
            Assert.AreEqual(950, v.WalletDelta);
            Assert.AreEqual(950, env.Eco.Wallet);
            Assert.AreEqual(0, env.Eco.CarriedCash);
            var v2 = env.Eco.NormalPathVictoryCommitted("v2", "r1");
            Assert.AreEqual(TransactionStatus.Rejected, v2.Status);
            Assert.AreEqual(RejectReason.VictoryAlreadyCommitted, v2.Reason);
            Assert.AreEqual(950, env.Eco.Wallet, "second victory must not bank again");
            Assert.AreEqual(TransactionStatus.Rejected, env.Eco.Payout("late", 100).Status, "no earning after the run ended");
            env.Launch();
            Assert.AreEqual(950, env.Eco.Wallet);
        }

        [Test]
        public void EC14_Victory_UnknownOrWrongRun_Rejected()
        {
            env = new Env();
            env.Eco.StartRun("r1");
            env.Eco.Payout("p", 1000);
            string before = env.State();
            AssertNoChange(env, before, env.Eco.NormalPathVictoryCommitted("v", "nope"), TransactionStatus.Rejected, "unknown run");
            AssertNoChange(env, before, env.Eco.NormalPathVictoryCommitted("v", null), TransactionStatus.Rejected, "null run");
            AssertNoChange(env, before, env.Eco.RunDeathForfeit("d", "nope"), TransactionStatus.Rejected, "unknown run death");
        }

        [Test]
        public void EC15_DeathBeforeVictory_ForfeitsCarried_KeepsCommittedDebtAndWallet()
        {
            env = new Env();
            env.Profile.Commit(null, d => d.wallet = 700);
            env.Eco.StartRun("r1");
            env.Eco.Payout("p", 10000); // debt -500, carried 9500
            env.Eco.Repay("rp", 1000);  // debt -1000, carried 8500
            var d = env.Eco.RunDeathForfeit("death", "r1");
            Assert.AreEqual(-8500, d.CarriedCashDelta);
            Assert.AreEqual(0, env.Eco.CarriedCash);
            Assert.AreEqual(1000000 - 500 - 1000, env.Eco.Debt, "deductions/repayments stay");
            Assert.AreEqual(700, env.Eco.Wallet, "wallet untouched by death");
            env.Launch();
            Assert.AreEqual(1000000 - 1500, env.Eco.Debt);
            Assert.AreEqual(700, env.Eco.Wallet);
        }

        [Test]
        public void EC16_DeathThenVictory_Rejected_VictoryThenDeath_Rejected()
        {
            env = new Env();
            env.Eco.StartRun("r1");
            env.Eco.Payout("p", 1000);
            env.Eco.RunDeathForfeit("d", "r1");
            var v = env.Eco.NormalPathVictoryCommitted("v", "r1");
            Assert.AreEqual(RejectReason.DeathAlreadyCommitted, v.Reason);
            Assert.AreEqual(0, env.Eco.Wallet);

            env.Eco.StartRun("r2");
            env.Eco.Payout("p2", 1000);
            env.Eco.NormalPathVictoryCommitted("v2", "r2");
            var d = env.Eco.RunDeathForfeit("d2", "r2");
            Assert.AreEqual(RejectReason.VictoryAlreadyCommitted, d.Reason);
            Assert.AreEqual(950, env.Eco.Wallet, "banked cash survives a late death report");
        }

        [Test]
        public void EC17_AfterRunEnd_InRunMoneyOpsRejected_NextRunStartsFresh()
        {
            env = new Env();
            env.Eco.StartRun("r1");
            env.Eco.Payout("p", 1000);
            env.Eco.RunDeathForfeit("d", "r1");
            Assert.AreEqual(RejectReason.RunEnded, env.Eco.Payout("p2", 5).Reason);
            Assert.AreEqual(RejectReason.RunEnded, env.Eco.Spend("s", 5).Reason);
            Assert.AreEqual(RejectReason.RunEnded, env.Eco.Repay("r", 5).Reason);
            Assert.AreEqual(RejectReason.RunEnded, env.Eco.ApplyFinancialPenalty("pen", 5, 100, 100).Reason);
            Assert.AreEqual(TransactionStatus.Applied, env.Eco.StartRun("r2").Status);
            Assert.AreEqual(0, env.Eco.CarriedCash);
            Assert.AreEqual(0, env.Eco.RunLuck);
        }

        [Test]
        public void EC18_NoRunStarted_InRunOpsRejected()
        {
            env = new Env();
            Assert.AreEqual(RejectReason.NoActiveRun, env.Eco.Payout("p", 100).Reason);
            Assert.AreEqual(RejectReason.UnknownRun, env.Eco.NormalPathVictoryCommitted("v", "r1").Reason);
            Assert.AreEqual(RejectReason.UnknownRun, env.Eco.FinaleOutcomeCommitted("f", "r1", FinaleOutcome.Won).Reason);
        }

        // ---------- finale ----------

        [Test]
        public void EC19_Finale_FailedLeavesLedgers_NoRunDeath_WonOnce()
        {
            env = new Env();
            env.Profile.Commit(null, d => d.debt = 20);
            env.Eco.StartRun("r1");
            env.Eco.Payout("p", 1000); // debt 0, unlocked; carried 980
            env.Eco.NormalPathVictoryCommitted("v", "r1");
            string before = env.State();
            var f = env.Eco.FinaleOutcomeCommitted("f", "r1", FinaleOutcome.Failed);
            Assert.AreEqual(TransactionStatus.Applied, f.Status);
            Assert.AreEqual(before, env.State(), "Failed: wallet/debt/unlock/won untouched");
            Assert.IsTrue(env.Eco.FinalUnlocked);
            Assert.IsFalse(env.Eco.FinaleWon);
            Assert.AreEqual(980, env.Eco.Wallet, "banked cash safe after a failed finale");
            var rd = env.Eco.RunDeathForfeit("d", "r1");
            Assert.AreEqual(TransactionStatus.Rejected, rd.Status, "no death after victory, even following a failed finale");
            var won = env.Eco.FinaleOutcomeCommitted("f2", "r1", FinaleOutcome.Won);
            Assert.AreEqual(RejectReason.FinaleAlreadyCommitted, won.Reason);
            Assert.IsFalse(env.Eco.FinaleWon, "a second finale report cannot flip a failed finale");

            env.Eco.StartRun("r2");
            env.Eco.NormalPathVictoryCommitted("v2", "r2");
            Assert.AreEqual(TransactionStatus.Applied, env.Eco.FinaleOutcomeCommitted("fw", "r2", FinaleOutcome.Won).Status);
            Assert.IsTrue(env.Eco.FinaleWon);
            Assert.AreEqual(RejectReason.FinaleAlreadyCommitted, env.Eco.FinaleOutcomeCommitted("fw2", "r2", FinaleOutcome.Failed).Reason);
            Assert.IsTrue(env.Eco.FinaleWon, "won stays won");
        }

        [Test]
        public void EC20_Finale_RequiresVictory_NotAfterDeath()
        {
            env = new Env();
            env.Eco.StartRun("r1");
            Assert.AreEqual(RejectReason.VictoryRequired, env.Eco.FinaleOutcomeCommitted("f", "r1", FinaleOutcome.Won).Reason);
            env.Eco.RunDeathForfeit("d", "r1");
            Assert.AreEqual(RejectReason.VictoryRequired, env.Eco.FinaleOutcomeCommitted("f2", "r1", FinaleOutcome.Won).Reason);
            Assert.IsFalse(env.Eco.FinaleWon);
        }

        // ---------- relaunch / persistence ----------

        [Test]
        public void EC21_ReplayAfterRelaunch_IsNoOp_ForPersistedOperations()
        {
            env = new Env();
            env.Eco.StartRun("r1");
            env.Eco.Payout("pay", 1000);
            env.Eco.Repay("rep", 200);
            env.Eco.NormalPathVictoryCommitted("vic", "r1");
            env.Eco.FinaleOutcomeCommitted("fin", "r1", FinaleOutcome.Won);
            env.Profile.Commit(null, d => d.wallet += 10000);
            env.Eco.PurchaseUpgrade("up", UpgradeType.MaxHealth);
            env.Eco.PurchaseContract("ct", "temp_contract_starter_cash");
            string before = env.State();
            var snap = env.Profile.Snapshot();

            env.Launch(); // relaunch: new service instances over the same file
            Assert.AreEqual(before.Substring(0, before.IndexOf("/", StringComparison.Ordinal)), env.Eco.Debt.ToString());
            env.Eco.StartRun("r9"); // starter cash contract now owned
            string mid = env.State();

            foreach (var id in new[] { "pay", "rep", "vic", "fin", "up", "ct" })
            {
                var r = env.Eco.Payout(id, 5000);
                Assert.AreEqual(TransactionStatus.Duplicate, r.Status, "replay of " + id);
            }
            Assert.AreEqual(mid, env.State(), "replays changed state");
            Assert.AreEqual(TransactionStatus.Duplicate, env.Eco.NormalPathVictoryCommitted("vic", "r1").Status);
            Assert.AreEqual(TransactionStatus.Duplicate, env.Eco.FinaleOutcomeCommitted("fin", "r1", FinaleOutcome.Won).Status);
            Assert.AreEqual(TransactionStatus.Duplicate, env.Eco.PurchaseUpgrade("up", UpgradeType.MaxHealth).Status);
            Assert.AreEqual(TransactionStatus.Duplicate, env.Eco.PurchaseContract("ct", "temp_contract_starter_cash").Status);
            Assert.AreEqual(mid, env.State());
            Assert.AreEqual(snap.wallet, env.Eco.Wallet);
            Assert.AreEqual(snap.maxHealthTier, env.Profile.Snapshot().maxHealthTier);
        }

        [Test]
        public void EC22_ReplayAfterRelaunch_RunScopeOnlyIds_Observed()
        {
            // Observation probe: ids that never touch the profile are run-scoped and are forgotten on relaunch
            // (runs are not resumable). Replaying a victory/finale-failed/death id for a vanished run must at least not change money.
            env = new Env();
            env.Eco.StartRun("r1");
            env.Eco.Payout("pay", 1000);
            env.Eco.NormalPathVictoryCommitted("vic", "r1");
            env.Eco.FinaleOutcomeCommitted("finF", "r1", FinaleOutcome.Failed);
            env.Eco.StartRun("r2");
            env.Eco.RunDeathForfeit("dth", "r2");
            long wallet = env.Eco.Wallet, debt = env.Eco.Debt;
            env.Launch();
            Assert.AreNotEqual(TransactionStatus.Applied, env.Eco.FinaleOutcomeCommitted("finF", "r1", FinaleOutcome.Failed).Status);
            Assert.AreNotEqual(TransactionStatus.Applied, env.Eco.RunDeathForfeit("dth", "r2").Status);
            Assert.AreNotEqual(TransactionStatus.Applied, env.Eco.NormalPathVictoryCommitted("vic", "r1").Status);
            Assert.AreEqual(wallet, env.Eco.Wallet);
            Assert.AreEqual(debt, env.Eco.Debt);
        }

        [Test]
        public void EC23_Persistence_SaveWritesVersion_NoTempLeft_BackupKept()
        {
            env = new Env();
            env.Eco.StartRun("r1");
            env.Eco.Payout("p1", 1000);
            var store = new FileProfileStore(env.Path);
            Assert.IsTrue(File.Exists(env.Path));
            StringAssert.Contains("\"schemaVersion\"", File.ReadAllText(env.Path));
            Assert.IsFalse(File.Exists(store.TempPath), "no temp file left after save");
            env.Eco.Payout("p2", 1000);
            Assert.IsTrue(File.Exists(store.BackupPath), "one backup kept");
            StringAssert.Contains("999950", File.ReadAllText(store.BackupPath), "backup holds the previous generation");
            StringAssert.Contains("999900", File.ReadAllText(env.Path));
        }

        [Test]
        public void EC24_StaleTempFile_IsNeverRead()
        {
            env = new Env();
            env.Eco.StartRun("r1");
            env.Eco.Payout("p1", 1000);
            var store = new FileProfileStore(env.Path);
            File.WriteAllText(store.TempPath, "{ \"schemaVersion\": 1, \"debt\": 1, \"wallet\": 99999999 }");
            env.Launch();
            Assert.AreEqual(999950, env.Eco.Debt);
            Assert.AreEqual(0, env.Eco.Wallet);
        }

        [Test]
        public void EC25_CorruptProfile_Quarantined_FreshWhenNoBackup()
        {
            env = new Env();
            File.WriteAllText(env.Path, "{ this is not json");
            env.Launch();
            var load = env.Profile.LastLoad;
            Assert.AreEqual(ProfileLoadOutcome.FreshAfterCorruption, load.Outcome);
            Assert.IsNotNull(load.QuarantinedPath);
            Assert.IsTrue(File.Exists(load.QuarantinedPath));
            StringAssert.EndsWith(".corrupt", load.QuarantinedPath);
            Assert.AreEqual("{ this is not json", File.ReadAllText(load.QuarantinedPath), "evidence preserved");
            Assert.IsFalse(File.Exists(env.Path), "corrupt file moved away");
            Assert.AreEqual(ProfileData.StartingDebt, env.Eco.Debt);
            Assert.AreEqual(0, env.Eco.Wallet);
            StringAssert.Contains("unreadable", load.Message);
        }

        [Test]
        public void EC26_CorruptProfile_RecoversFromBackup()
        {
            env = new Env();
            env.Eco.StartRun("r1");
            env.Eco.Payout("p1", 1000); // generation 1: debt 999950
            env.Eco.Payout("p2", 1000); // generation 2 (bak = gen 1)
            File.WriteAllText(env.Path, "garbage");
            env.Launch();
            Assert.AreEqual(ProfileLoadOutcome.RecoveredFromBackup, env.Profile.LastLoad.Outcome);
            Assert.AreEqual(999950, env.Eco.Debt);
            Assert.IsTrue(File.Exists(env.Profile.LastLoad.QuarantinedPath));
        }

        [Test]
        public void EC27_ProfileMissing_BackupPresent_Recovers()
        {
            env = new Env();
            env.Eco.StartRun("r1");
            env.Eco.Payout("p1", 1000);
            env.Eco.Payout("p2", 1000);
            File.Delete(env.Path);
            env.Launch();
            Assert.AreEqual(ProfileLoadOutcome.RecoveredFromBackup, env.Profile.LastLoad.Outcome);
            Assert.AreEqual(999950, env.Eco.Debt);
        }

        [Test]
        public void EC28_BothCorrupt_FreshProfile_BothQuarantined()
        {
            env = new Env();
            env.Eco.StartRun("r1");
            env.Eco.Payout("p1", 1000);
            env.Eco.Payout("p2", 1000);
            var store = new FileProfileStore(env.Path);
            File.WriteAllText(env.Path, "x");
            File.WriteAllText(store.BackupPath, "y");
            env.Launch();
            Assert.AreEqual(ProfileLoadOutcome.FreshAfterCorruption, env.Profile.LastLoad.Outcome);
            Assert.IsTrue(File.Exists(store.CorruptPath));
            Assert.IsTrue(File.Exists(store.BackupPath + ".corrupt"));
            Assert.AreEqual(ProfileData.StartingDebt, env.Eco.Debt);
        }

        [Test]
        public void EC29_SemanticallyBadProfiles_AreRejectedAsCorrupt_NotCrashes()
        {
            string[] bodies =
            {
                "{ \"schemaVersion\": 1, \"debt\": -5, \"wallet\": 0 }",
                "{ \"schemaVersion\": 1, \"debt\": 5, \"wallet\": -1 }",
                "{ \"schemaVersion\": 99, \"debt\": 5, \"wallet\": 0 }",
                "{ \"schemaVersion\": 0, \"debt\": 5, \"wallet\": 0 }",
                "{ \"schemaVersion\": 1, \"debt\": \"5\", \"wallet\": 0 }",
                "{ \"schemaVersion\": 1, \"debt\": 5 }",
                "[]",
                "",
                "{ \"schemaVersion\": 1, \"debt\": 99999999999999999999, \"wallet\": 0 }",
            };
            for (int i = 0; i < bodies.Length; i++)
            {
                env = new Env();
                File.WriteAllText(env.Path, bodies[i]);
                ProfileLoadResult r = null;
                Assert.DoesNotThrow(() => { env.Launch(); r = env.Profile.LastLoad; }, "body #" + i + " crashed the loader");
                Assert.AreEqual(ProfileLoadOutcome.FreshAfterCorruption, r.Outcome, "body #" + i);
                env.Cleanup();
            }
            env = null;
        }

        [Test]
        public void EC30_NullValuedFields_DoNotCrashLoader()
        {
            string[] bodies =
            {
                "{ \"schemaVersion\": 1, \"debt\": null, \"wallet\": 0 }",
                "{ \"schemaVersion\": 1, \"debt\": 5, \"wallet\": 0, \"ownedContracts\": null }",
                "{ \"schemaVersion\": 1, \"debt\": 5, \"wallet\": 0, \"appliedTransactionIds\": null }",
                "{ \"schemaVersion\": 1, \"debt\": 5, \"wallet\": 0, \"narrativeSeen\": null }",
                "{ \"schemaVersion\": 1, \"debt\": 5, \"wallet\": 0, \"luckTier\": null }",
                "{ \"schemaVersion\": 1, \"debt\": 5, \"wallet\": 0, \"finalUnlocked\": null }",
            };
            var crashed = new System.Collections.Generic.List<string>();
            for (int i = 0; i < bodies.Length; i++)
            {
                env = new Env();
                File.WriteAllText(env.Path, bodies[i]);
                try { env.Launch(); }
                catch (Exception ex) { crashed.Add(bodies[i] + " -> " + ex.GetType().Name); }
                env.Cleanup();
            }
            env = null;
            Assert.AreEqual(0, crashed.Count, "loader threw instead of quarantining: " + string.Join(" || ", crashed.ToArray()));
        }

        [Test]
        public void EC31_Utf8Bom_And_Unicode_TransactionIds_RoundTrip()
        {
            env = new Env();
            env.Eco.StartRun("résumé \"quoted\" \\ \n");
            env.Eco.Payout("id \"with\" \\ weird\tchars ü中", 1000);
            string json = File.ReadAllText(env.Path);
            File.WriteAllText(env.Path, "﻿" + json);
            env.Launch();
            Assert.AreEqual(ProfileLoadOutcome.Loaded, env.Profile.LastLoad.Outcome);
            Assert.IsTrue(env.Profile.HasTransaction("id \"with\" \\ weird\tchars ü中"));
            env.Eco.StartRun("zz");
            Assert.AreEqual(TransactionStatus.Duplicate, env.Eco.Payout("id \"with\" \\ weird\tchars ü中", 1000).Status);
        }

        [Test]
        public void EC32_SaveFailure_RejectsOperation_NoPartialState_IdNotConsumed()
        {
            string dir = Path.Combine(Path.GetTempPath(), "qa_g1_blocker_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string blocker = Path.Combine(dir, "iamafile");
            File.WriteAllText(blocker, "x");
            try
            {
                var profile = new ProfileService(new FileProfileStore(Path.Combine(blocker, "profile.json")));
                profile.Load();
                var eco = new EconomyService(profile, UpgradeCatalog.CreateTemp(), ContractCatalog.CreateTemp());
                eco.StartRun("r1");
                var r = eco.Payout("p1", 1000);
                Assert.AreEqual(TransactionStatus.Rejected, r.Status);
                Assert.AreEqual(RejectReason.SaveFailed, r.Reason);
                Assert.AreEqual(ProfileData.StartingDebt, eco.Debt, "debt must not change when the save failed");
                Assert.AreEqual(0, eco.CarriedCash, "carried cash must not be credited when the deduction could not be saved");
                Assert.IsFalse(profile.HasTransaction("p1"));
            }
            finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
        }

        // ---------- zero-cash penalty ----------

        [Test]
        public void EC33_ZeroCash_Penalty_SubstitutesTenPercentOfMax_RoundUp_MinOne()
        {
            env = new Env();
            env.Eco.StartRun("r1");
            int n = 0;
            Func<int, int, int> dmg = (max, cur) =>
            {
                var r = env.Eco.ApplyFinancialPenalty("pen" + (n++), 5000, max, cur);
                Assert.AreEqual(TransactionStatus.Applied, r.Status);
                Assert.AreEqual(0, r.CarriedCashDelta);
                return r.HealthPenalty == null ? 0 : r.HealthPenalty.Damage;
            };
            Assert.AreEqual(10, dmg(100, 100));
            Assert.AreEqual(10, dmg(100, 7), "basis is MaxHealth, not current Health (TEMP)");
            Assert.AreEqual(3, dmg(25, 25), "2.5 rounds up");
            Assert.AreEqual(10, dmg(95, 95), "9.5 rounds up");
            Assert.AreEqual(1, dmg(5, 5), "0.5 rounds up to 1");
            Assert.AreEqual(1, dmg(1, 1));
            Assert.AreEqual(20, dmg(200, 200));
            Assert.AreEqual(11, dmg(101, 101), "10.1 rounds up");
        }

        [Test]
        public void EC34_ZeroCash_Penalty_TempFlags_AndExactDecimalTenPercent()
        {
            env = new Env();
            env.Eco.StartRun("r1");
            var r = env.Eco.ApplyFinancialPenalty("p", 100, 100, 100);
            Assert.IsTrue(r.HealthPenalty.CanKill);
            Assert.IsTrue(r.HealthPenalty.IgnoresInvulnerability);
            Assert.IsFalse(r.HealthPenalty.StartsInvulnerability);
            Assert.AreEqual(10, r.HealthPenalty.Damage, "binary float 100*0.1 would round up to 11; decimal must give 10");
            Assert.AreEqual(0, r.HealthPenalty.Damage - 10);
            for (int max = 10; max <= 1000; max += 10)
            {
                var e2 = env.Eco.ApplyFinancialPenalty("m" + max, 1, max, max);
                Assert.AreEqual(max / 10, e2.HealthPenalty.Damage, "max " + max);
            }
        }

        [Test]
        public void EC35_Penalty_WithEnoughCash_TakesCash_NoHealth()
        {
            env = new Env();
            env.Eco.StartRun("r1");
            env.Eco.Payout("p", 10000); // carried 9500
            var r = env.Eco.ApplyFinancialPenalty("pen", 2000, 100, 100);
            Assert.AreEqual(-2000, r.CarriedCashDelta);
            Assert.IsNull(r.HealthPenalty);
            Assert.AreEqual(7500, env.Eco.CarriedCash);
            var exact = env.Eco.ApplyFinancialPenalty("pen2", 7500, 100, 100);
            Assert.AreEqual(0, env.Eco.CarriedCash);
            Assert.IsNull(exact.HealthPenalty, "cash exactly covers the penalty: no Health damage");
        }

        [Test]
        public void EC36_Penalty_PartialShortfall_ApprovedDefault_CashThenHealth_NoNegative()
        {
            // Updated at G2 by Engineering: the HCD approved the partial-cash rule (Decision 2), superseding the G1 TEMP
            // default (TakeAvailableCashOnly) this test originally pinned.
            env = new Env();
            env.Eco.StartRun("r1");
            env.Eco.Payout("p", 1000); // carried 950
            var r = env.Eco.ApplyFinancialPenalty("pen", 5000, 100, 100);
            Assert.AreEqual(0, env.Eco.CarriedCash);
            Assert.AreEqual(-950, r.CarriedCashDelta);
            Assert.AreEqual(9, r.HealthPenalty.Damage, "ceil(10 x 4050 / 5000) = ceil(8.1)");
        }

        [Test]
        public void EC37_Penalty_ShortfallPolicies_Configurable()
        {
            var cfg = new EconomyConfig { Shortfall = ShortfallPolicy.HealthPenaltyInstead };
            env = new Env(cfg);
            env.Eco.StartRun("r1");
            env.Eco.Payout("p", 1000);
            var r = env.Eco.ApplyFinancialPenalty("pen", 5000, 100, 100);
            Assert.AreEqual(0, r.CarriedCashDelta, "HealthPenaltyInstead keeps the cash");
            Assert.AreEqual(950, env.Eco.CarriedCash);
            Assert.AreEqual(10, r.HealthPenalty.Damage);
            env.Cleanup();

            cfg = new EconomyConfig { Shortfall = ShortfallPolicy.TakeCashThenProportionalHealth };
            env = new Env(cfg);
            env.Eco.StartRun("r1");
            env.Eco.Payout("p", 1000); // 950
            var r2 = env.Eco.ApplyFinancialPenalty("pen", 1900, 100, 100); // half covered
            Assert.AreEqual(0, env.Eco.CarriedCash);
            Assert.AreEqual(5, r2.HealthPenalty.Damage, "half of 10%");
        }

        [Test]
        public void EC38_Penalty_Config_CanKillFalse_CapsDamage()
        {
            var cfg = new EconomyConfig();
            cfg.Penalty.CanKill = false;
            env = new Env(cfg);
            env.Eco.StartRun("r1");
            var r = env.Eco.ApplyFinancialPenalty("pen", 100, 100, 4);
            Assert.AreEqual(3, r.HealthPenalty.Damage, "leaves 1 Health");
            Assert.IsFalse(r.HealthPenalty.CanKill);
            var r2 = env.Eco.ApplyFinancialPenalty("pen2", 100, 100, 1);
            Assert.IsNull(r2.HealthPenalty, "no damage possible at 1 Health when it cannot kill");
        }

        // ---------- shop ----------

        [Test]
        public void EC39_Shop_Upgrade_DebitsWallet_TiersAndMaxTier_InsufficientNoConsume()
        {
            env = new Env();
            env.Profile.Commit(null, d => d.wallet = 3400);
            Assert.AreEqual(TransactionStatus.Applied, env.Eco.PurchaseUpgrade("u1", UpgradeType.MaxHealth).Status);
            Assert.AreEqual(2400, env.Eco.Wallet);
            Assert.AreEqual(TransactionStatus.Rejected, env.Eco.PurchaseUpgrade("u2", UpgradeType.MaxHealth).Status, "tier 2 costs 2500, wallet 2400");
            Assert.AreEqual(2400, env.Eco.Wallet);
            env.Profile.Commit(null, d => d.wallet = 100000);
            Assert.AreEqual(TransactionStatus.Applied, env.Eco.PurchaseUpgrade("u2", UpgradeType.MaxHealth).Status);
            Assert.AreEqual(TransactionStatus.Applied, env.Eco.PurchaseUpgrade("u3", UpgradeType.MaxHealth).Status);
            Assert.AreEqual(100000 - 2500 - 5000, env.Eco.Wallet);
            Assert.AreEqual(RejectReason.MaxTier, env.Eco.PurchaseUpgrade("u4", UpgradeType.MaxHealth).Reason);
            Assert.AreEqual(3, env.Profile.Snapshot().maxHealthTier);
        }

        [Test]
        public void EC40_Shop_Insufficient_Rejected_NoChange_IdReusable()
        {
            env = new Env();
            env.Profile.Commit(null, d => d.wallet = 500);
            string before = env.State();
            var r = env.Eco.PurchaseUpgrade("u1", UpgradeType.MaxHealth);
            AssertNoChange(env, before, r, TransactionStatus.Rejected, "insufficient wallet");
            Assert.AreEqual(RejectReason.InsufficientFunds, r.Reason);
            Assert.AreEqual(0, env.Profile.Snapshot().maxHealthTier);
            env.Profile.Commit(null, d => d.wallet = 1000);
            Assert.AreEqual(TransactionStatus.Applied, env.Eco.PurchaseUpgrade("u1", UpgradeType.MaxHealth).Status);
            Assert.AreEqual(0, env.Eco.Wallet);
        }

        [Test]
        public void EC41_Shop_MaxTier_Rejected_ContractOwnedRejected_UnknownRejected()
        {
            env = new Env();
            env.Profile.Commit(null, d => { d.wallet = 100000; d.luckTier = 3; });
            Assert.AreEqual(RejectReason.MaxTier, env.Eco.PurchaseUpgrade("u", UpgradeType.Luck).Reason);
            Assert.AreEqual(TransactionStatus.Applied, env.Eco.PurchaseContract("c1", "temp_contract_protection").Status);
            Assert.AreEqual(RejectReason.AlreadyOwned, env.Eco.PurchaseContract("c2", "temp_contract_protection").Reason);
            Assert.AreEqual(RejectReason.UnknownItem, env.Eco.PurchaseContract("c3", "nope").Reason);
            Assert.AreEqual(94000, env.Eco.Wallet);
            var mods = env.Eco.GetRunStartModifiers();
            Assert.AreEqual(1, mods.ProtectionCharges);
            Assert.AreEqual(3, mods.PermanentLuck);
        }

        [Test]
        public void EC42_Shop_Tier_Flows_Into_RunStartModifiers_MaxHealthBonus()
        {
            env = new Env();
            env.Profile.Commit(null, d => d.wallet = 100000);
            env.Eco.PurchaseUpgrade("a", UpgradeType.MaxHealth);
            Assert.AreEqual(10, env.Eco.GetRunStartModifiers().MaxHealthBonus);
            env.Eco.PurchaseUpgrade("b", UpgradeType.MaxHealth);
            Assert.AreEqual(20, env.Eco.GetRunStartModifiers().MaxHealthBonus, "cumulative value, not per-tier increment");
            env.Eco.PurchaseUpgrade("c", UpgradeType.MovementSpeed);
            Assert.AreEqual(1.05, env.Eco.GetRunStartModifiers().MoveSpeedMultiplier, 1e-9);
            env.Launch();
            Assert.AreEqual(20, env.Eco.GetRunStartModifiers().MaxHealthBonus, "persisted");
        }

        [Test]
        public void EC43_Shop_NegativeTierInProfile_DoesNotCrashPurchase()
        {
            env = new Env();
            env.Profile.Commit(null, d => { d.wallet = 100000; d.maxHealthTier = -3; });
            TransactionResult r = null;
            Assert.DoesNotThrow(() => r = env.Eco.PurchaseUpgrade("u", UpgradeType.MaxHealth), "negative tier from a hand-edited profile must not throw");
            Assert.IsNotNull(r);
        }

        [Test]
        public void EC44_StarterCash_Contract_ForfeitedOnDeath_BankedOnVictory()
        {
            env = new Env();
            env.Profile.Commit(null, d => d.ownedContracts.Add("temp_contract_starter_cash"));
            env.Eco.StartRun("r1");
            Assert.AreEqual(500, env.Eco.CarriedCash);
            env.Eco.RunDeathForfeit("d", "r1");
            Assert.AreEqual(0, env.Eco.Wallet, "starter cash forfeited with the run");
            env.Eco.StartRun("r2");
            env.Eco.NormalPathVictoryCommitted("v", "r2");
            Assert.AreEqual(500, env.Eco.Wallet);
        }

        // ---------- invariants fuzz ----------

        [Test]
        public void EC45_Fuzz_LedgerInvariants_And_RelaunchEquivalence()
        {
            var rnd = new Random(2026);
            for (int round = 0; round < 15; round++)
            {
                env = new Env();
                long lastDebt = env.Eco.Debt;
                bool unlocked = false;
                int tx = 0, run = 0;
                string runId = null;
                bool runOpen = false;
                for (int i = 0; i < 120; i++)
                {
                    string id = "t" + (tx++);
                    switch (rnd.Next(11))
                    {
                        case 0: if (!runOpen) { runId = "r" + (run++); runOpen = env.Eco.StartRun(runId).Status == TransactionStatus.Applied; } break;
                        case 1: env.Eco.Payout(id, rnd.Next(-5, 4000)); break;
                        case 2: env.Eco.Repay(id, rnd.Next(-5, 3000)); break;
                        case 3: env.Eco.Spend(id, rnd.Next(-5, 500)); break;
                        case 4: env.Eco.ApplyFinancialPenalty(id, rnd.Next(-5, 2000), 100, 100); break;
                        case 5: if (runId != null && env.Eco.NormalPathVictoryCommitted(id, runId).IsApplied) runOpen = false; break;
                        case 6: if (runId != null && env.Eco.RunDeathForfeit(id, runId).IsApplied) runOpen = false; break;
                        case 7: if (runId != null) env.Eco.FinaleOutcomeCommitted(id, runId, rnd.Next(2) == 0 ? FinaleOutcome.Won : FinaleOutcome.Failed); break;
                        case 8: env.Eco.PurchaseUpgrade(id, (UpgradeType)rnd.Next(3)); break;
                        case 9: env.Eco.Payout("t" + rnd.Next(0, Math.Max(1, tx)), 100); break; // random replays
                        default:
                            if (rnd.Next(4) == 0) { env.Launch(); runOpen = false; runId = null; }
                            break;
                    }
                    Assert.LessOrEqual(env.Eco.Debt, lastDebt, "debt increased");
                    Assert.GreaterOrEqual(env.Eco.Debt, 0);
                    Assert.GreaterOrEqual(env.Eco.Wallet, 0);
                    Assert.GreaterOrEqual(env.Eco.CarriedCash, 0);
                    if (env.Eco.Debt == 0) Assert.IsTrue(env.Eco.FinalUnlocked, "debt 0 must unlock the final");
                    if (unlocked) Assert.IsTrue(env.Eco.FinalUnlocked, "unlock cleared");
                    unlocked = env.Eco.FinalUnlocked;
                    lastDebt = env.Eco.Debt;
                }
                long debt = env.Eco.Debt, wallet = env.Eco.Wallet; bool fu = env.Eco.FinalUnlocked, fw = env.Eco.FinaleWon;
                env.Launch();
                Assert.AreEqual(debt, env.Eco.Debt, "reload debt");
                Assert.AreEqual(wallet, env.Eco.Wallet, "reload wallet");
                Assert.AreEqual(fu, env.Eco.FinalUnlocked);
                Assert.AreEqual(fw, env.Eco.FinaleWon);
                env.Cleanup();
            }
            env = null;
        }
    }
}
