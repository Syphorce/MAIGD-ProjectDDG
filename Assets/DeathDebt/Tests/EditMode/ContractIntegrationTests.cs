using System.Collections.Generic;
using System.IO;
using System.Text;
using DeathDebt.Core.Economy;
using DeathDebt.Core.MinigameContracts;
using DeathDebt.Core.Run;
using DeathDebt.Tests.QA;
using NUnit.Framework;
using UnityEngine;

namespace DeathDebt.Tests
{
    /// <summary>
    /// Engineering self-checks for the Contract integration (Unity EditMode): runtime JSON loading/rejection, the
    /// single-computation payout and its save-failure retry, the debt split, and the Contract-owned motor modifier.
    /// Hit/lifecycle sequences that need real frames live in ContractPlayModeTests.
    /// </summary>
    public class ContractIntegrationTests
    {
        const string Dir = "Assets/DeathDebt/Resources/MinigameContracts/";

        static byte[] Read(string id) { return File.ReadAllBytes(Dir + id + ".json"); }
        static KeyValuePair<string, byte[]> Item(string name, byte[] b) { return new KeyValuePair<string, byte[]>(name, b); }
        static byte[] Mutate(string id, string from, string to)
        {
            string text = Encoding.UTF8.GetString(Read(id));
            Assert.IsTrue(text.Contains(from), "fixture text '" + from + "' not found in " + id);
            return Encoding.UTF8.GetBytes(text.Replace(from, to));
        }

        // ---------------- runtime data loading ----------------

        [Test]
        public void Catalog_ShippedRecords_LoadAndHashMatchFileBytes()
        {
            var rep = MinigameContractCatalog.Load(new[] { Item("CC-01", Read("CC-01")), Item("CC-02", Read("CC-02")), Item("CC-04", Read("CC-04")) });
            Assert.AreEqual(0, rep.Rejected.Count, string.Join("; ", rep.Rejected));
            Assert.AreEqual(3, rep.Loaded.Count);
            var by = new Dictionary<string, LoadedContract>();
            foreach (var c in rep.Loaded) by[c.Definition.Id] = c;
            Assert.AreEqual(ContractMetric.HealthLossEvents, by["CC-01"].Definition.Metric);
            Assert.AreEqual(0, by["CC-01"].Definition.Target);
            Assert.AreEqual(ContractMetric.HitInstances, by["CC-02"].Definition.Metric);
            Assert.AreEqual(5, by["CC-02"].Definition.Target);
            Assert.AreEqual(ContractMetric.None, by["CC-04"].Definition.Metric);
            Assert.IsTrue(by["CC-04"].HasModifier);
            Assert.AreEqual(0.9f, by["CC-04"].MoveSpeedFactor, 1e-6f);
            Assert.AreEqual(0.9f, by["CC-04"].JumpHeightFactor, 1e-6f);
            Assert.AreEqual(2m, by["CC-01"].Definition.RewardMultiplier);
            foreach (var c in rep.Loaded)
                Assert.AreEqual(MinigameContractCatalog.Sha256Hex(Read(c.Definition.Id)), c.Sha256, c.Definition.Id);
        }

        [Test]
        public void Catalog_ResourcesLoad_FindsPackagedRecords()
        {
            var rep = MinigameContractCatalog.LoadFromResources();
            Assert.AreEqual(4, rep.Loaded.Count, string.Join("; ", rep.Rejected)); // CC-01, CC-02, CC-04, CC-05
        }

        [Test]
        public void Catalog_Cc05_LoadsAsGameClockFactor_NotAMotorModifier()
        {
            var rep = MinigameContractCatalog.Load(new[] { Item("CC-05", Read("CC-05")) });
            Assert.AreEqual(0, rep.Rejected.Count, string.Join("; ", rep.Rejected));
            var c = rep.Loaded[0];
            Assert.AreEqual("CC-05", c.Definition.Id);
            Assert.IsTrue(c.HasTimeScale);
            Assert.AreEqual(0.9, c.TimeFactor, 1e-12, "no float rounding error (90 s x factor must be 81 s)");
            Assert.IsFalse(c.HasModifier, "no motor modifier");
            Assert.AreEqual(ContractMetric.None, c.Definition.Metric);
            CollectionAssert.Contains(c.Definition.ExcludedObjectiveTypes, "Survival");
            Assert.AreEqual(MinigameContractCatalog.Sha256Hex(Read("CC-05")), c.Sha256);
        }

        [Test]
        public void Catalog_RejectsRecordsWhoseShapeDoesNotMatchTheirId()
        {
            string cc01 = Encoding.UTF8.GetString(Read("CC-01"));
            string cc05 = Encoding.UTF8.GetString(Read("CC-05"));
            var bad = new List<KeyValuePair<string, byte[]>>
            {
                // a metric record wearing the CC-05 id (no clock factor)
                Item("metric-as-cc05", Encoding.UTF8.GetBytes(cc01.Replace("\"id\": \"CC-01\"", "\"id\": \"CC-05\""))),
                // a clock-factor record wearing the CC-04 id (no motor modifiers)
                Item("clock-as-cc04", Mutate("CC-05", "\"id\": \"CC-05\"", "\"id\": \"CC-04\"")),
                // CC-01 id on the CC-02 record (wrong metric for the id)
                Item("cc02-as-cc01", Mutate("CC-02", "\"id\": \"CC-02\"", "\"id\": \"CC-01\"")),
                // CC-05 with an unsupported factor (outside [0.5, 1))
                Item("factor-too-small", Mutate("CC-05", "\"factor\": 0.9", "\"factor\": 0.3")),
            };
            var rep = MinigameContractCatalog.Load(bad);
            Assert.AreEqual(0, rep.Loaded.Count, string.Join("\n", rep.Loaded.ConvertAll(l => l.Definition.Id)));
            Assert.AreEqual(bad.Count, rep.Rejected.Count, string.Join("\n", rep.Rejected));
        }

        [Test]
        public void Catalog_Cc05_Rejects_FactorNotBelowOne_WrongId_OrMixedWithMotorModifiers()
        {
            var bad = new List<KeyValuePair<string, byte[]>>
            {
                Item("noshrink", Mutate("CC-05", "\"factor\": 0.9", "\"factor\": 1.0")),
                Item("wrongid", Mutate("CC-05", "\"id\": \"CC-05\"", "\"id\": \"CC-04\"")),
                Item("slot", Mutate("CC-05", "\"slot\": \"runtime_spec\"", "\"slot\": \"contract_temp\"")),
                Item("basis", Mutate("CC-05", "\"basis\": \"value\"", "\"basis\": \"height\"")),
            };
            var rep = MinigameContractCatalog.Load(bad);
            Assert.AreEqual(0, rep.Loaded.Count);
            Assert.AreEqual(bad.Count, rep.Rejected.Count, string.Join("\n", rep.Rejected));
        }

        [TestCase("not json at all")]
        [TestCase("")]
        [TestCase("{}")]
        public void Catalog_Rejects_MalformedOrEmpty(string text)
        {
            var rep = MinigameContractCatalog.Load(new[] { Item("bad", Encoding.UTF8.GetBytes(text)) });
            Assert.AreEqual(0, rep.Loaded.Count);
            Assert.AreEqual(1, rep.Rejected.Count);
        }

        [Test]
        public void Catalog_Rejects_UnsupportedData_NeverPartiallyActivated()
        {
            var bad = new List<KeyValuePair<string, byte[]>>
            {
                Item("schema", Mutate("CC-01", "\"schemaVersion\": \"1.0\"", "\"schemaVersion\": \"9.9\"")),
                Item("cc03", Mutate("CC-01", "\"id\": \"CC-01\"", "\"id\": \"CC-03\"")), // not integrated (CC-05 now is)
                Item("mult", Mutate("CC-01", "\"multiplier\": 2.0", "\"multiplier\": 0.5")),
                Item("finale", Mutate("CC-01", "\"finale\"", "\"nothing\"")),
                Item("failure", Mutate("CC-01", "\"failure\": \"forfeit_bonus_only\"", "\"failure\": \"fail_minigame\"")),
                Item("guard", Mutate("CC-01", "\"guardAbsorb\": false", "\"guardAbsorb\": true")),
                Item("cap", Mutate("CC-01", "metric.health_loss_events", "metric.something_else")),
                Item("slot", Mutate("CC-04", "\"slot\": \"contract_temp\"", "\"slot\": \"card_owned\"")),
                Item("factor", Mutate("CC-04", "\"factor\": 0.9,", "\"factor\": 1.5,")),
                Item("stat", Mutate("CC-04", "\"stat\": \"max_move_speed\"", "\"stat\": \"max_health\"")),
            };
            var rep = MinigameContractCatalog.Load(bad);
            Assert.AreEqual(0, rep.Loaded.Count, "none of these may load");
            Assert.AreEqual(bad.Count, rep.Rejected.Count, string.Join("\n", rep.Rejected));
        }

        [Test]
        public void Catalog_Rejects_DuplicateIds()
        {
            var rep = MinigameContractCatalog.Load(new[] { Item("a", Read("CC-01")), Item("b", Read("CC-01")) });
            Assert.AreEqual(1, rep.Loaded.Count);
            Assert.AreEqual(1, rep.Rejected.Count);
        }

        // ---------------- packaging: data and scene wiring (Resources ship in every player build) ----------------

        [Test]
        public void Packaging_ResourcesRecordsExist_AndArt03SceneReferencesTheHost()
        {
            foreach (var id in new[] { "CC-01", "CC-02", "CC-04", "CC-05" })
                Assert.IsTrue(File.Exists(Dir + id + ".json"), id + ".json must be under Resources/MinigameContracts (Unity packages Resources automatically)");
            string metaPath = "Assets/DeathDebt/Scripts/Runtime/Contracts/MinigameContractHost.cs.meta";
            string guid = null;
            foreach (var line in File.ReadAllLines(metaPath)) if (line.StartsWith("guid:")) guid = line.Substring(5).Trim();
            Assert.IsNotNull(guid, "host script guid");
            string scene = File.ReadAllText("Assets/DeathDebt/Scenes/Prebuilt Staged Scenes/ART03_Synty_Arena.unity");
            StringAssert.Contains(guid, scene, "ART03_Synty_Arena must contain the MinigameContractHost component (HCD H-04: Contracts live in ART03 only)");
        }

        // ---------------- payout: computed once, retained through retry ----------------

        static RunSession Run(QA_G3_Env env, long payout) { return env.NewRun("r1", QA_G3_Terms.Ok(payout), QA_G3_Terms.Ok(payout)); }

        [Test]
        public void Payout_EarnedContract_PaysTwiceTotalGross_OnceInStats()
        {
            using (var env = new QA_G3_Env())
            {
                var s = Run(env, 15000);
                Assert.IsTrue(s.Start().IsApplied);
                Assert.IsTrue(s.BeginLive());
                var res = s.ResolveObjective(true, 100, 100, ContractOutcome.Earned, 2m);
                Assert.IsTrue(res.Transaction.IsApplied);
                Assert.AreEqual(30000, res.Payout);
                Assert.AreEqual(15000, res.BasePayout);
                Assert.AreEqual(15000, res.ContractBonus);
                Assert.AreEqual(ContractOutcome.Earned, res.ContractOutcome);
                Assert.AreEqual(30000, s.Stats.PayoutsGross);
                Assert.AreEqual(res.Payout - res.Deduction, s.CarriedCash);
                Assert.IsNull(s.ResolveObjective(true, 100, 100, ContractOutcome.Earned, 2m), "a second resolve is ignored");
                Assert.AreEqual(res.Payout - res.Deduction, s.CarriedCash, "duplicate resolve must not pay again");
            }
        }

        [TestCase(ContractOutcome.NotOffered)]
        [TestCase(ContractOutcome.Declined)]
        [TestCase(ContractOutcome.Forfeited)]
        [TestCase(ContractOutcome.Pending)]
        public void Payout_NoEarnedContract_PaysNormalAmount(ContractOutcome outcome)
        {
            using (var env = new QA_G3_Env())
            {
                var s = Run(env, 15000);
                s.Start(); s.BeginLive();
                var res = s.ResolveObjective(true, 100, 100, outcome, 2m);
                Assert.AreEqual(15000, res.Payout);
                Assert.AreEqual(0, res.ContractBonus);
            }
        }

        [Test]
        public void Payout_LegacyOverload_Unchanged()
        {
            using (var env = new QA_G3_Env())
            {
                var s = Run(env, 15000);
                s.Start(); s.BeginLive();
                var res = s.ResolveObjective(true, 100, 100);
                Assert.AreEqual(15000, res.Payout);
                Assert.AreEqual(ContractOutcome.NotOffered, res.ContractOutcome);
            }
        }

        [Test]
        public void Payout_DebtDeduction_AppliesToTheTotal_ExistingSplitPreserved()
        {
            using (var env = new QA_G3_Env(debt: 1000000))
            {
                var s = Run(env, 20000);
                s.Start(); s.BeginLive();
                var res = s.ResolveObjective(true, 100, 100, ContractOutcome.Earned, 2m);
                long total = 40000;
                long expectedDeduction = (long)decimal.Floor(total * env.Config.DeductionRate);
                Assert.AreEqual(expectedDeduction, res.Deduction);
                Assert.AreEqual(total - expectedDeduction, s.CarriedCash);
                Assert.AreEqual(1000000 - expectedDeduction, env.Eco.Debt);
            }
        }

        [Test]
        public void Payout_FailedObjective_ContractNeverPaysAndNeverChangesPenalty()
        {
            using (var env = new QA_G3_Env())
            {
                var terms = new MinigameTerms { Name = "mg", Payout = 15000, Penalty = PenaltyKind.Health, HealthPenalty = 20 };
                var s = env.NewRun("r1", terms, QA_G3_Terms.Ok(1000));
                s.Start(); s.BeginLive();
                var res = s.ResolveObjective(false, 100, 100, ContractOutcome.Forfeited, 2m);
                Assert.AreEqual(0, res.Payout);
                Assert.AreEqual(0, res.ContractBonus);
                Assert.AreEqual(0, s.CarriedCash);
                Assert.IsNotNull(res.HealthPenalty, "the ordinary objective penalty still applies");
                Assert.AreEqual(20, res.HealthPenalty.Damage);
            }
        }

        [Test]
        public void FailedObjective_RecordsForfeitedOutcome_ForTheHud()
        {
            using (var env = new QA_G3_Env())
            {
                var s = Run(env, 15000);
                s.Start(); s.BeginLive();
                var res = s.ResolveObjective(false, 100, 100, ContractOutcome.Forfeited, 2m);
                Assert.AreEqual(ContractOutcome.Forfeited, res.ContractOutcome);
                Assert.AreEqual(0, res.ContractBonus);
            }
        }

        [Test]
        public void Payout_SaveFailure_RetryPaysSameFrozenTotal_ExactlyOnce()
        {
            using (var env = new QA_G3_Env(debt: 1000000))
            {
                var s = Run(env, 15000);
                s.Start(); s.BeginLive();
                env.Fault.AlwaysFail = true;
                var res = s.ResolveObjective(true, 100, 100, ContractOutcome.Earned, 2m);
                Assert.IsTrue(res.Pending);
                Assert.AreEqual(PendingCommit.Payout, s.Pending);
                Assert.AreEqual(30000, s.FrozenGross, "total frozen once at resolve");
                Assert.AreEqual(0, s.CarriedCash, "nothing paid while the save fails");
                string failedId = res.Transaction.TransactionId;
                for (int i = 0; i < 5; i++) Assert.AreEqual(RejectReason.SaveFailed, s.RetryPendingCommit().Reason);
                Assert.AreEqual(30000, s.FrozenGross, "retries never recompute or multiply");
                env.Fault.AlwaysFail = false;
                var ok = s.RetryPendingCommit();
                Assert.IsTrue(ok.IsApplied);
                Assert.AreEqual(failedId, ok.TransactionId, "same transaction identity on retry");
                long deduction = (long)decimal.Floor(30000 * env.Config.DeductionRate);
                Assert.AreEqual(30000 - deduction, s.CarriedCash);
                Assert.AreEqual(30000, s.Stats.PayoutsGross);
                Assert.AreEqual(30000, s.LastResolution.Payout);
                Assert.AreEqual(15000, s.LastResolution.ContractBonus);
                Assert.IsNull(s.RetryPendingCommit(), "nothing pending any more; no second payment");
                Assert.AreEqual(30000 - deduction, s.CarriedCash);
            }
        }

        // ---------------- Contract-owned motor modifier (Core slot) ----------------

        [Test]
        public void Modifier_Composition_NoCachedBaseRestored_PositiveBuffsKept()
        {
            var m = new ContractStatModifier();
            Assert.AreEqual(6.5f * 1.2f * 1.1f, m.ComposeMoveSpeed(6.5f, 1.2f, 1.1f), 1e-5f, "inactive = identity");
            Assert.IsTrue(m.Activate(0.9f, 0.9f));
            Assert.IsFalse(m.Activate(0.9f, 0.9f), "no stacking");
            Assert.AreEqual(6.5f * 1.2f * 1.1f * 0.9f, m.ComposeMoveSpeed(6.5f, 1.2f, 1.1f), 1e-5f);
            Assert.AreEqual(6.5f * 1.5f * 1.1f * 0.9f, m.ComposeMoveSpeed(6.5f, 1.5f, 1.1f), 1e-5f, "a card changed mid-Contract is kept");
            Assert.AreEqual(System.Math.Sqrt(0.9), m.JumpVelocityFactor, 1e-6); // factor is stored as float
            Assert.IsTrue(m.Deactivate(ContractModifierExit.Resolution));
            Assert.IsFalse(m.Deactivate(ContractModifierExit.Defeat), "second removal is a no-op");
            Assert.AreEqual(6.5f * 1.5f * 1.1f, m.ComposeMoveSpeed(6.5f, 1.5f, 1.1f), 1e-5f);
        }

        [Test]
        public void Motor_ContractSlot_ReducesSpeedAndJumpHeight_AndRestoresOnEveryExit()
        {
            var go = new GameObject("motorTest");
            go.SetActive(false);
            var tuning = ScriptableObject.CreateInstance<ExperimentTuning>();
            try
            {
                var motor = go.AddComponent<FirstPersonPlayerMotor>(); // brings its CharacterController
                motor.tuning = tuning;
                go.SetActive(true);
                float baseSpeed = motor.EffectiveMoveSpeed, baseHeight = motor.EffectiveJumpHeight;
                Assert.AreEqual(tuning.moveSpeed, baseSpeed, 1e-5f);
                Assert.AreEqual(tuning.jumpHeight, baseHeight, 1e-3f);

                foreach (var exit in new[] { ContractModifierExit.Resolution, ContractModifierExit.Defeat, ContractModifierExit.Restart, ContractModifierExit.Cancellation, ContractModifierExit.PathExit })
                {
                    motor.speedMultiplier = 1.2f; motor.permanentSpeedMultiplier = 1.1f;
                    Assert.IsTrue(motor.contractModifier.Activate(0.9f, 0.9f));
                    Assert.AreEqual(baseSpeed * 1.2f * 1.1f * 0.9f, motor.EffectiveMoveSpeed, 1e-4f, exit.ToString());
                    Assert.AreEqual(baseHeight * 0.9f, motor.EffectiveJumpHeight, 1e-3f, "height x0.9 via sqrt on launch speed");
                    motor.speedMultiplier = 1.5f; // card changes while the Contract is active
                    Assert.IsTrue(motor.contractModifier.Deactivate(exit));
                    Assert.AreEqual(baseSpeed * 1.5f * 1.1f, motor.EffectiveMoveSpeed, 1e-4f, "card buff survives removal");
                    Assert.AreEqual(baseHeight, motor.EffectiveJumpHeight, 1e-3f);
                    motor.speedMultiplier = 1f; motor.permanentSpeedMultiplier = 1f;
                }
            }
            finally { Object.DestroyImmediate(go); Object.DestroyImmediate(tuning); }
        }
    }
}
