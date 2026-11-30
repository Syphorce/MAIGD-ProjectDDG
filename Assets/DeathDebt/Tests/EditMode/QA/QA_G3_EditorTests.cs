using System;
using System.IO;
using System.Linq;
using DeathDebt.Core.Progression;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DeathDebt.Tests.QA
{
    /// <summary>
    /// Independent QA (G3), Unity EditMode: profile identity (A5) and the authored data the G3 contract and the economy
    /// diagnostic rely on (Progression.asset, NormalPath_G2 reward chest, G2 payouts, card prices, RunBalance).
    /// Read-only: nothing here writes assets or the player's profile.
    /// </summary>
    public class QA_G3_EditorTests
    {
        const string Settings = "Assets/DeathDebt/Settings/";

        static T Load<T>(string path) where T : UnityEngine.Object
        {
            var a = AssetDatabase.LoadAssetAtPath<T>(path);
            Assert.IsNotNull(a, "missing asset " + path);
            return a;
        }

        [Test]
        public void I01_ProfileIdentity_IsDeathDebtCapstone_NotTheSharedTemplateIdentity()
        {
            Assert.AreEqual("Team Soup LLC", PlayerSettings.companyName); // TNC-FINAL-001 A01: HCD identity change
            Assert.AreEqual("The Next Contestant", PlayerSettings.productName); // TNC-FINAL-001 A01
            string p = ProfileHost.PathForSlot(ProfileHost.DefaultSlot);
            StringAssert.Contains("Team Soup LLC", p); // TNC-FINAL-001 A01
            StringAssert.DoesNotContain("DefaultCompany", p);
            StringAssert.DoesNotContain("ProjectDDG", p, "must not collide with LocalLow/DefaultCompany/ProjectDDG");
            StringAssert.EndsWith(Path.Combine("profiles", "profile.json"), p);
            string pdp = Application.persistentDataPath.Replace('\\', '/');
            StringAssert.EndsWith("Team Soup LLC/The Next Contestant", pdp); // TNC-FINAL-001 A01
            StringAssert.DoesNotContain("DefaultCompany/ProjectDDG", pdp);
        }

        [Test]
        public void I02_QaSlotNames_AreSanitised_NoPathEscape()
        {
            string root = Path.GetDirectoryName(ProfileHost.PathForSlot("profile"));
            foreach (var bad in new[] { "../evil", "..\\..\\x", "C:\\temp\\p", "a/b", "", null, "..." })
            {
                string p = ProfileHost.PathForSlot(bad);
                Assert.AreEqual(root, Path.GetDirectoryName(p), "slot '" + bad + "' must stay in the profiles folder");
            }
            Assert.AreEqual("qa", ProfileHost.SanitizeSlot("qa"));
            Assert.AreEqual(ProfileHost.DefaultSlot, ProfileHost.SanitizeSlot(""));
        }

        [Test]
        public void I03_DiagnosticInputs_MatchAuthoredAssets()
        {
            string[] levels = { "G2_MG1_Survival", "G2_MG2_Collection", "G2_MG3_AreaControl", "G2_MG4_Combination" };
            for (int i = 0; i < levels.Length; i++)
            {
                var l = Load<DeathDebtLevelDefinition>("Assets/DeathDebt/Levels/G2/" + levels[i] + ".asset");
                Assert.AreEqual(QA_G3_EconomyDiagnostic.Payouts[i], l.ToMinigameTerms().Payout, levels[i] + " payout");
            }
            var path = Load<NormalPathDefinition>(Settings + "NormalPath_G2.asset");
            CollectionAssert.AreEqual(QA_G3_EconomyDiagnostic.Payouts, path.minigames.Select(m => m.ToMinigameTerms().Payout).ToArray(), "the normal path plays the 4 G2 minigames in order");
            var bal = path.balance;
            Assert.IsNotNull(bal);
            Assert.AreEqual((double)QA_G3_EconomyDiagnostic.DeductionRate, bal.deductionRate, 1e-6);
            Assert.AreEqual(QA_G3_EconomyDiagnostic.HealPrice, bal.healPrice);
            foreach (var c in QA_G3_EconomyDiagnostic.Cards)
            {
                var guid = AssetDatabase.FindAssets("t:CardDefinition", new[] { Settings + "Cards" })
                    .Select(g => AssetDatabase.LoadAssetAtPath<CardDefinition>(AssetDatabase.GUIDToAssetPath(g)))
                    .FirstOrDefault(d => d != null && d.id == c.id);
                Assert.IsNotNull(guid, "card " + c.id);
                Assert.AreEqual(c.price, guid.price, c.id + " price");
                if (c.id != "C02") Assert.AreEqual(c.cap, guid.maxPicks, c.id + " maxPicks");
            }
        }

        [Test]
        public void I04_ProgressionAsset_MatchesContract_AllTemp()
        {
            var prog = Load<ProgressionSettings>(Settings + "Progression.asset");
            Assert.AreEqual("", prog.Validate());
            var up = prog.ToUpgradeCatalog();
            var exp = QA_G3_Env.Upgrades();
            foreach (UpgradeType t in Enum.GetValues(typeof(UpgradeType)))
            {
                Assert.AreEqual(3, up.MaxTier(t), t + " tiers");
                for (int tier = 1; tier <= 3; tier++)
                {
                    Assert.AreEqual(exp.GetTier(t, tier).Price, up.GetTier(t, tier).Price, t + " t" + tier + " price");
                    Assert.AreEqual(exp.GetTier(t, tier).Value, up.GetTier(t, tier).Value, 1e-5, t + " t" + tier + " value");
                }
            }
            var con = prog.ToContractCatalog();
            Assert.AreEqual(2, con.All.Count);
            var rep = con.Find(QA_G3_Env.Reprieve);
            var oc = con.Find(QA_G3_Env.OpeningCredit);
            Assert.IsNotNull(rep);
            Assert.IsNotNull(oc);
            Assert.AreEqual(6000, rep.Price);
            Assert.AreEqual(ContractEffectType.ProtectionCharge, rep.Effects[0].Type);
            Assert.AreEqual(1, rep.Effects[0].Magnitude);
            Assert.AreEqual(3000, oc.Price);
            Assert.AreEqual(ContractEffectType.StarterCash, oc.Effects[0].Type);
            Assert.AreEqual(500, oc.Effects[0].Magnitude);
            // Changed at G4 by Engineering under the HCD's G4 authorization §4 ("reconcile the two HCD-approved permanent
            // Contracts ... update outdated approval metadata and related test expectations"). Was: Assert.IsFalse(approved).
            // Prices and effects asserted above are unchanged.
            Assert.IsTrue(rep.Approved && oc.Approved, "both Contracts are HCD-approved (G4 authorization §4)");
        }

        [Test]
        public void I05_NormalPathG2_RewardChestAuthored_PerContract()
        {
            var path = Load<NormalPathDefinition>(Settings + "NormalPath_G2.asset");
            var c = path.rewardChest;
            Assert.IsNotNull(c);
            Assert.IsTrue(c.enabled, "chest enabled on the authored path");
            Assert.AreEqual(3, c.minigameNumber);
            Assert.LessOrEqual(c.minigameNumber, path.minigames.Count);
            Assert.AreEqual(new Vector2(4f, 0f), c.position);
            Assert.AreEqual(1.75f, c.interactRadius, 1e-4f);
            // Contract §5 revised 2026-10-23: 0 (was an Engineering provisional 6 s, which broke the HCD-accepted G2 pacing, QA_G2 L09).
            Assert.AreEqual(0f, c.extraIntroSeconds, 1e-4f, "authored chest must not lengthen the HCD-accepted G2 intro pacing");
            Assert.IsFalse(string.IsNullOrEmpty(c.chestId));
            Assert.AreEqual("", path.Validate());
        }

        [Test]
        public void I06_RunStartModifiers_FromAuthoredCatalogs_AllItemsOwned()
        {
            var prog = Load<ProgressionSettings>(Settings + "Progression.asset");
            var p = new global::DeathDebt.Core.Profile.ProfileData { movementSpeedTier = 3, maxHealthTier = 3, luckTier = 3 };
            p.ownedContracts.Add(QA_G3_Env.Reprieve);
            p.ownedContracts.Add(QA_G3_Env.OpeningCredit);
            var m = RunStartModifiers.Compute(p, prog.ToUpgradeCatalog(), prog.ToContractCatalog());
            Assert.AreEqual(30, m.MaxHealthBonus);
            Assert.AreEqual(1.15, m.MoveSpeedMultiplier, 1e-5);
            Assert.AreEqual(3, m.PermanentLuck);
            Assert.AreEqual(1, m.ProtectionCharges);
            Assert.AreEqual(500, m.StarterCash);
        }
    }
}
