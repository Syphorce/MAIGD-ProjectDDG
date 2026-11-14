using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using UnityEditor.SceneManagement;
#endif
using S = DeathDebt.Experimental.HazardLabReactionController.State;
using K = DeathDebt.Experimental.HazardLabReactionController.RecoveryKind;
using Ph = DeathDebt.Experimental.HazardLabReactionController.RecoveryPhase;
using I = DeathDebt.Experimental.HazardLabProfile.ImpactStrength;

namespace DeathDebt.Experimental.Tests
{
    /// <summary>
    /// TNC-HAZLAB-02 Engineering L1 (supporting evidence; QA inspects Play Mode). Saved CharacterLab scene, real Cube shots only.
    /// C = knee/hip correction and Light/Heavy presets; D = animated face-up / face-down get-up, interruption and fallback.
    /// Each category stays well under 120 s (QA-003).
    /// </summary>
    public class HazardLabKneeAndGetUpTests
    {
        const string ScenePath = "Assets/DeathDebt/Scenes/Experimental Scenes/CharacterLab.unity";
        HazardLabController lab;
        HazardLabReactionController r;

        IEnumerator Load()
        {
#if UNITY_EDITOR
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
#else
            Assert.Ignore("Editor only.");
#endif
            lab = Object.FindFirstObjectByType<HazardLabController>();
            Assert.IsNotNull(lab);
            r = lab.reaction;
            float t = Time.realtimeSinceStartup;
            while (!r.Ready && Time.realtimeSinceStartup - t < 5f) yield return null;
            Assert.IsTrue(r.Ready);
            lab.traceToConsole = false;
        }

        IEnumerator Until(System.Func<bool> c, float max, string what)
        {
            float t = Time.time;
            while (!c() && Time.time - t < max) yield return null;
            Assert.IsTrue(c(), $"timed out after {max}s waiting for: {what} (state {r.Current}, phase {r.Phase})");
        }

        static IEnumerator Wait(float s) { float t = Time.time; while (Time.time - t < s) yield return null; }

        /// <summary>One shot from <paramref name="bearing"/>; returns after <paramref name="hold"/> s of ragdoll (measurements filled).</summary>
        IEnumerator ShotAndHold(float bearing, float hold)
        {
            lab.SetStation(0);
            lab.Profile.fireBearing = bearing;
            yield return Wait(0.25f);
            lab.Fire();
            yield return Until(() => r.Current == S.Ragdolled, 3f, "ragdoll");
            yield return Wait(hold);
        }

        // ------------------------------------------------------------------------------------------------ C: knee / presets

        [UnityTest, Category("HazardLabC")]
        public IEnumerator HZL11_LegJoints_PerLegAuthoredHinge_AnatomicalRest()
        {
            yield return Load();
            var legs = r.Ragdoll.Parts.Where(p => p.leg != null).ToList();
            Assert.AreEqual(4, legs.Count, "hips and knees are ConfigurableJoint hinges");
            foreach (var p in legs)
            {
                Assert.AreEqual(1f, Mathf.Abs(p.hingeLocal.x), 0.02f, $"{p.name}: hinge on the bone's authored local X axis");
                Assert.That(p.restBend, Is.InRange(0f, 60f), $"{p.name}: standing-pose bend {p.restBend:F1}° measured at build");
                if (p.isKnee)
                {
                    Assert.AreEqual(ConfigurableJointMotion.Locked, p.leg.angularYMotion, $"{p.name}: no knee roll");
                    Assert.AreEqual(ConfigurableJointMotion.Locked, p.leg.angularZMotion, $"{p.name}: no sideways knee");
                }
            }
        }

        [UnityTest, Category("HazardLabC")]
        public IEnumerator HZL12_LightVsHeavy_FrontAndBack_KneeBendDiffers_NoSidewaysNoHyperextension()
        {
            yield return Load();
            lab.Profile.recoveryMode = HazardLabProfile.RecoveryMode.PrototypeBlendOnly; // recovery is not under test here
            var bends = new System.Collections.Generic.Dictionary<string, float>();
            foreach (var imp in new[] { I.Light, I.Heavy })
                foreach (var bearing in new[] { 0f, 180f })
                {
                    lab.SetImpact(imp);
                    yield return ShotAndHold(bearing, 1.6f);
                    var rd = r.Ragdoll;
                    string key = $"{imp}@{bearing:0}";
                    bends[key] = rd.MaxKneeBend;
                    Assert.Less(rd.MaxKneeOffHinge, 6f, $"{key}: knee sideways/twist {rd.MaxKneeOffHinge:F1}°");
                    Assert.Greater(rd.MinKneeBend, -8f, $"{key}: knee hyperextension {rd.MinKneeBend:F1}°");
                    Assert.LessOrEqual(rd.MaxKneeBend, lab.Profile.kneeMaxBend + 5f, $"{key}: knee within its limit");
                    Assert.Less(rd.MaxJointSeparation, 0.015f, $"{key}: joints together (R1: projection 1 cm)");
                    lab.ResetLab("test");
                }
            TestContext.WriteLine("knee max bend (deg): " + string.Join(", ", bends.Select(kv => $"{kv.Key}={kv.Value:F0}")));
            Assert.Less(bends["Light@0"] + bends["Light@180"], bends["Heavy@0"] + bends["Heavy@180"], "Heavy folds the knees more than Light");
            Assert.Less(Mathf.Max(bends["Light@0"], bends["Light@180"]), 75f, "Light keeps a controlled knee (≤ 75°)");
            lab.SetImpact(I.Light);
            lab.Profile.fireBearing = 0f;
        }

        [UnityTest, Category("HazardLabC")]
        public IEnumerator HZL16_Fallback_IsLabelled_SideLyingAndRelocated()
        {
            yield return Load();
            lab.Profile.sideThreshold = 0.99f; // every lying pose counts as side-lying
            yield return ShotAndHold(0f, 0f);
            yield return Until(() => r.Current == S.Recovering, 8f, "recovering");
            Assert.AreEqual(K.PrototypeBlend, r.LastRecoveryKind);
            StringAssert.Contains("side-lying", r.LastFallbackReason);
            yield return Until(() => r.Current == S.Controlled, 4f, "fallback finished");
            lab.Profile.sideThreshold = 0.35f;
            lab.SetStation(3); // low ceiling: the stand-up spot is relocated
            yield return Wait(0.3f);
            lab.Fire();
            yield return Until(() => r.Current == S.Recovering, 10f, "recovering at the low ceiling");
            Assert.AreEqual(K.PrototypeBlend, r.LastRecoveryKind);
            StringAssert.Contains("relocated", r.LastFallbackReason);
            yield return Until(() => r.Current == S.Controlled, 4f, "fallback finished");
            Assert.AreEqual(0, GetUpClipPlayer.LiveGraphs);
            lab.SetStation(0);
        }

        // ------------------------------------------------------------------------------------------------ D: animated get-up

        [UnityTest, Category("HazardLabD")]
        public IEnumerator HZL13_FaceUpAndFaceDown_AnimatedGetUp_Continuous_ControlReturns()
        {
            yield return Load();
            foreach (var (bearing, want) in new[] { (0f, K.AnimatedFaceUp), (180f, K.AnimatedFaceDown) })
            {
                int ded = lab.HealthDeductions, acc = lab.Accepted;
                yield return ShotAndHold(bearing, 0f);
                yield return Until(() => r.Current == S.Recovering, 8f, "recovering");
                Assert.AreEqual(want, r.LastRecoveryKind, $"bearing {bearing}: {r.LastFallbackReason}");
                Assert.AreEqual(want == K.AnimatedFaceUp, r.LastGetUpPlan.clipStartBellyUp > 0f, "clip start orientation matches the body");
                yield return Until(() => r.Current == S.Controlled, 14f, "control returned");
                Assert.Less(r.LastStartJump, 0.03f, $"no jump when the clip takes over ({r.LastStartJump * 100f:F1} cm)");
                // TNC-HAZLAB-02-R1: the clip now plays at ×2.7–3.5 (2 s target), so the hand-off frame carries several cm of the clip's
                // own motion; a pop is a step clearly larger than the step just before it (was: a fixed 3 cm at ×1).
                Assert.Less(r.LastHandoffJump, Mathf.Max(0.03f, 1.5f * r.LastHandoffPrevStep + 0.01f),
                    $"no jump at the hand-off ({r.LastHandoffJump * 100f:F1} cm vs {r.LastHandoffPrevStep * 100f:F1} cm the frame before)");
                Assert.Less(r.LastControlJump, 0.03f, $"no jump when control returns ({r.LastControlJump * 100f:F1} cm)");
                Assert.LessOrEqual(r.LastRecoverySeconds, lab.Profile.getUpTargetSeconds + HazardLabR1Tests.FrameTolerance, "get-up within the duration target");
                Assert.Greater(r.LastPlayedMinClearance, -0.08f, $"no body part deep in the floor ({r.LastPlayedMinClearanceBone})");
                Assert.Less(r.LastControlSpineTilt, 15f, "standing upright at control");
                Assert.AreEqual(acc + 1, lab.Accepted, "one accepted hit");
                Assert.AreEqual(ded + 1, lab.HealthDeductions, "one deduction");
                Assert.AreEqual(0, GetUpClipPlayer.LiveGraphs, "graph destroyed at the hand-off");
                var p0 = lab.motor.transform.position;
                lab.motor.AddImpulse(lab.motor.transform.forward * 3f, 0f, 4f);
                yield return Wait(0.4f);
                Assert.Greater(Vector3.Distance(p0, lab.motor.transform.position), 0.2f, "moves again");
                lab.ResetLab("test");
            }
            lab.Profile.fireBearing = 0f;
        }

        [UnityTest, Category("HazardLabD")]
        public IEnumerator HZL14_GetUp_InterruptedByReset_OutfitChange_LabDisable_NoLeaks()
        {
            yield return Load();
            int rb = lab.motor.GetComponentsInChildren<Rigidbody>(true).Length;
            // Reset mid-clip
            yield return ShotAndHold(0f, 0f);
            yield return Until(() => r.Phase == Ph.GetUpPlaying, 9f, "clip playing");
            lab.ResetLab("interrupt");
            yield return null;
            Assert.AreEqual(S.Controlled, r.Current);
            Assert.AreEqual(0, GetUpClipPlayer.LiveGraphs, "graph destroyed by Reset");
            Assert.IsTrue(lab.motor.enabled && lab.motor.GetComponent<CharacterController>().enabled && lab.characterRig.Driver.enabled);
            // Outfit change mid-clip
            yield return ShotAndHold(180f, 0f);
            yield return Until(() => r.Phase == Ph.GetUpPlaying, 9f, "clip playing");
            lab.characterRig.Wear(5);
            yield return Until(() => r.Ready && lab.characterRig.OutfitId == 5, 3f, "new outfit bound");
            Assert.AreEqual(S.Controlled, r.Current);
            Assert.AreEqual(0, GetUpClipPlayer.LiveGraphs, "graph destroyed by the outfit change");
            Assert.AreEqual(1, lab.motor.GetComponentsInChildren<PlayerBodyPresenter>(true).Length);
            // Lab disable mid-clip
            lab.ResetLab("test");
            yield return ShotAndHold(0f, 0f);
            yield return Until(() => r.Phase == Ph.GetUpPlaying, 9f, "clip playing (CV05)");
            lab.enabled = false; r.enabled = false;
            yield return null;
            Assert.AreEqual(0, GetUpClipPlayer.LiveGraphs, "graph destroyed by lab disable");
            Assert.IsTrue(lab.motor.enabled && lab.motor.GetComponent<CharacterController>().enabled, "components back");
            r.enabled = true; lab.enabled = true;
            yield return null;
            lab.ResetLab("test");
            lab.characterRig.Wear(4);
            yield return Until(() => r.Ready && lab.characterRig.OutfitId == 4, 3f, "back on CV04");
            Assert.AreEqual(rb, lab.motor.GetComponentsInChildren<Rigidbody>(true).Length, "body count stable");
        }

        // HZL15_ShotDuringGetUp_IsBlocked_GetUpCompletes: RETIRED in TNC-HAZLAB-02-R1. The HCD superseded "Recovering is protected"
        // (directive item 4: a hit during the get-up interrupts it). Replaced by HazardLabR1Tests.HZL21–HZL24.
    }
}
