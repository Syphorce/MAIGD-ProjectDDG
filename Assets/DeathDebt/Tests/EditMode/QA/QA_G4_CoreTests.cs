using System;
using System.IO;
using System.Linq;
using DeathDebt.Core.Economy;
using DeathDebt.Core.Profile;
using DeathDebt.Core.Progression;
using DeathDebt.Core.Run;
using NUnit.Framework;

// Independent QA (G4, Complete Greybox Path). Pure C# — NO UnityEngine — so this exact file also compiles in the external
// dotnet harness (G4 evidence folder, qa/core-harness). Derived from the HCD G4 authorization (QA list items 4–10, 12 and
// the debt-zero timing cases), GDD Rev 2 §5.1, §5.6, §5.7, §10.6, and Docs/Engineering/G4_Interface_Contract.md §2–§3.
// Every file test uses its own temp directory, never a player profile. Expectations come from the requirements:
// automatic deduction 5% (APPROVED D22), starting debt $1,000,000 (D14), G4 payouts $15k/$20k/$25k/$40k (contract §1).
namespace DeathDebt.Tests.QA
{
    /// <summary>Fault-injecting store (G4 copy, own name): fails every save that matches <see cref="FailWhen"/>.</summary>
    internal sealed class QA_G4_FaultStore : IProfileStore
    {
        readonly IProfileStore inner;
        public Func<ProfileData, bool> FailWhen;
        public int Failures, Successes;

        public QA_G4_FaultStore(IProfileStore inner) { this.inner = inner; }

        public ProfileLoadResult Load() { return inner.Load(); }

        public void Save(ProfileData data)
        {
            if (FailWhen != null && FailWhen(data))
            {
                Failures++;
                throw new IOException("QA G4 injected save failure #" + Failures);
            }
            inner.Save(data);
            Successes++;
        }
    }

    /// <summary>A profile file in a temp folder behind a fault store; <see cref="Open"/> = a process relaunch.</summary>
    internal sealed class QA_G4_Env : IDisposable
    {
        public const decimal Rate = 0.05m; // APPROVED D22
        public static readonly long[] Payouts = { 15000, 20000, 25000, 40000 }; // G4 contract §1 (= G2)

        public readonly string Dir;
        public readonly string FilePath;
        public QA_G4_FaultStore Fault;
        public ProfileService Profile;
        public EconomyService Eco;
        public readonly EconomyConfig Config = new EconomyConfig();
        public readonly RunBalance Balance = new RunBalance();

        public QA_G4_Env(long? debt = null, long? wallet = null, bool? unlocked = null)
        {
            Dir = Path.Combine(Path.GetTempPath(), "qa_g4_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Dir);
            FilePath = Path.Combine(Dir, "profiles", "profile.json");
            Open();
            Profile.Save();
            if (debt.HasValue || wallet.HasValue || unlocked.HasValue)
                Profile.Commit(null, d =>
                {
                    if (debt.HasValue) d.debt = debt.Value;
                    if (wallet.HasValue) d.wallet = wallet.Value;
                    if (unlocked.HasValue) d.finalUnlocked = unlocked.Value;
                });
        }

        public ProfileLoadResult Open()
        {
            Fault = new QA_G4_FaultStore(new FileProfileStore(FilePath) { RetryDelay = null });
            Profile = new ProfileService(Fault) { RetryDelay = null };
            var r = Profile.Load();
            Eco = new EconomyService(Profile, Upgrades(), Contracts(), Config);
            return r;
        }

        /// <summary>What a fresh process reads from disk now.</summary>
        public ProfileData Disk()
        {
            var p = new ProfileService(new FileProfileStore(FilePath) { RetryDelay = null });
            p.Load();
            return p.Snapshot();
        }

        public string DiskText() { return File.Exists(FilePath) ? File.ReadAllText(FilePath) : "<missing>"; }

        public RunSession NewRun(string runId, bool hasFinale = true, int minigames = 4)
        {
            var terms = Payouts.Take(minigames).Select(p => new MinigameTerms { Name = "mg", Payout = p, Penalty = PenaltyKind.None }).ToArray();
            return new RunSession(Eco, Config, Balance, terms, runId, Eco.GetRunStartModifiers().PermanentLuck, hasFinale);
        }

        public static long Deduction(long payout, long debt) { return Math.Min(debt, (long)decimal.Floor(payout * Rate)); }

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
            c.Add(new ContractDefinition { Id = "contract_reprieve", DisplayName = "Contract Reprieve", Price = 6000, Effects = { new ContractEffect(ContractEffectType.ProtectionCharge, 1) } });
            c.Add(new ContractDefinition { Id = "contract_opening_credit", DisplayName = "Opening Credit", Price = 3000, Effects = { new ContractEffect(ContractEffectType.StarterCash, 500) } });
            return c;
        }

        public static int CountId(ProfileData d, string id) { return d.appliedTransactionIds.Count(x => x == id); }

        public void Dispose()
        {
            try { Directory.Delete(Dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    internal static class QA_G4_Flow
    {
        /// <summary>The finale is not offered and cannot be entered, declined or resolved.</summary>
        public static void AssertNoFinale(RunSession s, string when)
        {
            Assert.AreEqual(FinaleStage.None, s.Finale, "no finale stage " + when);
            Assert.IsFalse(s.FinaleOffered, "not offered " + when);
            Assert.IsFalse(s.InFinale, "not in finale " + when);
            Assert.IsFalse(s.EnterFinale(), "EnterFinale refused " + when);
            Assert.IsFalse(s.DeclineFinale(), "DeclineFinale refused " + when);
            Assert.IsFalse(s.BeginFinaleLive(), "BeginFinaleLive refused " + when);
            Assert.IsNull(s.ResolveFinale(true), "ResolveFinale(won) refused " + when);
            Assert.IsNull(s.ResolveFinale(false), "ResolveFinale(failed) refused " + when);
            Assert.AreEqual(FinaleStage.None, s.Finale, "still no finale stage " + when);
        }

        /// <summary>Intro → Live → success (full Health). Leaves the session after CompleteResolve.</summary>
        public static ObjectiveResolution Clear(RunSession s, bool checkNoFinale = true)
        {
            Assert.AreEqual(RunPhase.MinigameIntro, s.Phase);
            if (checkNoFinale) AssertNoFinale(s, "in minigame " + (s.Index + 1) + " intro");
            Assert.IsTrue(s.BeginLive());
            if (checkNoFinale) AssertNoFinale(s, "in minigame " + (s.Index + 1) + " live");
            var res = s.ResolveObjective(true, 100, 100);
            Assert.IsNotNull(res);
            Assert.IsFalse(res.Pending, "payout should have saved");
            if (checkNoFinale) AssertNoFinale(s, "in minigame " + (s.Index + 1) + " resolve");
            s.CompleteResolve(100);
            return res;
        }

        /// <summary>Plays every minigame to success with SAVE in each intermission; ends at the victory bank.</summary>
        public static void CompletePath(RunSession s)
        {
            if (s.Phase == RunPhase.NotStarted) Assert.IsTrue(s.Start().IsApplied, "run start");
            while (!s.IsTerminal)
            {
                if (s.Phase == RunPhase.Intermission)
                {
                    AssertNoFinale(s, "in intermission " + (s.Index + 1));
                    if (s.Choice == PrimaryChoice.None) Assert.IsTrue(s.Save().IsApplied);
                    Assert.IsTrue(s.ContinueToNext());
                }
                Clear(s);
            }
            Assert.AreEqual(RunOutcome.NormalPathVictory, s.Outcome, "path completed");
        }

        /// <summary>Offered → Intro → Live.</summary>
        public static void Enter(RunSession s)
        {
            Assert.IsTrue(s.FinaleOffered, "offer open");
            Assert.IsTrue(s.EnterFinale());
            Assert.AreEqual(FinaleStage.Intro, s.Finale);
            Assert.IsTrue(s.InFinale);
            Assert.IsTrue(s.BeginFinaleLive());
            Assert.AreEqual(FinaleStage.Live, s.Finale);
        }
    }

    // =====================================================================================================================
    // Debt-zero unlock timing and the finale offer (QA list 5, 6, 9; GDD §5.1, §5.7)
    // =====================================================================================================================

    public class QA_G4_UnlockAndOfferTests
    {
        QA_G4_Env env;

        [TearDown]
        public void TearDown() { if (env != null) env.Dispose(); env = null; }

        [Test]
        public void G4C01_DebtZeroByAutomaticDeduction_UnlocksAtOnce_Persisted_OfferOnlyAfterVictory()
        {
            env = new QA_G4_Env(debt: 500); // mg1 payout 15,000 → deduction floor(750) capped at 500 → debt $0
            var s = env.NewRun("c01");
            Assert.IsTrue(s.Start().IsApplied);
            Assert.IsFalse(env.Eco.FinalUnlocked);
            var res = QA_G4_Flow.Clear(s);
            Assert.AreEqual(500, res.Deduction, "deduction capped at the remaining debt");
            Assert.AreEqual(0, env.Eco.Debt);
            Assert.IsTrue(env.Eco.FinalUnlocked, "unlocked the moment the deduction reached $0");
            Assert.IsTrue(env.Disk().finalUnlocked, "unlock is durable at the payout commit");
            Assert.AreEqual(0, env.Disk().debt);
            Assert.AreEqual(RunPhase.Intermission, s.Phase);
            QA_G4_Flow.AssertNoFinale(s, "right after the unlock (mid-path)");
            QA_G4_Flow.CompletePath(s); // asserts no finale in every remaining phase
            Assert.IsTrue(s.FinaleOffered, "offered after NormalPathVictoryCommitted");
            Assert.AreEqual(0, env.Eco.Debt, "debt never negative");
        }

        [Test]
        public void G4C02_DebtZeroByVoluntaryRepay_UnlocksAtOnce_Persisted_OfferedAfterVictory()
        {
            env = new QA_G4_Env(debt: 10000);
            var s = env.NewRun("c02");
            Assert.IsTrue(s.Start().IsApplied);
            QA_G4_Flow.Clear(s); // deduction 750 → debt 9,250, carried 14,250
            Assert.AreEqual(9250, env.Eco.Debt);
            Assert.IsFalse(env.Eco.FinalUnlocked);
            var r = s.Repay(s.CarriedCash);
            Assert.IsTrue(r.IsApplied, r.Reason.ToString());
            Assert.AreEqual(9250, r.DebtReduction, "REPAY is capped at the debt");
            Assert.AreEqual(0, env.Eco.Debt);
            Assert.IsTrue(env.Eco.FinalUnlocked, "REPAY to $0 unlocks");
            Assert.IsTrue(env.Disk().finalUnlocked, "durable at the REPAY commit");
            QA_G4_Flow.AssertNoFinale(s, "right after the REPAY unlock");
            QA_G4_Flow.CompletePath(s);
            Assert.IsTrue(s.FinaleOffered);
        }

        [Test]
        public void G4C03_DebtZeroShortlyBeforeRunDeath_UnlockSurvivesDeathAndRelaunch_NoOffer_NextPathOffers()
        {
            env = new QA_G4_Env(debt: 500);
            var s = env.NewRun("c03");
            Assert.IsTrue(s.Start().IsApplied);
            QA_G4_Flow.Clear(s);
            Assert.IsTrue(env.Eco.FinalUnlocked);
            Assert.IsTrue(s.Save().IsApplied);
            Assert.IsTrue(s.ContinueToNext());
            Assert.IsTrue(s.BeginLive());
            var d = s.PlayerDied("QA hazard");
            Assert.IsNotNull(d);
            Assert.IsTrue(d.IsApplied);
            Assert.AreEqual(RunOutcome.Death, s.Outcome);
            QA_G4_Flow.AssertNoFinale(s, "after a run death (never offered on death)");
            Assert.IsTrue(env.Eco.FinalUnlocked, "unlock survives death");

            env.Open(); // relaunch
            Assert.IsTrue(env.Eco.FinalUnlocked, "unlock survives relaunch");
            Assert.AreEqual(0, env.Eco.Debt);
            var s2 = env.NewRun("c03b");
            QA_G4_Flow.CompletePath(s2);
            Assert.IsTrue(s2.FinaleOffered, "the next completed normal path offers the finale");
        }

        [Test]
        public void G4C04_DebtZeroBeforeFinalMinigame_OfferedOnlyAfterFinalBank_LastPayoutNotDeducted()
        {
            // deductions 750 + 1,000 + 1,250 = 3,000 → debt $0 exactly on minigame 3's payout
            env = new QA_G4_Env(debt: 3000);
            var s = env.NewRun("c04");
            Assert.IsTrue(s.Start().IsApplied);
            for (int i = 0; i < 3; i++)
            {
                if (i > 0) { Assert.IsTrue(s.Save().IsApplied); Assert.IsTrue(s.ContinueToNext()); }
                QA_G4_Flow.Clear(s);
                Assert.AreEqual(i == 2, env.Eco.FinalUnlocked, "unlocked only when debt hit $0 (after minigame " + (i + 1) + ")");
            }
            Assert.AreEqual(0, env.Eco.Debt);
            Assert.AreEqual(RunPhase.Intermission, s.Phase, "intermission before the final minigame");
            QA_G4_Flow.AssertNoFinale(s, "before the final normal minigame");
            Assert.IsTrue(s.Save().IsApplied);
            Assert.IsTrue(s.ContinueToNext());
            Assert.IsTrue(s.IsLastMinigame);
            var last = QA_G4_Flow.Clear(s);
            Assert.AreEqual(0, last.Deduction, "no deduction at $0 debt");
            Assert.AreEqual(40000, last.CashToCarried);
            Assert.IsTrue(s.FinaleOffered);
            Assert.AreEqual(0, env.Eco.Debt);
        }

        [Test]
        public void G4C05_DebtZeroOnFinalMinigamePayout_GetsTheOfferAfterThatBank()
        {
            // deductions 750 + 1,000 + 1,250 = 3,000; seed 4,500 → 1,500 left for minigame 4 (floor 2,000 → capped 1,500)
            env = new QA_G4_Env(debt: 4500);
            var s = env.NewRun("c05");
            Assert.IsTrue(s.Start().IsApplied);
            for (int i = 0; i < 3; i++)
            {
                if (i > 0) { Assert.IsTrue(s.Save().IsApplied); Assert.IsTrue(s.ContinueToNext()); }
                QA_G4_Flow.Clear(s);
            }
            Assert.AreEqual(1500, env.Eco.Debt);
            Assert.IsFalse(env.Eco.FinalUnlocked);
            Assert.IsTrue(s.Save().IsApplied);
            Assert.IsTrue(s.ContinueToNext());
            Assert.IsTrue(s.BeginLive());
            QA_G4_Flow.AssertNoFinale(s, "final minigame live, debt not yet $0");
            var res = s.ResolveObjective(true, 100, 100);
            Assert.AreEqual(1500, res.Deduction);
            Assert.AreEqual(0, env.Eco.Debt);
            Assert.IsTrue(env.Eco.FinalUnlocked);
            QA_G4_Flow.AssertNoFinale(s, "final payout committed, victory bank not yet committed");
            var v = s.CompleteResolve(100);
            Assert.IsNotNull(v);
            Assert.IsTrue(v.IsApplied, "victory bank");
            Assert.IsTrue(s.FinaleOffered, "debt reached $0 on the final minigame's payout: offered after the bank");
        }

        [Test]
        public void G4C06_NotUnlocked_NoOffer_EvenAfterVictory()
        {
            env = new QA_G4_Env(); // $1,000,000
            var s = env.NewRun("c06");
            QA_G4_Flow.CompletePath(s);
            Assert.IsFalse(env.Eco.FinalUnlocked);
            QA_G4_Flow.AssertNoFinale(s, "after a victory without the unlock");
            Assert.IsFalse(env.Eco.FinaleWon);
            Assert.IsFalse(env.Disk().finaleWon);
        }

        [Test]
        public void G4C07_PathWithoutFinale_UnlockedProfile_NoOffer()
        {
            env = new QA_G4_Env(debt: 0, unlocked: true);
            var s = env.NewRun("c07", hasFinale: false);
            QA_G4_Flow.CompletePath(s);
            Assert.IsFalse(s.HasFinale);
            QA_G4_Flow.AssertNoFinale(s, "path without a finale");
        }

        [Test]
        public void G4C08_FinaleOutcome_BeforeVictory_OrAfterDeath_IsRefused()
        {
            env = new QA_G4_Env(debt: 0, unlocked: true);
            var s = env.NewRun("c08");
            Assert.IsTrue(s.Start().IsApplied);
            var early = env.Eco.FinaleOutcomeCommitted("run:c08:finale", "c08", FinaleOutcome.Won);
            Assert.IsTrue(early.IsRejected, "no finale outcome before the normal-path victory");
            Assert.AreEqual(RejectReason.VictoryRequired, early.Reason);
            Assert.IsTrue(s.BeginLive());
            Assert.IsTrue(s.PlayerDied("QA").IsApplied);
            var late = env.Eco.FinaleOutcomeCommitted("run:c08:finale", "c08", FinaleOutcome.Won);
            Assert.IsTrue(late.IsRejected, "no finale outcome for a dead run");
            Assert.IsFalse(env.Eco.FinaleWon);
            Assert.IsFalse(env.Disk().finaleWon);
        }

        [Test]
        public void G4C09_UnlockNeverClears_NeverDuplicates_DebtNeverNegative_AcrossRunsDeathDeclineFailure()
        {
            env = new QA_G4_Env(debt: 500);
            var s1 = env.NewRun("c09a");
            QA_G4_Flow.CompletePath(s1); // unlock on mg1
            Assert.IsTrue(s1.DeclineFinale());
            var s2 = env.NewRun("c09b");
            Assert.IsTrue(s2.Start().IsApplied);
            Assert.IsTrue(s2.BeginLive());
            Assert.IsTrue(s2.PlayerDied("QA").IsApplied);
            var s3 = env.NewRun("c09c");
            QA_G4_Flow.CompletePath(s3);
            QA_G4_Flow.Enter(s3);
            Assert.IsTrue(s3.ResolveFinale(false, "QA").IsApplied);
            env.Open();
            var disk = env.Disk();
            Assert.IsTrue(env.Eco.FinalUnlocked && disk.finalUnlocked, "unlock still set");
            Assert.AreEqual(0, env.Eco.Debt);
            Assert.AreEqual(0, disk.debt, "debt clamps at $0, never negative");
            Assert.AreEqual(disk.appliedTransactionIds.Count, disk.appliedTransactionIds.Distinct().Count(), "no transaction id is applied twice");
            Assert.IsFalse(env.Eco.FinaleWon, "a failed attempt never sets FinaleWon");
        }
    }

    // =====================================================================================================================
    // Banking, decline, failure, victory transactions (QA list 4, 7, 8, 9, 10, 12; GDD §5.6, §5.7, §10.6)
    // =====================================================================================================================

    public class QA_G4_FinaleTransactionTests
    {
        QA_G4_Env env;

        [TearDown]
        public void TearDown() { if (env != null) env.Dispose(); env = null; }

        static long Sum() { return QA_G4_Env.Payouts.Sum(); }

        [Test]
        public void G4C10_BankedCashPersistsExactlyOnce_FinaleDoesNotBankAgain()
        {
            env = new QA_G4_Env(debt: 0, wallet: 1000, unlocked: true);
            var s = env.NewRun("c10");
            QA_G4_Flow.CompletePath(s);
            Assert.AreEqual(Sum(), s.Stats.CashBanked, "all carried cash banked (no debt → no deductions)");
            Assert.AreEqual(1000 + Sum(), env.Eco.Wallet);
            Assert.AreEqual(0, env.Eco.CarriedCash);
            Assert.AreEqual(1, QA_G4_Env.CountId(env.Disk(), "run:c10:victory"), "victory id on disk once");
            Assert.AreEqual(1000 + Sum(), env.Disk().wallet);
            Assert.IsNull(s.RetryPendingCommit(), "nothing pending");
            Assert.IsNull(s.CompleteResolve(100), "a second bank request is ignored");
            var again = env.Eco.NormalPathVictoryCommitted("run:c10:victory", "c10");
            Assert.IsTrue(again.IsDuplicate, "same id → Duplicate");
            var other = env.Eco.NormalPathVictoryCommitted("run:c10:victory2", "c10");
            Assert.IsTrue(other.IsRejected, "second bank of the same run is refused");
            QA_G4_Flow.Enter(s);
            Assert.IsTrue(s.ResolveFinale(true).IsApplied);
            Assert.AreEqual(1000 + Sum(), env.Eco.Wallet, "finale win moves no money");
            env.Open();
            Assert.AreEqual(1000 + Sum(), env.Eco.Wallet, "relaunch: banked once");
            Assert.AreEqual(1, QA_G4_Env.CountId(env.Disk(), "run:c10:victory"));
        }

        [Test]
        public void G4C11_Decline_ClosesOffer_ProfileUnchangedOnDisk_NextRunNormal_NextPathOffersAgain()
        {
            env = new QA_G4_Env(debt: 0, unlocked: true);
            var s = env.NewRun("c11");
            QA_G4_Flow.CompletePath(s);
            Assert.IsTrue(s.FinaleOffered);
            string before = env.DiskText();
            long wallet = env.Eco.Wallet;
            Assert.IsTrue(s.DeclineFinale(), "NOT YET");
            Assert.AreEqual(FinaleStage.Declined, s.Finale);
            Assert.IsFalse(s.FinaleOffered);
            Assert.IsFalse(s.EnterFinale(), "no entry after declining");
            Assert.IsFalse(s.DeclineFinale(), "second decline is a no-op");
            Assert.IsNull(s.ResolveFinale(true), "nothing to resolve");
            Assert.IsNull(s.ResolveFinale(false));
            Assert.AreEqual(before, env.DiskText(), "declining writes nothing to the save");
            Assert.AreEqual(wallet, env.Eco.Wallet);
            Assert.IsTrue(env.Eco.FinalUnlocked);
            Assert.IsFalse(env.Eco.FinaleWon);
            Assert.AreEqual(RunOutcome.NormalPathVictory, s.Outcome, "settled path unchanged");
            Assert.AreEqual(0, env.Disk().appliedTransactionIds.Count(x => x.Contains(":finale")), "no finale transaction");

            env.Open(); // relaunch after declining
            Assert.AreEqual(wallet, env.Eco.Wallet);
            Assert.IsTrue(env.Eco.FinalUnlocked);
            var s2 = env.NewRun("c11b");
            var st = s2.Start();
            Assert.IsTrue(st.IsApplied, "the next run starts normally");
            Assert.AreEqual(0, s2.CarriedCash, "carried cash $0 at Run Start");
            Assert.AreEqual(FinaleStage.None, s2.Finale);
            QA_G4_Flow.CompletePath(s2);
            Assert.IsTrue(s2.FinaleOffered, "offered again after another completed path");
        }

        [Test]
        public void G4C12_FinaleFailure_KeepsBankAndUnlock_NoRunDeath_SettledPathUnchanged()
        {
            env = new QA_G4_Env(debt: 0, wallet: 2500, unlocked: true);
            var s = env.NewRun("c12");
            QA_G4_Flow.CompletePath(s);
            long wallet = env.Eco.Wallet;
            string diskBefore = env.DiskText();
            QA_G4_Flow.Enter(s);
            var r = s.ResolveFinale(false, "QA zero health");
            Assert.IsNotNull(r);
            Assert.IsTrue(r.IsApplied, "FinaleOutcomeCommitted(Failed)");
            Assert.AreEqual(FinaleStage.Failed, s.Finale);
            Assert.AreEqual("QA zero health", s.FinaleCause);
            Assert.AreEqual(RunOutcome.NormalPathVictory, s.Outcome, "never a RunDeath against the settled path");
            Assert.IsNull(s.PlayerDied("late"), "a death after the bank is ignored");
            var death = env.Eco.RunDeathForfeit("run:c12:death", "c12");
            Assert.IsTrue(death.IsRejected, "RunDeathForfeit refused after the victory bank");
            Assert.AreEqual(wallet, env.Eco.Wallet, "banked money stays");
            Assert.IsTrue(env.Eco.FinalUnlocked, "FinalUnlocked stays");
            Assert.IsFalse(env.Eco.FinaleWon);
            Assert.AreEqual(0, s.Stats.CashForfeited);
            Assert.AreEqual(diskBefore, env.DiskText(), "a finale failure changes no saved money or flag");
            Assert.IsNull(s.ResolveFinale(true), "outcome is final");
            Assert.IsNull(s.ResolveFinale(false));
            Assert.IsFalse(s.EnterFinale(), "no immediate rematch");
            var won = env.Eco.FinaleOutcomeCommitted("run:c12:finale-x", "c12", FinaleOutcome.Won);
            Assert.IsTrue(won.IsRejected, "a second finale outcome for the run is refused");
            Assert.IsFalse(env.Eco.FinaleWon);

            env.Open();
            Assert.AreEqual(wallet, env.Eco.Wallet, "relaunch: wallet kept");
            Assert.IsTrue(env.Eco.FinalUnlocked, "relaunch: unlock kept");
            Assert.IsFalse(env.Eco.FinaleWon);
        }

        [Test]
        public void G4C13_AfterFailure_NewCompletedPath_EnablesAnotherAttempt_WhichCanWin()
        {
            env = new QA_G4_Env(debt: 0, unlocked: true);
            var s = env.NewRun("c13a");
            QA_G4_Flow.CompletePath(s);
            QA_G4_Flow.Enter(s);
            Assert.IsTrue(s.ResolveFinale(false, "QA").IsApplied);
            var dead = env.NewRun("c13b");
            Assert.IsTrue(dead.Start().IsApplied);
            Assert.IsTrue(dead.BeginLive());
            Assert.IsTrue(dead.PlayerDied("QA").IsApplied);
            QA_G4_Flow.AssertNoFinale(dead, "a death never re-offers");
            env.Open(); // also across a relaunch
            var s2 = env.NewRun("c13c");
            QA_G4_Flow.CompletePath(s2);
            Assert.IsTrue(s2.FinaleOffered, "another completed path → another attempt");
            QA_G4_Flow.Enter(s2);
            Assert.IsTrue(s2.ResolveFinale(true).IsApplied);
            Assert.IsTrue(env.Eco.FinaleWon);
        }

        [Test]
        public void G4C14_FinaleVictory_CommitsOnce_FinaleWonPersisted_RepeatsAreNoOps()
        {
            env = new QA_G4_Env(debt: 0, wallet: 700, unlocked: true);
            var s = env.NewRun("c14");
            QA_G4_Flow.CompletePath(s);
            long wallet = env.Eco.Wallet;
            QA_G4_Flow.Enter(s);
            Assert.IsFalse(env.Eco.FinaleWon);
            var r = s.ResolveFinale(true);
            Assert.IsNotNull(r);
            Assert.IsTrue(r.IsApplied, r.Reason.ToString());
            Assert.AreEqual("run:c14:finale", r.TransactionId, "contract id run:<runId>:finale");
            Assert.AreEqual(FinaleStage.Won, s.Finale);
            Assert.IsTrue(env.Eco.FinaleWon);
            var disk = env.Disk();
            Assert.IsTrue(disk.finaleWon, "FinaleWon durable");
            Assert.AreEqual(1, QA_G4_Env.CountId(disk, "run:c14:finale"), "finale id once");
            Assert.AreEqual(1, QA_G4_Env.CountId(disk, "run:c14:victory"), "separate victory id once");
            Assert.AreEqual(wallet, disk.wallet, "no second bank");
            Assert.IsTrue(disk.finalUnlocked);

            Assert.IsNull(s.ResolveFinale(true), "second resolve ignored");
            Assert.IsNull(s.ResolveFinale(false), "a late failure can't overwrite the win");
            Assert.AreEqual(FinaleStage.Won, s.Finale);
            Assert.IsNull(s.RetryPendingCommit());
            Assert.IsNull(s.PlayerDied("late"));
            var dup = env.Eco.FinaleOutcomeCommitted("run:c14:finale", "c14", FinaleOutcome.Won);
            Assert.IsTrue(dup.IsDuplicate, "same id → Duplicate");
            var dupFail = env.Eco.FinaleOutcomeCommitted("run:c14:finale", "c14", FinaleOutcome.Failed);
            Assert.IsTrue(dupFail.IsDuplicate);
            env.Open();
            Assert.IsTrue(env.Eco.FinaleWon, "completed-game status survives relaunch");
            Assert.AreEqual(1, QA_G4_Env.CountId(env.Disk(), "run:c14:finale"));
            Assert.AreEqual(wallet, env.Eco.Wallet);
        }

        [Test]
        public void G4C15_FinaleWonSaveFails_Pends_NotReportedWon_RetriedSameId_AppliedOnce()
        {
            env = new QA_G4_Env(debt: 0, unlocked: true);
            var s = env.NewRun("c15");
            QA_G4_Flow.CompletePath(s);
            QA_G4_Flow.Enter(s);
            env.Fault.FailWhen = d => d.finaleWon;
            var r = s.ResolveFinale(true);
            Assert.IsNotNull(r);
            Assert.IsTrue(r.IsRejected);
            Assert.AreEqual(RejectReason.SaveFailed, r.Reason);
            Assert.AreEqual(PendingCommit.Finale, s.Pending);
            Assert.AreNotEqual(FinaleStage.Won, s.Finale, "not Won before it is saved");
            Assert.IsFalse(env.Eco.FinaleWon, "memory never runs ahead of the file");
            Assert.IsFalse(env.Disk().finaleWon);
            Assert.IsNull(s.ResolveFinale(false), "no other finale outcome while pending");
            Assert.IsNull(s.ResolveFinale(true));
            var again = s.RetryPendingCommit();
            Assert.IsNotNull(again);
            Assert.AreEqual(RejectReason.SaveFailed, again.Reason, "still failing");
            Assert.AreEqual(PendingCommit.Finale, s.Pending);
            env.Fault.FailWhen = null;
            var ok = s.RetryPendingCommit();
            Assert.IsNotNull(ok);
            Assert.IsTrue(ok.IsApplied);
            Assert.AreEqual("run:c15:finale", ok.TransactionId, "same id");
            Assert.AreEqual(PendingCommit.None, s.Pending);
            Assert.AreEqual(FinaleStage.Won, s.Finale);
            Assert.AreEqual(1, QA_G4_Env.CountId(env.Disk(), "run:c15:finale"));
            Assert.IsTrue(env.Disk().finaleWon);
        }

        [Test]
        public void G4C16_PendingWon_IsRetriedAsWon_NeverBecomesFailed()
        {
            // A pending Won must be retried as Won (never silently become Failed).
            env = new QA_G4_Env(debt: 0, unlocked: true);
            var s = env.NewRun("c16");
            QA_G4_Flow.CompletePath(s);
            QA_G4_Flow.Enter(s);
            env.Fault.FailWhen = d => d.finaleWon;
            Assert.AreEqual(RejectReason.SaveFailed, s.ResolveFinale(true).Reason);
            env.Fault.FailWhen = null;
            Assert.IsTrue(s.RetryPendingCommit().IsApplied);
            Assert.AreEqual(FinaleStage.Won, s.Finale);
            Assert.IsTrue(env.Eco.FinaleWon);
        }

        [Test]
        public void G4C17_VictoryBankPending_NoOfferUntilSaved_ThenOfferedOnce()
        {
            env = new QA_G4_Env(debt: 0, unlocked: true);
            var s = env.NewRun("c17", minigames: 1);
            Assert.IsTrue(s.Start().IsApplied);
            Assert.IsTrue(s.BeginLive());
            Assert.IsNotNull(s.ResolveObjective(true, 100, 100));
            env.Fault.FailWhen = d => d.wallet > 0; // the bank is the first save that raises the wallet
            var v = s.CompleteResolve(100);
            Assert.IsNotNull(v);
            Assert.AreEqual(RejectReason.SaveFailed, v.Reason);
            Assert.AreEqual(PendingCommit.Victory, s.Pending);
            QA_G4_Flow.AssertNoFinale(s, "while the victory bank is pending");
            env.Fault.FailWhen = null;
            var ok = s.RetryPendingCommit();
            Assert.IsTrue(ok.IsApplied);
            Assert.IsTrue(s.FinaleOffered, "offered once the bank is durable");
            Assert.AreEqual(15000, env.Disk().wallet);
            Assert.AreEqual(1, QA_G4_Env.CountId(env.Disk(), "run:c17:victory"));
        }

        [Test]
        public void G4C18_AbandonDuringFinaleIntro_CommitsFailed_WinFromIntroRefused()
        {
            env = new QA_G4_Env(debt: 0, wallet: 300, unlocked: true);
            var s = env.NewRun("c18");
            QA_G4_Flow.CompletePath(s);
            long wallet = env.Eco.Wallet;
            Assert.IsTrue(s.EnterFinale());
            Assert.AreEqual(FinaleStage.Intro, s.Finale);
            Assert.IsNull(s.ResolveFinale(true), "can't win from the intro");
            Assert.AreEqual(FinaleStage.Intro, s.Finale);
            var r = s.ResolveFinale(false, "Finale abandoned (restart)");
            Assert.IsNotNull(r);
            Assert.IsTrue(r.IsApplied);
            Assert.AreEqual(FinaleStage.Failed, s.Finale);
            Assert.IsFalse(s.BeginFinaleLive());
            Assert.AreEqual(wallet, env.Eco.Wallet);
            Assert.IsTrue(env.Eco.FinalUnlocked);
            Assert.IsFalse(env.Eco.FinaleWon);
            Assert.AreEqual(RunOutcome.NormalPathVictory, s.Outcome);
        }

        [Test]
        public void G4C19_OfferRequiresUnlockAtBankMoment_NotLaterUnlockOnAnotherProfileWrite()
        {
            // Offer rule (contract §2): FinalUnlocked must be true at the moment the victory bank commits.
            env = new QA_G4_Env(); // debt 1,000,000 — not unlocked
            var s = env.NewRun("c19", minigames: 1);
            QA_G4_Flow.CompletePath(s);
            QA_G4_Flow.AssertNoFinale(s, "victory without the unlock");
            env.Profile.Commit(null, d => { d.debt = 0; d.finalUnlocked = true; }); // unlocked afterwards (outside the run)
            QA_G4_Flow.AssertNoFinale(s, "unlock after the bank does not open an offer on the settled run");
        }

        [Test]
        public void G4C20_TwoFinaleTransactionsAreSeparate_IdsDistinct_BothOncePerRun()
        {
            env = new QA_G4_Env(debt: 0, unlocked: true);
            var s = env.NewRun("c20");
            QA_G4_Flow.CompletePath(s);
            Assert.AreEqual("run:c20:victory", s.TerminalTransaction.TransactionId);
            QA_G4_Flow.Enter(s);
            Assert.IsTrue(s.ResolveFinale(true).IsApplied);
            Assert.AreEqual("run:c20:finale", s.FinaleTransaction.TransactionId);
            Assert.AreNotEqual(s.TerminalTransaction.TransactionId, s.FinaleTransaction.TransactionId);
            Assert.AreEqual("run:c20:victory", s.TerminalTransaction.TransactionId, "the bank record is not replaced by the finale");
            var d = env.Disk();
            Assert.AreEqual(1, QA_G4_Env.CountId(d, "run:c20:victory"));
            Assert.AreEqual(1, QA_G4_Env.CountId(d, "run:c20:finale"));
        }

        [Test]
        public void G4C21_CompletedGameStatus_SurvivesSeveralRelaunches_AndLaterRuns()
        {
            env = new QA_G4_Env(debt: 0, unlocked: true);
            var s = env.NewRun("c21");
            QA_G4_Flow.CompletePath(s);
            QA_G4_Flow.Enter(s);
            Assert.IsTrue(s.ResolveFinale(true).IsApplied);
            for (int i = 0; i < 3; i++)
            {
                var load = env.Open();
                Assert.AreEqual(ProfileLoadOutcome.Loaded, load.Outcome, load.Message);
                Assert.IsTrue(env.Eco.FinaleWon, "relaunch " + (i + 1));
            }
            var later = env.NewRun("c21b");
            Assert.IsTrue(later.Start().IsApplied);
            Assert.IsTrue(later.BeginLive());
            Assert.IsTrue(later.PlayerDied("QA").IsApplied);
            env.Open();
            Assert.IsTrue(env.Eco.FinaleWon, "a later death never clears FinaleWon");
            Assert.IsTrue(env.Eco.FinalUnlocked);
        }
    }
}
