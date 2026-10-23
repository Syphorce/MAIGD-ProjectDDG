using DeathDebt.Core.Economy;
using NUnit.Framework;

namespace DeathDebt.Tests.Core
{
    public class PenaltyCalculatorTests
    {
        static PenaltyConfig Cfg(PenaltyRounding r, PenaltyBasis b = PenaltyBasis.MaxHealth)
        {
            return new PenaltyConfig { Rounding = r, Basis = b };
        }

        [Test]
        public void Defaults_AreApprovedPercentAndTempChoices()
        {
            var c = new PenaltyConfig();
            Assert.AreEqual(0.10m, c.Percent);
            Assert.AreEqual(PenaltyBasis.MaxHealth, c.Basis);
            Assert.AreEqual(PenaltyRounding.Up, c.Rounding);
            Assert.AreEqual(1, c.MinimumDamage);
            Assert.IsTrue(c.CanKill);
            Assert.IsTrue(c.IgnoresInvulnerability);
            Assert.IsFalse(c.StartsInvulnerability);
        }

        [TestCase(100, 10)]
        [TestCase(105, 11)]
        [TestCase(101, 11)]
        [TestCase(110, 11)]
        [TestCase(5, 1)]
        [TestCase(1, 1)]
        public void Up_MaxHealthBasis(int max, int expected)
        {
            Assert.AreEqual(expected, PenaltyCalculator.ComputeDamage(Cfg(PenaltyRounding.Up), max, max));
        }

        [TestCase(100, 10)]
        [TestCase(105, 10)]
        [TestCase(109, 10)]
        [TestCase(5, 1)]   // minimum damage 1
        [TestCase(9, 1)]
        public void Down_MaxHealthBasis(int max, int expected)
        {
            Assert.AreEqual(expected, PenaltyCalculator.ComputeDamage(Cfg(PenaltyRounding.Down), max, max));
        }

        [TestCase(104, 10)]
        [TestCase(105, 11)]   // 10.5 rounds away from zero
        [TestCase(106, 11)]
        [TestCase(4, 1)]
        public void Nearest_MaxHealthBasis(int max, int expected)
        {
            Assert.AreEqual(expected, PenaltyCalculator.ComputeDamage(Cfg(PenaltyRounding.Nearest), max, max));
        }

        [Test]
        public void CurrentHealthBasis_UsesCurrentNotMax()
        {
            var c = Cfg(PenaltyRounding.Up, PenaltyBasis.CurrentHealth);
            Assert.AreEqual(5, PenaltyCalculator.ComputeDamage(c, 100, 41)); // 4.1 -> 5
            Assert.AreEqual(1, PenaltyCalculator.ComputeDamage(c, 100, 3));
            Assert.AreEqual(0, PenaltyCalculator.ComputeDamage(c, 100, 0));
        }

        [Test]
        public void MinimumDamage_IsConfigurable()
        {
            var c = new PenaltyConfig { MinimumDamage = 3, Rounding = PenaltyRounding.Down };
            Assert.AreEqual(3, PenaltyCalculator.ComputeDamage(c, 10, 10));
        }

        [Test]
        public void CanKillFalse_LeavesAtLeastOneHealth()
        {
            var c = new PenaltyConfig { CanKill = false };
            Assert.AreEqual(4, PenaltyCalculator.ComputeDamage(c, 100, 5));
            Assert.AreEqual(0, PenaltyCalculator.ComputeDamage(c, 100, 1));
        }

        [Test]
        public void Scale_ReducesDamage()
        {
            Assert.AreEqual(5, PenaltyCalculator.ComputeDamage(new PenaltyConfig(), 100, 100, 0.5m));
            Assert.AreEqual(1, PenaltyCalculator.ComputeDamage(new PenaltyConfig(), 100, 100, 0.01m));
        }
    }
}
