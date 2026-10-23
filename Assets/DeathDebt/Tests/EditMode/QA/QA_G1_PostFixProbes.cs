using System;
using System.IO;
using DeathDebt.Core.Economy;
using DeathDebt.Core.Health;
using DeathDebt.Core.Profile;
using DeathDebt.Core.Progression;
using NUnit.Framework;

namespace DeathDebt.Tests.QA
{
    /// <summary>Independent QA (G1 post-fix): extra adversarial probes around the D1/D2/D3 fixes.</summary>
    public class QA_G1_PostFixProbes
    {
        string dir;

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), "qa_g1_pf_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
        }

        [TearDown]
        public void TearDown() { try { Directory.Delete(dir, true); } catch (IOException) { } }

        ProfileService Load(string body, out FileProfileStore store)
        {
            string path = Path.Combine(dir, "p" + Guid.NewGuid().ToString("N") + ".json");
            File.WriteAllText(path, body);
            store = new FileProfileStore(path);
            var ps = new ProfileService(store);
            ps.Load();
            return ps;
        }

        [Test]
        public void PF01_NullValues_AreQuarantined_NotThrown_AndFreshProfileIsUsable()
        {
            string[] bodies =
            {
                "{ \"schemaVersion\": 1, \"debt\": null, \"wallet\": 0 }",
                "{ \"schemaVersion\": 1, \"debt\": 5, \"wallet\": null }",
                "{ \"schemaVersion\": null, \"debt\": 5, \"wallet\": 0 }",
                "{ \"schemaVersion\": 1, \"debt\": 5, \"wallet\": 0, \"ownedContracts\": null }",
                "{ \"schemaVersion\": 1, \"debt\": 5, \"wallet\": 0, \"appliedTransactionIds\": null }",
                "{ \"schemaVersion\": 1, \"debt\": 5, \"wallet\": 0, \"narrativeSeen\": null }",
                "{ \"schemaVersion\": 1, \"debt\": 5, \"wallet\": 0, \"luckTier\": null }",
                "{ \"schemaVersion\": 1, \"debt\": 5, \"wallet\": 0, \"maxHealthTier\": null }",
                "{ \"schemaVersion\": 1, \"debt\": 5, \"wallet\": 0, \"movementSpeedTier\": null }",
                "{ \"schemaVersion\": 1, \"debt\": 5, \"wallet\": 0, \"finalUnlocked\": null }",
                "{ \"schemaVersion\": 1, \"debt\": 5, \"wallet\": 0, \"finaleWon\": null }",
                "null",
                "{ \"schemaVersion\": 1, \"debt\": 5, \"wallet\": 0, \"ownedContracts\": [1] }",
                "{ \"schemaVersion\": 1, \"debt\": 5, \"wallet\": 0, \"luckTier\": -1 }",
                "{ \"schemaVersion\": 1, \"debt\": 5, \"wallet\": 0, \"maxHealthTier\": -2147483648 }",
                "{ \"schemaVersion\": 1, \"debt\": 5, \"wallet\": 0, \"movementSpeedTier\": 99999999999 }",
            };
            var failures = new System.Collections.Generic.List<string>();
            foreach (var b in bodies)
            {
                try
                {
                    FileProfileStore store;
                    var ps = Load(b, out store);
                    if (ps.LastLoad.Outcome != ProfileLoadOutcome.FreshAfterCorruption) failures.Add("not quarantined: " + b + " -> " + ps.LastLoad.Outcome);
                    else if (!File.Exists(store.CorruptPath)) failures.Add("no .corrupt file: " + b);
                    else if (ps.Debt != ProfileData.StartingDebt) failures.Add("fresh profile expected: " + b);
                }
                catch (Exception e) { failures.Add("threw " + e.GetType().Name + ": " + b); }
            }
            Assert.AreEqual(0, failures.Count, string.Join(" || ", failures.ToArray()));
        }

        [Test]
        public void PF02_NullInsideStringArrays_DoesNotThrow_AndIsQuarantinedConsistently()
        {
            FileProfileStore store;
            ProfileService ps = null;
            Assert.DoesNotThrow(() => ps = Load("{ \"schemaVersion\": 1, \"debt\": 5, \"wallet\": 0, \"ownedContracts\": [null], \"appliedTransactionIds\": [null, \"a\"], \"narrativeSeen\": [null] }", out store));
            var eco = new EconomyService(ps, UpgradeCatalog.CreateTemp(), ContractCatalog.CreateTemp());
            Assert.DoesNotThrow(() => eco.GetRunStartModifiers());
            Assert.AreEqual(TransactionStatus.Applied, eco.StartRun("r").Status);
            Assert.AreEqual(ProfileLoadOutcome.FreshAfterCorruption, ps.LastLoad.Outcome, "null array element is malformed data, quarantined like other nulls");
        }

        [Test]
        public void PF03_AboveMaxTier_Purchase_IsRejected_NoThrow_NoChange()
        {
            FileProfileStore store;
            var ps = Load("{ \"schemaVersion\": 1, \"debt\": 5, \"wallet\": 99999, \"luckTier\": 99 }", out store);
            Assert.AreEqual(ProfileLoadOutcome.Loaded, ps.LastLoad.Outcome);
            var eco = new EconomyService(ps, UpgradeCatalog.CreateTemp(), ContractCatalog.CreateTemp());
            TransactionResult r = null;
            Assert.DoesNotThrow(() => r = eco.PurchaseUpgrade("u", UpgradeType.Luck));
            Assert.AreEqual(TransactionStatus.Rejected, r.Status);
            Assert.AreEqual(99999, eco.Wallet);
            Assert.AreEqual(99, ps.Snapshot().luckTier, "tier left untouched");
        }

        [Test]
        public void PF04_NegativeTier_FromInMemoryProfile_RejectedWithUnknownItem_NoDebit_IdNotConsumed()
        {
            string path = Path.Combine(dir, "neg.json");
            var ps = new ProfileService(new FileProfileStore(path));
            ps.Load();
            ps.Commit(null, d => { d.wallet = 100000; d.maxHealthTier = -3; });
            var eco = new EconomyService(ps, UpgradeCatalog.CreateTemp(), ContractCatalog.CreateTemp());
            var r = eco.PurchaseUpgrade("u", UpgradeType.MaxHealth);
            Assert.AreEqual(TransactionStatus.Rejected, r.Status);
            Assert.AreEqual(RejectReason.UnknownItem, r.Reason);
            Assert.AreEqual(100000, eco.Wallet);
            Assert.IsFalse(ps.HasTransaction("u"));
        }

        [Test]
        public void PF05_ValidProfile_StillLoadsAndRoundTrips_AfterParserChange()
        {
            string path = Path.Combine(dir, "ok.json");
            var ps = new ProfileService(new FileProfileStore(path));
            ps.Load();
            var eco = new EconomyService(ps, UpgradeCatalog.CreateTemp(), ContractCatalog.CreateTemp());
            ps.Commit(null, d => d.wallet = 50000);
            eco.PurchaseUpgrade("a", UpgradeType.MaxHealth);
            eco.PurchaseUpgrade("b", UpgradeType.Luck);
            eco.PurchaseContract("c", "temp_contract_protection");
            ps.MarkNarrativeSeen("intro");
            var ps2 = new ProfileService(new FileProfileStore(path));
            var load = ps2.Load();
            Assert.AreEqual(ProfileLoadOutcome.Loaded, load.Outcome);
            var s = ps2.Snapshot();
            Assert.AreEqual(1, s.maxHealthTier);
            Assert.AreEqual(1, s.luckTier);
            Assert.AreEqual(0, s.movementSpeedTier);
            CollectionAssert.Contains(s.ownedContracts, "temp_contract_protection");
            CollectionAssert.Contains(s.narrativeSeen, "intro");
            Assert.IsTrue(ps2.HasTransaction("a"));
        }

        [Test]
        public void PF06_Penalty_NoDamage_NoWindow_AllFlagCombos_AndDamagingPenaltyStillStartsWindowWhenConfigured()
        {
            var h = new HealthModel(10);
            h.ApplyPenalty(9, 100.0, PenaltyApplication.TempDefault); // 1 HP left
            var noKill = new PenaltyApplication { canKill = false, ignoresInvulnerability = true, startsInvulnerability = true };
            var r = h.ApplyPenalty(5, 101.0, noKill);
            Assert.AreEqual(HitOutcome.IgnoredNoDamage, r.outcome);
            Assert.IsFalse(h.IsInvulnerable(101.1));
            Assert.AreEqual(HitOutcome.IgnoredNoDamage, h.ApplyPenalty(0, 101.0, noKill).outcome);
            Assert.IsFalse(h.IsInvulnerable(101.1));

            var h2 = new HealthModel(100);
            Assert.AreEqual(HitOutcome.Applied, h2.ApplyPenalty(10, 50.0, noKill).outcome);
            Assert.IsTrue(h2.IsInvulnerable(50.25), "a penalty that does damage still starts the window when configured");
            Assert.IsFalse(h2.IsInvulnerable(50.5));
            // lethal with window flag: dies once, never revived/duplicated
            var h3 = new HealthModel(10);
            var lethal = new PenaltyApplication { canKill = true, ignoresInvulnerability = true, startsInvulnerability = true };
            Assert.IsTrue(h3.ApplyPenalty(99, 1.0, lethal).died);
        }
    }
}
