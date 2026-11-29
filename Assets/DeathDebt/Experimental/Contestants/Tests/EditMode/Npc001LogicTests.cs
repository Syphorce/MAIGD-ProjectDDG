using System.Collections.Generic;
using DeathDebt.Core.Economy;
using DeathDebt.Core.Profile;
using DeathDebt.Core.Progression;
using NUnit.Framework;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants.Tests
{
    /// <summary>TNC-NPC-001 Engineering L1 (EditMode, engine-free rules). Category NPC001.</summary>
    [Category("NPC001")]
    public class Npc001LogicTests
    {
        // ---- survivor payout ----

        [Test] public void Split_ZeroSurvivors_NobodyPaid_HouseKeepsPot()
        {
            var s = ContestantLogic.SplitPot(1000, 0);
            Assert.AreEqual(0, s.sharePerSurvivor);
            Assert.AreEqual(1000, s.houseRemainder);
        }

        [Test] public void Split_OneSurvivor_GetsEverything()
        {
            var s = ContestantLogic.SplitPot(14250, 1);
            Assert.AreEqual(14250, s.sharePerSurvivor);
            Assert.AreEqual(0, s.houseRemainder);
        }

        [Test] public void Split_Multiple_RoundsDown_RemainderToHouse()
        {
            var s = ContestantLogic.SplitPot(14250, 20);
            Assert.AreEqual(712, s.sharePerSurvivor); // 712.5 → 712
            Assert.AreEqual(10, s.houseRemainder);    // 14250 − 712×20
            var t = ContestantLogic.SplitPot(100, 3);
            Assert.AreEqual(33, t.sharePerSurvivor);
            Assert.AreEqual(1, t.houseRemainder);
            Assert.AreEqual(t.pot, t.sharePerSurvivor * t.survivors + t.houseRemainder);
        }

        [Test] public void Split_NegativePot_IsZero()
        {
            var s = ContestantLogic.SplitPot(-50, 4);
            Assert.AreEqual(0, s.sharePerSurvivor);
            Assert.AreEqual(0, s.houseRemainder);
        }

        // ---- targeting ----

        [Test] public void PickWeighted_HumanWeight3_Npc1_MatchesExpectedShare()
        {
            var rng = new System.Random(42);
            var w = new List<double> { 3, 1, 1, 1, 1 }; // human + 4 NPCs → human share 3/7
            int human = 0, n = 70000;
            for (int i = 0; i < n; i++) if (ContestantLogic.PickWeighted(w, rng) == 0) human++;
            Assert.AreEqual(3.0 / 7.0, (double)human / n, 0.01);
            Assert.AreEqual(3.0 / 7.0, ContestantLogic.HumanTargetShare(3, 1, 4), 1e-9);
        }

        [Test] public void PickWeighted_ZeroWeights_NeverPicked_NoneEligibleIsMinusOne()
        {
            var rng = new System.Random(1);
            var w = new List<double> { 0, 2, 0 };
            for (int i = 0; i < 1000; i++) Assert.AreEqual(1, ContestantLogic.PickWeighted(w, rng));
            Assert.AreEqual(-1, ContestantLogic.PickWeighted(new List<double> { 0, 0 }, rng));
            Assert.AreEqual(-1, ContestantLogic.PickWeighted(new List<double>(), rng));
        }

        [Test] public void PopulationMultiplier_ScalesAndCaps()
        {
            Assert.AreEqual(1.0, ContestantLogic.PopulationMultiplier(0, 0.04, 1.75), 1e-9);
            Assert.AreEqual(1.36, ContestantLogic.PopulationMultiplier(9, 0.04, 1.75), 1e-9);
            Assert.AreEqual(1.75, ContestantLogic.PopulationMultiplier(19, 0.04, 1.75), 1e-9);
            Assert.AreEqual(1.0, ContestantLogic.PopulationMultiplier(19, 0.04, 0.5), 1e-9); // never below 1
        }

        // ---- archetypes ----

        [Test] public void Distribute_FullPopulation_Is_4_4_4_4_3()
        {
            CollectionAssert.AreEqual(new[] { 4, 4, 4, 4, 3 }, ContestantLogic.Distribute(19, new[] { 4, 4, 4, 4, 3 }));
        }

        [TestCase(0)] [TestCase(1)] [TestCase(4)] [TestCase(9)] [TestCase(19)]
        public void Distribute_SumsToPopulation(int pop)
        {
            var r = ContestantLogic.Distribute(pop, new[] { 4, 4, 4, 4, 3 });
            int sum = 0; foreach (var x in r) sum += x;
            Assert.AreEqual(pop, sum);
        }

        [Test] public void ArchetypeSlots_DefaultConfig_HasAllFiveArchetypes()
        {
            var cfg = ScriptableObject.CreateInstance<ContestantExperimentConfig>();
            var slots = cfg.ArchetypeSlots(19, new System.Random(3));
            var counts = new Dictionary<ContestantArchetype, int>();
            foreach (var s in slots) { counts.TryGetValue(s, out int c); counts[s] = c + 1; }
            Assert.AreEqual(4, counts[ContestantArchetype.Daredevil]);
            Assert.AreEqual(4, counts[ContestantArchetype.Cautious]);
            Assert.AreEqual(4, counts[ContestantArchetype.Opportunist]);
            Assert.AreEqual(4, counts[ContestantArchetype.Rookie]);
            Assert.AreEqual(3, counts[ContestantArchetype.Veteran]);
            Object.DestroyImmediate(cfg);
        }

        [Test] public void Traits_SampledInsideArchetypeRanges_AndDifferPerContestant()
        {
            var p = ContestantExperimentConfig.DefaultArchetypes()[0]; // Daredevil
            var rng = new System.Random(9);
            var a = ContestantTraits.Sample(p, rng);
            var b = ContestantTraits.Sample(p, rng);
            Assert.That(a.riskTolerance, Is.InRange(p.riskTolerance.min, p.riskTolerance.max));
            Assert.That(a.reactionDelay, Is.InRange(p.reactionDelay.min, p.reactionDelay.max));
            Assert.AreNotEqual(a.riskTolerance, b.riskTolerance);
        }

        // ---- roster ----

        [Test] public void NextRoster_OnlyAliveReturn()
        {
            var next = ContestantLogic.NextRoster(new[] { 0, 1, 2, 3 }, new[] { 1, 3 }, true, out bool auto);
            CollectionAssert.AreEqual(new[] { 1, 3 }, next);
            Assert.IsFalse(auto);
        }

        [Test] public void NextRoster_NoneAlive_AutoResetRestoresFullRoster()
        {
            var next = ContestantLogic.NextRoster(new[] { 0, 1, 2 }, new int[0], true, out bool auto);
            CollectionAssert.AreEqual(new[] { 0, 1, 2 }, next);
            Assert.IsTrue(auto);
            var none = ContestantLogic.NextRoster(new[] { 0, 1, 2 }, new int[0], false, out bool auto2);
            Assert.IsEmpty(none);
            Assert.IsFalse(auto2);
        }

        // ---- NPC-002 turret twins ----

        static readonly float[] Offsets = { -22.5f, 22.5f, 90f, -90f, 45f, -45f, 67.5f, -67.5f, 11.25f, -11.25f };

        [Test] public void TwinBearings_ArtThreeSixTurrets_FillEvenRing_AvoidMarkers()
        {
            var taken = new List<float> { 45f, 225f, 135f, 315f, 67.5f, 247.5f };
            var twins = new List<float>();
            foreach (var b in new[] { 45f, 225f, 135f, 315f, 67.5f, 247.5f })
            {
                float t = ContestantLogic.PickTwinBearing(b, taken, Offsets, 20f, 15f);
                Assert.IsFalse(float.IsNaN(t), $"twin of {b}");
                taken.Add(t); twins.Add(t);
            }
            CollectionAssert.AreEquivalent(new[] { 22.5f, 202.5f, 112.5f, 292.5f, 157.5f, 337.5f }, twins);
            for (int i = 0; i < taken.Count; i++)
            {
                for (int m = 0; m < 4; m++) Assert.GreaterOrEqual(Mathf.Abs(Mathf.DeltaAngle(taken[i], m * 90f)), 15f, "clear of compass markers");
                for (int j = i + 1; j < taken.Count; j++) Assert.GreaterOrEqual(Mathf.Abs(Mathf.DeltaAngle(taken[i], taken[j])), 20f, "no stacked turrets");
            }
        }

        [Test] public void TwinBearing_NoFreeSlot_IsNaN()
        {
            var full = new List<float>();
            for (int i = 0; i < 36; i++) full.Add(i * 10f);
            Assert.IsTrue(float.IsNaN(ContestantLogic.PickTwinBearing(45f, full, Offsets, 20f, 15f)));
        }

        // ---- input latching (no motor needed) ----

        [Test] public void AIInput_JumpRequestedBetweenFrames_DeliveredOnce()
        {
            var input = new AIMotorInput(null);
            input.RequestJump();
            Assert.IsFalse(input.JumpPressed, "not visible before the motor frame starts");
            input.BeginMotorFrame(0.016f);
            Assert.IsTrue(input.JumpPressed);
            Assert.IsTrue(input.JumpPressed, "stable for every read within the same motor frame");
            input.BeginMotorFrame(0.016f);
            Assert.IsFalse(input.JumpPressed, "consumed exactly once");
            Assert.AreEqual(1, input.JumpsDelivered);
        }

        [Test] public void AIInput_TwoRequestsBeforeOneFrame_AreOnePress_NoneLost()
        {
            var input = new AIMotorInput(null);
            input.RequestJump();
            input.RequestJump();
            input.BeginMotorFrame(0.016f);
            Assert.IsTrue(input.JumpPressed);
            input.BeginMotorFrame(0.016f);
            Assert.IsFalse(input.JumpPressed);
        }

        [Test] public void AIInput_CrouchHold_ExpiresAfterDuration()
        {
            var input = new AIMotorInput(null);
            input.BeginMotorFrame(0.1f);
            input.PressCrouch(0.3f);
            input.BeginMotorFrame(0.1f);
            Assert.IsTrue(input.CrouchPressed);
            Assert.IsTrue(input.CrouchHeld);
            input.BeginMotorFrame(0.1f);
            Assert.IsFalse(input.CrouchPressed);
            input.BeginMotorFrame(0.15f);
            Assert.IsFalse(input.CrouchHeld);
        }

        [Test] public void AIInput_ClearDropsPendingPresses()
        {
            var input = new AIMotorInput(null);
            input.RequestJump();
            input.HoldSprint(5f);
            input.Clear();
            input.BeginMotorFrame(0.016f);
            Assert.IsFalse(input.JumpPressed);
            Assert.IsFalse(input.SprintHeld);
        }

        // ---- economy seam (Core) ----

        static EconomyService NewEconomy(out ProfileService profile)
        {
            profile = new ProfileService(new MemoryProfileStore());
            profile.Load();
            return new EconomyService(profile, UpgradeCatalog.CreateTemp(), ContractCatalog.CreateTemp(), new EconomyConfig());
        }

        [Test] public void Economy_VictoryShare_BanksOnlyShare_AndClearsCarried()
        {
            var eco = NewEconomy(out var profile);
            Assert.IsTrue(eco.StartRun("r1").IsApplied);
            Assert.IsTrue(eco.Payout("p1", 1000).IsApplied);
            long carried = eco.CarriedCash;
            long walletBefore = profile.Wallet;
            var split = ContestantLogic.SplitPot(carried, 3);
            var r = eco.NormalPathVictoryCommitted("v1", "r1", split.sharePerSurvivor);
            Assert.IsTrue(r.IsApplied);
            Assert.AreEqual(walletBefore + split.sharePerSurvivor, profile.Wallet);
            Assert.AreEqual(split.sharePerSurvivor, r.WalletDelta);
            Assert.AreEqual(0, eco.CarriedCash);
            Assert.AreEqual(-carried, r.CarriedCashDelta);
        }

        [Test] public void Economy_VictoryShare_DuplicateCallback_DoesNotPayTwice()
        {
            var eco = NewEconomy(out var profile);
            eco.StartRun("r1");
            eco.Payout("p1", 1000);
            eco.NormalPathVictoryCommitted("v1", "r1", 300);
            long after = profile.Wallet;
            var dup = eco.NormalPathVictoryCommitted("v1", "r1", 300);
            Assert.AreEqual(TransactionStatus.Duplicate, dup.Status);
            Assert.AreEqual(after, profile.Wallet);
            var second = eco.NormalPathVictoryCommitted("v2", "r1", 300);
            Assert.IsFalse(second.IsApplied, "one victory per run");
            Assert.AreEqual(after, profile.Wallet);
        }

        [Test] public void Economy_NoShare_ProductionPath_BanksAll()
        {
            var eco = NewEconomy(out var profile);
            eco.StartRun("r1");
            eco.Payout("p1", 1000);
            long carried = eco.CarriedCash;
            long w = profile.Wallet;
            var r = eco.NormalPathVictoryCommitted("v1", "r1");
            Assert.AreEqual(w + carried, profile.Wallet);
            Assert.AreEqual(-carried, r.CarriedCashDelta);
        }

        [Test] public void Economy_DebtRule_StillAppliesAtPayout()
        {
            var eco = NewEconomy(out var profile);
            long debt = profile.Debt;
            eco.StartRun("r1");
            var p = eco.Payout("p1", 1000);
            Assert.AreEqual(debt > 0 ? 50 : 0, -p.DebtDelta, "5% of the payout goes to debt (existing rule, unchanged)");
        }
    }
}
