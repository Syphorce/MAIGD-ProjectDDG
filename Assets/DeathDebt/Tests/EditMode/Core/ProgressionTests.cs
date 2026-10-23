using DeathDebt.Core.Economy;
using DeathDebt.Core.Profile;
using DeathDebt.Core.Progression;
using NUnit.Framework;

namespace DeathDebt.Tests.Core
{
    public class ProgressionTests
    {
        EconomyTestEnv env;

        [SetUp]
        public void SetUp() { env = new EconomyTestEnv(); }

        [TearDown]
        public void TearDown() { env.Cleanup(); }

        // ---- shop ----

        [Test]
        public void PurchaseUpgrade_DebitsWalletOnce_AndPersists()
        {
            env.Arrange(d => d.wallet = 5000);
            var r = env.Eco.PurchaseUpgrade("buy1", UpgradeType.MaxHealth);
            Assert.IsTrue(r.IsApplied);
            Assert.AreEqual(-1000L, r.WalletDelta);
            Assert.AreEqual(4000L, env.Eco.Wallet);
            Assert.IsTrue(env.Eco.PurchaseUpgrade("buy1", UpgradeType.MaxHealth).IsDuplicate);
            Assert.AreEqual(4000L, env.Eco.Wallet);

            env.Relaunch();
            Assert.AreEqual(4000L, env.Eco.Wallet);
            Assert.AreEqual(1, env.Profile.Snapshot().maxHealthTier);
            Assert.IsTrue(env.Eco.PurchaseUpgrade("buy1", UpgradeType.MaxHealth).IsDuplicate);
            Assert.AreEqual(4000L, env.Eco.Wallet);
        }

        [Test]
        public void PurchaseUpgrade_InsufficientWallet_Rejected()
        {
            env.Arrange(d => d.wallet = 999);
            var r = env.Eco.PurchaseUpgrade(env.Id(), UpgradeType.Luck);
            Assert.AreEqual(RejectReason.InsufficientFunds, r.Reason);
            Assert.AreEqual(999L, env.Eco.Wallet);
            Assert.AreEqual(0, env.Profile.Snapshot().luckTier);
        }

        [Test]
        public void PurchaseUpgrade_CarriedCashDoesNotCount()
        {
            env.StartRun();
            env.Eco.Payout(env.Id(), 100000);
            Assert.AreEqual(RejectReason.InsufficientFunds, env.Eco.PurchaseUpgrade(env.Id(), UpgradeType.Luck).Reason);
        }

        [Test]
        public void PurchaseUpgrade_StopsAtMaxTier()
        {
            env.Arrange(d => d.wallet = 1000000);
            int max = env.Upgrades.MaxTier(UpgradeType.MovementSpeed);
            for (int i = 0; i < max; i++)
                Assert.IsTrue(env.Eco.PurchaseUpgrade(env.Id(), UpgradeType.MovementSpeed).IsApplied);
            long wallet = env.Eco.Wallet;
            var r = env.Eco.PurchaseUpgrade(env.Id(), UpgradeType.MovementSpeed);
            Assert.AreEqual(RejectReason.MaxTier, r.Reason);
            Assert.AreEqual(wallet, env.Eco.Wallet);
            Assert.AreEqual(max, env.Profile.Snapshot().movementSpeedTier);
        }

        [Test]
        public void PurchaseUpgrade_PricesRiseByTier()
        {
            env.Arrange(d => d.wallet = 100000);
            Assert.AreEqual(-1000L, env.Eco.PurchaseUpgrade(env.Id(), UpgradeType.Luck).WalletDelta);
            Assert.AreEqual(-2500L, env.Eco.PurchaseUpgrade(env.Id(), UpgradeType.Luck).WalletDelta);
        }

        [Test]
        public void PurchaseContract_DebitsWalletOnce_RecordsOwnership_RejectsRepeat()
        {
            env.Arrange(d => d.wallet = 10000);
            var r = env.Eco.PurchaseContract("c1", "temp_contract_starter_cash");
            Assert.IsTrue(r.IsApplied);
            Assert.AreEqual(7000L, env.Eco.Wallet);
            CollectionAssert.Contains(env.Profile.Snapshot().ownedContracts, "temp_contract_starter_cash");
            Assert.IsTrue(env.Eco.PurchaseContract("c1", "temp_contract_starter_cash").IsDuplicate);
            Assert.AreEqual(RejectReason.AlreadyOwned, env.Eco.PurchaseContract(env.Id(), "temp_contract_starter_cash").Reason);
            Assert.AreEqual(7000L, env.Eco.Wallet);
        }

        [Test]
        public void PurchaseContract_InsufficientOrUnknown_Rejected()
        {
            env.Arrange(d => d.wallet = 100);
            Assert.AreEqual(RejectReason.InsufficientFunds, env.Eco.PurchaseContract(env.Id(), "temp_contract_protection").Reason);
            Assert.AreEqual(RejectReason.UnknownItem, env.Eco.PurchaseContract(env.Id(), "nope").Reason);
            Assert.AreEqual(100L, env.Eco.Wallet);
        }

        // ---- catalogs ----

        [Test]
        public void ContractCatalog_ShipsTwoUnapprovedTempPlaceholders()
        {
            var cat = ContractCatalog.CreateTemp();
            Assert.AreEqual(2, cat.All.Count);
            foreach (var c in cat.All)
            {
                Assert.IsFalse(c.Approved);
                Assert.IsTrue(c.Price > 0);
                Assert.IsTrue(c.Effects.Count > 0);
                StringAssert.StartsWith("TEMP", c.DisplayName);
            }
        }

        [Test]
        public void UpgradeCatalog_HasThreeStatsWithTiers()
        {
            var cat = UpgradeCatalog.CreateTemp();
            foreach (UpgradeType t in new[] { UpgradeType.MovementSpeed, UpgradeType.MaxHealth, UpgradeType.Luck })
            {
                Assert.IsTrue(cat.MaxTier(t) >= 2);
                Assert.AreEqual(0.0, cat.ValueAt(t, 0));
                Assert.IsNull(cat.GetTier(t, cat.MaxTier(t) + 1));
                Assert.IsTrue(cat.ValueAt(t, 2) > cat.ValueAt(t, 1));
            }
        }

        // ---- RunStartModifiers ----

        [Test]
        public void RunStartModifiers_FreshProfile_IsNeutral()
        {
            var m = RunStartModifiers.Compute(new ProfileData(), env.Upgrades, env.Contracts);
            Assert.AreEqual(0, m.MaxHealthBonus);
            Assert.AreEqual(1.0, m.MoveSpeedMultiplier);
            Assert.AreEqual(0, m.PermanentLuck);
            Assert.AreEqual(0L, m.StarterCash);
            Assert.AreEqual(0, m.ProtectionCharges);
        }

        [Test]
        public void RunStartModifiers_ReflectUpgradeTiers()
        {
            var p = new ProfileData();
            p.maxHealthTier = 2;
            p.movementSpeedTier = 3;
            p.luckTier = 1;
            var m = RunStartModifiers.Compute(p, env.Upgrades, env.Contracts);
            Assert.AreEqual(20, m.MaxHealthBonus);
            Assert.AreEqual(1.15, m.MoveSpeedMultiplier, 1e-9);
            Assert.AreEqual(1, m.PermanentLuck);
        }

        [Test]
        public void RunStartModifiers_SumContractEffects_AndIgnoreCustom()
        {
            var cat = new ContractCatalog();
            cat.Add(new ContractDefinition
            {
                Id = "a", Price = 1,
                Effects = { new ContractEffect(ContractEffectType.StarterCash, 200), new ContractEffect(ContractEffectType.ProtectionCharge, 1) }
            });
            cat.Add(new ContractDefinition
            {
                Id = "b", Price = 1,
                Effects = { new ContractEffect(ContractEffectType.StarterCash, 50), new ContractEffect(ContractEffectType.Custom, 9, "something") }
            });
            var p = new ProfileData();
            p.ownedContracts.Add("a");
            p.ownedContracts.Add("b");
            p.ownedContracts.Add("unknown");
            var m = RunStartModifiers.Compute(p, env.Upgrades, cat);
            Assert.AreEqual(250L, m.StarterCash);
            Assert.AreEqual(1, m.ProtectionCharges);
        }

        [Test]
        public void RunStartModifiers_AfterPurchases_MatchServiceView()
        {
            env.Arrange(d => d.wallet = 100000);
            env.Eco.PurchaseUpgrade(env.Id(), UpgradeType.MaxHealth);
            env.Eco.PurchaseContract(env.Id(), "temp_contract_protection");
            var m = env.Eco.GetRunStartModifiers();
            Assert.AreEqual(10, m.MaxHealthBonus);
            Assert.AreEqual(1, m.ProtectionCharges);
            Assert.AreEqual(0L, m.StarterCash);
        }
    }
}
