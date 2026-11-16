using DeathDebt.Core.Objectives;
using NUnit.Framework;
using UnityEngine;

namespace DeathDebt.Integration.Tests
{
    /// <summary>TNC-INTEG-003 E1: ExternalRulesetRegistry (02a: last registration wins; missing = not found; Unregister is safe).</summary>
    public class RaceStageRegistryTests
    {
        sealed class FakeProvider : IExternalRulesetProvider
        {
            public FakeProvider(string id) { RulesetId = id; }
            public string RulesetId { get; }
            public ExternalObjectiveEvaluator CreateEvaluator(RunStateMachine run, DeathDebtLevelDefinition level, ObjectiveSpec spec)
                => new ExternalObjectiveEvaluator(spec, RulesetId);
        }

        [SetUp] public void SetUp() => ExternalRulesetRegistry.Clear();
        [TearDown] public void TearDown() => ExternalRulesetRegistry.Clear();

        [Test]
        public void Register_ThenTryGet_FindsIt()
        {
            var p = new FakeProvider("course.race");
            ExternalRulesetRegistry.Register(p);
            Assert.IsTrue(ExternalRulesetRegistry.TryGet("course.race", out var found));
            Assert.AreSame(p, found);
        }

        [Test]
        public void Missing_IsNotFound()
        {
            Assert.IsFalse(ExternalRulesetRegistry.TryGet("course.race", out var p));
            Assert.IsNull(p);
            Assert.IsFalse(ExternalRulesetRegistry.TryGet("", out p));
            Assert.IsFalse(ExternalRulesetRegistry.TryGet(null, out p));
        }

        [Test]
        public void LastRegistrationWins()
        {
            var a = new FakeProvider("course.race");
            var b = new FakeProvider("course.race");
            ExternalRulesetRegistry.Register(a);
            ExternalRulesetRegistry.Register(b);
            Assert.IsTrue(ExternalRulesetRegistry.TryGet("course.race", out var found));
            Assert.AreSame(b, found);
            Assert.AreEqual(1, ExternalRulesetRegistry.Count);
        }

        [Test]
        public void UnregisterStaleProvider_KeepsTheCurrentOne()
        {
            var a = new FakeProvider("course.race");
            var b = new FakeProvider("course.race");
            ExternalRulesetRegistry.Register(a);
            ExternalRulesetRegistry.Register(b);
            ExternalRulesetRegistry.Unregister(a);
            Assert.IsTrue(ExternalRulesetRegistry.TryGet("course.race", out var found), "a stale unregister must not remove the newer provider");
            Assert.AreSame(b, found);
        }

        [Test]
        public void Unregister_RemovesIt_AndIsSafeTwiceOrNull()
        {
            var a = new FakeProvider("course.race");
            ExternalRulesetRegistry.Register(a);
            ExternalRulesetRegistry.Unregister(a);
            ExternalRulesetRegistry.Unregister(a);
            ExternalRulesetRegistry.Unregister(null);
            Assert.IsFalse(ExternalRulesetRegistry.TryGet("course.race", out _));
        }

        [Test]
        public void EmptyIdOrNull_IsNotRegistered()
        {
            ExternalRulesetRegistry.Register(null);
            UnityEngine.TestTools.LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("empty ruleset id"));
            ExternalRulesetRegistry.Register(new FakeProvider(""));
            Assert.AreEqual(0, ExternalRulesetRegistry.Count);
        }

        [Test]
        public void DestroyedUnityProvider_CountsAsMissing()
        {
            var go = new GameObject("RaceStageRegistryTests");
            var driver = go.AddComponent<RaceStageDriver>(); // OnEnable registers in Play Mode only; register explicitly here
            ExternalRulesetRegistry.Register(driver);
            Assert.IsTrue(ExternalRulesetRegistry.TryGet("course.race", out _));
            Object.DestroyImmediate(go);
            Assert.IsFalse(ExternalRulesetRegistry.TryGet("course.race", out var p), "a destroyed provider must never be called");
            Assert.IsNull(p);
        }

        [Test]
        public void RaceDriver_UsesTheLockedRulesetId()
        {
            Assert.AreEqual("course.race", RaceStageDriver.RaceRulesetId);
            Assert.AreEqual("course.race", DeathDebtLevelDefinition.CourseRaceRulesetId);
        }
    }
}
