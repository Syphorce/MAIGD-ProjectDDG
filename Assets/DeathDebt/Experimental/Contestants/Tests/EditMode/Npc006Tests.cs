using System.Collections.Generic;
using System.Linq;
using DeathDebt.Experimental.CourseKit.Hazards;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants.Tests
{
    /// <summary>
    /// TNC-NPC-006 L1 (Engineering): healing-parity transactions (pure), the dev-only lab course never entering a competition plan,
    /// edge-rule configuration (GD-16), Stage 1 difficulty fingerprint (GD-18), timed-hazard state mapping and watch learning
    /// (GD-20/21), and the generated lab prefabs. Pure / asset-only; no Play Mode.
    /// </summary>
    public class Npc006Tests
    {
        const string Lv = "Assets/DeathDebt/Experimental/Contestants/Level02/";

        // ---------------- GD-17 healing parity ----------------

        [Test] public void StageEarning_MirrorsHumanPayoutRule()
        {
            // RunSession.ScaledEarning(15 000 × 5) = 75 000; EconomyService.Payout deduction floor(75 000 × 0.05) = 3 750 → 71 250 carried.
            Assert.AreEqual(71250, NpcHealParity.StageEarning(15000, 5m, 0.05m));
            Assert.AreEqual(15000, NpcHealParity.StageEarning(15000, 1m, 0m));
            Assert.AreEqual(0, NpcHealParity.StageEarning(0, 5m, 0.05m));
        }

        [Test] public void Heal_Applied_PaysPrice_ClampsToMax()
        {
            var p = new NpcHealParity.Purse { carriedCash = 12000 };
            int hp = 90;
            var o = NpcHealParity.TryBuyHeal(p, true, true, ref hp, 100, 5000, 25, out int healed);
            Assert.AreEqual(NpcHealParity.Outcome.Applied, o);
            Assert.AreEqual(100, hp, "clamped to max");
            Assert.AreEqual(10, healed);
            Assert.AreEqual(7000, p.carriedCash);
            Assert.AreEqual(1, p.healsBought);
        }

        [Test] public void Heal_RefusedWithoutFunds_NoChange()
        {
            var p = new NpcHealParity.Purse { carriedCash = 4999 };
            int hp = 40;
            Assert.AreEqual(NpcHealParity.Outcome.InsufficientFunds, NpcHealParity.TryBuyHeal(p, true, true, ref hp, 100, 5000, 25, out _));
            Assert.AreEqual(40, hp); Assert.AreEqual(4999, p.carriedCash); Assert.IsFalse(p.healBoughtThisIntermission);
        }

        [Test] public void Heal_OncePerIntermission_FullHealth_Phase_Eliminated()
        {
            var p = new NpcHealParity.Purse { carriedCash = 50000 };
            int hp = 40;
            Assert.AreEqual(NpcHealParity.Outcome.Applied, NpcHealParity.TryBuyHeal(p, true, true, ref hp, 100, 5000, 25, out _));
            Assert.AreEqual(NpcHealParity.Outcome.AlreadyBought, NpcHealParity.TryBuyHeal(p, true, true, ref hp, 100, 5000, 25, out _));
            p.healBoughtThisIntermission = false;
            int full = 100;
            Assert.AreEqual(NpcHealParity.Outcome.HealthFull, NpcHealParity.TryBuyHeal(p, true, true, ref full, 100, 5000, 25, out _));
            Assert.AreEqual(NpcHealParity.Outcome.NotIntermission, NpcHealParity.TryBuyHeal(p, false, true, ref hp, 100, 5000, 25, out _));
            int dead = 0;
            Assert.AreEqual(NpcHealParity.Outcome.Eliminated, NpcHealParity.TryBuyHeal(p, true, false, ref dead, 100, 5000, 25, out _));
            Assert.AreEqual(0, dead, "an eliminated contestant is never healed");
        }

        [Test] public void Purses_AreIndependent_AndPayEachMinigameOnce()
        {
            var a = new NpcHealParity.Purse(); var b = new NpcHealParity.Purse();
            Assert.IsTrue(a.Credit(0, 71250));
            Assert.IsFalse(a.Credit(0, 71250), "one payout per minigame");
            Assert.IsTrue(b.Credit(0, 71250));
            int hp = 50;
            NpcHealParity.TryBuyHeal(a, true, true, ref hp, 100, 5000, 25, out _);
            Assert.AreEqual(66250, a.carriedCash);
            Assert.AreEqual(71250, b.carriedCash, "another contestant's purse is untouched");
            a.ResetForRun();
            Assert.AreEqual(0, a.carriedCash); Assert.IsTrue(a.Credit(0, 1));
        }

        [Test] public void Policy_ThresholdFollowsRiskTolerance()
        {
            var pol = NpcHealParity.Policy.Default;
            Assert.IsTrue(NpcHealParity.Wants(pol, 75, 100, 10000, 5000, 0f, out _), "cautious buys at 75 %");
            Assert.IsFalse(NpcHealParity.Wants(pol, 75, 100, 10000, 5000, 1f, out _), "daring waits until 45 %");
            Assert.IsTrue(NpcHealParity.Wants(pol, 40, 100, 10000, 5000, 1f, out _));
            Assert.IsFalse(NpcHealParity.Wants(pol, 40, 100, 4000, 5000, 0f, out _), "cannot afford");
            Assert.IsFalse(NpcHealParity.Wants(pol, 95, 100, 10000, 5000, 0f, out _), "< min missing");
        }

        // ---------------- QA-039: the lab is never a stage ----------------

        static CompetitionSequenceConfig Seq(CompetitionLaunch l, string module = null)
        {
            var c = ScriptableObject.CreateInstance<CompetitionSequenceConfig>();
            c.stages.Add(new CompetitionStage { kind = CompetitionStageKind.Course, courseId = "L02", title = "S1" });
            c.stages.Add(new CompetitionStage { kind = CompetitionStageKind.Course, courseId = "S2", title = "S2" });
            c.stages.Add(new CompetitionStage { kind = CompetitionStageKind.Art03Minigames, courseId = "", title = "S3" });
            c.launch = l; if (module != null) c.launchModuleId = module;
            return c;
        }
        static bool Has(string course, string module) => course == "N6" && module.StartsWith("N6-") || course == "L02" && module.StartsWith("L02-");

        [Test] public void LabCourse_OnlyInSingleModuleLaunch_NeverInCompetition()
        {
            var full = Seq(CompetitionLaunch.FullCompetition).Plan(Has);
            Assert.AreEqual(3, full.Count);
            Assert.IsFalse(full.Any(p => p.stage.courseId == "N6"), "no fourth stage");
            var lab = Seq(CompetitionLaunch.SingleModule, "N6-M02").Plan(Has);
            Assert.AreEqual(1, lab.Count); Assert.AreEqual("N6", lab[0].stage.courseId); Assert.AreEqual("N6-M02", lab[0].module);
            var hub = Seq(CompetitionLaunch.SingleModule, "L02-M02").Plan(Has);
            Assert.AreEqual("L02", hub[0].stage.courseId, "a stage module is still found in its own stage first");
        }

        [Test] public void ThreeStagePreset_HasThreeStages_AndStandardTuning()
        {
            var c = AssetDatabase.LoadAssetAtPath<CompetitionSequenceConfig>("Assets/DeathDebt/Experimental/Contestants/Config/NPC005_Sequence_ThreeStage.asset");
            Assert.IsNotNull(c);
            Assert.AreEqual(3, c.EnabledStageCount);
            CollectionAssert.DoesNotContain(c.EnabledStages().Select(s => s.courseId).ToList(), "N6");
        }

        // ---------------- GD-16 edges / GD-18 Stage 1 ----------------

        [Test] public void EdgeRules_StagesDamageAndReset_BaselineInherits()
        {
            var l02 = AssetDatabase.LoadAssetAtPath<Level02Config>(Lv + "NPC003_Level02Config.asset");
            var s2 = AssetDatabase.LoadAssetAtPath<Level02Config>(Lv + "NPC005_Stage02Config.asset");
            var b4 = AssetDatabase.LoadAssetAtPath<Level02Config>(Lv + "NPC005_Npc004BaselineConfig.asset");
            Assert.AreEqual(PerimeterRule.DamageAndReset, l02.ordinaryEdgeRule); Assert.AreEqual(20, l02.ordinaryEdgeDamage);
            Assert.AreEqual(PerimeterRule.DamageAndReset, s2.ordinaryEdgeRule); Assert.AreEqual(15, s2.ordinaryEdgeDamage);
            Assert.AreEqual(PerimeterRule.InheritLevel, b4.ordinaryEdgeRule, "the NPC-004 baseline keeps its lethal edges");
            Assert.AreEqual(CollapseConsequence.Lethal, l02.collapseConsequence, "collapsed floors stay lethal (DR-01)");
            Assert.AreEqual(PerimeterRule.InheritLevel, ScriptableObject.CreateInstance<Level02Config>().ordinaryEdgeRule, "the code default changes nothing");
        }

        [Test] public void Stage1_StandardDifficulty_Unchanged()
        {
            var c = AssetDatabase.LoadAssetAtPath<Level02Config>(Lv + "NPC003_Level02Config.asset");
            // NPC-005 CP1 values (TEMP, HCD GD-18: preserved)
            Assert.AreEqual(120f, c.totalSeconds); Assert.AreEqual(1.35f, c.cannonIntervalScale, 1e-4f); Assert.IsTrue(c.cannonsEnabled);
            Assert.AreEqual(1f, c.sweeperSpeedScale, 1e-4f); Assert.AreEqual(1f, c.platformPeriodScale, 1e-4f); Assert.AreEqual(1f, c.dispenserIntervalScale, 1e-4f);
            Assert.AreEqual(6f, c.exitGraceSeconds); Assert.AreEqual(5f, c.warningSeconds); Assert.AreEqual(6f, c.finalZoneSeconds);
            Assert.AreEqual(L02CompletionRule.RequireFinalArea, c.completionRule); Assert.IsTrue(c.sweepersRunUntilCollapse);
            CollectionAssert.AreEqual(new[] { 20f, 24f, 26f, 26f, 24f }, c.sequence.Where(e => e.enabled).Select(e => e.phaseSeconds).ToArray());
        }

        // ---------------- GD-20/21 hazard perception ----------------

        [Test] public void HazardStates_MapFromVisibleTelegraphs()
        {
            Assert.AreEqual(DangerState.Safe, CourseHazardPerception.StateOf(PistonPhase.Idle));
            Assert.AreEqual(DangerState.Imminent, CourseHazardPerception.StateOf(PistonPhase.Warning));
            Assert.AreEqual(DangerState.Hot, CourseHazardPerception.StateOf(PistonPhase.Advance));
            Assert.AreEqual(DangerState.Hot, CourseHazardPerception.StateOf(PistonPhase.Dwell));
            Assert.AreEqual(DangerState.Recovering, CourseHazardPerception.StateOf(PistonPhase.Retract));
            Assert.AreEqual(DangerState.Telegraph, CourseHazardPerception.StateOf(PulseFloorPhase.Preview));
            Assert.AreEqual(DangerState.Imminent, CourseHazardPerception.StateOf(PulseFloorPhase.Warning));
            Assert.AreEqual(DangerState.Hot, CourseHazardPerception.StateOf(PulseFloorPhase.Active));
            Assert.AreEqual(DangerState.Safe, CourseHazardPerception.StateOf(PulseFloorPhase.Cooldown));
        }

        [Test] public void HazardWatch_LearnsOnlyWholeObservedPeriods()
        {
            var go = new GameObject("piece");
            var piece = go.AddComponent<DeathDebt.Experimental.CourseKit.CourseRotator>();
            try
            {
                var w = new HazardWatch();
                w.Observe(piece, 0, DangerState.Safe, 0f);          // first sight: mid-period, length unknown
                w.Observe(piece, 0, DangerState.Imminent, 0.7f);
                Assert.AreEqual(-1f, w.Learned(piece, 0, DangerState.Safe), "a period seen from its middle is not learned");
                w.Observe(piece, 0, DangerState.Hot, 1.7f);
                Assert.AreEqual(1.0f, w.Learned(piece, 0, DangerState.Imminent), 1e-4f);
                w.Observe(piece, 0, DangerState.Safe, 3.0f);
                w.Observe(piece, 0, DangerState.Imminent, 4.2f);
                Assert.AreEqual(1.2f, w.Learned(piece, 0, DangerState.Safe), 1e-4f);
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test] public void DangerZone_ContainsAndCrosses()
        {
            var z = new DangerZone { center = new Vector3(0f, 0.5f, 10f), halfExtents = new Vector3(1.5f, 0.5f, 1f), rotation = Quaternion.identity };
            Assert.IsTrue(z.Contains(new Vector3(0f, 0f, 10f), 0f));
            Assert.IsFalse(z.Contains(new Vector3(0f, 0f, 12.5f), 0.3f));
            Assert.IsTrue(z.Crosses(new Vector3(0f, 0f, 6f), new Vector3(0f, 0f, 14f), 0.3f));
            Assert.IsFalse(z.Crosses(new Vector3(4f, 0f, 6f), new Vector3(4f, 0f, 14f), 0.3f));
        }

        [Test] public void Gd22_DoorGauntletFinish_OutsideThePlazaSweep()
        {
            var g = AssetDatabase.LoadAssetAtPath<GameObject>(Lv + "Modules/L02_M05_DoorGauntlet.prefab");
            var m = g.GetComponent<L02Module>();
            var rot = g.GetComponentInChildren<DeathDebt.Experimental.CourseKit.CourseRotator>(true);
            Assert.IsNotNull(rot);
            var pivot = g.transform.InverseTransformPoint(rot.transform.position);
            float reach = 0f;
            foreach (var bc in rot.GetComponentsInChildren<BoxCollider>(true))
                for (int i = 0; i < 8; i++)
                {
                    var w = g.transform.InverseTransformPoint(bc.transform.TransformPoint(bc.center + Vector3.Scale(bc.size * 0.5f, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1))));
                    reach = Mathf.Max(reach, new Vector2(w.x - pivot.x, w.z - pivot.z).magnitude);
                }
            var fz = g.transform.InverseTransformPoint(m.finalZone.position);
            float nearEdgeToPivot = new Vector2(fz.x - pivot.x, fz.z - pivot.z).magnitude - m.finalZoneRadius;
            Assert.Greater(nearEdgeToPivot, reach + 0.4f, $"finish near edge {nearEdgeToPivot:0.00} m from the pivot must exceed arm reach {reach:0.00} + body radius 0.4");
            var b4 = AssetDatabase.LoadAssetAtPath<GameObject>(Lv + "Modules/L02_M05_DoorGauntlet_NPC004.prefab").GetComponent<L02Module>();
            Assert.AreEqual(2.6f, b4.finalZoneRadius, 1e-4f, "the NPC-004 baseline copy is untouched");
        }

        // ---------------- lab content ----------------

        static GameObject P(string f) => AssetDatabase.LoadAssetAtPath<GameObject>(Lv + "Modules/" + f + ".prefab");

        [Test] public void Lab_EdgePit_HasOneMarkedLethalPit()
        {
            var g = P("N6_M01_EdgePitLab"); Assert.IsNotNull(g);
            var pits = g.GetComponentsInChildren<L02LethalPit>(true);
            Assert.AreEqual(1, pits.Length);
            var marking = pits[0].transform.Find("Marking");
            Assert.IsNotNull(marking, "a lethal pit is always marked");
            Assert.Greater(marking.childCount, 8);
            Assert.AreEqual(PerimeterRule.InheritLevel, g.GetComponent<L02Module>().perimeterRule);
        }

        [Test] public void Lab_PistonLane_ThreeH09_EachGuardedByAHazardGate()
        {
            var g = P("N6_M02_PistonLane"); Assert.IsNotNull(g);
            var gates = g.GetComponentsInChildren<H09PistonCrusher>(true);
            Assert.AreEqual(3, gates.Length);
            var hg = g.GetComponentsInChildren<L02RouteNode>(true).Where(n => n.kind == L02NodeKind.HazardGate).ToList();
            Assert.AreEqual(3, hg.Count);
            foreach (var n in hg) Assert.IsTrue(gates.Contains(n.hazard as H09PistonCrusher), n.nodeId);
            Assert.AreEqual(1, gates.Count(x => x.variant == H09PistonCrusher.Variant.Ceiling));
        }

        [Test] public void Lab_PulseFloor_HazardGateWithThreeLanes()
        {
            var g = P("N6_M03_PulseFloor"); Assert.IsNotNull(g);
            var pf = g.GetComponentInChildren<PulseFloorPiece>(true);
            Assert.IsNotNull(pf);
            var gate = g.GetComponentsInChildren<L02RouteNode>(true).Single(n => n.kind == L02NodeKind.HazardGate);
            Assert.AreEqual(pf, gate.hazard);
            Assert.AreEqual(3, gate.next.Count);
        }
    }
}
