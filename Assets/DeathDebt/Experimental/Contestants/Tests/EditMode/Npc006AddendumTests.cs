using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants.Tests
{
    /// <summary>
    /// TNC-NPC-006 HCD Addendum 01 L1 (Engineering): the pure continuous-competition rules (collapse schedule, qualification, stage
    /// resolution, single-use pickups, value semantics, NPC cash priority) and the authored content (qualified pens, Stage 1 pickups,
    /// NPC-004 baseline untouched, asset defaults keep the Timed Gates baseline). Pure / asset-only; no Play Mode.
    /// </summary>
    public class Npc006AddendumTests
    {
        const string Mods = "Assets/DeathDebt/Experimental/Contestants/Level02/Modules/";
        static readonly float[] Provisional = { 20f, 44f, 70f, 96f, 120f };

        // ---------------- GD-23 collapse schedule ----------------

        [Test] public void Schedule_FollowsTheStageClock_FinishNeverCollapses()
        {
            var s = ContinuousCompetition.BuildCollapseSchedule(Provisional, null, 5, 120f, 6f, 2f);
            Assert.AreEqual(4, s.Count, "modules 1-4 collapse; the finish module (deadline = stage deadline) never does");
            CollectionAssert.AreEqual(new[] { 20f, 44f, 70f, 96f }, s.Select(x => x.deadline).ToArray());
            foreach (var x in s)
            {
                Assert.AreEqual(x.deadline - 2f, x.dropStart, 1e-4, "the crumble wave ends exactly at the deadline");
                Assert.AreEqual(x.dropStart - 6f, x.warnAt, 1e-4, "warning precedes the first drop");
            }
        }

        [Test] public void Schedule_IsMonotonic_AndSkipsNonCollapsingModules()
        {
            var s = ContinuousCompetition.BuildCollapseSchedule(new[] { 30f, 25f, 70f }, new[] { true, true, false }, 3, 120f, 6f, 2f);
            Assert.AreEqual(2, s.Count);
            Assert.Greater(s[1].deadline, s[0].deadline, "a later module never collapses before an earlier one");
            Assert.IsFalse(s.Any(x => x.phase == 2), "a module that does not collapse is skipped");
        }

        [Test] public void Schedule_DoesNotDependOnAnyContestant()
        {
            // The schedule is a pure function of configuration: no position / leader input exists (QA-048 by construction).
            var a = ContinuousCompetition.BuildCollapseSchedule(Provisional, null, 5, 120f, 6f, 2f);
            var b = ContinuousCompetition.BuildCollapseSchedule(Provisional, null, 5, 120f, 6f, 2f);
            CollectionAssert.AreEqual(a.Select(x => x.warnAt), b.Select(x => x.warnAt));
        }

        // ---------------- GD-26 qualification & resolution ----------------

        [Test] public void Qualification_AllFinishersQualify_NoDuplicates_PositionsByOrder()
        {
            var q = new ContinuousCompetition.QualificationBook();
            Assert.AreEqual(1, q.Qualify("#03", 41f));
            Assert.AreEqual(2, q.Qualify("YOU", 47f));
            Assert.AreEqual(0, q.Qualify("#03", 50f), "duplicate qualification is refused");
            for (int i = 0; i < 18; i++) Assert.AreEqual(3 + i, q.Qualify("#n" + i, 60f + i), "no limited slots");
            Assert.AreEqual(20, q.Count);
            Assert.AreEqual(1, q.Duplicates);
        }

        [Test] public void Resolution_FirstFinisherDoesNotEndTheStage()
        {
            Assert.AreEqual(ContinuousCompetition.Resolution.Continue, ContinuousCompetition.Resolve(true, true, 5, 50f, 120f));
            Assert.AreEqual(ContinuousCompetition.Resolution.Continue, ContinuousCompetition.Resolve(true, false, 0, 50f, 120f), "NPCs all done but the human still racing: keep going");
        }

        [Test] public void Resolution_AllTerminal_Deadline_And_HumanTimeout()
        {
            Assert.AreEqual(ContinuousCompetition.Resolution.AllTerminal, ContinuousCompetition.Resolve(true, true, 0, 80f, 120f));
            Assert.AreEqual(ContinuousCompetition.Resolution.DeadlineHumanQualified, ContinuousCompetition.Resolve(true, true, 3, 120f, 120f));
            Assert.AreEqual(ContinuousCompetition.Resolution.DeadlineHumanTimedOut, ContinuousCompetition.Resolve(true, false, 3, 120f, 120f));
            Assert.AreEqual(ContinuousCompetition.Resolution.Continue, ContinuousCompetition.Resolve(false, false, 3, 130f, 120f), "a dead human is RSM's defeat flow, never decided here");
        }

        // ---------------- GD-25 pickups ----------------

        [Test] public void Pickup_ClaimedExactlyOnce_EvenOnSimultaneousContact()
        {
            var l = new ContinuousCompetition.PickupLedger();
            l.NewActivation();
            Assert.IsTrue(l.TryClaim("C1", "#04", true));
            Assert.IsFalse(l.TryClaim("C1", "YOU", true), "a second contact in the same frame never pays");
            Assert.IsFalse(l.TryClaim("C1", "#04", true), "the same claimant cannot claim twice");
            Assert.AreEqual("#04", l.ClaimedBy("C1"));
            Assert.AreEqual(1, l.Claims); Assert.AreEqual(2, l.Refused);
        }

        [Test] public void Pickup_InvalidatedAndIneligibleClaimsAreRefused()
        {
            var l = new ContinuousCompetition.PickupLedger();
            l.NewActivation();
            l.Invalidate("C2");
            Assert.IsFalse(l.TryClaim("C2", "#01", true), "collapsed module / stage over");
            Assert.IsFalse(l.TryClaim("C3", "#01", false), "qualified / eliminated / down contestants are not eligible");
            Assert.IsTrue(l.IsAvailable("C3"));
        }

        [Test] public void Pickup_NoFarming_TransactionIdsAreUniquePerActivation()
        {
            var l = new ContinuousCompetition.PickupLedger();
            l.NewActivation();
            string a = l.TransactionId("run1", 0, "C1");
            l.TryClaim("C1", "YOU", true);
            Assert.IsFalse(l.TryClaim("C1", "YOU", true), "re-entry / reset within the attempt cannot re-claim");
            l.NewActivation();
            Assert.AreNotEqual(a, l.TransactionId("run1", 0, "C1"), "a new attempt is a new activation (new id), never a repeat of the old one");
            var purse = new NpcHealParity.Purse();
            Assert.IsTrue(purse.CreditPickup("L02:1:C1", 2375));
            Assert.IsFalse(purse.CreditPickup("L02:1:C1", 2375), "the purse refuses the same pickup key twice");
            Assert.AreEqual(2375, purse.carriedCash);
        }

        [Test] public void PickupValue_NoMultiplier_SameDeductionAsHuman()
        {
            // value 2 500 is final cash; the human's EconomyService.Payout deducts floor(2 500 × 0.05) = 125 for a debtor → 2 375.
            Assert.AreEqual(2375, ContinuousCompetition.NpcPickupCredit(2500, 0.05m));
            Assert.AreEqual(15000, ContinuousCompetition.NpcPickupCredit(15000, 0m));
            Assert.AreEqual(0, ContinuousCompetition.NpcPickupCredit(0, 0.05m));
        }

        // ---------------- §9 NPC priority ----------------

        [Test] public void Cash_PriorityRules_SurvivalAndQualificationFirst()
        {
            Assert.IsFalse(ContinuousCompetition.CashAllowed(true, false, false, false, 60f, 2f), "threat first");
            Assert.IsFalse(ContinuousCompetition.CashAllowed(false, true, false, false, 60f, 2f), "collapse escape second");
            Assert.IsFalse(ContinuousCompetition.CashAllowed(false, false, false, false, 10f, 2f), "keep a viable route to qualify");
            Assert.IsFalse(ContinuousCompetition.CashAllowed(false, false, false, true, 60f, 2f), "qualified contestants stop collecting");
            Assert.IsTrue(ContinuousCompetition.CashAllowed(false, false, false, false, 60f, 2f));
        }

        [Test] public void Cash_Personality_DaredevilTakesExposedHighValue_CautiousDoesNot()
        {
            var pol = ContinuousCompetition.CashPolicy.Default;
            var f = new ContinuousCompetition.CashFactors { value = 15000, detourSeconds = 2.5f, exposure = 0.85f, health01 = 0.9f, timeLeftSeconds = 40f };
            pol.For(ContestantArchetype.Daredevil, out var gD, out var tD);
            pol.For(ContestantArchetype.Cautious, out var gC, out var tC);
            f.riskTolerance = 0.8f; f.greed = gD; float dare = ContinuousCompetition.CashScore(f);
            f.riskTolerance = 0.1f; f.greed = gC; float caut = ContinuousCompetition.CashScore(f);
            Assert.Greater(dare, tD, "a Daredevil detours for an exposed 15 000");
            Assert.Less(caut, tC, "a Cautious contestant does not");
            f.contested = true; f.riskTolerance = 0.8f; f.greed = gD;
            Assert.Less(ContinuousCompetition.CashScore(f), dare, "a contested pickup is worth less");
        }

        // ---------------- content ----------------

        [Test] public void Pens_ExistBehindBothFinishes_OutsideTheSweep()
        {
            foreach (var (file, hubZ, reach) in new[] { ("L02_M05_DoorGauntlet", 21.5f, 5.43f), ("S2_M05_FinalPlaza", 6.6f, 6.63f) })
            {
                var m = AssetDatabase.LoadAssetAtPath<GameObject>(Mods + file + ".prefab").GetComponent<L02Module>();
                Assert.IsNotNull(m.qualifyZone, file + " qualify zone");
                Assert.IsNotNull(m.qualifyNode, file + " pen node");
                Assert.AreEqual(L02NodeKind.Finish, m.qualifyNode.kind);
                float nearEdge = m.qualifyZone.localPosition.z - m.qualifyZoneHalfSize.y;
                Assert.Greater(nearEdge - 0.4f, hubZ + reach, $"{file}: the qualification box starts beyond the sweeper's reach (+ body radius)");
                Assert.GreaterOrEqual(nearEdge, m.length, $"{file}: the pen is behind the module end");
            }
        }

        [Test] public void Stage1_HasSafeModerateHighPickups_InEveryModule_Baseline_Untouched()
        {
            foreach (var f in new[] { "L02_M01_CannonLane", "L02_M02_SweeperHub", "L02_M03_PlatformGap", "L02_M04_TumbleRamp", "L02_M05_DoorGauntlet" })
            {
                var ps = AssetDatabase.LoadAssetAtPath<GameObject>(Mods + f + ".prefab").GetComponentsInChildren<L02CashPickup>(true);
                Assert.AreEqual(3, ps.Length, f);
                CollectionAssert.AreEquivalent(new[] { L02CashPickup.RiskTier.Safe, L02CashPickup.RiskTier.Moderate, L02CashPickup.RiskTier.High }, ps.Select(p => p.tier).ToArray(), f);
                Assert.AreEqual(3, ps.Select(p => p.pickupId).Distinct().Count(), f + " ids unique");
                foreach (var p in ps) Assert.IsNull(p.GetComponentInChildren<Collider>(true), p.pickupId + " never blocks movement");
                var b4 = AssetDatabase.LoadAssetAtPath<GameObject>(Mods + f + "_NPC004.prefab");
                Assert.AreEqual(0, b4.GetComponentsInChildren<L02CashPickup>(true).Length, f + "_NPC004: the NPC-004 baseline copy is untouched");
            }
            foreach (var f in new[] { "S2_M01_SteppingStones", "S2_M02_SlideGateRun", "S2_M03_TwinSweepers", "S2_M04_ThreeBridges", "S2_M05_FinalPlaza" })
                Assert.AreEqual(0, AssetDatabase.LoadAssetAtPath<GameObject>(Mods + f + ".prefab").GetComponentsInChildren<L02CashPickup>(true).Length, f + ": no cash in Stage 2");
        }

        [Test] public void Assets_KeepTheTimedGateBaseline_ExperimentDefaultsToTarget()
        {
            foreach (var p in new[] { "NPC003_Level02Config", "NPC005_Stage02Config", "NPC005_Npc004BaselineConfig" })
            {
                var c = AssetDatabase.LoadAssetAtPath<Level02Config>("Assets/DeathDebt/Experimental/Contestants/Level02/" + p + ".asset");
                Assert.IsNotNull(c, p);
                Assert.AreEqual(L02Progression.TimedGates, c.progression, p + ": the asset stays Timed Gates (EXP-A); experiments use runtime copies");
                Assert.IsFalse(c.cashPickups, p);
            }
            var seq = AssetDatabase.LoadAssetAtPath<CompetitionSequenceConfig>("Assets/DeathDebt/Experimental/Contestants/Config/NPC005_Sequence_ThreeStage.asset");
            Assert.IsNotNull(seq);
            Assert.AreEqual(Npc006Experiment.Target, seq.experiment, "Full Competition runs the HCD target candidate");
        }
    }
}
