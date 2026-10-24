using System;
using System.IO;
using System.Linq;
using DeathDebt.Core.Economy;
using DeathDebt.Core.Profile;
using DeathDebt.Core.Progression;
using DeathDebt.Core.Run;
using NUnit.Framework;

// Independent QA (G5, Release Candidate Stabilization, workstream D: persistence & economy verification).
// Derived from the HCD G5 authorization (the 18-item persistence/economy list), GDD Rev 2 §5.1–§5.7, §8.4, §10.6 and the
// G3/G4 persistence contracts. These tests close the Partial items of the G5 coverage matrix (evidence folder
// qa\G5_persistence_coverage.md): end-to-end chains on a real FileProfileStore in a temp folder, where every committed
// transaction must already be on disk when it is acknowledged, and every relaunch is a brand-new store/service/economy.
// The Core part is pure C# (no UnityEngine) so it also builds in the external dotnet harness together with
// QA_G4_CoreTests.cs (QA_G4_Env). The slot-isolation test at the bottom needs Unity (ProfileHost) and is compiled only
// inside Unity. Never touches the real persistentDataPath profiles.
namespace DeathDebt.Tests.QA
{
    public class QA_G5_PersistenceTests
    {
        QA_G4_Env env;

        [TearDown]
        public void TearDown() { if (env != null) env.Dispose(); env = null; }

        const int Max = 100;

        static MinigameTerms Ok(long payout) { return new MinigameTerms { Name = "mg", Payout = payout, Penalty = PenaltyKind.None }; }

        static MinigameTerms Fin(long payout, long penalty)
        {
            return new MinigameTerms { Name = "mg", Payout = payout, Penalty = PenaltyKind.Financial, FinancialPenalty = penalty };
        }

        /// <summary>What a freshly launched process reads from disk must equal the live (acknowledged) profile.</summary>
        static void AssertDurable(QA_G4_Env e, string step)
        {
            var d = e.Disk();
            var live = e.Profile.Snapshot();
            Assert.AreEqual(live.debt, d.debt, step + ": debt on disk == acknowledged debt");
            Assert.AreEqual(live.wallet, d.wallet, step + ": wallet on disk == acknowledged wallet");
            Assert.AreEqual(live.finalUnlocked, d.finalUnlocked, step + ": FinalUnlocked on disk");
            Assert.AreEqual(live.finaleWon, d.finaleWon, step + ": FinaleWon on disk");
            Assert.AreEqual(live.movementSpeedTier, d.movementSpeedTier, step + ": speed tier on disk");
            Assert.AreEqual(live.maxHealthTier, d.maxHealthTier, step + ": max-health tier on disk");
            Assert.AreEqual(live.luckTier, d.luckTier, step + ": luck tier on disk");
            CollectionAssert.AreEquivalent(live.ownedContracts, d.ownedContracts, step + ": Contracts on disk");
            CollectionAssert.AreEquivalent(live.appliedTransactionIds, d.appliedTransactionIds, step + ": transaction ids on disk");
        }

        /// <summary>Relaunch: a brand-new store/service/economy over the same file. The file must load cleanly (no recovery).</summary>
        static void Relaunch(QA_G4_Env e, string when)
        {
            var r = e.Open();
            Assert.AreEqual(ProfileLoadOutcome.Loaded, r.Outcome, "relaunch " + when + ": " + r.Message);
            e.Profile.Save(); // ProfileHost writes the loaded profile back at startup
        }

        /// <summary>Plays every remaining minigame of <paramref name="s"/> successfully (SAVE in each intermission).</summary>
        static void ClearRest(RunSession s)
        {
            while (!s.IsTerminal)
            {
                Assert.AreEqual(RunPhase.MinigameIntro, s.Phase, "intro of minigame " + (s.Index + 1));
                Assert.IsTrue(s.BeginLive());
                var res = s.ResolveObjective(true, Max, Max);
                Assert.IsNotNull(res);
                Assert.IsFalse(res.Pending, "payout saved");
                s.CompleteResolve(Max);
                if (s.Phase == RunPhase.Intermission)
                {
                    Assert.IsTrue(s.Save().IsApplied);
                    Assert.IsTrue(s.ContinueToNext());
                }
            }
        }

        // ---------------------------------------------------------------------------------------------------------------
        // Items 1–8, 10–12 and the wallet / carried-cash separation, as ONE fresh-profile chain on disk.
        // ---------------------------------------------------------------------------------------------------------------

        [Test]
        public void G5D01_FreshProfile_FullNormalPath_EveryMoneyKind_DurableBeforeAck_RelaunchAfterEachCommit_WalletAndCarriedSeparate()
        {
            env = new QA_G4_Env();

            // 1 fresh profile start (D14: $1,000,000 debt, wallet $0, nothing owned, nothing unlocked)
            Assert.AreEqual(ProfileLoadOutcome.NewProfile, env.Profile.LastLoad.Outcome);
            var fresh = env.Disk();
            Assert.AreEqual(1000000, fresh.debt, "fresh debt");
            Assert.AreEqual(0, fresh.wallet, "fresh wallet");
            Assert.IsFalse(fresh.finalUnlocked, "fresh: final not unlocked");
            Assert.IsFalse(fresh.finaleWon, "fresh: not completed");
            Assert.AreEqual(0, fresh.movementSpeedTier + fresh.maxHealthTier + fresh.luckTier, "fresh: no upgrades");
            Assert.AreEqual(0, fresh.ownedContracts.Count, "fresh: no Contracts");
            Assert.AreEqual(0, fresh.appliedTransactionIds.Count, "fresh: no transactions");
            var mods0 = env.Eco.GetRunStartModifiers();
            Assert.AreEqual(0, mods0.StarterCash);
            Assert.AreEqual(0, mods0.MaxHealthBonus);
            Assert.AreEqual(0, mods0.PermanentLuck);
            Assert.AreEqual(0, mods0.ProtectionCharges);
            Assert.AreEqual(1.0, mods0.MoveSpeedMultiplier, 1e-9);

            long debt = 1000000, wallet = 0, carried = 0;
            int hp = Max;
            var s = new RunSession(env.Eco, env.Config, env.Balance, new[] { Ok(15000), Fin(20000, 4000), Fin(25000, 5000), Ok(40000) }, "g5d01-a", 0, false);
            Assert.IsTrue(s.Start().IsApplied);
            Assert.AreEqual(0, s.CarriedCash, "a run starts with $0 carried cash (no Contract owned)");
            Assert.AreEqual(wallet, env.Eco.Wallet);

            // 2 paid objective + 3 automatic debt deduction (A = floor(P x 5%) capped at debt, rest to carried cash)
            Assert.IsTrue(s.BeginLive());
            var r0 = s.ResolveObjective(true, Max, hp);
            long a0 = QA_G4_Env.Deduction(15000, debt);
            Assert.AreEqual(750, a0, "floor(15000 x 0.05)");
            Assert.IsTrue(r0.Transaction.IsApplied);
            Assert.AreEqual(a0, r0.Deduction, "automatic deduction");
            Assert.AreEqual(15000 - a0, r0.CashToCarried, "payout remainder to carried cash");
            debt -= a0; carried += 15000 - a0;
            Assert.AreEqual(debt, env.Eco.Debt);
            Assert.AreEqual(carried, s.CarriedCash);
            Assert.AreEqual(wallet, env.Eco.Wallet, "a payout never touches the wallet");
            AssertDurable(env, "after the paid objective");
            Assert.AreEqual(debt, env.Disk().debt, "deduction committed to disk before the run ends");
            Assert.IsNull(s.CompleteResolve(hp));
            Assert.AreEqual(RunPhase.Intermission, s.Phase);

            // 7 heal purchase (carried cash only, run's fixed price)
            hp = 60;
            long healPrice = s.HealPrice;
            Assert.AreEqual(env.Balance.HealPrice, healPrice);
            int healAmount = s.HealAmount;
            var heal = s.BuyHeal(hp, Max);
            Assert.IsTrue(heal.IsApplied, "heal bought");
            carried -= healPrice;
            hp = Math.Min(Max, hp + healAmount);
            Assert.AreEqual(carried, s.CarriedCash, "heal paid from carried cash");
            Assert.AreEqual(wallet, env.Eco.Wallet, "heal never touches the wallet");
            Assert.AreEqual(debt, env.Eco.Debt, "heal never touches the debt");
            AssertDurable(env, "after the heal");

            // 6 card purchase (BUY primary choice, carried cash only)
            var card = s.Buy("C01", 3000);
            Assert.IsTrue(card.IsApplied, "card bought");
            carried -= 3000;
            Assert.AreEqual(carried, s.CarriedCash, "card paid from carried cash");
            Assert.AreEqual(wallet, env.Eco.Wallet, "card never touches the wallet");
            Assert.AreEqual(debt, env.Eco.Debt, "card never touches the debt");
            var diskMid = env.Disk();
            Assert.AreEqual(0, diskMid.wallet, "nothing of the run's carried cash is on disk as wallet");
            AssertDurable(env, "after the card");
            Assert.IsTrue(s.ContinueToNext());

            // 4 failed objective, cash penalty fully covered: cash only, no Health, debt unchanged
            Assert.IsTrue(s.BeginLive());
            var r1 = s.ResolveObjective(false, Max, hp);
            Assert.IsFalse(r1.Success);
            Assert.AreEqual(0, r1.Payout, "failure pays nothing");
            Assert.AreEqual(4000, r1.CashTaken, "penalty from carried cash");
            Assert.IsNull(r1.HealthPenalty, "covered penalty costs no Health");
            carried -= 4000;
            Assert.AreEqual(carried, s.CarriedCash);
            Assert.AreEqual(debt, env.Eco.Debt, "a penalty never changes the debt");
            Assert.AreEqual(wallet, env.Eco.Wallet, "a penalty never touches the wallet");
            Assert.IsNull(s.CompleteResolve(hp));
            Assert.AreEqual(RunPhase.Intermission, s.Phase);

            // 5 manual debt repayment (REPAY: carried cash -> debt, committed at once)
            var rep = s.Repay(1000);
            Assert.IsTrue(rep.IsApplied, "repay");
            Assert.AreEqual(1000, rep.DebtReduction);
            debt -= 1000; carried -= 1000;
            Assert.AreEqual(debt, env.Eco.Debt);
            Assert.AreEqual(carried, s.CarriedCash);
            Assert.AreEqual(wallet, env.Eco.Wallet, "repay never touches the wallet");
            AssertDurable(env, "after the repayment");
            Assert.AreEqual(debt, env.Disk().debt, "repayment on disk before the run ends");
            Assert.IsTrue(s.ContinueToNext());

            // 4 failed objective with a shortfall: all cash taken, the unpaid share becomes Health (never negative cash)
            Assert.IsTrue(s.BeginLive());
            long cashBefore = carried;
            Assert.Less(cashBefore, 5000, "precondition: carried cash below the penalty");
            Assert.Greater(cashBefore, 0, "precondition: some carried cash");
            var r2 = s.ResolveObjective(false, Max, hp);
            Assert.AreEqual(cashBefore, r2.CashTaken, "all available cash taken");
            Assert.AreEqual(0, s.CarriedCash, "carried cash is never negative");
            Assert.IsNotNull(r2.HealthPenalty, "shortfall converted to Health");
            Assert.Greater(r2.HealthPenalty.Damage, 0);
            Assert.Less(r2.HealthPenalty.Damage, hp, "precondition for this chain: the conversion is not lethal");
            carried = 0;
            hp -= r2.HealthPenalty.Damage;
            Assert.AreEqual(debt, env.Eco.Debt, "penalty never changes the debt");
            Assert.IsNull(s.CompleteResolve(hp));
            Assert.AreEqual(RunPhase.Intermission, s.Phase);
            Assert.IsTrue(s.Save().IsApplied);
            Assert.IsTrue(s.ContinueToNext());

            // 8 normal-path victory banking (all carried cash -> wallet, once)
            Assert.IsTrue(s.BeginLive());
            var r3 = s.ResolveObjective(true, Max, hp);
            long a3 = QA_G4_Env.Deduction(40000, debt);
            Assert.AreEqual(a3, r3.Deduction);
            debt -= a3; carried += 40000 - a3;
            var bank = s.CompleteResolve(hp);
            Assert.IsNotNull(bank);
            Assert.IsTrue(bank.IsApplied, "victory bank");
            Assert.AreEqual(RunOutcome.NormalPathVictory, s.Outcome);
            Assert.AreEqual(carried, bank.WalletDelta, "exactly the carried cash is banked");
            wallet += carried; carried = 0;
            Assert.AreEqual(0, s.CarriedCash, "carried cash is 0 after the bank");
            Assert.AreEqual(wallet, env.Eco.Wallet);
            Assert.AreEqual(debt, env.Eco.Debt);
            AssertDurable(env, "after the victory bank");

            // 12 relaunch after the committed run
            Relaunch(env, "after the run");
            Assert.AreEqual(debt, env.Eco.Debt, "debt after relaunch");
            Assert.AreEqual(wallet, env.Eco.Wallet, "wallet after relaunch");
            Assert.AreEqual(0, env.Eco.CarriedCash, "carried cash is never restored as money after a relaunch");

            // 10 permanent upgrade purchase (wallet only) + relaunch
            long upPrice = QA_G4_Env.Upgrades().GetTier(UpgradeType.MaxHealth, 1).Price;
            var up = env.Eco.PurchaseUpgradeTier(UpgradeType.MaxHealth, 1);
            Assert.IsTrue(up.IsApplied, "upgrade bought");
            wallet -= upPrice;
            Assert.AreEqual(wallet, env.Eco.Wallet);
            Assert.AreEqual(debt, env.Eco.Debt, "a shop purchase never changes the debt");
            AssertDurable(env, "after the upgrade");
            Relaunch(env, "after the upgrade");
            Assert.AreEqual(1, env.Profile.Snapshot().maxHealthTier, "upgrade tier after relaunch");
            Assert.AreEqual(wallet, env.Eco.Wallet);

            // 11 Contract purchase (wallet only) + relaunch
            var openingCredit = QA_G4_Env.Contracts().Find("contract_opening_credit");
            var ct = env.Eco.PurchaseContract(openingCredit.Id);
            Assert.IsTrue(ct.IsApplied, "Contract bought");
            wallet -= openingCredit.Price;
            Assert.AreEqual(wallet, env.Eco.Wallet);
            AssertDurable(env, "after the Contract");
            Relaunch(env, "after the Contract");
            CollectionAssert.Contains(env.Profile.Snapshot().ownedContracts, openingCredit.Id, "Contract owned after relaunch");
            Assert.AreEqual(1, env.Profile.Snapshot().maxHealthTier, "upgrade still owned");

            // wallet and carried cash stay separate at the next run start: only the Contract's starter cash is carried
            long starter = openingCredit.Effects.Where(x => x.Type == ContractEffectType.StarterCash).Sum(x => x.Magnitude);
            var s2 = new RunSession(env.Eco, env.Config, env.Balance, new[] { Ok(15000) }, "g5d01-b", env.Eco.GetRunStartModifiers().PermanentLuck, false);
            Assert.IsTrue(s2.Start().IsApplied);
            Assert.AreEqual(starter, s2.CarriedCash, "run starts with the Contract starter cash, never with wallet money");
            Assert.AreEqual(wallet, env.Eco.Wallet, "starting a run never moves wallet money into the run");
            Assert.AreEqual(wallet, env.Disk().wallet);
            Assert.AreEqual(10, env.Eco.GetRunStartModifiers().MaxHealthBonus, "upgrade applies at the next run start");
        }

        // ---------------------------------------------------------------------------------------------------------------
        // Items 9, 12, 13, 14, 15, 16 as ONE chain of runs separated by relaunches.
        // ---------------------------------------------------------------------------------------------------------------

        [Test]
        public void G5D02_DeathForfeit_DebtZeroUnlock_FinaleLoss_FinaleWin_EachSurvivesRelaunch_InOneProfile()
        {
            env = new QA_G4_Env(debt: 3000);
            Relaunch(env, "after setup");

            // Run A: progress committed, then death. Forfeits only carried cash; committed deductions/repayment stay.
            var a = env.NewRun("g5d02-a");
            Assert.IsTrue(a.Start().IsApplied);
            Assert.IsTrue(a.BeginLive());
            a.ResolveObjective(true, Max, Max);                  // debt 3000 -> 2250, carried 14250
            a.CompleteResolve(Max);
            Assert.IsTrue(a.Repay(1000).IsApplied);              // debt 1250, carried 13250
            Assert.IsTrue(a.ContinueToNext());
            Assert.IsTrue(a.BeginLive());
            a.ResolveObjective(true, Max, Max);                  // debt 250, carried 32250
            a.CompleteResolve(Max);
            Assert.IsTrue(a.Save().IsApplied);
            Assert.IsTrue(a.ContinueToNext());
            Assert.IsTrue(a.BeginLive());
            Assert.AreEqual(250, env.Eco.Debt);
            long carriedAtDeath = a.CarriedCash;
            Assert.AreEqual(32250, carriedAtDeath);
            var death = a.PlayerDied("hazard");
            Assert.IsNotNull(death);
            Assert.IsTrue(death.IsApplied, "RunDeathForfeit");
            Assert.AreEqual(RunOutcome.Death, a.Outcome);
            Assert.AreEqual(carriedAtDeath, a.Stats.CashForfeited, "all carried cash forfeited");
            Assert.AreEqual(0, env.Eco.CarriedCash);
            Assert.AreEqual(0, env.Eco.Wallet, "death never banks and never touches the wallet");
            Assert.AreEqual(250, env.Eco.Debt, "committed deductions and repayment survive death");
            Assert.AreEqual(FinaleStage.None, a.Finale, "no finale after a death");
            AssertDurable(env, "after death");
            Relaunch(env, "after death");
            Assert.AreEqual(250, env.Eco.Debt);
            Assert.AreEqual(0, env.Eco.Wallet);
            Assert.IsFalse(env.Eco.FinalUnlocked);

            // Run B: debt reaches exactly zero by the automatic deduction -> FinalUnlocked on disk at once; then death.
            var b = env.NewRun("g5d02-b");
            Assert.IsTrue(b.Start().IsApplied);
            Assert.IsTrue(b.BeginLive());
            var rb = b.ResolveObjective(true, Max, Max);
            Assert.AreEqual(250, rb.Deduction, "deduction capped at the remaining debt");
            Assert.AreEqual(0, env.Eco.Debt, "debt exactly zero, never negative");
            Assert.IsTrue(env.Eco.FinalUnlocked);
            Assert.IsTrue(env.Disk().finalUnlocked, "unlock is on disk immediately, not at run end");
            Assert.AreEqual(0, env.Disk().debt);
            b.CompleteResolve(Max);
            Assert.IsTrue(b.Save().IsApplied);
            Assert.IsTrue(b.ContinueToNext());
            Assert.IsTrue(b.BeginLive());
            Assert.IsTrue(b.PlayerDied("hazard").IsApplied);
            Assert.AreEqual(FinaleStage.None, b.Finale, "a death is never offered the finale");
            Relaunch(env, "after unlock + death");
            Assert.IsTrue(env.Eco.FinalUnlocked, "unlock survives death and relaunch");
            Assert.AreEqual(0, env.Eco.Debt);
            Assert.AreEqual(0, env.Eco.Wallet);

            // Run C: completed path banks; finale offered; finale LOST: bank and unlock kept, no run death.
            var c = env.NewRun("g5d02-c");
            Assert.IsTrue(c.Start().IsApplied);
            ClearRest(c);
            Assert.AreEqual(RunOutcome.NormalPathVictory, c.Outcome);
            long walletAfterC = QA_G4_Env.Payouts.Sum();
            Assert.AreEqual(walletAfterC, env.Eco.Wallet, "debt 0: whole payouts carried and banked");
            Assert.AreEqual(walletAfterC, env.Disk().wallet, "bank on disk before the finale");
            Assert.AreEqual(FinaleStage.Offered, c.Finale);
            Assert.IsTrue(c.EnterFinale());
            Assert.IsTrue(c.BeginFinaleLive());
            var lost = c.ResolveFinale(false, "hazard");
            Assert.IsNotNull(lost);
            Assert.IsTrue(lost.IsApplied);
            Assert.AreEqual(FinaleStage.Failed, c.Finale);
            Assert.AreEqual(RunOutcome.NormalPathVictory, c.Outcome, "a finale loss is not a run death");
            Assert.AreEqual(0, c.Stats.CashForfeited, "nothing forfeited by the finale loss");
            Assert.AreEqual(walletAfterC, env.Eco.Wallet, "finale loss never reverses banked money");
            Assert.IsTrue(env.Eco.FinalUnlocked);
            Assert.IsFalse(env.Eco.FinaleWon);
            AssertDurable(env, "after finale loss");
            Relaunch(env, "after finale loss");
            Assert.AreEqual(walletAfterC, env.Eco.Wallet);
            Assert.IsTrue(env.Eco.FinalUnlocked);
            Assert.IsFalse(env.Eco.FinaleWon);

            // Run D: completed path banks again; finale WON -> completed-game state persisted.
            var d = env.NewRun("g5d02-d");
            Assert.IsTrue(d.Start().IsApplied);
            ClearRest(d);
            long walletAfterD = walletAfterC + QA_G4_Env.Payouts.Sum();
            Assert.AreEqual(walletAfterD, env.Eco.Wallet);
            Assert.AreEqual(FinaleStage.Offered, d.Finale, "a new completed path offers another attempt");
            Assert.IsTrue(d.EnterFinale());
            Assert.IsTrue(d.BeginFinaleLive());
            var won = d.ResolveFinale(true);
            Assert.IsNotNull(won);
            Assert.IsTrue(won.IsApplied);
            Assert.AreEqual(FinaleStage.Won, d.Finale);
            Assert.IsTrue(env.Eco.FinaleWon);
            Assert.IsTrue(env.Disk().finaleWon, "FinaleWon on disk when acknowledged");
            Assert.AreEqual(walletAfterD, env.Eco.Wallet, "a finale win does not bank again");
            AssertDurable(env, "after finale win");
            for (int i = 1; i <= 2; i++)
            {
                Relaunch(env, "after finale win #" + i);
                Assert.IsTrue(env.Eco.FinaleWon, "completed state survives relaunch #" + i);
                Assert.IsTrue(env.Eco.FinalUnlocked);
                Assert.AreEqual(0, env.Eco.Debt);
                Assert.AreEqual(walletAfterD, env.Eco.Wallet);
            }

            // A later run on the completed profile still works and never clears the completed state.
            var e = env.NewRun("g5d02-e");
            Assert.IsTrue(e.Start().IsApplied, "the game can still be played after completion");
            ClearRest(e);
            Assert.AreEqual(walletAfterD + QA_G4_Env.Payouts.Sum(), env.Eco.Wallet);
            Relaunch(env, "after a post-completion run");
            Assert.IsTrue(env.Eco.FinaleWon, "completed state never clears");
            Assert.AreEqual(0, env.Eco.Debt, "debt never increases");
        }

        // ---------------------------------------------------------------------------------------------------------------
        // Item 18: after a corrupted primary is recovered, the game can keep committing and stays consistent.
        // ---------------------------------------------------------------------------------------------------------------

        [Test]
        public void G5D03_CorruptPrimaryAfterPurchase_RecoversWholeEarlierCommit_NextCommitWritesValidPrimary_EvidenceKept()
        {
            env = new QA_G4_Env(wallet: 10000);
            var before = env.Profile.Snapshot();                            // committed state now in the primary
            string upId = EconomyService.UpgradeTransactionId(UpgradeType.MaxHealth, 1);
            Assert.IsTrue(env.Eco.PurchaseUpgradeTier(UpgradeType.MaxHealth, 1).IsApplied);   // primary: purchase; .bak: before
            string text = File.ReadAllText(env.FilePath);
            string truncated = text.Substring(0, text.Length / 2);
            File.WriteAllText(env.FilePath, truncated);                    // e.g. power loss / disk fault

            var r = env.Open();
            Assert.AreEqual(ProfileLoadOutcome.RecoveredFromBackup, r.Outcome, r.Message);
            var rec = env.Profile.Snapshot();
            // a whole earlier committed state, never a mix: money, tier and transaction log agree with each other
            Assert.AreEqual(before.wallet, rec.wallet, "wallet of the earlier commit");
            Assert.AreEqual(before.debt, rec.debt);
            Assert.AreEqual(before.maxHealthTier, rec.maxHealthTier, "tier of the earlier commit");
            Assert.IsFalse(env.Profile.HasTransaction(upId), "the lost purchase is not recorded as applied");
            Assert.IsNotNull(r.QuarantinedPath);
            Assert.AreEqual(truncated, File.ReadAllText(r.QuarantinedPath), "corrupt evidence preserved");

            env.Profile.Save(); // startup write-back (ProfileHost)
            var probe = new FileProfileStore(env.FilePath) { RetryDelay = null }.Load();
            Assert.AreEqual(ProfileLoadOutcome.Loaded, probe.Outcome, "a valid primary exists again: " + probe.Message);

            // the purchase can be made again, charged exactly once
            long price = QA_G4_Env.Upgrades().GetTier(UpgradeType.MaxHealth, 1).Price;
            Assert.IsTrue(env.Eco.PurchaseUpgradeTier(UpgradeType.MaxHealth, 1).IsApplied);
            Assert.IsTrue(env.Eco.PurchaseUpgradeTier(UpgradeType.MaxHealth, 1).IsDuplicate, "repeat confirm is a duplicate");
            Assert.AreEqual(before.wallet - price, env.Eco.Wallet, "charged once");
            AssertDurable(env, "after re-purchase");

            Relaunch(env, "after recovery and re-purchase");
            Assert.AreEqual(before.wallet - price, env.Eco.Wallet);
            Assert.AreEqual(1, env.Profile.Snapshot().maxHealthTier);
            Assert.AreEqual(1, QA_G4_Env.CountId(env.Profile.Snapshot(), upId), "purchase id recorded once");
            Assert.AreEqual(truncated, File.ReadAllText(r.QuarantinedPath), "evidence survives later saves");
        }

        [Test]
        public void G5D04_CorruptPrimaryAndBackup_FreshProfile_GameContinues_CommitsDurable_EvidenceKept()
        {
            env = new QA_G4_Env(wallet: 500, debt: 400000);
            File.WriteAllText(env.FilePath, "{ \"schemaVersion\": 1, \"debt\": ");
            File.WriteAllText(env.FilePath + ".bak", "\u0000\u0000garbage");
            var r = env.Open();
            Assert.AreEqual(ProfileLoadOutcome.FreshAfterCorruption, r.Outcome, r.Message);
            Assert.AreEqual(ProfileData.StartingDebt, env.Eco.Debt, "fresh profile: starting debt");
            Assert.AreEqual(0, env.Eco.Wallet, "fresh profile: wallet $0");
            env.Profile.Save(); // startup write-back

            var s = env.NewRun("g5d04", hasFinale: false, minigames: 1);
            Assert.IsTrue(s.Start().IsApplied, "a run can start on the recovered (fresh) profile");
            ClearRest(s);
            Assert.AreEqual(RunOutcome.NormalPathVictory, s.Outcome);
            AssertDurable(env, "after the first run on the fresh profile");
            Relaunch(env, "after fresh-after-corruption + run");
            Assert.AreEqual(ProfileData.StartingDebt - QA_G4_Env.Deduction(QA_G4_Env.Payouts[0], ProfileData.StartingDebt), env.Eco.Debt);

            var dir = Path.GetDirectoryName(env.FilePath);
            var corrupt = Directory.GetFiles(dir).Where(f => f.EndsWith(".corrupt", StringComparison.Ordinal)).Select(f => File.ReadAllText(f)).ToList();
            CollectionAssert.Contains(corrupt, "{ \"schemaVersion\": 1, \"debt\": ", "primary evidence kept");
            CollectionAssert.Contains(corrupt, "\u0000\u0000garbage", "backup evidence kept");
        }

        // ---------------------------------------------------------------------------------------------------------------
        // Item 17: every repeated request in one on-disk run applies once; after relaunch every committed id is a no-op.
        // ---------------------------------------------------------------------------------------------------------------

        [Test]
        public void G5D05_RepeatedInputsEverywhere_OneOnDiskRun_EachEffectOnce_IdsOnceOnDisk_ReplayAfterRelaunchNoOp()
        {
            env = new QA_G4_Env(wallet: 20000);
            var s = env.NewRun("g5d05", hasFinale: false, minigames: 3);
            Assert.IsTrue(s.Start().IsApplied);
            Assert.IsFalse(s.Start().IsApplied, "second Run Start refused");

            Assert.IsTrue(s.BeginLive());
            Assert.IsFalse(s.BeginLive(), "second BeginLive refused");
            Assert.IsNotNull(s.ResolveObjective(true, Max, Max));
            long debtAfter1 = env.Eco.Debt, carriedAfter1 = s.CarriedCash;
            Assert.IsNull(s.ResolveObjective(true, Max, Max), "second success report ignored");
            Assert.IsNull(s.ResolveObjective(false, Max, Max), "late failure report ignored");
            Assert.AreEqual(debtAfter1, env.Eco.Debt);
            Assert.AreEqual(carriedAfter1, s.CarriedCash);
            s.CompleteResolve(Max);
            s.CompleteResolve(Max);
            Assert.AreEqual(RunPhase.Intermission, s.Phase);

            Assert.IsTrue(s.BuyHeal(50, Max).IsApplied);
            Assert.IsFalse(s.BuyHeal(50, Max).IsApplied, "second Heal in the same intermission not applied");
            Assert.IsTrue(s.Repay(2000).IsApplied);
            Assert.IsFalse(s.Repay(2000).IsApplied, "second REPAY not applied");
            Assert.IsFalse(s.Buy("C01", 1000).IsApplied, "BUY after REPAY not applied");
            Assert.IsFalse(s.Save().IsApplied, "SAVE after REPAY not applied");
            Assert.AreEqual(debtAfter1 - 2000, env.Eco.Debt, "repaid once");
            Assert.AreEqual(carriedAfter1 - env.Balance.HealPrice - 2000, s.CarriedCash, "one heal + one repay");
            Assert.IsTrue(s.ContinueToNext());
            Assert.IsFalse(s.ContinueToNext(), "second CONTINUE ignored");
            Assert.AreEqual(1, s.Index);

            ClearRest(s);
            long wallet = env.Eco.Wallet;
            Assert.IsNull(s.CompleteResolve(Max), "repeat after the terminal commit ignored");
            Assert.IsNull(s.PlayerDied("late hit"), "a late death never replaces the victory");
            Assert.AreEqual(wallet, env.Eco.Wallet);

            Assert.IsTrue(env.Eco.PurchaseUpgradeTier(UpgradeType.Luck, 1).IsApplied);
            Assert.IsTrue(env.Eco.PurchaseUpgradeTier(UpgradeType.Luck, 1).IsDuplicate, "held confirm: duplicate");
            Assert.IsTrue(env.Eco.PurchaseContract("contract_reprieve").IsApplied);
            Assert.IsFalse(env.Eco.PurchaseContract("contract_reprieve").IsApplied, "second Contract purchase not applied");
            AssertDurable(env, "after the run and shop");

            var disk = env.Disk();
            foreach (var id in disk.appliedTransactionIds.Distinct())
                Assert.AreEqual(1, QA_G4_Env.CountId(disk, id), "id recorded once on disk: " + id);

            Relaunch(env, "before replay");
            var stateBefore = env.Profile.Snapshot();
            Assert.IsTrue(env.Eco.StartRun("g5d05-replay").IsApplied);
            foreach (var id in stateBefore.appliedTransactionIds)
            {
                var rp = env.Eco.Payout(id, 99999);
                Assert.AreEqual(TransactionStatus.Duplicate, rp.Status, "replayed committed id after relaunch: " + id);
            }
            Assert.IsTrue(env.Eco.PurchaseUpgradeTier(UpgradeType.Luck, 1).IsDuplicate, "shop replay after relaunch");
            Assert.AreEqual(stateBefore.debt, env.Eco.Debt, "replays move no debt");
            Assert.AreEqual(stateBefore.wallet, env.Eco.Wallet, "replays move no wallet");
            Assert.AreEqual(1, env.Profile.Snapshot().luckTier);
        }
    }

#if UNITY_5_3_OR_NEWER
    /// <summary>
    /// QA / playtest slots vs the normal "profile" slot (G5 D: "QA/playtest profile slots cannot overwrite the normal
    /// profile slot"). Path resolution only: no file is created and the player's profiles are never touched.
    /// </summary>
    public class QA_G5_SlotIsolationTests
    {
        static bool SameFile(string a, string b)
        {
            // Windows (NTFS) and default macOS file systems are case-insensitive: compare the way the OS resolves the file.
            return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
        }

        [Test]
        public void G5D06_PlaytestSlot_NeverResolvesToTheNormalProfileFile()
        {
            string normal = ProfileHost.PathForSlot(ProfileHost.DefaultSlot);
            Assert.IsFalse(SameFile(normal, ProfileHost.PathForSlot(ProfileHost.PlaytestSlot)), "playtest slot is a different file");
            foreach (var qa in new[] { "qa", "qa_g5", "playtest-2", "smoke", "journey" })
                Assert.IsFalse(SameFile(normal, ProfileHost.PathForSlot(qa)), "QA slot '" + qa + "' is a different file");
        }

        /// <summary>
        /// A slot name that the game treats as a DIFFERENT slot (Slot != "profile") must not resolve to the normal profile's
        /// file. On a case-insensitive file system "-ddProfile PROFILE" currently selects a "QA" slot that reads and writes
        /// profiles/profile.json, i.e. the player's normal save (and "PLAYTEST" opens playtest.json without the playtest
        /// seeding/label). Either the slot must be canonicalised (e.g. lower-cased) or the alias must be refused.
        /// </summary>
        [Test]
        public void G5D07_CaseVariantSlotNames_AreNotADifferentSlotOnTheSameFile()
        {
            string normal = ProfileHost.PathForSlot(ProfileHost.DefaultSlot);
            string playtest = ProfileHost.PathForSlot(ProfileHost.PlaytestSlot);
            foreach (var name in new[] { "Profile", "PROFILE", "pRoFiLe" })
            {
                string slot = ProfileHost.SanitizeSlot(name);
                bool distinctSlot = !string.Equals(slot, ProfileHost.DefaultSlot, StringComparison.Ordinal);
                Assert.IsFalse(distinctSlot && SameFile(normal, ProfileHost.PathForSlot(slot)),
                    "slot '" + slot + "' is treated as a non-default (QA) slot but resolves to the normal profile file " + normal);
            }
            foreach (var name in new[] { "Playtest", "PLAYTEST" })
            {
                string slot = ProfileHost.SanitizeSlot(name);
                bool notPlaytest = !string.Equals(slot, ProfileHost.PlaytestSlot, StringComparison.Ordinal);
                Assert.IsFalse(notPlaytest && SameFile(playtest, ProfileHost.PathForSlot(slot)),
                    "slot '" + slot + "' is not treated as the playtest profile but resolves to the playtest file " + playtest);
            }
        }
    }
#endif
}
