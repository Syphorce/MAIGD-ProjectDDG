using System.Collections.Generic;
using NUnit.Framework;
using DeathDebt.Experimental.CourseKit.Hazards;

namespace DeathDebt.Experimental.CourseKit.Tests
{
    /// <summary>
    /// TNC-LEP-003 S04 EXP-01 (M07 + H10): pure layout arithmetic on the engine-free H10 logic (CourseKit.Logic only).
    /// Expected values are the M07 Rev B design decisions (pylons C1/E3 after the S05 swept-box finding, protected cells,
    /// E1 pocket acceptance, quiet-window budget for the cannon), not read back from the builder.
    /// </summary>
    [Category("LEP003_S04_EXP01")]
    public class Exp01LayoutLogicTests
    {
        static readonly string[] Pylons = { "C1", "E3" };
        static readonly string[] Protected = { "A3", "B2", "E4", "E5", "E6" };
        const double Dt = 0.02;

        static PulseFloorGrid Grid(PulseFloorPattern p, IList<string> blocked)
        {
            string err;
            var g = PulseFloorGrid.Create(p, 6, 5, 2.0, blocked, null, out err);
            Assert.IsNotNull(g, err);
            return g;
        }

        [Test]
        public void M07_Pylons_C1E3_PassSafeRouteRules_L1AndE1()
        {
            foreach (var p in new[] { PulseFloorPattern.L1_Stripes, PulseFloorPattern.E1_Diagonal })
            {
                var g = Grid(p, Pylons);
                Assert.AreEqual(3, g.GroupCount);
                Assert.AreEqual(PulseFloorGrid.Blocked, g.GroupOf(2, 0), "C1 is a pylon");
                Assert.AreEqual(PulseFloorGrid.Blocked, g.GroupOf(4, 2), "E3 is a pylon");
                for (int hot = 0; hot < 3; hot++)
                {
                    var rep = PulseFloorRoutes.Analyse(g, hot);
                    Assert.IsTrue(rep.corridor, p + " G" + (hot + 1) + ": SR-1a corridor");
                    Assert.IsEmpty(rep.cellsWithoutEscape, p + " G" + (hot + 1) + ": SR-1b escape");
                }
            }
        }

        [Test]
        public void M07_E1Pockets_AreExactlyTheAcceptedOnes_L1HasNone()
        {
            var l1 = Grid(PulseFloorPattern.L1_Stripes, Pylons);
            for (int hot = 0; hot < 3; hot++) Assert.IsEmpty(PulseFloorRoutes.Analyse(l1, hot).strandedCells, "L1 G" + (hot + 1));
            var e1 = Grid(PulseFloorPattern.E1_Diagonal, Pylons);
            CollectionAssert.AreEquivalent(new[] { "B1", "C2", "D2", "D3" }, PulseFloorRoutes.Analyse(e1, 0).strandedCells, "E1 G1 pocket");
            Assert.IsEmpty(PulseFloorRoutes.Analyse(e1, 1).strandedCells, "E1 G2");
            Assert.IsEmpty(PulseFloorRoutes.Analyse(e1, 2).strandedCells, "E1 G3");
        }

        [Test]
        public void M07_NoTwoPylonPlacement_IsPocketFree_InBothPatterns()
        {
            // Evidence for the E1 decision (REPORT §4): moving a pylon cannot remove the SR-5 dependency, only shrink it.
            int valid = 0, pocketFree = 0;
            var cells = new List<string>();
            for (int r = 0; r < 5; r++) for (int c = 0; c < 6; c++) cells.Add(PulseFloorGrid.CellName(r, c));
            for (int i = 0; i < cells.Count; i++)
                for (int j = i + 1; j < cells.Count; j++)
                {
                    var pair = new[] { cells[i], cells[j] };
                    bool ok = true, pockets = false;
                    foreach (var p in new[] { PulseFloorPattern.L1_Stripes, PulseFloorPattern.E1_Diagonal })
                    {
                        string err;
                        var g = PulseFloorGrid.Create(p, 6, 5, 2.0, pair, null, out err);
                        if (g == null) { ok = false; break; }
                        for (int hot = 0; hot < 3; hot++)
                        {
                            var rep = PulseFloorRoutes.Analyse(g, hot);
                            ok &= rep.Valid;
                            pockets |= rep.strandedCells.Count > 0;
                        }
                    }
                    if (!ok) continue;
                    valid++;
                    if (!pockets) pocketFree++;
                }
            Assert.AreEqual(47, valid, "two-pylon placements that pass SR-1a/b in L1 and E1 (offline count)");
            Assert.AreEqual(0, pocketFree, "none of them is pocket-free");
        }

        [Test]
        public void M07_ProtectedCells_AreTiles_AndAtLeastThreeStaySafeWhicheverGroupIsHot()
        {
            foreach (var p in new[] { PulseFloorPattern.L1_Stripes, PulseFloorPattern.E1_Diagonal })
            {
                var g = Grid(p, Pylons);
                foreach (var n in Protected)
                {
                    int r, c;
                    Assert.IsTrue(PulseFloorGrid.TryParseCell(n, out r, out c), n);
                    Assert.IsTrue(g.IsTile(r, c), p + ": protected cell " + n + " is a pulse tile");
                }
                Assert.GreaterOrEqual(PulseFloorRoutes.MinSafeAmong(g, Protected), 3, p + ": at least 3 protected cells stay safe whichever group is hot");
            }
        }

        [Test]
        public void M07_QuietWindow_FitsTheLongestFlight_AtLabCannonSpeed()
        {
            // H10 S03 defaults: Preview 1.0, Warning 1.0, Active 0.8, Cooldown 1.2; L1 stride 2.4 rest 3.6; E1 stride 2.0 rest 4.0.
            var l1 = PulseFloorTimings.FromSeconds(1.0, 1.0, 0.8, 1.2, 2.4, 3.6, 2.0, Dt);
            var e1 = PulseFloorTimings.FromSeconds(1.0, 1.0, 0.8, 1.2, 2.0, 4.0, 2.0, Dt);
            const double maxFlight = 21.9, labSpeed = 8.0, margin = 0.4;   // Rev B longest flight (window z 6-13)   // README C-4: A >= d/v + 0.4 s
            foreach (var t in new[] { l1, e1 })
            {
                double quiet = PulseFloorRules.CycleQuietSeconds(t, Dt);
                Assert.AreEqual(4.2, quiet, 1e-9, "quiet window per cycle");
                Assert.GreaterOrEqual(quiet, maxFlight / labSpeed + margin, "C-4 at 8 m/s");
                Assert.GreaterOrEqual(quiet, 0.25 + 10.0 / 6.5, "SR-5: a waiting player can cross the 10 m grid once per cycle");
            }
            Assert.Less(4.2, maxFlight / 4.0 + margin, "documented limit: the 4 m/s definition speed does NOT fit (use >= 5.8 m/s)");
        }
    }
}
