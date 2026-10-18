using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DeathDebt.Tests
{
    public class TuningTests
    {
        const string TuningPath = "Assets/DeathDebt/Settings/ExperimentTuning.asset";
        const string ComfortPath = "Assets/DeathDebt/Settings/ComfortDefaults.asset";

        static ExperimentTuning LoadTuning()
        {
            var tuning = AssetDatabase.LoadAssetAtPath<ExperimentTuning>(TuningPath);
            Assert.IsNotNull(tuning, $"Missing {TuningPath}");
            return tuning;
        }

        [Test]
        public void ProjectTuning_HasNoValidationProblems()
        {
            var problems = LoadTuning().Validate();
            Assert.IsEmpty(problems, string.Join("\n", problems));
        }

        [Test]
        public void ProjectTuning_MatchesGddGeometry()
        {
            var t = LoadTuning();
            Assert.AreEqual(13f, t.arenaRadius, 1e-4f);
            Assert.AreEqual(1.8f, t.playerHeight, 1e-4f);
            Assert.AreEqual(0.35f, t.playerRadius, 1e-4f);
            Assert.AreEqual(1.65f, t.eyeHeight, 1e-4f);
            // DV-01: creator raised the ceiling from GDD §3's 3.6 m to 12.6 m after the first comfort check.
            Assert.AreEqual(12.6f, t.ceilingHeight, 1e-4f);
            Assert.AreEqual(3.3f, t.lightHeight, 1e-4f, "Lights stay at their original height so the floor stays lit");
            Assert.AreEqual(-75f, t.pitchMin, 1e-4f);
            Assert.AreEqual(75f, t.pitchMax, 1e-4f);
        }

        [Test]
        public void JumpVelocity_ReachesConfiguredHeight()
        {
            var t = ScriptableObject.CreateInstance<ExperimentTuning>();
            try
            {
                // v^2 = 2gh  ->  apex h = v^2 / 2g
                float apex = t.JumpVelocity * t.JumpVelocity / (2f * Mathf.Abs(t.gravity));
                Assert.AreEqual(t.jumpHeight, apex, 1e-4f);
                Assert.AreEqual(5.0990f, t.JumpVelocity, 1e-3f);
            }
            finally { Object.DestroyImmediate(t); }
        }

        [Test]
        public void Validate_FlagsCeilingTooLowForJump()
        {
            var t = ScriptableObject.CreateInstance<ExperimentTuning>();
            try
            {
                t.ceilingHeight = 2.2f;
                t.lightHeight = 2f;
                StringAssert.Contains("Jump apex", string.Join("\n", t.Validate()));
            }
            finally { Object.DestroyImmediate(t); }
        }

        [Test]
        public void Validate_FlagsPillarsIntrudingOnEyeLevelHazardBand()
        {
            var t = ScriptableObject.CreateInstance<ExperimentTuning>();
            try
            {
                Assert.IsEmpty(t.Validate(), "Defaults must be valid");
                t.pillarHeight = 1.4f;
                StringAssert.Contains("eye-level hazard", string.Join("\n", t.Validate()));
            }
            finally { Object.DestroyImmediate(t); }
        }

        [Test]
        public void Validate_FlagsLightsAboveCeiling()
        {
            var t = ScriptableObject.CreateInstance<ExperimentTuning>();
            try
            {
                t.lightHeight = 13f;
                StringAssert.Contains("below the ceiling", string.Join("\n", t.Validate()));
            }
            finally { Object.DestroyImmediate(t); }
        }

        [Test]
        public void ComfortDefaults_MatchGddComfortContract()
        {
            var c = AssetDatabase.LoadAssetAtPath<ComfortDefaults>(ComfortPath);
            Assert.IsNotNull(c, $"Missing {ComfortPath}");
            Assert.AreEqual(70f, c.fieldOfView, 1e-4f);
            Assert.AreEqual(60f, c.fieldOfViewMin, 1e-4f);
            Assert.AreEqual(85f, c.fieldOfViewMax, 1e-4f);
            Assert.IsFalse(c.lookSmoothing, "Look smoothing must be off by default");
            Assert.IsTrue(c.reduceMotion, "Reduce-motion preset must be on by default");
            Assert.AreEqual(60f, c.ClampFov(10f));
            Assert.AreEqual(85f, c.ClampFov(120f));
        }
    }
}
