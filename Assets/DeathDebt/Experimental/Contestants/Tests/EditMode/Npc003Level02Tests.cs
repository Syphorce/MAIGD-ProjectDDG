using System.Collections.Generic;
using System.Linq;
using DeathDebt.Core.Economy;
using DeathDebt.Core.Profile;
using DeathDebt.Core.Progression;
using DeathDebt.Core.Run;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants.Tests
{
    /// <summary>
    /// TNC-NPC-003 Engineering L1 (EditMode): Level 02 authoring data (pacing, hazard distribution, routes, sockets, generated level
    /// data), the single-victory-bank economy on a five-minigame path, the opt-in HUD seam and the collapse floor lifecycle.
    /// Category NPC003. Reads the generated assets; writes nothing.
    /// </summary>
    [Category("NPC003")]
    public class Npc003Level02Tests
    {
        const string ConfigPath = "Assets/DeathDebt/Experimental/Contestants/Level02/NPC003_Level02Config.asset";
        const string LevelPath = "Assets/DeathDebt/Experimental/Contestants/Level02/NPC003_L02_ModularSurvival.asset";

        static Level02Config Config()
        {
            var c = AssetDatabase.LoadAssetAtPath<Level02Config>(ConfigPath);
            Assert.IsNotNull(c, "config asset");
            return c;
        }

        static IEnumerable<L02Module> Enabled(Level02Config c) => c.sequence.Where(e => e != null && e.enabled && e.module != null).Select(e => e.module);

        [Test] public void Pacing_EnabledPhasesTotal120()
        {
            var c = Config();
            Assert.AreEqual(120f, c.totalSeconds, 0.001f);
            Assert.AreEqual(120f, c.EnabledSeconds, 0.001f);
            Assert.IsNull(c.ValidatePacing());
        }

        [Test] public void Pacing_DisablingAModule_IsReported()
        {
            var c = Object.Instantiate(Config());
            try
            {
                c.sequence[0].enabled = false;
                Assert.IsNotNull(c.ValidatePacing(), "a disabled phase must make the total differ from 120 s");
            }
            finally { Object.DestroyImmediate(c); }
        }

        [Test] public void HazardDistribution_Is_1_2_2_3_3()
        {
            var counts = Enabled(Config()).Select(m => m.hazardGroups.Count).ToArray();
            CollectionAssert.AreEqual(new[] { 1, 2, 2, 3, 3 }, counts);
            Assert.AreEqual(11, counts.Sum());
        }

        [Test] public void ModuleIds_AreStableAndUnique()
        {
            var ids = Enabled(Config()).Select(m => m.moduleId).ToArray();
            CollectionAssert.AreEqual(new[] { "L02-M01", "L02-M02", "L02-M03", "L02-M04", "L02-M05" }, ids);
        }

        [Test] public void Routes_EveryNodeReachable_AndHoldReachedFromEntry()
        {
            foreach (var m in Enabled(Config()))
            {
                Assert.IsNotNull(m.holdNode, m.moduleId + " hold");
                Assert.IsNotEmpty(m.entryNodes, m.moduleId + " entry");
                var seen = new HashSet<L02RouteNode>();
                var q = new Queue<L02RouteNode>(m.entryNodes);
                while (q.Count > 0) { var n = q.Dequeue(); if (n == null || !seen.Add(n)) continue; foreach (var s in n.next) if (s != null && s.transform.IsChildOf(m.transform)) q.Enqueue(s); }
                Assert.IsTrue(seen.Contains(m.holdNode), m.moduleId + ": hold unreachable");
                foreach (var n in m.GetComponentsInChildren<L02RouteNode>(true)) Assert.IsTrue(seen.Contains(n), $"{m.moduleId}: {n.nodeId} unreachable");
            }
        }

        [Test] public void TraversalAnnotations_HaveTheirReferences()
        {
            foreach (var m in Enabled(Config()))
                foreach (var n in m.GetComponentsInChildren<L02RouteNode>(true))
                {
                    if (n.kind == L02NodeKind.PlatformBoard || n.kind == L02NodeKind.PlatformRide) Assert.IsNotNull(n.mover, n.nodeId);
                    if (n.kind == L02NodeKind.SweeperCross) Assert.IsNotNull(n.rotator, n.nodeId);
                    if (n.kind == L02NodeKind.Door) Assert.IsNotNull(n.door, n.nodeId);
                }
        }

        [Test] public void Sockets_HaveAHazard_AndAListedGroup()
        {
            foreach (var m in Enabled(Config()))
                foreach (var s in m.GetComponentsInChildren<L02CannonSocket>(true))
                {
                    Assert.IsNotNull(s.hazard, s.name);
                    Assert.IsTrue(s.hazard.IsCannon, s.name + " must be a cannon hazard");
                    Assert.IsTrue(m.hazardGroups.Any(g => g.label == s.group), $"{m.moduleId} {s.name}: group '{s.group}'");
                }
        }

        [Test] public void LevelAsset_OnePhaseWavePerModule_EverySpawnerBoundToAGeneratedCannon()
        {
            var lv = AssetDatabase.LoadAssetAtPath<DeathDebtLevelDefinition>(LevelPath);
            Assert.IsNotNull(lv);
            var mods = Enabled(Config()).ToList();
            CollectionAssert.AreEqual(mods.Select(m => m.moduleId).ToArray(), lv.hazards.waves.Select(w => w.waveId).ToArray());
            int sockets = mods.Sum(m => m.GetComponentsInChildren<L02CannonSocket>(true).Length);
            var generated = lv.cannons.Where(c => c.label.StartsWith("L02 ")).ToList();
            Assert.AreEqual(sockets, generated.Count, "one placed cannon per socket");
            foreach (var w in lv.hazards.waves)
            {
                Assert.AreEqual(WaveMode.Authored, w.mode);
                foreach (var g in w.groups)
                    foreach (var sp in g.spawners)
                        Assert.IsTrue(generated.Any(c => c.cannonId == sp.cannonId), $"{w.waveId}: spawner bound to a missing cannon");
            }
            Assert.IsNull(lv.arena, "no ART03 arena reference (validation only)");
            Assert.IsTrue(lv.markers.Any(mk => mk.label == Level02Controller.FinalMarkerLabel && mk.kind == ObjectiveMarkerKind.ControlZone), "final-area marker");
            Assert.IsTrue(generated.All(c => c.position.x > 200f), "cannons are at the isolated Level 02 location, far from ART03");
        }

        [Test] public void FinalModule_HasFinalArea_AndNeverCollapses()
        {
            var last = Enabled(Config()).Last();
            Assert.IsNotNull(last.finalZone);
            Assert.IsFalse(last.collapses);
        }

        // ---- economy: single victory bank after Level 02 (minigame 5 of 5) ----

        static RunSession FivePath(out EconomyService eco)
        {
            var profile = new ProfileService(new MemoryProfileStore());
            profile.Load();
            var config = new EconomyConfig { DeductionRate = 0m };
            eco = new EconomyService(profile, UpgradeCatalog.CreateTemp(), ContractCatalog.CreateTemp(), config);
            var path = new List<MinigameTerms>();
            for (int i = 0; i < 4; i++) path.Add(new MinigameTerms { Name = "ART03 MG" + (i + 1), Payout = 100, Penalty = PenaltyKind.None });
            path.Add(new MinigameTerms { Name = "Level 02", Payout = 50, Penalty = PenaltyKind.None });
            var s = new RunSession(eco, config, new RunBalance(), path, "npc003-test");
            Assert.IsTrue(s.Start().IsApplied);
            return s;
        }

        [Test] public void Economy_Level01Rewards_CarriedThroughIntermission_BankedOnceAfterLevel02()
        {
            var s = FivePath(out var eco);
            long wallet0 = eco.Wallet;
            for (int i = 0; i < 5; i++)
            {
                Assert.IsTrue(s.BeginLive(), "live " + i);
                Assert.IsNotNull(s.ResolveObjective(true, 100, 100));
                s.CompleteResolve(100);
                if (i < 4)
                {
                    Assert.AreEqual(RunOutcome.None, s.Outcome, "no bank before Level 02");
                    Assert.AreEqual(wallet0, eco.Wallet, "Level 01 rewards stay carried (at risk)");
                    Assert.AreEqual(100 * (i + 1), eco.CarriedCash);
                    Assert.IsTrue(s.Save().IsApplied, "SAVE at the intermission (keeps carried cash)");
                    Assert.IsTrue(s.ContinueToNext());
                }
            }
            Assert.AreEqual(RunOutcome.NormalPathVictory, s.Outcome);
            Assert.AreEqual(wallet0 + 450, eco.Wallet, "one bank of 4 × 100 + 50");
            Assert.AreEqual(0, eco.CarriedCash);
            StringAssert.Contains("victory", s.TerminalTransaction.TransactionId);
            Assert.IsNull(s.CompleteResolve(100), "a second completion never banks again");
            var dup = eco.NormalPathVictoryCommitted(s.TerminalTransaction.TransactionId, s.RunId);
            Assert.IsFalse(dup.IsApplied, "same transaction id: refused");
            Assert.AreEqual(wallet0 + 450, eco.Wallet);
        }

        [Test] public void Economy_DeathInLevel02_ForfeitsLevel01CarriedCash()
        {
            var s = FivePath(out var eco);
            long wallet0 = eco.Wallet;
            for (int i = 0; i < 4; i++) { s.BeginLive(); s.ResolveObjective(true, 100, 100); s.CompleteResolve(100); s.Save(); s.ContinueToNext(); }
            Assert.AreEqual(400, eco.CarriedCash);
            Assert.IsTrue(s.BeginLive());
            s.PlayerDied("Fell into the pit");
            Assert.AreEqual(RunOutcome.Death, s.Outcome);
            Assert.AreEqual(0, eco.CarriedCash, "existing death rule: carried cash is forfeited");
            Assert.AreEqual(wallet0, eco.Wallet);
        }

        [Test] public void Economy_FailedFinalArea_NoLevel02Payout_StillOneBank()
        {
            var s = FivePath(out var eco);
            long wallet0 = eco.Wallet;
            for (int i = 0; i < 4; i++) { s.BeginLive(); s.ResolveObjective(true, 100, 100); s.CompleteResolve(100); s.Save(); s.ContinueToNext(); }
            s.BeginLive();
            var r = s.ResolveObjective(false, 100, 100); // final area not reached: Survival+AreaControl objective failed (penalty None)
            Assert.AreEqual(0, r.Payout);
            s.CompleteResolve(100);
            Assert.AreEqual(RunOutcome.NormalPathVictory, s.Outcome);
            Assert.AreEqual(wallet0 + 400, eco.Wallet, "Level 01 money banked once; no Level 02 payout");
        }

        // ---- seams and lifecycle ----

        [Test] public void HudHeaderSeam_IsNullOutsideTheExperiment()
        {
            Assert.IsNull(LoopHudView.HeaderOverride, "production default: no override");
        }

        [Test] public void CollapseFloor_WarningCollapseReset()
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                var f = go.AddComponent<L02CollapseFloor>();
                var col = go.GetComponent<Collider>();
                f.BeginWarning(5f);
                Assert.IsTrue(f.IsWarning);
                Assert.IsTrue(col.enabled, "still walkable during the warning");
                f.Collapse();
                Assert.IsTrue(f.IsCollapsed);
                Assert.IsFalse(col.enabled);
                f.ResetNow();
                Assert.AreEqual(L02CollapseFloor.State.Solid, f.Current);
                Assert.IsTrue(col.enabled);
            }
            finally { Object.DestroyImmediate(go); }
        }
    }
}
