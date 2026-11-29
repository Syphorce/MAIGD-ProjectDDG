using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DeathDebt.Experimental.CourseKit;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace DeathDebt.Experimental.Contestants.Tests
{
    /// <summary>
    /// TNC-NPC-005 L1 (Engineering): the data-driven competition sequence with different numbers of courses, chest anchoring by
    /// identity, elimination categories, and the sweeper arena geometry rule on the generated prefabs. Pure / asset-only; no Play Mode.
    /// </summary>
    public class Npc005SequenceTests
    {
        static CompetitionSequenceConfig Config(params (CompetitionStageKind kind, string id, bool on)[] stages)
        {
            var c = ScriptableObject.CreateInstance<CompetitionSequenceConfig>();
            foreach (var s in stages) c.stages.Add(new CompetitionStage { kind = s.kind, courseId = s.id, title = s.id, enabled = s.on });
            return c;
        }
        const CompetitionStageKind C = CompetitionStageKind.Course, A = CompetitionStageKind.Art03Minigames;

        [Test] public void Plan_ThreeStages_FullCompetition_InOrder()
        {
            var c = Config((C, "L02", true), (C, "S2", true), (A, "", true));
            var p = c.Plan(null);
            Assert.AreEqual(3, p.Count);
            CollectionAssert.AreEqual(new[] { 1, 2, 3 }, p.Select(x => x.number).ToArray());
            CollectionAssert.AreEqual(new[] { "L02", "S2", "" }, p.Select(x => x.stage.courseId).ToArray());
            Assert.IsNull(c.Validate());
        }

        [TestCase(1)] [TestCase(2)] [TestCase(4)]
        public void Plan_AnyNumberOfCourses_ThenArt03(int courses)
        {
            var list = new List<(CompetitionStageKind, string, bool)>();
            for (int i = 0; i < courses; i++) list.Add((C, "K" + i, true));
            list.Add((A, "", true));
            var c = Config(list.ToArray());
            var p = c.Plan(null);
            Assert.AreEqual(courses + 1, p.Count);
            Assert.AreEqual(courses + 1, c.EnabledStageCount);
            Assert.AreEqual(A, p[p.Count - 1].stage.kind);
            Assert.IsNull(c.Validate());
        }

        [Test] public void Plan_DisabledStage_SkippedAndNotNumbered()
        {
            var c = Config((C, "L02", true), (C, "S2", false), (A, "", true));
            var p = c.Plan(null);
            CollectionAssert.AreEqual(new[] { 1, 2 }, p.Select(x => x.number).ToArray());
            Assert.AreEqual(A, p[1].stage.kind);
            Assert.AreEqual(2, c.EnabledStageCount);
        }

        [Test] public void Plan_SingleStage_AndOutOfRange()
        {
            var c = Config((C, "L02", true), (C, "S2", true), (A, "", true));
            c.launch = CompetitionLaunch.SingleStage; c.launchStageNumber = 2;
            var p = c.Plan(null);
            Assert.AreEqual(1, p.Count); Assert.AreEqual(2, p[0].number); Assert.AreEqual("S2", p[0].stage.courseId);
            c.launchStageNumber = 4;
            Assert.AreEqual(0, c.Plan(null).Count);
            Assert.IsNotNull(c.Validate());
        }

        [Test] public void Plan_SingleModule_FindsTheCourseThatHoldsIt()
        {
            var c = Config((C, "L02", true), (C, "S2", true), (A, "", true));
            c.launch = CompetitionLaunch.SingleModule; c.launchModuleId = "S2-M03";
            var p = c.Plan((course, module) => course == "S2" && module.StartsWith("S2-"));
            Assert.AreEqual(1, p.Count); Assert.AreEqual(2, p[0].number); Assert.AreEqual("S2-M03", p[0].module);
            c.launchModuleId = "NOPE";
            Assert.AreEqual(0, c.Plan((course, module) => false).Count);
        }

        [Test] public void Validate_RejectsDuplicateCourse_TwoArt03_AndEmpty()
        {
            StringAssert.Contains("twice", Config((C, "L02", true), (C, "L02", true)).Validate());
            StringAssert.Contains("more than one ART03", Config((A, "", true), (A, "", true)).Validate());
            StringAssert.Contains("no enabled stage", Config((C, "L02", false)).Validate());
        }

        [Test] public void Baseline_LaunchIsNotADevLaunch()
        {
            var c = Config((C, "L02", true));
            c.launch = CompetitionLaunch.Npc004Baseline; Assert.IsFalse(c.IsDevLaunch);
            c.launch = CompetitionLaunch.FullCompetition; Assert.IsFalse(c.IsDevLaunch);
            c.launch = CompetitionLaunch.SingleStage; Assert.IsTrue(c.IsDevLaunch);
            c.launch = CompetitionLaunch.SingleModule; Assert.IsTrue(c.IsDevLaunch);
        }

        [Test] public void Chest_AnchoredByIdentity_WhateverTheStageCount()
        {
            // Source path: ART03 MG1..MG4, chest on MG3 ("c").
            var art = new[] { "a", "b", "c", "d" };
            Assert.AreEqual(2, CompetitionSequenceConfig.ChestIndex(art, "c"));                                  // no courses
            Assert.AreEqual(4, CompetitionSequenceConfig.ChestIndex(new[] { "L02", "S2" }.Concat(art).ToList(), "c")); // two courses first
            Assert.AreEqual(5, CompetitionSequenceConfig.ChestIndex(new[] { "L02", "S2", "S3" }.Concat(art).ToList(), "c"));
            Assert.AreEqual(-1, CompetitionSequenceConfig.ChestIndex(new[] { "S2" }, "c"));                     // anchor not in the run: no chest
            Assert.AreEqual(-1, CompetitionSequenceConfig.ChestIndex(art, ""));
        }

        [Test] public void EliminationCategories()
        {
            Assert.AreEqual(EliminationCategory.Collapse, EliminationCategory.Classify("Fell into the pit — Twin Sweepers (collapsed floor)", false, false));
            Assert.AreEqual(EliminationCategory.EdgeFall, EliminationCategory.Classify("Fell off the edge — Sweeper Hub", true, false));
            Assert.AreEqual(EliminationCategory.EdgeFall, EliminationCategory.Classify("Fell off the edge — Stepping Stones", false, true));
            Assert.AreEqual(EliminationCategory.NavSuspect, EliminationCategory.Classify("Fell off the edge — Sweeper Hub", false, false));
            Assert.AreEqual(EliminationCategory.LethalFall, EliminationCategory.Classify("Fell into the pit — Platform Gap", true, false));
            Assert.AreEqual(EliminationCategory.Objective, EliminationCategory.Classify("Failed to qualify — Hold the Floor", false, false));
            Assert.AreEqual(EliminationCategory.Hazard, EliminationCategory.Classify("Cannon Cube", false, false));
            Assert.AreEqual(EliminationCategory.Hazard, EliminationCategory.Classify("Course: L02-M02-ARM0-1", false, false));
            Assert.AreEqual(EliminationCategory.QaForced, EliminationCategory.Classify("QA forced (feed probe)", false, false));
        }

        /// <summary>The P03 rule on the generated prefabs: every sweeper-arena disc floor is no wider than its sweeper's solid arm reach,
        /// so a contestant whose capsule overhangs the rim (≤ 0.35 m) is still inside the swept circle.</summary>
        [TestCase("Assets/DeathDebt/Experimental/Contestants/Level02/Modules/L02_M02_SweeperHub.prefab")]
        [TestCase("Assets/DeathDebt/Experimental/Contestants/Level02/Modules/S2_M03_TwinSweepers.prefab")]
        [TestCase("Assets/DeathDebt/Experimental/Contestants/Level02/Modules/S2_M05_FinalPlaza.prefab")]
        public void SweeperArena_FloorWithinArmReach(string path)
        {
            var root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Assert.IsNotNull(root, path);
            var discs = root.GetComponentsInChildren<Transform>(true).Where(t => t.name.EndsWith(" Floor") && t.name.Contains("Disc")).ToList();
            Assert.IsNotEmpty(discs, "no disc floor");
            var rots = root.GetComponentsInChildren<CourseRotator>(true).Where(r => r.name.Contains("Sweeper")).ToList();
            Assert.IsNotEmpty(rots);
            foreach (var disc in discs)
            {
                float radius = disc.localScale.x * 0.5f;
                var rot = rots.OrderBy(r => (r.transform.localPosition - disc.localPosition).sqrMagnitude).First();
                float reach = 0f;
                foreach (var bc in rot.GetComponentsInChildren<BoxCollider>(true)) if (!bc.isTrigger) reach = Mathf.Max(reach, bc.center.x + bc.size.x * 0.5f);
                Assert.LessOrEqual(radius, reach - 0.05f, $"{disc.name}: floor radius {radius:0.00} m vs arm reach {reach:0.00} m");
                Assert.IsNotNull(disc.GetComponent<MeshCollider>(), $"{disc.name}: needs an exact mesh collider (a capsule would be a climbable dome)");
            }
            var mod = root.GetComponent<L02Module>();
            Assert.AreNotEqual(PerimeterRule.InheritLevel, mod.perimeterRule, "sweeper arenas declare their own perimeter rule");
        }
    }

    /// <summary>QA-003 corrective-action probe fixture (excluded from L1 by the harness filter; run only on its own).</summary>
    public class Npc005QA003StallProbe
    {
        /// <summary>QA-003 corrective-action probe ONLY: never completes. Run it explicitly through Npc005TestHarness with a short
        /// timeout to prove the watchdog cancels a stalled invocation. [Explicit]: never part of a normal run.</summary>
        [UnityTest, Explicit("QA-003 watchdog probe: deliberately never completes")]
        [Category("QA003StallProbe")]
        public IEnumerator QA003_StallProbe_NeverCompletes()
        {
            while (true) yield return null;
        }
    }
}
