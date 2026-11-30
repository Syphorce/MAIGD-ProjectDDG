using System.Collections.Generic;
using NUnit.Framework;

namespace DeathDebt.Experimental.Contestants.Tests
{
    /// <summary>TNC-NPC-007 L1: Treasure Dig pure rules (exactly-once claims, discovery vs acquisition, seeded placement, dig order).</summary>
    public class Npc007Tests
    {
        static readonly long[] Rewards = { 0, 6000, 12000 };

        static TreasureDigRules Field(int seed = 7, int chests = 7)
        {
            var r = new TreasureDigRules(12, 10, 3);
            r.PlaceChests(chests, seed, Rewards);
            return r;
        }

        [Test] public void Placement_IsSeeded_Reproducible_AndDistinctColumns()
        {
            var a = Field(11); var b = Field(11); var c = Field(12);
            Assert.AreEqual(7, a.chests.Count);
            var cols = new HashSet<int>();
            for (int i = 0; i < a.chests.Count; i++)
            {
                Assert.AreEqual(a.chests[i].col, b.chests[i].col); Assert.AreEqual(a.chests[i].row, b.chests[i].row); Assert.AreEqual(a.chests[i].layer, b.chests[i].layer);
                Assert.IsTrue(cols.Add(a.chests[i].row * 12 + a.chests[i].col), "one chest per column");
                Assert.GreaterOrEqual(a.chests[i].layer, 1, "never in the top layer (must be dug for)");
                Assert.IsTrue(a.chests[i].col > 0 && a.chests[i].col < 11 && a.chests[i].row > 0 && a.chests[i].row < 9, "never on the outer ring");
                Assert.AreEqual(Rewards[a.chests[i].layer], a.chests[i].reward, "reward by depth");
            }
            bool differs = false;
            for (int i = 0; i < 7; i++) differs |= a.chests[i].col != c.chests[i].col || a.chests[i].row != c.chests[i].row;
            Assert.IsTrue(differs, "another seed places differently");
        }

        [Test] public void Dig_OnlyTopDown_AndNeverAChest()
        {
            var r = Field();
            var k = r.chests[0];
            int below = r.Index(k.col, k.row, 2);
            if (k.layer == 1) Assert.IsFalse(r.CanDig(below), "a block under a chest is never diggable");
            Assert.IsFalse(r.CanDig(r.Index(k.col, k.row, k.layer)), "a chest cell is not a block");
            int deep = r.Index(0, 0, 2);
            Assert.IsFalse(r.CanDig(deep), "covered block");
            Assert.IsTrue(r.CanDig(r.Index(0, 0, 0)));
            r.Remove(r.Index(0, 0, 0), 0f); r.Remove(r.Index(0, 0, 1), 0f);
            Assert.IsTrue(r.CanDig(deep));
            Assert.AreEqual(0, r.Remove(r.Index(0, 0, 0), 0f).Count, "removing twice does nothing");
            Assert.AreEqual(2, r.RemovedCount);
        }

        [Test] public void Discovery_IsSeparateFromAcquisition_AndArmDelayApplies()
        {
            var r = Field();
            var k = r.chests[0];
            for (int l = 0; l < k.layer; l++)
            {
                var found = r.Remove(r.Index(k.col, k.row, l), 10f);
                if (l == k.layer - 1) { Assert.AreEqual(1, found.Count); Assert.AreSame(k, found[0]); }
                else Assert.AreEqual(0, found.Count);
            }
            Assert.IsTrue(k.discovered);
            Assert.IsFalse(k.Claimed, "uncovering never awards the chest");
            Assert.IsFalse(r.TryClaim(k, "#01", 10.5f, 0.75f), "not claimable before the arm delay");
            Assert.IsTrue(r.TryClaim(k, "#02", 10.8f, 0.75f));
            Assert.AreEqual("#02", k.claimedBy);
        }

        [Test] public void Claim_IsExactlyOnce_EvenForSimultaneousAttempts()
        {
            var r = Field();
            var k = r.chests[1];
            for (int l = 0; l < k.layer; l++) r.Remove(r.Index(k.col, k.row, l), 0f);
            var ledger = new ContinuousCompetition.PickupLedger();
            ledger.NewActivation();
            int credits = 0;
            foreach (var who in new[] { "YOU", "#03", "#04", "YOU" })
                if (ledger.TryClaim("chest-" + k.id, who, true) && r.TryClaim(k, who, 5f, 0.75f)) credits++;
            Assert.AreEqual(1, credits);
            Assert.AreEqual(1, ledger.Claims); Assert.AreEqual(3, ledger.Refused);
            Assert.AreEqual(1, r.ClaimedCount);
        }

        [Test] public void Invalidated_Chest_RefusesEveryClaim_AfterStageEnd()
        {
            var ledger = new ContinuousCompetition.PickupLedger();
            ledger.NewActivation();
            ledger.Invalidate("chest-3");
            Assert.IsFalse(ledger.TryClaim("chest-3", "#05", true));
            ledger.NewActivation();
            Assert.IsTrue(ledger.TryClaim("chest-3", "#05", true), "a new attempt starts a fresh ledger");
        }

        [Test] public void Undiscovered_Chest_CannotBeClaimed()
        {
            var r = Field();
            Assert.IsFalse(r.TryClaim(r.chests[2], "#06", 999f, 0f));
        }

        [Test] public void SurfaceAndTopDiggable_TrackRemovals()
        {
            var r = new TreasureDigRules(4, 4, 3);
            Assert.AreEqual(3, r.SurfaceLayers(0, 0));
            Assert.AreEqual(r.Index(0, 0, 0), r.TopDiggable(0, 0));
            r.Remove(r.Index(0, 0, 0), 0f);
            Assert.AreEqual(2, r.SurfaceLayers(0, 0));
            Assert.AreEqual(r.Index(0, 0, 1), r.TopDiggable(0, 0));
            r.Remove(r.Index(0, 0, 1), 0f); r.Remove(r.Index(0, 0, 2), 0f);
            Assert.AreEqual(0, r.SurfaceLayers(0, 0));
            Assert.AreEqual(-1, r.TopDiggable(0, 0));
        }
    }
}
