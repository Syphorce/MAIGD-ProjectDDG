using System;
using System.Collections.Generic;
using DeathDebt.Core.Economy;
using DeathDebt.Core.Profile;
using DeathDebt.Core.Progression;
using DeathDebt.Core.Run;
using NUnit.Framework;

namespace DeathDebt.Tests.QA
{
    /// <summary>
    /// Independent QA (G2) shared fixture: one in-memory profile session (MemoryProfileStore) with its ProfileService and
    /// EconomyService, the way G2 keeps debt changes across runs inside one session. Pure C#, no UnityEngine.
    /// </summary>
    internal sealed class QA_G2_CoreEnv
    {
        public readonly MemoryProfileStore Store = new MemoryProfileStore();
        public readonly UpgradeCatalog Up = UpgradeCatalog.CreateTemp();
        public readonly ContractCatalog Con = ContractCatalog.CreateTemp();
        public EconomyConfig Config;
        public RunBalance Balance;
        public ProfileService Profile;
        public EconomyService Eco;

        public QA_G2_CoreEnv(EconomyConfig config = null, RunBalance balance = null)
        {
            Config = config ?? new EconomyConfig();
            Balance = balance ?? new RunBalance();
            Profile = new ProfileService(Store);
            Profile.Load();
            Profile.Save();
            Eco = new EconomyService(Profile, Up, Con, Config);
        }

        /// <summary>Economy config with no automatic deduction, so carried cash equals the payout exactly.</summary>
        public static EconomyConfig NoDeduction()
        {
            return new EconomyConfig { DeductionRate = 0m };
        }

        public void SetDebt(long debt) { Profile.Commit(null, d => d.debt = debt); }

        public RunSession NewRun(string runId, params MinigameTerms[] path)
        {
            return new RunSession(Eco, Config, Balance, path, runId);
        }

        public RunSession NewRunWithLuck(string runId, int permanentLuck, params MinigameTerms[] path)
        {
            return new RunSession(Eco, Config, Balance, path, runId, permanentLuck);
        }

        public string Ledger() { return "debt=" + Eco.Debt + " wallet=" + Eco.Wallet + " carried=" + Eco.CarriedCash + " runLuck=" + Eco.RunLuck; }

        /// <summary>A second ProfileService over the same in-memory store (what a later run in the same session would read).</summary>
        public ProfileService Reread()
        {
            var p = new ProfileService(Store);
            p.Load();
            return p;
        }
    }

    internal static class QA_G2_Terms
    {
        public static MinigameTerms Ok(long payout, string name = "mg")
        {
            return new MinigameTerms { Name = name, Payout = payout, Penalty = PenaltyKind.None };
        }

        public static MinigameTerms Fin(long payout, long financialPenalty, string name = "mg")
        {
            return new MinigameTerms { Name = name, Payout = payout, Penalty = PenaltyKind.Financial, FinancialPenalty = financialPenalty };
        }

        public static MinigameTerms Hp(long payout, int healthPenalty, string name = "mg")
        {
            return new MinigameTerms { Name = name, Payout = payout, Penalty = PenaltyKind.Health, HealthPenalty = healthPenalty };
        }
    }

    /// <summary>Drives a RunSession the way the Unity sequencer would, tracking Health as a plain int.</summary>
    internal sealed class QA_G2_Driver
    {
        public readonly RunSession S;
        public readonly int Max;
        public int Health;

        public QA_G2_Driver(RunSession session, int maxHealth)
        {
            S = session;
            Max = maxHealth;
            Health = maxHealth;
        }

        public QA_G2_Driver Start()
        {
            var r = S.Start();
            Assert.IsTrue(r.IsApplied, "Start: " + r.Status + "/" + r.Reason);
            return this;
        }

        /// <summary>Intro → Live → Resolve, applying any Health penalty (clamped at 0). Does not call CompleteResolve.</summary>
        public ObjectiveResolution Play(bool success)
        {
            Assert.AreEqual(RunPhase.MinigameIntro, S.Phase, "Play expects the minigame intro");
            Assert.IsTrue(S.BeginLive(), "BeginLive");
            var res = S.ResolveObjective(success, Max, Health);
            Assert.IsNotNull(res, "first ResolveObjective must commit");
            if (res.HealthPenalty != null) Health = Math.Max(0, Health - res.HealthPenalty.Damage);
            return res;
        }

        /// <summary>Play, then CompleteResolve with the post-penalty Health.</summary>
        public ObjectiveResolution PlayAndComplete(bool success)
        {
            var res = Play(success);
            S.CompleteResolve(Health);
            return res;
        }

        /// <summary>SAVE and continue to the next minigame.</summary>
        public void SaveAndContinue()
        {
            Assert.AreEqual(RunPhase.Intermission, S.Phase, "expected an intermission");
            Assert.IsTrue(S.Save().IsApplied, "Save");
            Assert.IsTrue(S.ContinueToNext(), "ContinueToNext");
        }
    }

    /// <summary>A card for rarity sampling (WeightedDraw needs reference types).</summary>
    internal sealed class QA_G2_Card
    {
        public readonly string Id;
        public readonly CardRarity Rarity;
        public QA_G2_Card(string id, CardRarity rarity) { Id = id; Rarity = rarity; }
        public override string ToString() { return Id; }

        public static List<QA_G2_Card> Pool()
        {
            return new List<QA_G2_Card>
            {
                new QA_G2_Card("c1", CardRarity.Common), new QA_G2_Card("c2", CardRarity.Common),
                new QA_G2_Card("c3", CardRarity.Common), new QA_G2_Card("c4", CardRarity.Common),
                new QA_G2_Card("u1", CardRarity.Uncommon), new QA_G2_Card("u2", CardRarity.Uncommon),
                new QA_G2_Card("u3", CardRarity.Uncommon),
                new QA_G2_Card("r1", CardRarity.Rare), new QA_G2_Card("r2", CardRarity.Rare),
            };
        }
    }
}
