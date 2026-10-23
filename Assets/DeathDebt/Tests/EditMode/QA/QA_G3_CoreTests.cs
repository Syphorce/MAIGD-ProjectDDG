using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using DeathDebt.Core.Economy;
using DeathDebt.Core.Profile;
using DeathDebt.Core.Progression;
using DeathDebt.Core.Run;
using NUnit.Framework;

// Independent QA (G3, Persistent Meta-Loop). Pure C# — NO UnityEngine — so this exact file also compiles in the external
// dotnet harness (Gate evidence folder). Derived from the HCD G3 authorization, GDD Rev 2 §12.4 (M2-T08/T09/T10/T11/T16/T17/
// T25) and Docs/Engineering/G3_Interface_Contract.md. Every file test uses its own temp directory, never the player profile.
namespace DeathDebt.Tests.QA
{
    /// <summary>Fault-injecting store: fails the next N saves, every save, or saves matching a predicate (IOException).</summary>
    internal sealed class QA_G3_FaultStore : IProfileStore
    {
        readonly IProfileStore inner;
        public int FailNext;
        public bool AlwaysFail;
        public Func<ProfileData, bool> FailWhen;
        public int SaveCalls, Failures, Successes;

        public QA_G3_FaultStore(IProfileStore inner) { this.inner = inner; }

        public ProfileLoadResult Load() { return inner.Load(); }

        public void Save(ProfileData data)
        {
            SaveCalls++;
            bool fail = AlwaysFail || (FailWhen != null && FailWhen(data));
            if (!fail && FailNext > 0) { FailNext--; fail = true; }
            if (fail)
            {
                Failures++;
                throw new IOException("QA injected save failure #" + Failures);
            }
            inner.Save(data);
            Successes++;
        }
    }

    /// <summary>A profile on disk in a temp folder, behind a fault store, with the G3 catalogs (values of Progression.asset).</summary>
    internal sealed class QA_G3_Env : IDisposable
    {
        public readonly string Dir;
        public readonly string FilePath;
        public FileProfileStore File;
        public QA_G3_FaultStore Fault;
        public ProfileService Profile;
        public EconomyService Eco;
        public readonly EconomyConfig Config = new EconomyConfig();
        public readonly RunBalance Balance = new RunBalance();
        public readonly UpgradeCatalog Up = Upgrades();
        public readonly ContractCatalog Con = Contracts();

        public const string Reprieve = "contract_reprieve";
        public const string OpeningCredit = "contract_opening_credit";

        public QA_G3_Env(long? wallet = null, long? debt = null)
        {
            Dir = Path.Combine(Path.GetTempPath(), "qa_g3_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Dir);
            FilePath = Path.Combine(Dir, "profiles", "profile.json");
            Open();
            Profile.Save();
            if (wallet.HasValue || debt.HasValue)
                Profile.Commit(null, d =>
                {
                    if (wallet.HasValue) d.wallet = wallet.Value;
                    if (debt.HasValue) d.debt = debt.Value;
                });
        }

        /// <summary>(Re)opens the profile from disk with a new store/service/economy: a process relaunch.</summary>
        public ProfileLoadResult Open()
        {
            File = new FileProfileStore(FilePath) { RetryDelay = null };
            Fault = new QA_G3_FaultStore(File);
            Profile = new ProfileService(Fault) { RetryDelay = null };
            var r = Profile.Load();
            Eco = new EconomyService(Profile, Up, Con, Config);
            return r;
        }

        /// <summary>What a fresh process would read from disk right now (independent of the live service).</summary>
        public ProfileData Disk()
        {
            var p = new ProfileService(new FileProfileStore(FilePath) { RetryDelay = null });
            p.Load();
            return p.Snapshot();
        }

        public string DiskText() { return System.IO.File.Exists(FilePath) ? System.IO.File.ReadAllText(FilePath) : "<missing>"; }

        public RunSession NewRun(string runId, params MinigameTerms[] path)
        {
            var mods = Eco.GetRunStartModifiers();
            return new RunSession(Eco, Config, Balance, path, runId, mods.PermanentLuck);
        }

        public static UpgradeCatalog Upgrades()
        {
            var c = new UpgradeCatalog();
            c.SetTiers(UpgradeType.MovementSpeed, new UpgradeTier(1000, 0.05), new UpgradeTier(2500, 0.10), new UpgradeTier(5000, 0.15));
            c.SetTiers(UpgradeType.MaxHealth, new UpgradeTier(1000, 10), new UpgradeTier(2500, 20), new UpgradeTier(5000, 30));
            c.SetTiers(UpgradeType.Luck, new UpgradeTier(1000, 1), new UpgradeTier(2500, 2), new UpgradeTier(5000, 3));
            return c;
        }

        public static ContractCatalog Contracts()
        {
            var c = new ContractCatalog();
            c.Add(new ContractDefinition { Id = Reprieve, DisplayName = "Contract Reprieve", Price = 6000, Effects = { new ContractEffect(ContractEffectType.ProtectionCharge, 1) } });
            c.Add(new ContractDefinition { Id = OpeningCredit, DisplayName = "Opening Credit", Price = 3000, Effects = { new ContractEffect(ContractEffectType.StarterCash, 500) } });
            return c;
        }

        public static int CountId(ProfileData d, string id) { return d.appliedTransactionIds.Count(x => x == id); }

        public void Dispose()
        {
            try { Directory.Delete(Dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    internal static class QA_G3_Terms
    {
        public static MinigameTerms Ok(long payout) { return new MinigameTerms { Name = "mg", Payout = payout, Penalty = PenaltyKind.None }; }

        /// <summary>The four G2 minigames' current payouts (Assets/DeathDebt/Levels/G2/*.asset; checked by QA_G3_EditorTests).</summary>
        public static MinigameTerms[] G2Path()
        {
            return QA_G3_EconomyDiagnostic.Payouts.Select(p => Ok(p)).ToArray();
        }

        /// <summary>Intro → Live → Resolve (success) → CompleteResolve with full Health.</summary>
        public static void Clear(RunSession s)
        {
            Assert.AreEqual(RunPhase.MinigameIntro, s.Phase);
            Assert.IsTrue(s.BeginLive());
            var res = s.ResolveObjective(true, 100, 100);
            Assert.IsNotNull(res);
            Assert.IsFalse(res.Pending, "payout should have saved");
            s.CompleteResolve(100);
        }
    }

    // =====================================================================================================================
    // A. Persistence / transaction integrity
    // =====================================================================================================================

    public class QA_G3_PersistenceTests
    {
        QA_G3_Env env;

        [TearDown]
        public void TearDown() { if (env != null) env.Dispose(); env = null; }

        // ---- A1 save / relaunch ----

        [Test]
        public void P01_Relaunch_RestoresDebtWalletTiersAndContracts()
        {
            env = new QA_G3_Env(wallet: 20000);
            var s = env.NewRun("r1", QA_G3_Terms.Ok(40000), QA_G3_Terms.Ok(15000));
            Assert.IsTrue(s.Start().IsApplied);
            QA_G3_Terms.Clear(s);                     // debt -2000, carried 38000
            Assert.IsTrue(s.Repay(10000).IsApplied);  // debt -10000
            Assert.IsTrue(s.ContinueToNext());
            QA_G3_Terms.Clear(s);                     // debt -750, victory banks 28000 + 14250
            Assert.AreEqual(RunOutcome.NormalPathVictory, s.Outcome);
            Assert.IsTrue(env.Eco.PurchaseUpgradeTier(UpgradeType.MaxHealth, 1).IsApplied);
            Assert.IsTrue(env.Eco.PurchaseUpgradeTier(UpgradeType.Luck, 1).IsApplied);
            Assert.IsTrue(env.Eco.PurchaseUpgradeTier(UpgradeType.MovementSpeed, 1).IsApplied);
            Assert.IsTrue(env.Eco.PurchaseUpgradeTier(UpgradeType.MovementSpeed, 2).IsApplied);
            Assert.IsTrue(env.Eco.PurchaseContract(QA_G3_Env.Reprieve).IsApplied);
            long debt = env.Eco.Debt, wallet = env.Eco.Wallet;
            Assert.AreEqual(1000000 - 2000 - 10000 - 750, debt);
            Assert.AreEqual(20000 + 28000 + 14250 - 1000 - 1000 - 1000 - 2500 - 6000, wallet);

            var load = env.Open(); // relaunch: brand-new store, service and economy over the same file
            Assert.AreEqual(ProfileLoadOutcome.Loaded, load.Outcome, load.Message);
            Assert.AreEqual(debt, env.Eco.Debt, "debt restored");
            Assert.AreEqual(wallet, env.Eco.Wallet, "wallet restored");
            var p = env.Profile.Snapshot();
            Assert.AreEqual(1, p.maxHealthTier);
            Assert.AreEqual(1, p.luckTier);
            Assert.AreEqual(2, p.movementSpeedTier);
            CollectionAssert.AreEquivalent(new[] { QA_G3_Env.Reprieve }, p.ownedContracts);
            var m = env.Eco.GetRunStartModifiers();
            Assert.AreEqual(10, m.MaxHealthBonus);
            Assert.AreEqual(1, m.PermanentLuck);
            Assert.AreEqual(1.10, m.MoveSpeedMultiplier, 1e-9);
            Assert.AreEqual(1, m.ProtectionCharges);
            Assert.AreEqual(0, m.StarterCash);
        }

        // ---- A2 transient / permanent save failure ----

        [Test]
        public void P02_TransientSaveFailure_WithinRetryBudget_AppliedOnceAndDurable()
        {
            env = new QA_G3_Env(wallet: 10000);
            int calls = env.Fault.SaveCalls;
            env.Fault.FailNext = 2; // SaveAttempts = 3 (contract §2.3)
            var r = env.Eco.PurchaseContract(QA_G3_Env.OpeningCredit);
            Assert.IsTrue(r.IsApplied, "2 transient failures are absorbed by the bounded retry: " + r.Reason);
            Assert.AreEqual(3, env.Fault.SaveCalls - calls, "exactly 3 attempts");
            Assert.IsNull(env.Profile.LastSaveError);
            var disk = env.Disk();
            Assert.AreEqual(7000, disk.wallet, "charged once, on disk");
            CollectionAssert.Contains(disk.ownedContracts, QA_G3_Env.OpeningCredit);
            Assert.AreEqual(1, QA_G3_Env.CountId(disk, EconomyService.ContractTransactionId(QA_G3_Env.OpeningCredit)));
        }

        [Test]
        public void P03_SaveFailsBeyondBudget_PurchaseRollsBack_IdNotConsumed_SucceedsLater()
        {
            env = new QA_G3_Env(wallet: 5000);
            string before = env.DiskText();
            int calls = env.Fault.SaveCalls;
            env.Fault.FailNext = 3;
            var r = env.Eco.PurchaseUpgradeTier(UpgradeType.MaxHealth, 1);
            Assert.AreEqual(TransactionStatus.Rejected, r.Status, "never reported Applied before saved");
            Assert.AreEqual(RejectReason.SaveFailed, r.Reason);
            Assert.AreEqual(0, r.WalletDelta);
            Assert.AreEqual(3, env.Fault.SaveCalls - calls, "bounded retry: 3 attempts then give up");
            Assert.AreEqual(5000, env.Eco.Wallet, "no money moved");
            Assert.AreEqual(0, env.Profile.Snapshot().maxHealthTier, "no tier granted");
            Assert.IsFalse(env.Profile.HasTransaction(EconomyService.UpgradeTransactionId(UpgradeType.MaxHealth, 1)), "id not consumed");
            Assert.AreEqual(before, env.DiskText(), "file unchanged");

            var again = env.Eco.PurchaseUpgradeTier(UpgradeType.MaxHealth, 1);
            Assert.IsTrue(again.IsApplied, "same request succeeds once saving works: " + again.Reason);
            Assert.AreEqual(4000, env.Eco.Wallet);
            Assert.AreEqual(TransactionStatus.Duplicate, env.Eco.PurchaseUpgradeTier(UpgradeType.MaxHealth, 1).Status);
            Assert.AreEqual(4000, env.Disk().wallet);
            Assert.AreEqual(1, env.Disk().maxHealthTier);
        }

        [Test]
        public void P04_AlwaysFailingStore_NothingIsEverReportedApplied_FileUnchanged()
        {
            env = new QA_G3_Env(wallet: 50000);
            var s = env.NewRun("r1", QA_G3_Terms.Ok(40000), QA_G3_Terms.Ok(15000));
            Assert.IsTrue(s.Start().IsApplied);
            string before = env.DiskText();
            int okBefore = env.Fault.Successes;
            env.Fault.AlwaysFail = true;

            Assert.IsTrue(s.BeginLive());
            var res = s.ResolveObjective(true, 100, 100);
            Assert.IsTrue(res.Pending, "payout held pending");
            Assert.AreNotEqual(TransactionStatus.Applied, res.Transaction.Status);
            foreach (var t in new[] { UpgradeType.MovementSpeed, UpgradeType.MaxHealth, UpgradeType.Luck })
                Assert.AreEqual(RejectReason.SaveFailed, env.Eco.PurchaseUpgradeTier(t, 1).Reason, t.ToString());
            Assert.AreEqual(RejectReason.SaveFailed, env.Eco.PurchaseContract(QA_G3_Env.Reprieve).Reason);
            Assert.AreEqual(RejectReason.SaveFailed, env.Eco.PurchaseContract(QA_G3_Env.OpeningCredit).Reason);
            for (int i = 0; i < 25; i++)
            {
                var rr = s.RetryPendingCommit();
                Assert.AreEqual(RejectReason.SaveFailed, rr.Reason);
            }
            Assert.AreEqual(PendingCommit.Payout, s.Pending);
            Assert.AreEqual(50000, env.Eco.Wallet);
            Assert.AreEqual(1000000, env.Eco.Debt);
            Assert.AreEqual(0, env.Eco.CarriedCash, "payout not credited before it is saved");
            Assert.AreEqual(before, env.DiskText(), "file never changed");
            Assert.AreEqual(okBefore, env.Fault.Successes, "no save succeeded while the store was failing");
        }

        [Test]
        public void P05_PayoutSaveFails_HeldPending_NoAbandon_RetryAppliesExactlyOnceUnderSameId()
        {
            env = new QA_G3_Env();
            var s = env.NewRun("r1", QA_G3_Terms.Ok(15000), QA_G3_Terms.Ok(20000));
            Assert.IsTrue(s.Start().IsApplied);
            Assert.IsTrue(s.BeginLive());
            env.Fault.AlwaysFail = true;
            var res = s.ResolveObjective(true, 100, 100);
            Assert.IsTrue(res.Pending);
            Assert.AreEqual(PendingCommit.Payout, s.Pending);
            Assert.AreEqual(RejectReason.SaveFailed, res.Transaction.Reason);
            Assert.AreEqual(0, s.CarriedCash);
            Assert.AreEqual(1000000, s.Debt);

            Assert.IsNull(s.CompleteResolve(100), "CompleteResolve refuses while pending");
            Assert.AreEqual(RunPhase.Resolve, s.Phase);
            var died = s.PlayerDied("abandon");
            Assert.IsNotNull(died);
            Assert.AreEqual(TransactionStatus.Rejected, died.Status, "a pending payout can't be abandoned");
            Assert.AreEqual(RejectReason.CommitPending, died.Reason);
            Assert.AreEqual(RunOutcome.None, s.Outcome);
            Assert.AreEqual(RejectReason.WrongPhase, s.ClaimChest("chest", "C01").Reason, "nothing else commits meanwhile");

            int calls = env.Fault.SaveCalls;
            for (int i = 0; i < 20; i++)
            {
                var rr = s.RetryPendingCommit();
                Assert.AreEqual(TransactionStatus.Rejected, rr.Status);
                Assert.AreEqual(RejectReason.SaveFailed, rr.Reason);
                Assert.AreEqual(PendingCommit.Payout, s.Pending);
            }
            Assert.AreEqual(60, env.Fault.SaveCalls - calls, "each retry is bounded (3 attempts)");

            env.Fault.AlwaysFail = false;
            var ok = s.RetryPendingCommit();
            Assert.IsTrue(ok.IsApplied, ok.Status + "/" + ok.Reason);
            Assert.AreEqual("run:r1:mg0:payout", ok.TransactionId, "same id");
            Assert.AreEqual(-750, ok.DebtDelta);
            Assert.AreEqual(PendingCommit.None, s.Pending);
            Assert.IsNull(s.RetryPendingCommit(), "nothing left to retry");
            Assert.AreEqual(14250, s.CarriedCash, "credited exactly once");
            Assert.AreEqual(999250, s.Debt);
            Assert.AreEqual(15000, s.Stats.PayoutsGross);
            Assert.AreEqual(750, s.Stats.AutomaticDeductions);
            Assert.AreEqual(TransactionStatus.Duplicate, env.Eco.Payout("run:r1:mg0:payout", 15000).Status);
            Assert.AreEqual(14250, s.CarriedCash);

            var disk = env.Disk();
            Assert.AreEqual(999250, disk.debt);
            Assert.AreEqual(1, QA_G3_Env.CountId(disk, "run:r1:mg0:payout"));
            Assert.IsNull(s.CompleteResolve(100));
            Assert.AreEqual(RunPhase.Intermission, s.Phase, "run continues as if the first save had worked");
        }

        [Test]
        public void P06_VictoryBankSaveFails_HeldPending_NoAbandon_RetryBanksExactlyOnce()
        {
            env = new QA_G3_Env();
            var s = env.NewRun("r1", QA_G3_Terms.Ok(15000));
            Assert.IsTrue(s.Start().IsApplied);
            Assert.IsTrue(s.BeginLive());
            Assert.IsFalse(s.ResolveObjective(true, 100, 100).Pending);
            env.Fault.AlwaysFail = true;
            var v = s.CompleteResolve(100);
            Assert.IsNotNull(v);
            Assert.AreEqual(RejectReason.SaveFailed, v.Reason);
            Assert.AreEqual(PendingCommit.Victory, s.Pending);
            Assert.AreEqual(RunOutcome.None, s.Outcome, "not reported as a victory before it is saved");
            Assert.AreEqual(RunPhase.Resolve, s.Phase);
            Assert.AreEqual(0, env.Eco.Wallet);
            Assert.AreEqual(14250, s.CarriedCash, "carried cash kept for the retry");
            Assert.AreEqual(RejectReason.CommitPending, s.PlayerDied("abandon").Reason);
            Assert.IsNull(s.CompleteResolve(100));

            for (int i = 0; i < 15; i++) Assert.AreEqual(RejectReason.SaveFailed, s.RetryPendingCommit().Reason);
            Assert.AreEqual(PendingCommit.Victory, s.Pending);

            env.Fault.AlwaysFail = false;
            var ok = s.RetryPendingCommit();
            Assert.IsTrue(ok.IsApplied, ok.Reason.ToString());
            Assert.AreEqual("run:r1:victory", ok.TransactionId);
            Assert.AreEqual(14250, ok.WalletDelta);
            Assert.AreEqual(RunOutcome.NormalPathVictory, s.Outcome);
            Assert.AreEqual(RunPhase.RunResult, s.Phase);
            Assert.AreEqual(14250, env.Eco.Wallet);
            Assert.AreEqual(0, env.Eco.CarriedCash);
            Assert.IsNull(s.RetryPendingCommit());
            Assert.IsNull(s.PlayerDied("late"), "terminal: a late death is ignored");
            Assert.AreEqual(TransactionStatus.Duplicate, env.Eco.NormalPathVictoryCommitted("run:r1:victory", "r1").Status);
            var disk = env.Disk();
            Assert.AreEqual(14250, disk.wallet);
            Assert.AreEqual(1, QA_G3_Env.CountId(disk, "run:r1:victory"));
        }

        [Test]
        public void P07_RepaySaveFails_RollsBack_ChoiceStaysOpen_RepayLaterSucceeds()
        {
            env = new QA_G3_Env();
            var s = env.NewRun("r1", QA_G3_Terms.Ok(40000), QA_G3_Terms.Ok(15000));
            Assert.IsTrue(s.Start().IsApplied);
            QA_G3_Terms.Clear(s);
            Assert.AreEqual(RunPhase.Intermission, s.Phase);
            env.Fault.AlwaysFail = true;
            var r = s.Repay(10000);
            Assert.AreEqual(RejectReason.SaveFailed, r.Reason);
            Assert.AreEqual(0, r.DebtDelta);
            Assert.AreEqual(PrimaryChoice.None, s.Choice, "choice stays open");
            Assert.AreEqual(38000, s.CarriedCash, "no money moved");
            Assert.AreEqual(998000, s.Debt);
            Assert.AreEqual(0, env.Eco.RunLuck, "no Luck for an unsaved repay");
            Assert.AreEqual(998000, env.Disk().debt);

            env.Fault.AlwaysFail = false;
            var ok = s.Repay(10000);
            Assert.IsTrue(ok.IsApplied, ok.Reason.ToString());
            Assert.AreEqual("run:r1:i0:primary", ok.TransactionId);
            Assert.AreEqual(28000, s.CarriedCash);
            Assert.AreEqual(988000, env.Disk().debt);
            Assert.AreEqual(RejectReason.ChoiceAlreadyMade, s.Repay(10000).Reason);
        }

        // ---- A3 duplicates (also after relaunch) ----

        [Test]
        public void D01_ReplayedPayoutId_AfterRelaunch_IsDuplicate_NoDebtChange()
        {
            env = new QA_G3_Env();
            var s = env.NewRun("r1", QA_G3_Terms.Ok(15000), QA_G3_Terms.Ok(15000));
            Assert.IsTrue(s.Start().IsApplied);
            QA_G3_Terms.Clear(s);
            Assert.AreEqual(TransactionStatus.Duplicate, env.Eco.Payout("run:r1:mg0:payout", 15000).Status, "same id twice");
            Assert.AreEqual(999250, env.Eco.Debt);

            env.Open();
            Assert.IsTrue(env.Eco.StartRun("r1").IsApplied);
            var dup = env.Eco.Payout("run:r1:mg0:payout", 15000);
            Assert.AreEqual(TransactionStatus.Duplicate, dup.Status, "persisted id is still a duplicate after relaunch");
            Assert.AreEqual(999250, env.Eco.Debt);
            Assert.AreEqual(0, env.Eco.CarriedCash);
        }

        [Test]
        public void D02_DoubleConfirmSameShopTier_SecondIsDuplicate_ChargedOnce_AlsoAfterRelaunch()
        {
            env = new QA_G3_Env(wallet: 10000);
            Assert.IsTrue(env.Eco.PurchaseUpgradeTier(UpgradeType.Luck, 1).IsApplied);
            var second = env.Eco.PurchaseUpgradeTier(UpgradeType.Luck, 1);
            Assert.AreEqual(TransactionStatus.Duplicate, second.Status);
            Assert.AreEqual(0, second.WalletDelta);
            Assert.AreEqual(9000, env.Eco.Wallet);
            Assert.AreEqual(1, env.Profile.Snapshot().luckTier, "tier +1 only");
            Assert.AreEqual(RejectReason.StaleRequest, env.Eco.PurchaseUpgradeTier(UpgradeType.Luck, 3).Reason, "skipping a tier");

            env.Open();
            Assert.AreEqual(TransactionStatus.Duplicate, env.Eco.PurchaseUpgradeTier(UpgradeType.Luck, 1).Status);
            Assert.AreEqual(9000, env.Eco.Wallet);
            Assert.AreEqual(1, env.Profile.Snapshot().luckTier);
            Assert.AreEqual(1, QA_G3_Env.CountId(env.Disk(), EconomyService.UpgradeTransactionId(UpgradeType.Luck, 1)));
        }

        [Test]
        public void D03_DuplicateContractPurchase_ChargedOnce_AlsoAfterRelaunch()
        {
            env = new QA_G3_Env(wallet: 10000);
            Assert.IsTrue(env.Eco.PurchaseContract(QA_G3_Env.Reprieve).IsApplied);
            Assert.IsFalse(env.Eco.PurchaseContract(QA_G3_Env.Reprieve).IsApplied);
            Assert.AreEqual(4000, env.Eco.Wallet);
            env.Open();
            var r = env.Eco.PurchaseContract(QA_G3_Env.Reprieve);
            Assert.IsTrue(r.IsDuplicate || r.Reason == RejectReason.AlreadyOwned, r.Status + "/" + r.Reason);
            Assert.AreEqual(4000, env.Eco.Wallet);
            Assert.AreEqual(1, env.Profile.Snapshot().ownedContracts.Count(c => c == QA_G3_Env.Reprieve));
        }

        [Test]
        public void D04_DuplicateVictory_SameRunAndAfterRelaunch_BanksOnce()
        {
            env = new QA_G3_Env();
            var s = env.NewRun("r1", QA_G3_Terms.Ok(20000));
            Assert.IsTrue(s.Start().IsApplied);
            QA_G3_Terms.Clear(s);
            Assert.AreEqual(RunOutcome.NormalPathVictory, s.Outcome);
            Assert.AreEqual(19000, env.Eco.Wallet);
            Assert.IsNull(s.CompleteResolve(100), "second resolve ignored");
            Assert.AreEqual(TransactionStatus.Duplicate, env.Eco.NormalPathVictoryCommitted("run:r1:victory", "r1").Status);
            env.Open();
            Assert.IsTrue(env.Eco.StartRun("r1").IsApplied);
            Assert.AreEqual(TransactionStatus.Duplicate, env.Eco.NormalPathVictoryCommitted("run:r1:victory", "r1").Status);
            Assert.AreEqual(19000, env.Eco.Wallet);
            Assert.AreEqual(19000, env.Disk().wallet);
        }

        // ---- A4 corrupt / unsupported / interrupted / unavailable ----

        static void Write(string path, string text) { File.WriteAllText(path, text); }

        [Test]
        public void R01_CorruptOrTruncatedPrimary_RecoversFromBackup_EvidenceKept()
        {
            env = new QA_G3_Env(wallet: 100);
            env.Profile.Commit(null, d => d.wallet = 200); // primary 200, .bak 100
            string text = File.ReadAllText(env.FilePath);
            string truncated = text.Substring(0, text.Length / 2);
            Write(env.FilePath, truncated);
            var r = env.Open();
            Assert.AreEqual(ProfileLoadOutcome.RecoveredFromBackup, r.Outcome, r.Message);
            Assert.AreEqual(100, env.Eco.Wallet);
            Assert.IsNotNull(r.QuarantinedPath);
            Assert.AreEqual(truncated, File.ReadAllText(r.QuarantinedPath), "evidence preserved");
        }

        [Test]
        public void R02_CorruptPrimaryAndBackup_FreshProfile_BothQuarantined()
        {
            env = new QA_G3_Env(wallet: 100);
            env.Profile.Commit(null, d => d.wallet = 200);
            Write(env.FilePath, "{ not json");
            Write(env.File.BackupPath, "garbage");
            var r = env.Open();
            Assert.AreEqual(ProfileLoadOutcome.FreshAfterCorruption, r.Outcome, r.Message);
            Assert.AreEqual(1000000, env.Eco.Debt);
            Assert.AreEqual(0, env.Eco.Wallet);
            Assert.IsTrue(File.Exists(env.File.CorruptPath), "primary quarantined");
            var all = Directory.GetFiles(Path.GetDirectoryName(env.FilePath)).Select(f => File.ReadAllText(f)).ToList();
            CollectionAssert.Contains(all, "garbage", "backup evidence preserved somewhere");
            Assert.DoesNotThrow(() => env.Profile.Save(), "a fresh profile can be saved");
        }

        [Test]
        public void R03_StaleTmp_IsNeverRead()
        {
            env = new QA_G3_Env(wallet: 100);
            Write(env.File.TempPath, "{ \"schemaVersion\": 1, \"debt\": 1, \"wallet\": 99999999 }");
            var r = env.Open();
            Assert.AreEqual(ProfileLoadOutcome.Loaded, r.Outcome);
            Assert.AreEqual(100, env.Eco.Wallet);
            Assert.AreEqual(1000000, env.Eco.Debt);

            // only a tmp left (primary and backup gone): still never read
            File.Delete(env.FilePath);
            if (File.Exists(env.File.BackupPath)) File.Delete(env.File.BackupPath);
            r = env.Open();
            Assert.AreEqual(ProfileLoadOutcome.NewProfile, r.Outcome);
            Assert.AreEqual(0, env.Eco.Wallet);
            env.Profile.Commit(null, d => d.wallet = 5);
            Assert.IsFalse(File.Exists(env.File.TempPath), "a completed save leaves no tmp");
            Assert.AreEqual(5, env.Disk().wallet);
        }

        const string NewerSchema = "{ \"schemaVersion\": 99, \"debt\": 500, \"wallet\": 777777, \"futureField\": [1, 2] }";

        [Test]
        public void R04_NewerSchemaVersion_NotLoaded_FilePreservedNotOverwritten()
        {
            env = new QA_G3_Env();
            File.Delete(env.FilePath);
            if (File.Exists(env.File.BackupPath)) File.Delete(env.File.BackupPath);
            Write(env.FilePath, NewerSchema);
            var r = env.Open();
            Assert.AreNotEqual(ProfileLoadOutcome.Loaded, r.Outcome, "a newer save is never read as if it were ours");
            Assert.AreNotEqual(777777, env.Eco.Wallet);
            env.Profile.Save();
            env.Profile.Commit(null, d => d.wallet = 1);
            env.Profile.Commit(null, d => d.wallet = 2);
            var texts = Directory.GetFiles(Path.GetDirectoryName(env.FilePath)).Select(f => File.ReadAllText(f)).ToList();
            CollectionAssert.Contains(texts, NewerSchema, "the newer-version file is preserved byte-for-byte after saves");
        }

        [Test]
        public void R04b_PreservedNewerSchemaSave_SurvivesALaterCorruptionRecovery()
        {
            env = new QA_G3_Env();
            File.Delete(env.FilePath);
            if (File.Exists(env.File.BackupPath)) File.Delete(env.File.BackupPath);
            Write(env.FilePath, NewerSchema);
            env.Open();
            env.Profile.Save();
            env.Profile.Commit(null, d => d.wallet = 1);
            Write(env.FilePath, "{ corrupt again"); // a later, unrelated corruption
            env.Open();
            var texts = Directory.GetFiles(Path.GetDirectoryName(env.FilePath)).Select(f => File.ReadAllText(f)).ToList();
            CollectionAssert.Contains(texts, NewerSchema,
                "the quarantined newer-version save must not be silently deleted by a later quarantine (it is the player's only copy)");
        }

        [Test]
        public void R05_LockedPrimary_Unavailable_FileUntouched_SavesRefusedUntilReload()
        {
            env = new QA_G3_Env(wallet: 30000, debt: 900000);
            byte[] before = File.ReadAllBytes(env.FilePath);
            ProfileLoadResult r;
            using (new FileStream(env.FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                r = env.Open();
                Assert.AreEqual(ProfileLoadOutcome.Unavailable, r.Outcome, r.Message);
                Assert.IsFalse(env.Profile.IsAvailable);
                Assert.IsTrue(env.Eco.StartRun("r1").IsApplied);
                var pay = env.Eco.Payout("run:r1:mg0:payout", 40000);
                Assert.AreEqual(RejectReason.SaveFailed, pay.Reason, "nothing commits over an unavailable profile");
                Assert.IsFalse(env.Eco.PurchaseUpgradeTier(UpgradeType.Luck, 1).IsApplied);
            }
            // lock released, but no reload yet: the stale in-memory fresh profile must still never be written
            Assert.Catch<Exception>(() => env.Profile.Save(), "saving refused until a later load succeeds");
            Assert.AreEqual(RejectReason.SaveFailed, env.Eco.Payout("run:r1:mg0:payout", 40000).Reason);
            CollectionAssert.AreEqual(before, File.ReadAllBytes(env.FilePath), "file left untouched");
            Assert.IsFalse(File.Exists(env.File.CorruptPath), "a locked file is not 'corrupt'");

            r = env.Open();
            Assert.AreEqual(ProfileLoadOutcome.Loaded, r.Outcome);
            Assert.AreEqual(30000, env.Eco.Wallet);
            Assert.AreEqual(900000, env.Eco.Debt);
            Assert.IsTrue(env.Eco.PurchaseUpgradeTier(UpgradeType.Luck, 1).IsApplied);
        }

        [Test]
        public void R06_LockedBackup_NoPrimary_Unavailable_NotReplacedByFreshProfile()
        {
            env = new QA_G3_Env(wallet: 100);
            env.Profile.Commit(null, d => d.wallet = 200);
            File.Delete(env.FilePath);
            byte[] bak = File.ReadAllBytes(env.File.BackupPath);
            using (new FileStream(env.File.BackupPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var r = env.Open();
                Assert.AreEqual(ProfileLoadOutcome.Unavailable, r.Outcome, r.Message);
                Assert.Catch<Exception>(() => env.Profile.Save());
            }
            Assert.IsFalse(File.Exists(env.FilePath), "no fresh profile written");
            CollectionAssert.AreEqual(bak, File.ReadAllBytes(env.File.BackupPath));
        }

        [Test]
        public void R07_InaccessibleDirectory_SaveFailed_NoCrash()
        {
            env = new QA_G3_Env();
            string blocker = Path.Combine(env.Dir, "blocker");
            File.WriteAllText(blocker, "a file where a folder should be");
            var store = new FileProfileStore(Path.Combine(blocker, "profiles", "profile.json")) { RetryDelay = null };
            var profile = new ProfileService(store) { RetryDelay = null };
            ProfileLoadResult r = null;
            Assert.DoesNotThrow(() => r = profile.Load());
            Assert.AreNotEqual(ProfileLoadOutcome.Loaded, r.Outcome);
            var eco = new EconomyService(profile, QA_G3_Env.Upgrades(), QA_G3_Env.Contracts());
            Assert.IsTrue(eco.StartRun("r1").IsApplied);
            TransactionResult pay = null;
            Assert.DoesNotThrow(() => pay = eco.Payout("run:r1:mg0:payout", 15000));
            Assert.AreEqual(RejectReason.SaveFailed, pay.Reason);
            Assert.AreEqual(1000000, eco.Debt);
            Assert.IsNotNull(profile.LastSaveError);
        }

        [Test]
        public void R08_FolderDeletedWhileRunning_NextCommitRecreatesIt()
        {
            env = new QA_G3_Env(wallet: 5000);
            Directory.Delete(Path.GetDirectoryName(env.FilePath), true);
            Assert.IsTrue(env.Eco.PurchaseUpgradeTier(UpgradeType.MovementSpeed, 1).IsApplied);
            Assert.AreEqual(4000, env.Disk().wallet);
        }
    }

    // =====================================================================================================================
    // B. Shop / permanent progression; E. Debt
    // =====================================================================================================================

    public class QA_G3_ShopAndDebtTests
    {
        QA_G3_Env env;

        [TearDown]
        public void TearDown() { if (env != null) env.Dispose(); env = null; }

        [Test]
        public void S01_NewProfile_OwnsNothing_Debt1M_Wallet0_NoModifiers()
        {
            env = new QA_G3_Env();
            var p = env.Profile.Snapshot();
            Assert.AreEqual(1000000, p.debt);
            Assert.AreEqual(0, p.wallet);
            Assert.AreEqual(0, p.movementSpeedTier + p.maxHealthTier + p.luckTier);
            Assert.AreEqual(0, p.ownedContracts.Count);
            Assert.IsFalse(p.finalUnlocked);
            var m = env.Eco.GetRunStartModifiers();
            Assert.AreEqual(0, m.MaxHealthBonus);
            Assert.AreEqual(1.0, m.MoveSpeedMultiplier, 1e-12);
            Assert.AreEqual(0, m.PermanentLuck);
            Assert.AreEqual(0, m.StarterCash);
            Assert.AreEqual(0, m.ProtectionCharges);
        }

        [Test]
        public void S02_InsufficientFunds_BlocksWithNoChange_IdNotConsumed()
        {
            env = new QA_G3_Env(wallet: 999);
            string disk = env.DiskText();
            foreach (var t in new[] { UpgradeType.MovementSpeed, UpgradeType.MaxHealth, UpgradeType.Luck })
                Assert.AreEqual(RejectReason.InsufficientFunds, env.Eco.PurchaseUpgradeTier(t, 1).Reason);
            Assert.AreEqual(RejectReason.InsufficientFunds, env.Eco.PurchaseContract(QA_G3_Env.Reprieve).Reason);
            Assert.AreEqual(RejectReason.InsufficientFunds, env.Eco.PurchaseContract(QA_G3_Env.OpeningCredit).Reason);
            Assert.AreEqual(999, env.Eco.Wallet);
            Assert.AreEqual(disk, env.DiskText());
            env.Profile.Commit(null, d => d.wallet = 3000); // seed (test store)
            Assert.IsTrue(env.Eco.PurchaseUpgradeTier(UpgradeType.Luck, 1).IsApplied, "id not consumed by the refusal");
            Assert.IsTrue(env.Eco.PurchaseContract(QA_G3_Env.OpeningCredit).IsRejected, "1000 left < 3000");
        }

        [Test]
        public void S03_EachStatAndContract_Buyable_AppliesAtNextRunStart_WalletNotCarried()
        {
            env = new QA_G3_Env(wallet: 20000);
            foreach (var t in new[] { UpgradeType.MovementSpeed, UpgradeType.MaxHealth, UpgradeType.Luck })
            {
                var r = env.Eco.PurchaseUpgradeTier(t, 1);
                Assert.IsTrue(r.IsApplied, t + ": " + r.Reason);
                Assert.AreEqual(-1000, r.WalletDelta);
            }
            Assert.AreEqual(-6000, env.Eco.PurchaseContract(QA_G3_Env.Reprieve).WalletDelta);
            Assert.AreEqual(-3000, env.Eco.PurchaseContract(QA_G3_Env.OpeningCredit).WalletDelta);
            Assert.AreEqual(8000, env.Eco.Wallet);
            var m = env.Eco.GetRunStartModifiers();
            Assert.AreEqual(10, m.MaxHealthBonus);
            Assert.AreEqual(1.05, m.MoveSpeedMultiplier, 1e-9);
            Assert.AreEqual(1, m.PermanentLuck);
            Assert.AreEqual(1, m.ProtectionCharges);
            Assert.AreEqual(500, m.StarterCash);

            var s = env.NewRun("r1", QA_G3_Terms.Ok(15000));
            Assert.IsTrue(s.Start().IsApplied);
            Assert.AreEqual(500, s.CarriedCash, "Opening Credit: configured carried cash at Run Start");
            Assert.AreEqual(8000, s.Wallet, "wallet is never carried into a run");
            Assert.AreEqual(1, s.PermanentLuck);
            Assert.AreEqual(1, s.EffectiveLuck);
        }

        [Test]
        public void S04_TiersBuyInOrder_Cumulative_MaxTierRefused()
        {
            env = new QA_G3_Env(wallet: 20000);
            Assert.AreEqual(RejectReason.StaleRequest, env.Eco.PurchaseUpgradeTier(UpgradeType.MovementSpeed, 2).Reason);
            for (int t = 1; t <= 3; t++) Assert.IsTrue(env.Eco.PurchaseUpgradeTier(UpgradeType.MovementSpeed, t).IsApplied, "tier " + t);
            Assert.AreEqual(20000 - 1000 - 2500 - 5000, env.Eco.Wallet);
            var max = env.Eco.PurchaseUpgradeTier(UpgradeType.MovementSpeed, 4);
            Assert.IsTrue(max.IsRejected);
            Assert.AreEqual(RejectReason.MaxTier, max.Reason);
            Assert.AreEqual(1.15, env.Eco.GetRunStartModifiers().MoveSpeedMultiplier, 1e-9);
        }

        [Test]
        public void S05_Upgrades_PersistThroughDeathAndRelaunch_StarterCashForfeitedOnDeath()
        {
            env = new QA_G3_Env(wallet: 20000);
            Assert.IsTrue(env.Eco.PurchaseUpgradeTier(UpgradeType.MaxHealth, 1).IsApplied);
            Assert.IsTrue(env.Eco.PurchaseContract(QA_G3_Env.OpeningCredit).IsApplied);
            var s = env.NewRun("r1", QA_G3_Terms.Ok(15000), QA_G3_Terms.Ok(15000));
            Assert.IsTrue(s.Start().IsApplied);
            QA_G3_Terms.Clear(s);
            var death = s.PlayerDied("qa");
            Assert.IsTrue(death.IsApplied);
            Assert.AreEqual(-(500 + 14250), death.CarriedCashDelta, "starter cash is lost on death like any carried cash");
            Assert.AreEqual(16000, env.Eco.Wallet, "death never touches the wallet");
            Assert.AreEqual(999250, env.Eco.Debt, "committed deduction survives death");

            env.Open();
            var m = env.Eco.GetRunStartModifiers();
            Assert.AreEqual(10, m.MaxHealthBonus);
            Assert.AreEqual(500, m.StarterCash);
            var s2 = env.NewRun("r2", QA_G3_Terms.Ok(15000));
            Assert.IsTrue(s2.Start().IsApplied);
            Assert.AreEqual(500, s2.CarriedCash);
        }

        [Test]
        public void S06_TheTwoContracts_AreDistinct()
        {
            var cat = QA_G3_Env.Contracts();
            Assert.AreEqual(2, cat.All.Count);
            Assert.AreNotEqual(cat.All[0].Id, cat.All[1].Id);
            env = new QA_G3_Env(wallet: 6000);
            Assert.IsTrue(env.Eco.PurchaseContract(QA_G3_Env.Reprieve).IsApplied);
            var m = env.Eco.GetRunStartModifiers();
            Assert.AreEqual(1, m.ProtectionCharges);
            Assert.AreEqual(0, m.StarterCash, "owning Reprieve does not grant Opening Credit");
            Assert.IsFalse(env.Profile.Snapshot().ownedContracts.Contains(QA_G3_Env.OpeningCredit));
        }

        // ---- E. Debt ----

        [Test]
        public void E01_DebtOnlyEverDecreases_AcrossEveryTransactionKind_AndSurvivesRelaunch()
        {
            env = new QA_G3_Env(wallet: 30000);
            long last = env.Eco.Debt;
            var results = new List<TransactionResult>();
            Action<TransactionResult> check = r =>
            {
                if (r == null) return;
                results.Add(r);
                Assert.LessOrEqual(r.DebtDelta, 0, "no transaction increases debt: " + r.TransactionId);
                Assert.LessOrEqual(env.Eco.Debt, last, "debt monotonic non-increasing after " + r.TransactionId);
                Assert.GreaterOrEqual(env.Eco.Debt, 0);
                Assert.GreaterOrEqual(env.Eco.Wallet, 0);
                Assert.GreaterOrEqual(env.Eco.CarriedCash, 0);
                last = env.Eco.Debt;
            };
            var s = env.NewRun("r1", QA_G3_Terms.Ok(15000), new MinigameTerms { Payout = 20000, Penalty = PenaltyKind.Financial, FinancialPenalty = 10000 }, QA_G3_Terms.Ok(25000));
            check(s.Start());
            Assert.IsTrue(s.BeginLive()); check(s.ResolveObjective(true, 100, 100).Transaction); s.CompleteResolve(100);
            check(s.BuyHeal(50, 100));
            check(s.Repay(5000));
            Assert.IsTrue(s.ContinueToNext());
            Assert.IsTrue(s.BeginLive()); check(s.ResolveObjective(false, 100, 100).Transaction); s.CompleteResolve(100);
            var buy = s.Buy("C01", 6000); // carried cash is 0 after the shortfall penalty: refused
            check(buy);
            if (!buy.IsApplied) check(s.Save());
            Assert.IsTrue(s.ContinueToNext());
            Assert.IsTrue(s.BeginLive()); check(s.ResolveObjective(true, 100, 100).Transaction);
            check(s.CompleteResolve(100));
            check(env.Eco.PurchaseUpgradeTier(UpgradeType.Luck, 1));
            check(env.Eco.PurchaseContract(QA_G3_Env.Reprieve));
            var s2 = env.NewRun("r2", QA_G3_Terms.Ok(15000));
            check(s2.Start());
            Assert.IsTrue(s2.BeginLive()); check(s2.ResolveObjective(true, 100, 100).Transaction);
            check(s2.PlayerDied("qa")); // dies in Resolve before the bank
            long debt = env.Eco.Debt;
            Assert.Less(debt, 1000000);
            env.Open();
            Assert.AreEqual(debt, env.Eco.Debt, "reductions are permanent across relaunch");
        }

        [Test]
        public void E02_DebtReachesExactlyZero_ByDeduction_FinalUnlocked_Persists_NeverNegative()
        {
            env = new QA_G3_Env(debt: 1000);
            var s = env.NewRun("r1", QA_G3_Terms.Ok(40000), QA_G3_Terms.Ok(15000));
            Assert.IsTrue(s.Start().IsApplied);
            Assert.IsTrue(s.BeginLive());
            var res = s.ResolveObjective(true, 100, 100);
            Assert.AreEqual(1000, res.Deduction, "deduction capped at remaining debt");
            Assert.AreEqual(39000, res.CashToCarried);
            Assert.AreEqual(0, env.Eco.Debt);
            Assert.IsTrue(env.Eco.FinalUnlocked);
            s.CompleteResolve(100);
            Assert.AreEqual(RejectReason.NothingToRepay, s.Repay(5000).Reason);
            Assert.IsTrue(s.Save().IsApplied);
            Assert.IsTrue(s.ContinueToNext());
            Assert.IsTrue(s.BeginLive());
            var res2 = s.ResolveObjective(true, 100, 100);
            Assert.AreEqual(0, res2.Deduction, "no deduction at zero debt");
            Assert.AreEqual(15000, res2.CashToCarried);
            env.Open();
            Assert.AreEqual(0, env.Eco.Debt);
            Assert.IsTrue(env.Eco.FinalUnlocked, "FinalUnlocked persists");
        }

        [Test]
        public void E03_DebtReachesExactlyZero_ByRepay_RemainderStaysCarried()
        {
            env = new QA_G3_Env(debt: 30000);
            var s = env.NewRun("r1", QA_G3_Terms.Ok(40000), QA_G3_Terms.Ok(15000));
            Assert.IsTrue(s.Start().IsApplied);
            QA_G3_Terms.Clear(s); // debt 28000, carried 38000
            var r = s.Repay(38000);
            Assert.IsTrue(r.IsApplied);
            Assert.AreEqual(-28000, r.DebtDelta, "repay capped at debt");
            Assert.AreEqual(0, env.Eco.Debt);
            Assert.AreEqual(10000, s.CarriedCash);
            Assert.IsTrue(env.Eco.FinalUnlocked);
            Assert.IsTrue(env.Disk().finalUnlocked);
            Assert.AreEqual(0, env.Disk().debt);
        }

        [Test]
        public void E04_WalletAndCarriedCash_StaySeparate()
        {
            env = new QA_G3_Env(wallet: 50000);
            var s = env.NewRun("r1", QA_G3_Terms.Ok(15000), QA_G3_Terms.Ok(15000));
            Assert.IsTrue(s.Start().IsApplied);
            Assert.AreEqual(0, s.CarriedCash, "wallet not carried in");
            QA_G3_Terms.Clear(s); // carried 14250
            Assert.AreEqual(RejectReason.InsufficientFunds, s.Buy("C02", 20000).Reason, "a card can't be paid from the wallet");
            Assert.AreEqual(50000, env.Eco.Wallet);
            var env2 = new QA_G3_Env(wallet: 0);
            try
            {
                var s2 = env2.NewRun("r1", QA_G3_Terms.Ok(40000), QA_G3_Terms.Ok(15000));
                Assert.IsTrue(s2.Start().IsApplied);
                QA_G3_Terms.Clear(s2); // carried 38000 in run, wallet 0
                Assert.AreEqual(RejectReason.InsufficientFunds, env2.Eco.PurchaseContract(QA_G3_Env.OpeningCredit).Reason, "shop can't spend carried cash");
                Assert.AreEqual(38000, s2.CarriedCash);
            }
            finally { env2.Dispose(); }
        }
    }

    // =====================================================================================================================
    // C. Reward chest (session rules); D. Luck
    // =====================================================================================================================

    public class QA_G3_ChestAndLuckTests
    {
        QA_G3_Env env;

        [TearDown]
        public void TearDown() { if (env != null) env.Dispose(); env = null; }

        [Test]
        public void C01_ChestClaim_OncePerRun_IntroOrLiveOnly_NoMoneyMoves()
        {
            env = new QA_G3_Env(wallet: 7000);
            var s = env.NewRun("r1", QA_G3_Terms.Ok(15000), QA_G3_Terms.Ok(15000));
            Assert.AreEqual(RejectReason.WrongPhase, s.ClaimChest("chest", "C01").Reason, "not before Run Start");
            Assert.IsTrue(s.Start().IsApplied);
            var before = env.Profile.Snapshot();
            long cash = s.CarriedCash;
            var r = s.ClaimChest("chest", "C01");
            Assert.IsTrue(r.IsApplied, r.Reason.ToString());
            Assert.AreEqual(0, r.DebtDelta + r.WalletDelta + r.CarriedCashDelta, "no cash moved");
            Assert.AreEqual(cash, s.CarriedCash);
            var dup = s.ClaimChest("chest", "C04");
            Assert.AreEqual(TransactionStatus.Duplicate, dup.Status);
            Assert.AreEqual(RejectReason.AlreadyClaimed, dup.Reason);
            Assert.IsTrue(s.BeginLive());
            Assert.AreEqual(TransactionStatus.Duplicate, s.ClaimChest("chest", "C04").Status);
            CollectionAssert.AreEqual(new[] { "C01" }, s.Stats.ChestCardIds, "exactly one card");
            var after = env.Profile.Snapshot();
            Assert.AreEqual(before.wallet, after.wallet);
            Assert.AreEqual(before.debt, after.debt);
            Assert.AreEqual(before.movementSpeedTier + before.maxHealthTier + before.luckTier, after.movementSpeedTier + after.maxHealthTier + after.luckTier, "never a permanent upgrade");
            CollectionAssert.AreEqual(before.ownedContracts, after.ownedContracts, "never a Contract");
        }

        [Test]
        public void C02_Chest_RefusedInResolveIntermissionAndAfterRun_ClaimableInLaterLiveAndInNewRun()
        {
            env = new QA_G3_Env();
            var s = env.NewRun("r1", QA_G3_Terms.Ok(15000), QA_G3_Terms.Ok(15000));
            Assert.IsTrue(s.Start().IsApplied);
            Assert.IsTrue(s.BeginLive());
            s.ResolveObjective(true, 100, 100);
            Assert.AreEqual(RejectReason.WrongPhase, s.ClaimChest("chest", "C01").Reason, "Resolve");
            s.CompleteResolve(100);
            Assert.AreEqual(RejectReason.WrongPhase, s.ClaimChest("chest", "C01").Reason, "Intermission");
            Assert.IsFalse(s.HasClaimedChest("chest"), "a refused claim leaves the chest closed");
            Assert.IsTrue(s.Save().IsApplied);
            Assert.IsTrue(s.ContinueToNext());
            Assert.IsTrue(s.BeginLive());
            Assert.IsTrue(s.ClaimChest("chest", "C01").IsApplied, "Live");
            s.ResolveObjective(true, 100, 100);
            s.CompleteResolve(100);
            Assert.AreEqual(RunOutcome.NormalPathVictory, s.Outcome);
            Assert.AreNotEqual(TransactionStatus.Applied, s.ClaimChest("chest2", "C01").Status, "terminal run");

            var s2 = env.NewRun("r2", QA_G3_Terms.Ok(15000));
            Assert.IsTrue(s2.Start().IsApplied);
            Assert.IsFalse(s2.HasClaimedChest("chest"));
            Assert.IsTrue(s2.ClaimChest("chest", "C04").IsApplied, "claimable again in a new run");
        }

        [Test]
        public void L01_RunLuckFromRepay_ScopedToRun_PermanentLuckCarriesOver()
        {
            env = new QA_G3_Env(wallet: 1000);
            Assert.IsTrue(env.Eco.PurchaseUpgradeTier(UpgradeType.Luck, 1).IsApplied);
            var s = env.NewRun("r1", QA_G3_Terms.Ok(40000), QA_G3_Terms.Ok(15000));
            Assert.IsTrue(s.Start().IsApplied);
            Assert.AreEqual(1, s.EffectiveLuck);
            QA_G3_Terms.Clear(s);
            var r = s.Repay(20000);
            Assert.AreEqual(2, r.LuckGained);
            Assert.AreEqual(3, s.EffectiveLuck);
            Assert.AreEqual(env.Balance.HealAmount(3), s.HealAmount);
            Assert.IsTrue(s.ContinueToNext());
            QA_G3_Terms.Clear(s);
            Assert.AreEqual(0, env.Eco.RunLuck, "run Luck clears at run end");
            env.Open(); // relaunch
            var s2 = env.NewRun("r2", QA_G3_Terms.Ok(15000));
            Assert.IsTrue(s2.Start().IsApplied);
            Assert.AreEqual(1, s2.PermanentLuck, "permanent Luck persists");
            Assert.AreEqual(1, s2.EffectiveLuck, "run Luck did not carry over");
        }

        [Test]
        public void L02_Luck_ChangesRarityWeightsAndHealAmount()
        {
            var table = new RarityTable();
            Assert.Greater(table.Weight(CardRarity.Rare, 3), table.Weight(CardRarity.Rare, 0));
            Assert.Greater(table.Weight(CardRarity.Uncommon, 3), table.Weight(CardRarity.Uncommon, 0));
            double share0 = table.Weight(CardRarity.Rare, 0) / (table.Weight(CardRarity.Common, 0) + table.Weight(CardRarity.Uncommon, 0) + table.Weight(CardRarity.Rare, 0));
            double share3 = table.Weight(CardRarity.Rare, 3) / (table.Weight(CardRarity.Common, 3) + table.Weight(CardRarity.Uncommon, 3) + table.Weight(CardRarity.Rare, 3));
            Assert.Greater(share3, share0, "Luck shifts odds toward rarer cards");
            var b = new RunBalance();
            Assert.Greater(b.HealAmount(3), b.HealAmount(0), "Luck increases Heal");
            Assert.AreEqual(25, b.HealAmount(0));
            Assert.AreEqual(29, b.HealAmount(3)); // 25 × 1.15 = 28.75 → 29
            TestContext.WriteLine("Rare share luck0=" + share0.ToString("P2", CultureInfo.InvariantCulture) + " luck3=" + share3.ToString("P2", CultureInfo.InvariantCulture) + "; Heal 0→" + b.HealAmount(0) + " 3→" + b.HealAmount(3));
        }

        /// <summary>FINDING probe (not a pass/fail on design): does fractional REPAY Luck accumulate across repayments?</summary>
        [Test]
        public void L03_Finding_FractionalRepayLuck_AccumulatesOrDiscarded()
        {
            env = new QA_G3_Env();
            var s = env.NewRun("r1", QA_G3_Terms.Ok(15000), QA_G3_Terms.Ok(15000), QA_G3_Terms.Ok(15000));
            Assert.IsTrue(s.Start().IsApplied);
            QA_G3_Terms.Clear(s);
            var r1 = s.Repay(7000);  // 0.7 Luck at $1 per 0.0001
            Assert.IsTrue(s.ContinueToNext());
            QA_G3_Terms.Clear(s);
            var r2 = s.Repay(7000);  // another 0.7 → 1.4 if accumulated
            long total = env.Eco.RunLuck;
            Assert.GreaterOrEqual(total, 0);
            Assert.LessOrEqual(total, 1, "never more than floor(total repaid × rate)");
            string verdict = total == 0
                ? "DISCARDED per repayment: 2 × $7,000 (1.4 Luck at the configured rate) gave 0 run Luck (each repay floors separately)."
                : "ACCUMULATED: 2 × $7,000 gave " + total + " run Luck.";
            TestContext.WriteLine("FINDING L03: " + verdict + " r1.LuckGained=" + r1.LuckGained + " r2.LuckGained=" + r2.LuckGained);
        }
    }

    // =====================================================================================================================
    // G. Economy repayment diagnostic (deterministic; not a balance approval)
    // =====================================================================================================================

    public class QA_G3_EconomyDiagnostic
    {
        // Current configured values (TEMP/provisional). QA_G3_EditorTests asserts the Unity assets still hold these.
        public static readonly long[] Payouts = { 15000, 20000, 25000, 40000 };
        public const decimal DeductionRate = 0.05m;
        public const long HealPrice = 5000;
        /// <summary>id, price, maxPicks per run (0 = no pick cap; C02 is capped by 2 Guard charges).</summary>
        public static readonly (string id, long price, int cap)[] Cards = { ("C01", 6000, 2), ("C02", 9000, 2), ("C04", 5000, 2), ("C05", 4000, 1) };
        public const long StartingDebt = 1000000;
        const int RunCap = 1000;

        public enum Scenario { SaverStoreFirst, MaxRepay, BalancedHalf, RunPowerCards }

        public sealed class Row
        {
            public Scenario Scenario;
            public int RunsToZero;           // -1 = not within cap
            public long FirstRunDebtCleared;
            public long FirstRunWalletBanked;
            public long FirstRunCardSpend;
            public long WalletAtZero;
            public long RunLuckFirstRun;
            public bool Invariants = true;
            public string Note = "";
        }

        public static Row Simulate(Scenario sc)
        {
            var row = new Row { Scenario = sc };
            var profile = new ProfileService(new MemoryProfileStore());
            profile.Load();
            var cfg = new EconomyConfig { DeductionRate = DeductionRate };
            var eco = new EconomyService(profile, QA_G3_Env.Upgrades(), QA_G3_Env.Contracts(), cfg);
            var bal = new RunBalance { HealPrice = HealPrice };
            long last = eco.Debt;
            for (int run = 1; run <= RunCap; run++)
            {
                long debtStart = eco.Debt, walletStart = eco.Wallet;
                var s = new RunSession(eco, cfg, bal, QA_G3_Terms.G2Path(), "sim" + run);
                if (!s.Start().IsApplied) { row.Invariants = false; break; }
                var picks = new Dictionary<string, int>();
                long cardSpend = 0;
                for (int i = 0; i < Payouts.Length; i++)
                {
                    s.BeginLive();
                    s.ResolveObjective(true, 100, 100);
                    s.CompleteResolve(100);
                    if (s.Phase != RunPhase.Intermission) break;
                    TransactionResult choice;
                    switch (sc)
                    {
                        case Scenario.MaxRepay: choice = s.CarriedCash > 0 && eco.Debt > 0 ? s.Repay(s.CarriedCash) : s.Save(); break;
                        case Scenario.BalancedHalf: choice = s.CarriedCash / 2 > 0 && eco.Debt > 0 ? s.Repay(s.CarriedCash / 2) : s.Save(); break;
                        case Scenario.RunPowerCards:
                        {
                            var pick = Cards.Where(c => (picks.TryGetValue(c.id, out int n) ? n : 0) < c.cap && c.price <= s.CarriedCash).OrderBy(c => c.price).FirstOrDefault();
                            if (pick.id != null)
                            {
                                choice = s.Buy(pick.id, pick.price);
                                picks[pick.id] = (picks.TryGetValue(pick.id, out int n2) ? n2 : 0) + 1;
                                cardSpend += pick.price;
                            }
                            else choice = s.Save();
                            break;
                        }
                        default: choice = s.Save(); break;
                    }
                    if (!choice.IsApplied || !s.ContinueToNext()) { row.Invariants = false; row.Note = "choice refused: " + choice.Reason; }
                    if (eco.Debt > last || eco.Debt < 0 || eco.Wallet < 0 || eco.CarriedCash < 0) row.Invariants = false;
                    last = eco.Debt;
                }
                if (s.Outcome != RunOutcome.NormalPathVictory) { row.Invariants = false; row.Note = "run did not reach victory"; }
                if (eco.Debt > last || eco.Debt < 0 || eco.Wallet < 0) row.Invariants = false;
                last = eco.Debt;
                if (run == 1)
                {
                    row.FirstRunDebtCleared = debtStart - eco.Debt;
                    row.FirstRunWalletBanked = eco.Wallet - walletStart;
                    row.FirstRunCardSpend = cardSpend;
                    row.RunLuckFirstRun = s.Stats.LuckGained;
                }
                if (eco.Debt == 0) { row.RunsToZero = run; row.WalletAtZero = eco.Wallet; return row; }
            }
            row.RunsToZero = -1;
            row.WalletAtZero = eco.Wallet;
            return row;
        }

        public static string Table()
        {
            var sb = new StringBuilder();
            sb.AppendLine("| Scenario | Debt cleared / run (run 1) | Wallet banked / run (run 1) | Card spend / run | Run Luck (run 1) | Perfect runs to $0 | Wallet when debt hits $0 | vs 5–10 target |");
            sb.AppendLine("|---|---:|---:|---:|---:|---:|---:|---|");
            foreach (Scenario sc in Enum.GetValues(typeof(Scenario)))
            {
                var r = Simulate(sc);
                string runs = r.RunsToZero < 0 ? ">" + RunCap : r.RunsToZero.ToString(CultureInfo.InvariantCulture);
                string vs = r.RunsToZero < 0 ? "never" : r.RunsToZero <= 10 ? (r.RunsToZero >= 5 ? "within" : "faster") : "+" + (r.RunsToZero - 10) + " runs (" + ((r.RunsToZero - 10) * 100 / 10) + "% over 10)";
                sb.AppendLine("| " + sc + " | " + M(r.FirstRunDebtCleared) + " | " + M(r.FirstRunWalletBanked) + " | " + M(r.FirstRunCardSpend) + " | " + r.RunLuckFirstRun + " | " + runs + " | " + M(r.WalletAtZero) + " | " + vs + " |");
            }
            return sb.ToString();
        }

        static string M(long v) { return "$" + v.ToString("N0", CultureInfo.InvariantCulture); }

        [Test]
        public void G01_RepaymentDiagnostic_InvariantsHold_MaxRepayReachesZero()
        {
            var max = Simulate(Scenario.MaxRepay);
            Assert.IsTrue(max.Invariants, max.Note);
            Assert.Greater(max.RunsToZero, 0, "max repay must clear the debt eventually");
            Assert.AreEqual(62000, max.FirstRunDebtCleared, "750+14,250 + 1,000+19,000 + 1,250+23,750 + 2,000");
            Assert.AreEqual(38000, max.FirstRunWalletBanked, "the last minigame's payout has no intermission and is banked");
            foreach (Scenario sc in Enum.GetValues(typeof(Scenario)))
            {
                var r = Simulate(sc);
                Assert.IsTrue(r.Invariants, sc + ": " + r.Note);
            }
            Assert.AreEqual(5000, Simulate(Scenario.SaverStoreFirst).FirstRunDebtCleared, "automatic deduction only: 5% of $100,000");
            string table = Table();
            TestContext.WriteLine(table);
            string outPath = Environment.GetEnvironmentVariable("QA_G3_DIAG_OUT");
            if (!string.IsNullOrEmpty(outPath))
            {
                var doc = new StringBuilder();
                doc.AppendLine("# G3 economy repayment diagnostic (QA, deterministic — NOT a balance approval)");
                doc.AppendLine();
                doc.AppendLine("Generated by `QA_G3_EconomyDiagnostic.G01` (external Core harness) on " + DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + ".");
                doc.AppendLine("Inputs (TEMP/provisional, asserted against the Unity assets by `QA_G3_EditorTests.I03`): payouts $15,000 / $20,000 / $25,000 / $40,000 (G2 MG1–MG4), automatic deduction 5%, cards C01 $6,000 (max 2), C02 $9,000 (Guard cap 2), C04 $5,000 (max 2), C05 $4,000 (max 1), Heal $5,000 (not bought: perfect runs take no damage), starting debt $1,000,000. No upgrades/Contracts bought (they do not change payouts). Every run is a perfect success of all 4 minigames; REPAY is only possible at the 3 intermissions, from carried cash; the wallet can never pay debt.");
                doc.AppendLine();
                doc.AppendLine("Scenarios: SaverStoreFirst = SAVE at every intermission (never repays); MaxRepay = REPAY ALL at each of the 3 intermissions; BalancedHalf = REPAY HALF (floor) each intermission; RunPowerCards = buy the cheapest eligible card each intermission, no repay.");
                doc.AppendLine();
                doc.Append(table);
                File.WriteAllText(outPath, doc.ToString());
            }
        }
    }
}
