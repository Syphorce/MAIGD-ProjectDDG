using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using DeathDebt.Core.Objectives;
using DeathDebt.Core.Profile;
using DeathDebt.Core.Progression;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DeathDebt.Tests.QA
{
    /// <summary>
    /// Independent QA (G4), Unity EditMode: the authored complete path (QA list 1, 2), finale and ending content (11), the
    /// approved Contract metadata (HCD G4 §4), and the QA / Classmate Playtest profile vs the normal profile (13, 15).
    /// Derived from the HCD G4 authorization, GDD Rev 2 §5.7 / §10.7 and G4_Interface_Contract.md §1, §3, §4.
    /// Read-only for assets and scenes (the scene is checked as text, never opened). The profile tests touch ONLY the
    /// disposable "playtest" slot (backed up and restored) and a throw-away probe slot; the default slot is hashed before
    /// and after and must be byte-identical.
    /// </summary>
    public class QA_G4_EditorTests
    {
        const string Settings = "Assets/DeathDebt/Settings/";
        const string G4 = "Assets/DeathDebt/Levels/G4/";
        const string Scene = "Assets/DeathDebt/Scenes/Experimental Scenes/Exp1B_Arena.unity";

        static T Load<T>(string path) where T : UnityEngine.Object
        {
            var a = AssetDatabase.LoadAssetAtPath<T>(path);
            Assert.IsNotNull(a, "missing asset " + path);
            return a;
        }

        static NormalPathDefinition Path4() { return Load<NormalPathDefinition>(Settings + "NormalPath_G4.asset"); }

        static IEnumerable<HazardDefinition> Hazards(DeathDebtLevelDefinition l)
        {
            foreach (var w in l.hazards.waves)
            {
                if (w == null) continue;
                foreach (var f in w.families) if (f != null && f.hazard != null) yield return f.hazard;
                foreach (var g in w.groups)
                    if (g != null) foreach (var s in g.spawners) if (s != null && s.hazard != null) yield return s.hazard;
            }
        }

        // ---------------- content (QA list 1, 2, 11; contract §1) ----------------

        [Test]
        public void G4E01_ArenaScene_UsesNormalPathG4_AndHasEndingView()
        {
            string text = File.ReadAllText(Scene);
            string pathGuid = AssetDatabase.AssetPathToGUID(Settings + "NormalPath_G4.asset");
            string viewGuid = AssetDatabase.AssetPathToGUID("Assets/DeathDebt/Scripts/Runtime/UI/EndingView.cs");
            Assert.IsFalse(string.IsNullOrEmpty(pathGuid));
            Assert.IsFalse(string.IsNullOrEmpty(viewGuid));
            StringAssert.Contains("path: {fileID: 11400000, guid: " + pathGuid, text, "RunStateMachine.path = NormalPath_G4");
            StringAssert.Contains("guid: " + viewGuid, text, "EndingView is in the scene");
            Assert.IsTrue(EditorBuildSettings.scenes.Any(s => s.enabled && s.path == Scene), "arena scene in the build");
        }

        [Test]
        public void G4E02_NormalPathG4_FourAuthoredMinigames_AllTypes_InOrder_Valid_G2Economy()
        {
            var p = Path4();
            Assert.AreEqual("", p.Validate(), "authored path validates (incl. finale and ending)");
            string[] names = { "G4_MG1_Survival", "G4_MG2_Collection", "G4_MG3_AreaControl", "G4_MG4_Combination" };
            var types = new[] { ObjectiveType.Survival, ObjectiveType.Collection, ObjectiveType.AreaControl, ObjectiveType.Combination };
            long[] payouts = { 15000, 20000, 25000, 40000 };
            Assert.AreEqual(4, p.minigames.Count, "four authored minigames");
            for (int i = 0; i < 4; i++)
            {
                var m = p.minigames[i];
                Assert.IsNotNull(m, "minigame " + (i + 1));
                Assert.AreEqual(G4 + names[i] + ".asset", AssetDatabase.GetAssetPath(m));
                Assert.AreEqual(types[i], m.objective.type, names[i] + " type");
                Assert.AreEqual(payouts[i], m.ToMinigameTerms().Payout, names[i] + " payout (= G2)");
                Assert.AreEqual("", m.Validate(), names[i]);
                Assert.IsFalse(string.IsNullOrEmpty(m.displayName));
            }
            Assert.AreEqual(Settings + "RunBalance.asset", AssetDatabase.GetAssetPath(p.balance), "same RunBalance as G2/G3");
            var c = p.rewardChest;
            Assert.IsTrue(c.enabled);
            Assert.AreEqual(3, c.minigameNumber);
            Assert.AreEqual(new Vector2(4f, 0f), c.position, "HCD-approved chest placement copied from G2");
            Assert.AreEqual(0f, c.extraIntroSeconds, 1e-4f);
            var arena = p.minigames[0].arena;
            Assert.IsTrue(p.minigames.All(m => m.arena == arena), "one arena for the whole path");
        }

        [Test]
        public void G4E03_Finale_SameArena_KnownHazardFamilies_NoMoney_Valid()
        {
            var p = Path4();
            Assert.IsNotNull(p.finale, "path has a finale");
            Assert.AreEqual(G4 + "G4_Finale_Gauntlet.asset", AssetDatabase.GetAssetPath(p.finale));
            var f = p.finale;
            Assert.AreEqual("", f.Validate());
            Assert.AreEqual(p.minigames[0].arena, f.arena, "GDD §5.7: same arena, not a new environment");
            var known = new HashSet<HazardDefinition>(p.minigames.SelectMany(Hazards));
            var used = Hazards(f).Distinct().ToList();
            Assert.Greater(used.Count, 0, "the finale has hazards");
            foreach (var h in used) Assert.IsTrue(known.Contains(h), "finale hazard '" + h.name + "' must be a known hazard family from the path");
            Assert.AreEqual(0, f.economy.payout, "the finale banks nothing (no second bank)");
            Assert.Greater(p.finaleIntroSeconds, 0f, "a safe finale intro");
            Assert.Greater(f.objective.timeLimitSeconds > 0 ? f.objective.timeLimitSeconds : f.TotalWaveSeconds(), 0f, "finale has a duration");
        }

        [Test]
        public void G4E04_Ending_HasCards_Completion_Credits_TitleMark_ArmWindow()
        {
            var p = Path4();
            Assert.IsNotNull(p.ending, "finale path has an ending");
            Assert.AreEqual(Settings + "Ending_G4.asset", AssetDatabase.GetAssetPath(p.ending));
            var e = p.ending;
            Assert.AreEqual(12, e.cards.Count, "contract §1: 12 cards");
            foreach (var c in e.cards) Assert.IsFalse(string.IsNullOrWhiteSpace(c.text), "every card has text");
            Assert.IsFalse(string.IsNullOrWhiteSpace(e.completionTitle));
            Assert.IsFalse(string.IsNullOrWhiteSpace(e.credits), "credits");
            Assert.IsFalse(string.IsNullOrWhiteSpace(e.titleCompletedMark), "Title 'Completed' mark");
            StringAssert.Contains("COMPLETED", e.titleCompletedMark.ToUpperInvariant());
            Assert.Greater(e.cardArmSeconds, 0f, "held-confirm hygiene: a card can't be skipped by a held press");
            string all = string.Join(" ", e.cards.Select(c => c.text)).ToLowerInvariant();
            Assert.IsTrue(all.Contains("free"), "GDD §5.7: the protagonist gains genuine freedom");
            Assert.IsTrue(all.Contains("tell") || all.Contains("public") || all.Contains("everyone"), "GDD §5.7: attempts to tell the public about the show");
        }

        // RETIRED from the active functional gate: HCD QA/pacing-gate amendment — 2026-10-30 (Docs/Governance/QA-003).
        // [Explicit] alone did not keep it out of TestRunnerApi assembly runs (ART-03 closure EditMode XML: runstate="Explicit",
        // result="Failed", 214 s < 420 s), so it now compiles only with the opt-in scripting define DEATHDEBT_RETIRED_PACING_GATE.
        // Threshold and body unchanged; its failure history stands; it is never counted as passed. (Disclosed QA-test change.)
#if DEATHDEBT_RETIRED_PACING_GATE
        [Test]
        [Category("ProductionReadiness")]
        [Category("RetiredPacingGate")]
        [Explicit("HCD QA/pacing-gate amendment — 2026-10-30: retired from the active functional gate; opt-in only")]
        public void G4E05_AuthoredPathPacing_PlausiblyAroundSevenMinutes()
        {
            // QA list 2 (static plausibility only; the real timing is Engineering's / a human run). Floor = the fixed time
            // a perfect player can't avoid (Survival limits, Area Control seconds, intros, resolves); ceiling = every limit.
            var p = Path4();
            var b = p.balance;
            double fixedUi = 0, floor = 0, ceiling = 0;
            for (int i = 0; i < p.minigames.Count; i++)
            {
                var m = p.minigames[i];
                fixedUi += b.introSeconds + b.resolveSeconds;
                if (p.rewardChest.enabled && p.rewardChest.minigameNumber == i + 1) fixedUi += p.rewardChest.extraIntroSeconds;
                var o = m.objective;
                double limit = o.timeLimitSeconds > 0 ? o.timeLimitSeconds : m.TotalWaveSeconds();
                ceiling += limit;
                floor += MinSeconds(o.type, limit, o.requiredSeconds, o);
            }
            floor += fixedUi;
            ceiling += fixedUi;
            TestContext.WriteLine($"G4 path pacing: floor {floor:0} s ({floor / 60:0.0} min) + intermissions; ceiling {ceiling:0} s ({ceiling / 60:0.0} min); target 420 s");
            Assert.LessOrEqual(floor, 420, "a 7-minute successful path must be achievable");
            Assert.GreaterOrEqual(ceiling, 420, "the path can't be shorter than the 7-minute target at its limits");
            Assert.GreaterOrEqual(floor, 240, "not trivially short (>= 4 min of unavoidable play before intermissions)");
            Assert.LessOrEqual(ceiling, 660, "no more than ~11 min even when every timer runs out");
        }
#endif

        static double MinSeconds(ObjectiveType t, double limit, double required, LevelObjective o)
        {
            switch (t)
            {
                case ObjectiveType.Survival: return limit;
                case ObjectiveType.AreaControl: return required;
                case ObjectiveType.Collection: return 0;
                default:
                    var parts = o.components.Select(c => MinSeconds(c.type, c.timeLimitSeconds > 0 ? c.timeLimitSeconds : limit, c.requiredSeconds, null)).ToList();
                    if (parts.Count == 0) return 0;
                    return o.order == CombinationOrder.Sequential ? parts.Sum() : parts.Max();
            }
        }

        [Test]
        public void G4E06_Contracts_ReprieveAndOpeningCredit_ApprovedTrue_ValuesUnchanged()
        {
            var prog = Load<ProgressionSettings>(Settings + "Progression.asset");
            var con = prog.ToContractCatalog();
            var rep = con.Find("contract_reprieve");
            var oc = con.Find("contract_opening_credit");
            Assert.IsNotNull(rep);
            Assert.IsNotNull(oc);
            Assert.IsTrue(rep.Approved, "Contract Reprieve approved = true (HCD G4 §4)");
            Assert.IsTrue(oc.Approved, "Opening Credit approved = true (HCD G4 §4)");
            Assert.AreEqual(6000, rep.Price);
            Assert.AreEqual(1, rep.Effects.Count);
            Assert.AreEqual(ContractEffectType.ProtectionCharge, rep.Effects[0].Type);
            Assert.AreEqual(1, rep.Effects[0].Magnitude, "+1 Guard at Run Start");
            Assert.AreEqual(3000, oc.Price);
            Assert.AreEqual(1, oc.Effects.Count);
            Assert.AreEqual(ContractEffectType.StarterCash, oc.Effects[0].Type);
            Assert.AreEqual(500, oc.Effects[0].Magnitude, "+$500 carried cash at Run Start");
        }

        [Test]
        public void G4E07_NormalPathG2_KeptAsRollback_NoFinale()
        {
            var g2 = Load<NormalPathDefinition>(Settings + "NormalPath_G2.asset");
            Assert.AreEqual(4, g2.minigames.Count);
            Assert.IsTrue(g2.minigames.All(m => AssetDatabase.GetAssetPath(m).StartsWith("Assets/DeathDebt/Levels/G2/")), "G2 path still plays the G2 minigames");
            Assert.IsNull(g2.finale, "the G2 regression path is unchanged (no finale)");
            Assert.AreEqual("", g2.Validate());
        }

        // ---------------- profiles (QA list 13, 15; contract §3 Profile; GDD §10.7) ----------------

        sealed class SlotSandbox : IDisposable
        {
            readonly string prefBefore;
            readonly bool prefHad;
            readonly Func<IProfileStore> overrideBefore;
            readonly string backupDir;
            readonly string[] guarded;
            readonly Dictionary<string, string> defaultHashes = new Dictionary<string, string>();
            readonly List<string> probeSlots = new List<string>();
            readonly List<GameObject> hosts = new List<GameObject>();

            public SlotSandbox()
            {
                prefHad = EditorPrefs.HasKey(ProfileHost.EditorSlotPrefKey);
                prefBefore = EditorPrefs.GetString(ProfileHost.EditorSlotPrefKey, ProfileHost.DefaultSlot);
                overrideBefore = ProfileHost.StoreFactoryOverride;
                ProfileHost.StoreFactoryOverride = null;
                backupDir = Path.Combine(Path.GetTempPath(), "qa_g4_slotbackup_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(backupDir);
                guarded = Variants(ProfileHost.PathForSlot(ProfileHost.PlaytestSlot));
                foreach (var f in guarded) if (File.Exists(f)) File.Move(f, Path.Combine(backupDir, Path.GetFileName(f)));
                foreach (var f in Variants(ProfileHost.PathForSlot(ProfileHost.DefaultSlot))) defaultHashes[f] = Hash(f);
            }

            public static string[] Variants(string p) { return new[] { p, p + ".bak", p + ".tmp", p + ".corrupt" }; }

            static string Hash(string f)
            {
                if (!File.Exists(f)) return "<absent>";
                using (var sha = SHA256.Create()) return Convert.ToBase64String(sha.ComputeHash(File.ReadAllBytes(f)));
            }

            public ProfileHost Host(string slot)
            {
                if (slot != ProfileHost.PlaytestSlot) probeSlots.Add(slot);
                EditorPrefs.SetString(ProfileHost.EditorSlotPrefKey, slot);
                var go = EditorUtility.CreateGameObjectWithHideFlags("QA_G4_ProfileHost", HideFlags.HideAndDontSave, typeof(ProfileHost));
                hosts.Add(go);
                var h = go.GetComponent<ProfileHost>();
                h.Load();
                return h;
            }

            public void AssertDefaultSlotUntouched()
            {
                foreach (var kv in defaultHashes) Assert.AreEqual(kv.Value, Hash(kv.Key), "the normal profile file must not change: " + kv.Key);
            }

            public void Dispose()
            {
                foreach (var go in hosts) if (go != null) UnityEngine.Object.DestroyImmediate(go);
                foreach (var s in probeSlots) foreach (var f in Variants(ProfileHost.PathForSlot(s))) if (File.Exists(f)) File.Delete(f);
                foreach (var f in guarded) if (File.Exists(f)) File.Delete(f);
                foreach (var f in guarded)
                {
                    string b = Path.Combine(backupDir, Path.GetFileName(f));
                    if (File.Exists(b)) File.Move(b, f);
                }
                try { Directory.Delete(backupDir, true); } catch (IOException) { }
                if (prefHad) EditorPrefs.SetString(ProfileHost.EditorSlotPrefKey, prefBefore);
                else EditorPrefs.DeleteKey(ProfileHost.EditorSlotPrefKey);
                ProfileHost.StoreFactoryOverride = overrideBefore;
            }
        }

        static void SkipIfSlotForcedByCommandLine()
        {
            var args = Environment.GetCommandLineArgs();
            if (args.Any(a => string.Equals(a, ProfileHost.CommandLineArg, StringComparison.OrdinalIgnoreCase) || string.Equals(a, ProfileHost.PlaytestArg, StringComparison.OrdinalIgnoreCase)))
                Assert.Inconclusive("Editor was launched with a profile slot argument; the EditorPrefs slot can't be selected.");
        }

        static ProfileData DiskOf(string slot)
        {
            var s = new ProfileService(new FileProfileStore(ProfileHost.PathForSlot(slot)) { RetryDelay = null });
            s.Load();
            return s.Snapshot();
        }

        static void AssertPlaytestStart(ProfileData d, string when)
        {
            Assert.AreEqual(0, d.debt, "playtest debt $0 " + when);
            Assert.IsTrue(d.finalUnlocked, "playtest FinalUnlocked " + when);
            Assert.AreEqual(0, d.wallet, "playtest wallet $0 " + when);
            Assert.IsFalse(d.finaleWon, "no finale win " + when);
            Assert.AreEqual(0, d.movementSpeedTier + d.maxHealthTier + d.luckTier, "no tiers " + when);
            Assert.AreEqual(0, d.ownedContracts.Count, "no Contracts " + when);
        }

        [Test]
        public void G4E08_PlaytestProfile_SeededDebtZeroUnlocked_Labeled_Reset_FreshAfterCorruption_DefaultSlotUntouched()
        {
            SkipIfSlotForcedByCommandLine();
            using (var box = new SlotSandbox())
            {
                var h = box.Host(ProfileHost.PlaytestSlot);
                Assert.IsTrue(h.IsPlaytestProfile, "playtest slot selected");
                Assert.AreEqual(ProfileHost.PlaytestSlot, h.Slot);
                Assert.IsTrue(h.IsAvailable);
                Assert.AreEqual(ProfileHost.PathForSlot(ProfileHost.PlaytestSlot), h.ProfilePath, "a separate save file");
                Assert.AreNotEqual(ProfileHost.PathForSlot(ProfileHost.DefaultSlot), h.ProfilePath);
                AssertPlaytestStart(h.Service.Snapshot(), "(new, memory)");
                AssertPlaytestStart(DiskOf(ProfileHost.PlaytestSlot), "(new, disk)");

                // progress made in the playtest slot is kept across a reload (it is not re-seeded every launch)
                h.Service.Commit("qa:g4:e08", d => { d.wallet = 5000; d.maxHealthTier = 1; d.finaleWon = true; d.ownedContracts.Add("contract_reprieve"); });
                var h2 = box.Host(ProfileHost.PlaytestSlot);
                Assert.AreEqual(5000, h2.Service.Wallet, "existing playtest profile kept on reload");
                Assert.IsTrue(h2.Service.FinaleWon);

                Assert.IsTrue(h2.ResetPlaytestProfile(), "reset works in the playtest slot");
                AssertPlaytestStart(h2.Service.Snapshot(), "(after reset, memory)");
                Assert.IsFalse(h2.Service.HasTransaction("qa:g4:e08"), "transaction log cleared");
                var disk = DiskOf(ProfileHost.PlaytestSlot);
                AssertPlaytestStart(disk, "(after reset, disk)");
                Assert.AreEqual(0, disk.appliedTransactionIds.Count);

                // fresh-after-corruption is seeded the same way
                string p = ProfileHost.PathForSlot(ProfileHost.PlaytestSlot);
                foreach (var f in SlotSandbox.Variants(p)) if (File.Exists(f)) File.Delete(f);
                File.WriteAllText(p, "{ not json");
                var h3 = box.Host(ProfileHost.PlaytestSlot);
                Assert.AreEqual(ProfileLoadOutcome.FreshAfterCorruption, h3.LoadResult.Outcome);
                AssertPlaytestStart(h3.Service.Snapshot(), "(fresh after corruption)");

                box.AssertDefaultSlotUntouched();
            }
        }

        [Test]
        public void G4E09_NormalProfile_NotSeeded_NoResetShortcut_DefaultSlotUntouched()
        {
            SkipIfSlotForcedByCommandLine();
            using (var box = new SlotSandbox())
            {
                string slot = "qa_g4_normal_probe";
                var h = box.Host(slot);
                Assert.AreEqual(slot, h.Slot);
                Assert.IsFalse(h.IsPlaytestProfile, "a non-playtest slot is never the playtest profile");
                Assert.AreEqual(ProfileLoadOutcome.NewProfile, h.LoadResult.Outcome);
                Assert.AreEqual(ProfileData.StartingDebt, h.Service.Debt, "a new normal profile starts at $1,000,000");
                Assert.AreEqual(1000000, h.Service.Debt);
                Assert.IsFalse(h.Service.FinalUnlocked, "not unlocked");
                Assert.AreEqual(0, h.Service.Wallet);
                Assert.IsFalse(h.Service.FinaleWon);
                string text = File.ReadAllText(h.ProfilePath);
                Assert.IsFalse(h.ResetPlaytestProfile(), "the playtest reset is refused outside the playtest slot");
                Assert.AreEqual(text, File.ReadAllText(h.ProfilePath), "refused reset writes nothing");
                Assert.AreEqual(1000000, DiskOf(slot).debt);
                Assert.IsFalse(DiskOf(slot).finalUnlocked);

                // the playtest slot being used never affects a normal slot
                var pt = box.Host(ProfileHost.PlaytestSlot);
                Assert.IsTrue(pt.ResetPlaytestProfile());
                Assert.AreEqual(text, File.ReadAllText(ProfileHost.PathForSlot(slot)), "normal slot untouched by the playtest slot");
                box.AssertDefaultSlotUntouched();
            }
        }
    }
}
