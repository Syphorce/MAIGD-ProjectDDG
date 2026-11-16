using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace DeathDebt.Integration.Tests
{
    /// <summary>
    /// TNC-INTEG-004 (HCD-02): the per-stage objective height band. Values mirror the measured M3 High Stakes geometry: deck top
    /// surface 5.01 m, highest feet reachable under the deck about 3.2 m (block top 2.0 + jump under a 5 m ceiling), band min 4.
    /// </summary>
    public class StageHeightRulesTests
    {
        static StageHeightRules.Entry Deck() => new StageHeightRules.Entry { objectiveMinFeetY = 4f, objectiveMaxFeetY = StageHeightRules.NoLimitHigh };

        [TestCase(0f, false)]     // ground under the deck
        [TestCase(2.0f, false)]   // standing on a block top under the deck
        [TestCase(3.2f, false)]   // highest feet reachable under the deck
        [TestCase(3.999f, false)]
        [TestCase(4f, true)]      // inclusive lower edge
        [TestCase(5.01f, true)]   // deck top
        [TestCase(7.5f, true)]    // jumping on the deck
        public void Band_CountsOnlyFeetAtOrAboveTheDeckThreshold(float feetY, bool expected)
        {
            Assert.AreEqual(expected, StageHeightRules.InsideBand(Deck(), feetY));
        }

        [Test]
        public void Band_UpperLimit_IsInclusive_AndExcludesAbove()
        {
            var e = new StageHeightRules.Entry { objectiveMinFeetY = 1f, objectiveMaxFeetY = 3f };
            Assert.IsTrue(StageHeightRules.InsideBand(e, 3f));
            Assert.IsFalse(StageHeightRules.InsideBand(e, 3.01f));
            Assert.IsFalse(StageHeightRules.InsideBand(e, 0.99f));
        }

        [Test]
        public void NoEntry_MeansNoBand()
        {
            Assert.IsTrue(StageHeightRules.InsideBand(null, -50f));
            Assert.IsTrue(StageHeightRules.InsideBand(null, 50f));
        }

        [Test]
        public void Find_ReturnsFirstEntryForLevel_AndNullForMissingOrNullLevel()
        {
            var a = ScriptableObject.CreateInstance<DeathDebtLevelDefinition>();
            var b = ScriptableObject.CreateInstance<DeathDebtLevelDefinition>();
            try
            {
                var first = new StageHeightRules.Entry { level = a, objectiveMinFeetY = 4f };
                var second = new StageHeightRules.Entry { level = a, objectiveMinFeetY = 9f };
                var list = new List<StageHeightRules.Entry> { null, first, second };
                Assert.AreSame(first, StageHeightRules.Find(list, a));
                Assert.IsNull(StageHeightRules.Find(list, b));
                Assert.IsNull(StageHeightRules.Find(list, null));
                Assert.IsNull(StageHeightRules.Find(null, a));
            }
            finally
            {
                Object.DestroyImmediate(a);
                Object.DestroyImmediate(b);
            }
        }

        [Test]
        public void DefaultEntry_HasNoLimitsAndNoFallReset()
        {
            var e = new StageHeightRules.Entry();
            Assert.AreEqual(StageHeightRules.NoLimitLow, e.objectiveMinFeetY);
            Assert.AreEqual(StageHeightRules.NoLimitHigh, e.objectiveMaxFeetY);
            Assert.AreEqual(StageHeightRules.NoLimitLow, e.fallResetBelowY);
        }
    }
}
