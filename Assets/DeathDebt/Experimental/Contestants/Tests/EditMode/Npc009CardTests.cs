using System.Collections.Generic;
using NUnit.Framework;

namespace DeathDebt.Experimental.Contestants.Tests
{
    /// <summary>TNC-A7 CAND2 L1: card maths and multi-block selection.</summary>
    public class Npc009CardTests
    {
        static TreasureDigRules Field() => new TreasureDigRules(5, 4, 3);

        [Test] public void Factor_Stacks_ZeroAndNegativeAreOne()
        {
            Assert.AreEqual(1f, A7CardMath.Factor(0, 0.25f), 1e-6f);
            Assert.AreEqual(1f, A7CardMath.Factor(-3, 0.25f), 1e-6f);
            Assert.AreEqual(1.25f, A7CardMath.Factor(1, 0.25f), 1e-6f);
            Assert.AreEqual(1.75f, A7CardMath.Factor(3, 0.25f), 1e-6f);
        }

        [Test] public void Scale_Percent_NegativeIsZero_DoesNotCompound()
        {
            Assert.AreEqual(1.4f * 1.15f, A7CardMath.Scale(1.4f, 15f), 1e-5f);
            Assert.AreEqual(1.4f * 1.30f, A7CardMath.Scale(1.4f, 30f), 1e-5f); // 2 picks: scaled from the original, not from the 1-pick value
            Assert.AreEqual(6.5f, A7CardMath.Scale(6.5f, 0f), 1e-6f);
            Assert.AreEqual(6.5f, A7CardMath.Scale(6.5f, -40f), 1e-6f);
        }

        [Test] public void DigSeconds_Percent_And_Clamp()
        {
            Assert.AreEqual(2f, A7CardMath.DigSeconds(2f, 0f), 1e-6f);
            Assert.AreEqual(2f / 1.5f, A7CardMath.DigSeconds(2f, 50f), 1e-5f);
            Assert.AreEqual(1f, A7CardMath.DigSeconds(2f, 100f), 1e-6f);
            Assert.AreEqual(2f, A7CardMath.DigSeconds(2f, -50f), 1e-6f);
            Assert.AreEqual(0.05f, A7CardMath.DigSeconds(0.1f, 100000f), 1e-6f);
            Assert.AreEqual(0.05f, A7CardMath.DigSeconds(0f, 0f), 1e-6f);
        }

        [Test] public void ExtraBlocks_Multiplies_NonNegative()
        {
            Assert.AreEqual(0, A7CardMath.ExtraBlocks(0, 2));
            Assert.AreEqual(0, A7CardMath.ExtraBlocks(-2, 2));
            Assert.AreEqual(0, A7CardMath.ExtraBlocks(2, -1));
            Assert.AreEqual(6, A7CardMath.ExtraBlocks(3, 2));
        }

        [Test] public void SelectExtra_Centre_OrthogonalFirstFixedOrder()
        {
            var f = Field();
            var res = A7MultiBlock.SelectExtra(f, f.Index(2, 1, 0), 8);
            var exp = new List<int> { f.Index(3, 1, 0), f.Index(1, 1, 0), f.Index(2, 2, 0), f.Index(2, 0, 0), f.Index(3, 2, 0), f.Index(3, 0, 0), f.Index(1, 2, 0), f.Index(1, 0, 0) };
            CollectionAssert.AreEqual(exp, res);
            CollectionAssert.AreEqual(exp.GetRange(0, 3), A7MultiBlock.SelectExtra(f, f.Index(2, 1, 0), 3));
        }

        [Test] public void SelectExtra_Corner_OnlyInFieldNeighbours()
        {
            var f = Field();
            var res = A7MultiBlock.SelectExtra(f, f.Index(0, 0, 0), 8);
            CollectionAssert.AreEqual(new List<int> { f.Index(1, 0, 0), f.Index(0, 1, 0), f.Index(1, 1, 0) }, res);
        }

        [Test] public void SelectExtra_ZeroNegativeOrBadPrimary_Empty()
        {
            var f = Field();
            Assert.IsEmpty(A7MultiBlock.SelectExtra(f, f.Index(2, 1, 0), 0));
            Assert.IsEmpty(A7MultiBlock.SelectExtra(f, f.Index(2, 1, 0), -2));
            Assert.IsEmpty(A7MultiBlock.SelectExtra(f, -1, 3));
            Assert.IsEmpty(A7MultiBlock.SelectExtra(f, f.CellCount, 3));
        }

        [Test] public void SelectExtra_NeverPrimaryOrDuplicates_ChestExcluded()
        {
            var f = Field();
            f.chests.Add(new TreasureDigRules.Chest { id = 1, col = 3, row = 1, layer = 0, reward = 500 });
            int p = f.Index(2, 1, 0);
            var res = A7MultiBlock.SelectExtra(f, p, 8);
            Assert.AreEqual(7, res.Count);
            CollectionAssert.AllItemsAreUnique(res);
            CollectionAssert.DoesNotContain(res, p);
            foreach (var i in res) Assert.IsFalse(f.IsChestCell(i));
        }

        [Test] public void SelectExtra_PlaceChests_ResultsNeverChestCells()
        {
            var f = new TreasureDigRules(7, 7, 3);
            f.PlaceChests(5, 11, new long[] { 0, 500, 1000 });
            for (int i = 0; i < f.CellCount; i++)
            {
                if (!f.CanDig(i)) continue;
                foreach (var e in A7MultiBlock.SelectExtra(f, i, 8)) { Assert.IsFalse(f.IsChestCell(e)); Assert.IsTrue(f.CanDig(e)); }
            }
        }

        [Test] public void SelectExtra_CoveredCellsExcluded()
        {
            var f = Field();
            f.Remove(f.Index(2, 1, 0), 0f);
            Assert.IsEmpty(A7MultiBlock.SelectExtra(f, f.Index(2, 1, 1), 8)); // neighbours on layer 1 still covered
            f.Remove(f.Index(3, 1, 0), 0f);
            CollectionAssert.AreEqual(new List<int> { f.Index(3, 1, 1) }, A7MultiBlock.SelectExtra(f, f.Index(2, 1, 1), 8));
        }

        [Test] public void SelectExtra_RemovedCellsExcluded()
        {
            var f = Field();
            f.Remove(f.Index(3, 1, 0), 0f);
            var res = A7MultiBlock.SelectExtra(f, f.Index(2, 1, 0), 8);
            Assert.AreEqual(7, res.Count);
            CollectionAssert.DoesNotContain(res, f.Index(3, 1, 0));
        }

        [Test] public void SelectExtra_LargerThanAvailable_ReturnsAll_AndDeterministic()
        {
            var f = Field();
            var a = A7MultiBlock.SelectExtra(f, f.Index(0, 0, 0), 99);
            var b = A7MultiBlock.SelectExtra(f, f.Index(0, 0, 0), 99);
            Assert.AreEqual(3, a.Count);
            CollectionAssert.AreEqual(a, b);
        }

        [Test] public void MultiRemove_DiscoveredChest_PaysOnce()
        {
            var f = Field();
            f.chests.Add(new TreasureDigRules.Chest { id = 1, col = 2, row = 1, layer = 1, reward = 500 });
            int p = f.Index(2, 1, 0);
            var all = new List<int> { p };
            all.AddRange(A7MultiBlock.SelectExtra(f, p, 3));
            var found = new List<TreasureDigRules.Chest>();
            foreach (var i in all) found.AddRange(f.Remove(i, 1f));
            Assert.AreEqual(1, found.Count);
            var k = f.chests[0];
            Assert.IsTrue(k.discovered);
            bool a = f.TryClaim(k, "A", 5f, 0.5f);
            bool b = f.TryClaim(k, "B", 5f, 0.5f);
            Assert.AreEqual(1, (a ? 1 : 0) + (b ? 1 : 0));
            Assert.AreEqual("A", k.claimedBy);
            Assert.AreEqual(1, f.ClaimedCount);
        }
    }
}
