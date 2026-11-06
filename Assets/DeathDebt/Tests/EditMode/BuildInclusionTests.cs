using System.Collections.Generic;
using DeathDebt.Editor;
using NUnit.Framework;
using UnityEngine;

namespace DeathDebt.Tests
{
    /// <summary>ART-03 closure: scene scripts must be compiled into the player flavor that ships (D1), plus the concealment-backing volume.</summary>
    public class BuildInclusionTests
    {
        [Test]
        public void Art03CandidateScenes_AllScriptsAreInTheReleasePlayer()
        {
            var findings = BuildInclusionAudit.Audit(ReleaseBuilder.Art03Scenes, development: false);
            Assert.IsEmpty(findings, string.Join("\n", findings));
        }

        [Test]
        public void ProductionBuildSettingsScenes_AllScriptsAreInTheReleasePlayer()
        {
            var scenes = new List<string>();
            foreach (var s in UnityEditor.EditorBuildSettings.scenes) if (s.enabled) scenes.Add(s.path);
            var findings = BuildInclusionAudit.Audit(scenes, development: false);
            Assert.IsEmpty(findings, string.Join("\n", findings));
        }

        [Test]
        public void ConstraintEvaluator_HandlesOrAndNot()
        {
            var release = new HashSet<string> { "UNITY_STANDALONE" };
            var dev = new HashSet<string> { "UNITY_STANDALONE", "DEVELOPMENT_BUILD" };
            Assert.IsFalse(BuildInclusionAudit.EvalConstraint("UNITY_EDITOR || DEVELOPMENT_BUILD", release));
            Assert.IsTrue(BuildInclusionAudit.EvalConstraint("UNITY_EDITOR || DEVELOPMENT_BUILD", dev));
            Assert.IsTrue(BuildInclusionAudit.EvalConstraint("!DEVELOPMENT_BUILD", release));
            Assert.IsFalse(BuildInclusionAudit.EvalConstraint("UNITY_STANDALONE && DEVELOPMENT_BUILD", release));
        }

        [Test]
        public void CannonBacking_ContainsPointsInItsRotatedLocalVolume()
        {
            var go = new GameObject("backing");
            try
            {
                go.transform.rotation = Quaternion.Euler(-90f, 45f, 0f);
                var b = go.AddComponent<CannonBacking>();
                b.localCenter = new Vector3(0f, -0.95f, 0f); b.localSize = new Vector3(2.4f, 1.3f, 2.4f);
                Assert.IsTrue(b.Contains(go.transform.TransformPoint(new Vector3(0f, -1.5f, 1f))));
                Assert.IsFalse(b.Contains(go.transform.TransformPoint(new Vector3(0f, -1.8f, 0f))));
                Assert.IsFalse(b.Contains(go.transform.TransformPoint(new Vector3(0f, 0.2f, 0f))));
            }
            finally { Object.DestroyImmediate(go); }
        }
    }
}
