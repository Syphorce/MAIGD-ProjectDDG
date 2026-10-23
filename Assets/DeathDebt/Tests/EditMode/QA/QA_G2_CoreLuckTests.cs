using System;
using System.Collections.Generic;
using System.Linq;
using DeathDebt.Core.Economy;
using DeathDebt.Core.Health;
using DeathDebt.Core.Run;
using NUnit.Framework;
using T = DeathDebt.Tests.QA.QA_G2_Terms;

namespace DeathDebt.Tests.QA
{
    /// <summary>
    /// Independent QA (G2): Luck (GDD §8.2), Heal potency (§8.3) and rarity-weighted card offers (§8.1).
    /// Values are provisional balance; tests assert direction, data-driven config and determinism, not exact odds.
    /// </summary>
    public class QA_G2_CoreLuckTests
    {
        // ---------- REPAY → run Luck ----------

        [TestCase(9999L, 0L, TestName = "LK01_Repay9999_0Luck")]
        [TestCase(10000L, 1L, TestName = "LK01_Repay10000_1Luck")]
        [TestCase(35000L, 3L, TestName = "LK01_Repay35000_3Luck")]
        public void LK01_Repay_GrantsRunLuck_PerConfig(long amount, long expectedLuck)
        {
            var env = new QA_G2_CoreEnv(QA_G2_CoreEnv.NoDeduction());
            var drv = new QA_G2_Driver(env.NewRunWithLuck("r", 4, T.Ok(100000), T.Ok(1)), 100).Start();
            drv.PlayAndComplete(true);
            var r = drv.S.Repay(amount);
            Assert.IsTrue(r.IsApplied);
            Assert.AreEqual(expectedLuck, r.LuckGained);
            Assert.AreEqual(expectedLuck, env.Eco.RunLuck);
            Assert.AreEqual(4 + expectedLuck, drv.S.EffectiveLuck, "effective = permanent + run");
        }

        [Test]
        public void LK02_LuckPerDollar_IsDataDriven()
        {
            var env = new QA_G2_CoreEnv(new EconomyConfig { DeductionRate = 0m, LuckPerDollarRepaid = 0.001m });
            var drv = new QA_G2_Driver(env.NewRun("r", T.Ok(100000), T.Ok(1)), 100).Start();
            drv.PlayAndComplete(true);
            Assert.AreEqual(25, drv.S.Repay(25000).LuckGained);
        }

        [Test]
        public void LK03_LuckIsNotGrantedByBuyOrSave()
        {
            var env = new QA_G2_CoreEnv(QA_G2_CoreEnv.NoDeduction());
            var drv = new QA_G2_Driver(env.NewRun("r", T.Ok(100000), T.Ok(100000), T.Ok(1)), 100).Start();
            drv.PlayAndComplete(true);
            Assert.IsTrue(drv.S.Buy("C01", 50000).IsApplied);
            Assert.AreEqual(0, env.Eco.RunLuck);
            Assert.IsTrue(drv.S.ContinueToNext());
            drv.PlayAndComplete(true);
            Assert.IsTrue(drv.S.Save().IsApplied);
            Assert.AreEqual(0, env.Eco.RunLuck);
        }

        // ---------- Heal potency with Luck ----------

        [Test]
        public void HP01_HealAmount_NonDecreasingInLuck_AndStrictlyHigherWithEnoughLuck()
        {
            var b = new RunBalance();
            int prev = b.HealAmount(0);
            Assert.AreEqual(b.HealBaseAmount, prev, "Luck 0 → base amount");
            for (long l = 1; l <= 200; l++)
            {
                int a = b.HealAmount(l);
                Assert.GreaterOrEqual(a, prev, "Luck " + l);
                prev = a;
            }
            Assert.Greater(b.HealAmount(20), b.HealAmount(0));
            Assert.AreEqual(b.HealAmount(0), b.HealAmount(-5), "negative Luck treated as 0");
        }

        [Test]
        public void HP02_SessionHealAmount_FollowsEffectiveLuck()
        {
            var env = new QA_G2_CoreEnv(QA_G2_CoreEnv.NoDeduction());
            var drv = new QA_G2_Driver(env.NewRunWithLuck("r", 2, T.Ok(200000), T.Ok(1)), 100).Start();
            Assert.AreEqual(env.Balance.HealAmount(2), drv.S.HealAmount, "permanent Luck counts");
            drv.PlayAndComplete(true);
            int before = drv.S.HealAmount;
            Assert.IsTrue(drv.S.Repay(100000).IsApplied); // +10 run Luck
            Assert.AreEqual(12, drv.S.EffectiveLuck);
            Assert.AreEqual(env.Balance.HealAmount(12), drv.S.HealAmount);
            Assert.Greater(drv.S.HealAmount, before);
        }

        [Test]
        public void HP03_HealIsClampedToMaxHealth()
        {
            var b = new RunBalance { HealBaseAmount = 500 };
            var hm = new HealthModel(100);
            hm.ApplyHit(30, 0, 1);
            int healed = hm.Heal(b.HealAmount(0));
            Assert.AreEqual(30, healed);
            Assert.AreEqual(100, hm.Current, "Heal clamped to max Health");
        }

        // ---------- rarity weights ----------

        [Test]
        public void RW01_Weights_LuckShiftsTowardRarer()
        {
            var t = new RarityTable();
            double ShareNonCommon(long l)
            {
                double c = t.Weight(CardRarity.Common, l), u = t.Weight(CardRarity.Uncommon, l), r = t.Weight(CardRarity.Rare, l);
                return (u + r) / (c + u + r);
            }
            double prev = ShareNonCommon(0);
            foreach (long l in new long[] { 1, 2, 5, 10, 20, 50 })
            {
                double s = ShareNonCommon(l);
                Assert.Greater(s, prev, "non-common share at Luck " + l);
                prev = s;
                Assert.GreaterOrEqual(t.Weight(CardRarity.Rare, l), t.Weight(CardRarity.Rare, 0));
                Assert.GreaterOrEqual(t.Weight(CardRarity.Uncommon, l), t.Weight(CardRarity.Uncommon, 0));
            }
            Assert.AreEqual(t.Weight(CardRarity.Rare, 0), t.Weight(CardRarity.Rare, -3), "negative Luck treated as 0");
        }

        static double[] SampleShares(long luck, int seed, int trials, RarityTable table, out int maxPerOffer)
        {
            var pool = QA_G2_Card.Pool();
            var rng = new Random(seed);
            var counts = new int[3];
            int total = 0;
            maxPerOffer = 0;
            for (int i = 0; i < trials; i++)
            {
                var offer = WeightedDraw.Distinct(pool, c => table.Weight(c.Rarity, luck), rng, 2);
                Assert.AreEqual(2, offer.Count, "two offers per intermission");
                Assert.AreEqual(offer.Count, offer.Distinct().Count(), "duplicate card in one offer");
                maxPerOffer = Math.Max(maxPerOffer, offer.Count);
                foreach (var c in offer) { counts[(int)c.Rarity]++; total++; }
            }
            return new[] { counts[0] / (double)total, counts[1] / (double)total, counts[2] / (double)total };
        }

        [Test]
        public void RW02_SeededSampling_10000Offers_UncommonAndRareShareRiseWithLuck()
        {
            var t = new RarityTable();
            int m;
            var l0 = SampleShares(0, 4242, 10000, t, out m);
            var l5 = SampleShares(5, 4242, 10000, t, out m);
            var l20 = SampleShares(20, 4242, 10000, t, out m);
            TestContext.WriteLine("Luck 0  C/U/R = " + string.Join(" / ", l0.Select(x => x.ToString("P2"))));
            TestContext.WriteLine("Luck 5  C/U/R = " + string.Join(" / ", l5.Select(x => x.ToString("P2"))));
            TestContext.WriteLine("Luck 20 C/U/R = " + string.Join(" / ", l20.Select(x => x.ToString("P2"))));

            Assert.Greater(l5[1] + l5[2], l0[1] + l0[2], "Uncommon+Rare share, Luck 5 vs 0");
            Assert.Greater(l20[1] + l20[2], l5[1] + l5[2], "Uncommon+Rare share, Luck 20 vs 5");
            Assert.Greater(l20[2], l0[2], "Rare share, Luck 20 vs 0");
            Assert.Less(l20[0], l0[0], "Common share falls with Luck");
            Assert.Greater(l0[2], 0, "Rare reachable at Luck 0");
        }

        [Test]
        public void RW03_WeightedDraw_DeterministicForSeed()
        {
            var pool = QA_G2_Card.Pool();
            var t = new RarityTable();
            var a = new Random(77);
            var b = new Random(77);
            for (int i = 0; i < 500; i++)
            {
                var x = WeightedDraw.Distinct(pool, c => t.Weight(c.Rarity, 3), a, 2).Select(c => c.Id).ToArray();
                var y = WeightedDraw.Distinct(pool, c => t.Weight(c.Rarity, 3), b, 2).Select(c => c.Id).ToArray();
                CollectionAssert.AreEqual(x, y, "draw " + i);
            }
        }

        [Test]
        public void RW04_WeightedDraw_NeverReturnsZeroWeightOrInvalidWeightItems()
        {
            var pool = QA_G2_Card.Pool();
            var noRare = new RarityTable { RareWeight = 0 };
            var rng = new Random(9);
            for (int i = 0; i < 5000; i++)
            {
                var offer = WeightedDraw.Distinct(pool, c => noRare.Weight(c.Rarity, 50), rng, 2);
                Assert.IsFalse(offer.Any(c => c.Rarity == CardRarity.Rare), "zero-weight Rare drawn at draw " + i);
            }
            Func<QA_G2_Card, double> odd = c =>
                c.Id == "c1" ? double.NaN : c.Id == "c2" ? -1 : c.Id == "c3" ? double.PositiveInfinity : c.Id == "c4" ? 0 : 1;
            for (int i = 0; i < 2000; i++)
            {
                var offer = WeightedDraw.Distinct(pool, odd, rng, 3);
                Assert.IsFalse(offer.Any(c => c.Rarity == CardRarity.Common), "invalid-weight item drawn at draw " + i);
            }
        }

        [Test]
        public void RW05_WeightedDraw_NoDuplicates_EvenWithRepeatedReferencesOrLargeCount()
        {
            var pool = QA_G2_Card.Pool();
            var withRepeats = new List<QA_G2_Card>(pool);
            withRepeats.AddRange(pool);
            withRepeats.Add(pool[0]);
            var t = new RarityTable();
            var rng = new Random(5);
            for (int i = 0; i < 2000; i++)
            {
                var offer = WeightedDraw.Distinct(withRepeats, c => t.Weight(c.Rarity, 2), rng, 2);
                Assert.AreEqual(2, offer.Count);
                Assert.AreEqual(2, offer.Distinct().Count(), "duplicate at draw " + i);
            }
            var all = WeightedDraw.Distinct(withRepeats, c => t.Weight(c.Rarity, 0), rng, 50);
            Assert.AreEqual(pool.Count, all.Count, "count larger than pool returns each item once");
            Assert.AreEqual(pool.Count, all.Distinct().Count());

            var two = new List<QA_G2_Card> { pool[0], pool[0] };
            var one = WeightedDraw.Distinct(two, c => 1.0, rng, 2);
            Assert.AreEqual(1, one.Count, "only one distinct card → one offer, not a duplicate");
            Assert.AreEqual(0, WeightedDraw.Distinct(pool, c => 1.0, rng, 0).Count);
        }

        [Test]
        public void RW06_OffersPerIntermission_IsTwo()
        {
            Assert.AreEqual(2, new RunBalance().OffersPerIntermission, "GDD §5.4/§8.1: two distinct card offers");
        }
    }
}
